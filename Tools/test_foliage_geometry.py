"""Независимая проверка FOLG v1 и перехода карты 15 → 16.

Запуск: python -B Tools/test_foliage_geometry.py КОРЕНЬ_ДО КОРЕНЬ_ПОСЛЕ
Проверки самого декодера: python -B Tools/test_foliage_geometry.py --self-test
"""

import argparse
import hashlib
import json
import math
from pathlib import Path
import re
import struct
import unittest
import zlib


LAYERS = {"height": "height.bin", "zone": "zone.bin", "ground": "ground.bin",
          "plants": "plants.bin", "build": "build.bin", "town": "town.foxtown",
          "town_items": "town_items.json", "geometry": "geometry.bin"}
VARIANTS = (3, 2, 2, 2, 2, 2, 2, 2, 6, 3, 2, 2, 2)
PLANT = struct.Struct("<HHhBBBB")
VERTEX = struct.Struct("<6f4B")
I32 = struct.Struct("<i")
MAX_BLOCK = 512 * 1024 * 1024


def require(condition, message):
    if not condition:
        raise ValueError(message)


def sha(data):
    return hashlib.sha256(data).digest()


def f32(value):
    return struct.unpack("<f", struct.pack("<f", value))[0]


class Reader:
    def __init__(self, data):
        self.data = memoryview(data)
        self.pos = 0

    def take(self, n):
        require(0 <= n <= len(self.data) - self.pos, f"Обрыв данных на смещении {self.pos}, длина {n}.")
        result = self.data[self.pos:self.pos + n]
        self.pos += n
        return result

    def unpack(self, fmt):
        layout = struct.Struct(fmt)
        return layout.unpack(self.take(layout.size))

    def integer(self):
        return I32.unpack(self.take(4))[0]

    def end(self):
        require(self.pos == len(self.data), f"Лишние байты после смещения {self.pos}.")


def inflate(data, expected):
    require(0 <= expected <= MAX_BLOCK, f"Недопустимый размер распакованного блока {expected}.")
    try:
        decoder = zlib.decompressobj(-zlib.MAX_WBITS)
        raw = decoder.decompress(data, expected + 1)
    except zlib.error as error:
        raise ValueError(f"Ошибка DEFLATE: {error}") from error
    require(decoder.eof and not decoder.unused_data and not decoder.unconsumed_tail and len(raw) == expected,
            "Длина или границы DEFLATE не совпадают.")
    return raw


def open_generation(root):
    pointer = (root / "active.txt").read_bytes()
    require(re.fullmatch(rb"[0-9a-f]{64}\n", pointer), "Неверный указатель поколения.")
    directory = root / "generations" / pointer[:-1].decode("ascii")
    raw = (directory / "world.json").read_bytes()
    require(sha(raw).hex().encode("ascii") == pointer[:-1], "SHA-256 манифеста не совпадает с указателем.")
    doc = json.loads(raw)
    require(doc["version"] in (15, 16), "Для сравнения нужны форматы карты 15 или 16.")
    files = dict(LAYERS)
    if doc["version"] == 16:
        files["foliage"] = "foliage.bin"
    for key, name in files.items():
        digest = hashlib.sha256()
        with (directory / name).open("rb") as stream:
            for block in iter(lambda: stream.read(1024 * 1024), b""):
                digest.update(block)
        require(digest.hexdigest() == doc["sha256"].get(key), f"SHA-256 слоя {name} не совпадает.")
    return directory, doc


def read_plants(data, doc):
    """Декодирует plants.bin; отпечаток относится к точным байтам файла."""
    nx, nz = math.ceil(doc["w"] / 64), math.ceil(doc["h"] / 64)
    count = doc["plants"]
    raw = inflate(data, 4 + nx * nz * 4 + count * PLANT.size)
    reader = Reader(raw)
    require(reader.integer() == nx * nz, "Неверное число плиток растений.")
    tiles, total = [], 0
    for tile in range(nx * nz):
        n = reader.integer()
        require(0 <= n <= count - total, f"Неверное число растений в плитке {tile}.")
        total += n
        plants = []
        x0, z0 = doc["x0"] + tile % nx * 64, doc["z0"] + tile // nx * 64
        for _ in range(n):
            dx, dz, y, kind, seed, yaw, scale = PLANT.unpack(reader.take(PLANT.size))
            require(kind < len(VARIANTS) and scale > 0, "Неверный вид или масштаб растения.")
            # Свернувшееся умножение и сложение на проверенном Mono округляется один раз.
            # При сравнении координат учитываем небольшие различия реализаций float.
            x = f32(x0 + dx * f32(0.001))
            z = f32(z0 + dz * f32(0.001))
            y = f32(y * f32(0.01))
            yaw = f32(f32(yaw / 256) * 360)
            scale = f32(scale * f32(0.01))
            plants.append((x, y, z, yaw, scale, kind, seed))
        tiles.append(plants)
    reader.end()
    require(total == count, "Общее число растений не совпадает с манифестом.")
    return tiles, sha(data), nx, nz


def read_mesh(reader, label):
    vertices, indices, raw_len, packed_len = reader.unpack("<4i")
    digest = bytes(reader.take(32))
    require(0 <= vertices <= 1_000_000 and 0 <= indices <= 6_000_000 and indices % 3 == 0 and
            raw_len == vertices * VERTEX.size + indices * 4 and raw_len <= MAX_BLOCK and
            0 <= packed_len <= MAX_BLOCK, f"Неверные размеры сетки {label}.")
    if not vertices:
        require(indices == raw_len == packed_len == 0 and digest == sha(b""), f"Неверная пустая сетка {label}.")
        return 0, 0, b""
    require(indices > 0 and packed_len > 0, f"Нет треугольников сетки {label}.")
    raw = inflate(reader.take(packed_len), raw_len)
    require(sha(raw) == digest, f"SHA-256 сетки {label} не совпадает.")
    data = memoryview(raw)
    for vertex in VERTEX.iter_unpack(data[:vertices * VERTEX.size]):
        require(all(math.isfinite(v) for v in vertex[:6]), f"Неконечная вершина {label}.")
        require(abs(sum(v * v for v in vertex[3:6]) - 1) < 0.02, f"Неверная нормаль {label}.")
    index_data = data[vertices * VERTEX.size:]
    for (index,) in I32.iter_unpack(index_data):
        require(0 <= index < vertices, f"Индекс вне сетки {label}.")
    return vertices, indices, raw


def terrain_hash(x, y, z):
    """32-битный хэш VoxelTerrain.Hash."""
    mask = 0xffffffff
    h = (x * 374761393 + y * 668265263 + z * 2246822519) & mask
    h = ((h ^ (h >> 13)) * 1274126177) & mask
    h ^= h >> 16
    return f32((h & 0xffffff) / 16777215)


def is_far_plant(plant):
    x, _, z, _, _, kind, _ = plant
    return kind not in (8, 9, 10) and terrain_hash(round(f32(x * 4)), 24, round(f32(z * 4))) <= f32(0.55)


def far_boxes(plant):
    """Исходные упрощённые формы дальнего леса, в координатах мира."""
    x, y, z, yaw, sc, kind, seed = plant
    y -= 0.1

    def box(offset, size, angle=yaw):
        return (x, y + offset, z), size, angle

    if kind in (0, 2, 6, 7, 11, 12):
        crown = (3.8 if kind in (0, 12) else 3.2) * sc
        return [box(0, (0.5, 2.2 * sc, 0.5)), box(1.8 * sc, (crown, crown * 0.85, crown))]
    if kind == 1:
        return [box(0.7 * sc, (3 * sc, 2.4 * sc, 3 * sc)),
                box(3.1 * sc, (1.9 * sc, 2.2 * sc, 1.9 * sc), yaw + 20),
                box(5.3 * sc, (0.8 * sc, 1.2 * sc, 0.8 * sc))]
    if kind == 3:
        return [box(0, (2.2 * sc, 13 * sc, 2.2 * sc)), box(11 * sc, (13 * sc, 7 * sc, 13 * sc))]
    if kind == 4:
        stem = (2.8 if seed > 127 else 1.6) * sc
        return [box(0, (0.6, stem, 0.6)), box(stem, (2.8 * sc, 0.8 * sc, 2.8 * sc))]
    require(kind == 5, "Неизвестный дальний вид растения.")
    return [box(0, (2.1 * sc, 1.2 * sc, 2.1 * sc))]


def check_far_shape(raw, total_vertices, voff, ioff, nv, ni, plant):
    """Сверяет форму, ориентацию и индексы диапазона с исходным видом растения."""
    boxes = far_boxes(plant)
    require(nv == len(boxes) * 20 and ni == len(boxes) * 30, "Неверная форма дальнего растения.")
    vertex, index = voff, ioff
    for (x, y, z), (sx, sy, sz), yaw in boxes:
        angle = math.radians(yaw)
        cos, sin = math.cos(angle), math.sin(angle)
        hx = (cos * sx / 2, -sin * sx / 2)
        hz = (sin * sz / 2, cos * sz / 2)
        base = [(x - hx[0] - hz[0], y, z - hx[1] - hz[1]),
                (x - hx[0] + hz[0], y, z - hx[1] + hz[1]),
                (x + hx[0] + hz[0], y, z + hx[1] + hz[1]),
                (x + hx[0] - hz[0], y, z + hx[1] - hz[1])]
        top = [(a, b + sy, c) for a, b, c in base]
        faces = [(top[0], top[1], top[2], top[3])]
        faces.extend((base[a], top[a], top[b], base[b]) for a, b in ((0, 3), (3, 2), (2, 1), (1, 0)))
        for face in faces:
            for position in face:
                actual = VERTEX.unpack_from(raw, vertex * VERTEX.size)[:3]
                require(max(abs(a - b) for a, b in zip(actual, position)) < 0.002,
                        "Дальняя форма не совпадает с исходным положением или поворотом.")
                vertex += 1
            start = vertex - 4
            expected = (start, start + 1, start + 2, start, start + 2, start + 3)
            actual = struct.unpack_from("<6i", raw, total_vertices * VERTEX.size + index * 4)
            require(actual == expected, "Изменён порядок треугольников дальней формы.")
            index += 6


def read_foliage(data, plants_data):
    tiles, source_digest, nx, nz = plants_data
    require(len(data) <= 256 * 1024 * 1024, "Недопустимый размер foliage.bin.")
    reader = Reader(data)
    magic, version, reserved, kinds, prototypes, far_x, far_z = reader.unpack("<IHH4i")
    require(magic == 0x474c4f46 and version == 1 and reserved == 0, "Неверный заголовок FOLG.")
    require(kinds == len(VARIANTS) and prototypes == sum(VARIANTS) and
            far_x == math.ceil(nx / 4) and far_z == math.ceil(nz / 4), "Неверные размеры FOLG.")
    require(bytes(reader.take(32)) == source_digest, "FOLG относится к другому набору растений.")
    prototype_hashes = set()
    for kind, n in enumerate(VARIANTS):
        for variant in range(n):
            require(reader.unpack("<ii") == (kind, variant), "Неверный порядок заготовок.")
            vertices, _, raw = read_mesh(reader, f"вид {kind}, вариант {variant}")
            require(vertices > 0, "Пустая заготовка растения.")
            fingerprint = sha(raw)
            require(fingerprint not in prototype_hashes, "Повторная заготовка растения.")
            prototype_hashes.add(fingerprint)
            for x, y, z, *_ in VERTEX.iter_unpack(memoryview(raw)[:vertices * VERTEX.size]):
                require(abs(x) < 64 and -0.01 <= y < 64 and abs(z) < 64, "Заготовка вне локальных границ.")

    far_count = 0
    for z in range(far_z):
        for x in range(far_x):
            require(reader.unpack("<ii") == (x, z), "Неверный порядок дальних плиток.")
            vertices, indices, raw = read_mesh(reader, f"дальняя плитка {x},{z}")
            ranges = reader.integer()
            require(0 <= ranges <= sum(map(len, tiles)), "Неверное число диапазонов.")
            expected = {(t, i) for t, plants in enumerate(tiles) if (t % nx) // 4 == x and (t // nx) // 4 == z
                        for i, plant in enumerate(plants) if is_far_plant(plant)}
            found, voff, ioff = set(), 0, 0
            for _ in range(ranges):
                tile, index, nv, ni = reader.unpack("<4i")
                require((tile, index) in expected and (tile, index) not in found,
                        f"Неверная или повторная ссылка дальнего растения {tile}:{index}.")
                require(nv > 0 and ni > 0 and ni % 3 == 0 and voff + nv <= vertices and ioff + ni <= indices,
                        "Диапазон выходит за границы сетки.")
                found.add((tile, index))
                index_start = vertices * VERTEX.size + ioff * 4
                for (value,) in I32.iter_unpack(memoryview(raw)[index_start:index_start + ni * 4]):
                    require(voff <= value < voff + nv, "Индекс ссылается на другое дальнее растение.")
                check_far_shape(raw, vertices, voff, ioff, nv, ni, tiles[tile][index])
                voff += nv
                ioff += ni
            require(found == expected and voff == vertices and ioff == indices,
                    f"Неполное покрытие дальних растений в плитке {x},{z}.")
            far_count += ranges
    reader.end()
    return far_count


def check(before, after):
    old_dir, old = open_generation(before)
    new_dir, new = open_generation(after)
    require(old["version"] in (15, 16) and new["version"] == 16, "Ожидается переход 15 → 16 или 16 → 16.")
    require(set(old) == set(new), "Изменился набор полей манифеста.")
    for key in old.keys() - {"version", "sha256"}:
        require(new.get(key) == old[key], f"Изменилось поле манифеста {key}.")
    require(new["sha256"] == {**old["sha256"], "foliage": new["sha256"]["foliage"]},
            "Изменились контрольные суммы прежних слоёв.")
    for name in LAYERS.values():
        require((old_dir / name).read_bytes() == (new_dir / name).read_bytes(), f"Изменился слой {name}.")
    if old["version"] == 16:
        require((old_dir / "foliage.bin").read_bytes() == (new_dir / "foliage.bin").read_bytes(),
                "Повторное запекание изменило foliage.bin.")
    plants = read_plants((new_dir / "plants.bin").read_bytes(), new)
    count = read_foliage((new_dir / "foliage.bin").read_bytes(), plants)
    print(f"FOLG: {sum(VARIANTS)} заготовки, {count} дальних растений; прежние слои сохранены.")


class DecoderTests(unittest.TestCase):
    def test_deflate_boundaries(self):
        compressor = zlib.compressobj(wbits=-zlib.MAX_WBITS)
        packed = compressor.compress(b"abc") + compressor.flush()
        self.assertEqual(inflate(packed, 3), b"abc")
        for bad, n in ((packed[:-1], 3), (packed + b"x", 3), (packed, 2), (packed, 4)):
            with self.assertRaises(ValueError):
                inflate(bad, n)

    def test_empty_mesh_and_bad_digest(self):
        empty = struct.pack("<4i", 0, 0, 0, 0) + sha(b"")
        reader = Reader(empty)
        self.assertEqual(read_mesh(reader, "тест")[:2], (0, 0))
        reader.end()
        with self.assertRaises(ValueError):
            read_mesh(Reader(empty[:-1] + b"\x00"), "тест")

    def test_bad_vertex_and_index(self):
        def block(x, index):
            raw = b"".join(VERTEX.pack(x, 0, 0, 0, 1, 0, 255, 255, 255, 255) for _ in range(3))
            raw += struct.pack("<3i", 0, 1, index)
            compressor = zlib.compressobj(wbits=-zlib.MAX_WBITS)
            packed = compressor.compress(raw) + compressor.flush()
            return struct.pack("<4i", 3, 3, len(raw), len(packed)) + sha(raw) + packed
        read_mesh(Reader(block(0, 2)), "тест")
        for bad in (block(float("nan"), 2), block(0, 3)):
            with self.assertRaises(ValueError):
                read_mesh(Reader(bad), "тест")

    def test_complete_file_and_wrong_source(self):
        empty = struct.pack("<4i", 0, 0, 0, 0) + sha(b"")
        source = sha(b"source")
        data = struct.pack("<IHH4i", 0x474c4f46, 1, 0, len(VARIANTS), sum(VARIANTS), 1, 1) + source
        for kind, count in enumerate(VARIANTS):
            for variant in range(count):
                raw = VERTEX.pack(kind + variant / 10, 0, 0, 0, 1, 0, 255, 255, 255, 255) * 3
                raw += struct.pack("<3i", 0, 1, 2)
                compressor = zlib.compressobj(wbits=-zlib.MAX_WBITS)
                packed = compressor.compress(raw) + compressor.flush()
                mesh = struct.pack("<4i", 3, 3, len(raw), len(packed)) + sha(raw) + packed
                data += struct.pack("<ii", kind, variant) + mesh
        data += struct.pack("<ii", 0, 0) + empty + I32.pack(0)
        plants = ([[]], source, 1, 1)
        self.assertEqual(read_foliage(data, plants), 0)
        for bad_data, bad_plants in ((data[:-1], plants), (data + b"x", plants),
                                     (data, ([[]], sha(b"other"), 1, 1))):
            with self.assertRaises(ValueError):
                read_foliage(bad_data, bad_plants)

    def test_far_shape(self):
        b = [(-1.05, 0, -1.05), (-1.05, 0, 1.05), (1.05, 0, 1.05), (1.05, 0, -1.05)]
        t = [(x, y + 1.2, z) for x, y, z in b]
        faces = [(t[0], t[1], t[2], t[3])] + [(b[a], t[a], t[c], b[c]) for a, c in ((0, 3), (3, 2), (2, 1), (1, 0))]
        raw = b"".join(VERTEX.pack(*p, 0, 1, 0, 255, 255, 255, 255) for face in faces for p in face)
        raw += b"".join(struct.pack("<6i", i, i + 1, i + 2, i, i + 2, i + 3) for i in range(0, 20, 4))
        plant = (0, 0.1, 0, 0, 1, 5, 0)
        check_far_shape(raw, 20, 0, 0, 20, 30, plant)
        with self.assertRaises(ValueError):
            check_far_shape(raw, 20, 0, 0, 20, 30, (1, *plant[1:]))
        with self.assertRaises(ValueError):
            check_far_shape(raw[:-4] + I32.pack(0), 20, 0, 0, 20, 30, plant)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("before", nargs="?", type=Path, help="Корень карты до миграции")
    parser.add_argument("after", nargs="?", type=Path, help="Корень карты после миграции")
    parser.add_argument("--self-test", action="store_true", help="Проверить декодер на повреждённых блоках")
    args = parser.parse_args()
    if args.self_test:
        result = unittest.main(argv=[__file__], exit=False).result
        if not result.wasSuccessful():
            raise SystemExit(1)
    elif args.before and args.after:
        check(args.before, args.after)
    else:
        parser.error("Укажите оба корня карты или --self-test.")

"""Создать воспроизводимые файлы проверки на основе карты аудита №001."""

import argparse
import hashlib
import json
import struct
import subprocess
import zlib
from pathlib import Path


from world_generation import FOLIAGE_FILE, GEOMETRY_FILE, LAYER_FILES, resolve_world


ROOT = Path(__file__).resolve().parents[1]
BASE = "b7304d0be8e8bd6fe9252c5d1ba57b8fd573af9e"
WORLD_FILES = (
    "build.bin", "ground.bin", "height.bin", "plants.bin",
    "town_items.json", "town.foxtown", "world.json", "zone.bin",
)


def original(name):
    return subprocess.check_output(
        ["git", "show", f"{BASE}:Assets/StreamingAssets/World/{name}"], cwd=ROOT
    )


def as_json(document):
    return (json.dumps(document, ensure_ascii=False, indent=2) + "\n").encode("utf-8")


def write_saves(root, town):
    save = json.loads(town.decode("utf-8-sig"))
    target, owner = (next(fox for fox in save["foxes"] if fox["name"] == name)
                     for name in ("Рыжик", "Шишка"))
    target["nameOverrides"] = ["Рыжи", "", "", "", ""]
    want = {"id": "talk", "arg": target["name"], "targetFoxId": target["id"],
            "text": "Поговорить с Рыжиком", "points": 120}
    owner["wants"] = [old for old in owner["wants"] if old["id"] != "talk"] + [want]
    save.update(slotName="Фикстура сохранения", savedAt="2026-12-13T00:00:00Z",
                selected=target["name"], selectedId=target["id"], autonomy=False,
                camera={"captured": True, "target": {"x": 14.0, "y": 2.0, "z": 8.0},
                        "yaw": 123.0, "pitch": 37.0, "distance": 11.0})
    (root / "current.json").write_bytes(as_json(save))

    del want["targetFoxId"]
    want["text"] = "Поболтать: Рыжик"
    del save["camera"]
    (root / "legacy-fields.json").write_bytes(as_json(save))
    (root / "truncated.json").write_bytes(b'{"version":12,"foxes":[')


def write_maps(root, files, legacy):
    layers = {**LAYER_FILES, "geometry": GEOMETRY_FILE}
    document = json.loads(files["world.json"].decode("utf-8-sig"))
    if document["version"] >= 16:
        layers["foliage"] = FOLIAGE_FILE
    if document["version"] >= 17:
        layers["townGeometry"] = "town_geometry.bin"

    def manifest(members, document):
        document["sha256"] = {
            key: hashlib.sha256(members[name]).hexdigest()
            for key, name in layers.items()
        }
        members["world.json"] = as_json(document)
        return members

    def change_file(name, transform, update_checksum):
        members = complete.copy()
        members[name] = transform(members[name])
        return manifest(members, document.copy()) if update_checksum else members

    def change_manifest(**fields):
        return manifest(complete.copy(), {**document, **fields})

    def deflate(data):
        compressor = zlib.compressobj(wbits=-15)
        return compressor.compress(data) + compressor.flush()

    if document["version"] not in (7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17):
        raise ValueError("Для фикстур требуется опубликованная карта формата 7–17.")
    complete = manifest(files.copy(), document)
    no_trees = json.loads(files["town.foxtown"].decode("utf-8-sig"))
    no_trees.update(trees=[], flowers=[])
    empty = manifest({**complete, "town.foxtown": as_json(no_trees)},
                     {**document, "valleyStreets": [], "valleyTrees": [],
                      "valleyFlowers": [], "valleyDecor": []})
    def broken_town_edges(data):
        magic, length, packed = struct.unpack_from("<3i", data)
        scene = json.loads(zlib.decompress(data[12:12 + packed], -15))
        scene["edges"].pop()
        raw = as_json(scene)
        compressed = deflate(raw)
        return struct.pack("<3i", magic, len(raw), len(compressed)) + compressed + data[12 + packed:]

    cases = {
        "complete": (f"Полный комплект с запечёнными постройками и манифестом формата {document['version']}", complete),
        "missing-manifest": ("Отсутствует world.json", {k: v for k, v in complete.items() if k != "world.json"}),
        "missing-binary": ("Отсутствует zone.bin", {k: v for k, v in complete.items() if k != "zone.bin"}),
        "truncated-height": ("Первые 32 байта height.bin",
                             change_file("height.bin", lambda b: b[:32], update_checksum=False)),
        "corrupt-ground": ("Кусок земли со сломанным потоком сжатия и корректным SHA-256",
                           change_file("ground.bin", corrupt_ground, update_checksum=True)),
        "wrong-grid-size": ("Распакованный zone.bin длиннее на один байт при корректном SHA-256",
                            change_file("zone.bin", lambda b: deflate(zlib.decompress(b, -15) + b"\0"),
                                        update_checksum=True)),
        "legacy-format": ("Совместимый по размерам комплект формата 4", legacy),
        "bad-dimensions": ("Неверная ширина острова", change_manifest(w=document["w"] - 1)),
        "missing-layer": ("Отсутствует обязательный список улиц долины",
                          manifest(complete.copy(), {k: v for k, v in document.items() if k != "valleyStreets"})),
        "bad-reference": ("Рельсы ссылаются на несуществующую линию",
                          change_manifest(trams=[])),
        "missing-town-items": ("Отсутствует производный слой вещей",
                               {k: v for k, v in complete.items() if k != "town_items.json"}),
        "corrupt-town-items": ("Неверная ширина вещи при корректном SHA-256",
                               change_file("town_items.json", wrong_item_size, update_checksum=True)),
        "truncated-town-items": ("Нарушена контрольная сумма производного слоя",
                                  change_file("town_items.json", lambda b: b[:32], update_checksum=False)),
        "missing-geometry": ("Отсутствует слой запечённых построек",
                             {k: v for k, v in complete.items() if k != GEOMETRY_FILE}),
        "truncated-geometry": ("Нарушена контрольная сумма слоя геометрии",
                               change_file(GEOMETRY_FILE, lambda b: b[:-1], update_checksum=False)),
        "corrupt-geometry": ("Неизвестный материал первой модели при корректном SHA-256",
                             change_file(GEOMETRY_FILE, lambda b: b[:18] + b"\xff" + b[19:], update_checksum=True)),
        "corrupt-geometry-stream": ("Неверный Deflate первой модели при корректном SHA-256",
                                    change_file(GEOMETRY_FILE, lambda b: b[:64] + b"\x07" + b[65:], update_checksum=True)),
        "bad-polygon-mesh-size": ("Недопустимый размер полигонального меша при корректном SHA-256",
                                  change_file(GEOMETRY_FILE, lambda b: mutate_polygon(b, "size"), update_checksum=True)),
        "bad-polygon-mesh-checksum": ("Неверная внутренняя SHA-256 полигонального меша",
                                      change_file(GEOMETRY_FILE, lambda b: mutate_polygon(b, "checksum"), update_checksum=True)),
        "bad-polygon-mesh-index": ("Индекс за границами полигонального меша при корректных SHA-256",
                                    change_file(GEOMETRY_FILE, lambda b: mutate_polygon(b, "index"), update_checksum=True)),
        "bad-component-quaternion": ("Ненормированный кватернион компонента",
                                     change_manifest(sites=mutate_components(document, "quaternion"))),
        "bad-component-parent-part": ("Родитель компонента принадлежит другой части модели",
                                      change_manifest(sites=mutate_components(document, "parent"))),
        "bad-model-child-fraction": ("Индекс дочерней части модели должен быть целым числом",
                                      change_manifest(sites=mutate_components(document, "fraction"))),
        "bad-model-child-multiple-parent": ("У части модели больше одного родителя",
                                             change_manifest(sites=mutate_components(document, "multiple"))),
        "bad-model-child-cycle": ("Циклическая связь дочерних частей модели",
                                  change_manifest(sites=mutate_components(document, "cycle"))),
        "bad-geometry-reference": ("Повторная ссылка на модель при корректном манифесте",
                                   change_manifest(sites=wrong_geometry_reference(document))),
        "house-recipe": (f"Рецепт обычного дома в карте формата {document['version']}",
                         change_manifest(sites=wrong_geometry_reference(document, recipe=True))),
        "bad-manifest-hash": ("Манифест изменён после публикации", complete),
        "missing-pointer": ("Отсутствует указатель", complete),
        "bad-pointer": ("Указатель содержит недопустимое имя каталога", complete),
        "missing-generation": ("Указатель ведёт в отсутствующий каталог", complete),
        "empty-layers": ("Улицы, деревья, цветы и лесные украшения долины намеренно пусты", empty),
    }
    if document["version"] >= 16:
        cases.update({
            "missing-foliage": ("Отсутствует слой сеток растений", {k: v for k, v in complete.items() if k != FOLIAGE_FILE}),
            "truncated-foliage": ("Нарушена контрольная сумма сеток растений",
                                  change_file(FOLIAGE_FILE, lambda b: b[:-1], update_checksum=False)),
            "corrupt-foliage": ("Неверная сигнатура сеток растений при корректном SHA-256",
                                change_file(FOLIAGE_FILE, lambda b: b"BAD!" + b[4:], update_checksum=True)),
            "bad-foliage-plant-binding": ("Сетки привязаны к другому набору растений",
                                          change_file(FOLIAGE_FILE, lambda b: flip_byte(b, 24), update_checksum=True)),
            "bad-foliage-mesh-checksum": ("Неверная внутренняя SHA-256 первой сетки",
                                          change_file(FOLIAGE_FILE, lambda b: flip_byte(b, 80), update_checksum=True)),
            "changed-plants": ("Изменено положение растения без обновления сеток",
                               change_file("plants.bin", move_first_plant, update_checksum=True)),
        })
    if document["version"] >= 17:
        cases["missing-town-geometry"] = ("Отсутствует геометрия домов",
            {k: v for k, v in complete.items() if k != "town_geometry.bin"})
        cases["truncated-town-geometry"] = ("Обрезана геометрия домов",
            change_file("town_geometry.bin", lambda b: b[:32], update_checksum=False))
        cases["bad-town-geometry-signature"] = ("Неверная сигнатура геометрии домов",
            change_file("town_geometry.bin", lambda b: b"BAD!" + b[4:], update_checksum=True))
        cases["bad-town-edges"] = ("Пропущено ребро при корректных контрольных суммах",
                                   change_file("town_geometry.bin", broken_town_edges, update_checksum=True))
    for case, (_, members) in cases.items():
        folder = root / case
        generation = hashlib.sha256(members.get("world.json", complete["world.json"])).hexdigest()
        directory = folder / "generations" / generation
        directory.mkdir(parents=True)
        for name, data in members.items():
            if case == "bad-manifest-hash" and name == "world.json":
                data += b" "
            (directory / name).write_bytes(data)
        if case != "missing-pointer":
            pointer = {"bad-pointer": "../other", "missing-generation": "0" * 64}.get(case, generation)
            (folder / "active.txt").write_bytes((pointer + "\n").encode("ascii"))
    return {f"maps/{case}": desc for case, (desc, _) in cases.items()}


def flip_byte(data, offset):
    result = bytearray(data)
    result[offset] ^= 0x80
    return bytes(result)


def move_first_plant(data):
    raw = bytearray(zlib.decompress(data, -15))
    tile_count, = struct.unpack_from("<i", raw)
    offset = 4
    for _ in range(tile_count):
        count, = struct.unpack_from("<i", raw, offset)
        offset += 4
        if count:
            x, = struct.unpack_from("<H", raw, offset)
            struct.pack_into("<H", raw, offset, x ^ 1)
            return zlib.compress(raw, wbits=-15)
    raise ValueError("В карте нет растений для проверки привязки.")


def wrong_item_size(data):
    items = json.loads(data)
    items[0]["w"] += 1
    return as_json(items)


def wrong_geometry_reference(document, recipe=False):
    sites = json.loads(as_json(document["sites"]))
    house = next(obj for site in sites for obj in site["objs"] if obj["k"] == "BakedHouse")
    if recipe:
        house.update(k="House", f=[0, 0, 0], i=[0, 0, 0])
    else:
        house["i"][0] += 1
    return sites


def mutate_polygon(data, kind):
    result = bytearray(data)
    _, version, _, voxel_count = struct.unpack_from("<4sHHi", result)
    if version < 2:
        raise ValueError("Проверка полигонального меша требует geometry.bin v2.")
    offset = 12
    part = struct.Struct("<3H2B8fiHHi")
    for _ in range(voxel_count):
        packed, = struct.unpack_from("<i", result, offset + part.size - 4)
        offset += part.size + packed
    mesh_count, = struct.unpack_from("<i", result, offset)
    offset += 4
    for _ in range(mesh_count):
        mesh_start = offset
        vertices, indices, raw_size, packed_size = struct.unpack_from("<4i", result, offset)
        if kind == "size":
            if vertices == 0:
                offset += 48 + packed_size
                continue
            struct.pack_into("<i", result, offset, vertices + 1)
            return bytes(result)
        digest_start, packed_start = offset + 16, offset + 48
        packed = bytes(result[packed_start:packed_start + packed_size])
        if kind == "checksum":
            if vertices == 0:
                offset += 48 + packed_size
                continue
            result[digest_start] ^= 0x80
            return bytes(result)
        raw = bytearray(zlib.decompress(packed, -15))
        index_start = vertices * 28
        current, = struct.unpack_from("<i", raw, index_start)
        struct.pack_into("<i", raw, index_start, vertices)
        compressed = deflate(bytes(raw))
        digest = hashlib.sha256(raw).digest()
        record = bytearray(struct.pack("<4i", vertices, indices, raw_size, len(compressed)) + digest + compressed)
        result[mesh_start:mesh_start + 48 + packed_size] = record
        return bytes(result)
    raise ValueError("Не найден полигональный меш для фикстуры.")


def mutate_components(document, kind):
    sites = json.loads(as_json(document["sites"]))
    if kind == "quaternion":
        target = next(obj for site in sites for obj in site["objs"] if obj["k"] == "BakedModel" and obj.get("components"))
        target["components"][0]["r"] = [0, 0, 0, 0]
        return sites
    if kind in {"fraction", "multiple", "cycle"}:
        target = next(obj for site in sites for obj in site["objs"]
                      if obj["k"] == "BakedModel" and len(obj["i"]) >= 3)
        if kind == "fraction":
            target["components"] = [{"kind": "ModelChild", "part": 0, "parent": -2,
                "p": [0, 0, 0], "r": [0, 0, 0, 1], "v": [1.5], "type": 0}]
        elif kind == "multiple":
            target["components"] = [{"kind": "ModelChild", "part": 0, "parent": -2,
                "p": [0, 0, 0], "r": [0, 0, 0, 1], "v": [1], "type": 0},
                {"kind": "ModelChild", "part": 0, "parent": -2,
                "p": [0, 0, 0], "r": [0, 0, 0, 1], "v": [1], "type": 0}]
        else:
            target["components"] = [{"kind": "ModelChild", "part": 0, "parent": -2,
                "p": [0, 0, 0], "r": [0, 0, 0, 1], "v": [1], "type": 0},
                {"kind": "ModelChild", "part": 1, "parent": -2,
                "p": [0, 0, 0], "r": [0, 0, 0, 1], "v": [0], "type": 0}]
        return sites
    target = next(obj for site in sites for obj in site["objs"]
                  if obj["k"] == "BakedModel" and len(obj["i"]) >= 3)
    target["components"] = [
        {"kind": "Light", "part": 0, "parent": -2, "p": [0, 0, 0], "r": [0, 0, 0, 1],
         "v": [5, 1, 0, 1, 1, 1], "type": 2},
        {"kind": "Turn", "part": 1, "parent": 0, "p": [0, 0, 0], "r": [0, 0, 0, 1],
         "v": [36], "type": 0},
    ]
    return sites


def deflate(data):
    compressor = zlib.compressobj(wbits=-15)
    return compressor.compress(data) + compressor.flush()


def corrupt_ground(data):
    # Первый байт первого куска. BTYPE=3 зарезервирован в формате Deflate.
    count = int.from_bytes(data[:4], "little")
    start = 4 + 4 * (count + 1)
    return data[:start] + b"\x07" + data[start + 1:]


def generate(output, world):
    directory = resolve_world(world)
    files = {name: (directory / name).read_bytes() for name in (*WORLD_FILES, GEOMETRY_FILE)}
    if json.loads(files["world.json"])["version"] >= 16:
        files[FOLIAGE_FILE] = (directory / FOLIAGE_FILE).read_bytes()
    if json.loads(files["world.json"])["version"] >= 17:
        files["town_geometry.bin"] = (directory / "town_geometry.bin").read_bytes()
    legacy_source = subprocess.check_output(
        ["git", "show", "bef1de1:Assets/StreamingAssets/World/active.txt"], cwd=ROOT
    ).decode("ascii").strip()
    legacy = {name: subprocess.check_output(
        ["git", "show", f"bef1de1:Assets/StreamingAssets/World/generations/{legacy_source}/{name}"], cwd=ROOT
    ) for name in WORLD_FILES}
    output.mkdir(parents=True)
    saves = output / "saves"
    saves.mkdir()
    write_saves(saves, original("town.foxtown"))
    map_cases = write_maps(output / "maps", files, legacy)
    manifest = {
        "sourceCommit": BASE,
        "sourceGeneration": directory.name,
        "cases": {
            "saves/current.json": "Ручной падеж, желание с ID адресата, сохранённый ракурс",
            "saves/legacy-fields.json": "Желание только с именем, ракурс отсутствует",
            "saves/truncated.json": "Оборванный JSON",
            **map_cases,
        },
        "sha256": {file.relative_to(output).as_posix(): hashlib.sha256(file.read_bytes()).hexdigest()
                   for file in sorted(output.rglob("*")) if file.is_file()},
    }
    (output / "fixtures.json").write_bytes(as_json(manifest))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="Новая папка для фикстур")
    parser.add_argument("--world", type=Path, default=ROOT / "Assets/StreamingAssets/World")
    args = parser.parse_args()
    generate(args.output, args.world)

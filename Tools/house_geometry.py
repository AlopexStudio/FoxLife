"""Просмотр запечённых воксельных моделей из опубликованной карты FoxLife."""

import argparse
import hashlib
import json
import math
import struct
import zlib
from pathlib import Path

from world_generation import GEOMETRY_FILE, resolve_world, requires_baked_valley, valley_baked_transform


HEADER = struct.Struct("<4sHHi")
PART = struct.Struct("<3H2B8fiHHi")


def models(directory):
    manifest = json.loads((directory / "world.json").read_bytes())
    if manifest["version"] not in (5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17):
        raise ValueError("Для просмотра нужна карта формата 5–17.")
    names = []
    mesh_refs = []
    for site, record in enumerate(manifest["sites"]):
        for i, obj in enumerate(record["objs"]):
            components = obj.get("components") or []
            if not isinstance(components, list):
                raise ValueError(f"Неверные функциональные компоненты в месте {site}.")
            for ci, component in enumerate(components):
                kind = component.get("kind")
                values = component.get("v")
                expected = {"BridgeMark": 2, "Light": 6, "Turn": 1, "Bob": 4,
                            "ModelChild": 1, "Grid": 0, "Spinner": 1}.get(kind)
                if (expected is None or not isinstance(values, list) or len(values) != expected or
                    not isinstance(component.get("part"), int) or component["part"] < 0 or
                    not isinstance(component.get("parent"), int) or
                    component["parent"] not in (-1, -2) and not 0 <= component["parent"] < ci or
                    len(component.get("p", [])) != 3 or len(component.get("r", [])) != 4 or
                    not all(math.isfinite(x) for x in component["p"] + component["r"] + values)):
                    raise ValueError(f"Неверное описание компонента {kind!r} в месте {site}.")
                if abs(sum(value * value for value in component["r"]) - 1) >= 0.001:
                    raise ValueError(f"Ненормированный кватернион компонента в месте {site}.")
                if component["parent"] >= 0 and components[component["parent"]].get("part") != component["part"]:
                    raise ValueError(f"Родитель компонента принадлежит другой части в месте {site}.")
                if kind == "Turn" and (component["parent"] < 0 or
                    components[component["parent"]].get("kind") != "Light" or
                    components[component["parent"]].get("type") != 2):
                    raise ValueError(f"Turn не привязан к точечному свету в месте {site}.")
                if kind == "Grid" and (obj["k"] != "BakedComposite" or component["parent"] != -2 or
                    values or len(obj.get("i", [])) < 3 or component["part"] >= obj["i"][2]):
                    raise ValueError(f"Неверная индексная сетка в месте {site}.")
                if kind == "Spinner" and (obj["k"] != "BakedComposite" or component["parent"] < 0 or
                    components[component["parent"]].get("kind") != "Grid" or
                    components[component["parent"]].get("part") != component["part"] or values[0] == 0):
                    raise ValueError(f"Неверное вращение сетки в месте {site}.")
                if kind == "Light" and (component.get("type") not in (0, 2) or values[0] <= 0 or
                    component["type"] == 0 and not 0 < values[2] <= 179):
                    raise ValueError(f"Неверные параметры света в месте {site}.")
                if kind == "BridgeMark" and min(values) <= 0:
                    raise ValueError(f"Неверные размеры моста в месте {site}.")
                if kind == "Bob" and min(values[:3]) < 0:
                    raise ValueError(f"Неверные параметры покачивания в месте {site}.")
                if kind == "Bob" and component["parent"] not in (-1, -2):
                    raise ValueError(f"Неверный родитель Bob в месте {site}.")
                if kind == "ModelChild" and (component["parent"] != -2 or values[0] != int(values[0]) or
                    values[0] < 0 or values[0] == component["part"]):
                    raise ValueError(f"Неверная дочерняя часть модели в месте {site}.")
            if obj["k"] == "House":
                raise ValueError(f"Место {site} содержит рецепт дома.")
            if obj["k"] == "BakedHouse":
                first, count = obj["i"]
                if count not in (1, 2):
                    raise ValueError(f"Неверное число частей дома в месте {site}.")
                parts = ["дом"] * count
            elif obj["k"] == "BakedModel":
                first, *indices = obj["i"]
                strings = manifest["strings"]
                if manifest["version"] < 6 or not indices or any(
                    index < 0 or index >= len(strings) or not strings[index] for index in indices
                ):
                    raise ValueError(f"Неверные имена частей в месте {site}.")
                parts = [strings[index] for index in indices]
            elif obj["k"] == "BakedComposite":
                if (manifest["version"] < 13 or len(obj.get("i", [])) < 3 or obj["i"][1] < 0 or
                    obj["i"][2] <= 0 or len(obj["i"]) != 3 + obj["i"][2] + obj["i"][1]):
                    raise ValueError(f"Неверная запись составной постройки в месте {site}.")
                first, voxel_count, grid_count = obj["i"][:3]
                indices = obj["i"][3 + grid_count:]
                strings = manifest["strings"]
                if (voxel_count < 0 or grid_count <= 0 or voxel_count != len(indices) or
                    any(index < 0 or index >= len(strings) or not strings[index] for index in indices) or
                    len(obj.get("f", [])) != 7 or len(obj.get("styles", [])) == 0 or
                    len(obj.get("patterns", [])) != len(obj["styles"]) or
                    len(obj.get("styleData", [])) != 10 * len(obj["styles"])):
                    raise ValueError(f"Неверные части или стиль составной постройки в месте {site}.")
                grid_components = [c for c in components if c["kind"] == "Grid"]
                if sorted(c["part"] for c in grid_components) != list(range(grid_count)):
                    raise ValueError(f"Составной объект не описывает все индексные сетки в месте {site}.")
                if any(c["kind"] == "Light" and c["part"] >= voxel_count for c in components):
                    raise ValueError(f"Свет ссылается на отсутствующую Vox-модель в месте {site}.")
                parts = [strings[index] for index in indices]
            elif obj["k"] == "BakedRail":
                if (manifest["version"] < 9 or len(obj["i"]) < 3 or len(obj["i"]) != 3 + obj["i"][2] or
                    obj["i"][0] < 0 or obj["i"][1] < 0 or obj["i"][2] < 0 or
                    any(index < 0 or index >= len(manifest["strings"]) or not manifest["strings"][index]
                        for index in obj["i"][3:]) or obj.get("components")):
                    raise ValueError(f"Неверная запись полигональных рельсов в месте {site}.")
                mesh_refs.append(obj["i"][0])
                first, count = obj["i"][1:3]
                if first != len(names):
                    raise ValueError(f"Неверная ссылка на порталы в месте {site}.")
                parts = [manifest["strings"][index] for index in obj["i"][3:]]
                names.extend((site, i, part, name) for part, name in enumerate(parts))
                continue
            else:
                continue
            if first != len(names):
                raise ValueError(f"Неверная ссылка в месте {site}.")
            if obj["k"] == "BakedModel" and any(c["part"] >= len(parts) for c in (obj.get("components") or [])):
                raise ValueError(f"Компонент ссылается на отсутствующую часть модели в месте {site}.")
            if obj["k"] == "BakedModel" and any(c["kind"] == "ModelChild" and c["v"][0] >= len(parts)
                                                   for c in (obj.get("components") or [])):
                raise ValueError(f"Дочерняя часть выходит за пределы модели в месте {site}.")
            if obj["k"] == "BakedModel":
                parents = {}
                for component in obj.get("components") or []:
                    if component["kind"] != "ModelChild":
                        continue
                    child = component["v"][0]
                    if child in parents:
                        raise ValueError(f"У части {child} больше одного родителя в месте {site}.")
                    parents[child] = component["part"]
                for child in parents:
                    seen = set()
                    part = child
                    while part in parents:
                        if part in seen:
                            raise ValueError(f"Циклическая связь дочерних частей в месте {site}.")
                        seen.add(part)
                        part = parents[part]
            names.extend((site, i, part, name) for part, name in enumerate(parts))

    data = (directory / GEOMETRY_FILE).read_bytes()
    magic, version, reserved, count = HEADER.unpack_from(data)
    if (magic, version, reserved, count) not in tuple((b"FVOX", v, 0, len(names)) for v in (1, 2, 3)):
        raise ValueError("Неверный заголовок слоя геометрии.")
    offset = HEADER.size
    for site, obj, part, name in names:
        nx, ny, nz, material, flags, size, mx, my, mz, px, py, pz, yaw, filled, palette, reserved, packed = (
            PART.unpack_from(data, offset)
        )
        offset += PART.size
        cells = nx * ny * nz
        if not (0 < cells <= 1024**2 and 0 < filled <= cells and palette <= filled and
                material == 1 and flags <= 15 and not reserved and
                all(map(math.isfinite, (mx, my, mz, px, py, pz))) and 0 < size <= 2 and
                abs(yaw) <= 720 and 0 < packed <= len(data) - offset):
            raise ValueError(f"Неверный заголовок модели в месте {site}.")
        mask_size = (cells + 7) // 8
        width = (1 if palette <= 256 else 2) if palette else 4
        expected = mask_size + palette * 4 + filled * width
        decoder = zlib.decompressobj(wbits=-15)
        raw = decoder.decompress(data[offset:offset + packed], expected + 1)
        offset += packed
        if len(raw) != expected or not decoder.eof or decoder.unused_data:
            raise ValueError(f"Неверный поток Deflate в месте {site}.")
        mask = raw[:mask_size]
        if sum(b.bit_count() for b in mask) != filled or (cells % 8 and mask[-1] >> (cells % 8)):
            raise ValueError(f"Неверная маска заполненности в месте {site}.")
        colors = raw[mask_size + 4 * palette:]
        rgba = raw[mask_size:mask_size + 4 * palette]
        if palette:
            indices = (index[0] for index in struct.iter_unpack("<B" if width == 1 else "<H", colors))
            decoded = bytearray()
            for index in indices:
                if index >= palette:
                    raise ValueError(f"Цвет за пределами палитры в месте {site}.")
                decoded.extend(rgba[index * 4:index * 4 + 4])
            colors = decoded
        yield {
            "site": site, "object": obj, "part": part, "name": name, "shape": (nx, ny, nz), "voxel_m": size,
            "local_min": (mx, my, mz), "position": (px, py, pz), "yaw": yaw,
            "shadows": bool(flags & 1), "depth_bias": (flags >> 1) / 4,
            "palette": palette, "packed": packed, "filled": filled,
        }, mask, colors
    if version >= 2:
        if len(data) - offset < 4:
            raise ValueError("Не указан размер слоя полигональных мешей.")
        mesh_count, = struct.unpack_from("<i", data, offset)
        offset += 4
        if mesh_count != sum(obj["k"] == "BakedRail" for site in manifest["sites"] for obj in site["objs"]):
            raise ValueError("Число полигональных мешей не совпадает с манифестом.")
        if mesh_refs != list(range(mesh_count)):
            raise ValueError("Ссылки на полигональные меши идут не по порядку.")
        for mesh_index in range(mesh_count):
            if len(data) - offset < 48:
                raise ValueError("Оборван заголовок полигонального меша.")
            vertices, indices, raw_size, packed_size = struct.unpack_from("<4i", data, offset)
            offset += 16
            digest = data[offset:offset + 32]
            offset += 32
            if not (0 <= vertices <= 1_000_000 and 0 <= indices <= 6_000_000 and indices % 3 == 0 and
                    ((vertices == 0 and indices == 0) or (vertices > 0 and indices > 0)) and
                    raw_size == vertices * 28 + indices * 4 and
                    ((raw_size == 0 and packed_size == 0) or packed_size > 0) and packed_size <= len(data) - offset):
                raise ValueError(f"Неверный размер полигонального меша {mesh_index}.")
            decoder = zlib.decompressobj(wbits=-15) if packed_size else None
            raw = decoder.decompress(data[offset:offset + packed_size], raw_size + 1) if decoder else b""
            offset += packed_size
            if len(raw) != raw_size or decoder and (not decoder.eof or decoder.unused_data) or hashlib.sha256(raw).digest() != digest:
                raise ValueError(f"Неверная контрольная сумма полигонального меша {mesh_index}.")
            for x, y, z, nx, ny, nz, *_rgba in struct.iter_unpack("<6f4B", raw[:vertices * 28]):
                if not all(map(math.isfinite, (x, y, z, nx, ny, nz))) or abs(nx * nx + ny * ny + nz * nz - 1) >= 0.002:
                    raise ValueError(f"Неверная вершина или нормаль в полигональном меше {mesh_index}.")
            mesh_indices = raw[vertices * 28:]
            if any(index < 0 or index >= vertices for (index,) in struct.iter_unpack("<i", mesh_indices)):
                raise ValueError(f"Индекс за границами полигонального меша {mesh_index}.")
    if version >= 3:
        if len(data) - offset < 4:
            raise ValueError("Не указан размер слоя редактируемых сеток.")
        grid_count, = struct.unpack_from("<i", data, offset)
        offset += 4
        editable = []
        ids = {}
        def add_editable(si, oi, obj, slot):
            styles = obj.get("styles") or []
            patterns = obj.get("patterns") or []
            strings = manifest["strings"]
            if (not styles or len(styles) > 255 or len(patterns) != len(styles) or
                len(obj.get("styleData") or []) != len(styles) * 10 or
                any(not 0 <= i < len(strings) or not strings[i] for i in styles)):
                raise ValueError(f"Неверные стили объекта {si}/{oi}.")
            if (not all(isinstance(p, int) and 0 <= p < 25 for p in patterns) or
                not all(math.isfinite(v) for v in obj["styleData"]) or
                any(not isinstance(i, int) or not 0 <= i < len(styles) for i in obj.get("lanternParts") or [])):
                raise ValueError(f"Неверные параметры стилей объекта {si}/{oi}.")
            if obj["k"] == "BakedEditable":
                if (len(obj.get("i") or []) != 1 or len(obj.get("f") or []) != 4 or
                    not all(math.isfinite(v) for v in obj["f"])):
                    raise ValueError(f"Неверная ссылка или положение объекта {si}/{oi}.")
                for c in obj.get("components") or []:
                    v, p, q = c.get("v") or [], c.get("p") or [], c.get("r") or []
                    if (c.get("kind") != "Light" or not 0 <= c.get("part", -1) < len(styles) or
                        c.get("parent") != -2 or c.get("type") not in (0, 2) or len(v) != 6 or
                        len(p) != 3 or len(q) != 4 or not all(math.isfinite(x) for x in v + p + q) or
                        abs(sum(x*x for x in q) - 1) >= 0.001 or v[0] <= 0 or v[1] < 0):
                        raise ValueError(f"Неверный свет объекта {si}/{oi}.")
            if manifest["version"] >= 14:
                identity, parts = obj.get("id"), obj.get("partIds") or []
                owner = (si, oi)
                if (not identity or identity in ids and ids[identity] != owner or len(parts) != len(styles) or
                    not all(parts) or len(set(parts)) != len(parts)):
                    raise ValueError(f"Неверные идентификаторы объекта {si}/{oi}.")
                ids[identity] = owner
            index = obj["i"][0] if obj["k"] == "BakedEditable" else obj["i"][3 + slot]
            editable.append((si, oi, obj, slot, index))
        for si, site in enumerate(manifest["sites"]):
            for oi, obj in enumerate(site["objs"]):
                if obj["k"] == "BakedEditable":
                    add_editable(si, oi, obj, 0)
                elif obj["k"] == "BakedComposite":
                    for slot in range(obj["i"][2]):
                        add_editable(si, oi, obj, slot)
        for pi, prop in enumerate(manifest["valleyProps"]):
            obj = prop.get("baked") or {}
            if requires_baked_valley(prop["k"], manifest["version"]):
                expected = valley_baked_transform(prop)
                actual = obj.get("f") or []
                if (obj.get("k") != "BakedEditable" or len(actual) != 4 or
                    not all(math.isfinite(a) and abs(a - b) < 0.0001 for a, b in zip(actual, expected))):
                    raise ValueError(f"Неверная геометрия украшения долины {pi}.")
                add_editable("долина", pi, obj, 0)
            elif obj.get("k"):
                raise ValueError(f"Лишняя геометрия украшения долины {pi}.")
        if manifest["version"] < 14 and [row[4] for row in editable] != list(range(grid_count)):
            raise ValueError("Неверная последовательность ссылок на сетки.")
        if {row[4] for row in editable} != set(range(grid_count)):
            raise ValueError("Неверные ссылки на общие редактируемые сетки.")
        grids = []
        for grid_index in range(grid_count):
            if len(data) - offset < 36:
                raise ValueError("Оборван заголовок редактируемой сетки.")
            nx, ny, nz, size, ox, oy, oz, raw_size, packed_size = struct.unpack_from("<3if3f2i", data, offset)
            offset += 36
            cells = nx * ny * nz
            if (not (0 < nx and 0 < ny and 0 < nz and cells <= 6_000_000 and raw_size == cells and
                    math.isfinite(size) and 0 < size <= 1 and all(map(math.isfinite, (ox, oy, oz))) and
                    packed_size > 0 and packed_size <= len(data) - offset)):
                raise ValueError(f"Неверная сетка {grid_index}.")
            decoder = zlib.decompressobj(wbits=-15)
            raw = decoder.decompress(data[offset:offset + packed_size], raw_size + 1)
            offset += packed_size
            if len(raw) != raw_size or not decoder.eof or decoder.unused_data:
                raise ValueError(f"Повреждённая сетка {grid_index}.")
            grids.append(((nx, ny, nz, size, ox, oy, oz), raw))
        grid_summary = []
        for si, oi, obj, slot, index in editable:
            shape, raw = grids[index]
            if any(v > len(obj["styles"]) for v in raw):
                raise ValueError(f"Сетка ссылается на отсутствующую часть объекта {si}/{oi}.")
            grid_summary.append({"site": si, "object": oi, "slot": slot, "name": obj["displayName"],
                                 "shape": shape[:3], "voxel_m": shape[3], "origin": shape[4:],
                                 "filled": len(raw) - raw.count(0), "parts": len(obj["styles"])})
        print(f"Редактируемые сетки: {grid_count}; ссылок {len(editable)}.")
        for model in grid_summary:
            print(f"  место {model['site']} объект {model['object']} сетка {model['slot']}: {model['name']}, "
                  f"{model['shape']} × {model['voxel_m']:g} м, "
                  f"{model['filled']:,} клеток, частей {model['parts']}")
    if offset != len(data):
        raise ValueError("Лишние байты в слое геометрии.")


def projections(output, model, mask, colors, scale):
    from PIL import Image

    nx, ny, nz = model["shape"]
    front, side, top = (Image.new("RGB", dims, "#262635")
                        for dims in ((nx, ny), (nz, ny), (nx, nz)))
    glow = [Image.new("L", image.size) for image in (front, side, top)]
    front_depth = [nz] * (nx * ny)
    color_at = 0
    # Обход: X быстрее Z, Z быстрее Y. Справа ближе +X, сверху ближе +Y.
    for i in range(nx * ny * nz):
        if not mask[i >> 3] & (1 << (i & 7)):
            continue
        x, y, z = i % nx, i // (nx * nz), i // nx % nz
        r, g, b, a = colors[color_at:color_at + 4]
        color_at += 4
        row = ny - 1 - y
        if z < front_depth[x + nx * y]:
            front_depth[x + nx * y] = z
            front.putpixel((x, row), (r, g, b))
            glow[0].putpixel((x, row), 255 - a)
        for image, light, pixel in ((side, glow[1], (z, row)), (top, glow[2], (x, z))):
            image.putpixel(pixel, (r, g, b))
            light.putpixel(pixel, 255 - a)
    output.mkdir(parents=True, exist_ok=True)
    prefix = f"{model['site']:04d}-{model['object']:02d}-{model['part']}"
    for name, image, light in zip(("front", "right", "top"), (front, side, top), glow):
        for suffix, view in (("", image), ("-glow", light)):
            view.resize((view.width * scale, view.height * scale), Image.Resampling.NEAREST).save(
                output / f"{prefix}-{name}{suffix}.png"
            )
    (output / f"{prefix}.json").write_text(json.dumps(model, indent=2) + "\n", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("world", type=Path, help="Папка карты с active.txt")
    parser.add_argument("--site", type=int, help="Номер места для проекций")
    parser.add_argument("--output", type=Path, default=Path("house-projections"))
    parser.add_argument("--scale", type=int, choices=range(1, 13), default=6)
    args = parser.parse_args()
    try:
        directory = resolve_world(args.world)
        manifest = json.loads((directory / "world.json").read_bytes())
        sites = set()
        parts = filled = glowing = indexed = raw_dense = 0
        for model, mask, colors in models(directory):
            sites.add(model["site"])
            parts += 1
            filled += model["filled"]
            glowing += sum(a < 255 for a in colors[3::4])
            indexed += bool(model["palette"])
            raw_dense += 5 * math.prod(model["shape"])
            if args.site == model["site"]:
                projections(args.output, model, mask, colors, args.scale)
        if args.site is not None and args.site not in sites:
            parser.error(f"Место {args.site} не содержит запечённых моделей.")
        size = (directory / GEOMETRY_FILE).stat().st_size
        print(f"Мест с готовой геометрией: {len(sites)}. Vox-моделей: {parts}, с палитрой: {indexed}. "
              f"Занятых клеток: {filled}, светящихся: {glowing}. Слой: {size} Б. "
              f"Плотные массивы Vox: {raw_dense} Б без заголовков. "
              f"Полигональных рельсовых мешей: {sum(obj['k'] == 'BakedRail' for site in manifest['sites'] for obj in site['objs'])}.")
    except (OSError, ValueError, struct.error, zlib.error) as error:
        parser.exit(1, f"Ошибка формата: {error}\n")


if __name__ == "__main__":
    main()

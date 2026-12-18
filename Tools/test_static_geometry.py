"""Проверка миграций запечённой геометрии, включая формат 15 → 16."""

import argparse
from collections import Counter, defaultdict
import copy
import hashlib
import json
import math
from pathlib import Path
import struct
import subprocess
import shutil
import zlib

from house_geometry import models
from house_geometry import HEADER as GEOMETRY_HEADER, PART as PART_HEADER
from world_generation import FOLIAGE_FILE, GEOMETRY_FILE, LAYER_FILES, resolve_world, VALLEY_BAKED_14, VALLEY_BAKED_15, valley_baked_transform


STATIC_057 = frozenset("""
    ClockTower DomeHall Fountain Pier Boardwalk Barn HayBales GiantBlossom Gazebo
    Observatory Ruins TreeHouse RopeBridge MushroomHouse Burrow CaveArch
""".split())
STATIC_058 = {
    "Garden": 22, "Beehives": 9, "WoodPile": 8, "StoneCircle": 2,
    "Chapel": 1, "WizardTower": 1, "Signpost": 54, "Stairs": 84,
    "TramStop": 8, "Spring": 6,
}


def read_manifest(directory):
    return json.loads((directory / "world.json").read_bytes())


def check(before, after):
    old_dir, new_dir = resolve_world(before), resolve_world(after)
    old, new = read_manifest(old_dir), read_manifest(new_dir)
    if (old["version"], new["version"]) == (5, 6):
        check_56(old_dir, new_dir, old, new)
    elif (old["version"], new["version"]) == (6, 7):
        check_67(old_dir, new_dir, old, new)
    elif (old["version"], new["version"]) == (7, 8):
        check_78(old_dir, new_dir, old, new)
    elif (old["version"], new["version"]) == (8, 9):
        check_89(old_dir, new_dir, old, new)
    elif (old["version"], new["version"]) == (9, 10):
        check_910(old_dir, new_dir, old, new)
    elif (old["version"], new["version"]) == (10, 11):
        check_1011(old_dir, new_dir, old, new)
    elif (old["version"], new["version"]) == (11, 12):
        check_1112(old_dir, new_dir, old, new)
    elif (old["version"], new["version"]) == (10, 12):
        check_1012(old_dir, new_dir, old, new)
    elif (old["version"], new["version"]) == (12, 12):
        check_1212(old_dir, new_dir, old, new)
    elif (old["version"], new["version"]) == (12, 13):
        check_1213(old_dir, new_dir, old, new)
    elif (old["version"], new["version"]) == (13, 14):
        check_1314(old_dir, new_dir, old, new)
    elif (old["version"], new["version"]) == (14, 15):
        check_1415(old_dir, new_dir, old, new)
    elif (old["version"], new["version"]) == (15, 16):
        check_1516(old_dir, new_dir, old, new)
    elif (old["version"], new["version"]) in ((15, 15), (16, 16)):
        check_1515(old_dir, new_dir, old, new)
    else:
        raise AssertionError(f"Неподдерживаемый переход форматов: {old['version']} → {new['version']}.")


def check_common(old, new):
    assert old.keys() == new.keys()
    for key in old.keys() - {"version", "sha256", "sites", "strings"}:
        assert old[key] == new[key], key
    assert {k: v for k, v in old["sha256"].items() if k != "geometry"} == {
        k: v for k, v in new["sha256"].items() if k != "geometry"
    }
    assert old["strings"] == new["strings"][:len(old["strings"])]
    assert len(old["sites"]) == len(new["sites"])
    for site, (a, b) in enumerate(zip(old["sites"], new["sites"])):
        assert {k: v for k, v in a.items() if k != "objs"} == {
            k: v for k, v in b.items() if k != "objs"
        }, site
        assert len(a["objs"]) == len(b["objs"]), site


def model_groups(directory):
    groups = defaultdict(list)
    for model, mask, colors in models(directory):
        groups[model["site"], model["object"]].append((model, mask, colors))
    return groups


def raw_parts(directory):
    data = (directory / GEOMETRY_FILE).read_bytes()
    _, version, _, count = GEOMETRY_HEADER.unpack_from(data)
    assert version in (1, 2, 3)
    offset, chunks = GEOMETRY_HEADER.size, []
    for _ in range(count):
        packed = PART_HEADER.unpack_from(data, offset)[-1]
        end = offset + PART_HEADER.size + packed
        chunks.append(data[offset:end])
        offset = end
    if version >= 2:
        mesh_count, = struct.unpack_from("<i", data, offset)
        offset += 4
        for _ in range(mesh_count):
            _, _, _, packed = struct.unpack_from("<4i", data, offset)
            offset += 48 + packed
    if version >= 3:
        grid_count, = struct.unpack_from("<i", data, offset)
        offset += 4
        for _ in range(grid_count):
            *_, packed = struct.unpack_from("<3if3f2i", data, offset)
            offset += 36 + packed
    assert offset == len(data)
    return chunks


def polygon_meshes(directory):
    data = (directory / GEOMETRY_FILE).read_bytes()
    _, version, _, count = GEOMETRY_HEADER.unpack_from(data)
    offset, chunks = GEOMETRY_HEADER.size, []
    for _ in range(count):
        packed = PART_HEADER.unpack_from(data, offset)[-1]
        end = offset + PART_HEADER.size + packed
        chunks.append(data[offset:end])
        offset = end
    if version == 1:
        assert offset == len(data)
        return []
    mesh_count, = struct.unpack_from("<i", data, offset)
    offset += 4
    records = []
    for _ in range(mesh_count):
        vertices, indices, raw_size, packed_size = struct.unpack_from("<4i", data, offset)
        end = offset + 48 + packed_size
        records.append((vertices, indices, raw_size, data[offset + 16:offset + 48], data[offset + 48:end]))
        offset = end
    if version >= 3:
        grid_count, = struct.unpack_from("<i", data, offset)
        offset += 4
        for _ in range(grid_count):
            *_, packed = struct.unpack_from("<3if3f2i", data, offset)
            offset += 36 + packed
    assert offset == len(data)
    return records


def raw_grids(directory):
    data = (directory / GEOMETRY_FILE).read_bytes()
    _, version, _, count = GEOMETRY_HEADER.unpack_from(data)
    if version < 3:
        return []
    offset = GEOMETRY_HEADER.size
    for _ in range(count):
        packed = PART_HEADER.unpack_from(data, offset)[-1]
        offset += PART_HEADER.size + packed
    meshes, = struct.unpack_from("<i", data, offset)
    offset += 4
    for _ in range(meshes):
        *_, packed = struct.unpack_from("<4i", data, offset)
        offset += 48 + packed
    grid_count, = struct.unpack_from("<i", data, offset)
    offset += 4
    result = []
    for _ in range(grid_count):
        nx, ny, nz, size, ox, oy, oz, raw_size, packed = struct.unpack_from("<3if3f2i", data, offset)
        end = offset + 36 + packed
        result.append((nx, ny, nz, size, ox, oy, oz, raw_size, data[offset + 36:end]))
        offset = end
    assert offset == len(data)
    return result


def grid_equal(a, b):
    return a[:8] == b[:8] and zlib.decompress(a[8], wbits=-15) == zlib.decompress(b[8], wbits=-15)


def polygon_arrays(directory):
    """Разбирает распакованные массивы меша: позиции, нормали, RGBA и треугольники."""
    records = polygon_meshes(directory)
    arrays = []
    for vertices, indices, raw_size, _digest, packed_record in records:
        raw = zlib.decompress(packed_record, wbits=-15) if packed_record else b""
        assert len(raw) == raw_size
        vertex_data = raw[:vertices * 28]
        points, normals, colors = [], [], []
        for x, y, z, nx, ny, nz, r, g, b, a in struct.iter_unpack("<6f4B", vertex_data):
            points.append((x, y, z)); normals.append((nx, ny, nz)); colors.append((r, g, b, a))
        triangle_data = raw[vertices * 28:]
        triangles = tuple(x[0] for x in struct.iter_unpack("<i", triangle_data))
        assert len(triangles) == indices
        arrays.append((tuple(points), tuple(normals), tuple(colors), triangles))
    return arrays


def check_910(old_dir, new_dir, old, new):
    check_common(old, new)
    converted = [(si, oi, obj["k"]) for si, site in enumerate(old["sites"])
                 for oi, obj in enumerate(site["objs"]) if obj["k"] in {"SkyIslet", "BalloonTower"}]
    assert Counter(kind for _, _, kind in converted) == {"SkyIslet": 3, "BalloonTower": 6}
    assert len(polygon_arrays(old_dir)) == len(polygon_arrays(new_dir)) == 18
    old_meshes, new_meshes = polygon_arrays(old_dir), polygon_arrays(new_dir)
    assert old_meshes == new_meshes, "Полигональные меши изменились после миграции"
    old_parts, new_parts = raw_parts(old_dir), raw_parts(new_dir)
    for si, site in enumerate(old["sites"]):
        for oi, obj in enumerate(site["objs"]):
            dst = new["sites"][si]["objs"][oi]
            if obj["k"] == "BakedRail":
                assert dst["k"] == "BakedRail" and dst["i"][0] >= 0
                n = obj["i"][2]
                assert old_parts[obj["i"][1]:obj["i"][1] + n] == new_parts[dst["i"][1]:dst["i"][1] + n]
                assert old_meshes[obj["i"][0]] == new_meshes[dst["i"][0]]
            elif obj["k"] in {"BakedHouse", "BakedModel"}:
                n = obj["i"][1] if obj["k"] == "BakedHouse" else len(obj["i"]) - 1
                assert old_parts[obj["i"][0]:obj["i"][0] + n] == new_parts[dst["i"][0]:dst["i"][0] + n]
                assert dst["k"] == obj["k"] and dst.get("components") == obj.get("components")
    for si, oi, kind in converted:
        obj = new["sites"][si]["objs"][oi]
        if kind == "BalloonTower":
            assert old["sites"][si]["objs"][oi]["i"][0] == 0, "Исходная башня карты неожиданно содержит шар"
        assert obj["k"] == "BakedModel" and not obj["f"]
        names = [new["strings"][i] for i in obj["i"][1:]]
        assert names == (["Летающий остров", "водопад"] if kind == "SkyIslet" else ["Башня воздушных шаров"])
        components = obj.get("components") or []
        if kind == "SkyIslet":
            assert {c["kind"] for c in components} == {"ModelChild", "Bob"}
            child = next(c for c in components if c["kind"] == "ModelChild")
            bob = next(c for c in components if c["kind"] == "Bob")
            assert child["part"] == 0 and child["parent"] == -2 and child["v"] == [1]
            assert bob["part"] == 0 and all(math.isclose(a, b, abs_tol=1e-6)
                                             for a, b in zip(bob["v"][:3], [0.8, 0.12, 0.6]))
            assert math.isclose(bob["v"][3], old["sites"][si]["objs"][oi]["i"][0] * 1.7, abs_tol=0.001)
        else:
            assert not components
    assert len(old_parts) == 580
    assert len(new_parts) == 592
    print("Формат 9 → 10: перенесены 3 SkyIslet и 6 BalloonTower; 580 прежних Vox-моделей,")
    print("18 полигональных мешей и все их распакованные массивы сохранены.")


def check_1011(old_dir, new_dir, old, new):
    check_common(old, new)
    converted = [(si, oi, obj) for si, site in enumerate(old["sites"])
                 for oi, obj in enumerate(site["objs"]) if obj["k"] in {"PWell", "PParasol"}]
    assert Counter(obj["k"] for _, _, obj in converted) == {"PWell": 11, "PParasol": 1}
    grids = raw_grids(new_dir)
    assert len(grids) == 12
    for index, (si, oi, src) in enumerate(converted):
        dst = new["sites"][si]["objs"][oi]
        assert dst["k"] == "BakedEditable" and dst["i"] == [index]
        assert dst["displayName"] == ("Колодец" if src["k"] == "PWell" else "Зонтик")
        assert len(dst["styles"]) == len(dst["patterns"]) == (4 if src["k"] == "PWell" else 2)
        assert len(dst["styleData"]) == len(dst["styles"]) * 10
        assert dst.get("components") in (None, [])
        assert dst["f"][:3] == src["f"][:3]
        nx, ny, nz, size, ox, oy, oz, raw_size, packed = grids[index]
        cells = zlib.decompress(packed, wbits=-15)
        assert raw_size == nx * ny * nz == len(cells) and any(cells)
        assert 0 < size <= 1 and len(cells) <= 6_000_000
        expected = {"PWell": {1: 1, 2: 4, 3: 2, 4: 3}, "PParasol": {1: 2, 2: 1}}[src["k"]]
        assert all(value == 0 or value in expected for value in cells)
        assert {value for value in cells if value} == set(expected.values()), (src["k"], index)
    assert raw_parts(old_dir) == raw_parts(new_dir), "Прежняя воксельная геометрия изменилась"
    assert polygon_arrays(old_dir) == polygon_arrays(new_dir), "Прежние полигональные модели изменились"
    print("Формат 10 → 11: запечены 11 колодцев и 1 зонтик; прежние Vox-модели и полигоны сохранены.")
    print("Сохранены индексные сетки, трансформации, названия и параметры стилей всех 12 объектов.")


def check_1112(old_dir, new_dir, old, new):
    check_common(old, new)
    converted = [(si, oi, obj) for si, site in enumerate(old["sites"])
                 for oi, obj in enumerate(site["objs"]) if obj["k"] in {"PStreetLamp", "PMarketStall"}]
    assert Counter(obj["k"] for _, _, obj in converted) == {"PStreetLamp": 81, "PMarketStall": 7}
    grids = raw_grids(new_dir)
    editable = [(si, oi, obj) for si, site in enumerate(new["sites"])
                for oi, obj in enumerate(site["objs"]) if obj["k"] == "BakedEditable"]
    assert len(editable) == 100
    new_grid_index = {(si, oi): obj["i"][0] for si, oi, obj in editable}
    old_grids = raw_grids(old_dir)
    old_editable = {(si, oi): obj["i"][0] for si, site in enumerate(old["sites"])
                    for oi, obj in enumerate(site["objs"]) if obj["k"] == "BakedEditable"}
    for key, index in old_editable.items():
        assert grid_equal(grids[new_grid_index[key]], old_grids[index]), f"Прежняя редактируемая сетка изменилась: {key}"
    for si, oi, src in converted:
        dst = new["sites"][si]["objs"][oi]
        assert dst["k"] == "BakedEditable" and all(math.isclose(a, b, abs_tol=1e-5)
                                                      for a, b in zip(dst["f"][:3], src["f"][:3]))
        yaw_delta = (dst["f"][3] - src["f"][3] + 180) % 360 - 180
        assert abs(yaw_delta) < 1e-4
        assert len(dst["styles"]) == len(dst["patterns"]) == (3 if src["k"] == "PStreetLamp" else 6)
        assert len(dst["styleData"]) == len(dst["styles"]) * 10
        if src["k"] == "PStreetLamp":
            assert len(dst.get("components") or []) == 1
        else:
            assert dst.get("components") in (None, [])
        index = dst["i"][0]
        nx, ny, nz, size, ox, oy, oz, raw_size, packed = grids[index]
        cells = zlib.decompress(packed, wbits=-15)
        assert raw_size == nx * ny * nz == len(cells) and any(cells)
        assert 0 < size <= 1 and len(cells) <= 6_000_000
        assert all(cell <= len(dst["styles"]) for cell in cells)
        if src["k"] == "PStreetLamp":
            assert dst["displayName"] == "Фонарь" and dst.get("lanternParts") == [1]
            assert {cell for cell in cells if cell} == {1, 2}  # часть «Цветы» намеренно без геометрии
            light, = dst["components"]
            assert light["kind"] == "Light" and light["part"] == 1 and light["parent"] == -2
            assert light["type"] == 2 and all(math.isclose(a, b, abs_tol=1e-5)
                                               for a, b in zip(light["p"], [0, 2.05, 0.5]))
            assert all(math.isclose(a, b, abs_tol=1e-5)
                       for a, b in zip(light["v"], [8, 1.3, 0, 1, 0.82, 0.55]))
        else:
            assert dst["displayName"] == "Рыночный прилавок" and dst.get("lanternParts") in (None, [])
            assert dst.get("components") in (None, [])
            alternate = "#E57373" if src["i"][0] % 2 == 0 else "#64B5F6"
            rgb = tuple(int(alternate[i:i + 2], 16) / 255 for i in (1, 3, 5))
            assert all(math.isclose(dst["styleData"][14 + i], channel, abs_tol=1e-6)
                       for i, channel in enumerate(rgb))
    assert raw_parts(old_dir) == raw_parts(new_dir), "Прежние Vox-модели изменились"
    assert polygon_arrays(old_dir) == polygon_arrays(new_dir), "Прежние полигональные модели изменились"
    previously_recipe_baked = sum(obj["k"] in {"PWell", "PParasol"}
                                  for site in old["sites"] for obj in site["objs"])
    assert len(grids) == len(old_editable) + previously_recipe_baked + len(converted)
    print("Формат 11 → 12: перенесены 81 фонарь и 7 прилавков; сохранены свет, пустая часть «Цветы»,")
    print("расцветки навесов, прежние редактируемые сетки и все прежние модели.")


def check_1012(old_dir, new_dir, old, new):
    check_1112(old_dir, new_dir, old, new)
    counts = Counter(obj["k"] for site in new["sites"] for obj in site["objs"] if obj["k"] == "BakedEditable")
    assert counts == {"BakedEditable": 100}


def check_1212(old_dir, new_dir, old, new):
    check_common(old, new)
    assert raw_parts(old_dir) == raw_parts(new_dir), "Повторная миграция изменила Vox-модели"
    assert polygon_arrays(old_dir) == polygon_arrays(new_dir), "Повторная миграция изменила полигональные меши"
    old_grids, new_grids = raw_grids(old_dir), raw_grids(new_dir)
    assert len(old_grids) == len(new_grids)
    for before, after in zip(old_grids, new_grids):
        assert grid_equal(before, after), "Повторная миграция изменила редактируемую сетку"
    for old_site, new_site in zip(old["sites"], new["sites"]):
        for before, after in zip(old_site["objs"], new_site["objs"]):
            assert before.get("components") == after.get("components")
            assert before.get("lanternParts") == after.get("lanternParts")


def source_height(directory, manifest, x, z):
    raw = zlib.decompress((directory / "height.bin").read_bytes(), wbits=-15)
    width, height = manifest["w"] + 1, manifest["h"] + 1
    values = struct.unpack(f"<{width * height}h", raw)
    fx = min(max(x - manifest["x0"], 0), width - 1.001)
    fz = min(max(z - manifest["z0"], 0), height - 1.001)
    ix, iz = int(fx), int(fz)
    tx, tz = fx - ix, fz - iz
    at = ix + iz * width
    h0 = values[at] + (values[at + 1] - values[at]) * tx
    h1 = values[at + width] + (values[at + width + 1] - values[at + width]) * tx
    return (h0 + (h1 - h0) * tz) * 0.01


def map_hash(x, y, z):
    h = ((x & 0xFFFFFFFF) * 374761393 + (y & 0xFFFFFFFF) * 668265263 +
         (z & 0xFFFFFFFF) * 2246822519) & 0xFFFFFFFF
    h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
    h ^= h >> 16
    return (h & 0xFFFFFF) / 16777215


def check_1213(old_dir, new_dir, old, new):
    check_common(old, new)
    assert old["version"] == 12 and new["version"] == 13
    converted = [(si, oi, obj) for si, site in enumerate(old["sites"])
                 for oi, obj in enumerate(site["objs"]) if obj["k"] in {"Windmill", "Campsite"}]
    assert Counter(obj["k"] for _, _, obj in converted) == {"Windmill": 4, "Campsite": 4}

    old_parts, new_parts = raw_parts(old_dir), raw_parts(new_dir)
    old_models, new_models = model_groups(old_dir), model_groups(new_dir)
    old_polygons, new_polygons = polygon_arrays(old_dir), polygon_arrays(new_dir)
    assert len(old_parts) == 592
    assert len(new_parts) == 596
    assert len(old_polygons) == len(new_polygons) == 18 and old_polygons == new_polygons
    assert sum(map(len, new_models.values())) == 592 + 4
    for si, site in enumerate(old["sites"]):
        for oi, obj in enumerate(site["objs"]):
            if obj["k"] not in {"BakedHouse", "BakedModel", "BakedRail"}:
                continue
            copied = new["sites"][si]["objs"][oi]
            count = obj["i"][1] if obj["k"] == "BakedHouse" else (
                obj["i"][2] if obj["k"] == "BakedRail" else len(obj["i"]) - 1)
            before = obj["i"][1] if obj["k"] == "BakedRail" else obj["i"][0]
            after = copied["i"][1] if obj["k"] == "BakedRail" else copied["i"][0]
            assert copied["k"] == obj["k"]
            assert old_parts[before:before + count] == new_parts[after:after + count], (si, oi)
            assert old_models.get((si, oi), []) == new_models.get((si, oi), []), (si, oi)

    old_grids, new_grids = raw_grids(old_dir), raw_grids(new_dir)
    assert len(old_grids) == 100 and len(new_grids) == 112
    old_editable = {(si, oi): obj["i"][0] for si, site in enumerate(old["sites"])
                    for oi, obj in enumerate(site["objs"]) if obj["k"] == "BakedEditable"}
    for (si, oi), index in old_editable.items():
        copied = new["sites"][si]["objs"][oi]
        assert copied["k"] == "BakedEditable" and grid_equal(old_grids[index], new_grids[copied["i"][0]])

    targets = {(si, oi): kind for si, oi, obj in converted for kind in (obj["k"],)}
    assert sum(obj["k"] == "BakedComposite" for site in new["sites"] for obj in site["objs"]) == 8
    for (si, oi), kind in targets.items():
        src = old["sites"][si]["objs"][oi]
        dst = new["sites"][si]["objs"][oi]
        assert dst["k"] == "BakedComposite" and len(dst["f"]) == 7
        grid_count = dst["i"][2]
        assert len(dst["i"]) == 3 + grid_count + dst["i"][1]
        styles = [new["strings"][i] for i in dst["styles"]]
        components = dst["components"]
        grid_components = [c for c in components if c["kind"] == "Grid"]
        assert len(grid_components) == grid_count
        if kind == "Windmill":
            assert dst["i"][1] == 0 and grid_count == 2
            assert dst["displayName"] == "Мельница"
            assert styles == ["Камень", "Крыша", "Дерево", "Крылья", "Окна"]
            assert all(math.isclose(v, 1.35, abs_tol=1e-6) for v in dst["f"][4:7])
            by_slot = {c["part"]: c for c in grid_components}
            assert set(by_slot) == {0, 1}
            assert all(math.isclose(v, 0, abs_tol=1e-6) for v in by_slot[0]["p"])
            assert all(math.isclose(a, b, abs_tol=1e-4) for a, b in zip(by_slot[1]["p"], [0, 6.5, -2]))
            spinner, = [c for c in components if c["kind"] == "Spinner"]
            assert spinner["part"] == 1 and spinner["parent"] == components.index(by_slot[1])
            assert spinner["v"] == [25]
            body = zlib.decompress(new_grids[dst["i"][3]][8], wbits=-15)
            sails = zlib.decompress(new_grids[dst["i"][4]][8], wbits=-15)
            assert any(value == 4 for value in sails) and all(value <= 5 for value in body + sails)
            assert not any(value == 4 for value in body), "Крылья попали в сетку корпуса мельницы"
            yaw = src["f"][2]
            sample_heights = [source_height(old_dir, old, src["f"][0] +
                math.cos(math.radians(yaw)) * dx + math.sin(math.radians(yaw)) * dz,
                src["f"][1] - math.sin(math.radians(yaw)) * dx + math.cos(math.radians(yaw)) * dz)
                for dx in (-3.5, 0, 3.5) for dz in (-3.5, 0, 3.5)]
            expected_y = round((min(sample_heights) + max(sample_heights)) * 0.5 * 4) / 4 - 0.3
            assert math.isclose(dst["f"][0], src["f"][0], abs_tol=1e-5)
            assert math.isclose(dst["f"][1], expected_y, abs_tol=0.005)
            assert math.isclose(dst["f"][2], src["f"][1], abs_tol=1e-5)
        else:
            assert dst["i"][1] == 1 and grid_count == 1
            assert dst["displayName"] == "Палатка"
            assert styles == ["Ткань", "Вход", "Коврик", "Колышки"]
            grid = zlib.decompress(new_grids[dst["i"][3]][8], wbits=-15)
            assert all(value in (0, 1, 3, 4) for value in grid) and {1, 3, 4} <= set(grid)
            light, = [c for c in components if c["kind"] == "Light"]
            assert light["part"] == 0 and light["type"] == 2 and light["parent"] == -2
            assert all(math.isclose(a, b, abs_tol=1e-5) for a, b in zip(
                light["v"], [9, 1.6, 0, 1, 0.7, 0.4]))
            models_for_site = new_models[(si, oi)]
            assert len(models_for_site) == 1 and models_for_site[0][0]["name"] == "Костёр"
            fire = models_for_site[0][0]
            seed = src["i"][0]
            expected_fire_y = round(source_height(old_dir, old, src["f"][0], src["f"][1]) * 4) / 4
            assert all(math.isclose(a, b, abs_tol=0.001) for a, b in zip(
                fire["position"], (src["f"][0], expected_fire_y, src["f"][1])))
            assert math.isclose((fire["yaw"] - map_hash(seed, 1, 1) * 360 + 180) % 360 - 180, 0, abs_tol=1e-4)
            angle = map_hash(seed, 2, 2) * math.tau
            tent_x, tent_z = src["f"][0] + math.sin(angle) * 4, src["f"][1] + math.cos(angle) * 4
            expected_tent_y = round(source_height(old_dir, old, tent_x, tent_z) * 4) / 4
            assert all(math.isclose(a, b, abs_tol=0.001) for a, b in zip(
                dst["f"][:3], (tent_x, expected_tent_y, tent_z)))
            yaw_delta = (dst["f"][3] - math.degrees(angle) + 180) % 360 - 180
            assert abs(yaw_delta) < 1e-4

    print("Формат 12 → 13: перенесены 4 мельницы и 4 кемпинга в составные записи.")
    print("Сохранены 592 прежние Vox-модели, 18 полигональных мешей и 100 индексных сеток; добавлены 4 костра и 12 сеток.")
    print("Проверены высоты исходной карты, геометрия палаток, общие части мельниц, оси Spinner и свет костров.")


def repair_published_editable_indices(root):
    """Исправляет только индексы частей 12 сеток в опубликованном поколении формата 11."""
    directory = resolve_world(root)
    manifest = read_manifest(directory)
    if manifest["version"] != 11:
        raise ValueError("Исправление индексов требует карту формата 11.")
    records = [(obj.get("displayName"), obj) for site in manifest["sites"] for obj in site["objs"]
               if obj["k"] == "BakedEditable"]
    if len(records) != 12:
        raise ValueError(f"Ожидалось 12 редактируемых сеток, найдено {len(records)}.")
    path = directory / GEOMETRY_FILE
    data = bytearray(path.read_bytes())
    _, version, _, part_count = GEOMETRY_HEADER.unpack_from(data)
    if version != 3:
        raise ValueError("Ожидалась геометрия формата 3.")
    offset = GEOMETRY_HEADER.size
    for _ in range(part_count):
        packed = PART_HEADER.unpack_from(data, offset)[-1]
        offset += PART_HEADER.size + packed
    mesh_count, = struct.unpack_from("<i", data, offset)
    offset += 4
    for _ in range(mesh_count):
        *_, packed = struct.unpack_from("<4i", data, offset)
        offset += 48 + packed
    grid_count, = struct.unpack_from("<i", data, offset)
    offset += 4
    if grid_count != len(records):
        raise ValueError("Число сеток не совпадает с манифестом.")
    originals = []
    for kind, _obj in records:
        nx, ny, nz, size, ox, oy, oz, raw_size, packed_size = struct.unpack_from("<3if3f2i", data, offset)
        payload_at = offset + 36
        packed = bytes(data[payload_at:payload_at + packed_size])
        cells = bytearray(zlib.decompress(packed, wbits=-15))
        if raw_size != nx * ny * nz or len(cells) != raw_size:
            raise ValueError("Неверный размер сетки редактируемой модели.")
        originals.append(((nx, ny, nz, size, ox, oy, oz, raw_size), bytes(cells)))
        mapping = ({1: 1, 2: 4, 3: 2, 4: 3} if kind == "Колодец" else {1: 2, 2: 1})
        if any(value and value not in mapping for value in cells):
            raise ValueError(f"Неизвестный индекс материала у {kind}.")
        cells = bytearray(mapping.get(value, value) for value in cells)
        replacement = zlib.compress(cells, level=9, wbits=-15)
        data[offset + 32:offset + 36] = struct.pack("<i", len(replacement))
        data[payload_at:payload_at + packed_size] = replacement
        offset = payload_at + len(replacement)
    if offset != len(data):
        raise ValueError("Лишние байты в слое геометрии.")
    new_geometry = bytes(data)
    old_layers = {name: hashlib.sha256((directory / name).read_bytes()).digest()
                  for name in ("height.bin", "zone.bin", "ground.bin", "plants.bin", "build.bin",
                               "town.foxtown", "town_items.json")}
    manifest["sha256"]["geometry"] = hashlib.sha256(new_geometry).hexdigest()
    world_bytes = (json.dumps(manifest, ensure_ascii=False, separators=(",", ":")) + "\n").encode("utf-8")
    generation = hashlib.sha256(world_bytes).hexdigest()
    target = Path(root) / "generations" / generation
    target.mkdir(parents=True, exist_ok=False)
    for source_file in directory.iterdir():
        if source_file.is_file() and source_file.name not in {"world.json", GEOMETRY_FILE}:
            shutil.copyfile(source_file, target / source_file.name)
    (target / GEOMETRY_FILE).write_bytes(new_geometry)
    (target / "world.json").write_bytes(world_bytes)
    for name, digest in old_layers.items():
        assert hashlib.sha256((target / name).read_bytes()).digest() == digest
    repaired_grids = raw_grids(target)
    assert len(repaired_grids) == len(originals) == 12
    for before, after in zip(originals, repaired_grids):
        metadata, before_cells = before
        assert after[:8] == metadata
        after_cells = zlib.decompress(after[8], wbits=-15)
        assert len(after_cells) == len(before_cells) and all((a == 0) == (b == 0)
                                                              for a, b in zip(before_cells, after_cells))
    (Path(root) / "active.txt").write_text(generation + "\n", encoding="ascii", newline="\n")
    print("Исправлены индексы частей в 12 сетках; размеры, происхождение, геометрия и остальные слои сохранены.")


def check_56(old_dir, new_dir, old, new):
    check_common(old, new)
    converted, preserved = set(), set()
    for site, (a, b) in enumerate(zip(old["sites"], new["sites"])):
        for i, (src, dst) in enumerate(zip(a["objs"], b["objs"])):
            kind = src["k"]
            if kind in STATIC_057:
                assert dst["k"] == "BakedModel" and not dst["f"], (site, i, kind)
                converted.add((site, i))
            elif kind == "BakedHouse":
                assert src["f"] == dst["f"] and src["k"] == dst["k"] and src["i"][1] == dst["i"][1]
                preserved.add((site, i))
            else:
                assert src == dst, (site, i, kind)
    assert len(converted) == 48 and {old["sites"][s]["objs"][i]["k"] for s, i in converted} == STATIC_057

    source = iter(models(old_dir))
    houses = 0
    counts, names = Counter(), {}
    for model, mask, colors in models(new_dir):
        key = model["site"], model["object"]
        if key in preserved:
            assert (model, mask, colors) == next(source), key
            houses += 1
            continue
        kind = old["sites"][key[0]]["objs"][key[1]]["k"]
        counts[key] += 1
        names.setdefault(key, []).append(model["name"])
        assert model["shadows"] == (kind != "RopeBridge"), key
        site_kind = new["sites"][key[0]]["kind"]
        if site_kind == "Stairs":
            depth = 1.7
        elif site_kind in {"Pier", "Boardwalk"}:
            depth = 1.25 + (key[0] & 1) * 0.15
        elif site_kind in {"Bridge", "BridgeDeck", "GorgeBridge", "Platform", "TramStop"}:
            depth = 1.0
        else:
            depth = 0.3 + key[0] % 3 * 0.22
        assert model["depth_bias"] == round(depth * 4) / 4, key
    assert next(source, None) is None and houses == 285
    for key in converted:
        kind = old["sites"][key[0]]["objs"][key[1]]["k"]
        assert counts[key] == (2 if kind == "Barn" else 1), key
        if kind == "Barn":
            assert names[key] == ["Амбар", "Силос"], key
    report(old_dir, new_dir, len(converted), len(STATIC_057), sum(counts.values()))


def check_67(old_dir, new_dir, old, new):
    check_common(old, new)
    converted, preserved = {}, set()
    for site, (a, b) in enumerate(zip(old["sites"], new["sites"])):
        for i, (src, dst) in enumerate(zip(a["objs"], b["objs"])):
            kind = src["k"]
            if kind in STATIC_058:
                assert dst["k"] == "BakedModel" and not dst["f"], (site, i, kind)
                converted[site, i] = kind
            elif kind in {"BakedHouse", "BakedModel"}:
                assert dst["k"] == src["k"] and dst["f"] == src["f"], (site, i, kind)
                assert dst["i"][1:] == src["i"][1:], (site, i, kind)
                preserved.add((site, i))
            else:
                assert src == dst, (site, i, kind)
    counts = Counter(converted.values())
    assert dict(counts) == STATIC_058, counts
    assert len(converted) == 195

    old_parts = model_groups(old_dir)
    new_parts = model_groups(new_dir)
    old_binary, new_binary = raw_parts(old_dir), raw_parts(new_dir)
    old_house_parts = old_model_parts = 0
    for site, record in enumerate(old["sites"]):
        for i, obj in enumerate(record["objs"]):
            if obj["k"] not in {"BakedHouse", "BakedModel"}:
                continue
            key = site, i
            assert new_parts.get(key) == old_parts[key], key
            count = obj["i"][1] if obj["k"] == "BakedHouse" else len(obj["i"]) - 1
            old_first, new_first = obj["i"][0], new["sites"][site]["objs"][i]["i"][0]
            assert old_binary[old_first:old_first + count] == new_binary[new_first:new_first + count], key
            if obj["k"] == "BakedHouse":
                old_house_parts += len(old_parts[key])
            else:
                old_model_parts += len(old_parts[key])
    assert old_house_parts == 285
    assert old_house_parts + old_model_parts == 334
    assert len(new_parts) == len(old_parts) + len(converted)
    for key, kind in converted.items():
        assert len(new_parts[key]) == (2 if kind == "Garden" else 1), key
        if kind == "Garden":
            assert [part[0]["name"] for part in new_parts[key]] == ["Огород", "Пугало"], key
    assert sum(map(len, new_parts.values())) == 551
    added_models = sum(len(new_parts[k]) for k in converted)
    report(old_dir, new_dir, len(converted), len(STATIC_058), added_models)
    print(f"Сохранены все {old_model_parts} прежних частей BakedModel побайтно и по декодированному виду.")


def report(old_dir, new_dir, records, types, added_models):
    old_bytes, new_bytes = ((d / GEOMETRY_FILE).stat().st_size for d in (old_dir, new_dir))
    print(f"Прежние слои совпали. {records} записей {types} типов дали {added_models} новых моделей. "
          f"Слой: {old_bytes} → {new_bytes} Б ({new_bytes - old_bytes:+} Б).")


def check_78(old_dir, new_dir, old, new):
    check_common(old, new)
    old_parts, new_parts = model_groups(old_dir), model_groups(new_dir)
    old_binary, new_binary = raw_parts(old_dir), raw_parts(new_dir)
    for site, record in enumerate(old["sites"]):
        for oi, obj in enumerate(record["objs"]):
            if obj["k"] not in {"BakedHouse", "BakedModel"}:
                continue
            key = site, oi
            assert new_parts.get(key) == old_parts[key], key
            count = obj["i"][1] if obj["k"] == "BakedHouse" else len(obj["i"]) - 1
            a, b = obj["i"][0], new["sites"][site]["objs"][oi]["i"][0]
            assert old_binary[a:a + count] == new_binary[b:b + count], key
    converted = [(site, oi, obj["k"]) for site, row in enumerate(old["sites"])
                 for oi, obj in enumerate(row["objs"]) if obj["k"] in {"Bridge", "Lighthouse", "Crystals"}]
    for site, oi, kind in converted:
        obj = new["sites"][site]["objs"][oi]
        assert obj["k"] == "BakedModel", (site, oi, kind)
        if kind in {"Bridge", "Lighthouse"}:
            assert obj.get("components"), (site, oi, kind)
        expected = {"Bridge": {"BridgeMark"}, "Lighthouse": {"Light", "Turn"}, "Crystals": {"Light"}}
        assert {c["kind"] for c in (obj.get("components") or [])} <= expected[kind]
    assert converted, "Миграция не перенесла ни один поддерживаемый рецепт."
    print(f"Формат 7 → 8: {len(converted)} записей с компонентами; прежние модели скопированы побайтно.")


def check_89(old_dir, new_dir, old, new):
    check_common(old, new)
    conversions = [(site, oi, obj["k"]) for site, row in enumerate(old["sites"])
                   for oi, obj in enumerate(row["objs"]) if obj["k"] in {"Rails", "RailLoop"}]
    assert Counter(kind for _, _, kind in conversions) == {"Rails": 16, "RailLoop": 2}
    old_parts, new_parts = model_groups(old_dir), model_groups(new_dir)
    old_binary, new_binary = raw_parts(old_dir), raw_parts(new_dir)
    preserved = 0
    for site, row in enumerate(old["sites"]):
        for oi, obj in enumerate(row["objs"]):
            if obj["k"] not in {"BakedHouse", "BakedModel"}:
                continue
            key = site, oi
            assert new_parts[key] == old_parts[key], key
            count = obj["i"][1] if obj["k"] == "BakedHouse" else len(obj["i"]) - 1
            a, b = obj["i"][0], new["sites"][site]["objs"][oi]["i"][0]
            migrated = new["sites"][site]["objs"][oi]
            assert migrated["k"] == obj["k"] and migrated["f"] == obj["f"]
            assert migrated["i"][1:] == obj["i"][1:] and migrated.get("components") == obj.get("components"), key
            assert old_binary[a:a + count] == new_binary[b:b + count], key
            preserved += count
    assert preserved == 578, preserved
    for site, oi, kind in conversions:
        obj = new["sites"][site]["objs"][oi]
        assert obj["k"] == "BakedRail" and len(obj["i"]) == 3 + obj["i"][2], (site, oi, kind)
        assert not obj.get("components") and obj["f"] == []
        if kind == "Rails": assert obj["i"][2] >= 0
        if kind == "RailLoop": assert obj["i"][2] == 0
    meshes = polygon_meshes(new_dir)
    assert len(meshes) == 18
    assert all(v >= 0 and i >= 0 and i % 3 == 0 and ((v == 0 and i == 0) or (v > 0 and i > 0)) and
               raw == v * 28 + i * 4 and digest for v, i, raw, digest, _ in meshes)
    assert len(old_binary) == 578 and len(new_binary) == 578 + sum(
        new["sites"][s]["objs"][i]["i"][2] for s, i, _ in conversions)
    print(f"Формат 8 → 9: 16 Rails и 2 RailLoop перенесены в 18 полигональных мешей; все {preserved} прежних воксельных моделей сохранены побайтно.")


def check_changed_count(before, unity, project, scratch):
    old_dir = resolve_world(before)
    source = read_manifest(old_dir)
    change_kind = "Garden" if source["version"] < 12 else "Campsite"
    change_site, changed_recipe = next((si, obj) for si, site in enumerate(source["sites"])
                                       for obj in site["objs"] if obj["k"] == change_kind)
    source_bytes = {path.name: path.read_bytes() for path in old_dir.iterdir() if path.is_file()}
    mutated = copy.deepcopy(source)
    duplicate_index = len(mutated["sites"][change_site]["objs"])
    mutated["sites"][change_site]["objs"].append(copy.deepcopy(changed_recipe))
    balloon_site = change_site
    balloon = {"k": "BalloonTower", "f": [mutated["sites"][balloon_site]["x"],
                                             mutated["sites"][balloon_site]["z"]], "i": [1]}
    mutated["sites"][balloon_site]["objs"].append(balloon)
    world_bytes = (json.dumps(mutated, ensure_ascii=False, separators=(",", ":")) + "\n").encode("utf-8")
    generation = hashlib.sha256(world_bytes).hexdigest()
    map_root = scratch / "changed-count-map"
    generation_dir = map_root / "generations" / generation
    generation_dir.mkdir(parents=True)
    for name, data in source_bytes.items():
        if name != "world.json":
            (generation_dir / name).write_bytes(data)
    (generation_dir / "world.json").write_bytes(world_bytes)
    (map_root / "active.txt").write_text(generation + "\n", encoding="ascii", newline="\n")

    migration_log = scratch / "changed-count-migration.log"
    command = [str(unity), "-batchmode", "-quit", "-projectPath", str(project),
               "-executeMethod", "FoxLifeSetup.UpgradeWorldGeometryAtPath",
               "-foxgeometry-root", str(map_root), "-logFile", str(migration_log)]
    subprocess.run(command, check=True)
    migrated_dir = resolve_world(map_root)
    migrated = read_manifest(migrated_dir)
    assert migrated["version"] in (14, 15, 16)
    assert sum(obj["k"] == "Garden" for site in migrated["sites"] for obj in site["objs"]) == 0
    duplicate = migrated["sites"][change_site]["objs"][duplicate_index]
    if change_kind == "Campsite":
        assert duplicate["k"] == "BakedComposite" and duplicate["i"][1:3] == [1, 1]
        assert {component["kind"] for component in duplicate["components"]} == {"Grid", "Light"}
    balloon_index = len(mutated["sites"][balloon_site]["objs"]) - 1
    baked_balloon = migrated["sites"][balloon_site]["objs"][balloon_index]
    assert baked_balloon["k"] == "BakedModel" and len(baked_balloon["i"]) == 3
    assert [part[0]["name"] for part in model_groups(migrated_dir)[balloon_site, balloon_index]] == [
        "Башня воздушных шаров", "Воздушный шар"]
    bob = [c for c in baked_balloon["components"] if c["kind"] == "Bob"]
    assert len(bob) == 1 and bob[0]["part"] == 1
    expected_parts = sum(len(group) for group in model_groups(old_dir).values()) + sum(
        (0 if obj["k"] == "Windmill" else 2 if obj["k"] in {"Garden", "SkyIslet"} or
         obj["k"] == "BalloonTower" and obj["i"][0] else 1)
        for site in mutated["sites"] for obj in site["objs"]
        if obj["k"] in {"Garden", "Bridge", "Lighthouse", "Crystals", *STATIC_057, *STATIC_058,
                         "SkyIslet", "BalloonTower", "Windmill", "Campsite"}
    ) + sum(migrated["sites"][si]["objs"][oi]["i"][2]
            for si, site in enumerate(mutated["sites"])
            for oi, obj in enumerate(site["objs"]) if obj["k"] in {"Rails", "RailLoop"})
    assert len(list(models(migrated_dir))) == expected_parts
    old_groups, new_groups = model_groups(old_dir), model_groups(migrated_dir)
    preserved_models = 0
    for si, site in enumerate(source["sites"]):
        for oi, obj in enumerate(site["objs"]):
            if obj["k"] not in {"BakedHouse", "BakedModel"}:
                continue
            key = si, oi
            assert new_groups[key] == old_groups[key], key
            if obj["k"] == "BakedModel":
                preserved_models += len(old_groups[key])
    assert preserved_models > 0
    migrated_gardens = sum([part[0]["name"] for part in group] == ["Огород", "Пугало"]
                           for group in new_groups.values())
    original_gardens = sum(obj["k"] == "Garden" for site in source["sites"] for obj in site["objs"])
    original_gardens += sum([part[0]["name"] for part in group] == ["Огород", "Пугало"]
                            for group in old_groups.values())
    assert migrated_gardens == original_gardens + (change_kind == "Garden")
    new_binary = raw_parts(migrated_dir)
    old_binary = raw_parts(old_dir)
    for si, site in enumerate(source["sites"]):
        for oi, obj in enumerate(site["objs"]):
            if obj["k"] not in {"BakedHouse", "BakedModel"}:
                continue
            count = obj["i"][1] if obj["k"] == "BakedHouse" else len(obj["i"]) - 1
            old_first = obj["i"][0]
            new_first = migrated["sites"][si]["objs"][oi]["i"][0]
            assert old_binary[old_first:old_first + count] == new_binary[new_first:new_first + count]
    before_repeat_parts = raw_parts(migrated_dir)
    before_repeat_meshes = polygon_arrays(migrated_dir)
    before_repeat_grids = raw_grids(migrated_dir)
    repeat_log = scratch / "repeat-migration.log"
    repeat_command = command[:-1] + [str(repeat_log)]
    subprocess.run(repeat_command, check=True)
    repeated_dir = resolve_world(map_root)
    repeated = read_manifest(repeated_dir)
    assert repeated["version"] == migrated["version"]
    assert raw_parts(repeated_dir) == before_repeat_parts
    assert polygon_arrays(repeated_dir) == before_repeat_meshes
    assert raw_grids(repeated_dir) == before_repeat_grids
    print(f"Повторная миграция сохранила все Vox-модели и распакованные полигональные массивы ({len(before_repeat_meshes)} мешей).")
    print(f"Изменённое количество прошло запекание: добавлен рецепт {change_kind}, "
          f"{expected_parts} моделей; "
          f"прежние части BakedModel сохранены ({preserved_models}).")


def check_1314(old_dir, new_dir, old, new):
    # Все слои, следы, участки и исходные записи остаются на своих местах.
    for key in old.keys() - {"version", "sha256", "sites", "strings", "valleyProps"}:
        assert old[key] == new[key], key
    assert {k: v for k, v in old["sha256"].items() if k != "geometry"} == {
        k: v for k, v in new["sha256"].items() if k != "geometry"}
    assert new["strings"][:len(old["strings"])] == old["strings"]
    assert len(old["sites"]) == len(new["sites"])
    for a, b in zip(old["sites"], new["sites"]):
        assert {k: v for k, v in a.items() if k != "objs"} == {k: v for k, v in b.items() if k != "objs"}
        assert len(a["objs"]) == len(b["objs"])
        for src, dst in zip(a["objs"], b["objs"]):
            assert src == {k: v for k, v in dst.items() if k not in ("id", "partIds")}, src["k"]
    old_grids, new_grids = raw_grids(old_dir), raw_grids(new_dir)
    assert len(new_grids) >= len(old_grids)
    assert all(grid_equal(a, b) for a, b in zip(old_grids, new_grids))
    assert raw_parts(old_dir) == raw_parts(new_dir)
    assert polygon_arrays(old_dir) == polygon_arrays(new_dir)
    assert len(old["valleyProps"]) == len(new["valleyProps"])
    counts, refs, ids = Counter(), defaultdict(set), set()
    for src, dst in zip(old["valleyProps"], new["valleyProps"]):
        assert src == {k: v for k, v in dst.items() if k != "baked"}, src["k"]
        if src["k"] not in ("StreetLamp", "Well", "Parasol"):
            assert not (dst.get("baked") or {}).get("k")
            continue
        obj = dst["baked"]
        assert obj["k"] == "BakedEditable" and obj["f"] == [src["x"], src["y"], src["z"], src["yaw"]]
        assert obj["id"] and obj["id"] not in ids and len(set(obj["partIds"])) == len(obj["styles"])
        ids.add(obj["id"])
        counts[src["k"]] += 1
        refs[src["k"]].add(obj["i"][0])
        assert all(v <= len(obj["styles"]) for v in zlib.decompress(new_grids[obj["i"][0]][8], wbits=-15))
        if src["k"] == "StreetLamp":
            light, = obj["components"]
            assert light["kind"] == "Light" and light["part"] == 1 and light["type"] == 2
            assert obj["lanternParts"] == [1] and len(light["v"]) == 6 and all(
                math.isclose(a, b, abs_tol=1e-6) for a, b in zip(light["v"], [8, 1.3, 0, 1, 0.82, 0.55]))
        if src["k"] == "Parasol":
            color = obj["styleData"][4:7]
            expected = bytes.fromhex(src["s"].lstrip("#"))
            assert all(math.isclose(c, b / 255, abs_tol=1e-6) for c, b in zip(color, expected))
    assert counts == {"StreetLamp": 72, "Well": 1, "Parasol": 2}
    assert len(refs["StreetLamp"]) == len(refs["Parasol"]) == 1
    print(f"Формат 13 → 14: {dict(counts)}, общих сеток {len(new_grids)}, прежних {len(old_grids)}.")


VALLEY_066_COUNTS = {
    "Pole": 4, "Bunting": 5, "FoxStatue": 2, "LilyPads": 1, "FlowerArch": 5,
    "Mailbox": 5, "Sign": 2, "Awning": 2, "Tent": 2,
}
VALLEY_066_PARTS = {
    "Pole": ["Дерево", "Шар"], "Bunting": ["Верёвка", "Флажки 1", "Флажки 2", "Флажки 3", "Флажки 4"],
    "FoxStatue": ["Постамент", "Бронза", "Цветы"], "LilyPads": ["Листья", "Цветы", "Камыш"],
    "FlowerArch": ["Решётка", "Листва", "Цветы"], "Mailbox": ["Ящик", "Столбик", "Флажок"],
    "Sign": ["Кронштейн", "Доска", "Знак"], "Awning": ["Ткань", "Кронштейны"],
    "Tent": ["Ткань", "Вход", "Коврик", "Колышки"],
}


def check_1415(old_dir, new_dir, old, new):
    # Проверяем все прежние слои, записи, связи и сетки, включая идентификаторы.
    for key in old.keys() - {"version", "sha256", "sites", "strings", "valleyProps"}:
        assert old[key] == new[key], key
    assert {k: v for k, v in old["sha256"].items() if k != "geometry"} == {
        k: v for k, v in new["sha256"].items() if k != "geometry"}
    assert new["strings"][:len(old["strings"])] == old["strings"]
    assert old["sites"] == new["sites"]
    assert raw_parts(old_dir) == raw_parts(new_dir)
    assert polygon_arrays(old_dir) == polygon_arrays(new_dir)
    old_grids, new_grids = raw_grids(old_dir), raw_grids(new_dir)
    assert len(new_grids) >= len(old_grids)
    assert all(grid_equal(a, b) for a, b in zip(old_grids, new_grids))
    assert len(old["valleyProps"]) == len(new["valleyProps"])
    counts, refs, ids = Counter(), defaultdict(set), set()
    for site in new["sites"]:
        ids.update(o["id"] for o in site["objs"] if o.get("id"))
    for src, dst in zip(old["valleyProps"], new["valleyProps"]):
        assert {k: v for k, v in src.items() if k != "baked"} == {k: v for k, v in dst.items() if k != "baked"}, src["k"]
        kind = src["k"]
        if kind in VALLEY_BAKED_14:
            assert src["baked"] == dst["baked"], kind
        if kind not in VALLEY_BAKED_15:
            assert not (dst.get("baked") or {}).get("k"), kind
            continue
        obj = dst["baked"]
        assert obj["k"] == "BakedEditable" and len(obj["i"]) == 1
        assert all(math.isclose(a, b, abs_tol=0.0001) for a, b in zip(obj["f"], valley_baked_transform(src)))
        assert obj["id"] and obj["id"] not in ids
        ids.add(obj["id"])
        assert len(obj["partIds"]) == len(set(obj["partIds"])) == len(obj["styles"])
        index = obj["i"][0]
        grid = new_grids[index]
        cells = zlib.decompress(grid[8], wbits=-15)
        assert any(cells) and max(cells) <= len(obj["styles"])
        if kind not in VALLEY_066_COUNTS:
            continue
        counts[kind] += 1
        refs[kind].add(index)
        assert [new["strings"][i] for i in obj["styles"]] == VALLEY_066_PARTS[kind], kind
        if kind in ("Mailbox", "Tent", "Awning"):
            rgb = bytes.fromhex(src["s"].lstrip("#"))
            start = 4 if kind == "Awning" else 0
            assert all(math.isclose(a, b / 255, abs_tol=1e-6)
                       for a, b in zip(obj["styleData"][start:start + 3], rgb)), kind
        if kind == "Bunting":
            # Обе высоты и длина линии должны помещаться в локальной сетке.
            delta = [src["a"][i] - src[k] for i, k in enumerate(("x", "y", "z"))]
            length = math.sqrt(sum(v*v for v in delta))
            nx, ny, nz, step, ox, oy, oz = grid[:7]
            assert oz <= -length / 2 + step and oz + nz * step >= length / 2 - step
            n = max(4, round(length / 0.6))
            heights = [(i / n - 0.5) * delta[1] - math.sin(i / n * math.pi) * 0.8 for i in range(n)]
            assert min(heights) >= oy - step and max(heights) <= oy + ny * step + step
        if kind == "Pole":
            assert grid[4] <= 0 <= grid[4] + grid[0] * grid[3]
            assert grid[5] + grid[1] * grid[3] >= src["a"][0]
    assert counts == VALLEY_066_COUNTS, counts
    assert len(refs["Bunting"]) == 5 and len(refs["FoxStatue"]) == 2 and len(refs["Sign"]) == 2
    for kind in ("Pole", "FlowerArch", "Mailbox", "Awning", "Tent"):
        assert len(refs[kind]) == 1, (kind, refs[kind])
    print(f"Формат 14 → 15: {sum(counts.values())} украшений, варианты и прежние идентификаторы сохранены; "
          f"добавлено {len(new_grids) - len(old_grids)} сеток.")


def check_1515(old_dir, new_dir, old, new):
    check_common(old, new)
    assert old["valleyProps"] == new["valleyProps"]
    assert old["sites"] == new["sites"]
    assert raw_parts(old_dir) == raw_parts(new_dir)
    assert polygon_arrays(old_dir) == polygon_arrays(new_dir)
    assert raw_grids(old_dir) == raw_grids(new_dir)
    if old["version"] >= 16:
        assert (old_dir / FOLIAGE_FILE).read_bytes() == (new_dir / FOLIAGE_FILE).read_bytes()


def check_1516(old_dir, new_dir, old, new):
    # Миграция растительности сохраняет прежнюю карту целиком.
    assert {k: v for k, v in old.items() if k not in ("version", "sha256")} == {
        k: v for k, v in new.items() if k not in ("version", "sha256")}
    assert old["sha256"] == {k: v for k, v in new["sha256"].items() if k != "foliage"}
    for name in (*LAYER_FILES.values(), GEOMETRY_FILE):
        assert (old_dir / name).read_bytes() == (new_dir / name).read_bytes(), name
    assert (new_dir / FOLIAGE_FILE).stat().st_size > 0
    print("Формат 15 → 16: прежние слои сохранены побайтно, добавлены сетки растений.")


def check_reordered_valley(source, unity, project, scratch):
    # Меняем местами две записи с блокировками и переносим их ссылки в build.bin и overlaps.
    source_dir = resolve_world(source)
    original = read_manifest(source_dir)
    assert original["version"] in (15, 16)
    edited = copy.deepcopy(original)
    props = edited["valleyProps"]
    a = next(i for i, p in enumerate(props) if p["k"] == "FoxStatue" and p.get("blk"))
    b = next(i for i, p in enumerate(props) if p["k"] == "Tent" and p.get("blk"))
    props[a], props[b] = props[b], props[a]
    site_count = len(edited["sites"])
    remap = {site_count + a: site_count + b, site_count + b: site_count + a}
    for overlap in edited["overlaps"]:
        for key in ("a", "b"):
            overlap[key] = remap.get(overlap[key], overlap[key])
    from array import array
    import sys
    raw = zlib.decompress((source_dir / "build.bin").read_bytes(), wbits=-15)
    cells = len(raw) // 6
    codes = array("H")
    codes.frombytes(raw[:cells * 2])
    if sys.byteorder != "little":
        codes.byteswap()
    swaps = {site_count + a + 1: site_count + b + 1, site_count + b + 1: site_count + a + 1}
    changed = 0
    for i, code in enumerate(codes):
        target = swaps.get(code & 0x7fff)
        if target is not None:
            codes[i] = (code & 0x8000) | target
            changed += 1
    assert changed > 0
    if sys.byteorder != "little":
        codes.byteswap()
    build = zlib.compress(codes.tobytes() + raw[cells * 2:], wbits=-15)
    edited["sha256"]["build"] = hashlib.sha256(build).hexdigest()
    world = (json.dumps(edited, ensure_ascii=False, separators=(",", ":")) + "\n").encode()
    generation = hashlib.sha256(world).hexdigest()
    directory = scratch / "generations" / generation
    directory.mkdir(parents=True)
    for path in source_dir.iterdir():
        if path.is_file() and path.name not in ("world.json", "build.bin") and not path.name.endswith(".meta"):
            shutil.copyfile(path, directory / path.name)
    (directory / "world.json").write_bytes(world)
    (directory / "build.bin").write_bytes(build)
    (scratch / "active.txt").write_text(generation + "\n", encoding="ascii", newline="\n")
    log = scratch.parent / (scratch.name + "-migration.log")
    subprocess.run([str(unity), "-batchmode", "-quit", "-projectPath", str(project),
                    "-executeMethod", "FoxLifeSetup.UpgradeWorldGeometryAtPath",
                    "-foxgeometry-root", str(scratch), "-logFile", str(log)], check=True)
    result_dir = resolve_world(scratch)
    result = read_manifest(result_dir)
    assert result["valleyProps"] == props, "Перестановка изменила записи или идентификаторы"
    assert result["overlaps"] == edited["overlaps"]
    assert raw_grids(result_dir) == raw_grids(source_dir)
    assert raw_parts(result_dir) == raw_parts(source_dir)
    assert polygon_arrays(result_dir) == polygon_arrays(source_dir)
    assert (result_dir / "build.bin").read_bytes() == build
    print(f"Переставлены две запечённые записи, перенесено {changed} клеток следа. "
          "Идентификаторы, стили, сетки и связи сохранены после повторного запекания.")


def check_valley_count(source, unity, project, scratch):
    source_dir = resolve_world(source)
    manifest = read_manifest(source_dir)
    assert manifest["version"] == 13
    scratch.mkdir(parents=True)
    edited = copy.deepcopy(manifest)
    for kind in ("StreetLamp", "Well", "Parasol"):
        prop = copy.deepcopy(next(p for p in edited["valleyProps"] if p["k"] == kind))
        edited["valleyProps"].append(prop)
    raw = (json.dumps(edited, ensure_ascii=False, separators=(",", ":")) + "\n").encode()
    generation = hashlib.sha256(raw).hexdigest()
    root = scratch / "map"
    directory = root / "generations" / generation
    directory.mkdir(parents=True)
    for path in source_dir.iterdir():
        if path.is_file() and path.name not in ("world.json",) and not path.name.endswith(".meta"):
            shutil.copyfile(path, directory / path.name)
    (directory / "world.json").write_bytes(raw)
    (root / "active.txt").write_text(generation + "\n", encoding="ascii", newline="\n")
    log = scratch / "migration.log"
    subprocess.run([str(unity), "-batchmode", "-quit", "-projectPath", str(project),
                    "-executeMethod", "FoxLifeSetup.UpgradeWorldGeometryAtPath",
                    "-foxgeometry-root", str(root), "-logFile", str(log)], check=True)
    result = read_manifest(resolve_world(root))
    for prop in result["valleyProps"][-3:]:
        peers = [p for p in result["valleyProps"][:-3] if p["k"] == prop["k"] and p["s"] == prop["s"]]
        assert peers and prop["baked"]["i"] == peers[0]["baked"]["i"]
        assert prop["baked"]["id"] not in {p["baked"]["id"] for p in peers}
    print("Добавленные фонарь, колодец и зонтик получили отдельные идентификаторы и общие сетки.")


def check_repeat_migration(source, unity, project, scratch):
    source_dir = resolve_world(source)
    shutil.copytree(source, scratch)
    before_dir = resolve_world(scratch)
    before, manifest = raw_parts(before_dir), read_manifest(before_dir)
    meshes = polygon_arrays(before_dir)
    grids = raw_grids(before_dir)
    log = scratch.parent / (scratch.name + "-repeat.log")
    command = [str(unity), "-batchmode", "-quit", "-projectPath", str(project),
               "-executeMethod", "FoxLifeSetup.UpgradeWorldGeometryAtPath",
               "-foxgeometry-root", str(scratch), "-logFile", str(log)]
    result = subprocess.run(command, check=False)
    if result.returncode != 0 or not log.exists():
        raise AssertionError(f"Повторная миграция Unity завершилась с кодом {result.returncode}; журнал {log}")
    text = log.read_text(encoding="utf-8", errors="replace")
    assert "тестовая геометрия опубликована" in text and "Exception:" not in text and "error CS" not in text
    after_dir = resolve_world(scratch)
    after_manifest = read_manifest(after_dir)
    assert manifest["version"] == after_manifest["version"] and manifest["version"] in (13, 14, 15, 16)
    if manifest["version"] >= 16:
        assert (before_dir / FOLIAGE_FILE).read_bytes() == (after_dir / FOLIAGE_FILE).read_bytes()
    assert manifest["strings"] == after_manifest["strings"]
    for old_site, new_site in zip(manifest["sites"], after_manifest["sites"]):
        for old_obj, new_obj in zip(old_site["objs"], new_site["objs"]):
            assert old_obj.get("components") == new_obj.get("components")
            if old_obj["k"] in {"BakedHouse", "BakedModel", "BakedRail", "BakedEditable", "BakedComposite"}:
                assert old_obj["i"] == new_obj["i"]
            if old_obj["k"] == "BakedRail":
                assert old_obj["i"] == new_obj["i"]
    assert before == raw_parts(after_dir), "Повторная миграция изменила Vox-модели"
    assert meshes == polygon_arrays(after_dir), "Повторная миграция изменила массивы полигональной геометрии"
    assert grids == raw_grids(after_dir), "Повторная миграция изменила редактируемые сетки"
    assert manifest["valleyProps"] == after_manifest["valleyProps"], "Повторная миграция изменила украшения долины"
    for a, b in zip(manifest["sites"], after_manifest["sites"]):
        for x, y in zip(a["objs"], b["objs"]):
            assert x.get("id") == y.get("id") and x.get("partIds") == y.get("partIds")
    print(f"Повторная миграция сохранила {len(before)} Vox-моделей и {len(meshes)} полигональных мешей.")


def check_balloon_with_balloon(source, unity, project, scratch):
    source_dir = resolve_world(source)
    shutil.copytree(source, scratch)
    manifest = read_manifest(source_dir)
    if manifest["version"] != 10:
        raise ValueError("Проверка BalloonTower требует исходную карту формата 10.")
    tower = next((si, oi, obj) for si, site in enumerate(manifest["sites"])
                 for oi, obj in enumerate(site["objs"])
                 if obj["k"] == "BakedModel" and
                 [manifest["strings"][i] for i in obj["i"][1:]] == ["Башня воздушных шаров"])
    parts = raw_parts(source_dir)
    part = PART_HEADER.unpack_from(parts[tower[2]["i"][0]])
    pos_x, _pos_y, pos_z = part[9:12]
    mutated = copy.deepcopy(manifest)
    recipe = {"k": "BalloonTower", "f": [pos_x, pos_z], "i": [1]}
    mutated["sites"][tower[0]]["objs"].append(recipe)
    world_bytes = (json.dumps(mutated, ensure_ascii=False, separators=(",", ":")) + "\n").encode("utf-8")
    generation = hashlib.sha256(world_bytes).hexdigest()
    generation_dir = scratch / "generations" / generation
    generation_dir.mkdir(parents=True)
    for path in source_dir.iterdir():
        if path.is_file() and path.name not in {"active.txt", "world.json"}:
            shutil.copyfile(path, generation_dir / path.name)
    (generation_dir / "world.json").write_bytes(world_bytes)
    (scratch / "active.txt").write_text(generation + "\n", encoding="ascii", newline="\n")
    log = scratch.parent / (scratch.name + "-migration.log")
    command = [str(unity), "-batchmode", "-quit", "-projectPath", str(project),
               "-executeMethod", "FoxLifeSetup.UpgradeWorldGeometryAtPath",
               "-foxgeometry-root", str(scratch), "-logFile", str(log)]
    subprocess.run(command, check=True)
    migrated_dir = resolve_world(scratch)
    result = read_manifest(migrated_dir)
    baked = result["sites"][tower[0]]["objs"][-1]
    assert baked["k"] == "BakedModel" and len(baked["i"]) == 3
    assert [result["strings"][i] for i in baked["i"][1:]] == ["Башня воздушных шаров", "Воздушный шар"]
    bob = [component for component in baked.get("components", []) if component["kind"] == "Bob"]
    assert len(bob) == 1 and bob[0]["part"] == 1
    assert len(raw_parts(migrated_dir)) == len(parts) + 2
    for si, site in enumerate(manifest["sites"]):
        for oi, obj in enumerate(site["objs"]):
            if obj["k"] not in {"BakedHouse", "BakedModel"}:
                continue
            copied = result["sites"][si]["objs"][oi]
            count = obj["i"][1] if obj["k"] == "BakedHouse" else len(obj["i"]) - 1
            assert parts[obj["i"][0]:obj["i"][0] + count] == raw_parts(migrated_dir)[
                copied["i"][0]:copied["i"][0] + count]
    print("BalloonTower withBalloon=true запечён двумя частями; Bob назначен шару, прежние модели совпали побайтно.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("before", type=Path, help="Корень исходной карты с active.txt")
    parser.add_argument("after", type=Path, help="Корень новой карты с active.txt")
    parser.add_argument("--changed-count-test", action="store_true",
                        help="Добавить огород или кемпинг и башню с шаром к копии исходной карты")
    parser.add_argument("--valley-count-test", action="store_true",
                        help="Добавить по одной записи трёх видов в копию карты 13 и проверить общие сетки")
    parser.add_argument("--reorder-valley-test", action="store_true",
                        help="Переставить запечённые украшения карты 15 и проверить идентификаторы")
    parser.add_argument("--repeat-migration-test", action="store_true",
                        help="Повторно мигрировать копию текущей карты и сравнить всю геометрию")
    parser.add_argument("--balloon-with-balloon-test", action="store_true",
                        help="Добавить BalloonTower с шаром в копию карты 10 и проверить её запекание")
    parser.add_argument("--repair-published-editable-indices", action="store_true",
                        help="Опубликовать новое поколение, меняя только индексы частей 12 сеток")
    parser.add_argument("--unity", type=Path, default=Path("D:/Unity/6000.5.5f1/Editor/Unity.exe"))
    parser.add_argument("--project", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--scratch", type=Path, default=Path("D:/FoxLife-geometry-test"),
                        help="Новая временная папка (по умолчанию на D:)")
    args = parser.parse_args()
    if args.repair_published_editable_indices:
        repair_published_editable_indices(args.after)
    check(args.before, args.after)
    if args.changed_count_test:
        if args.scratch.exists():
            parser.error(f"Временная папка должна быть новой: {args.scratch}")
        args.scratch.mkdir(parents=True)
        check_changed_count(args.before, args.unity, args.project, args.scratch)
    if args.valley_count_test:
        if args.scratch.exists():
            parser.error(f"Временная папка должна быть новой: {args.scratch}")
        check_valley_count(args.before, args.unity, args.project, args.scratch)
    if args.reorder_valley_test:
        if args.scratch.exists():
            parser.error(f"Временная папка должна быть новой: {args.scratch}")
        check_reordered_valley(args.after, args.unity, args.project, args.scratch)
    if args.repeat_migration_test:
        if args.scratch.exists():
            parser.error(f"Временная папка должна быть новой: {args.scratch}")
        check_repeat_migration(args.after, args.unity, args.project, args.scratch)
    if args.balloon_with_balloon_test:
        if args.scratch.exists():
            parser.error(f"Временная папка должна быть новой: {args.scratch}")
        check_balloon_with_balloon(args.before, args.unity, args.project, args.scratch)

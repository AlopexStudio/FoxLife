"""Проверка геометрии игровых домов и мебели без Unity.

python -B Tools/town_geometry.py Assets/StreamingAssets/World --compare КОРЕНЬ_ДО
"""
import argparse
import hashlib
import json
import math
import struct
from pathlib import Path

from world_generation import resolve_world
from test_foliage_geometry import Reader, inflate, require


def read_scene(raw):
    r = Reader(raw)
    magic, length, packed = r.unpack("<3i")
    require(magic == 0x314E5354 and 0 < length <= 128_000_000 and packed > 0, "Неверный заголовок долины.")
    scene = json.loads(inflate(r.take(packed), length))
    require(scene["version"] == 1, "Неизвестная версия геометрии долины.")
    count = r.integer()
    require(0 <= count <= 100_000, "Неверное число сеток.")
    grids = []
    for i in range(count):
        nx, ny, nz, size, x, y, z, length, packed = r.unpack("<3if3f2i")
        require(min(nx, ny, nz) > 0 and nx * ny * nz == length <= 6_000_000 and
                0 < size <= 1 and all(map(math.isfinite, (size, x, y, z))) and packed > 0,
                f"Неверный заголовок сетки {i}.")
        cells = inflate(r.take(packed), length)
        require(any(cells), f"Пустая сетка {i}.")
        grids.append(((nx, ny, nz, size, x, y, z), cells))
    r.end()
    return scene, grids


def check_scene(scene, grids, town):
    styles, nodes, meshes = (scene[k] for k in ("styles", "nodes", "meshes"))
    def index(i, items):
        return isinstance(i, int) and 0 <= i < len(items)
    def optional(i, items):
        return i == -1 or index(i, items)
    def vector(v, keys):
        return isinstance(v, dict) and all(math.isfinite(v[k]) for k in keys)
    for i, style in enumerate(styles):
        parts = style["parts"]
        require(0 < len(parts) <= 255 and all(p["name"] and p["style"] for p in parts), f"Стиль {i}.")
        require(style["kind"] in range(4), f"Вид стиля {i}.")
    for i, mesh in enumerate(meshes):
        require(mesh["parts"] > 0 and optional(mesh["grid"], grids), f"Меш {i}.")
        if mesh["grid"] >= 0:
            require(max(grids[mesh["grid"]][1]) <= mesh["parts"], f"Индекс части сетки {i}.")
        else:
            verts, normals, tris = mesh.get("vertices"), mesh.get("normals"), mesh.get("triangles")
            require(verts is not None and normals is not None and len(verts) == len(normals)
                    and len(tris) == mesh["parts"], f"Полигональный меш {i}.")
            for tri in tris:
                values = tri["values"]
                require(len(values) % 3 == 0 and all(index(v, verts) for v in values), f"Треугольники {i}.")
    for i, n in enumerate(nodes):
        require(-1 <= n["parent"] < i and optional(n["mesh"], meshes) and optional(n["colliderMesh"], meshes)
                and optional(n["style"], styles) and optional(n["ownStyle"], styles), f"Ссылки узла {i}.")
        require(vector(n["pos"], "xyz") and vector(n["scale"], "xyz") and vector(n["rot"], "xyzw")
                and abs(sum(n["rot"][k] ** 2 for k in "xyzw") - 1) < .002, f"Трансформация {i}.")
        if n["style"] >= 0:
            require(index(n["part"], styles[n["style"]]["parts"]), f"Часть узла {i}.")
        for material in n.get("materials") or []:
            s, p = divmod(material, 256)
            require(index(s, styles) and index(p, styles[s]["parts"]), f"Материал узла {i}.")
        if n["collider"] == 4:
            require(index(n["colliderMesh"], meshes), f"Коллайдер {i}.")
    occupied = set()
    rooms = scene["rooms"]
    for room in rooms:
        require(index(room["style"], styles) and styles[room["style"]]["kind"] == 1
                and room["level"] in (0, 1) and room["cells"], "Неверная комната.")
        for c in room["cells"]:
            key = (room["level"], c["x"], c["y"])
            require(key not in occupied, f"Повторная клетка комнаты {key}.")
            occupied.add(key)
    require(len(rooms) == len(town["rooms"]), "Число комнат не совпадает с town.foxtown.")
    source_edges = {(e["level"], e["x"], e["z"], int(e["v"])) for e in town["edges"]}
    actual_edges = {(e["level"], e["x"], e["z"], e["vertical"]) for e in scene["edges"]}
    require(actual_edges == source_edges and len(actual_edges) == len(scene["edges"]), "Рёбра не совпадают с town.foxtown.")
    for e in scene["edges"]:
        require(index(e["root"], nodes) and all(optional(e[k], nodes) for k in ("full", "cut", "opening"))
                and all(index(i, nodes) for i in e["slabs"] or []), "Неверная привязка стены.")
    for roof in scene["roofs"]:
        require(index(roof["node"], nodes) and optional(roof["room"], styles), "Неверная крыша.")
    for door in scene["doors"]:
        require(index(door["node"], nodes), "Неверная дверь.")
    furniture = scene["furniture"]
    require(len(furniture) == len(town["furniture"]), "Число предметов не совпадает с town.foxtown.")
    for i, (f, old) in enumerate(zip(furniture, town["furniture"])):
        require(f["id"] == old["id"] and index(f["style"], styles) and index(f["root"], nodes)
                and f["w"] > 0 and f["d"] > 0, f"Предмет {i}.")
        require(vector(f["position"], "xyz") and vector(f["scale"], "xyz") and vector(f["rotation"], "xyzw")
                and abs(sum(f["rotation"][k] ** 2 for k in "xyzw") - 1) < .002, f"Трансформация предмета {i}.")
        root = nodes[f["root"]]
        require(root["parent"] == -1 and root["anchor"] == 5 and root["arg"] == i
                and styles[f["style"]]["kind"] == 2, f"Привязка предмета {i}.")
        for slot in f["slots"]:
            require(vector(slot["pose"], "xyz") and math.isfinite(slot["yaw"])
                    and all(vector(c, "xy") for c in slot["stands"]), f"Место взаимодействия {i}.")
    return {"nodes": len(nodes), "meshes": len(meshes), "grids": len(grids),
            "rooms": len(rooms), "roomCells": len(occupied), "edges": len(scene["edges"]), "roofs": len(scene["roofs"]),
            "doors": len(scene["doors"]), "furniture": len(furniture),
            "slots": sum(len(f["slots"]) for f in furniture)}


def check_world(root, before=None):
    directory = resolve_world(root)
    manifest = json.loads((directory / "world.json").read_bytes())
    require(manifest["version"] == 17, "Нужна карта формата 17.")
    scene, grids = read_scene((directory / "town_geometry.bin").read_bytes())
    town = json.loads((directory / "town.foxtown").read_bytes())
    result = check_scene(scene, grids, town)
    if before:
        previous = resolve_world(before)
        for name in ("height.bin", "zone.bin", "ground.bin", "plants.bin", "build.bin",
                     "geometry.bin", "foliage.bin", "town.foxtown", "town_items.json"):
            require(hashlib.sha256((previous / name).read_bytes()).digest() ==
                    hashlib.sha256((directory / name).read_bytes()).digest(), f"Изменился слой {name}.")
        old = json.loads((previous / "world.json").read_bytes())
        for key in manifest:
            if key not in ("version", "sha256"):
                require(manifest[key] == old[key], f"Изменился слой манифеста {key}.")
    return result


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("world", type=Path)
    p.add_argument("--compare", type=Path)
    args = p.parse_args()
    print(json.dumps(check_world(args.world, args.compare), ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()

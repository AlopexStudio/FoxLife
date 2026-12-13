"""Проверка перехода FoxLife 0.56 → 0.57 на опубликованных картах."""

import argparse
from collections import Counter
import json
from pathlib import Path

from house_geometry import models
from world_generation import GEOMETRY_FILE, resolve_world


STATIC = frozenset("""
    ClockTower DomeHall Fountain Pier Boardwalk Barn HayBales GiantBlossom Gazebo
    Observatory Ruins TreeHouse RopeBridge MushroomHouse Burrow CaveArch
""".split())


def check(before, after):
    old_dir, new_dir = resolve_world(before), resolve_world(after)
    old, new = (json.loads((d / "world.json").read_bytes()) for d in (old_dir, new_dir))
    assert (old["version"], new["version"]) == (5, 6)
    assert old.keys() == new.keys()
    for key in old.keys() - {"version", "sha256", "sites", "strings"}:
        assert old[key] == new[key], key
    assert {k: v for k, v in old["sha256"].items() if k != "geometry"} == {
        k: v for k, v in new["sha256"].items() if k != "geometry"
    }
    assert old["strings"] == new["strings"][:len(old["strings"])]
    assert len(old["sites"]) == len(new["sites"])

    preserved, converted = set(), {}
    for site, (a, b) in enumerate(zip(old["sites"], new["sites"])):
        assert {k: v for k, v in a.items() if k != "objs"} == {k: v for k, v in b.items() if k != "objs"}
        assert len(a["objs"]) == len(b["objs"]), site
        for i, (src, dst) in enumerate(zip(a["objs"], b["objs"])):
            kind = src["k"]
            if kind in STATIC:
                assert dst["k"] == "BakedModel" and not dst["f"], (site, i, kind)
                converted[site, i] = kind
            elif kind == "BakedHouse":
                assert src["f"] == dst["f"] and src["k"] == dst["k"] and src["i"][1] == dst["i"][1]
                preserved.add((site, i))
            else:
                assert src == dst, (site, i, kind)
    assert len(converted) == 48 and set(converted.values()) == STATIC

    houses, counts, names = 0, Counter(), {}
    source = iter(models(old_dir))
    for model, mask, colors in models(new_dir):
        key = model["site"], model["object"]
        if key in preserved:
            assert (model, mask, colors) == next(source), key
            houses += 1
        else:
            kind = converted[key]
            counts[key] += 1
            names.setdefault(key, []).append(model["name"])
            assert model["shadows"] == (kind != "RopeBridge"), key
            site = key[0]
            site_kind = new["sites"][site]["kind"]
            if site_kind == "Stairs":
                depth = 1.7
            elif site_kind in {"Pier", "Boardwalk"}:
                depth = 1.25 + (site & 1) * 0.15
            elif site_kind in {"Bridge", "BridgeDeck", "GorgeBridge", "Platform", "TramStop"}:
                depth = 1.0
            else:
                depth = 0.3 + site % 3 * 0.22
            assert model["depth_bias"] == round(depth * 4) / 4, key
    assert next(source, None) is None and houses == 285
    for key, kind in converted.items():
        assert counts[key] == (2 if kind == "Barn" else 1), key
        if kind == "Barn":
            assert names[key] == ["Амбар", "Силос"], key

    old_bytes, new_bytes = ((d / GEOMETRY_FILE).stat().st_size for d in (old_dir, new_dir))
    new_models = sum(counts.values())
    print(f"Прежние слои и {houses} моделей домов совпали. "
          f"{len(converted)} записей {len(STATIC)} типов дали {new_models} моделей. "
          f"Слой: {old_bytes} → {new_bytes} Б (+{new_bytes - old_bytes} Б).")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("before", type=Path, help="Корень исходной карты с active.txt")
    parser.add_argument("after", type=Path, help="Корень новой карты с active.txt")
    args = parser.parse_args()
    check(args.before, args.after)

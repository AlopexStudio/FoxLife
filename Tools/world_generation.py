"""Открытие опубликованного поколения для инструментов картографии."""

import hashlib
import json
import re
from pathlib import Path


LAYER_FILES = {
    "height": "height.bin",
    "zone": "zone.bin",
    "ground": "ground.bin",
    "plants": "plants.bin",
    "build": "build.bin",
    "town": "town.foxtown",
    "town_items": "town_items.json",
}
GEOMETRY_FILE = "geometry.bin"
FOLIAGE_FILE = "foliage.bin"
VALLEY_BAKED_14 = frozenset(("StreetLamp", "Well", "Parasol"))
VALLEY_BAKED_15 = VALLEY_BAKED_14 | frozenset((
    "Pole", "Bunting", "FoxStatue", "LilyPads", "FlowerArch", "Mailbox", "Sign", "Awning", "Tent",
))


def requires_baked_valley(kind, version):
    return kind in (VALLEY_BAKED_15 if version >= 15 else VALLEY_BAKED_14 if version >= 14 else ())


def valley_baked_transform(prop):
    """Мировая трансформация Styleable с учётом двух концов гирлянды."""
    import math
    if prop["k"] != "Bunting":
        return [prop[k] for k in ("x", "y", "z", "yaw")]
    a = [prop[k] for k in ("x", "y", "z")]
    b = prop.get("a") or []
    if len(b) != 3 or not all(math.isfinite(v) for v in a + b):
        raise ValueError("У гирлянды должны быть две конечные точки.")
    return [(x + y) / 2 for x, y in zip(a, b)] + [
        math.degrees(math.atan2(b[0] - a[0], b[2] - a[2]))
    ]


def resolve_world(root):
    root = Path(root)
    pointer = root / "active.txt"
    try:
        with pointer.open("rb") as stream:
            raw = stream.read(66)
        if re.fullmatch(rb"[0-9a-f]{64}\n", raw) is None:
            raise ValueError(f"{pointer}: неверный указатель поколения")
        generation = raw[:-1].decode("ascii")
        directory = root / "generations" / generation
        manifest = directory / "world.json"
        data = manifest.read_bytes()
        if hashlib.sha256(data).hexdigest() != generation:
            raise ValueError(f"{manifest}: SHA-256 не совпадает с указателем")
        document = json.loads(data)
        version = document.get("version")
        if version not in (4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17):
            raise ValueError(f"{manifest}: несовместимая версия карты")
        layers = {**LAYER_FILES, "geometry": GEOMETRY_FILE} if version >= 5 else LAYER_FILES
        if version >= 16:
            layers = {**layers, "foliage": FOLIAGE_FILE}
        if version >= 17:
            layers = {**layers, "townGeometry": "town_geometry.bin"}
        for key, name in layers.items():
            path = directory / name
            digest = hashlib.sha256()
            with path.open("rb") as stream:
                for block in iter(lambda: stream.read(1024 * 1024), b""):
                    digest.update(block)
            if digest.hexdigest() != document["sha256"].get(key):
                raise ValueError(f"{path}: SHA-256 не совпадает с манифестом")
    except (OSError, ValueError, KeyError, TypeError, AttributeError) as error:
        raise SystemExit(f"Карта недоступна. {error}") from None
    return directory

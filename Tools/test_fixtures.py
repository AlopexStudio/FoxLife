"""Создать воспроизводимые файлы проверки на основе карты аудита №001."""

import argparse
import hashlib
import json
import subprocess
from pathlib import Path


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


def write_maps(root, files):
    for case in ("complete", "missing-manifest", "truncated-height"):
        folder = root / case
        folder.mkdir(parents=True)
        for name, data in files.items():
            if case == "missing-manifest" and name == "world.json":
                continue
            if case == "truncated-height" and name == "height.bin":
                data = data[:32]
            (folder / name).write_bytes(data)


def generate(output):
    files = {name: original(name) for name in WORLD_FILES}
    output.mkdir(parents=True)
    saves = output / "saves"
    saves.mkdir()
    write_saves(saves, files["town.foxtown"])
    write_maps(output / "maps", files)
    manifest = {
        "sourceCommit": BASE,
        "cases": {
            "saves/current.json": "Ручной падеж, желание с ID адресата, сохранённый ракурс",
            "saves/legacy-fields.json": "Желание только с именем, ракурс отсутствует",
            "saves/truncated.json": "Оборванный JSON",
            "maps/complete": "Полный комплект карты аудита",
            "maps/missing-manifest": "Отсутствует world.json",
            "maps/truncated-height": "Первые 32 байта height.bin",
        },
        "sha256": {file.relative_to(output).as_posix(): hashlib.sha256(file.read_bytes()).hexdigest()
                   for file in sorted(output.rglob("*")) if file.is_file()},
    }
    (output / "fixtures.json").write_bytes(as_json(manifest))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="Новая папка для фикстур")
    args = parser.parse_args()
    generate(args.output)

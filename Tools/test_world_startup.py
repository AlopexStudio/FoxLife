"""Проверить штатный запуск Windows-сборки после публикации, отказов и восстановления."""

import argparse
import shutil
import subprocess
from pathlib import Path


REJECT = (
    "missing-manifest", "missing-binary", "truncated-height", "corrupt-ground",
    "wrong-grid-size", "legacy-format", "bad-dimensions", "missing-layer", "bad-reference",
    "missing-town-items", "corrupt-town-items", "truncated-town-items", "bad-manifest-hash",
    "missing-pointer", "bad-pointer", "missing-generation",
    "missing-geometry", "truncated-geometry", "corrupt-geometry", "corrupt-geometry-stream",
    "bad-geometry-reference", "house-recipe",
    "missing-town-geometry", "truncated-town-geometry", "bad-town-geometry-signature", "bad-town-edges",
)
PUBLICATION = (
    "first", "success", "interrupt-height", "interrupt-ground", "interrupt-world", "interrupt-geometry", "interrupt-town_geometry",
    "after-validation", "switch-blocked", "corrupt-candidate", "retry", "abrupt-exit",
)


def run(build, fixtures, output, batch):
    output.mkdir(parents=True)
    copy = output / "player"
    shutil.copytree(build, copy, ignore=shutil.ignore_patterns("World"))
    world = copy / "FoxLife_Data" / "StreamingAssets" / "World"
    archive = output / "tested-worlds"
    archive.mkdir()

    def install(source):
        shutil.copytree(source, world)

    def archive_world(name):
        # Оба пути принадлежат только что созданной тестовой папке.
        for path in (world, archive / name):
            if not path.resolve().is_relative_to(output.resolve()):
                raise RuntimeError(f"Путь за пределами тестовой папки: {path}")
        world.rename(archive / name)

    def launch(name, reject=False):
        report = output / name
        player_log = output / f"{name}.log"
        args = [str(copy / "FoxLife.exe"), "-logFile", str(player_log), "-foxmap", str(report)]
        if reject:
            args += ["-batchmode", "-nographics"]
        elif batch:
            args += ["-batchmode"]
        result = subprocess.run(args, cwd=copy, timeout=300, check=False)
        log = (report / "run.log").read_text(encoding="utf-8-sig")
        if reject:
            ok = (result.returncode == 1 and "КАРТА МИРА запуск остановлен" in log
                  and "КАРТА МИРА загружена" not in log and "-worldbake" not in log)
        else:
            active = (world / "active.txt").read_text(encoding="ascii").strip()
            ok = (result.returncode == 0 and "КАРТА МИРА загружена" in log
                  and "КАРТА ошибка" not in log and (report / "worldplan.json").is_file()
                  and f"поколение карты {active}" in player_log.read_text(encoding="utf-8-sig"))
        if not ok:
            raise RuntimeError(f"{name}: код {result.returncode}, подробности в {player_log}")
        print(f"{name}: код {result.returncode}", flush=True)

    def restore(name, generation, expected_exit=0):
        player_log = output / f"{name}.log"
        args = [str(copy / "FoxLife.exe"), "-batchmode", "-nographics",
                "-logFile", str(player_log), "-worldrestore", str(world), generation]
        result = subprocess.run(args, cwd=copy, timeout=60, check=False)
        if result.returncode != expected_exit:
            raise RuntimeError(f"{name}: код {result.returncode}, подробности в {player_log}")
        print(f"{name}: код {result.returncode}", flush=True)

    maps = fixtures / "maps"
    good_generation = (maps / "complete" / "active.txt").read_text(encoding="ascii").strip()
    for case in (*REJECT, "empty-layers"):
        install(maps / case)
        launch(case, case in REJECT)
        if case in ("missing-pointer", "bad-pointer", "missing-generation"):
            restore(case + "-restore", good_generation)
            launch(case + "-restored")
        archive_world(case)

    for case in PUBLICATION:
        install(fixtures / "publication" / case)
        launch(case)
        if case == "success":
            previous = next(path.name for path in (world / "generations").iterdir()
                            if path.name != good_generation)
            restore("restore-unknown", "f" * 64, expected_exit=1)
            assert (world / "active.txt").read_bytes() == (good_generation + "\n").encode("ascii")
            restore("restore-previous", previous)
            launch("restored-previous")
        archive_world(case)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("fixtures", type=Path)
    parser.add_argument("output", type=Path, help="Новая папка для копии сборки и отчётов")
    parser.add_argument("--batch", action="store_true", help="Запускать без окна с графическим устройством")
    args = parser.parse_args()
    run(args.build.resolve(), args.fixtures.resolve(), args.output.resolve(), args.batch)

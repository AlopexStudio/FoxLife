"""Проверить отказ штатного загрузчика карты в отдельной копии Windows-сборки."""

import argparse
import shutil
import subprocess
from pathlib import Path


REJECT = (
    "missing-manifest", "missing-binary", "truncated-height", "corrupt-ground",
    "wrong-grid-size", "legacy-format", "bad-dimensions", "missing-layer", "bad-reference",
)


def run(build, fixtures, output):
    output.mkdir(parents=True)
    copy = output / "player"
    shutil.copytree(build, copy, ignore=shutil.ignore_patterns("World"))
    world = copy / "FoxLife_Data" / "StreamingAssets" / "World"
    world.mkdir(parents=True)
    for case in (*REJECT, "empty-layers"):
        for member in world.iterdir():
            member.unlink()
        for member in (fixtures / "maps" / case).iterdir():
            shutil.copyfile(member, world / member.name)

        report = output / case
        player_log = output / f"{case}.log"
        args = [str(copy / "FoxLife.exe"), "-logFile", str(player_log), "-foxmap", str(report)]
        if case in REJECT:
            args += ["-batchmode", "-nographics"]
        result = subprocess.run(args, cwd=copy, timeout=300, check=False)
        log = (report / "run.log").read_text(encoding="utf-8-sig")
        if case in REJECT:
            ok = (result.returncode == 1 and "КАРТА МИРА запуск остановлен" in log
                  and "КАРТА МИРА загружена" not in log and "-worldbake" not in log)
        else:
            ok = (result.returncode == 0 and "КАРТА МИРА загружена" in log
                  and "КАРТА ошибка" not in log and (report / "worldplan.json").is_file())
        if not ok:
            raise RuntimeError(f"{case}: код {result.returncode}, подробности в {player_log}")
        print(f"{case}: код {result.returncode}", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("fixtures", type=Path)
    parser.add_argument("output", type=Path, help="Новая папка для копии сборки и отчётов")
    args = parser.parse_args()
    run(args.build.resolve(), args.fixtures.resolve(), args.output.resolve())

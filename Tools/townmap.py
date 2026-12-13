# -*- coding: utf-8 -*-
"""
Планы домов Лисьей Долины из карты мира: каждый участок, каждый этаж — стены, двери, окна, ограды и каждая вещь.

Читает town.foxtown (город по умолчанию — участки, стены всех этажей, мебель) и town_items.json (клетки каждой вещи)
из папки карты. Пишет valley_houses.png: по строке на участок, по колонке на этаж (12 пкс на метр).

    python Tools/townmap.py [папка карты] [папка отчёта]
"""
import json, os, sys
from PIL import Image, ImageDraw, ImageFont

from world_generation import resolve_world

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MAP = resolve_world(sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, "Assets", "StreamingAssets", "World"))
OUT = sys.argv[2] if len(sys.argv) > 2 else os.path.join(ROOT, "WorldMap")
os.makedirs(OUT, exist_ok=True)

town = json.load(open(os.path.join(MAP, "town.foxtown"), encoding="utf-8-sig"))
items = json.load(open(os.path.join(MAP, "town_items.json"), encoding="utf-8-sig"))
KIND = {1: ((70, 60, 55), 3), 2: ((190, 120, 60), 3), 3: ((90, 160, 220), 3), 4: ((150, 110, 80), 2), 5: ((140, 170, 90), 1),
        6: ((160, 190, 100), 1), 7: ((150, 130, 110), 1), 8: ((150, 130, 110), 1), 9: ((190, 120, 60), 3), 10: ((90, 160, 220), 3),
        11: ((70, 60, 55), 2), 12: ((150, 110, 80), 2)}
K = 12
lots = [l for l in town["lots"] if not l.get("removed")]
levels = max([e["level"] for e in town["edges"]] + [i["level"] for i in items] + [0]) + 1
cw = max(l["w"] for l in lots) * K + 20
ch = max(l["h"] for l in lots) * K + 34
img = Image.new("RGB", (cw * levels + 220, ch * len(lots)), (248, 245, 238))
d = ImageDraw.Draw(img)
try:
    font = ImageFont.truetype("arial.ttf", 13); small = ImageFont.truetype("arial.ttf", 9)
except Exception:
    font = small = None
for li, lot in enumerate(lots):
    oy = li * ch
    d.text((cw * levels + 8, oy + 8), lot["name"], fill=(60, 40, 30), font=font)
    for lv in range(levels):
        ox = lv * cw + 10
        P = lambda x, z: (ox + (x - lot["x"]) * K, oy + 24 + (lot["z"] + lot["h"] - z) * K)
        d.rectangle([P(lot["x"], lot["z"] + lot["h"]), P(lot["x"] + lot["w"], lot["z"])], fill=(232, 240, 222), outline=(170, 180, 160))
        d.text((ox, oy + 6), f"этаж {lv + 1}", fill=(90, 90, 90), font=font)
        for it in items:
            if it["level"] != lv or not (lot["x"] <= it["x"] < lot["x"] + lot["w"] and lot["z"] <= it["z"] < lot["z"] + lot["h"]):
                continue
            a = P(it["x"], it["z"] + it["d"]); b = P(it["x"] + it["w"], it["z"])
            d.rectangle([a[0] + 1, a[1] + 1, b[0] - 1, b[1] - 1], fill=(222, 196, 160), outline=(150, 110, 70))
            if small and it["w"] * it["d"] >= 2:
                d.text((a[0] + 2, a[1] + 1), it["name"][:10], fill=(90, 60, 40), font=small)
        for e in town["edges"]:
            if e["level"] != lv:
                continue
            x, z = e["x"], e["z"]
            if not (lot["x"] - 1 <= x <= lot["x"] + lot["w"] + 1 and lot["z"] - 1 <= z <= lot["z"] + lot["h"] + 1):
                continue
            col, wd = KIND.get(e["kind"], ((0, 0, 0), 1))
            # ребро: v — вертикальное (вдоль z) по линии x, иначе горизонтальное по линии z
            line = [P(x, z), P(x, z + 1)] if e["v"] else [P(x, z), P(x + 1, z)]
            d.line(line, fill=col, width=wd)
img.save(os.path.join(OUT, "valley_houses.png"))
print(f"планы домов долины: участков {len(lots)}, этажей до {levels}, вещей {len(items)}, рёбер {len(town['edges'])}")

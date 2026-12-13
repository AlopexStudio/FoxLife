# -*- coding: utf-8 -*-
"""
Проверка карты мира «Лисьей Жизни» без запуска игры.

Читает файлы карты (Assets/StreamingAssets/World: world.json, ground.bin, height.bin, zone.bin, plants.bin,
build.bin) — те же, из которых игра строит остров, — и проверяет каждый столбик земли (25 см), каждое растение
и след каждой постройки. Пишет problems.txt (номер, вид, место, описание), check_overview.jpg (1 пкс = 1 м,
проблемы кольцами с номерами) и крупные виды проблем check_NN.png (1 пкс = 1 столбик 25 см).

    python Tools/worldcheck.py [папка карты] [папка отчёта]

Нужны numpy, scipy и pillow (pip install numpy scipy pillow).
"""
import json, os, sys, struct, zlib, math
import numpy as np
from scipy import ndimage
from PIL import Image, ImageDraw, ImageFont

from world_generation import resolve_world

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MAP = resolve_world(sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, "Assets", "StreamingAssets", "World"))
OUT = sys.argv[2] if len(sys.argv) > 2 else os.path.join(ROOT, "WorldMap", "check")
os.makedirs(OUT, exist_ok=True)

S, MINY, REGION = 0.25, -2.0, 256
WATER = -0.25
SURF = ["Grass", "Road", "Curb", "Gravel", "Path", "Sand", "Plaza", "Forest", "Rock", "Snow", "Wild", "Meadow", "PathX",
        "Field", "Lavender", "Blossom", "Glow", "Elder", "Beach", "Sunflower", "Plowed", "Pebble", "Dirt", "Heather",
        "Flag", "Boards", "Petal", "Shell", "Slate", "Mossy", "Straw", "SnowPath"]
SURF_COL = {"Grass": "#9ACB7C", "Road": "#CDBFA6", "Curb": "#B9B2A6", "Gravel": "#C2B49A", "Path": "#E2D6C1", "Sand": "#E8D9A8",
            "Plaza": "#D8CBB2", "Forest": "#6F9A55", "Rock": "#9C979A", "Snow": "#F4F7FA", "Wild": "#B9D48A", "Meadow": "#A9D488",
            "PathX": "#E2D6C1", "Field": "#E8C860", "Lavender": "#9F86D0", "Blossom": "#D8B0C4", "Glow": "#7FA79A", "Elder": "#5E8A4E",
            "Beach": "#F0E2B6", "Sunflower": "#E8C030", "Plowed": "#A88566", "Pebble": "#B5ADA0", "Dirt": "#B49A78", "Heather": "#B08AB8",
            "Flag": "#D3CABC", "Boards": "#A77B53", "Petal": "#E9D0D4", "Shell": "#F4EEE3", "Slate": "#8E99A3", "Mossy": "#9AA592", "Straw": "#D4B270", "SnowPath": "#D3DAE4"}
WAYS = {SURF.index(n) for n in ("Road", "Curb", "Gravel", "Path", "PathX", "Plaza", "Dirt", "Flag", "Boards", "Petal", "Shell", "Slate", "Mossy", "Straw", "SnowPath")}
PLANT = ["Tree", "Pine", "Blossom", "Elder", "Shroom", "Bush", "Orchard", "Birch", "Flowers", "Rock", "Reed", "Palm", "Willow"]
# постройки, которые не стоят на земле всем низом (мосты, перроны, шары, корабли, парящие острова…)
NOT_ON_GROUND = {"Ship", "Balloon", "TramCarOn", "Rails", "SkyIslet", "RopeBridge", "Pier", "Bridge", "BridgeDeck", "Platform",
                 "Ruins", "ValleyStop", "Stairs", "Spring", "BalloonTower", "CaveArch", "HotSpring", "TreeHouse", "Crystals",
                 "StreetLamp", "Signpost", "Valley:Флажки", "Valley:Кувшинки", "Valley:Фонарь", "Valley:Вывеска", "Valley:Маркиза",
                 "Valley:Зонтик", "Valley:Купол обсерватории", "ValleyBridge", "Boardwalk", "GorgeBridge", "Funicular"}
PASSABLE = {"Bridge", "BridgeDeck", "RopeBridge", "Stairs", "CaveArch", "Pier", "Platform", "Rails", "TramStop", "ValleyStop",
            "Balloon", "Ship", "SkyIslet", "TramCarOn", "StreetLamp", "Signpost", "Spring", "ValleyBridge", "Valley:Флажки",
            "Valley:Кувшинки", "Boardwalk", "GorgeBridge", "Funicular"}


def inflate(b):
    return zlib.decompress(b, -15)


# ================= загрузка =================

with open(os.path.join(MAP, "world.json"), encoding="utf-8-sig") as f:
    W = json.load(f)
X0, Z0, IW, IH = W["x0"], W["z0"], W["w"], W["h"]
CX, CZ = IW * 4, IH * 4
RX, RZ = (CX + REGION - 1) // REGION, (CZ + REGION - 1) // REGION

hcm = np.frombuffer(inflate(open(os.path.join(MAP, "height.bin"), "rb").read()), dtype="<i2").reshape(IH + 1, IW + 1).astype(np.int64)
hgrid = hcm / 100.0


def predict_top(i, k):
    """Верх столбика по сетке высот 1 м — целочисленно, как WorldFile.PredictTop в игре."""
    gi, gk, tx, tz = i >> 2, k >> 2, 2 * (i & 3) + 1, 2 * (k & 3) + 1
    a, b, c, e = hcm[gk, gi], hcm[gk, gi + 1], hcm[gk + 1, gi], hcm[gk + 1, gi + 1]
    v = a * (8 - tx) * (8 - tz) + b * tx * (8 - tz) + c * (8 - tx) * tz + e * tx * tz + 200 * 64 + 800
    return np.maximum(v, 0) // 1600
zgrid = np.frombuffer(inflate(open(os.path.join(MAP, "zone.bin"), "rb").read()), dtype=np.uint8).reshape(IH // 2 + 1, IW // 2 + 1)

top = np.zeros((RZ * REGION, RX * REGION), dtype=np.int16)
surfb = np.zeros((RZ * REGION, RX * REGION), dtype=np.uint8)
gb = open(os.path.join(MAP, "ground.bin"), "rb").read()
n = struct.unpack_from("<i", gb, 0)[0]
offs = struct.unpack_from("<%di" % (n + 1), gb, 4)
head = 4 + (n + 1) * 4
N = REGION * REGION
for r in range(n):
    raw = np.frombuffer(inflate(gb[head + offs[r]: head + offs[r + 1]]), dtype=np.uint8)
    d = (raw[:N].astype(np.int32) | (raw[N:2 * N].astype(np.int32) << 8)).astype(np.uint16).astype(np.int16).astype(np.int64).reshape(REGION, REGION)
    rx, rz = r % RX, r // RX
    kk, ii = np.meshgrid(np.arange(rz * REGION, (rz + 1) * REGION), np.arange(rx * REGION, (rx + 1) * REGION), indexing="ij")
    ok = (ii < CX) & (kk < CZ)
    pred = np.zeros_like(d)
    pred[ok] = predict_top(ii[ok], kk[ok])
    top[rz * REGION:(rz + 1) * REGION, rx * REGION:(rx + 1) * REGION] = np.where(ok, pred + d, 0).astype(np.int16)
    surfb[rz * REGION:(rz + 1) * REGION, rx * REGION:(rx + 1) * REGION] = raw[2 * N:].reshape(REGION, REGION)
top, surfb = top[:CZ, :CX], surfb[:CZ, :CX]
surf = surfb & 31
ground = MINY + top.astype(np.float32) * S          # верх земли каждого столбика, м
wet = ground < WATER - 0.05                           # под водой моря и озёр

pb = inflate(open(os.path.join(MAP, "plants.bin"), "rb").read())
TX, TZ = IW // 64, IH // 64
plants = []  # (x, y, z, вид, размер)
pos = 4
for t in range(struct.unpack_from("<i", pb, 0)[0]):
    c = struct.unpack_from("<i", pb, pos)[0]; pos += 4
    rec = np.frombuffer(pb, dtype=np.dtype([("x", "<u2"), ("z", "<u2"), ("y", "<i2"), ("k", "u1"), ("s", "u1"), ("yaw", "u1"), ("sc", "u1")]), count=c, offset=pos)
    pos += c * 10
    x0, z0 = X0 + (t % TX) * 64, Z0 + (t // TX) * 64
    for p in rec:
        plants.append((x0 + p["x"] / 1000.0, p["y"] / 100.0, z0 + p["z"] / 1000.0, int(p["k"]), p["sc"] / 100.0))
plants = np.array(plants, dtype=np.float64) if plants else np.zeros((0, 5))

fw, fh = IW * 2, IH * 2
bb = np.frombuffer(inflate(open(os.path.join(MAP, "build.bin"), "rb").read()), dtype=np.uint8)
fsite = np.frombuffer(bb[:fw * fh * 2].tobytes(), dtype="<u2").reshape(fh, fw)
flo = np.frombuffer(bb[fw * fh * 2:fw * fh * 4].tobytes(), dtype="<i2").reshape(fh, fw) / 100.0
fhi = np.frombuffer(bb[fw * fh * 4:].tobytes(), dtype="<i2").reshape(fh, fw) / 100.0
sites = list(W["sites"])
# украшения долины — после мест острова (тот же порядок, что в build.bin)
for v in W.get("valleyProps", []):
    sites.append({"kind": "ValleyBridge" if v.get("bridge") else "Valley:" + v["name"], "x": v["x"], "z": v["z"], "way": False})

print(f"карта: остров {IW}×{IH} м, столбиков {CX}×{CZ}, растений {len(plants)}, мест {len(sites)}, клеток построек {(fsite > 0).sum()}")


def col(x, z):
    return int(math.floor((x - X0) / S)), int(math.floor((z - Z0) / S))


def g_at(x, z):
    i, k = col(x, z)
    i, k = min(max(i, 0), CX - 1), min(max(k, 0), CZ - 1)
    return float(ground[k, i])


def h_at(x, z):
    fx, fz = min(max(x - X0, 0), IW - 0.001), min(max(z - Z0, 0), IH - 0.001)
    i, k = int(fx), int(fz); tx, tz = fx - i, fz - k
    a = hgrid[k, i] + (hgrid[k, i + 1] - hgrid[k, i]) * tx
    b = hgrid[k + 1, i] + (hgrid[k + 1, i + 1] - hgrid[k + 1, i]) * tx
    return a + (b - a) * tz


def site_at(x, z):
    i, k = int(math.floor((x - X0) * 2)), int(math.floor((z - Z0) * 2))
    if 0 <= i < fw and 0 <= k < fh and fsite[k, i]:
        return (int(fsite[k, i]) & 0x7FFF) - 1, flo[k, i], fhi[k, i]
    return -1, 0.0, 0.0


def zone_at(x, z):
    return int(zgrid[min(max(int(round((z - Z0) / 2)), 0), zgrid.shape[0] - 1), min(max(int(round((x - X0) / 2)), 0), zgrid.shape[1] - 1)])


# ================= проверки =================

problems = []  # (вид, x, z, описание)


def P(kind, x, z, text):
    problems.append((kind, float(x), float(z), text))


def where(x, z):
    return f"{x:.0f},{z:.0f}"


def name_of(si):
    s = sites[si]
    return f"{s['kind']} в {where(s['x'], s['z'])}"


# 1. земля столбиков совпадает с сеткой высот (по ней ставятся вещи и идут пути)
ks = np.arange(2, CZ, 4); is_ = np.arange(2, CX, 4)
gm = ground[np.ix_(ks, is_)]
zz, xx = np.meshgrid(Z0 + (ks + 0.5) * S, X0 + (is_ + 0.5) * S, indexing="ij")
fx, fz = np.clip(xx - X0, 0, IW - 0.001), np.clip(zz - Z0, 0, IH - 0.001)
i0, k0 = fx.astype(int), fz.astype(int); tx, tz = fx - i0, fz - k0
hm = (hgrid[k0, i0] * (1 - tx) + hgrid[k0, i0 + 1] * tx) * (1 - tz) + (hgrid[k0 + 1, i0] * (1 - tx) + hgrid[k0 + 1, i0 + 1] * tx) * tz
bad = np.abs(gm - hm) > 0.4
if bad.any():
    kk, ii = np.argwhere(bad)[0]
    P("земля ≠ высоты", xx[kk, ii], zz[kk, ii], f"верх столбиков расходится с сеткой высот в {bad.sum()} точках (первая {where(xx[kk, ii], zz[kk, ii])}: {gm[kk, ii]:.2f} против {hm[kk, ii]:.2f})")

# 1б. прямые уступы рельефа: ступень выше 1,5 м, тянущаяся по прямой дальше 15 м, — след рамки или обрезанной маски
# (природа так не режет: обрывы извилистые). Сетка высот 1 м, перепад между соседями
dzh = np.abs(np.diff(hgrid, axis=0)); dxh = np.abs(np.diff(hgrid, axis=1))
for arr, axis_name in ((dzh, "z"), (dxh, "x")):
    lab, nlab = ndimage.label(arr > 1.5)
    if nlab == 0: continue
    objs = ndimage.find_objects(lab)
    for li, sl in enumerate(objs):
        if sl is None: continue
        ys, xs = np.nonzero(lab[sl] == li + 1)
        if len(ys) < 15: continue
        ys = ys + sl[0].start; xs = xs + sl[1].start
        span = max(np.ptp(ys), np.ptp(xs))
        if span < 15: continue
        # прямизна: разброс поперёк главного направления
        pts2 = np.stack([xs, ys], 1).astype(float); pts2 -= pts2.mean(0)
        ev = np.linalg.eigvalsh(np.cov(pts2.T)) if len(pts2) > 2 else np.array([0, 1])
        if np.sqrt(max(ev[0], 0)) < 0.8:
            cx, cz = X0 + xs.mean(), Z0 + ys.mean()
            if h_at(cx, cz) < 0.5: continue  # берег у воды
            P("прямой уступ", cx, cz, f"уступ рельефа выше 1,5 м по прямой на {span} м у {where(cx, cz)} — шов, а не природа")

# пути карты (дороги, тропинки, улицы) — маска по столбикам из векторов карты
wimg = Image.new("1", (CX, CZ), 0)
wd = ImageDraw.Draw(wimg)


def draw_way(p, half):
    pts = [((p[j] - X0) / S, (p[j + 1] - Z0) / S) for j in range(0, len(p), 2)]
    if len(pts) > 1: wd.line(pts, fill=1, width=max(1, int(round(2 * half / S))))


for r_ in W["roads"]: draw_way(r_["p"], 1.5)
for l_ in W["lanes"]: draw_way(l_["p"], 0.75)
for r_ in W.get("valleyStreets", []): draw_way(r_["p"], r_.get("half") or 1.0)
# улицы поселений — пути по трафику (дороги и тропы); «streets» карты — только коридоры застройки
for pl_ in W.get("plazas", []):
    q = pl_["p"]
    if len(q) >= 6: wd.polygon([((q[j] - X0) / S, (q[j + 1] - Z0) / S) for j in range(0, len(q), 2)], fill=1)
waymask = np.array(wimg, dtype=bool)
# ступеньки и мосты — свой настил над землёй: там земля под путём может идти уступами
stairs_ids = np.array([j + 1 for j, s_ in enumerate(sites) if s_["kind"] in PASSABLE], dtype=np.int32)
deck = np.isin((fsite.astype(np.int32) & 0x7FFF), stairs_ids)
deck_c = np.repeat(np.repeat(deck, 2, axis=0), 2, axis=1)[:CZ, :CX]

# 2. ступени на путях: вдоль оси дороги, тропинки или улицы (и по краям проезжей части) соседние точки через 25 см
#    отличаются больше чем на 0,5 м. Участки тропинок со ступеньками и настилы мостов пропускаем.
def walk_seg(p, step):
    pts = [(p[j], p[j + 1]) for j in range(0, len(p), 2)]
    for si_, ((ax, az), (bx, bz)) in enumerate(zip(pts, pts[1:])):
        L = math.hypot(bx - ax, bz - az)
        m = max(1, int(L / step))
        for j in range(m):
            t = j / m
            yield si_, ax + (bx - ax) * t, az + (bz - az) * t, (bx - ax) / max(L, 1e-6), (bz - az) / max(L, 1e-6)


def on_deck(x, z):
    i, k = int(math.floor((x - X0) * 2)), int(math.floor((z - Z0) * 2))
    return 0 <= i < fw and 0 <= k < fh and bool(deck[k, i])


cliff_seen = set()
for kind, lst, half in (("дорога", W["roads"], 1.5), ("тропинка", W["lanes"], 0.0)):
    for ln in lst:
        hw = (ln.get("half") or 2.0) if half is None else half
        stairs = set(ln.get("stairs") or [])
        for off in ((0.0,) if hw <= 0 else (0.0, -hw * 0.5, hw * 0.5)):
            prev = None
            for si_, x, z, dx, dz in walk_seg(ln["p"], 0.25):
                x, z = x - dz * off, z + dx * off
                if si_ in stairs or si_ - 1 in stairs or si_ + 1 in stairs or on_deck(x, z):
                    prev = None; continue
                g = g_at(x, z)
                if g < WATER: prev = None; continue
                if prev is not None and abs(g - prev) > 0.55:
                    key = (int(x // 16), int(z // 16))
                    if key not in cliff_seen:
                        cliff_seen.add(key)
                        P("обрыв на пути", x, z, f"{kind} «{ln.get('name', '')}» в {where(x, z)}: уступ {abs(g - prev):.2f} м на пути")
                prev = g

# 3. постройки: стоит ли низ на земле, не слиплись ли с соседями
base_gap = {}
occ = fsite > 0
ks2, is2 = np.nonzero(occ)
gx = np.clip(((is2 + 0.5) / 2.0 / S).astype(int), 0, CX - 1); gz = np.clip(((ks2 + 0.5) / 2.0 / S).astype(int), 0, CZ - 1)
gcell = ground[gz, gx]
sid = (fsite[ks2, is2].astype(np.int32) & 0x7FFF) - 1
lo = flo[ks2, is2]
order = np.argsort(sid, kind="stable")
sid_s, lo_s, g_s, k_s, i_s = sid[order], lo[order], gcell[order], ks2[order], is2[order]
bounds = np.flatnonzero(np.diff(sid_s)) + 1
for a, b in zip(np.r_[0, bounds], np.r_[bounds, len(sid_s)]):
    si = int(sid_s[a]); s = sites[si]
    if s["kind"] in NOT_ON_GROUND or s.get("way"): continue
    l, g = lo_s[a:b], g_s[a:b]
    base = l <= l.min() + 0.3                    # низ постройки (фундамент, ножки)
    gap = l[base] - g[base]
    fl = gap > 0.3
    if fl.sum() >= max(3, 0.12 * base.sum()):
        j = np.argmax(np.where(fl, gap, -1))
        x, z = X0 + (i_s[a:b][base][j] + 0.5) / 2, Z0 + (k_s[a:b][base][j] + 0.5) / 2
        P("висит", x, z, f"{name_of(si)}: низ над землёй до {gap.max():.2f} м ({fl.sum()} из {base.sum()} клеток основания)")
for ov in W.get("overlaps", []):
    a_, b_, c_ = ov["a"], ov["b"], ov["cells"]
    if a_ >= len(sites) or b_ >= len(sites): continue
    ka, kb = sites[a_]["kind"], sites[b_]["kind"]
    if ka in PASSABLE or kb in PASSABLE or c_ < 4: continue
    if ka == kb and ka in ("Crystals", "TreeHouse", "Valley:Валун", "Valley:Куст"): continue  # друзы, рощицы, груды валунов
    if "Valley:Древнее дерево" in (ka, kb): continue  # крона великана высоко над площадью
    x, z = (sites[a_]["x"] + sites[b_]["x"]) / 2, (sites[a_]["z"] + sites[b_]["z"]) / 2
    P("слиплись", x, z, f"{name_of(a_)} и {name_of(b_)}: {c_} клеток 0,5 м заняты обеими")

# 4. растения: в постройке, на дороге, в воде, висят или утонули
pk = {"висит": 0, "в земле": 0, "в постройке": 0, "на пути": 0, "в воде": 0}
first = {}
for x, y, z, k, sc in plants:
    k = int(k); name = PLANT[k]
    i, kk = col(x, z)
    if not (0 <= i < CX and 0 <= kk < CZ): continue
    g = ground[kk, i]
    expect = g - (0.3 if name == "Rock" else 0.05 if name in ("Flowers", "Reed") else 0.0)
    why = None
    si, blo, bhi = site_at(x, z)
    if si >= 0 and sites[si]["kind"] not in ("Stairs",) and bhi > y + 0.2: why = "в постройке"
    elif waymask[kk, i] and name not in ("Flowers",): why = "на пути"
    elif wet[kk, i] and name != "Reed": why = "в воде"
    elif y > expect + 0.3: why = "висит"
    elif y < expect - 0.45: why = "в земле"
    if why:
        pk[why] += 1
        first.setdefault(why, []).append((x, z, name, y - g))
for why, lst in first.items():
    for x, z, name, dy in lst[:6]:
        P("растение " + why, x, z, f"{name} в {where(x, z)} {why} (до земли {dy:+.2f} м); всего таких {pk[why]}")

# 5. тропинки и дороги: по обрыву без ступенек, сквозь постройки
def walk(p, step=0.5, seg=False):
    pts = [(p[j], p[j + 1]) for j in range(0, len(p), 2)]
    for si_, ((ax, az), (bx, bz)) in enumerate(zip(pts, pts[1:])):
        L = math.hypot(bx - ax, bz - az)
        m = max(1, int(L / step))
        for j in range(m):
            t = j / m
            yield (si_, ax + (bx - ax) * t, az + (bz - az) * t) if seg else (ax + (bx - ax) * t, az + (bz - az) * t)


for kind, lst in (("тропинка", W["lanes"]), ("дорога", W["roads"])):
    for ln in lst:
        segs = list(walk(ln["p"], seg=True))
        pts = [(x, z) for _, x, z in segs]
        if len(pts) < 2: continue
        stairs = set(ln.get("stairs") or [])
        L = len(pts) * 0.5
        run, worst, at = 0.0, 0.0, None
        for j in range(1, len(pts)):
            (ax, az), (bx, bz) = pts[j - 1], pts[j]
            if segs[j][0] in stairs or segs[j - 1][0] in stairs:  # на ступеньках круто — для того они и есть
                run = 0.0; continue
            rise = abs(g_at(bx, bz) - g_at(ax, az))
            gr = rise / 0.5
            if gr > 0.85:
                if run == 0: at = (ax, az)
                run += rise; worst = max(worst, gr)
                if run > 2.5:
                    P(kind + " по обрыву", at[0], at[1], f"{kind} «{ln.get('name', '')}» в {where(*at)}: подъём {run:.1f} м при уклоне до {worst * 100:.0f} %")
                    break
            else:
                run = 0.0
        hit = None
        for j, (x, z) in enumerate(pts):
            if j * 0.5 < 8 or (len(pts) - j) * 0.5 < 8: continue  # концы — у дверей и построек
            si, blo, bhi = site_at(x, z)
            if si < 0 or sites[si]["kind"] in PASSABLE: continue
            if blo < g_at(x, z) + 2.0:
                hit = (x, z, si); break
        if hit:
            P(kind + " сквозь постройку", hit[0], hit[1], f"{kind} «{ln.get('name', '')}» проходит сквозь {name_of(hit[2])} в {where(hit[0], hit[1])}")

# 5б. у каждой двери дома — путь (тропинка, дорога, улица или мостки) в пределах 6 м,
#     а у каждых мостков дальний конец — у пути
def near_way(x, z, mask):
    ci, ck = col(x, z)
    a0, a1, b0, b1 = max(0, ci - 24), min(CX, ci + 25), max(0, ck - 24), min(CZ, ck + 25)
    return a1 > a0 and b1 > b0 and mask[b0:b1, a0:a1].any()


walk_ids = np.array([j + 1 for j, s_ in enumerate(sites) if s_["kind"] == "Boardwalk"], dtype=np.int32)
walk_c = np.repeat(np.repeat(np.isin((fsite.astype(np.int32) & 0x7FFF), walk_ids), 2, axis=0), 2, axis=1)[:CZ, :CX]
# мостки — связные куски настила; каждый кусок должен выходить к пути (тропинке, дороге, улице)
if walk_c.any():
    kk_, ii_ = np.nonzero(walk_c)
    k0_, k1_, i0_, i1_ = max(0, kk_.min() - 30), min(CZ, kk_.max() + 31), max(0, ii_.min() - 30), min(CX, ii_.max() + 31)
    wsub, msub = walk_c[k0_:k1_, i0_:i1_], waymask[k0_:k1_, i0_:i1_]
    lab, nlab = ndimage.label(wsub, structure=np.ones((3, 3)))
    near = ndimage.binary_dilation(msub, iterations=24)
    ok_lab = set(np.unique(lab[wsub & near]).tolist())
    for li in range(1, nlab + 1):
        if li in ok_lab: continue
        kk2, ii2 = np.nonzero(lab == li)
        x_, z_ = X0 + (i0_ + ii2.mean() + 0.5) * S, Z0 + (k0_ + kk2.mean() + 0.5) * S
        P("мостки никуда не ведут", x_, z_, f"мостки в {where(x_, z_)}: ни один их край не подходит к пути ближе 6 м")
access = waymask | walk_c
for h_ in W["homes"]:
    if not near_way(h_["dx"], h_["dz"], access):
        P("дом без тропинки", h_["dx"], h_["dz"], f"дом в {where(h_['x'], h_['z'])}: у двери ({where(h_['dx'], h_['dz'])}) нет ни тропинки, ни дороги ближе 6 м")

# 6. вода: ручей долины и ручьи острова — вода над дном и без ступенек
cr = W.get("creek")
if cr and cr.get("level"):
    cp = list(walk(cr["p"], 1.0)); lv = cr["level"]
    for j, (x, z) in enumerate(cp):
        if j >= len(lv): break
        g = g_at(x, z)
        if g > lv[j] - 0.05:
            P("ручей сухой", x, z, f"ручей долины в {where(x, z)}: дно {g:.2f} выше воды {lv[j]:.2f}"); break
    for j in range(len(lv) - 1):
        if lv[j] - lv[j + 1] > 0.35:
            x, z = cp[min(j, len(cp) - 1)]
            P("ручей ступенькой", x, z, f"ручей долины в {where(x, z)}: вода падает на {lv[j] - lv[j + 1]:.2f} м за метр"); break
for w in W["waterways"]:
    p = w["p"]; sf = w["surf"]
    for j in range(0, len(p) // 2, 3):
        x, z = p[2 * j], p[2 * j + 1]
        g = g_at(x, z)
        if g > sf[j] - 0.05:  # и у рек на уровне моря: дно выше воды — сухое русло
            P("ручей сухой", x, z, f"«{w['name']}» в {where(x, z)}: дно {g:.2f} выше воды {sf[j]:.2f}"); break

# 7. рельсы по земле: насыпь и выемка совпадают с землёй
for tl in W["trams"]:
    pts = tl["pts"]; mode = tl["mode"]
    for j in range(0, len(pts) // 3, 4):
        if j >= len(mode) or mode[j] != 0 or (tl.get("inValley") and j < len(tl["inValley"]) and tl["inValley"][j]): continue
        x, y, z = pts[3 * j], pts[3 * j + 1], pts[3 * j + 2]
        g = g_at(x, z)
        if abs(g - (y - 0.15)) > 0.7 and g > WATER:
            P("рельсы мимо земли", x, z, f"{tl['name']} в {where(x, z)}: рельсы {y:.2f}, земля {g:.2f}"); break

# ================= отчёт =================

with open(os.path.join(OUT, "problems.txt"), "w", encoding="utf-8") as f:
    for j, (k, x, z, t) in enumerate(problems):
        f.write(f"{j + 1}. [{k}] {t}\n")
    f.write(f"\nрастения: {pk}\n")
kinds = {}
for k, *_ in problems: kinds[k] = kinds.get(k, 0) + 1
print(f"проблем: {len(problems)} — " + ", ".join(f"{k} {v}" for k, v in sorted(kinds.items())))
print(f"растения: {pk}")


def hexc(h):
    return tuple(int(h[i:i + 2], 16) for i in (1, 3, 5))


pal = np.array([hexc(SURF_COL[s]) for s in SURF] + [(255, 0, 255)] * (32 - len(SURF)), dtype=np.float32)


def render(gr, sf, wt, step):
    """Картинка: цвет вида земли с тенью рельефа, вода синим. z растёт вверх."""
    rgb = pal[sf]
    dx = np.gradient(gr, axis=1) / step; dz = np.gradient(gr, axis=0) / step
    shade = np.clip(1.0 + (-dx * 0.6 + dz * 0.6) * 0.35, 0.55, 1.3)
    rgb = rgb * shade[..., None]
    depth = np.clip((WATER - gr) / 3.0, 0, 1)[..., None]
    rgb = np.where(wt[..., None], np.array([124, 196, 228]) * (1 - depth) + np.array([62, 134, 194]) * depth, rgb)
    return np.clip(rgb, 0, 255).astype(np.uint8)[::-1]


# обзор: 1 пкс = 1 м (столбик в середине метра)
ov = render(ground[2::4, 2::4], surf[2::4, 2::4], wet[2::4, 2::4], 1.0)
img = Image.fromarray(ov)
d = ImageDraw.Draw(img)
fm = fsite[1::2, 1::2] > 0
fid = (fsite[1::2, 1::2].astype(np.int32) & 0x7FFF) - 1
# растения долины, записанные украшениями (древнее дерево, кувшинки, цветочные арки) — цветом растений, а не построек
GREEN = {"Valley:Древнее дерево", "Valley:Кувшинки", "Valley:Цветочная арка", "Valley:Куст", "Valley:Живая изгородь", "Valley:Грибы"}
green_ids = np.array([i for i, st in enumerate(sites) if st["kind"] in GREEN] or [-5])
ys, xs = np.nonzero(fm[::-1])
gmask = np.isin(fid[::-1], green_ids)
for y, x in zip(ys, xs): img.putpixel((int(x), int(y)), (52, 110, 52) if gmask[y, x] else (150, 70, 60))
# дома Лисьей Долины — из города карты (town.foxtown): стены всех этажей
try:
    town = json.load(open(os.path.join(MAP, "town.foxtown"), encoding="utf-8-sig"))
    for e in town["edges"]:
        if e["kind"] not in (1, 2, 3, 4, 9, 10, 11, 12): continue
        x, z = e["x"], e["z"]
        a = (x - X0, IH - 1 - (z - Z0)); b = (x - X0 + (0 if e["v"] else 1), IH - 1 - (z + (1 if e["v"] else 0) - Z0))
        d.line([a, b], fill=(120, 50, 45), width=1)
except FileNotFoundError:
    pass
for x, y, z, k, sc in plants[::3]:
    if PLANT[int(k)] in ("Flowers", "Rock", "Reed"): continue
    img.putpixel((int(x - X0), int(IH - 1 - (z - Z0))), (52, 96, 52))
try:
    font = ImageFont.truetype("arial.ttf", 12)
except OSError:
    font = ImageFont.load_default()
for j, (k, x, z, t) in enumerate(problems):
    px, py = x - X0, IH - 1 - (z - Z0)
    d.ellipse([px - 7, py - 7, px + 7, py + 7], outline=(230, 30, 30), width=2)
    d.text((px + 8, py - 8), str(j + 1), fill=(200, 0, 0), font=font)
img.convert("RGB").save(os.path.join(OUT, "check_overview.jpg"), quality=88)

# крупные виды проблем: 1 пкс = 1 столбик (25 см), 40 × 40 м, ×3
HALF = 80
for j, (k, x, z, t) in enumerate(problems[:60]):
    ci, ck = col(x, z)
    a0, a1 = max(0, ci - HALF), min(CX, ci + HALF); b0, b1 = max(0, ck - HALF), min(CZ, ck + HALF)
    if a1 - a0 < 8 or b1 - b0 < 8: continue
    im = Image.fromarray(render(ground[b0:b1, a0:a1], surf[b0:b1, a0:a1], wet[b0:b1, a0:a1], S))
    dd = ImageDraw.Draw(im)
    fs = fsite[b0 // 2:b1 // 2, a0 // 2:a1 // 2] > 0
    for yy, xx in zip(*np.nonzero(fs)):
        px, py = (a0 // 2 + xx) * 2 - a0, (b1 - b0) - 1 - ((b0 // 2 + yy) * 2 - b0)
        dd.rectangle([px, py - 1, px + 1, py], fill=(150, 70, 60))
    for px_, y_, pz_, kk_, sc_ in plants:
        if abs(px_ - x) > 21 or abs(pz_ - z) > 21: continue
        u, v = (px_ - X0) / S - a0, (b1 - 1) - ((pz_ - Z0) / S - b0)
        r = 1 if PLANT[int(kk_)] in ("Flowers", "Reed") else 3
        dd.ellipse([u - r, v - r, u + r, v + r], outline=(30, 70, 30))
    u, v = ci - a0, (b1 - 1) - (ck - b0)
    dd.ellipse([u - 6, v - 6, u + 6, v + 6], outline=(230, 30, 30), width=1)
    im = im.resize((im.width * 3, im.height * 3), Image.NEAREST)
    ImageDraw.Draw(im).text((6, 6), f"{j + 1}. {t}"[:110], fill=(0, 0, 0), font=font)
    im.save(os.path.join(OUT, f"check_{j + 1:02d}.png"))
print("отчёт:", OUT)

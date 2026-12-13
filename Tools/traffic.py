# -*- coding: utf-8 -*-
"""
Трафик острова «Лисьей Жизни»: кто куда ходит и удобны ли им пути. Без запуска игры, по карте мира.

Читает world.json (дороги, улицы, тропы с шириной и трафиком, станции, дома и поездки модели трафика) и ищет:
  * длинные обходы — поездка по сети путей намного длиннее, чем по прямой (не хватает тропы или мостика);
  * поездки, для которых путь не нашёлся;
  * концы путей, которые никуда не ведут (не дверь, не место, не станция, не другой путь);
  * ширину не по трафику (широкая дорога, по которой почти не ходят, — и наоборот);
  * прямые «по линейке» (длинный кусок без изгиба) и изломы (поворот на 60° и больше на паре метров);
  * станции: сколько домов рядом (в 300 м), дома дальше 600 м от станций, станции слишком близко друг к другу.
Пишет WorldMap/traffic/traffic.txt (сводка и проблемы с номерами) и traffic_map.jpg (1 пкс = 1 м: ширина и цвет
линий — трафик, проблемы — кольцами с номерами).

    python Tools/traffic.py [папка карты] [папка отчёта]

Нужны numpy и pillow.
"""
import json, os, sys, math, heapq
import numpy as np
from PIL import Image, ImageDraw, ImageFont

from world_generation import resolve_world

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MAP = resolve_world(sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, "Assets", "StreamingAssets", "World"))
OUT = sys.argv[2] if len(sys.argv) > 2 else os.path.join(ROOT, "WorldMap", "traffic")
os.makedirs(OUT, exist_ok=True)

with open(os.path.join(MAP, "world.json"), encoding="utf-8-sig") as f:
    W = json.load(f)
X0, Z0, IW, IH = W["x0"], W["z0"], W["w"], W["h"]


def pts(flat):
    return [(flat[i], flat[i + 1]) for i in range(0, len(flat), 2)]


def half_of(t):
    """Ширина по трафику — та же формула, что в игре (Traffic.Half)."""
    return min(2.9, max(0.33, 0.33 + 0.5 * math.log(1 + max(0.0, t))))


# ---------- сеть путей: граф по точкам (узлы склеены через 1,5 м) ----------
paths = []  # (вид, имя, точки, ширина[], трафик)
for r in W["roads"]:
    p = pts(r["p"]); w = r.get("w") or [1.7] * len(p); t = r.get("t") or [10] * len(p)
    paths.append(("дорога", r["name"], p, w, sum(t) / max(1, len(t))))
# улицы поселений — те же пути по трафику (дороги и тропы); «streets» карты — только задуманные коридоры застройки
for l in W["lanes"]:
    p = pts(l["p"]); w = l.get("w") or [0.85] * len(p); t = (l.get("t") or [1])[0]
    paths.append(("тропа", l["name"], p, w, t))

CELL = 1.5
node_of = {}
nodes = []
adj = []


def node(q):
    key = (round(q[0] / CELL), round(q[1] / CELL))
    for dx in (-1, 0, 1):
        for dz in (-1, 0, 1):
            k = (key[0] + dx, key[1] + dz)
            if k in node_of:
                n = node_of[k]
                if (nodes[n][0] - q[0]) ** 2 + (nodes[n][1] - q[1]) ** 2 < CELL * CELL:
                    return n
    n = len(nodes); nodes.append(q); adj.append([]); node_of[key] = n
    return n


for kind, name, p, w, t in paths:
    prev = None
    for q in p:
        n = node(q)
        if prev is not None and prev != n:
            d = math.dist(nodes[prev], nodes[n])
            adj[prev].append((n, d)); adj[n].append((prev, d))
        prev = n
NP = np.array(nodes)
# мелкие разрывы: концы путей рядом с другими путями (стык тропы с улицей) — связываем
deg = [len(a) for a in adj]
from collections import defaultdict
grid = defaultdict(list)
for i, q in enumerate(nodes):
    grid[(int(q[0] // 8), int(q[1] // 8))].append(i)


def near_nodes(q, r):
    cx, cz = int(q[0] // 8), int(q[1] // 8)
    res = []
    for dx in range(-1 - int(r // 8), 2 + int(r // 8)):
        for dz in range(-1 - int(r // 8), 2 + int(r // 8)):
            for i in grid.get((cx + dx, cz + dz), ()):
                d = math.dist(nodes[i], q)
                if d <= r:
                    res.append((d, i))
    return sorted(res)


for i in range(len(nodes)):
    if deg[i] == 1:
        for d, j in near_nodes(nodes[i], 4.5):
            if j != i and all(j != a for a, _ in adj[i]):
                adj[i].append((j, d)); adj[j].append((i, d))
                break


def dijkstra(src, targets, limit):
    srcs = src if isinstance(src, list) else [(0.0, src)]
    dist = {}
    pq = []
    for d0, s0 in srcs:
        if d0 < dist.get(s0, 1e18): dist[s0] = d0; pq.append((d0, s0))
    heapq.heapify(pq)
    while pq:
        d, u = heapq.heappop(pq)
        if d > dist.get(u, 1e18) or d > limit:
            continue
        if u in targets:
            return d
        for v, w in adj[u]:
            nd = d + w
            if nd < dist.get(v, 1e18):
                dist[v] = nd; heapq.heappush(pq, (nd, v))
    return None


problems = []


def prob(kind, q, text):
    problems.append((kind, q, text))


# ---------- поездки: обходы и ненайденные ----------
trips = W.get("trips", [])
det = []
for tr in trips:
    a, b = (tr["ax"], tr["az"]), (tr["bx"], tr["bz"])
    if not tr["ok"]:
        prob("нет пути", a, f"поездка «{tr['why']}» ({tr['w']:.2f} в день): путь не нашёлся")
        continue
    na = near_nodes(a, 12); nb = near_nodes(b, 25)
    if not na or not nb:
        continue
    straight = math.dist(a, b)
    if straight < 40:
        continue
    d = dijkstra([(dd, j) for dd, j in na], {j for _, j in nb}, straight * 4 + 200)  # от всех узлов у двери
    if d is None:
        prob("разрыв сети", a, f"поездка «{tr['why']}»: по путям не дойти (до цели {straight:.0f} м по прямой)")
        continue
    ratio = d / straight
    det.append((ratio, tr, d))
    # Хельбинг: если обход по готовому пути длиннее срезки на ~30 %, лисички протопчут срезку сами —
    # у частой поездки такой обход значит, что в сети не хватает тропы (или мостика); у редкой — терпимо до ×2
    lim = 1.35 if tr['w'] >= 1 else 2.0
    if ratio > lim and straight > 60:
        prob("обход", a, f"поездка «{tr['why']}» ({tr['w']:.2f} в день): по путям {d:.0f} м, по прямой {straight:.0f} м (×{ratio:.1f}) — не хватает тропы или мостика?")

# ---------- концы путей ----------
ends_ok = []
for h in W["homes"]:
    ends_ok.append((h["dx"], h["dz"]))  # дверь
for tr in trips:
    ends_ok.append((tr["ax"], tr["az"])); ends_ok.append((tr["bx"], tr["bz"]))
for t in W["trams"]:
    for s in t["stations"]:
        ends_ok.append((s["x"], s["z"]))
ENDS = np.array(ends_ok) if ends_ok else np.zeros((0, 2))
for kind, name, p, w, t in paths:
    if kind == "улица":
        continue
    for q in (p[0], p[-1]):
        n = node(q)
        if len(adj[n]) > 1:
            continue
        if len(ENDS) and np.min(np.hypot(ENDS[:, 0] - q[0], ENDS[:, 1] - q[1])) < 16:
            continue
        prob("тупик", q, f"{kind} «{name}» обрывается в {q[0]:.0f},{q[1]:.0f} (не у двери, места или другого пути)")

# ---------- ширина не по трафику ----------
for kind, name, p, w, t in paths:
    if t < 0:
        continue
    want = half_of(t)
    have = sum(w) / len(w)
    if kind == "дорога":
        want = max(1.2, want)
    if have > want * 1.6 + 0.3:
        prob("ширина", p[len(p) // 2], f"{kind} «{name}» шире трафика: {have * 2:.1f} м при {t:.1f} проходах в день (нужно ~{want * 2:.1f} м)")

# ---------- прямые и изломы ----------
for kind, name, p, w, t in paths:
    if len(p) < 4:
        continue
    acc = [0.0]
    for i in range(1, len(p)):
        acc.append(acc[-1] + math.dist(p[i], p[i - 1]))
    # излом: поворот на ≥ 60° на отрезке ~3 м
    for i in range(2, len(p) - 2):  # у самых концов (примыкание к улице, дверь) — не в счёт
        a = (p[i][0] - p[i - 1][0], p[i][1] - p[i - 1][1]); b = (p[i + 1][0] - p[i][0], p[i + 1][1] - p[i][1])
        la, lb = math.hypot(*a), math.hypot(*b)
        if la < 0.3 or lb < 0.3 or la + lb > 6:
            continue
        ang = math.degrees(math.acos(max(-1, min(1, (a[0] * b[0] + a[1] * b[1]) / (la * lb)))))
        if ang >= 60 and kind != "улица":
            prob("излом", p[i], f"{kind} «{name}»: поворот на {ang:.0f}° в {p[i][0]:.0f},{p[i][1]:.0f}")
            break
    # прямая: кусок ≥ 70 м, отклонение от хорды < 0,6 м
    j = 0
    for i in range(len(p)):
        while acc[i] - acc[j] > 70:
            j += 1
        if acc[i] - acc[j] < 60 or i - j < 3:
            continue
        ax, az = p[j]; bx, bz = p[i]; L = math.hypot(bx - ax, bz - az)
        dev = max(abs((q[0] - ax) * (bz - az) - (q[1] - az) * (bx - ax)) / L for q in p[j:i + 1])
        if dev < 0.6:
            prob("по линейке", p[(i + j) // 2], f"{kind} «{name}»: {acc[i] - acc[j]:.0f} м почти без изгиба у {p[(i + j) // 2][0]:.0f},{p[(i + j) // 2][1]:.0f}")
            break

# ---------- станции ----------
homes = np.array([(h["x"], h["z"]) for h in W["homes"]]) if W["homes"] else np.zeros((0, 2))
stations = [(s["name"], s["x"], s["z"]) for t in W["trams"] for s in t["stations"]]
lines = []
for nm, x, z in stations:
    c = int(np.sum(np.hypot(homes[:, 0] - x, homes[:, 1] - z) < 300)) if len(homes) else 0
    lines.append(f"станция «{nm}»: домов в 300 м — {c}")
    if c < 3:
        prob("станция", (x, z), f"у станции «{nm}» в 300 м всего {c} домов — нужна ли она здесь?")
for i in range(len(stations)):
    for j in range(i + 1, len(stations)):
        d = math.dist(stations[i][1:], stations[j][1:])
        if d < 200 and stations[i][0] != stations[j][0]:
            prob("станции рядом", stations[i][1:], f"станции «{stations[i][0]}» и «{stations[j][0]}» в {d:.0f} м друг от друга")
if len(stations) and len(homes):
    st = np.array([(x, z) for _, x, z in stations])
    far = [h for h in homes if np.min(np.hypot(st[:, 0] - h[0], st[:, 1] - h[1])) > 600]
    lines.append(f"домов дальше 600 м от станций: {len(far)} из {len(homes)}")

# ---------- отчёт ----------
tot = {}
for kind, name, p, w, t in paths:
    L = sum(math.dist(p[i], p[i - 1]) for i in range(1, len(p)))
    tot[kind] = tot.get(kind, 0) + L
with open(os.path.join(OUT, "traffic.txt"), "w", encoding="utf-8") as f:
    f.write(f"Карта: {W.get('baked', '?')}\n")
    f.write("Длина путей: " + ", ".join(f"{k} {v / 1000:.1f} км" for k, v in tot.items()) + "\n")
    f.write(f"Поездок {len(trips)}, в день проходов {sum(t['w'] for t in trips):.0f}; обход в среднем ×{np.mean([d[0] for d in det]) if det else 0:.2f}\n")
    for l in lines:
        f.write(l + "\n")
    f.write(f"\nПроблем: {len(problems)}\n")
    for i, (k, q, t) in enumerate(problems):
        f.write(f"{i + 1}. [{k}] {t}\n")
print(f"трафик: путей {len(paths)}, поездок {len(trips)}, проблем {len(problems)}")
from collections import Counter
print(Counter(k for k, _, _ in problems))

# ---------- картинка ----------
img = Image.new("RGB", (IW, IH), (233, 238, 228))
dr = ImageDraw.Draw(img)


def P(q):
    return (q[0] - X0, IH - 1 - (q[1] - Z0))


for kind, name, p, w, t in sorted(paths, key=lambda x: x[4]):
    tt = t if t >= 0 else 6
    k = min(1.0, math.log(1 + tt) / math.log(60))
    col = (int(200 - 150 * k), int(170 - 120 * k), int(110 - 80 * k)) if kind != "улица" else (120, 110, 100)
    width = max(1, int(round(2 * sum(w) / len(w))))
    dr.line([P(q) for q in p], fill=col, width=width)
for nm, x, z in stations:
    dr.ellipse([P((x, z))[0] - 4, P((x, z))[1] - 4, P((x, z))[0] + 4, P((x, z))[1] + 4], outline=(200, 30, 30), width=2)
for h in W["homes"]:
    q = P((h["x"], h["z"]))
    dr.rectangle([q[0] - 1, q[1] - 1, q[0] + 1, q[1] + 1], fill=(90, 60, 40))
try:
    font = ImageFont.truetype("arial.ttf", 12)
except Exception:
    font = None
for i, (k, q, t) in enumerate(problems):
    c = P(q)
    dr.ellipse([c[0] - 7, c[1] - 7, c[0] + 7, c[1] + 7], outline=(220, 40, 160), width=2)
    dr.text((c[0] + 8, c[1] - 8), str(i + 1), fill=(160, 20, 110), font=font)
img.save(os.path.join(OUT, "traffic_map.jpg"), quality=88)

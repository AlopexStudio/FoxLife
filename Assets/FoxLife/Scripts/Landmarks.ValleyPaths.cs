using System;
using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Пути Лисьей Долины после правок в меню города. Карта запечена с участками по умолчанию; если список участков
    /// изменился (участок добавили, снесли, передвинули, в пустой въехала семья или дом опустел), тропы и улицы долины
    /// пересчитываются по тем же правилам, что при запекании (<see cref="PlanTrails"/>): походы в гости из каждого
    /// жилого дома в каждый, к общественным местам, к краю долины — туда, где в неё входят пути острова (их трафик —
    /// из карты). Считается один раз при загрузке города (и при перестройке после правки), а не во время игры.
    /// Земля перекрашивается только там, где тропы изменились (<see cref="Town.SetPathLive"/>).
    /// </summary>
    public partial class Landmarks
    {
        static List<WorldGraph.Lane> bakedLanes;
        static string bakedSig, appliedSig;

        /// <summary>Подпись списка участков: что влияет на пути (где участок, какой, живут ли там).</summary>
        static string LotSig(IList<(RectInt r, LotKind k, bool lived, bool removed)> l)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var x in l)
            {
                if (x.removed) { sb.Append("-;"); continue; }
                sb.Append(x.r.x).Append(',').Append(x.r.y).Append(',').Append(x.r.width).Append(',').Append(x.r.height).Append(',').Append((int)x.k).Append(x.lived ? "+" : "o").Append(';');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Участки города заданы (загрузка или перестройка): если они отличаются от запечённых в карту — пути долины
        /// считаются заново; если совпадают — пути из карты. lived[i] — на участке живут (или стоит дом).
        /// </summary>
        public static void UpdateValleyPaths(bool[] lived)
        {
            if (!WorldFile.Loaded) return;
            EnsurePlan();
            if (bakedLanes == null)
            {
                bakedLanes = new List<WorldGraph.Lane>(WorldGraph.Lanes);
                // карта запечена с участками по умолчанию: жилой — где стоит дом (заготовка), пустой — луг
                var bl = new List<(RectInt, LotKind, bool, bool)>();
                foreach (var v in Town.DefaultLots) bl.Add((v.rect, v.kind, v.kind == LotKind.Home && v.template >= 0, v.removed));
                bakedSig = LotSig(bl);
                appliedSig = bakedSig;
            }
            var cur = new List<(RectInt, LotKind, bool, bool)>();
            for (int i = 0; i < Town.Lots.Length; i++)
            {
                var l = Town.Lots[i];
                cur.Add((l.rect, l.kind, l.kind == LotKind.Home && (l.template >= 0 || lived != null && i < lived.Length && lived[i]), l.removed));
            }
            string sig = LotSig(cur);
            if (sig == appliedSig) return;
            appliedSig = sig;
            // назад к карте: пути из неё
            WorldGraph.Lanes.Clear(); WorldGraph.Lanes.AddRange(bakedLanes);
            Town.ResetStreets(); Town.SetPathLive(default, null);
            if (sig != bakedSig)
            {
                try { RecomputeValley(lived); }
                catch (Exception e)
                {
                    Debug.LogWarning("FoxLife: пути долины не пересчитались: " + e);
                    WorldGraph.Lanes.Clear(); WorldGraph.Lanes.AddRange(bakedLanes); Town.ResetStreets(); Town.SetPathLive(default, null);
                }
            }
            WorldGraph.BuildLaneGrid();
        }

        static void RecomputeValley(bool[] lived)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var V = new Rect(Town.VMinX, Town.VMinZ, Town.VW, Town.VH);
            const float M = 24f;
            var gd = new Traffic.Grid(V.xMin - M, V.yMin - M, V.width + 2f * M, V.height + 2f * M, 2f);
            int n = gd.w * gd.h;
            // ---------- входы в долину: где пути острова пересекают её край (трафик — из карты) ----------
            var portals = new List<(Vector2 p, float t)>();
            var keepLanes = new List<WorldGraph.Lane>();
            foreach (var l in bakedLanes)
            {
                bool anyIn = false; foreach (var q in l.p) if (V.Contains(q)) { anyIn = true; break; }
                if (!anyIn) { keepLanes.Add(l); continue; }
                // часть тропы вне долины остаётся (своим куском, до самого края), внутри — пересчитывается
                int i = 0, n0 = l.p.Length;
                while (i < n0)
                {
                    if (V.Contains(l.p[i])) { i++; continue; }
                    int a = i; while (i < n0 && !V.Contains(l.p[i])) i++;
                    int b = i - 1;
                    var np = new List<Vector2>(); var ny = new List<float>(); var nw = new List<float>();
                    float Y(int k) => l.y != null && k < l.y.Length ? l.y[k] : Town.Height(l.p[k].x, l.p[k].y);
                    if (a > 0) { var e = EdgeCross(l.p[a - 1], l.p[a], V); portals.Add((e, l.t)); np.Add(e); ny.Add(Y(a)); nw.Add(l.W(a)); }
                    for (int k = a; k <= b; k++) { np.Add(l.p[k]); ny.Add(Y(k)); nw.Add(l.W(k)); }
                    if (b < n0 - 1) { var e = EdgeCross(l.p[b + 1], l.p[b], V); portals.Add((e, l.t)); np.Add(e); ny.Add(Y(b)); nw.Add(l.W(b)); }
                    if (np.Count >= 2) keepLanes.Add(new WorldGraph.Lane { name = l.name, p = np.ToArray(), t = l.t, y = ny.ToArray(), w = nw.ToArray() });
                }
            }
            // ---------- кто живёт и куда ходят ----------
            var homes = new List<Vector2>();
            for (int li = 0; li < Town.Lots.Length; li++)
            {
                var l = Town.Lots[li];
                if (l.removed || l.kind != LotKind.Home) continue;
                if (l.template < 0 && !(lived != null && li < lived.Length && lived[li])) continue; // пустой участок — луг
                homes.Add(LotDoor(l));
            }
            var places = new List<Place>();
            for (int li = 0; li < Town.Lots.Length; li++)
            {
                var l = Town.Lots[li];
                if (l.removed || !LotPlace(l.kind, out float w, out float D)) continue;
                places.Add(new Place { name = l.name, p = LotDoor(l), w = w, D = D });
            }
            foreach (var st in sites)
                if (V.Contains(st.p) && PlaceKind(st.kind, out float w, out float D)) places.Add(new Place { name = st.kind, p = st.p, w = w, D = D });
            // ---------- цена шага ----------
            var h = new float[n]; var fac = new float[n]; var wet = new bool[n]; var door = new bool[n];
            void Door(Vector2 p, float r)
            {
                int c0 = gd.Cell(p), ci = c0 % gd.w, ck = c0 / gd.w, rr = Mathf.CeilToInt(r / gd.step);
                for (int dk = -rr; dk <= rr; dk++) for (int di = -rr; di <= rr; di++)
                    {
                        int ii = ci + di, kk = ck + dk;
                        if (ii >= 0 && kk >= 0 && ii < gd.w && kk < gd.h) door[ii + kk * gd.w] = true;
                    }
            }
            foreach (var p in homes) Door(p, 2.6f);
            foreach (var pl in places) Door(pl.p, 4f);
            foreach (var pt in portals) Door(pt.p, 2f);
            for (int idx = 0; idx < n; idx++)
            {
                float x = gd.X(idx % gd.w), z = gd.Z(idx / gd.w);
                h[idx] = Town.Height(x, z);
                bool onBridge = false;
                foreach (var b in bridgeSpans)
                {
                    var q = new Vector2(x, z) - b.c;
                    if (Mathf.Abs(Vector2.Dot(q, b.dir)) < b.len * 0.5f + 1f && Mathf.Abs(Vector2.Dot(q, new Vector2(b.dir.y, -b.dir.x))) < b.width * 0.5f) { onBridge = true; break; }
                }
                if (onBridge) { fac[idx] = 1f; continue; }
                // ручей и пруд — только по мостам (новый мост сам не появится); море — нельзя
                if (Town.CreekDist(x, z) < Town.Creek.half + 0.3f || Town.PondDist(x, z) < Town.PondR || h[idx] < -0.3f) { fac[idx] = float.PositiveInfinity; continue; }
                if (BlockClearance(x, z) < 0.35f && !door[idx]) { fac[idx] = float.PositiveInfinity; continue; }
                float f = 1f;
                if (Island.WaterNear(x, z, out float hw) < hw + 0.4f) { wet[idx] = true; f *= 4f; }
                int lid = Town.LotIdAt(x, z);
                if (lid >= 0 && !door[idx])
                {
                    var l = Town.Lots[lid];
                    bool empty = l.kind == LotKind.Home && l.template < 0 && !(lived != null && lid < lived.Length && lived[lid]);
                    if (!empty) f *= 20f; // чужие дворы — в обход, пустой участок — луг
                }
                // старые пути — чуть легче (там уже протоптано, трава не сразу зарастёт)
                if (WorldGraph.LaneEdge(x, z, out _, out _) < 0f) f *= 0.85f;
                fac[idx] = f;
            }
            float Tob(float s) { s = Mathf.Abs(s); return 0.5f * (Mathf.Exp(3.5f * (s + 0.05f)) + Mathf.Exp(3.5f * Mathf.Abs(s - 0.05f))) / 1.1912f; }
            var F = new float[n];
            Traffic.Grid.Cost cost = (a, b, len) =>
            {
                float fb = fac[b];
                if (float.IsInfinity(fb)) return float.PositiveInfinity;
                float sl = Mathf.Abs(h[b] - h[a]) / len;
                if (sl > 0.95f) return float.PositiveInfinity;
                float c = len * fb * Tob(sl) * (sl > 0.45f ? 1f + 4f * (sl - 0.45f) : 1f);
                if (wet[b] && !wet[a]) c += 30f;
                return c * (1f - 0.45f * (1f - Mathf.Exp(-F[b] / 2f)));
            };
            float Decay(float c, float D) => 1f / (1f + (c / D) * (c / D)) + Floor;
            var hc = new int[homes.Count]; for (int i = 0; i < homes.Count; i++) hc[i] = gd.Cell(homes[i]);
            var pc = new int[places.Count]; for (int i = 0; i < places.Count; i++) pc[i] = gd.Cell(places[i].p);
            var oc = new int[portals.Count]; for (int i = 0; i < portals.Count; i++) oc[i] = gd.Cell(portals[i].p);
            var keep = new HashSet<int>(); foreach (int c in hc) keep.Add(c); foreach (int c in pc) keep.Add(c); foreach (int c in oc) keep.Add(c);
            var T = new float[n]; var acc = new float[n];
            void Spread()
            {
                var order = gd.Order;
                for (int oi = order.Count - 1; oi > 0; oi--)
                {
                    int c = order[oi]; float a = acc[c]; if (a <= 0f) continue;
                    T[c] += a; int par = gd.Parent(c);
                    if (par >= 0)
                    {
                        acc[par] += a;
                        int di = c % gd.w - par % gd.w, dk = c / gd.w - par / gd.w;
                        if (di != 0 && dk != 0) T[par + di] += a * 0.5f;
                    }
                    acc[c] = 0f;
                }
                if (order.Count > 0) { T[order[0]] += acc[order[0]]; acc[order[0]] = 0f; }
            }
            // у каждого входа в долину — его трафик из карты: делится между домами и местами долины по их весу
            float destW = homes.Count + 0f; foreach (var pl in places) destW += pl.w * 4f;
            float portalSum = 0f; foreach (var pt in portals) portalSum += pt.t;
            const float OutTrips = 3f; // сколько раз в день житель долины уходит за её пределы (в гости, к станции, к местам острова)
            for (int it = 0; it < 3; it++)
            {
                if (it > 0)
                {
                    Array.Clear(F, 0, n);
                    for (int k = 1; k < gd.h - 1; k++)
                        for (int i = 1; i < gd.w - 1; i++)
                        {
                            int idx = i + k * gd.w; float t0 = T[idx]; if (t0 <= 0f) continue;
                            F[idx] += t0 * 0.5f; F[idx - 1] += t0 * 0.125f; F[idx + 1] += t0 * 0.125f; F[idx - gd.w] += t0 * 0.125f; F[idx + gd.w] += t0 * 0.125f;
                        }
                }
                Array.Clear(T, 0, n);
                for (int si = 0; si < homes.Count; si++)
                {
                    gd.Dijkstra(hc[si], cost, null);
                    for (int ti = si + 1; ti < homes.Count; ti++) { float c = gd.Dist(hc[ti]); if (!float.IsInfinity(c)) acc[hc[ti]] += 2f * VisitW * Decay(c, VisitD); }
                    for (int pi = 0; pi < places.Count; pi++) { float c = gd.Dist(pc[pi]); if (!float.IsInfinity(c)) acc[pc[pi]] += places[pi].w * Decay(c, places[pi].D); }
                    // и за пределы долины — в гости и к местам острова: через входы, по их доле трафика
                    for (int oi = 0; oi < portals.Count; oi++) if (portalSum > 0f && !float.IsInfinity(gd.Dist(oc[oi]))) acc[oc[oi]] += OutTrips * portals[oi].t / portalSum;
                    Spread();
                }
                for (int oi = 0; oi < portals.Count; oi++)
                {
                    if (portals[oi].t <= 0f || destW <= 0f) continue;
                    gd.Dijkstra(oc[oi], cost, null);
                    float k = portals[oi].t / destW;
                    foreach (int c in hc) if (!float.IsInfinity(gd.Dist(c))) acc[c] += k;
                    for (int pi = 0; pi < places.Count; pi++) if (!float.IsInfinity(gd.Dist(pc[pi]))) acc[pc[pi]] += k * places[pi].w * 4f;
                    Spread();
                }
            }
            // ---------- сеть: только внутри долины (вне — пути карты) ----------
            var chains = Traffic.Network(gd, T, Traffic.Visible, keep, 10f, 200, c => float.IsInfinity(fac[c]) || fac[c] >= 4f);
            var newLanes = new List<WorldGraph.Lane>(); var streets = new List<Town.Line>();
            WorldGraph.Lanes.Clear();
            int seed = 900;
            foreach (var ch in chains)
            {
                if (ch.T < Traffic.Visible) continue;
                // кусок внутри долины; конец у края — точно на вход (стык с тропой карты)
                var run = new List<Vector2>(); var rt = new List<float>();
                void Flush()
                {
                    if (run.Count >= 2)
                    {
                        float ct = 0f; foreach (var x in rt) ct = Mathf.Max(ct, x);
                        ct = Mathf.Min(ct, ch.T);
                        AddTrail(run, rt, ct, seed++);
                        streets.Add(new Town.Line(Mathf.Max(0.8f, Traffic.Half(ct)), ct < 15f, Routes.Resample(new List<Vector2>(run), 1.5f)));
                    }
                    run = new List<Vector2>(); rt = new List<float>();
                }
                for (int i = 0; i < ch.p.Count; i++)
                {
                    if (V.Contains(ch.p[i])) { run.Add(ch.p[i]); rt.Add(ch.t[i]); }
                    else
                    {
                        if (run.Count > 0) { run.Add(SnapPortal(EdgeCross(run[run.Count - 1], ch.p[i], V), portals)); rt.Add(ch.t[i]); }
                        Flush();
                        if (i + 1 < ch.p.Count && V.Contains(ch.p[i + 1])) { run.Add(SnapPortal(EdgeCross(ch.p[i + 1], ch.p[i], V), portals)); rt.Add(ch.t[i]); }
                    }
                }
                Flush();
            }
            newLanes.AddRange(WorldGraph.Lanes);
            // профиль новых троп — по земле (как GradeLanes при запекании)
            foreach (var l in newLanes)
            {
                int m = l.p.Length; var raw = new float[m]; var y = new float[m];
                for (int i = 0; i < m; i++) raw[i] = Town.Height(l.p[i].x, l.p[i].y);
                float s = 0, L = 0; for (int i = 1; i < m; i++) L += (l.p[i] - l.p[i - 1]).magnitude;
                for (int i = 0; i < m; i++)
                {
                    if (i > 0) s += (l.p[i] - l.p[i - 1]).magnitude;
                    float sum = 0, ws = 0;
                    for (int k = Mathf.Max(0, i - 3); k <= Mathf.Min(m - 1, i + 3); k++) { float w = 4f - Mathf.Abs(k - i); sum += raw[k] * w; ws += w; }
                    float taper = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(s, L - s) / 4f));
                    y[i] = raw[i] + Mathf.Clamp(sum / ws - raw[i], -0.7f, 0.7f) * taper;
                }
                l.y = y;
            }
            WorldGraph.Lanes.Clear(); WorldGraph.Lanes.AddRange(keepLanes); WorldGraph.Lanes.AddRange(newLanes);
            if (streets.Count > 0) Town.SetStreets(streets.ToArray());
            // земля перекрашивается только там, где тропы изменились: у старых троп долины и у новых
            var R = new RectInt(Town.VMinX - 4, Town.VMinZ - 4, Town.VW + 8, Town.VH + 8);
            var mask = new bool[R.width * R.height];
            void Mark(WorldGraph.Lane l)
            {
                for (int i = 0; i + 1 < l.p.Length; i++)
                {
                    float L = (l.p[i + 1] - l.p[i]).magnitude, r = l.W(i) + 2.5f;
                    for (float d = 0; d <= L; d += 0.5f)
                    {
                        var q = Vector2.Lerp(l.p[i], l.p[i + 1], d / Mathf.Max(L, 1e-3f));
                        for (int dz = -Mathf.CeilToInt(r); dz <= Mathf.CeilToInt(r); dz++)
                            for (int dx = -Mathf.CeilToInt(r); dx <= Mathf.CeilToInt(r); dx++)
                            {
                                if (dx * dx + dz * dz > r * r) continue;
                                int ix = Mathf.FloorToInt(q.x) + dx - R.x, iz = Mathf.FloorToInt(q.y) + dz - R.y;
                                if (ix >= 0 && iz >= 0 && ix < R.width && iz < R.height) mask[ix + iz * R.width] = true;
                            }
                    }
                }
            }
            foreach (var l in bakedLanes) if (l.p.Length > 0 && (V.Contains(l.p[0]) || V.Contains(l.p[l.p.Length - 1]) || V.Contains(l.p[l.p.Length / 2]))) Mark(l);
            foreach (var l in newLanes) Mark(l);
            Town.SetPathLive(R, mask);
            Debug.Log($"FoxLife: пути долины пересчитаны: домов {homes.Count}, мест {places.Count}, входов {portals.Count}, троп {newLanes.Count} — {sw.ElapsedMilliseconds} мс");
        }

        /// <summary>Точка, где отрезок из inside (внутри прямоугольника) в outside пересекает его край.</summary>
        static Vector2 EdgeCross(Vector2 inside, Vector2 outside, Rect V)
        {
            float lo = 0f, hi = 1f;
            for (int k = 0; k < 20; k++) { float m = (lo + hi) * 0.5f; if (V.Contains(Vector2.Lerp(inside, outside, m))) lo = m; else hi = m; }
            return Vector2.Lerp(inside, outside, lo);
        }

        /// <summary>К ближайшему входу в долину (если рядом) — чтобы новая тропа сошлась с тропой карты.</summary>
        static Vector2 SnapPortal(Vector2 e, List<(Vector2 p, float t)> portals)
        {
            float bd = 6f; var best = e;
            foreach (var pt in portals) { float d = (pt.p - e).magnitude; if (d < bd) { bd = d; best = pt.p; } }
            return best;
        }
    }
}

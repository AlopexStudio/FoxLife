using System;
using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Тропы острова по трафику (<see cref="Traffic"/>): кто, куда и как часто ходит — и где от этого протоптались тропы.
    /// <list type="bullet">
    /// <item>Из каждого дома — на площадь своего поселения (каждый день); с хутора — в ближайшее поселение (через день);</item>
    /// <item>из поселений — к станциям трамвая, причалам шаров, к гавани и мосткам, к местам для прогулок
    ///   (часовня, маяк, сакура, каменные круги, стоянки) — у каждого места свой «вес»: к стоянке ходят редко,
    ///   и тропы к ней может не быть совсем (примятая трава).</item>
    /// </list>
    /// Цена шага — время пешком (Тоблер), по пашне и чужим дворам — в обход, через ручей — где уже есть переправа,
    /// по протоптанному — дешевле. Ширина каждой тропы и улицы — от трафика.
    /// </summary>
    public partial class Landmarks
    {
        /// <summary>Растр трафика троп (сетка 2 м) — при запекании, для карты и проверок.</summary>
        public static float[] TrailT;
        public static Traffic.Grid TrailGrid;
        /// <summary>Поездки (для журнала и карты): откуда, куда, зачем, сколько раз в день.</summary>
        public static readonly List<(Vector2 a, Vector2 b, string why, float w, bool ok)> TripLog = new List<(Vector2, Vector2, string, float, bool)>();

        /// <summary>Сколько раз в день лисички ходят к месту (по его названию); 0 — место не цель прогулок.</summary>
        static float SpotWeight(string name)
        {
            if (name.StartsWith("к станции")) return 2.5f;
            if (name.StartsWith("к причалу шаров")) return 0.8f;
            if (name.Contains("Часовня") || name.Contains("часовня")) return 0.7f;
            if (name.Contains("Каменный круг на нагорье")) return 0.2f;
            if (name.Contains("Каменный круг") || name.Contains("круг")) return 0.25f;
            if (name.Contains("Башня волшебника") || name.Contains("башня")) return 0.35f;
            if (name.Contains("Стоянка") || name.Contains("стоянка")) return 0.12f;
            if (name.Contains("гавань")) return 3f;
            if (name.Contains("рынок")) return 1.5f;
            if (name.Contains("ферма")) return 1f;
            if (name.Contains("сакура")) return 0.8f;
            if (name.Contains("пляж")) return 0.8f;
            if (name.Contains("маяк")) return 0.5f;
            if (name.Contains("обсерватория")) return 0.5f;
            if (name.Contains("кристаллы")) return 0.4f;
            if (name.Contains("руины")) return 0.3f;
            if (name.Contains("родник")) return 0.1f;
            return 0f;
        }

        /// <summary>
        /// Тропы по трафику: поездки, протаптывание в несколько проходов, сеть из растра трафика, тропинки (Lanes)
        /// там, где нет улиц и дорог; ширина дорог и улиц — по трафику. Возвращает дома, к которым не дойти.
        /// </summary>
        static List<WorldGraph.Home> PlanTrails()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var gd = new Traffic.Grid(Island.X0, Island.Z0, Island.W, Island.H, 2f);
            int n = gd.w * gd.h;
            var h = new float[n]; var fac = new float[n]; var paved = new bool[n]; var wet = new bool[n];
            var plazaOf = new sbyte[n];
            // поселения: центр, радиус, своя площадь (номер в plazas) — цель поездок из домов
            var towns = new List<(string name, Vector2 c, float r, int plaza)>();
            for (int i = 0; i < Island.Settlements.Length; i++)
            {
                var s = Island.Settlements[i]; int best = -1; float bd = s.r * 1.2f;
                for (int p = 0; p < plazas.Count; p++) { var cc = PolyCenter(plazas[p]); float d = (cc - s.c).magnitude; if (d < bd) { bd = d; best = p; } }
                towns.Add((s.name, best >= 0 ? PolyCenter(plazas[best]) : s.c, s.r, best));
            }
            towns.Add(("Лисья Долина", Town.SquareCenter, 60f, -1));
            int valleyTown = towns.Count - 1;
            float snowLine = Island.SnowLine;
            for (int idx = 0; idx < n; idx++)
            {
                float x = gd.X(idx % gd.w), z = gd.Z(idx / gd.w);
                plazaOf[idx] = -1;
                float cd = Island.CoastDist(x, z);
                if (cd < 0.5f || Island.LakeDist(x, z) < 1.02f) { fac[idx] = float.PositiveInfinity; continue; }
                float y = Town.Height(x, z); h[idx] = y;
                bool inValley = x > Town.VMinX && x < Town.VMinX + Town.VW && z > Town.VMinZ && z < Town.VMinZ + Town.VH;
                // мощёное: улицы, площади, дороги, улицы долины — по ним ходят все
                bool pv = Island.RoadDist(x, z) < 2.4f;
                if (!pv && TownNear(x - 2f, z - 2f, 4f)) pv = StreetEdge(new Vector2(x, z), 3f, -1, out _, out _, out _) < 0.3f;
                if (PlazaAt(x, z, out _, out _))
                {
                    pv = true;
                    for (int p = 0; p < plazas.Count; p++) if (PolyDist(plazas[p], new Vector2(x, z)) < 0.5f) { plazaOf[idx] = (sbyte)p; break; }
                }
                if (inValley || Island.ValleyWeight(x, z) > 0.5f)
                    foreach (var l in Town.Streets) if (l.Dist(x, z) < l.half + 0.4f) { pv = true; break; }
                paved[idx] = pv;
                float f = 1f;
                if (!pv)
                {
                    if (BlockClearance(x, z) < 0.35f) { fac[idx] = float.PositiveInfinity; continue; }
                    if (Island.RiverDist(x, z) < Island.RiverHalf(z) + 0.4f) { fac[idx] = float.PositiveInfinity; continue; } // через реку — только по мостам
                    if (Island.WaterNear(x, z, out float half) < half + 0.4f) wet[idx] = true;
                    float rd = WorldGraph.RailDist(x, z, out float ry, out int mode);
                    if (rd < WorldGraph.RailHalf + 0.6f)
                    {
                        if (mode == 0) { if (Mathf.Abs(ry - y) > 0.5f) { fac[idx] = float.PositiveInfinity; continue; } f *= 3f; } // переезд — вровень с рельсами
                        else if (mode == 1 && ry - y < 3.2f) { fac[idx] = float.PositiveInfinity; continue; } // под виадуком — только где высоко
                    }
                    var zn = Island.ZoneAt(x, z);
                    if (zn == Zone.Fields)
                    {
                        int id = Island.FieldCell(x, z, out float border, out Vector2 site);
                        if (border > 1.4f && HamletEdge(x, z) > 0f && Island.FieldInfo(id, site).x <= 0.15f) f *= 3f; // пашню не топчут — по межам
                    }
                    else if (zn == Zone.Elderwood || zn == Zone.Mosslight) f *= 1.2f;
                    else if (zn == Zone.Crystal) f *= 1.1f;
                    if (y > snowLine) f *= 1.35f;
                    if (inValley && Town.LotIdAt(x, z) >= 0) f *= 5f; // чужие дворы долины — в обход
                }
                fac[idx] = f;
            }
            Debug.Log($"FoxLife: тропы: сетка {gd.w}×{gd.h} — {sw.ElapsedMilliseconds} мс");
            var F = new float[n]; var T = new float[n];
            Vector2 freeA = Vector2.zero; float freeR2 = 0f; // у начала поездки (дверь в нише стен, вход в постройку) — можно
            float cliff = 0.95f; // круче — обрыв (во второй попытке — ступеньками до 1,3)
            float Tob(float s) { s = Mathf.Abs(s); return 0.5f * (Mathf.Exp(3.5f * (s + 0.05f)) + Mathf.Exp(3.5f * Mathf.Abs(s - 0.05f))) / 1.1912f; }
            Traffic.Grid.Cost cost = (a, b, len) =>
            {
                float fb = fac[b];
                if (float.IsInfinity(fb))
                {
                    if ((gd.P(b) - freeA).sqrMagnitude > freeR2 || h[b] < -0.3f) return float.PositiveInfinity;
                    fb = 1.5f;
                }
                float s = Mathf.Abs(h[b] - h[a]) / len;
                if (s > cliff && !(paved[a] && paved[b])) return float.PositiveInfinity; // обрыв — в обход
                float c = len * fb * Tob(s) * (s > 0.45f ? 1f + 4f * (s - 0.45f) : 1f);
                if (wet[b] && !wet[a]) c += 30f; // ручей вброд или мостиком — где уже переходят
                // по мостовой — на треть удобнее, чем по траве (обход по улице длиннее срезки больше чем на ~30 % —
                // срезку протопчут, как в наблюдениях Хельбинга), по протоптанному — чуть удобнее травы
                float disc = paved[b] ? 0.7f : 1f - 0.25f * (1f - Mathf.Exp(-F[b] / 1.2f));
                return c * disc;
            };
            // ---------- поездки ----------
            var trips = new List<(Vector2 from, int town, Vector2 to, float goalR, float w, string why, WorldGraph.Home home)>();
            int NearTown(Vector2 p, out float d)
            {
                int bi = 0; d = float.MaxValue;
                for (int i = 0; i < towns.Count; i++) { float dd = (towns[i].c - p).magnitude - towns[i].r * 0.5f; if (dd < d) { d = dd; bi = i; } }
                return bi;
            }
            foreach (var hm in WorldGraph.Homes)
            {
                if (hm.kind == HouseKind.Stilt) continue; // дома на сваях — с общего настила (его конец — ниже)
                int t = NearTown(hm.p, out float d);
                bool inTown = d < towns[t].r * 1.3f;
                trips.Add((hm.door, t, Vector2.zero, 0f, inTown ? 1f : 0.5f, inTown ? "из дома на площадь" : "с хутора в поселение", hm));
            }
            foreach (var (name, p) in pendingLanes)
            {
                float w = SpotWeight(name); if (w <= 0f) continue;
                int t = NearTown(p, out _);
                trips.Add((p, t, p, 3.5f, w, name, null));
                // к станции ходят и из второго поселения поблизости
                if (name.StartsWith("к станции"))
                {
                    int t2 = -1; float d2 = float.MaxValue;
                    for (int i = 0; i < towns.Count; i++) if (i != t) { float dd = (towns[i].c - p).magnitude; if (dd < d2) { d2 = dd; t2 = i; } }
                    if (t2 >= 0 && d2 < 450f) trips.Add((p, t2, p, 3.5f, w * 0.4f, name, null));
                }
            }
            foreach (var kv in Spots)
            {
                if (kv.Key.StartsWith("станция") || IsTechSpot(kv.Key) || kv.Key.StartsWith("фуникулёр")) continue;
                float w = SpotWeight(kv.Key); if (w <= 0f) continue;
                var p = kv.Value;
                if (Island.LakeDist(p.x, p.y) < 1.3f || G(p) < 0.3f) continue; // на воде (руины на острове озера)
                p = DryNear(p);
                bool dup = false; foreach (var (_, pp) in pendingLanes) if ((pp - p).sqrMagnitude < 400f) dup = true;
                if (dup) continue;
                // цель — край постройки места (вход), а не её середина
                float r = 3.5f; foreach (var st in sites) if (!st.way && st.r > 0.5f && (st.p - p).magnitude < st.r + 1f) r = Mathf.Max(r, st.r + 3f);
                trips.Add((p, NearTown(p, out _), p, r, w, "к месту «" + kv.Key + "»", null));
            }
            foreach (var (p, dir) in walkEnds) trips.Add((p, NearTown(p, out _), p, 3f, 1f, "к мосткам", null));
            trips.Sort((x, y) => y.w.CompareTo(x.w));
            TripLog.Clear();
            var failed = new HashSet<int>();
            var keep = new HashSet<int>();
            var routes = new List<List<int>>();
            for (int it = 0; it < 3; it++)
            {
                if (it > 0) for (int i = 0; i < n; i++) F[i] *= 0.5f;
                Array.Clear(T, 0, n);
                routes.Clear();
                for (int ti = 0; ti < trips.Count; ti++)
                {
                    var tr = trips[ti]; var town = towns[tr.town];
                    List<int> path;
                    if (tr.home != null)
                    {
                        // из дома — к площади своего поселения (или к его середине); первые шаги от двери — можно у стены
                        int from = gd.Cell(tr.from); freeA = tr.from; freeR2 = 6.25f;
                        int pz = town.plaza;
                        Func<int, bool> goal = pz >= 0 ? (c => plazaOf[c] == pz)
                            : tr.town == valleyTown ? (c => paved[c] && (gd.P(c) - town.c).sqrMagnitude < 120f * 120f)
                            : (c => (gd.P(c) - town.c).sqrMagnitude < 64f);
                        if (goal(from)) { routes.Add(null); continue; }
                        path = gd.Find(from, gd.Cell(town.c), cost, Mathf.Max(80f, (tr.from - town.c).magnitude * 0.6f), goal);
                    }
                    else
                    {
                        // к месту — из поселения: до края места (вход), а не в его середину
                        int from = gd.Cell(town.c); freeA = tr.to; freeR2 = tr.goalR * tr.goalR;
                        var to = tr.to; float r2 = tr.goalR * tr.goalR;
                        Func<int, bool> goal = c => (gd.P(c) - to).sqrMagnitude <= r2 && !float.IsInfinity(fac[c]);
                        path = gd.Find(from, gd.Cell(to), cost, Mathf.Max(80f, (to - town.c).magnitude * 0.6f), goal);
                        if (path == null)
                        {
                            // место на круче или за постройками — шире вход и ступеньки покруче (лестница вырублена в склоне)
                            r2 = (tr.goalR + 6f) * (tr.goalR + 6f); freeR2 = r2; cliff = 1.3f;
                            path = gd.Find(from, gd.Cell(to), cost, Mathf.Max(140f, (to - town.c).magnitude), goal);
                            cliff = 0.95f;
                        }
                    }
                    routes.Add(path);
                    if (path == null) { if (it == 2) failed.Add(ti); continue; }
                    Traffic.Attract(gd, F, path, tr.w, 1);
                    var seen = new HashSet<int>();
                    gd.Raster(path, c => { if (seen.Add(c)) T[c] += tr.w; });
                    if (it == 2) { keep.Add(path[0]); keep.Add(path[path.Count - 1]); }
                }
            }
            for (int ti = 0; ti < trips.Count; ti++)
            {
                var tr = trips[ti];
                TripLog.Add((tr.from, tr.home != null ? towns[tr.town].c : tr.to, tr.why + (tr.home == null ? " (из «" + towns[tr.town].name + "»)" : " (" + towns[tr.town].name + ")"), tr.w, !failed.Contains(ti)));
            }
            TrailT = T; TrailGrid = gd;
            // ---------- сеть троп ----------
            var chains = Traffic.Network(gd, T, Traffic.Visible, keep, 5f);
            int lanes0 = WorldGraph.Lanes.Count;
            int seed = 0;
            foreach (var ch in chains)
            {
                // куски по улицам, дорогам и площадям — уже нарисованы ими; тропа — только по земле
                var run = new List<Vector2>(); var runT = new List<float>();
                void Flush(Vector2? tail)
                {
                    if (tail.HasValue && run.Count > 0) { run.Add(tail.Value); runT.Add(runT[runT.Count - 1]); }
                    float len = 0; for (int i = 1; i < run.Count; i++) len += (run[i] - run[i - 1]).magnitude;
                    if (run.Count >= 2 && len >= 2.5f) AddTrail(run, runT, ch.T, seed++);
                    run = new List<Vector2>(); runT = new List<float>();
                }
                for (int i = 0; i < ch.p.Count; i++)
                {
                    int c = gd.Cell(ch.p[i]);
                    if (paved[c])
                    {
                        if (run.Count > 0) Flush(ch.p[i]); // конец — на краю мостовой (на ней самой)
                        continue;
                    }
                    if (run.Count == 0 && i > 0 && paved[gd.Cell(ch.p[i - 1])]) { run.Add(ch.p[i - 1]); runT.Add(ch.t[i]); }
                    run.Add(ch.p[i]); runT.Add(ch.t[i]);
                }
                Flush(null);
            }
            // концы троп — точно к дверям и ко входам мест (скелет растра мог отойти на клетку)
            foreach (var tr in trips)
            {
                var e = tr.home != null ? tr.from : tr.to;
                float bd = 5f; int bl = -1; bool atStart = false;
                for (int li = lanes0; li < WorldGraph.Lanes.Count; li++)
                {
                    var p = WorldGraph.Lanes[li].p;
                    float d0 = (p[0] - e).magnitude, d1 = (p[p.Length - 1] - e).magnitude;
                    if (d0 < bd) { bd = d0; bl = li; atStart = true; }
                    if (d1 < bd) { bd = d1; bl = li; atStart = false; }
                }
                if (bl < 0 || bd < 0.6f) continue;
                var l = WorldGraph.Lanes[bl];
                var np = new List<Vector2>(l.p); var nw = new List<float>(l.w);
                if (atStart) { np.Reverse(); nw.Reverse(); }
                // конец скелета мог проскочить дверь: точки «за» ней убираем — без крючка у самого крыльца
                while (np.Count > 2 && (np[np.Count - 2] - e).sqrMagnitude <= (np[np.Count - 1] - e).sqrMagnitude) { np.RemoveAt(np.Count - 1); nw.RemoveAt(nw.Count - 1); }
                if ((np[np.Count - 1] - e).sqrMagnitude > 0.36f) { np.Add(e); nw.Add(nw[nw.Count - 1]); }
                if (atStart) { np.Reverse(); nw.Reverse(); }
                l.p = np.ToArray(); l.w = nw.ToArray();
            }
            // ширина дорог и улиц — по трафику: свой (между поселениями) и местный (тропы по ним)
            float Local(Vector2 q)
            {
                int c = gd.Cell(q), i = c % gd.w, k = c / gd.w; float m = 0f;
                for (int dk = -2; dk <= 2; dk++) for (int di = -2; di <= 2; di++)
                    {
                        int ii = i + di, kk = k + dk;
                        if (ii >= 0 && kk >= 0 && ii < gd.w && kk < gd.h) m = Mathf.Max(m, T[ii + kk * gd.w]);
                    }
                return m;
            }
            Island.SetRoadTraffic(Local);
            streetW.Clear();
            for (int s = 0; s < streets.Count; s++)
            {
                var p = streets[s]; var t = new float[p.Length];
                for (int i = 0; i < p.Length; i++) t[i] = Local(p[i]) + Island.InterTraffic(p[i]);
                // сглаживание вдоль: ширина улицы меняется плавно, а не скачком у каждой калитки
                var ws = new float[p.Length];
                for (int i = 0; i < p.Length; i++)
                {
                    float sum = 0; int c = 0;
                    for (int k = Mathf.Max(0, i - 6); k <= Mathf.Min(p.Length - 1, i + 6); k++) { sum += t[k]; c++; }
                    ws[i] = Mathf.Clamp(Traffic.Half(sum / c) + 0.35f, 0.95f, streetHalf[s] + 0.2f);
                }
                streetW.Add(ws);
            }
            sindex = null;
            // дома, к которым так и не дойти
            var lost = new List<WorldGraph.Home>();
            foreach (int ti in failed) if (trips[ti].home != null) lost.Add(trips[ti].home);
            TransportLog.Add($"тропы по трафику: поездок {trips.Count} (не нашлось {failed.Count}), троп {WorldGraph.Lanes.Count - lanes0}, {sw.ElapsedMilliseconds} мс");
            return lost;
        }

        /// <summary>Тропа из куска сети: плавные дуги, лёгкое виляние (больше у узких троп), ширина — от трафика.</summary>
        static void AddTrail(List<Vector2> run, List<float> runT, float chainT, int seed)
        {
            Func<Vector2, bool> free = q => !WorldPlan.Wet(q.x, q.y, 0.2f) && BlockClearance(q.x, q.y) > 0.3f;
            float amp = Mathf.Lerp(0.9f, 0.3f, Mathf.InverseLerp(0.5f, 12f, chainT));
            // сглаживание срезает углы: серпантин — по круче, поворот между домами — сквозь угол дома.
            // Где так вышло, сглаживаем меньше (но не до «лесенки» сетки — в крайнем случае один проход Чайкина)
            bool Bad(Vector2[] p)
            {
                if (WorldGraph.MaxGrade(p) > 0.75f) return true;
                for (int i = 0; i < p.Length; i++)
                    if ((p[i] - p[0]).sqrMagnitude > 9f && (p[i] - p[p.Length - 1]).sqrMagnitude > 9f && BlockClearance(p[i].x, p[i].y) < 0.1f) return true;
                return false;
            }
            var pts = Island.SquareCrossings(Routes.Organic(run, 1.5f, amp, 16f, seed * 7 + 3, free, 0.9f));
            if (Bad(pts)) pts = Island.SquareCrossings(Routes.Organic(run, 1.5f, 0f, 16f, seed * 7 + 3, free, 0.5f));
            if (Bad(pts)) pts = Routes.Resample(Routes.Smooth(new List<Vector2>(run), 1), 1.5f);
            float hw = Traffic.Half(chainT);
            var w = new float[pts.Length];
            for (int i = 0; i < pts.Length; i++) w[i] = hw * (0.9f + 0.2f * Mathf.PerlinNoise(pts[i].x * 0.13f + seed, pts[i].y * 0.13f));
            WorldGraph.Lanes.Add(new WorldGraph.Lane { name = chainT < 1f ? "тропка" : chainT < 6f ? "тропа" : "дорожка", p = pts, w = w, t = chainT });
        }

        static Vector2 PolyCenter(Vector2[] poly) { var s = Vector2.zero; foreach (var q in poly) s += q; return s / Mathf.Max(1, poly.Length); }
    }
}

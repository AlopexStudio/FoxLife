using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Дороги острова. Задано только, откуда и куда (поселения, выезды из долины, развилки), а путь ищется по рельефу:
    /// дорога выбирает пологие склоны и обходит воду, на крутых местах идёт серпантином. Высота дороги — сама земля,
    /// чуть сглаженная вдоль пути; землю под дорогой выравниваем только поперёк (полоса ~4 м), без насыпей и выемок.
    /// </summary>
    public static partial class Island
    {
        // поселения для дорог: «вес» — сколько жителей и дел (столица — торговля и гавань), по нему — сколько ездят
        static readonly float[] SettlePop = { 12f, 4f, 3f, 2f, 3f, 3f, 3f };
        const float ValleyPop = 6f;
        /// <summary>Выезды из Лисьей Долины — концы её улиц у края (дальше — дороги острова).</summary>
        static readonly Vector2[] ValleyGates = { new Vector2(137f, -8f), new Vector2(12f, -85f), new Vector2(-97f, -12f) };

        /// <summary>Имена дорог по главной паре поселений, которую дорога соединяет.</summary>
        static string RoadName(string a, string b)
        {
            bool P(string x, string y) => (a == x && b == y) || (a == y && b == x);
            if (P("Хартбрук", "Лисья Долина")) return "Восточный тракт";
            if (P("Хартбрук", "Ракушечный Причал")) return "Приморская дорога";
            if (P("Хартбрук", "Деревня на Сваях")) return "Лесная дорога";
            if (P("Хартбрук", "Морозный Приют")) return "Горная дорога";
            if (P("Лисья Долина", "Пшеничная Горка")) return "Южный тракт";
            if (P("Лисья Долина", "Вишнёвый Хутор")) return "Вишнёвая дорога";
            if (P("Хартбрук", "Корни") || P("Морозный Приют", "Корни")) return "Корневая дорога";
            return $"Дорога {a} — {b}";
        }

        /// <summary>Въезд в поселение (доля радиуса): дальше — его улицы (Landmarks.Towns); 0 — дорога до самой середины.</summary>
        static readonly float[] TownGate = { 0.9f, 1.2f, 1.2f, 1.2f, 0f, 1.2f, 0f };

        static byte[] valleyStreet; // 1 — улица долины, 2 — долина вне улиц (сетка поиска 4 м)
        static Vector2[][] roads; static float[][] roadY;
        static string[] roadNames;
        static SegGrid rgrid;
        static bool roadsBuilding;

        public static Vector2[][] Roads { get { EnsureRoads(); return roads; } }
        public static float[][] RoadHeights { get { EnsureRoads(); return roadY; } }
        public static string[] RoadNames { get { EnsureRoads(); return roadNames; } }
        static float[][] roadHalf, roadTr;
        /// <summary>Половина ширины дороги в каждой точке (м) — от трафика.</summary>
        public static float[][] RoadHalf { get { EnsureRoads(); return roadHalf; } }
        /// <summary>Трафик дороги в каждой точке (проходов в день).</summary>
        public static float[][] RoadTrafficAt { get { EnsureRoads(); return roadTr; } }
        static float[] interT; // растр трафика между поселениями (сетка поиска 4 м) — только при запекании

        /// <summary>Трафик между поселениями в точке (при запекании): по улицам через поселение тоже ездят.</summary>
        public static float InterTraffic(Vector2 q)
        {
            if (interT == null) return 0f;
            int ci = Routes.Cell(q, out int ck); float m = 0f;
            for (int dk = -1; dk <= 1; dk++) for (int di = -1; di <= 1; di++)
                {
                    int i = ci + di, k = ck + dk;
                    if (i >= 0 && k >= 0 && i < Routes.GW && k < Routes.GH) m = Mathf.Max(m, interT[i + k * Routes.GW]);
                }
            return m;
        }

        /// <summary>
        /// Ширина дорог по всему трафику: между поселениями (свой, с прокладки) и местному (тропы по дороге к дому, к станции).
        /// Вдоль — плавно, без ступенек: у города дорога шире, к дальней деревне — уже.
        /// </summary>
        public static void SetRoadTraffic(System.Func<Vector2, float> local)
        {
            EnsureRoads();
            for (int r = 0; r < roads.Length; r++)
            {
                var p = roads[r]; var t = new float[p.Length];
                float own = RoadTraffic != null && r < RoadTraffic.Count ? RoadTraffic[r] : 10f;
                for (int i = 0; i < p.Length; i++) t[i] = own + local(p[i]);
                var ts = new float[p.Length]; var w = new float[p.Length];
                for (int i = 0; i < p.Length; i++)
                {
                    float sum = 0; int c = 0;
                    for (int k = Mathf.Max(0, i - 8); k <= Mathf.Min(p.Length - 1, i + 8); k++) { sum += t[k]; c++; }
                    ts[i] = sum / c;
                    w[i] = Mathf.Max(1.2f, Traffic.Half(ts[i]));
                }
                roadTr[r] = ts; roadHalf[r] = w;
            }
            BuildRoadGrid();
        }

        static void BuildRoadGrid()
        {
            rgrid = new SegGrid(24f);
            for (int i = 0; i < roads.Length; i++) rgrid.AddLine(roads[i], roadY[i], i, roadHalf[i]);
        }

        /// <summary>Насколько точка дальше края ближайшей дороги (на дороге — меньше нуля; до ~20 м) и её высота.</summary>
        public static float RoadEdge(float x, float z, out float y)
        {
            y = 0;
            EnsureRoads();
            if (rgrid == null) return 999f;
            return rgrid.Edge(x, z, out y, out _, out _);
        }

        public static float RoadEdge(float x, float z) => RoadEdge(x, z, out _);

        /// <summary>Цена шага для дороги: уклон до ~9 % почти бесплатно, круче — дорого; вода — мост; долина — свои улицы.</summary>
        static float RoadCost(int i0, int k0, int i1, int k1, float len)
        {
            if (Routes.Coast(i1, k1) < 2f) return float.PositiveInfinity;
            if (LakeDist(Routes.X(i1), Routes.Z(k1)) < 1.08f) return float.PositiveInfinity; // через озеро дорог нет
            float gr = Routes.Grade(i0, k0, i1, k1, len);
            float c = len * (1f + 6f * gr + 600f * Mathf.Max(0f, gr - 0.08f) * Mathf.Max(0f, gr - 0.08f));
            if (Routes.Wet(i1, k1)) c += len * 12f;
            // родник с кольцом камней (до 4 м) — дорога обходит его стороной, а не идёт сквозь
            foreach (var w in Waterways)
                if (w.spring && w.p.Length > 0 && (new Vector2(Routes.X(i1), Routes.Z(k1)) - w.p[0]).sqrMagnitude < 81f) { c += len * 40f; break; }
            if (valleyStreet != null)
            {
                int vi = i1 + k1 * Routes.GW;
                if (valleyStreet[vi] == 2) return float.PositiveInfinity; // в долине — только по её улицам (участки, дворы)
                if (valleyStreet[vi] == 1) return len * 0.5f;
            }
            if (Routes.Valley(i1, k1) > 0.7f) c += len * 3f;
            c += len * 0.8f * Routes.Rough(i1, k1); // живые дуги по ровному месту
            float fb = Routes.FieldBorder(i1, k1);
            if (fb < 99f) c += len * 0.6f * Mathf.SmoothStep(0f, 1f, fb / 7f); // среди полей — по межам
            return c;
        }

        static void EnsureRoads()
        {
            if (roads != null || roadsBuilding) return;
            roadsBuilding = true;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var list = new List<Vector2[]>(); var ys = new List<float[]>(); var names = new List<string>();
            var ws = new List<float[]>(); var ts = new List<float[]>();
            try
            {
                if (WorldFile.Loaded) WorldFile.LoadRoads(list, ys, names, ws, ts); // дороги — из карты мира
                else
                {
                    PlanRoadNet(list, ys, names);
                    // до трафика троп — ширина по трафику между поселениями (уточнит SetRoadTraffic)
                    for (int r = 0; r < list.Count; r++)
                    {
                        float t = RoadTraffic != null && r < RoadTraffic.Count ? RoadTraffic[r] : 10f;
                        var w = new float[list[r].Length]; var tt = new float[list[r].Length];
                        for (int i = 0; i < w.Length; i++) { w[i] = Mathf.Max(1.2f, Traffic.Half(t)); tt[i] = t; }
                        ws.Add(w); ts.Add(tt);
                    }
                }
            }
            catch (System.Exception e) { Debug.LogWarning("FoxLife: дороги: " + e); }
            roads = list.ToArray(); roadY = ys.ToArray(); roadNames = names.ToArray();
            roadHalf = ws.ToArray(); roadTr = ts.ToArray();
            if (roadHalf.Length != roads.Length) { roadHalf = new float[roads.Length][]; roadTr = new float[roads.Length][]; for (int r = 0; r < roads.Length; r++) { roadHalf[r] = WorldFileFill(roads[r].Length, 1.7f); roadTr[r] = WorldFileFill(roads[r].Length, 10f); } }
            BuildRoadGrid();
            roadsBuilding = false;
            Routes.BuildMs += sw.ElapsedMilliseconds;
        }

        /// <summary>
        /// Дороги между поселениями — по трафику (<see cref="Traffic"/>): каждая пара поселений ездит друг к другу
        /// тем чаще, чем больше в них жителей и чем они ближе; поездки идут по рельефу (повозке — пологие склоны), по уже
        /// проложенному дешевле — общие участки сходятся в тракты, развилки — сами собой. Сеть — линии растра трафика,
        /// разобранные на отрезки между развилками; внутри поселений — их улицы (дорога кончается у въезда).
        /// </summary>
        static void PlanRoadNet(List<Vector2[]> list, List<float[]> ys, List<string> names)
        {
            var gd = new Traffic.Grid(X0, Z0, W, H, Routes.Step);
            int n = gd.w * gd.h;
            // долина: улицы — путь, остальное — участки и дворы (сквозь них дорог нет)
            valleyStreet = new byte[n];
            for (int idx = 0; idx < n; idx++)
            {
                float x = gd.X(idx % gd.w), z = gd.Z(idx / gd.w);
                if (x < Town.VMinX || x > Town.VMinX + Town.VW || z < Town.VMinZ || z > Town.VMinZ + Town.VH) continue;
                bool st = false;
                foreach (var l in Town.Streets) if (!l.footpath && l.Dist(x, z) < l.half + 2.1f) { st = true; break; }
                valleyStreet[idx] = (byte)(st ? 1 : 2);
            }
            var nodes = new List<(string name, Vector2 c, float pop)>();
            for (int i = 0; i < Settlements.Length; i++) nodes.Add((Settlements[i].name, Settlements[i].c, SettlePop[i]));
            nodes.Add(("Лисья Долина", ValleyC, ValleyPop));
            int valleyNode = nodes.Count - 1;
            var trips = new List<(int a, int b, float w)>();
            for (int a = 0; a < nodes.Count; a++)
                for (int b = a + 1; b < nodes.Count; b++)
                {
                    float d = (nodes[a].c - nodes[b].c).magnitude;
                    trips.Add((a, b, Mathf.Max(1.2f, nodes[a].pop * nodes[b].pop * (300f / d) / 4f)));
                }
            trips.Sort((x, y) => y.w.CompareTo(x.w));
            var F = new float[n]; var T = new float[n];
            Traffic.Grid.Cost cost = (a, b, len) => RoadCost(a % gd.w, a / gd.w, b % gd.w, b / gd.w, len) * (1f - 0.45f * (1f - Mathf.Exp(-F[b] / 6f)));
            var gateCells = new HashSet<int>();
            foreach (var g in ValleyGates) gateCells.Add(gd.Cell(g));
            var keep = new HashSet<int>(gateCells);
            foreach (var nd in nodes) keep.Add(gd.Cell(nd.c));
            var cover = new List<HashSet<int>>();
            for (int it = 0; it < 3; it++)
            {
                if (it > 0) for (int i = 0; i < n; i++) F[i] *= 0.5f;
                System.Array.Clear(T, 0, n);
                cover.Clear();
                foreach (var tr in trips)
                {
                    // в долину — до её выезда (дальше — её улицы)
                    int from = gd.Cell(nodes[tr.a].c), to = gd.Cell(nodes[tr.b].c);
                    System.Func<int, bool> goal = null;
                    if (tr.b == valleyNode) goal = c => { var q = gd.P(c); foreach (var g in ValleyGates) if ((q - g).sqrMagnitude < 64f) return true; return false; };
                    var path = gd.Find(from, to, cost, 300f, goal);
                    var cells = new HashSet<int>();
                    if (path == null) { if (it == 2) Debug.LogWarning($"FoxLife: дорога не нашлась: {nodes[tr.a].name} — {nodes[tr.b].name}"); cover.Add(cells); continue; }
                    Traffic.Attract(gd, F, path, tr.w, 2);
                    gd.Raster(path, c => { if (cells.Add(c)) T[c] += tr.w; });
                    cover.Add(cells);
                }
            }
            var chains = Traffic.Network(gd, T, 0.5f, keep, 30f);
            interT = (float[])T.Clone();
            // отрезки: без кусков внутри поселений (там улицы) и долины; у каждого — имя главной пары
            var legs = new List<(List<Vector2> p, float t, string name)>();
            foreach (var ch in chains)
            {
                // какая пара поселений гонит по отрезку больше всех
                string nm = null; float bw = 0;
                for (int ti = 0; ti < trips.Count; ti++)
                {
                    int hit = 0;
                    foreach (var q in ch.p) { int c = gd.Cell(q); if (cover[ti].Contains(c) || cover[ti].Contains(c + 1) || cover[ti].Contains(c - 1) || cover[ti].Contains(c + gd.w) || cover[ti].Contains(c - gd.w)) hit++; }
                    if (hit * 2 >= ch.p.Count && trips[ti].w > bw) { bw = trips[ti].w; nm = RoadName(nodes[trips[ti].a].name, nodes[trips[ti].b].name); }
                }
                nm ??= "Дорога";
                var cur = new List<Vector2>();
                void Flush() { if (cur.Count >= 3) legs.Add((cur, ch.T, nm)); cur = new List<Vector2>(); }
                for (int i = 0; i < ch.p.Count; i++)
                {
                    var q = ch.p[i];
                    bool inside = ValleyWeight(q.x, q.y) >= 0.999f && q.x > Town.VMinX && q.x < Town.VMinX + Town.VW && q.y > Town.VMinZ && q.y < Town.VMinZ + Town.VH;
                    for (int si = 0; si < Settlements.Length && !inside; si++)
                        if (TownGate[si] > 0f && (q - Settlements[si].c).magnitude < Settlements[si].r * TownGate[si]) inside = true;
                    if (inside)
                    {
                        // конец — точно на въезде (окружность поселения), а не на последней клетке снаружи
                        if (cur.Count > 0) { cur.Add(Vector2.Lerp(cur[cur.Count - 1], q, 0.5f)); Flush(); }
                        continue;
                    }
                    if (cur.Count == 0 && i > 0) cur.Add(Vector2.Lerp(ch.p[i - 1], q, 0.5f));
                    cur.Add(q);
                }
                Flush();
            }
            legs.Sort((x, y) => y.t.CompareTo(x.t)); // главные — первыми: к ним по высоте примыкают остальные
            int seed = 0;
            foreach (var lg in legs) FinishRoad(lg.p, lg.name, seed++, list, ys, names);
            valleyStreet = null;
            RoadTraffic = new List<float>();
            foreach (var lg in legs) RoadTraffic.Add(lg.t);
            Debug.Log($"FoxLife: дороги по трафику: поездок {trips.Count}, отрезков {legs.Count}");
        }

        /// <summary>
        /// Дороги острова — из сети поездок (Landmarks.Trails): отрезки с большим трафиком. Высота — как у любой дороги
        /// (земля, сглаженная вдоль, уклон ограничен, мосты над водой), ширина в каждой точке — от трафика.
        /// Прежние дороги между поселениями (PlanRoadNet) были только черновиком для расстановки мест.
        /// </summary>
        public static void SetRoadNet(List<(List<Vector2> p, List<float> t, string name)> legs)
        {
            EnsureRoads();
            legs.Sort((a, b) => Avg(b.t).CompareTo(Avg(a.t)));
            var list = new List<Vector2[]>(); var ys = new List<float[]>(); var names = new List<string>();
            var hw = new List<float[]>(); var tr = new List<float[]>();
            int seed = 100;
            RoadTraffic = new List<float>();
            foreach (var lg in legs)
            {
                if (lg.p.Count < 3) continue;
                FinishRoad(lg.p, lg.name, seed++, list, ys, names);
                var pts = list[list.Count - 1]; var w = new float[pts.Length]; var tt = new float[pts.Length];
                float T = Avg(lg.t);
                for (int i = 0; i < pts.Length; i++)
                {
                    // трафик точки — у ближайшей исходной точки отрезка (до сглаживания)
                    int bi = 0; float bd = float.MaxValue;
                    for (int k = 0; k < lg.p.Count; k += 2) { float d = (lg.p[k] - pts[i]).sqrMagnitude; if (d < bd) { bd = d; bi = k; } }
                    tt[i] = lg.t[Mathf.Min(bi, lg.t.Count - 1)];
                }
                for (int i = 0; i < pts.Length; i++)
                {
                    float sum = 0; int c = 0;
                    for (int k = Mathf.Max(0, i - 8); k <= Mathf.Min(pts.Length - 1, i + 8); k++) { sum += tt[k]; c++; }
                    w[i] = Mathf.Max(1.0f, Traffic.Half(sum / c));
                }
                hw.Add(w); tr.Add(tt); RoadTraffic.Add(T);
            }
            roads = list.ToArray(); roadY = ys.ToArray(); roadNames = names.ToArray(); roadHalf = hw.ToArray(); roadTr = tr.ToArray();
            BuildRoadGrid();
        }

        static float Avg(List<float> a) { if (a == null || a.Count == 0) return 0f; float s = 0; foreach (var v in a) s += v; return s / a.Count; }

        /// <summary>Трафик дорог (поездок в день между поселениями) — при запекании; дальше ширину уточняют все поездки.</summary>
        public static List<float> RoadTraffic;

        /// <summary>Дорога по клеткам поиска: плавными дугами, через воду — поперёк, высота — земля, сглаженная вдоль.</summary>
        static void FinishRoad(List<Vector2> path, string name, int seed, List<Vector2[]> list, List<float[]> ys, List<string> names)
        {
            System.Func<Vector2, bool> dry = q => { int ci = Routes.Cell(q, out int ck); return !Routes.Wet(ci, ck) && Routes.Coast(ci, ck) > 3f; };
            var pts = SquareCrossings(Routes.Organic(path, 3f, 1.6f, 46f, seed * 13 + 5, dry, 2f));
            // высота — природная, сглаженная вдоль пути (без ухабов, но и без насыпей)
            var raw = new float[pts.Length]; var y = new float[pts.Length];
            for (int i = 0; i < pts.Length; i++) raw[i] = Routes.Nat(pts[i].x, pts[i].y);
            for (int i = 0; i < pts.Length; i++)
            {
                float s = 0; int c = 0;
                for (int k = Mathf.Max(0, i - 3); k <= Mathf.Min(pts.Length - 1, i + 3); k++) { s += raw[k]; c++; }
                y[i] = s / c;
            }
            // через воду — мостом: высота ровно между сухими берегами (с запасом на склоны русла), не ниже воды + 1,2 м
            for (int i = 0; i < pts.Length;)
            {
                int ci = Routes.Cell(pts[i], out int ck);
                bool w = Routes.Wet(ci, ck) || WaterNear(pts[i].x, pts[i].y, out float wh) < wh + 1.5f;
                if (!w) { i++; continue; }
                int j = i;
                while (j < pts.Length) { int cj = Routes.Cell(pts[j], out int kj); if (!(Routes.Wet(cj, kj) || WaterNear(pts[j].x, pts[j].y, out float wj) < wj + 1.5f)) break; j++; }
                int a = Mathf.Max(0, i - 3), b = Mathf.Min(pts.Length - 1, j + 2);
                for (int k = a + 1; k < b; k++) y[k] = Mathf.Max(Mathf.Lerp(y[a], y[b], (k - a) / (float)(b - a)), 1.0f);
                i = j + 1;
            }
            // уклон не круче 12 %: где земля круче — небольшая насыпь или выемка (до ~4 м)
            const float g = 0.16f * 3f;
            for (int pass = 0; pass < 4; pass++)
            {
                for (int i = 1; i < pts.Length; i++) y[i] = Mathf.Clamp(y[i], y[i - 1] - g, y[i - 1] + g);
                for (int i = pts.Length - 2; i >= 0; i--) y[i] = Mathf.Clamp(y[i], y[i + 1] - g, y[i + 1] + g);
            }
            // концы — точно на высоте того, к чему дорога приходит: к развилке уже проложенной дороги и к земле у въезда
            // в поселение; иначе на стыке — обрыв между профилями. Поправка гаснет плавно (уклон от неё ≤ ~10 %)
            float EndY(Vector2 e)
            {
                for (int r = 0; r < list.Count; r++)
                {
                    var o = list[r];
                    if ((o[0] - e).sqrMagnitude < 2.5f) return ys[r][0];
                    if ((o[o.Length - 1] - e).sqrMagnitude < 2.5f) return ys[r][o.Length - 1];
                }
                return Routes.Nat(e.x, e.y);
            }
            {
                var acc = new float[pts.Length];
                for (int i = 1; i < pts.Length; i++) acc[i] = acc[i - 1] + (pts[i] - pts[i - 1]).magnitude;
                float total = acc[pts.Length - 1];
                float d0 = EndY(pts[0]) - y[0], d1 = EndY(pts[pts.Length - 1]) - y[pts.Length - 1];
                float l0 = Mathf.Min(total * 0.5f, Mathf.Max(20f, Mathf.Abs(d0) / 0.1f)), l1 = Mathf.Min(total * 0.5f, Mathf.Max(20f, Mathf.Abs(d1) / 0.1f));
                for (int i = 0; i < pts.Length; i++)
                    y[i] += d0 * (1f - Smooth(0f, l0, acc[i])) + d1 * (1f - Smooth(0f, l1, total - acc[i]));
                // подгонка концов на коротком отрезке могла дать крутой спуск — уклон снова не круче ~16 % (концы на месте:
                // где перепад между ними больше, выходит ровный подъём по всей длине, а не ступенька у развилки)
                float y0 = y[0], yn = y[pts.Length - 1];
                // если перепад между концами круче 16 % по всей длине — уклон такой, какой нужен, но ровный (без ступени)
                float gmax = Mathf.Max(0.16f, Mathf.Abs(yn - y0) / Mathf.Max(1f, total) * 1.15f);
                for (int pass = 0; pass < 8; pass++)
                {
                    for (int i = 1; i < pts.Length - 1; i++) { float st = (pts[i] - pts[i - 1]).magnitude * gmax; y[i] = Mathf.Clamp(y[i], y[i - 1] - st, y[i - 1] + st); }
                    for (int i = pts.Length - 2; i > 0; i--) { float st = (pts[i + 1] - pts[i]).magnitude * gmax; y[i] = Mathf.Clamp(y[i], y[i + 1] - st, y[i + 1] + st); }
                    y[0] = y0; y[pts.Length - 1] = yn;
                }
            }
            list.Add(pts); ys.Add(y); names.Add(name);
        }

        static float[] WorldFileFill(int n, float v) { var a = new float[n]; for (int i = 0; i < n; i++) a[i] = v; return a; }

        static bool RoadWet(Vector2 q)
        {
            int ci = Routes.Cell(q, out int ck);
            return Routes.Wet(ci, ck) || WaterNear(q.x, q.y, out float wh) < wh + 1.5f;
        }

        /// <summary>Длина воды по прямой через точку c в направлении n (в обе стороны до сухого, не дальше max).</summary>
        static float WetSpan(Vector2 c, Vector2 n, float max, out float back, out float fwd)
        {
            back = fwd = max;
            for (float t = 0.5f; t <= max; t += 0.5f) if (!RoadWet(c - n * t)) { back = t; break; }
            for (float t = 0.5f; t <= max; t += 0.5f) if (!RoadWet(c + n * t)) { fwd = t; break; }
            return back + fwd;
        }

        /// <summary>
        /// Через реку и ручей дорога идёт поперёк воды, а не наискосок: настоящий мост ставят по кратчайшему пути
        /// через русло. Отрезок дороги у воды заменяем прямым подходом поперёк течения, концы плавно сводим.
        /// </summary>
        public static Vector2[] SquareCrossings(Vector2[] pts)
        {
            var list = new List<Vector2>(pts);
            for (int i = 1; i < list.Count - 1; i++)
            {
                if (!RoadWet(list[i])) continue;
                int j = i; while (j < list.Count - 1 && RoadWet(list[j])) j++;
                if (j >= list.Count - 1 || i < 2) { i = j; continue; }
                var a = list[i - 1]; var b = list[j];
                if ((b - a).magnitude > 40f) { i = j; continue; } // озеро, широкая вода — как есть
                var c0 = (a + b) * 0.5f;
                var road = (b - a).normalized;
                float ra = Mathf.Atan2(road.x, road.y) * Mathf.Rad2Deg;
                // середина русла по линии дороги
                WetSpan(c0, road, 30f, out float bk, out float fw); var c = c0 + road * (fw - bk) * 0.5f;
                float bestA = ra, bestL = float.MaxValue;
                for (float da = -60f; da <= 60.1f; da += 5f)
                {
                    float an = (ra + da) * Mathf.Deg2Rad; var n = new Vector2(Mathf.Sin(an), Mathf.Cos(an));
                    float L = WetSpan(c, n, 30f, out float b0, out float f0) + Mathf.Abs(da) * 0.02f;
                    if (L < bestL) { bestL = L; bestA = ra + da; }
                }
                float ba = bestA * Mathf.Deg2Rad; var dir = new Vector2(Mathf.Sin(ba), Mathf.Cos(ba));
                WetSpan(c, dir, 30f, out float back, out float fwd);
                c += dir * (fwd - back) * 0.5f; float half = (fwd + back) * 0.5f;
                float reach = half + 9f; // прямой подход по обе стороны
                // у начала и конца пути (дверь дома, причал) не выпрямляем — прямой подход прошёл бы сквозь постройку
                if ((list[0] - c).magnitude < reach + 10f || (list[list.Count - 1] - c).magnitude < reach + 10f) { i = j; continue; }
                // выкидываем точки ближе reach + 6 к середине, вставляем прямой отрезок
                int s = i - 1, e = j;
                while (s > 1 && (list[s] - c).magnitude < reach + 6f) s--;
                while (e < list.Count - 2 && (list[e] - c).magnitude < reach + 6f) e++;
                var mid = new List<Vector2>();
                for (float t = -reach; t <= reach + 0.01f; t += 3f) mid.Add(c + dir * t);
                list.RemoveRange(s + 1, e - s - 1);
                list.InsertRange(s + 1, mid);
                // плавные сопряжения: точки между старой дорогой и прямым подходом
                var A = list[s]; var A1 = mid[0];
                var B1 = mid[mid.Count - 1]; var B = list[s + 1 + mid.Count];
                var inA = new List<Vector2> { Vector2.Lerp(A, A1 - dir * 3f, 0.5f), A1 - dir * 3f * 0.4f };
                var inB = new List<Vector2> { B1 + dir * 3f * 0.4f, Vector2.Lerp(B1 + dir * 3f, B, 0.5f) };
                if ((A1 - A).magnitude > 4f) { list.InsertRange(s + 1, inA); mid.InsertRange(0, inA); }
                int endIdx = list.IndexOf(B1);
                if ((B - B1).magnitude > 4f && endIdx >= 0) list.InsertRange(endIdx + 1, inB);
                i = endIdx >= 0 ? endIdx + 1 : s + mid.Count;
            }
            return list.ToArray();
        }

        /// <summary>Расстояние до оси ближайшей дороги (до ~24 м; дальше — 999) и высота дороги там.</summary>
        public static float RoadDist(float x, float z, out float y)
        {
            y = 0;
            EnsureRoads();
            if (rgrid == null) return 999f;
            return rgrid.Nearest(x, z, out y, out _, out _);
        }

        public static float RoadDist(float x, float z) => RoadDist(x, z, out _);
    }
}

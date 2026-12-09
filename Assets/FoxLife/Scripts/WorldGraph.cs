using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Граф мира: как устроен остров, чтобы всё в нём было осмысленным, а лисички потом могли по нему жить и ездить.
    /// <list type="bullet">
    /// <item>Места (<see cref="Nodes"/>): столица, деревни, хутора, станции трамвая, причалы воздушных шаров, родники, устья.</item>
    /// <item>Дороги (<see cref="Island.Roads"/>) — между поселениями, концы — в поселении или на другой дороге (развилка).</item>
    /// <item>Тропинки (<see cref="Lanes"/>) — от каждого хутора и отдельного дома к дороге.</item>
    /// <item>Трамвай (<see cref="Trams"/>) — линии по дорогам, у каждой станции свой перрон и название; рельсы идут
    ///   плавным профилем с уклоном не круче 7 %, земля под ними — насыпь или выемка (<see cref="RailDist"/>).</item>
    /// <item>Воздушные шары (<see cref="Balloons"/>) — рейсы между причальными башнями.</item>
    /// <item>Реки и ручьи (<see cref="Rivers"/>) — от родника до моря, озера или другой реки.</item>
    /// <item>Дома (<see cref="Homes"/>) — у каждого дверь и путь к дороге: в каждый дом потом можно будет заселиться.</item>
    /// </list>
    /// Граф детерминированный (считается одинаково у хоста и гостя). Проверка — <see cref="Check"/>, картинка —
    /// <see cref="SavePng"/> (автотест <c>-foxisland</c> и <c>-foxworld</c> кладут worldgraph.png и worldgraph.txt).
    /// </summary>
    public static class WorldGraph
    {
        public enum NodeKind { Town, Village, Hamlet, Landmark, Station, BalloonPort, Spring, Mouth }
        public class Node { public NodeKind kind; public string name; public Vector2 p; }
        public class Home { public Vector2 p, door; public float yaw, r; public Landmarks.HouseKind kind; public int site = -1; public float[] yawBox; }
        public class Lane { public string name; public Vector2[] p; public float[] y; public float[] w; public float t = 1f; public List<int> stairs = new List<int>(); public float W(int i) => w != null && i < w.Length ? w[i] : 0.85f; }
        public class Station { public string name; public float s; public Vector3 pos; public Vector2 dir; }
        public class TramLine
        {
            public string name; public Color color; public Vector3[] pts; public float[] acc; public List<Station> stations = new List<Station>();
            public int[] mode;        // 0 — по земле, 1 — виадук, 2 — тоннель
            public bool[] inValley;   // по улицам долины (рельсы вровень с мостовой)
            /// <summary>Разворотные кольца на концах (одна колея): у начала (из обратной колеи в прямую) и у конца (из прямой в обратную).</summary>
            public Vector3[] loopA, loopB;
            public float Length => acc[acc.Length - 1];
            /// <summary>Способ в точке s: 0 — по земле, 1 — виадук, 2 — тоннель.</summary>
            public int ModeAt(float s)
            {
                int i = System.Array.BinarySearch(acc, Mathf.Clamp(s, 0, Length));
                if (i < 0) i = ~i;
                return mode[Mathf.Clamp(i, 0, mode.Length - 1)];
            }
            /// <summary>Точка линии на расстоянии s от начала и направление движения.</summary>
            public Vector3 At(float s, out Vector3 dir)
            {
                s = Mathf.Clamp(s, 0, Length);
                int i = System.Array.BinarySearch(acc, s);
                if (i < 0) i = ~i;
                i = Mathf.Clamp(i, 1, pts.Length - 1);
                float k = Mathf.InverseLerp(acc[i - 1], acc[i], s);
                dir = (pts[i] - pts[i - 1]).normalized;
                return Vector3.Lerp(pts[i - 1], pts[i], k);
            }
        }
        public class BalloonRoute { public string from, to; public Vector3 a, b; }
        public class River { public string name, source, mouth; public Vector2[] p; }

        public static readonly List<Node> Nodes = new List<Node>();
        public static readonly List<Home> Homes = new List<Home>();
        public static readonly List<Lane> Lanes = new List<Lane>();
        public static readonly List<BalloonRoute> Balloons = new List<BalloonRoute>();
        public static readonly List<River> Rivers = new List<River>();

        public static Node AddNode(NodeKind k, string name, Vector2 p)
        {
            var n = new Node { kind = k, name = name, p = p };
            Nodes.Add(n);
            return n;
        }

        // ================= трамвай =================

        static List<TramLine> trams;
        static bool railsBuilding;
        static SegGrid railGrid;
        public static List<TramLine> Trams { get { EnsureRails(); return trams; } }

        static Vector2 M(float u, float v) => Island.M(u, v);

        /// <summary>Ось дороги (дороги теперь без шума — это сама точка).</summary>
        public static Vector2 RoadAxis(Vector2 c) => c;

        /// <summary>Цена шага для рельсов: уклон до 5 % почти бесплатно, круче — очень дорого; вода — мост; не по самой дороге.</summary>
        static float RailCost(int i0, int k0, int i1, int k1, float len)
        {
            float x = Routes.X(i1), z = Routes.Z(k1);
            if (Routes.Coast(i1, k1) < 3f) return float.PositiveInfinity;
            float gr = Routes.Grade(i0, k0, i1, k1, len);
            float c = len * (1f + 15f * gr + 1500f * Mathf.Max(0f, gr - 0.06f) * Mathf.Max(0f, gr - 0.06f)); // круче — выемка, насыпь или тоннель
            if (Routes.Wet(i1, k1)) c += len * 10f;
            // вдоль реки (на её пойме) — дорого: линия пересекает реку поперёк, а не тянется виадуком вдоль русла
            float rvd = Island.RiverDist(x, z), rh = Island.RiverHalf(z);
            if (rvd > rh + 1f && rvd < rh + 30f) c += len * 3f;
            if (Routes.Valley(i1, k1) > 0.5f) c += len * 30f; // мимо Лисьей Долины, не по её улицам
            if (Island.LakeDist(x, z) < 1.08f) return float.PositiveInfinity;
            if (Island.RoadDist(x, z) < 8f) c += len * 4f; // не вдоль дороги (пересекать можно)
            if ((new Vector2(x, z) - Island.Settlements[0].c).magnitude < 50f) c += len * 20f; // центр столицы с площадью — в обход
            // не вдоль уже проложенной линии: две линии рядом на разной высоте — обрыв между ними, а ехать
            // параллельно незачем (каждая линия везёт в свою сторону)
            if (railNear.Contains(((long)i1 << 32) | (uint)k1)) c += len * 6f;
            return c;
        }

        static readonly HashSet<long> railNear = new HashSet<long>();

        static void MarkRail(TramLine t)
        {
            const int R = 6; // клеток по 4 м — около 24 м
            for (int j = 0; j < t.pts.Length; j += 3)
            {
                int ci = Routes.Cell(new Vector2(t.pts[j].x, t.pts[j].z), out int ck);
                for (int a = -R; a <= R; a++)
                    for (int b = -R; b <= R; b++)
                        if (a * a + b * b <= R * R) railNear.Add(((long)(ci + a) << 32) | (uint)(ck + b));
            }
        }

        /// <summary>Кусок линии: поиск по рельефу между точками (find = true) или готовая ломаная (по улицам долины, через реку).</summary>
        struct Leg { public Vector2[] p; public bool find; }

        static Leg Find(params Vector2[] p) => new Leg { p = p, find = true };
        static Leg Fixed(params Vector2[] p) => new Leg { p = p, find = false };

        /// <summary>Остановка «Лисья Долина» — у восточного выезда из долины, рядом с Восточным трактом.</summary>
        public static readonly Vector2 ValleyStop = new Vector2(178f, -32f);

        static void EnsureRails()
        {
            if (trams != null || railsBuilding) return;
            railsBuilding = true;
            var list = new List<TramLine>();
            try
            {
                if (WorldFile.Loaded) list.AddRange(WorldFile.LoadTrams()); // линии — из карты мира
                else MakeLines(list);
            }
            catch (System.Exception e) { Debug.LogWarning("WorldGraph rails: " + e); }
            trams = list;
            railGrid = new SegGrid(14f);
            foreach (var t in trams)
            {
                for (int i = 0; i + 1 < t.pts.Length; i++)
                {
                    var a = t.pts[i]; var b = t.pts[i + 1];
                    railGrid.Add(new Vector2(a.x, a.z), new Vector2(b.x, b.z), a.y, b.y, 0, 0, Mathf.Min(t.mode[i], t.mode[i + 1])); // кусок у входа в тоннель — ещё выемка
                }
                foreach (var lp in new[] { t.loopA, t.loopB })
                    if (lp != null) for (int i = 0; i + 1 < lp.Length; i++) railGrid.Add(new Vector2(lp[i].x, lp[i].z), new Vector2(lp[i + 1].x, lp[i + 1].z), lp[i].y, lp[i + 1].y, 0, 0, 0);
            }
            railsBuilding = false;
        }

        /// <summary>Расстояние от оси двойного пути до оси каждой колеи (м): встречные вагоны расходятся, а не проезжают друг сквозь друга.</summary>
        public const float TrackGap = 1.6f;
        /// <summary>Половина ширины полотна двойного пути (щебень, шпалы) — от оси.</summary>
        public const float RailHalf = 3.0f;

        /// <summary>
        /// Одна линия через весь остров — от Пшеничной Горки мимо Лисьей Долины в Хартбрук, оттуда через Мшистый лес
        /// в Деревню на Сваях и вдоль берега к Ракушечному Причалу: каждое поселение на линии, пересадок нет.
        /// Остановки — в поселениях; промежуточные — только там, где рядом живут (<see cref="AddCatchmentStops"/>).
        /// </summary>
        static void MakeLines(List<TramLine> list)
        {
            var S = Island.Settlements;
            list.Add(MakeLine("Островная линия", new Color(0.79f, 0.29f, 0.25f), new[]
                {
                    Find(S[1].c + (ValleyStop - S[1].c).normalized * S[1].r * 1.25f, ValleyStop), // от края деревни, не через её лужайку
                    Find(ValleyStop, M(0.465f, 0.645f)),
                    // через реку в сотне метров южнее площади — прямым виадуком поперёк русла (Straighten), дальше на восток;
                    // не через центр (там площадь и улицы) и не вниз к гавани с разворотом
                    // поиск пути по склонам обходит речную долину ради пологого уклона (линия уходила к гавани и
                    // возвращалась петлёй) — настоящая дорога перекидывает виадук: здесь — прямо поперёк долины
                    Fixed(M(0.465f, 0.645f), M(0.57f, 0.64f)),
                    Find(M(0.57f, 0.64f), M(0.70f, 0.49f)),
                    Find(M(0.70f, 0.49f), S[4].c + (M(0.70f, 0.49f) - S[4].c).normalized * S[4].r * 1.3f),
                    Find(S[4].c + (M(0.70f, 0.49f) - S[4].c).normalized * S[4].r * 1.3f, S[5].c),
                },
                ("Пшеничная Горка", S[1].c), ("Лисья Долина", ValleyStop), ("Хартбрук", S[0].c),
                ("Деревня на Сваях", S[4].c), ("Ракушечный Причал", S[5].c)));
        }

        /// <summary>
        /// Промежуточные остановки — где рядом живут: точка линии, у которой в 260 м больше всего домов, которым до
        /// остановок поселений дальше 320 м; не ближе 420 м к соседней остановке. Без домов — без остановки.
        /// </summary>
        public static void AddCatchmentStops(TramLine line)
        {
            for (int round = 0; round < 3; round++)
            {
                float bestS = -1f; int best = 0; Vector2 bp = Vector2.zero;
                for (float s = 40f; s < line.Length - 40f; s += 15f)
                {
                    var p3 = line.At(s, out _); var p = new Vector2(p3.x, p3.z);
                    bool near = false;
                    foreach (var st in line.stations) if (Mathf.Abs(st.s - s) < 420f) near = true;
                    if (near || line.ModeAt(s) != 0) continue;
                    int cnt = 0;
                    foreach (var h in Homes)
                    {
                        if ((h.p - p).sqrMagnitude > 260f * 260f) continue;
                        bool served = false;
                        foreach (var st in line.stations) if ((new Vector2(st.pos.x, st.pos.z) - h.p).sqrMagnitude < 320f * 320f) served = true;
                        if (!served) cnt++;
                    }
                    if (cnt > best) { best = cnt; bestS = s; bp = p; }
                }
                if (best < 5 || bestS < 0f) break;
                var z = Island.ZoneAt(bp.x, bp.y);
                string name = z == Zone.Mosslight ? "Мшистый лес" : z == Zone.Highlands ? "Вересковая" : z == Zone.Fields ? "Полевая" : z == Zone.Birchwood ? "Берёзовая" : z == Zone.Elderwood ? "Старолесье" : "Луговая";
                foreach (var st in line.stations) if (st.name == name) name += " вторая";
                var pos = line.At(bestS, out var dir);
                line.stations.Add(new Station { name = name, s = bestS, pos = pos, dir = new Vector2(dir.x, dir.z).normalized });
                line.stations.Sort((a, b) => a.s.CompareTo(b.s));
            }
        }

        static TramLine MakeLine(string name, Color col, Leg[] legs, params (string name, Vector2 near)[] stops)
        {
            // путь
            var route = new List<Vector2>(); var fixedPt = new List<bool>();
            foreach (var leg in legs)
            {
                List<Vector2> pts;
                if (leg.find)
                {
                    var f = Routes.Find(leg.p[0], leg.p[1], RailCost, 240f) ?? new List<Vector2> { leg.p[0], leg.p[1] };
                    // рельсы — плавными дугами: убираем «лесенку» сетки и сглаживаем сильнее, чем дороги
                    pts = new List<Vector2>(Routes.Resample(Routes.Smooth(Routes.Simplify(Routes.NoZigzag(f), 3f), 4), 1.5f));
                }
                else pts = new List<Vector2>(Routes.Resample(new List<Vector2>(leg.p), 1.5f));
                while (route.Count > 0 && pts.Count > 1 && (route[route.Count - 1] - pts[0]).magnitude < 1.2f) pts.RemoveAt(0); // стык кусков без «ступеньки»
                foreach (var q in pts) { route.Add(q); fixedPt.Add(!leg.find); }
            }
            {
                // стыки кусков без разворотов
                // стыки кусков без разворотов и изломов: всю трассу ещё раз сглаживаем (улицы долины почти не сдвигаются)
                var clean = new List<Vector2>(Routes.Resample(Routes.Smooth(Routes.Simplify(Routes.NoZigzag(route, 0.2f), 0.6f), 3), 1.5f));
                {
                    var fx = new List<bool>();
                    foreach (var q in clean) { int bi = 0; float bd = float.MaxValue; for (int i = 0; i < route.Count; i++) { float d = (route[i] - q).sqrMagnitude; if (d < bd) { bd = d; bi = i; } } fx.Add(fixedPt[bi]); }
                    route = clean; fixedPt = fx;
                }
            }
            // через реку — прямо и поперёк русла (кратчайший виадук), а не дугой вдоль воды
            Straighten(route, fixedPt);
            // настоящая железная дорога: без петель, без крюков на концах и без поворотов круче радиуса ~28 м
            RemoveLoops(route, fixedPt);
            TrimHooks(route, fixedPt);
            LimitCurvature(route, fixedPt, 28f);
            int n = route.Count;
            // высота: природная земля; в долине — сама улица (рельсы вровень с мостовой)
            var nat = new float[n]; var y = new float[n]; var lockY = new bool[n];
            for (int i = 0; i < n; i++)
            {
                var q = route[i];
                // через дорогу — переезд вровень с дорогой (рельсы не режут дорогу канавой)
                bool cross = Island.RoadDist(q.x, q.y, out float roadY) < 3.2f;
                nat[i] = cross ? roadY : Routes.Nat(q.x, q.y);
                lockY[i] = cross;
            }
            // сглаживание окном ~15 м и уклон не круче 6 %
            for (int i = 0; i < n; i++)
            {
                if (lockY[i]) { y[i] = nat[i]; continue; }
                float s = 0; int c = 0;
                for (int k = Mathf.Max(0, i - 5); k <= Mathf.Min(n - 1, i + 5); k++) { s += Mathf.Max(nat[k], 1.3f); c++; }
                y[i] = s / c;
            }
            const float grade = 0.06f * 1.5f;
            int lastLock = -1;
            var nextLock = new int[n];
            for (int i = n - 1, nl = -1; i >= 0; i--) { if (lockY[i]) nl = i; nextLock[i] = nl; }
            for (int i = 0; i < n; i++)
            {
                if (lockY[i]) { lastLock = i; continue; }
                float lo = float.MinValue, hi = float.MaxValue;
                if (lastLock >= 0) { lo = Mathf.Max(lo, y[lastLock] - grade * (i - lastLock)); hi = Mathf.Min(hi, y[lastLock] + grade * (i - lastLock)); }
                int nl = nextLock[i];
                if (nl >= 0) { lo = Mathf.Max(lo, y[nl] - grade * (nl - i)); hi = Mathf.Min(hi, y[nl] + grade * (nl - i)); }
                y[i] = lo > hi ? (lo + hi) * 0.5f : Mathf.Clamp(y[i], lo, hi);
            }
            for (int pass = 0; pass < 6; pass++)
            {
                for (int i = 1; i < n; i++) if (!lockY[i]) y[i] = Mathf.Clamp(y[i], y[i - 1] - grade, y[i - 1] + grade);
                for (int i = n - 2; i >= 0; i--) if (!lockY[i]) y[i] = Mathf.Clamp(y[i], y[i + 1] - grade, y[i + 1] + grade);
            }
            // и снова — рядом с улицей долины (проходы выше могли сдвинуть соседей закреплённых точек)
            lastLock = -1;
            for (int i = 0; i < n; i++)
            {
                if (lockY[i]) { lastLock = i; continue; }
                float lo = float.MinValue, hi = float.MaxValue;
                if (lastLock >= 0) { lo = Mathf.Max(lo, y[lastLock] - grade * (i - lastLock)); hi = Mathf.Min(hi, y[lastLock] + grade * (i - lastLock)); }
                int nl = nextLock[i];
                if (nl >= 0) { lo = Mathf.Max(lo, y[nl] - grade * (nl - i)); hi = Mathf.Min(hi, y[nl] + grade * (nl - i)); }
                y[i] = lo > hi ? (lo + hi) * 0.5f : Mathf.Clamp(y[i], lo, hi);
            }
            // способ: по земле (насыпь или выемка до ~4 м), тоннель (земля выше на 5 м и больше), виадук (над водой или оврагом)
            var mode = new int[n];
            for (int i = 0; i < n; i++)
            {
                if (lockY[i]) continue;
                float d = y[i] - nat[i];
                // и у самой кромки воды — уже виадук: соседняя точка в воде, насыпь на откосе берега не держится
                bool wetNear = nat[i] < 0.2f || (i > 0 && nat[i - 1] < 0.2f) || (i + 1 < n && nat[i + 1] < 0.2f);
                mode[i] = d < -5f ? 2 : (d > 3f || wetNear) ? 1 : 0;
            }
            // тоннель — только сквозь настоящий холм: длинный (от ~36 м) и где-то над ним 8 м земли и больше;
            // иначе это выемка с пологими травяными откосами. Короткие виадуки — насыпь.
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < n;)
                {
                    int j = i; while (j < n && mode[j] == mode[i]) j++;
                    float cover = 0; for (int k = i; k < j; k++) cover = Mathf.Max(cover, nat[k] - y[k]);
                    if ((mode[i] == 2 && (j - i < 24 || cover < 8f)) || (mode[i] == 1 && j - i < 5)) for (int k = i; k < j; k++) mode[k] = 0;
                    i = j;
                }
            // у входа в тоннель выемка заходит на пару метров внутрь: за порталом — проём, а не стенка земли
            for (int i = 0; i < n;)
            {
                int j = i; while (j < n && mode[j] == mode[i]) j++;
                if (mode[i] == 2) { mode[i] = 0; if (i + 1 < j) mode[i + 1] = 0; mode[j - 1] = 0; if (j - 2 > i) mode[j - 2] = 0; }
                i = j;
            }
            var line = new TramLine { name = name, color = col, pts = new Vector3[n], acc = new float[n], mode = mode, inValley = lockY };
            for (int i = 0; i < n; i++) line.pts[i] = new Vector3(route[i].x, y[i], route[i].y);
            for (int i = 1; i < n; i++) line.acc[i] = line.acc[i - 1] + (line.pts[i] - line.pts[i - 1]).magnitude;
            line.loopB = Loop(line.pts[n - 1], (line.pts[n - 1] - line.pts[Mathf.Max(0, n - 6)]).normalized, true);
            line.loopA = Loop(line.pts[0], (line.pts[0] - line.pts[Mathf.Min(n - 1, 5)]).normalized, false);
            foreach (var st in stops)
            {
                // станция — у места, по земле (не в тоннеле и не на виадуке, и не у портала), на прямом участке:
                // перрон длиной 12 м вдоль изогнутых путей не встаёт
                float best = float.MaxValue, bs = 0;
                for (int i = 0; i < n; i++)
                {
                    bool ground = true;
                    for (int k = Mathf.Max(0, i - 8); k <= Mathf.Min(n - 1, i + 8); k++) if (mode[k] != 0) ground = false;
                    if (!ground) continue;
                    var da = route[Mathf.Min(n - 1, i + 6)] - route[i]; var db = route[i] - route[Mathf.Max(0, i - 6)];
                    float turn = da.sqrMagnitude > 0.01f && db.sqrMagnitude > 0.01f ? Vector2.Angle(da, db) : 0f;
                    // изгиб под перроном дорог: лучше отойти от места на сотню метров, чем ставить перрон на дугу
                    float d = (route[i] - st.near).magnitude + turn * 4f + Mathf.Max(0f, turn - 12f) * 30f;
                    // две станции в одном месте не ставим: до соседней — не меньше 80 м
                    foreach (var o in line.stations) if (Mathf.Abs(line.acc[i] - o.s) < 80f) d += 9999f;
                    if (d < best) { best = d; bs = line.acc[i]; }
                }
                bs = Mathf.Clamp(bs, 6f, line.Length - 6f);
                var p = line.At(bs, out var dir);
                line.stations.Add(new Station { name = st.name, s = bs, pos = p, dir = new Vector2(dir.x, dir.z).normalized });
            }
            line.stations.Sort((a, b) => a.s.CompareTo(b.s));
            return line;
        }

        /// <summary>
        /// Переход через реку и ручей — прямой и поперёк воды: середина перехода, направление с кратчайшим пролётом
        /// (±60° от трассы), прямой отрезок на пролёт и по 30 м подходов с каждой стороны (точки закреплены).
        /// </summary>
        static void Straighten(List<Vector2> r, List<bool> fx)
        {
            bool Wet(Vector2 q) => Island.RiverDist(q.x, q.y) < Island.RiverHalf(q.y) + 1f || Island.WaterNear(q.x, q.y, out float h) < h + 1f;
            for (int i = 1; i < r.Count - 1; i++)
            {
                if (!Wet(r[i])) continue;
                int j = i; while (j < r.Count - 1 && Wet(r[j])) j++;
                if (i < 30 || j > r.Count - 30) { i = j; continue; } // у концов линии — как есть
                var c = (r[i - 1] + r[j]) * 0.5f; var road = (r[j] - r[i - 1]).normalized;
                float ra = Mathf.Atan2(road.x, road.y), bestA = ra, bestL = float.MaxValue;
                for (float da = -60f; da <= 60.1f; da += 5f)
                {
                    float an = ra + da * Mathf.Deg2Rad; var nd = new Vector2(Mathf.Sin(an), Mathf.Cos(an));
                    float L = 0; for (float t = -40f; t <= 40f; t += 1f) if (Wet(c + nd * t)) L += 1f;
                    L += Mathf.Abs(da) * 0.05f;
                    if (L < bestL) { bestL = L; bestA = an; }
                }
                var dir = new Vector2(Mathf.Sin(bestA), Mathf.Cos(bestA));
                if (Vector2.Dot(dir, road) < 0) dir = -dir;
                float reach = bestL * 0.5f + 30f;
                int s = i - 1, e = j;
                while (s > 1 && (r[s] - c).magnitude < reach) s--;
                while (e < r.Count - 2 && (r[e] - c).magnitude < reach) e++;
                var mid = new List<Vector2>(); var mf = new List<bool>();
                for (float t = -reach; t <= reach + 0.01f; t += 1.5f) { mid.Add(c + dir * t); mf.Add(true); }
                r.RemoveRange(s + 1, e - s - 1); fx.RemoveRange(s + 1, e - s - 1);
                r.InsertRange(s + 1, mid); fx.InsertRange(s + 1, mf);
                i = s + 1 + mid.Count;
            }
        }

        /// <summary>
        /// Разворотное кольцо на конце линии (одна колея, как у настоящего трамвая): вагон приходит по своей (правой)
        /// колее, огибает кольцо за конечной и уходит по другой. e — конец оси, d — наружу. atEnd — у конца линии
        /// (из прямой колеи в обратную), иначе у начала (из обратной в прямую). Высота — как у конца путей.
        /// </summary>
        static Vector3[] Loop(Vector3 e, Vector3 d, bool atEnd)
        {
            // кольцо-«капля»: колеи от конечной идут рядом, потом расходятся плавной дугой наружу и замыкаются окружностью
            // (270°, против часовой — правостороннее движение: приходят по правой колее, уходят по левой). Ни изломов,
            // ни пересечения колей у горловины. Локальные оси: u — от конечной наружу, v — вправо.
            var d2 = new Vector2(d.x, d.z).normalized; var right = new Vector2(d2.y, -d2.x);
            var E = new Vector2(e.x, e.z);
            const float R = 14f, Neck = 5f, Lc = 12f + R * 0.7071f + Neck;
            Vector2 L(float u, float v) => E + d2 * u + right * v;
            var pts = new List<Vector2>();
            void Bez(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3)
            {
                float len = (p3 - p0).magnitude + 1f; int steps = Mathf.Max(4, Mathf.CeilToInt(len / 1.5f));
                for (int k = 0; k < steps; k++)
                {
                    float t = k / (float)steps, m = 1f - t;
                    pts.Add(m * m * m * p0 + 3f * m * m * t * p1 + 3f * m * t * t * p2 + t * t * t * p3);
                }
            }
            float g = TrackGap;
            // горловина: прямо, рядом со своей колеёй
            for (float u = 0; u < Neck; u += 1.5f) pts.Add(L(u, g));
            // правая ветвь: из (Neck, g) по оси — к окружности в точке 135°, касательно (наружу и вправо)
            const float c45 = 0.7071f;
            Vector2 P3 = L(Lc - R * c45, R * c45), T3 = (d2 + right).normalized;
            Bez(L(Neck, g), L(Neck + 6f, g), P3 - T3 * 6f, P3);
            // окружность: от 135° до −135° (по часовой в осях u, v — это против часовой на карте)
            int arcN = Mathf.CeilToInt(R * Mathf.PI * 1.5f / 1.5f);
            for (int k = 0; k < arcN; k++)
            {
                float ph = Mathf.Deg2Rad * Mathf.Lerp(135f, -135f, k / (float)arcN);
                pts.Add(L(Lc + R * Mathf.Cos(ph), R * Mathf.Sin(ph)));
            }
            Vector2 Q0 = L(Lc - R * c45, -R * c45), T0 = (-d2 + right).normalized; // касательная: назад и к оси
            Bez(Q0, Q0 + T0 * 6f, L(Neck + 6f, -g), L(Neck, -g));
            for (float u = Neck; u > 0.01f; u -= 1.5f) pts.Add(L(u, -g));
            pts.Add(L(0, -g));
            var res = new Vector3[pts.Count];
            for (int i = 0; i < pts.Count; i++) res[i] = new Vector3(pts[i].x, e.y, pts[i].y);
            // (у начала d смотрит назад вдоль линии: вагон приходит по обратной колее справа от себя — и порядок тот же)
            return res;
        }

        /// <summary>Петля трассы (путь вернулся к себе ближе 8 м) — вырезаем её.</summary>
        static void RemoveLoops(List<Vector2> r, List<bool> fx)
        {
            for (int i = 0; i < r.Count; i++)
                for (int j = r.Count - 1; j > i + 12; j--)
                    if ((r[j] - r[i]).sqrMagnitude < 64f)
                    {
                        // путь по петле (j − i шагов по 1,5 м) намного длиннее прямой — это петля
                        if ((j - i) * 1.5f > (r[j] - r[i]).magnitude * 3f + 20f) { r.RemoveRange(i + 1, j - i - 1); fx.RemoveRange(i + 1, j - i - 1); }
                        break;
                    }
        }

        /// <summary>Крюк на конце линии (последние метры круто заворачивают к точке поселения) — обрезаем.</summary>
        static void TrimHooks(List<Vector2> r, List<bool> fx)
        {
            float Turn(int from, int dir)
            {
                float tot = 0;
                for (int k = 1; k < 10; k++)
                {
                    int a = from + dir * (k - 1), b = from + dir * k, c = from + dir * (k + 1);
                    if (c < 0 || c >= r.Count) break;
                    tot += Vector2.Angle(r[b] - r[a], r[c] - r[b]);
                }
                return tot;
            }
            while (r.Count > 30 && Turn(0, 1) > 40f) { r.RemoveAt(0); fx.RemoveAt(0); }
            while (r.Count > 30 && Turn(r.Count - 1, -1) > 40f) { r.RemoveAt(r.Count - 1); fx.RemoveAt(fx.Count - 1); }
        }

        /// <summary>Повороты не круче радиуса minR: точки на крутом изгибе понемногу сдвигаем к середине соседей.</summary>
        static void LimitCurvature(List<Vector2> r, List<bool> fx, float minR)
        {
            for (int pass = 0; pass < 6000; pass++) // широкая дуга расходится по трассе медленно (как диффузия) — проходов нужно много
            {
                bool changed = false;
                for (int i = 1; i + 1 < r.Count; i++)
                {
                    var a = r[i - 1]; var b = r[i]; var c = r[i + 1];
                    float seg = ((b - a).magnitude + (c - b).magnitude) * 0.5f;
                    float ang = Vector2.Angle(b - a, c - b) * Mathf.Deg2Rad;
                    if (ang <= seg / minR * 1.05f) continue;
                    r[i] = Vector2.Lerp(b, (a + c) * 0.5f, fx[i] ? 0.2f : 0.5f);
                    changed = true;
                }
                if (!changed) break;
            }
            // шаг снова ровный
            var res = Routes.Resample(r, 1.5f);
            var nfx = new List<bool>();
            foreach (var q in res) { int bi = 0; float bd = float.MaxValue; for (int i = 0; i < r.Count; i++) { float d = (r[i] - q).sqrMagnitude; if (d < bd) { bd = d; bi = i; } } nfx.Add(fx[bi]); }
            r.Clear(); r.AddRange(res); fx.Clear(); fx.AddRange(nfx);
        }

        /// <summary>Наименьший радиус поворота линии (м) и где он (для проверок плана).</summary>
        public static float MinRadius(TramLine t, out Vector2 at)
        {
            float best = float.MaxValue; at = Vector2.zero;
            for (int i = 3; i + 3 < t.pts.Length; i++)
            {
                if (t.inValley != null && (t.inValley[i - 3] || t.inValley[i + 3])) continue; // по улицам долины — трамвай, ему можно
                var a = new Vector2(t.pts[i - 3].x, t.pts[i - 3].z); var b = new Vector2(t.pts[i].x, t.pts[i].z); var c = new Vector2(t.pts[i + 3].x, t.pts[i + 3].z);
                float ang = Vector2.Angle(b - a, c - b) * Mathf.Deg2Rad;
                if (ang < 1e-3f) continue;
                float rad = ((b - a).magnitude + (c - b).magnitude) * 0.5f / ang;
                if (rad < best) { best = rad; at = b; }
            }
            return best;
        }

        /// <summary>Расстояние до ближайших рельсов (до ~14 м; дальше — 999), высота полотна и способ: 0 — по земле, 1 — виадук, 2 — тоннель.</summary>
        public static float RailDist(float x, float z, out float y, out int mode)
        {
            y = 0; mode = -1;
            if (trams == null) { if (railsBuilding || Routes.NoWays) return 999f; EnsureRails(); }
            if (railGrid == null) return 999f;
            return railGrid.Nearest(x, z, out y, out _, out mode);
        }

        public static float RailDist(float x, float z, out float y) => RailDist(x, z, out y, out _);

        public static float RailDist(float x, float z) => RailDist(x, z, out _);

        // ================= тропинки =================

        static Dictionary<long, List<(int lane, int seg)>> laneGrid;
        static long GKey(int x, int z) => ((long)x << 32) ^ (uint)z;

        public static void BuildLaneGrid()
        {
            laneGrid = new Dictionary<long, List<(int, int)>>();
            for (int li = 0; li < Lanes.Count; li++)
            {
                var p = Lanes[li].p;
                for (int i = 0; i + 1 < p.Length; i++)
                {
                    int x0 = Mathf.FloorToInt((Mathf.Min(p[i].x, p[i + 1].x) - 4f) / 16f), x1 = Mathf.FloorToInt((Mathf.Max(p[i].x, p[i + 1].x) + 4f) / 16f);
                    int z0 = Mathf.FloorToInt((Mathf.Min(p[i].y, p[i + 1].y) - 4f) / 16f), z1 = Mathf.FloorToInt((Mathf.Max(p[i].y, p[i + 1].y) + 4f) / 16f);
                    for (int x = x0; x <= x1; x++)
                        for (int z = z0; z <= z1; z++)
                        {
                            if (!laneGrid.TryGetValue(GKey(x, z), out var l)) laneGrid[GKey(x, z)] = l = new List<(int, int)>();
                            l.Add((li, i));
                        }
                }
            }
        }

        /// <summary>Расстояние до ближайшей тропинки (до 4 м; дальше — 99).</summary>
        public static float LaneDist(float x, float z)
        {
            Landmarks.EnsurePlan();
            if (laneGrid == null || !laneGrid.TryGetValue(GKey(Mathf.FloorToInt(x / 16f), Mathf.FloorToInt(z / 16f)), out var l)) return 99f;
            float best = 99f;
            var q = new Vector2(x, z);
            foreach (var (li, si) in l)
            {
                var a = Lanes[li].p[si]; var ab = Lanes[li].p[si + 1] - a;
                float k = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                best = Mathf.Min(best, (a + ab * k - q).magnitude);
            }
            return best;
        }

        /// <summary>У тропинок есть свой продольный профиль (земля под ними выровнена вдоль) — с этого момента.</summary>
        public static bool LanesGraded;

        /// <summary>
        /// Профиль тропинок: земля под тропинкой, сглаженная вдоль (скользящее среднее ±4,5 м), но не дальше ±0,7 м
        /// от природной и без сдвига у концов (у двери и на стыке с дорогой). Без него ступеньки повторяли каждый
        /// уступ вокселей (первая — в три воксела), а тропинка шла по земле ухабами.
        /// </summary>
        public static void GradeLanes()
        {
            LanesGraded = false;
            foreach (var l in Lanes)
            {
                int n = l.p.Length;
                var raw = new float[n]; var y = new float[n];
                for (int i = 0; i < n; i++) raw[i] = Town.Height(l.p[i].x, l.p[i].y);
                float s = 0, L = 0;
                for (int i = 1; i < n; i++) L += (l.p[i] - l.p[i - 1]).magnitude;
                for (int i = 0; i < n; i++)
                {
                    if (i > 0) s += (l.p[i] - l.p[i - 1]).magnitude;
                    float sum = 0, wsum = 0;
                    for (int k = Mathf.Max(0, i - 3); k <= Mathf.Min(n - 1, i + 3); k++) { float w = 4f - Mathf.Abs(k - i); sum += raw[k] * w; wsum += w; }
                    float taper = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(s, L - s) / 4f));
                    y[i] = raw[i] + Mathf.Clamp(sum / wsum - raw[i], -0.7f, 0.7f) * taper;
                }
                l.y = y;
            }
            LanesGraded = true;
        }

        /// <summary>Насколько точка дальше края ближайшей тропы (на тропе — меньше нуля; до ~4 м), её трафик и высота профиля.</summary>
        public static float LaneEdge(float x, float z, out float traffic, out float y)
        {
            traffic = 0f; y = float.NaN;
            Landmarks.EnsurePlan();
            if (laneGrid == null || !laneGrid.TryGetValue(GKey(Mathf.FloorToInt(x / 16f), Mathf.FloorToInt(z / 16f)), out var l)) return 99f;
            float best = 99f;
            var q = new Vector2(x, z);
            foreach (var (li, si) in l)
            {
                var ln = Lanes[li];
                var a = ln.p[si]; var ab = ln.p[si + 1] - a;
                float k = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                float d = (a + ab * k - q).magnitude - Mathf.Lerp(ln.W(si), ln.W(si + 1), k);
                if (d < best) { best = d; traffic = ln.t; y = ln.y != null ? Mathf.Lerp(ln.y[si], ln.y[si + 1], k) : float.NaN; }
            }
            return best;
        }

        public static float LaneEdge(float x, float z) => LaneEdge(x, z, out _, out _);

        /// <summary>Расстояние до ближайшей тропинки и высота её профиля там (NaN — профиля нет).</summary>
        public static float LaneDist(float x, float z, out float y)
        {
            y = float.NaN;
            if (laneGrid == null || !laneGrid.TryGetValue(GKey(Mathf.FloorToInt(x / 16f), Mathf.FloorToInt(z / 16f)), out var l)) return 99f;
            float best = 99f;
            var q = new Vector2(x, z);
            foreach (var (li, si) in l)
            {
                var ln = Lanes[li];
                var a = ln.p[si]; var ab = ln.p[si + 1] - a;
                float k = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                float d = (a + ab * k - q).magnitude;
                if (d < best) { best = d; y = ln.y != null ? Mathf.Lerp(ln.y[si], ln.y[si + 1], k) : float.NaN; }
            }
            return best;
        }

        /// <summary>Расстояние до любого пути: дороги, тропинки, улицы столицы и долины.</summary>
        public static float PathDist(float x, float z)
        {
            float d = Mathf.Min(Island.RoadDist(x, z), LaneDist(x, z));
            d = Mathf.Min(d, Landmarks.StreetDist(x, z, d));
            if (Island.ValleyWeight(x, z) > 0.3f)
                foreach (var s in Town.Streets) d = Mathf.Min(d, s.Dist(x, z));
            return d;
        }

        /// <summary>Здесь путь (дорога, рельсы, тропинка): деревья и постройки сюда не ставим.</summary>
        public static bool Blocked(float x, float z) => Island.RoadEdge(x, z) < 1.6f || RailDist(x, z, out _) < RailHalf + 1.6f || LaneEdge(x, z) < 0.6f;

        /// <summary>Цена шага для тропинки: пологие склоны, в обход построек; круто — можно, но там будут ступеньки.</summary>
        static float LaneCost(int i0, int k0, int i1, int k1, float len)
        {
            float x = Routes.X(i1), z = Routes.Z(k1);
            if (Routes.Coast(i1, k1) < 1f) return float.PositiveInfinity;
            float gr = Routes.Grade(i0, k0, i1, k1, len);
            if (gr > 0.6f) return float.PositiveInfinity; // по обрыву тропинок нет — серпантином
            // сетка поиска — 4 м, а гребни и уступы бывают мельче: где склон заметен, меряем уклон по итоговой земле;
            // короткий крутой уступ — ступеньками (до 85 %), круче — в обход
            if (gr > 0.12f)
            {
                float fg = FineGrade(Routes.X(i0), Routes.Z(k0), x, z);
                if (fg > 0.85f) return float.PositiveInfinity;
                gr = Mathf.Max(gr, fg * 0.8f);
            }
            float c = len * (1f + 4f * gr + 160f * Mathf.Max(0f, gr - 0.25f) * Mathf.Max(0f, gr - 0.25f));
            if (Routes.Wet(i1, k1)) c += len * 8f;
            if (RailDist(x, z, out float lry, out int lm) < 4f && (lm != 0 || Mathf.Abs(lry - Routes.NatAt(i1, k1)) > 0.8f)) c += len * 30f; // через выемку или насыпь рельсов — в обход
            bool blocked = Routes.Blocked(i1, k1) || Routes.Blocked((i0 + i1) / 2, (k0 + k1) / 2) || Routes.Blocked((i0 + i1 + 1) / 2, (k0 + k1 + 1) / 2);
            if (blocked && (new Vector2(x, z) - laneFrom).sqrMagnitude > 36f) c += len * 250f; // в обход построек (и шагом через клетку — тоже)
            if (Routes.Valley(i1, k1) > 0.6f) c += len * 15f;
            c += len * 1.1f * Routes.Rough(i1, k1); // живые дуги, общие коридоры
            float fb = Routes.FieldBorder(i1, k1);
            if (fb < 99f) c += len * 1.2f * Mathf.SmoothStep(0f, 1f, fb / 6f); // по межам, а не через пашню
            return c;
        }
        static Vector2 laneFrom;

        /// <summary>Самый крутой уклон отрезка по итоговой высоте земли, точками через ~1,4 м.</summary>
        static float FineGrade(float ax, float az, float bx, float bz)
        {
            float len = new Vector2(bx - ax, bz - az).magnitude;
            int n = Mathf.Max(2, Mathf.CeilToInt(len / 1.4f));
            float m = 0f, prev = Town.Height(ax, az);
            for (int j = 1; j <= n; j++)
            {
                float t = j / (float)n, y = Town.Height(ax + (bx - ax) * t, az + (bz - az) * t);
                m = Mathf.Max(m, Mathf.Abs(y - prev) / (len / n));
                prev = y;
            }
            return m;
        }

        /// <summary>Тропинка от точки к ближайшему пути (дороге или уже проложенной тропинке) — по рельефу и в обход построек.</summary>
        public static Lane AddLane(string name, Vector2 from, float maxLen = 400f) => AddLane(name, from, Vector2.zero, maxLen);

        /// <summary>Тропинка от двери: сначала пару шагов прямо от двери (out), потом — к ближайшему пути.</summary>
        public static Lane AddLane(string name, Vector2 door, Vector2 outDir, float maxLen = 400f)
        {
            Vector2 from = outDir == Vector2.zero ? door : door + outDir.normalized * 3.5f;
            // шаг наружу от двери упёрся в соседнюю постройку — не пробиваемся сквозь неё (тропинка прошла бы через
            // соседний дом), пусть вызывающий проложит путь прямо от двери, по рельефу
            if (outDir != Vector2.zero && Landmarks.ClearanceAt(from.x, from.y) < 0.8f) return null;
            Vector2 best = from; float bd = float.MaxValue;
            void Try(Vector2[] line)
            {
                for (int i = 0; i + 1 < line.Length; i++)
                {
                    var a = line[i]; var ab = line[i + 1] - a;
                    float k = Mathf.Clamp01(Vector2.Dot(from - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                    var q = a + ab * k; float d = (q - from).magnitude;
                    if (d < bd) { bd = d; best = q; }
                }
            }
            foreach (var r in Island.Roads) Try(r);
            foreach (var l in Lanes) Try(l.p);
            if (bd > maxLen || bd < 3f) return null;
            Vector2 inside = Vector2.zero; bool started = false;
            if (Landmarks.ClearanceAt(from.x, from.y) < 0f)
            {
                inside = from; started = true;
                var dir = (best - from).normalized;
                for (int s = 0; s < 30 && Landmarks.ClearanceAt(from.x, from.y) < 0.8f; s++) from += dir * 0.75f;
            }
            laneFrom = from;
            System.Func<int, int, bool> goal = (i, k) => { float x = Routes.X(i), z = Routes.Z(k); return (new Vector2(x, z) - from).sqrMagnitude > 100f && (Island.RoadDist(x, z) < 2.5f || LaneDist(x, z) < 1.5f); };
            var path = Routes.Find(from, best, LaneCost, Mathf.Min(160f, bd * 0.6f + 40f), goal)
                ?? Routes.Find(from, best, LaneCost, 240f, goal); // в горах серпантин уходит далеко в сторону
            if (path == null) { NoLane.Add((name, from)); return null; } // напрямую по круче тропинку не тянем
            // конец — точно на пути, к которому пришли
            var end = path[path.Count - 1]; bd = float.MaxValue; var join = end; var from0 = from; from = end;
            foreach (var r in Island.Roads) Try(r);
            foreach (var l in Lanes) Try(l.p);
            join = best; from = from0;
            if ((join - end).magnitude < 6f) path.Add(join);
            if (outDir != Vector2.zero) path.Insert(0, door);
            // из постройки (стоянка, родник) тропинка начинается у её края, а не изнутри — иначе прошла бы сквозь неё
            // живая тропинка: повороты дугами и лёгкое виляние (не прямые отрезки сетки поиска), но не в воду и не в постройки;
            // ручей — поперёк, мостик прямой
            int lseed = Lanes.Count * 7 + name.Length;
            System.Func<Vector2, bool> free = q => { int ci = Routes.Cell(q, out int ck); return !Routes.Wet(ci, ck) && Routes.Coast(ci, ck) > 1.5f && !Routes.Blocked(ci, ck); };
            var pts = Island.SquareCrossings(Routes.Organic(path, 1.5f, 0.75f, 14f, lseed, free));
            // сглаживание срезает повороты серпантина — где вышло круче, чем можно пройти: сначала без виляния, потом как есть
            if (MaxGrade(pts) > 0.75f) pts = Island.SquareCrossings(Routes.Organic(path, 1.5f, 0f, 14f, lseed, free, 0.6f));
            if (MaxGrade(pts) > 0.75f) pts = Routes.Resample(path, 2f);
            var lane = new Lane { name = name, p = pts };
            for (int i = 0; i + 1 < pts.Length; i++)
            {
                float gr = FineGrade(pts[i].x, pts[i].y, pts[i + 1].x, pts[i + 1].y); // по итоговой земле
                if (gr > 0.25f) lane.stairs.Add(i); // круто — ступеньки
            }
            Lanes.Add(lane);
            return lane;
        }

        /// <summary>
        /// Можно ли уйти от точки пешком (по склонам, где бывают тропинки) хотя бы на radius метров или до дороги.
        /// Плато среди круч — нельзя: дом там остался бы без тропинки. toward — куда сначала искать (к дороге).
        /// </summary>
        public static bool Reachable(Vector2 from, Vector2 toward, float radius = 45f)
        {
            laneFrom = from;
            float r2 = radius * radius;
            System.Func<int, int, bool> goal = (i, k) => { float x = Routes.X(i), z = Routes.Z(k); return (new Vector2(x, z) - from).sqrMagnitude > r2 || Island.RoadDist(x, z) < 2.5f; };
            var to = from + (toward.sqrMagnitude > 1e-6f ? toward.normalized : Vector2.down) * (radius + 10f);
            return Routes.Find(from, to, LaneCost, radius + 20f, goal) != null;
        }

        /// <summary>Тропинки, которые не удалось проложить по рельефу (для проверок плана).</summary>
        public static readonly List<(string name, Vector2 p)> NoLane = new List<(string, Vector2)>();

        /// <summary>Самый крутой уклон ломаной по итоговой земле (с проверкой середины каждого шага).</summary>
        public static float MaxGrade(Vector2[] p)
        {
            float m = 0;
            for (int i = 0; i + 1 < p.Length; i++)
            {
                var a = p[i]; var b = p[i + 1]; float len = Mathf.Max(0.3f, (b - a).magnitude);
                float ya = Town.Height(a.x, a.y), yb = Town.Height(b.x, b.y), ym = Town.Height((a.x + b.x) * 0.5f, (a.y + b.y) * 0.5f);
                m = Mathf.Max(m, Mathf.Max(Mathf.Abs(ym - ya), Mathf.Abs(yb - ym)) / (len * 0.5f));
            }
            return m;
        }

        // ================= сборка и проверка =================

        public static void Clear()
        {
            Nodes.Clear(); Homes.Clear(); Lanes.Clear(); Balloons.Clear(); Rivers.Clear(); NoLane.Clear(); LanesGraded = false;
            laneGrid = null;
            WorldPlan.Clear();
        }

        /// <summary>Реки и ручьи острова и долины — от родника до устья.</summary>
        public static void AddRivers()
        {
            foreach (var w in Island.Waterways)
                Rivers.Add(new River { name = w.name, p = w.p, source = w.spring ? "родник" : "пруд в Лисьей Долине", mouth = w.mouth });
            Rivers.Add(new River { name = "Река Мистмир (нижнее течение)", p = Island.River, source = "озеро Мистмир", mouth = "гавань Хартбрука" });
            Rivers.Add(new River { name = "Лисий ручей (в долине)", p = Town.Creek.p, source = "родник на гряде над долиной", mouth = "Лисий ручей к морю" });
        }

        /// <summary>Концы дорог, которые никуда не ведут (не в поселение, не к месту, не на другую дорогу).</summary>
        public static List<(int road, Vector2 end)> DeadEnds()
        {
            var res = new List<(int, Vector2)>();
            for (int ri = 0; ri < Island.Roads.Length; ri++)
            {
                var r = Island.Roads[ri];
                foreach (var end in new[] { r[0], r[r.Length - 1] })
                {
                    bool ok = Island.ValleyWeight(end.x, end.y) > 0.8f;
                    foreach (var s in Island.Settlements) if ((s.c - end).magnitude < s.r + 30f) ok = true;
                    foreach (var nd in Nodes) if ((nd.kind == NodeKind.Landmark || nd.kind == NodeKind.Hamlet) && (nd.p - end).magnitude < 45f) ok = true; // дорога к месту или хутору
                    for (int rj = 0; rj < Island.Roads.Length && !ok; rj++)
                    {
                        if (rj == ri) continue;
                        var o = Island.Roads[rj];
                        for (int i = 0; i + 1 < o.Length && !ok; i++) if (Seg(end, o[i], o[i + 1]) < 12f) ok = true;
                    }
                    if (!ok) res.Add((ri, end));
                }
            }
            return res;
        }

        /// <summary>Проверка осмысленности: всё ли куда-то ведёт. Возвращает строки для журнала.</summary>
        public static List<string> Check()
        {
            EnsureRails(); Landmarks.EnsurePlan();
            var res = new List<string>();
            foreach (var (ri, end) in DeadEnds()) res.Add($"дорога «{Island.RoadNames[ri]}» обрывается в {end.x:0},{end.y:0}");
            // дороги: не круче ~14 % и ничем не закрыты
            for (int ri = 0; ri < Island.Roads.Length; ri++)
            {
                var r = Island.Roads[ri]; var ry = Island.RoadHeights[ri];
                float worst = 0; int blocked = 0; Vector2 bp = Vector2.zero, wp = Vector2.zero;
                for (int i = 0; i + 3 < r.Length; i++)
                {
                    float gr = Mathf.Abs(ry[i + 3] - ry[i]) / Mathf.Max(1f, (r[i + 1] - r[i]).magnitude + (r[i + 2] - r[i + 1]).magnitude + (r[i + 3] - r[i + 2]).magnitude); // по длине пути, а не напрямую (на поворотах)
                    if (gr > worst) { worst = gr; wp = r[i]; }
                }
                string what = "";
                foreach (var q in r) if (Landmarks.BlockClearance(q.x, q.y) < -0.3f) { blocked++; bp = q; what = Landmarks.BlockName(q.x, q.y); }
                if (worst > 0.18f) res.Add($"дорога «{Island.RoadNames[ri]}» слишком крутая: {worst * 100f:0} % в {wp.x:0},{wp.y:0}");
                if (blocked > 0) res.Add($"дорогу «{Island.RoadNames[ri]}» закрывает постройка ({blocked} точек, например {bp.x:0},{bp.y:0}: {what})");
            }
            int lanesBlocked = 0;
            var lb = new System.Text.StringBuilder();
            foreach (var l in Lanes)
                for (int i = 2; i + 1 < l.p.Length; i++)
                    if ((l.p[i] - l.p[0]).magnitude > 12f && (l.p[i] - l.p[l.p.Length - 1]).magnitude > 10f && Landmarks.BlockClearance(l.p[i].x, l.p[i].y) < -0.3f) // у концов тропинка входит в своё место
                    {
                        lanesBlocked++;
                        if (lanesBlocked <= 5) lb.Append($" {l.name} {l.p[i].x:0},{l.p[i].y:0}: {Landmarks.BlockName(l.p[i].x, l.p[i].y)};");
                        break;
                    }
            if (lanesBlocked > 0) res.Add($"тропинок через постройки: {lanesBlocked}:{lb}");
            foreach (var t in Trams)
            {
                int blocked = 0; string what = ""; Vector3 bp = Vector3.zero;
                for (int i = 0; i < t.pts.Length; i += 2)
                    if (t.mode[i] != 2 && Landmarks.BlockClearance(t.pts[i].x, t.pts[i].z) < -0.3f && !Landmarks.BlockName(t.pts[i].x, t.pts[i].z).StartsWith("Platform"))
                    {
                        if (blocked++ == 0) { bp = t.pts[i]; what = Landmarks.BlockName(t.pts[i].x, t.pts[i].z); }
                    }
                if (blocked > 0) res.Add($"{t.name}: пути закрыты постройками в {blocked} точках, например {bp.x:0},{bp.z:0}: {what}");
            }
            // дома без пути к двери
            int lost = 0;
            foreach (var h in Homes) if (h.kind != Landmarks.HouseKind.Stilt && PathDist(h.door.x, h.door.y) > 30f) { lost++; if (lost <= 6) res.Add($"к дому {h.kind} в {h.p.x:0},{h.p.y:0} нет пути (до пути {PathDist(h.door.x, h.door.y):0} м)"); }
            // реки: устье — в море, озере или другой реке
            foreach (var rv in Rivers)
            {
                var m = rv.p[rv.p.Length - 1];
                bool ok = Island.CoastDist(m.x, m.y) < 8f || Island.LakeDist(m.x, m.y) < 1.15f || Island.ValleyWeight(m.x, m.y) > 0.5f || Town.PondDist(m.x, m.y) < Town.PondR + 2f
                    || Town.CreekDist(m.x, m.y) < 6f;
                if (!ok) res.Add($"река «{rv.name}» никуда не впадает ({m.x:0},{m.y:0})");
            }
            return res;
        }

        static float Seg(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float k = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            return (a + ab * k - p).magnitude;
        }

        /// <summary>Описание графа текстом (для журнала и worldgraph.txt).</summary>
        public static string Describe()
        {
            EnsureRails(); Landmarks.EnsurePlan();
            var sb = new StringBuilder();
            sb.AppendLine($"Мест {Nodes.Count}, домов {Homes.Count}, тропинок {Lanes.Count}, дорог {Island.Roads.Length}, трамвайных линий {Trams.Count}, рейсов шаров {Balloons.Count}, рек {Rivers.Count}");
            foreach (var t in Trams)
            {
                sb.Append($"{t.name} ({t.Length:0} м): ");
                for (int i = 0; i < t.stations.Count; i++) sb.Append((i > 0 ? " — " : "") + t.stations[i].name);
                int tun = 0, via = 0; float worst = 0; Vector3 wpt = Vector3.zero;
                for (int i = 0; i + 1 < t.pts.Length; i++)
                {
                    if (t.mode[i] == 2) tun++; else if (t.mode[i] == 1) via++;
                    int j = i + 1;
                    while (j + 1 < t.pts.Length && new Vector2(t.pts[j].x - t.pts[i].x, t.pts[j].z - t.pts[i].z).magnitude < 1.2f) j++;
                    float gr = Mathf.Abs(t.pts[j].y - t.pts[i].y) / Mathf.Max(1.2f, new Vector2(t.pts[j].x - t.pts[i].x, t.pts[j].z - t.pts[i].z).magnitude);
                    if (gr > worst) { worst = gr; wpt = t.pts[i]; }
                }
                sb.AppendLine($"; тоннели {tun * 1.5f:0} м, виадуки {via * 1.5f:0} м, уклон до {worst * 100f:0} % (в {wpt.x:0},{wpt.z:0})");
                for (int i = 0; i < t.pts.Length; i++)
                    if (t.pts[i] == wpt)
                        for (int k = Mathf.Max(0, i - 3); k <= Mathf.Min(t.pts.Length - 1, i + 4); k++)
                            sb.AppendLine($"  точка {k}: {t.pts[k].x:0.0},{t.pts[k].z:0.0} высота {t.pts[k].y:0.00} {(t.inValley[k] ? "улица" : "")} способ {t.mode[k]}");
            }
            foreach (var b in Balloons) sb.AppendLine($"Шар: {b.from} ⇄ {b.to} ({(new Vector2(b.a.x, b.a.z) - new Vector2(b.b.x, b.b.z)).magnitude:0} м)");
            foreach (var r in Rivers) sb.AppendLine($"Река: {r.name}: {r.source} → {r.mouth}");
            for (int ri = 0; ri < Island.Roads.Length; ri++)
            {
                var r = Island.Roads[ri]; var ry = Island.RoadHeights[ri]; float len = 0, worst = 0;
                for (int i = 0; i + 1 < r.Length; i++) len += (r[i + 1] - r[i]).magnitude;
                for (int i = 0; i + 3 < r.Length; i++) worst = Mathf.Max(worst, Mathf.Abs(ry[i + 3] - ry[i]) / Mathf.Max(1f, (r[i + 1] - r[i]).magnitude + (r[i + 2] - r[i + 1]).magnitude + (r[i + 3] - r[i + 2]).magnitude));
                sb.AppendLine($"Дорога «{Island.RoadNames[ri]}»: {len:0} м, уклон до {worst * 100f:0} %");
            }
            sb.AppendLine($"Пути проложены за {Routes.BuildMs:0} мс (высоты {Routes.NatMs:0} мс), тропинки {Landmarks.LanesMs:0} мс");
            foreach (var g in new[] { NodeKind.Town, NodeKind.Village, NodeKind.Hamlet, NodeKind.Landmark, NodeKind.Station, NodeKind.BalloonPort, NodeKind.Spring })
            {
                var names = new List<string>();
                foreach (var n in Nodes) if (n.kind == g) names.Add(n.name);
                if (names.Count > 0) sb.AppendLine($"{g}: {string.Join(", ", names)}");
            }
            return sb.ToString();
        }

        /// <summary>Картинка графа поверх карты острова (2 м на пиксель).</summary>
        public static void SavePng(string path)
        {
            EnsureRails(); Landmarks.EnsurePlan();
            int w = Island.W / 2, h = Island.H / 2;
            var px = new Color32[w * h];
            for (int k = 0; k < h; k++)
                for (int i = 0; i < w; i++)
                {
                    float x = Island.X0 + i * 2f + 1f, z = Island.Z0 + k * 2f + 1f;
                    float hh = Town.Height(x, z), hx = Town.Height(x + 2f, z);
                    Color c;
                    if (hh < -0.25f) c = Color.Lerp(new Color(0.55f, 0.75f, 0.9f), new Color(0.3f, 0.5f, 0.8f), Mathf.Clamp01(-hh / 2f));
                    else
                    {
                        var zn = Island.ZoneAt(x, z);
                        c = ZoneColor(zn);
                        c = Color.Lerp(c, Color.white, Mathf.Clamp01(hh / 120f) * 0.6f);
                        c *= 1f + Mathf.Clamp((hh - hx) * 0.25f, -0.35f, 0.35f);
                    }
                    c.a = 1f;
                    px[i + k * w] = c; // строка 0 у текстуры — снизу: север (большие z) окажется сверху
                }
            void Dot(Vector2 p, int r, Color32 col)
            {
                int ci = Mathf.RoundToInt((p.x - Island.X0) / 2f), ck = Mathf.RoundToInt((p.y - Island.Z0) / 2f);
                for (int a = -r; a <= r; a++) for (int b = -r; b <= r; b++)
                    {
                        int i = ci + a, k = ck + b;
                        if (i >= 0 && k >= 0 && i < w && k < h) px[i + k * w] = col;
                    }
            }
            void Poly(Vector2[] line, int r, Color32 col, float dash = 0f)
            {
                float run = 0;
                for (int i = 0; i + 1 < line.Length; i++)
                {
                    float len = (line[i + 1] - line[i]).magnitude;
                    for (float d = 0; d < len; d += 1f, run += 1f)
                        if (dash <= 0 || Mathf.Repeat(run, dash * 2f) < dash) Dot(Vector2.Lerp(line[i], line[i + 1], d / len), r, col);
                }
            }
            foreach (var rv in Rivers) Poly(rv.p, 1, new Color32(40, 90, 220, 255));
            foreach (var r in Island.Roads) Poly(r, 1, new Color32(150, 105, 60, 255));
            foreach (var l in Lanes) Poly(l.p, 0, new Color32(200, 160, 110, 255));
            foreach (var s in Town.Streets) Poly(s.p, 0, new Color32(150, 105, 60, 255));
            foreach (var t in Trams)
            {
                var line = new Vector2[t.pts.Length];
                for (int i = 0; i < line.Length; i++) line[i] = new Vector2(t.pts[i].x, t.pts[i].z);
                Poly(line, 1, t.color);
                foreach (var st in t.stations) Dot(new Vector2(st.pos.x, st.pos.z), 3, new Color32(255, 255, 255, 255));
            }
            foreach (var b in Balloons) Poly(new[] { new Vector2(b.a.x, b.a.z), new Vector2(b.b.x, b.b.z) }, 0, new Color32(255, 120, 190, 255), 6f);
            foreach (var hm in Homes) { Dot(hm.p, 1, new Color32(60, 40, 30, 255)); Dot(hm.door, 0, new Color32(255, 230, 120, 255)); }
            foreach (var n in Nodes)
            {
                Color32 col = n.kind == NodeKind.Spring ? new Color32(120, 230, 255, 255) : n.kind == NodeKind.BalloonPort ? new Color32(255, 90, 170, 255)
                    : n.kind == NodeKind.Landmark ? new Color32(255, 200, 40, 255) : n.kind == NodeKind.Hamlet ? new Color32(90, 50, 30, 255) : new Color32(20, 20, 20, 255);
                if (n.kind != NodeKind.Station) Dot(n.p, n.kind == NodeKind.Town ? 4 : 2, col);
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels32(px); tex.Apply();
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.Destroy(tex);
        }

        public static Color ZoneColor(Zone z)
        {
            switch (z)
            {
                case Zone.Capital: return new Color(0.85f, 0.78f, 0.68f);
                case Zone.Valley: return new Color(0.55f, 0.78f, 0.45f);
                case Zone.Blossom: return new Color(0.92f, 0.72f, 0.82f);
                case Zone.Fields: return new Color(0.93f, 0.82f, 0.45f);
                case Zone.Mosslight: return new Color(0.62f, 0.55f, 0.82f);
                case Zone.Elderwood: return new Color(0.3f, 0.52f, 0.32f);
                case Zone.Frostpeak: return new Color(0.75f, 0.78f, 0.82f);
                case Zone.Cape: return new Color(0.6f, 0.75f, 0.55f);
                case Zone.Sunshell: case Zone.Coast: return new Color(0.95f, 0.88f, 0.65f);
                case Zone.Crystal: return new Color(0.55f, 0.82f, 0.85f);
                case Zone.Highlands: return new Color(0.72f, 0.58f, 0.7f);
                case Zone.Birchwood: return new Color(0.7f, 0.85f, 0.5f);
                case Zone.Lake: return new Color(0.5f, 0.7f, 0.9f);
                default: return new Color(0.62f, 0.8f, 0.48f);
            }
        }
    }
}

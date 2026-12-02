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
        public class Home { public Vector2 p, door; public float yaw; public Landmarks.HouseKind kind; }
        public class Lane { public string name; public Vector2[] p; }
        public class Station { public string name; public float s; public Vector3 pos; public Vector2 dir; }
        public class TramLine
        {
            public string name; public Color color; public Vector3[] pts; public float[] acc; public List<Station> stations = new List<Station>();
            public float Length => acc[acc.Length - 1];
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
        public static List<TramLine> Trams { get { EnsureRails(); return trams; } }

        static Vector2 M(float u, float v) => Island.M(u, v);

        /// <summary>Ось дороги: точка мира, которую шум дороги (как в Island.RoadDist) переносит на ломаную.</summary>
        public static Vector2 RoadAxis(Vector2 c)
        {
            var q = c;
            for (int it = 0; it < 5; it++)
                q = c - new Vector2((Mathf.PerlinNoise(q.x * 0.02f + 2f, q.y * 0.02f) - 0.5f) * 7f, (Mathf.PerlinNoise(q.x * 0.02f, q.y * 0.02f + 8f) - 0.5f) * 7f);
            return q;
        }

        static void EnsureRails()
        {
            if (trams != null || railsBuilding) return;
            railsBuilding = true;
            var list = new List<TramLine>();
            try
            {
                var R = Island.Roads;
                // Красная: Лисья Долина — Хартбрук (через реку по мосту) — Ракушечный Причал
                // в столице линия обходит рыночную площадь с юга и переходит реку по своему мосту
                var red = new List<Vector2>();
                for (int i = 0; i < R[0].Length - 2; i++) red.Add(R[0][i]);
                red.Add(M(0.47f, 0.60f)); red.Add(M(0.495f, 0.625f)); red.Add(M(0.53f, 0.63f)); red.Add(M(0.565f, 0.615f));
                for (int i = 1; i < R[1].Length; i++) red.Add(R[1][i]);
                list.Add(MakeLine("Красная линия", new Color(0.79f, 0.29f, 0.25f), red.ToArray(),
                    ("Лисья Долина", R[0][0]), ("Луговая", R[0][2]), ("Хартбрук", Island.Settlements[0].c), ("Вересковая", M(0.68f, 0.70f)), ("Ракушечный Причал", Island.Settlements[5].c)));
                // Синяя: Хартбрук — Мшистый лес — Деревня на Сваях
                var blue = new List<Vector2> { Vector2.Lerp(R[2][0], R[2][1], 0.4f) }; // начинается за восточными кварталами
                for (int i = 1; i < R[2].Length; i++) blue.Add(R[2][i]);
                list.Add(MakeLine("Синяя линия", new Color(0.24f, 0.5f, 0.65f), blue.ToArray(),
                    ("Хартбрук-Восточная", Vector2.Lerp(R[2][0], R[2][1], 0.4f)), ("Мшистый лес", M(0.70f, 0.49f)), ("Деревня на Сваях", Island.Settlements[4].c)));
                // Зелёная: Лисья Долина (южная) — Пшеничная Горка
                list.Add(MakeLine("Зелёная линия", new Color(0.36f, 0.6f, 0.33f), R[4],
                    ("Лисья Долина-Южная", R[4][0]), ("Развилка", R[4][1]), ("Пшеничная Горка", Island.Settlements[1].c)));
            }
            catch (System.Exception e) { Debug.LogWarning("WorldGraph rails: " + e); }
            trams = list;
            railsBuilding = false;
            BuildRailGrid();
        }

        static TramLine MakeLine(string name, Color col, Vector2[] route, params (string name, Vector2 near)[] stops)
        {
            var pts = new List<Vector3>();
            for (int i = 0; i + 1 < route.Length; i++)
            {
                float len = (route[i + 1] - route[i]).magnitude;
                for (float d = 0; d < len; d += 1.5f)
                {
                    var c = RoadAxis(Vector2.Lerp(route[i], route[i + 1], d / len));
                    pts.Add(new Vector3(c.x, Town.Height(c.x, c.y), c.y));
                }
            }
            var last = RoadAxis(route[route.Length - 1]);
            pts.Add(new Vector3(last.x, Town.Height(last.x, last.y), last.y));
            int n = pts.Count;
            var raw = new float[n];
            for (int i = 0; i < n; i++) raw[i] = Mathf.Max(pts[i].y, 1.3f); // над водой — мост на опорах
            // профиль: сглаживание окном ~20 м, затем уклон не круче 7 % (трамвай не лазает по ступенькам)
            var y = new float[n];
            for (int i = 0; i < n; i++)
            {
                float s = 0; int c = 0;
                for (int k = Mathf.Max(0, i - 7); k <= Mathf.Min(n - 1, i + 7); k++) { s += raw[k]; c++; }
                y[i] = s / c;
            }
            const float grade = 0.07f * 1.5f;
            for (int pass = 0; pass < 3; pass++)
            {
                for (int i = 1; i < n; i++) y[i] = Mathf.Clamp(y[i], y[i - 1] - grade, y[i - 1] + grade);
                for (int i = n - 2; i >= 0; i--) y[i] = Mathf.Clamp(y[i], y[i + 1] - grade, y[i + 1] + grade);
            }
            var line = new TramLine { name = name, color = col, pts = new Vector3[n], acc = new float[n] };
            for (int i = 0; i < n; i++) line.pts[i] = new Vector3(pts[i].x, Mathf.Max(y[i], 1.3f), pts[i].z);
            for (int i = 1; i < n; i++) line.acc[i] = line.acc[i - 1] + (line.pts[i] - line.pts[i - 1]).magnitude;
            foreach (var st in stops)
            {
                // станция — ближайшее к месту место линии
                float best = float.MaxValue, bs = 0;
                for (int i = 0; i < n; i++)
                {
                    float d = (new Vector2(line.pts[i].x, line.pts[i].z) - st.near).sqrMagnitude;
                    if (d < best) { best = d; bs = line.acc[i]; }
                }
                bs = Mathf.Clamp(bs, 6f, line.Length - 6f);
                var p = line.At(bs, out var dir);
                line.stations.Add(new Station { name = st.name, s = bs, pos = p, dir = new Vector2(dir.x, dir.z).normalized });
            }
            line.stations.Sort((a, b) => a.s.CompareTo(b.s));
            return line;
        }

        // сетка отрезков рельсов: ячейки 16 м
        static Dictionary<long, List<(int line, int seg)>> railGrid;
        static long GKey(int x, int z) => ((long)x << 32) ^ (uint)z;

        static void BuildRailGrid()
        {
            railGrid = new Dictionary<long, List<(int, int)>>();
            for (int li = 0; li < trams.Count; li++)
            {
                var p = trams[li].pts;
                for (int i = 0; i + 1 < p.Length; i++)
                {
                    int x0 = Mathf.FloorToInt((Mathf.Min(p[i].x, p[i + 1].x) - 8f) / 16f), x1 = Mathf.FloorToInt((Mathf.Max(p[i].x, p[i + 1].x) + 8f) / 16f);
                    int z0 = Mathf.FloorToInt((Mathf.Min(p[i].z, p[i + 1].z) - 8f) / 16f), z1 = Mathf.FloorToInt((Mathf.Max(p[i].z, p[i + 1].z) + 8f) / 16f);
                    for (int x = x0; x <= x1; x++)
                        for (int z = z0; z <= z1; z++)
                        {
                            if (!railGrid.TryGetValue(GKey(x, z), out var l)) railGrid[GKey(x, z)] = l = new List<(int, int)>();
                            l.Add((li, i));
                        }
                }
            }
        }

        /// <summary>Расстояние до ближайших рельсов (до 8 м; дальше — 99) и высота рельсового полотна там.</summary>
        public static float RailDist(float x, float z, out float y)
        {
            y = 0;
            if (trams == null) { if (railsBuilding) return 99f; EnsureRails(); }
            if (!railGrid.TryGetValue(GKey(Mathf.FloorToInt(x / 16f), Mathf.FloorToInt(z / 16f)), out var l)) return 99f;
            float best = 99f;
            var q = new Vector2(x, z);
            foreach (var (li, si) in l)
            {
                var a3 = trams[li].pts[si]; var b3 = trams[li].pts[si + 1];
                var a = new Vector2(a3.x, a3.z); var ab = new Vector2(b3.x, b3.z) - a;
                float k = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                float d = (a + ab * k - q).magnitude;
                if (d < best) { best = d; y = Mathf.Lerp(a3.y, b3.y, k); }
            }
            return best;
        }

        public static float RailDist(float x, float z) => RailDist(x, z, out _);

        // ================= тропинки =================

        static Dictionary<long, List<(int lane, int seg)>> laneGrid;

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
        public static bool Blocked(float x, float z) => Island.RoadDist(x, z) < 3.2f || RailDist(x, z) < 3.2f || LaneDist(x, z) < 1.6f;

        /// <summary>Тропинка от точки к ближайшему пути (дороге или уже проложенной тропинке), с лёгкими изгибами.</summary>
        public static Lane AddLane(string name, Vector2 from, float maxLen = 400f)
        {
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
            var dir = (best - from) / bd; var side = new Vector2(dir.y, -dir.x);
            int n = Mathf.Clamp(Mathf.RoundToInt(bd / 14f), 2, 30);
            var pts = new Vector2[n + 1];
            int seed = Mathf.RoundToInt(from.x * 7 + from.y * 13);
            for (int i = 0; i <= n; i++)
            {
                float t = i / (float)n;
                // плавный изгиб (шум вдоль тропинки), у концов — ровно в точку
                float bend = (Mathf.PerlinNoise(seed * 0.01f + t * bd * 0.02f, 3.3f) - 0.5f) * Mathf.Min(14f, bd * 0.25f) * Mathf.Sin(t * Mathf.PI);
                pts[i] = Vector2.Lerp(from, best, t) + side * bend;
            }
            var lane = new Lane { name = name, p = pts };
            Lanes.Add(lane);
            return lane;
        }

        // ================= сборка и проверка =================

        public static void Clear()
        {
            Nodes.Clear(); Homes.Clear(); Lanes.Clear(); Balloons.Clear(); Rivers.Clear();
            laneGrid = null;
        }

        /// <summary>Реки и ручьи острова и долины — от родника до устья.</summary>
        public static void AddRivers()
        {
            Rivers.Add(new River { name = "Река Мистмир", p = Island.River, source = "Родник Морозных пиков", mouth = "гавань Хартбрука" });
            for (int i = 0; i < Island.Streams.Length; i++)
                Rivers.Add(new River { name = Island.StreamNames[i], p = Island.Streams[i], source = Island.StreamSource[i] > 0f ? "родник" : "Лисий ручей", mouth = Island.StreamMouths[i] });
            Rivers.Add(new River { name = "Лисий ручей (в долине)", p = Town.Creek.p, source = "Ручей с холмов", mouth = "Лисий ручей к морю" });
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
            // дома без пути к двери
            int lost = 0;
            foreach (var h in Homes) if (h.kind != Landmarks.HouseKind.Stilt && PathDist(h.door.x, h.door.y) > 30f) { lost++; if (lost <= 6) res.Add($"к дому {h.kind} в {h.p.x:0},{h.p.y:0} нет пути (до пути {PathDist(h.door.x, h.door.y):0} м)"); }
            // реки: устье — в море, озере или другой реке
            foreach (var rv in Rivers)
            {
                var m = rv.p[rv.p.Length - 1];
                bool ok = Island.CoastDist(m.x, m.y) < 8f || Island.LakeDist(m.x, m.y) < 1.15f || Island.ValleyWeight(m.x, m.y) > 0.5f || Town.PondDist(m.x, m.y) < Town.PondR + 2f;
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
                sb.AppendLine();
            }
            foreach (var b in Balloons) sb.AppendLine($"Шар: {b.from} ⇄ {b.to} ({(new Vector2(b.a.x, b.a.z) - new Vector2(b.b.x, b.b.z)).magnitude:0} м)");
            foreach (var r in Rivers) sb.AppendLine($"Река: {r.name}: {r.source} → {r.mouth}");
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

        static Color ZoneColor(Zone z)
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

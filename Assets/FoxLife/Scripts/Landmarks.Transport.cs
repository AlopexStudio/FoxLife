using System;
using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Горный транспорт острова: фуникулёры к местам на кручах, куда не ведёт ни одна тропинка (обсерватория
    /// на морском утёсе), и висячие мостики над ущельями — там, где путь по земле обходит провал далеко в стороне.
    /// Пути, станции и мостики — постройки карты (записываются сборками), вагончик — сущность.
    /// </summary>
    public partial class Landmarks
    {
        /// <summary>Фуникулёры и мостики, поставленные планом (для журнала и проверок).</summary>
        public static readonly List<string> TransportLog = new List<string>();

        // ================= план =================

        /// <summary>Достопримечательность на круче без тропинки — фуникулёр от ближайшей дороги.</summary>
        static void PlanFuniculars()
        {
            int seed = 9100;
            foreach (var kv in new List<KeyValuePair<string, Vector2>>(Spots))
            {
                var p = kv.Value;
                if (kv.Key.StartsWith("станция") || IsTechSpot(kv.Key) || Island.LakeDist(p.x, p.y) < 1.3f || G(p) < 0.3f) continue;
                if (WorldGraph.PathDist(p.x, p.y) < 12f) continue;
                float sr = 4f;
                foreach (var st in sites) if ((st.p - p).sqrMagnitude < 1f) sr = Mathf.Max(sr, st.r);
                // ближайшая точка дороги
                Vector2 best = p; float bd = float.MaxValue;
                foreach (var r in Island.Roads)
                    for (int i = 0; i + 1 < r.Length; i++)
                    {
                        var a = r[i]; var ab = r[i + 1] - a;
                        float k = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                        var q = a + ab * k; float d = (q - p).magnitude;
                        if (d < bd) { bd = d; best = q; }
                    }
                if (bd > 160f || bd < sr + 8f) { TransportLog.Add($"фуникулёр к «{kv.Key}»: дорога в {bd:0} м — не ставим"); continue; }
                var dir = (p - best) / bd;
                var b = best; for (int s = 0; s < 20 && Island.RoadDist(b.x, b.y) < 3.6f; s++) b += dir * 0.5f; // нижняя станция — у обочины
                var t = p - dir * (sr + 2.5f);
                if ((t - b).magnitude < 8f) continue;
                if (G(t) - G(b) < 5f) { TransportLog.Add($"фуникулёр к «{kv.Key}»: перепад {G(t) - G(b):0.0} м — хватит тропинки"); continue; }
                bool wet = false;
                for (float u = 0; u <= 1f; u += 0.02f) { var q = Vector2.Lerp(b, t, u); if (WorldPlan.Wet(q.x, q.y, 0.5f)) wet = true; }
                if (wet) { TransportLog.Add($"фуникулёр к «{kv.Key}»: под путём вода — не ставим"); continue; }
                int sd = seed++; var b0 = b; var t0 = t;
                AddWay("Funicular", (b + t) * 0.5f, 0f, l => l.Funicular(b0, t0, sd));
                Spots["фуникулёр «" + kv.Key + "»"] = b;
                WorldGraph.AddNode(WorldGraph.NodeKind.Landmark, "Фуникулёр: " + kv.Key, b);
                TransportLog.Add($"фуникулёр к «{kv.Key}»: {(t - b).magnitude:0} м, подъём {G(t) - G(b):0.0} м, от {b.x:0},{b.y:0}");
            }
        }

        /// <summary>
        /// Висячие мостики над ущельями: две точки путей на одной высоте, между ними глубокий провал, а по земле
        /// путь между ними долгий (разные тропинки или далеко по одной). Самые глубокие ущелья — первыми, не тесно.
        /// </summary>
        static void PlanGorgeBridges()
        {
            var pts = new List<(Vector2 p, float y, int way, float s)>();
            void AddLine(Vector2[] line, int way, float step)
            {
                float acc = 0f, next = 0f;
                for (int i = 0; i + 1 < line.Length; i++)
                {
                    float len = (line[i + 1] - line[i]).magnitude;
                    while (next <= acc + len)
                    {
                        var q = Vector2.Lerp(line[i], line[i + 1], (next - acc) / Mathf.Max(1e-4f, len));
                        next += step;
                        if (Island.ValleyWeight(q.x, q.y) > 0.05f || TownNear(q.x - 15f, q.y - 15f, 30f)) continue;
                        float y = G(q);
                        if (y < 4f || WorldPlan.Wet(q.x, q.y, 1f)) continue;
                        pts.Add((q, y, way, next));
                    }
                    acc += len;
                }
            }
            int wi = 0;
            foreach (var r in Island.Roads) AddLine(r, wi++, 5f);
            foreach (var l in WorldGraph.Lanes) AddLine(l.p, wi++, 4f);
            var grid = new Dictionary<long, List<int>>();
            for (int i = 0; i < pts.Count; i++)
            {
                long k = Key(Mathf.FloorToInt(pts[i].p.x / 56f), Mathf.FloorToInt(pts[i].p.y / 56f));
                if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>();
                l.Add(i);
            }
            var cand = new List<(float score, Vector2 a, Vector2 b)>();
            for (int i = 0; i < pts.Count; i++)
            {
                var A = pts[i];
                int cx = Mathf.FloorToInt(A.p.x / 56f), cz = Mathf.FloorToInt(A.p.y / 56f);
                for (int gx = cx - 1; gx <= cx + 1; gx++)
                    for (int gz = cz - 1; gz <= cz + 1; gz++)
                    {
                        if (!grid.TryGetValue(Key(gx, gz), out var l)) continue;
                        foreach (int j in l)
                        {
                            if (j <= i) continue;
                            var B = pts[j];
                            float L = (B.p - A.p).magnitude;
                            if (L < 16f || L > 55f || Mathf.Abs(A.y - B.y) > 3f) continue;
                            if (A.way == B.way && Mathf.Abs(A.s - B.s) < L * 4f) continue; // по той же тропинке и так близко
                            if (!GorgeOk(A.p, A.y, B.p, B.y, out float depth)) continue;
                            cand.Add((depth * 1.5f - L * 0.15f, A.p, B.p));
                        }
                    }
            }
            cand.Sort((x, y) => y.score.CompareTo(x.score));
            var mids = new List<Vector2>();
            int seed = 9200;
            foreach (var c in cand)
            {
                if (mids.Count >= 7) break;
                var mid = (c.a + c.b) * 0.5f;
                bool near = false;
                foreach (var m in mids) if ((m - mid).magnitude < 160f) near = true;
                if (near) continue;
                mids.Add(mid);
                var a = c.a; var b = c.b; int sd = seed++;
                AddWay("GorgeBridge", mid, 0f, l => l.GorgeBridge(a, b, sd));
                WorldGraph.AddNode(WorldGraph.NodeKind.Landmark, "Висячий мостик", mid);
                TransportLog.Add($"висячий мостик {a.x:0},{a.y:0} — {b.x:0},{b.y:0}: {(b - a).magnitude:0} м, ущелье {c.score:0}");
            }
        }

        /// <summary>Под мостиком — провал (глубже 9 м), настил нигде не задевает землю и постройки.</summary>
        static bool GorgeOk(Vector2 a, float ya, Vector2 b, float yb, out float depth)
        {
            depth = 0f;
            float L = (b - a).magnitude, low = float.MaxValue, sag = L * 0.06f;
            for (float d = 1f; d < L - 1f; d += 1f)
            {
                float t = d / L;
                var q = Vector2.Lerp(a, b, t);
                float g = G(q), deck = Mathf.Lerp(ya, yb, t) - Mathf.Sin(t * Mathf.PI) * sag;
                bool edge = t < 0.12f || t > 0.88f;
                if (g > deck - (edge ? -0.3f : 1.5f)) return false;
                if (!edge) low = Mathf.Min(low, g);
                if (ClearanceAt(q.x, q.y) < 1f) return false;
                if (Island.CoastDist(q.x, q.y) < 2f || (Island.LakeDist(q.x, q.y) < 1f)) return false; // не над морем и озером
            }
            depth = Mathf.Min(ya, yb) - low;
            return depth > 9f;
        }

        // ================= сборки =================

        /// <summary>Висячий мостик над ущельем: дощатый настил с провисом, верёвочные перила, столбы-якоря на краях.</summary>
        public void GorgeBridge(Vector2 a2, Vector2 b2, int seed)
        {
            if (Rec("GorgeBridge", a2, b2, seed)) return;
            float ya = Mathf.Round(G(a2) * 4f) / 4f, yb = Mathf.Round(G(b2) * 4f) / 4f;
            var d = b2 - a2; float len = d.magnitude; if (len < 1f) return;
            float yaw = Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg, dy = yb - ya, sag = len * 0.06f;
            var rope = H("#C9B48C"); var ropeDark = H("#A8916A");
            var v = new Vox(V(-1.75f, -sag - 1.5f + Mathf.Min(0, dy), -1.5f), V(1.75f, 3f + Mathf.Max(0, dy), len + 1.5f), 0.25f, seed);
            float Deck(float z) { float t = Mathf.Clamp01(z / len); return dy * t - Mathf.Sin(t * Mathf.PI) * sag; }
            for (float z = 0; z <= len; z += 0.25f)
            {
                float y = Deck(z), plank = Mathf.Floor(z / 0.75f);
                if (Mathf.Repeat(z, 0.75f) < 0.5f || z < 1f || z > len - 1f) // щёлки между досками (над провалом видно глубину)
                    v.Box(V(-0.75f, y - 0.25f, z), V(0.75f, y, z + 0.25f), Hs((int)plank, 1, seed) < 0.5f ? Wood : WoodLight);
                // перила провисают сильнее настила и поднимаются к якорям
                float t = z / len, hand = y + 1.05f + Mathf.Sin(t * Mathf.PI) * 0.15f - Mathf.Sin(t * Mathf.PI) * 0.05f;
                v.Box(V(-1.0f, hand, z), V(-0.75f, hand + 0.25f, z + 0.25f), rope);
                v.Box(V(0.75f, hand, z), V(1.0f, hand + 0.25f, z + 0.25f), rope);
                if (Mathf.Repeat(z, 1.5f) < 0.25f) // подвесы
                {
                    v.Box(V(-1.0f, y - 0.25f, z), V(-0.75f, hand, z + 0.25f), ropeDark);
                    v.Box(V(0.75f, y - 0.25f, z), V(1.0f, hand, z + 0.25f), ropeDark);
                }
            }
            // столбы-якоря на обоих краях (стоят на земле)
            foreach (var (z0, y0) in new[] { (-0.5f, 0f), (len + 0.25f, dy) })
                foreach (float x in new[] { -1.25f, 1.0f })
                {
                    v.Box(V(x, y0 - 1.25f, z0), V(x + 0.25f, y0 + 1.75f, z0 + 0.25f), WoodDark);
                    v.Box(V(x - 0.125f, y0 + 1.75f, z0 - 0.125f), V(x + 0.375f, y0 + 2f, z0 + 0.375f), Timber);
                }
            Mesh(v, "Висячий мостик", V(a2.x, ya, a2.y), yaw, false);
        }

        /// <summary>Профиль рельсов фуникулёра: прямо от нижней станции к верхней, над землёй — на эстакаде.</summary>
        static Vector3[] FunicularTrack(Vector2 b, Vector2 t)
        {
            float yb = Mathf.Round(G(b) * 4f) / 4f + 0.5f, yt = Mathf.Round(G(t) * 4f) / 4f + 0.5f;
            float L = (t - b).magnitude;
            int n = Mathf.Max(2, Mathf.CeilToInt(L / 0.5f) + 1);
            var y = new float[n]; var gr = new float[n];
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)(n - 1);
                var q = Vector2.Lerp(b, t, u);
                gr[i] = G(q);
                for (int s = -1; s <= 1; s += 2) // по ширине пути: склон сбоку тоже не выше рельсов
                {
                    var side = new Vector2(t.y - b.y, b.x - t.x).normalized * 0.9f * s;
                    gr[i] = Mathf.Max(gr[i], G(q + side));
                }
                y[i] = Mathf.Max(Mathf.Lerp(yb, yt, u), gr[i] + 0.4f);
            }
            // плавные переломы уклона (вагончик не прыгает), но не ниже земли; концы — у платформ
            for (int pass = 0; pass < 6; pass++)
            {
                var y2 = (float[])y.Clone();
                for (int i = 1; i < n - 1; i++) y2[i] = Mathf.Max((y[i - 1] + y[i] * 2f + y[i + 1]) * 0.25f, gr[i] + 0.4f);
                y = y2;
            }
            y[0] = yb; y[n - 1] = yt;
            var pts = new Vector3[n];
            for (int i = 0; i < n; i++) { var q = Vector2.Lerp(b, t, i / (float)(n - 1)); pts[i] = new Vector3(q.x, y[i], q.y); }
            return pts;
        }

        /// <summary>
        /// Фуникулёр: рельсы на шпалах и эстакаде, нижняя станция с навесом у дороги, верхняя — с домиком подъёмника
        /// и большим колесом троса. Вагончик ездит вверх-вниз с остановками.
        /// </summary>
        public void Funicular(Vector2 b, Vector2 t, int seed)
        {
            if (Rec("Funicular", b, t, seed)) return;
            var pts = FunicularTrack(b, t);
            var d = t - b; float L = d.magnitude; var dir = d / L;
            float yaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
            var rot = Quaternion.Euler(0, yaw, 0);
            var o = new Vector3(b.x, pts[0].y, b.y);
            float lo = 0f, hi = 0f;
            foreach (var p in pts) { lo = Mathf.Min(lo, G(new Vector2(p.x, p.z)) - o.y); hi = Mathf.Max(hi, p.y - o.y); }
            var v = new Vox(V(-3.5f, lo - 1.5f, -5f), V(3.5f, hi + 6f, L + 6f), 0.25f, seed);
            float GL(float x, float z) { var w = o + rot * V(x, 0, z); return G(w.x, w.z) - o.y; }
            float Rail(float z)
            {
                float f = Mathf.Clamp(z / L, 0f, 1f) * (pts.Length - 1); int i = Mathf.Min(pts.Length - 2, (int)f);
                return Mathf.Lerp(pts[i].y, pts[i + 1].y, f - i) - o.y;
            }
            var steel = H("#6F7782"); var steelL = H("#8E97A3"); var roofC = H("#B65A45"); var roofD = H("#9C4A39");
            // путь
            for (float z = 0f; z <= L; z += 0.25f)
            {
                float y = Rail(z);
                v.Box(V(-0.75f, y - 0.25f, z), V(-0.5f, y, z + 0.25f), steelL);
                v.Box(V(0.5f, y - 0.25f, z), V(0.75f, y, z + 0.25f), steelL);
                if (Mathf.Repeat(z, 0.75f) < 0.25f) v.Box(V(-1f, y - 0.5f, z), V(1f, y - 0.25f, z + 0.25f), WoodDark);
                if (Mathf.Repeat(z, 3f) < 0.25f) v.Box(V(-0.125f, y - 0.25f, z), V(0.125f, y, z + 0.25f), steel); // ролики троса
                // эстакада: где путь высоко над землёй — опоры с раскосами
                if (Mathf.Repeat(z, 2f) < 0.25f)
                {
                    float g = Mathf.Min(GL(-0.9f, z), GL(0.9f, z));
                    if (y - g > 1f)
                    {
                        bool stone = y - g > 6f;
                        foreach (float x in new[] { -1f, 0.75f })
                            v.Box(V(x, g - 0.75f, z), V(x + 0.25f, y - 0.5f, z + 0.25f), stone ? StoneDark : Wood);
                        if (Mathf.Repeat(z, 4f) < 0.25f && y - g > 2f)
                            v.Seg(V(-0.875f, g + 0.2f, z + 0.125f), V(0.875f, y - 0.75f, z + 0.125f), 0.13f, Timber);
                        v.Box(V(-1f, y - 0.75f, z), V(1f, y - 0.5f, z + 0.25f), Timber);
                    }
                }
            }
            // нижняя станция: платформа с навесом у дороги
            {
                float y = Rail(0f) - 0.25f;
                v.Box(V(-2.5f, Mathf.Min(GL(0, -2f), y) - 1f, -4.5f), V(2.5f, y, 0.25f), q => Mathf.Repeat(q.x + q.z, 1f) < 0.5f ? Stone : StoneWarm);
                foreach (var (x, z) in new[] { (-2.25f, -4.25f), (2f, -4.25f), (-2.25f, 0f), (2f, 0f) })
                    v.Box(V(x, y, z), V(x + 0.25f, y + 2.75f, z + 0.25f), Wood);
                v.Box(V(-2.5f, y + 2.75f, -4.5f), V(2.5f, y + 3f, 0.25f), Timber);
                v.Shape(V(-3f, y + 3f, -5f), V(3f, y + 4.5f, 0.75f), q => Mathf.Abs(q.x) < 3f - (q.y - y - 3f) * 1.9f,
                    q => Mathf.Repeat(q.y * 2.2f, 1f) < 0.5f ? roofC : roofD);
                // табличка с указателем
                v.Box(V(2.3f, y, -5f), V(2.5f, y + 1.6f, -4.8f), WoodDark);
                v.Box(V(1.7f, y + 1.3f, -5.1f), V(3f, y + 1.8f, -4.9f), Cream);
            }
            // верхняя станция: платформа, домик подъёмника, колесо троса
            {
                float y = Rail(L) - 0.25f;
                v.Box(V(-2.5f, Mathf.Min(GL(0, L + 2f), y) - 1f, L - 0.25f), V(2.5f, y, L + 5f), q => Mathf.Repeat(q.x + q.z, 1f) < 0.5f ? Stone : StoneWarm);
                v.Box(V(-2.25f, y, L + 2f), V(2.25f, y + 3f, L + 5f), q =>
                    q.y > y + 1.3f && q.y < y + 2.3f && Mathf.Abs(q.x) < 0.9f && q.z < L + 2.3f ? WarmWin : (Mathf.Repeat(q.y, 0.5f) < 0.25f ? Stone : StoneDark));
                // двускатная крыша над домиком (конёк поперёк пути)
                v.Shape(V(-2.75f, y + 3f, L + 1.6f), V(2.75f, y + 5f, L + 5.4f), q => Mathf.Abs(q.z - (L + 3.5f)) < 1.9f - (q.y - y - 3f) * 1.1f,
                    q => Mathf.Abs(q.x) > 2.4f ? Cream : (Mathf.Repeat(q.y * 2.2f, 1f) < 0.5f ? roofC : roofD));
                // колесо троса сбоку домика
                var wc = V(2.75f, y + 1.75f, L + 3.5f);
                v.Shape(wc - V(0.25f, 1.5f, 1.5f), wc + V(0.25f, 1.5f, 1.5f), q =>
                {
                    float r = new Vector2(q.y - wc.y, q.z - wc.z).magnitude;
                    float ang = Mathf.Atan2(q.y - wc.y, q.z - wc.z) * Mathf.Rad2Deg;
                    return (r > 1.05f && r < 1.4f) || (r < 1.05f && Mathf.Repeat(ang + 22.5f, 45f) < 9f) || r < 0.3f;
                }, q => new Vector2(q.y - wc.y, q.z - wc.z).magnitude < 0.3f ? Gold : steel);
            }
            Mesh(v, "Фуникулёр", o, yaw);
            // вагончик
            var car = FunicularCarModel(seed);
            if (car != null) { var m = car.AddComponent<FunicularCar>(); m.pts = pts; m.phase = Hs(seed, 5, 5); }
        }

        GameObject FunicularCarModel(int seed)
        {
            var body = Pick(new[] { H("#D9534F"), H("#E2A33E"), H("#4F8F8A"), H("#5A7FA3") }, seed, 3);
            var v = new Vox(V(-1.25f, 0f, -1.75f), V(1.25f, 3f, 1.75f), 0.125f, seed);
            v.Box(V(-0.75f, 0f, -1.25f), V(0.75f, 0.375f, 1.25f), H("#4A4F57")); // тележка
            v.Box(V(-1f, 0.375f, -1.5f), V(1f, 2.25f, 1.5f), q =>
            {
                bool win = q.y > 1.1f && q.y < 1.9f && (Mathf.Abs(q.x) > 0.875f ? Mathf.Repeat(q.z + 1.5f, 0.75f) > 0.125f : Mathf.Abs(q.x) < 0.7f);
                return win ? Glass : (q.y < 0.75f || q.y > 2f ? Cream : body);
            });
            v.Erase(V(-0.85f, 0.5f, -1.4f), V(0.85f, 2.1f, 1.4f)); // пусто внутри — сквозь стёкла видно
            v.Box(V(-0.75f, 0.375f, -1.375f), V(0.75f, 0.5f, 1.375f), WoodLight); // пол
            v.Box(V(-1.125f, 2.25f, -1.625f), V(1.125f, 2.5f, 1.625f), H("#FBF6EE"));
            v.Box(V(-0.25f, 2.5f, -0.25f), V(0.25f, 2.75f, 0.25f), Lamp);
            return Mesh(v, "Вагончик фуникулёра", Vector3.zero, 0f);
        }

        /// <summary>Вагончик фуникулёра: вверх и вниз по рельсам, у станций стоит.</summary>
        public class FunicularCar : MonoBehaviour
        {
            public Vector3[] pts; public float phase;
            const float Speed = 2.2f, Dwell = 9f;
            float len; float[] acc;
            void Start()
            {
                acc = new float[pts.Length];
                for (int i = 1; i < pts.Length; i++) acc[i] = acc[i - 1] + (pts[i] - pts[i - 1]).magnitude;
                len = acc[pts.Length - 1];
            }
            Vector3 At(float s, out Vector3 tan)
            {
                int i = 0;
                while (i < pts.Length - 2 && acc[i + 1] < s) i++;
                float f = Mathf.InverseLerp(acc[i], acc[i + 1], s);
                tan = (pts[i + 1] - pts[i]).normalized;
                return Vector3.Lerp(pts[i], pts[i + 1], f);
            }
            void Update()
            {
                if (pts == null || pts.Length < 2 || len <= 0f) return;
                float run = len / Speed, cycle = 2f * (run + Dwell);
                float t = Mathf.Repeat(Time.time + phase * cycle, cycle), s;
                if (t < Dwell) s = 0f;
                else if (t < Dwell + run) { float u = (t - Dwell) / run; s = len * u * u * (3f - 2f * u); }
                else if (t < 2f * Dwell + run) s = len;
                else { float u = (t - 2f * Dwell - run) / run; s = len * (1f - u * u * (3f - 2f * u)); }
                var p = At(Mathf.Clamp(s, 0.01f, len - 0.01f), out var tan);
                transform.position = p;
                transform.rotation = Quaternion.LookRotation(tan, Vector3.up);
            }
        }
    }
}

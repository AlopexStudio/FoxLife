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
        // имя; опорные точки; join — номер дороги, от ближайшей точки которой начинается эта (−1 — от первой точки)
        static (string name, Vector2[] via, int join)[] RoadDefs => new[]
        {
            ("Восточный тракт", new[] { new Vector2(137f, -8f), Settlements[0].c }, -1),
            ("Приморская дорога", new[] { Settlements[0].c, Settlements[5].c }, -1),
            ("Лесная дорога", new[] { Settlements[0].c, M(0.70f, 0.49f), Settlements[4].c }, -1),
            ("Горная дорога", new[] { Settlements[0].c, M(0.49f, 0.42f), Settlements[3].c }, -1),
            ("Южный тракт", new[] { new Vector2(12f, -85f), Settlements[1].c }, -1),
            ("Вишнёвая дорога", new[] { new Vector2(-97f, -12f), Settlements[2].c }, -1),
            ("Корневая дорога", new[] { M(0.56f, 0.38f), Settlements[6].c }, 3),
        };

        /// <summary>Въезд в поселение (доля радиуса): столица и три деревни с улицами.</summary>
        static readonly float[] TownGate = { 0.9f, 1.2f, 1.2f, 1.2f, 0f, 1.2f };

        static Vector2[][] roads; static float[][] roadY;
        static string[] roadNames;
        static SegGrid rgrid;
        static bool roadsBuilding;

        public static Vector2[][] Roads { get { EnsureRoads(); return roads; } }
        public static float[][] RoadHeights { get { EnsureRoads(); return roadY; } }
        public static string[] RoadNames { get { EnsureRoads(); return roadNames; } }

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
            if (Routes.Valley(i1, k1) > 0.7f) c += len * 8f;
            c += len * 0.8f * Routes.Rough(i1, k1); // живые дуги по ровному месту
            float fb = Routes.FieldBorder(i1, k1);
            if (fb < 99f) c += len * 0.6f * Mathf.SmoothStep(0f, 1f, fb / 7f); // среди полей — по межам
            // вдоль уже проложенной дороги (вплотную, но не по ней) — дорого: две дороги рядом на разной высоте —
            // это обрыв между ними; примыкание у концов участка пути — можно
            if (nearRoad != null && nearRoad.Contains(((long)i1 << 32) | (uint)k1))
            {
                float x = Routes.X(i1), z = Routes.Z(k1);
                if ((new Vector2(x, z) - legA).sqrMagnitude > 900f && (new Vector2(x, z) - legB).sqrMagnitude > 900f) c += len * 6f;
            }
            return c;
        }

        static HashSet<long> nearRoad;
        static Vector2 legA, legB;

        /// <summary>Клетки поиска пути в 10 м от готовой дороги.</summary>
        static void MarkNearRoad(Vector2[] pts)
        {
            nearRoad ??= new HashSet<long>();
            foreach (var q in pts)
            {
                int ci = Routes.Cell(q, out int ck);
                for (int di = -3; di <= 3; di++)
                    for (int dk = -3; dk <= 3; dk++)
                        if (di * di + dk * dk <= 7) nearRoad.Add(((long)(ci + di) << 32) | (uint)(ck + dk));
            }
        }

        static void EnsureRoads()
        {
            if (roads != null || roadsBuilding) return;
            roadsBuilding = true;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var defs = RoadDefs;
            var list = new List<Vector2[]>(); var ys = new List<float[]>(); var names = new List<string>();
            try
            {
                if (WorldFile.Loaded) WorldFile.LoadRoads(list, ys, names); // дороги — из карты мира
                else foreach (var d in defs)
                {
                    var via = (Vector2[])d.via.Clone();
                    for (int i = 0; i < via.Length; i++)
                        for (int si = 0; si < TownGate.Length; si++)
                            if (via[i] == Settlements[si].c && via.Length > 1)
                            {
                                // в столицу и деревни дорога приходит к въезду, дальше — улицы поселения (Landmarks.Towns)
                                var nb = via[i == 0 ? 1 : i - 1];
                                via[i] = Settlements[si].c + (nb - Settlements[si].c).normalized * Settlements[si].r * TownGate[si];
                            }
                    float joinY = float.NaN;
                    if (d.join >= 0 && d.join < list.Count)
                    {
                        // начало — на уже проложенной дороге, у места развилки (via[0]): ответвление там, где задумано,
                        // а не в ближайшей к цели точке (Корневая уходила от самого Морозного Приюта клубком серпантинов)
                        var o = list[d.join]; float best = float.MaxValue;
                        for (int qi = 0; qi < o.Length; qi++) { float dd = (o[qi] - via[0]).sqrMagnitude; if (dd < best) { best = dd; via[0] = o[qi]; joinY = ys[d.join][qi]; } }
                    }
                    var path = new List<Vector2>();
                    for (int i = 0; i + 1 < via.Length; i++)
                    {
                        legA = via[i]; legB = via[i + 1];
                        var leg = Routes.Find(via[i], via[i + 1], RoadCost, 240f);
                        if (leg == null) { leg = new List<Vector2> { via[i], via[i + 1] }; Debug.LogWarning("FoxLife: дорога напрямую: " + d.name); }
                        if (path.Count > 0) leg.RemoveAt(0);
                        path.AddRange(leg);
                    }
                    // дорога — плавными дугами и с лёгким вилянием на прямых (ровная как по линейке выглядит искусственно);
                    // через воду — поперёк, мост прямой
                    System.Func<Vector2, bool> dry = q => { int ci = Routes.Cell(q, out int ck); return !Routes.Wet(ci, ck) && Routes.Coast(ci, ck) > 3f; };
                    var pts = SquareCrossings(Routes.Organic(path, 3f, 1.6f, 46f, list.Count * 13 + 5, dry, 2f));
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
                    const float g = 0.16f * 3f; // где круче — лучше чуть круче, чем глубокая выемка
                    for (int pass = 0; pass < 4; pass++)
                    {
                        for (int i = 1; i < pts.Length; i++) y[i] = Mathf.Clamp(y[i], y[i - 1] - g, y[i - 1] + g);
                        for (int i = pts.Length - 2; i >= 0; i--) y[i] = Mathf.Clamp(y[i], y[i + 1] - g, y[i + 1] + g);
                    }
                    // концы — точно на высоте того, к чему дорога приходит: к дороге, от которой ответвилась, и к земле
                    // у въезда в поселение (его площадка); иначе на стыке — обрыв между профилями. Поправка гаснет
                    // плавно, на длине, где уклон от неё не больше ~10 %
                    {
                        var acc = new float[pts.Length];
                        for (int i = 1; i < pts.Length; i++) acc[i] = acc[i - 1] + (pts[i] - pts[i - 1]).magnitude;
                        float total = acc[pts.Length - 1];
                        float d0 = (float.IsNaN(joinY) ? Routes.Nat(pts[0].x, pts[0].y) : joinY) - y[0];
                        float d1 = Routes.Nat(pts[pts.Length - 1].x, pts[pts.Length - 1].y) - y[pts.Length - 1];
                        float l0 = Mathf.Min(total * 0.5f, Mathf.Max(20f, Mathf.Abs(d0) / 0.1f)), l1 = Mathf.Min(total * 0.5f, Mathf.Max(20f, Mathf.Abs(d1) / 0.1f));
                        for (int i = 0; i < pts.Length; i++)
                            y[i] += d0 * (1f - Smooth(0f, l0, acc[i])) + d1 * (1f - Smooth(0f, l1, total - acc[i]));
                    }
                    list.Add(pts); ys.Add(y); names.Add(d.name);
                    MarkNearRoad(pts);
                }
            }
            catch (System.Exception e) { Debug.LogWarning("FoxLife: дороги: " + e); }
            nearRoad = null;
            roads = list.ToArray(); roadY = ys.ToArray(); roadNames = names.ToArray();
            rgrid = new SegGrid(24f);
            for (int i = 0; i < roads.Length; i++) rgrid.AddLine(roads[i], roadY[i], i);
            roadsBuilding = false;
            Routes.BuildMs += sw.ElapsedMilliseconds;
        }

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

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
            ("Хрустальная тропа", new[] { M(0.30f, 0.66f), M(0.30f, 0.76f) }, 4),
            ("Вишнёвая дорога", new[] { new Vector2(-97f, -12f), Settlements[2].c }, -1),
            ("Корневая дорога", new[] { M(0.56f, 0.38f), Settlements[6].c }, 3),
        };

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
            if (Routes.Valley(i1, k1) > 0.7f) c += len * 8f;
            return c;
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
                        if (via[i] == Settlements[0].c && via.Length > 1)
                        {
                            var nb = via[i == 0 ? 1 : i - 1];
                            via[i] = Settlements[0].c + (nb - Settlements[0].c).normalized * 52f; // в столице — на кольцевую улицу, не на площадь
                        }
                    if (d.join >= 0 && d.join < list.Count)
                    {
                        // начало — на уже проложенной дороге, в ближайшей к цели точке
                        var o = list[d.join]; float best = float.MaxValue;
                        foreach (var q in o) { float dd = (q - via[1]).sqrMagnitude; if (dd < best) { best = dd; via[0] = q; } }
                    }
                    var path = new List<Vector2>();
                    for (int i = 0; i + 1 < via.Length; i++)
                    {
                        var leg = Routes.Find(via[i], via[i + 1], RoadCost, 240f);
                        if (leg == null) { leg = new List<Vector2> { via[i], via[i + 1] }; Debug.LogWarning("FoxLife: дорога напрямую: " + d.name); }
                        if (path.Count > 0) leg.RemoveAt(0);
                        path.AddRange(leg);
                    }
                    var pts = Routes.Resample(Routes.Smooth(Routes.Simplify(Routes.NoZigzag(path), 2f), 3), 3f);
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
                    list.Add(pts); ys.Add(y); names.Add(d.name);
                }
            }
            catch (System.Exception e) { Debug.LogWarning("FoxLife: дороги: " + e); }
            roads = list.ToArray(); roadY = ys.ToArray(); roadNames = names.ToArray();
            rgrid = new SegGrid(24f);
            for (int i = 0; i < roads.Length; i++) rgrid.AddLine(roads[i], roadY[i], i);
            roadsBuilding = false;
            Routes.BuildMs += sw.ElapsedMilliseconds;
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

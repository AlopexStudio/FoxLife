using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Излучины рек и ручьёв — как у настоящих рек.
    /// Ось долины (откуда и куда течёт вода) задаёт поиск пути по рельефу; само русло петляет вокруг оси по закону
    /// «синус-кривой» (Лангбейн и Леопольд) с перекосом Киношиты: угол русла к оси меняется по синусу вдоль
    /// течения — так получаются плавные петли, а не волнистая линия. Длина волны излучины — около 11 ширин русла
    /// (узкий ручей петляет часто, широкая река — размашисто), размах — от уклона: на равнине — широкие петли,
    /// на крутом склоне — почти прямо, но неровно (вода огибает камни). Длина волны и размах сами плавают вдоль
    /// русла: двух одинаковых петель нет. Петли не выходят из своей долины (place — сколько места по сторонам)
    /// и не заходят туда, куда нельзя (ok); там они мельче.
    /// </summary>
    public static partial class Island
    {
        /// <summary>Ось с длиной, точкой и нормалью в любом месте (по ровной ломаной).</summary>
        public sealed class Axis
        {
            public readonly Vector2[] p; public readonly float[] cum; public readonly float L;
            public Axis(IList<Vector2> raw, float step = 2f)
            {
                var list = new List<Vector2>(raw);
                p = list.Count < 3 ? list.ToArray() : Routes.Resample(Routes.Smooth(Routes.Simplify(Routes.NoZigzag(list), 2.5f), 4), step);
                cum = new float[p.Length];
                for (int i = 1; i < p.Length; i++) cum[i] = cum[i - 1] + (p[i] - p[i - 1]).magnitude;
                L = cum[p.Length - 1];
            }

            int Seg(float u)
            {
                int lo = 0, hi = p.Length - 1;
                while (hi - lo > 1) { int m = (lo + hi) >> 1; if (cum[m] <= u) lo = m; else hi = m; }
                return lo;
            }

            public Vector2 At(float u)
            {
                u = Mathf.Clamp(u, 0, L); int i = Seg(u);
                float len = cum[i + 1] - cum[i];
                return Vector2.Lerp(p[i], p[i + 1], len > 1e-4f ? (u - cum[i]) / len : 0f);
            }

            /// <summary>Направление оси — по хорде ±6 м: на стыках кусков ломаной нормаль не прыгает.</summary>
            public Vector2 Dir(float u)
            {
                var d = At(u + 6f) - At(u - 6f);
                return d.sqrMagnitude > 1e-6f ? d.normalized : Vector2.up;
            }
        }

        /// <summary>
        /// Русло с излучинами вокруг оси. lambda(u) — длина волны (м), omega(u) — наибольший угол русла к оси (рад,
        /// 0 — прямо, 1,3 — петли); place(u, side) — сколько метров свободно по сторонам оси (±1); ok — можно ли сюда
        /// русло. Концы — на оси (исток и устье на месте). Точки через step метров.
        /// </summary>
        public static Vector2[] Meander(Axis ax, float step, int seed, System.Func<float, float> lambda, System.Func<float, float> omega,
            System.Func<float, float, float> place = null, System.Func<Vector2, bool> ok = null, bool freeEnd = false)
        {
            if (ax.p.Length < 2 || ax.L < 8f) return ax.p;
            int nc = Mathf.CeilToInt(ax.L / 4f) + 2;
            var scale = new float[nc];
            for (int i = 0; i < nc; i++) scale[i] = 1f;
            float Scale(float u) { float f = Mathf.Clamp(u / 4f, 0, nc - 1.001f); int i = (int)f; return Mathf.Lerp(scale[i], scale[i + 1], f - i); }
            float skew = (VoxelTerrain.Hash(seed, 41, 7) - 0.5f) * 0.08f; // перекос петель вниз или вверх по течению
            var us = new List<float>(); var ys = new List<float>();
            Vector2[] res = null;
            for (int iter = 0; iter < 6; iter++)
            {
                us.Clear(); ys.Clear();
                float u = 0f, y = 0f, ph = VoxelTerrain.Hash(seed, 3, 11) * 6.283f;
                us.Add(0f); ys.Add(0f);
                int guard = 0;
                while (u < ax.L && guard++ < 200000)
                {
                    float lam0 = Mathf.Max(6f, lambda(u));
                    // длина волны и размах плавают: соседние петли разные
                    float lam = lam0 * (0.72f + 0.56f * Mathf.PerlinNoise(u / lam0 * 0.45f + seed * 0.37f, 3.1f));
                    ph += 6.283f * step / lam;
                    float om = omega(u) * Scale(u) * (0.6f + 0.7f * Mathf.PerlinNoise(u / lam0 * 0.33f + 7.7f, seed * 0.21f + 1.3f));
                    // у истока и устья петли сходят на нет — концы русла на месте
                    om *= Mathf.SmoothStep(0f, 1f, u / (lam0 * 0.5f)) * (freeEnd ? 1f : Mathf.SmoothStep(0f, 1f, (ax.L - u) / (lam0 * 0.6f)));
                    if (place != null)
                    {
                        // в тесной долине петли мельче: размах синус-кривой ≈ λ·ω / 2π
                        float room = Mathf.Min(place(u, 1f), place(u, -1f));
                        om = Mathf.Min(om, 6.283f * Mathf.Max(0f, room) / lam * 0.85f);
                    }
                    float th = om * Mathf.Sin(ph) + om * om * om * (skew * Mathf.Cos(3f * ph) - 0.02f * Mathf.Sin(3f * ph));
                    // мягкая пружина к оси: русло не уходит от долины, сколько бы петель ни было
                    float pull = 1.1f + (freeEnd ? 0f : 5f * Mathf.Clamp01(1f - (ax.L - u) / lam0));
                    th -= pull * y / lam;
                    th = Mathf.Clamp(th, -1.45f, 1.45f);
                    u += step * Mathf.Cos(th); y += step * Mathf.Sin(th);
                    us.Add(Mathf.Min(u, ax.L)); ys.Add(y);
                }
                // к концу — точно на ось (последняя доля волны), потом точки
                int n = us.Count;
                float lamEnd = Mathf.Max(6f, lambda(ax.L));
                res = new Vector2[n];
                bool bad = false;
                for (int i = 0; i < n; i++)
                {
                    float yy = ys[i];
                    if (!freeEnd) yy *= Mathf.SmoothStep(0f, 1f, (ax.L - us[i]) / (lamEnd * 0.4f));
                    var d = ax.Dir(us[i]);
                    res[i] = ax.At(us[i]) + new Vector2(-d.y, d.x) * yy;
                    if (ok != null && Mathf.Abs(yy) > 0.5f && !ok(res[i]))
                    {
                        bad = true;
                        // здесь петли мельче (на следующем проходе)
                        // в пределах полуволны вокруг места (не всей длины волны устья — иначе прямой участок в сотни метров)
                        float lamHere = Mathf.Max(6f, lambda(us[i])) * 0.6f;
                        int c0 = Mathf.Max(0, Mathf.FloorToInt((us[i] - lamHere) / 4f)), c1 = Mathf.Min(nc - 1, Mathf.CeilToInt((us[i] + lamHere) / 4f));
                        for (int c = c0; c <= c1; c++) scale[c] = Mathf.Min(scale[c], iter >= 4 ? 0f : 0.55f);
                    }
                }
                if (!bad) break;
            }
            return res;
        }

        /// <summary>
        /// Сколько места у русла по сторонам: идём от оси наружу, пока земля не поднимется выше воды больше,
        /// чем на rise (+ немного на каждый метр — берега пологие). Для «долинных» петель.
        /// </summary>
        public static float RoomAt(Axis ax, float u, float side, System.Func<float, float, float> height, float rise, float max)
        {
            var c = ax.At(u); var d = ax.Dir(u); var nrm = new Vector2(-d.y, d.x) * side;
            float h0 = height(c.x, c.y);
            for (float r = 3f; r <= max; r += 3f)
            {
                var q = c + nrm * r;
                if (height(q.x, q.y) > h0 + rise + r * 0.06f) return r - 3f;
            }
            return max;
        }

        /// <summary>Уклон долины вдоль оси (падение на метр) — по природной высоте ±20 м.</summary>
        public static float AxisSlope(Axis ax, float u, System.Func<float, float, float> height)
        {
            var a = ax.At(u - 20f); var b = ax.At(u + 20f);
            float len = Mathf.Max(8f, Mathf.Min(u, 20f) + Mathf.Min(ax.L - u, 20f));
            return Mathf.Abs(height(a.x, a.y) - height(b.x, b.y)) / len;
        }

        /// <summary>
        /// Размах излучин по уклону: на равнине (уклон &lt; 1 %) — петли до 70°, на крутом склоне (&gt; 7 %) —
        /// неровное, почти прямое русло.
        /// </summary>
        public static float OmegaForSlope(float slope, float flat = 1.2f) => Mathf.Lerp(flat, 0.22f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.008f, 0.075f, slope)));
    }
}

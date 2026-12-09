using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Сетка отрезков (ячейки 16 м) для быстрых вопросов «далеко ли до дороги / реки / рельсов и какая там высота».
    /// Отрезок записан во все ячейки в пределах margin — дальше margin ответ «далеко» (999).
    /// </summary>
    public class SegGrid
    {
        const float Cell = 16f;
        readonly float x0, z0, margin;
        readonly int w, h;
        readonly List<int>[] cells;
        public readonly List<Vector2> A = new List<Vector2>(), B = new List<Vector2>();
        public readonly List<float> YA = new List<float>(), YB = new List<float>(), TA = new List<float>(), TB = new List<float>(), WA = new List<float>(), WB = new List<float>();
        public readonly List<int> Tag = new List<int>();

        public SegGrid(float margin)
        {
            this.margin = margin;
            x0 = Island.X0 - 128f; z0 = Island.Z0 - 128f;
            w = Mathf.CeilToInt((Island.W + 256f) / Cell); h = Mathf.CeilToInt((Island.H + 256f) / Cell);
            cells = new List<int>[w * h];
        }

        public void Add(Vector2 a, Vector2 b, float ya, float yb, float ta, float tb, int tag, float wa = 0f, float wb = 0f)
        {
            int idx = A.Count;
            A.Add(a); B.Add(b); YA.Add(ya); YB.Add(yb); TA.Add(ta); TB.Add(tb); Tag.Add(tag); WA.Add(wa); WB.Add(wb);
            int i0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, b.x) - margin - x0) / Cell)), i1 = Mathf.Min(w - 1, Mathf.FloorToInt((Mathf.Max(a.x, b.x) + margin - x0) / Cell));
            int k0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.y, b.y) - margin - z0) / Cell)), k1 = Mathf.Min(h - 1, Mathf.FloorToInt((Mathf.Max(a.y, b.y) + margin - z0) / Cell));
            for (int k = k0; k <= k1; k++)
                for (int i = i0; i <= i1; i++)
                {
                    ref var l = ref cells[i + k * w];
                    if (l == null) l = new List<int>(4);
                    l.Add(idx);
                }
        }

        /// <summary>Ломаная с высотами (y может быть null) — t в метрах от начала.</summary>
        public void AddLine(IList<Vector2> p, IList<float> y, int tag, IList<float> w = null)
        {
            float t = 0;
            for (int i = 0; i + 1 < p.Count; i++)
            {
                float len = (p[i + 1] - p[i]).magnitude;
                Add(p[i], p[i + 1], y != null ? y[i] : 0, y != null ? y[i + 1] : 0, t, t + len, tag, w != null ? w[i] : 0f, w != null ? w[i + 1] : 0f);
                t += len;
            }
        }

        public float Nearest(float x, float z, out float y, out float t, out int tag)
        {
            y = 0; t = 0; tag = -1;
            int i = Mathf.FloorToInt((x - x0) / Cell), k = Mathf.FloorToInt((z - z0) / Cell);
            if (i < 0 || k < 0 || i >= w || k >= h) return 999f;
            var l = cells[i + k * w];
            if (l == null) return 999f;
            float best = 999f * 999f; var q = new Vector2(x, z);
            foreach (int s in l)
            {
                var a = A[s]; var ab = B[s] - a;
                float u = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-5f, ab.sqrMagnitude));
                float d = (a + ab * u - q).sqrMagnitude;
                if (d < best) { best = d; y = Mathf.Lerp(YA[s], YB[s], u); t = Mathf.Lerp(TA[s], TB[s], u); tag = Tag[s]; }
            }
            return tag < 0 ? 999f : Mathf.Sqrt(best);
        }

        public float Nearest(float x, float z) => Nearest(x, z, out _, out _, out _);

        /// <summary>Насколько точка дальше края ближайшей ломаной (ширина — WA/WB у отрезков); на ней — меньше нуля.</summary>
        public float Edge(float x, float z, out float y, out int tag, out float w)
        {
            y = 0; tag = -1; w = 0;
            int i = Mathf.FloorToInt((x - x0) / Cell), k = Mathf.FloorToInt((z - z0) / Cell);
            if (i < 0 || k < 0 || i >= this.w || k >= h) return 999f;
            var l = cells[i + k * this.w];
            if (l == null) return 999f;
            float best = 999f; var q = new Vector2(x, z);
            foreach (int s in l)
            {
                var a = A[s]; var ab = B[s] - a;
                float u = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-5f, ab.sqrMagnitude));
                float ww = Mathf.Lerp(WA[s], WB[s], u);
                float d = (a + ab * u - q).magnitude - ww;
                if (d < best) { best = d; y = Mathf.Lerp(YA[s], YB[s], u); tag = Tag[s]; w = ww; }
            }
            return best;
        }
    }

    /// <summary>
    /// Прокладка путей по рельефу: поиск пути (A*) по сетке 4 м с ценой подъёма. Дороги, рельсы, тропинки и реки
    /// подстраиваются под землю, а не землю под себя: серпантины на склонах, обход озёр и обрывов, реки — по низинам.
    /// Высота сетки — «природная» (с реками и площадками поселений, без дорог и рельсов): пока она считается,
    /// <see cref="NoWays"/> = true, и <see cref="Island.IslandHeight"/> не подмешивает дороги и рельсы.
    /// Всё детерминированно (одинаково у хоста и гостя).
    /// </summary>
    public static class Routes
    {
        public const float Step = 4f;
        public static int GW, GH;
        static float[] nat;
        static byte[] coast, wet, valley, block, rough, fborder;
        public static bool NoWays;
        public static float BuildMs, NatMs;

        public static float X(int i) => Island.X0 + i * Step;
        public static float Z(int k) => Island.Z0 + k * Step;

        static void EnsureDims()
        {
            if (GW == 0) { GW = Mathf.RoundToInt(Island.W / Step) + 1; GH = Mathf.RoundToInt(Island.H / Step) + 1; }
        }

        static void EnsureNat()
        {
            if (nat != null) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            EnsureDims();
            var a = new float[GW * GH];
            bool old = NoWays; NoWays = true;
            // слои для цены шага — один раз, чтобы поиск пути не считал дорогие функции на каждом шаге
            coast = new byte[GW * GH]; wet = new byte[GW * GH]; valley = new byte[GW * GH]; rough = new byte[GW * GH]; fborder = new byte[GW * GH];
            try
            {
                for (int k = 0; k < GH; k++)
                    for (int i = 0; i < GW; i++)
                    {
                        int idx = i + k * GW; float x = X(i), z = Z(k);
                        float cd = Island.CoastDist(x, z);
                        coast[idx] = (byte)Mathf.Clamp(Mathf.RoundToInt(cd + 8f), 0, 255); // 0 — 8 м в море и дальше
                        valley[idx] = (byte)Mathf.RoundToInt(Island.ValleyWeight(x, z) * 255f);
                        a[idx] = cd < -12f ? Island.SeaFloor : Town.Height(x, z);
                        wet[idx] = (byte)(a[idx] < -0.05f || Island.WaterNear(x, z, out float half) < half + 1f ? 1 : 0);
                        // «неровность местности» для поиска пути: рощи, валуны, сырые места, межи — пятнами по ~60 м.
                        // Путь по ровному месту обходит их плавными дугами, а не идёт по линейке; соседние пути
                        // огибают одни и те же пятна — и сходятся в общие коридоры, как настоящие тропы
                        rough[idx] = (byte)Mathf.Clamp(Mathf.RoundToInt(Island.Fbm(x + 913f, z - 377f, 2, 0.017f) * 255f), 0, 255);
                        if (cd > 0f && Island.ZoneAt(x, z) == Zone.Fields) { Island.FieldCell(x, z, out float fb); fborder[idx] = (byte)Mathf.Clamp(Mathf.RoundToInt(fb * 20f), 0, 254); }
                        else fborder[idx] = 255;
                    }
            }
            finally { NoWays = old; }
            nat = a;
            NatMs = sw.ElapsedMilliseconds;
            BuildMs += sw.ElapsedMilliseconds;
        }

        /// <summary>Природная высота (без дорог и рельсов), плавно между узлами сетки 4 м.</summary>
        public static float Nat(float x, float z)
        {
            EnsureNat();
            float fx = Mathf.Clamp((x - Island.X0) / Step, 0, GW - 1.001f), fz = Mathf.Clamp((z - Island.Z0) / Step, 0, GH - 1.001f);
            int i = (int)fx, k = (int)fz; float tx = fx - i, tz = fz - k; int a = i + k * GW;
            return Mathf.Lerp(Mathf.Lerp(nat[a], nat[a + 1], tx), Mathf.Lerp(nat[a + GW], nat[a + GW + 1], tx), tz);
        }

        public static float NatAt(int i, int k) { EnsureNat(); return nat[Mathf.Clamp(i, 0, GW - 1) + Mathf.Clamp(k, 0, GH - 1) * GW]; }

        /// <summary>Неровность местности 0..1 (пятна ~60 м): добавка к цене шага, чтобы пути шли живыми дугами.</summary>
        public static float Rough(int i, int k) { EnsureNat(); return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.36f, 0.72f, rough[i + k * GW] / 255f)); }

        /// <summary>Расстояние до межи поля (м) или 99 — не поле. Тропинки и дороги идут по межам, а не по пашне.</summary>
        public static float FieldBorder(int i, int k) { EnsureNat(); byte b = fborder[i + k * GW]; return b == 255 ? 99f : b / 20f; }

        // ---------- A* ----------

        /// <summary>Цена шага из клетки (i0,k0) в (i1,k1) длиной len метров; ≥ len. float.PositiveInfinity — нельзя.</summary>
        public delegate float CostFn(int i0, int k0, int i1, int k1, float len);

        static readonly int[] DI = { 1, -1, 0, 0, 1, 1, -1, -1, 2, 2, -2, -2, 1, 1, -1, -1 };
        static readonly int[] DK = { 0, 0, 1, -1, 1, -1, 1, -1, 1, -1, 1, -1, 2, -2, 2, -2 };
        static float[] g; static int[] parent, stamp, heapI; static float[] heapF; static int curStamp;

        public static int Cell(Vector2 p, out int k)
        {
            EnsureDims();
            k = Mathf.Clamp(Mathf.RoundToInt((p.y - Island.Z0) / Step), 0, GH - 1);
            return Mathf.Clamp(Mathf.RoundToInt((p.x - Island.X0) / Step), 0, GW - 1);
        }

        /// <summary>
        /// Путь от from до to (или до первой клетки, где goal = true) с наименьшей ценой. Поиск — в рамке вокруг
        /// концов с запасом margin. Возвращает точки центров клеток (с точными концами) или null.
        /// </summary>
        public static List<Vector2> Find(Vector2 from, Vector2 to, CostFn cost, float margin = 220f, System.Func<int, int, bool> goal = null)
        {
            EnsureDims();
            int n = GW * GH;
            if (g == null || g.Length != n) { g = new float[n]; parent = new int[n]; stamp = new int[n]; heapI = new int[n * 4]; heapF = new float[n * 4]; }
            curStamp++;
            int si = Cell(from, out int sk), ti = Cell(to, out int tk);
            int bi0 = Mathf.Max(0, Mathf.Min(si, ti) - (int)(margin / Step)), bi1 = Mathf.Min(GW - 1, Mathf.Max(si, ti) + (int)(margin / Step));
            int bk0 = Mathf.Max(0, Mathf.Min(sk, tk) - (int)(margin / Step)), bk1 = Mathf.Min(GH - 1, Mathf.Max(sk, tk) + (int)(margin / Step));
            int count = 0;
            void Push(int idx, float f)
            {
                if (count >= heapI.Length) return;
                int c = count++;
                while (c > 0) { int p = (c - 1) >> 1; if (heapF[p] <= f) break; heapF[c] = heapF[p]; heapI[c] = heapI[p]; c = p; }
                heapF[c] = f; heapI[c] = idx;
            }
            int Pop()
            {
                int top = heapI[0]; count--;
                if (count > 0)
                {
                    float f = heapF[count]; int idx = heapI[count]; int c = 0;
                    while (true)
                    {
                        int l = c * 2 + 1; if (l >= count) break;
                        int r = l + 1; int m = r < count && heapF[r] < heapF[l] ? r : l;
                        if (heapF[m] >= f) break;
                        heapF[c] = heapF[m]; heapI[c] = heapI[m]; c = m;
                    }
                    heapF[c] = f; heapI[c] = idx;
                }
                return top;
            }
            float H(int i, int k) => Mathf.Sqrt((i - ti) * (i - ti) + (k - tk) * (k - tk)) * Step;
            int start = si + sk * GW;
            g[start] = 0; parent[start] = -1; stamp[start] = curStamp;
            Push(start, H(si, sk));
            int found = -1, guard = 0;
            while (count > 0 && guard++ < 400000)
            {
                float fTop = heapF[0];
                int cur = Pop();
                int ci = cur % GW, ck = cur / GW;
                if (fTop - H(ci, ck) > g[cur] + 0.01f) continue; // устаревшая запись: клетку уже нашли дешевле
                if ((ci == ti && ck == tk) || (goal != null && goal(ci, ck))) { found = cur; break; }
                float gc = g[cur];
                for (int d = 0; d < 16; d++)
                {
                    int ni = ci + DI[d], nk = ck + DK[d];
                    if (ni < bi0 || nk < bk0 || ni > bi1 || nk > bk1) continue;
                    float len = Mathf.Sqrt(DI[d] * DI[d] + DK[d] * DK[d]) * Step;
                    float c = cost(ci, ck, ni, nk, len);
                    if (float.IsInfinity(c)) continue;
                    int nidx = ni + nk * GW;
                    float ng = gc + c;
                    if (stamp[nidx] == curStamp && g[nidx] <= ng) continue;
                    stamp[nidx] = curStamp; g[nidx] = ng; parent[nidx] = cur;
                    Push(nidx, ng + H(ni, nk));
                }
            }
            if (found < 0) return null;
            var path = new List<Vector2>();
            for (int c = found; c >= 0; c = parent[c]) path.Add(new Vector2(X(c % GW), Z(c / GW)));
            path.Reverse();
            path[0] = from;
            if (goal == null) path[path.Count - 1] = to;
            return path;
        }

        /// <summary>Упрощение ломаной (Рамер — Дуглас — Пекер): убирает «лесенку» сетки, концы на месте.</summary>
        public static List<Vector2> Simplify(List<Vector2> p, float tol)
        {
            if (p.Count < 3) return p;
            var keep = new bool[p.Count]; keep[0] = keep[p.Count - 1] = true;
            var stack = new Stack<(int, int)>(); stack.Push((0, p.Count - 1));
            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                float best = 0; int bi = -1;
                var ab = p[b] - p[a];
                for (int i = a + 1; i < b; i++)
                {
                    float k = Mathf.Clamp01(Vector2.Dot(p[i] - p[a], ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                    float d = (p[a] + ab * k - p[i]).magnitude;
                    if (d > best) { best = d; bi = i; }
                }
                if (bi >= 0 && best > tol) { keep[bi] = true; stack.Push((a, bi)); stack.Push((bi, b)); }
            }
            var res = new List<Vector2>();
            for (int i = 0; i < p.Count; i++) if (keep[i]) res.Add(p[i]);
            return res;
        }

        /// <summary>Убрать резкие развороты (стыки кусков пути, «петли» сетки).</summary>
        public static List<Vector2> NoZigzag(List<Vector2> p, float minDot = -0.2f)
        {
            var res = new List<Vector2>();
            foreach (var q in p)
            {
                while (res.Count >= 2)
                {
                    var d0 = res[res.Count - 1] - res[res.Count - 2]; var d1 = q - res[res.Count - 1];
                    if (d0.sqrMagnitude < 1e-4f || d1.sqrMagnitude < 1e-4f || Vector2.Dot(d0.normalized, d1.normalized) < minDot) res.RemoveAt(res.Count - 1);
                    else break;
                }
                if (res.Count == 0 || (q - res[res.Count - 1]).sqrMagnitude > 0.25f) res.Add(q);
            }
            return res;
        }

        /// <summary>Сглаживание ломаной (Чайкин), концы на месте.</summary>
        public static List<Vector2> Smooth(List<Vector2> p, int iters = 2)
        {
            for (int it = 0; it < iters && p.Count > 2; it++)
            {
                var q = new List<Vector2>(p.Count * 2) { p[0] };
                for (int i = 0; i + 1 < p.Count; i++)
                {
                    q.Add(Vector2.Lerp(p[i], p[i + 1], 0.25f));
                    q.Add(Vector2.Lerp(p[i], p[i + 1], 0.75f));
                }
                q.Add(p[p.Count - 1]);
                p = q;
            }
            return p;
        }

        /// <summary>
        /// Живой путь из ломаной поиска (сетка 4 м, 16 направлений — прямые отрезки с углами): убрать «лесенку»,
        /// сгладить повороты в дуги и чуть повилять на прямых (amp — размах, м; wave — длина волны, м), чтобы не было
        /// идеально ровных линий. Концы на месте (виляние к концам сходит на нет). ok — можно ли сдвинуть сюда точку
        /// (не в воду, не в постройку); где нельзя, точка остаётся на сглаженной линии.
        /// </summary>
        public static Vector2[] Organic(List<Vector2> path, float step, float amp, float wave, int seed, System.Func<Vector2, bool> ok = null, float tol = 1.2f)
        {
            if (path.Count < 2) return path.ToArray();
            var smooth = Resample(Smooth(Simplify(NoZigzag(path), tol), 4), step);
            if (amp <= 0f || smooth.Length < 4) return smooth;
            int n = smooth.Length;
            var cum = new float[n];
            for (int i = 1; i < n; i++) cum[i] = cum[i - 1] + (smooth[i] - smooth[i - 1]).magnitude;
            float L = cum[n - 1];
            float ph1 = VoxelTerrain.Hash(seed, 17, 3) * 6.283f, ph2 = VoxelTerrain.Hash(seed, 18, 3) * 6.283f;
            float w1 = wave * (0.8f + VoxelTerrain.Hash(seed, 19, 3) * 0.4f), w2 = w1 * 0.43f;
            var res = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                var t = (smooth[Mathf.Min(n - 1, i + 1)] - smooth[Mathf.Max(0, i - 1)]);
                var nrm = t.sqrMagnitude > 1e-6f ? new Vector2(-t.y, t.x).normalized : Vector2.zero;
                float s = cum[i];
                float taper = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(s / (wave * 0.5f))) * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((L - s) / (wave * 0.5f)));
                float off = amp * taper * (0.65f * Mathf.Sin(s / w1 * 6.283f + ph1) + 0.35f * Mathf.Sin(s / w2 * 6.283f + ph2));
                var q = smooth[i] + nrm * off;
                res[i] = ok == null || ok(q) ? q : smooth[i];
            }
            // где сдвиг отменён, мог остаться излом — ещё раз мягко
            var list = new List<Vector2>(res);
            return Resample(Smooth(list, 1), step);
        }

        /// <summary>Точки через каждые step метров.</summary>
        public static Vector2[] Resample(List<Vector2> p, float step)
        {
            var res = new List<Vector2> { p[0] };
            float carry = 0;
            for (int i = 0; i + 1 < p.Count; i++)
            {
                var a = p[i]; var b = p[i + 1]; float len = (b - a).magnitude;
                float d = step - carry;
                while (d <= len) { res.Add(Vector2.Lerp(a, b, d / len)); d += step; }
                carry = len - (d - step);
            }
            if ((res[res.Count - 1] - p[p.Count - 1]).magnitude > step * 0.3f) res.Add(p[p.Count - 1]);
            else res[res.Count - 1] = p[p.Count - 1];
            return res.ToArray();
        }

        /// <summary>Уклон шага по природной высоте (для шагов через клетку — по худшей половине).</summary>
        public static float Grade(int i0, int k0, int i1, int k1, float len)
        {
            // по середине шага — тоже: узкие овраги между узлами сетки не проскочат
            float h0 = NatAt(i0, k0), h1 = NatAt(i1, k1);
            float hm = Nat((X(i0) + X(i1)) * 0.5f, (Z(k0) + Z(k1)) * 0.5f);
            return Mathf.Max(Mathf.Abs(hm - h0), Mathf.Abs(h1 - hm)) / (len * 0.5f);
        }

        /// <summary>Под водой (море, озеро, река на уровне моря) или в русле ручья.</summary>
        public static bool Wet(int i, int k) { EnsureNat(); return wet[i + k * GW] != 0; }

        /// <summary>Расстояние до берега (в море — отрицательное), с точностью до метра.</summary>
        public static float Coast(int i, int k) { EnsureNat(); return coast[i + k * GW] - 8f; }

        public static float Valley(int i, int k) { EnsureNat(); return valley[i + k * GW] / 255f; }

        /// <summary>Клетка занята постройкой (для тропинок): заполняет план построек перед прокладкой тропинок.</summary>
        public static bool Blocked(int i, int k) => block != null && block[i + k * GW] != 0;

        public static void ClearBlocks() { EnsureNat(); block = new byte[GW * GH]; }

        /// <summary>Отметить круг (с запасом) как занятый.</summary>
        public static void BlockCircle(Vector2 c, float r)
        {
            if (block == null) ClearBlocks();
            int i0 = Mathf.Max(0, Mathf.FloorToInt((c.x - r - Island.X0) / Step)), i1 = Mathf.Min(GW - 1, Mathf.CeilToInt((c.x + r - Island.X0) / Step));
            int k0 = Mathf.Max(0, Mathf.FloorToInt((c.y - r - Island.Z0) / Step)), k1 = Mathf.Min(GH - 1, Mathf.CeilToInt((c.y + r - Island.Z0) / Step));
            for (int k = k0; k <= k1; k++)
                for (int i = i0; i <= i1; i++)
                    if ((new Vector2(X(i), Z(k)) - c).sqrMagnitude <= r * r) block[i + k * GW] = 1;
        }
    }
}

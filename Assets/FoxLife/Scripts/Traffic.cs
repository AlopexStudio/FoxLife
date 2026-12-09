using System;
using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Пути острова по трафику — не «к каждой постройке по дороге», а там, где лисички правда ходят.
    /// <list type="bullet">
    /// <item>Поездки (<see cref="Trip"/>): от каждого дома — на площадь своего поселения, с хутора — на рынок, к станциям,
    ///   причалам, мастерским, местам для прогулок; между поселениями — по закону тяготения (больше жителей и ближе — чаще).
    ///   У каждой поездки свой вес — сколько раз в день по ней проходят.</item>
    /// <item>Протаптывание (модель «активного путника» Хельбинга): поездки идут по одной, самые частые — первыми; цена шага
    ///   по земле — время пешком (функция Тоблера: в гору медленнее, по круче — очень медленно), а по уже протоптанному —
    ///   дешевле. Поэтому тропы сами сходятся в общие коридоры, развилки получаются естественными (буквой Y), а мелкие
    ///   параллельные тропки сливаются. Несколько проходов — сеть успевает «протоптаться».</item>
    /// <item>Сеть — из растра трафика: порог (по траве, где почти не ходят, тропы нет), утолщение и утончение до линий
    ///   в одну клетку, разбор на отрезки между развилками.</item>
    /// <item>Ширина пути — плавно от трафика (<see cref="Half"/>), без жёстких «классов»: к одинокому дому — едва заметная
    ///   тропка, к палатке, куда ходят раз в неделю, — ничего или примятая трава, между городами — широкая дорога.</item>
    /// </list>
    /// Всё — только при запекании карты; игра берёт готовые пути из карты.
    /// </summary>
    public static class Traffic
    {
        /// <summary>Половина ширины пути (м) по трафику (проходов в день): плавно, без ступенек.</summary>
        /// К одинокому дому (~6 в день) — тропка в 0,8 м, улица городка (~100) — 2 м, главная дорога (~600) — 4 м.
        public static float Half(float t) => Mathf.Clamp(0.22f * Mathf.Pow(Mathf.Max(0f, t), 0.35f), 0.2f, 2.6f);

        /// <summary>С какого трафика тропа видна (ниже — трава, по которой изредка проходят).</summary>
        public const float Visible = 1.2f;

        // ================= сетка и поиск пути =================

        /// <summary>Прямоугольная сетка с шагом step и поиском пути (A*, 16 направлений) по своей цене шага.</summary>
        public sealed class Grid
        {
            public readonly int w, h; public readonly float x0, z0, step;
            float[] g; int[] parent, stamp, heapI; float[] heapF; int curStamp;
            static readonly int[] DI = { 1, -1, 0, 0, 1, 1, -1, -1, 2, 2, -2, -2, 1, 1, -1, -1 };
            static readonly int[] DK = { 0, 0, 1, -1, 1, -1, 1, -1, 1, -1, 1, -1, 2, -2, 2, -2 };

            public Grid(float x0, float z0, float width, float height, float step)
            {
                this.x0 = x0; this.z0 = z0; this.step = step;
                w = Mathf.RoundToInt(width / step) + 1; h = Mathf.RoundToInt(height / step) + 1;
            }

            public float X(int i) => x0 + i * step;
            public float Z(int k) => z0 + k * step;
            public Vector2 P(int idx) => new Vector2(X(idx % w), Z(idx / w));
            public int Cell(Vector2 p) => Mathf.Clamp(Mathf.RoundToInt((p.x - x0) / step), 0, w - 1) + Mathf.Clamp(Mathf.RoundToInt((p.y - z0) / step), 0, h - 1) * w;

            /// <summary>Цена шага из клетки a в b длиной len (м); бесконечность — нельзя.</summary>
            public delegate float Cost(int a, int b, float len);

            /// <summary>Путь от from до to (или до первой клетки, где goal) — номера клеток подряд; null — не нашли.</summary>
            public List<int> Find(int from, int to, Cost cost, float margin, Func<int, bool> goal = null, int maxSteps = 600000)
            {
                int n = w * h;
                if (g == null) { g = new float[n]; parent = new int[n]; stamp = new int[n]; heapI = new int[n * 4]; heapF = new float[n * 4]; }
                curStamp++;
                int si = from % w, sk = from / w, ti = to % w, tk = to / w, m = Mathf.CeilToInt(margin / step);
                int bi0 = Mathf.Max(0, Mathf.Min(si, ti) - m), bi1 = Mathf.Min(w - 1, Mathf.Max(si, ti) + m);
                int bk0 = Mathf.Max(0, Mathf.Min(sk, tk) - m), bk1 = Mathf.Min(h - 1, Mathf.Max(sk, tk) + m);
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
                            int r = l + 1; int mm = r < count && heapF[r] < heapF[l] ? r : l;
                            if (heapF[mm] >= f) break;
                            heapF[c] = heapF[mm]; heapI[c] = heapI[mm]; c = mm;
                        }
                        heapF[c] = f; heapI[c] = idx;
                    }
                    return top;
                }
                // эвристика — с запасом снизу: по протоптанному шаг дешевле длины (иначе A* не допустим)
                float Hx(int i, int k) => Mathf.Sqrt((i - ti) * (i - ti) + (k - tk) * (k - tk)) * step * 0.4f;
                g[from] = 0; parent[from] = -1; stamp[from] = curStamp;
                Push(from, Hx(si, sk));
                int found = -1, guard = 0;
                while (count > 0 && guard++ < maxSteps)
                {
                    float fTop = heapF[0];
                    int cur = Pop();
                    int ci = cur % w, ck = cur / w;
                    if (fTop - Hx(ci, ck) > g[cur] + 0.01f) continue;
                    if (cur == to || (goal != null && goal(cur))) { found = cur; break; }
                    float gc = g[cur];
                    for (int d = 0; d < 16; d++)
                    {
                        int ni = ci + DI[d], nk = ck + DK[d];
                        if (ni < bi0 || nk < bk0 || ni > bi1 || nk > bk1) continue;
                        int nidx = ni + nk * w;
                        float c = cost(cur, nidx, Mathf.Sqrt(DI[d] * DI[d] + DK[d] * DK[d]) * step);
                        if (float.IsInfinity(c) || float.IsNaN(c)) continue;
                        float ng = gc + c;
                        if (stamp[nidx] == curStamp && g[nidx] <= ng) continue;
                        stamp[nidx] = curStamp; g[nidx] = ng; parent[nidx] = cur;
                        Push(nidx, ng + Hx(ni, nk));
                    }
                }
                if (found < 0) return null;
                var path = new List<int>();
                for (int c = found; c >= 0; c = parent[c]) path.Add(c);
                path.Reverse();
                return path;
            }

            // ---------- поиск во все стороны (Дейкстра): от одного источника ко всем целям сразу ----------
            float[] dd; int[] dpar, dstamp, dheapI; float[] dheapF; int dcur; public readonly List<int> Order = new List<int>();
            static readonly int[] D8I = { 1, -1, 0, 0, 1, 1, -1, -1 }, D8K = { 0, 0, 1, -1, 1, -1, 1, -1 };

            /// <summary>Цена пути от последнего источника до клетки (бесконечность — не дошли).</summary>
            public float Dist(int c) => dstamp[c] == dcur ? dd[c] : float.PositiveInfinity;
            /// <summary>Откуда пришли в клетку (−1 — источник).</summary>
            public int Parent(int c) => dpar[c];

            /// <summary>
            /// Поиск от src ко всем клеткам (8 направлений) с дополнительными рёбрами extra (переезд трамваем или шаром:
            /// из клетки станции — сразу в клетку другой станции). Order — клетки в порядке, как их нашли.
            /// </summary>
            public void Dijkstra(int src, Cost cost, Dictionary<int, List<(int to, float c)>> extra)
            {
                int n = w * h;
                if (dd == null) { dd = new float[n]; dpar = new int[n]; dstamp = new int[n]; dheapI = new int[n * 9]; dheapF = new float[n * 9]; }
                dcur++; Order.Clear();
                int count = 0;
                void Push(int idx, float f)
                {
                    if (count >= dheapI.Length) return;
                    int c = count++;
                    while (c > 0) { int p = (c - 1) >> 1; if (dheapF[p] <= f) break; dheapF[c] = dheapF[p]; dheapI[c] = dheapI[p]; c = p; }
                    dheapF[c] = f; dheapI[c] = idx;
                }
                dd[src] = 0; dpar[src] = -1; dstamp[src] = dcur; Push(src, 0);

                while (count > 0)
                {
                    float fTop = dheapF[0]; int cur = dheapI[0]; count--;
                    if (count > 0)
                    {
                        float f = dheapF[count]; int idx = dheapI[count]; int c = 0;
                        while (true)
                        {
                            int l = c * 2 + 1; if (l >= count) break;
                            int r = l + 1; int mm = r < count && dheapF[r] < dheapF[l] ? r : l;
                            if (dheapF[mm] >= f) break;
                            dheapF[c] = dheapF[mm]; dheapI[c] = dheapI[mm]; c = mm;
                        }
                        dheapF[c] = f; dheapI[c] = idx;
                    }
                    if (fTop > dd[cur] + 1e-3f) continue;
                    Order.Add(cur);
                    int ci = cur % w, ck = cur / w;
                    for (int d = 0; d < 8; d++)
                    {
                        int ni = ci + D8I[d], nk = ck + D8K[d];
                        if (ni < 0 || nk < 0 || ni >= w || nk >= h) continue;
                        int nidx = ni + nk * w;
                        float c = cost(cur, nidx, d < 4 ? step : step * 1.41421f);
                        if (float.IsInfinity(c) || float.IsNaN(c)) continue;
                        float ng = fTop + c;
                        if (dstamp[nidx] == dcur && dd[nidx] <= ng) continue;
                        dstamp[nidx] = dcur; dd[nidx] = ng; dpar[nidx] = cur; Push(nidx, ng);
                    }
                    if (extra != null && extra.TryGetValue(cur, out var ex))
                        foreach (var (to, c) in ex)
                        {
                            float ng = fTop + c;
                            if (dstamp[to] == dcur && dd[to] <= ng) continue;
                            dstamp[to] = dcur; dd[to] = ng; dpar[to] = cur; Push(to, ng);
                        }
                }
            }

            /// <summary>Клетки ломаной из клеток (шаги «конём» — с промежуточной клеткой), каждая один раз.</summary>
            public void Raster(List<int> path, Action<int> put)
            {
                int last = -1;
                for (int j = 0; j < path.Count; j++)
                {
                    int a = path[j];
                    if (j > 0)
                    {
                        int p = path[j - 1];
                        int di = a % w - p % w, dk = a / w - p / w;
                        if (Mathf.Abs(di) == 2 || Mathf.Abs(dk) == 2)
                        {
                            // шаг «конём» (2,1): промежуточная клетка — на шаг по длинной оси, дальше — диагональю
                            int mi = p % w + (Mathf.Abs(di) == 2 ? Math.Sign(di) : 0), mk = p / w + (Mathf.Abs(dk) == 2 ? Math.Sign(dk) : 0);
                            int mid = mi + mk * w;
                            if (mid != last && mid != a) { put(mid); last = mid; }
                        }
                    }
                    if (a != last) { put(a); last = a; }
                }
            }
        }

        // ================= сеть из растра трафика =================

        /// <summary>Отрезок сети между развилками (или концом): точки и трафик вдоль.</summary>
        public sealed class Chain { public List<Vector2> p = new List<Vector2>(); public List<float> t = new List<float>(); public bool endA, endB; public float T; }

        /// <summary>
        /// Линии сети: клетки с трафиком ≥ thr, утолщённые на клетку (параллельные в шаг сливаются) и утончённые
        /// до линий в одну клетку (Чжан — Суэнь), разобранные на отрезки между развилками и концами. Короткие отростки
        /// (не к цели поездки) — отрезаются.
        /// </summary>
        public static List<Chain> Network(Grid gd, float[] T, float thr, HashSet<int> keepEnds, float spur, int holeCells = 0, Func<int, bool> solid = null)
        {
            int w = gd.w, h = gd.h;
            var on = new byte[w * h];
            for (int i = 0; i < on.Length; i++) if (T[i] >= thr) on[i] = 1;
            // утолщение на клетку
            var thick = new byte[w * h];
            for (int k = 1; k < h - 1; k++)
                for (int i = 1; i < w - 1; i++)
                {
                    int idx = i + k * w;
                    if (on[idx] == 0) continue;
                    for (int dk = -1; dk <= 1; dk++) for (int di = -1; di <= 1; di++) thick[idx + di + dk * w] = 1;
                }
            T = FillHoles(thick, w, h, T, holeCells, c => solid != null && solid(c) || keepEnds != null && keepEnds.Contains(c));
            Thin(thick, w, h);
            // трафик клетки скелета — наибольший рядом (скелет мог сдвинуться на клетку)
            float TT(int idx)
            {
                int i = idx % w, k = idx / w; float m = 0;
                for (int dk = -1; dk <= 1; dk++) for (int di = -1; di <= 1; di++)
                    {
                        int ii = i + di, kk = k + dk;
                        if (ii >= 0 && kk >= 0 && ii < w && kk < h) m = Mathf.Max(m, T[ii + kk * w]);
                    }
                return m;
            }
            for (int round = 0; round < 2; round++)
            {
                var chains = Trace(gd, thick, TT);
                if (round == 1) return chains;
                // отростки: короткий конец не у цели поездки — это след утолщения, а не тропа
                bool cut = false;
                foreach (var c in chains)
                {
                    bool a = c.endA && !NearKeep(gd, c.p[0], keepEnds), b = c.endB && !NearKeep(gd, c.p[c.p.Count - 1], keepEnds);
                    if (!(a ^ b)) continue;
                    float len = 0; for (int i = 1; i < c.p.Count; i++) len += (c.p[i] - c.p[i - 1]).magnitude;
                    if (len > spur) continue;
                    // стираем клетки отростка, кроме самой развилки
                    for (int i = 0; i < c.p.Count; i++)
                    {
                        if ((a && i == c.p.Count - 1) || (b && i == 0)) continue;
                        thick[gd.Cell(c.p[i])] = 0; cut = true;
                    }
                }
                if (!cut) return chains;
                Thin(thick, w, h);
            }
            return new List<Chain>();
        }

        /// <summary>
        /// Мелкие «острова» травы между путями (две тропы обходят куст с разных сторон, петля вокруг поляны) — заливаются:
        /// по такому клочку всё равно ходят напрямик, и сеть остаётся одной тропой посередине, а не паутиной петель.
        /// Трафик залитых клеток — как у самого оживлённого края (возвращается новый массив, исходный не трогаем).
        /// </summary>
        static float[] FillHoles(byte[] im, int w, int h, float[] T, int maxCells, Func<int, bool> solid)
        {
            if (maxCells <= 0) return T;
            var seen = new byte[w * h]; var q = new Queue<int>();
            for (int i = 0; i < w; i++) { Seed(i); Seed(i + (h - 1) * w); }
            for (int k = 0; k < h; k++) { Seed(k * w); Seed(w - 1 + k * w); }
            void Seed(int idx) { if (im[idx] == 0 && seen[idx] == 0) { seen[idx] = 1; q.Enqueue(idx); } }
            void Flood()
            {
                while (q.Count > 0)
                {
                    int c = q.Dequeue(), ci = c % w, ck = c / w;
                    if (ci > 0) Seed(c - 1); if (ci < w - 1) Seed(c + 1); if (ck > 0) Seed(c - w); if (ck < h - 1) Seed(c + w);
                }
            }
            Flood(); // всё, что связано с краем, — не дыра
            float[] outT = null; var comp = new List<int>();
            for (int s = 0; s < w * h; s++)
            {
                if (im[s] != 0 || seen[s] != 0) continue;
                comp.Clear(); seen[s] = 2; q.Enqueue(s); float edge = 0f; bool big = false;
                while (q.Count > 0)
                {
                    int c = q.Dequeue(); comp.Add(c); if (comp.Count > maxCells || solid(c)) big = true; // квартал с домом, двор, цель поездки — не «клочок травы»
                    int ci = c % w, ck = c / w;
                    for (int d = 0; d < 4; d++)
                    {
                        int ni = ci + (d == 0 ? 1 : d == 1 ? -1 : 0), nk = ck + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        if (ni < 0 || nk < 0 || ni >= w || nk >= h) continue;
                        int nn = ni + nk * w;
                        if (im[nn] != 0) { edge = Mathf.Max(edge, T[nn]); continue; }
                        if (seen[nn] == 0) { seen[nn] = 2; q.Enqueue(nn); }
                    }
                }
                if (big) continue;
                if (outT == null) outT = (float[])T.Clone();
                foreach (int c in comp) { im[c] = 1; outT[c] = Mathf.Max(outT[c], edge); }
            }
            return outT ?? T;
        }

        static bool NearKeep(Grid gd, Vector2 p, HashSet<int> keep)
        {
            if (keep == null) return false;
            int c = gd.Cell(p), i = c % gd.w, k = c / gd.w;
            for (int dk = -3; dk <= 3; dk++) for (int di = -3; di <= 3; di++)
                {
                    int ii = i + di, kk = k + dk;
                    if (ii >= 0 && kk >= 0 && ii < gd.w && kk < gd.h && keep.Contains(ii + kk * gd.w)) return true;
                }
            return false;
        }

        /// <summary>Утончение Чжан — Суэнь: остаются линии толщиной в клетку (8-связные).</summary>
        static void Thin(byte[] im, int w, int h)
        {
            var del = new List<int>();
            bool changed = true;
            int guard = 0;
            while (changed && guard++ < 200)
            {
                changed = false;
                for (int step = 0; step < 2; step++)
                {
                    del.Clear();
                    for (int k = 1; k < h - 1; k++)
                        for (int i = 1; i < w - 1; i++)
                        {
                            int idx = i + k * w;
                            if (im[idx] == 0) continue;
                            int p2 = im[idx - w], p3 = im[idx - w + 1], p4 = im[idx + 1], p5 = im[idx + w + 1], p6 = im[idx + w], p7 = im[idx + w - 1], p8 = im[idx - 1], p9 = im[idx - w - 1];
                            int b = p2 + p3 + p4 + p5 + p6 + p7 + p8 + p9;
                            if (b < 2 || b > 6) continue;
                            int a = (p2 == 0 && p3 == 1 ? 1 : 0) + (p3 == 0 && p4 == 1 ? 1 : 0) + (p4 == 0 && p5 == 1 ? 1 : 0) + (p5 == 0 && p6 == 1 ? 1 : 0)
                                + (p6 == 0 && p7 == 1 ? 1 : 0) + (p7 == 0 && p8 == 1 ? 1 : 0) + (p8 == 0 && p9 == 1 ? 1 : 0) + (p9 == 0 && p2 == 1 ? 1 : 0);
                            if (a != 1) continue;
                            if (step == 0) { if (p2 * p4 * p6 != 0 || p4 * p6 * p8 != 0) continue; }
                            else { if (p2 * p4 * p8 != 0 || p2 * p6 * p8 != 0) continue; }
                            del.Add(idx);
                        }
                    foreach (int d in del) im[d] = 0;
                    if (del.Count > 0) changed = true;
                }
            }
            // лишние «углы» лесенки: клетка, без которой линия остаётся связной (4-соседи покрывают диагональ)
            for (int k = 1; k < h - 1; k++)
                for (int i = 1; i < w - 1; i++)
                {
                    int idx = i + k * w;
                    if (im[idx] == 0) continue;
                    bool n = im[idx - w] != 0, s = im[idx + w] != 0, e = im[idx + 1] != 0, wv = im[idx - 1] != 0;
                    int cnt = 0; for (int dk = -1; dk <= 1; dk++) for (int di = -1; di <= 1; di++) if ((di != 0 || dk != 0) && im[idx + di + dk * w] != 0) cnt++;
                    if (cnt != 2) continue;
                    if ((n && e && im[idx - w + 1] == 0) || (n && wv && im[idx - w - 1] == 0) || (s && e && im[idx + w + 1] == 0) || (s && wv && im[idx + w - 1] == 0)) im[idx] = 0;
                }
        }

        /// <summary>Разбор скелета на отрезки: концы — клетки с одним соседом, развилки — с тремя и больше (кучки — одна развилка).</summary>
        static List<Chain> Trace(Grid gd, byte[] im, Func<int, float> traffic)
        {
            int w = gd.w, h = gd.h;
            var deg = new byte[w * h];
            var cells = new List<int>();
            for (int k = 1; k < h - 1; k++)
                for (int i = 1; i < w - 1; i++)
                {
                    int idx = i + k * w;
                    if (im[idx] == 0) continue;
                    int c = 0;
                    for (int dk = -1; dk <= 1; dk++) for (int di = -1; di <= 1; di++) if ((di != 0 || dk != 0) && im[idx + di + dk * w] != 0) c++;
                    deg[idx] = (byte)c; cells.Add(idx);
                }
            // кучки развилок
            var node = new Dictionary<int, int>(); var nodeP = new List<Vector2>();
            foreach (int c0 in cells)
            {
                if (deg[c0] < 3 || node.ContainsKey(c0)) continue;
                int id = nodeP.Count; var q = new Queue<int>(); q.Enqueue(c0); node[c0] = id;
                Vector2 sum = Vector2.zero; int n = 0;
                while (q.Count > 0)
                {
                    int c = q.Dequeue(); sum += gd.P(c); n++;
                    for (int dk = -1; dk <= 1; dk++) for (int di = -1; di <= 1; di++)
                        {
                            int nb = c + di + dk * w;
                            if ((di != 0 || dk != 0) && im[nb] != 0 && deg[nb] >= 3 && !node.ContainsKey(nb)) { node[nb] = id; q.Enqueue(nb); }
                        }
                }
                nodeP.Add(sum / n);
            }
            var used = new HashSet<long>();
            var res = new List<Chain>();
            long E(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            void Walk(int start, int next)
            {
                if (used.Contains(E(start, next))) return;
                var ch = new Chain();
                bool startNode = node.TryGetValue(start, out int sn);
                ch.p.Add(startNode ? nodeP[sn] : gd.P(start)); ch.t.Add(traffic(start));
                ch.endA = !startNode;
                int prev = start, cur = next;
                used.Add(E(prev, cur));
                int guard = 0;
                while (guard++ < 100000)
                {
                    bool isNode = node.TryGetValue(cur, out int cn);
                    if (isNode) { ch.p.Add(nodeP[cn]); ch.t.Add(traffic(cur)); ch.endB = false; break; }
                    ch.p.Add(gd.P(cur)); ch.t.Add(traffic(cur));
                    if (deg[cur] == 1) { ch.endB = true; break; }
                    // следующий сосед (не тот, откуда пришли; развилку — в первую очередь)
                    int nxt = -1;
                    for (int dk = -1; dk <= 1 && nxt < 0; dk++) for (int di = -1; di <= 1; di++)
                        {
                            int nb = cur + di + dk * w;
                            if ((di == 0 && dk == 0) || im[nb] == 0 || nb == prev || used.Contains(E(cur, nb))) continue;
                            nxt = nb; break;
                        }
                    if (nxt < 0) { ch.endB = true; break; }
                    used.Add(E(cur, nxt)); prev = cur; cur = nxt;
                }
                if (ch.p.Count >= 2) res.Add(ch);
            }
            foreach (int c in cells)
            {
                if (deg[c] == 2 && !node.ContainsKey(c)) continue;
                for (int dk = -1; dk <= 1; dk++) for (int di = -1; di <= 1; di++)
                    {
                        int nb = c + di + dk * w;
                        if ((di == 0 && dk == 0) || im[nb] == 0) continue;
                        if (node.TryGetValue(c, out int a) && node.TryGetValue(nb, out int b) && a == b) continue; // внутри кучки развилки
                        Walk(c, nb);
                    }
            }
            foreach (var ch in res)
            {
                var tt = new List<float>(ch.t); tt.Sort();
                ch.T = tt[tt.Count / 2]; // медиана: у развилки трафик соседней ветки не в счёт
            }
            return res;
        }

        /// <summary>Добавить к полю притяжения вес вдоль пути (ядро радиусом r клеток: ближе к оси — больше).</summary>
        public static void Attract(Grid gd, float[] F, List<int> path, float wgt, int r)
        {
            var seen = new HashSet<int>();
            gd.Raster(path, c =>
            {
                int i = c % gd.w, k = c / gd.w;
                for (int dk = -r; dk <= r; dk++) for (int di = -r; di <= r; di++)
                    {
                        int ii = i + di, kk = k + dk;
                        if (ii < 0 || kk < 0 || ii >= gd.w || kk >= gd.h) continue;
                        float d2 = di * di + dk * dk; if (d2 > r * r + 0.5f) continue;
                        int idx = ii + kk * gd.w;
                        if (!seen.Add(idx)) continue;
                        F[idx] += wgt * (d2 < 0.5f ? 1f : d2 < 2.5f ? 0.55f : 0.25f);
                    }
            });
        }
    }
}

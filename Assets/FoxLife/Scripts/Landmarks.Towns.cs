using System;
using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Поселения острова — живые, как старые города, а не по линейке:
    /// <list type="bullet">
    /// <item>улицы петляют и плавно поворачивают, но держатся сторон света (в пределах ~20°: местное «направление
    ///   квартала» медленно гуляет по городу, сверху — лёгкое виляние), сходятся Т-образными перекрёстками и тупиками;</item>
    /// <item>главные улицы ведут от площади к въездам (концам дорог острова) и к мостам, от них — переулки, от переулков — проулки;</item>
    /// <item>дома стоят ровно по сетке стройки 1 м (их участки — настоящие, жилые), лицом к улице, а фасады ступеньками
    ///   следуют за её изгибом: разные отступы, промежутки, в центре — плотно, к окраине — сады и пустыри;</item>
    /// <item>площадь — неправильный многоугольник (срезанный угол, кривые края), в деревне — зелёный луг с колодцем;</item>
    /// <item>мосты — прямые и поперёк реки, там, где река течёт почти вдоль сторон света.</item>
    /// </list>
    /// </summary>
    public partial class Landmarks
    {
        // ================= улицы и площади: данные и запросы =================

        static readonly List<float> streetHalf = new List<float>();
        /// <summary>Половина ширины улицы в каждой точке — от трафика (null — по всей улице streetHalf).</summary>
        static readonly List<float[]> streetW = new List<float[]>();
        static readonly List<bool> streetDirt = new List<bool>();
        static readonly List<Vector2[]> plazas = new List<Vector2[]>();
        static readonly List<bool> plazaCobble = new List<bool>();
        static readonly List<int> plazaCulture = new List<int>();
        public static IReadOnlyList<float> StreetHalf { get { Ensure(); return streetHalf; } }
        public static IReadOnlyList<bool> StreetDirt { get { Ensure(); return streetDirt; } }
        public static IReadOnlyList<Vector2[]> Plazas { get { Ensure(); return plazas; } }
        public static IReadOnlyList<bool> PlazaCobble { get { Ensure(); return plazaCobble; } }

        static void ClearStreets() { streets.Clear(); streetHalf.Clear(); streetW.Clear(); streetDirt.Clear(); plazas.Clear(); plazaCobble.Clear(); plazaCulture.Clear(); sindex = null; }

        static int AddStreet(IList<Vector2> p, float half, bool dirt)
        {
            var a = new Vector2[p.Count]; p.CopyTo(a, 0);
            streets.Add(a); streetHalf.Add(half); streetDirt.Add(dirt);
            sindex = null;
            return streets.Count - 1;
        }

        static void AddPlaza(Vector2[] poly, bool cobble, int culture) { plazas.Add(poly); plazaCobble.Add(cobble); plazaCulture.Add(culture); sindex = null; }

        // индекс отрезков улиц по клеткам 16 м (с запасом 20 м — расстояния точны до 20 м от края)
        const float SCell = 16f, SMargin = 20f;
        static Dictionary<long, List<int>> sindex;
        static Vector2[] sa, sb; static int[] sst; static float[] swa, swb;
        static List<Rect> townRects;

        static void EnsureStreetIndex()
        {
            if (sindex != null) return;
            sindex = new Dictionary<long, List<int>>();
            var la = new List<Vector2>(); var lb = new List<Vector2>(); var ls = new List<int>(); var wa = new List<float>(); var wb = new List<float>();
            townRects = new List<Rect>();
            for (int s = 0; s < streets.Count; s++)
            {
                var p = streets[s];
                float x0 = 1e9f, z0 = 1e9f, x1 = -1e9f, z1 = -1e9f;
                for (int i = 0; i + 1 < p.Length; i++)
                {
                    int idx = la.Count; la.Add(p[i]); lb.Add(p[i + 1]); ls.Add(s);
                    var sw = s < streetW.Count ? streetW[s] : null;
                    wa.Add(sw != null && i + 1 < sw.Length ? sw[i] : streetHalf[s]); wb.Add(sw != null && i + 1 < sw.Length ? sw[i + 1] : streetHalf[s]);
                    float m = SMargin + streetHalf[s];
                    int i0 = Mathf.FloorToInt((Mathf.Min(p[i].x, p[i + 1].x) - m) / SCell), i1 = Mathf.FloorToInt((Mathf.Max(p[i].x, p[i + 1].x) + m) / SCell);
                    int k0 = Mathf.FloorToInt((Mathf.Min(p[i].y, p[i + 1].y) - m) / SCell), k1 = Mathf.FloorToInt((Mathf.Max(p[i].y, p[i + 1].y) + m) / SCell);
                    for (int ci = i0; ci <= i1; ci++)
                        for (int ck = k0; ck <= k1; ck++)
                        {
                            if (!sindex.TryGetValue(Key(ci, ck), out var l)) sindex[Key(ci, ck)] = l = new List<int>();
                            l.Add(idx);
                        }
                }
                foreach (var q in p) { x0 = Mathf.Min(x0, q.x); z0 = Mathf.Min(z0, q.y); x1 = Mathf.Max(x1, q.x); z1 = Mathf.Max(z1, q.y); }
                if (p.Length > 0) townRects.Add(Rect.MinMaxRect(x0 - 12f, z0 - 12f, x1 + 12f, z1 + 12f));
            }
            foreach (var poly in plazas)
            {
                float x0 = 1e9f, z0 = 1e9f, x1 = -1e9f, z1 = -1e9f;
                foreach (var q in poly) { x0 = Mathf.Min(x0, q.x); z0 = Mathf.Min(z0, q.y); x1 = Mathf.Max(x1, q.x); z1 = Mathf.Max(z1, q.y); }
                townRects.Add(Rect.MinMaxRect(x0 - 4f, z0 - 4f, x1 + 4f, z1 + 4f));
            }
            sa = la.ToArray(); sb = lb.ToArray(); sst = ls.ToArray(); swa = wa.ToArray(); swb = wb.ToArray();
        }

        static float SegDist(Vector2 a, Vector2 b, Vector2 p, out Vector2 on)
        {
            var ab = b - a;
            float k = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-5f, ab.sqrMagnitude));
            on = a + ab * k;
            return (on - p).magnitude;
        }

        /// <summary>Расстояние до оси ближайшей улицы; дальше max (или дальше ~20 м от края) — max.</summary>
        public static float StreetDist(float x, float z, float max = 999f)
        {
            Ensure(); EnsureStreetIndex();
            if (!sindex.TryGetValue(Key(Mathf.FloorToInt(x / SCell), Mathf.FloorToInt(z / SCell)), out var l)) return max;
            var p = new Vector2(x, z); float d = max;
            foreach (int i in l) d = Mathf.Min(d, SegDist(sa[i], sb[i], p, out _));
            return d;
        }

        /// <summary>Край улицы по задуманной ширине (как её закладывали при планировке), а не по ширине трафика.</summary>
        public static float StreetEdgePlanned(float x, float z, float max)
        {
            Ensure(); EnsureStreetIndex();
            if (!sindex.TryGetValue(Key(Mathf.FloorToInt(x / SCell), Mathf.FloorToInt(z / SCell)), out var l)) return max;
            float best = max; var p = new Vector2(x, z);
            foreach (int i in l) best = Mathf.Min(best, SegDist(sa[i], sb[i], p, out _) - streetHalf[sst[i]]);
            return best;
        }

        /// <summary>Расстояние до края ближайшей улицы (на улице — меньше нуля) и грунтовая ли она.</summary>
        public static float StreetEdge(float x, float z, float max, out bool dirt) => StreetEdge(new Vector2(x, z), max, -1, out dirt, out _, out _);

        static float StreetEdge(Vector2 p, float max, int skip, out bool dirt, out int street, out Vector2 onAxis)
        {
            Ensure(); EnsureStreetIndex();
            dirt = false; street = -1; onAxis = p;
            if (!sindex.TryGetValue(Key(Mathf.FloorToInt(p.x / SCell), Mathf.FloorToInt(p.y / SCell)), out var l)) return max;
            float best = max;
            foreach (int i in l)
            {
                int s = sst[i];
                if (s == skip) continue;
                float d = SegDist(sa[i], sb[i], p, out var on);
                float k = (on - sa[i]).magnitude / Mathf.Max(1e-4f, (sb[i] - sa[i]).magnitude);
                d -= Mathf.Lerp(swa[i], swb[i], k);
                if (d < best) { best = d; dirt = streetDirt[s]; street = s; onAxis = on; }
            }
            return best;
        }

        /// <summary>Площадь или деревенский луг в точке (края чуть неровные); cobble — мощёная.</summary>
        public static bool PlazaAt(float x, float z, out bool cobble) => PlazaAt(x, z, out cobble, out _);

        /// <summary>Площадь в точке и культура поселения (по ней — мощение: плиты, доски, ракушечник…).</summary>
        public static bool PlazaAt(float x, float z, out bool cobble, out int culture)
        {
            Ensure();
            cobble = false; culture = -1;
            var p = new Vector2(x, z);
            for (int i = 0; i < plazas.Count; i++)
            {
                // край площади — чёткий (мостовая кончается бордюром), а не «размытый» шумом: иначе сквозь мощение
                // проступали пятна улиц и троп, и площадь читалась полупрозрачной
                float d = PolyDist(plazas[i], p);
                if (d < 0f) { cobble = plazaCobble[i]; culture = plazaCulture[i]; return true; }
            }
            return false;
        }

        /// <summary>Насколько точка внутри площади (м от края, внутри — меньше нуля) и культура поселения; вне площадей — 99.</summary>
        public static float PlazaEdge(float x, float z, out int culture)
        {
            Ensure();
            culture = -1; float best = 99f; var p = new Vector2(x, z);
            for (int i = 0; i < plazas.Count; i++)
            {
                float d = PolyDist(plazas[i], p);
                if (d < best) { best = d; culture = plazaCulture[i]; }
            }
            return best;
        }

        public static bool InPlaza(float x, float z) => PlazaAt(x, z, out bool c) && c;

        /// <summary>Знаковое расстояние до выпуклого многоугольника (внутри — меньше нуля).</summary>
        static float PolyDist(Vector2[] poly, Vector2 p)
        {
            float d = -1e9f;
            for (int i = 0; i < poly.Length; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Length];
                var e = (b - a).normalized; var n = new Vector2(e.y, -e.x); // наружу (обход против часовой)
                d = Mathf.Max(d, Vector2.Dot(p - a, n));
            }
            return d;
        }

        /// <summary>Рядом поселение (улицы или площадь) — у страницы земли рисуются улицы.</summary>
        public static bool TownNear(float x0, float z0, float span)
        {
            Ensure(); EnsureStreetIndex();
            var r = new Rect(x0, z0, span, span);
            foreach (var t in townRects) if (t.Overlaps(r)) return true;
            return false;
        }

        // ================= генератор поселения =================

        class TownCfg
        {
            public string name;
            public Vector2 c; public float R; public int seed;
            public float mainHalf = 3f, sideHalf = 2.1f, laneHalf = 1.4f; public bool dirt;
            public Vector2 plazaHalf = new Vector2(18f, 14f); public bool cobble = true;
            public HouseKind kind = HouseKind.Town; public float shopNear = 0.45f;
            public float gapIn = 0.3f, gapOut = 4f, setIn = 0.8f, setOut = 3f, emptyOut = 0.45f;
            public HouseKind kind2 = HouseKind.Cottage; public float mix; // второй вид домов и его доля
            public float wiggle = 1f, setJit = 0.8f; // извилистость улиц; разброс отступа домов от улицы
            public float sideEvery = 42f, sideLen = 55f, laneChance = 0.55f; public int freeExits = 4;
            public bool lamps = true;
            public Vector2 plazaC;
            public Vector2[] plaza;
            public readonly List<int> mains = new List<int>(), sides = new List<int>(), lanes = new List<int>();
        }

        static float AngleOf(Vector2 v) => Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg;
        static float NearestAxis(float ang) => Mathf.Round(ang / 90f) * 90f;
        static Vector2 AxisVec(Vector2 v) => Mathf.Abs(v.x) > Mathf.Abs(v.y) ? new Vector2(Mathf.Sign(v.x), 0) : new Vector2(0, Mathf.Sign(v.y));

        /// <summary>Местное «направление квартала»: медленно гуляет по городу, но не дальше ~20° от сторон света.</summary>
        static float Theta(TownCfg t, Vector2 p)
            => Mathf.Clamp((Mathf.PerlinNoise(p.x * 0.0068f + t.seed * 0.61f, p.y * 0.0068f - t.seed * 0.37f) - 0.5f) * 58f, -19f, 19f);

        static float Meander(float s, int seed) => 6f * Mathf.Sin(s / 21f + Hs(seed, 3, 1) * 6.28f) + 3f * Mathf.Sin(s / 8.3f + Hs(seed, 4, 1) * 6.28f);

        /// <summary>Улица к цели: держит сторону света с наклоном к цели, на большом отклонении плавно поворачивает за угол.</summary>
        static List<Vector2> Route(TownCfg t, Vector2 a, Vector2 b, int seed, Vector2? startDir = null)
        {
            var pts = new List<Vector2> { a };
            var p = a;
            float ax = NearestAxis(AngleOf(startDir ?? (b - a)));
            float heading = startDir.HasValue ? AngleOf(startDir.Value) : ax + Theta(t, a), s = 0;
            int maxSteps = Mathf.CeilToInt((b - a).magnitude * 1.6f / 2f) + 10;
            for (int step = 0; step < maxSteps; step++)
            {
                var to = b - p; float dist = to.magnitude;
                if (dist < 2.5f) break;
                float ta = AngleOf(to);
                // близко или цель сбоку/сзади — дальше прямо к ней (иначе улица закружит вокруг цели)
                if (dist < 22f || Mathf.Abs(Mathf.DeltaAngle(heading, ta)) > 100f)
                {
                    int n = Mathf.CeilToInt(dist / 4f);
                    for (int i = 1; i < n; i++) pts.Add(Vector2.Lerp(p, b, i / (float)n));
                    break;
                }
                if (Mathf.Abs(Mathf.DeltaAngle(ax, ta)) > 58f) ax = NearestAxis(ta);
                float want = ax + Theta(t, p) + Mathf.Clamp(Mathf.DeltaAngle(ax, ta) * 0.7f, -20f, 20f) + Meander(s, seed) * t.wiggle;
                heading = Mathf.MoveTowardsAngle(heading, want, 4.5f);
                p += Dir(heading) * 2f; s += 2f;
                if (step % 2 == 1) pts.Add(p);
            }
            pts.Add(b);
            return pts;
        }

        /// <summary>
        /// Свободная улица: идёт вдоль стороны света axis (с поправкой квартала и вилянием), пока не упрётся
        /// в край поселения, воду, кручу, рельсы или другую улицу (тогда — Т-перекрёсток).
        /// </summary>
        static List<Vector2> Trace(TownCfg t, Vector2 a, float axis, float maxLen, float half, int seed, int from)
        {
            var pts = new List<Vector2> { a };
            var p = a; float heading = axis + Theta(t, a), s = 0;
            float edge = t.R * (0.86f + Hs(seed, 5, 1) * 0.24f);
            int through = -1; float throughUntil = 0; int crossings = 0;
            while (s < maxLen)
            {
                float want = axis + Theta(t, p) + Meander(s, seed) * t.wiggle;
                heading = Mathf.MoveTowardsAngle(heading, want, 4f);
                var q = p + Dir(heading) * 2f;
                if (Mathf.Abs(G(q) - G(p)) > 0.34f)
                {
                    // круче 17 %: улица сворачивает вдоль склона (как в горных деревнях), а если некуда — кончается
                    float bestH = float.NaN, bestD = 999f;
                    foreach (float dh in new[] { 20f, -20f, 40f, -40f, 60f, -60f, 80f, -80f })
                    {
                        float h = heading + dh; var qq = p + Dir(h) * 2f;
                        if (Mathf.Abs(G(qq) - G(p)) > 0.3f) continue;
                        float d = Mathf.Abs(Mathf.DeltaAngle(h, want));
                        if (d < bestD) { bestD = d; bestH = h; }
                    }
                    if (float.IsNaN(bestH) || bestD > 100f) break;
                    heading = bestH; q = p + Dir(heading) * 2f;
                }
                if ((q - t.c).magnitude > edge || Island.CoastDist(q.x, q.y) < 6f) break;
                if (WorldPlan.Wet(q.x, q.y, half + 1.2f) || !DryOfRiver(q, half + 1.2f)) break;
                if (BlockedBySite(q, half + 0.6f)) break;
                s += 2f;
                if (s > 7f)
                {
                    if (PlazaAt(q.x, q.y, out _)) { pts.Add(q); return pts; }
                    float e = StreetEdge(q, 12f, s < throughUntil ? through : from, out _, out int st, out var on);
                    if (e < 0.6f)
                    {
                        // перекрёсток: иногда улица идёт дальше, иначе — Т-образное примыкание
                        if (s > 16f && crossings < 2 && Hs(seed, crossings, 47) < 0.4f && maxLen - s > 20f) { through = st; throughUntil = s + streetHalf[st] * 2f + 6f; crossings++; }
                        else { pts.Add(on); return pts; }
                    }
                    if (Island.RoadDist(q.x, q.y) < half + 1.4f) { pts.Add(q); return pts; } // на дорогу острова
                    // не вплотную вдоль другой улицы: квартал нужен глубиной хотя бы в два дома
                    if (s > 12f)
                    {
                        var fw = Dir(heading); var sideV = new Vector2(fw.y, -fw.x);
                        bool parallel = false;
                        foreach (float sg in new[] { 1f, -1f })
                            if (StreetEdge(q + sideV * sg * (half + 10f), 2f, from, out _, out _, out _) < 0f
                                && StreetEdge(q + fw * 10f, 4f, from, out _, out _, out _) > 2f) parallel = true;
                        if (parallel) break;
                    }
                }
                p = q;
                if (((int)s) % 4 == 0) pts.Add(p);
            }
            if (pts[pts.Count - 1] != p) pts.Add(p);
            return pts;
        }

        /// <summary>Место занято постройкой (кроме мостов — по ним улица и идёт).</summary>
        static bool BlockedBySite(Vector2 q, float pad)
        {
            if (!cells.TryGetValue(Key(Mathf.FloorToInt(q.x / 32f), Mathf.FloorToInt(q.y / 32f)), out var l)) return false;
            foreach (int i in l) { var s = sites[i]; if (s.way || s.r < 1.2f) continue; if (SiteDist(s, q) < pad) return true; }
            return false;
        }

        static float Length(Vector2[] p) { float L = 0; for (int i = 0; i + 1 < p.Length; i++) L += (p[i + 1] - p[i]).magnitude; return L; }

        /// <summary>Точка и касательная на расстоянии s от начала ломаной.</summary>
        static void At(Vector2[] p, float s, out Vector2 q, out Vector2 tan)
        {
            for (int i = 0; i + 1 < p.Length; i++)
            {
                float l = (p[i + 1] - p[i]).magnitude;
                if (s <= l || i + 2 == p.Length)
                {
                    tan = l > 1e-4f ? (p[i + 1] - p[i]) / l : Vector2.up;
                    // касательная — сглаженная по соседям (у изгибов дома не дёргаются)
                    var t0 = i > 0 ? (p[i] - p[i - 1]).normalized : tan; var t1 = i + 2 < p.Length ? (p[i + 2] - p[i + 1]).normalized : tan;
                    float k = l > 1e-4f ? Mathf.Clamp01(s / l) : 0f;
                    tan = (Vector2.Lerp(t0 + tan, tan + t1, k)).normalized;
                    q = p[i] + (p[i + 1] - p[i]) * (l > 1e-4f ? Mathf.Clamp01(s / l) : 0f);
                    return;
                }
                s -= l;
            }
            q = p[0]; tan = Vector2.up;
        }

        /// <summary>Площадь: прямоугольник по «направлению квартала» с неровными углами и одним срезанным углом.</summary>
        static Vector2[] MakePlaza(TownCfg t, Vector2 c)
        {
            float th = Theta(t, c);
            var ux = Dir(90f + th); var uz = Dir(th);
            // неправильный многоугольник из 7–9 вершин по овалу с разбросом углов и радиусов: площадь, которая
            // сложилась сама (прежний четырёхугольник со срезанным углом читался как ровный прямоугольник)
            int n = 7 + (int)(Hs(t.seed, 9, 1) * 3f) % 3;
            float phase = Hs(t.seed, 9, 2) * 6.283f;
            var poly = new List<Vector2>();
            for (int i = 0; i < n; i++)
            {
                float a = phase + (i + (Hs(t.seed, i, 4) - 0.5f) * 0.5f) / n * 6.283f;
                float f = 1.12f * (0.84f + Hs(t.seed, i, 5) * 0.3f);
                poly.Add(c + ux * Mathf.Cos(a) * t.plazaHalf.x * f + uz * Mathf.Sin(a) * t.plazaHalf.y * f);
            }
            // обход — против часовой (в координатах x, z), чтобы нормали рёбер смотрели наружу
            float area = 0;
            for (int i = 0; i < poly.Count; i++) { var a = poly[i]; var b = poly[(i + 1) % poly.Count]; area += a.x * b.y - b.x * a.y; }
            if (area < 0) poly.Reverse();
            return poly.ToArray();
        }

        /// <summary>Выход с площади в сторону dir: точка у края, чуть внутри (улица начинается с площади).</summary>
        static Vector2 PlazaExit(TownCfg t, Vector2 dir)
        {
            var p = t.plazaC;
            for (float d = 0; d < 80f; d += 0.5f) { var q = t.plazaC + dir * d; if (PolyDist(t.plaza, q) > -1f) return q; p = q; }
            return p;
        }

        /// <summary>Мост через реку внутри поселения: где река течёт почти вдоль стороны света, поперёк неё, недалеко от площади.</summary>
        static bool RiverBridge(TownCfg t, List<Vector2> avoid, out Vector2 a, out Vector2 b, out Vector2 n)
        {
            a = b = n = Vector2.zero;
            float best = -1e9f; bool found = false;
            for (float z = t.c.y - t.R * 0.8f; z <= t.c.y + t.R * 0.8f; z += 3f)
            {
                // ось реки на этой широте
                float bx = 0, bd = 1e9f;
                for (float x = t.c.x - t.R; x <= t.c.x + t.R; x += 1.5f) { float d = Island.RiverDist(x, z); if (d < bd) { bd = d; bx = x; } }
                if (bd > 2f) continue;
                var axis = new Vector2(bx, z);
                float half = Island.RiverHalf(z);
                // нормаль — по градиенту расстояния у берега
                var bank = axis + Vector2.right * (half + 3f);
                var g = new Vector2(Island.RiverDist(bank.x + 1f, bank.y) - Island.RiverDist(bank.x - 1f, bank.y), Island.RiverDist(bank.x, bank.y + 1f) - Island.RiverDist(bank.x, bank.y - 1f));
                if (g.sqrMagnitude < 1e-4f) continue;
                var nn = g.normalized;
                float dev = Mathf.Abs(Mathf.DeltaAngle(AngleOf(nn), NearestAxis(AngleOf(nn))));
                if (dev > 14f) continue;
                float len = half * 2f + 7f;
                var pa = axis - nn * len * 0.5f; var pb = axis + nn * len * 0.5f;
                if (WorldPlan.Wet(pa.x, pa.y, 0.5f) || WorldPlan.Wet(pb.x, pb.y, 0.5f)) continue;
                if (Mathf.Abs(G(pa) - G(pb)) > 1.2f) continue;
                bool near = false; foreach (var o in avoid) if ((o - axis).magnitude < 70f) near = true;
                if (near) continue;
                float dp = (axis - t.plazaC).magnitude;
                float score = -Mathf.Abs(dp - 45f) - dev * 2f;
                if (score > best) { best = score; a = pa; b = pb; n = nn; found = true; }
            }
            return found;
        }

        /// <summary>Переходит ли отрезок через реку или ручей.</summary>
        static bool CrossesWater(Vector2 a, Vector2 b)
        {
            float L = (b - a).magnitude;
            for (float d = 0; d <= L; d += 2.5f) { var q = Vector2.Lerp(a, b, d / Mathf.Max(L, 1e-3f)); if (WorldPlan.Wet(q.x, q.y)) return true; }
            return false;
        }

        /// <summary>
        /// Набережные: улицы вдоль реки по обоим берегам (где река течёт почти вдоль стороны света), дома на них
        /// смотрят на воду.
        /// </summary>
        static void Quays(TownCfg t)
        {
            foreach (float side in new[] { -1f, 1f })
            {
                var run = new List<Vector2>();
                for (float z = t.c.y - t.R; z <= t.c.y + t.R + 0.1f; z += 4f)
                {
                    float bx = 0, bd = 1e9f;
                    for (float x = t.c.x - t.R; x <= t.c.x + t.R; x += 1.5f) { float d = Island.RiverDist(x, z); if (d < bd) { bd = d; bx = x; } }
                    bool ok = bd < 2f;
                    Vector2 q = Vector2.zero;
                    if (ok)
                    {
                        float rh = Island.RiverHalf(z);
                        var bank = new Vector2(bx + side * (rh + 3f), z);
                        var g = new Vector2(Island.RiverDist(bank.x + 1f, bank.y) - Island.RiverDist(bank.x - 1f, bank.y), Island.RiverDist(bank.x, bank.y + 1f) - Island.RiverDist(bank.x, bank.y - 1f));
                        ok = g.sqrMagnitude > 1e-4f;
                        if (ok)
                        {
                            var n = g.normalized;
                            float dev = Mathf.Abs(Mathf.DeltaAngle(AngleOf(n), NearestAxis(AngleOf(n))));
                            q = new Vector2(bx, z) + n * (rh + 3.6f + t.mainHalf); // край мостовой — за стенкой набережной (берег до ~rh + 3 м)
                            ok = dev < 26f && (q - t.c).magnitude < t.R * 0.95f && !WorldPlan.Wet(q.x, q.y, t.mainHalf * 0.5f) && Island.CoastDist(q.x, q.y) > 8f;
                        }
                    }
                    if (ok) run.Add(q);
                    if ((!ok || z + 4f > t.c.y + t.R) && run.Count > 0)
                    {
                        if (run.Count >= 7)
                        {
                            var sm = new List<Vector2>();
                            for (int i = 0; i < run.Count; i++) sm.Add((run[Mathf.Max(0, i - 1)] + run[i] * 2f + run[Mathf.Min(run.Count - 1, i + 1)]) * 0.25f);
                            t.mains.Add(AddStreet(sm, t.mainHalf, t.dirt));
                        }
                        run.Clear();
                    }
                }
            }
        }

        /// <summary>Улицы поселения: площадь, мосты, главные улицы к въездам, переулки и проулки.</summary>
        static void PlanStreets(TownCfg t, int bridges)
        {
            t.plaza = MakePlaza(t, t.plazaC);
            AddPlaza(t.plaza, t.cobble, (int)CultureAt(t.plazaC));
            if (bridges > 0) Quays(t);
            // въезды — концы дорог острова у поселения
            var gates = new List<Vector2>();
            foreach (var road in Island.Roads)
                foreach (var end in new[] { road[0], road[road.Length - 1] })
                    if ((end - t.c).magnitude < t.R * 1.35f && (end - t.c).magnitude > 6f)
                    {
                        // соседние концы дорог (в 35 м) — один въезд: иначе к площади тянется «веник» почти одинаковых улиц
                        bool near = false; foreach (var g0 in gates) if ((g0 - end).magnitude < 35f) near = true;
                        if (!near) gates.Add(end);
                    }
            // мосты
            var bridgeEnds = new List<(Vector2 near, Vector2 far, Vector2 n)>();
            var avoid = new List<Vector2>();
            for (int i = 0; i < bridges; i++)
            {
                if (!RiverBridge(t, avoid, out var a, out var b, out var n)) break;
                avoid.Add((a + b) * 0.5f);
                if (CrossesWater(t.plazaC, a)) { var tmp = a; a = b; b = tmp; n = -n; }
                float len = (b - a).magnitude;
                BridgeSite((a + b) * 0.5f, n, len, t.mainHalf * 2f + 0.5f);
                t.mains.Add(AddStreet(new[] { a - n * 2f, b + n * 2f }, t.mainHalf, t.dirt));
                bridgeEnds.Add((a - n * 2f, b + n * 2f, n));
            }
            var usedSides = new HashSet<float>();
            int seed = t.seed * 7;
            // к мостам и въездам на своём берегу — от площади
            var targets = new List<(Vector2 p, Vector2? dir)>();
            foreach (var be in bridgeEnds) targets.Add((be.near, -be.n));
            foreach (var g in gates) if (!CrossesWater(t.plazaC, g)) targets.Add((g, null));
            foreach (var (tp, arrive) in targets)
            {
                var d = tp - t.plazaC;
                // рядом уже идёт главная улица в ту же сторону — въезд примыкает к ней (развилка), а не тянет к площади
                // ещё одну улицу почти по её следу
                Vector2 join = Vector2.zero; float jd = float.MaxValue;
                foreach (int mi in t.mains)
                    foreach (var q in streets[mi])
                    {
                        float dq = (q - tp).magnitude;
                        if (dq < jd && (q - t.plazaC).magnitude > 18f && Vector2.Dot(q - t.plazaC, d) > 0f) { jd = dq; join = q; }
                    }
                if (jd < Mathf.Min(40f, d.magnitude * 0.6f))
                {
                    if (jd > 4f) t.mains.Add(AddStreet(Route(t, join, tp, seed++), t.mainHalf * 0.85f, t.dirt));
                    continue;
                }
                float ax = NearestAxis(AngleOf(d) - Theta(t, t.plazaC));
                usedSides.Add(Mathf.Repeat(ax, 360f));
                var exit = PlazaExit(t, Dir(ax + Theta(t, t.plazaC)));
                var pts = Route(t, exit, tp, seed++);
                t.mains.Add(AddStreet(pts, t.mainHalf, t.dirt));
            }
            // за мостом — к въездам того берега, или просто улица дальше
            foreach (var be in bridgeEnds)
            {
                bool any = false;
                foreach (var g in gates)
                    if (CrossesWater(t.plazaC, g) && !CrossesWater(be.far, g))
                    {
                        var pts = Route(t, be.far, g, seed++, be.n);
                        t.mains.Add(AddStreet(pts, t.mainHalf, t.dirt)); any = true;
                    }
                if (!any)
                {
                    var pts = Trace(t, be.far, NearestAxis(AngleOf(be.n)), t.R * 0.7f, t.mainHalf, seed++, t.mains[t.mains.Count - 1]);
                    if (Length(pts.ToArray()) > 12f) t.mains.Add(AddStreet(pts, t.mainHalf, t.dirt));
                }
            }
            // остальные стороны площади — свободные улицы
            for (int k = 0; k < 4 && usedSides.Count < t.freeExits; k++)
            {
                float ax = Mathf.Repeat(Hs(t.seed, k, 41) < 0.5f ? k * 90f : (3 - k) * 90f, 360f);
                if (usedSides.Contains(ax)) continue;
                usedSides.Add(ax);
                var exit = PlazaExit(t, Dir(ax + Theta(t, t.plazaC)));
                var pts = Trace(t, exit, ax, t.R * (0.55f + Hs(t.seed, k, 42) * 0.35f), t.mainHalf, seed++, -1);
                if (Length(pts.ToArray()) > 12f) t.mains.Add(AddStreet(pts, t.mainHalf, t.dirt));
            }
            // переулки от главных улиц, проулки от переулков
            Branch(t, t.mains, t.sides, t.sideHalf, t.sideEvery, t.sideLen, 1f, ref seed);
            Branch(t, t.sides, t.lanes, t.laneHalf, t.sideEvery * 0.8f, t.sideLen * 0.5f, t.laneChance, ref seed);
        }

        static void Branch(TownCfg t, List<int> from, List<int> to, float half, float every, float len, float chance, ref int seed)
        {
            var parents = new List<int>(from);
            foreach (int si in parents)
            {
                var p = streets[si]; float L = Length(p), ph = streetHalf[si];
                int side = Hs(seed, 1, 43) < 0.5f ? 1 : -1;
                for (float s = 10f + Hs(seed, 2, 43) * every * 0.6f; s < L - 8f; s += every * (0.7f + Hs(seed, (int)s, 44) * 0.6f), side = -side)
                {
                    seed++;
                    if (Hs(seed, 3, 45) > chance) continue;
                    At(p, s, out var q, out var tan);
                    var nrm = new Vector2(tan.y, -tan.x) * side;
                    var start = q + nrm * (ph * 0.7f);
                    if (PlazaAt(start.x, start.y, out _)) continue;
                    // рядом уже есть перекрёсток или напротив — улица: переулок не нужен
                    if (StreetEdge(q + tan * 14f, 3f, si, out _, out _, out _) < 1f || StreetEdge(q - tan * 14f, 3f, si, out _, out _, out _) < 1f) continue;
                    if (StreetEdge(start + nrm * 16f, 3f, si, out _, out _, out _) < 0.5f) continue;
                    float ax = NearestAxis(AngleOf(nrm) - Theta(t, q));
                    var pts = Trace(t, start, ax, len * (0.55f + Hs(seed, 4, 45) * 0.7f), half, seed, si);
                    pts[0] = q; // начало — на оси родительской улицы
                    if (Length(pts.ToArray()) > 11f) to.Add(AddStreet(pts, half, t.dirt));
                }
            }
        }

        // ================= дома вдоль улиц =================

        /// <summary>Поместится ли постройка-прямоугольник: не на улице, не на площади, не в воде, не на путях, не на круче, не налезает.</summary>
        static readonly int[] fitFail = new int[8];
        static int curStreet = -1;

        /// <summary>Ближе всего к краю улицы — какая из 9 точек прямоугольника и насколько.</summary>
        static float MinEdge(Vector2 c, float ex, float ez)
        {
            float m = 9f;
            for (int i = -1; i <= 1; i++)
                for (int k = -1; k <= 1; k++) m = Mathf.Min(m, StreetEdge(c + new Vector2(i * ex, k * ez), 9f, -1, out _, out _, out _));
            return m;
        }
        static bool Fail(int why) { fitFail[why]++; return false; }

        static bool BoxFits(Vector2 c, float ex, float ez, float pad, float maxDrop = 1.8f)
        {
            float lo = 1e9f, hi = -1e9f;
            for (int i = -1; i <= 1; i++)
                for (int k = -1; k <= 1; k++)
                {
                    var q = c + new Vector2(i * ex, k * ez);
                    if (StreetEdge(q, 1f, -1, out _, out int bad, out _) < 0.3f) { return Fail(0); }
                    if (PlazaAt(q.x, q.y, out _)) return Fail(1);
                    if (WorldPlan.Wet(q.x, q.y, 0.8f) || !DryOfRiver(q, 1.5f) || Island.CoastDist(q.x, q.y) < 3f) return Fail(2);
                    if (Island.RoadDist(q.x, q.y) < 2.4f || WorldGraph.RailDist(q.x, q.y) < WorldGraph.RailHalf + 0.6f || NearStation(q, 10f)) return Fail(3);
                    float y = G(q); lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
                }
            if (hi - lo > maxDrop) return Fail(4);
            var me = new Site { p = c, box = new Vector2(ex + pad, ez + pad), r = new Vector2(ex + pad, ez + pad).magnitude };
            int c0x = Mathf.FloorToInt((c.x - me.r) / 32f), c1x = Mathf.FloorToInt((c.x + me.r) / 32f), c0z = Mathf.FloorToInt((c.y - me.r) / 32f), c1z = Mathf.FloorToInt((c.y + me.r) / 32f);
            for (int i = c0x; i <= c1x; i++)
                for (int k = c0z; k <= c1z; k++)
                    if (cells.TryGetValue(Key(i, k), out var l))
                        foreach (int si in l) { var s = sites[si]; if (s.r > 0.3f && SiteOverlap(me, s) > 0.01f) return Fail(5); }
            fitFail[6]++;
            return true;
        }

        /// <summary>Прямоугольник (полуразмеры по осям мира) не задевает ни одной постройки (двор за домом).</summary>
        static bool SitesFree(Vector2 c, Vector2 half)
        {
            var me = new Site { p = c, box = half, r = half.magnitude };
            int c0x = Mathf.FloorToInt((c.x - me.r) / 32f), c1x = Mathf.FloorToInt((c.x + me.r) / 32f), c0z = Mathf.FloorToInt((c.y - me.r) / 32f), c1z = Mathf.FloorToInt((c.y + me.r) / 32f);
            for (int i = c0x; i <= c1x; i++)
                for (int k = c0z; k <= c1z; k++)
                    if (cells.TryGetValue(Key(i, k), out var l))
                        foreach (int si in l) { var s = sites[si]; if (!s.way && s.r > 0.3f && s.kind == "House" && SiteOverlap(me, s) > 0.01f) return Fail(7); }
            return true;
        }

        /// <summary>Жилой дом по сетке: прямоугольник ex × ez (полуразмеры по x и z), дверь — к улице.</summary>
        static void AddGridHome(Vector2 c, float yaw, int seed, HouseKind kind, float ex, float ez)
        {
            float r = Mathf.Sqrt(ex * ex + ez * ez);
            AddPad(c, new Vector2(ex + 0.5f, ez + 0.5f), 1.5f, yaw);
            int cul = (int)CultureAt(c);
            Add("House", c, r, l => l.House(c, yaw, seed, kind, cul), yaw, new Vector2(ex, ez));
            var face = new Vector2(-Mathf.Sin(yaw * Mathf.Deg2Rad), -Mathf.Cos(yaw * Mathf.Deg2Rad));
            float depth = Mathf.Abs(face.x) > 0.5f ? ex : ez;
            AddHomeNode(c, yaw, kind, c + face * (depth + 1f), r);
        }

        /// <summary>
        /// Дома вдоль ломаной (улицы или края площади) с одной стороны: лицом к ней, ровно по сетке; отступ от края
        /// считается по самому выступающему углу, поэтому на изгибе фасады идут ступеньками. В центре — плотно,
        /// к окраине — промежутки, сады и пустыри.
        /// </summary>
        static void Frontage(TownCfg t, Vector2[] line, float half, int side, int seed, bool closed)
        {
            float L = Length(line), s = closed ? 1f : 4f + Hs(seed, side, 7) * 4f;
            int n = 0;
            while (s < L - (closed ? 1f : 3f))
            {
                At(line, s, out var q, out var tan);
                var nrm = new Vector2(tan.y, -tan.x) * side;
                float dc = Mathf.Clamp01((q - t.plazaC).magnitude / t.R);
                int sd = seed * 131 + n++ * 7 + (side > 0 ? 1 : 0);
                if (Hs(sd, 1, 9) < t.emptyOut * dc * dc) { s += 5f + Hs(sd, 2, 9) * 9f; continue; } // сад или пустырь
                var kind = t.kind;
                if (t.kind == HouseKind.Town && dc < 0.55f && Hs(sd, 4, 9) < t.shopNear) kind = HouseKind.Shop;
                else if (Hs(sd, 5, 9) < t.mix) kind = t.kind2;
                HouseSize(kind, sd, out float w, out float d, out _);
                var f = AxisVec(-nrm);
                float yaw = Q90(FaceYaw(f));
                float ex = Mathf.Abs(f.x) > 0.5f ? d * 0.5f : w * 0.5f, ez = Mathf.Abs(f.x) > 0.5f ? w * 0.5f : d * 0.5f;
                float en = ex * Mathf.Abs(nrm.x) + ez * Mathf.Abs(nrm.y), et = ex * Mathf.Abs(tan.x) + ez * Mathf.Abs(tan.y);
                float set = Mathf.Max(0.6f, Mathf.Lerp(t.setIn, t.setOut, dc) * (1f - t.setJit * 0.5f + Hs(sd, 3, 9) * t.setJit));
                var c = Snap(q + tan * et + nrm * (half + set + en));
                // после сетки дом мог задеть улицу — отодвигаем от неё (до трёх раз)
                for (int it = 0; it < 3; it++)
                {
                    float e = MinEdge(c, ex, ez);
                    if (e >= 0.4f) break;
                    c = Snap(c + nrm * (0.45f - e + 0.25f));
                }
                float gap = Mathf.Lerp(t.gapIn, t.gapOut, dc) * (0.4f + Hs(sd, 5, 9) * 1.2f);
                // зазор до соседей: в деревне — широкий проход, в городе — узкий проулок (не меньше ~1,2 м: щель
                // в полметра между стенами выглядит ошибкой); за домом — двор (задними стенами дома не стоят)
                float pad = t.dirt ? 1.6f : 1.25f, yard = t.dirt ? 4f : 2.2f;
                pad = Mathf.Max(pad, 2f * EaveOf((int)CultureAt(c)) + 0.2f); // между свесами крыш — тоже проулок
                var back = c - f * (Mathf.Abs(f.x) > 0.5f ? ex : ez);
                var yardC = back - f * yard * 0.5f;
                var yardH = Mathf.Abs(f.x) > 0.5f ? new Vector2(yard * 0.5f, ez) : new Vector2(ex, yard * 0.5f);
                if (BoxFits(c, ex, ez, pad) && SitesFree(yardC, yardH))
                {
                    AddGridHome(c, yaw, sd, kind, ex, ez);
                    s += 2f * et + gap;
                }
                else s += 1.5f;
            }
        }

        static void HousesAlong(TownCfg t)
        {
            int seed = t.seed * 31;
            // площадь: дома лицом к ней (обход против часовой — снаружи справа)
            var ring = new Vector2[t.plaza.Length + 1];
            for (int i = 0; i < t.plaza.Length; i++) ring[i] = t.plaza[i];
            ring[t.plaza.Length] = t.plaza[0];
            Frontage(t, ring, 0f, 1, seed++, true);
            foreach (var list in new[] { t.mains, t.sides, t.lanes })
                foreach (int si in list)
                {
                    curStreet = si;
                    Frontage(t, streets[si], streetHalf[si], 1, seed++, false);
                    Frontage(t, streets[si], streetHalf[si], -1, seed++, false);
                }
        }

        /// <summary>Фонари вдоль главных улиц и переулков: через ~16 м, по очереди с обеих сторон.</summary>
        static void LampsAlong(TownCfg t)
        {
            int side = 1, n = 0;
            foreach (var list in new[] { t.mains, t.sides })
                foreach (int si in list)
                {
                    var p = streets[si]; float L = Length(p), h = streetHalf[si];
                    for (float s = 6f; s < L - 3f; s += 15f + Hs(si, (int)s, 51) * 4f, side = -side)
                    {
                        At(p, s, out var q, out var tan);
                        var nrm = new Vector2(tan.y, -tan.x) * side;
                        var lp = q + nrm * (h + 0.3f);
                        if (!Land(lp, 3f) || !DryOfRiver(lp, 2f) || Overlaps(lp, 0.4f) || StreetEdge(lp, 1f, -1, out _, out _, out _) < 0.1f || PlazaAt(lp.x, lp.y, out _)) continue;
                        float yaw = FaceYaw(-nrm); n++;
                        Add("StreetLamp", lp, 0.8f, l => l.PStreetLamp(V(lp.x, G(lp), lp.y), yaw));
                    }
                }
        }

        /// <summary>Большая постройка у площади (ратуша, башня): на краю, лицом к площади, где поместится.</summary>
        static bool PlazaBuilding(TownCfg t, float w, float d, int seed, out Vector2 c, out float yaw, int prefEdge = -1)
        {
            c = Vector2.zero; yaw = 0;
            int m = t.plaza.Length;
            for (int tryE = 0; tryE < m; tryE++)
            {
                int e = ((prefEdge >= 0 ? prefEdge : (int)(Hs(seed, 1, 61) * m)) + tryE) % m;
                var a = t.plaza[e]; var b = t.plaza[(e + 1) % m];
                var tan = (b - a).normalized; var nrm = new Vector2(tan.y, -tan.x);
                var f = AxisVec(-nrm);
                float ex = Mathf.Abs(f.x) > 0.5f ? d * 0.5f : w * 0.5f, ez = Mathf.Abs(f.x) > 0.5f ? w * 0.5f : d * 0.5f;
                float en = ex * Mathf.Abs(nrm.x) + ez * Mathf.Abs(nrm.y);
                float L = (b - a).magnitude;
                foreach (float k in new[] { 0.5f, 0.35f, 0.65f, 0.2f, 0.8f })
                {
                    var q = Snap(a + (b - a) * k + nrm * (1.2f + en));
                    if (!BoxFits(q, ex, ez, 0.5f, 2.5f)) continue;
                    c = q; yaw = Q90(FaceYaw(f));
                    return true;
                }
            }
            return false;
        }

        // ================= столица =================

        static void PlanCapital()
        {
            var C = Island.Settlements[0].c;
            Square = Best(C, 45f, 11, p => Land(p, 40f) && DryOfRiver(p, 30f) ? -(p - C).magnitude * 0.3f - Mathf.Abs(G(p) - G(C)) * 4f : -9999f);
            var sq = Square;
            var t = new TownCfg
            {
                name = "Хартбрук", c = C, R = Island.Settlements[0].r * 1.65f, seed = 11, plazaC = sq,
                mainHalf = 3f, sideHalf = 2.1f, laneHalf = 1.45f, plazaHalf = new Vector2(19f, 15f), cobble = true,
                kind = HouseKind.Town, gapIn = 0.25f, gapOut = 4.5f, setIn = 0.7f, setOut = 3.2f, emptyOut = 0.5f,
                sideEvery = 26f, sideLen = 70f, laneChance = 0.75f, freeExits = 5,
            };
            ClearStreets();
            PlanStreets(t, 2);
            // площадь: фонтан, рынок, ратуша, часовая башня, башня воздушных шаров
            Add("Fountain", sq, 4f, l => l.Fountain(sq));
            for (int i = 0; i < 7; i++)
            {
                float a = i * 51.4f + 20f + Hs(i, 3, 3) * 18f;
                var sp = sq + Dir(a) * (9f + Hs(i, 4, 4) * 3.5f);
                float yaw = FaceYaw((sq - sp).normalized) + 180f + (Hs(i, 5, 5) - 0.5f) * 30f; int si = i;
                if (OnWay(sp, 1.8f) || PolyDist(t.plaza, sp) > -2.5f) continue;
                Add("MarketStall", sp, 1.8f, l => l.PMarketStall(V(sp.x, G(sp), sp.y), yaw, si));
            }
            int big = (int)(Hs(t.seed, 7, 7) * t.plaza.Length);
            if (PlazaBuilding(t, 15.5f, 11.5f, 13, out var hall, out float hallYaw, big))
                Add("DomeHall", hall, 9f, l => l.DomeHall(hall, hallYaw), hallYaw, BoxFor(hallYaw, 15.5f, 11.5f));
            if (PlazaBuilding(t, 7.5f, 7.5f, 12, out var tower, out float towerYaw, (big + 2) % t.plaza.Length))
                Add("ClockTower", tower, 5f, l => l.ClockTower(tower, towerYaw), towerYaw, BoxFor(towerYaw, 7.5f, 7.5f));
            if (PlazaBuilding(t, 7f, 7f, 14, out var bt, out _, (big + 1) % t.plaza.Length))
            {
                Add("BalloonTower", bt, 4f, l => l.BalloonTower(bt, false), float.NaN, new Vector2(3.5f, 3.5f));
                Port("Хартбрук", bt);
            }
            Spots["площадь"] = sq;
            Array.Clear(fitFail, 0, fitFail.Length);
            HousesAlong(t);
            Debug.Log($"FoxLife: Хартбрук — улиц {streets.Count}, дома: встали {fitFail[6]}; не встали: улица {fitFail[0]}, площадь {fitFail[1]}, вода {fitFail[2]}, дорога {fitFail[3]}, круча {fitFail[4]}, соседи {fitFail[5]}");
            LampsAlong(t);
        }

        /// <summary>Полуразмеры прямоугольника w × d (ширина по фасаду) при повороте yaw (кратном 90°).</summary>
        static Vector2 BoxFor(float yaw, float w, float d) => Mathf.Abs(Mathf.Sin(yaw * Mathf.Deg2Rad)) > 0.5f ? new Vector2(d * 0.5f, w * 0.5f) : new Vector2(w * 0.5f, d * 0.5f);

        // ================= деревни =================

        /// <summary>Место на окраине поселения у улицы (амбар, мастерская): лицом к улице, по сетке.</summary>
        static bool NearStreetSpot(TownCfg t, float w, float d, int seed, out Vector2 c, out float yaw)
        {
            c = Vector2.zero; yaw = 0; float best = -1e9f; bool ok = false;
            for (int i = 0; i < 160; i++)
            {
                var q = Snap(t.c + Dir(Hs(seed, i, 1) * 360f) * t.R * (0.45f + Hs(seed, i, 2) * 0.6f));
                float e = StreetEdge(q, 30f, -1, out _, out _, out var on);
                if (e < 3f || e > 14f) continue;
                var f = AxisVec(on - q); float y = Q90(FaceYaw(f));
                var box = BoxFor(y, w, d);
                if (!BoxFits(q, box.x, box.y, 1f, 2.2f)) continue;
                float score = -e - Mathf.Abs((q - t.c).magnitude - t.R * 0.75f) * 0.3f;
                if (score > best) { best = score; c = q; yaw = y; ok = true; }
            }
            return ok;
        }

        /// <summary>Деревня: зелёный луг с колодцем, грунтовые улицы к въездам, дома с садами.</summary>
        static TownCfg PlanVillage(int si, HouseKind kind, int seed, float rMul = 1.7f, HouseKind kind2 = HouseKind.Cottage, float mix = 0f)
        {
            var S = Island.Settlements[si];
            var c = Best(S.c, S.r * 0.5f, seed, p => Land(p, 12f) && DryOfRiver(p, 12f) && !Overlaps(p, 8f) ? -(p - S.c).magnitude * 0.2f - Slope(p) * 3f : -9999f, 80);
            var t = new TownCfg
            {
                name = S.name, c = S.c, R = S.r * rMul, seed = seed, plazaC = c,
                mainHalf = 1.9f, sideHalf = 1.45f, laneHalf = 1.15f, dirt = true, plazaHalf = new Vector2(8.5f, 6.5f), cobble = false,
                kind = kind, gapIn = 2.5f, gapOut = 7f, setIn = 1.8f, setOut = 4.5f, emptyOut = 0.35f, wiggle = 2.2f, setJit = 1.5f, kind2 = kind2, mix = mix,
                sideEvery = 24f, sideLen = 46f, laneChance = 0.55f, freeExits = 3 + (int)(Hs(seed, 1, 1) * 2f), lamps = false,
            };
            PlanStreets(t, 0);
            var wp = c + Dir(Hs(seed, 2, 2) * 360f) * (2f + Hs(seed, 2, 3) * 2.5f); // колодец — не точно посередине
            Add("Well", wp, 1.6f, l => l.PWell(V(wp.x, G(wp), wp.y), Hs(seed, 3, 3) * 360f));
            HousesAlong(t);
            return t;
        }
    }
}

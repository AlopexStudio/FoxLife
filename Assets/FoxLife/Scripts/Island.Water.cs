using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Реки и ручьи острова. Каждый начинается у родника и течёт вниз по склонам: русло ищется по карте высот
    /// (подъёмы очень дороги — вода выбирает лощины), до озера, моря или другой воды. Уровень воды вдоль русла
    /// только опускается: на крутых местах — перекаты и водопады. Выше уровня моря вода — лентой поверх русла
    /// (VoxelTerrain.BuildBrooks), у моря — обычная вода. Русло врезано неглубоко, долина вокруг — пологая.
    /// Нижнее течение реки Мистмир (из озера через Хартбрук в гавань) — на уровне моря, по своей линии River.
    /// </summary>
    public static partial class Island
    {
        public class Waterway
        {
            public string name, mouth;
            public Vector2[] p;
            public float[] surf;      // уровень воды в каждой точке
            public float half0, half1, depth;
            public bool spring;       // начинается у родника (а не из другой воды)
            public float length;
            public float HalfAt(float t) => Mathf.Lerp(half0, half1, Mathf.Clamp01(t / Mathf.Max(1f, length)));
        }

        // имя, исток, куда течёт (0 — в точку, 1 — в озеро, 2 — в море), ширина у истока и устья, глубина, родник, устье
        static readonly (string name, Vector2 src, Vector2 dst, int goal, float h0, float h1, float depth, bool spring, string mouth)[] WayDefs =
        {
            ("Река Мистмир (верховье)", M(0.555f, 0.12f), LakeC, 1, 1.8f, 3.5f, 0.9f, true, "озеро Мистмир"),
            ("Западный горный ручей", M(0.42f, 0.15f), LakeC, 1, 1.2f, 2f, 0.6f, true, "озеро Мистмир"),
            ("Восточный горный ручей", M(0.645f, 0.155f), LakeC, 1, 1.2f, 2f, 0.6f, true, "озеро Мистмир"),
            ("Ручей Старолесья", M(0.73f, 0.27f), M(0.965f, 0.255f), 2, 1.3f, 2.4f, 0.6f, true, "море у Старолесья"),
            // ручей Цветущих холмов — с северного склона гряды над долиной к северному морю (раньше он шёл на юг, в долину,
            // и вода «взбиралась» на гряду: долина за грядой выше северной низины)
            ("Ручей Цветущих холмов", new Vector2(-38f, 160f), new Vector2(-60f, 300f), 2, 1.0f, 1.6f, 0.6f, true, "северное море"),
            ("Лисий ручей (низовье)", new Vector2(-58f, -98f), new Vector2(-410f, -186f), 2, 1.6f, 2.6f, 0.6f, false, "западное море"),
        };

        static List<Waterway> ways;
        static SegGrid wgrid;
        static bool waysBuilding;

        public static List<Waterway> Waterways { get { EnsureWays(); return ways; } }

        static void EnsureWays()
        {
            if (ways != null || waysBuilding) return;
            waysBuilding = true;
            var list = new List<Waterway>();
            try
            {
                if (WorldFile.Loaded) WorldFile.LoadWays(list); // русла — из карты мира
                else foreach (var d in WayDefs)
                {
                    var def = d;
                    var dst = def.dst;
                    Routes.CostFn cost = (i0, k0, i1, k1, len) =>
                    {
                        float x1 = Routes.X(i1), z1 = Routes.Z(k1);
                        float h0 = NatForWater(Routes.X(i0), Routes.Z(k0)), h1 = NatForWater(x1, z1);
                        if (def.goal != 2 && CoastDist(x1, z1) < 4f) return float.PositiveInfinity; // в море не уходим, если течём в озеро
                        float rise = h1 - h0;
                        return len + Mathf.Max(0f, rise) * 80f + Mathf.Max(0f, h1) * 0.05f * len;
                    };
                    System.Func<int, int, bool> goal = null;
                    if (def.goal == 1) goal = (i, k) => LakeDist(Routes.X(i), Routes.Z(k)) < 1.0f;
                    else if (def.goal == 2) goal = (i, k) => CoastDist(Routes.X(i), Routes.Z(k)) < -3f;
                    var path = Routes.Find(def.src, dst, cost, 260f, goal);
                    if (path == null) { Debug.LogWarning("FoxLife: русло не найдено: " + def.name); continue; }
                    // русло петляет излучинами вокруг оси долины (по линейке реки не текут): на равнине — широкие петли,
                    // на круче — неровно, почти прямо; петли не выходят из своей долины и не уводят в море раньше устья
                    var ax = new Axis(path);
                    float wlen = ax.L;
                    System.Func<float, float> wHalf = u => Mathf.Lerp(def.h0, def.h1, Mathf.Clamp01(u / Mathf.Max(1f, wlen)));
                    var pts = Meander(ax, 1.5f, def.name.Length * 31 + (int)def.src.x,
                        u => Mathf.Clamp(wHalf(u) * 2f * 11f, 16f, 90f) * Mathf.Lerp(1f, 0.6f, Mathf.InverseLerp(0.02f, 0.09f, AxisSlope(ax, u, NatForWater))),
                        u => OmegaForSlope(AxisSlope(ax, u, NatForWater), def.spring ? 1.05f : 1.25f),
                        (u, side) => RoomAt(ax, u, side, NatForWater, 1.6f, 40f),
                        q => (def.goal == 2 || CoastDist(q.x, q.y) > 4f) && (def.goal != 1 || LakeDist(q.x, q.y) > 1.02f || (q - path[path.Count - 1]).magnitude < 25f)
                             && AwayFromSettlements(q));
                    var w = new Waterway { name = def.name, mouth = def.mouth, p = pts, half0 = def.h0, half1 = def.h1, depth = def.depth, spring = def.spring };
                    int n = pts.Length;
                    w.surf = new float[n];
                    var acc = new float[n];
                    for (int i = 1; i < n; i++) acc[i] = acc[i - 1] + (pts[i] - pts[i - 1]).magnitude;
                    w.length = acc[n - 1];
                    bool seaLevel = !def.spring;
                    for (int i = 0; i < n; i++)
                    {
                        float nat = NatForWater(pts[i].x, pts[i].y) - 0.35f;
                        float s = seaLevel ? WaterLevel : Mathf.Max(WaterLevel, nat);
                        if (i > 0) s = Mathf.Min(s, w.surf[i - 1]); // вода не течёт в гору
                        w.surf[i] = s;
                    }
                    // к устью (озеро, море) — плавно опускаемся к уровню моря
                    // (только на последних метрах: прежнее «не круче 6 % от самого устья» опускало воду у родника на десятки
                    // метров ниже склона, и русло прорезало вокруг родника огромный амфитеатр)
                    if (def.goal != 0)
                        for (int i = 0; i < n; i++) { float tail = w.length - acc[i]; if (tail < 40f) w.surf[i] = Mathf.Min(w.surf[i], WaterLevel + tail * 0.08f); }
                    // (уровень держим по земле: «плёсы», поднятые над ней, висели пластинами над склоном — вода «текла вверх»)
                    // родник — там, где вода выходит к земле: если путь от задуманного истока сначала идёт в горку (уровень
                    // воды уже ниже земли на метры), русло там было бы сухой канавой — исток сдвигаем ниже по течению
                    if (def.spring)
                    {
                        int cut = 0;
                        for (int i = 0; i < n * 2 / 5; i++) if (NatForWater(pts[i].x, pts[i].y) - 0.35f - w.surf[i] > 1.8f) cut = i + 1;
                        if (cut > 0 && n - cut > 20)
                        {
                            var np = new Vector2[n - cut]; var ns = new float[n - cut];
                            System.Array.Copy(pts, cut, np, 0, n - cut); System.Array.Copy(w.surf, cut, ns, 0, n - cut);
                            w.p = np; w.surf = ns; w.length -= acc[cut];
                            Debug.Log($"FoxLife: реки: исток «{def.name}» сдвинут на {acc[cut]:0} м вниз (выше русло было бы сухим)");
                        }
                    }
                    list.Add(w);
                }
            }
            catch (System.Exception e) { Debug.LogWarning("FoxLife: реки: " + e); }
            ways = list;
            wgrid = new SegGrid(66f);
            for (int i = 0; i < ways.Count; i++) wgrid.AddLine(ways[i].p, ways[i].surf, i);
            waysBuilding = false;
        }

        /// <summary>Петля ручья не подходит к поселению: его русло с откосами подрезало бы улицы.</summary>
        static bool AwayFromSettlements(Vector2 q)
        {
            foreach (var S in Settlements) if ((q - S.c).magnitude < S.r * 1.6f + 12f) return false;
            return true;
        }

        public const float WaterLevel = -0.25f;

        /// <summary>Земля без рек и дорог: карта острова, у долины — вперемешку с её рельефом (как в Island.Height).</summary>
        static float NatForWater(float x, float z)
        {
            float w = ValleyWeight(x, z), m = MapHeight(x, z);
            return w > 0.001f ? Mathf.Lerp(m, Town.ValleyHeight(x, z), w) : m;
        }

        /// <summary>Ближайшая река или ручей (кроме нижней реки и ручья долины): расстояние до оси, ширина, уровень воды, дно.</summary>
        public static float WaterNear(float x, float z, out float half, out float surf, out float bed) => WaterNear(x, z, out half, out surf, out bed, out _);

        /// <summary>То же и место на русле: t — метров от истока.</summary>
        public static float WaterNear(float x, float z, out float half, out float surf, out float bed, out float t)
        {
            half = 0; surf = 0; bed = 0; t = 0;
            EnsureWays();
            if (wgrid == null) return 999f;
            float d = wgrid.Nearest(x, z, out surf, out t, out int tag);
            if (tag < 0) return 999f;
            var w = ways[tag];
            half = w.HalfAt(t); bed = surf - w.depth;
            return d;
        }

        public static float WaterNear(float x, float z, out float half) => WaterNear(x, z, out half, out _, out _);

        /// <summary>Ближайший ручей: расстояние и высота дна там.</summary>
        public static float StreamBed(float x, float z, out float bed) => WaterNear(x, z, out _, out _, out bed);

        public static float StreamDist(float x, float z) => WaterNear(x, z, out _, out _, out _);

        /// <summary>
        /// Русло там, где земля — по правилам долины (её край, низовье Лисьего ручья): узкая ложбина с дном на своём
        /// уровне. Без неё низовье первые 60 м шло по сухой траве — ручей долины не доходил до реки.
        /// </summary>
        static float Channel(float x, float z, float h)
        {
            if (WorldFile.Loaded || waysBuilding) return h;
            float d = WaterNear(x, z, out float half, out float surf, out float bed);
            if (d > half + 9f) return h;
            float e = Mathf.Max(0f, d - half);
            float bank = bed + Smooth(0f, 2.5f, e) * 0.9f + e * 0.35f;
            return Mathf.Lerp(Mathf.Min(h, bank), h, Smooth(half + 5f, half + 9f, d));
        }

        /// <summary>Русло: дно на своём уровне, пологая долина по сторонам (только опускаем землю).</summary>
        static float CarveWater(float x, float z, float h)
        {
            float d = WaterNear(x, z, out float half, out float surf, out float bed, out float t);
            if (d > 64f) return h;
            float e = Mathf.Max(0f, d - half);
            // долина растёт вниз по течению: у родника — неглубокая ложбинка (вода только вышла из склона), через
            // сотню-другую метров — настоящая долина. Иначе вокруг родника вырезался полукруглый амфитеатр
            // с отвесной стеной за спиной — ни одна речка так не начинается
            float grow = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 180f));
            float reach = Mathf.Lerp(14f, 64f, grow);
            if (d > reach) return h;
            // берег держит воду: где земля сбоку ниже уровня (русло вдоль склона, ложбинка поперёк), — невысокий вал
            // до уровня воды, иначе лента воды висела краем над низким берегом
            if (surf > WaterLevel + 0.08f && e < 4f && h < surf + 0.2f) h = Mathf.Lerp(surf + 0.2f, h, Smooth(1.2f, 4f, e));
            float bank = bed + Smooth(0f, 2.5f, e) * 0.9f + e * Mathf.Lerp(0.25f, 0.1f, grow) + e * e * Mathf.Lerp(0.03f, 0.012f, grow);
            // у истока ручей ещё не успел врезаться: глубина вырезки ограничена (не щель с отвесными стенами),
            // вниз по течению — всё глубже (настоящая долина)
            float carved = Mathf.Max(Mathf.Min(h, bank), h - Mathf.Lerp(3.2f, 40f, grow));
            return Mathf.Lerp(carved, h, Smooth(reach * 0.7f, reach, d));
        }
    }
}

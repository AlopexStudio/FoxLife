using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>Зоны острова (по карте «FoxLife Island»).</summary>
    public enum Zone { Sea, Coast, Meadow, Valley, Capital, Blossom, Fields, Mosslight, Elderwood, Frostpeak, Lake, Cape, Sunshell, Crystal, Highlands, Birchwood }

    /// <summary>
    /// Остров FoxLife: открытый бесшовный мир 2,5 × 1,6 км. Берег — контур с карты с волнистым шумом, вокруг море.
    /// Существующая Лисья Долина стоит на своих координатах (западнее центра) и плавно переходит в остров.
    /// Зоны: столица Хартбрук у гавани, Цветущие холмы (СЗ), Золотые поля (ЮЗ), Мшистый лес (В), Старолесье (СВ),
    /// Морозные пики (С), озеро Мистмир (центр-север), мыс Маяка (В), Солнечный берег (ЮВ), Хрустальная лощина (ЮЗ).
    /// Река течёт с гор через озеро в гавань столицы.
    /// Здесь только форма земли и вид поверхности — постройки, растения и транспорт добавляются поверх.
    /// </summary>
    public static partial class Island
    {
        // границы мира (совпадают с Town.MinX/MinZ/W/H)
        public const int X0 = -416, Z0 = -568, W = 1600, H = 1024; // 1,6 × 1,0 км: долина на прежнем месте карты
        public const float X1 = X0 + W, Z1 = Z0 + H;
        public const float SnowLine = 42f;
        public const float SeaFloor = -1.9f;

        /// <summary>Точка карты: u — слева направо (0..1), v — сверху вниз (0..1) → мировые x, z.</summary>
        public static Vector2 M(float u, float v) => new Vector2(X0 + u * W, Z1 - v * H);

        // контур острова (по часовой стрелке, как на карте)
        static readonly Vector2[] Coast =
        {
            M(0.02f, 0.50f), M(0.03f, 0.40f), M(0.08f, 0.29f), M(0.16f, 0.22f), M(0.27f, 0.17f), M(0.36f, 0.12f), M(0.45f, 0.08f),
            M(0.55f, 0.05f), M(0.66f, 0.07f), M(0.74f, 0.07f), M(0.85f, 0.11f), M(0.92f, 0.21f), M(0.95f, 0.33f), M(0.975f, 0.45f),
            M(0.955f, 0.56f), M(0.97f, 0.66f), M(0.955f, 0.78f), M(0.89f, 0.88f), M(0.79f, 0.905f), M(0.69f, 0.875f), M(0.63f, 0.83f),
            M(0.595f, 0.77f), M(0.555f, 0.765f), M(0.52f, 0.81f), M(0.48f, 0.885f), M(0.40f, 0.935f), M(0.30f, 0.945f), M(0.20f, 0.92f),
            M(0.12f, 0.86f), M(0.05f, 0.76f), M(0.025f, 0.62f),
        };

        // центры зон (по карте)
        public static readonly Vector2 CapitalC = M(0.52f, 0.57f), BayC = M(0.575f, 0.80f), ValleyC = new Vector2(20f, -4f);
        public static readonly Vector2 BlossomC = M(0.24f, 0.27f), FieldsC = M(0.15f, 0.66f), MossC = M(0.82f, 0.41f), ElderC = M(0.77f, 0.20f);
        public static readonly Vector2 FrostC = M(0.54f, 0.12f), LakeC = M(0.52f, 0.31f), CapeC = M(0.935f, 0.47f), SunC = M(0.82f, 0.80f), CrystalC = M(0.30f, 0.76f);
        static readonly Vector2 LakeR = new Vector2(112f, 67f);

        // хребет Морозных пиков и русло реки
        static readonly Vector2[] Ridge = { M(0.34f, 0.15f), M(0.42f, 0.13f), M(0.50f, 0.10f), M(0.57f, 0.10f), M(0.64f, 0.13f), M(0.69f, 0.17f) };
        // нижнее течение реки Мистмир: из озера через Хартбрук в гавань (на уровне моря); верховье — в Island.Water.cs.
        // Здесь — только ось речной долины; само русло петляет вокруг неё излучинами (River, Island.Meander.cs)
        static readonly Vector2[] RiverAxisPts = { LakeC, M(0.52f, 0.37f), M(0.525f, 0.44f), M(0.515f, 0.51f),
            M(0.525f, 0.58f), M(0.55f, 0.66f), M(0.565f, 0.72f), M(0.575f, 0.79f) };
        public const string LowerRiverName = "Река Мистмир (нижнее течение)";
        static Vector2[] riverPts; static SegGrid riverGrid;

        /// <summary>Русло нижней реки (точки через 2 м): из карты мира или излучинами вокруг оси долины.</summary>
        public static Vector2[] River { get { EnsureRiver(); return riverPts; } }

        static void EnsureRiver()
        {
            if (riverPts != null) return;
            Vector2[] pts = null;
            if (WorldFile.Loaded && WorldFile.Data.rivers != null)
                foreach (var r in WorldFile.Data.rivers)
                    if (r.name == LowerRiverName && r.p != null && r.p.Length >= 8)
                    {
                        pts = new Vector2[r.p.Length / 2];
                        for (int i = 0; i < pts.Length; i++) pts[i] = new Vector2(r.p[i * 2], r.p[i * 2 + 1]);
                    }
            if (pts == null)
            {
                // равнина у озера — широкие петли, сквозь столицу — спокойные изгибы (набережные), к гавани — шире
                var ax = new Axis(RiverAxisPts);
                var lakeOut = RiverAxisPts[1]; var mouth = RiverAxisPts[RiverAxisPts.Length - 1];
                pts = Meander(ax, 2f, 7171,
                    u => Mathf.Clamp(RiverHalf(ax.At(u).y) * 2f * 11f, 60f, 140f),
                    u =>
                    {
                        var q = ax.At(u);
                        float town = 1f - Smooth(70f, 130f, (q - CapitalC).magnitude);
                        return Mathf.Lerp(0.95f, 0.5f, town) * Smooth(0f, 30f, (q - lakeOut).magnitude);
                    },
                    null,
                    q => CoastDist(q.x, q.y) > 8f || (q - mouth).magnitude < 70f);
            }
            riverPts = pts;
            var coarse = new List<Vector2>();
            for (int i = 0; i < pts.Length; i += 2) coarse.Add(pts[i]);
            if ((coarse[coarse.Count - 1] - pts[pts.Length - 1]).sqrMagnitude > 0.01f) coarse.Add(pts[pts.Length - 1]);
            var g = new SegGrid(172f);
            g.AddLine(coarse, null, 0);
            riverGrid = g;
        }
        // островки на озере (x, z, радиус)
        public static readonly Vector3[] Islets = { new Vector3(LakeC.x - 26f, LakeC.y + 8f, 10f), new Vector3(LakeC.x + 35f, LakeC.y - 12f, 15f), new Vector3(LakeC.x - 61f, LakeC.y - 16f, 6.5f) };

        // долина: прямоугольник, где рельеф — прежний (Town.Natural и всё, что на нём)
        const float VX0 = -96f, VZ0 = -84f, VX1 = 136f, VZ1 = 76f, VBlend = 120f; // широкий переход: край долины без крутых склонов

        static float Smooth(float a, float b, float t) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a, b, t));

        static float SegDist(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float k = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            return (a + ab * k - p).magnitude;
        }

        /// <summary>Расстояние до ломаной и место на ней: t — доля длины от начала (0) до конца (1).</summary>
        public static float LineDistT(Vector2[] line, Vector2 p, out float t)
        {
            float d = float.MaxValue, best = 0, total = 0, run = 0;
            for (int i = 0; i + 1 < line.Length; i++) total += (line[i + 1] - line[i]).magnitude;
            for (int i = 0; i + 1 < line.Length; i++)
            {
                var a = line[i]; var ab = line[i + 1] - a;
                float len = ab.magnitude;
                float k = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                float dd = (a + ab * k - p).magnitude;
                if (dd < d) { d = dd; best = run + k * len; }
                run += len;
            }
            t = total > 0 ? best / total : 0;
            return d;
        }

        static float LineDist(Vector2[] line, Vector2 p)
        {
            float d = float.MaxValue;
            for (int i = 0; i + 1 < line.Length; i++) d = Mathf.Min(d, SegDist(p, line[i], line[i + 1]));
            return d;
        }

        /// <summary>Расстояние до берега: внутри острова — положительное, в море — отрицательное (с волнистым шумом).</summary>
        public static float CoastDist(float x, float z)
        {
            var p = new Vector2(x, z);
            float d = float.MaxValue;
            bool inside = false;
            for (int i = 0, j = Coast.Length - 1; i < Coast.Length; j = i++)
            {
                var a = Coast[i]; var b = Coast[j];
                if ((a.y > z) != (b.y > z) && x < (b.x - a.x) * (z - a.y) / (b.y - a.y) + a.x) inside = !inside;
                d = Mathf.Min(d, SegDist(p, a, b));
            }
            // бухты и мысы (крупно, ~300 м), заливчики (~110 м) и мелкая неровность — берег не эллипс
            float wobble = (Mathf.PerlinNoise(x * 0.0035f + 71f, z * 0.0035f - 23f) - 0.5f) * 110f
                + (Mathf.PerlinNoise(x * 0.009f + 11f, z * 0.009f + 3f) - 0.5f) * 45f + (Mathf.PerlinNoise(x * 0.035f + 5f, z * 0.035f + 9f) - 0.5f) * 10f;
            return (inside ? d : -d) + wobble;
        }

        /// <summary>Вес долины: 1 — внутри прежней долины, 0 — дальше полосы перехода.</summary>
        public static float ValleyWeight(float x, float z)
        {
            // долина — не прямоугольник: скруглённые углы (радиус 45 м), край гуляет волнами двух размеров,
            // переход к острову — широкий и пологий (без «чаши» с откосом по старой границе)
            // (внутри прежнего прямоугольника — участки игры, там вес ровно 1: дома стоят на своей высоте)
            const float R = 45f;
            float ex = Mathf.Max(VX0 - x, 0, x - VX1), ez = Mathf.Max(VZ0 - z, 0, z - VZ1);
            float d0 = Mathf.Sqrt(ex * ex + ez * ez);
            if (d0 <= 0f) return 1f;
            float dx = Mathf.Max(VX0 + R - x, 0, x - (VX1 - R)), dz = Mathf.Max(VZ0 + R - z, 0, z - (VZ1 - R));
            float dr = Mathf.Sqrt(dx * dx + dz * dz) - R;
            float d = Mathf.Lerp(d0, dr, Smooth(0f, 25f, d0));
            d += ((Mathf.PerlinNoise(x * 0.012f + 3f, z * 0.012f + 17f) - 0.5f) * 50f + (Mathf.PerlinNoise(x * 0.04f + 9f, z * 0.04f + 1f) - 0.5f) * 14f) * Smooth(0f, 30f, d0);
            if (d <= 0f) return 1f;
            float w = 1f - Smooth(0, VBlend, d);
            // площадки соседних поселений (Вишнёвый Хутор, Пшеничная Горка) долина не перекраивает
            for (int i = 0; i < Settlements.Length && w > 0f; i++)
            {
                float sd = (new Vector2(x, z) - Settlements[i].c).magnitude;
                if (sd < Settlements[i].r * 2.2f) w *= Smooth(Settlements[i].r * 1.2f, Settlements[i].r * 2.2f, sd);
            }
            return w;
        }

        static float Blob(Vector2 c, float r, float x, float z, float noise = 0.25f)
        {
            float d = new Vector2(x - c.x, z - c.y).magnitude / r;
            d += (Mathf.PerlinNoise(x * 0.0156f + c.x * 0.001f, z * 0.0156f) - 0.5f) * noise * 2f;
            return 1f - Smooth(0.6f, 1.05f, d);
        }

        // ================= шум: фрактал, хребты, искривление =================

        /// <summary>Фрактальный шум 0..1 (несколько октав Перлина).</summary>
        public static float Fbm(float x, float z, int oct, float freq)
        {
            float a = 0.5f, s = 0, n = 0;
            for (int i = 0; i < oct; i++)
            {
                s += a * Mathf.PerlinNoise(x * freq + i * 17.31f + 3.7f, z * freq + i * 9.13f + 1.9f);
                n += a; a *= 0.5f; freq *= 2.03f;
            }
            return s / n;
        }

        /// <summary>Хребтовый шум 0..1: острые гребни там, где обычный шум проходит середину.</summary>
        static float Ridged(float x, float z, int oct, float freq)
        {
            float a = 0.5f, s = 0, n = 0, w = 1f;
            for (int i = 0; i < oct; i++)
            {
                float r = 1f - Mathf.Abs(Mathf.PerlinNoise(x * freq + i * 31.7f, z * freq + i * 7.3f) * 2f - 1f);
                r *= r * w;
                w = Mathf.Clamp01(r * 1.6f);
                s += a * r; n += a; a *= 0.5f; freq *= 2.1f;
            }
            return s / n;
        }

        /// <summary>Искривлённые координаты: формы получаются живыми, без кругов и прямых.</summary>
        static Vector2 Warp(float x, float z, float amp = 70f)
            => new Vector2(x + (Fbm(x, z, 2, 0.0055f) - 0.5f) * amp, z + (Fbm(x + 517f, z - 311f, 2, 0.0055f) - 0.5f) * amp);

        // ================= вода: озеро, река, ручьи =================

        /// <summary>
        /// Озеро: 1 — берег, меньше — вода. Не эллипс: берег из нескольких гармоник (заливы и мысы разной величины),
        /// поверх — бухты там, где впадают ручьи и вытекает река (вода размывает берег), и мелкая неровность.
        /// </summary>
        public static float LakeDist(float x, float z)
        {
            var w = Warp(x, z, 14f);
            var v = new Vector2((w.x - LakeC.x) / LakeR.x, (w.y - LakeC.y) / LakeR.y);
            float r = v.magnitude;
            if (r > 2.2f) return r;
            float a = Mathf.Atan2(v.y, v.x);
            float shape = 1f + 0.085f * Mathf.Sin(2f * a + 0.7f) + 0.07f * Mathf.Sin(3f * a + 2.1f) + 0.055f * Mathf.Sin(5f * a + 4.4f)
                + 0.035f * Mathf.Sin(7f * a + 1.3f) + 0.022f * Mathf.Sin(11f * a + 5.2f);
            foreach (var b in LakeBays)
            {
                float da = Mathf.DeltaAngle(a * Mathf.Rad2Deg, b.x) / b.y;
                shape += b.z * Mathf.Exp(-da * da);
            }
            return r / shape;
        }

        // бухты озера (угол на эллипсе в градусах, ширина в градусах, глубина): у устьев трёх горных ручьёв,
        // у истока нижней реки (юг) и тихий залив на западе
        static readonly Vector3[] LakeBays = { new Vector3(80f, 9f, 0.15f), new Vector3(120f, 8f, 0.12f), new Vector3(50f, 9f, 0.11f),
            new Vector3(-90f, 7f, 0.14f), new Vector3(197f, 14f, 0.13f), new Vector3(-150f, 11f, -0.07f) };

        static readonly Vector2 RiverBoxMin = M(0.38f, 0.02f), RiverBoxMax = M(0.71f, 0.9f); // с запасом: долина реки широкая

        /// <summary>Расстояние до оси русла нижней реки (с излучинами).</summary>
        public static float RiverDist(float x, float z)
        {
            if (x < RiverBoxMin.x || x > RiverBoxMax.x) return float.MaxValue;
            EnsureRiver();
            float d = riverGrid.Nearest(x, z);
            return d >= 999f ? float.MaxValue : d;
        }

        /// <summary>Дно нижней реки — под водой.</summary>
        public static float RiverBed(float x, float z) => -1f;

        /// <summary>Ширина реки (половина): в горах узкая, к гавани — шире, у устья — эстуарий.</summary>
        public static float RiverHalf(float z) => Mathf.Lerp(3f, 7f, Mathf.InverseLerp(M(0, 0.2f).y, M(0, 0.78f).y, z));


        // ================= поселения и дороги =================

        /// <summary>Поселения: центр, радиус ровной площадки.</summary>
        public static readonly (string name, Vector2 c, float r)[] Settlements =
        {
            ("Хартбрук", M(0.505f, 0.565f), 86f),
            ("Пшеничная Горка", M(0.165f, 0.625f), 34f),
            ("Вишнёвый Хутор", M(0.205f, 0.29f), 30f),
            ("Морозный Приют", M(0.485f, 0.19f), 28f),
            ("Деревня на Сваях", M(0.905f, 0.545f), 30f),
            ("Ракушечный Причал", M(0.80f, 0.845f), 26f),
            ("Корни", M(0.765f, 0.215f), 34f),
        };

        static float[] settleH;

        static float SettleH(int i)
        {
            if (settleH == null)
            {
                settleH = new float[Settlements.Length];
                for (int k = 0; k < Settlements.Length; k++) settleH[k] = float.NaN;
            }
            if (float.IsNaN(settleH[i]))
            {
                settleH[i] = 0; // защита от повторного входа
                var c = Settlements[i].c;
                float sum = 0; int n = 0;
                for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++) { sum += RawHeight(c.x + dx * 14f, c.y + dz * 14f); n++; }
                settleH[i] = Mathf.Max(1.2f, Mathf.Round(sum / n * 4f) / 4f);
                if (i == 0) settleH[i] = Mathf.Min(settleH[i], 2.75f); // столица у гавани — низко: набережные, а не каньон
            }
            return settleH[i];
        }


        // ================= поля: лоскутное одеяло =================

        /// <summary>Поле в точке: номер (по нему культура) и расстояние до межи. Ячейки Вороного в искривлённых координатах.</summary>
        public static int FieldCell(float x, float z, out float border) => FieldCell(x, z, out border, out _);

        /// <summary>То же и середина поля (примерно, в мировых координатах).</summary>
        public static int FieldCell(float x, float z, out float border, out Vector2 site)
        {
            site = default;
            // поля разного размера и вытянутые (полосами вдоль склона, как пашут), а не одинаковые выпуклые клетки:
            // координаты повёрнуты по медленно меняющемуся направлению и растянуты вдоль него
            var w0 = Warp(x, z, 22f);
            float ang = Fbm(x + 41f, z - 13f, 2, 0.004f) * 6.283f, scale = 0.75f + Fbm(x - 77f, z + 29f, 2, 0.006f) * 0.6f;
            float ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
            var w = new Vector2((w0.x * ca + w0.y * sa) / (1.6f * scale), (-w0.x * sa + w0.y * ca) / (0.85f * scale));
            const float cell = 22f;
            int cx = Mathf.FloorToInt(w.x / cell), cz = Mathf.FloorToInt(w.y / cell);
            float d1 = float.MaxValue, d2 = float.MaxValue; int id = 0;
            for (int i = -1; i <= 1; i++)
                for (int k = -1; k <= 1; k++)
                {
                    int gx = cx + i, gz = cz + k;
                    var c = new Vector2((gx + 0.15f + VoxelTerrain.Hash(gx, 3, gz) * 0.7f) * cell, (gz + 0.15f + VoxelTerrain.Hash(gx, 4, gz) * 0.7f) * cell);
                    float d = (w - c).magnitude;
                    if (d < d1) { d2 = d1; d1 = d; id = gx * 7919 + gz; site = c; } else if (d < d2) d2 = d;
                }
            border = (d2 - d1) * 0.5f * 0.85f * scale; // в метрах (по узкой стороне растяжения)
            { float u = site.x * 1.6f * scale, v = site.y * 0.85f * scale; site = new Vector2(u * ca - v * sa, u * sa + v * ca); } // середина поля — обратно в мир
            return id;
        }

        static readonly Dictionary<int, Vector3> fieldInfo = new Dictionary<int, Vector3>();

        /// <summary>
        /// Поле целиком: средний уклон (м/м) и направление склона (x, z — вниз по склону, нормировано). Решение
        /// «пашня или луг» и направление борозд — для всего поля сразу, а не по столбикам: иначе на холме поле
        /// рвалось клочьями там, где уклон чуть больше порога.
        /// </summary>
        public static Vector3 FieldInfo(int id, Vector2 site)
        {
            lock (fieldInfo) if (fieldInfo.TryGetValue(id, out var fi)) return fi;
            float sum = 0, gxs = 0, gzs = 0; int n = 0;
            for (float dx = -24f; dx <= 24f; dx += 4f)
                for (float dz = -24f; dz <= 24f; dz += 4f)
                {
                    float x = site.x + dx, z = site.y + dz;
                    if (FieldCell(x, z, out _) != id) continue;
                    float gx = (BaseHeight(x + 2f, z) - BaseHeight(x - 2f, z)) / 4f, gz = (BaseHeight(x, z + 2f) - BaseHeight(x, z - 2f)) / 4f;
                    sum += Mathf.Sqrt(gx * gx + gz * gz); gxs += gx; gzs += gz; n++;
                }
            var g = new Vector2(-gxs, -gzs);
            var res = new Vector3(n > 0 ? sum / n : 1f, g.sqrMagnitude > 1e-6f ? g.normalized.x : 0f, g.sqrMagnitude > 1e-6f ? g.normalized.y : 0f);
            lock (fieldInfo) fieldInfo[id] = res;
            return res;
        }

        // ================= море: островки и морские скалы =================

        // морские островки (x, z, радиус): Чаячий остров (ЮЗ, скалистый, птичий базар и руины сторожевой башни),
        // Сторожевой островок у мыса Маяка (огонёк для лодок у рифов), Рыбачий островок у Солнечного берега
        public static readonly Vector3[] SeaIslets =
        {
            new Vector3(M(0.07f, 0.88f).x, M(0.07f, 0.88f).y, 22f), new Vector3(M(0.985f, 0.29f).x, M(0.985f, 0.29f).y, 17f),
            new Vector3(M(0.66f, 0.94f).x, M(0.66f, 0.94f).y, 14f),
        };
        public static readonly string[] SeaIsletNames = { "Чаячий остров", "Сторожевой островок", "Рыбачий островок" };

        /// <summary>
        /// Неровный островок: 0 — середина, 1 — берег. Не круг: вытянут под своим углом, берег из гармоник
        /// (бухточки и мысы) и мелкого шума — как настоящий кусок скалы в море.
        /// </summary>
        public static float IsletShape(float x, float z, Vector3 it, int seed)
        {
            var v = new Vector2(x - it.x, z - it.y);
            float rot = VoxelTerrain.Hash(seed, 5, 1) * Mathf.PI, el = 1.25f + VoxelTerrain.Hash(seed, 6, 1) * 0.5f;
            float c = Mathf.Cos(rot), s = Mathf.Sin(rot);
            v = new Vector2((v.x * c + v.y * s) / Mathf.Sqrt(el), (-v.x * s + v.y * c) * Mathf.Sqrt(el));
            float a = Mathf.Atan2(v.y, v.x);
            float shape = 1f + 0.17f * Mathf.Sin(2f * a + seed * 1.7f) + 0.11f * Mathf.Sin(3f * a + seed * 2.9f)
                + 0.07f * Mathf.Sin(5f * a + seed * 0.6f) + 0.04f * Mathf.Sin(8f * a + seed * 4.1f);
            return v.magnitude / it.z / shape + (Mathf.PerlinNoise(x * 0.07f + seed * 13.1f, z * 0.07f) - 0.5f) * 0.22f;
        }

        /// <summary>Здесь морской островок (с прибрежной полосой).</summary>
        public static int SeaIsletAt(float x, float z, float within = 1.1f)
        {
            for (int i = 0; i < SeaIslets.Length; i++)
            {
                var it = SeaIslets[i];
                if (Mathf.Abs(x - it.x) > it.z * 2.6f || Mathf.Abs(z - it.y) > it.z * 2.6f) continue;
                if (IsletShape(x, z, it, i + 1) < within) return i;
            }
            return -1;
        }
        static readonly Vector3[] Stacks =
        {
            new Vector3(M(0.99f, 0.42f).x, M(0.99f, 0.42f).y, 7f), new Vector3(M(0.985f, 0.49f).x, M(0.985f, 0.49f).y, 5f),
            new Vector3(M(0.975f, 0.54f).x, M(0.975f, 0.54f).y, 6f), new Vector3(M(0.31f, 0.965f).x, M(0.31f, 0.965f).y, 6f),
            new Vector3(M(0.36f, 0.96f).x, M(0.36f, 0.96f).y, 4f),
        };

        // ================= рельеф =================

        /// <summary>Высота земли острова без долины (метры; вода — на высоте −0,25).</summary>
        public static float IslandHeight(float x, float z)
        {
            if (WorldFile.Loaded) return WorldFile.IslandH(x, z); // остров — из карты мира
            float h = RawHeight(x, z);
            // площадки поселений: ровно, на своей высоте (плавный край)
            for (int i = 0; i < Settlements.Length; i++)
            {
                var c = Settlements[i].c; float r = Settlements[i].r;
                float d = new Vector2(x - c.x, z - c.y).magnitude;
                if (d > r * 1.8f) continue;
                if (RiverDist(x, z) < RiverHalf(z) + 2f) continue; // река течёт сквозь столицу
                if (WaterNear(x, z, out float wh) < wh + 2.5f) continue; // и ручьи — тоже
                float k = 1f - Smooth(r * 0.75f, r * 1.8f, d);
                if (h > -0.2f) h = Mathf.Lerp(h, SettleH(i), k);
            }
            if (Routes.NoWays) return h; // природная высота для прокладки путей
            h = Ways(x, z, h);
            return Landmarks.PadHeight(x, z, h); // площадки под постройками
        }

        /// <summary>Земля под путями: насыпи и выемки дорог и рельсов поверх рельефа (и после смешивания с долиной).</summary>
        static float Ways(float x, float z, float h)
        {
            // дорога идёт по земле: выравниваем только поперёк (высота дороги — сама земля, сглаженная вдоль).
            // Без резких порогов: где дорога далеко от земли, откос просто длиннее; у воды и у моря выравнивание
            // плавно сходит на нет (там мосты) — иначе на границе условия получается обрыв в несколько метров.
            float re = RoadEdge(x, z, out float ryd); // от края дороги (ширина у каждой своя — по трафику)
            if (re < 20f)
            {
                float wd = WaterNear(x, z, out float rwh), k = Smooth(rwh + 3f, rwh + 5f, wd) * Smooth(RiverHalf(z) + 3f, RiverHalf(z) + 5f, RiverDist(x, z)) * Smooth(-0.2f, 0.4f, h);
                float reach = Mathf.Min(19f, 0.5f + Mathf.Abs(ryd - h) * 2f + 1.2f); // откосы насыпи и выемки ~1 : 2 (травяные)
                if (k > 0f && re < reach) h = Mathf.Lerp(h, Mathf.Lerp(ryd, h, Smooth(0f, reach, re)), k);
            }
            // рельсы: невысокая насыпь или неглубокая выемка (глубже — тоннель, выше — виадук, землю там не трогаем)
            float tr = WorldGraph.RailDist(x, z, out float ry, out int mode);
            // у начала виадука, пока он низко над сушей, — тоже насыпь (устой моста), иначе рельсы висят над откосом
            if ((mode == 0 || (mode == 1 && h > 0.3f && ry - h < 1.6f)) && tr < 22f)
            {
                float reach = Mathf.Min(22f, WorldGraph.RailHalf + 0.4f + Mathf.Abs(ry - h) * 2f + 1f);
                float k = Mathf.Max(Smooth(-0.1f, 0.3f, h), ry - 0.15f < h ? 1f : 0f);
                // откос насыпи не заходит на улицу поселения (уступ поперёк мостовой): у её края гаснет
                if (tr < reach && tr > WorldGraph.RailHalf + 0.4f && Landmarks.TownNear(x - 2f, z - 2f, 4f))
                    k *= Smooth(-0.2f, 1.2f, Landmarks.StreetEdge(x, z, 3f, out _));
                if (tr < reach) h = Mathf.Lerp(h, Mathf.Lerp(ry - 0.15f, h, Smooth(WorldGraph.RailHalf + 0.4f, reach, tr)), k);
            }
            // тропинки: земля под ними выровнена вдоль по профилю (немного, до ±0,7 м), края — плавные откосы
            if (WorldGraph.LanesGraded && h > -0.2f)
            {
                float le = WorldGraph.LaneEdge(x, z, out _, out float ly);
                if (le < 4f && !float.IsNaN(ly))
                {
                    float reach = Mathf.Min(4f, 0.7f + Mathf.Abs(ly - h) * 2f);
                    float lw = WaterNear(x, z, out float lwh), kw = Smooth(lwh + 2f, lwh + 4f, lw); // русло не засыпаем — там мостик
                    if (mode == 0) kw *= Smooth(WorldGraph.RailHalf + 0.4f, WorldGraph.RailHalf + 2f, tr); // на переезде земля — по рельсам, тропинка подходит к ним
                    if (le < reach && kw > 0f) h = Mathf.Lerp(h, Mathf.Lerp(ly, h, Smooth(0.05f, reach, le)), kw);
                }
            }
            return h;
        }

        /// <summary>Природный рельеф: берег, холмы зон, горы, вода.</summary>
        static float RawHeight(float x, float z)
        {
            float h = MapHeight(x, z); // зоны, горы, холмы, берег и эрозия — в карте (IslandGen.cs)
            // озеро Мистмир с островками
            float ld = LakeDist(x, z);
            if (ld < 1.35f)
            {
                float lake = Mathf.Lerp(-1.5f, Mathf.Max(h, 0.6f), Smooth(0.95f, 1.3f, ld));
                for (int k = 0; k < Islets.Length; k++)
                {
                    float d = IsletShape(x, z, Islets[k], 11 + k);
                    if (d < 1.4f) lake = Mathf.Max(lake, Mathf.Lerp(2.2f, -1.5f, Smooth(0.5f, 1.25f, d)));
                }
                h = Mathf.Min(h, lake);
            }
            // река (русло шире к гавани) и ручьи
            // вода режет долины: ровное дно, пологие склоны, которые круче к верху (как настоящая речная долина)
            float rd = RiverDist(x, z);
            if (rd < 170f)
            {
                float half = RiverHalf(z), bed = RiverBed(x, z), e = Mathf.Max(0, rd - half);
                float far = Mathf.Max(0f, e - 50f);
                float bank = bed + (bed < 0 ? Smooth(0, 3f, e) * 1.6f : 0) + e * 0.08f + e * e * 0.0012f + far * far * 0.004f; // пологая речная долина
                h = Mathf.Lerp(Mathf.Min(h, bank), h, Smooth(140f, 170f, rd)); // на краю — плавно, без стены
            }
            return CarveWater(x, z, h); // ручьи и верховье реки — по своим руслам (Island.Water.cs)
        }

        /// <summary>Высота земли мира: в долине — прежняя, вокруг — остров, между ними — плавный переход.</summary>
        public static float Height(float x, float z, System.Func<float, float, float> valley)
        {
            float w = ValleyWeight(x, z);
            if (w >= 0.999f) return Channel(x, z, valley(x, z));
            float h = IslandHeight(x, z);
            if (w > 0.001f)
            {
                h = Mathf.Lerp(h, valley(x, z), w);
                // на переходе к долине дороги и рельсы острова по-прежнему лежат на своём полотне, а не висят над смешанной землёй
                if (!Routes.NoWays && !WorldFile.Loaded) h = Ways(x, z, h);
                h = Channel(x, z, h);
            }
            // ручей долины начинается на острове, за её краем: русло режем и там (иначе лента воды лежит на траве)
            float cd = Town.CreekDistT(x, z, out float ct);
            if (cd < 3.2f) h = Mathf.Min(h, Mathf.Lerp(Town.CreekLevel(ct) - 0.7f, h, Mathf.SmoothStep(0, 1, (cd - Town.Creek.half) / 2f)));
            return h;
        }

        /// <summary>Какая это зона (для цвета земли, растений, будущих построек).</summary>
        public static Zone ZoneAt(float x, float z)
        {
            if (WorldFile.Loaded) return WorldFile.ZoneAt(x, z);
            if (ValleyWeight(x, z) > 0.5f) return Zone.Valley;
            float cd = CoastDist(x, z);
            if (cd < 0) return SeaIsletAt(x, z) >= 0 ? Zone.Cape : Zone.Sea; // островки — скалы и обветренная трава, как на мысу
            if (LakeDist(x, z) < 1.25f) return Zone.Lake;
            var zn = MapZone(x, z);
            if (zn == Zone.Lake || zn == Zone.Sea) zn = Zone.Birchwood; // берега озера — светлый лес
            if (cd < 11f && Cliffy(zn) < 0.5f && zn != Zone.Sunshell && zn != Zone.Capital) return Zone.Coast;
            return zn;
        }

        public static readonly Dictionary<Zone, string> ZoneNames = new Dictionary<Zone, string>
        {
            [Zone.Sea] = "Море", [Zone.Coast] = "Берег", [Zone.Meadow] = "Луга", [Zone.Valley] = "Лисья Долина", [Zone.Capital] = "Хартбрук",
            [Zone.Blossom] = "Цветущие холмы", [Zone.Fields] = "Золотые поля", [Zone.Mosslight] = "Мшистый лес", [Zone.Elderwood] = "Старолесье",
            [Zone.Frostpeak] = "Морозные пики", [Zone.Lake] = "Озеро Мистмир", [Zone.Cape] = "Мыс Маяка", [Zone.Sunshell] = "Солнечный берег",
            [Zone.Crystal] = "Хрустальная лощина", [Zone.Highlands] = "Вересковое нагорье", [Zone.Birchwood] = "Светлолесье",
        };
    }
}

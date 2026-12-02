using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>Зоны острова (по карте «FoxLife Island»).</summary>
    public enum Zone { Sea, Coast, Meadow, Valley, Capital, Blossom, Fields, Mosslight, Elderwood, Frostpeak, Lake, Cape, Sunshell, Crystal }

    /// <summary>
    /// Остров FoxLife: открытый бесшовный мир 2,5 × 1,6 км. Берег — контур с карты с волнистым шумом, вокруг море.
    /// Существующая Лисья Долина стоит на своих координатах (западнее центра) и плавно переходит в остров.
    /// Зоны: столица Хартбрук у гавани, Цветущие холмы (СЗ), Золотые поля (ЮЗ), Мшистый лес (В), Старолесье (СВ),
    /// Морозные пики (С), озеро Мистмир (центр-север), мыс Маяка (В), Солнечный берег (ЮВ), Хрустальная лощина (ЮЗ).
    /// Река течёт с гор через озеро в гавань столицы.
    /// Здесь только форма земли и вид поверхности — постройки, растения и транспорт добавляются поверх.
    /// </summary>
    public static class Island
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
        public static readonly Vector2[] River = { M(0.555f, 0.12f), M(0.545f, 0.18f), M(0.53f, 0.235f), LakeC, M(0.52f, 0.37f), M(0.525f, 0.44f), M(0.515f, 0.51f),
            M(0.525f, 0.58f), M(0.55f, 0.66f), M(0.565f, 0.72f), M(0.575f, 0.79f) };
        // островки на озере (x, z, радиус)
        public static readonly Vector3[] Islets = { new Vector3(LakeC.x - 26f, LakeC.y + 8f, 10f), new Vector3(LakeC.x + 35f, LakeC.y - 12f, 15f), new Vector3(LakeC.x - 61f, LakeC.y - 16f, 6.5f) };

        // долина: прямоугольник, где рельеф — прежний (Town.Natural и всё, что на нём)
        const float VX0 = -96f, VZ0 = -84f, VX1 = 136f, VZ1 = 76f, VBlend = 45f;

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
            float wobble = (Mathf.PerlinNoise(x * 0.009f + 11f, z * 0.009f + 3f) - 0.5f) * 45f + (Mathf.PerlinNoise(x * 0.035f + 5f, z * 0.035f + 9f) - 0.5f) * 10f;
            return (inside ? d : -d) + wobble;
        }

        /// <summary>Вес долины: 1 — внутри прежней долины, 0 — дальше полосы перехода.</summary>
        public static float ValleyWeight(float x, float z)
        {
            float dx = Mathf.Max(VX0 - x, 0, x - VX1), dz = Mathf.Max(VZ0 - z, 0, z - VZ1);
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            if (d <= 0f) return 1f;
            d += (Mathf.PerlinNoise(x * 0.025f + 3f, z * 0.025f + 17f) - 0.5f) * 36f; // край долины — не прямоугольник
            return 1f - Smooth(0, VBlend, Mathf.Max(0f, d));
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

        public static float LakeDist(float x, float z)
        {
            var w = Warp(x, z, 26f);
            return new Vector2((w.x - LakeC.x) / LakeR.x, (w.y - LakeC.y) / LakeR.y).magnitude;
        }

        static readonly Vector2 RiverBoxMin = M(0.38f, 0.02f), RiverBoxMax = M(0.71f, 0.9f); // с запасом: долина реки широкая

        /// <summary>Расстояние до оси реки (русло слегка петляет).</summary>
        public static float RiverDist(float x, float z)
        {
            if (x < RiverBoxMin.x || x > RiverBoxMax.x) return float.MaxValue;
            return LineDist(River, RiverP(x, z));
        }

        public static readonly Vector2[] UpperRiver = { M(0.555f, 0.12f), M(0.545f, 0.18f), M(0.53f, 0.235f), LakeC };

        static Vector2 RiverP(float x, float z) => new Vector2(x + (Mathf.PerlinNoise(x * 0.018f, z * 0.018f) - 0.5f) * 24f, z);

        /// <summary>Высота дна реки: ниже озера — под водой, выше — поднимается к истоку в горах (там течёт ручей поверх).</summary>
        public static float RiverBed(float x, float z)
        {
            float du = LineDistT(UpperRiver, RiverP(x, z), out float t);
            if (z < LakeC.y + LakeR.y * 0.9f) return -1f;
            // доля пути от истока (0) до берега озера (1)
            float k = Mathf.Clamp01(t / 0.62f);
            return Mathf.Lerp(18f, -1f, Mathf.Pow(k, 0.8f));
        }

        /// <summary>Ширина реки (половина): в горах узкая, к гавани — шире, у устья — эстуарий.</summary>
        public static float RiverHalf(float z) => Mathf.Lerp(3f, 7f, Mathf.InverseLerp(M(0, 0.2f).y, M(0, 0.78f).y, z));

        // ручьи с гор в озеро и ручей Старолесья к морю
        public static readonly Vector2[][] Streams =
        {
            new[] { M(0.42f, 0.15f), M(0.44f, 0.20f), M(0.465f, 0.255f), M(0.49f, 0.29f) },
            new[] { M(0.645f, 0.155f), M(0.62f, 0.21f), M(0.595f, 0.265f), M(0.565f, 0.295f) },
            new[] { M(0.73f, 0.27f), M(0.79f, 0.30f), M(0.85f, 0.285f), M(0.905f, 0.265f) },
        };

        // высота истоков ручьёв (над морем); к устью дно опускается под воду
        static readonly float[] StreamSource = { 14f, 14f, 7f };

        public static Vector2 StreamP(float x, float z) => new Vector2(x + (Mathf.PerlinNoise(x * 0.02f + 5f, z * 0.02f) - 0.5f) * 14f, z);

        /// <summary>Ближайший ручей: расстояние и высота дна в этом месте.</summary>
        public static float StreamBed(float x, float z, out float bed)
        {
            var p = StreamP(x, z);
            float d = float.MaxValue; bed = -0.7f;
            for (int i = 0; i < Streams.Length; i++)
            {
                float dd = LineDistT(Streams[i], p, out float t);
                if (dd < d) { d = dd; bed = Mathf.Lerp(StreamSource[i], -0.7f, Mathf.Pow(Mathf.Clamp01(t / 0.92f), 0.75f)); }
            }
            return d;
        }

        public static float StreamDist(float x, float z)
        {
            var p = StreamP(x, z);
            float d = float.MaxValue;
            foreach (var s in Streams) d = Mathf.Min(d, LineDist(s, p));
            return d;
        }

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
            }
            return settleH[i];
        }

        // дороги между поселениями (на них потом встанут рельсы трамвая)
        public static readonly Vector2[][] Roads =
        {
            // из долины на восток — в столицу
            new[] { new Vector2(137f, -8f), new Vector2(185f, -40f), M(0.40f, 0.565f), M(0.46f, 0.575f), M(0.495f, 0.57f) },
            // столица — Солнечный берег
            new[] { M(0.53f, 0.58f), M(0.60f, 0.64f), M(0.68f, 0.70f), M(0.75f, 0.78f), M(0.80f, 0.835f) },
            // столица — Мшистый лес — Деревня на Сваях
            new[] { M(0.53f, 0.555f), M(0.62f, 0.52f), M(0.70f, 0.49f), M(0.78f, 0.47f), M(0.85f, 0.51f), M(0.895f, 0.54f) },
            // столица — вдоль реки к озеру — серпантином в горы
            new[] { M(0.50f, 0.55f), M(0.495f, 0.48f), M(0.50f, 0.41f), M(0.47f, 0.36f), M(0.455f, 0.30f), M(0.47f, 0.25f), M(0.485f, 0.20f) },
            // из долины на юг — Пшеничная Горка — Хрустальная лощина
            new[] { new Vector2(12f, -85f), new Vector2(-20f, -140f), M(0.21f, 0.62f), M(0.17f, 0.625f) },
            new[] { new Vector2(-20f, -140f), M(0.27f, 0.70f), M(0.30f, 0.745f) },
            // из долины на запад и север — Вишнёвый Хутор
            new[] { new Vector2(-97f, -12f), M(0.12f, 0.43f), M(0.15f, 0.36f), M(0.20f, 0.30f) },
            // озеро — Корни (Старолесье)
            new[] { M(0.57f, 0.33f), M(0.64f, 0.29f), M(0.70f, 0.25f), M(0.76f, 0.22f) },
        };

        public static float RoadDist(float x, float z)
        {
            var p = new Vector2(x + (Mathf.PerlinNoise(x * 0.02f + 2f, z * 0.02f) - 0.5f) * 7f, z + (Mathf.PerlinNoise(x * 0.02f, z * 0.02f + 8f) - 0.5f) * 7f);
            float d = float.MaxValue;
            foreach (var r in Roads) d = Mathf.Min(d, LineDist(r, p));
            return d;
        }

        public static float MountainMask(float x, float z)
        {
            var w = Warp(x, z, 100f);
            float d = LineDist(Ridge, w);
            return 1f - Smooth(19f, 160f, d);
        }

        // ================= поля: лоскутное одеяло =================

        /// <summary>Поле в точке: номер (по нему культура) и расстояние до межи. Ячейки Вороного в искривлённых координатах.</summary>
        public static int FieldCell(float x, float z, out float border)
        {
            var w = Warp(x, z, 22f);
            const float cell = 22f;
            int cx = Mathf.FloorToInt(w.x / cell), cz = Mathf.FloorToInt(w.y / cell);
            float d1 = float.MaxValue, d2 = float.MaxValue; int id = 0;
            for (int i = -1; i <= 1; i++)
                for (int k = -1; k <= 1; k++)
                {
                    int gx = cx + i, gz = cz + k;
                    var c = new Vector2((gx + 0.15f + VoxelTerrain.Hash(gx, 3, gz) * 0.7f) * cell, (gz + 0.15f + VoxelTerrain.Hash(gx, 4, gz) * 0.7f) * cell);
                    float d = (w - c).magnitude;
                    if (d < d1) { d2 = d1; d1 = d; id = gx * 7919 + gz; } else if (d < d2) d2 = d;
                }
            border = (d2 - d1) * 0.5f;
            return id;
        }

        // ================= море: островки и морские скалы =================

        static readonly Vector3[] SeaIslets =
        {
            new Vector3(M(0.07f, 0.88f).x, M(0.07f, 0.88f).y, 22f), new Vector3(M(0.985f, 0.29f).x, M(0.985f, 0.29f).y, 17f),
            new Vector3(M(0.66f, 0.94f).x, M(0.66f, 0.94f).y, 14f),
        };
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
            float h = RawHeight(x, z);
            // площадки поселений: ровно, на своей высоте (плавный край)
            for (int i = 0; i < Settlements.Length; i++)
            {
                var c = Settlements[i].c; float r = Settlements[i].r;
                float d = new Vector2(x - c.x, z - c.y).magnitude;
                if (d > r * 1.8f) continue;
                if (RiverDist(x, z) < RiverHalf(z) + 2f) continue; // река течёт сквозь столицу
                float k = 1f - Smooth(r * 0.75f, r * 1.8f, d);
                if (h > -0.2f) h = Mathf.Lerp(h, SettleH(i), k);
            }
            // дороги: мягче, без ухабов
            float rd = RoadDist(x, z);
            if (rd < 8f && h > 0.3f) h = Mathf.Lerp(Mathf.Round(h * 2f) / 2f, h, Smooth(2f, 8f, rd));
            return h;
        }

        /// <summary>Природный рельеф: берег, холмы зон, горы, вода.</summary>
        static float RawHeight(float x, float z)
        {
            float cd = CoastDist(x, z);
            // островки и морские скалы
            foreach (var it in SeaIslets)
            {
                float d = new Vector2(x - it.x, z - it.y).magnitude / it.z;
                if (d < 1.3f) cd = Mathf.Max(cd, (1f - d) * it.z);
            }
            float stack = float.MinValue;
            foreach (var st in Stacks)
            {
                float d = new Vector2(x - st.x, z - st.y).magnitude / st.z + (Mathf.PerlinNoise(x * 0.3f, z * 0.3f) - 0.5f) * 0.4f;
                if (d < 1f) stack = Mathf.Max(stack, Mathf.Lerp(9f, 3f, d * d));
            }
            if (cd < -40f) return stack > 0 ? stack : SeaFloor;
            var w = Warp(x, z);
            // основа: мягкие увалы, повыше вглубь острова
            float baseN = Fbm(w.x, w.y, 4, 0.009f);
            float inland = Smooth(8f, 100f, cd);
            float h = 1.2f + inland * (0.8f + baseN * 3.2f) + (Fbm(x, z, 3, 0.04f) - 0.5f) * 0.9f * inland;
            // Цветущие холмы: округлые холмы
            float bl = Blob(BlossomC, 166f, w.x, w.y);
            if (bl > 0) h += bl * (2f + Mathf.Pow(Fbm(w.x + 80f, w.y, 3, 0.018f), 1.3f) * 12f);
            // Старолесье: высокое плато с оврагами
            float el = Blob(ElderC, 160f, w.x, w.y);
            if (el > 0) h += el * (5f + Fbm(w.x, w.y + 40f, 3, 0.015f) * 5f - Ridged(x, z, 2, 0.03f) * 2.5f);
            // Мшистый лес: кочки и бугры
            float mo = Blob(MossC, 141f, w.x, w.y);
            if (mo > 0) h += mo * (1f + Fbm(x, z, 3, 0.03f) * 4f);
            // Хрустальная лощина: острые скалы-гребни
            float cr = Blob(CrystalC, 102f, w.x, w.y);
            if (cr > 0) h += cr * (4f + Ridged(w.x, w.y, 3, 0.03f) * 11f);
            // мыс Маяка: плато над обрывами
            float cp = Blob(CapeC, 102f, w.x, w.y, 0.12f);
            if (cp > 0) h += cp * (6f + Fbm(x, z, 2, 0.03f) * 3f);
            // Золотые поля и столица — почти ровно, лёгкие волны
            float fl = Mathf.Max(Blob(FieldsC, 160f, w.x, w.y), Blob(CapitalC, 147f, w.x, w.y, 0.12f));
            if (fl > 0) h = Mathf.Lerp(h, 1.4f + Fbm(x, z, 2, 0.012f) * 1.6f, fl * 0.85f);
            // Морозные пики: хребты, ущелья, острые вершины
            float m = MountainMask(x, z);
            if (m > 0)
            {
                float ridge = Ridged(w.x, w.y, 5, 0.007f);
                float mass = Fbm(w.x + 200f, w.y, 3, 0.0047f);
                h += m * m * (10f + mass * 20f + ridge * 50f);
            }
            // берег: пляж, у мыса и Хрустальной лощины — обрывы
            float cliff = Mathf.Max(cp, cr * 0.8f) * Smooth(0.4f, 0.6f, Mathf.PerlinNoise(x * 0.015f, z * 0.015f) + 0.3f);
            float beachW = Mathf.Lerp(13f, 2.5f, cliff) + Blob(SunC, 166f, x, z) * 22f;
            if (cd < beachW)
            {
                float shore = Mathf.Lerp(-0.45f, 1.0f, Mathf.Clamp01(cd / beachW));
                float soft = Mathf.Min(h, Mathf.Lerp(shore, h, Smooth(beachW * 0.5f, beachW, cd)));   // пологий пляж
                float hard = Mathf.Lerp(-0.7f, h, Smooth(0f, 2.5f, cd));                                // обрыв к морю
                h = Mathf.Lerp(soft, hard, cliff);
            }
            if (cd < 0) h = Mathf.Lerp(-0.45f, SeaFloor, Smooth(0, 22f, -cd));
            if (stack > h) h = stack;
            // озеро Мистмир с островками
            float ld = LakeDist(x, z);
            if (ld < 1.35f)
            {
                float lake = Mathf.Lerp(-1.5f, Mathf.Max(h, 0.6f), Smooth(0.95f, 1.3f, ld));
                foreach (var it in Islets)
                {
                    float d = new Vector2(x - it.x, z - it.y).magnitude / it.z + (Mathf.PerlinNoise(x * 0.08f, z * 0.08f) - 0.5f) * 0.3f;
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
                float bank = bed + (bed < 0 ? Smooth(0, 3f, e) * 1.6f : 0) + e * 0.17f + e * e * 0.0038f;
                h = Mathf.Min(h, bank);
            }
            float sd = StreamBed(x, z, out float sbed);
            if (sd < 110f)
            {
                float e = Mathf.Max(0, sd - 1.6f);
                float bank = sbed + (sbed < 0 ? Smooth(0, 2f, e) * 1.2f : 0) + e * 0.22f + e * e * 0.0062f;
                h = Mathf.Min(h, bank);
            }
            return h;
        }

        /// <summary>Высота земли мира: в долине — прежняя, вокруг — остров, между ними — плавный переход.</summary>
        public static float Height(float x, float z, System.Func<float, float, float> valley)
        {
            float w = ValleyWeight(x, z);
            if (w >= 0.999f) return valley(x, z);
            float ih = IslandHeight(x, z);
            if (w <= 0.001f) return ih;
            return Mathf.Lerp(ih, valley(x, z), w);
        }

        /// <summary>Какая это зона (для цвета земли, растений, будущих построек).</summary>
        public static Zone ZoneAt(float x, float z)
        {
            if (ValleyWeight(x, z) > 0.5f) return Zone.Valley;
            float cd = CoastDist(x, z);
            if (cd < 0) return Zone.Sea;
            if (LakeDist(x, z) < 1.25f) return Zone.Lake;
            if (MountainMask(x, z) > 0.45f) return Zone.Frostpeak;
            float best = 0.35f; Zone zn = cd < 13f ? Zone.Coast : Zone.Meadow;
            var w = Warp(x, z);
            void Try(Zone k, Vector2 c, float r, float noise = 0.25f) { float b = Blob(c, r, w.x, w.y, noise); if (b > best) { best = b; zn = k; } }
            Try(Zone.Capital, CapitalC, 147f, 0.12f); Try(Zone.Blossom, BlossomC, 166f); Try(Zone.Fields, FieldsC, 160f); Try(Zone.Mosslight, MossC, 141f);
            Try(Zone.Elderwood, ElderC, 160f); Try(Zone.Cape, CapeC, 102f, 0.12f); Try(Zone.Crystal, CrystalC, 102f);
            if (zn == Zone.Coast || zn == Zone.Meadow) Try(Zone.Sunshell, SunC, 166f);
            return zn;
        }

        public static readonly Dictionary<Zone, string> ZoneNames = new Dictionary<Zone, string>
        {
            [Zone.Sea] = "Море", [Zone.Coast] = "Берег", [Zone.Meadow] = "Луга", [Zone.Valley] = "Лисья Долина", [Zone.Capital] = "Хартбрук",
            [Zone.Blossom] = "Цветущие холмы", [Zone.Fields] = "Золотые поля", [Zone.Mosslight] = "Мшистый лес", [Zone.Elderwood] = "Старолесье",
            [Zone.Frostpeak] = "Морозные пики", [Zone.Lake] = "Озеро Мистмир", [Zone.Cape] = "Мыс Маяка", [Zone.Sunshell] = "Солнечный берег",
            [Zone.Crystal] = "Хрустальная лощина",
        };
    }
}

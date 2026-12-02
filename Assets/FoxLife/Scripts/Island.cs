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
        public const int X0 = -660, Z0 = -885, W = 2500, H = 1600;
        public const float X1 = X0 + W, Z1 = Z0 + H;
        public const float SnowLine = 27f;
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
        static readonly Vector2 LakeR = new Vector2(175f, 105f);

        // хребет Морозных пиков и русло реки
        static readonly Vector2[] Ridge = { M(0.34f, 0.15f), M(0.42f, 0.13f), M(0.50f, 0.10f), M(0.57f, 0.10f), M(0.64f, 0.13f), M(0.69f, 0.17f) };
        public static readonly Vector2[] River = { M(0.555f, 0.12f), M(0.545f, 0.18f), M(0.53f, 0.235f), LakeC, M(0.52f, 0.37f), M(0.525f, 0.44f), M(0.515f, 0.51f),
            M(0.525f, 0.58f), M(0.55f, 0.66f), M(0.565f, 0.72f), M(0.575f, 0.79f) };
        // островки на озере (x, z, радиус)
        static readonly Vector3[] Islets = { new Vector3(LakeC.x - 40f, LakeC.y + 12f, 14f), new Vector3(LakeC.x + 55f, LakeC.y - 18f, 22f), new Vector3(LakeC.x - 95f, LakeC.y - 25f, 9f) };

        // долина: прямоугольник, где рельеф — прежний (Town.Natural и всё, что на нём)
        const float VX0 = -96f, VZ0 = -84f, VX1 = 136f, VZ1 = 76f, VBlend = 60f;

        static float Smooth(float a, float b, float t) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a, b, t));

        static float SegDist(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float k = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            return (a + ab * k - p).magnitude;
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
            float wobble = (Mathf.PerlinNoise(x * 0.006f + 11f, z * 0.006f + 3f) - 0.5f) * 70f + (Mathf.PerlinNoise(x * 0.03f + 5f, z * 0.03f + 9f) - 0.5f) * 14f;
            return (inside ? d : -d) + wobble;
        }

        /// <summary>Вес долины: 1 — внутри прежней долины, 0 — дальше полосы перехода.</summary>
        public static float ValleyWeight(float x, float z)
        {
            float dx = Mathf.Max(VX0 - x, 0, x - VX1), dz = Mathf.Max(VZ0 - z, 0, z - VZ1);
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            return 1f - Smooth(0, VBlend, d);
        }

        static float Blob(Vector2 c, float r, float x, float z, float noise = 0.25f)
        {
            float d = new Vector2(x - c.x, z - c.y).magnitude / r;
            d += (Mathf.PerlinNoise(x * 0.01f + c.x * 0.001f, z * 0.01f) - 0.5f) * noise * 2f;
            return 1f - Smooth(0.6f, 1.05f, d);
        }

        public static float LakeDist(float x, float z) => new Vector2((x - LakeC.x) / LakeR.x, (z - LakeC.y) / LakeR.y).magnitude
            + (Mathf.PerlinNoise(x * 0.02f + 4f, z * 0.02f + 8f) - 0.5f) * 0.18f;

        public static float RiverDist(float x, float z)
        {
            var p = new Vector2(x, z);
            if (p.x < M(0.47f, 0).x || p.x > M(0.62f, 0).x) return float.MaxValue;
            return LineDist(River, p) + (Mathf.PerlinNoise(x * 0.05f, z * 0.05f) - 0.5f) * 3f;
        }

        public static float MountainMask(float x, float z)
        {
            float d = LineDist(Ridge, new Vector2(x, z)) + (Mathf.PerlinNoise(x * 0.008f + 2f, z * 0.008f) - 0.5f) * 90f;
            return 1f - Smooth(40f, 230f, d);
        }

        /// <summary>Высота земли острова без долины (метры; вода — на высоте −0,25).</summary>
        public static float IslandHeight(float x, float z)
        {
            float cd = CoastDist(x, z);
            if (cd < -40f) return SeaFloor;
            float gentle = Mathf.PerlinNoise(x * 0.012f + 1.7f, z * 0.012f + 4.4f) * 2.4f + Mathf.PerlinNoise(x * 0.05f + 3f, z * 0.05f + 7f) * 0.6f;
            float h = 1.4f + gentle * Smooth(14f, 70f, cd);
            // Цветущие холмы: мягкие холмы
            float bl = Blob(BlossomC, 250f, x, z);
            if (bl > 0) h += bl * (2.5f + Mathf.PerlinNoise(x * 0.02f + 8f, z * 0.02f + 1f) * 8f);
            // Старолесье: высокое плато
            float el = Blob(ElderC, 240f, x, z);
            if (el > 0) h += el * (4f + Mathf.PerlinNoise(x * 0.015f, z * 0.015f + 6f) * 4f);
            // Мшистый лес: бугры
            float mo = Blob(MossC, 210f, x, z);
            if (mo > 0) h += mo * Mathf.PerlinNoise(x * 0.04f + 2f, z * 0.04f) * 3.5f;
            // Хрустальная лощина: предгорья со скалами
            float cr = Blob(CrystalC, 150f, x, z);
            if (cr > 0) h += cr * (5f + (1f - Mathf.Abs(Mathf.PerlinNoise(x * 0.03f, z * 0.03f + 3f) * 2f - 1f)) * 8f);
            // мыс Маяка: плато над обрывами
            float cp = Blob(CapeC, 150f, x, z, 0.1f);
            if (cp > 0) h += cp * 7f;
            // Золотые поля и столица — почти ровно
            float fl = Mathf.Max(Blob(FieldsC, 240f, x, z), Blob(CapitalC, 230f, x, z, 0.12f));
            if (fl > 0) h = Mathf.Lerp(h, 1.5f + Mathf.PerlinNoise(x * 0.01f, z * 0.01f) * 0.8f, fl * 0.85f);
            // Морозные пики
            float m = MountainMask(x, z);
            if (m > 0)
            {
                float ridge = 1f - Mathf.Abs(Mathf.PerlinNoise(x * 0.011f + 2f, z * 0.011f + 4f) * 2f - 1f);
                float peaks = 1f - Mathf.Abs(Mathf.PerlinNoise(x * 0.028f + 9f, z * 0.028f + 1f) * 2f - 1f);
                h += m * m * (10f + ridge * 26f + peaks * 8f);
            }
            // берег: пляж или обрыв (у мыса и у Хрустальной лощины — скалы)
            float cliff = Mathf.Max(cp, cr * 0.7f);
            float beachW = Mathf.Lerp(16f, 3f, cliff) + Blob(SunC, 260f, x, z) * 30f;
            if (cd < beachW)
            {
                float shore = Mathf.Lerp(-0.45f, 1.0f, Mathf.Clamp01(cd / beachW));
                float soft = Mathf.Min(h, Mathf.Lerp(shore, h, Smooth(beachW * 0.5f, beachW, cd)));   // пологий пляж
                float hard = Mathf.Lerp(-0.6f, h, Smooth(0f, 3f, cd));                                  // обрыв к морю
                h = Mathf.Lerp(soft, hard, cliff);
            }
            if (cd < 0) h = Mathf.Lerp(-0.45f, SeaFloor, Smooth(0, 30f, -cd));
            // озеро Мистмир с островками
            float ld = LakeDist(x, z);
            if (ld < 1.35f)
            {
                float lake = Mathf.Lerp(-1.4f, h, Smooth(0.92f, 1.3f, ld));
                foreach (var it in Islets)
                {
                    float d = new Vector2(x - it.x, z - it.y).magnitude / it.z;
                    if (d < 1.4f) lake = Mathf.Max(lake, Mathf.Lerp(1.6f, -1.4f, Smooth(0.6f, 1.3f, d)));
                }
                h = Mathf.Min(h, lake);
            }
            // река
            float rd = RiverDist(x, z);
            if (rd < 26f) h = Mathf.Min(h, Mathf.Lerp(-0.9f, h, Smooth(4f, 24f, rd)));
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
            float best = 0.35f; Zone zn = cd < 18f ? Zone.Coast : Zone.Meadow;
            void Try(Zone k, Vector2 c, float r) { float b = Blob(c, r, x, z); if (b > best) { best = b; zn = k; } }
            Try(Zone.Capital, CapitalC, 230f); Try(Zone.Blossom, BlossomC, 250f); Try(Zone.Fields, FieldsC, 240f); Try(Zone.Mosslight, MossC, 210f);
            Try(Zone.Elderwood, ElderC, 240f); Try(Zone.Cape, CapeC, 150f); Try(Zone.Sunshell, SunC, 260f); Try(Zone.Crystal, CrystalC, 150f);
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

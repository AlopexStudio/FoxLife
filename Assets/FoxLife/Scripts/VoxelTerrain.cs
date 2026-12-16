using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Земля из вокселов по 25 см, хранится картой высот: у каждого столбика — высота верха и вид поверхности.
    /// Долина с улицами и участками, пригорки, горы со снежными вершинами и скалами, лес, ручей и пруд.
    /// Цвет каждого воксела считается на лету (трава, земля, камень, снег), затенение углов — в вершинах.
    /// </summary>
    public partial class VoxelTerrain : MonoBehaviour
    {
        public const float S = 0.25f;
        const float MinX = Town.MinX, MinZ = Town.MinZ, SizeX = Town.W, SizeZ = Town.H, MinY = -2f;
        const int NY = 480;
        const float WaterY = -0.25f;
        int NX, NZ;

        // ---------- страницы: земля хранится кусками 64×64 столбика и создаётся по требованию ----------
        // Остров огромный (10 000 × 6 400 столбиков): целиком в памяти он не держится. Страница появляется,
        // когда к ней обращаются (рядом камера, лисичка, сетка проходимости), а неправленые страницы вдали
        // выгружаются — их всегда можно посчитать заново. Правки игрока (offset, paint) хранятся постоянно.
        class Page
        {
            public readonly short[] top = new short[Chunk * Chunk];   // число занятых вокселов в столбике (верх = MinY + top * S)
            public readonly byte[] surf = new byte[Chunk * Chunk];    // вид поверхности
            public readonly byte[] vari = new byte[Chunk * Chunk];    // оттенок: ряд поля, пятно травы, пласт скалы (0–7)
            public readonly float[] baseH = new float[Chunk * Chunk]; // природная форма земли
            public float[] offset;                                     // правки рельефа игроком (метры)
            public byte[] paint;                                       // покраска (дороги, тропинки…)
            public bool filled;
            public float used;
            public bool nearValley;                                    // задевает долину: там всё считается точно
            public bool roadNear;                                      // рядом дорога или ручей острова: их проверяем по столбикам
            public bool inValley;                                      // задевает сам прямоугольник долины (улицы, участки, ручей)
            public bool fromMap;                                       // вся страница — из карты (нет правок редактора города)
            public readonly byte[] zone = new byte[ZG * ZG];           // зона острова на сетке 2 м (дорого считать на каждый столбик)
            public bool Edited => offset != null || paint != null;
        }

        const int ZG = 9; // 8 клеток по 2 м + край

        readonly Dictionary<int, Page> pages = new Dictionary<int, Page>();
        Page lastPage; int lastKey = -1;

        static int PIdx(int i, int k) => (i & (Chunk - 1)) + (k & (Chunk - 1)) * Chunk;

        Page PageAt(int i, int k)
        {
            int key = (i / Chunk) * 1024 + k / Chunk;
            if (key == lastKey && lastPage != null) return lastPage;
            if (!pages.TryGetValue(key, out var p))
            {
                using var benchPage = BenchProbe.Measure(BenchStage.TerrainPage);
                var pw = System.Diagnostics.Stopwatch.StartNew();
                p = new Page();
                int i0 = (i / Chunk) * Chunk, k0 = (k / Chunk) * Chunk;
                float x0 = MinX + i0 * S, z0 = MinZ + k0 * S, span = Chunk * S;
                p.nearValley = Island.ValleyWeight(Mathf.Clamp(Island.ValleyC.x, x0, x0 + span), Mathf.Clamp(Island.ValleyC.y, z0, z0 + span)) > 0f
                    || Island.ValleyWeight(x0 + span * 0.5f, z0 + span * 0.5f) > 0f || NearValleyRect(x0, z0, span);
                p.fromMap = WorldFile.Loaded && !Town.LiveNear(x0, z0, span);
                if (p.fromMap)
                {
                    // земля — из карты мира: верх каждого столбика как есть
                    for (int kk = 0; kk < Chunk; kk++)
                        for (int ii = 0; ii < Chunk; ii++)
                            p.baseH[ii + kk * Chunk] = WorldFile.Column(i0 + ii, k0 + kk, out int mt, out _) ? MinY + mt * S : Height(x0 + (ii + 0.5f) * S, z0 + (kk + 0.5f) * S);
                }
                else
                {
                    // по сетке 1 м и плавно между узлами: рельеф мягкий (участки и дороги ровные), а считать в 16 раз быстрее
                    const int G = 17;
                    var grid = new float[G * G];
                    for (int gz = 0; gz < G; gz++)
                        for (int gx = 0; gx < G; gx++)
                            grid[gx + gz * G] = Height(x0 + gx, z0 + gz);
                    for (int kk = 0; kk < Chunk; kk++)
                    {
                        float fz = (kk + 0.5f) * S; int gz = Mathf.Min(G - 2, (int)fz); float tz = fz - gz;
                        for (int ii = 0; ii < Chunk; ii++)
                        {
                            float fx = (ii + 0.5f) * S; int gx = Mathf.Min(G - 2, (int)fx); float tx = fx - gx;
                            float a = grid[gx + gz * G], bb = grid[gx + 1 + gz * G], c = grid[gx + (gz + 1) * G], d = grid[gx + 1 + (gz + 1) * G];
                            p.baseH[ii + kk * Chunk] = Mathf.Lerp(Mathf.Lerp(a, bb, tx), Mathf.Lerp(c, d, tx), tz);
                            if (WorldFile.Loaded && !Town.LiveAt(x0 + fx, z0 + fz) && WorldFile.Column(i0 + ii, k0 + kk, out int mt, out _)) p.baseH[ii + kk * Chunk] = MinY + mt * S;
                        }
                    }
                    p.roadNear = !p.nearValley && (Island.RoadDist(x0 + span * 0.5f, z0 + span * 0.5f) < 22f || Island.StreamDist(x0 + span * 0.5f, z0 + span * 0.5f) < 22f
                        || WorldGraph.LaneDist(x0 + span * 0.5f, z0 + span * 0.5f) < 26f || WorldGraph.RailDist(x0 + span * 0.5f, z0 + span * 0.5f) < 26f);
                    p.inValley = x0 + span > Town.VMinX - 4f && x0 < Town.VMinX + Town.VW + 4f && z0 + span > Town.VMinZ - 4f && z0 < Town.VMinZ + Town.VH + 4f;
                    // зона — и у страниц вокруг долины: на краю долины земля смешивается с островом
                    for (int gz = 0; gz < ZG; gz++)
                            for (int gx = 0; gx < ZG; gx++)
                                p.zone[gx + gz * ZG] = (byte)Island.ZoneAt(x0 + gx * 2f, z0 + gz * 2f);
                }
                pages[key] = p;
                if (pw.ElapsedMilliseconds > SlowPageMs) { SlowPageMs = pw.ElapsedMilliseconds; SlowPage = $"страница {MinX + i * S:0},{MinZ + k * S:0}: {pw.ElapsedMilliseconds} мс"; }
            }
            p.used = Time.unscaledTime;
            lastKey = key; lastPage = p;
            return p;
        }

        /// <summary>
        /// Дорогие для вида земли величины (расстояния до реки, дорог, воды, тропинок, улиц столицы, шум линии снега)
        /// плавные — их считаем по сетке 1 м страницы (17 × 17 узлов) и берём между узлами, а не для каждого из
        /// 4096 столбиков: в 14 раз меньше вызовов, а граница дороги или берега сдвигается меньше, чем на воксел.
        /// </summary>
        sealed class SurfNodes
        {
            public const int G = 17;
            public float x0, z0;
            public bool roads, town;
            public readonly float[] river = new float[G * G], riverHalf = new float[G * G], snow = new float[G * G];
            public readonly float[] road = new float[G * G], water = new float[G * G], waterH = new float[G * G], lane = new float[G * G], way = new float[G * G];
            public readonly float[] street = new float[G * G], streetDirt = new float[G * G], valley = new float[G * G];
            public readonly float[] roadW = new float[G * G], laneT = new float[G * G], rail = new float[G * G];

            public float Get(float[] a, float wx, float wz)
            {
                float fx = wx - x0, fz = wz - z0;
                int gx = fx <= 0 ? 0 : fx >= G - 1 ? G - 2 : (int)fx, gz = fz <= 0 ? 0 : fz >= G - 1 ? G - 2 : (int)fz;
                float tx = Mathf.Clamp01(fx - gx), tz = Mathf.Clamp01(fz - gz);
                int i = gx + gz * G;
                float a0 = a[i] + (a[i + 1] - a[i]) * tx, a1 = a[i + G] + (a[i + G + 1] - a[i + G]) * tx;
                return a0 + (a1 - a0) * tz;
            }

            public void Fill(float px, float pz, bool roadsNear, bool hasTown)
            {
                x0 = px; z0 = pz; roads = roadsNear; town = hasTown;
                for (int gz = 0; gz < G; gz++)
                    for (int gx = 0; gx < G; gx++)
                    {
                        int i = gx + gz * G;
                        float x = x0 + gx, z = z0 + gz;
                        river[i] = Island.RiverDist(x, z);
                        riverHalf[i] = Island.RiverHalf(z);
                        snow[i] = SnowLineAt(x, z);
                        if (roads)
                        {
                            // пути — расстоянием до края (ширина у каждого своя, по трафику)
                            road[i] = RoadEdgeW(x, z, out roadW[i]);
                            water[i] = Island.WaterNear(x, z, out float wh);
                            waterH[i] = wh;
                            lane[i] = WorldGraph.LaneEdge(x, z, out laneT[i], out _);
                            rail[i] = WorldGraph.RailDist(x, z, out _, out int rm) + (rm == 0 ? 0f : 99f);
                            way[i] = Mathf.Min(road[i] + 1.7f, rail[i]);
                        }
                        if (town) { street[i] = Landmarks.StreetEdge(x, z, 3f, out bool sd); streetDirt[i] = sd ? 1f : 0f; }
                        valley[i] = Island.ValleyWeight(x, z);
                    }
            }
        }

        /// <summary>
        /// Линия снега: не одна высота по всему острову, а живая — волнами (±8 м), на северных склонах ниже, на южных
        /// выше (солнце съедает снег).
        /// </summary>
        public static float SnowLineAt(float x, float z)
        {
            float n = (Island.Fbm(x, z, 3, 0.011f) - 0.5f) * 16f;
            float dz = Island.BaseHeight(x, z + 3f) - Island.BaseHeight(x, z - 3f); // > 0 — склон поднимается к северу (смотрит на юг)
            return Island.SnowLine + n + Mathf.Clamp(dz * 0.9f, -5f, 5f);
        }

        /// <summary>Сколько метров до края воды (река, ручей, озеро); далеко — много.</summary>
        static float WaterEdge(float wx, float wz)
        {
            float e = RiverD(wx, wz) - RiverH(wx, wz);
            float wn, wh;
            if (nodes != null && nodes.roads) { wn = nodes.Get(nodes.water, wx, wz); wh = nodes.Get(nodes.waterH, wx, wz); }
            else wn = Island.WaterNear(wx, wz, out wh);
            e = Mathf.Min(e, wn - wh);
            float ld = Island.LakeDist(wx, wz);
            if (ld < 1.6f) e = Mathf.Min(e, (ld - 1f) * 70f);
            return e;
        }

        static SurfNodes nodes; // пока заполняется страница острова — её узлы, иначе null (считаем напрямую)
        readonly SurfNodes nodeBuf = new SurfNodes();

        /// <summary>Страница с посчитанными столбиками (верх и вид поверхности).</summary>
        Page Filled(int i, int k)
        {
            var p = PageAt(i, k);
            if (!p.filled)
            {
                var fw = System.Diagnostics.Stopwatch.StartNew();
                p.filled = true;
                int i0 = (i / Chunk) * Chunk, k0 = (k / Chunk) * Chunk;
                {
                    if (!p.fromMap)
                    {
                        bool town = Landmarks.TownNear(MinX + i0 * S, MinZ + k0 * S, Chunk * S);
                        nodeBuf.Fill(MinX + i0 * S, MinZ + k0 * S, p.roadNear || p.nearValley, town);
                        nodes = nodeBuf;
                    }
                }
                try
                {
                    for (int kk = 0; kk < Chunk; kk++)
                        for (int ii = 0; ii < Chunk; ii++)
                            if (i0 + ii < NX && k0 + kk < NZ) FillColumn(i0 + ii, k0 + kk);
                }
                finally { nodes = null; }
                lastKey = -1;
                if (fw.ElapsedMilliseconds > SlowFillMs) { SlowFillMs = fw.ElapsedMilliseconds; SlowFill = $"заполнение {MinX + i * S:0},{MinZ + k * S:0}: {fw.ElapsedMilliseconds} мс"; }
            }
            return p;
        }

        /// <summary>Пока идёт запекание карты: дома игрока и правки в землю карты не попадают.</summary>
        bool bakingGround;

        /// <summary>
        /// Земля квадрата столбиков для карты мира (<c>-worldbake</c>): верх каждого столбика и байт вида (вид + оттенок × 32).
        /// Считается генераторами по всему острову, вместе с долиной. Страницы потом выгружаются.
        /// </summary>
        public void BakeGround(int i0, int k0, int n, short[] top, byte[] surf)
        {
            bakingGround = true;
            try
            {
                for (int pk = k0; pk < k0 + n; pk += Chunk)
                    for (int pi = i0; pi < i0 + n; pi += Chunk)
                    {
                        if (pi >= NX || pk >= NZ) continue;
                        int key = (pi / Chunk) * 1024 + pk / Chunk;
                        if (pages.TryGetValue(key, out var old)) old.filled = false;
                        bool had = old != null;
                        var p = Filled(pi, pk);
                        for (int kk = 0; kk < Chunk; kk++)
                            for (int ii = 0; ii < Chunk; ii++)
                            {
                                int d = (pi - i0 + ii) + (pk - k0 + kk) * n;
                                top[d] = p.top[ii + kk * Chunk];
                                surf[d] = (byte)(p.surf[ii + kk * Chunk] | (p.vari[ii + kk * Chunk] << 5));
                            }
                        if (!had) { pages.Remove(key); lastKey = -1; lastPage = null; } else p.filled = false;
                    }
            }
            finally { bakingGround = false; }
        }

        /// <summary>Страница задевает прямоугольник долины с запасом (там улицы, участки, ручей, переход к острову).</summary>
        static bool NearValleyRect(float x0, float z0, float span)
        {
            const float pad = 64f;
            return x0 + span > Town.VMinX - pad && x0 < Town.VMinX + Town.VW + pad && z0 + span > Town.VMinZ - pad && z0 < Town.VMinZ + Town.VH + pad;
        }

        int CI(int i) => i < 0 ? 0 : i >= NX ? NX - 1 : i;
        int CK(int k) => k < 0 ? 0 : k >= NZ ? NZ - 1 : k;
        float BaseH(int x, int z) { x = CI(x); z = CK(z); return PageAt(x, z).baseH[PIdx(x, z)]; }
        float Off(int i, int k) { var o = PageAt(i, k).offset; return o != null ? o[PIdx(i, k)] : 0f; }
        byte Pnt(int i, int k) { var o = PageAt(i, k).paint; return o != null ? o[PIdx(i, k)] : (byte)0; }
        void SetOff(int i, int k, float v) { var p = PageAt(i, k); if (p.offset == null) { if (v == 0f) return; p.offset = new float[Chunk * Chunk]; } p.offset[PIdx(i, k)] = v; }
        void SetPnt(int i, int k, byte v) { var p = PageAt(i, k); if (p.paint == null) { if (v == 0) return; p.paint = new byte[Chunk * Chunk]; } p.paint[PIdx(i, k)] = v; }
        int TopV(int i, int k) => Filled(i, k).top[PIdx(i, k)];
        Surf SurfV(int i, int k) => (Surf)Filled(i, k).surf[PIdx(i, k)];
        int VariV(int i, int k) => Filled(i, k).vari[PIdx(i, k)];
        Material mat;

        // номера хранятся в карте мира (5 бит): новые — только в конец, не больше 32
        // Flag…Straw — мощение площадей поселений, у каждого своё (Landmarks.Cultures)
        enum Surf : byte { Grass, Road, Curb, Gravel, Path, Sand, Plaza, Forest, Rock, Snow, Wild, Meadow, PathX, Field, Lavender, Blossom, Glow, Elder, Beach, Sunflower, Plowed, Pebble, Dirt, Heather,
            Flag, Boards, Petal, Shell, Slate, Mossy, Straw, SnowPath } // SnowPath — утоптанный снег (последний: вид — 5 бит)

        static Color H(string hex) { ColorUtility.TryParseHtmlString(hex, out var c); return c; }
        static readonly Color GrassA = H("#9ACB7C"), GrassB = H("#8BC071"), GrassC = H("#A9D488");
        static readonly Color Soil = H("#B8906F"), SoilDark = H("#A27D60"), Stone = H("#B7B5B8"), StoneDark = H("#9C9AA0");
        static readonly Color PathA = H("#E2D6C1"), PathB = H("#D4C6AE"), PathC = H("#C9BBA3");
        static readonly Color Water = H("#86BCE6"), WaterLight = H("#A9D2F0");
        static readonly Color LeafA = H("#86BD6E"), LeafB = H("#76B062"), LeafLight = H("#A3D18A");
        static readonly Color Pink = H("#F5A3C1"), Yellow = H("#F7DE7E"), Lilac = H("#C9B4E8"), White = H("#FFF9F0"), Orange = H("#E9A93E");
        static readonly Color RoadA = H("#CDBFAE"), RoadB = H("#BBAE9D"), RoadC = H("#D8CBB9"), RoadD = H("#C4B2A6"), Curb = H("#E6DDD0");
        static readonly Color PlazaA = H("#E3D3BE"), PlazaB = H("#CDB3A0"), Gravel = H("#DCCFB8"), GravelB = H("#CFC0A6");
        static readonly Color WildPink = H("#F3A6C4"), WildYellow = H("#F6DC74"), WildWhite = H("#FFF8EE"), WildBlue = H("#A9C3F0"), Moss = H("#7DB466"), Sand = H("#E3D2A8");
        static readonly Color ForestA = H("#6FA457"), ForestB = H("#7AAE5E"), Needles = H("#8A7A55"), Fern = H("#5E9448");
        static readonly Color RockA = H("#BDB8B4"), RockB = H("#A9A39E"), RockC = H("#C9C4BE"), SnowA = H("#F1F6FF"), SnowB = H("#DDE7F4"), SnowPathA = H("#D3DAE4"), SnowPathB = H("#C2CAD6");
        // остров: пляжи, поля, лаванда, светящийся мох, старый лес
        static readonly Color BeachA = H("#EEDFB8"), BeachB = H("#E3CF9F"), WheatA = H("#E8C25E"), WheatB = H("#D9AE47");
        static readonly Color LavA = H("#A68BD8"), LavB = H("#9478C6"), LavLeaf = H("#8FA67A");
        static readonly Color GlowMossA = H("#74A884"), GlowMossB = H("#669A7C"), GlowViolet = H("#9C7BD8"), GlowSpark = H("#8FE3D2");
        static readonly Color ElderA = H("#5E8E4E"), ElderB = H("#4F7F45");
        static readonly Color HeatherA = H("#B27BAE"), HeatherB = H("#9C6B9E"), HeatherLeaf = H("#7E9A62");
        static readonly Color SunPetal = H("#F4C430"), SunCore = H("#6B4A2A"), DirtA = H("#C9A97E"), RockWarm = H("#C7B09A");

        public static float Hash(int x, int y, int z)
        {
            unchecked
            {
                uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)z * 2246822519u;
                h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }

        static Color Vary(Color c, int x, int y, int z, float a = 0.045f)
        {
            float r = (Hash(x, y, z) - 0.5f) * 2f * a;
            return new Color(Mathf.Clamp01(c.r + r), Mathf.Clamp01(c.g + r * 0.9f), Mathf.Clamp01(c.b + r * 0.8f), 1f);
        }

        static Color Pick(int x, int y, int z, params Color[] cs) => cs[Mathf.Min(cs.Length - 1, (int)(Hash(x, y, z) * cs.Length))];

        public static float Height(float x, float z) => Town.Height(x, z);

        /// <summary>Цвет мощёной поверхности: камешки 2×2 вокселя со сдвигом рядов, на площади — кольца.</summary>
        static Color Paving(int x, int y, int z, float wx, float wz, bool plaza)
        {
            if (plaza)
            {
                float r = new Vector2(wx - Town.SquareCenter.x, wz - Town.SquareCenter.y).magnitude;
                if (r < Town.PlazaR)
                {
                    int ring = Mathf.FloorToInt(r / 0.75f);
                    float ang = Mathf.Atan2(wz - Town.SquareCenter.y, wx - Town.SquareCenter.x);
                    int seg = Mathf.FloorToInt((ang + Mathf.PI) / (Mathf.PI * 2f) * (8 + ring * 6));
                    Color baseC = ring % 2 == 0 ? PlazaA : PlazaB;
                    if (r > Town.PlazaR - 0.35f) baseC = Curb;
                    return Vary(baseC, seg, ring, 1, 0.035f);
                }
            }
            int bz = z >> 1;
            int bx = (x + (bz & 1)) >> 1;
            var c = Pick(bx, 0, bz, RoadA, RoadB, RoadC, RoadD);
            return Vary(c, x, y, z, 0.025f);
        }

        /// <summary>Неровные плиты мощения: ряды высотой size столбиков, у каждого ряда свой сдвиг и своя длина плит.</summary>
        static int Slab(int x, int z, int size, out bool joint)
        {
            int row = Mathf.FloorToInt(z / (float)size);
            int off = (int)(Hash(row, 71, 3) * size * 2f);
            int len = size + (int)(Hash(row, 72, 5) * size);
            int col = Mathf.FloorToInt((x + off) / (float)len);
            joint = (z - row * size) == 0 || ((x + off) - col * len) == 0;
            return col * 7919 + row;
        }

        static readonly Color FlagA = H("#D3CABC"), FlagB = H("#C2B8A9"), FlagC = H("#DCD4C7"), FlagJ = H("#A39A8E");
        static readonly Color BoardA = H("#A77B53"), BoardB = H("#93694A"), BoardC = H("#B88B60"), BoardJ = H("#6E4A2E");
        static readonly Color PetalA = H("#E9D9D7"), PetalB = H("#DDC9CA"), PetalJ = H("#C4AFB1");
        static readonly Color ShellA = H("#F4EEE3"), ShellB = H("#EAE1D0"), ShellJ = H("#D7CBB6");
        static readonly Color SlateA = H("#8E99A3"), SlateB = H("#7D8892"), SlateC = H("#A3ADB5"), SlateJ = H("#636C74");
        static readonly Color CobA = H("#A4A79E"), CobB = H("#8F948A"), StrawA = H("#E8C25E"), StrawB = H("#D9AE47");

        /// <summary>Мощение площадей поселений: у каждого — своё (плиты, доски, ракушечник, сланец…).</summary>
        static Color PlazaPaving(Surf s, int x, int y, int z)
        {
            switch (s)
            {
                case Surf.Flag: { int id = Slab(x, z, 3, out bool j); return j ? Vary(FlagJ, x, y, z, 0.02f) : Vary(Pick(id, 1, 0, FlagA, FlagB, FlagC), id, 2, 0, 0.02f); }
                case Surf.Boards:
                {
                    // доски вдоль x шириной в столбик, стыки вразбежку
                    int len = 6 + (int)(Hash(z, 73, 1) * 6f), off = (int)(Hash(z, 74, 1) * 12f);
                    bool seam = ((x + off) % len) == 0;
                    return seam ? Vary(BoardJ, x, y, z, 0.02f) : Vary(Pick((x + off) / len, 75, z, BoardA, BoardB, BoardC), x, y, z, 0.02f);
                }
                case Surf.Petal:
                {
                    if (Hash(x, 76, z) < 0.16f) return Vary(Hash(x, 77, z) > 0.5f ? Pink : WildPink, x, y, z, 0.03f); // лепестки
                    int id = Slab(x, z, 3, out bool j); return j ? Vary(PetalJ, x, y, z, 0.02f) : Vary(Pick(id, 3, 0, PetalA, PetalB), id, 4, 0, 0.02f);
                }
                case Surf.Shell:
                {
                    float hs = Hash(x, 78, z);
                    if (hs < 0.09f) return Vary(Pick(x, 79, z, H("#F2B8B0"), H("#A8D8E0"), H("#F6D9A0"), H("#E6C6E8")), x, y, z, 0.02f); // ракушки в камне
                    int id = Slab(x, z, 2, out bool j); return j ? Vary(ShellJ, x, y, z, 0.02f) : Vary(Pick(id, 5, 0, ShellA, ShellB), id, 6, 0, 0.015f);
                }
                case Surf.Slate: { int id = Slab(x, z, 4, out bool j); return j ? Vary(SlateJ, x, y, z, 0.02f) : Vary(Pick(id, 7, 0, SlateA, SlateB, SlateC), id, 8, 0, 0.02f); }
                case Surf.Mossy:
                {
                    int bz = z >> 1, bx = (x + (bz & 1)) >> 1;
                    if (Hash(x, 80, z) < 0.28f) return Vary(Hash(x, 81, z) > 0.5f ? Moss : Fern, x, y, z, 0.03f);
                    return Vary(Pick(bx, 82, bz, CobA, CobB), x, y, z, 0.025f);
                }
                default: // Straw: утоптанная земля, солома, камешки
                {
                    float hs = Hash(x, 83, z);
                    return Vary(hs < 0.22f ? (Hash(x, 84, z) > 0.5f ? StrawA : StrawB) : hs < 0.3f ? GravelB : DirtA, x, y, z, 0.03f);
                }
            }
        }

        // ---------- клетки под домами ----------

        float[,] houseFloor;   // высота пола первого этажа в клетке города (NaN — нет комнаты)
        const int Chunk = 64;

        bool InHouse(float x, float z, out float floor)
        {
            floor = 0;
            if (houseFloor == null) return false;
            int ix = Mathf.FloorToInt(x) - Town.MinX, iz = Mathf.FloorToInt(z) - Town.MinZ;
            if (ix < 0 || iz < 0 || ix >= Town.W || iz >= Town.H) return false;
            floor = houseFloor[ix, iz];
            return !float.IsNaN(floor);
        }

        bool InHouse(float x, float z) => InHouse(x, z, out _);

        /// <summary>Земля под комнатами первого этажа — чуть ниже пола (на своей высоте у каждого дома).</summary>
        public void SetLowered(RectInt rect, System.Func<int, int, float> roomFloor)
        {
            if (houseFloor == null)
            {
                houseFloor = new float[Town.W, Town.H];
                for (int i = 0; i < Town.W; i++) for (int k = 0; k < Town.H; k++) houseFloor[i, k] = float.NaN;
            }
            int n = Mathf.RoundToInt(1f / S);
            for (int x = rect.xMin; x < rect.xMax; x++)
                for (int z = rect.yMin; z < rect.yMax; z++)
                {
                    int ix = x - Town.MinX, iz = z - Town.MinZ;
                    if (ix < 0 || iz < 0 || ix >= Town.W || iz >= Town.H) continue;
                    float v = roomFloor(x, z);
                    float old = houseFloor[ix, iz];
                    if ((float.IsNaN(v) && float.IsNaN(old)) || v == old) continue;
                    houseFloor[ix, iz] = v;
                    if (!ready) continue;
                    int vx0 = Mathf.RoundToInt((x - MinX) / S), vz0 = Mathf.RoundToInt((z - MinZ) / S);
                    for (int i = vx0; i < vx0 + n; i++)
                        for (int k = vz0; k < vz0 + n; k++)
                            if (i >= 0 && k >= 0 && i < NX && k < NZ) FillColumn(i, k);
                    for (int dx = -1; dx <= n; dx += n + 1)
                        for (int dz = -1; dz <= n; dz += n + 1)
                        {
                            int i = Mathf.Clamp(vx0 + dx, 0, NX - 1), k = Mathf.Clamp(vz0 + dz, 0, NZ - 1);
                            Remesh((i / Chunk) * Chunk, (k / Chunk) * Chunk);
                        }
                }
        }

        // ---------- столбики ----------

        /// <summary>
        /// Зона столбика: клетка зоны (2 м) со сдвигом на соседнюю по хэшу — граница зон рассыпается по столбикам
        /// (без ступенек по 2 м). Сама карта зон на границах уже пятнистая (IslandGen).
        /// </summary>
        Zone JitZone(Page page, int x, int z)
        {
            int lx = ((x & (Chunk - 1)) >> 3) + (Hash(x, 61, z) < 0.3f ? -1 : Hash(x, 61, z) > 0.7f ? 1 : 0);
            int lz = ((z & (Chunk - 1)) >> 3) + (Hash(x, 62, z) < 0.3f ? -1 : Hash(x, 62, z) > 0.7f ? 1 : 0);
            return (Zone)page.zone[Mathf.Clamp(lx, 0, ZG - 1) + Mathf.Clamp(lz, 0, ZG - 1) * ZG];
        }

        void FillColumn(int x, int z)
        {
            float wx = MinX + (x + 0.5f) * S, wz = MinZ + (z + 0.5f) * S;
            float h;
            bool house = InHouse(wx, wz, out float floor) && !bakingGround;
            h = house ? floor - 0.25f : BaseH(x, z) + (bakingGround ? 0f : Off(x, z));
            int t = Mathf.Clamp(Mathf.RoundToInt((h - MinY) / S), 1, NY - 1);
            var page = PageAt(x, z);
            int pi = PIdx(x, z);
            page.top[pi] = (short)t;
            Surf s = Surf.Grass;
            byte vr = 255;
            if (!house && WorldFile.Loaded && (page.fromMap || !Town.LiveAt(wx, wz)) && WorldFile.Column(x, z, out _, out byte ms)) { s = (Surf)(ms & 31); vr = (byte)(ms >> 5); } // вид земли — из карты мира
            else if (!house && !page.nearValley)
            {
                float tY0 = MinY + t * S;
                float slope0 = Mathf.Abs(BaseH(x + 4, z) - BaseH(x - 4, z)) + Mathf.Abs(BaseH(x, z + 4) - BaseH(x, z - 4));
                int lx = (x & (Chunk - 1)) >> 3, lz = (z & (Chunk - 1)) >> 3;
                page = PageAt(x, z);
                s = IslandSurf(JitZone(page, x, z), wx, wz, tY0, slope0, Hash(x, 41, z), x, z, page.roadNear);
            }
            else if (!house)
            {
                // Лисья Долина — по тем же правилам, что весь остров (IslandSurf: пути по трафику, снег по своей линии,
                // скалы на кручах, луга); своё у неё только то, что есть и у других поселений: площадь (участок площади
                // и рынка), берег ручья и пруда, сами участки (свой двор — газон)
                bool inV = page.inValley;
                int lotId = inV ? Town.LotIdAt(wx, wz) : -1;
                var kind = lotId >= 0 ? Town.Lots[lotId].kind : LotKind.Home;
                bool square = lotId >= 0 && (kind == LotKind.Square || kind == LotKind.Market);
                bool bank = inV && (Town.CreekDist(wx, wz) < Town.Creek.half + 0.9f || Town.PondDist(wx, wz) < Town.PondR + 0.9f);
                float tY = MinY + t * S;
                float slope = Mathf.Abs(BaseH(x + 4, z) - BaseH(x - 4, z)) + Mathf.Abs(BaseH(x, z + 4) - BaseH(x, z - 4));
                if (square) s = kind == LotKind.Square ? Surf.Plaza : Surf.Road;
                else if (tY < -0.3f || (bank && tY < 0.1f)) s = Surf.Sand;
                else if (Town.CreekDistT(wx, wz, out _) < Town.Creek.half + 0.7f) s = Surf.Pebble; // русло ручья: галька под водой
                else if (lotId >= 0 && !Landmarks.EmptyLot(Town.Lots[lotId])) s = tY > SnowLineAt(wx, wz) ? Surf.Snow : Surf.Grass; // свой двор — газон (подстилка — под кронами, при запекании)
                else s = IslandSurf(JitZone(page, x, z), wx, wz, tY, slope, Hash(x, 41, z), x, z, true);
            }
            byte pv = bakingGround ? (byte)0 : Pnt(x, z);
            if (!house && pv != 0)
            {
                switch ((Paint)pv)
                {
                    case Paint.Road: s = Surf.Road; break;
                    case Paint.Stones: s = Surf.Path; break;
                    case Paint.StonesX: s = Surf.PathX; break;
                    case Paint.Path: s = Surf.Gravel; break;
                    case Paint.Forest: s = Surf.Forest; break;
                    case Paint.Grass: s = Hash(x, 77, z) < 0.03f ? Surf.Wild : Surf.Grass; vr = 255; break;
                }
            }
            // у дорог бортика нет: «обводка» бросалась в глаза там, где дорога переходит в тропу без неё
            page = PageAt(x, z);
            page.surf[pi] = (byte)s;
            page.vari[pi] = vr != 255 && (pv == 0 || house) ? vr : Variant(s, wx, wz, x, z);
        }

        /// <summary>
        /// Вид земли на острове по зоне: пляжи, снег и скалы в горах, поля пшеницы и лаванды, лепестки на Цветущих
        /// холмах, светящийся мох Мшистого леса, лесная подстилка Старолесья, луга с цветами — всё остальное.
        /// </summary>
        // правки земли (кисть, отмена) пересчитывают столбики без узлов страницы — тогда считаем напрямую
        // пути — расстояние до края (на пути — меньше нуля)
        static float NodeRoad(float wx, float wz) => nodes != null && nodes.roads ? nodes.Get(nodes.road, wx, wz) : RoadEdgeW(wx, wz, out _);
        static float NodeLane(float wx, float wz) => nodes != null && nodes.roads ? nodes.Get(nodes.lane, wx, wz) : WorldGraph.LaneEdge(wx, wz);
        static float NodeRail(float wx, float wz) => nodes != null && nodes.roads ? nodes.Get(nodes.rail, wx, wz) : WorldGraph.RailDist(wx, wz);

        static float RoadEdgeW(float x, float z, out float w)
        {
            float e = Island.RoadEdge(x, z, out _);
            w = e < 50f ? Island.RoadDist(x, z) - e : 1.7f; // половина ширины в ближайшей точке
            return e;
        }
        static float NodeValley(float wx, float wz) => nodes != null ? nodes.Get(nodes.valley, wx, wz) : Island.ValleyWeight(wx, wz);

        static float RiverD(float wx, float wz) => nodes != null ? nodes.Get(nodes.river, wx, wz) : Island.RiverDist(wx, wz);
        static float RiverH(float wx, float wz) => nodes != null ? nodes.Get(nodes.riverHalf, wx, wz) : Island.RiverHalf(wz);

        static Surf IslandSurf(Zone zn, float wx, float wz, float tY, float slope, float hash, int x, int z, bool roadNear = false)
        {
            if (tY < -0.3f) return Surf.Sand;
            float snow = nodes != null ? nodes.Get(nodes.snow, wx, wz) : SnowLineAt(wx, wz);
            bool snowy = tY > snow - 3f; // дороги и тропинки в снегу — утоптанные, бурые: светлый щебень на снегу не виден
            if (tY > 0.1f && (nodes != null ? nodes.town : Landmarks.TownNear(wx, wz, 0f)))
            {
                // поселения: площадь (в деревне — луг), мощёные улицы столицы, грунтовые деревенские
                // площадь — мощёная, у каждого поселения по-своему (по ней ходят все — травой не зарастает)
                float pe = Landmarks.PlazaEdge(wx, wz, out int pc);
                if (pe < 0f) return (Surf)Landmarks.PlazaSurf(pc); // без «обводки»: бордюр по краю площади ничего не значил и выделял её из окружения
                if (zn == Zone.Capital && RiverD(wx, wz) < RiverH(wx, wz) + 2.2f && tY > -0.3f) return Surf.Curb; // каменные набережные
                // улицы — не отдельный слой: это пути по трафику (ниже), в городе, где мостят, — мостовая
            }
            if (roadNear && zn != Zone.Sea)
            {
                // пути: вид — от трафика (утоптанность) и крутизны, а не от зоны: дорога, перешедшая из вереска в окрестности
                // столицы, не становится мощёной на сотню метров (мостят только улицы поселений — их ведёт поселение)
                bool nr = nodes != null && nodes.roads;
                float rw = 1.7f, lt = 1f;
                float re = nr ? nodes.Get(nodes.road, wx, wz) : RoadEdgeW(wx, wz, out rw);
                float le = nr ? nodes.Get(nodes.lane, wx, wz) : WorldGraph.LaneEdge(wx, wz, out lt, out _);
                if (nr) { rw = nodes.Get(nodes.roadW, wx, wz); lt = nodes.Get(nodes.laneT, wx, wz); }
                // край пути — неровный (трава заходит на обочину, тропа местами шире)
                float jag = (Mathf.PerlinNoise(wx * 0.9f + 7f, wz * 0.9f) - 0.5f) * 0.45f + (hash - 0.5f) * 0.2f;
                re += jag; le += jag;
                // стык тропы с дорогой — плавным скруглением (гладкий минимум расстояний), одним покрытием с дорогой
                float kf = 1.6f, hf = Mathf.Max(kf - Mathf.Abs(re - le), 0f) / kf;
                float fillet = Mathf.Min(re, le) - hf * hf * kf * 0.25f;
                // в городе, где мостят улицы (столица, Лисья Долина), оживлённый путь — мостовая
                bool paveHere = tY > 0.1f && (nodes != null ? nodes.town : Landmarks.TownNear(wx, wz, 0f)) || zn == Zone.Valley;
                if (paveHere && (re < 0f && rw >= 1.0f || le < 0f && lt >= 20f))
                {
                    var cul = Landmarks.Def((int)Landmarks.CultureAt(new Vector2(wx, wz)));
                    if (cul.plaza == 6) return Surf.Road;
                }
                if (tY > 0.1f && (re < 0f || fillet < 0f && re < le + 1f))
                {
                    // дорога: чем больше по ней ездят, тем больше щебня (её подсыпают), тихая — грунтовая колея
                    if (tY > snow - 1f) return hash < 0.2f ? Surf.Pebble : Surf.SnowPath; // в снегу — укатанный снег
                    if (snowy) return hash < 0.25f ? Surf.Pebble : Surf.Dirt;
                    float gravel = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.2f, 2.4f, rw));
                    if (slope > 1.6f) return hash < 0.2f ? Surf.Pebble : Surf.Gravel; // на круче — каменистая
                    return hash < 0.3f + gravel * 0.55f ? Surf.Gravel : Surf.Dirt;
                }
                float wn, wh;
                if (nr) { wn = nodes.Get(nodes.water, wx, wz); wh = nodes.Get(nodes.waterH, wx, wz); }
                else wn = Island.WaterNear(wx, wz, out wh);
                if (wn < wh + (tY < 0.4f ? 2.5f : 0.8f)) return Surf.Pebble; // галька в руслах
                if (tY > 0.1f && le < 0f)
                {
                    // тропа: где ходят редко — примятая трава с проплешинами, где часто — сплошная утоптанная земля
                    float worn = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.2f, 15f, lt));
                    // у тропы своя основа: в снегу — снег (тропа — утоптанный снег), на пляже и дюнах — песок, иначе трава
                    bool snowGround = tY > snow - 1f, sandGround = (zn == Zone.Coast || zn == Zone.Sunshell) && tY < 1.9f;
                    Surf around = snowGround ? Surf.Snow : sandGround ? Surf.Beach : Surf.Grass;
                    if (le > -0.35f && hash > 0.45f + 0.55f * worn) return around;
                    if (hash < (1f - worn) * 0.45f) return around == Surf.Grass && hash < (1f - worn) * 0.15f ? Surf.Wild : around;
                    if (snowGround) return Surf.SnowPath;
                    if (sandGround) return Surf.Sand;
                    if (snowy) return hash < 0.3f ? Surf.Pebble : Surf.Dirt;
                    if (slope > 1.4f) return hash < 0.35f ? Surf.Pebble : Surf.Gravel; // на круче — каменистая, не бурая полоса по скале
                    return hash < 0.12f + 0.25f * Mathf.InverseLerp(25f, 120f, lt) ? Surf.Gravel : Surf.Dirt;
                }
            }
            float river = RiverD(wx, wz);
            if (tY > -0.1f && river < RiverH(wx, wz) + 0.6f) return Surf.Pebble; // горная часть реки: галечное дно
            if (Town.CreekDistT(wx, wz, out _) < Town.Creek.half + 0.7f) return Surf.Pebble; // исток ручья долины — на острове: дно галькой, а не травой под водой
            if (tY > snow)
            {
                // на крутых скалах снег не держится — голый камень; на пологом — снег
                if (slope > 2.6f || slope > 1.9f && hash < 0.45f) return Surf.Rock;
                return Surf.Snow;
            }
            if (zn == Zone.Frostpeak && tY > snow - 8f)
            {
                // у линии снега — не ровная граница, а пятна снега в ложбинах и на пологом, осыпи и камни между ними
                float patch = Mathf.PerlinNoise(wx * 0.07f + 31f, wz * 0.07f - 7f) * 0.75f + Mathf.PerlinNoise(wx * 0.25f, wz * 0.25f) * 0.25f;
                if (slope < 1.7f && patch > 0.35f + (snow - tY) / 8f * 0.5f) return Surf.Snow;
                if (slope > 2.2f) return Surf.Rock;
                return hash < 0.3f ? Surf.Gravel : hash < 0.42f ? Surf.Rock : hash < 0.55f ? Surf.Wild : Surf.Grass;
            }
            if (slope > 3.4f || slope > 2.2f && (zn == Zone.Frostpeak || zn == Zone.Crystal || zn == Zone.Cape))
            {
                // откосы выемок и насыпей дорог и рельсов — травяные (их насыпали и засеяли), а не голая скала
                float wd = nodes == null ? Mathf.Min(Island.RoadDist(wx, wz), WorldGraph.RailDist(wx, wz)) : nodes.roads ? nodes.Get(nodes.way, wx, wz) : 99f;
                // береговой откос, прорезанный водой (озеро, река, ручей), — травяной, у воды галька: полоса
                // скальных пластов вдоль берега озера смотрелась бетонной стенкой
                if (zn != Zone.Frostpeak && zn != Zone.Crystal)
                {
                    float bw = Island.WaterNear(wx, wz, out float bhalf, out float bsurf, out _);
                    if (bw > bhalf + 5f) bsurf = 0f; // далеко от рек — уровень моря и озера
                    if ((bw < bhalf + 5f && tY < bsurf + 4f) || (Island.LakeDist(wx, wz) < 1.3f && tY < 3.5f))
                        return tY < bsurf + 0.6f ? Surf.Pebble : hash < 0.2f ? Surf.Wild : Surf.Grass;
                }
                if (wd > 7f || zn == Zone.Frostpeak && tY > snow - 8f) return Surf.Rock;
                // откос самой выемки или насыпи: внизу — трава, в горах — щебень (не бурая подстилка леса)
                return zn == Zone.Frostpeak || zn == Zone.Crystal || zn == Zone.Highlands || zn == Zone.Cape ? Surf.Gravel : Surf.Grass;
            }
            if (tY < 0.15f && river < 9f) return Surf.Sand;
            if (zn == Zone.Cape && tY < 0.9f && slope < 1.3f) return Surf.Beach; // бухточки островков и мыса — пляжик у воды, у скал — нет
            // Солнечный берег: у воды — пляж, выше — дюны, заросшие травой пятнами (а не пустыня на сотню метров вглубь)
            if (zn == Zone.Sunshell && tY >= 1.3f) return tY < 1.9f && hash < 0.45f ? Surf.Beach : hash < 0.2f ? Surf.Wild : Surf.Grass;
            if (zn == Zone.Coast || zn == Zone.Sunshell || zn == Zone.Sea) return tY < 1.4f ? Surf.Beach : Surf.Grass;
            if (zn == Zone.Lake && tY < 0.2f) return Surf.Sand; // дальше — луг, как вокруг (не ровная светлая трава с краем)
            switch (zn)
            {
                case Zone.Fields:
                {
                    float yard = Landmarks.HamletEdge(wx, wz);
                    if (yard < 0f) return hash < 0.12f ? Surf.Wild : Surf.Grass; // у хутора — двор и лужайка, а не пашня
                    // поля лоскутами разной формы: пшеница, лаванда, подсолнухи, пашня, пастбища; межи — трава (и вокруг двора).
                    // Дороги и тропинки — тоже межи: идут между полями с обочиной, а не по пашне; у воды — луговая полоса
                    // (берег заливает, там ивы и камыш, а не борозды до самого песка)
                    int id = Island.FieldCell(wx, wz, out float border, out Vector2 site);
                    border = Mathf.Min(border, yard);
                    border = Mathf.Min(border, Mathf.Min(NodeLane(wx, wz) - 1f, NodeRoad(wx, wz) - 1.7f));
                    // рельсы — тоже межа: вдоль них полоса травы, поле начинается за ней (не колосья под шпалами)
                    border = Mathf.Min(border, NodeRail(wx, wz) - WorldGraph.RailHalf - 3f);
                    border = Mathf.Min(border, WaterEdge(wx, wz) - 9f);
                    border = Mathf.Min(border, (tY - 2.2f) * 4f); // у моря (низина у пляжа) — луг, а не обрывок поля на песке
                    if (border < 0.75f) return border < 0.35f && hash < 0.5f ? Surf.Wild : Surf.Grass;
                    // поле целиком на круче — пастбище (не пашут поперёк холма клочьями), отдельная круча в поле — трава
                    if (slope > 3f) return Surf.Grass;
                    float crop = Hash(id, 91, 7);
                    if (Island.FieldInfo(id, site).x > 0.15f) return crop < 0.55f ? Surf.Meadow : hash < 0.15f ? Surf.Wild : Surf.Grass;
                    return crop < 0.36f ? Surf.Field : crop < 0.54f ? Surf.Lavender : crop < 0.68f ? Surf.Sunflower : crop < 0.8f ? Surf.Plowed : Surf.Meadow;
                }
                case Zone.Blossom: return hash < 0.28f ? Surf.Blossom : Surf.Grass;
                case Zone.Mosslight: return hash < 0.8f ? Surf.Glow : Surf.Forest;
                case Zone.Elderwood: return hash < 0.75f ? Surf.Elder : Surf.Forest;
                case Zone.Frostpeak: return tY > snow - 6f && hash < 0.35f ? Surf.Rock : hash < 0.55f ? Surf.Forest : Surf.Grass;
                case Zone.Crystal: return hash < 0.22f ? Surf.Rock : hash < 0.3f ? Surf.Wild : Surf.Grass;
                case Zone.Cape: return hash < 0.15f ? Surf.Rock : Surf.Grass;
                case Zone.Highlands:
                {
                    // вереск растёт куртинами (кусты по 1–5 м), между ними — трава и камни, а не россыпь «конфетти»
                    float clump = Mathf.PerlinNoise(wx * 0.32f + 17f, wz * 0.32f - 5f) * 0.7f + Mathf.PerlinNoise(wx * 0.09f, wz * 0.09f + 3f) * 0.3f;
                    if (clump > 0.5f + (hash - 0.5f) * 0.08f) return Surf.Heather;
                    return hash < 0.06f ? Surf.Rock : hash < 0.14f ? Surf.Wild : Surf.Grass;
                }
                case Zone.Birchwood: return hash < 0.28f ? Surf.Forest : hash < 0.38f ? Surf.Wild : Surf.Grass;
            }
            float meadow = Mathf.PerlinNoise(wx * 0.11f + 40f, wz * 0.11f + 9f);
            return meadow > 0.58f && Hash(x, 77, z) < (meadow - 0.58f) * 0.5f ? Surf.Wild : Surf.Grass;
        }

        /// <summary>
        /// Номер борозды на поле: у каждого поля свой наклон рядов (вдоль поля, а не по сторонам света),
        /// ряды чуть изгибаются, как от настоящего плуга.
        /// </summary>
        static int Row(float wx, float wz, float width)
        {
            int id = Island.FieldCell(wx, wz, out _, out Vector2 site);
            float a = Hash(id, 92, 3) * Mathf.PI;
            var fi = Island.FieldInfo(id, site);
            // на склоне пашут поперёк него (по горизонтали), на ровном — как удобнее
            var dir = Vector2.Lerp(new Vector2(Mathf.Cos(a), Mathf.Sin(a)), new Vector2(fi.y, fi.z), Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.025f, 0.07f, fi.x)));
            if (dir.sqrMagnitude < 1e-4f) dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            dir.Normalize();
            float u = wx * dir.x + wz * dir.y + (Mathf.PerlinNoise(wx * 0.035f + id * 0.37f, wz * 0.035f) - 0.5f) * 5f;
            return ((Mathf.FloorToInt(u / width) % 6) + 6) % 6;
        }

        /// <summary>
        /// Оттенок столбика для карты (0–7): у полей — номер ряда пашни, у скал — сдвиг пластов, у остального —
        /// пятно травы (биты 0–1) и половинка подстилки леса (бит 2). Считается при запекании; в игре — из карты.
        /// </summary>
        static byte Variant(Surf s, float wx, float wz, int x, int z)
        {
            switch (s)
            {
                case Surf.Field: case Surf.Lavender: case Surf.Sunflower: case Surf.Plowed: return (byte)Row(wx, wz, 0.5f);
                case Surf.Rock: return (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.PerlinNoise(wx * 0.02f, wz * 0.02f) * 7f), 0, 7);
                default:
                {
                    float patch = Mathf.PerlinNoise(wx * 0.25f, wz * 0.25f);
                    int v = patch > 0.62f ? 2 : patch < 0.38f ? 1 : 0;
                    if (Mathf.PerlinNoise(wx * 0.3f, wz * 0.3f) > 0.5f) v |= 4;
                    return (byte)v;
                }
            }
        }

        bool NearPaint(int x, int z)
        {
            for (int f = 2; f < 6; f++)
            {
                int i = x + N[f].x, k = z + N[f].z;
                if (i >= 0 && k >= 0 && i < NX && k < NZ && Pnt(i, k) != 0) return true;
            }
            return false;
        }

        bool RoadCol(int i, int k)
        {
            if (i < 0 || k < 0 || i >= NX || k >= NZ) return true;
            byte pv = Pnt(i, k);
            if (pv != 0) return pv == (byte)Paint.Road;
            float wx = MinX + (i + 0.5f) * S, wz = MinZ + (k + 0.5f) * S;
            if (InHouse(wx, wz)) return true;
            int lot = Town.LotIdAt(wx, wz);
            if (lot >= 0 && (Town.Lots[lot].kind == LotKind.Square || Town.Lots[lot].kind == LotKind.Market)) return true;
            int sk = Town.StreetKind(wx, wz);
            return sk == 1 || sk == 2;
        }

        // ---------- покраска земли: дороги, тропинки, газон, подлесок ----------

        public enum Paint : byte { None, Road, Path, Grass, Forest, Stones, StonesX }
        byte[,] paint;

        // ---------- отмена: журнал столбиков за мазок кисти ----------

        /// <summary>Пока не null — запоминаем прежнее состояние каждого изменённого столбика (x — смещение высоты, y — покраска).</summary>
        public Dictionary<int, Vector2> undoLog;

        void LogColumn(int i, int k)
        {
            if (undoLog == null) return;
            int idx = i * NZ + k;
            if (!undoLog.ContainsKey(idx)) undoLog[idx] = new Vector2(Off(i, k), Pnt(i, k));
        }

        public Vector2 ColumnState(int idx) => new Vector2(Off(idx / NZ, idx % NZ), Pnt(idx / NZ, idx % NZ));

        /// <summary>Вернуть столбикам состояние; возвращает затронутый прямоугольник (в клетках мира).</summary>
        public RectInt SetColumns(List<(int idx, Vector2 state)> cols)
        {
            int i0 = int.MaxValue, i1 = int.MinValue, k0 = int.MaxValue, k1 = int.MinValue;
            foreach (var (idx, st) in cols)
            {
                int i = idx / NZ, k = idx % NZ;
                SetOff(i, k, st.x);
                SetPnt(i, k, (byte)Mathf.RoundToInt(st.y));
                i0 = Mathf.Min(i0, i); i1 = Mathf.Max(i1, i); k0 = Mathf.Min(k0, k); k1 = Mathf.Max(k1, k);
            }
            if (i0 > i1) return new RectInt(0, 0, 0, 0);
            for (int i = Mathf.Max(0, i0 - 1); i <= Mathf.Min(NX - 1, i1 + 1); i++)
                for (int k = Mathf.Max(0, k0 - 1); k <= Mathf.Min(NZ - 1, k1 + 1); k++)
                    FillColumn(i, k);
            for (int cx = (Mathf.Max(0, i0 - 1) / Chunk) * Chunk; cx <= Mathf.Min(NX - 1, i1 + 1); cx += Chunk)
                for (int cz = (Mathf.Max(0, k0 - 1) / Chunk) * Chunk; cz <= Mathf.Min(NZ - 1, k1 + 1); cz += Chunk)
                    Remesh(cx, cz);
            float x0 = MinX + i0 * S, x1 = MinX + (i1 + 1) * S, z0 = MinZ + k0 * S, z1 = MinZ + (k1 + 1) * S;
            foreach (var f in flowers)
                if (f.go != null && f.p.x > x0 - 1 && f.p.x < x1 + 1 && f.p.z > z0 - 1 && f.p.z < z1 + 1)
                    f.go.transform.position = new Vector3(0, GroundAt(f.p.x, f.p.z), 0);
            return new RectInt(Mathf.FloorToInt(x0) - 2, Mathf.FloorToInt(z0) - 2, Mathf.CeilToInt(x1 - x0) + 4, Mathf.CeilToInt(z1 - z0) + 4);
        }

        public bool IsRoad(float wx, float wz)
        {
            var surface = PaintAt(wx, wz);
            return surface != Paint.None ? surface == Paint.Road : Town.OnRoad(wx, wz);
        }

        internal Paint PaintAt(float wx, float wz)
        {
            int i = Mathf.FloorToInt((wx - MinX) / S), k = Mathf.FloorToInt((wz - MinZ) / S);
            return i >= 0 && k >= 0 && i < NX && k < NZ ? (Paint)Pnt(i, k) : Paint.None;
        }

        /// <summary>Кисть покраски: края кисти чуть рваные, чтобы дорожки не выглядели нарисованными по линейке.</summary>
        public bool PaintBrush(Vector3 p, float radius, Paint v, bool spray = false,
            System.Func<float, float, bool> allow = null, Vector3? from = null)
        {
            var a = from.GetValueOrDefault(p);
            var span = new Vector2(p.x - a.x, p.z - a.z);
            float length = span.sqrMagnitude;
            int i0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, p.x) - radius - MinX) / S));
            int i1 = Mathf.Min(NX - 1, Mathf.CeilToInt((Mathf.Max(a.x, p.x) + radius - MinX) / S));
            int k0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.z, p.z) - radius - MinZ) / S));
            int k1 = Mathf.Min(NZ - 1, Mathf.CeilToInt((Mathf.Max(a.z, p.z) + radius - MinZ) / S));
            bool paving = v == Paint.Stones || v == Paint.StonesX;
            bool changed = false;
            for (int i = i0; i <= i1; i++)
                for (int k = k0; k <= k1; k++)
                {
                    float wx = MinX + (i + 0.5f) * S, wz = MinZ + (k + 0.5f) * S;
                    var q = new Vector2(wx - a.x, wz - a.z);
                    if (length > 0.001f) q -= span * Mathf.Clamp01(Vector2.Dot(q, span) / length);
                    float d = q.magnitude;
                    if (d > radius - (v == Paint.Road || paving || v == Paint.None ? 0f : Hash(i, 61, k) * 0.35f) || InHouse(wx, wz)) continue;
                    if (paving && IsWaterColumn(i, k) || allow != null && !allow(wx, wz)) continue;
                    byte cur = Pnt(i, k);
                    if (v == Paint.None && cur != (byte)Paint.Stones && cur != (byte)Paint.StonesX) continue;
                    // спрей: редкие точки, гуще к середине — мягкий переход (как опушка между газоном и подлеском)
                    if (spray && Random.value > 0.18f * (1f - d / radius) + 0.02f) continue;
                    if (cur == (byte)v) continue;
                    LogColumn(i, k);
                    SetPnt(i, k, (byte)v);
                    FillColumn(i, k);
                    changed = true;
                }
            if (!changed) return false;
            // соседи по краю — бортики могли появиться или исчезнуть
            for (int i = Mathf.Max(0, i0 - 1); i <= Mathf.Min(NX - 1, i1 + 1); i++)
                for (int k = Mathf.Max(0, k0 - 1); k <= Mathf.Min(NZ - 1, k1 + 1); k++)
                    if (i == i0 - 1 || i == i1 + 1 || k == k0 - 1 || k == k1 + 1) FillColumn(i, k);
            for (int cx = (Mathf.Max(0, i0 - 1) / Chunk) * Chunk; cx <= Mathf.Min(NX - 1, i1 + 1); cx += Chunk)
                for (int cz = (Mathf.Max(0, k0 - 1) / Chunk) * Chunk; cz <= Mathf.Min(NZ - 1, k1 + 1); cz += Chunk)
                    Remesh(cx, cz);
            return true;
        }

        /// <summary>Покраска для сохранения: (столбик x, столбик z, вид) — только правленые страницы.</summary>
        public List<Vector3> PaintData()
        {
            var l = new List<Vector3>();
            foreach (var kv in pages)
            {
                if (kv.Value.paint == null) continue;
                int i0 = (kv.Key / 1024) * Chunk, k0 = (kv.Key % 1024) * Chunk;
                for (int j = 0; j < Chunk * Chunk; j++)
                    if (kv.Value.paint[j] != 0) l.Add(new Vector3(i0 + (j & (Chunk - 1)), k0 + j / Chunk, kv.Value.paint[j]));
            }
            return l;
        }

        /// <summary>Загрузить покраску; shift — сдвиг индексов у сохранений из прежнего, маленького мира.</summary>
        public void LoadPaint(List<Vector3> data, Vector2Int shift = default)
        {
            foreach (var pg in pages.Values) pg.paint = null;
            if (data != null)
                foreach (var d in data)
                {
                    int i = (int)d.x + shift.x, k = (int)d.y + shift.y;
                    if (i >= 0 && k >= 0 && i < NX && k < NZ) SetPnt(i, k, (byte)Mathf.Clamp((int)d.z, 0, 6));
                }
            Invalidate();
        }

        /// <summary>Все страницы посчитать заново (после загрузки правок): столбики — при следующем обращении.</summary>
        void Invalidate()
        {
            foreach (var pg in pages.Values) pg.filled = false;
            var keys = new List<Vector2Int>(chunks.Keys);
            foreach (var k in keys) Remesh(k.x, k.y);
        }

        /// <summary>Цвет воксела: верх — по виду поверхности, ниже — земля, ещё ниже — камень.</summary>

        Color32 ColorAt(int x, int y, int z, int t, Surf s, int vr)
        {
            BenchProbe.Hit(WorldSource.GroundColor, WorldStep.Generate);
            int depth = t - 1 - y;
            if (s == Surf.Snow) return depth < 2 ? Vary(depth == 0 ? SnowA : SnowB, x, y, z, 0.02f) : Vary(Hash(x, y, z) > 0.5f ? RockA : RockB, x, y, z, 0.03f);
            if (s == Surf.Rock)
            {
                // слои породы: полосы по высоте, слегка волнистые — как у настоящих скал
                float band = y * 0.11f + vr * (1.5f / 7f); // пласты толще и спокойнее (~2 м)
                int layer = Mathf.FloorToInt(band) % 6;
                var rc = layer == 0 || layer == 3 ? RockA : layer == 1 || layer == 4 ? RockB : layer == 2 ? RockC : Color.Lerp(RockA, RockWarm, 0.5f);
                return Vary(rc, x, y, z, 0.03f);
            }
            if (depth == 0)
            {
                float wx = MinX + (x + 0.5f) * S, wz = MinZ + (z + 0.5f) * S;
                switch (s)
                {
                    case Surf.Road: return Paving(x, y, z, wx, wz, false);
                    case Surf.Plaza: return Paving(x, y, z, wx, wz, true);
                    case Surf.Curb: return Vary(Curb, x, y, z, 0.025f);
                    case Surf.Gravel: return Vary(Hash(x, 3, z) > 0.5f ? Gravel : GravelB, x, y, z, 0.03f);
                    case Surf.PathX: return ((x >> 1) % 3 == 2) ? Vary(GrassA, x, y, z) : Vary(Pick(x >> 1, 0, z >> 1, PathA, PathB, PathC), x, y, z, 0.02f);
                    case Surf.Path: return ((z >> 1) % 3 == 2) ? Vary(GrassA, x, y, z) : Vary(Pick(x >> 1, 0, z >> 1, PathA, PathB, PathC), x, y, z, 0.02f);
                    case Surf.Sand: return Vary(Hash(x, 9, z) > 0.7f ? Moss : Sand, x, y, z, 0.03f);
                    case Surf.Forest:
                    {
                        float hsh = Hash(x, 11, z);
                        return Vary(hsh > 0.9f ? Needles : hsh > 0.8f ? Fern : (vr & 4) != 0 ? ForestA : ForestB, x, y, z, 0.03f);
                    }
                    case Surf.Wild: return Color.Lerp(Pick(x, 78, z, WildPink, WildYellow, WildWhite, WildBlue), GrassA, 0.35f);
                    case Surf.Beach: return Vary(Hash(x, 9, z) > 0.85f ? BeachB : BeachA, x, y, z, 0.025f);
                    case Surf.Field: return Vary((vr & 1) == 0 ? WheatA : WheatB, x, y, z, 0.035f);
                    case Surf.Lavender: return vr % 3 == 2 ? Vary(LavLeaf, x, y, z, 0.03f) : Vary(Hash(x, 5, z) > 0.5f ? LavA : LavB, x, y, z, 0.03f);
                    case Surf.Blossom: return Hash(x, 12, z) < 0.45f ? Vary(Hash(x, 13, z) > 0.5f ? Pink : WildPink, x, y, z, 0.03f) : Vary(GrassC, x, y, z);
                    case Surf.Glow:
                    {
                        float hg = Hash(x, 14, z);
                        return hg > 0.93f ? Vary(GlowSpark, x, y, z, 0.03f) : hg > 0.86f ? Vary(GlowViolet, x, y, z, 0.03f) : Vary((vr & 4) != 0 ? GlowMossA : GlowMossB, x, y, z, 0.03f);
                    }
                    case Surf.Elder: return Vary(Hash(x, 15, z) > 0.85f ? Moss : (vr & 4) != 0 ? ElderA : ElderB, x, y, z, 0.03f);
                    case Surf.Meadow: return Vary(Hash(x, 16, z) > 0.9f ? WildYellow : GrassC, x, y, z);
                    case Surf.Sunflower:
                    {
                        // ряды подсолнухов: жёлтые шапки с тёмной серединкой, между рядами — листья
                        if ((vr & 1) == 1) return Vary(LavLeaf, x, y, z, 0.03f);
                        return Hash(x, 17, z) > 0.7f ? Vary(SunCore, x, y, z, 0.03f) : Vary(SunPetal, x, y, z, 0.04f);
                    }
                    case Surf.Plowed: return Vary(vr % 3 == 0 ? SoilDark : Soil, x, y, z, 0.03f);
                    case Surf.Pebble: return Vary(Pick(x, 18, z, RockC, Gravel, GravelB, Sand), x, y, z, 0.03f);
                    case Surf.Dirt: return Vary(Hash(x, 19, z) > 0.8f ? GravelB : DirtA, x, y, z, 0.03f);
                    case Surf.Heather: { float hh = Hash(x, 20, z); return Vary(hh < 0.45f ? HeatherA : hh < 0.7f ? HeatherB : hh < 0.85f ? GrassB : HeatherLeaf, x, y, z, 0.035f); }
                    case Surf.Flag: case Surf.Boards: case Surf.Petal: case Surf.Shell: case Surf.Slate: case Surf.Mossy: case Surf.Straw: return PlazaPaving(s, x, y, z);
                    case Surf.SnowPath: { float hs = Hash(x, 21, z); return Vary(hs > 0.9f ? SnowA : hs > 0.25f ? SnowPathA : SnowPathB, x, y, z, 0.02f); } // утоптанный снег: сероватый, со следами
                    default:
                    {
                        int patch = vr & 3;
                        return Vary(patch == 2 ? GrassC : patch == 1 ? GrassB : GrassA, x, y, z);
                    }
                }
            }
            if (s == Surf.Boards && depth < 2) return Vary(BoardJ, x, y, z, 0.02f); // настил — толщиной в два воксела
            if (depth < 4 && s != Surf.Road && s != Surf.Plaza && s < Surf.Flag) return Vary(Hash(x, y, z * 3) > 0.85f ? SoilDark : Soil, x, y, z, 0.03f);
            return Vary(Hash(x, y * 7, z) > 0.8f ? StoneDark : Stone, x, y, z, 0.03f);
        }

        public float HeightAt(float x, float z)
        {
            int i = Mathf.Clamp(Mathf.FloorToInt((x - MinX) / S), 0, NX - 1), k = Mathf.Clamp(Mathf.FloorToInt((z - MinZ) / S), 0, NZ - 1);
            return MinY + TopV(i, k) * S;
        }

        public void Build() { var e = BuildAsync(); while (e.MoveNext()) { } }

        /// <summary>Растения острова (плитками вокруг камеры).</summary>
        public IslandFoliage foliage;

        /// <summary>Сколько страниц земли и кусков сейчас в памяти (для журнала автотеста).</summary>
        public string Stats => $"страниц {pages.Count}, кусков {chunks.Count}, радиус {radius:0} м, растений {(foliage != null ? foliage.TileCount : 0)} плиток, кусок в среднем {(meshCount > 0 ? meshWatch.ElapsedMilliseconds / (float)meshCount : 0):0.0} мс, вершин {(meshCount > 0 ? meshVerts / meshCount : 0)} на кусок, верх слит {(topCells > 0 ? topCells / (float)Mathf.Max(1, topQuads) : 0):0.0}:1, средний вид {mids.Count} плиток";

        /// <summary>Земля готова: страницы можно считать, куски — строить.</summary>
        bool ready;

        /// <summary>
        /// Подготовка: размеры, материал, дальний вид всего острова и куски вокруг стартовой точки (долины).
        /// Остальные куски строятся по ходу игры вокруг камеры (<see cref="Update"/>).
        /// </summary>
        public System.Collections.IEnumerator BuildAsync()
        {
            NX = Mathf.RoundToInt(SizeX / S);
            NZ = Mathf.RoundToInt(SizeZ / S);
            mat = new Material(Shader.Find("FoxLife/VoxelColor"));
            ready = true;
            var lod = BuildLodAsync();
            while (lod.MoveNext()) yield return null;
            foliage = gameObject.AddComponent<IslandFoliage>();
            foliage.Init(mat);
            gameObject.AddComponent<Landmarks>().Init(mat);
            gameObject.AddComponent<Fauna>().Init(mat);
            focus = new Vector3(Island.ValleyC.x, 0, Island.ValleyC.y);
            radius = 100f;
            int n = 0;
            foreach (var key in Wanted())
            {
                Remesh(key.x, key.y);
                if (++n % 24 == 0) yield return null;
            }
            Flowers();
        }

        // ---------- куски вокруг камеры ----------

        public bool deferMesh = true;
        readonly HashSet<Vector2Int> dirty = new HashSet<Vector2Int>();
        /// <summary>Куски, которые сейчас на экране (ключ — левый нижний столбик куска). Значение может быть null: кусок пустой.</summary>
        readonly Dictionary<Vector2Int, GameObject> chunks = new Dictionary<Vector2Int, GameObject>();
        Vector3 focus;
        float radius = 120f, streamTimer, cleanTimer;
        readonly List<Vector2Int> wantedList = new List<Vector2Int>();

        /// <summary>Куски, которые должны быть построены: в круге вокруг точки, ближние — первыми.</summary>
        List<Vector2Int> Wanted()
        {
            wantedList.Clear();
            float r = radius + Chunk * S;
            int i0 = Mathf.Max(0, Mathf.FloorToInt((focus.x - r - MinX) / S) / Chunk), i1 = Mathf.Min((NX - 1) / Chunk, Mathf.FloorToInt((focus.x + r - MinX) / S) / Chunk);
            int k0 = Mathf.Max(0, Mathf.FloorToInt((focus.z - r - MinZ) / S) / Chunk), k1 = Mathf.Min((NZ - 1) / Chunk, Mathf.FloorToInt((focus.z + r - MinZ) / S) / Chunk);
            for (int ci = i0; ci <= i1; ci++)
                for (int ck = k0; ck <= k1; ck++)
                    if (ChunkDist(ci * Chunk, ck * Chunk) < radius) wantedList.Add(new Vector2Int(ci * Chunk, ck * Chunk));
            wantedList.Sort((a, b) => ChunkDist(a.x, a.y).CompareTo(ChunkDist(b.x, b.y)));
            return wantedList;
        }

        /// <summary>Готовит страницы куска и соседей (они нужны для стенок и теней в углах). false — время кадра вышло.</summary>
        bool EnsurePages(int cx, int cz, System.Diagnostics.Stopwatch budget)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    int i = cx + dx * Chunk, k = cz + dz * Chunk;
                    if (i < 0 || k < 0 || i >= NX || k >= NZ) continue;
                    int key = (i / Chunk) * 1024 + k / Chunk;
                    if (pages.TryGetValue(key, out var pg) && pg.filled) continue;
                    if (budget.ElapsedMilliseconds > 6) return false;
                    Filled(i, k);
                }
            return budget.ElapsedMilliseconds <= 12;
        }

        /// <summary>Расстояние от точки обзора до ближайшего края куска (метры).</summary>
        float ChunkDist(int cx, int cz)
        {
            float x0 = MinX + cx * S, z0 = MinZ + cz * S, x1 = x0 + Chunk * S, z1 = z0 + Chunk * S;
            float dx = Mathf.Max(x0 - focus.x, 0, focus.x - x1), dz = Mathf.Max(z0 - focus.z, 0, focus.z - z1);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>
        /// Удалить объект вместе с его сетками. Сетки, созданные кодом (new Mesh), сами не удаляются вместе с объектом:
        /// без этого при полётах по острову видеопамять росла до нехватки памяти и зависания компьютера.
        /// Только для своих сеток (куски земли, плитки растений) — не для общих заготовок из кэша.
        /// </summary>
        public static void KillMeshes(GameObject go)
        {
            if (go == null) return;
            var tc = go.GetComponent<TerrainChunk>();
            if (tc != null) { if (tc.tex != null) Destroy(tc.tex); if (tc.mat != null) Destroy(tc.mat); }
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true)) if (mf.sharedMesh != null) Destroy(mf.sharedMesh);
            Destroy(go);
        }

        void OnDestroy()
        {
            foreach (var c in chunks.Values) KillMeshes(c);
            chunks.Clear();
            foreach (var m in mids.Values) KillMeshes(m);
            mids.Clear();
            if (lodRoot != null) KillMeshes(lodRoot.gameObject);
            KillMeshes(brooks);
            KillMask();
            pages.Clear();
        }

        /// <summary>Сколько метров вокруг камеры показывается подробная земля (дальше — упрощённый вид).</summary>
        public float DetailRadius => radius;

        /// <summary>Самые долгие кадры подгрузки (мс) — для журнала автотеста.</summary>
        public static float MaxUpdateMs, MaxFoliageMs;
        public static long SlowPageMs, SlowFillMs, SlowTileMs; public static string SlowPage, SlowFill, SlowTile;
        readonly System.Diagnostics.Stopwatch updWatch = new System.Diagnostics.Stopwatch();

        void Update()
        {
            updWatch.Restart();
            UpdateStream();
            MaxUpdateMs = Mathf.Max(MaxUpdateMs, (float)updWatch.Elapsed.TotalMilliseconds);
        }

        void UpdateStream()
        {
            if (!ready || deferMesh || Game.I == null || Game.I.cam == null) return;
            using var benchStream = BenchProbe.Measure(BenchStage.TerrainStream);
            streamTimer -= Time.unscaledDeltaTime;
            if (streamTimer <= 0f)
            {
                streamTimer = 0.25f;
                var cam = Game.I.cam;
                focus = cam.target;
                float dr = GfxSettings.Detail; // дальность подробной земли — из настроек графики
                radius = Mathf.Clamp(dr + 40f - cam.dist * 0.2f, dr * 0.6f, dr * 1.3f); // с высоты подробности не видны — там дальний вид
                Shader.SetGlobalVector(DetailId, new Vector4(focus.x, focus.z, radius - 10f, foliage != null ? foliage.NearRadius : 0f));
                // далёкие куски убираем
                var gone = new List<Vector2Int>();
                foreach (var kv in chunks) if (ChunkDist(kv.Key.x, kv.Key.y) > radius + 24f) gone.Add(kv.Key);
                // клетку снимаем с маски в том же кадре, когда удаляем сетку: на её месте сразу виден средний или дальний вид
                foreach (var k in gone) { KillMeshes(chunks[k]); chunks.Remove(k); Mark(0, MinX + k.x * S, MinZ + k.y * S, Chunk * S, false); }
                Wanted();
                PlanMid();
            }
            // новые куски, ближние — первыми, пока в кадре есть ~10 мс (кадры не проседают)
            var budget = System.Diagnostics.Stopwatch.StartNew();
            foreach (var k in wantedList)
            {
                if (chunks.ContainsKey(k)) continue;
                // страницы заполняем по одной, пока есть время в кадре: иначе кусок со всеми соседями — это рывок
                if (!EnsurePages(k.x, k.y, budget)) break;
                MeshChunk(k.x, k.y, Mathf.Min(NX, k.x + Chunk), Mathf.Min(NZ, k.y + Chunk));
                if (budget.ElapsedMilliseconds > 10) break;
            }
            UpdateMid(budget);
            // неправленые страницы вдали выгружаем: их можно посчитать заново
            cleanTimer -= Time.unscaledDeltaTime;
            if (cleanTimer <= 0f)
            {
                cleanTimer = 3f;
                float now = Time.unscaledTime;
                var drop = new List<int>();
                foreach (var kv in pages)
                {
                    if (kv.Value.Edited || now - kv.Value.used < 20f) continue;
                    if (ChunkDist((kv.Key / 1024) * Chunk, (kv.Key % 1024) * Chunk) < radius + 60f) continue;
                    drop.Add(kv.Key);
                }
                foreach (var k in drop) pages.Remove(k);
                if (drop.Count > 0) lastKey = -1;
            }
        }

        static readonly int DetailId = Shader.PropertyToID("_FoxDetail");

        void Remesh(int cx, int cz)
        {
            var key = new Vector2Int(cx, cz);
            if (deferMesh) { dirty.Add(key); return; }
            if (!chunks.ContainsKey(key)) return; // не на экране — построится, когда понадобится
            MeshChunk(cx, cz, Mathf.Min(NX, cx + Chunk), Mathf.Min(NZ, cz + Chunk));
        }

        public System.Collections.IEnumerator FlushMeshAsync()
        {
            deferMesh = false;
            var keys = new List<Vector2Int>(dirty);
            dirty.Clear();
            int n = 0;
            foreach (var k in keys)
            {
                MeshChunk(k.x, k.y, Mathf.Min(NX, k.x + Chunk), Mathf.Min(NZ, k.y + Chunk));
                if (++n % 3 == 0) yield return null;
            }
            foreach (var f in flowers) if (f.go != null) f.go.transform.position = new Vector3(0, GroundAt(f.p.x, f.p.z), 0);
        }

        public void FlushMesh()
        {
            deferMesh = false;
            foreach (var k in dirty) MeshChunk(k.x, k.y, Mathf.Min(NX, k.x + Chunk), Mathf.Min(NZ, k.y + Chunk));
            dirty.Clear();
            foreach (var f in flowers) if (f.go != null) f.go.transform.position = new Vector3(0, GroundAt(f.p.x, f.p.z), 0);
        }

        readonly System.Diagnostics.Stopwatch meshWatch = new System.Diagnostics.Stopwatch();
        int meshCount;
        long meshVerts, topCells, topQuads; // для журнала: сколько вершин и во сколько раз верх слит

        void MeshChunk(int x0, int z0, int x1, int z1)
        {
            using var benchTerrain = BenchProbe.Measure(BenchStage.TerrainMesh);
            meshWatch.Start();
            try { MeshChunkNow(x0, z0, x1, z1); }
            finally { meshWatch.Stop(); meshCount++; }
        }

        void MeshChunkNow(int x0, int z0, int x1, int z1)
        {
            var key = new Vector2Int(x0, z0);
            if (chunks.TryGetValue(key, out var old) && old != null) KillMeshes(old);
            var go = MeshHeights(x0, z0, x1, z1);
            if (go != null) meshVerts += go.GetComponent<MeshFilter>().sharedMesh.vertexCount;
            chunks[key] = go;
            Mark(0, MinX + x0 * S, MinZ + z0 * S, Chunk * S, true); // здесь теперь подробная земля: упрощённые виды прячутся
            if (go != null)
            {
                go.AddComponent<MeshCollider>().sharedMesh = go.GetComponent<MeshFilter>().sharedMesh;
            }
        }

        static readonly Vector3Int[] N = { Vector3Int.up, Vector3Int.down, Vector3Int.right, Vector3Int.left, new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1) };
        static readonly Vector3Int[] U = { new Vector3Int(1, 0, 0), new Vector3Int(0, 0, 1), new Vector3Int(0, 0, 1), new Vector3Int(0, 1, 0), new Vector3Int(0, 1, 0), new Vector3Int(1, 0, 0) };
        static readonly Vector3Int[] V = { new Vector3Int(0, 0, 1), new Vector3Int(1, 0, 0), new Vector3Int(0, 1, 0), new Vector3Int(0, 0, 1), new Vector3Int(1, 0, 0), new Vector3Int(0, 1, 0) };
        static readonly float[] AoK = { 0.6f, 0.74f, 0.87f, 1f };

        readonly List<Vector3> wv = new List<Vector3>(); readonly List<Color32> wc = new List<Color32>(); readonly List<int> wtri = new List<int>();
        static Material waterMat;

        bool IslandLakeOrRiver(int x, int z)
        {
            float wx = MinX + (x + 0.5f) * S, wz = MinZ + (z + 0.5f) * S;
            return Island.CoastDist(wx, wz) > 0f;
        }

        void WaterQuad(Vector3 c, bool shore, float depth)
        {
            int b = wv.Count;
            float h = S * 0.5f;
            wv.Add(c + new Vector3(-h, 0, -h)); wv.Add(c + new Vector3(-h, 0, h)); wv.Add(c + new Vector3(h, 0, h)); wv.Add(c + new Vector3(h, 0, -h));
            var col = new Color32((byte)(shore ? 255 : 0), (byte)(depth * 255), 0, 255);
            for (int i = 0; i < 4; i++) wc.Add(col);
            wtri.Add(b); wtri.Add(b + 1); wtri.Add(b + 2); wtri.Add(b); wtri.Add(b + 2); wtri.Add(b + 3);
        }

        readonly List<Vector3> mv = new List<Vector3>(); readonly List<Vector3> mn = new List<Vector3>();
        readonly List<Color32> mc = new List<Color32>(); readonly List<int> mt = new List<int>();
        readonly List<Vector2> mu = new List<Vector2>(); // x = 1 — верхняя грань: цвет из текстуры куска, в вершине только тень
        readonly bool[] topDone = new bool[Chunk * Chunk];
        readonly byte[] topAo = new byte[Chunk * Chunk];  // тени четырёх углов по 2 бита; 255 — все углы светлые
        readonly short[] topT = new short[Chunk * Chunk];
        readonly int[] aoTmp = new int[4];

        /// <summary>
        /// Верх прямоугольника столбиков одной высоты (w × h) одной гранью: цвет каждого воксела — из текстуры куска,
        /// поэтому слияние не теряет ни узоров, ни ряби. В вершине — только тень угла.
        /// </summary>
        void TopRect(Vector3 origin, int x, int z, int w, int h, int t, int[] ao)
        {
            int i0 = mv.Count;
            // грань чуть шире (против щёлок на Т-стыках) — только туда, где за краем сосед не ниже: там лишнее
            // уходит в его объём. На открытом ребре не выступает, иначе воксели выглядят «выпуклыми» со светлыми рёбрами
            float e = Voxelizer.Inflate;
            float eW = SideHidden(x - 1, z, 0, 1, h, t) ? e : 0f, eE = SideHidden(x + w, z, 0, 1, h, t) ? e : 0f;
            float eS = SideHidden(x, z - 1, 1, 0, w, t) ? e : 0f, eN = SideHidden(x, z + h, 1, 0, w, t) ? e : 0f;
            for (int k = 0; k < 4; k++)
            {
                float px = QDu[k] < 0 ? x - eW : x + w + eE, pz = QDv[k] < 0 ? z - eS : z + h + eN;
                mv.Add(origin + new Vector3(px, t, pz) * S);
                mn.Add(Vector3.up);
                mu.Add(new Vector2(1f, 0f));
                byte g = (byte)Mathf.RoundToInt(AoK[ao[k]] * 255f);
                mc.Add(new Color32(g, g, g, 255));
            }
            if (ao[0] + ao[2] < ao[1] + ao[3]) { mt.Add(i0 + 1); mt.Add(i0 + 2); mt.Add(i0 + 3); mt.Add(i0 + 1); mt.Add(i0 + 3); mt.Add(i0); }
            else { mt.Add(i0); mt.Add(i0 + 1); mt.Add(i0 + 2); mt.Add(i0); mt.Add(i0 + 2); mt.Add(i0 + 3); }
        }

        int T(int x, int z) => (uint)x < (uint)NX && (uint)z < (uint)NZ ? TopV(x, z) : 0;
        bool IsWater(int x, int z) => MinY + TopV(x, z) * S < WaterY - 0.01f;
        int WaterTop => Mathf.RoundToInt((WaterY - MinY) / S);
        // занятость с учётом воды (вода — тоже сплошной объём для соседей)
        bool F(int x, int y, int z)
        {
            if ((uint)x >= (uint)NX || (uint)z >= (uint)NZ) return false;
            int t = WinTop(x, z);
            if (y < t) return true;
            return y < WaterTop && t < WaterTop;
        }

        // окно высот куска с краем в 1 столбик: при сборке сетки столбики читаются много раз (верх, стенки, тени
        // в углах) — из массива, а не через словарь страниц
        const int WinN = Chunk + 2;
        readonly int[] win = new int[WinN * WinN];
        int winX0 = int.MinValue, winZ0;
        int WinTop(int x, int z)
        {
            int lx = x - winX0, lz = z - winZ0;
            if ((uint)lx < WinN && (uint)lz < WinN) return win[lx + lz * WinN];
            return TopV(x, z);
        }

        void FillWindow(int x0, int z0)
        {
            winX0 = int.MinValue; // пока заполняем — читаем напрямую
            for (int lz = 0; lz < WinN; lz++)
                for (int lx = 0; lx < WinN; lx++)
                {
                    int x = x0 - 1 + lx, z = z0 - 1 + lz;
                    win[lx + lz * WinN] = (uint)x < (uint)NX && (uint)z < (uint)NZ ? TopV(x, z) : 0;
                }
            winX0 = x0 - 1; winZ0 = z0 - 1;
        }

        static readonly int[] QDu = { -1, -1, 1, 1 }, QDv = { -1, 1, 1, -1 };

        /// <summary>
        /// Тень в углу с оттенком («цвет по затенению»): не просто темнее, а чуть прохладнее — красный гаснет быстрее
        /// синего, поэтому тени живые, а не серые. То же в шейдере для верхних граней (`FoxAoTint`).
        /// </summary>
        public static Color32 AoTint(Color32 c, float kk) => new Color32(
            (byte)(c.r * Mathf.Pow(kk, 1.2f)), (byte)(c.g * Mathf.Pow(kk, 1.04f)), (byte)(c.b * Mathf.Pow(kk, 0.82f)), c.a);

        /// <summary>Все столбики ряда (x, z) + (dx, dz)·i, i &lt; len, не ниже t: край грани на этой стороне скрыт.</summary>
        bool SideHidden(int x, int z, int dx, int dz, int len, int t)
        {
            for (int i = 0; i < len; i++) if (WinTop(x + dx * i, z + dz * i) < t) return false;
            return true;
        }

        void Quad(Vector3 o, Vector3Int n, Vector3Int u, Vector3Int v, Color32 c, int[] ao, bool upLit = false, int vx = 0, int vy = 0, int vz = 0)
        {
            int i0 = mv.Count;
            float e = Voxelizer.Inflate;
            for (int k = 0; k < 4; k++)
            {
                // шире — только в сторону соседа-воксела (стенка продолжается или угол вогнутый), на выпуклом ребре — нет
                float eu = F(vx + u.x * QDu[k], vy + u.y * QDu[k], vz + u.z * QDu[k]) ? e : 0f;
                float ev = F(vx + v.x * QDv[k], vy + v.y * QDv[k], vz + v.z * QDv[k]) ? e : 0f;
                mv.Add(o + ((Vector3)u * (QDu[k] * (0.5f + eu)) + (Vector3)v * (QDv[k] * (0.5f + ev))) * S);
                mn.Add(upLit ? Vector3.up : (Vector3)n);
                mu.Add(Vector2.zero);
                var tc = AoTint(c, AoK[ao[k]]);
                tc.a = 255;
                mc.Add(tc);
            }
            if (ao[0] + ao[2] < ao[1] + ao[3]) { mt.Add(i0 + 1); mt.Add(i0 + 2); mt.Add(i0 + 3); mt.Add(i0 + 1); mt.Add(i0 + 3); mt.Add(i0); }
            else { mt.Add(i0); mt.Add(i0 + 1); mt.Add(i0 + 2); mt.Add(i0); mt.Add(i0 + 2); mt.Add(i0 + 3); }
        }

        readonly int[] aoBuf = new int[4];

        void FaceAo(int ox, int oy, int oz, int f)
        {
            var du = QDu; var dv = QDv;
            var u = U[f]; var v = V[f];
            for (int k = 0; k < 4; k++)
            {
                bool s1 = F(ox + u.x * du[k], oy + u.y * du[k], oz + u.z * du[k]);
                bool s2 = F(ox + v.x * dv[k], oy + v.y * dv[k], oz + v.z * dv[k]);
                bool s3 = F(ox + u.x * du[k] + v.x * dv[k], oy + u.y * du[k] + v.y * dv[k], oz + u.z * du[k] + v.z * dv[k]);
                aoBuf[k] = s1 && s2 ? 0 : 3 - ((s1 ? 1 : 0) + (s2 ? 1 : 0) + (s3 ? 1 : 0));
            }
        }

        /// <summary>Сетка куска по карте высот: верхние грани и видимые боковые стенки.</summary>
        Color32[] lastTopTex;
        static readonly int TopTexId = Shader.PropertyToID("_TopTex"), TopOriginId = Shader.PropertyToID("_TopOrigin");

        GameObject MeshHeights(int x0, int z0, int x1, int z1)
        {
            BenchProbe.Hit(WorldSource.GroundColor, WorldStep.Represent);
            mv.Clear(); mn.Clear(); mc.Clear(); mt.Clear(); mu.Clear();
            wv.Clear(); wc.Clear(); wtri.Clear();
            var origin = new Vector3(MinX, MinY, MinZ);
            int wt = WaterTop;
            FillWindow(x0, z0);
            var tex = new Color32[Chunk * Chunk];
            System.Array.Clear(topDone, 0, topDone.Length);
            // 1) верх каждого столбика: цвет — в текстуру куска, тень углов — запомнить; вода — отдельной сеткой
            for (int z = z0; z < z1; z++)
                for (int x = x0; x < x1; x++)
                {
                    int li = (x - x0) + (z - z0) * Chunk;
                    int t = WinTop(x, z);
                    var s = SurfV(x, z);
                    topT[li] = (short)t;
                    if (t < wt)
                    {
                        // дно видно сквозь воду: песок с галькой, глубже — темнее и зеленее
                        int dpt = wt - t;
                        var bed = Color.Lerp(Hash(x, 5, z) > 0.75f ? (Color)Moss : (Color)Sand, new Color(0.25f, 0.42f, 0.42f), Mathf.Clamp01(dpt / 7f));
                        FaceAo(x, t, z, 0);
                        tex[li] = Vary(bed, x, t, z, 0.03f);
                        bool shore = false;
                        for (int f = 2; f < 6 && !shore; f++)
                        {
                            int nx = x + N[f].x, nz = z + N[f].z;
                            if ((uint)nx < (uint)NX && (uint)nz < (uint)NZ && WinTop(nx, nz) >= wt) shore = true;
                        }
                        WaterQuad(origin + new Vector3(x + 0.5f, wt, z + 0.5f) * S, shore, Mathf.Clamp01(dpt / 6f));
                    }
                    else
                    {
                        // тень в углах — только у стенок выше одной ступеньки: иначе пологие склоны
                        // покрываются тёмными линиями, как горизонтали на карте
                        FaceAo(x, t + 1, z, 0);
                        tex[li] = ColorAt(x, t - 1, z, t, s, VariV(x, z));
                    }
                    tex[li].a = 255;
                    bool lit = aoBuf[0] == 3 && aoBuf[1] == 3 && aoBuf[2] == 3 && aoBuf[3] == 3;
                    topAo[li] = lit ? (byte)255 : (byte)(aoBuf[0] | aoBuf[1] << 2 | aoBuf[2] << 4 | aoBuf[3] << 6);
                }
            // 2) верхние грани: светлые столбики одной высоты сливаются в прямоугольники (жадно, по строкам)
            int cw = x1 - x0, ch = z1 - z0;
            for (int lz = 0; lz < ch; lz++)
                for (int lx = 0; lx < cw; lx++)
                {
                    int li = lx + lz * Chunk;
                    if (topDone[li]) continue;
                    int t = topT[li];
                    if (topAo[li] != 255)
                    {
                        int a = topAo[li];
                        aoTmp[0] = a & 3; aoTmp[1] = a >> 2 & 3; aoTmp[2] = a >> 4 & 3; aoTmp[3] = a >> 6 & 3;
                        TopRect(origin, x0 + lx, z0 + lz, 1, 1, t, aoTmp);
                        topDone[li] = true; topCells++; topQuads++;
                        continue;
                    }
                    int w = 1;
                    while (lx + w < cw) { int j = li + w; if (topDone[j] || topAo[j] != 255 || topT[j] != t) break; w++; }
                    int hh = 1;
                    while (lz + hh < ch)
                    {
                        bool ok = true;
                        int row = li + hh * Chunk;
                        for (int k = 0; k < w && ok; k++) { int j = row + k; if (topDone[j] || topAo[j] != 255 || topT[j] != t) ok = false; }
                        if (!ok) break;
                        hh++;
                    }
                    for (int dz = 0; dz < hh; dz++) for (int dx = 0; dx < w; dx++) topDone[li + dx + dz * Chunk] = true;
                    aoTmp[0] = aoTmp[1] = aoTmp[2] = aoTmp[3] = 3;
                    TopRect(origin, x0 + lx, z0 + lz, w, hh, t, aoTmp);
                    topCells += w * hh; topQuads++;
                }
            // 3) боковые стенки до высоты соседа — по вокселу (цвет меняется по высоте)
            for (int z = z0; z < z1; z++)
                for (int x = x0; x < x1; x++)
                {
                    int t = topT[(x - x0) + (z - z0) * Chunk];
                    Surf s = Surf.Grass; bool sRead = false;
                    int myTop = t; // под водой берега тоже видны — вода прозрачная
                    for (int f = 2; f < 6; f++)
                    {
                        int nx = x + N[f].x, nz = z + N[f].z;
                        if ((uint)nx >= (uint)NX || (uint)nz >= (uint)NZ) continue;
                        int nTop = WinTop(nx, nz);
                        if (nTop >= myTop) continue;
                        if (!sRead) { s = SurfV(x, z); sRead = true; }
                        bool step = myTop - nTop == 1 && nTop >= wt;
                        for (int y = nTop; y < myTop; y++)
                        {
                            Color32 c = y < wt ? Vary(Sand, x, y, z, 0.03f) : ColorAt(x, y, z, t, s, VariV(x, z));
                            if (step)
                            {
                                // боковинка ступеньки в один воксел на пологом склоне — цветом и светом как верх рядом
                                // (нормаль вверх): иначе склон расчерчен линиями, тёмными в тени и светлыми на солнце
                                aoBuf[0] = aoBuf[1] = aoBuf[2] = aoBuf[3] = 3;
                                c = tex[(x - x0) + (z - z0) * Chunk];
                            }
                            else FaceAo(nx, y, nz, f);
                            Quad(origin + (new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) + (Vector3)N[f] * 0.5f) * S, N[f], U[f], V[f], c, aoBuf, step, x, y, z);
                        }
                    }
                }
            winX0 = int.MinValue;
            lastTopTex = tex;
            if (mv.Count == 0) return null;
            var go = new GameObject("terrain");
            go.transform.SetParent(transform, false);
            var mesh = new Mesh { indexFormat = mv.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            mesh.SetVertices(mv); mesh.SetNormals(mn); mesh.SetColors(mc); mesh.SetUVs(0, mu); mesh.SetTriangles(mt, 0);
            mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            // цвет верхних граней — текстура куска 64×64 (по столбику на пиксель), свой материал у куска
            var topTex = new Texture2D(Chunk, Chunk, TextureFormat.RGBA32, false, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "верх куска" };
            topTex.SetPixels32(lastTopTex);
            topTex.Apply(false, true);
            var cm = new Material(mat) { name = "земля куска" };
            cm.SetTexture(TopTexId, topTex);
            cm.SetVector(TopOriginId, new Vector4(MinX + x0 * S, MinZ + z0 * S, 1f / (Chunk * S), 0f));
            mr.sharedMaterial = cm;
            var tcomp = go.AddComponent<TerrainChunk>();
            tcomp.tex = topTex; tcomp.mat = cm;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.TwoSided;
            if (wv.Count > 0)
            {
                BenchProbe.Hit(WorldSource.Water, WorldStep.Generate);
                BenchProbe.Hit(WorldSource.Water, WorldStep.Represent);
                if (waterMat == null) waterMat = new Material(Shader.Find("FoxLife/Water"));
                var wgo = new GameObject("вода");
                wgo.transform.SetParent(go.transform, false);
                var wm = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                wm.SetVertices(wv); wm.SetColors(wc); wm.SetTriangles(wtri, 0);
                wm.RecalculateNormals(); wm.RecalculateBounds();
                wgo.AddComponent<MeshFilter>().sharedMesh = wm;
                var wr = wgo.AddComponent<MeshRenderer>();
                wr.sharedMaterial = waterMat;
                wr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                wr.receiveShadows = false;
            }
            return go;
        }

        /// <summary>Общий построитель сетки с цветом у каждого воксела и затенением углов.</summary>
        public static GameObject MeshColored(System.Func<int, int, int, bool> filled, System.Func<int, int, int, Color32> color,
            int x0, int y0, int z0, int x1, int y1, int z1, float s, Vector3 origin, Material mat, Transform parent, string name)
        {
            using var benchMesh = BenchProbe.Measure(BenchStage.VoxelMesh);
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var col = new List<Color32>();
            var t = new List<int>();
            int[] du = { -1, -1, 1, 1 }, dv = { -1, 1, 1, -1 };
            int[] ao = new int[4];
            for (int y = y0; y < y1; y++)
                for (int z = z0; z < z1; z++)
                    for (int x = x0; x < x1; x++)
                    {
                        if (!filled(x, y, z)) continue;
                        var bc = color(x, y, z);
                        for (int f = 0; f < 6; f++)
                        {
                            var o = new Vector3Int(x, y, z) + N[f];
                            if (filled(o.x, o.y, o.z)) continue;
                            var center = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) + (Vector3)N[f] * 0.5f;
                            int i0 = v.Count;
                            for (int k = 0; k < 4; k++)
                            {
                                var a = o + U[f] * du[k];
                                var b = o + V[f] * dv[k];
                                var c = o + U[f] * du[k] + V[f] * dv[k];
                                bool s1 = filled(a.x, a.y, a.z), s2 = filled(b.x, b.y, b.z), s3 = filled(c.x, c.y, c.z);
                                ao[k] = s1 && s2 ? 0 : 3 - ((s1 ? 1 : 0) + (s2 ? 1 : 0) + (s3 ? 1 : 0));
                                var pu = new Vector3Int(x, y, z) + U[f] * du[k]; var pv = new Vector3Int(x, y, z) + V[f] * dv[k];
                                float eu = filled(pu.x, pu.y, pu.z) ? Voxelizer.Inflate : 0f, ev = filled(pv.x, pv.y, pv.z) ? Voxelizer.Inflate : 0f;
                                v.Add(origin + (center + (Vector3)U[f] * (du[k] * (0.5f + eu)) + (Vector3)V[f] * (dv[k] * (0.5f + ev))) * s);
                                n.Add(N[f]);
                                col.Add(AoTint(bc, AoK[ao[k]])); // альфа — свечение ночью
                            }
                            if (ao[0] + ao[2] < ao[1] + ao[3]) { t.Add(i0 + 1); t.Add(i0 + 2); t.Add(i0 + 3); t.Add(i0 + 1); t.Add(i0 + 3); t.Add(i0); }
                            else { t.Add(i0); t.Add(i0 + 1); t.Add(i0 + 2); t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 3); }
                        }
                    }
            if (v.Count == 0) return null;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            mesh.SetColors(col);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.TwoSided;
            return go;
        }

        // ---------- цветы из мелких вокселов ----------

        public class FlowerSpot { public Vector3 p; public int seed; public GameObject go; }
        public readonly List<FlowerSpot> flowers = new List<FlowerSpot>();

        void Flowers()
        {
            if (WorldFile.Loaded)
            {
                // цветы долины — из карты мира (на участках, переделанных в редакторе города, — только вне участков)
                foreach (var f in WorldFile.Data.valleyFlowers)
                    if (!Town.LiveAt(f.x, f.z) || Town.LotIdAt(f.x, f.z) < 0 && !Town.OnLotPath(f.x, f.z)) AddFlowers(new Vector3(f.x, 0, f.z), f.seed);
                return;
            }
            GenValleyFlowers((x, z, seed) => AddFlowers(new Vector3(x, 0, z), seed));
        }

        /// <summary>Генератор цветов долины — только для запекания карты и запуска без карты.</summary>
        public static void GenValleyFlowers(System.Action<float, float, int> put)
        {
            WorldFile.RequireBake();
            int placed = 0;
            for (int i = 0; i < 3000 && placed < 450; i++)
            {
                float wx = Town.VMinX + 1 + Hash(i, 1, 9) * (Town.VW - 2), wz = Town.VMinZ + 1 + Hash(i, 2, 9) * (Town.VH - 2);
                int lot = Town.LotIdAt(wx, wz);
                if (Town.OnLotPath(wx, wz) || Town.StreetKind(wx, wz) != 0 || (lot >= 0 && lot != 4) || Town.IsCreek(wx, wz) || Town.CreekDist(wx, wz) < 2f) continue;
                if (Height(wx, wz) < -0.2f) continue;
                placed++;
                put(wx, wz, i);
            }
        }

        public FlowerSpot AddFlowers(Vector3 p, int seed)
        {
            BenchProbe.Hit(WorldSource.ValleyFlowers, WorldStep.Represent);
            var spot = new FlowerSpot { p = new Vector3(p.x, 0, p.z), seed = seed };
            spot.go = MakeFlowers(spot.p, seed);
            flowers.Add(spot);
            return spot;
        }

        public void ClearFlowers()
        {
            foreach (var f in flowers) if (f.go != null) Destroy(f.go);
            flowers.Clear();
        }

        public int RemoveFlowers(Vector3 p, float r)
        {
            int n = 0;
            for (int i = flowers.Count - 1; i >= 0; i--)
            {
                var f = flowers[i];
                if (new Vector2(f.p.x - p.x, f.p.z - p.z).magnitude > r) continue;
                if (f.go != null) Destroy(f.go);
                flowers.RemoveAt(i);
                n++;
            }
            return n;
        }

        /// <summary>Кустик цветов и травинок из мелких вокселов.</summary>
        GameObject MakeFlowers(Vector3 p, int i)
        {
            BenchProbe.Hit(WorldSource.ValleyFlowers, WorldStep.Generate);
            const float fs = 0.0625f;
            const int R = 16, HT = 10;
            var cells2 = new Color32[R * HT * R];
            void S2(int x, int y, int z, Color c) { if (x >= 0 && y >= 0 && z >= 0 && x < R && y < HT && z < R) cells2[(y * R + z) * R + x] = c; }
            Color[] petals = { Pink, Yellow, Lilac, White };
            bool fern = i < 0; // подлесок: папоротники и травинки без цветов
            int count = fern ? 4 + (int)(Hash(i, 5, 1) * 4) : 2 + (int)(Hash(i, 5, 1) * 4);
            for (int k = 0; k < count; k++)
            {
                int cx = 3 + (int)(Hash(i, k, 2) * 10), cz = 3 + (int)(Hash(i, k, 3) * 10);
                int h = 3 + (int)(Hash(i, k, 4) * 4);
                bool flower = !fern && Hash(i, k, 6) > 0.35f;
                for (int y = 0; y < h; y++) S2(cx, y, cz, Vary(fern ? Fern : LeafB, cx, y, cz, 0.04f));
                if (flower)
                {
                    var pc = petals[(int)(Hash(i, k, 7) * petals.Length) % petals.Length];
                    S2(cx, h, cz, pc == Yellow ? Orange : Yellow);
                    S2(cx + 1, h, cz, pc); S2(cx - 1, h, cz, pc); S2(cx, h, cz + 1, pc); S2(cx, h, cz - 1, pc); S2(cx, h + 1, cz, pc);
                }
                else
                    for (int b = 0; b < 3; b++)
                        for (int y = 0; y < h - 1 + b % 2; y++) S2(cx + (y > 2 ? b - 1 : 0), y, cz + (b == 1 ? 1 : 0), Vary(fern ? (b == 1 ? Fern : ForestA) : b == 1 ? LeafA : LeafLight, cx, y, cz + b, 0.04f));
            }
            var origin = new Vector3(p.x - R * fs / 2, 0, p.z - R * fs / 2);
            var go = MeshColored((x, y, z) => x >= 0 && y >= 0 && z >= 0 && x < R && y < HT && z < R && cells2[(y * R + z) * R + x].a > 0,
                (x, y, z) => cells2[(y * R + z) * R + x], 0, 0, 0, R, HT, R, fs, origin, mat, transform, "flowers");
            if (go != null) go.transform.position = new Vector3(0, GroundAt(p.x, p.z), 0);
            return go;
        }

        // ================= правка рельефа =================

        public enum Brush { Raise, Lower, Flatten, Pond, Fill, Smooth }

        public static bool InLot(float x, float z) => x >= 0 && z >= 0 && x < House.W && z < House.H;

        /// <summary>Высота поверхности земли или воды в точке.</summary>
        public float GroundAt(float x, float z)
        {
            int i = Mathf.Clamp(Mathf.FloorToInt((x - MinX) / S), 0, NX - 1), k = Mathf.Clamp(Mathf.FloorToInt((z - MinZ) / S), 0, NZ - 1);
            float t = MinY + TopV(i, k) * S;
            return Mathf.Max(t, IsWaterColumn(i, k) ? WaterY : t);
        }

        /// <summary>Природная высота земли в клетке (без домов): по ней ставится дом.</summary>
        public float NaturalAt(Vector2Int c)
        {
            int i = Mathf.Clamp(Mathf.FloorToInt((c.x + 0.5f - MinX) / S), 0, NX - 1), k = Mathf.Clamp(Mathf.FloorToInt((c.y + 0.5f - MinZ) / S), 0, NZ - 1);
            float wx = MinX + (i + 0.5f) * S, wz = MinZ + (k + 0.5f) * S;
            return Mathf.Round((BaseH(i, k) + Off(i, k)) * 4f) / 4f;
        }

        /// <summary>Высота, на которой стоит лисичка в клетке (верх земли посередине клетки).</summary>
        public float SurfaceAt(Vector2Int c) => GroundAt(c.x + 0.5f, c.y + 0.5f);

        bool IsWaterColumn(int i, int k) => MinY + TopV(i, k) * S < WaterY - 0.05f;

        /// <summary>Вода в клетке (там нельзя ходить и ставить мебель).</summary>
        public bool IsWaterCell(Vector2Int c)
        {
            int i0 = Mathf.FloorToInt((c.x - MinX) / S), k0 = Mathf.FloorToInt((c.y - MinZ) / S);
            int n = Mathf.RoundToInt(1f / S), wet = 0, wt = WaterTop;
            for (int i = i0; i < i0 + n; i++)
                for (int k = k0; k < k0 + n; k++)
                {
                    if (i < 0 || k < 0 || i >= NX || k >= NZ) continue;
                    if (TopV(i, k) < wt || IsWaterColumn(i, k)) wet++;
                }
            return wet * 3 >= n * n; // треть клетки под водой — уже не пройти
        }

        /// <summary>Перепад высот внутри клетки (по углам): на крутых склонах не ходят.</summary>
        public float CellRoughness(Vector2Int c)
        {
            float a = GroundAt(c.x + 0.15f, c.y + 0.15f), b = GroundAt(c.x + 0.85f, c.y + 0.15f), d = GroundAt(c.x + 0.15f, c.y + 0.85f), e = GroundAt(c.x + 0.85f, c.y + 0.85f);
            return Mathf.Max(Mathf.Max(a, b), Mathf.Max(d, e)) - Mathf.Min(Mathf.Min(a, b), Mathf.Min(d, e));
        }

        /// <summary>Кисть рельефа. На своём участке — всё, кроме места под комнатами; чужие участки и улицы не трогаем.</summary>
        public bool ApplyBrush(Vector3 p, float radius, Brush mode, float flatH)
        {
            int i0 = Mathf.Max(0, Mathf.FloorToInt((p.x - radius - MinX) / S)), i1 = Mathf.Min(NX - 1, Mathf.CeilToInt((p.x + radius - MinX) / S));
            int k0 = Mathf.Max(0, Mathf.FloorToInt((p.z - radius - MinZ) / S)), k1 = Mathf.Min(NZ - 1, Mathf.CeilToInt((p.z + radius - MinZ) / S));
            bool changed = false;
            for (int i = i0; i <= i1; i++)
                for (int k = k0; k <= k1; k++)
                {
                    float wx = MinX + (i + 0.5f) * S, wz = MinZ + (k + 0.5f) * S;
                    float d = new Vector2(wx - p.x, wz - p.z).magnitude;
                    if (d > radius || InHouse(wx, wz)) continue;
                    int lotId = Town.LotIdAt(wx, wz);
                    bool anywhere = Game.I != null && Game.I.townBuilder; // в строительстве города — без разницы, участок или нет
                    if (!anywhere && ((lotId >= 0 && lotId != House.PlayerLotId) || Town.StreetKind(wx, wz) != 0 || Town.OnLotPath(wx, wz))) continue;
                    bool lot = lotId == House.PlayerLotId;
                    float w = 1f - (d / radius) * (d / radius);
                    float bh = BaseH(i, k);
                    float cur = bh + Off(i, k);
                    float target = cur;
                    switch (mode)
                    {
                        case Brush.Raise: target = cur + 0.25f * w + 0.01f; break;
                        case Brush.Lower: target = cur - 0.25f * w - 0.01f; break;
                        case Brush.Flatten: target = Mathf.Lerp(cur, flatH, Mathf.Clamp01(w * 1.5f)); break;
                        case Brush.Pond: target = Mathf.Min(cur, -0.75f); break;
                        case Brush.Fill: target = cur < -0.2f ? (lot ? Town.LotElev(House.PlayerLotId) : Mathf.Max(bh, 0f)) : cur; break;
                        case Brush.Smooth:
                        {
                            // среднее по соседям (радиус ~0.75 м): холмики оплывают, ступеньки сглаживаются постепенно
                            float sum = 0, n = 0;
                            for (int di = -3; di <= 3; di++)
                                for (int dk = -3; dk <= 3; dk++)
                                {
                                    int ii = Mathf.Clamp(i + di, 0, NX - 1), kk = Mathf.Clamp(k + dk, 0, NZ - 1);
                                    float ww = 1f / (1f + di * di + dk * dk);
                                    sum += (BaseH(ii, kk) + Off(ii, kk)) * ww; n += ww;
                                }
                            target = Mathf.Lerp(cur, sum / n, 0.45f * w);
                            break;
                        }
                    }
                    target = Mathf.Clamp(target, -1.5f, 16f);
                    if (Mathf.Abs(target - cur) < 0.001f) continue;
                    LogColumn(i, k);
                    SetOff(i, k, target - bh);
                    FillColumn(i, k);
                    changed = true;
                }
            if (!changed) return false;
            for (int cx = (Mathf.Max(0, i0 - 1) / Chunk) * Chunk; cx <= Mathf.Min(NX - 1, i1 + 1); cx += Chunk)
                for (int cz = (Mathf.Max(0, k0 - 1) / Chunk) * Chunk; cz <= Mathf.Min(NZ - 1, k1 + 1); cz += Chunk)
                    Remesh(cx, cz);
            foreach (var f in flowers)
                if (f.go != null && new Vector2(f.p.x - p.x, f.p.z - p.z).magnitude < radius + 1f)
                    f.go.transform.position = new Vector3(0, GroundAt(f.p.x, f.p.z), 0);
            return true;
        }

        // ---------- сохранение правок ----------

        /// <summary>Правки рельефа для сохранения: (столбик x, столбик z, смещение) — только правленые страницы.</summary>
        public List<Vector3> OffsetData()
        {
            var l = new List<Vector3>();
            foreach (var kv in pages)
            {
                if (kv.Value.offset == null) continue;
                int i0 = (kv.Key / 1024) * Chunk, k0 = (kv.Key % 1024) * Chunk;
                for (int j = 0; j < Chunk * Chunk; j++)
                    if (Mathf.Abs(kv.Value.offset[j]) > 0.001f) l.Add(new Vector3(i0 + (j & (Chunk - 1)), k0 + j / Chunk, kv.Value.offset[j]));
            }
            return l;
        }

        /// <summary>Загрузить правки рельефа; shift — сдвиг индексов у сохранений из прежнего, маленького мира.</summary>
        public void LoadOffsets(List<Vector3> data, Vector2Int shift = default)
        {
            foreach (var pg in pages.Values) pg.offset = null;
            if (data != null)
                foreach (var d in data)
                {
                    int i = (int)d.x + shift.x, k = (int)d.y + shift.y;
                    if (i >= 0 && k >= 0 && i < NX && k < NZ) SetOff(i, k, d.z);
                }
            Invalidate();
            foreach (var f in flowers) if (f.go != null) f.go.transform.position = new Vector3(0, GroundAt(f.p.x, f.p.z), 0);
        }
    }

    /// <summary>Метка куска земли — для кисти ландшафта.</summary>
    /// <summary>Кусок подробной земли: его текстура цвета верха и свой материал (удаляются вместе с куском).</summary>
    public class TerrainChunk : MonoBehaviour { public Texture2D tex; public Material mat; }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Карта мира — единственный источник острова (папка <c>Assets/StreamingAssets/World</c>, едет со сборкой).
    /// На карте всё, кроме сущностей (лисички, трамваи, корабли, шары, звери):
    /// <list type="bullet">
    /// <item><c>world.json</c> — места и постройки (вид + параметры сборки), дома с дверями, участки, дороги с профилем
    ///   высоты, тропинки со ступеньками, рельсы и станции, реки и ручьи с уровнем воды, мосты, рейсы шаров, улицы
    ///   и площади; долина — участки, по которым запечена земля, ручей с уровнем воды по метрам, пруд, деревья.</item>
    /// <item><c>ground.bin</c> — каждый столбик 25 см: верх (число вокселов) и вид поверхности с оттенком.</item>
    /// <item><c>height.bin</c> — высота земли по сетке 1 м (для постановки вещей и путей), <c>zone.bin</c> — зоны по сетке 2 м.</item>
    /// <item><c>plants.bin</c> — каждое растение острова (вид, заготовка, место, поворот, размер), плитками 64 м.</item>
    /// <item><c>build.bin</c> — след построек по сетке 0,5 м: номер места, низ и верх вокселов (для проверок).</item>
    /// </list>
    /// Игра ничего из этого не генерирует и не досчитывает: земля, растения, пути и постройки — из карты; поверх
    /// карты — только правки игрока (кисть, дома, редактор города). Генераторы (<c>IslandGen</c>, <c>Routes</c>, планы
    /// <c>Landmarks</c>, правила вида земли) нужны только для черновика карты — <c>FoxLife.exe -worldbake папка</c>.
    /// Проверка карты без игры — <c>python Tools/worldcheck.py</c>.
    /// </summary>
    public static partial class WorldFile
    {
        public const int Version = 2;
        public const int Region = 256;                  // столбиков в куске земли (64 м)
        public const int CX = Island.W * 4, CZ = Island.H * 4; // столбиков 25 см
        public const int RX = (CX + Region - 1) / Region, RZ = (CZ + Region - 1) / Region;
        public const int HW = Island.W + 1, HH = Island.H + 1, ZW = Island.W / 2 + 1, ZH = Island.H / 2 + 1;

        // ================= данные =================

        [Serializable] public class ObjRec { public string k; public float[] f; public int[] i; }
        [Serializable] public class SiteRec { public string kind; public float x, z, r, yaw, bx, bz; public bool way; public int home = -1; public List<ObjRec> objs = new List<ObjRec>(); }
        [Serializable] public class PathRec { public string name; public float[] p; public float[] y; public float[] w; public float[] t; public int[] stairs; public float half; public bool dirt; }
        [Serializable] public class PlazaRec { public float[] p; public bool cobble; public int culture = -1; }
        [Serializable] public class StationRec { public string name; public float s, x, y, z, dx, dz; }
        [Serializable] public class TramRec { public string name; public float r, g, b; public float[] pts, acc, loopA, loopB; public int[] mode; public bool[] inValley; public List<StationRec> stations = new List<StationRec>(); }
        [Serializable] public class WayRec { public string name, mouth; public float[] p, surf; public float half0, half1, depth, length; public bool spring; }
        [Serializable] public class NodeRec { public int kind; public string name; public float x, z; }
        [Serializable] public class HomeRec { public float x, z, dx, dz, yaw, r; public int kind, site; }
        [Serializable] public class BalloonRec { public string from, to; public float ax, ay, az, bx, by, bz; }
        [Serializable] public class RiverRec { public string name, source, mouth; public float[] p; }
        [Serializable] public class SpotRec { public string name; public float x, z; }
        /// <summary>Поездка модели трафика (откуда, куда, зачем, сколько раз в день, нашёлся ли путь) — для проверки троп.</summary>
        [Serializable] public class TripRec { public float ax, az, bx, bz, w; public string why; public bool ok; }
        [Serializable] public class BridgeRec { public float cx, cz, dx, dz, len, width; }
        [Serializable] public class TreeRec { public float x, z, s; public bool pine; }
        [Serializable] public class FlowerRec { public float x, z; public int seed; }
        [Serializable] public class OverlapRec { public int a, b, cells; }
        [Serializable] public class DecorRec { public int k, seed; public float x, z, a; }
        [Serializable] public class VPropRec
        {
            public string name; public float x, z, yaw, cx, cz, bx, bz, y0, y1; public bool bridge;
            // рецепт: вид сборки Props, высота, числа и строка; участок долины, без которого украшения нет
            // (номер, вид, высота участка при запекании); занятые клетки — прямоугольники x, z, ш, г
            public string k, s; public float y, le; public float[] a; public int lot = -1, lk; public int[] blk;
        }
        [Serializable] public class CreekRec { public float[] p, level; public float half, pondX, pondZ, pondR; }
        [Serializable] public class VLotRec { public string name; public int x, z, w, h, kind; public bool removed; }
        [Serializable] public class LotRec { public string kind, use; public int home, site; public bool future; public float x, z, yaw, hw, front, back, doorX, doorZ; public int x0, z0, x1, z1; }

        [Serializable]
        public class WorldJson
        {
            public int version = Version;
            public int x0 = Island.X0, z0 = Island.Z0, w = Island.W, h = Island.H;
            public string baked;
            public float squareX, squareZ, tunnelYaw;
            public int doorsFixed;
            public List<string> strings = new List<string>();
            public List<SiteRec> sites = new List<SiteRec>();
            public List<HomeRec> homes = new List<HomeRec>();
            public List<LotRec> lots = new List<LotRec>();
            public List<NodeRec> nodes = new List<NodeRec>();
            public List<PathRec> roads = new List<PathRec>();
            public List<PathRec> lanes = new List<PathRec>();
            public List<PathRec> streets = new List<PathRec>();
            public List<PathRec> valleyStreets = new List<PathRec>(); // улицы Лисьей Долины (для проверок и карты)
            public List<PlazaRec> plazas = new List<PlazaRec>();
            public List<TramRec> trams = new List<TramRec>();
            public List<WayRec> waterways = new List<WayRec>();
            public List<RiverRec> rivers = new List<RiverRec>();
            public List<BalloonRec> balloons = new List<BalloonRec>();
            public List<BridgeRec> bridges = new List<BridgeRec>();
            public List<SpotRec> spots = new List<SpotRec>();
            public List<TripRec> trips = new List<TripRec>();
            // долина: ручей с уровнем воды по метрам, пруд, участки, по которым запечена земля, деревья
            public CreekRec creek;
            public List<VLotRec> valleyLots = new List<VLotRec>();
            public List<TreeRec> valleyTrees = new List<TreeRec>();
            public List<FlowerRec> valleyFlowers = new List<FlowerRec>();
            public List<DecorRec> valleyDecor = new List<DecorRec>(); // лесные украшения долины: 0 грибы, 1 бревно, 2 валун, 3 куст
            public List<VPropRec> valleyProps = new List<VPropRec>(); // украшения долины (их след — в build.bin, номера после мест)
            public int plants;
            public List<OverlapRec> overlaps = new List<OverlapRec>(); // постройки, задевшие друг друга вокселами (номера мест)
        }

        // ================= загрузка =================

        /// <summary>Запекание карты: игра работает на генераторах и записывает результат (<c>-worldbake</c>).</summary>
        public static bool BakeMode;
        public static string Dir => Path.Combine(Application.streamingAssetsPath, "World");
        /// <summary>Город по умолчанию (Лисья Долина): участки, стены и комнаты всех этажей, мебель, семьи — файл города карты.</summary>
        public static string TownPath => Path.Combine(Dir, "town.foxtown");

        static bool tried;
        static WorldJson data;
        static short[] hgrid;
        static byte[] zgrid;
        static byte[][] groundPacked;
        static IslandFoliage.Plant[][] plantTiles;
        public static float LoadMs;

        /// <summary>Карта загружена: земля, пути и постройки — из неё.</summary>
        public static bool Loaded { get { if (!tried) Load(); return data != null; } }
        public static WorldJson Data { get { if (!tried) Load(); return data; } }

        static void Load()
        {
            tried = true;
            foreach (var a in Environment.GetCommandLineArgs()) if (a == "-worldbake" || a == "-nomap") BakeMode = true;
            if (BakeMode) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                string dir = Dir, js = Path.Combine(dir, "world.json");
                if (!File.Exists(js)) { Debug.Log("FoxLife: карты мира нет — остров из генераторов"); return; }
                var d = JsonUtility.FromJson<WorldJson>(File.ReadAllText(js));
                long tJson = sw.ElapsedMilliseconds;
                if (d == null || d.version != Version || d.w != Island.W || d.h != Island.H) { Debug.LogWarning("FoxLife: карта мира другой версии — остров из генераторов"); return; }
                var hb = Inflate(File.ReadAllBytes(Path.Combine(dir, "height.bin")));
                hgrid = new short[HW * HH];
                Buffer.BlockCopy(hb, 0, hgrid, 0, hgrid.Length * 2);
                zgrid = Inflate(File.ReadAllBytes(Path.Combine(dir, "zone.bin")));
                long tGrid = sw.ElapsedMilliseconds;
                // земля по столбикам — один файл: число кусков, смещения, сжатые куски подряд (распаковка — по первому обращению)
                groundPacked = new byte[RX * RZ][];
                var sb = File.ReadAllBytes(Path.Combine(dir, "ground.bin"));
                int n = BitConverter.ToInt32(sb, 0), head = 4 + (n + 1) * 4;
                for (int r = 0; r < n && r < groundPacked.Length; r++)
                {
                    int a = BitConverter.ToInt32(sb, 4 + r * 4), b = BitConverter.ToInt32(sb, 8 + r * 4);
                    if (b > a) { groundPacked[r] = new byte[b - a]; Buffer.BlockCopy(sb, head + a, groundPacked[r], 0, b - a); }
                }
                plantTiles = ReadPlants(Inflate(File.ReadAllBytes(Path.Combine(dir, "plants.bin"))));
                data = d;
                Debug.Log($"FoxLife: карта мира — json {tJson} мс, сетки {tGrid - tJson} мс, земля и растения {sw.ElapsedMilliseconds - tGrid} мс");
            }
            catch (Exception e) { Debug.LogWarning("FoxLife: карта мира не загрузилась: " + e); data = null; }
            LoadMs = sw.ElapsedMilliseconds;
        }

        /// <summary>Высота земли (весь остров с долиной) — по сетке 1 м карты, между узлами плавно.</summary>
        public static float IslandH(float x, float z)
        {
            float fx = Mathf.Clamp(x - Island.X0, 0, HW - 1.001f), fz = Mathf.Clamp(z - Island.Z0, 0, HH - 1.001f);
            int i = (int)fx, k = (int)fz; float tx = fx - i, tz = fz - k; int a = i + k * HW;
            float h0 = hgrid[a] + (hgrid[a + 1] - hgrid[a]) * tx, h1 = hgrid[a + HW] + (hgrid[a + HW + 1] - hgrid[a + HW]) * tx;
            return (h0 + (h1 - h0) * tz) * 0.01f;
        }

        /// <summary>Зона острова — ближайший узел сетки 2 м.</summary>
        public static Zone ZoneAt(float x, float z)
        {
            int i = Mathf.Clamp(Mathf.RoundToInt((x - Island.X0) * 0.5f), 0, ZW - 1), k = Mathf.Clamp(Mathf.RoundToInt((z - Island.Z0) * 0.5f), 0, ZH - 1);
            return (Zone)zgrid[i + k * ZW];
        }

        // ---------- земля по столбикам 25 см: верх (число вокселов) и вид поверхности с оттенком ----------
        // Кусок 256 × 256 столбиков: сначала верхи разностями вдоль ряда (младшие байты, затем старшие), потом байт
        // вида: младшие 5 бит — вид поверхности, старшие 3 — оттенок (ряд поля, пятно травы, пласт скалы).
        const int RegionCache = 48;
        static readonly Dictionary<int, (short[] top, byte[] surf, int used)> regions = new Dictionary<int, (short[], byte[], int)>();
        static int regionClock;

        /// <summary>Столбик карты (номера — от угла острова): верх в вокселах (верх = −2 + top × 0,25 м) и байт вида.</summary>
        public static bool Column(int i, int k, out int top, out byte surf)
        {
            top = 0; surf = 0;
            if (i < 0 || k < 0 || i >= CX || k >= CZ) return false;
            int r = i / Region + k / Region * RX;
            if (!regions.TryGetValue(r, out var reg))
            {
                if (groundPacked[r] == null) return false;
                reg = (null, null, 0);
                DecodeRegion(r, Inflate(groundPacked[r]), out reg.top, out reg.surf);
                if (regions.Count >= RegionCache)
                {
                    int old = -1, oldUse = int.MaxValue;
                    foreach (var kv in regions) if (kv.Value.used < oldUse) { oldUse = kv.Value.used; old = kv.Key; }
                    regions.Remove(old);
                }
            }
            reg.used = ++regionClock;
            regions[r] = reg;
            int li = i % Region + k % Region * Region;
            top = reg.top[li]; surf = reg.surf[li];
            return true;
        }

        /// <summary>
        /// Верх столбика, предсказанный по сетке высот 1 м (целочисленно — одинаково в игре и в проверке на Python):
        /// в файле лежит только поправка к нему, почти всегда 0 — так земля по столбикам весит в разы меньше.
        /// </summary>
        public static int PredictTop(short[] hg, int i, int k)
        {
            int gi = i >> 2, gk = k >> 2, tx = 2 * (i & 3) + 1, tz = 2 * (k & 3) + 1;
            int a = hg[gi + gk * HW], b = hg[gi + 1 + gk * HW], c = hg[gi + (gk + 1) * HW], e = hg[gi + 1 + (gk + 1) * HW];
            int cm64 = a * (8 - tx) * (8 - tz) + b * tx * (8 - tz) + c * (8 - tx) * tz + e * tx * tz;
            int v = cm64 + 200 * 64 + 800; // (см + 200) / 25 с округлением
            return v < 0 ? 0 : v / 1600;
        }

        public static byte[] EncodeRegion(int rx, int rz, short[] top, byte[] surf, short[] hg)
        {
            int n = Region * Region;
            var raw = new byte[n * 3];
            for (int k = 0; k < Region; k++)
                for (int i = 0; i < Region; i++)
                {
                    int li = i + k * Region, ci = rx * Region + i, ck = rz * Region + k;
                    short d = ci < CX && ck < CZ ? (short)(top[li] - PredictTop(hg, ci, ck)) : (short)0;
                    raw[li] = (byte)(d & 0xFF); raw[n + li] = (byte)((d >> 8) & 0xFF);
                }
            Buffer.BlockCopy(surf, 0, raw, n * 2, n);
            return Deflate(raw);
        }

        static void DecodeRegion(int r, byte[] raw, out short[] top, out byte[] surf)
        {
            int n = Region * Region, rx = r % RX, rz = r / RX;
            top = new short[n]; surf = new byte[n];
            for (int k = 0; k < Region; k++)
                for (int i = 0; i < Region; i++)
                {
                    int li = i + k * Region, ci = rx * Region + i, ck = rz * Region + k;
                    if (ci >= CX || ck >= CZ) continue;
                    top[li] = (short)(PredictTop(hgrid, ci, ck) + (short)(raw[li] | (raw[n + li] << 8)));
                }
            Buffer.BlockCopy(raw, n * 2, surf, 0, n);
        }

        // ---------- растения: плитки 64 м, в каждой — список (сдвиг в плитке в мм, высота в см, вид, заготовка, поворот, размер) ----------

        /// <summary>Растения плитки 64 м (пусто — за краем острова).</summary>
        public static IslandFoliage.Plant[] PlantsIn(int tx, int tz)
        {
            if (!Loaded || tx < 0 || tz < 0 || tx >= IslandFoliage.TilesX || tz >= IslandFoliage.TilesZ) return Array.Empty<IslandFoliage.Plant>();
            var all = plantTiles[tx + tz * IslandFoliage.TilesX];
            // там, где пути долины пересчитаны после правок участков, растения на новых тропах не растут
            if (!Town.LiveNear(Island.X0 + tx * 64f, Island.Z0 + tz * 64f, 64f)) return all;
            var keep = new List<IslandFoliage.Plant>(all.Length);
            foreach (var p in all) if (!Town.LiveAt(p.x, p.z) || WorldGraph.LaneEdge(p.x, p.z, out _, out _) > 0.8f) keep.Add(p);
            return keep.ToArray();
        }

        public static byte[] WritePlants(List<IslandFoliage.Plant>[] tiles)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(tiles.Length);
                for (int t = 0; t < tiles.Length; t++)
                {
                    float x0 = Island.X0 + (t % IslandFoliage.TilesX) * 64f, z0 = Island.Z0 + (t / IslandFoliage.TilesX) * 64f;
                    w.Write(tiles[t].Count);
                    foreach (var p in tiles[t])
                    {
                        w.Write((ushort)Mathf.Clamp(Mathf.RoundToInt((p.x - x0) * 1000f), 0, 65535));
                        w.Write((ushort)Mathf.Clamp(Mathf.RoundToInt((p.z - z0) * 1000f), 0, 65535));
                        w.Write((short)Mathf.RoundToInt(p.y * 100f));
                        w.Write(p.kind); w.Write(p.seed);
                        w.Write((byte)(Mathf.RoundToInt(Mathf.Repeat(p.yaw, 360f) / 360f * 256f) & 255));
                        w.Write((byte)Mathf.Clamp(Mathf.RoundToInt(p.sc * 100f), 0, 255));
                    }
                }
                w.Flush();
                return Deflate(ms.ToArray());
            }
        }

        static IslandFoliage.Plant[][] ReadPlants(byte[] raw)
        {
            using (var r = new BinaryReader(new MemoryStream(raw)))
            {
                int n = r.ReadInt32();
                var tiles = new IslandFoliage.Plant[IslandFoliage.TilesX * IslandFoliage.TilesZ][];
                for (int t = 0; t < n; t++)
                {
                    float x0 = Island.X0 + (t % IslandFoliage.TilesX) * 64f, z0 = Island.Z0 + (t / IslandFoliage.TilesX) * 64f;
                    var a = new IslandFoliage.Plant[r.ReadInt32()];
                    for (int j = 0; j < a.Length; j++)
                    {
                        a[j].x = x0 + r.ReadUInt16() * 0.001f; a[j].z = z0 + r.ReadUInt16() * 0.001f; a[j].y = r.ReadInt16() * 0.01f;
                        a[j].kind = r.ReadByte(); a[j].seed = r.ReadByte(); a[j].yaw = r.ReadByte() / 256f * 360f; a[j].sc = r.ReadByte() * 0.01f;
                    }
                    if (t < tiles.Length) tiles[t] = a;
                }
                for (int t = 0; t < tiles.Length; t++) if (tiles[t] == null) tiles[t] = Array.Empty<IslandFoliage.Plant>();
                return tiles;
            }
        }

        // ================= файлы =================

        public static byte[] Deflate(byte[] raw)
        {
            using (var ms = new MemoryStream())
            {
                using (var ds = new DeflateStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) ds.Write(raw, 0, raw.Length);
                return ms.ToArray();
            }
        }

        static byte[] Inflate(byte[] packed)
        {
            using (var ms = new MemoryStream(packed))
            using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
            using (var o = new MemoryStream())
            {
                ds.CopyTo(o);
                return o.ToArray();
            }
        }

        // ================= пути и данные графа из карты =================

        public static Vector2[] V2s(float[] p) { var a = new Vector2[p.Length / 2]; for (int i = 0; i < a.Length; i++) a[i] = new Vector2(p[i * 2], p[i * 2 + 1]); return a; }
        static Vector3[] V3s(float[] p) { if (p == null || p.Length < 6) return null; var a = new Vector3[p.Length / 3]; for (int i = 0; i < a.Length; i++) a[i] = new Vector3(p[i * 3], p[i * 3 + 1], p[i * 3 + 2]); return a; }
        public static float[] Flat3(Vector3[] a) { if (a == null) return null; var p = new float[a.Length * 3]; for (int i = 0; i < a.Length; i++) { p[i * 3] = a[i].x; p[i * 3 + 1] = a[i].y; p[i * 3 + 2] = a[i].z; } return p; }
        public static float[] Flat(Vector2[] a) { var p = new float[a.Length * 2]; for (int i = 0; i < a.Length; i++) { p[i * 2] = a[i].x; p[i * 2 + 1] = a[i].y; } return p; }

        public static void LoadRoads(List<Vector2[]> list, List<float[]> ys, List<string> names, List<float[]> ws, List<float[]> ts)
        {
            foreach (var r in data.roads)
            {
                list.Add(V2s(r.p)); ys.Add(r.y); names.Add(r.name);
                int n = r.p.Length / 2;
                ws.Add(r.w != null && r.w.Length == n ? r.w : Fill(n, 1.7f)); ts.Add(r.t != null && r.t.Length == n ? r.t : Fill(n, 20f));
            }
        }

        static float[] Fill(int n, float v) { var a = new float[n]; for (int i = 0; i < n; i++) a[i] = v; return a; }

        public static void LoadWays(List<Island.Waterway> list)
        {
            foreach (var w in data.waterways)
                list.Add(new Island.Waterway { name = w.name, mouth = w.mouth, p = V2s(w.p), surf = w.surf, half0 = w.half0, half1 = w.half1, depth = w.depth, length = w.length, spring = w.spring });
        }

        public static List<WorldGraph.TramLine> LoadTrams()
        {
            var list = new List<WorldGraph.TramLine>();
            foreach (var t in data.trams)
            {
                int n = t.pts.Length / 3;
                var line = new WorldGraph.TramLine { name = t.name, color = new Color(t.r, t.g, t.b), pts = new Vector3[n], acc = t.acc, mode = t.mode, inValley = t.inValley, loopA = V3s(t.loopA), loopB = V3s(t.loopB) };
                for (int i = 0; i < n; i++) line.pts[i] = new Vector3(t.pts[i * 3], t.pts[i * 3 + 1], t.pts[i * 3 + 2]);
                foreach (var s in t.stations) line.stations.Add(new WorldGraph.Station { name = s.name, s = s.s, pos = new Vector3(s.x, s.y, s.z), dir = new Vector2(s.dx, s.dz) });
                list.Add(line);
            }
            return list;
        }
    }
}

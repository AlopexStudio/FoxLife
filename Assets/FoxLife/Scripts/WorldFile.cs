using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Карта мира — единый источник стартового острова (папка <c>Assets/StreamingAssets/World</c>, едет со сборкой):
    /// <list type="bullet">
    /// <item><c>world.json</c> — всё векторное и предметное: места и постройки (вид + параметры сборки), дома с дверями,
    ///   участки, дороги с профилем высоты, тропинки, рельсы (по земле / виадук / тоннель) и станции, реки и ручьи,
    ///   мосты, рейсы шаров, улицы столицы, места на карте.</item>
    /// <item><c>height.bin</c> — высота острова по сетке 1 м (сантиметры; между узлами — плавно), <c>zone.bin</c> — зоны по сетке 2 м.</item>
    /// <item><c>surf.bin</c> — вид поверхности каждого столбика 25 см (трава, дорога, снег, лепестки…), сжатые куски 64 × 64 м.</item>
    /// </list>
    /// Игра ничего из этого не генерирует: земля, пути и постройки берутся из карты. Генераторы (<c>IslandGen</c>,
    /// <c>Routes</c>, планы <c>Landmarks</c>) нужны только для черновика карты — <c>FoxLife.exe -worldbake папка</c>.
    /// Долина (участки, улицы, ручей) пока живёт по своим правилам в <see cref="Town"/>: на карте её место отмечено.
    /// </summary>
    public static partial class WorldFile
    {
        public const int Version = 1;
        public const int Region = 256;                  // столбиков в куске вида поверхности (64 м)
        public const int CX = Island.W * 4, CZ = Island.H * 4; // столбиков 25 см
        public const int RX = CX / Region, RZ = CZ / Region;
        const int HW = Island.W + 1, HH = Island.H + 1, ZW = Island.W / 2 + 1, ZH = Island.H / 2 + 1;

        // ================= данные =================

        [Serializable] public class ObjRec { public string k; public float[] f; public int[] i; }
        [Serializable] public class SiteRec { public string kind; public float x, z, r, yaw, bx, bz; public bool way; public int home = -1; public List<ObjRec> objs = new List<ObjRec>(); }
        [Serializable] public class PathRec { public string name; public float[] p; public float[] y; public int[] stairs; public float half; public bool dirt; }
        [Serializable] public class PlazaRec { public float[] p; public bool cobble; }
        [Serializable] public class StationRec { public string name; public float s, x, y, z, dx, dz; }
        [Serializable] public class TramRec { public string name; public float r, g, b; public float[] pts, acc; public int[] mode; public bool[] inValley; public List<StationRec> stations = new List<StationRec>(); }
        [Serializable] public class WayRec { public string name, mouth; public float[] p, surf; public float half0, half1, depth, length; public bool spring; }
        [Serializable] public class NodeRec { public int kind; public string name; public float x, z; }
        [Serializable] public class HomeRec { public float x, z, dx, dz, yaw, r; public int kind, site; }
        [Serializable] public class BalloonRec { public string from, to; public float ax, ay, az, bx, by, bz; }
        [Serializable] public class RiverRec { public string name, source, mouth; public float[] p; }
        [Serializable] public class SpotRec { public string name; public float x, z; }
        [Serializable] public class BridgeRec { public float cx, cz, dx, dz, len, width; }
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
            public List<PlazaRec> plazas = new List<PlazaRec>();
            public List<TramRec> trams = new List<TramRec>();
            public List<WayRec> waterways = new List<WayRec>();
            public List<RiverRec> rivers = new List<RiverRec>();
            public List<BalloonRec> balloons = new List<BalloonRec>();
            public List<BridgeRec> bridges = new List<BridgeRec>();
            public List<SpotRec> spots = new List<SpotRec>();
        }

        // ================= загрузка =================

        /// <summary>Запекание карты: игра работает на генераторах и записывает результат (<c>-worldbake</c>).</summary>
        public static bool BakeMode;
        public static string Dir => Path.Combine(Application.streamingAssetsPath, "World");

        static bool tried;
        static WorldJson data;
        static short[] hgrid;
        static byte[] zgrid;
        static byte[][] surfPacked, surf;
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
                // вид земли — один файл: число кусков, смещения, сжатые куски подряд (распаковка — по первому обращению)
                surfPacked = new byte[RX * RZ][]; surf = new byte[RX * RZ][];
                var sb = File.ReadAllBytes(Path.Combine(dir, "surf.bin"));
                int n = BitConverter.ToInt32(sb, 0), head = 4 + (n + 1) * 4;
                for (int r = 0; r < n && r < surfPacked.Length; r++)
                {
                    int a = BitConverter.ToInt32(sb, 4 + r * 4), b = BitConverter.ToInt32(sb, 8 + r * 4);
                    if (b > a) { surfPacked[r] = new byte[b - a]; Buffer.BlockCopy(sb, head + a, surfPacked[r], 0, b - a); }
                }
                data = d;
                Debug.Log($"FoxLife: карта мира — json {tJson} мс, сетки {tGrid - tJson} мс, вид земли {sw.ElapsedMilliseconds - tGrid} мс");
            }
            catch (Exception e) { Debug.LogWarning("FoxLife: карта мира не загрузилась: " + e); data = null; }
            LoadMs = sw.ElapsedMilliseconds;
        }

        /// <summary>Высота острова (без долины) — по сетке 1 м карты, между узлами плавно.</summary>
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

        /// <summary>Вид поверхности столбика (номера столбиков — от угла острова). false — нет в карте.</summary>
        public static bool SurfAt(int i, int k, out byte s)
        {
            s = 0;
            if (i < 0 || k < 0 || i >= CX || k >= CZ) return false;
            int r = i / Region + k / Region * RX;
            var a = surf[r];
            if (a == null)
            {
                if (surfPacked[r] == null) return false;
                a = surf[r] = Inflate(surfPacked[r]);
            }
            s = a[i % Region + k % Region * Region];
            return s != 255;
        }

        // ================= файлы =================

        static byte[] Deflate(byte[] raw)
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
        public static float[] Flat(Vector2[] a) { var p = new float[a.Length * 2]; for (int i = 0; i < a.Length; i++) { p[i * 2] = a[i].x; p[i * 2 + 1] = a[i].y; } return p; }

        public static void LoadRoads(List<Vector2[]> list, List<float[]> ys, List<string> names)
        {
            foreach (var r in data.roads) { list.Add(V2s(r.p)); ys.Add(r.y); names.Add(r.name); }
        }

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
                var line = new WorldGraph.TramLine { name = t.name, color = new Color(t.r, t.g, t.b), pts = new Vector3[n], acc = t.acc, mode = t.mode, inValley = t.inValley };
                for (int i = 0; i < n; i++) line.pts[i] = new Vector3(t.pts[i * 3], t.pts[i * 3 + 1], t.pts[i * 3 + 2]);
                foreach (var s in t.stations) line.stations.Add(new WorldGraph.Station { name = s.name, s = s.s, pos = new Vector3(s.x, s.y, s.z), dir = new Vector2(s.dx, s.dz) });
                list.Add(line);
            }
            return list;
        }
    }
}

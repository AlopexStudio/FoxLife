using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Растительность острова начерно: деревья, ёлки, цветущие сады, великаны Старолесья, светящиеся грибы
    /// Мшистого леса и кусты. Строится плитками 64 × 64 м вокруг камеры из нескольких заготовок (воксельные сетки),
    /// каждая плитка — одна объединённая сетка. Расстановка детерминированная (одинаковая при каждой постройке),
    /// с разбросом позиций, поворотов и размеров — без ровных рядов. В долине — свои деревья, тут их не ставим.
    /// </summary>
    public class IslandFoliage : MonoBehaviour
    {
        const float Tile = 64f;
        enum Kind { Tree, Pine, Blossom, Elder, Shroom, Bush, Orchard }

        Material mat;
        readonly Dictionary<Kind, Mesh[]> protos = new Dictionary<Kind, Mesh[]>();
        readonly Dictionary<Vector2Int, GameObject> tiles = new Dictionary<Vector2Int, GameObject>();
        float timer;
        readonly List<Vector2Int> wanted = new List<Vector2Int>();

        public void Init(Material m)
        {
            mat = m;
            protos[Kind.Tree] = new[] { MakeTree(1, 1.8f, false), MakeTree(2, 2.2f, false), MakeTree(3, 1.6f, false) };
            protos[Kind.Orchard] = new[] { MakeTree(4, 1.5f, false, true), MakeTree(5, 1.4f, false, true) };
            protos[Kind.Blossom] = new[] { MakeTree(6, 1.7f, true), MakeTree(7, 2.0f, true) };
            protos[Kind.Pine] = new[] { MakePine(8, 4.5f), MakePine(9, 6f) };
            protos[Kind.Elder] = new[] { MakeElder(10), MakeElder(11) };
            protos[Kind.Shroom] = new[] { MakeShroom(12, false), MakeShroom(13, true) };
            protos[Kind.Bush] = new[] { MakeBush(14), MakeBush(15) };
        }

        static Color H(string hex) { ColorUtility.TryParseHtmlString(hex, out var c); return c; }
        static float Hs(int x, int y, int z) => VoxelTerrain.Hash(x, y, z);

        // ---------- заготовки ----------

        Mesh Build(int r, int ht, float s, System.Func<int, int, int, Color32?> cell)
        {
            var cache = new Color32?[r * ht * r];
            for (int y = 0; y < ht; y++) for (int z = 0; z < r; z++) for (int x = 0; x < r; x++) cache[(y * r + z) * r + x] = cell(x, y, z);
            var go = VoxelTerrain.MeshColored((x, y, z) => x >= 0 && y >= 0 && z >= 0 && x < r && y < ht && z < r && cache[(y * r + z) * r + x].HasValue,
                (x, y, z) => cache[(y * r + z) * r + x].Value, 0, 0, 0, r, ht, r, s, new Vector3(-r * s / 2, 0, -r * s / 2), mat, transform, "заготовка");
            var mesh = go.GetComponent<MeshFilter>().sharedMesh;
            Destroy(go);
            return mesh;
        }

        static Color32 V(Color c, int x, int y, int z, float a = 0.05f)
        {
            float k = (Hs(x, y, z) - 0.5f) * 2f * a;
            return new Color(Mathf.Clamp01(c.r + k), Mathf.Clamp01(c.g + k), Mathf.Clamp01(c.b + k));
        }

        Mesh MakeTree(int seed, float crown, bool blossom, bool apples = false)
        {
            const float s = 0.25f;
            int r = Mathf.CeilToInt(crown * 2.4f / s) + 2, trunkH = 8 + seed % 3, ht = trunkH + Mathf.CeilToInt(crown * 2f / s) + 2;
            var leafA = blossom ? H("#F2A7C6") : H("#78B25E"); var leafB = blossom ? H("#F7C6DA") : H("#8CC26E"); var bark = H("#7A5534");
            float c = (r - 1) / 2f, cy = trunkH + crown / s * 0.85f;
            return Build(r, ht, s, (x, y, z) =>
            {
                float dx = x - c, dz = z - c;
                if (y < trunkH + 2 && Mathf.Abs(dx) < 1 && Mathf.Abs(dz) < 1) return V(bark, x, y, z);
                float rr = crown / s * (1f + (Hs(x / 2, y / 2, z / 2 + seed) - 0.5f) * 0.25f);
                float d = new Vector3(dx, (y - cy) * 1.15f, dz).magnitude;
                if (d > rr) return null;
                if (apples && Hs(x, y + seed, z) > 0.95f) return V(H("#E2504A"), x, y, z, 0.03f);
                return V(Hs(x, y, z + seed) > 0.5f ? leafA : leafB, x, y, z);
            });
        }

        Mesh MakePine(int seed, float height)
        {
            const float s = 0.25f;
            int ht = Mathf.CeilToInt(height / s) + 2, r = Mathf.CeilToInt(height * 0.55f / s) + 2;
            var needleA = H("#3E6B45"); var needleB = H("#4E7D52"); var bark = H("#6A4A30");
            float c = (r - 1) / 2f;
            return Build(r, ht, s, (x, y, z) =>
            {
                float dx = x - c, dz = z - c;
                if (y < 4 && Mathf.Abs(dx) < 1 && Mathf.Abs(dz) < 1) return V(bark, x, y, z);
                if (y < 3) return null;
                float t = (y - 3f) / (ht - 3f);
                float rad = (1f - t) * r * 0.5f * (0.85f + 0.25f * Mathf.Repeat(y * 0.37f, 1f));
                if (new Vector2(dx, dz).magnitude > rad) return null;
                return V(Hs(x, y, z + seed) > 0.5f ? needleA : needleB, x, y, z);
            });
        }

        Mesh MakeElder(int seed)
        {
            // великан Старолесья: толстый ствол с корнями и огромная крона
            const float s = 0.4f;
            int r = 36, ht = 52;
            var bark = H("#6E4B2E"); var barkL = H("#82603E"); var leafA = H("#4F8F4A"); var leafB = H("#62A355"); var moss = H("#8FB07A");
            float c = (r - 1) / 2f;
            return Build(r, ht, s, (x, y, z) =>
            {
                float dx = x - c, dz = z - c, dr = new Vector2(dx, dz).magnitude;
                float trunk = y < 4 ? 4.5f - y * 0.4f : 2.6f;
                if (y < 30 && dr < trunk + Mathf.Sin(Mathf.Atan2(dz, dx) * 5f + seed) * 0.6f) return V(y < 6 && Hs(x, y, z) > 0.8f ? moss : Hs(x, y, z) > 0.5f ? bark : barkL, x, y, z);
                float d = new Vector3(dx, (y - 38f) * 1.4f, dz).magnitude;
                float rr = 16f * (1f + (Hs(x / 3, y / 3, z / 3 + seed) - 0.5f) * 0.3f);
                if (y > 26 && d < rr) return V(Hs(x, y, z + seed) > 0.5f ? leafA : leafB, x, y, z);
                return null;
            });
        }

        Mesh MakeShroom(int seed, bool tall)
        {
            // светящийся гриб Мшистого леса: бледная ножка, фиолетовая или бирюзовая шляпка с пятнышками
            const float s = 0.2f;
            int r = tall ? 16 : 12, stem = tall ? 14 : 8, ht = stem + 6;
            var cap = tall ? H("#9C6FE0") : H("#5FD3C4"); var spot = H("#F4ECFF"); var stemC = H("#EDE6DA");
            float c = (r - 1) / 2f;
            return Build(r, ht, s, (x, y, z) =>
            {
                float dx = x - c, dz = z - c, dr = new Vector2(dx, dz).magnitude;
                if (y < stem && dr < 1.6f) return V(stemC, x, y, z, 0.03f);
                if (y >= stem - 1)
                {
                    float rad = r * 0.5f - (y - stem + 1) * 1.3f;
                    if (dr < rad) return Hs(x, y, z + seed) > 0.9f && y > stem ? (Color32)spot : V(cap, x, y, z, 0.04f);
                }
                return null;
            });
        }

        Mesh MakeBush(int seed)
        {
            const float s = 0.25f;
            int r = 9, ht = 6;
            var a = H("#6FA457"); var b = H("#82B868");
            float c = (r - 1) / 2f;
            return Build(r, ht, s, (x, y, z) =>
            {
                float d = new Vector3(x - c, y * 1.4f, z - c).magnitude;
                if (d > 4.3f + (Hs(x, y, z + seed) - 0.5f)) return null;
                if (Hs(x, y + 7, z + seed) > 0.94f) return (Color32)H("#F7DE7E");
                return V(Hs(x, y, z + seed) > 0.5f ? a : b, x, y, z);
            });
        }

        // ---------- плитки вокруг камеры ----------

        void Update()
        {
            var g = Game.I;
            if (mat == null || g == null || g.cam == null || g.house == null || g.house.terrain == null || g.loading) return;
            timer -= Time.unscaledDeltaTime;
            if (timer <= 0)
            {
                timer = 0.4f;
                var f = g.cam.target;
                float radius = Mathf.Clamp(g.cam.dist * 3.2f, 140f, 320f);
                wanted.Clear();
                int i0 = Mathf.FloorToInt((f.x - radius - Town.MinX) / Tile), i1 = Mathf.FloorToInt((f.x + radius - Town.MinX) / Tile);
                int k0 = Mathf.FloorToInt((f.z - radius - Town.MinZ) / Tile), k1 = Mathf.FloorToInt((f.z + radius - Town.MinZ) / Tile);
                for (int i = Mathf.Max(0, i0); i <= Mathf.Min(Town.W / (int)Tile, i1); i++)
                    for (int k = Mathf.Max(0, k0); k <= Mathf.Min(Town.H / (int)Tile, k1); k++)
                    {
                        float cx = Town.MinX + (i + 0.5f) * Tile, cz = Town.MinZ + (k + 0.5f) * Tile;
                        if (new Vector2(cx - f.x, cz - f.z).magnitude < radius) wanted.Add(new Vector2Int(i, k));
                    }
                wanted.Sort((a, b) => Dist(a, f).CompareTo(Dist(b, f)));
                var gone = new List<Vector2Int>();
                foreach (var kv in tiles) if (Dist(kv.Key, f) > radius + 60f) gone.Add(kv.Key);
                foreach (var k in gone) { if (tiles[k] != null) Destroy(tiles[k]); tiles.Remove(k); }
            }
            foreach (var t in wanted)
            {
                if (tiles.ContainsKey(t)) continue;
                tiles[t] = BuildTile(t);
                break; // одна плитка за кадр
            }
        }

        static float Dist(Vector2Int t, Vector3 f) => new Vector2(Town.MinX + (t.x + 0.5f) * Tile - f.x, Town.MinZ + (t.y + 0.5f) * Tile - f.z).magnitude;

        /// <summary>Сколько растений на сотку и каких — по зоне (−1 — ничего).</summary>
        static Kind? Pick(Zone z, float h, float r, out float density)
        {
            density = 0;
            switch (z)
            {
                case Zone.Elderwood: density = 0.5f; return r < 0.12f ? Kind.Elder : r < 0.7f ? Kind.Tree : Kind.Bush;
                case Zone.Mosslight: density = 0.6f; return r < 0.45f ? Kind.Shroom : r < 0.85f ? Kind.Tree : Kind.Bush;
                case Zone.Frostpeak: density = h > Island.SnowLine + 3f ? 0.05f : 0.45f; return r < 0.85f ? Kind.Pine : Kind.Bush;
                case Zone.Blossom: density = 0.22f; return r < 0.5f ? Kind.Blossom : r < 0.75f ? Kind.Orchard : Kind.Bush;
                case Zone.Fields: density = 0.025f; return r < 0.5f ? Kind.Tree : Kind.Bush;
                case Zone.Capital: density = 0.02f; return Kind.Tree;
                case Zone.Crystal: density = 0.12f; return r < 0.5f ? Kind.Pine : Kind.Bush;
                case Zone.Cape: density = 0.05f; return r < 0.4f ? Kind.Pine : Kind.Bush;
                case Zone.Meadow: density = 0.1f; return r < 0.55f ? Kind.Tree : r < 0.7f ? Kind.Pine : Kind.Bush;
                case Zone.Coast: case Zone.Sunshell: density = 0.015f; return Kind.Bush;
                default: return null;
            }
        }

        GameObject BuildTile(Vector2Int t)
        {
            var parts = new Dictionary<Kind, List<CombineInstance>>();
            float x0 = Town.MinX + t.x * Tile, z0 = Town.MinZ + t.y * Tile;
            // точки на сетке 4 м со сдвигом — живой разброс без рядов
            for (int gx = 0; gx < Tile / 4; gx++)
                for (int gz = 0; gz < Tile / 4; gz++)
                {
                    int hx = t.x * 16 + gx, hz = t.y * 16 + gz;
                    float x = x0 + gx * 4f + 0.4f + Hs(hx, 1, hz) * 3.2f, z = z0 + gz * 4f + 0.4f + Hs(hx, 2, hz) * 3.2f;
                    if (Island.ValleyWeight(x, z) > 0.02f) continue;
                    var zone = Island.ZoneAt(x, z);
                    float h = Town.Height(x, z);
                    if (h < 0.3f) continue;
                    var kind = Pick(zone, h, Hs(hx, 3, hz), out float density);
                    // лесистость пятнами: где-то чаща, где-то поляна
                    density *= Mathf.Lerp(0.25f, 1.6f, Mathf.PerlinNoise(x * 0.012f + 9f, z * 0.012f + 2f));
                    if (kind == null || Hs(hx, 4, hz) > density * 1.6f) continue;
                    if (Island.RiverDist(x, z) < 12f || Island.LakeDist(x, z) < 1.1f || Island.CoastDist(x, z) < 6f) continue;
                    float y = Mathf.Round(h * 4f) / 4f; // верх столбика земли (правки игрока тут, вдали от долины, не учитываем)
                    var arr = protos[kind.Value];
                    var mesh = arr[(int)(Hs(hx, 5, hz) * arr.Length) % arr.Length];
                    float sc = 0.8f + Hs(hx, 6, hz) * 0.45f;
                    var m = Matrix4x4.TRS(new Vector3(x - x0, y, z - z0), Quaternion.Euler(0, Hs(hx, 7, hz) * 360f, 0), Vector3.one * sc);
                    if (!parts.TryGetValue(kind.Value, out var l)) parts[kind.Value] = l = new List<CombineInstance>();
                    l.Add(new CombineInstance { mesh = mesh, transform = m });
                }
            if (parts.Count == 0) return null;
            var all = new List<CombineInstance>();
            foreach (var l in parts.Values) all.AddRange(l);
            var combined = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            combined.CombineMeshes(all.ToArray(), true, true);
            var go = new GameObject("растения острова");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(x0, 0, z0);
            go.AddComponent<MeshFilter>().sharedMesh = combined;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return go;
        }

        public int TileCount => tiles.Count;
    }
}

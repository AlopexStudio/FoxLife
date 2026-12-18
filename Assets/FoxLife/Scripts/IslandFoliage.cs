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
        public const float Tile = 64f;
        internal enum Kind { Tree, Pine, Blossom, Elder, Shroom, Bush, Orchard, Birch, Flowers, Rock, Reed, Palm, Willow }

        Material mat;
        readonly Dictionary<Kind, Mesh[]> protos = new Dictionary<Kind, Mesh[]>();
        readonly Dictionary<Vector2Int, GameObject> tiles = new Dictionary<Vector2Int, GameObject>();
        float timer;
        readonly List<Vector2Int> wanted = new List<Vector2Int>();

        internal static int BenchPrototypeCaptures { get; private set; }
        internal bool BenchFarComplete => farComplete;
        internal Mesh BenchPrototype(int kind, int variant) =>
            protos.TryGetValue((Kind)kind, out var meshes) && variant >= 0 && variant < meshes.Length ? meshes[variant] : null;
        internal Mesh BenchFarTile(int x, int z) =>
            x >= 0 && x < FoliageGeometry.FarX && z >= 0 && z < FoliageGeometry.FarZ
                ? farGos[x + z * FoliageGeometry.FarX]?.GetComponent<MeshFilter>()?.sharedMesh : null;

        public void Init(Material m)
        {
            // В режиме запекания растительность создаётся отдельно из исходных записей.
            if (WorldFile.BakeMode) return;
            using var benchPrototypes = BenchProbe.Measure(BenchStage.PlantPrototype);
            mat = m;
            var data = WorldFile.Foliage ?? throw new System.InvalidOperationException("Сетки растений карты не загружены.");
            for (int k = 0; k < FoliageGeometry.KindCount; k++)
            {
                var meshes = new Mesh[FoliageGeometry.Variants[k]];
                for (int v = 0; v < meshes.Length; v++) meshes[v] = data.CreatePrototype(k, v);
                protos.Add((Kind)k, meshes);
            }
            farMat = new Material(m);
            farMat.SetFloat("_LodClip", 2f);
            StartCoroutine(BuildFarAsync());
        }

        internal static void DestroyTemporary(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj); else DestroyImmediate(obj);
        }

        /// <summary>Исходные рецепты вызываются только при запекании файла растительности.</summary>
        internal Mesh[][] CapturePrototypeMeshes()
        {
            BenchPrototypeCaptures++;
            var result = new Mesh[FoliageGeometry.KindCount][];
            result[(int)Kind.Tree] = new[] { MakeTree(1, 1.8f, false), MakeTree(2, 2.2f, false), MakeTree(3, 1.6f, false) };
            result[(int)Kind.Orchard] = new[] { MakeTree(4, 1.5f, false, true), MakeTree(5, 1.4f, false, true) };
            result[(int)Kind.Blossom] = new[] { MakeTree(6, 1.7f, true), MakeTree(7, 2.0f, true) };
            result[(int)Kind.Pine] = new[] { MakePine(8, 4.5f), MakePine(9, 6f) };
            result[(int)Kind.Elder] = new[] { MakeElder(10), MakeElder(11) };
            result[(int)Kind.Shroom] = new[] { MakeShroom(12, false), MakeShroom(13, true) };
            result[(int)Kind.Bush] = new[] { MakeBush(14), MakeBush(15) };
            result[(int)Kind.Birch] = new[] { MakeBirch(16), MakeBirch(17) };
            result[(int)Kind.Flowers] = new[] { MakeFlowers(18, H("#F27C9B")), MakeFlowers(19, H("#F6D365")), MakeFlowers(20, H("#A9C3F0")), MakeFlowers(21, H("#FFF8EE")), MakeFlowers(22, H("#E8504A")), MakeFlowers(23, H("#B98BE0")) };
            result[(int)Kind.Rock] = new[] { MakeRock(24, 3.5f), MakeRock(25, 5f), MakeRock(26, 2.5f) };
            result[(int)Kind.Reed] = new[] { MakeReed(27), MakeReed(28) };
            result[(int)Kind.Palm] = new[] { MakePalm(29), MakePalm(30) };
            result[(int)Kind.Willow] = new[] { MakeWillow(31, 2.6f), MakeWillow(32, 3.1f) };
            return result;
        }

        // ---------- дальний лес из сохранённых сеток ----------

        Material farMat;
        readonly GameObject[] farGos = new GameObject[FoliageGeometry.FarX * FoliageGeometry.FarZ];
        readonly bool[][] farMasks = new bool[FoliageGeometry.FarX * FoliageGeometry.FarZ][];
        bool farComplete;
        int farCheckIndex;
        float farCheckTimer;

        void OnDestroy()
        {
            foreach (var t in tiles.Values) VoxelTerrain.KillMeshes(t);
            foreach (var g in farGos) VoxelTerrain.KillMeshes(g);
            foreach (var arr in protos.Values) foreach (var m in arr) DestroyTemporary(m);
            DestroyTemporary(farMat);
        }

        /// <summary>До скольких метров от камеры точно стоят настоящие деревья.</summary>
        public float NearRadius { get; private set; }

        static readonly Color FLeafA = H("#6FA857"), FLeafB = H("#83BB66"), FPink = H("#F0A9C8"), FPine = H("#3F6D47"), FPineB = H("#4B7B51"),
            FElder = H("#4E8C49"), FBark = H("#6E4B2E"), FViolet = H("#9A72DA"), FTeal = H("#5CC9BB"), FStem = H("#E8E0D2"), FBush = H("#72A85A"), FBirch = H("#EEEAE2"), FBirchLeaf = H("#A9CC6E"), FWillow = H("#98C46A");

        public static void Box(List<Vector3> v, List<Vector3> n, List<Color32> c, List<int> t, Vector3 p, Vector3 size, float yaw, Color col)
        {
            var q = Quaternion.Euler(0, yaw, 0);
            Vector3 hx = q * new Vector3(size.x * 0.5f, 0, 0), hz = q * new Vector3(0, 0, size.z * 0.5f), up = new Vector3(0, size.y, 0);
            Color top = Color.Lerp(col, Color.white, 0.06f);
            void Face(Vector3 a, Vector3 b, Vector3 cc, Vector3 d, Vector3 nn, Color fc)
            {
                int i = v.Count;
                v.Add(a); v.Add(b); v.Add(cc); v.Add(d);
                for (int k = 0; k < 4; k++) { n.Add(nn); c.Add(fc); }
                t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }
            Vector3 b0 = p - hx - hz, b1 = p - hx + hz, b2 = p + hx + hz, b3 = p + hx - hz;
            Face(b0 + up, b1 + up, b2 + up, b3 + up, Vector3.up, top);
            Face(b0, b0 + up, b3 + up, b3, -hz.normalized, col);
            Face(b3, b3 + up, b2 + up, b2, hx.normalized, col);
            Face(b2, b2 + up, b1 + up, b1, hz.normalized, col);
            Face(b1, b1 + up, b0 + up, b0, -hx.normalized, col);
        }

        static Color Jit(Color c, float r) => new Color(Mathf.Clamp01(c.r + (r - 0.5f) * 0.08f), Mathf.Clamp01(c.g + (r - 0.5f) * 0.1f), Mathf.Clamp01(c.b + (r - 0.5f) * 0.06f));

        /// <summary>Запекает прежние дальние формы вместе с диапазоном каждого растения.</summary>
        internal static FoliageGeometry.MeshData CaptureFarTile(int x, int z,
            System.Func<int, int, IList<Plant>> plantsAt, out FoliageGeometry.Range[] ranges)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color32>(); var t = new List<int>();
            var refs = new List<FoliageGeometry.Range>();
            int span = FoliageGeometry.FarTile / (int)Tile;
            for (int ptx = 0; ptx < span; ptx++)
                for (int ptz = 0; ptz < span; ptz++)
                {
                    int ti = x * span + ptx, tk = z * span + ptz;
                    if (ti >= TilesX || tk >= TilesZ) continue;
                    var plants = plantsAt(ti, tk);
                    for (int i = 0; i < plants.Count; i++)
                    {
                        var pl = plants[i];
                        int firstV = v.Count, firstI = t.Count;
                            var kind = (Kind?)(Kind)pl.kind;
                            if (kind == Kind.Flowers || kind == Kind.Rock || kind == Kind.Reed) continue; // издали мелочь не видна
                            int hx = Mathf.RoundToInt(pl.x * 4f), hz = Mathf.RoundToInt(pl.z * 4f);
                            if (Hs(hx, 24, hz) > 0.55f) continue;
                            float sc = pl.sc, yaw = pl.yaw, r = pl.seed / 255f;
                            var p = new Vector3(pl.x, pl.y - 0.1f, pl.z);
                            switch (kind.Value)
                            {
                                case Kind.Tree: case Kind.Orchard: case Kind.Blossom: case Kind.Birch: case Kind.Palm: case Kind.Willow:
                                {
                                    float cr = (kind == Kind.Tree || kind == Kind.Willow ? 3.8f : 3.2f) * sc;
                                    Box(v, n, c, t, p, new Vector3(0.5f, 2.2f * sc, 0.5f), yaw, kind == Kind.Birch ? FBirch : FBark);
                                    Box(v, n, c, t, p + Vector3.up * 1.8f * sc, new Vector3(cr, cr * 0.85f, cr), yaw, Jit(kind == Kind.Blossom ? FPink : kind == Kind.Birch ? FBirchLeaf : kind == Kind.Willow ? FWillow : r > 0.5f ? FLeafA : FLeafB, r));
                                    break;
                                }
                                case Kind.Pine:
                                    Box(v, n, c, t, p + Vector3.up * 0.7f * sc, new Vector3(3f * sc, 2.4f * sc, 3f * sc), yaw, Jit(FPine, r));
                                    Box(v, n, c, t, p + Vector3.up * 3.1f * sc, new Vector3(1.9f * sc, 2.2f * sc, 1.9f * sc), yaw + 20f, Jit(FPineB, r));
                                    Box(v, n, c, t, p + Vector3.up * 5.3f * sc, new Vector3(0.8f * sc, 1.2f * sc, 0.8f * sc), yaw, Jit(FPine, r));
                                    break;
                                case Kind.Elder:
                                    Box(v, n, c, t, p, new Vector3(2.2f * sc, 13f * sc, 2.2f * sc), yaw, FBark);
                                    Box(v, n, c, t, p + Vector3.up * 11f * sc, new Vector3(13f * sc, 7f * sc, 13f * sc), yaw, Jit(FElder, r));
                                    break;
                                case Kind.Shroom:
                                {
                                    bool tall = r > 0.5f;
                                    float st = (tall ? 2.8f : 1.6f) * sc;
                                    Box(v, n, c, t, p, new Vector3(0.6f, st, 0.6f), yaw, FStem);
                                    Box(v, n, c, t, p + Vector3.up * st, new Vector3(2.8f * sc, 0.8f * sc, 2.8f * sc), yaw, tall ? FViolet : FTeal);
                                    break;
                                }
                                default:
                                    Box(v, n, c, t, p, new Vector3(2.1f * sc, 1.2f * sc, 2.1f * sc), yaw, Jit(FBush, r));
                                    break;
                            }
                            refs.Add(new FoliageGeometry.Range { tile = ti + tk * TilesX, plant = i,
                                vertices = v.Count - firstV, indices = t.Count - firstI });
                    }
                }
            ranges = refs.ToArray();
            return new FoliageGeometry.MeshData { vertices = v.ToArray(), normals = n.ToArray(), colors = c.ToArray(), indices = t.ToArray() };
        }

        bool[] FarVisibility(int x, int z)
        {
            float x0 = Town.MinX + x * FoliageGeometry.FarTile, z0 = Town.MinZ + z * FoliageGeometry.FarTile;
            if (!Town.LiveNear(x0, z0, FoliageGeometry.FarTile)) return null;
            return WorldFile.Foliage.Visibility(x, z, WorldFile.PlantVisible);
        }

        static bool SameMask(bool[] a, bool[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        void SetFarTile(int x, int z, bool[] mask)
        {
            int index = x + z * FoliageGeometry.FarX;
            var mesh = WorldFile.Foliage.CreateFar(x, z, mask);
            var go = farGos[index];
            if (mesh == null)
            {
                VoxelTerrain.KillMeshes(go); farGos[index] = null; farMasks[index] = mask;
                return;
            }
            if (go == null)
            {
                go = new GameObject("дальний лес"); farGos[index] = go;
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>();
                var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = farMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            var filter = go.GetComponent<MeshFilter>();
            var old = filter.sharedMesh; filter.sharedMesh = mesh; DestroyTemporary(old);
            farMasks[index] = mask;
            if (BenchProbe.Enabled)
            {
                int count = 0;
                if (mask == null) count = WorldFile.Foliage.far[index].ranges.Length;
                else foreach (bool visible in mask) if (visible) count++;
                // Представление учитывает растения и одну созданную сетку плитки.
                BenchProbe.Hit(WorldSource.FarPlants, WorldStep.Represent, count + 1);
            }
        }

        System.Collections.IEnumerator BuildFarAsync()
        {
            for (int z = 0; z < FoliageGeometry.FarZ; z++)
                for (int x = 0; x < FoliageGeometry.FarX; x++)
                {
                    SetFarTile(x, z, FarVisibility(x, z));
                    yield return null;
                }
            farCheckIndex = FoliageGeometry.FarX * FoliageGeometry.FarZ;
            farCheckTimer = 0.4f;
            farComplete = true;
        }

        // Правки города могут появиться после загрузки или измениться ещё раз.
        // За кадр проверяем одну плитку, перестраиваем только плитки с изменившейся маской.
        void UpdateFarVisibility()
        {
            if (!farComplete || WorldFile.Foliage == null) return;
            int count = FoliageGeometry.FarX * FoliageGeometry.FarZ;
            if (farCheckIndex >= count)
            {
                farCheckTimer -= Time.unscaledDeltaTime;
                if (farCheckTimer > 0) return;
                farCheckTimer = 0.4f; farCheckIndex = 0;
            }
            int index = farCheckIndex++, x = index % FoliageGeometry.FarX, z = index / FoliageGeometry.FarX;
            var mask = FarVisibility(x, z);
            if (!SameMask(farMasks[index], mask)) SetFarTile(x, z, mask);
        }

        static Color H(string hex) { ColorUtility.TryParseHtmlString(hex, out var c); return c; }
        static float Hs(int x, int y, int z) => VoxelTerrain.Hash(x, y, z);

        // ---------- заготовки ----------

        Mesh Build(int r, int ht, float s, System.Func<int, int, int, Color32?> cell)
        {
            BenchProbe.Hit(WorldSource.Plants, WorldStep.Generate);
            var cache = new Color32?[r * ht * r];
            for (int y = 0; y < ht; y++) for (int z = 0; z < r; z++) for (int x = 0; x < r; x++) cache[(y * r + z) * r + x] = cell(x, y, z);
            var go = VoxelTerrain.MeshColored((x, y, z) => x >= 0 && y >= 0 && z >= 0 && x < r && y < ht && z < r && cache[(y * r + z) * r + x].HasValue,
                (x, y, z) => cache[(y * r + z) * r + x].Value, 0, 0, 0, r, ht, r, s, new Vector3(-r * s / 2, 0, -r * s / 2), mat, transform, "заготовка");
            var mesh = go.GetComponent<MeshFilter>().sharedMesh;
            DestroyTemporary(go);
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

        /// <summary>Ива у воды: чуть наклонный ствол, купол кроны и свисающие до земли пряди ветвей.</summary>
        Mesh MakeWillow(int seed, float crown)
        {
            const float s = 0.25f;
            int trunkH = 9 + seed % 2, r = Mathf.CeilToInt(crown * 2.5f / s) + 2, ht = trunkH + Mathf.CeilToInt(crown * 1.3f / s) + 2;
            var leafA = H("#8DBF5E"); var leafB = H("#A5CF72"); var bark = H("#6B5236");
            float c = (r - 1) / 2f, cy = trunkH + crown / s * 0.35f, rr = crown / s;
            return Build(r, ht, s, (x, y, z) =>
            {
                float lean = Mathf.Min(y, trunkH) / (float)trunkH * 1.5f;
                float dx = x - c, dz = z - c;
                if (y < trunkH + 1 && Mathf.Abs(dx - lean) < 1.1f && Mathf.Abs(dz) < 1.1f) return V(bark, x, y, z);
                float dh = new Vector2(dx - 1.2f, dz).magnitude;
                float d = new Vector3(dx - 1.2f, (y - cy) * 1.6f, dz).magnitude;
                if (y >= cy - 1 && d < rr * (1f + (Hs(x / 2, y / 2, z / 2 + seed) - 0.5f) * 0.18f)) return V(Hs(x, y, z + seed) > 0.5f ? leafA : leafB, x, y, z);
                // пряди: по краю кроны — полосы листвы вниз, каждая своей длины
                if (y < cy && dh > rr * 0.55f && dh < rr * 1.03f && Hs(x, 0, z + seed) > 0.3f && y > 2 + Hs(x, 7, z + seed) * 7f)
                    return V(Hs(x, y, z + seed) > 0.4f ? leafB : leafA, x, y, z);
                return null;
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

        Mesh MakeBirch(int seed)
        {
            // берёза: белый ствол с чёрными чёрточками, лёгкая светлая крона повыше
            const float s = 0.25f;
            int r = 13, trunkH = 14 + seed % 3, ht = trunkH + 14;
            var leafA = H("#A6CC6A"); var leafB = H("#BBD87E"); var bark = H("#F2EEE6"); var mark = H("#3A3432");
            float c = (r - 1) / 2f, cy = trunkH + 5f;
            return Build(r, ht, s, (x, y, z) =>
            {
                float dx = x - c, dz = z - c;
                if (y < trunkH + 3 && Mathf.Abs(dx) < 1 && Mathf.Abs(dz) < 1) return Hs(x, y, z + seed) < 0.18f ? (Color32)mark : V(bark, x, y, z, 0.02f);
                float rr = 4.6f * (1f + (Hs(x / 2, y / 2, z / 2 + seed) - 0.5f) * 0.35f);
                float d = new Vector3(dx, (y - cy) * 0.62f, dz).magnitude;
                if (d > rr || y < trunkH - 2) return null;
                return V(Hs(x, y, z + seed) > 0.5f ? leafA : leafB, x, y, z);
            });
        }

        Mesh MakeFlowers(int seed, Color petal)
        {
            // кустик цветов: зелёные стебли и цветные головки, разной высоты
            const float s = 0.125f;
            int r = 12, ht = 6;
            var stem = H("#6FA457"); var core = H("#F6D365");
            return Build(r, ht, s, (x, y, z) =>
            {
                float hh = Hs(x / 2, seed, z / 2);
                if (hh < 0.55f) return null;
                int top = 2 + (int)(Hs(x / 2, seed + 1, z / 2) * 3.5f);
                if (y > top) return null;
                if (y == top) return Hs(x, y, z + seed) < 0.2f ? (Color32)core : V(petal, x, y, z, 0.04f);
                return (x & 1) == 0 && (z & 1) == 0 ? V(stem, x, y, z) : (y == 0 ? V(H("#7DB466"), x, y, z) : (Color32?)null);
            });
        }

        Mesh MakeRock(int seed, float size)
        {
            const float s = 0.25f;
            int r = Mathf.CeilToInt(size * 2.2f) + 2, ht = Mathf.CeilToInt(size * 1.3f) + 2;
            float c = (r - 1) / 2f;
            var a = H("#B7B1AA"); var b = H("#9F9890"); var moss = H("#8DB36E");
            return Build(r, ht, s, (x, y, z) =>
            {
                float d = new Vector3((x - c) / size, (y + 1.2f) / (size * 0.8f), (z - c) / (size * 1.15f)).magnitude + (Hs(x / 2, y / 2, z / 2 + seed) - 0.5f) * 0.35f;
                if (d > 1f) return null;
                if (d > 0.75f && y > size * 0.45f && Hs(x, y + seed, z) < 0.6f) return V(moss, x, y, z);
                return V(Hs(x / 2, y, z / 2 + seed) > 0.5f ? a : b, x, y, z, 0.03f);
            });
        }

        Mesh MakeReed(int seed)
        {
            // камыши: тонкие стебли, у некоторых — коричневые «початки»
            const float s = 0.125f;
            int r = 10, ht = 16;
            var g = H("#7FA65A"); var g2 = H("#94B86A"); var cat = H("#7A5236");
            return Build(r, ht, s, (x, y, z) =>
            {
                if (Hs(x, seed, z) < 0.72f) return null;
                int top = 8 + (int)(Hs(x, seed + 1, z) * 8f);
                if (y > top) return null;
                if (y >= top - 2 && Hs(x, seed + 2, z) < 0.4f) return V(cat, x, y, z, 0.03f);
                return V(y % 3 == 0 ? g2 : g, x, y, z);
            });
        }

        Mesh MakePalm(int seed)
        {
            // пальма Солнечного берега: изогнутый ствол и листья-лучи
            const float s = 0.25f;
            int r = 26, ht = 34;
            float c = (r - 1) / 2f;
            var bark = H("#A9845A"); var barkB = H("#8E6C47"); var leaf = H("#5FA552"); var leafB = H("#78BA62");
            return Build(r, ht, s, (x, y, z) =>
            {
                float tx = c + Mathf.Pow(y / 26f, 2f) * 3f; // ствол клонится
                if (y < 26 && Mathf.Abs(x - tx) < 1.1f && Mathf.Abs(z - c) < 1.1f) return V(y % 3 == 0 ? barkB : bark, x, y, z, 0.03f);
                float dx = x - (c + 3f), dz = z - c;
                float dist = Mathf.Sqrt(dx * dx + dz * dz);
                if (dist < 1.5f && y >= 25 && y <= 27) return V(leaf, x, y, z);
                if (dist > 11.5f) return null;
                float ang = Mathf.Atan2(dz, dx) * Mathf.Rad2Deg + seed * 20f;
                float a = Mathf.Repeat(ang, 51.4f);
                float droop = 27f - dist * dist * 0.06f;
                if (a < 9f && Mathf.Abs(y - droop) < 0.8f + (a < 4f ? 0.3f : 0)) return V(Hs(x, y, z) > 0.5f ? leaf : leafB, x, y, z);
                return null;
            });
        }

        // ---------- плитки вокруг камеры ----------

        readonly System.Diagnostics.Stopwatch fw = new System.Diagnostics.Stopwatch();
        void Update()
        {
            fw.Restart();
            UpdateTiles();
            UpdateFarVisibility();
            VoxelTerrain.MaxFoliageMs = Mathf.Max(VoxelTerrain.MaxFoliageMs, (float)fw.Elapsed.TotalMilliseconds);
        }

        void UpdateTiles()
        {
            var g = Game.I;
            if (mat == null || g == null || g.cam == null || g.house == null || g.house.terrain == null || g.loading) return;
            timer -= Time.unscaledDeltaTime;
            if (timer <= 0)
            {
                timer = 0.4f;
                var f = g.cam.target;
                float radius = Mathf.Clamp(g.cam.dist * 3.2f, 140f, 320f) * GfxSettings.Trees;
                // настоящие деревья плитками 64 м: до (радиус − полдиагонали плитки) они точно стоят
                NearRadius = Mathf.Max(0f, radius - 46f);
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
                foreach (var k in gone) { VoxelTerrain.KillMeshes(tiles[k]); tiles.Remove(k); VoxelTerrain.Mark(2, Town.MinX + k.x * Tile, Town.MinZ + k.y * Tile, Tile, false); }
            }
            foreach (var t in wanted)
            {
                if (tiles.ContainsKey(t)) continue;
                tiles[t] = BuildTile(t);
                VoxelTerrain.Mark(2, Town.MinX + t.x * Tile, Town.MinZ + t.y * Tile, Tile, true); // здесь настоящие деревья: дальний лес прячется
                break; // одна плитка за кадр
            }
        }

        static float Dist(Vector2Int t, Vector3 f) => new Vector2(Town.MinX + (t.x + 0.5f) * Tile - f.x, Town.MinZ + (t.y + 0.5f) * Tile - f.z).magnitude;

        /// <summary>
        /// Что растёт в точке и как густо. Лес лежит мозаикой: перелески и рощи чередуются с полянами и лугами в цветах,
        /// валунами и редкими деревьями — без ровного ковра и без пустоты.
        /// </summary>
        static Kind? Pick(Zone zn, float h, float r, float x, float z, out float density)
        {
            density = 0;
            float wood = Mathf.PerlinNoise(x * 0.011f + 31f, z * 0.011f + 7f) * 0.75f + Mathf.PerlinNoise(x * 0.045f, z * 0.045f + 5f) * 0.25f;
            bool grove = wood > 0.55f;
            switch (zn)
            {
                case Zone.Elderwood: density = 0.5f; return r < 0.12f ? Kind.Elder : r < 0.55f ? Kind.Tree : r < 0.68f ? Kind.Birch : r < 0.85f ? Kind.Bush : Kind.Flowers;
                case Zone.Mosslight: density = 0.6f; return r < 0.42f ? Kind.Shroom : r < 0.8f ? Kind.Tree : r < 0.92f ? Kind.Bush : Kind.Rock;
                case Zone.Frostpeak:
                    if (h > VoxelTerrain.SnowLineAt(x, z) - 2f) { density = 0.06f; return Kind.Rock; }
                    if (h > VoxelTerrain.SnowLineAt(x, z) - 9f) { density = 0.14f; return r < 0.45f ? Kind.Pine : r < 0.8f ? Kind.Rock : Kind.Bush; } // у линии снега лес редеет
                    density = 0.45f; return r < 0.72f ? Kind.Pine : r < 0.82f ? Kind.Birch : r < 0.9f ? Kind.Rock : Kind.Bush;
                case Zone.Blossom: density = grove ? 0.4f : 0.22f; return r < 0.4f ? Kind.Blossom : r < 0.58f ? Kind.Orchard : r < 0.78f ? Kind.Flowers : r < 0.9f ? Kind.Bush : Kind.Birch;
                case Zone.Fields: density = 0.03f; return r < 0.4f ? Kind.Tree : r < 0.7f ? Kind.Flowers : Kind.Bush;
                case Zone.Capital: density = 0.04f; return r < 0.5f ? Kind.Tree : r < 0.8f ? Kind.Flowers : Kind.Bush;
                case Zone.Crystal: density = 0.16f; return r < 0.4f ? Kind.Pine : r < 0.72f ? Kind.Rock : Kind.Bush;
                case Zone.Cape: density = 0.08f; return r < 0.3f ? Kind.Pine : r < 0.55f ? Kind.Rock : r < 0.85f ? Kind.Bush : Kind.Flowers;
                case Zone.Meadow:
                    if (grove) { density = 0.55f; return r < 0.4f ? Kind.Tree : r < 0.62f ? Kind.Birch : r < 0.84f ? Kind.Pine : Kind.Bush; }
                    density = 0.11f; return r < 0.42f ? Kind.Flowers : r < 0.58f ? Kind.Tree : r < 0.78f ? Kind.Bush : r < 0.9f ? Kind.Rock : Kind.Birch;
                case Zone.Highlands:
                    if (grove) { density = 0.35f; return r < 0.6f ? Kind.Pine : r < 0.8f ? Kind.Birch : Kind.Rock; }
                    density = 0.12f; return r < 0.3f ? Kind.Rock : r < 0.55f ? Kind.Bush : r < 0.75f ? Kind.Flowers : r < 0.9f ? Kind.Pine : Kind.Birch;
                case Zone.Birchwood:
                    density = grove ? 0.6f : 0.28f; return r < 0.55f ? Kind.Birch : r < 0.72f ? Kind.Tree : r < 0.82f ? Kind.Pine : r < 0.93f ? Kind.Flowers : Kind.Bush;
                case Zone.Coast: density = 0.05f; return r < 0.4f ? Kind.Bush : r < 0.75f ? Kind.Rock : Kind.Flowers;
                case Zone.Sunshell: density = 0.04f; return r < 0.55f ? Kind.Palm : r < 0.8f ? Kind.Bush : Kind.Rock;
                default: return null;
            }
        }

        GameObject BuildTile(Vector2Int t)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var go = BuildTileInner(t, out int n);
            if (sw.ElapsedMilliseconds > VoxelTerrain.SlowTileMs) { VoxelTerrain.SlowTileMs = sw.ElapsedMilliseconds; VoxelTerrain.SlowTile = $"плитка {Town.MinX + t.x * Tile:0},{Town.MinZ + t.y * Tile:0}: {sw.ElapsedMilliseconds} мс, растений {n}"; }
            return go;
        }

        /// <summary>Растение карты: где стоит (метры), вид, заготовка (0–255), поворот и размер.</summary>
        public struct Plant { public float x, y, z, yaw, sc; public byte kind, seed; }

        /// <summary>
        /// Генератор растений плитки — только для запекания карты (<c>-worldbake</c>):
        /// игра с картой берёт готовый список (<see cref="WorldFile.PlantsIn"/>).
        /// </summary>
        public static void GenTile(int tx, int tz, List<Plant> list)
        {
            BenchProbe.Hit(WorldSource.Plants, WorldStep.Generate);
            WorldFile.RequireBake();
            float x0 = Town.MinX + tx * Tile, z0 = Town.MinZ + tz * Tile;
            void Put(float x, float y, float z, Kind k, float seed, float yaw, float sc) =>
                list.Add(new Plant { x = x, y = y, z = z, kind = (byte)k, seed = (byte)Mathf.Min(255, (int)(seed * 256f)), yaw = yaw, sc = sc });
            // точки на сетке 4 м со сдвигом — живой разброс без рядов
            for (int gx = 0; gx < Tile / 4; gx++)
                for (int gz = 0; gz < Tile / 4; gz++)
                {
                    int hx = tx * 16 + gx, hz = tz * 16 + gz;
                    float x = x0 + gx * 4f + 0.4f + Hs(hx, 1, hz) * 3.2f, z = z0 + gz * 4f + 0.4f + Hs(hx, 2, hz) * 3.2f;
                    var zone = Island.ZoneAt(x, z);
                    float h = Town.Height(x, z);
                    if (h < 0.3f) continue;
                    var kind = Pick(zone, h, Hs(hx, 3, hz), x, z, out float density);
                    // Лисья Долина — по тем же правилам, что весь остров, а не отдельным прямоугольником деревьев:
                    // её лес на западе, ёлки в горах и рощи на холмах плавно переходят в лес и луга вокруг
                    float vw = Island.ValleyWeight(x, z);
                    if (vw > 0.05f)
                    {
                        if (Town.FlatDist(x, z) < 1.5f || Town.CreekDist(x, z) < 2.5f || Town.PondDist(x, z) < Town.PondR + 1.5f) continue;
                        if ((new Vector2(x, z) - Town.MillPos).magnitude < 6f || (new Vector2(x, z) - Town.AncientPos).magnitude < 13f) continue;
                        float forest = Town.ForestAmount(x, z), mount = Town.MountainMask(x, z);
                        float clump = Mathf.PerlinNoise(x * 0.08f + 11f, z * 0.08f + 3f);
                        // густота — как была у леса долины (~600 деревьев): гуще — и долина заметно тяжелее для видеокарты
                        float vd = (forest * 1.1f + mount * 0.45f * (1f - Mathf.InverseLerp(0f, Town.SnowLine, h)) + Mathf.Max(0f, clump - 0.45f) * 0.6f) * 0.55f;
                        Kind? vk = mount > 0.3f ? (Hs(hx, 11, hz) < 0.85f ? Kind.Pine : Kind.Tree) : forest > 0.2f ? (Hs(hx, 11, hz) < 0.55f ? Kind.Pine : Kind.Tree) : Hs(hx, 11, hz) < 0.15f ? Kind.Bush : Kind.Tree;
                        if (Hs(hx, 12, hz) < vw) { kind = vk; density = vd; } // на краю — вперемешку с островом
                    }
                    // лесистость пятнами: где-то чаща, где-то поляна
                    density *= Mathf.Lerp(0.25f, 1.6f, Mathf.PerlinNoise(x * 0.012f + 9f, z * 0.012f + 2f));
                    // у воды: у самой кромки — камыш, дальше — прибрежная полоса: ивы, ольха, кусты (пятнами, с просветами
                    // к воде), поля и сады отступают. В столице набережные — без зарослей.
                    float ld = Island.LakeDist(x, z), rvd = Island.RiverDist(x, z), half = Island.RiverHalf(z);
                    float sd = Island.WaterNear(x, z, out float shalf, out float ssurf, out _);
                    float edge = Mathf.Min(rvd - half, sd - shalf, ld < 1.6f ? (ld - 1f) * 70f : 99f);
                    float wsurf = sd - shalf < rvd - half ? ssurf : Island.WaterLevel;
                    bool riparian = false;
                    if (edge < 0.3f) continue;
                    if (edge < 3f)
                    {
                        if (h < wsurf + 1.1f && Hs(hx, 8, hz) < 0.65f) { kind = Kind.Reed; density = 1f; }
                        else if (zone != Zone.Capital && h < wsurf + 3f && Hs(hx, 9, hz) < 0.3f) { kind = Kind.Bush; density = 1f; riparian = true; }
                        else continue;
                    }
                    else if (edge < 11f && zone != Zone.Capital && zone != Zone.Sunshell && h < wsurf + 6f && h < VoxelTerrain.SnowLineAt(x, z) - 4f)
                    {
                        float belt = Mathf.PerlinNoise(x * 0.045f + 13f, z * 0.045f - 2f); // заросли пятнами: где-то густо, где-то луг до воды
                        if (belt < 0.38f) { if (zone == Zone.Fields) continue; }
                        else
                        {
                            float rr = Hs(hx, 10, hz);
                            kind = zone == Zone.Frostpeak ? (rr < 0.5f ? Kind.Pine : rr < 0.8f ? Kind.Birch : Kind.Bush)
                                : rr < 0.34f ? Kind.Willow : rr < 0.56f ? Kind.Tree : rr < 0.66f ? Kind.Birch : Kind.Bush;
                            density = 0.32f * Mathf.InverseLerp(0.38f, 0.7f, belt) * Mathf.Lerp(1.2f, 0.5f, edge / 11f);
                            riparian = true;
                        }
                    }
                    if (!riparian && zone == Zone.Fields)
                    {
                        // поля чистые; по межам — живые изгороди (кусты сплошной полосой, изредка дерево)
                        int fid = Island.FieldCell(x, z, out float border, out Vector2 fsite);
                        float yard = Landmarks.HamletEdge(x, z);
                        border = Mathf.Min(border, Mathf.Min(WorldGraph.PathDist(x, z) - 2.3f, Island.RoadEdge(x, z) - 2f));
                        border = Mathf.Min(border, WorldGraph.RailDist(x, z) - WorldGraph.RailHalf - 2.2f); // вдоль рельсов — изгородь, как межа
                        if (yard >= 0f && Mathf.Min(border, yard) < 1.6f) continue; // межи и край двора — отдельным проходом ниже
                        bool pasture = VoxelTerrain.Hash(fid, 91, 7) >= 0.8f || Island.FieldInfo(fid, fsite).x > 0.15f;
                        if (yard < 0f) { if (kind == Kind.Tree || kind == Kind.Birch) density *= 0.5f; } else
                        if (!pasture) continue; // пашня, пшеница, лаванда, подсолнухи — без деревьев
                        else if (kind == Kind.Tree || kind == Kind.Birch) density *= 0.25f; // пастбище: редкие одинокие деревья
                    }
                    if (kind == null || Hs(hx, 4, hz) > density * 1.6f) continue;
                    // морской островок — сам себе берег
                    float cdist = Island.CoastDist(x, z);
                    if (cdist < 0f && Island.SeaIsletAt(x, z, 0.85f) >= 0) cdist = 99f;
                    if ((kind != Kind.Reed && !riparian && (rvd < 12f || ld < 1.1f)) || (riparian && zone == Zone.Capital) || cdist < (kind == Kind.Palm || kind == Kind.Rock ? 2f : 6f) || !Landmarks.Free(x, z)) continue;
                    if (Landmarks.StreetEdge(x, z, 5f, out _) < (kind == Kind.Flowers ? 0.3f : 2.5f) || Landmarks.PlazaAt(x, z, out bool pc) && (pc || kind != Kind.Flowers)) continue;
                    if (kind != Kind.Flowers && (Island.RoadEdge(x, z) < 1.2f || WorldGraph.LaneEdge(x, z) < 0.9f || WorldGraph.PathDist(x, z) < 1.8f)) continue; // дороги и тропинки — свободны
                    float y = Mathf.Round(h * 4f) / 4f; // верх столбика земли (при запекании — точно по столбику карты)
                    if (kind == Kind.Flowers || kind == Kind.Reed) y -= 0.05f; else if (kind == Kind.Rock) y -= 0.3f;
                    Put(x, y, z, kind.Value, Hs(hx, 5, hz), Hs(hx, 7, hz) * 360f, 0.8f + Hs(hx, 6, hz) * 0.45f);
                }
            // живые изгороди по межам полей: кусты через ~2 м сплошной полосой, изредка дерево, кое-где проход
            for (int gx = 0; gx < Tile / 2; gx++)
                for (int gz = 0; gz < Tile / 2; gz++)
                {
                    int hx = tx * 32 + gx, hz = tz * 32 + gz;
                    float x = x0 + gx * 2f + 0.4f + Hs(hx, 21, hz) * 1.2f, z = z0 + gz * 2f + 0.4f + Hs(hx, 22, hz) * 1.2f;
                    if (Island.ZoneAt(x, z) != Zone.Fields || Island.ValleyWeight(x, z) > 0.7f) continue;
                    if (WorldGraph.RailDist(x, z) < WorldGraph.RailHalf + 1.5f) continue;
                    Island.FieldCell(x, z, out float border);
                    float yardE = Landmarks.HamletEdge(x, z);
                    border = Mathf.Min(border, yardE); // двор хутора тоже обнесён изгородью
                    border = Mathf.Min(border, Mathf.Min(WorldGraph.PathDist(x, z) - 2.3f, Island.RoadEdge(x, z) - 2f)); // и обочины дорог и тропинок
                    border = Mathf.Min(border, WorldGraph.RailDist(x, z) - WorldGraph.RailHalf - 2.6f); // и вдоль рельсов
                    if (border > 0.75f || Mathf.PerlinNoise(x * 0.06f + 3f, z * 0.06f + 7f) < 0.22f) continue;
                    float h = Town.Height(x, z);
                    if (h < 0.3f || yardE < 0f || !Landmarks.Free(x, z)) continue;
                    if (Island.RiverDist(x, z) < 12f || Island.LakeDist(x, z) < 1.1f || Island.StreamDist(x, z) < 3.5f || Island.CoastDist(x, z) < 6f) continue;
                    if (Island.RoadEdge(x, z) < 1.9f || WorldGraph.PathDist(x, z) < 2.2f || Landmarks.StreetEdge(x, z, 5f, out _) < 2.5f) continue;
                    float rr = Hs(hx, 23, hz);
                    var kind = rr < 0.9f ? Kind.Bush : rr < 0.97f ? Kind.Tree : Kind.Birch;
                    float sc = kind == Kind.Bush ? 0.95f + Hs(hx, 25, hz) * 0.4f : 0.85f + Hs(hx, 25, hz) * 0.35f;
                    Put(x, Mathf.Round(h * 4f) / 4f, z, kind, Hs(hx, 24, hz), Hs(hx, 26, hz) * 360f, sc);
                }
        }

        public const int TilesX = Island.W / (int)Tile, TilesZ = Island.H / (int)Tile;
        public const byte KindReed = (byte)Kind.Reed, KindFlowers = (byte)Kind.Flowers, KindRock = (byte)Kind.Rock, KindBush = (byte)Kind.Bush;
        /// <summary>Дерево с кроной (под ним — лесная подстилка), а не куст, цветы, камень или камыш.</summary>
        public static bool IsTree(byte k) { var kk = (Kind)k; return kk == Kind.Tree || kk == Kind.Pine || kk == Kind.Blossom || kk == Kind.Elder || kk == Kind.Orchard || kk == Kind.Birch || kk == Kind.Willow; }

        /// <summary>Вид поверхности — путь (дорога, мостовая, тропинка, улица): на нём растений нет.</summary>
        public static bool OnWaySurf(int s) => s == 1 || s == 2 || s == 4 || s == 6 || s == 12 || s == 22 || s == 31; // Road, Curb, Path, Plaza, PathX, Dirt, SnowPath
        static readonly List<Plant> genBuf = new List<Plant>();

        GameObject BuildTileInner(Vector2Int t, out int count)
        {
            using var benchTile = BenchProbe.Measure(BenchStage.PlantTile);
            count = 0;
            var parts = new Dictionary<Kind, List<CombineInstance>>();
            float x0 = Town.MinX + t.x * Tile, z0 = Town.MinZ + t.y * Tile;
            IList<Plant> plants;
            if (WorldFile.Loaded) plants = WorldFile.PlantsIn(t.x, t.y); // растения — из карты мира
            else { genBuf.Clear(); GenTile(t.x, t.y, genBuf); plants = genBuf; }
            foreach (var pl in plants)
            {
                var kind = (Kind)pl.kind;
                var arr = protos[kind];
                var mesh = arr[pl.seed * arr.Length / 256];
                var m = Matrix4x4.TRS(new Vector3(pl.x - x0, pl.y, pl.z - z0), Quaternion.Euler(0, pl.yaw, 0), Vector3.one * pl.sc);
                if (!parts.TryGetValue(kind, out var l)) parts[kind] = l = new List<CombineInstance>();
                l.Add(new CombineInstance { mesh = mesh, transform = m });
            }
            if (parts.Count == 0) return null;
            var all = new List<CombineInstance>();
            foreach (var l in parts.Values) all.AddRange(l);
            count = all.Count;
            BenchProbe.Hit(WorldSource.Plants, WorldStep.Represent, count);
            var combined = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            using (BenchProbe.Measure(BenchStage.PlantCombine)) combined.CombineMeshes(all.ToArray(), true, true);
            combined.UploadMeshData(true);
            var go = new GameObject("растения острова");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(x0, 0, z0);
            go.AddComponent<MeshFilter>().sharedMesh = combined;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return go;
        }

        internal bool BenchTileActive(int x, int z) => tiles.TryGetValue(new Vector2Int(x, z), out var tile) && tile != null && tile.activeInHierarchy;

        internal bool BenchPlantBounds(Plant p, int x, int z, out Bounds bounds)
        {
            bounds = default;
            if (!BenchTileActive(x, z)) return false;
            var renderer = tiles[new Vector2Int(x, z)].GetComponent<MeshRenderer>();
            if (renderer == null || !renderer.enabled || renderer.forceRenderingOff) return false;
            var meshes = protos[(Kind)p.kind];
            var mesh = meshes[p.seed * meshes.Length / 256];
            if (mesh == null || mesh.vertexCount == 0) return false;
            var local = mesh.bounds;
            var matrix = Matrix4x4.TRS(new Vector3(p.x, p.y, p.z), Quaternion.Euler(0, p.yaw, 0), Vector3.one * p.sc);
            bounds = new Bounds(matrix.MultiplyPoint3x4(local.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
                bounds.Encapsulate(matrix.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
            return true;
        }

        public int TileCount => tiles.Count;
    }
}

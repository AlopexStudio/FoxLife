using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace FoxLife
{
    /// <summary>Снимок геометрии долины. Сетки хранят индексы частей в формате geometry.bin.</summary>
    public static class TownScene
    {
        public const string FileName = "town_geometry.bin";
        public enum Anchor { Walls, Openings, Roofs, Room, Yard, Furniture }
        [Serializable] public class Part { public string name; public StyleData style; public bool glass; public float voxel, ao; public Color highlight; }
        [Serializable] public class Style
        {
            public int kind, a, b, c, slot, surface;
            public string name;
            public Part[] parts;
        }
        [Serializable] public class Node
        {
            public string name;
            public int parent = -1, anchor, arg, ownStyle = -1, mesh = -1, colliderMesh = -1;
            public Vector3 pos, scale, center, size;
            public Quaternion rot;
            public int[] materials;
            public int style = -1, part, collider, direction, shadow;
            public float radius, height;
            public bool active, forceOff, renderer, enabled, smoke, fire, light;
            public float[] lightData;
        }
        [Serializable] public class MeshData
        {
            public int grid = -1, parts;
            public Vector3[] vertices, normals;
            public Color32[] colors;
            public Vector2[] uv;
            public Indices[] triangles;
        }
        [Serializable] public class Indices { public int[] values; }
        [Serializable] public class EdgeBinding
        {
            public int x, z, level, vertical, root = -1, full = -1, cut = -1, opening = -1;
            public int[] slabs;
            public float baseY;
        }
        [Serializable] public class RoomBinding
        {
            public int id, lot, level, style, roofType, roofDir;
            public float elevation, roofPitch; public string name; public Vector2Int[] cells;
        }
        [Serializable] public class RoofBinding { public int node, level, lot, room; }
        [Serializable] public class DoorBinding
        {
            public int node, lot, level, ax, az, bx, bz;
            public Vector3 center;
        }
        [Serializable] public class FurnitureBinding
        {
            public string id; public int style, root, screen, w, d;
            public Vector3 position, scale; public Quaternion rotation;
            public bool walkable, stair, wallMounted;
            public float lightRange, lightIntensity;
            public UseSlot[] slots; public string[] actions;
        }
        [Serializable] public class Data
        {
            public int version = 1;
            public List<Style> styles = new List<Style>();
            public List<Node> nodes = new List<Node>();
            public List<MeshData> meshes = new List<MeshData>();
            public List<EdgeBinding> edges = new List<EdgeBinding>();
            public List<RoomBinding> rooms = new List<RoomBinding>();
            public List<RoofBinding> roofs = new List<RoofBinding>();
            public List<DoorBinding> doors = new List<DoorBinding>();
            public List<FurnitureBinding> furniture = new List<FurnitureBinding>();
        }

        static Dictionary<Mesh, Voxelizer.BakedGrid> captured;
        static bool verifying;
        public static void BeginCapture() { captured = new Dictionary<Mesh, Voxelizer.BakedGrid>(); }
        internal static void CaptureMesh(Mesh mesh, byte[] cells, int nx, int ny, int nz, float size, Vector3 origin)
        {
            if (captured == null || mesh == null || verifying) return;
            captured[mesh] = new Voxelizer.BakedGrid { cells = (byte[])cells.Clone(), nx = nx, ny = ny, nz = nz, size = size, origin = origin };
        }
        public static void EndCapture() { captured = null; }

        public sealed class Writer
        {
            public readonly Data data = new Data();
            public readonly List<Voxelizer.BakedGrid> grids = new List<Voxelizer.BakedGrid>();
            readonly Dictionary<Styleable, int> styles = new Dictionary<Styleable, int>();
            readonly Dictionary<Material, int> materials = new Dictionary<Material, int>();
            readonly Dictionary<Transform, int> nodes = new Dictionary<Transform, int>();
            readonly Dictionary<Mesh, int> meshes = new Dictionary<Mesh, int>();
            readonly Dictionary<string, int> gridKeys = new Dictionary<string, int>();

            public int AddStyle(Styleable st, int kind, int a = 0, int b = 0, int c = 0, int slot = 0)
            {
                if (st == null) throw new InvalidDataException("Отсутствует поверхность долины.");
                if (styles.TryGetValue(st, out int found)) return found;
                int index = data.styles.Count;
                var s = new Style { kind = kind, a = a, b = b, c = c, slot = slot, surface = (int)st.kind, name = st.displayName,
                    parts = new Part[st.parts.Count] };
                for (int i = 0; i < st.parts.Count; i++)
                {
                    var p = st.parts[i];
                    s.parts[i] = new Part { name = p.name, style = p.style.Clone(), glass = p.mat.shader.name.Contains("Glass"),
                        voxel = p.mat.HasProperty("_Voxel") ? p.mat.GetFloat("_Voxel") : 0,
                        ao = p.mat.HasProperty("_UseAO") ? p.mat.GetFloat("_UseAO") : 0,
                        highlight = p.mat.HasProperty("_Highlight") ? p.mat.GetColor("_Highlight") : Color.black };
                    materials[p.mat] = index * 256 + i;
                }
                styles.Add(st, index); data.styles.Add(s); return index;
            }

            public int Index(Transform t) => t != null && nodes.TryGetValue(t, out int i) ? i : -1;
            public int Root(Transform t, Anchor anchor, int arg = 0, int ownStyle = -1)
            {
                if (t == null) return -1;
                int i = Tree(t, -1, ownStyle);
                data.nodes[i].anchor = (int)anchor; data.nodes[i].arg = arg;
                return i;
            }
            int Tree(Transform t, int parent, int ownStyle = -1)
            {
                if (nodes.ContainsKey(t)) throw new InvalidDataException("Повторная ссылка на узел долины.");
                int i = data.nodes.Count; nodes.Add(t, i);
                var n = new Node { name = t.name, parent = parent, ownStyle = ownStyle, pos = t.localPosition,
                    rot = t.localRotation, scale = t.localScale, active = t.gameObject.activeSelf };
                data.nodes.Add(n);
                var r = t.GetComponent<MeshRenderer>();
                if (r != null)
                {
                    n.renderer = true; n.forceOff = r.forceRenderingOff; n.shadow = (int)r.shadowCastingMode;
                    var rm = r.sharedMaterials; n.materials = new int[rm.Length];
                    for (int m = 0; m < rm.Length; m++)
                    {
                        if (rm[m] == null || !materials.TryGetValue(rm[m], out n.materials[m]))
                            throw new InvalidDataException("Неизвестный материал узла " + t.name);
                    }
                    var mf = t.GetComponent<MeshFilter>();
                    if (mf != null && (!n.forceOff || t.GetComponent<MeshCollider>() != null)) n.mesh = MeshIndex(mf.sharedMesh);
                }
                var sr = t.GetComponent<StyleRef>();
                if (sr != null)
                {
                    if (!styles.TryGetValue(sr.owner, out n.style)) throw new InvalidDataException("Неизвестная поверхность " + t.name);
                    n.part = sr.part;
                }
                var col = t.GetComponent<Collider>();
                if (col != null)
                {
                    n.enabled = col.enabled;
                    if (col is BoxCollider box) { n.collider = 1; n.center = box.center; n.size = box.size; }
                    else if (col is SphereCollider sphere) { n.collider = 2; n.center = sphere.center; n.radius = sphere.radius; }
                    else if (col is CapsuleCollider cap) { n.collider = 3; n.center = cap.center; n.radius = cap.radius; n.height = cap.height; n.direction = cap.direction; }
                    else if (col is MeshCollider mc) { n.collider = 4; n.colliderMesh = MeshIndex(mc.sharedMesh); }
                    else throw new InvalidDataException("Неизвестный коллайдер " + t.name);
                }
                n.smoke = t.GetComponent<ChimneySmoke>() != null;
                n.fire = t.GetComponent<CampfireFX>() != null;
                var light = t.GetComponent<Light>();
                if (light != null)
                {
                    n.light = true;
                    n.lightData = new[] { (float)light.type, light.range, light.intensity, light.spotAngle,
                        light.color.r, light.color.g, light.color.b };
                }
                // Дым, пиксельные экраны и частицы создаются своими компонентами при запуске.
                if (!n.smoke) foreach (Transform child in t)
                    if (child.GetComponent<ParticleSystem>() == null && child.GetComponent<PixelGrid>() == null) Tree(child, i);
                return i;
            }
            static void VerifyGridMesh(Mesh original, Voxelizer.BakedGrid grid)
            {
                Mesh restored = null;
                verifying = true;
                try
                {
                    restored = Voxelizer.BuildMesh(grid.cells, grid.nx, grid.ny, grid.nz, grid.size, grid.origin, original.subMeshCount);
                    if (restored == null || restored.subMeshCount != original.subMeshCount) throw new InvalidDataException("Не совпала сетка долины.");
                    var av = original.vertices; var bv = restored.vertices;
                    var an = original.normals; var bn = restored.normals;
                    var ac = original.colors32; var bc = restored.colors32;
                    if (av.Length != bv.Length || an.Length != bn.Length || ac.Length != bc.Length)
                        throw new InvalidDataException("Изменился размер меша долины.");
                    for (int i = 0; i < av.Length; i++)
                        if (!av[i].Equals(bv[i]) || !an[i].Equals(bn[i]) || !ac[i].Equals(bc[i]))
                            throw new InvalidDataException("Изменилась вершина меша долины.");
                    for (int p = 0; p < original.subMeshCount; p++)
                    {
                        int[] a = original.GetTriangles(p), b = restored.GetTriangles(p);
                        if (a.Length != b.Length) throw new InvalidDataException("Изменилось число треугольников долины.");
                        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) throw new InvalidDataException("Изменился индекс меша долины.");
                    }
                }
                finally { verifying = false; if (restored != null) UnityEngine.Object.DestroyImmediate(restored); }
            }
            int MeshIndex(Mesh mesh)
            {
                if (mesh == null) throw new InvalidDataException("Пустой меш долины.");
                if (meshes.TryGetValue(mesh, out int i)) return i;
                i = data.meshes.Count; meshes.Add(mesh, i);
                var record = new MeshData { parts = mesh.subMeshCount };
                data.meshes.Add(record);
                if (captured != null && captured.TryGetValue(mesh, out var grid))
                {
                    // Одинаковые сетки разных экземпляров используют одну запись.
                    using var sha = System.Security.Cryptography.SHA256.Create();
                    byte[] header = System.Text.Encoding.UTF8.GetBytes(
                        grid.nx + "," + grid.ny + "," + grid.nz + "," + grid.size.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," +
                        grid.origin.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," +
                        grid.origin.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," +
                        grid.origin.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ";");
                    byte[] bytes = new byte[header.Length + grid.cells.Length];
                    Buffer.BlockCopy(header, 0, bytes, 0, header.Length); Buffer.BlockCopy(grid.cells, 0, bytes, header.Length, grid.cells.Length);
                    string key = Convert.ToBase64String(sha.ComputeHash(bytes));
                    if (!gridKeys.TryGetValue(key, out int gi))
                    {
                        VerifyGridMesh(mesh, grid);
                        gi = grids.Count; grids.Add(grid); gridKeys.Add(key, gi);
                    }
                    record.grid = gi;
                }
                else
                {
                    // Невоксельные служебные меши сохраняются с исходными вершинами и подсетками.
                    record.vertices = mesh.vertices; record.normals = mesh.normals; record.colors = mesh.colors32; record.uv = mesh.uv;
                    record.triangles = new Indices[mesh.subMeshCount];
                    for (int p = 0; p < record.parts; p++) record.triangles[p] = new Indices { values = mesh.GetTriangles(p) };
                }
                return i;
            }
        }

        public static Data Read(byte[] bytes, Func<BinaryReader, Voxelizer.BakedGrid> readGrid,
            Func<byte[], int, byte[]> inflate, out Voxelizer.BakedGrid[] grids)
        {
            using var input = new MemoryStream(bytes, false);
            using var r = new BinaryReader(input);
            if (r.ReadInt32() != 0x314E5354) throw new InvalidDataException("Неизвестный формат геометрии долины.");
            int length = r.ReadInt32(), packed = r.ReadInt32();
            if (length <= 0 || length > 128_000_000 || packed <= 0 || packed > bytes.Length - 16) throw new InvalidDataException("Неверный размер описания долины.");
            var json = System.Text.Encoding.UTF8.GetString(inflate(r.ReadBytes(packed), length));
            var d = JsonUtility.FromJson<Data>(json);
            int count = r.ReadInt32();
            if (d == null || d.version != 1 || count < 0 || count > 100000) throw new InvalidDataException("Неверная геометрия долины.");
            grids = new Voxelizer.BakedGrid[count];
            for (int i = 0; i < count; i++) grids[i] = readGrid(r);
            if (input.Position != input.Length) throw new InvalidDataException("Лишние данные геометрии долины.");
            Validate(d, grids);
            return d;
        }

        public static void Validate(Data d, Voxelizer.BakedGrid[] grids)
        {
            bool In(int i, int count) => i >= 0 && i < count;
            bool Optional(int i, int count) => i == -1 || In(i, count);
            bool Descendant(int child, int root)
            {
                if (!In(child, d.nodes.Count) || !In(root, d.nodes.Count)) return false;
                while (child > root) child = d.nodes[child].parent;
                return child == root;
            }
            if (d == null || d.styles == null || d.nodes == null || d.meshes == null || d.edges == null ||
                d.rooms == null || d.roofs == null || d.doors == null || d.furniture == null || grids == null)
                throw new InvalidDataException("Неполное описание долины.");
            foreach (var st in d.styles)
            {
                if (st == null || st.kind < 0 || st.kind > 3 || st.parts == null || st.parts.Length == 0 || st.parts.Length > 255)
                    throw new InvalidDataException("Неверный стиль долины.");
                foreach (var p in st.parts)
                    if (p == null || string.IsNullOrEmpty(p.name) || p.style == null || !float.IsFinite(p.voxel) || !float.IsFinite(p.ao))
                        throw new InvalidDataException("Неверная часть стиля долины.");
            }
            for (int i = 0; i < d.nodes.Count; i++)
            {
                var n = d.nodes[i];
                if (n == null || n.parent >= i || n.parent < -1 || !Optional(n.mesh, d.meshes.Count) ||
                    !Optional(n.colliderMesh, d.meshes.Count) || !Optional(n.style, d.styles.Count) ||
                    !Optional(n.ownStyle, d.styles.Count) || n.anchor < 0 || n.anchor > (int)Anchor.Furniture ||
                    n.collider < 0 || n.collider > 4 || (n.collider == 4 && !In(n.colliderMesh, d.meshes.Count)) ||
                    (n.light && (n.lightData == null || n.lightData.Length != 7)) || (n.renderer && n.materials == null))
                    throw new InvalidDataException("Неверная ссылка узла долины " + i);
                if (n.style >= 0 && !In(n.part, d.styles[n.style].parts.Length)) throw new InvalidDataException("Неверная часть долины.");
                if (n.materials != null) foreach (int m in n.materials)
                    if (!In(m / 256, d.styles.Count) || !In(m % 256, d.styles[m / 256].parts.Length))
                        throw new InvalidDataException("Неверный материал долины.");
            }
            foreach (var m in d.meshes)
            {
                if (m == null || m.parts <= 0 || !Optional(m.grid, grids.Length)) throw new InvalidDataException("Неверная сетка долины.");
                if (m.grid >= 0)
                    foreach (byte cell in grids[m.grid].cells) if (cell > m.parts) throw new InvalidDataException("Неверная часть вокселя долины.");
                if (m.grid < 0)
                {
                    if (m.vertices == null || m.normals == null || m.normals.Length != m.vertices.Length || m.triangles?.Length != m.parts)
                        throw new InvalidDataException("Неполный меш долины.");
                    foreach (var tri in m.triangles)
                    {
                        if (tri?.values == null || tri.values.Length % 3 != 0) throw new InvalidDataException("Неверные треугольники долины.");
                        foreach (int v in tri.values) if (!In(v, m.vertices.Length)) throw new InvalidDataException("Неверный индекс меша долины.");
                    }
                }
            }
            var rooms = new HashSet<int>();
            foreach (var room in d.rooms)
                if (room == null || !rooms.Add(room.id) || room.id <= 0 || !In(room.style, d.styles.Count) ||
                    d.styles[room.style].kind != 1 || room.cells == null || room.cells.Length == 0 ||
                    room.level < 0 || room.level >= House.Levels || !float.IsFinite(room.elevation))
                    throw new InvalidDataException("Неверная комната долины.");
            var edges = new HashSet<(int, int, int, int)>();
            foreach (var e in d.edges)
            {
                if (e == null || !edges.Add((e.level, e.x, e.z, e.vertical)) || !In(e.root, d.nodes.Count) ||
                    d.nodes[e.root].parent != -1 || d.nodes[e.root].anchor != (int)Anchor.Walls ||
                    !Optional(e.full, d.nodes.Count) || !Optional(e.cut, d.nodes.Count) || !Optional(e.opening, d.nodes.Count) || e.slabs == null)
                    throw new InvalidDataException("Неверная стена долины.");
                if ((e.full >= 0 && !Descendant(e.full, e.root)) || (e.cut >= 0 && !Descendant(e.cut, e.root)))
                    throw new InvalidDataException("Неверная часть стены долины.");
                foreach (int slab in e.slabs) if (!Descendant(slab, e.root)) throw new InvalidDataException("Неверная плита стены долины.");
                if (e.opening >= 0 && (d.nodes[e.opening].parent != -1 || d.nodes[e.opening].anchor != (int)Anchor.Openings))
                    throw new InvalidDataException("Неверный проём долины.");
            }
            foreach (var r in d.roofs)
                if (r == null || !In(r.node, d.nodes.Count) || d.nodes[r.node].parent != -1 || d.nodes[r.node].anchor != (int)Anchor.Roofs ||
                    !Optional(r.room, d.styles.Count) || (r.room >= 0 && d.styles[r.room].kind != 1))
                    throw new InvalidDataException("Неверная крыша долины.");
            foreach (var door in d.doors)
                if (door == null || !In(door.node, d.nodes.Count)) throw new InvalidDataException("Неверная дверь долины.");
            for (int i = 0; i < d.furniture.Count; i++)
            {
                var f = d.furniture[i];
                if (f == null || !In(f.style, d.styles.Count) || d.styles[f.style].kind != 2 || d.styles[f.style].a != i ||
                    !In(f.root, d.nodes.Count) || d.nodes[f.root].parent != -1 || d.nodes[f.root].anchor != (int)Anchor.Furniture ||
                    d.nodes[f.root].arg != i || f.slots == null || f.actions == null || f.w <= 0 || f.d <= 0 ||
                    !float.IsFinite(f.position.x) || !float.IsFinite(f.position.y) || !float.IsFinite(f.position.z) ||
                    !float.IsFinite(f.rotation.x) || !float.IsFinite(f.rotation.y) || !float.IsFinite(f.rotation.z) ||
                    !float.IsFinite(f.rotation.w) || !float.IsFinite(f.scale.x) || !float.IsFinite(f.scale.y) || !float.IsFinite(f.scale.z))
                    throw new InvalidDataException("Неверная мебель долины.");
            }
        }

        public static void ValidateSource(Data d, SaveGame town)
        {
            if (d.furniture.Count != town.furniture.Count || d.edges.Count != town.edges.Count || d.rooms.Count != town.rooms.Count)
                throw new InvalidDataException("Число объектов долины не совпадает с town.foxtown.");
            var edges = new HashSet<(int, int, int, int)>();
            foreach (var e in d.edges) edges.Add((e.level, e.x, e.z, e.vertical));
            foreach (var e in town.edges)
                if (!edges.Remove((e.level, e.x, e.z, e.v ? 1 : 0))) throw new InvalidDataException("Не совпало ребро долины.");
            var cells = new HashSet<(int, int, int)>();
            foreach (var r in d.rooms)
                foreach (var c in r.cells)
                    if (!cells.Add((r.level, c.x, c.y))) throw new InvalidDataException("Повторная клетка комнаты долины.");
            foreach (var r in town.rooms)
            {
                bool found = false;
                foreach (var room in d.rooms)
                    if (room.level == r.level)
                        foreach (var c in room.cells)
                            if (c.x == r.x && c.y == r.z) { found = true; break; }
                if (!found) throw new InvalidDataException("Не совпала комната долины.");
            }
            for (int i = 0; i < town.furniture.Count; i++)
                if (d.furniture[i].id != town.furniture[i].id) throw new InvalidDataException("Не совпадает вид мебели долины.");
        }

        // Геометрию карты можно использовать для сохранения с прежней планировкой.
        // Изменённые стены, крыши, рельеф и лестницы загружаются обычным редакторским путём.
        public static bool MatchesLayout(SaveGame save)
        {
            var source = WorldFile.TownSource;
            if (source == null || save == null || save.version < 10 || save.lots == null || save.edges == null ||
                save.rooms == null || save.furniture == null || save.lots.Count != source.lots.Count ||
                save.edges.Count != source.edges.Count || save.rooms.Count != source.rooms.Count) return false;
            for (int i = 0; i < source.lots.Count; i++)
            {
                var a = source.lots[i]; var b = save.lots[i];
                if (a.x != b.x || a.z != b.z || a.w != b.w || a.h != b.h || a.kind != b.kind ||
                    a.south != b.south || a.removed != b.removed) return false;
            }
            var edges = new HashSet<(int, int, int, bool, int)>();
            foreach (var e in source.edges) edges.Add((e.level, e.x, e.z, e.v, e.kind));
            foreach (var e in save.edges) if (!edges.Remove((e.level, e.x, e.z, e.v, e.kind))) return false;
            var rooms = new HashSet<(int, int, int, int, int, float)>();
            foreach (var r in source.rooms) rooms.Add((r.level, r.x, r.z, r.roofType, r.roofDir, r.roofPitch));
            foreach (var r in save.rooms) if (!rooms.Remove((r.level, r.x, r.z, r.roofType, r.roofDir, r.roofPitch))) return false;
            if (!SameVectors(source.terrain, save.terrain)) return false;
            var stairs = new Dictionary<(string, int, int, int, int, float), int>();
            foreach (var f in source.furniture) if (Catalog.Get(f.id)?.stair == true)
            {
                var key = (f.id, f.x, f.z, f.rot, f.level, f.yaw);
                stairs.TryGetValue(key, out int n); stairs[key] = n + 1;
            }
            foreach (var f in save.furniture) if (Catalog.Get(f.id)?.stair == true)
            {
                var key = (f.id, f.x, f.z, f.rot, f.level, f.yaw);
                if (!stairs.TryGetValue(key, out int n) || n == 0) return false;
                stairs[key] = n - 1;
            }
            foreach (int n in stairs.Values) if (n != 0) return false;
            return true;
        }
        // Для неизменённых участков сохраняем геометрию карты даже после правок в других домах.
        // При переносе участка учитываем старые и новые границы соседей.
        static int LotAt(List<SaveLot> lots, int x, int z)
        {
            if (lots == null) return -1;
            for (int i = 0; i < lots.Count; i++)
            {
                var l = lots[i];
                if (!l.removed && x >= l.x && z >= l.z && x < l.x + l.w && z < l.z + l.h) return i;
            }
            return -1;
        }
        static int EdgeOwner(List<SaveLot> lots, int x, int z, bool v)
        {
            House.Sides(x, z, v, out var a, out var b);
            int lot = LotAt(lots, b.x, b.y);
            return lot >= 0 ? lot : LotAt(lots, a.x, a.y);
        }
        internal static int SourceEdgeOwner(int x, int z, bool v) => EdgeOwner(WorldFile.TownSource.lots, x, z, v);
        static bool SameLot(SaveLot a, SaveLot b) => a != null && b != null && a.x == b.x && a.z == b.z &&
            a.w == b.w && a.h == b.h && a.kind == b.kind && a.south == b.south && a.removed == b.removed;
        public static bool MatchesYard(SaveGame save) => save?.lots?.Count > 0 && WorldFile.TownSource?.lots?.Count > 0 &&
            SameLot(WorldFile.TownSource.lots[0], save.lots[0]);

        public static List<Vector2> TerrainChanges(SaveGame save)
        {
            var result = new List<Vector2>();
            var offsets = new Dictionary<(int, int), float>();
            foreach (var v in WorldFile.TownSource?.terrain ?? new List<Vector3>()) offsets[((int)v.x, (int)v.y)] = v.z;
            int sx = Mathf.RoundToInt((save.worldMinX - Town.MinX) / VoxelTerrain.S);
            int sz = Mathf.RoundToInt((save.worldMinZ - Town.MinZ) / VoxelTerrain.S);
            void Add(int x, int z) => result.Add(new Vector2(Town.MinX + x * VoxelTerrain.S, Town.MinZ + z * VoxelTerrain.S));
            foreach (var v in save.terrain ?? new List<Vector3>())
            {
                var key = ((int)v.x + sx, (int)v.y + sz);
                if (!offsets.TryGetValue(key, out float value) || value != v.z) Add(key.Item1, key.Item2);
                offsets.Remove(key);
            }
            foreach (var key in offsets.Keys) Add(key.Item1, key.Item2);
            return result;
        }

        public static bool TerrainChangedNear(List<Vector2> changes, Vector2Int a, Vector2Int size)
        {
            if (changes == null) return false;
            foreach (var p in changes)
                if (p.x >= a.x - 1 && p.y >= a.y - 1 && p.x <= a.x + size.x + 1 && p.y <= a.y + size.y + 1) return true;
            return false;
        }

        public static bool[] SelectMappedLots(SaveGame save, List<Vector2> terrainChanges = null)
        {
            var source = WorldFile.TownSource;
            if (source == null || save == null || save.version < 10 || save.lots == null || save.edges == null ||
                save.rooms == null || save.furniture == null || save.lots.Count == 0) return null;
            var mapped = new bool[save.lots.Count];
            for (int i = 0; i < mapped.Length; i++)
            {
                mapped[i] = i < source.lots.Count && SameLot(source.lots[i], save.lots[i]);
            }
            void Dirty(int lot) { if (lot >= 0 && lot < mapped.Length) mapped[lot] = false; }
            void DirtyNear(SaveLot changed)
            {
                if (changed == null || changed.removed) return;
                for (int i = 0; i < mapped.Length; i++)
                {
                    var l = save.lots[i];
                    if (!l.removed && l.x <= changed.x + changed.w + 1 && l.z <= changed.z + changed.h + 1 &&
                        l.x + l.w >= changed.x - 1 && l.z + l.h >= changed.z - 1) Dirty(i);
                }
            }
            for (int i = 0; i < System.Math.Max(source.lots.Count, save.lots.Count); i++)
            {
                var a = i < source.lots.Count ? source.lots[i] : null;
                var b = i < save.lots.Count ? save.lots[i] : null;
                if (!SameLot(a, b)) { Dirty(i); DirtyNear(a); DirtyNear(b); }
            }
            void DirtyEdge(int x, int z, bool v)
            { Dirty(EdgeOwner(source.lots, x, z, v)); Dirty(EdgeOwner(save.lots, x, z, v)); }
            var edges = new Dictionary<(int, int, int, bool), int>();
            foreach (var e in source.edges) edges[(e.level, e.x, e.z, e.v)] = e.kind;
            foreach (var e in save.edges)
            {
                var key = (e.level, e.x, e.z, e.v);
                if (!edges.TryGetValue(key, out int kind) || kind != e.kind ||
                    EdgeOwner(source.lots, e.x, e.z, e.v) != EdgeOwner(save.lots, e.x, e.z, e.v)) DirtyEdge(e.x, e.z, e.v);
                edges.Remove(key);
            }
            foreach (var e in edges.Keys) DirtyEdge(e.Item2, e.Item3, e.Item4);

            var rooms = new Dictionary<(int, int, int), (int, int, float)>();
            foreach (var r in source.rooms) rooms[(r.level, r.x, r.z)] = (r.roofType, r.roofDir, r.roofPitch);
            foreach (var r in save.rooms)
            {
                var key = (r.level, r.x, r.z);
                if (!rooms.TryGetValue(key, out var roof) || roof != (r.roofType, r.roofDir, r.roofPitch))
                    Dirty(LotAt(save.lots, r.x, r.z));
                rooms.Remove(key);
            }
            foreach (var r in rooms.Keys) Dirty(LotAt(source.lots, r.Item2, r.Item3));

            foreach (var p in terrainChanges ?? TerrainChanges(save))
            {
                for (int i = 0; i < save.lots.Count; i++)
                {
                    var l = save.lots[i];
                    if (!l.removed && p.x >= l.x - 2 && p.y >= l.z - 2 && p.x <= l.x + l.w + 2 && p.y <= l.z + l.h + 2) Dirty(i);
                }
            }

            var stairs = new Dictionary<(string, int, int, int, int, float), int>();
            foreach (var f in source.furniture)
                if (Catalog.Get(f.id)?.stair == true)
                {
                    var key = (f.id, f.x, f.z, f.rot, f.level, f.yaw);
                    stairs.TryGetValue(key, out int n); stairs[key] = n + 1;
                }
            foreach (var f in save.furniture)
                if (Catalog.Get(f.id)?.stair == true)
                {
                    var key = (f.id, f.x, f.z, f.rot, f.level, f.yaw);
                    if (!stairs.TryGetValue(key, out int n) || n == 0) Dirty(LotAt(save.lots, f.x, f.z));
                    else stairs[key] = n - 1;
                }
            foreach (var kv in stairs) if (kv.Value != 0) Dirty(LotAt(source.lots, kv.Key.Item2, kv.Key.Item3));
            return mapped;
        }

        static bool SameVectors(List<Vector3> a, List<Vector3> b)
        {
            int na = a?.Count ?? 0, nb = b?.Count ?? 0;
            if (na != nb) return false;
            for (int i = 0; i < na; i++) if (!a[i].Equals(b[i])) return false;
            return true;
        }

        public sealed class Restorer
        {
            public int RestoredFurniture { get; private set; }
            public int GeneratedDuringRestore { get; private set; }
            internal void NoteGeneration() { GeneratedDuringRestore++; }
            readonly Data d;
            readonly Voxelizer.BakedGrid[] grids;
            readonly Styleable[] styles;
            readonly GameObject[] nodes;
            readonly Dictionary<int, Mesh> meshes = new Dictionary<int, Mesh>();
            float[] originalSupports;
            readonly Dictionary<(string, int, int, int, int, float), Queue<int>> furnitureByPlacement = new Dictionary<(string, int, int, int, int, float), Queue<int>>();
            public Restorer(Data data, Voxelizer.BakedGrid[] grids)
            {
                d = data; this.grids = grids; styles = new Styleable[d.styles.Count]; nodes = new GameObject[d.nodes.Count];
                var source = WorldFile.TownSource.furniture;
                for (int i = 0; i < source.Count; i++)
                {
                    var f = source[i]; var key = (f.id, f.x, f.z, f.rot, f.level, f.yaw);
                    if (!furnitureByPlacement.TryGetValue(key, out var list)) furnitureByPlacement.Add(key, list = new Queue<int>());
                    list.Enqueue(i);
                }
            }
            public int MatchFurniture(SaveFurniture f)
            {
                var key = (f.id, f.x, f.z, f.rot, f.level, f.yaw);
                return furnitureByPlacement.TryGetValue(key, out var list) && list.Count > 0 ? list.Dequeue() : -1;
            }

            // Опорная высота берётся из исходных комнат и рельефа. Разница высот
            // сохраняет смещение, заданное самой трансформацией предмета в карте.
            public void PrepareSupports(VoxelTerrain terrain)
            {
                var floors = new Dictionary<(int, int, int), float>();
                foreach (var r in d.rooms)
                    foreach (var c in r.cells) floors[(r.level, c.x, c.y)] = r.elevation;
                float Floor(int level, Vector2Int c)
                {
                    if (floors.TryGetValue((level, c.x, c.y), out float elev)) return elev + House.LevelY(level);
                    if (level == 0)
                    {
                        float deck = Town.BridgeDeck(c.x + 0.5f, c.y + 0.5f);
                        return float.IsNaN(deck) ? terrain.SurfaceAt(c) : deck;
                    }
                    return (floors.TryGetValue((0, c.x, c.y), out float below) ? below : terrain.SurfaceAt(c)) + House.LevelY(level);
                }
                originalSupports = new float[d.furniture.Count];
                var source = WorldFile.TownSource.furniture;
                for (int i = 0; i < source.Count; i++)
                {
                    var f = source[i]; var def = Catalog.Get(f.id);
                    if (def == null) continue;
                    float y = float.MinValue;
                    bool bridge = f.level == 0 && (f.id == "p_bridge" || f.id == "p_bridge2");
                    foreach (var c in Furniture.FootprintAt(def, new Vector2Int(f.x, f.z), f.rot))
                    {
                        if (bridge && terrain.IsWaterCell(c)) continue;
                        y = Mathf.Max(y, bridge ? terrain.SurfaceAt(c) : Floor(f.level, c));
                    }
                    originalSupports[i] = bridge ? (y == float.MinValue ? 0.05f : Mathf.Max(y - 0.08f, -0.2f)) :
                        y == float.MinValue ? House.LevelY(f.level) : y;
                }
            }

            public void BindHouse(House house, bool[] mappedLots, bool mapYard)
            {
                var roomLots = new Dictionary<int, int>();
                foreach (var r in d.rooms) roomLots[r.style] = r.lot;
                var wallLots = new Dictionary<int, int>();
                foreach (var e in d.edges) wallLots[e.root] = SourceEdgeOwner(e.x, e.z, e.vertical != 0);
                var roofLots = new Dictionary<int, int>();
                foreach (var r in d.roofs) roofLots[r.node] = r.lot;
                for (int i = 0; i < d.styles.Count; i++)
                {
                    var s = d.styles[i];
                    if (s.kind == 0 && s.a < mappedLots.Length && mappedLots[s.a]) styles[i] = house.TownStyle(s.a, s.slot);
                    else if (s.kind == 1 && roomLots[i] < mappedLots.Length && mappedLots[roomLots[i]])
                        styles[i] = house.RoomAt(s.a, new Vector2Int(s.b, s.c))?.st;
                    if (s.kind == 0 && s.a < mappedLots.Length && mappedLots[s.a] ||
                        s.kind == 1 && roomLots[i] < mappedLots.Length && mappedLots[roomLots[i]]) CheckStyle(i);
                }
                for (int i = 0; i < d.nodes.Count; i++)
                {
                    var n = d.nodes[i];
                    if (n.parent >= 0 || n.anchor == (int)Anchor.Furniture) continue;
                    int lot = (Anchor)n.anchor switch
                    {
                        Anchor.Walls => wallLots[i],
                        Anchor.Openings => n.arg,
                        Anchor.Roofs => roofLots[i],
                        Anchor.Room => roomLots[n.arg],
                        Anchor.Yard => 0,
                        _ => -1
                    };
                    if (n.anchor == (int)Anchor.Yard ? !mapYard : lot < 0 || lot >= mappedLots.Length || !mappedLots[lot]) continue;
                    Transform parent = n.anchor switch
                    {
                        (int)Anchor.Walls => house.TownWalls,
                        (int)Anchor.Openings => house.LotById(n.arg).openings.transform,
                        (int)Anchor.Roofs => house.TownRoofs,
                        (int)Anchor.Room => styles[n.arg].transform,
                        (int)Anchor.Yard => house.LotById(n.arg).root,
                        _ => throw new InvalidDataException("Неизвестный родитель долины.")
                    };
                    CreateTree(i, parent);
                }
                house.BindTownScene(d, nodes, mappedLots);
            }

            static void RestoreMaterial(Styleable st, Style spec)
            {
                for (int p = 0; p < spec.parts.Length; p++)
                {
                    var mat = st.parts[p].mat;
                    if (mat.HasProperty("_Voxel")) { mat.SetFloat("_Voxel", spec.parts[p].voxel); mat.SetFloat("_UseAO", spec.parts[p].ao); }
                    if (mat.HasProperty("_Highlight")) mat.SetColor("_Highlight", spec.parts[p].highlight);
                }
            }

            void CheckStyle(int i)
            {
                var st = styles[i]; var spec = d.styles[i];
                if (st == null || st.parts.Count != spec.parts.Length) throw new InvalidDataException("Не совпадают части поверхности долины.");
                for (int p = 0; p < st.parts.Count; p++)
                    if (st.parts[p].name != spec.parts[p].name) throw new InvalidDataException("Не совпадает имя части поверхности долины.");
                RestoreMaterial(st, spec);
            }
            public void RestoreFurniture(int index, Furniture f, bool adjustHeight)
            {
                var binding = d.furniture[index]; styles[binding.style] = f.style; RestoredFurniture++;
                var position = binding.position;
                if (adjustHeight && originalSupports != null) position.y += f.transform.position.y - originalSupports[index];
                f.transform.SetPositionAndRotation(position, binding.rotation); f.transform.localScale = binding.scale;
                var spec = d.styles[binding.style];
                foreach (var p in spec.parts) f.style.AddPart(p.name, p.style, p.glass);
                CheckStyle(binding.style);
                if (f.def.id != binding.id || f.def.w != binding.w || f.def.d != binding.d ||
                    f.def.walkable != binding.walkable || f.def.stair != binding.stair || f.def.wallMounted != binding.wallMounted ||
                    f.def.actions.Count != binding.actions.Length) throw new InvalidDataException("Не совпало назначение предмета долины.");
                for (int a = 0; a < binding.actions.Length; a++)
                    if (f.def.actions[a].name != binding.actions[a]) throw new InvalidDataException("Не совпало действие предмета долины.");
                f.mappedSlots = new List<UseSlot>(binding.slots);
                f.occupants = new Fox[Mathf.Max(1, binding.slots.Length)];
                f.screenPart = binding.screen;
                CreateTree(binding.root, f.transform);
                f.model = nodes[binding.root].transform;
                f.lamp = f.model.GetComponentInChildren<Light>(true);
                var fire = f.model.GetComponentInChildren<CampfireFX>(true);
                if (f.lamp != null) { f.lamp.range = binding.lightRange; f.lamp.intensity = binding.lightIntensity; }
                if (fire != null) fire.fireLight = f.lamp;
            }
            void CreateTree(int root, Transform parent)
            {
                // Узлы записаны в порядке обхода. Границы дерева задаёт ссылка на родителя.
                for (int i = root; i < d.nodes.Count; i++)
                {
                    var n = d.nodes[i];
                    if (i != root && n.parent < root) break;
                    Transform p = i == root ? parent : nodes[n.parent].transform;
                    var go = new GameObject(n.name); nodes[i] = go; go.transform.SetParent(p, false);
                    go.transform.localPosition = n.pos; go.transform.localRotation = n.rot; go.transform.localScale = n.scale;
                    if (n.ownStyle >= 0)
                    {
                        var spec = d.styles[n.ownStyle]; var st = go.AddComponent<Styleable>(); st.displayName = spec.name; st.kind = (SurfaceKind)spec.surface;
                        foreach (var part in spec.parts) st.AddPart(part.name, part.style, part.glass);
                        RestoreMaterial(st, spec);
                        styles[n.ownStyle] = st;
                    }
                    if (n.renderer)
                    {
                        if (n.mesh >= 0) go.AddComponent<MeshFilter>().sharedMesh = GetMesh(n.mesh);
                        var r = go.AddComponent<MeshRenderer>(); var mats = new Material[n.materials.Length];
                        for (int m = 0; m < mats.Length; m++)
                        {
                            int si = n.materials[m] / 256, pi = n.materials[m] % 256;
                            var st = styles[si]; if (st == null) throw new InvalidDataException("Поверхность долины ещё не создана.");
                            mats[m] = st.parts[pi].mat; st.parts[pi].renderers.Add(r);
                        }
                        r.sharedMaterials = mats; r.forceRenderingOff = n.forceOff; r.shadowCastingMode = (UnityEngine.Rendering.ShadowCastingMode)n.shadow;
                    }
                    if (n.style >= 0)
                    { var sr = go.AddComponent<StyleRef>(); sr.owner = styles[n.style]; sr.part = n.part; }
                    Collider col = null;
                    if (n.collider == 1) { var b = go.AddComponent<BoxCollider>(); b.center = n.center; b.size = n.size; col = b; }
                    if (n.collider == 2) { var b = go.AddComponent<SphereCollider>(); b.center = n.center; b.radius = n.radius; col = b; }
                    if (n.collider == 3) { var b = go.AddComponent<CapsuleCollider>(); b.center = n.center; b.radius = n.radius; b.height = n.height; b.direction = n.direction; col = b; }
                    if (n.collider == 4) { var b = go.AddComponent<MeshCollider>(); b.sharedMesh = GetMesh(n.colliderMesh); col = b; }
                    if (col != null) col.enabled = n.enabled;
                    if (n.smoke) go.AddComponent<ChimneySmoke>();
                    if (n.light)
                    {
                        var l = go.AddComponent<Light>(); var v = n.lightData; l.type = (LightType)(int)v[0]; l.range = v[1];
                        l.intensity = v[2]; l.spotAngle = v[3]; l.color = new Color(v[4], v[5], v[6]); l.enabled = false;
                    }
                    if (n.fire) go.AddComponent<CampfireFX>();
                    go.SetActive(n.active);
                }
            }
            public void Dispose()
            {
                foreach (var mesh in meshes.Values) if (mesh != null) UnityEngine.Object.Destroy(mesh);
                meshes.Clear();
            }
            Mesh GetMesh(int index)
            {
                if (meshes.TryGetValue(index, out var mesh)) return mesh;
                var m = d.meshes[index];
                if (m.grid >= 0)
                { var g = grids[m.grid]; mesh = Voxelizer.BuildMesh(g.cells, g.nx, g.ny, g.nz, g.size, g.origin, m.parts); }
                else
                {
                    mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, vertices = m.vertices, normals = m.normals };
                    if (m.colors != null && m.colors.Length == m.vertices.Length) mesh.colors32 = m.colors;
                    if (m.uv != null && m.uv.Length == m.vertices.Length) mesh.uv = m.uv;
                    mesh.subMeshCount = m.parts;
                    for (int i = 0; i < m.parts; i++) mesh.SetTriangles(m.triangles[i].values, i);
                    mesh.RecalculateBounds();
                }
                if (mesh == null) throw new InvalidDataException("Пустая сетка долины.");
                meshes.Add(index, mesh); return mesh;
            }
        }
    }
}

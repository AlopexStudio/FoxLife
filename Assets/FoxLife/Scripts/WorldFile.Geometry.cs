using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace FoxLife
{
    public static partial class WorldFile
    {
        public const string GeometryFile = "geometry.bin";
        const uint GeometryMagic = 0x584F5646; // FVOX
        const ushort GeometryVersion = 3;
        const ushort LegacyGeometryVersion = 1;
        const byte VoxelColor = 1;
        const int PartHeaderSize = 52;
        const int HouseGeometryVersion = 5;
        internal const string BakedHouse = "BakedHouse";
        internal const string BakedModel = "BakedModel";
        internal const string BakedRail = "BakedRail";
        internal const string BakedEditable = "BakedEditable";
        internal const string BakedComposite = "BakedComposite";

        internal static bool IsStaticRecipe(string kind) => kind switch
        {
            "House" or "ClockTower" or "DomeHall" or "Fountain" or "Pier" or "Boardwalk" or "Barn" or
            "HayBales" or "GiantBlossom" or "Gazebo" or "Observatory" or "Ruins" or "TreeHouse" or
            "Bridge" or "Lighthouse" or "Crystals" or "RopeBridge" or "MushroomHouse" or "Burrow" or "CaveArch" or "Garden" or "Beehives" or
            "WoodPile" or "StoneCircle" or "Chapel" or "WizardTower" or "Signpost" or "Stairs" or
              "TramStop" or "Spring" or "SkyIslet" or "BalloonTower" or "PWell" or "PParasol" or "PStreetLamp" or "PMarketStall" or
              "Windmill" or "Campsite" => true,
            _ => false
        };

        // У старых домов в i[1] число частей, у остальных моделей после индекса идут имена частей.
        internal static int PartCount(ObjRec obj) => obj.k == BakedHouse ? obj.i[1] : obj.i.Length - 1;

        static Geometry geometry;

        internal static (Mesh mesh, int arrayBytes) ReadPolygonMesh(int index)
        {
            var source = geometry.meshes[index];
            var mesh = new Mesh { name = "vox", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.vertices = source.vertices;
            mesh.normals = source.normals;
            mesh.colors32 = source.colors;
            mesh.triangles = source.triangles;
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return (mesh, source.vertices.Length * 28 + source.triangles.Length * 4);
        }

        internal static (Vox vox, Vector3 pos, float yaw, int depth, bool shadows, int arrayBytes) ReadVoxelPart(int index)
        {
            Part part = geometry.parts[index];
            return (part.Decode(geometry.bytes, true), part.pos, part.yaw, part.flags >> 1,
                (part.flags & 1) != 0, part.RawSize + part.Cells * 5);
        }

        internal static Voxelizer.BakedGrid ReadEditableGrid(int index) => geometry.grids[index];

        sealed class Geometry
        {
            public byte[] bytes;
            public Part[] parts;
            public PolygonMesh[] meshes;
            public Voxelizer.BakedGrid[] grids;
        }

        sealed class PolygonMesh
        {
            public Vector3[] vertices, normals;
            public Color32[] colors;
            public int[] triangles;
        }

        struct Part
        {
            public int nx, ny, nz, filled, palette, offset, packedSize;
            public float size, yaw;
            public Vector3 min, pos;
            public byte flags;
            public int Cells => nx * ny * nz;
            int MaskSize => (Cells + 7) / 8;
            int ColorWidth => palette == 0 ? 4 : palette <= 256 ? 1 : 2;
            public int RawSize => MaskSize + palette * 4 + filled * ColorWidth;

            public Vox Decode(byte[] bytes, bool create)
            {
                using var benchDecode = BenchProbe.Measure(BenchStage.VoxelDecode);
                int maskSize = MaskSize, width = ColorWidth;
                byte[] raw = InflateExact(bytes, RawSize, offset, packedSize);
                int data = maskSize + palette * 4, used = 0;
                if ((Cells & 7) != 0) Require(raw[maskSize - 1] >> (Cells & 7) == 0, "Лишние биты маски вокселей.");
                var vox = create ? new Vox(min, size, nx, ny, nz) : null;
                for (int i = 0; i < Cells; i++)
                {
                    if ((raw[i >> 3] & (1 << (i & 7))) == 0) continue;
                    Require(used++ < filled, "Число занятых вокселей не сходится с маской.");
                    int color = data;
                    if (palette != 0)
                    {
                        int index = width == 1 ? raw[data] : raw[data] | (raw[data + 1] << 8);
                        Require(index < palette, "Воксель ссылается на отсутствующий цвет.");
                        color = maskSize + index * 4;
                    }
                    if (create) vox.SetBakedCell(i, new Color32(raw[color], raw[color + 1], raw[color + 2], raw[color + 3]));
                    data += width;
                }
                Require(used == filled, "Число занятых вокселей не сходится с маской.");
                return vox;
            }
        }

        static Geometry ReadGeometry(byte[] bytes, WorldJson manifest)
        {
            using var input = new MemoryStream(bytes, false);
            using var reader = new BinaryReader(input);
            Require(reader.ReadUInt32() == GeometryMagic, "Неизвестный формат запечённой геометрии.");
            ushort version = reader.ReadUInt16();
            Require((version >= LegacyGeometryVersion && version <= GeometryVersion) && reader.ReadUInt16() == 0,
                "Неизвестный формат запечённой геометрии.");
            int count = reader.ReadInt32();
            Require(count >= 0 && count <= (bytes.Length - 12) / PartHeaderSize, "Неверное число моделей в слое.");
            int expected = 0;
            foreach (var site in manifest.sites)
                foreach (var obj in site.objs)
                    if (obj.k == BakedHouse || obj.k == BakedModel || obj.k == BakedRail || obj.k == BakedComposite)
                    {
                        int first = obj.k == BakedRail ? obj.i[1] : obj.i[0];
                        int objectParts = obj.k == BakedRail ? obj.i[2] : obj.k == BakedComposite ? obj.i[1] : PartCount(obj);
                        Require(first == expected && objectParts >= 0 && objectParts <= count - expected,
                            "Неверная ссылка на запечённые модели.");
                        expected += objectParts;
                    }
            Require(count == expected,
                "Число моделей не совпадает с манифестом.");
            var parts = new Part[count];
            for (int i = 0; i < count; i++)
            {
                var part = ReadPart(reader);
                part.Decode(bytes, false);
                input.Position += part.packedSize;
                parts[i] = part;
            }
            var meshes = Array.Empty<PolygonMesh>();
            bool hasBakedRails = false;
            foreach (var site in manifest.sites)
                foreach (var obj in site.objs)
                    if (obj.k == BakedRail) hasBakedRails = true;
            Require(!hasBakedRails || version >= 2,
                "Запечённым рельсам нужна полигональная секция геометрии.");
            if (version >= 2)
            {
                int meshCount = reader.ReadInt32();
                Require(meshCount >= 0 && meshCount <= (input.Length - input.Position) / 44,
                    "Неверное число полигональных мешей.");
                meshes = new PolygonMesh[meshCount];
                for (int i = 0; i < meshCount; i++) meshes[i] = ReadPolygonMesh(reader);
                int expectedMesh = 0;
                foreach (var site in manifest.sites)
                    foreach (var obj in site.objs)
                        if (obj.k == BakedRail)
                        {
                            Require(obj.i != null && obj.i.Length >= 3, "Неверная ссылка на полигональный меш.");
                            Require(obj.i[0] == expectedMesh++, "Неверная ссылка на полигональный меш.");
                            Require(obj.i[0] < meshes.Length, "Полигональный меш отсутствует.");
                        }
                Require(expectedMesh == meshes.Length, "Число полигональных мешей не совпадает с манифестом.");
            }
            var grids = Array.Empty<Voxelizer.BakedGrid>();
            if (version >= 3)
            {
                int gridCount = reader.ReadInt32();
                Require(gridCount >= 0 && gridCount <= (input.Length - input.Position) / 36,
                    "Неверное число редактируемых сеток.");
                grids = new Voxelizer.BakedGrid[gridCount];
                for (int i = 0; i < gridCount; i++) grids[i] = ReadBakedGrid(reader);
                int expectedGrid = 0;
                foreach (var site in manifest.sites)
                    foreach (var obj in site.objs)
                    {
                        if (obj.k == BakedEditable)
                        {
                            Require(obj.i?.Length == 1 && obj.i[0] >= 0 && obj.i[0] < grids.Length &&
                                (manifest.version >= 14 || obj.i[0] == expectedGrid++),
                                "Неверная ссылка на редактируемую сетку.");
                            var grid = grids[obj.i[0]];
                            Require(obj.styles != null && obj.patterns != null && obj.styles.Length > 0 &&
                                obj.patterns.Length == obj.styles.Length && obj.styleData?.Length == obj.styles.Length * 10,
                                "Неверные стили редактируемой модели.");
                            foreach (byte cell in grid.cells) Require(cell <= obj.styles.Length,
                                "Воксель ссылается на отсутствующую редактируемую часть.");
                        }
                        else if (obj.k == BakedComposite)
                        {
                            int objectGridCount = obj.i[2];
                            for (int slot = 0; slot < objectGridCount; slot++)
                            {
                                int index = obj.i[3 + slot];
                                Require(index >= 0 && index < grids.Length && (manifest.version >= 14 || index == expectedGrid++),
                                    "Неверная ссылка на сетку составной постройки.");
                                foreach (byte cell in grids[index].cells) Require(cell <= obj.styles.Length,
                                    "Сетка составной постройки ссылается на отсутствующую часть стиля.");
                            }
                        }
                    }
                if (manifest.version >= 14)
                {
                    var used = new HashSet<int>();
                    foreach (var site in manifest.sites) foreach (var obj in site.objs)
                    {
                        if (obj.k == BakedEditable) used.Add(obj.i[0]);
                        if (obj.k == BakedComposite) for (int i = 0; i < obj.i[2]; i++) used.Add(obj.i[3 + i]);
                    }
                    foreach (var prop in manifest.valleyProps)
                        if (prop.baked?.k == BakedEditable)
                        {
                            Require(prop.baked.i?.Length == 1 && prop.baked.styles != null,
                                "Неверная ссылка на сетку украшения долины.");
                            int index = prop.baked.i[0];
                            Require(index >= 0 && index < grids.Length, "Неверная сетка украшения долины.");
                            used.Add(index);
                            foreach (byte cell in grids[index].cells) Require(cell <= prop.baked.styles.Length,
                                "Сетка украшения долины ссылается на отсутствующую часть.");
                        }
                    Require(used.Count == grids.Length, "В слое есть сетки без ссылок.");
                }
                else Require(expectedGrid == grids.Length, "Число редактируемых сеток не совпадает с манифестом.");
            }
            else
                foreach (var site in manifest.sites) foreach (var obj in site.objs)
                    Require(obj.k != BakedEditable && obj.k != BakedComposite, "Редактируемой модели нужна секция сеток геометрии.");
            Require(input.Position == input.Length, "Лишние данные после запечённой геометрии.");
            return new Geometry { bytes = bytes, parts = parts, meshes = meshes, grids = grids };
        }

        static Voxelizer.BakedGrid ReadBakedGrid(BinaryReader reader)
        {
            int nx = reader.ReadInt32(), ny = reader.ReadInt32(), nz = reader.ReadInt32();
            float size = reader.ReadSingle(); Vector3 origin = ReadVector(reader);
            int raw = reader.ReadInt32(), packed = reader.ReadInt32();
            long cells = (long)nx * ny * nz;
            Require(nx > 0 && ny > 0 && nz > 0 && cells <= 6_000_000 && raw == cells &&
                float.IsFinite(size) && size > 0 && size <= 1 && Finite(origin) && packed > 0 &&
                packed <= reader.BaseStream.Length - reader.BaseStream.Position, "Неверный заголовок редактируемой сетки.");
            int offset = (int)reader.BaseStream.Position;
            byte[] data = InflateExact(ReadWholeGeometry(reader, packed), raw);
            return new Voxelizer.BakedGrid { nx = nx, ny = ny, nz = nz, size = size, origin = origin, cells = data };
        }

        static byte[] ReadWholeGeometry(BinaryReader reader, int size) => reader.ReadBytes(size);

        static PolygonMesh ReadPolygonMesh(BinaryReader reader)
        {
            int vertices = reader.ReadInt32(), indices = reader.ReadInt32(), rawLength = reader.ReadInt32(), packedLength = reader.ReadInt32();
            Require(vertices >= 0 && vertices <= 1_000_000 && indices >= 0 && indices <= 6_000_000 &&
                indices % 3 == 0 && ((vertices == 0 && indices == 0) || (vertices > 0 && indices > 0)),
                "Недопустимый размер полигонального меша.");
            long exact = (long)vertices * 28 + (long)indices * 4;
            Require(exact == rawLength && ((rawLength == 0 && packedLength == 0) || packedLength > 0) &&
                packedLength <= reader.BaseStream.Length - reader.BaseStream.Position - 32,
                "Неверный размер блока полигонального меша.");
            byte[] expectedHash = reader.ReadBytes(32);
            byte[] packed = reader.ReadBytes(packedLength);
            byte[] raw = rawLength == 0 ? Array.Empty<byte>() : InflateExact(packed, rawLength);
            Require(HashEquals(expectedHash, Sha256Bytes(raw)), "Контрольная сумма полигонального меша не совпала.");
            using var source = new BinaryReader(new MemoryStream(raw, false));
            var mesh = new PolygonMesh { vertices = new Vector3[vertices], normals = new Vector3[vertices], colors = new Color32[vertices], triangles = new int[indices] };
            for (int i = 0; i < vertices; i++)
            {
                mesh.vertices[i] = ReadVector(source); mesh.normals[i] = ReadVector(source);
                mesh.colors[i] = new Color32(source.ReadByte(), source.ReadByte(), source.ReadByte(), source.ReadByte());
                Require(Finite(mesh.vertices[i]) && Finite(mesh.normals[i]) && Mathf.Abs(mesh.normals[i].sqrMagnitude - 1f) < 0.002f,
                    "В полигональном меше есть неверные вершины или нормали.");
            }
            for (int i = 0; i < indices; i++)
            {
                int index = source.ReadInt32();
                Require(index >= 0 && index < vertices, "Индекс полигонального меша за пределами вершин.");
                mesh.triangles[i] = index;
            }
            return mesh;
        }

        static byte[] Sha256Bytes(byte[] bytes)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            return sha.ComputeHash(bytes);
        }

        static bool HashEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int d = 0; for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i]; return d == 0;
        }

        static Part ReadPart(BinaryReader reader)
        {
            var p = new Part { nx = reader.ReadUInt16(), ny = reader.ReadUInt16(), nz = reader.ReadUInt16() };
            Require(reader.ReadByte() == VoxelColor, "Неизвестный материал запечённой модели.");
            p.flags = reader.ReadByte();
            p.size = reader.ReadSingle();
            p.min = ReadVector(reader);
            p.pos = ReadVector(reader);
            p.yaw = reader.ReadSingle();
            p.filled = reader.ReadInt32();
            p.palette = reader.ReadUInt16();
            Require(reader.ReadUInt16() == 0, "Неизвестные данные заголовка модели.");
            p.packedSize = reader.ReadInt32();
            p.offset = (int)reader.BaseStream.Position;
            // С запасом для геометрии пилота. Ограничения проверяются до выделения массивов.
            Require(p.nx > 0 && p.ny > 0 && p.nz > 0 && (long)p.nx * p.ny * p.nz <= 1024 * 1024,
                "Недопустимый размер сетки запечённой модели.");
            Require(p.flags <= 15 && p.size > 0 && p.size <= 2 && Mathf.Abs(p.yaw) <= 720 &&
                Finite(p.min) && Finite(p.pos), "Неверная трансформация или отображение модели.");
            Require(p.filled > 0 && p.filled <= p.Cells && p.palette <= p.filled &&
                p.packedSize > 0 && p.packedSize <= reader.BaseStream.Length - p.offset,
                "Неверный размер блока запечённой модели.");
            return p;
        }

        static bool Finite(Vector3 v) =>
            float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

        static Vector3 ReadVector(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        static void WriteVector(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }

#if UNITY_EDITOR
        /// <summary>Обновляет геометрию старых карт и добавляет сетки растений. Публикация атомарна.</summary>
        public static string UpgradeStaticGeometry(string root)
        {
            string previous = ActiveGeneration(root);
            string source = Path.Combine(root, Generations, previous);
            var old = ReadMap(source, previous, upgrade: true);
            if (old.manifest.version == Version) return previous;

            // В формате 15 вся геометрия построек уже готова. Сохраняем её побайтно.
            // Более старым картам требуется прежняя миграция геометрии в этом же поколении.
            bool upgradeBuildings = old.manifest.version < 15;
            GameObject capture = null;
            try
            {
                Landmarks landmarks = null;
                if (upgradeBuildings)
                {
                    capture = new GameObject("Запекание статических построек") { hideFlags = HideFlags.HideAndDontSave };
                    landmarks = capture.AddComponent<Landmarks>();
                }
                return Publish(root, writer =>
                {
                    foreach (string file in new[] { "height.bin", "zone.bin", "ground.bin", "plants.bin",
                        "build.bin", "town.foxtown", "town_items.json" })
                        CopyLayer(file);
                    if (upgradeBuildings)
                    {
                        BakeStaticGeometry(writer, old.manifest, old.heights, landmarks, Debug.Log, old.geometry, LoadTrams(old.manifest));
                        old.manifest.sha256.geometry = Sha256(File.ReadAllBytes(Path.Combine(writer.DirectoryPath, GeometryFile)));
                    }
                    else CopyLayer(GeometryFile);

                    WriteFoliage(writer, old.plants, File.ReadAllBytes(Path.Combine(source, "plants.bin")), Debug.Log);
                    old.manifest.sha256.foliage = Sha256(File.ReadAllBytes(Path.Combine(writer.DirectoryPath, FoliageFile)));
                    old.manifest.version = Version;
                    writer.Write("world.json", JsonUtility.ToJson(old.manifest));

                    void CopyLayer(string file) => writer.Write(file, output =>
                    {
                        using var input = File.OpenRead(Path.Combine(source, file));
                        input.CopyTo(output);
                    });
                });
            }
            finally { if (capture != null) UnityEngine.Object.DestroyImmediate(capture); }
        }
#endif

        static void BakeStaticGeometry(GenerationWriter writer, WorldJson manifest, short[] heights,
            Landmarks landmarks, Action<string> log, Geometry previous = null, IList<WorldGraph.TramLine> tramLines = null)
        {
            int captured = 0, newParts = 0, copied = 0, parts = 0;
            long cells = 0, filled = 0, verifyTicks = 0;
            var polygonRecords = new List<byte[]>();
            var gridRecords = new List<byte[]>();
            var gridIndices = new Dictionary<string, int>(StringComparer.Ordinal);
            if (previous?.grids != null)
                foreach (var grid in previous.grids)
                {
                    byte[] record = WriteBakedGrid(grid);
                    gridIndices.TryAdd(Sha256(record), gridRecords.Count);
                    gridRecords.Add(record);
                }
            int SharedGrid(Voxelizer.BakedGrid grid)
            {
                byte[] record = WriteBakedGrid(grid);
                string key = Sha256(record);
                if (gridIndices.TryGetValue(key, out int index)) return index;
                index = gridRecords.Count; gridIndices.Add(key, index); gridRecords.Add(record);
                return index;
            }
            var stringIndices = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < manifest.strings.Count; i++) stringIndices.TryAdd(manifest.strings[i], i);
            writer.Write(GeometryFile, stream =>
            {
                using var output = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
                output.Write(GeometryMagic);
                output.Write(GeometryVersion);
                output.Write((ushort)0);
                output.Write(0);
                Func<float, float, float> height = (x, z) => IslandHeightAt(heights, x, z);
                for (int site = 0; site < manifest.sites.Count; site++)
                    foreach (var obj in manifest.sites[site].objs)
                    {
                        if (obj.k == BakedHouse || obj.k == BakedModel || obj.k == BakedRail || obj.k == BakedComposite)
                        {
                            int first = obj.k == BakedRail ? obj.i[1] : obj.i[0];
                            int count = obj.k == BakedRail ? obj.i[2] : obj.k == BakedComposite ? obj.i[1] : PartCount(obj);
                            if (obj.k == BakedRail)
                            {
                                int oldMesh = obj.i[0];
                                Require(oldMesh >= 0 && oldMesh < previous.meshes.Length,
                                    "У запечённых рельсов отсутствует полигональный меш.");
                                obj.i[0] = polygonRecords.Count;
                                var mesh = previous.meshes[oldMesh];
                                polygonRecords.Add(WritePolygonMesh(new List<Vector3>(mesh.vertices),
                                    new List<Vector3>(mesh.normals), new List<Color32>(mesh.colors),
                                    new List<int>(mesh.triangles)));
                                obj.i[1] = parts;
                            }
                            else obj.i[0] = parts;
                            for (int i = first; i < first + count; i++)
                            {
                                // Сохраняем заголовок и сжатые байты без повторного запекания.
                                Part part = previous.parts[i];
                                output.Write(previous.bytes, part.offset - PartHeaderSize, PartHeaderSize + part.packedSize);
                                parts++;
                                copied++;
                            }
                            if (obj.k == BakedRail) obj.i[2] = count;
                            if (obj.k == BakedComposite)
                            {
                                var refs = (int[])obj.i.Clone();
                                for (int slot = 0; slot < refs[2]; slot++)
                                {
                                    int oldGrid = obj.i[3 + slot];
                                    Require(previous?.grids != null && oldGrid >= 0 && oldGrid < previous.grids.Length,
                                        "Не удалось сохранить прежнюю сетку составной постройки.");
                                    refs[3 + slot] = oldGrid;
                                }
                                obj.i = refs;
                            }
                        }
                        else if (obj.k == BakedEditable)
                        {
                            int oldGrid = obj.i[0];
                            Require(previous?.grids != null && obj.i?.Length == 1 && oldGrid >= 0 && oldGrid < previous.grids.Length,
                                "Не удалось сохранить прежнюю редактируемую сетку.");
                            // Прежние сетки уже записаны в исходном порядке.
                            EnsureEditableIds(obj, $"map/site/{site}/{manifest.sites[site].objs.IndexOf(obj)}");
                        }
                        else if (IsStaticRecipe(obj.k) || obj.k == "Rails" || obj.k == "RailLoop")
                        {
                            Capture(site, obj);
                            if (obj.k == BakedEditable || obj.k == BakedComposite)
                                EnsureEditableIds(obj, $"map/site/{site}/{manifest.sites[site].objs.IndexOf(obj)}");
                        }
                        if (obj.k == BakedComposite)
                            EnsureEditableIds(obj, $"map/site/{site}/{manifest.sites[site].objs.IndexOf(obj)}");
                    }
                var prototypes = new Dictionary<string, ObjRec>(StringComparer.Ordinal);
                var usedIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var site in manifest.sites) foreach (var obj in site.objs)
                    if (!string.IsNullOrEmpty(obj.id)) usedIds.Add(obj.id);
                foreach (var p in manifest.valleyProps)
                    if (!string.IsNullOrEmpty(p.baked?.id)) usedIds.Add(p.baked.id);
                for (int pi = 0; pi < manifest.valleyProps.Count; pi++)
                {
                    var prop = manifest.valleyProps[pi];
                    if (!IsBakedValleyKind(prop.k)) continue;
                    if (prop.baked?.k != BakedEditable && !IsOriginalValleyKind(prop.k))
                    {
                        // Снимаем варианты в локальных координатах. SharedGrid объединяет совпавшие сетки,
                        // а параметры и материалы остаются у каждой записи.
                        var local = new VPropRec { k = prop.k, s = prop.s, a = prop.a };
                        if (prop.k == "Bunting")
                            local.a = new[] { prop.a[0] - prop.x, prop.a[1] - prop.y, prop.a[2] - prop.z };
                        var prototype = new ObjRec { k = prop.k, f = Array.Empty<float>(), i = Array.Empty<int>() };
                        Capture(-1, prototype, local);
                        prototype.f = ValleyBakedTransform(prop);
                        prop.baked = prototype;
                    }
                    else if (prop.baked?.k != BakedEditable)
                    {
                        string key = prop.k == "Parasol" ? prop.k + "/" + prop.s : prop.k;
                        if (!prototypes.TryGetValue(key, out var prototype))
                        {
                            int color = -1;
                            if (prop.k == "Parasol")
                            {
                                if (!stringIndices.TryGetValue(prop.s, out color))
                                { color = manifest.strings.Count; manifest.strings.Add(prop.s); stringIndices.Add(prop.s, color); }
                            }
                            prototype = new ObjRec { k = prop.k == "StreetLamp" ? "PStreetLamp" :
                                prop.k == "Well" ? "PWell" : "PParasol", f = new[] { 0f, 0f, 0f, 0f },
                                i = color < 0 ? Array.Empty<int>() : new[] { color } };
                            Capture(-1, prototype);
                            prototypes.Add(key, prototype);
                        }
                        prop.baked = new ObjRec { k = BakedEditable, displayName = prototype.displayName,
                            i = (int[])prototype.i.Clone(), f = new[] { prop.x, prop.y, prop.z, prop.yaw },
                            styles = (int[])prototype.styles.Clone(), patterns = (int[])prototype.patterns.Clone(),
                            styleData = (float[])prototype.styleData.Clone(), lanternParts = prototype.lanternParts,
                            components = prototype.components };
                    }
                    else
                    {
                        Require(prop.baked.k == BakedEditable && previous?.grids != null &&
                            prop.baked.i?.Length == 1 && prop.baked.i[0] >= 0 && prop.baked.i[0] < previous.grids.Length,
                            "Неверная прежняя сетка украшения долины.");
                    }
                    string id = prop.baked.id;
                    if (string.IsNullOrEmpty(id))
                    {
                        int number = pi;
                        do { id = $"map/valley/{number++}"; } while (!usedIds.Add(id));
                    }
                    EnsureEditableIds(prop.baked, id);
                }
                output.Write(polygonRecords.Count);
                foreach (byte[] record in polygonRecords) output.Write(record);
                output.Write(gridRecords.Count);
                foreach (byte[] record in gridRecords) output.Write(record);
                output.Flush();
                stream.Position = 8;
                output.Write(parts);
                void Capture(int site, ObjRec obj, VPropRec valley = null)
                {
                    int first = parts;
                    int depth = site < 0 ? 0 : Landmarks.DepthSlot(manifest.sites[site].kind, site);
                    bool house = obj.k == "House";
                    bool rails = obj.k == "Rails" || obj.k == "RailLoop";
                    int polygonIndex = -1;
                    var bakedPortalNames = new List<string>();
                    var names = new List<int>(3) { first };
                    bool editable = valley != null || obj.k == "PWell" || obj.k == "PParasol" || obj.k == "PStreetLamp" || obj.k == "PMarketStall";
                    bool composite = obj.k == "Windmill" || obj.k == "Campsite";
                    int gridIndex = -1;
                    float[] editableTransform = null;
                    Styleable compositeStyle = null;
                    var compositeGrids = new List<(int index, Transform space)>();
                    var compositeSpinners = new List<(Transform space, float speed)>();
                    obj.components = new List<ComponentRec>();
                    landmarks.CaptureStaticModel(obj, height, (vox, name, pos, yaw, shadows) =>
                    {
                        var stats = WritePart(output, vox, pos, yaw, depth, shadows, out long checkedTicks);
                        if (rails) bakedPortalNames.Add(name);
                        cells += stats.cells;
                        filled += stats.filled;
                        verifyTicks += checkedTicks;
                        parts++;
                        if (house) return;
                        if (!stringIndices.TryGetValue(name, out int index))
                        {
                            index = manifest.strings.Count;
                            manifest.strings.Add(name);
                            stringIndices.Add(name, index);
                        }
                        names.Add(index);
                    }, (kind, part, parent, pos, rot, values, type) => obj.components.Add(new ComponentRec {
                        kind = kind, part = part, parent = parent, type = type,
                        p = new[] { pos.x, pos.y, pos.z }, r = new[] { rot.x, rot.y, rot.z, rot.w }, v = values
                    }), tramLines, (vertices, normals, colors, triangles) =>
                    {
                        Require(rails && polygonIndex < 0, $"Рецепт «{obj.k}» создал неожиданный полигональный меш.");
                        polygonIndex = polygonRecords.Count;
                        polygonRecords.Add(WritePolygonMesh(vertices, normals, colors, triangles));
                    }, editable ? (styleable, grid) =>
                    {
                        Require(styleable != null && gridIndex < 0, $"Рецепт «{obj.k}» создал неверную редактируемую сетку.");
                        gridIndex = SharedGrid(grid);
                        obj.displayName = styleable.displayName;
                        editableTransform = new[] { styleable.transform.position.x, styleable.transform.position.y,
                            styleable.transform.position.z, styleable.transform.eulerAngles.y };
                        obj.styles = new int[styleable.parts.Count]; obj.patterns = new int[styleable.parts.Count];
                        obj.styleData = new float[styleable.parts.Count * 10];
                        obj.lanternParts = styleable.lanternParts.Count == 0 ? Array.Empty<int>() : styleable.lanternParts.ToArray();
                        for (int pi = 0; pi < styleable.parts.Count; pi++)
                        {
                            var part = styleable.parts[pi];
                            if (!stringIndices.TryGetValue(part.name, out int nameIndex))
                            { nameIndex = manifest.strings.Count; manifest.strings.Add(part.name); stringIndices.Add(part.name, nameIndex); }
                            obj.styles[pi] = nameIndex; obj.patterns[pi] = part.style.pattern;
                            int si = pi * 10; var s = part.style;
                            obj.styleData[si] = s.c1.r; obj.styleData[si + 1] = s.c1.g; obj.styleData[si + 2] = s.c1.b; obj.styleData[si + 3] = s.c1.a;
                            obj.styleData[si + 4] = s.c2.r; obj.styleData[si + 5] = s.c2.g; obj.styleData[si + 6] = s.c2.b; obj.styleData[si + 7] = s.c2.a;
                            obj.styleData[si + 8] = s.scale; obj.styleData[si + 9] = s.gloss;
                        }
                    } : null, manifest.strings,
                    composite ? (styleable, grid, space) =>
                    {
                        Require(styleable != null && grid != null,
                            $"Рецепт «{obj.k}» создал неверную индексную сетку.");
                        if (compositeStyle == null) compositeStyle = styleable;
                        Require(compositeStyle == styleable,
                            $"Рецепт «{obj.k}» использует несколько независимых владельцев стиля.");
                        compositeGrids.Add((SharedGrid(grid), space));
                    } : null,
                    composite ? (space, speed) => compositeSpinners.Add((space, speed)) : null,
                    valley == null ? null : () =>
                    {
                        Require(Town.CreateValleyProp(landmarks.transform, valley, Vector3.zero) != null,
                            $"Не удалось снять украшение «{valley.k}».");
                    });
                    int count = parts - first;
                    int expectedParts = obj.k == "SkyIslet" || obj.k == "Barn" || obj.k == "Garden" ||
                        obj.k == "BalloonTower" && obj.i.Length > 0 && obj.i[0] != 0 ? 2 : 1;
                    if (composite)
                    {
                        Require(compositeStyle != null && compositeGrids.Count > 0 &&
                            (obj.k != "Windmill" || compositeGrids.Count == 2 && count == 0 && compositeSpinners.Count == 1) &&
                            (obj.k != "Campsite" || compositeGrids.Count == 1 && count == 1 && compositeSpinners.Count == 0),
                            $"Составной рецепт «{obj.k}» создал неверное число частей.");
                        for (int slot = 0; slot < compositeGrids.Count; slot++)
                        {
                            var capturedGrid = compositeGrids[slot];
                            var owner = compositeStyle.transform;
                            var localPos = owner.InverseTransformPoint(capturedGrid.space.position);
                            var localRot = Quaternion.Inverse(owner.rotation) * capturedGrid.space.rotation;
                            obj.components.Add(new ComponentRec
                            {
                                kind = "Grid", part = slot, parent = -2,
                                p = new[] { localPos.x, localPos.y, localPos.z },
                                r = new[] { localRot.x, localRot.y, localRot.z, localRot.w },
                                v = Array.Empty<float>()
                            });
                        }
                        foreach (var spinner in compositeSpinners)
                        {
                            int gridComponent = -1, gridSlot = -1;
                            for (int slot = 0; slot < compositeGrids.Count; slot++)
                                if (compositeGrids[slot].space == spinner.space)
                                { gridSlot = slot; gridComponent = obj.components.FindIndex(c => c.kind == "Grid" && c.part == slot); break; }
                            Require(gridComponent >= 0 && gridSlot >= 0 && float.IsFinite(spinner.speed) && spinner.speed != 0,
                                $"Рецепт «{obj.k}» создал вращение без индексной сетки.");
                            obj.components.Add(new ComponentRec { kind = "Spinner", part = gridSlot, parent = gridComponent,
                                p = new[] { 0f, 0f, 0f }, r = new[] { 0f, 0f, 0f, 1f }, v = new[] { spinner.speed } });
                        }
                        int[] namesOnly = names.GetRange(1, names.Count - 1).ToArray();
                        var refs = new int[3 + compositeGrids.Count + namesOnly.Length];
                        refs[0] = first; refs[1] = count; refs[2] = compositeGrids.Count;
                        for (int slot = 0; slot < compositeGrids.Count; slot++) refs[3 + slot] = compositeGrids[slot].index;
                        Array.Copy(namesOnly, 0, refs, 3 + compositeGrids.Count, namesOnly.Length);
                        SaveEditableStyle(compositeStyle, obj, stringIndices, manifest.strings);
                        obj.f = new[] { compositeStyle.transform.position.x, compositeStyle.transform.position.y,
                            compositeStyle.transform.position.z, compositeStyle.transform.eulerAngles.y,
                            compositeStyle.transform.localScale.x, compositeStyle.transform.localScale.y,
                            compositeStyle.transform.localScale.z };
                        obj.k = BakedComposite; obj.i = refs;
                    }
                    Require(composite || (rails ? polygonIndex >= 0 : editable ? gridIndex >= 0 && count == 0 : house ? count >= 1 && count <= 2 : count == expectedParts),
                        $"Рецепт «{obj.k}», место №{site}, дал неожиданное число моделей: {count}.");
                    if (composite)
                    {
                        // Запись уже собрана из Vox-частей, индексных сеток и общих материалов стиля.
                    }
                    else if (rails)
                    {
                        var refs = new int[3 + count]; refs[0] = polygonIndex; refs[1] = first; refs[2] = count;
                        for (int i = 0; i < count; i++)
                        {
                            string portalName = bakedPortalNames[i];
                            if (!stringIndices.TryGetValue(portalName, out int index))
                            { index = manifest.strings.Count; manifest.strings.Add(portalName); stringIndices.Add(portalName, index); }
                            refs[3 + i] = index;
                        }
                        obj.k = BakedRail; obj.f = Array.Empty<float>(); obj.i = refs;
                    }
                    else if (editable)
                    {
                        obj.k = BakedEditable; obj.i = new[] { gridIndex }; obj.f = editableTransform;
                    }
                    else
                    {
                        obj.k = house ? BakedHouse : BakedModel;
                        obj.f = Array.Empty<float>();
                        obj.i = house ? new[] { first, count } : names.ToArray();
                    }
                    captured++;
                    newParts += rails ? 1 + count : count;
                }
            });
            long bytes = new FileInfo(Path.Combine(writer.DirectoryPath, GeometryFile)).Length;
            log($"ВОКСЕЛИ запечено: записей {captured}, новых частей {newParts}, прежних частей {copied}, " +
                $"в новых частях клеток {cells}, занято {filled}, точная сверка {verifyTicks * 1000.0 / Stopwatch.Frequency:0.0} мс. " +
                $"Всего воксельных частей {parts}, полигональных мешей {polygonRecords.Count}, слой {bytes} Б.");
        }

        static bool IsOriginalValleyKind(string kind) => kind == "StreetLamp" || kind == "Well" || kind == "Parasol";

        internal static bool IsBakedValleyKind(string kind) => IsOriginalValleyKind(kind) || kind switch
        {
            "Pole" or "Bunting" or "FoxStatue" or "LilyPads" or "FlowerArch" or "Mailbox" or "Sign" or "Awning" or "Tent" => true,
            _ => false
        };

        internal static bool RequiresBakedValleyKind(string kind, int version) =>
            version >= 15 ? IsBakedValleyKind(kind) : version >= 14 && IsOriginalValleyKind(kind);

        // У гирлянды запись задаёт концы, а Styleable находится в середине и смотрит вдоль линии.
        internal static float[] ValleyBakedTransform(VPropRec prop)
        {
            if (prop.k != "Bunting") return new[] { prop.x, prop.y, prop.z, prop.yaw };
            var a = new Vector3(prop.x, prop.y, prop.z);
            var b = new Vector3(prop.a[0], prop.a[1], prop.a[2]);
            var mid = (a + b) / 2f;
            var dir = b - a;
            float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            return new[] { mid.x, mid.y, mid.z, yaw };
        }

        static void EnsureEditableIds(ObjRec obj, string fallback)
        {
            if (string.IsNullOrEmpty(obj.id)) obj.id = fallback;
            if (obj.partIds == null || obj.partIds.Length == 0)
            {
                obj.partIds = new string[obj.styles.Length];
                for (int i = 0; i < obj.partIds.Length; i++) obj.partIds[i] = "part/" + i;
            }
        }

        static void SaveEditableStyle(Styleable styleable, ObjRec obj,
            Dictionary<string, int> stringIndices, List<string> strings)
        {
            obj.displayName = styleable.displayName;
            obj.styles = new int[styleable.parts.Count]; obj.patterns = new int[styleable.parts.Count];
            obj.styleData = new float[styleable.parts.Count * 10];
            obj.lanternParts = styleable.lanternParts.Count == 0 ? Array.Empty<int>() : styleable.lanternParts.ToArray();
            for (int pi = 0; pi < styleable.parts.Count; pi++)
            {
                var part = styleable.parts[pi];
                if (!stringIndices.TryGetValue(part.name, out int nameIndex))
                { nameIndex = strings.Count; strings.Add(part.name); stringIndices.Add(part.name, nameIndex); }
                obj.styles[pi] = nameIndex; obj.patterns[pi] = part.style.pattern;
                int si = pi * 10; var style = part.style;
                obj.styleData[si] = style.c1.r; obj.styleData[si + 1] = style.c1.g; obj.styleData[si + 2] = style.c1.b; obj.styleData[si + 3] = style.c1.a;
                obj.styleData[si + 4] = style.c2.r; obj.styleData[si + 5] = style.c2.g; obj.styleData[si + 6] = style.c2.b; obj.styleData[si + 7] = style.c2.a;
                obj.styleData[si + 8] = style.scale; obj.styleData[si + 9] = style.gloss;
            }
        }

        static byte[] WriteBakedGrid(Voxelizer.BakedGrid grid)
        {
            Require(grid != null && grid.cells != null && grid.cells.Length == (long)grid.nx * grid.ny * grid.nz &&
                grid.cells.Length <= 6_000_000 && grid.size > 0 && grid.size <= 1 && Finite(grid.origin),
                "Неверная сетка редактируемой модели.");
            byte[] packed = Deflate(grid.cells);
            byte[] roundtrip = InflateExact(packed, grid.cells.Length);
            for (int i = 0; i < grid.cells.Length; i++)
                Require(roundtrip[i] == grid.cells[i], $"Ячейка редактируемой сетки {i} изменилась при записи.");
            using var record = new MemoryStream(); using var writer = new BinaryWriter(record);
            writer.Write(grid.nx); writer.Write(grid.ny); writer.Write(grid.nz); writer.Write(grid.size); WriteVector(writer, grid.origin);
            writer.Write(grid.cells.Length); writer.Write(packed.Length); writer.Write(packed); writer.Flush();
            return record.ToArray();
        }

        static byte[] WritePolygonMesh(List<Vector3> vertices, List<Vector3> normals, List<Color32> colors, List<int> triangles)
        {
            Require(vertices.Count <= 1_000_000 && normals.Count == vertices.Count &&
                colors.Count == vertices.Count && triangles.Count <= 6_000_000 && triangles.Count % 3 == 0 &&
                ((vertices.Count == 0) == (triangles.Count == 0)),
                "Неверные массивы исходного полигонального меша.");
            using var rawStream = new MemoryStream();
            using (var rawWriter = new BinaryWriter(rawStream, System.Text.Encoding.UTF8, true))
            {
                for (int i = 0; i < vertices.Count; i++)
                {
                    Require(Finite(vertices[i]) && Finite(normals[i]) && Mathf.Abs(normals[i].sqrMagnitude - 1f) < 0.002f,
                        "Исходный полигональный меш содержит неверные вершины или нормали.");
                    WriteVector(rawWriter, vertices[i]); WriteVector(rawWriter, normals[i]);
                    rawWriter.Write(colors[i].r); rawWriter.Write(colors[i].g); rawWriter.Write(colors[i].b); rawWriter.Write(colors[i].a);
                }
                foreach (int index in triangles)
                { Require(index >= 0 && index < vertices.Count, "Индекс исходного меша за пределами вершин."); rawWriter.Write(index); }
            }
            byte[] raw = rawStream.ToArray(), packed = rawStream.Length == 0 ? Array.Empty<byte>() : Deflate(raw), hash = Sha256Bytes(raw);
            byte[] roundtrip = raw.Length == 0 ? Array.Empty<byte>() : InflateExact(packed, raw.Length);
            using var verify = new BinaryReader(new MemoryStream(roundtrip, false));
            for (int i = 0; i < vertices.Count; i++)
                Require(ReadVector(verify).Equals(vertices[i]) && ReadVector(verify).Equals(normals[i]) &&
                    verify.ReadByte() == colors[i].r && verify.ReadByte() == colors[i].g &&
                    verify.ReadByte() == colors[i].b && verify.ReadByte() == colors[i].a,
                    $"Полигональная вершина {i} изменилась при запекании.");
            for (int i = 0; i < triangles.Count; i++)
                Require(verify.ReadInt32() == triangles[i], $"Индекс полигона {i} изменился при запекании.");
            using var record = new MemoryStream(); using var writer = new BinaryWriter(record);
            writer.Write(vertices.Count); writer.Write(triangles.Count); writer.Write(raw.Length); writer.Write(packed.Length);
            writer.Write(hash); writer.Write(packed); writer.Flush();
            return record.ToArray();
        }

        static (int cells, int filled) WritePart(BinaryWriter output, Vox vox,
            Vector3 pos, float yaw, int depth, bool shadows, out long checkedTicks)
        {
            var (nx, ny, nz) = vox.BakedSize;
            int cells = nx * ny * nz, filled = 0;
            var mask = new byte[(cells + 7) / 8];
            var colors = new List<uint>();
            var indices = new Dictionary<uint, int>();
            using var direct = new MemoryStream();
            direct.Write(mask, 0, mask.Length);
            using var rgba = new BinaryWriter(direct);
            for (int i = 0; i < cells; i++)
            {
                if (!vox.BakedCell(i, out Color32 c)) continue;
                mask[i >> 3] |= (byte)(1 << (i & 7));
                uint color = c.r | ((uint)c.g << 8) | ((uint)c.b << 16) | ((uint)c.a << 24);
                if (!indices.ContainsKey(color)) { indices.Add(color, colors.Count); colors.Add(color); }
                rgba.Write(color);
                filled++;
            }
            rgba.Flush();
            byte[] raw = direct.ToArray();
            Buffer.BlockCopy(mask, 0, raw, 0, mask.Length);
            byte[] packed = Deflate(raw);
            int palette = 0;
            if (colors.Count > 0 && colors.Count <= ushort.MaxValue)
            {
                using var indexed = new MemoryStream();
                using var keys = new BinaryWriter(indexed);
                keys.Write(mask);
                foreach (uint c in colors) keys.Write(c);
                for (int i = mask.Length; i < raw.Length; i += 4)
                {
                    int key = indices[BitConverter.ToUInt32(raw, i)];
                    if (colors.Count <= 256) keys.Write((byte)key);
                    else keys.Write((ushort)key);
                }
                keys.Flush();
                byte[] alternative = Deflate(indexed.ToArray());
                if (alternative.Length < packed.Length) { packed = alternative; palette = colors.Count; }
            }

            using var record = new MemoryStream(PartHeaderSize + packed.Length);
            using var w = new BinaryWriter(record);
            w.Write((ushort)nx); w.Write((ushort)ny); w.Write((ushort)nz);
            w.Write(VoxelColor); w.Write((byte)((depth << 1) | (shadows ? 1 : 0)));
            w.Write(vox.s); WriteVector(w, vox.Min); WriteVector(w, pos); w.Write(yaw);
            w.Write(filled); w.Write((ushort)palette); w.Write((ushort)0); w.Write(packed.Length);
            w.Write(packed);
            w.Flush();
            var bytes = record.ToArray();

            long verifyStart = Stopwatch.GetTimestamp();
            using var reader = new BinaryReader(new MemoryStream(bytes, false));
            Part part = ReadPart(reader);
            Vox copy = part.Decode(bytes, true);
            Require(copy.BakedSize == vox.BakedSize && copy.s == vox.s && copy.Min.Equals(vox.Min) &&
                copy.Max.Equals(vox.Max) && part.pos.Equals(pos) && part.yaw == yaw &&
                part.flags == ((depth << 1) | (shadows ? 1 : 0)), "Границы или трансформация модели изменились после записи.");
            for (int i = 0; i < cells; i++)
            {
                bool a = vox.BakedCell(i, out Color32 c), b = copy.BakedCell(i, out Color32 d);
                if (a != b || a && (c.r != d.r || c.g != d.g || c.b != d.b || c.a != d.a))
                    throw new InvalidDataException($"Воксель {i} изменился после записи модели.");
            }
            checkedTicks = Stopwatch.GetTimestamp() - verifyStart;
            output.Write(bytes);
            return (cells, filled);
        }
    }
}

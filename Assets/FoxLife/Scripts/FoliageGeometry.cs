using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using UnityEngine;

namespace FoxLife
{
    /// <summary>Готовые сетки растительности. Координаты дальних сеток находятся в системе мира.</summary>
    public static class FoliageGeometry
    {
        const uint Magic = 0x474C4F46; // FOLG
        const ushort Version = 1;
        internal const int FarTile = 256;
        internal const int KindCount = 13;
        internal const int PrototypeCount = 32;
        internal static readonly int[] Variants =
        {
            3, 2, 2, 2, 2, 2, 2, 2, 6, 3, 2, 2, 2
        };
        internal static int FarX => (Island.W + FarTile - 1) / FarTile;
        internal static int FarZ => (Island.H + FarTile - 1) / FarTile;

        internal sealed class MeshData
        {
            public Vector3[] vertices, normals;
            public Color32[] colors;
            public int[] indices;

            public static MeshData FromMesh(Mesh mesh) => new MeshData
            {
                vertices = mesh.vertices, normals = mesh.normals, colors = mesh.colors32, indices = mesh.triangles
            };

            public Mesh Create(bool readable, Vector2[] ownerCenters = null)
            {
                if (vertices.Length == 0) return null;
                var mesh = new Mesh { name = "растительность", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.vertices = vertices; mesh.normals = normals; mesh.colors32 = colors; mesh.triangles = indices;
                if (ownerCenters != null) mesh.uv2 = ownerCenters;
                mesh.RecalculateBounds();
                if (!readable) mesh.UploadMeshData(true);
                return mesh;
            }
        }

        internal struct Range
        {
            public int tile, plant, vertices, indices;
            // Координаты связываются с исходным plants.bin после проверки его отпечатка.
            public float x, z;
        }

        internal sealed class TileData
        {
            public MeshData mesh;
            public Range[] ranges;
        }

        public sealed class Data
        {
            internal readonly MeshData[][] prototypes = new MeshData[KindCount][];
            internal TileData[] far;
            internal byte[] plantHash;
            internal bool bound;

            internal Mesh CreatePrototype(int kind, int variant) => prototypes[kind][variant].Create(true);

            // null означает, что видимы все диапазоны, и можно восстановить целую сетку.
            internal bool[] Visibility(int x, int z, Func<float, float, bool> visible)
            {
                if (!bound) throw new InvalidDataException("Растительность не связана с плитками растений.");
                var ranges = far[x + z * FarX].ranges;
                bool[] result = null;
                for (int i = 0; i < ranges.Length; i++)
                {
                    if (visible(ranges[i].x, ranges[i].z)) continue;
                    if (result == null)
                    {
                        result = new bool[ranges.Length];
                        for (int j = 0; j < i; j++) result[j] = true;
                    }
                }
                if (result != null)
                {
                    // После первого скрытого диапазона проверяем оставшиеся.
                    for (int i = 0; i < ranges.Length; i++) result[i] = visible(ranges[i].x, ranges[i].z);
                }
                return result;
            }

            // Маска близких плиток отмечает целые квадраты 64 м. Все вершины растения
            // получают центр плитки его размещения, даже когда крона выходит за её край.
            static void SetOwner(Vector2[] centers, int first, Range range)
            {
                var center = new Vector2(Island.X0 + (range.tile % IslandFoliage.TilesX + 0.5f) * IslandFoliage.Tile,
                    Island.Z0 + (range.tile / IslandFoliage.TilesX + 0.5f) * IslandFoliage.Tile);
                for (int i = 0; i < range.vertices; i++) centers[first + i] = center;
            }

            internal Mesh CreateFar(int x, int z, bool[] visible, bool readable = false)
            {
                var tile = far[x + z * FarX];
                if (visible == null)
                {
                    var centers = new Vector2[tile.mesh.vertices.Length];
                    int first = 0;
                    foreach (var range in tile.ranges)
                    {
                        SetOwner(centers, first, range);
                        first += range.vertices;
                    }
                    return tile.mesh.Create(readable, centers);
                }
                if (visible.Length != tile.ranges.Length) throw new InvalidDataException("Неверная маска растений.");
                int nv = 0, ni = 0;
                for (int i = 0; i < visible.Length; i++)
                    if (visible[i]) { nv += tile.ranges[i].vertices; ni += tile.ranges[i].indices; }
                if (nv == 0) return null;
                var mesh = new MeshData { vertices = new Vector3[nv], normals = new Vector3[nv],
                    colors = new Color32[nv], indices = new int[ni] };
                var ownerCenters = new Vector2[nv];
                int srcV = 0, srcI = 0, dstV = 0, dstI = 0;
                for (int i = 0; i < visible.Length; i++)
                {
                    var r = tile.ranges[i];
                    if (visible[i])
                    {
                        Array.Copy(tile.mesh.vertices, srcV, mesh.vertices, dstV, r.vertices);
                        Array.Copy(tile.mesh.normals, srcV, mesh.normals, dstV, r.vertices);
                        Array.Copy(tile.mesh.colors, srcV, mesh.colors, dstV, r.vertices);
                        SetOwner(ownerCenters, dstV, r);
                        for (int j = 0; j < r.indices; j++) mesh.indices[dstI + j] = tile.mesh.indices[srcI + j] - srcV + dstV;
                        dstV += r.vertices; dstI += r.indices;
                    }
                    srcV += r.vertices; srcI += r.indices;
                }
                return mesh.Create(readable, ownerCenters);
            }
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException(message);
        }

        static byte[] Hash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return sha.ComputeHash(bytes);
        }

        static bool Equal(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int d = 0; for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
        static void WriteVector(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        static Vector3 ReadVector(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

        /// <summary>Связывает диапазоны дальних сеток с исходной картой после её декодирования.</summary>
        public static void ValidatePlants(Data data, Func<int, int, IList<IslandFoliage.Plant>> plants, byte[] packedPlants)
        {
            // Хеш исходного файла не зависит от округления чисел с плавающей точкой в среде исполнения.
            Require(data != null && plants != null && packedPlants != null && Equal(data.plantHash, Hash(packedPlants)), "Сетки относятся к другим растениям.");
            for (int z = 0; z < FarZ; z++)
                for (int x = 0; x < FarX; x++)
                {
                    var ranges = data.far[x + z * FarX].ranges;
                    var seen = new HashSet<long>();
                    for (int i = 0; i < ranges.Length; i++)
                    {
                        var r = ranges[i]; int tx = r.tile % IslandFoliage.TilesX, tz = r.tile / IslandFoliage.TilesX;
                        Require(tx / (FarTile / (int)IslandFoliage.Tile) == x && tz / (FarTile / (int)IslandFoliage.Tile) == z &&
                            seen.Add(((long)r.tile << 32) | (uint)r.plant), "Неверная или повторная ссылка на растение.");
                        var list = plants(tx, tz);
                        Require(r.plant >= 0 && r.plant < list.Count, "Ссылка на отсутствующее растение.");
                        var p = list[r.plant]; r.x = p.x; r.z = p.z; ranges[i] = r;
                    }
                }
            data.bound = true;
        }

        static void WriteMesh(BinaryWriter w, MeshData mesh)
        {
            int nv = mesh.vertices.Length, ni = mesh.indices.Length;
            Require(mesh.normals.Length == nv && mesh.colors.Length == nv, "Неверные атрибуты сетки.");
            using var rawStream = new MemoryStream();
            using (var raw = new BinaryWriter(rawStream, System.Text.Encoding.UTF8, true))
            {
                for (int i = 0; i < nv; i++)
                {
                    WriteVector(raw, mesh.vertices[i]); WriteVector(raw, mesh.normals[i]);
                    var c = mesh.colors[i]; raw.Write(c.r); raw.Write(c.g); raw.Write(c.b); raw.Write(c.a);
                }
                foreach (int index in mesh.indices) raw.Write(index);
            }
            byte[] bytes = rawStream.ToArray(), packed = Array.Empty<byte>();
            if (bytes.Length > 0)
            {
                using var output = new MemoryStream();
                using (var zip = new DeflateStream(output, System.IO.Compression.CompressionLevel.Optimal, true)) zip.Write(bytes, 0, bytes.Length);
                packed = output.ToArray();
            }
            w.Write(nv); w.Write(ni); w.Write(bytes.Length); w.Write(packed.Length); w.Write(Hash(bytes)); w.Write(packed);
        }

        static MeshData ReadMesh(BinaryReader r, ref long rawTotal)
        {
            int nv = r.ReadInt32(), ni = r.ReadInt32(), rawSize = r.ReadInt32(), packedSize = r.ReadInt32();
            Require(nv >= 0 && nv <= 1000000 && ni >= 0 && ni <= 6000000 && ni % 3 == 0 &&
                ((nv == 0) == (ni == 0)) && rawSize == (long)nv * 28 + (long)ni * 4 &&
                ((rawSize == 0 && packedSize == 0) || (rawSize > 0 && packedSize > 0)) &&
                packedSize <= r.BaseStream.Length - r.BaseStream.Position - 32, "Неверный заголовок сетки растений.");
            rawTotal += rawSize;
            Require(rawTotal <= 256L * 1024 * 1024, "Суммарный размер сеток растений превышает предел.");
            byte[] expected = r.ReadBytes(32), packed = r.ReadBytes(packedSize), raw = new byte[rawSize];
            if (rawSize > 0)
            {
                using var input = new MemoryStream(packed, false);
                using var zip = new DeflateStream(input, CompressionMode.Decompress);
                int n = 0;
                while (n < raw.Length) { int got = zip.Read(raw, n, raw.Length - n); if (got == 0) break; n += got; }
                Require(n == raw.Length && zip.ReadByte() == -1, "Неверная длина распакованной сетки растений.");
            }
            Require(Equal(expected, Hash(raw)), "Контрольная сумма сетки растений не совпала.");
            var mesh = new MeshData { vertices = new Vector3[nv], normals = new Vector3[nv], colors = new Color32[nv], indices = new int[ni] };
            using var data = new BinaryReader(new MemoryStream(raw, false));
            for (int i = 0; i < nv; i++)
            {
                mesh.vertices[i] = ReadVector(data); mesh.normals[i] = ReadVector(data);
                mesh.colors[i] = new Color32(data.ReadByte(), data.ReadByte(), data.ReadByte(), data.ReadByte());
                Require(Finite(mesh.vertices[i]) && Finite(mesh.normals[i]) && Mathf.Abs(mesh.normals[i].sqrMagnitude - 1f) < 0.002f,
                    "Неверная вершина или нормаль сетки растений.");
            }
            for (int i = 0; i < ni; i++)
            {
                int index = data.ReadInt32(); Require(index >= 0 && index < nv, "Индекс сетки растений за пределами вершин.");
                mesh.indices[i] = index;
            }
            return mesh;
        }

        /// <summary>Читает и проверяет файл без создания объектов Unity.</summary>
        public static Data Read(byte[] bytes)
        {
            Require(bytes != null && bytes.Length >= 56 && bytes.Length <= 256 * 1024 * 1024, "Неверный размер файла растений.");
            using var r = new BinaryReader(new MemoryStream(bytes, false));
            Require(r.ReadUInt32() == Magic && r.ReadUInt16() == Version && r.ReadUInt16() == 0 &&
                r.ReadInt32() == KindCount && r.ReadInt32() == PrototypeCount && r.ReadInt32() == FarX && r.ReadInt32() == FarZ,
                "Несовместимый формат сеток растений.");
            var result = new Data { plantHash = r.ReadBytes(32), far = new TileData[FarX * FarZ] };
            long rawTotal = 0;
            for (int k = 0; k < KindCount; k++)
            {
                result.prototypes[k] = new MeshData[Variants[k]];
                for (int v = 0; v < Variants[k]; v++)
                {
                    Require(r.ReadInt32() == k && r.ReadInt32() == v, "Неверный номер заготовки растения.");
                    var mesh = ReadMesh(r, ref rawTotal); Require(mesh.vertices.Length > 0, "Пустая заготовка растения.");
                    result.prototypes[k][v] = mesh;
                }
            }
            for (int z = 0; z < FarZ; z++)
                for (int x = 0; x < FarX; x++)
                {
                    Require(r.ReadInt32() == x && r.ReadInt32() == z, "Неверный номер дальней плитки.");
                    var mesh = ReadMesh(r, ref rawTotal);
                    int count = r.ReadInt32();
                    Require(count >= 0 && count <= mesh.vertices.Length / 4, "Неверное число диапазонов растений.");
                    var ranges = new Range[count]; int nv = 0, ni = 0;
                    for (int i = 0; i < count; i++)
                    {
                        var range = new Range { tile = r.ReadInt32(), plant = r.ReadInt32(), vertices = r.ReadInt32(), indices = r.ReadInt32() };
                        Require(range.tile >= 0 && range.tile < IslandFoliage.TilesX * IslandFoliage.TilesZ && range.plant >= 0 &&
                            range.vertices > 0 && range.indices > 0 && range.indices % 3 == 0 &&
                            range.vertices <= mesh.vertices.Length - nv && range.indices <= mesh.indices.Length - ni,
                            "Неверный диапазон дальней сетки.");
                        for (int j = 0; j < range.indices; j++)
                            Require(mesh.indices[ni + j] >= nv && mesh.indices[ni + j] < nv + range.vertices,
                                "Треугольник выходит за диапазон растения.");
                        nv += range.vertices; ni += range.indices; ranges[i] = range;
                    }
                    Require(nv == mesh.vertices.Length && ni == mesh.indices.Length, "Диапазоны растений не покрывают сетку.");
                    result.far[x + z * FarX] = new TileData { mesh = mesh, ranges = ranges };
                }
            Require(r.BaseStream.Position == r.BaseStream.Length, "Лишние данные после сеток растений.");
            return result;
        }

        public static void Validate(byte[] bytes) => Read(bytes);

        /// <summary>Запекает исходные рецепты и дальние сетки по декодированным растениям карты.</summary>
        public static void Capture(Stream output, Func<int, int, IList<IslandFoliage.Plant>> plants, byte[] packedPlants, Action<string> log)
        {
            if (plants == null || packedPlants == null) throw new ArgumentNullException();
            byte[] hash = Hash(packedPlants);
            var host = new GameObject("Запекание растительности") { hideFlags = HideFlags.HideAndDontSave };
            host.SetActive(false);
            Mesh[][] prototypes = null;
            try
            {
                var owner = host.AddComponent<IslandFoliage>();
                prototypes = owner.CapturePrototypeMeshes();
                using var w = new BinaryWriter(output, System.Text.Encoding.UTF8, true);
                w.Write(Magic); w.Write(Version); w.Write((ushort)0); w.Write(KindCount); w.Write(PrototypeCount);
                w.Write(FarX); w.Write(FarZ); w.Write(hash);
                for (int k = 0; k < KindCount; k++)
                    for (int v = 0; v < Variants[k]; v++)
                    {
                        w.Write(k); w.Write(v); WriteMesh(w, MeshData.FromMesh(prototypes[k][v]));
                    }
                for (int z = 0; z < FarZ; z++)
                    for (int x = 0; x < FarX; x++)
                    {
                        var mesh = IslandFoliage.CaptureFarTile(x, z, plants, out var ranges);
                        w.Write(x); w.Write(z); WriteMesh(w, mesh); w.Write(ranges.Length);
                        foreach (var range in ranges)
                        { w.Write(range.tile); w.Write(range.plant); w.Write(range.vertices); w.Write(range.indices); }
                    }
                w.Flush();
                log?.Invoke($"КАРТА МИРА сетки растений: {PrototypeCount} заготовки, {FarX * FarZ} дальних плиток.");
            }
            finally
            {
                if (prototypes != null)
                    foreach (var array in prototypes) if (array != null)
                        foreach (var mesh in array) IslandFoliage.DestroyTemporary(mesh);
                IslandFoliage.DestroyTemporary(host);
            }
        }
    }
}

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
        const ushort GeometryVersion = 1;
        const byte VoxelColor = 1;
        internal const string BakedHouse = "BakedHouse";

        static Geometry geometry;

        internal static (Vox vox, Vector3 pos, float yaw, int depth, bool shadows, int arrayBytes) ReadHousePart(int index)
        {
            Part part = geometry.parts[index];
            return (part.Decode(geometry.bytes, true), part.pos, part.yaw, part.flags >> 1,
                (part.flags & 1) != 0, part.RawSize + part.Cells * 5);
        }

        sealed class Geometry
        {
            public byte[] bytes;
            public Part[] parts;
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
            Require(reader.ReadUInt32() == GeometryMagic && reader.ReadUInt16() == GeometryVersion &&
                reader.ReadUInt16() == 0, "Неизвестный формат запечённых вокселей.");
            int count = reader.ReadInt32();
            int expected = 0;
            foreach (var site in manifest.sites)
                foreach (var obj in site.objs)
                    if (obj.k == BakedHouse)
                    {
                        Require(obj.i[0] == expected && obj.i[1] >= 1 && obj.i[1] <= 2,
                            "Неверная ссылка дома на запечённые модели.");
                        expected += obj.i[1];
                    }
            Require(count == expected && count <= (bytes.Length - 12) / 52,
                "Число моделей не совпадает с манифестом.");
            var parts = new Part[count];
            for (int i = 0; i < count; i++)
            {
                var part = ReadPart(reader);
                part.Decode(bytes, false);
                input.Position += part.packedSize;
                parts[i] = part;
            }
            Require(input.Position == input.Length, "Лишние данные после запечённых моделей.");
            return new Geometry { bytes = bytes, parts = parts };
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
        /// <summary>Однократный переход с формата 4 с сохранением всех остальных слоёв исходной карты.</summary>
        public static string UpgradeHouseGeometry(string root)
        {
            string previous = ActiveGeneration(root);
            string source = Path.Combine(root, Generations, previous);
            var old = ReadMap(source, previous, 4);
            return Publish(root, writer =>
            {
                foreach (string file in new[] { "height.bin", "zone.bin", "ground.bin", "plants.bin",
                    "build.bin", "town.foxtown", "town_items.json" })
                    writer.Write(file, output =>
                    {
                        using var input = File.OpenRead(Path.Combine(source, file));
                        input.CopyTo(output);
                    });
                BakeHouseGeometry(writer, old.manifest, old.heights, message => Debug.Log(message));
                old.manifest.version = Version;
                old.manifest.sha256.geometry = Sha256(File.ReadAllBytes(Path.Combine(writer.DirectoryPath, GeometryFile)));
                writer.Write("world.json", JsonUtility.ToJson(old.manifest));
            });
        }
#endif

        static void BakeHouseGeometry(GenerationWriter writer, WorldJson manifest, short[] heights, Action<string> log)
        {
            var watch = Stopwatch.StartNew();
            long recipeTicks = 0, verifyTicks = 0, cells = 0, filled = 0, glowing = 0, directBytes = 0;
            int houses = 0, parts = 0;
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
                        if (obj.k == "House") Capture(site, obj);
                output.Flush();
                stream.Position = 8;
                output.Write(parts);

                void Capture(int site, ObjRec obj)
                {
                    var models = new List<(Vox vox, Vector3 pos, float yaw)>(2);
                    long start = watch.ElapsedTicks;
                    Landmarks.CaptureHouse(obj, height, (vox, pos, yaw) => models.Add((vox, pos, yaw)));
                    recipeTicks += watch.ElapsedTicks - start;
                    Require(models.Count >= 1 && models.Count <= 2, "Рецепт дома должен дать одну или две модели.");
                    obj.k = BakedHouse;
                    obj.f = Array.Empty<float>();
                    obj.i = new[] { parts, models.Count };
                    int depth = Landmarks.DepthSlot(manifest.sites[site].kind, site);
                    foreach (var model in models)
                    {
                        var stats = WritePart(output, model.vox, model.pos, model.yaw, depth, true, out long checkedTicks);
                        cells += stats.cells;
                        filled += stats.filled;
                        glowing += stats.glowing;
                        directBytes += stats.directBytes;
                        verifyTicks += checkedTicks;
                        parts++;
                    }
                    houses++;
                }
            });
            double ms = 1000.0 / Stopwatch.Frequency;
            long bytes = new FileInfo(Path.Combine(writer.DirectoryPath, GeometryFile)).Length;
            log($"ВОКСЕЛИ запечено: домов {houses}, частей {parts}, клеток {cells}, занято {filled}, свечение {glowing}, " +
                $"слой {bytes} Б, только прямые RGBA {directBytes + 12} Б, рецепты {recipeTicks * ms:0.0} мс, " +
                $"точная сверка {verifyTicks * ms:0.0} мс, всего {watch.ElapsedMilliseconds} мс.");
        }

        static (int cells, int filled, int glowing, int directBytes) WritePart(BinaryWriter output, Vox vox,
            Vector3 pos, float yaw, int depth, bool shadows, out long checkedTicks)
        {
            var (nx, ny, nz) = vox.BakedSize;
            int cells = nx * ny * nz, filled = 0, glowing = 0;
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
                if (c.a < 255) glowing++;
            }
            rgba.Flush();
            byte[] raw = direct.ToArray();
            Buffer.BlockCopy(mask, 0, raw, 0, mask.Length);
            byte[] packed = Deflate(raw);
            int directBytes = packed.Length, palette = 0;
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

            using var record = new MemoryStream(52 + packed.Length);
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
            return (cells, filled, glowing, directBytes + 52);
        }
    }
}

using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace FoxLife
{
    public static partial class WorldFile
    {
        public static string TownBakeOutput { get; } = FindTownBakeOutput(Environment.GetCommandLineArgs());
        public static bool TownBakeMode => TownBakeOutput != null;
        static string FindTownBakeOutput(string[] args)
        {
            for (int i = 1; i + 1 < args.Length; i++)
                if (args[i] == "-towngeom-bake" && !string.IsNullOrWhiteSpace(args[i + 1]) && !args[i + 1].StartsWith("-"))
                    return args[i + 1];
            return null;
        }
        public static TownScene.Data TownData { get; private set; }
        public static Voxelizer.BakedGrid[] TownGrids { get; private set; }

        internal static void WriteTownScene(GenerationWriter writer, Game game)
        {
            var w = new TownScene.Writer();
            game.house.CaptureTown(w, game.furniture);
            TownScene.Validate(w.data, w.grids.ToArray());
            byte[] json = Encoding.UTF8.GetBytes(JsonUtility.ToJson(w.data));
            byte[] packed = Deflate(json);
            writer.Write(TownScene.FileName, stream =>
            {
                using var output = new BinaryWriter(stream, Encoding.UTF8, true);
                output.Write(0x314E5354); output.Write(json.Length); output.Write(packed.Length); output.Write(packed);
                output.Write(w.grids.Count);
                foreach (var grid in w.grids) output.Write(WriteBakedGrid(grid));
            });
            Debug.Log($"FoxLife: геометрия долины — {w.data.edges.Count} рёбер, {w.data.roofs.Count} крыш, " +
                $"{w.data.furniture.Count} предметов, {w.grids.Count} сеток.");
        }

        static TownScene.Data ReadTownScene(byte[] bytes, out Voxelizer.BakedGrid[] grids)
        {
            return TownScene.Read(bytes, ReadBakedGrid, (b, n) => InflateExact(b, n), out grids);
        }

        public static string ValidateTownMigrationActive(string root)
        {
            string id = ActiveGeneration(root);
            var m = ReadMap(Path.Combine(root, Generations, id), id, true);
            if (m.manifest.version != 16 && m.manifest.version != Version) throw new InvalidDataException("Для сборки миграции нужна карта 16 или 17.");
            return id;
        }

        public static string PublishTownScene(Game game)
        {
            if (!TownBakeMode) throw new InvalidOperationException("Нужен режим -towngeom-bake.");
            string sourceRoot = Dir;
            string sourceId = ActiveGeneration(sourceRoot);
            string source = Path.Combine(sourceRoot, Generations, sourceId);
            var old = ReadMap(source, sourceId, true);
            if (old.manifest.version < 16) throw new InvalidDataException("Для переноса нужна карта версии 16 или 17.");
            return Publish(TownBakeOutput, writer =>
            {
                foreach (string file in new[] { "height.bin", "zone.bin", "ground.bin", "plants.bin", "build.bin",
                    GeometryFile, FoliageFile, "town.foxtown", "town_items.json" })
                    writer.Write(file, output => { using var input = File.OpenRead(Path.Combine(source, file)); input.CopyTo(output); });
                WriteTownScene(writer, game);
                old.manifest.version = Version;
                old.manifest.sha256.townGeometry = Sha256(File.ReadAllBytes(Path.Combine(writer.DirectoryPath, TownScene.FileName)));
                writer.Write("world.json", JsonUtility.ToJson(old.manifest));
            });
        }
    }
}

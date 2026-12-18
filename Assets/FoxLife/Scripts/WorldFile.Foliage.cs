using System;
using System.IO;

namespace FoxLife
{
    public static partial class WorldFile
    {
        public const string FoliageFile = "foliage.bin";
        const int FoliageVersion = 16;

        static FoliageGeometry.Data foliage;

        /// <summary>Проверенные сетки заготовок и дальних плиток леса текущей карты.</summary>
        public static FoliageGeometry.Data Foliage =>
            foliage ?? throw new InvalidOperationException("Сетки растений карты не загружены.");

        static void WriteFoliage(GenerationWriter writer, IslandFoliage.Plant[][] plants, byte[] packedPlants, Action<string> log)
        {
            Require(plants != null && plants.Length == IslandFoliage.TilesX * IslandFoliage.TilesZ,
                "Неверное число плиток растений для запекания.");
            writer.Write(FoliageFile, output => FoliageGeometry.Capture(output,
                (x, z) => plants[x + z * IslandFoliage.TilesX], packedPlants, log));
        }
    }
}

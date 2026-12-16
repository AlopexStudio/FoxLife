using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace FoxLife
{
    public static partial class WorldFile
    {
        // Выборка по размеру из действующей карты. Экспорт выполняется после замеров.
        internal static void ExportBenchReference(string path)
        {
            var parts = new List<(int id, int cells)>();
            var grids = new List<(int id, int cells)>();
            for (int i = 0; i < geometry.parts.Length; i++)
                if (geometry.parts[i].filled > 0 && geometry.parts[i].Cells <= 500000) parts.Add((i, geometry.parts[i].Cells));
            for (int i = 0; i < geometry.grids.Length; i++)
                if (geometry.grids[i].cells.Length <= 500000) grids.Add((i, geometry.grids[i].cells.Length));
            using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
            foreach (int id in Select(parts))
            {
                var vox = geometry.parts[id].Decode(geometry.bytes, true);
                var dim = vox.BakedSize;
                Write("voxel-part", id, dim.x, dim.y, dim.z, vox.s, vox.Min, 4, i =>
                {
                    bool on = vox.BakedCell(i, out Color32 c);
                    return (on, new byte[] { c.r, c.g, c.b, c.a });
                });
            }
            foreach (int id in Select(grids))
            {
                var g = geometry.grids[id];
                Write("editable-grid", id, g.nx, g.ny, g.nz, g.size, g.origin, 1,
                    i => (g.cells[i] != 0, new byte[] { g.cells[i] }));
            }

            void Write(string source, int id, int nx, int ny, int nz, float size, Vector3 origin, int width,
                Func<int, (bool on, byte[] value)> cell)
            {
                int n = checked(nx * ny * nz), filled = 0;
                var mask = new byte[(n + 7) / 8];
                using var values = new MemoryStream();
                for (int i = 0; i < n; i++)
                {
                    var c = cell(i); if (!c.on) continue;
                    mask[i >> 3] |= (byte)(1 << (i & 7)); filled++;
                    values.Write(c.value, 0, width);
                }
                byte[] raw = values.ToArray(), combined = new byte[mask.Length + raw.Length];
                Buffer.BlockCopy(mask, 0, combined, 0, mask.Length); Buffer.BlockCopy(raw, 0, combined, mask.Length, raw.Length);
                writer.WriteLine(BenchJson.Encode(new Dictionary<string, object>
                {
                    ["schema"] = 1, ["generation"] = ActiveGeneration(Dir), ["source"] = source, ["id"] = id,
                    ["dimensions"] = new[] { nx, ny, nz }, ["voxelSize"] = size,
                    ["origin"] = new[] { origin.x, origin.y, origin.z }, ["filled"] = filled, ["valueBytes"] = width,
                    ["maskBase64"] = Convert.ToBase64String(mask), ["valuesBase64"] = Convert.ToBase64String(raw),
                    ["sha256"] = Sha256(combined)
                }));
            }
        }

        static IEnumerable<int> Select(List<(int id, int cells)> candidates)
        {
            candidates.Sort((a, b) => { int c = a.cells.CompareTo(b.cells); return c != 0 ? c : a.id.CompareTo(b.id); });
            int count = Math.Min(16, candidates.Count);
            for (int i = 0; i < count; i++) yield return candidates[count == 1 ? 0 : i * (candidates.Count - 1) / (count - 1)].id;
        }
    }
}

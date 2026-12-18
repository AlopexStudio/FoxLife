using System.Collections;
using UnityEngine;

namespace FoxLife
{
    public partial class AutoShots
    {
        // Порядок соответствует видам IslandFoliage.Kind и числу заготовок каждого вида.
        static readonly int[] FoliageVariants = { 3, 2, 2, 2, 2, 2, 2, 2, 6, 3, 2, 2, 2 };

        static bool FiniteFoliageBounds(Bounds b)
        {
            var c = b.center; var s = b.size;
            return float.IsFinite(c.x) && float.IsFinite(c.y) && float.IsFinite(c.z) &&
                float.IsFinite(s.x) && float.IsFinite(s.y) && float.IsFinite(s.z) &&
                s.x > 0 && s.y > 0 && s.z > 0;
        }

        static bool ValidFoliageMesh(Mesh mesh) => mesh != null && mesh.vertexCount > 0 &&
            mesh.subMeshCount == 1 && mesh.GetIndexCount(0) > 0 && mesh.GetIndexCount(0) % 3 == 0 &&
            FiniteFoliageBounds(mesh.bounds);

        static bool ValidFoliageOwners(Mesh mesh, FoliageGeometry.Range[] ranges, bool[] visible)
        {
            if (!ValidFoliageMesh(mesh)) return false;
            var owners = mesh.uv2;
            var triangles = mesh.triangles;
            if (owners.Length != mesh.vertexCount) return false;
            int v = 0, t = 0;
            for (int i = 0; i < ranges.Length; i++)
            {
                if (visible != null && !visible[i]) continue;
                var range = ranges[i];
                var center = new Vector2(Island.X0 + (range.tile % IslandFoliage.TilesX + 0.5f) * IslandFoliage.Tile,
                    Island.Z0 + (range.tile / IslandFoliage.TilesX + 0.5f) * IslandFoliage.Tile);
                if (v + range.vertices > owners.Length || t + range.indices > triangles.Length) return false;
                for (int j = 0; j < range.vertices; j++)
                {
                    var owner = owners[v + j];
                    if (!float.IsFinite(owner.x) || !float.IsFinite(owner.y) || (owner - center).sqrMagnitude > 0.0001f) return false;
                }
                for (int j = 0; j < range.indices; j++)
                    if (triangles[t + j] < v || triangles[t + j] >= v + range.vertices) return false;
                v += range.vertices; t += range.indices;
            }
            return v == owners.Length && t == triangles.Length;
        }

        void CheckFarFoliageFilter()
        {
            var data = WorldFile.Foliage;
            bool ok = false;
            for (int z = 0; z < FoliageGeometry.FarZ && !ok; z++)
                for (int x = 0; x < FoliageGeometry.FarX && !ok; x++)
                {
                    var tile = data.far[x + z * FoliageGeometry.FarX];
                    if (tile.ranges.Length < 2) continue;
                    float hideX = tile.ranges[0].x, hideZ = tile.ranges[0].z;
                    var all = data.Visibility(x, z, (px, pz) => true);
                    var mixed = data.Visibility(x, z, (px, pz) => px != hideX || pz != hideZ);
                    var none = data.Visibility(x, z, (px, pz) => false);
                    if (mixed == null || none == null || mixed.Length != tile.ranges.Length || none.Length != mixed.Length) continue;
                    int nv = 0, ni = 0, visibleCount = 0, empty = 0;
                    for (int i = 0; i < mixed.Length; i++)
                    {
                        if (mixed[i]) { visibleCount++; nv += tile.ranges[i].vertices; ni += tile.ranges[i].indices; }
                        if (none[i]) empty++;
                    }
                    Mesh filtered = null, hidden = null, restored = null;
                    try
                    {
                        filtered = data.CreateFar(x, z, mixed, true);
                        hidden = data.CreateFar(x, z, none);
                        restored = data.CreateFar(x, z, all, true);
                        ok = all == null && empty == 0 && visibleCount > 0 && visibleCount < mixed.Length && hidden == null &&
                            ValidFoliageMesh(filtered) && filtered.vertexCount == nv && filtered.GetIndexCount(0) == ni &&
                            ValidFoliageMesh(restored) && restored.vertexCount == tile.mesh.vertices.Length &&
                            restored.GetIndexCount(0) == tile.mesh.indices.Length &&
                            ValidFoliageOwners(filtered, tile.ranges, mixed) && ValidFoliageOwners(restored, tile.ranges, null);
                    }
                    finally
                    {
                        if (filtered != null) Destroy(filtered);
                        if (hidden != null) Destroy(hidden);
                        if (restored != null) Destroy(restored);
                    }
                }
            Expect("foliage.far-filter", ok,
                "Фильтрация отдельных растений, скрытие всей плитки и восстановление полной сетки.");
        }

        IEnumerator CheckBakedFoliage(Game g)
        {
            var foliage = g?.house?.terrain?.foliage;
            bool prototypes = WorldFile.Loaded && foliage != null;
            int count = 0;
            if (prototypes)
                for (int kind = 0; kind < FoliageVariants.Length; kind++)
                    for (int variant = 0; variant < FoliageVariants[kind]; variant++)
                    {
                        var mesh = foliage.BenchPrototype(kind, variant);
                        if (ValidFoliageMesh(mesh) && mesh == foliage.BenchPrototype(kind, variant)) count++;
                    }
            Expect("foliage.prototypes", prototypes && count == 32,
                $"Запечённые заготовки растений имеют сетки и переиспользуются, {count}/32.");

            float deadline = Time.realtimeSinceStartup + 60f;
            while (foliage != null && !foliage.BenchFarComplete && Time.realtimeSinceStartup < deadline)
                yield return null;
            int farCount = 0, invalidFar = 0;
            if (foliage != null && foliage.BenchFarComplete)
                for (int z = 0; z < Mathf.CeilToInt(Island.H / 256f); z++)
                    for (int x = 0; x < Mathf.CeilToInt(Island.W / 256f); x++)
                    {
                        var mesh = foliage.BenchFarTile(x, z);
                        if (mesh == null) continue; // Пустая плитка не содержит сетку.
                        if (ValidFoliageMesh(mesh)) farCount++;
                        else invalidFar++;
                    }
            Expect("foliage.far-tiles", foliage != null && foliage.BenchFarComplete && farCount > 1 && invalidFar == 0,
                $"Дальние плитки готовы, корректных сеток {farCount}, повреждённых {invalidFar}.");
            if (WorldFile.Loaded) CheckFarFoliageFilter();
            else Skip("foliage.far-filter", "Карта мира не загружена.");

            deadline = Time.realtimeSinceStartup + 15f;
            bool near = false;
            while (foliage != null && !near && Time.realtimeSinceStartup < deadline)
            {
                for (int z = 0; z < IslandFoliage.TilesZ && !near; z++)
                    for (int x = 0; x < IslandFoliage.TilesX && !near; x++)
                    {
                        if (!foliage.BenchTileActive(x, z)) continue;
                        foreach (var plant in WorldFile.PlantsIn(x, z))
                            if (foliage.BenchPlantBounds(plant, x, z, out var bounds) && FiniteFoliageBounds(bounds))
                            { near = true; break; }
                    }
                if (!near) yield return null;
            }
            Expect("foliage.near-tile", near, "Ближняя плитка построена из сохранённых растений с корректными границами.");
            Expect("foliage.no-capture", IslandFoliage.BenchPrototypeCaptures == 0,
                $"При загрузке и построении плиток генератор заготовок вызван {IslandFoliage.BenchPrototypeCaptures} раз.");
        }
    }
}

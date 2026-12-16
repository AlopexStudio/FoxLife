using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    // Проверка двух путей представления в живой сцене после завершения замеров.
    internal sealed class BenchOverlap
    {
        static readonly Dictionary<Vector2, Styleable> decor = new Dictionary<Vector2, Styleable>();
        internal static void Register(int kind, float x, float z, Styleable item)
        {
            if (BenchProbe.Enabled && (kind == 2 || kind == 3) && item != null) decor[new Vector2(x, z)] = item;
        }

        sealed class Pair
        {
            internal int decorIndex, tileX = -1, tileZ = -1, plantIndex = -1, kind;
            internal float x, z;
            internal double? distance;
            internal IslandFoliage.Plant plant;
            internal bool decorActive, tileActive;
            internal bool? boundsIntersect;
        }
        readonly List<Pair> pairs = new List<Pair>();

        internal IEnumerator Run(Game game, Action<Vector2> move)
        {
            var records = WorldFile.Data.valleyDecor;
            for (int i = 0; i < records.Count; i++)
            {
                var d = records[i];
                if (d.k != 2 && d.k != 3) continue;
                var pair = new Pair { decorIndex = i, kind = d.k, x = d.x, z = d.z };
                byte kind = d.k == 2 ? IslandFoliage.KindRock : IslandFoliage.KindBush;
                float best = float.PositiveInfinity;
                // Ищем соседей во всех плитках, включая границы плиток.
                for (int tz = 0; tz < IslandFoliage.TilesZ; tz++)
                    for (int tx = 0; tx < IslandFoliage.TilesX; tx++)
                    {
                        var plants = WorldFile.PlantsIn(tx, tz);
                        for (int j = 0; j < plants.Length; j++)
                        {
                            var p = plants[j]; if (p.kind != kind) continue;
                            float dist = (new Vector2(p.x - d.x, p.z - d.z)).sqrMagnitude;
                            if (dist >= best) continue;
                            best = dist; pair.tileX = tx; pair.tileZ = tz; pair.plantIndex = j; pair.plant = p;
                        }
                    }
                if (!float.IsInfinity(best)) pair.distance = Math.Sqrt(best);
                pairs.Add(pair);
            }
            var foliage = game.house.terrain.GetComponent<IslandFoliage>();
            var visited = new HashSet<Vector2Int>();
            foreach (var pair in pairs)
            {
                if (!pair.distance.HasValue || pair.distance > 0.5 || foliage == null) continue;
                var tile = new Vector2Int(pair.tileX, pair.tileZ);
                if (!visited.Add(tile)) continue;
                move(new Vector2(Island.X0 + (tile.x + 0.5f) * IslandFoliage.Tile,
                    Island.Z0 + (tile.y + 0.5f) * IslandFoliage.Tile));
                yield return null;
                for (int wait = 0; wait < 240 && !foliage.BenchTileActive(tile.x, tile.y); wait++) yield return null;
                foreach (var p in pairs)
                {
                    if (p.tileX != tile.x || p.tileZ != tile.y || !p.distance.HasValue || p.distance > 0.5) continue;
                    Bounds? bounds = DecorBounds(p.x, p.z);
                    p.decorActive = bounds.HasValue;
                    p.tileActive = foliage.BenchPlantBounds(p.plant, tile.x, tile.y, out Bounds plantBounds);
                    if (p.decorActive && p.tileActive) p.boundsIntersect = bounds.Value.Intersects(plantBounds);
                }
            }
        }

        static Bounds? DecorBounds(float x, float z)
        {
            if (!decor.TryGetValue(new Vector2(x, z), out var st) || st == null || !st.gameObject.activeInHierarchy) return null;
            Bounds? result = null;
            foreach (var r in st.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || r.forceRenderingOff) continue;
                if (!result.HasValue) result = r.bounds;
                else { var b = result.Value; b.Encapsulate(r.bounds); result = b; }
            }
            return result;
        }

        internal object Report()
        {
            var rows = new List<object>(); int close = 0, simultaneous = 0, intersect = 0;
            foreach (var p in pairs)
            {
                if (p.distance.HasValue && p.distance <= 0.5) close++;
                if (p.decorActive && p.tileActive) simultaneous++;
                if (p.boundsIntersect == true) intersect++;
                rows.Add(new Dictionary<string, object> { ["decorIndex"] = p.decorIndex, ["kind"] = p.kind == 2 ? "rock" : "bush",
                    ["x"] = p.x, ["z"] = p.z, ["nearestDistanceM"] = p.distance, ["tileX"] = p.tileX, ["tileZ"] = p.tileZ,
                    ["plantIndex"] = p.plantIndex, ["decorRendererActive"] = p.decorActive, ["plantTileActive"] = p.tileActive,
                    ["boundsIntersect"] = p.boundsIntersect });
            }
            return new Dictionary<string, object> { ["thresholdM"] = 0.5, ["decorRecords"] = pairs.Count, ["closePairs"] = close,
                ["simultaneouslyActive"] = simultaneous, ["intersectingBounds"] = intersect, ["pairs"] = rows };
        }
    }
}

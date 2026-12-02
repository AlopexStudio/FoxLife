using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Цвета дальнего вида и ручьи. Сами виды земли (подробный, средний, дальний) и как они сменяют друг друга —
    /// в VoxelTerrain.Views.cs.
    /// </summary>
    public partial class VoxelTerrain
    {
        const float LodStep = 4f;
        const int LodTile = 64; // клеток упрощённой сетки в одной плитке (256 м)
        Material lodMat;
        GameObject brooks;
        Transform lodRoot;

        static readonly Color SeaShallow = H("#7CC4E4"), SeaDeep = H("#3E86C2");

        /// <summary>Цвет поверхности для дальнего вида: средний цвет вида земли.</summary>
        static Color LodColor(Surf s, float h)
        {
            switch (s)
            {
                case Surf.Snow: return SnowB;
                case Surf.Rock: return RockB;
                case Surf.Sand: return Sand;
                case Surf.Beach: return BeachA;
                case Surf.Forest: return ForestA;
                case Surf.Field: return WheatA;
                case Surf.Sunflower: return Color.Lerp(SunPetal, LavLeaf, 0.35f);
                case Surf.Plowed: return Soil;
                case Surf.Dirt: return DirtA;
                case Surf.Heather: return Color.Lerp(Color.Lerp(HeatherA, HeatherLeaf, 0.45f), GrassB, 0.25f);
                case Surf.Pebble: return Gravel;
                case Surf.Lavender: return Color.Lerp(LavA, LavLeaf, 0.3f);
                case Surf.Blossom: return Color.Lerp(GrassC, Pink, 0.28f);
                case Surf.Glow: return Color.Lerp(Color.Lerp(GlowMossA, GrassA, 0.35f), GlowViolet, 0.12f);
                case Surf.Elder: return ElderA;
                case Surf.Wild: return Color.Lerp(GrassA, WildYellow, 0.15f);
                case Surf.Road: case Surf.Plaza: case Surf.Curb: return RoadA;
                case Surf.Gravel: case Surf.Path: return Gravel;
                default: return Color.Lerp(Color.Lerp(GrassA, GrassC, 0.5f), Color.gray, 0.08f); // как трава вблизи в среднем
            }
        }

        /// <summary>Вид земли в точке для дальнего вида (без дорожек и правок).</summary>
        Surf LodSurf(float x, float z, float h, float slope, bool roads = false)
        {
            if (h < -0.3f) return Surf.Sand;
            if (Island.ValleyWeight(x, z) >= 0.5f)
            {
                if (Town.StreetKind(x, z) == 1) return Surf.Road;
                if (h > Town.SnowPaint) return Surf.Snow;
                if (slope > 2.4f && Town.MountainMask(x, z) > 0.2f) return Surf.Rock;
                if (Town.ForestAmount(x, z) > 0.5f) return Surf.Forest;
                return Surf.Grass;
            }
            var zn = Island.ZoneAt(x, z);
            var surf = IslandSurf(zn, x, z, h, slope, Mathf.PerlinNoise(x * 0.07f, z * 0.07f), Mathf.RoundToInt(x), Mathf.RoundToInt(z), roads);
            // издали зона читается целиком: сады — розовым, Мшистый лес — сиреневым, Старолесье — тёмным
            if (surf == Surf.Grass || surf == Surf.Forest)
            {
                if (zn == Zone.Blossom) return Surf.Blossom;
                if (zn == Zone.Mosslight) return Surf.Glow;
                if (zn == Zone.Elderwood) return Surf.Elder;
            }
            return surf;
        }

        /// <summary>
        /// Ручьи и горная часть реки выше уровня моря: лента воды по дну русла (вокселная вода есть только на уровне моря).
        /// Лента спускается вместе с дном — на крутых местах получаются перекаты.
        /// </summary>
        void BuildBrooks()
        {
            if (waterMat == null) waterMat = new Material(Shader.Find("FoxLife/Water"));
            var v = new List<Vector3>(); var c = new List<Color32>(); var t = new List<int>();
            void Line(Vector2[] line, bool river)
            {
                float total = 0;
                for (int i = 0; i + 1 < line.Length; i++) total += (line[i + 1] - line[i]).magnitude;
                Vector3 prev = Vector3.zero; bool has = false; float lastY = float.MaxValue;
                for (float d = 0; d <= total; d += 1.5f)
                {
                    // точка на ломаной
                    float run = d; int seg = 0;
                    while (seg + 2 < line.Length && run > (line[seg + 1] - line[seg]).magnitude) { run -= (line[seg + 1] - line[seg]).magnitude; seg++; }
                    var a = line[seg]; var ab = line[seg + 1] - a;
                    var cp = a + ab.normalized * Mathf.Min(run, ab.magnitude);
                    // русло сдвинуто шумом (как в Island.StreamP / RiverP): ищем точку мира, которая попадает на ось
                    var q = cp;
                    for (int it = 0; it < 4; it++)
                        q.x = cp.x - (river ? (Mathf.PerlinNoise(q.x * 0.012f, q.y * 0.012f) - 0.5f) * 36f : (Mathf.PerlinNoise(q.x * 0.02f + 5f, q.y * 0.02f) - 0.5f) * 14f);
                    float bed = river ? Island.RiverBed(q.x, q.y) : (Island.StreamBed(q.x, q.y, out float sb) < 99f ? sb : 0f);
                    float h = Height(q.x, q.y);
                    float y = Mathf.Min(MinY + Mathf.Round((bed - MinY) / S) * S, MinY + Mathf.Round((h - MinY) / S) * S) + 0.08f;
                    y = Mathf.Min(y, lastY); // вода не течёт в гору
                    lastY = y;
                    var cur = new Vector3(q.x, y, q.y);
                    if (y < WaterY + 0.1f || Island.LakeDist(q.x, q.y) < 1f) { has = false; continue; }
                    if (has)
                    {
                        var dir = cur - prev; dir.y = 0; dir.Normalize();
                        var side = new Vector3(-dir.z, 0, dir.x) * (river ? Island.RiverHalf(q.y) : 1.4f);
                        int b = v.Count;
                        v.Add(prev - side); v.Add(prev + side); v.Add(cur + side); v.Add(cur - side);
                        float fall = Mathf.Clamp01((prev.y - cur.y) * 1.5f); // перекат — светлее (пена)
                        var col = new Color32((byte)(fall * 200), 60, 0, 255);
                        for (int k = 0; k < 4; k++) c.Add(col);
                        t.Add(b); t.Add(b + 2); t.Add(b + 1); t.Add(b); t.Add(b + 3); t.Add(b + 2); // по часовой сверху
                        // обратная сторона не нужна: смотрим сверху
                    }
                    prev = cur; has = true;
                }
            }
            foreach (var st in Island.Streams) Line(st, false);
            Line(Island.UpperRiver, true);
            if (v.Count == 0) return;
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(v); mesh.SetColors(c); mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var go = brooks = new GameObject("ручьи");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = waterMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }
    }
}

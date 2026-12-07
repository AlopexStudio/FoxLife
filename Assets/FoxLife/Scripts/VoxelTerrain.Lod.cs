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

        /// <summary>Номер столбика карты мира для столбика земли (земля и карта начинаются в одном углу).</summary>
        const int IslandCol0X = 0, IslandCol0Z = 0;

        /// <summary>Вид земли для дальнего вида: из карты мира (столбик в середине клетки), без карты — по правилам.</summary>
        Surf MapLodSurf(float x, float z, float h, float slope)
        {
            if (WorldFile.Loaded && WorldFile.Column(Mathf.FloorToInt((x - MinX) / S), Mathf.FloorToInt((z - MinZ) / S), out _, out byte ms))
            {
                var surf = (Surf)(ms & 31);
                if (surf == Surf.Grass || surf == Surf.Forest)
                {
                    // издали зона читается целиком: сады — розовым, Мшистый лес — сиреневым, Старолесье — тёмным
                    var zn = Island.ZoneAt(x, z);
                    if (zn == Zone.Blossom) return Surf.Blossom;
                    if (zn == Zone.Mosslight) return Surf.Glow;
                    if (zn == Zone.Elderwood) return Surf.Elder;
                }
                return surf;
            }
            return LodSurf(x, z, h, slope);
        }

        /// <summary>Вид земли в точке для дальнего вида (без дорожек и правок) — генератор для запуска без карты.</summary>
        Surf LodSurf(float x, float z, float h, float slope, bool roads = false)
        {
            if (h < -0.3f) return Surf.Sand;
            if (Island.ValleyWeight(x, z) >= 0.5f)
            {
                if (Town.StreetKind(x, z) == 1) return Surf.Road;
                if (h > Town.SnowPaint) return Surf.Snow;
                if (slope > 2.4f && Town.MountainMask(x, z) > 0.2f) return Surf.Rock;
                if (Town.ForestAmount(x, z) > 0.5f) return Surf.Forest;
                return IslandSurf(Zone.Meadow, x, z, h, slope, Mathf.PerlinNoise(x * 0.07f, z * 0.07f), Mathf.RoundToInt(x), Mathf.RoundToInt(z));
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
        /// Реки и ручьи выше уровня моря: лента воды на своём уровне поверх русла (вокселная вода — только на уровне моря).
        /// Уровень вдоль русла только опускается; где он резко падает — перекат с пеной.
        /// </summary>
        void BuildBrooks()
        {
            if (waterMat == null) waterMat = new Material(Shader.Find("FoxLife/Water"));
            var v = new List<Vector3>(); var c = new List<Color32>(); var t = new List<int>();
            void Ribbon(IList<Vector2> p, System.Func<int, float> surf, System.Func<int, float> half)
            {
                for (int i = 0; i + 1 < p.Count; i++)
                {
                    float y0 = surf(i), y1 = surf(i + 1);
                    if (y0 < WaterY + 0.08f && y1 < WaterY + 0.08f) continue;
                    var a = p[i]; var b = p[i + 1];
                    var dir = (b - a).normalized; var side = new Vector2(-dir.y, dir.x);
                    float h0 = half(i), h1 = half(i + 1);
                    int q = v.Count;
                    v.Add(new Vector3(a.x - side.x * h0, y0, a.y - side.y * h0)); v.Add(new Vector3(a.x + side.x * h0, y0, a.y + side.y * h0));
                    v.Add(new Vector3(b.x + side.x * h1, y1, b.y + side.y * h1)); v.Add(new Vector3(b.x - side.x * h1, y1, b.y - side.y * h1));
                    float fall = Mathf.Clamp01((y0 - y1) * 1.2f); // перекат — светлее (пена)
                    var col = new Color32((byte)(fall * 220), 70, 0, 255);
                    for (int k2 = 0; k2 < 4; k2++) c.Add(col);
                    t.Add(q); t.Add(q + 1); t.Add(q + 2); t.Add(q); t.Add(q + 2); t.Add(q + 3); // по часовой, если смотреть сверху (иначе лента не видна)
                }
            }
            foreach (var w in Island.Waterways)
            {
                var acc = new float[w.p.Length];
                for (int i = 1; i < acc.Length; i++) acc[i] = acc[i - 1] + (w.p[i] - w.p[i - 1]).magnitude;
                var ww = w;
                Ribbon(w.p, i => Mathf.Min(ww.surf[i] - 0.05f, Town.Height(ww.p[i].x, ww.p[i].y) + 0.5f), // не висит над землёй
                       i => ww.HalfAt(acc[i]) + 0.4f);
            }
            // ручей долины в горах — тоже лентой (в низине он вокселной водой)
            var cp = new List<Vector2>(); var cs = new List<float>();
            for (float d = 0; d <= Town.Creek.Length; d += 1.5f) { cp.Add(Town.Creek.PointAt(d)); cs.Add(Town.CreekLevel(d) - 0.25f); }
            Ribbon(cp, i => cs[i], i => Town.Creek.half + 0.3f);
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

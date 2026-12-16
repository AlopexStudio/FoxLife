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
                case Surf.Flag: return FlagA;
                case Surf.Boards: return BoardA;
                case Surf.Petal: return Color.Lerp(PetalA, Pink, 0.2f);
                case Surf.Shell: return ShellA;
                case Surf.Slate: return SlateA;
                case Surf.Mossy: return Color.Lerp(CobA, Moss, 0.3f);
                case Surf.Straw: return Color.Lerp(DirtA, StrawA, 0.3f);
                case Surf.SnowPath: return SnowPathA;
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
        Material brookMat;
        void BuildBrooks()
        {
            using var benchWater = BenchProbe.Measure(BenchStage.WaterView);
            BenchProbe.Hit(WorldSource.Water, WorldStep.Generate);
            BenchProbe.Hit(WorldSource.Water, WorldStep.Represent);
            if (waterMat == null) waterMat = new Material(Shader.Find("FoxLife/Water"));
            var v = new List<Vector3>(); var c = new List<Color32>(); var t = new List<int>();
            // лента — сплошная полоса с общими вершинами (без перекрытий на изгибах — они светились швами),
            // шириной ровно до берега: край ищем от оси наружу, пока земля ниже воды. Над землёй вода не висит.
            float Reach(Vector2 a, Vector2 dir, float y, float max)
            {
                for (float d = 0.25f; d <= max; d += 0.25f)
                {
                    var q = a + dir * d;
                    if (Town.Height(q.x, q.y) > y - 0.03f) return Mathf.Max(0f, d - 0.12f);
                }
                return max;
            }
            void Ribbon(IList<Vector2> p, System.Func<int, float> surf, System.Func<int, float> half, int start = 0)
            {
                int n = p.Count;
                if (n - start < 2) return;
                var vl = new int[n];
                for (int i = start; i < n; i++)
                {
                    float y = surf(i);
                    var tan = (p[Mathf.Min(n - 1, i + 1)] - p[Mathf.Max(0, i - 1)]).normalized;
                    var side = new Vector2(-tan.y, tan.x);
                    float max = half(i) + 1.5f;
                    bool wet = Town.Height(p[i].x, p[i].y) < y - 0.03f;
                    float r = wet ? Reach(p[i], -side, y, max) : 0f, l = wet ? Reach(p[i], side, y, max) : 0f;
                    // пена — только на настоящем перекате (вода падает круче ~30 % на шаге), а не на каждом спуске:
                    // иначе по всей ленте бежали белые полосы. Глубина цвета — настоящая (вода над дном у оси),
                    // как у рек на уровне моря: ручей синий, а не бледная плёнка
                    // водопад: вода падает круче ~45 % (по соседним шагам, чтобы и край ленты был тем же) — белые струи,
                    // бегущие вниз (шейдер, канал b); у подножия — бурлящая пена (канал r), дальше — снова гладь
                    float Drop(int j) { int a = Mathf.Max(start, j - 1), b = Mathf.Min(n - 1, j + 1); float L = 0; for (int k = a; k < b; k++) L += (p[k + 1] - p[k]).magnitude; return L > 0.1f ? (surf(a) - surf(b)) / L : 0f; }
                    float fall = Mathf.Clamp01((Drop(i) - 0.35f) * 2.2f);
                    float foam = 0f;
                    for (int k = i - 1, steps = 0; k >= start && steps < 4; k--, steps++) foam = Mathf.Max(foam, Mathf.Clamp01((Drop(k) - 0.35f) * 2.2f) * (1f - steps * 0.22f));
                    foam = Mathf.Max(0f, foam - fall);
                    float deep = Mathf.Clamp01((y - Town.Height(p[i].x, p[i].y)) / 1.2f);
                    var col = new Color32((byte)(foam * 230), (byte)Mathf.RoundToInt(Mathf.Lerp(0.42f, 0.85f, deep) * 255f), (byte)(fall * 255), 255);
                    vl[i] = v.Count;
                    // альфа — поперёк ленты (0 — у одного берега, 1 — у другого): струи водопада идут вдоль течения
                    col.a = 0; v.Add(new Vector3(p[i].x - side.x * r, y, p[i].y - side.y * r)); c.Add(col);
                    col.a = 255; v.Add(new Vector3(p[i].x + side.x * l, y, p[i].y + side.y * l)); c.Add(col);
                }
                for (int i = start; i + 1 < n; i++)
                {
                    if (surf(i) < WaterY + 0.08f && surf(i + 1) < WaterY + 0.08f) continue; // у моря — вокселная вода
                    int a = vl[i], b = vl[i + 1];
                    if ((v[a] - v[a + 1]).sqrMagnitude < 0.01f && (v[b] - v[b + 1]).sqrMagnitude < 0.01f) continue;
                    t.Add(a); t.Add(a + 1); t.Add(b + 1); t.Add(a); t.Add(b + 1); t.Add(b); // по часовой, если смотреть сверху (иначе лента не видна)
                }
            }
            foreach (var w in Island.Waterways)
            {
                var acc = new float[w.p.Length];
                for (int i = 1; i < acc.Length; i++) acc[i] = acc[i - 1] + (w.p[i] - w.p[i - 1]).magnitude;
                var ww = w;
                // у родника вода — в его каменной чаше (постройка): лента начинается за её краем, а не поверх камней
                int st = 0;
                if (w.spring) while (st + 2 < acc.Length && acc[st] < 2.2f) st++; // от жёлоба-перелива чаши
                Ribbon(w.p, i => ww.surf[i] - 0.05f, i => ww.HalfAt(acc[i]), st);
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
            if (brookMat == null) { brookMat = new Material(waterMat); brookMat.SetFloat("_Ribbon", 1f); } // лента: водопады и пена у подножия
            mr.sharedMaterial = brookMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }
    }
}

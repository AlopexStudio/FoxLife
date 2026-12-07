using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Три вида земли и как они сменяют друг друга без дыр.
    /// <list type="bullet">
    /// <item>Подробная земля — вокселы 0,25 м вокруг камеры (куски 16 м, <see cref="VoxelTerrain"/>).</item>
    /// <item>Средний вид — ступеньки по 1 м с высотой, кратной вокселю (плитки 64 м до <see cref="GfxSettings.Mid"/>):
    ///   издали он выглядит той же воксельной землёй, только крупнее, поэтому смена не бросается в глаза.</item>
    /// <item>Дальний вид — весь остров гранями по 4 м и море до горизонта.</item>
    /// </list>
    /// Маска покрытия (клетки 16 м, текстура <c>_FoxLodMask</c>): r — клетка показана подробной землёй, g — средним
    /// видом, b — настоящими деревьями. Шейдер упрощённого вида вырезает клетку только там, где более подробный вид
    /// уже построен; клетку снимают с маски в тот же кадр, когда удаляют её сетку. Поэтому в каждой клетке всегда
    /// виден ровно один вид — ни пустоты при подгрузке, ни двух видов сразу.
    /// </summary>
    public partial class VoxelTerrain
    {
        // ================= маска покрытия =================

        public const float MaskCell = 16f;
        static Texture2D maskTex;
        static Color32[] maskPx;
        static bool maskDirty;
        static int maskW, maskH;
        static readonly int MaskId = Shader.PropertyToID("_FoxLodMask"), MaskStId = Shader.PropertyToID("_FoxLodMaskST");
        static VoxelTerrain maskOwner; // маска общая: при новой игре старая земля удаляется позже, чем создаётся новая

        void InitMask()
        {
            maskOwner = this;
            maskW = Mathf.CeilToInt(SizeX / MaskCell); maskH = Mathf.CeilToInt(SizeZ / MaskCell);
            if (maskTex != null) Destroy(maskTex);
            maskTex = new Texture2D(maskW, maskH, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "маска видов" };
            maskPx = new Color32[maskW * maskH];
            maskTex.SetPixels32(maskPx); maskTex.Apply(false);
            Shader.SetGlobalTexture(MaskId, maskTex);
            float sx = maskW * MaskCell, sz = maskH * MaskCell;
            Shader.SetGlobalVector(MaskStId, new Vector4(1f / sx, 1f / sz, -MinX / sx, -MinZ / sz));
        }

        /// <summary>Отметить квадрат (x0, z0, размер — кратно 16 м) в канале маски: 0 — подробная земля, 1 — средний вид, 2 — деревья.</summary>
        public static void Mark(int channel, float x0, float z0, float size, bool on)
        {
            if (maskPx == null) return;
            int i0 = Mathf.FloorToInt((x0 - MinX) / MaskCell + 0.01f), k0 = Mathf.FloorToInt((z0 - MinZ) / MaskCell + 0.01f);
            int n = Mathf.Max(1, Mathf.RoundToInt(size / MaskCell));
            byte v = on ? (byte)255 : (byte)0;
            for (int k = k0; k < k0 + n; k++)
                for (int i = i0; i < i0 + n; i++)
                {
                    if (i < 0 || k < 0 || i >= maskW || k >= maskH) continue;
                    var c = maskPx[i + k * maskW];
                    if (channel == 0) c.r = v; else if (channel == 1) c.g = v; else c.b = v;
                    maskPx[i + k * maskW] = c;
                }
            maskDirty = true;
        }

        void LateUpdate()
        {
            if (maskOwner == this && maskDirty && maskTex != null) { maskTex.SetPixels32(maskPx); maskTex.Apply(false); maskDirty = false; }
        }

        void KillMask()
        {
            if (maskOwner != this) return;
            maskOwner = null;
            Shader.SetGlobalVector(MaskStId, Vector4.zero);
            if (maskTex != null) Destroy(maskTex);
            maskTex = null; maskPx = null;
        }

        // ================= средний вид: ступеньки по 1 м =================

        const int MidTile = 64; // метров в плитке (и клеток по 1 м)
        readonly Dictionary<Vector2Int, GameObject> mids = new Dictionary<Vector2Int, GameObject>();
        readonly List<Vector2Int> midWanted = new List<Vector2Int>();
        Material midMat, midWaterMat, farWaterMat, horizonMat;
        System.Collections.IEnumerator midJob;
        public int MidCount => mids.Count;

        float MidDist(Vector2Int t)
        {
            float x0 = MinX + t.x * MidTile, z0 = MinZ + t.y * MidTile;
            float dx = Mathf.Max(x0 - focus.x, 0, focus.x - x0 - MidTile), dz = Mathf.Max(z0 - focus.z, 0, focus.z - z0 - MidTile);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Какие плитки среднего вида нужны (раз в 0,25 с): в круге настройки «Средний вид».</summary>
        void PlanMid()
        {
            float r = GfxSettings.Mid;
            var gone = new List<Vector2Int>();
            foreach (var kv in mids) if (r <= 0f || MidDist(kv.Key) > r + 80f) gone.Add(kv.Key);
            foreach (var k in gone)
            {
                Mark(1, MinX + k.x * MidTile, MinZ + k.y * MidTile, MidTile, false);
                KillMeshes(mids[k]); mids.Remove(k);
            }
            midWanted.Clear();
            if (r <= 0f) return;
            int n0 = Mathf.FloorToInt(SizeX / MidTile), n1 = Mathf.FloorToInt(SizeZ / MidTile);
            int i0 = Mathf.Max(0, Mathf.FloorToInt((focus.x - r - MinX) / MidTile)), i1 = Mathf.Min(n0 - 1, Mathf.FloorToInt((focus.x + r - MinX) / MidTile));
            int k0 = Mathf.Max(0, Mathf.FloorToInt((focus.z - r - MinZ) / MidTile)), k1 = Mathf.Min(n1 - 1, Mathf.FloorToInt((focus.z + r - MinZ) / MidTile));
            for (int i = i0; i <= i1; i++)
                for (int k = k0; k <= k1; k++)
                {
                    var t = new Vector2Int(i, k);
                    if (!mids.ContainsKey(t) && MidDist(t) < r) midWanted.Add(t);
                }
            midWanted.Sort((a, b) => MidDist(a).CompareTo(MidDist(b)));
        }

        /// <summary>Строим средний вид понемногу, пока в кадре остаётся время.</summary>
        void UpdateMid(System.Diagnostics.Stopwatch budget)
        {
            // у среднего вида — свои ~4 мс в кадре, даже когда подробная земля занята: он закрывает всё вокруг
            long until = System.Math.Max(12, budget.ElapsedMilliseconds + 4);
            while (budget.ElapsedMilliseconds < until)
            {
                if (midJob == null)
                {
                    if (midWanted.Count == 0) return;
                    var t = midWanted[0]; midWanted.RemoveAt(0);
                    if (mids.ContainsKey(t)) continue;
                    midJob = BuildMid(t);
                }
                if (!midJob.MoveNext()) midJob = null;
            }
        }

        /// <summary>Верх столбика в метрах: из страницы, если она уже посчитана (там правки игрока и дорожки), иначе по рельефу.</summary>
        float MidTopFrom(float x, float z, float h, out Surf surf, out bool fromPage)
        {
            int i = Mathf.FloorToInt((x - MinX) / S), k = Mathf.FloorToInt((z - MinZ) / S);
            fromPage = false; surf = Surf.Grass;
            if (i >= 0 && k >= 0 && i < NX && k < NZ && pages.TryGetValue((i / Chunk) * 1024 + k / Chunk, out var p) && p.filled)
            {
                fromPage = true;
                surf = (Surf)p.surf[PIdx(i, k)];
                return MinY + p.top[PIdx(i, k)] * S;
            }
            if (WorldFile.Loaded && !Town.LiveAt(x, z) && WorldFile.Column(i - IslandCol0X, k - IslandCol0Z, out int mt, out byte ms))
            {
                fromPage = true; // из карты мира: тот же верх и вид, что у подробной земли
                surf = (Surf)(ms & 31);
                return MinY + mt * S;
            }
            return MinY + Mathf.Round((h - MinY) / S) * S;
        }

        System.Collections.IEnumerator BuildMid(Vector2Int key)
        {
            const int N = MidTile, B = N + 2;
            float x0 = MinX + key.x * MidTile, z0 = MinZ + key.y * MidTile;
            var top = new float[B * B];
            var surf = new Surf[N * N];
            var page = new bool[N * N];
            int work = 0;
            // рельеф по узлам сетки 2 м (от −2 до N+2), между ними — плавно; верх столбика — кратно вокселю
            const int GN = N / 2 + 3;
            var grid = new float[GN * GN];
            for (int gk = 0; gk < GN; gk++)
                for (int gi = 0; gi < GN; gi++)
                {
                    grid[gi + gk * GN] = Height(x0 - 2f + gi * 2f, z0 - 2f + gk * 2f);
                    if (++work % 300 == 0) yield return null;
                }
            for (int kk = -1; kk <= N; kk++)
                for (int ii = -1; ii <= N; ii++)
                {
                    float fx = (ii + 0.5f + 2f) * 0.5f, fz = (kk + 0.5f + 2f) * 0.5f;
                    int gi = Mathf.Min(GN - 2, (int)fx), gk = Mathf.Min(GN - 2, (int)fz); float tx = fx - gi, tz = fz - gk;
                    float hh = Mathf.Lerp(Mathf.Lerp(grid[gi + gk * GN], grid[gi + 1 + gk * GN], tx), Mathf.Lerp(grid[gi + (gk + 1) * GN], grid[gi + 1 + (gk + 1) * GN], tx), tz);
                    float h = MidTopFrom(x0 + ii + 0.5f, z0 + kk + 0.5f, hh, out var s, out bool fp);
                    top[(ii + 1) + (kk + 1) * B] = h;
                    if (ii >= 0 && kk >= 0 && ii < N && kk < N) { surf[ii + kk * N] = s; page[ii + kk * N] = fp; }
                }
            yield return null;
            float T(int ii, int kk) => top[(ii + 1) + (kk + 1) * B];
            // вид земли (дорого — тоже понемногу)
            for (int kk = 0; kk < N; kk++)
                for (int ii = 0; ii < N; ii++)
                {
                    if (page[ii + kk * N]) continue;
                    if ((ii & 1) == 1 || (kk & 1) == 1) { surf[ii + kk * N] = Surf.Grass; continue; }
                    float h = T(ii, kk);
                    float slope = (Mathf.Abs(T(ii + 1, kk) - T(ii - 1, kk)) + Mathf.Abs(T(ii, kk + 1) - T(ii, kk - 1))) * 0.5f;
                    surf[ii + kk * N] = LodSurf(x0 + ii + 0.5f, z0 + kk + 0.5f, h, slope, true); // средний вид — с дорогами и тропинками
                    if (++work % 400 == 0) yield return null;
                }
            for (int kk = 0; kk < N; kk++)
                for (int ii = 0; ii < N; ii++)
                    if (!page[ii + kk * N] && ((ii & 1) == 1 || (kk & 1) == 1)) surf[ii + kk * N] = surf[(ii & ~1) + (kk & ~1) * N];
            // сетка: верх каждой клетки и стенки к низким соседям (на краях клеток маски — с «юбкой» вниз,
            // чтобы на стыке с подробной землёй не было щелей)
            var v = new List<Vector3>(N * N * 6); var nn = new List<Vector3>(N * N * 6); var c = new List<Color32>(N * N * 6); var t = new List<int>(N * N * 9);
            var wv = new List<Vector3>(); var wc = new List<Color32>(); var wt = new List<int>();
            float wy = MinY + WaterTop * S;
            void Quad(Vector3 a, Vector3 b, Vector3 cc, Vector3 d, Vector3 n, Color32 col)
            {
                int i0 = v.Count;
                v.Add(a); v.Add(b); v.Add(cc); v.Add(d);
                nn.Add(n); nn.Add(n); nn.Add(n); nn.Add(n);
                c.Add(col); c.Add(col); c.Add(col); c.Add(col);
                t.Add(i0); t.Add(i0 + 1); t.Add(i0 + 2); t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 3);
            }
            for (int kk = 0; kk < N; kk++)
            {
                for (int ii = 0; ii < N; ii++)
                {
                    float h = T(ii, kk);
                    float x = x0 + ii, z = z0 + kk;
                    int gx = Mathf.RoundToInt(x), gz = Mathf.RoundToInt(z);
                    bool under = h < wy - 0.01f;
                    var s = surf[ii + kk * N];
                    Color baseC;
                    if (under)
                    {
                        float dpt = (wy - h) / S;
                        baseC = Color.Lerp(Hash(gx, 5, gz) > 0.75f ? (Color)Moss : (Color)Sand, new Color(0.25f, 0.42f, 0.42f), Mathf.Clamp01(dpt / 7f));
                    }
                    else baseC = LodColor(s, h);
                    Color topC = Vary(baseC, gx, Mathf.RoundToInt(h * 4f), gz, 0.05f);
                    Quad(new Vector3(x, h, z), new Vector3(x, h, z + 1), new Vector3(x + 1, h, z + 1), new Vector3(x + 1, h, z), Vector3.up, topC);
                    // стенки: +x, −x, +z, −z
                    for (int f = 0; f < 4; f++)
                    {
                        int dx = f == 0 ? 1 : f == 1 ? -1 : 0, dz = f == 2 ? 1 : f == 3 ? -1 : 0;
                        float nh = T(ii + dx, kk + dz);
                        bool edge = dx > 0 ? ((ii + 1) % 16 == 0) : dx < 0 ? (ii % 16 == 0) : dz > 0 ? ((kk + 1) % 16 == 0) : (kk % 16 == 0);
                        float bottom = edge ? Mathf.Min(nh, h) - 1.5f : nh;
                        if (bottom > h - 0.01f) continue;
                        float drop = h - bottom;
                        Color wcol = under ? baseC * 0.85f : drop > 1.1f && !edge ? Color.Lerp(baseC, s == Surf.Snow ? RockB : (Color)RockA, 0.5f) * 0.95f : baseC * 1.04f;
                        wcol.a = 1f;
                        Color32 w32 = Vary(wcol, gx + f, Mathf.RoundToInt(h * 4f), gz, 0.04f);
                        var n = new Vector3(dx, 0, dz);
                        if (dx > 0) Quad(new Vector3(x + 1, h, z), new Vector3(x + 1, h, z + 1), new Vector3(x + 1, bottom, z + 1), new Vector3(x + 1, bottom, z), n, w32);
                        else if (dx < 0) Quad(new Vector3(x, h, z + 1), new Vector3(x, h, z), new Vector3(x, bottom, z), new Vector3(x, bottom, z + 1), n, w32);
                        else if (dz > 0) Quad(new Vector3(x + 1, h, z + 1), new Vector3(x, h, z + 1), new Vector3(x, bottom, z + 1), new Vector3(x + 1, bottom, z + 1), n, w32);
                        else Quad(new Vector3(x, h, z), new Vector3(x + 1, h, z), new Vector3(x + 1, bottom, z), new Vector3(x, bottom, z), n, w32);
                    }
                    if (under)
                    {
                        bool shore = T(ii + 1, kk) >= wy || T(ii - 1, kk) >= wy || T(ii, kk + 1) >= wy || T(ii, kk - 1) >= wy;
                        int b = wv.Count;
                        wv.Add(new Vector3(x, wy, z)); wv.Add(new Vector3(x, wy, z + 1)); wv.Add(new Vector3(x + 1, wy, z + 1)); wv.Add(new Vector3(x + 1, wy, z));
                        var col = new Color32((byte)(shore ? 255 : 0), (byte)(Mathf.Clamp01((wy - h) / S / 6f) * 255), 0, 255);
                        for (int q = 0; q < 4; q++) wc.Add(col);
                        wt.Add(b); wt.Add(b + 1); wt.Add(b + 2); wt.Add(b); wt.Add(b + 2); wt.Add(b + 3);
                    }
                }
                if (kk % 16 == 15) yield return null;
            }
            var go = new GameObject("средний вид");
            go.transform.SetParent(transform, false);
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(v); mesh.SetNormals(nn); mesh.SetColors(c); mesh.SetTriangles(t, 0);
            mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = midMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (wv.Count > 0)
            {
                var wgo = new GameObject("вода");
                wgo.transform.SetParent(go.transform, false);
                var wm = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                wm.SetVertices(wv); wm.SetColors(wc); wm.SetTriangles(wt, 0);
                wm.RecalculateNormals(); wm.RecalculateBounds(); wm.UploadMeshData(true);
                wgo.AddComponent<MeshFilter>().sharedMesh = wm;
                var wr = wgo.AddComponent<MeshRenderer>();
                wr.sharedMaterial = midWaterMat;
                wr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                wr.receiveShadows = false;
            }
            if (mids.TryGetValue(key, out var old)) KillMeshes(old);
            mids[key] = go;
            Mark(1, x0, z0, MidTile, true);
        }

        // ================= дальний вид: весь остров гранями и море до горизонта =================

        System.Collections.IEnumerator BuildLodAsync()
        {
            if (waterMat == null) waterMat = new Material(Shader.Find("FoxLife/Water"));
            InitMask();
            lodMat = new Material(mat); lodMat.SetFloat("_LodClip", 1f);
            midMat = new Material(mat); midMat.SetFloat("_LodClip", 3f);
            midWaterMat = new Material(waterMat); midWaterMat.SetFloat("_LodClip", 3f);
            farWaterMat = new Material(waterMat); farWaterMat.SetFloat("_LodClip", 1f);
            horizonMat = new Material(waterMat); horizonMat.SetFloat("_Horizon", 1f);
            lodRoot = new GameObject("дальний вид").transform;
            lodRoot.SetParent(transform, false);
            int nx = Mathf.RoundToInt(SizeX / LodStep) + 1, nz = Mathf.RoundToInt(SizeZ / LodStep) + 1;
            var hgt = new float[nx, nz];
            for (int i = 0; i < nx; i++)
            {
                for (int k = 0; k < nz; k++) hgt[i, k] = Height(MinX + i * LodStep, MinZ + k * LodStep);
                if (i % 40 == 0) yield return null;
            }
            float wy = MinY + WaterTop * S;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color32>(); var t = new List<int>();
            var wv = new List<Vector3>(); var wc = new List<Color32>(); var wt = new List<int>();
            void Tri(Vector3 a, Vector3 b, Vector3 cc, Color32 col)
            {
                int i0 = v.Count;
                var nrm = Vector3.Cross(b - a, cc - a).normalized;
                v.Add(a); v.Add(b); v.Add(cc);
                n.Add(nrm); n.Add(nrm); n.Add(nrm);
                c.Add(col); c.Add(col); c.Add(col);
                t.Add(i0); t.Add(i0 + 1); t.Add(i0 + 2);
            }
            void WaterRect(float xa, float za, float xb, float zb, bool shore, float depth)
            {
                int b = wv.Count;
                wv.Add(new Vector3(xa, wy, za)); wv.Add(new Vector3(xa, wy, zb)); wv.Add(new Vector3(xb, wy, zb)); wv.Add(new Vector3(xb, wy, za));
                var col = new Color32((byte)(shore ? 255 : 0), (byte)(depth * 255), 0, 255);
                for (int q = 0; q < 4; q++) wc.Add(col);
                wt.Add(b); wt.Add(b + 1); wt.Add(b + 2); wt.Add(b); wt.Add(b + 2); wt.Add(b + 3);
            }
            GameObject Emit(string name, Material m, List<Vector3> vv, List<Vector3> nv, List<Color32> cv, List<int> tv)
            {
                var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.SetVertices(vv); if (nv != null) mesh.SetNormals(nv); mesh.SetColors(cv); mesh.SetTriangles(tv, 0);
                if (nv == null) mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                mesh.UploadMeshData(true);
                var go = new GameObject(name);
                go.transform.SetParent(lodRoot, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = m;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (m != lodMat) mr.receiveShadows = false;
                return go;
            }
            for (int ti = 0; ti < nx - 1; ti += LodTile)
            {
                for (int tk = 0; tk < nz - 1; tk += LodTile)
                {
                    v.Clear(); n.Clear(); c.Clear(); t.Clear(); wv.Clear(); wc.Clear(); wt.Clear();
                    int i1 = Mathf.Min(nx - 1, ti + LodTile), k1 = Mathf.Min(nz - 1, tk + LodTile);
                    for (int k = tk; k < k1; k++)
                    {
                        int runFrom = -1;
                        for (int i = ti; i < i1; i++)
                        {
                            float h00 = hgt[i, k], h10 = hgt[i + 1, k], h01 = hgt[i, k + 1], h11 = hgt[i + 1, k + 1];
                            float x = MinX + i * LodStep, z = MinZ + k * LodStep;
                            float hc = (h00 + h10 + h01 + h11) * 0.25f, lo = Mathf.Min(Mathf.Min(h00, h10), Mathf.Min(h01, h11)), hi = Mathf.Max(Mathf.Max(h00, h10), Mathf.Max(h01, h11));
                            Color col;
                            if (hc < wy - 0.05f)
                            {
                                float dpt = (wy - hc) / S;
                                col = Color.Lerp(Sand, new Color(0.25f, 0.42f, 0.42f), Mathf.Clamp01(dpt / 7f));
                            }
                            else col = LodColor(MapLodSurf(x + LodStep * 0.5f, z + LodStep * 0.5f, hc, (hi - lo) * 0.5f), hc);
                            // грани: у каждой клетки свой чуть другой оттенок — издали земля «зернистая», как вокселы вблизи
                            Color32 c1 = Vary(col, i, 3, k, 0.05f), c2 = Vary(col, i, 4, k, 0.05f);
                            const float sink = 0.3f; // чуть ниже среднего вида: на стыке он перекрывает
                            Vector3 p00 = new Vector3(x, h00 - sink, z), p10 = new Vector3(x + LodStep, h10 - sink, z), p01 = new Vector3(x, h01 - sink, z + LodStep), p11 = new Vector3(x + LodStep, h11 - sink, z + LodStep);
                            Tri(p00, p01, p11, c1); Tri(p00, p11, p10, c2);
                            // вода: глубокие места строкой одним прямоугольником
                            bool wet = lo < wy - 0.02f;
                            bool deep = hi < wy - 1.6f;
                            if (deep) { if (runFrom < 0) runFrom = i; continue; }
                            if (runFrom >= 0) { WaterRect(MinX + runFrom * LodStep, z, x, z + LodStep, false, 1f); runFrom = -1; }
                            if (wet) WaterRect(x, z, x + LodStep, z + LodStep, hi > wy, Mathf.Clamp01((wy - hc) / S / 6f));
                        }
                        if (runFrom >= 0) WaterRect(MinX + runFrom * LodStep, MinZ + k * LodStep, MinX + i1 * LodStep, MinZ + (k + 1) * LodStep, false, 1f);
                    }
                    Emit("дальний вид", lodMat, v, n, c, t);
                    if (wv.Count > 0) Emit("море", farWaterMat, wv, null, wc, wt);
                }
                yield return null;
            }
            BuildBrooks();
            // море до горизонта вокруг острова — той же водой, что у берега; у горизонта тает в дымке
            v.Clear(); c.Clear(); t.Clear();
            var xs = new List<float>(); var zs = new List<float>();
            foreach (var d in new[] { 30000f, 16000f, 8000f, 4000f, 2000f, 1000f, 400f }) { xs.Add(MinX - d); zs.Add(MinZ - d); }
            xs.Add(MinX); xs.Add(MinX + SizeX); zs.Add(MinZ); zs.Add(MinZ + SizeZ);
            foreach (var d in new[] { 400f, 1000f, 2000f, 4000f, 8000f, 16000f, 30000f }) { xs.Add(MinX + SizeX + d); zs.Add(MinZ + SizeZ + d); }
            wv.Clear(); wc.Clear(); wt.Clear();
            for (int i = 0; i + 1 < xs.Count; i++)
                for (int k = 0; k + 1 < zs.Count; k++)
                {
                    if (xs[i] == MinX && zs[k] == MinZ) continue; // сам остров — там своё море
                    WaterRect(xs[i], zs[k], xs[i + 1], zs[k + 1], false, 1f);
                }
            Emit("море до горизонта", horizonMat, wv, null, wc, wt);
        }
    }
}

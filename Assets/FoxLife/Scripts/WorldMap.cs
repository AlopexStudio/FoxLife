using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Карта острова из плана (<see cref="WorldPlan"/>) — без 3D, за десятки секунд (<c>FoxLife.exe -foxmap папка</c>):
    /// <list type="bullet">
    /// <item>map_overview.png — весь остров, 1 пиксель на метр: рельеф с отмывкой и горизонталями, вода, дороги,
    ///   тропинки, рельсы (по земле — сплошные, виадук — с белой каймой, тоннель — пунктиром), станции, мосты, шары,
    ///   постройки, дома с дверями, участки (будущие — оранжевым пунктиром), проблемы — кольцами с номерами.</item>
    /// <item>map_relief.png — только рельеф и вода (подложка интерактивной карты), map_underground.png — подземный слой:
    ///   тоннели с глубиной под землёй, виадуки с высотой над землёй, пещеры.</item>
    /// <item>detail_*.png — крупно, 4 пикселя на метр: поселения и места проблем.</item>
    /// <item>profile_rails_*.png, profile_roads.png — профили: природная земля, земля после путей, высота полотна.</item>
    /// <item>worldplan.json — весь план данными, problems.txt — список проблем.</item>
    /// </list>
    /// </summary>
    public static class WorldMap
    {
        const int GW = Island.W, GH = Island.H;
        static float[] hg;     // высота земли по сетке 1 м
        static byte[] wg;      // 1 — вода
        static byte[] zg;      // зона

        static void EnsureGrid()
        {
            if (hg != null) return;
            hg = new float[GW * GH]; wg = new byte[GW * GH]; zg = new byte[GW * GH];
            for (int k = 0; k < GH; k++)
                for (int i = 0; i < GW; i++)
                {
                    float x = Island.X0 + i + 0.5f, z = Island.Z0 + k + 0.5f;
                    float h = Town.Height(x, z);
                    hg[i + k * GW] = h;
                    bool wet = h < -0.3f || Island.LakeDist(x, z) < 1f || Island.RiverDist(x, z) < Island.RiverHalf(z)
                        || Island.WaterNear(x, z, out float half) < half
                        || (Island.ValleyWeight(x, z) > 0.3f && (Town.CreekDist(x, z) < Town.Creek.half || Town.PondDist(x, z) < Town.PondR));
                    wg[i + k * GW] = (byte)(wet ? 1 : 0);
                    zg[i + k * GW] = (byte)Island.ZoneAt(x, z);
                }
        }

        static float HAt(float x, float z)
        {
            float fx = Mathf.Clamp(x - Island.X0 - 0.5f, 0, GW - 1.001f), fz = Mathf.Clamp(z - Island.Z0 - 0.5f, 0, GH - 1.001f);
            int i = (int)fx, k = (int)fz; float tx = fx - i, tz = fz - k; int a = i + k * GW;
            return Mathf.Lerp(Mathf.Lerp(hg[a], hg[a + 1], tx), Mathf.Lerp(hg[a + GW], hg[a + GW + 1], tx), tz);
        }

        static bool WetAt(float x, float z)
        {
            int i = Mathf.Clamp(Mathf.FloorToInt(x - Island.X0), 0, GW - 1), k = Mathf.Clamp(Mathf.FloorToInt(z - Island.Z0), 0, GH - 1);
            return wg[i + k * GW] != 0;
        }

        // ================= холст =================

        class Canvas
        {
            public readonly int w, h; public readonly float x0, z0, ppm;
            public readonly Color32[] px;
            public Canvas(float x0, float z0, float wm, float hm, float ppm)
            {
                this.x0 = x0; this.z0 = z0; this.ppm = ppm;
                w = Mathf.RoundToInt(wm * ppm); h = Mathf.RoundToInt(hm * ppm);
                px = new Color32[w * h];
            }
            public Vector2 World(int i, int k) => new Vector2(x0 + (i + 0.5f) / ppm, z0 + (k + 0.5f) / ppm);
            public Vector2 Px(Vector2 p) => new Vector2((p.x - x0) * ppm, (p.y - z0) * ppm);
            public void Put(int i, int k, Color c, float a = 1f)
            {
                if (i < 0 || k < 0 || i >= w || k >= h) return;
                int n = i + k * w;
                px[n] = a >= 1f ? (Color32)c : (Color32)Color.Lerp(px[n], c, a);
            }
            /// <summary>Круг радиусом rm метров (не меньше minPx пикселей).</summary>
            public void Disc(Vector2 p, float rm, Color c, float a = 1f, float minPx = 0.7f)
            {
                var q = Px(p); float r = Mathf.Max(minPx, rm * ppm);
                int i0 = Mathf.FloorToInt(q.x - r), i1 = Mathf.CeilToInt(q.x + r), k0 = Mathf.FloorToInt(q.y - r), k1 = Mathf.CeilToInt(q.y + r);
                if (i1 < 0 || k1 < 0 || i0 >= w || k0 >= h) return;
                for (int k = k0; k <= k1; k++)
                    for (int i = i0; i <= i1; i++)
                        if (new Vector2(i + 0.5f - q.x, k + 0.5f - q.y).sqrMagnitude <= r * r) Put(i, k, c, a);
            }
            public void Ring(Vector2 p, float rm, float thick, Color c, float minPx = 4f)
            {
                var q = Px(p); float r = Mathf.Max(minPx, rm * ppm), r0 = r - thick;
                for (int k = Mathf.FloorToInt(q.y - r); k <= Mathf.CeilToInt(q.y + r); k++)
                    for (int i = Mathf.FloorToInt(q.x - r); i <= Mathf.CeilToInt(q.x + r); i++)
                    {
                        float d = new Vector2(i + 0.5f - q.x, k + 0.5f - q.y).magnitude;
                        if (d <= r && d >= r0) Put(i, k, c);
                    }
            }
            /// <summary>Отрезок шириной wm метров (не тоньше minPx), пунктир — по dash метров.</summary>
            public void Line(Vector2 a, Vector2 b, float wm, Color c, float alpha = 1f, float dash = 0f, float minPx = 1f, float run0 = 0f)
            {
                float len = (b - a).magnitude;
                float r = Mathf.Max(minPx, wm * ppm) * 0.5f;
                float step = Mathf.Max(0.05f, 0.5f / ppm);
                for (float d = 0; d <= len; d += step)
                {
                    if (dash > 0 && Mathf.Repeat(run0 + d, dash * 2f) >= dash) continue;
                    var q = Px(Vector2.Lerp(a, b, len > 0 ? d / len : 0));
                    for (int k = Mathf.FloorToInt(q.y - r); k <= Mathf.CeilToInt(q.y + r); k++)
                        for (int i = Mathf.FloorToInt(q.x - r); i <= Mathf.CeilToInt(q.x + r); i++)
                            if (new Vector2(i + 0.5f - q.x, k + 0.5f - q.y).sqrMagnitude <= r * r + 0.01f) Put(i, k, c, alpha);
                }
            }
            public void Poly(Vector2[] p, float wm, Color c, float alpha = 1f, float dash = 0f, float minPx = 1f, bool closed = false)
            {
                float run = 0;
                int n = closed ? p.Length : p.Length - 1;
                for (int i = 0; i < n; i++)
                {
                    var a = p[i]; var b = p[(i + 1) % p.Length];
                    if (!Near(a, b, wm)) { run += (b - a).magnitude; continue; }
                    Line(a, b, wm, c, alpha, dash, minPx, run);
                    run += (b - a).magnitude;
                }
            }
            bool Near(Vector2 a, Vector2 b, float pad)
            {
                float m = pad + 4f / ppm;
                return Mathf.Max(a.x, b.x) >= x0 - m && Mathf.Min(a.x, b.x) <= x0 + w / ppm + m && Mathf.Max(a.y, b.y) >= z0 - m && Mathf.Min(a.y, b.y) <= z0 + h / ppm + m;
            }
            /// <summary>Залитый выпуклый четырёхугольник.</summary>
            public void Fill(Vector2[] poly, Color c, float a = 1f)
            {
                var q = new Vector2[poly.Length];
                float i0 = 1e9f, i1 = -1e9f, k0 = 1e9f, k1 = -1e9f;
                for (int j = 0; j < poly.Length; j++) { q[j] = Px(poly[j]); i0 = Mathf.Min(i0, q[j].x); i1 = Mathf.Max(i1, q[j].x); k0 = Mathf.Min(k0, q[j].y); k1 = Mathf.Max(k1, q[j].y); }
                if (i1 < 0 || k1 < 0 || i0 >= w || k0 >= h) return;
                if (i1 - i0 < 1.5f && k1 - k0 < 1.5f) { Put(Mathf.RoundToInt((i0 + i1) * 0.5f), Mathf.RoundToInt((k0 + k1) * 0.5f), c, a); return; }
                for (int k = Mathf.FloorToInt(k0); k <= Mathf.CeilToInt(k1); k++)
                    for (int i = Mathf.FloorToInt(i0); i <= Mathf.CeilToInt(i1); i++)
                    {
                        var p = new Vector2(i + 0.5f, k + 0.5f); bool inside = false;
                        for (int j = 0, l = q.Length - 1; j < q.Length; l = j++)
                            if ((q[j].y > p.y) != (q[l].y > p.y) && p.x < (q[l].x - q[j].x) * (p.y - q[j].y) / (q[l].y - q[j].y) + q[j].x) inside = !inside;
                        if (inside) Put(i, k, c, a);
                    }
            }

            // крошечный шрифт 3×5: цифры, минус, запятая
            static readonly string[] Glyph =
            {
                "111101101101111", "010110010010111", "111001111100111", "111001111001111", "101101111001001",
                "111100111001111", "111100111101111", "111001001010010", "111101111101111", "111101111001111",
                "000000111000000", "000000000010100",
            };
            public void Text(Vector2 p, string s, Color c, int scale = 2, bool halo = true)
            {
                var q = Px(p);
                int x = Mathf.RoundToInt(q.x), y = Mathf.RoundToInt(q.y);
                for (int pass = halo ? 0 : 1; pass < 2; pass++)
                {
                    int cx = x;
                    foreach (char ch in s)
                    {
                        int g = ch >= '0' && ch <= '9' ? ch - '0' : ch == '-' ? 10 : ch == ',' ? 11 : -1;
                        if (g >= 0)
                            for (int r = 0; r < 5; r++)
                                for (int col = 0; col < 3; col++)
                                    if (Glyph[g][r * 3 + col] == '1')
                                        for (int a = 0; a < scale; a++)
                                            for (int b = 0; b < scale; b++)
                                            {
                                                int pi = cx + col * scale + a, pk = y + (4 - r) * scale + b;
                                                if (pass == 0) { for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) Put(pi + dx, pk + dy, Color.white); }
                                                else Put(pi, pk, c);
                                            }
                        cx += 4 * scale;
                    }
                }
            }
            public void Save(string path)
            {
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.SetPixels32(px); tex.Apply();
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.Destroy(tex);
            }
        }

        // ================= подложка: рельеф и вода =================

        static void Relief(Canvas cv, float dim = 0f)
        {
            float step = 1f / cv.ppm, contour = cv.ppm >= 2f ? 2f : 5f;
            for (int k = 0; k < cv.h; k++)
                for (int i = 0; i < cv.w; i++)
                {
                    var p = cv.World(i, k);
                    float h = HAt(p.x, p.y);
                    Color c;
                    if (WetAt(p.x, p.y))
                    {
                        float depth = h < 0 ? Mathf.Clamp01(-h / 2.2f) : 0.25f;
                        c = Color.Lerp(new Color(0.62f, 0.82f, 0.93f), new Color(0.27f, 0.5f, 0.78f), depth);
                    }
                    else
                    {
                        c = WorldGraph.ZoneColor((Zone)zg[Mathf.Clamp(Mathf.FloorToInt(p.x - Island.X0), 0, GW - 1) + Mathf.Clamp(Mathf.FloorToInt(p.y - Island.Z0), 0, GH - 1) * GW]);
                        c = Color.Lerp(c, Color.white, Mathf.Clamp01(h / 120f) * 0.55f);
                        // отмывка: свет с северо-запада
                        float dx = HAt(p.x + 1f, p.y) - HAt(p.x - 1f, p.y), dz = HAt(p.x, p.y + 1f) - HAt(p.x, p.y - 1f);
                        var n = new Vector3(-dx * 0.5f, 1f, -dz * 0.5f).normalized;
                        float sh = Vector3.Dot(n, new Vector3(-0.55f, 0.75f, 0.45f).normalized);
                        c *= Mathf.Lerp(0.62f, 1.18f, Mathf.Clamp01(sh));
                        // горизонтали
                        float hn = HAt(p.x + step, p.y), hz = HAt(p.x, p.y + step);
                        float big = contour * 5f;
                        if (Mathf.FloorToInt(h / big) != Mathf.FloorToInt(hn / big) || Mathf.FloorToInt(h / big) != Mathf.FloorToInt(hz / big)) c *= 0.72f;
                        else if (Mathf.FloorToInt(h / contour) != Mathf.FloorToInt(hn / contour) || Mathf.FloorToInt(h / contour) != Mathf.FloorToInt(hz / contour)) c *= 0.88f;
                    }
                    if (dim > 0) { float g = c.grayscale; c = Color.Lerp(c, new Color(g, g, g) * 0.55f, dim); }
                    c.a = 1f;
                    cv.px[i + k * cv.w] = c;
                }
        }

        // ================= слои плана =================

        static readonly Color RoadC = new Color(0.62f, 0.45f, 0.28f), RoadEdge = new Color(0.38f, 0.27f, 0.17f), LaneC = new Color(0.86f, 0.74f, 0.55f);
        static readonly Color HouseC = new Color(0.62f, 0.22f, 0.2f), DoorC = new Color(1f, 0.85f, 0.2f), BigC = new Color(0.85f, 0.6f, 0.1f), PropC = new Color(0.35f, 0.33f, 0.36f);

        static float Avg(float[] a) { if (a == null || a.Length == 0) return 1.7f; float s = 0; foreach (var v in a) s += v; return s / a.Length; }

        static SaveGame townFile;

        /// <summary>Дома Лисьей Долины из города карты (town.foxtown): стены первого этажа — толще, верхних — тоньше.</summary>
        static void TownHouses(Canvas cv, bool detail)
        {
            if (townFile == null)
            {
                try { if (System.IO.File.Exists(WorldFile.TownPath)) townFile = JsonUtility.FromJson<SaveGame>(System.IO.File.ReadAllText(WorldFile.TownPath)); }
                catch (System.Exception e) { Debug.LogWarning("FoxLife: карта — город не прочитан: " + e.Message); }
                if (townFile == null) return;
            }
            var wall = new Color(0.55f, 0.25f, 0.2f);
            foreach (var e in townFile.edges)
            {
                if (e.kind == (int)EdgeKind.Fence || e.kind == (int)EdgeKind.Gate || e.kind == (int)EdgeKind.Railing || e.kind == (int)EdgeKind.RailingOpen) continue;
                var a = new Vector2(e.x, e.z); var b = e.v ? new Vector2(e.x, e.z + 1) : new Vector2(e.x + 1, e.z);
                cv.Line(a, b, e.level == 0 ? (detail ? 0.25f : 0f) : 0f, wall, e.level == 0 ? 1f : 0.5f, 0f, 1f);
            }
        }

        static void Layers(Canvas cv, bool detail)
        {
            var sites = Landmarks.Sites;
            // сетка 100 м и подписи
            for (int x = Mathf.CeilToInt(cv.x0 / 100f) * 100; x < cv.x0 + cv.w / cv.ppm; x += 100)
            {
                cv.Line(new Vector2(x, cv.z0), new Vector2(x, cv.z0 + cv.h / cv.ppm), 0, new Color(1, 1, 1), 0.18f);
                cv.Text(new Vector2(x + 2f / cv.ppm, cv.z0 + 3f / cv.ppm), x.ToString(), new Color(0.2f, 0.2f, 0.25f), detail ? 2 : 2);
            }
            for (int z = Mathf.CeilToInt(cv.z0 / 100f) * 100; z < cv.z0 + cv.h / cv.ppm; z += 100)
            {
                cv.Line(new Vector2(cv.x0, z), new Vector2(cv.x0 + cv.w / cv.ppm, z), 0, new Color(1, 1, 1), 0.18f);
                cv.Text(new Vector2(cv.x0 + 3f / cv.ppm, z + 2f / cv.ppm), z.ToString(), new Color(0.2f, 0.2f, 0.25f), 2);
            }
            // Лисья Долина — такое же поселение, как другие: её участки — как участки острова, дома — из города карты
            foreach (var vl in Town.Lots)
            {
                if (vl.removed || vl.rect.width <= 0) continue;
                var r = vl.rect;
                var c = new[] { new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax) };
                if (detail) cv.Fill(c, new Color(1f, 1f, 1f), 0.16f);
                cv.Poly(c, detail ? 0.25f : 0f, new Color(1f, 1f, 1f), 0.85f, 0f, 1f, true);
            }
            TownHouses(cv, detail);
            // участки
            foreach (var l in WorldPlan.Lots)
            {
                if (detail) cv.Fill(l.Corners(), l.future ? new Color(1f, 0.6f, 0.2f) : new Color(1f, 1f, 1f), 0.16f);
                cv.Poly(l.Corners(), detail ? 0.25f : 0f, l.future ? new Color(1f, 0.55f, 0.1f) : new Color(1f, 1f, 1f), 0.85f, l.future ? 1.5f : 0f, 1f, true);
            }
            // улицы, дороги, тропинки
            foreach (var s in Town.Streets) cv.Poly(s.p, s.half * 2f, s.footpath ? LaneC : RoadC, 0.9f);
            for (int si = 0; si < Landmarks.Plazas.Count; si++) cv.Fill(Landmarks.Plazas[si], Landmarks.PlazaCobble[si] ? new Color(0.86f, 0.8f, 0.7f) : new Color(0.55f, 0.78f, 0.45f), 0.95f);
            for (int si = 0; si < Landmarks.Streets.Count; si++) cv.Poly(Landmarks.Streets[si], Landmarks.StreetHalf[si] * 2f, Landmarks.StreetDirt[si] ? LaneC : new Color(0.78f, 0.7f, 0.6f), 0.95f);
            // ширина — от трафика (у каждого пути своя)
            for (int ri = 0; ri < Island.Roads.Length; ri++) { float w = Avg(Island.RoadHalf[ri]) * 2f; cv.Poly(Island.Roads[ri], w + 1f, RoadEdge, 1f, 0, 1.6f); cv.Poly(Island.Roads[ri], w, RoadC, 1f, 0, 1f); }
            foreach (var l in WorldGraph.Lanes) cv.Poly(l.p, l.W(0) * 2f, LaneC, Mathf.Lerp(0.55f, 1f, Mathf.InverseLerp(0.2f, 2f, l.t)), 0, 1f);
            foreach (var b in Landmarks.bridgeSpans)
            {
                var a = b.c - b.dir * b.len * 0.5f; var e = b.c + b.dir * b.len * 0.5f;
                cv.Line(a, e, b.width + 1f, new Color(0.3f, 0.18f, 0.08f), 1f, 0, 2f);
                cv.Line(a, e, b.width, new Color(0.72f, 0.55f, 0.35f), 1f, 0, 1f);
            }
            // рельсы: по земле — цветом линии, виадук — с белой каймой, тоннель — пунктиром
            foreach (var t in WorldGraph.Trams)
            {
                for (int i = 0; i + 1 < t.pts.Length; i++)
                {
                    var a = new Vector2(t.pts[i].x, t.pts[i].z); var b = new Vector2(t.pts[i + 1].x, t.pts[i + 1].z);
                    int m = t.mode[i];
                    if (m == 1) cv.Line(a, b, 3.4f, Color.white, 1f, 0, 3f);
                    if (m == 2) cv.Line(a, b, 2f, Color.Lerp(t.color, Color.black, 0.45f), 1f, 3f, 2f, t.acc[i]);
                    else cv.Line(a, b, 1.8f, t.color, 1f, 0, 2f);
                }
                foreach (var st in t.stations) { cv.Disc(new Vector2(st.pos.x, st.pos.z), 3.2f, Color.black, 1f, 3.5f); cv.Disc(new Vector2(st.pos.x, st.pos.z), 2.3f, Color.white, 1f, 2.5f); }
            }
            foreach (var b in WorldGraph.Balloons) cv.Line(new Vector2(b.a.x, b.a.z), new Vector2(b.b.x, b.b.z), 0f, new Color(1f, 0.45f, 0.75f), 0.8f, 8f);
            // постройки
            for (int i = 0; i < sites.Count; i++)
            {
                var s = sites[i];
                if (s.build == null || s.kind == "Rails" || s.kind == "TramCarOn" || s.kind == "Balloon" || s.kind == "Bridge") continue;
                if (s.home >= 0) continue;
                Color c = WorldPlan.FutureHomes.Contains(s.kind) ? BigC : s.kind == "Ship" ? Color.white : s.kind == "SkyIslet" ? new Color(0.6f, 0.9f, 1f)
                    : s.kind == "CaveArch" ? new Color(0.55f, 0.3f, 0.75f) : s.r >= 4f ? new Color(0.75f, 0.5f, 0.2f) : PropC;
                float r = s.r > 0.1f ? s.r * (detail ? 0.85f : 1f) : 2f;
                cv.Disc(s.p, r, c, s.kind == "SkyIslet" ? 0.5f : 0.9f, 1f);
                if (detail && !float.IsNaN(s.yaw) && s.r > 1.5f)
                {
                    var f = new Vector2(-Mathf.Sin(s.yaw * Mathf.Deg2Rad), -Mathf.Cos(s.yaw * Mathf.Deg2Rad));
                    cv.Line(s.p, s.p + f * s.r, 0.4f, new Color(0.15f, 0.3f, 0.9f));
                }
            }
            // дома: квадрат по повороту, дверь
            foreach (var l in WorldPlan.Lots)
            {
                if (l.future) { cv.Disc(l.door, 0.9f, DoorC, 1f, 1.2f); continue; }
                var h = WorldGraph.Homes[l.home];
                float r = (h.r > 0 ? h.r : 4.5f) * 0.72f;
                var house = new WorldPlan.Lot { c = l.c, yaw = l.yaw, hw = r, front = r * 0.85f, back = r * 0.85f };
                cv.Fill(house.Corners(), HouseC, 1f);
                if (detail) cv.Poly(house.Corners(), 0.25f, new Color(0.3f, 0.08f, 0.05f), 1f, 0, 1f, true);
                cv.Line(l.c, l.door, 0.5f, DoorC, 1f, 0, 1f);
                cv.Disc(l.door, 0.9f, DoorC, 1f, 1.3f);
            }
            // проблемы
            foreach (var p in WorldPlan.Check())
            {
                if (float.IsNaN(p.p.x)) continue;
                var c = p.sev >= 2 ? new Color(0.9f, 0.05f, 0.1f) : new Color(1f, 0.45f, 0f);
                cv.Ring(p.p, detail ? 4f : 7f, detail ? 3f : 2f, c, 6f);
                cv.Text(p.p + new Vector2(detail ? 5f : 8f, detail ? 2f : 3f), p.id.ToString(), c, detail ? 3 : 2);
            }
        }

        static void Underground(Canvas cv)
        {
            Relief(cv, 0.75f);
            foreach (var r in Island.Roads) cv.Poly(r, 2f, new Color(0.6f, 0.55f, 0.5f), 0.6f);
            foreach (var s in Landmarks.Sites)
                if (s.kind == "CaveArch") { cv.Disc(s.p, 14f, new Color(0.6f, 0.3f, 0.9f), 0.45f); cv.Disc(s.p, 6f, new Color(0.75f, 0.45f, 1f)); }
            foreach (var t in WorldGraph.Trams)
                for (int i = 0; i + 1 < t.pts.Length; i++)
                {
                    var a = new Vector2(t.pts[i].x, t.pts[i].z); var b = new Vector2(t.pts[i + 1].x, t.pts[i + 1].z);
                    float ground = Routes.Nat(t.pts[i].x, t.pts[i].z), y = t.pts[i].y;
                    switch (t.mode[i])
                    {
                        case 2: // тоннель: от жёлтого (мелко, < 3 м) к тёмно-красному (глубоко, 25 м+)
                            float depth = ground - y;
                            var c = depth < 3f ? new Color(1f, 0.1f, 0.1f) : Color.Lerp(new Color(1f, 0.85f, 0.2f), new Color(0.55f, 0.05f, 0.05f), Mathf.InverseLerp(3f, 25f, depth));
                            cv.Line(a, b, 5f, c, 1f, 0, 3f); break;
                        case 1: // виадук: голубой, светлее — выше
                            cv.Line(a, b, 4f, Color.Lerp(new Color(0.55f, 0.85f, 1f), new Color(0.1f, 0.4f, 0.9f), Mathf.InverseLerp(1f, 20f, y - HAt(a.x, a.y))), 1f, 0, 3f); break;
                        default: cv.Line(a, b, 1.5f, new Color(0.85f, 0.85f, 0.85f), 1f, 0, 1f); break;
                    }
                }
            foreach (var t in WorldGraph.Trams) foreach (var st in t.stations) cv.Disc(new Vector2(st.pos.x, st.pos.z), 3f, Color.white, 1f, 3f);
        }

        // ================= профили =================

        static void Profile(string path, IList<(string name, Vector2[] p, float[] y, int[] mode, List<float> marks)> lines, float mpp)
        {
            const int RowH = 190, Pad = 30;
            float maxLen = 0;
            var lens = new List<float[]>();
            foreach (var l in lines)
            {
                var acc = new float[l.p.Length];
                for (int i = 1; i < l.p.Length; i++) acc[i] = acc[i - 1] + (l.p[i] - l.p[i - 1]).magnitude;
                lens.Add(acc); maxLen = Mathf.Max(maxLen, acc[acc.Length - 1]);
            }
            int w = Mathf.CeilToInt(maxLen / mpp) + Pad * 2, h = lines.Count * RowH;
            var cv = new Canvas(0, 0, w, h, 1f);
            for (int n = 0; n < cv.px.Length; n++) cv.px[n] = new Color32(250, 248, 242, 255);
            for (int li = 0; li < lines.Count; li++)
            {
                var l = lines[li]; var acc = lens[li];
                int row0 = (lines.Count - 1 - li) * RowH; // первая линия — сверху
                float L = acc[acc.Length - 1];
                // диапазон высот
                float lo = 1e9f, hi = -1e9f;
                var nat = new float[w]; var gr = new float[w]; var ry = new float[w]; var md = new int[w];
                int seg = 0;
                for (int x = 0; x < w - Pad * 2; x++)
                {
                    float s = x * mpp; if (s > L) { nat[x] = float.NaN; continue; }
                    while (seg + 2 < acc.Length && acc[seg + 1] < s) seg++;
                    float k = Mathf.InverseLerp(acc[seg], acc[seg + 1], s);
                    var q = Vector2.Lerp(l.p[seg], l.p[seg + 1], k);
                    nat[x] = Routes.Nat(q.x, q.y); gr[x] = HAt(q.x, q.y); ry[x] = Mathf.Lerp(l.y[seg], l.y[seg + 1], k); md[x] = l.mode != null ? l.mode[seg] : 0;
                    lo = Mathf.Min(lo, Mathf.Min(nat[x], ry[x])); hi = Mathf.Max(hi, Mathf.Max(nat[x], ry[x]));
                }
                lo = Mathf.Floor(lo / 10f) * 10f - 5f; hi = Mathf.Ceil(hi / 10f) * 10f + 5f;
                float sc = (RowH - 34f) / Mathf.Max(10f, hi - lo);
                int Y(float v) => row0 + 12 + Mathf.RoundToInt((v - lo) * sc);
                // сетка: 10 м по высоте, 100 м по длине
                for (float v = lo + 5f; v < hi; v += 10f) for (int x = Pad; x < w - Pad; x++) cv.Put(x, Y(v), new Color(0.85f, 0.85f, 0.85f));
                for (float s = 0; s <= L; s += 100f) for (int y = row0 + 6; y < row0 + RowH - 16; y++) cv.Put(Pad + Mathf.RoundToInt(s / mpp), y, new Color(0.88f, 0.88f, 0.9f));
                for (int x = 0; x < w - Pad * 2; x++)
                {
                    if (float.IsNaN(nat[x])) continue;
                    int X = x + Pad;
                    for (int y = row0 + 12; y <= Y(nat[x]); y++) cv.Put(X, y, new Color(0.78f, 0.66f, 0.5f)); // природная земля
                    cv.Put(X, Y(gr[x]), new Color(0.25f, 0.55f, 0.2f));                                   // земля после путей
                    var c = md[x] == 2 ? new Color(0.75f, 0.1f, 0.1f) : md[x] == 1 ? new Color(0.15f, 0.45f, 0.95f) : new Color(0.1f, 0.1f, 0.1f);
                    for (int t = -1; t <= 1; t++) cv.Put(X, Y(ry[x]) + t, c);
                    if (md[x] == 1 && x % 12 == 0) for (int y = Y(gr[x]); y < Y(ry[x]); y++) cv.Put(X, y, new Color(0.4f, 0.55f, 0.8f)); // опоры виадука
                }
                if (l.marks != null)
                    foreach (var s in l.marks) for (int y = row0 + 6; y < row0 + RowH - 16; y += 2) cv.Put(Pad + Mathf.RoundToInt(s / mpp), y, new Color(0.3f, 0.3f, 0.3f));
                cv.Text(new Vector2(Pad, row0 + RowH - 14), $"{li + 1}", Color.black, 2, false);
                cv.Text(new Vector2(Pad + 30, row0 + RowH - 14), $"{lo + 5f:0}", new Color(0.4f, 0.4f, 0.4f), 2, false);
                cv.Text(new Vector2(Pad + 80, row0 + RowH - 14), $"{hi - 5f:0}", new Color(0.4f, 0.4f, 0.4f), 2, false);
                for (int x = 0; x < w; x++) cv.Put(x, row0, new Color(0.6f, 0.6f, 0.6f));
            }
            cv.Save(path);
        }

        // ================= запуск =================

        /// <summary>Все картинки и данные карты в папку; строки для журнала — в log.</summary>
        public static void Run(string dir, System.Action<string> log)
        {
            Directory.CreateDirectory(dir);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Landmarks.EnsurePlan();
            var trams = WorldGraph.Trams;
            log($"КАРТА план: мест {Landmarks.Sites.Count}, домов {WorldGraph.Homes.Count}, участков {WorldPlan.Lots.Count}, дорог {Island.Roads.Length}, тропинок {WorldGraph.Lanes.Count}, линий трамвая {trams.Count}, развёрнуто дверей к путям {Landmarks.DoorsFixed} — {sw.ElapsedMilliseconds} мс");
            sw.Restart();
            var probs = WorldPlan.Check();
            log($"КАРТА проверки: {probs.Count} проблем ({probs.FindAll(p => p.sev >= 2).Count} серьёзных) — {sw.ElapsedMilliseconds} мс");
            var txt = new System.Text.StringBuilder();
            foreach (var p in probs)
            {
                string line = $"{p.id}. [{(p.sev >= 2 ? "!!" : "!")}] {p.kind}: {p.text}";
                txt.AppendLine(line);
                log("КАРТА проблема " + line);
            }
            File.WriteAllText(Path.Combine(dir, "problems.txt"), txt.ToString());
            sw.Restart();
            File.WriteAllText(Path.Combine(dir, "worldplan.json"), WorldPlan.ToJson());
            log($"КАРТА json — {sw.ElapsedMilliseconds} мс");
            sw.Restart();
            EnsureGrid();
            log($"КАРТА рельеф 1 м — {sw.ElapsedMilliseconds} мс");
            sw.Restart();
            var all = new Canvas(Island.X0, Island.Z0, Island.W, Island.H, 1f);
            Relief(all);
            all.Save(Path.Combine(dir, "map_relief.png"));
            Layers(all, false);
            all.Save(Path.Combine(dir, "map_overview.png"));
            log($"КАРТА обзор — {sw.ElapsedMilliseconds} мс");
            sw.Restart();
            var ug = new Canvas(Island.X0, Island.Z0, Island.W, Island.H, 1f);
            Underground(ug);
            ug.Save(Path.Combine(dir, "map_underground.png"));
            log($"КАРТА подземный слой — {sw.ElapsedMilliseconds} мс");
            sw.Restart();
            // крупно: поселения и места проблем
            var spots = new List<(string name, Vector2 c)>();
            for (int i = 0; i < Island.Settlements.Length; i++) spots.Add(("s" + i, Island.Settlements[i].c));
            spots.Add(("valley", new Vector2(Town.VMinX + Town.VW * 0.5f, Town.VMinZ + Town.VH * 0.5f)));
            foreach (var p in probs)
            {
                if (float.IsNaN(p.p.x) || spots.Count >= 30) continue;
                bool near = false;
                foreach (var s in spots) if ((s.c - p.p).magnitude < 60f) { near = true; break; }
                if (!near) spots.Add(($"p{p.id:000}", p.p));
            }
            foreach (var s in spots)
            {
                const float Size = 180f;
                var cv = new Canvas(s.c.x - Size / 2, s.c.y - Size / 2, Size, Size, 4f);
                Relief(cv); Layers(cv, true);
                cv.Save(Path.Combine(dir, $"detail_{s.name}.png"));
            }
            log($"КАРТА крупные виды: {spots.Count} — {sw.ElapsedMilliseconds} мс");
            sw.Restart();
            // профили рельсов и дорог
            for (int ti = 0; ti < trams.Count; ti++)
            {
                var t = trams[ti];
                var p = new Vector2[t.pts.Length]; var y = new float[t.pts.Length];
                for (int i = 0; i < p.Length; i++) { p[i] = new Vector2(t.pts[i].x, t.pts[i].z); y[i] = t.pts[i].y; }
                var marks = new List<float>(); foreach (var st in t.stations) marks.Add(st.s);
                Profile(Path.Combine(dir, $"profile_rails_{ti + 1}.png"), new[] { (t.name, p, y, t.mode, marks) }, 1.5f);
            }
            var roads = new List<(string, Vector2[], float[], int[], List<float>)>();
            for (int ri = 0; ri < Island.Roads.Length; ri++) roads.Add((Island.RoadNames[ri], Island.Roads[ri], Island.RoadHeights[ri], null, null));
            Profile(Path.Combine(dir, "profile_roads.png"), roads, 2f);
            var rl = new System.Text.StringBuilder("КАРТА профили дорог: ");
            for (int ri = 0; ri < Island.Roads.Length; ri++) rl.Append($"{ri + 1} — {Island.RoadNames[ri]}; ");
            log(rl.ToString());
            log($"КАРТА профили — {sw.ElapsedMilliseconds} мс");
        }
    }
}

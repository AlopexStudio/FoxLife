using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Карта высот и зон острова (шаг 2 м), считается один раз при первом обращении.
    /// 1) Зоны — мозаика без пустот: каждая точка принадлежит ближайшему «зерну» зоны в искривлённых координатах
    ///    (у зоны несколько зёрен — так у неё живая форма), переходы плавные (мягкий выбор по расстоянию).
    /// 2) Рельеф — у каждой зоны свой характер (массивы гор с отрогами, плато с оврагами, округлые холмы, утёсы,
    ///    дюны, террасы полей, вересковые нагорья с останцами), поверх — общий подъём суши к северу и широкие увалы.
    /// 3) Берег: где к морю выходит высокая земля — обрывы, где низкая — пляжи; морские скалы и островки.
    /// 4) Водная эрозия: тысячи капель стекают по склонам, размывают лощины и откладывают наносы — рельеф
    ///    становится похож на настоящий. Реки, озеро и ручьи прорезаются уже поверх (в Island.RawHeight).
    /// Всё детерминированно — у хоста и гостя остров одинаковый.
    /// </summary>
    public static partial class Island
    {
        public const float MapStep = 2f;
        static int MW, MH;
        static float[] hmap;
        static byte[] zmap, frostMap;
        public static float MapBuildMs;
        static readonly object mapLock = new object();

        struct Seed { public Zone z; public Vector2 p; public float w; public Seed(Zone z, float u, float v, float w) { this.z = z; p = M(u, v); this.w = w; } }

        // зёрна зон: место на карте и «вес» (больше — шире территория)
        static readonly Seed[] Seeds =
        {
            new Seed(Zone.Frostpeak, 0.35f, 0.14f, 1f), new Seed(Zone.Frostpeak, 0.46f, 0.08f, 1.15f), new Seed(Zone.Frostpeak, 0.58f, 0.08f, 1.15f), new Seed(Zone.Frostpeak, 0.68f, 0.13f, 1f),
            new Seed(Zone.Elderwood, 0.78f, 0.21f, 1f), new Seed(Zone.Elderwood, 0.88f, 0.30f, 0.9f),
            new Seed(Zone.Mosslight, 0.79f, 0.43f, 1f), new Seed(Zone.Mosslight, 0.86f, 0.57f, 0.75f),
            new Seed(Zone.Cape, 0.95f, 0.46f, 0.7f),
            new Seed(Zone.Sunshell, 0.83f, 0.82f, 1f), new Seed(Zone.Sunshell, 0.73f, 0.86f, 0.8f),
            new Seed(Zone.Capital, 0.52f, 0.57f, 0.72f), new Seed(Zone.Capital, 0.56f, 0.74f, 0.55f),
            new Seed(Zone.Blossom, 0.21f, 0.27f, 1f), new Seed(Zone.Blossom, 0.11f, 0.37f, 0.8f),
            new Seed(Zone.Fields, 0.14f, 0.66f, 1f), new Seed(Zone.Fields, 0.23f, 0.60f, 0.75f), new Seed(Zone.Fields, 0.07f, 0.53f, 0.7f),
            new Seed(Zone.Crystal, 0.30f, 0.80f, 1f), new Seed(Zone.Crystal, 0.41f, 0.87f, 0.8f),
            new Seed(Zone.Meadow, 0.27f, 0.45f, 0.85f), new Seed(Zone.Meadow, 0.40f, 0.49f, 0.55f),
            new Seed(Zone.Highlands, 0.66f, 0.55f, 1.1f), new Seed(Zone.Highlands, 0.69f, 0.70f, 1f), new Seed(Zone.Highlands, 0.44f, 0.71f, 0.9f), new Seed(Zone.Highlands, 0.62f, 0.44f, 0.8f),
            new Seed(Zone.Birchwood, 0.37f, 0.31f, 1f), new Seed(Zone.Birchwood, 0.65f, 0.30f, 1f), new Seed(Zone.Birchwood, 0.42f, 0.40f, 0.7f),
            new Seed(Zone.Lake, 0.52f, 0.31f, 0.8f),
        };

        const int ZoneCount = 16;

        static void EnsureMap()
        {
            WorldFile.RequireBake();
            if (hmap != null) return;
            lock (mapLock) { if (hmap == null) BuildMap(); }
        }

        /// <summary>
        /// Земля без путей и воды, безопасная для любых расчётов (не обращается к рекам, дорогам и ручью долины):
        /// при загруженной карте мира — её высоты, иначе — карта генератора.
        /// </summary>
        public static float BaseHeight(float x, float z) => WorldFile.Loaded ? WorldFile.IslandH(x, z) : MapHeight(x, z);

        /// <summary>Высота по карте (без рек, озера, ручьёв, поселений и дорог) — плавно между узлами.</summary>
        static float MapHeight(float x, float z)
        {
            EnsureMap();
            float fx = Mathf.Clamp((x - X0) / MapStep, 0, MW - 1.001f), fz = Mathf.Clamp((z - Z0) / MapStep, 0, MH - 1.001f);
            int i = (int)fx, k = (int)fz; float tx = fx - i, tz = fz - k;
            int a = k * MW + i;
            return Mathf.Lerp(Mathf.Lerp(hmap[a], hmap[a + 1], tx), Mathf.Lerp(hmap[a + MW], hmap[a + MW + 1], tx), tz);
        }

        static Zone MapZone(float x, float z)
        {
            EnsureMap();
            int i = Mathf.Clamp(Mathf.RoundToInt((x - X0) / MapStep), 0, MW - 1), k = Mathf.Clamp(Mathf.RoundToInt((z - Z0) / MapStep), 0, MH - 1);
            return (Zone)zmap[k * MW + i];
        }

        /// <summary>Сколько здесь от гор (0..1) — плавно.</summary>
        public static float MountainMask(float x, float z)
        {
            EnsureMap();
            float fx = Mathf.Clamp((x - X0) / MapStep, 0, MW - 1.001f), fz = Mathf.Clamp((z - Z0) / MapStep, 0, MH - 1.001f);
            int i = (int)fx, k = (int)fz; float tx = fx - i, tz = fz - k;
            int a = k * MW + i;
            return Mathf.Lerp(Mathf.Lerp(frostMap[a], frostMap[a + 1], tx), Mathf.Lerp(frostMap[a + MW], frostMap[a + MW + 1], tx), tz) / 255f;
        }

        // характер обрывов у моря по зонам
        static float Cliffy(Zone z) => z == Zone.Cape ? 1f : z == Zone.Frostpeak ? 0.9f : z == Zone.Crystal ? 0.85f : z == Zone.Elderwood ? 0.75f : z == Zone.Highlands ? 0.6f : z == Zone.Mosslight ? 0.3f : 0f;

        static float Terrace(float h, float step, float sharp)
        {
            float f = h / step, fl = Mathf.Floor(f);
            return (fl + Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((f - fl - 0.5f) * sharp + 0.5f))) * step;
        }

        /// <summary>Рельеф зоны (метры над общим уровнем): у каждой — свой характер.</summary>
        static float Relief(Zone z, float x, float y, Vector2 w)
        {
            switch (z)
            {
                case Zone.Frostpeak:
                {
                    // массивы с вершинами, острыми гребнями и ущельями, отроги уходят вниз
                    float mass = Fbm(w.x + 200f, w.y, 3, 0.006f);
                    float ridge = Ridged(w.x, w.y, 5, 0.009f);
                    return 22f + mass * 30f + Mathf.Pow(ridge, 1.25f) * 62f;
                }
                case Zone.Elderwood:
                {
                    // высокое плато, изрезанное оврагами
                    float rav = Mathf.Pow(Ridged(w.x * 1.3f, w.y, 3, 0.011f), 3f);
                    return 16f + Fbm(w.x, w.y + 40f, 3, 0.02f) * 6f - rav * 13f;
                }
                case Zone.Mosslight: return 3f + Fbm(x, y, 3, 0.03f) * 7f - Mathf.Max(0f, Ridged(x, y, 2, 0.022f) - 0.55f) * 14f;
                case Zone.Cape: return Terrace(12f + Fbm(w.x, w.y, 3, 0.02f) * 9f, 3f, 2.2f);
                case Zone.Sunshell: return 1.4f + Mathf.Pow(Ridged(x * 1.8f, y * 0.7f, 2, 0.02f), 2f) * 4.5f;
                case Zone.Capital: return 2.5f + Fbm(w.x, w.y, 3, 0.012f) * 8f;
                case Zone.Blossom: return 4f + Mathf.Pow(Fbm(w.x + 80f, w.y, 4, 0.016f), 1.4f) * 30f;
                case Zone.Fields: return Terrace(2.5f + Fbm(w.x, w.y, 3, 0.009f) * 9f, 1.5f, 2.5f);
                case Zone.Crystal:
                {
                    // столовые скалы и гряды пошире (а не лабиринт тонких «червяков» из гребней): реже и крупнее
                    float crag = Mathf.Pow(Ridged(w.x, w.y, 3, 0.013f), 2.6f);
                    return Terrace(8f + Fbm(x, y, 2, 0.016f) * 7f, 4f, 1.4f) + crag * 24f;
                }
                case Zone.Highlands:
                {
                    // большие вересковые холмы и скалы-останцы на вершинах
                    float hills = Fbm(w.x, w.y + 70f, 4, 0.009f);
                    float tor = Mathf.Max(0f, Fbm(x, y, 2, 0.05f) - 0.66f) * 45f * hills;
                    return 9f + hills * 24f + tor;
                }
                case Zone.Birchwood:
                {
                    // вытянутые гряды-увалы (как после ледника)
                    var r = new Vector2(w.x * 0.8f + w.y * 0.6f, -w.x * 0.6f + w.y * 0.8f);
                    return 5f + Fbm(r.x * 2.2f, r.y * 0.7f, 3, 0.01f) * 12f;
                }
                case Zone.Lake: return 1.2f + Fbm(x, y, 2, 0.012f) * 4f;
                default: return 3f + Mathf.Pow(Fbm(w.x, w.y, 4, 0.013f), 1.2f) * 15f + Fbm(x, y, 2, 0.045f) * 1.5f; // луга: увалы и пригорки
            }
        }

        static void BuildMap()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            MW = Mathf.RoundToInt(W / MapStep) + 1; MH = Mathf.RoundToInt(H / MapStep) + 1;
            var h = new float[MW * MH]; var zm = new byte[MW * MH]; var fm = new byte[MW * MH];
            var wts = new float[ZoneCount];
            var dist = new float[Seeds.Length];
            for (int k = 0; k < MH; k++)
                for (int i = 0; i < MW; i++)
                {
                    float x = X0 + i * MapStep, z = Z0 + k * MapStep;
                    int idx = k * MW + i;
                    float cd = CoastDist(x, z);
                    // морские островки: неровные, с крутым скалистым берегом с одной стороны и бухточкой с пляжем с другой
                    float islet = float.MinValue;
                    for (int s = 0; s < SeaIslets.Length; s++)
                    {
                        var it = SeaIslets[s];
                        if (Mathf.Abs(x - it.x) > it.z * 2.6f || Mathf.Abs(z - it.y) > it.z * 2.6f) continue;
                        float d = IsletShape(x, z, it, s + 1);
                        if (d > 1.7f) continue;
                        float a = Mathf.Atan2(z - it.y, x - it.x);
                        float cl = Smooth(-0.2f, 0.5f, Mathf.Sin(a + s * 2.3f) + (Mathf.PerlinNoise(x * 0.05f, z * 0.05f) - 0.5f) * 0.8f); // где скалы, где пляж
                        float top = it.z * 0.42f * (0.85f + 0.3f * Fbm(x, z, 2, 0.05f));
                        float dome = top * Mathf.Pow(Mathf.Clamp01(1f - d * d * 0.85f), 0.55f);
                        float beach = Mathf.Lerp(-0.45f, Mathf.Min(1.1f, dome), Smooth(1.04f, 0.8f, d));
                        float cliffEdge = Mathf.Lerp(-0.8f, dome, Smooth(1.03f, 0.96f, d));
                        float hIs = d < 1.06f ? Mathf.Max(Mathf.Lerp(beach, cliffEdge, cl), d < 0.8f ? dome : float.MinValue) : Mathf.Lerp(-0.45f, SeaFloor, Smooth(1.06f, 1.7f, d));
                        if (hIs > islet) islet = hIs;
                    }
                    if (islet > float.MinValue && cd < -6f) { h[idx] = islet; zm[idx] = (byte)Zone.Cape; continue; }
                    float stack = float.MinValue;
                    foreach (var st in Stacks)
                    {
                        float d = new Vector2(x - st.x, z - st.y).magnitude / st.z + (Mathf.PerlinNoise(x * 0.3f, z * 0.3f) - 0.5f) * 0.4f;
                        if (d < 1f) stack = Mathf.Max(stack, Mathf.Lerp(9f, 3f, d * d));
                    }
                    if (cd < -40f) { h[idx] = stack > 0 ? stack : SeaFloor; zm[idx] = (byte)Zone.Sea; continue; }
                    // зоны: мягкий выбор ближайших зёрен в искривлённых координатах
                    var w = Warp(x, z, 95f);
                    w += new Vector2((Mathf.PerlinNoise(x * 0.03f + 7f, z * 0.03f) - 0.5f) * 22f, (Mathf.PerlinNoise(x * 0.03f, z * 0.03f + 3f) - 0.5f) * 22f);
                    float dmin = float.MaxValue;
                    for (int s = 0; s < Seeds.Length; s++) { dist[s] = (w - Seeds[s].p).magnitude / Seeds[s].w; dmin = Mathf.Min(dmin, dist[s]); }
                    System.Array.Clear(wts, 0, ZoneCount);
                    float tot = 0;
                    for (int s = 0; s < Seeds.Length; s++)
                    {
                        float e = Mathf.Exp(-(dist[s] - dmin) / 26f);
                        if (e < 0.01f) continue;
                        wts[(int)Seeds[s].z] += e; tot += e;
                    }
                    int best = 0; float relief = 0, cliff = 0;
                    // зона клетки — не «самая сильная» (тогда границы — прямые рёбра мозаики), а по весам с шумом:
                    // в полосе перехода зоны заходят друг в друга пятнами и языками, как настоящие опушки и луга
                    float u = Mathf.Clamp01((Mathf.PerlinNoise(x * 0.035f + 91f, z * 0.035f - 17f) - 0.5f) * 1.3f
                        + (Mathf.PerlinNoise(x * 0.11f - 5f, z * 0.11f + 44f) - 0.5f) * 0.55f + 0.5f);
                    float acc = 0; bool picked = false;
                    for (int zi = 0; zi < ZoneCount; zi++)
                    {
                        if (wts[zi] <= 0) continue;
                        float wz = wts[zi] / tot;
                        wts[zi] = wz;
                        acc += wz;
                        if (!picked && u < acc) { best = zi; picked = true; }
                        if (wz > 0.015f) { relief += wz * Relief((Zone)zi, x, z, w); cliff += wz * Cliffy((Zone)zi); }
                    }
                    if (!picked) for (int zi = ZoneCount - 1; zi >= 0; zi--) if (wts[zi] > 0) { best = zi; break; }
                    // река течёт по пойме: рядом с ней рельеф ниже и спокойнее
                    float rd = RiverDist(x, z);
                    if (rd < 70f) relief *= Mathf.Lerp(0.45f, 1f, Smooth(8f, 70f, rd));
                    // общий подъём суши к северу и широкие увалы
                    float v = (Z1 - z) / H;
                    float uplift = Fbm(x, z, 3, 0.0022f) * 9f + (1f - v) * 7f;
                    // берег — не одинаковое кольцо откоса вокруг всего острова: где скалистая зона и мыс — обрыв к морю,
                    // где мягкие породы — прибрежная низина разной ширины (от 70 до 260 м): земля поднимается от пляжа
                    // полого, сначала почти ровно (пойма, дюны, луга у моря), к холмам — круче
                    cliff *= Smooth(0.35f, 0.6f, Mathf.PerlinNoise(x * 0.015f, z * 0.015f) + 0.2f);
                    float plain = Fbm(x + 311f, z - 97f, 2, 0.0035f);
                    float reachC = Mathf.Lerp(Mathf.Lerp(70f, 260f, Smooth(0.3f, 0.7f, plain)), 10f, cliff);
                    float tc = Mathf.Clamp01(cd / reachC);
                    float inland = Mathf.Lerp(Mathf.Pow(Mathf.SmoothStep(0f, 1f, tc), 1.3f), 1f - (1f - tc) * (1f - tc), cliff);
                    inland = Mathf.Clamp01(inland);
                    float hh = 0.8f + (relief + uplift) * inland;
                    float beachW = Mathf.Lerp(13f, 2.5f, cliff) + wts[(int)Zone.Sunshell] * 22f;
                    if (cd < beachW)
                    {
                        float shore = Mathf.Lerp(-0.45f, 1.0f, Mathf.Clamp01(cd / beachW));
                        float soft = Mathf.Min(hh, Mathf.Lerp(shore, hh, Smooth(beachW * 0.5f, beachW, cd)));
                        float hard = Mathf.Lerp(-0.7f, hh, Smooth(0f, 2.5f, cd));
                        hh = Mathf.Lerp(soft, hard, cliff);
                    }
                    if (cd < 0) hh = Mathf.Lerp(-0.45f, SeaFloor, Smooth(0, 22f, -cd));
                    if (stack > hh) hh = stack;
                    h[idx] = Mathf.Min(hh, 112f);
                    zm[idx] = (byte)best;
                    fm[idx] = (byte)Mathf.RoundToInt(wts[(int)Zone.Frostpeak] * 255f);
                }
            float genMs = sw.ElapsedMilliseconds;
            Erode(h, MW, MH, 140000, 20251202);
            Smooth3(h, MW, MH, 0.35f);
            hmap = h; zmap = zm; frostMap = fm;
            MapBuildMs = sw.ElapsedMilliseconds;
            Debug.Log($"FoxLife: карта острова {MW}×{MH}: рельеф {genMs:0} мс, всего с эрозией {MapBuildMs:0} мс");
        }

        // ---------- водная эрозия (капли) ----------

        static void Erode(float[] map, int w, int hgt, int droplets, int seed)
        {
            const float inertia = 0.05f, capFactor = 3f, minCap = 0.01f, erodeSpeed = 0.25f, depositSpeed = 0.25f, evaporate = 0.015f, gravity = 4f, maxStep = 0.35f;
            const int life = 36, R = 2;
            // кисть размыва: клетки в радиусе 2 с весами
            var bx = new System.Collections.Generic.List<int>(); var by = new System.Collections.Generic.List<int>(); var bw = new System.Collections.Generic.List<float>();
            float bsum = 0;
            for (int dy = -R; dy <= R; dy++)
                for (int dx = -R; dx <= R; dx++)
                {
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d > R) continue;
                    float wt = 1f - d / (R + 0.5f);
                    bx.Add(dx); by.Add(dy); bw.Add(wt); bsum += wt;
                }
            for (int b = 0; b < bw.Count; b++) bw[b] /= bsum;
            var rnd = new System.Random(seed);
            for (int n = 0; n < droplets; n++)
            {
                float px = (float)rnd.NextDouble() * (w - 3) + 1, py = (float)rnd.NextDouble() * (hgt - 3) + 1;
                if (HeightAt(map, w, px, py, out _, out _) < 0.6f) continue;
                float dx = 0, dy = 0, speed = 1, water = 1, sediment = 0;
                for (int l = 0; l < life; l++)
                {
                    int nx = (int)px, ny = (int)py;
                    float ox = px - nx, oy = py - ny;
                    float hNow = HeightAt(map, w, px, py, out float gx, out float gy);
                    dx = dx * inertia - gx * (1 - inertia); dy = dy * inertia - gy * (1 - inertia);
                    float len = Mathf.Sqrt(dx * dx + dy * dy);
                    if (len < 1e-5f) break;
                    dx /= len; dy /= len;
                    px += dx; py += dy;
                    if (px < 1 || py < 1 || px >= w - 2 || py >= hgt - 2) break;
                    float hNew = HeightAt(map, w, px, py, out _, out _);
                    float dh = hNew - hNow;
                    float cap = Mathf.Max(-dh * speed * water * capFactor, minCap);
                    if (sediment > cap || dh > 0)
                    {
                        float amt = dh > 0 ? Mathf.Min(dh, sediment) : (sediment - cap) * depositSpeed;
                        sediment -= amt;
                        int a = ny * w + nx;
                        map[a] += amt * (1 - ox) * (1 - oy); map[a + 1] += amt * ox * (1 - oy);
                        map[a + w] += amt * (1 - ox) * oy; map[a + w + 1] += amt * ox * oy;
                    }
                    else
                    {
                        float amt = Mathf.Min(Mathf.Min((cap - sediment) * erodeSpeed, -dh), maxStep);
                        for (int b = 0; b < bw.Count; b++)
                        {
                            int cx = nx + bx[b], cy = ny + by[b];
                            if (cx < 0 || cy < 0 || cx >= w || cy >= hgt) continue;
                            int a = cy * w + cx;
                            float de = amt * bw[b];
                            if (map[a] < 0.4f) continue; // берег и дно не размываем
                            map[a] -= de; sediment += de;
                        }
                    }
                    speed = Mathf.Sqrt(Mathf.Max(0.01f, speed * speed - dh * gravity));
                    water *= 1 - evaporate;
                    if (hNew < 0.3f) break; // дошла до воды
                }
            }
        }

        static float HeightAt(float[] map, int w, float px, float py, out float gx, out float gy)
        {
            int x = (int)px, y = (int)py; float ox = px - x, oy = py - y;
            int a = y * w + x;
            float nw = map[a], ne = map[a + 1], sw = map[a + w], se = map[a + w + 1];
            gx = (ne - nw) * (1 - oy) + (se - sw) * oy;
            gy = (sw - nw) * (1 - ox) + (se - ne) * ox;
            return nw * (1 - ox) * (1 - oy) + ne * ox * (1 - oy) + sw * (1 - ox) * oy + se * ox * oy;
        }

        static void Smooth3(float[] map, int w, int h, float k)
        {
            var src = (float[])map.Clone();
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int a = y * w + x;
                    float avg = (src[a - 1] + src[a + 1] + src[a - w] + src[a + w]) * 0.25f;
                    map[a] = Mathf.Lerp(src[a], avg, k);
                }
        }
    }
}

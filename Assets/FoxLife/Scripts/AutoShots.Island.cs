using System.Collections;
using UnityEngine;

namespace FoxLife
{
    /// <summary>Облёт острова: вид сверху и зоны («-foxisland папка» — только он, около минуты).</summary>
    public partial class AutoShots
    {
        bool islandOnly, worldQuick, mapOnly, worldBake;

        /// <summary>«-worldbake папка»: черновик карты мира из генераторов (<see cref="WorldFile.Bake"/>).</summary>
        IEnumerator WorldBake()
        {
            var g = Game.I;
            while (g == null || g.loading) { yield return null; g = Game.I; }
            g.NewGame();
            yield return new WaitForSeconds(0.3f);
            while (g.loading) yield return null;
            var t0 = Time.realtimeSinceStartup;
            try
            {
                var t = g.house.terrain;
                var map = WorldFile.Bake(dir, t, t.GetComponent<Landmarks>(), s => log.WriteLine(s));
                // город по умолчанию — в карту: дома долины со всеми этажами и каждой вещью, семьи (игра начинается с него)
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "town.foxtown"), SaveSystem.ToJson(g, false));
                // следы вещей (клетки 1 м, этаж) — для плана домов на карте (Tools/townmap.py): сама вещь — в town.foxtown
                var sb = new System.Text.StringBuilder("[");
                for (int fi = 0; fi < g.furniture.Count; fi++)
                {
                    var f = g.furniture[fi]; if (f == null || f.def == null) continue;
                    var sz = Furniture.Size(f.def, f.rot);
                    if (sb.Length > 1) sb.Append(',');
                    sb.Append($"{{\"id\":\"{f.def.id}\",\"name\":\"{f.def.name}\",\"x\":{f.anchor.x},\"z\":{f.anchor.y},\"w\":{sz.x},\"d\":{sz.y},\"level\":{f.level},\"rot\":{f.rot}}}");
                }
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "town_items.json"), sb.Append(']').ToString());
                map.sha256 = WorldFile.ComputeChecksums(dir);
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "world.json"), JsonUtility.ToJson(map));
                WorldFile.Validate(dir);
                log.WriteLine("КАРТА МИРА город: town.foxtown. Комплект проверен.");
            }
            catch (System.Exception e)
            {
                log.WriteLine("КАРТА МИРА ошибка " + e);
                Application.Quit(1);
                yield break;
            }
            log.WriteLine($"КАРТА МИРА готова за {Time.realtimeSinceStartup - t0:0.0} с");
            Application.Quit();
        }

        /// <summary>«-foxmap папка»: карта острова из плана (<see cref="WorldMap"/>) — без облёта, сразу после загрузки меню.</summary>
        IEnumerator MapOnly()
        {
            var g = Game.I;
            while (g == null || g.loading) { yield return null; g = Game.I; }
            yield return null;
            var t0 = Time.realtimeSinceStartup;
            try { WorldMap.Run(dir, s => log.WriteLine(s)); }
            catch (System.Exception e) { log.WriteLine("КАРТА ошибка " + e); }
            log.WriteLine($"КАРТА готова за {Time.realtimeSinceStartup - t0:0.0} с");
            Application.Quit();
        }

        IEnumerator IslandOnly()
        {
            var g = Game.I;
            while (g == null || g.loading) { yield return null; g = Game.I; }
            g.NewGame();
            yield return new WaitForSeconds(0.3f);
            while (g.loading) yield return null;
            g.PlayFamily(0);
            yield return new WaitForSeconds(1f);
            log.WriteLine($"ОСТРОВ старт: {g.house.terrain.Stats}");
            yield return IslandTour();
            Application.Quit();
        }

        static Vector2 Spot(string name) => Landmarks.Spots.TryGetValue(name, out var p) ? p : Island.CapitalC;

        IEnumerator IslandTour()
        {
            var g = Game.I;
            {
                float m0 = g.minutes;
                var w = g.weather;
                bool lk = w.locked;
                w.locked = true;
                int sp0 = g.speedIndex;
                g.SetSpeed(0);
                g.ui.infoOpen = false;
                g.minutes = (1 * 7 + 3) * 1440f + 12.5f * 60f;
                w.Set(WeatherKind.Clear); w.Snap();
                var stops = new (string name, Vector2 p, float dist, float pitch, float yaw)[]
                {
                    ("60_island_top", new Vector2(Town.MinX + Town.W * 0.5f, Town.MinZ + Town.H * 0.5f), 1500f, 89f, 0f),
                    ("60b_island_oblique", new Vector2(Town.MinX + Town.W * 0.5f, Town.MinZ + Town.H * 0.40f), 1000f, 50f, 0f),
                    ("61_capital", Island.CapitalC, 120f, 50f, 15f),
                    ("62_lake", Island.LakeC, 150f, 48f, 0f),
                    ("63_frostpeak", Island.FrostC + new Vector2(0, -60f), 140f, 38f, 0f),
                    ("64_fields", Island.FieldsC, 120f, 50f, 20f),
                    ("65_mosslight", Island.MossC, 70f, 42f, 30f),
                    ("66_elderwood", Island.ElderC, 90f, 40f, 10f),
                    ("67_cape", Island.CapeC, 110f, 42f, 250f),
                    ("68_sunshell", Island.SunC, 110f, 45f, 0f),
                    ("69_blossom", Island.BlossomC, 90f, 42f, 0f),
                    ("70_valley_edge", new Vector2(175f, 10f), 110f, 45f, 90f),
                    ("71_square", Landmarks.Square, 55f, 30f, 200f),
                    ("72_capital_far", Landmarks.Square + new Vector2(30f, -60f), 190f, 28f, 340f),
                    ("73_harbor", Spot("гавань"), 80f, 30f, 180f),
                    ("74_lighthouse", Spot("маяк"), 45f, 22f, 250f),
                    ("75_stilts", Spot("сваи"), 60f, 30f, 270f),
                    ("76_treehouses", Spot("корни"), 55f, 25f, 30f),
                    ("77_mushrooms", Spot("рынок"), 55f, 32f, 0f),
                    ("78_crystals", Spot("кристаллы"), 45f, 28f, 140f),
                    ("79_observatory", Spot("обсерватория"), 60f, 25f, 160f),
                    ("80_ruins", Spot("руины"), 45f, 30f, 200f),
                    ("81_blossom_tree", Spot("сакура"), 55f, 22f, 60f),
                    ("82_farm", Spot("ферма"), 70f, 30f, 200f),
                    ("83_beach", Spot("пляж"), 60f, 30f, 0f),
                    ("84_sky_islets", Island.M(0.12f, 0.22f), 170f, 12f, 320f),
                    ("85_frost_village", Spot("приют"), 60f, 30f, 0f),
                    ("87_meadow_life", new Vector2(240f, 60f), 45f, 24f, 60f),
                    ("93_highlands", Island.M(0.66f, 0.58f), 120f, 30f, 200f),
                    ("94_birchwood", Island.M(0.38f, 0.31f), 90f, 32f, 30f),
                    ("95_mountains_side", Island.M(0.52f, 0.28f), 260f, 18f, 0f),
                    ("96_island_low", Island.M(0.5f, 0.98f), 700f, 22f, 0f),
                    ("88_stone_circle", Spot("круг"), 40f, 26f, 30f),
                    ("89_chapel", Spot("часовня"), 45f, 26f, 200f),
                    ("90_wizard_tower", Spot("башня"), 60f, 20f, 120f),
                    ("91_campsite", Spot("стоянка"), 30f, 30f, 0f),
                    ("92_tram", new Vector2(205f, -90f), 60f, 30f, 300f),
                    ("97_tram_slope", Spot("рельсы на склоне"), 32f, 20f, 60f),
                    ("98_station", Spot("станция Красная линия"), 28f, 30f, 120f),
                    ("98b_station_blue", Spot("станция Синяя линия"), 40f, 35f, 300f),
                    ("99_balloon_port", Spot("причал шаров"), 60f, 14f, 30f),
                    ("9a_spring", Spot("родник"), 28f, 35f, 0f),
                    ("9b_creek_outflow", new Vector2(-150f, -121f), 70f, 40f, 0f),
                    ("9b2_valley_creek", new Vector2(-40f, -62f), 45f, 45f, 0f),
                    ("9b3_creek_north", new Vector2(-78f, 50f), 55f, 42f, 200f),
                    ("9b4_creek_valley", new Vector2(-45f, 5f), 130f, 62f, 0f),
                    ("9f_tunnel", Spot("тоннель"), 22f, 18f, Landmarks.TunnelYaw),
                    ("9g_crossing", Spot("переезд"), 30f, 35f, 40f),
                    ("9c_horizon_sw", new Vector2(Island.X0 + 40f, Island.Z0 + 60f), 60f, 6f, 225f),
                    ("9c2_horizon_ne", new Vector2(Island.X1 - 60f, Island.Z1 - 40f), 80f, 8f, 45f),
                    ("9d_lod_ground", Island.M(0.45f, 0.5f), 40f, 10f, 30f),
                    ("9d2_lod_mid", Island.M(0.6f, 0.45f), 160f, 22f, 300f),
                    ("86_night_square", Landmarks.Square, 70f, 32f, 200f),
                };
                // постройки острова собираются по одной за кадр — ждём, пока все встанут
                for (int i = 0; i < 400 && Landmarks.BuiltCount < Landmarks.PlannedCount; i++) yield return null;
                log.WriteLine($"ОСТРОВ карта: {Island.MapBuildMs:0} мс");
                log.WriteLine($"ОСТРОВ постройки: {Landmarks.BuiltCount} из {Landmarks.PlannedCount}, ориентиров {Landmarks.Spots.Count}");
                try
                {
                    var t0g = Time.realtimeSinceStartup;
                    WorldGraph.SavePng(System.IO.Path.Combine(dir, "worldgraph.png"));
                    var desc = WorldGraph.Describe();
                    System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "worldgraph.txt"), desc);
                    foreach (var l in desc.Split((char)10)) if (l.Trim().Length > 0) log.WriteLine("ГРАФ " + l.Trim());
                    foreach (var p in WorldPlan.Check()) log.WriteLine($"ГРАФ проблема: {p.id}. [{(p.sev >= 2 ? "!!" : "!")}] {p.kind}: {p.text}");
                    log.WriteLine($"ГРАФ картинка за {(Time.realtimeSinceStartup - t0g):0.0} с");
                    for (float d = 0; d < Town.Creek.Length; d += 8f)
                    {
                        var cp = Town.Creek.PointAt(d);
                        log.WriteLine($"РУЧЕЙ {d:0}: {cp.x:0},{cp.y:0} уровень {Town.CreekLevel(d):0.00} земля {Town.Height(cp.x, cp.y):0.00} вокселы {g.house.terrain.HeightAt(cp.x, cp.y):0.00} природа {Town.Natural(cp.x, cp.y):0.00}");
                    }
                    foreach (var wy in Island.Waterways)
                    {
                        var sbw = new System.Text.StringBuilder($"РЕКА {wy.name}: {wy.p.Length} точек, исток {wy.p[0].x:0},{wy.p[0].y:0} ур. {wy.surf[0]:0.0}, устье {wy.p[wy.p.Length - 1].x:0},{wy.p[wy.p.Length - 1].y:0} ур. {wy.surf[wy.surf.Length - 1]:0.0}; ");
                        for (int i = 0; i < wy.p.Length; i += Mathf.Max(1, wy.p.Length / 6)) sbw.Append($" [{wy.p[i].x:0},{wy.p[i].y:0} ур {wy.surf[i]:0.0} земля {Town.Height(wy.p[i].x, wy.p[i].y):0.0}]");
                        log.WriteLine(sbw.ToString());
                    }
                    // поперечный разрез у рельсов: высота земли по обе стороны и расстояние до рельсов
                    foreach (var tl in WorldGraph.Trams)
                        for (int si = 1; si < 6; si++)
                        {
                            int i = tl.pts.Length * si / 6;
                            var pc = tl.pts[i]; var dd = tl.pts[Mathf.Min(i + 1, tl.pts.Length - 1)] - tl.pts[Mathf.Max(0, i - 1)];
                            var nrm = new Vector2(dd.z, -dd.x).normalized;
                            var sb = new System.Text.StringBuilder($"РАЗРЕЗ {tl.name} {pc.x:0},{pc.z:0} рельсы {pc.y:0.0}:");
                            for (int o = -10; o <= 10; o += 2)
                            {
                                var q = new Vector2(pc.x, pc.z) + nrm * o;
                                sb.Append($" {o}:{Town.Height(q.x, q.y):0.0}/{WorldGraph.RailDist(q.x, q.y):0.0}/{g.house.terrain.HeightAt(q.x, q.y):0.0}");
                            }
                            log.WriteLine(sb.ToString());
                        }
                }
                catch (System.Exception e) { log.WriteLine("ГРАФ ошибка " + e); }
                foreach (var st in stops)
                {
                    if (worldQuick && !st.name.StartsWith("60") && !st.name.StartsWith("9")) continue;
                    if (st.name.StartsWith("86")) { g.minutes = (1 * 7 + 3) * 1440f + 21.6f * 60f; }
                    g.cam.Follow(null);
                    CameraRig.Overview = st.dist > CameraRig.MaxDist;
                    g.cam.target = new Vector3(st.p.x, 0, st.p.y); g.cam.dist = st.dist; g.cam.pitch = st.pitch; g.cam.yaw = st.yaw;
                    float t0 = Time.realtimeSinceStartup; int f0 = Time.frameCount;
                    VoxelTerrain.MaxUpdateMs = VoxelTerrain.MaxFoliageMs = 0; float maxDt = 0;
                    while (Time.realtimeSinceStartup - t0 < 5.5f) { yield return null; maxDt = Mathf.Max(maxDt, Time.unscaledDeltaTime); }
                    log.WriteLine($"ОСТРОВ кадры: самый долгий {maxDt * 1000f:0} мс, земля {VoxelTerrain.MaxUpdateMs:0} мс, растения {VoxelTerrain.MaxFoliageMs:0} мс; {VoxelTerrain.SlowPage}; {VoxelTerrain.SlowFill}; {VoxelTerrain.SlowTile}");
                    VoxelTerrain.SlowPageMs = VoxelTerrain.SlowFillMs = VoxelTerrain.SlowTileMs = 0;
                    float fps = (Time.frameCount - f0) / Mathf.Max(0.01f, Time.realtimeSinceStartup - t0);
                    log.WriteLine($"ОСТРОВ {st.name}: зона {Island.ZoneNames[Island.ZoneAt(st.p.x, st.p.y)]}, высота {Town.Height(st.p.x, st.p.y):0.0} м, {g.house.terrain.Stats}, FPS при подгрузке {fps:0}");
                    yield return Shot(st.name);
                }
                // проверка подгрузки на ходу: камера летит низко 40 м/с, снимки по пути (дыр между видами быть не должно)
                {
                    g.minutes = (1 * 7 + 3) * 1440f + 12.5f * 60f;
                    CameraRig.Overview = false;
                    var a = Island.M(0.3f, 0.55f); var b = Island.M(0.62f, 0.5f);
                    g.cam.dist = 45f; g.cam.pitch = 16f; g.cam.yaw = 90f;
                    float t0 = Time.realtimeSinceStartup; int shot = 0;
                    while (true)
                    {
                        float tt = Time.realtimeSinceStartup - t0, k = Mathf.Clamp01(tt * 40f / (b - a).magnitude);
                        var p = Vector2.Lerp(a, b, k);
                        g.cam.target = new Vector3(p.x, 0, p.y);
                        if (tt > 1.5f * (shot + 1) && shot < 4) { shot++; yield return Shot("9e_motion_" + shot); }
                        if (k >= 1f || tt > 9f) break;
                        yield return null;
                    }
                    log.WriteLine($"ОСТРОВ на ходу: {g.house.terrain.Stats}");
                }
                CameraRig.Overview = false;
                g.minutes = m0;
                w.locked = lk;
                g.SetSpeed(sp0);
                g.cam.dist = 20f; g.cam.pitch = 45f;
            }
        }
    }
}

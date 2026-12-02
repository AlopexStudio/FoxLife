using System.Collections;
using UnityEngine;

namespace FoxLife
{
    /// <summary>Облёт острова: вид сверху и зоны («-foxisland папка» — только он, около минуты).</summary>
    public partial class AutoShots
    {
        bool islandOnly;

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
                    ("60_island_top", new Vector2(Town.MinX + Town.W * 0.5f, Town.MinZ + Town.H * 0.5f), 3000f, 89f, 0f),
                    ("60b_island_oblique", new Vector2(Town.MinX + Town.W * 0.5f, Town.MinZ + Town.H * 0.42f), 1500f, 50f, 0f),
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
                };
                foreach (var st in stops)
                {
                    g.cam.Follow(null);
                    CameraRig.Overview = st.dist > CameraRig.MaxDist;
                    g.cam.target = new Vector3(st.p.x, 0, st.p.y); g.cam.dist = st.dist; g.cam.pitch = st.pitch; g.cam.yaw = st.yaw;
                    float t0 = Time.realtimeSinceStartup; int f0 = Time.frameCount;
                    yield return new WaitForSecondsRealtime(4f);
                    float fps = (Time.frameCount - f0) / Mathf.Max(0.01f, Time.realtimeSinceStartup - t0);
                    log.WriteLine($"ОСТРОВ {st.name}: зона {Island.ZoneNames[Island.ZoneAt(st.p.x, st.p.y)]}, высота {Town.Height(st.p.x, st.p.y):0.0} м, {g.house.terrain.Stats}, FPS при подгрузке {fps:0}");
                    yield return Shot(st.name);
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

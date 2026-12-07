using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// «-foxspots папка»: снимки мест для проверки глазами. Без файла — все проблемы плана (<see cref="WorldPlan.Check"/>)
    /// и выборка мест, где чаще всего бывают огрехи: станции, порталы тоннелей, ступеньки, мосты, огороды, стоянки,
    /// корабли у причалов, перекаты ручьёв. С файлом <c>spots.txt</c> в папке — только его строки
    /// «имя x z [дальность наклон поворот]».
    /// </summary>
    public partial class AutoShots
    {
        bool spotsOnly;

        struct ReviewSpot { public string name; public Vector2 p; public float dist, pitch, yaw; public string note; }

        static List<ReviewSpot> ReviewSpots(string file)
        {
            var res = new List<ReviewSpot>();
            if (File.Exists(file))
            {
                foreach (var line in File.ReadAllLines(file))
                {
                    var s = line.Trim();
                    if (s.Length == 0 || s.StartsWith("#")) continue;
                    var f = s.Split(new[] { ' ', '\t' }, System.StringSplitOptions.RemoveEmptyEntries);
                    if (f.Length < 3) continue;
                    float F(int i, float def) => f.Length > i && float.TryParse(f[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;
                    res.Add(new ReviewSpot { name = f[0], p = new Vector2(F(1, 0), F(2, 0)), dist = F(3, 30f), pitch = F(4, 40f), yaw = F(5, 30f), note = "" });
                }
                return res;
            }
            void Add(string name, Vector2 p, string note, float dist = 30f, float pitch = 40f)
            {
                float yaw = Mathf.Repeat(p.x * 7.3f + p.y * 3.1f, 360f);
                res.Add(new ReviewSpot { name = name, p = p, dist = dist, pitch = pitch, yaw = yaw, note = note });
            }
            foreach (var pr in WorldPlan.Check())
                if (!float.IsNaN(pr.p.x) && res.Count < 40) Add("проблема_" + pr.id, pr.p, pr.text);
            var count = new Dictionary<string, int>();
            foreach (var s in Landmarks.Sites)
            {
                string k = s.kind;
                int limit = k == "Stairs" ? 10 : k == "Garden" || k == "Campsite" || k == "Ship" || k == "Bridge" || k == "WoodPile" ? 4 : 0;
                if (limit == 0) continue;
                count.TryGetValue(k, out int c);
                if (c >= limit) continue;
                count[k] = c + 1;
                Add(k + "_" + c, s.p, $"{k} в {s.p.x:0},{s.p.y:0}", k == "Ship" ? 40f : 26f);
            }
            foreach (var t in WorldGraph.Trams)
            {
                foreach (var st in t.stations) Add("станция", new Vector2(st.pos.x, st.pos.z), $"{t.name}: станция {st.name}", 34f, 45f);
                for (int i = 1; i < t.pts.Length; i++)
                    if ((t.mode[i] == 2) != (t.mode[i - 1] == 2)) Add("тоннель", new Vector2(t.pts[i].x, t.pts[i].z), $"{t.name}: портал тоннеля", 34f, 35f);
            }
            // ручей долины: исток, перекаты и устье — вода не должна обрываться ступенькой
            for (float d = 0; d <= Town.Creek.Length; d += Mathf.Max(20f, Town.Creek.Length / 6f))
            {
                var cp = Town.Creek.PointAt(d);
                Add("ручей", cp, $"ручей {d:0} м: уровень {Town.CreekLevel(d):0.00}, земля {Town.Height(cp.x, cp.y):0.00}", 22f, 38f);
            }
            return res;
        }

        IEnumerator SpotsOnly()
        {
            var g = Game.I;
            while (g == null || g.loading) { yield return null; g = Game.I; }
            g.NewGame();
            yield return new WaitForSeconds(0.3f);
            while (g.loading) yield return null;
            g.PlayFamily(0);
            g.SetSpeed(0);
            g.ui.infoOpen = false;
            g.minutes = (1 * 7 + 3) * 1440f + 12.5f * 60f;
            g.weather.locked = true; g.weather.Set(WeatherKind.Clear); g.weather.Snap();
            for (int i = 0; i < 400 && Landmarks.BuiltCount < Landmarks.PlannedCount; i++) yield return null;
            var spots = ReviewSpots(Path.Combine(dir, "spots.txt"));
            log.WriteLine($"СНИМКИ мест: {spots.Count}");
            for (int i = 0; i < spots.Count; i++)
            {
                var s = spots[i];
                g.cam.Follow(null);
                CameraRig.Overview = s.dist > CameraRig.MaxDist;
                g.cam.target = new Vector3(s.p.x, Mathf.Max(0f, Town.Height(s.p.x, s.p.y)), s.p.y); g.cam.dist = s.dist; g.cam.pitch = s.pitch; g.cam.yaw = s.yaw;
                float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < 2.5f) yield return null;
                string file = $"s{i:000}_{s.name}";
                log.WriteLine($"СНИМОК {file}: {s.p.x:0},{s.p.y:0} {s.note}");
                yield return Shot(file);
            }
            Application.Quit();
        }
    }
}

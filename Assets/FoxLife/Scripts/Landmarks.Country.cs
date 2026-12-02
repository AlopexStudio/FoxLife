using System;
using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Сельская жизнь острова между большими ориентирами: хутора с огородами и ульями, стоянки с костром, каменные круги,
    /// часовня, башня волшебника, рыбацкие хижины у озера, указатели и статуи у дорог, трамвай между долиной,
    /// столицей и пляжем. Чтобы между чудесами не было пустоты: куда ни глянь — что-то живёт.
    /// </summary>
    public partial class Landmarks
    {
        static readonly List<Vector2> hamlets = new List<Vector2>();

        static void PlanCountry()
        {
            hamlets.Clear();
            int seed = 5000;
            // хутора: перебираем остров сеткой ~70 м со сдвигом и берём места на суше рядом с дорогами
            for (float gx = Island.X0 + 40f; gx < Island.X1 - 40f; gx += 70f)
                for (float gz = Island.Z0 + 40f; gz < Island.Z1 - 40f; gz += 70f)
                {
                    int ix = Mathf.RoundToInt(gx), iz = Mathf.RoundToInt(gz);
                    var c = new Vector2(gx + (Hs(ix, iz, 1) - 0.5f) * 50f, gz + (Hs(ix, iz, 2) - 0.5f) * 50f);
                    var zone = Island.ZoneAt(c.x, c.y);
                    if (zone != Zone.Meadow && zone != Zone.Fields && zone != Zone.Blossom && zone != Zone.Coast && zone != Zone.Frostpeak && zone != Zone.Cape && zone != Zone.Crystal && zone != Zone.Highlands && zone != Zone.Birchwood) continue;
                    if (zone == Zone.Frostpeak && G(c) > 24f) continue;
                    if (Island.ValleyWeight(c.x, c.y) > 0f || !Ok(c, 16f) || Hs(ix, iz, 3) < 0.25f) continue;
                    // на крутом склоне хутор не ставим: ищем рядом площадку поровнее
                    c = Best(c, 30f, ix * 31 + iz, q => Ok(q, 14f) ? -Slope(q) : -9999f, 40);
                    if (Slope(c) > 3f) continue;
                    bool nearSettle = false;
                    foreach (var st in Island.Settlements) if ((st.c - c).magnitude < st.r + 35f) nearSettle = true;
                    if (nearSettle) continue;
                    bool close = false;
                    foreach (var h in hamlets) if ((h - c).magnitude < 75f) close = true;
                    if (close) continue;
                    hamlets.Add(c);
                    PlanHamlet(c, zone, seed); seed += 50;
                }
            // особые места
            var circle = Best(Island.M(0.30f, 0.20f), 140f, 5101, q => (Island.ZoneAt(q.x, q.y) == Zone.Meadow || Island.ZoneAt(q.x, q.y) == Zone.Blossom || Island.ZoneAt(q.x, q.y) == Zone.Birchwood) && Ok(q, 9f) ? G(q) : -9999f);
            Add(circle, 10f, l => l.StoneCircle(circle, 5101));
            var circle2 = Best(Island.M(0.70f, 0.62f), 120f, 5102, q => Island.ZoneAt(q.x, q.y) == Zone.Highlands && Ok(q, 9f) ? G(q) : -9999f);
            Add(circle2, 10f, l => l.StoneCircle(circle2, 5102));
            Spots["круг"] = circle;
            var chapel = Best(Island.M(0.40f, 0.43f), 90f, 5103, q => Ok(q, 8f) && Island.RoadDist(q.x, q.y) > 8f ? -Island.RoadDist(q.x, q.y) : -9999f);
            Add(chapel, 8f, l => l.Chapel(chapel, FaceYaw(RoadDir(chapel))));
            Spots["часовня"] = chapel;
            var tower = Best(Island.M(0.66f, 0.36f), 110f, 5104, q => Ok(q, 7f) && Island.ZoneAt(q.x, q.y) != Zone.Mosslight ? G(q) : -9999f);
            Add(tower, 6f, l => l.WizardTower(tower));
            Spots["башня"] = tower;
            // стоянки с костром: в перелесках, у воды
            for (int i = 0; i < 4; i++)
            {
                int sd = 5200 + i;
                var camp = Best(Island.M(0.2f + i * 0.2f, 0.45f + (i % 2) * 0.2f), 160f, sd, q => Ok(q, 7f) && Island.ZoneAt(q.x, q.y) != Zone.Capital && Island.ValleyWeight(q.x, q.y) == 0f
                    ? -Mathf.Min(Island.StreamDist(q.x, q.y), Island.LakeDist(q.x, q.y) * 60f) * 0.2f + Mathf.PerlinNoise(q.x * 0.011f + 31f, q.y * 0.011f + 7f) * 20f : -9999f);
                Add(camp, 6f, l => l.Campsite(camp, sd));
                if (i == 0) Spots["стоянка"] = camp;
            }
            // рыбацкие хижины по берегу озера
            for (int i = 0; i < 3; i++)
            {
                float ang = 40f + i * 115f;
                var d = Dir(ang);
                var p = Island.LakeC + new Vector2(d.x * 112f, d.y * 67f) * 1.12f;
                p = Best(p, 25f, 5300 + i, q => Ok(q, 4.5f) && Island.LakeDist(q.x, q.y) < 1.3f ? -Island.LakeDist(q.x, q.y) : -9999f);
                if (Overlaps(p, 4.5f)) continue;
                var toLake = (Island.LakeC - p).normalized; int sd = 5300 + i;
                Add(p, 4.5f, l => l.House(p, FaceYaw(toLake), sd, HouseKind.Keeper));
                var pier = p + toLake * 6f;
                Add(pier + toLake * 6f, 1.5f, l => l.Pier(pier, toLake, 12f, 2f, false));
            }
            // указатели и статуи у дорог
            int signs = 0;
            foreach (var r in Island.Roads)
            {
                var p = r[0] + (r[1] - r[0]).normalized * 6f;
                var side = new Vector2((r[1] - r[0]).normalized.y, -(r[1] - r[0]).normalized.x) * 3.5f;
                var sp = p + side;
                if (!Ok(sp, 1f) || Island.ValleyWeight(sp.x, sp.y) > 0.5f) continue;
                float yaw = FaceYaw(-side.normalized); int sd = 5400 + signs++;
                Add(sp, 1f, l => l.Signpost(sp, yaw, sd));
            }
            for (int i = 0; i < 5; i++)
            {
                var r = Island.Roads[(i * 3) % Island.Roads.Length];
                int k = Mathf.Min(r.Length - 2, 1 + i % 2);
                var mid = Vector2.Lerp(r[k], r[k + 1], 0.5f);
                var side = new Vector2((r[k + 1] - r[k]).normalized.y, -(r[k + 1] - r[k]).normalized.x) * 4.5f;
                var sp = mid + side;
                if (!Ok(sp, 2f)) continue;
                float yaw = FaceYaw(-side.normalized); bool reading = i % 2 == 0;
                Add(sp, 2f, l => Props.FoxStatue(l.root, V(sp.x, G(sp) - 0.1f, sp.y), yaw, reading));
            }
            PlanTram();
        }

        static float Slope(Vector2 p)
        {
            float a = G(p.x - 6f, p.y), b = G(p.x + 6f, p.y), c = G(p.x, p.y - 6f), d = G(p.x, p.y + 6f), e = G(p);
            return Mathf.Max(Mathf.Max(Mathf.Abs(a - e), Mathf.Abs(b - e)), Mathf.Max(Mathf.Abs(c - e), Mathf.Abs(d - e)));
        }

        static Vector2 RoadDir(Vector2 p)
        {
            const float e = 3f;
            var g = new Vector2(Island.RoadDist(p.x + e, p.y) - Island.RoadDist(p.x - e, p.y), Island.RoadDist(p.x, p.y + e) - Island.RoadDist(p.x, p.y - e));
            return g.sqrMagnitude < 1e-6f ? Vector2.down : -g.normalized;
        }

        static void PlanHamlet(Vector2 c, Zone zone, int seed)
        {
            var kind = zone == Zone.Blossom ? HouseKind.Cottage : zone == Zone.Frostpeak || zone == Zone.Highlands ? HouseKind.Chalet : zone == Zone.Coast || zone == Zone.Cape ? HouseKind.Keeper : HouseKind.Farm;
            var face = RoadDir(c);
            int n = 1 + (int)(Hs(seed, 1, 1) * 3f);
            var homes = new List<Vector2>();
            for (int i = 0; i < n; i++)
            {
                var p = i == 0 ? c : c + Dir(Hs(seed, i, 2) * 360f) * (11f + Hs(seed, i, 3) * 6f);
                if (!Ok(p, 4.6f)) continue;
                float yaw = FaceYaw(face) + (Hs(seed, i, 4) - 0.5f) * 50f; int sd = seed + i;
                Add(p, 4.6f, l => l.House(p, yaw, sd, kind));
                homes.Add(p);
            }
            if (homes.Count == 0) return;
            // огород за домом
            var gp = homes[0] - face * 10f + new Vector2(face.y, -face.x) * (Hs(seed, 5, 5) - 0.5f) * 8f;
            if (Ok(gp, 4.5f)) { float gy = FaceYaw(face) + (Hs(seed, 6, 6) - 0.5f) * 20f; int sd = seed + 10; Add(gp, 4.5f, l => l.Garden(gp, gy, sd)); }
            // ульи, дрова, колодец
            var xp = homes[0] + new Vector2(face.y, -face.x) * 8f + face * 2f;
            if (Ok(xp, 2.5f))
            {
                int sd = seed + 20; float r = Hs(seed, 7, 7);
                if (r < 0.35f) Add(xp, 2.5f, l => l.Beehives(xp, sd));
                else if (r < 0.7f) Add(xp, 2.5f, l => l.WoodPile(xp, FaceYaw(face), sd));
                else Add(xp, 2.5f, l => Props.Well(l.root, V(xp.x, G(xp), xp.y), FaceYaw(face)));
            }
        }

        // ================= постройки =================

        public void Garden(Vector2 p, float yaw, int seed)
        {
            float y0 = Ground(p, 8f, 6f, yaw, out float low);
            y0 = Mathf.Round((y0 + low) * 0.5f * 4f) / 4f;
            var v = new Vox(V(-4.5f, -1.5f, -3.5f), V(4.5f, 1.5f, 3.5f), 0.25f, seed);
            var soil = H("#8E6A4E");
            v.Box(V(-4f, -1.5f, -3f), V(4f, 0f, 3f), soil);
            var crops = new[] { H("#6FB04F"), H("#9ACB5A"), H("#E8873E"), H("#D9534F"), H("#B98BE0") };
            for (int row = 0; row < 5; row++)
            {
                float z = -2.4f + row * 1.2f;
                var crop = Pick(crops, seed + row, 1);
                bool big = crop == crops[2]; // тыквы
                for (float x = -3.4f; x <= 3.4f; x += big ? 1.1f : 0.5f)
                    if (Hs(seed, (int)(x * 4), row) < 0.85f)
                    {
                        if (big) v.Ball(V(x, 0.3f, z), new Vector3(0.38f, 0.3f, 0.38f), q => crop);
                        else v.Box(V(x - 0.15f, 0f, z - 0.2f), V(x + 0.15f, 0.3f + Hs(seed, (int)(x * 4), row + 9) * 0.3f, z + 0.2f), crop);
                    }
            }
            // плетень
            v.Shape(V(-4.3f, 0f, -3.3f), V(4.3f, 0.9f, 3.3f), q => Mathf.Abs(q.x) > 4f || Mathf.Abs(q.z) > 3f,
                q => (Mathf.Abs(q.z) < 0.6f && q.z < 0 && q.x < -3.9f) ? (Color?)null : q.y > 0.6f || Mathf.Repeat(q.x + q.z, 1f) < 0.25f ? WoodDark : (Color?)null);
            // пугало
            v.Seg(V(0, 0, 0.6f), V(0, 1.4f, 0.6f), 0.08f, WoodDark);
            Mesh(v, "Огород", V(p.x, y0, p.y), yaw);
            var s = new Vox(V(-1f, 0f, -0.5f), V(1f, 2.6f, 0.5f), 0.125f, seed + 1);
            s.Seg(V(0, 0, 0), V(0, 1.9f, 0), 0.07f, WoodDark);
            s.Box(V(-0.8f, 1.35f, -0.05f), V(0.8f, 1.45f, 0.05f), WoodDark);
            s.Box(V(-0.35f, 1.0f, -0.18f), V(0.35f, 1.55f, 0.18f), Pick(new[] { H("#5A8FC2"), H("#D9534F"), H("#E0B04E") }, seed, 3));
            s.Ball(V(0, 1.75f, 0), 0.2f, H("#E8C25E"));
            s.Cyl(V(0, 1.9f, 0), 0.35f, 0.1f, H("#B88A52")); s.Cyl(V(0, 2f, 0), 0.18f, 0.25f, H("#B88A52"));
            var q2 = Quaternion.Euler(0, yaw, 0) * V(1.2f, 0, 0.6f);
            Mesh(s, "Пугало", V(p.x + q2.x, y0, p.y + q2.z), yaw + 15f);
        }

        public void Beehives(Vector2 p, int seed)
        {
            var v = new Vox(V(-2.5f, -0.5f, -1.5f), V(2.5f, 1.6f, 1.5f), 0.125f, seed);
            for (int i = 0; i < 3; i++)
            {
                float x = -1.6f + i * 1.6f + (Hs(seed, i, 1) - 0.5f) * 0.4f;
                v.Box(V(x - 0.45f, -0.5f, -0.45f), V(x + 0.45f, 0.2f, 0.45f), WoodDark);
                v.Box(V(x - 0.4f, 0.2f, -0.4f), V(x + 0.4f, 1.1f, 0.4f), q => Mathf.Repeat(q.y, 0.3f) < 0.125f ? H("#E0B04E") : Pick(new[] { White, H("#BFE3EC"), H("#F2CFC6") }, seed + i, 2));
                v.Box(V(x - 0.5f, 1.1f, -0.5f), V(x + 0.5f, 1.25f, 0.5f), H("#B65A45"));
                v.Box(V(x - 0.15f, 0.25f, -0.42f), V(x + 0.15f, 0.35f, -0.38f), H("#3A3432"));
            }
            Mesh(v, "Ульи", V(p.x, Mathf.Round(G(p) * 4f) / 4f, p.y), Hs(seed, 5, 5) * 360f);
        }

        public void WoodPile(Vector2 p, float yaw, int seed)
        {
            var v = new Vox(V(-1.8f, -0.5f, -1f), V(1.8f, 1.6f, 1f), 0.125f, seed);
            for (int row = 0; row < 4; row++)
                for (int i = 0; i < 7 - row; i++)
                {
                    float x = -1.3f + i * 0.4f + row * 0.2f, y = 0.2f + row * 0.36f;
                    v.Seg(V(x, y, -0.7f), V(x, y, 0.7f), 0.18f, q => Mathf.Abs(q.z) > 0.6f ? H("#E3C49A") : H("#8A6142"));
                }
            Mesh(v, "Поленница", V(p.x, Mathf.Round(G(p) * 4f) / 4f - 0.1f, p.y), yaw + 90f);
        }

        public void StoneCircle(Vector2 p, int seed)
        {
            float y0 = Mathf.Round(G(p) * 4f) / 4f;
            var v = new Vox(V(-8f, -2f, -8f), V(8f, 5f, 8f), 0.25f, seed);
            for (int i = 0; i < 9; i++)
            {
                var a = Dir(i * 40f + Hs(seed, i, 1) * 10f) * (5.8f + Hs(seed, i, 2) * 0.8f);
                float h = 2.2f + Hs(seed, i, 3) * 1.8f, w = 0.7f + Hs(seed, i, 4) * 0.4f;
                float lean = (Hs(seed, i, 5) - 0.5f) * 0.6f;
                v.Seg(V(a.x, -1.5f, a.y), V(a.x + lean, h, a.y + lean * 0.5f), w, q => q.y > 0.6f && q.y < 1.1f && Mathf.Repeat(q.x + q.z, 0.8f) < 0.25f ? Vox.Glow(H("#9FE3D6"), 0.8f) : (Color)(Hs(Mathf.FloorToInt(q.x * 4), Mathf.FloorToInt(q.y * 4), Mathf.FloorToInt(q.z * 4)) < 0.15f ? H("#8FB07A") : H("#A9A39E")), w * 0.85f);
            }
            v.Cyl(V(0, -0.5f, 0), 1.2f, 0.7f, H("#C4BDB0"));
            v.Ball(V(0, 0.45f, 0), 0.35f, Vox.Glow(H("#B48CF0"), 1f));
            Mesh(v, "Каменный круг", V(p.x, y0, p.y), 0);
        }

        public void Campsite(Vector2 p, int seed)
        {
            float y0 = Mathf.Round(G(p) * 4f) / 4f;
            var v = new Vox(V(-3f, -0.5f, -3f), V(3f, 1.2f, 3f), 0.125f, seed);
            for (int i = 0; i < 8; i++) { var a = Dir(i * 45f) * 0.75f; v.Ball(V(a.x, 0.05f, a.y), 0.22f, StoneDark); }
            v.Seg(V(-0.5f, 0.15f, -0.2f), V(0.5f, 0.15f, 0.2f), 0.09f, H("#6E4A2E")); v.Seg(V(-0.3f, 0.15f, 0.5f), V(0.3f, 0.15f, -0.5f), 0.09f, H("#6E4A2E"));
            v.Ball(V(0, 0.35f, 0), new Vector3(0.3f, 0.4f, 0.3f), q => Vox.Glow(q.y > 0.5f ? H("#FFD27A") : H("#F08A3E"), 1f));
            // брёвна-скамейки
            v.Seg(V(-2f, 0.2f, -0.9f), V(-1.6f, 0.2f, 0.9f), 0.22f, H("#8A6142"));
            v.Seg(V(0.9f, 0.2f, 1.8f), V(-0.9f, 0.2f, 2f), 0.22f, H("#8A6142"));
            var go = Mesh(v, "Костёр", V(p.x, y0, p.y), Hs(seed, 1, 1) * 360f);
            if (go != null)
            {
                var lg = new GameObject("огонь");
                lg.transform.SetParent(go.transform, false);
                lg.transform.localPosition = V(0, 0.8f, 0);
                var l = lg.AddComponent<Light>();
                l.type = LightType.Point; l.range = 9f; l.intensity = 1.6f * Props.LightK; l.color = new Color(1f, 0.7f, 0.4f); l.enabled = false;
                Props.LampLights.Add(l);
            }
            var tp = p + Dir(Hs(seed, 2, 2) * 360f) * 4f;
            var cols = new[] { "#E8504A", "#5FB3C9", "#F6D365", "#7FC97F" };
            Props.Tent(root, V(tp.x, Mathf.Round(G(tp) * 4f) / 4f, tp.y), FaceYaw((p - tp).normalized), cols[seed % cols.Length]);
        }

        public void Chapel(Vector2 p, float yaw)
        {
            float y0 = Ground(p, 7f, 11f, yaw, out float low), found = y0 - low + 0.8f;
            var v = new Vox(V(-4.5f, -found - 0.5f, -7.5f), V(4.5f, 17f, 7f), 0.25f, 31);
            v.Box(V(-3.75f, -found, -6f), V(3.75f, 0.5f, 6.25f), Stone);
            v.Box(V(-3.5f, 0.5f, -5.75f), V(3.5f, 5f, 6f), q => Mathf.Abs(q.x) > 3.25f && Mathf.Abs(q.z) > 5.5f ? Stone : White);
            for (int i = 0; i < 4; i++)
            {
                float z = -3.5f + i * 2.7f;
                foreach (var sx in new[] { -3.5f, 3.5f }) v.Paint(V(sx - 0.3f, 1.6f, z - 0.45f), V(sx + 0.3f, 3.9f, z + 0.45f), q => q.y > 3.5f && Mathf.Abs(q.z - z) > 0.2f ? White : (Color?)(Hs((int)(q.y * 4), i, 1) < 0.5f ? Vox.Glow(H("#9FC3E8"), 0.6f) : Vox.Glow(H("#F2A7C6"), 0.6f)));
            }
            v.Gable(7f, 11.75f, 5f, 0.9f, H("#5A7FA3"), H("#4E7094"), White);
            // колокольня над входом
            v.Box(V(-1.5f, 5f, -6.25f), V(1.5f, 10.5f, -3.25f), White);
            v.Erase(V(-1.2f, 8.5f, -6.3f), V(1.2f, 9.8f, -3.2f), q => Mathf.Abs(q.x) < 0.8f || Mathf.Abs(q.z + 4.75f) < 0.8f);
            v.Ball(V(0, 8.8f, -4.75f), 0.55f, Gold);
            v.Hip(3.3f, 3.3f, 10.5f, 4f, H("#5A7FA3"), H("#4E7094"), 0.15f);
            v.Shape(V(-3f, 14.4f, -5f), V(3f, 15.8f, -4.5f), q => true, q => null);
            v.Seg(V(0, 14.4f, -4.75f), V(0, 15.9f, -4.75f), 0.12f, Gold); v.Box(V(-0.5f, 15.2f, -4.85f), V(0.5f, 15.35f, -4.65f), Gold);
            v.Paint(V(-0.8f, 0.5f, -6.1f), V(0.8f, 3.2f, -5.5f), q => q.y > 2.9f ? White : (Color?)H("#8B5A35"));
            Mesh(v, "Часовня", V(p.x, y0, p.y), yaw);
        }

        public void WizardTower(Vector2 p)
        {
            float y0 = Ground(p, 6f, 6f, 0, out float low), found = y0 - low + 1f;
            var v = new Vox(V(-4.5f, -found - 0.5f, -4.5f), V(4.5f, 27f, 4.5f), 0.25f, 41);
            var stone = H("#A9A3B8"); var roof = H("#6C4FA8"); var roofB = H("#5A3F94");
            v.Cyl(V(0, -found, 0), 3.4f, found + 0.6f, StoneDark);
            v.Cyl(V(0, 0.5f, 0), 2.7f, 15f, q => ((Mathf.FloorToInt(q.y * 2f) + Mathf.FloorToInt(Mathf.Atan2(q.x, q.z) * 4f)) & 1) == 0 ? stone : Color.Lerp(stone, Color.black, 0.1f), 2.3f);
            // винтовые окошки
            for (int i = 0; i < 6; i++)
            {
                var a = Dir(i * 75f) * 2.4f; float y = 2.5f + i * 2.1f;
                v.Paint(V(a.x - 0.6f, y, a.y - 0.6f), V(a.x + 0.6f, y + 1f, a.y + 0.6f), q => Vox.Glow(H("#9FE3D6"), 1f), q => (new Vector2(q.x, q.z) - a * 1.05f).magnitude < 0.5f);
            }
            v.Cyl(V(0, 15.5f, 0), 3.2f, 0.5f, StoneDark);
            v.Cyl(V(0, 16f, 0), 3.4f, 8f, q => Mathf.Repeat(q.y * 2.2f, 1f) < 0.5f ? roof : roofB, 0.15f);
            // колпак чуть набок — сказочно
            v.Seg(V(0, 23.5f, 0), V(0.8f, 25.5f, 0.3f), 0.3f, roof, 0.08f);
            v.Ball(V(0.85f, 25.6f, 0.3f), 0.3f, Vox.Glow(H("#F6D365"), 1f));
            for (int i = 0; i < 4; i++) { var a = Dir(i * 90f + 45f) * 2.9f; v.Ball(V(a.x, 15.8f, a.y), 0.25f, Vox.Glow(H("#F6D365"), 1f)); }
            v.Paint(V(-0.7f, 0.5f, -3f), V(0.7f, 2.6f, -2f), q => q.y > 2.3f ? StoneDark : (Color?)H("#5A3F94"));
            Mesh(v, "Башня волшебника", V(p.x, y0, p.y), 0);
        }

        public void Signpost(Vector2 p, float yaw, int seed)
        {
            var v = new Vox(V(-1.2f, -0.3f, -0.3f), V(1.2f, 2.4f, 0.3f), 0.0625f, seed);
            v.Box(V(-0.06f, -0.3f, -0.06f), V(0.06f, 2.1f, 0.06f), WoodDark);
            var cols = new[] { H("#E8D2A8"), H("#D9B98A"), White };
            for (int i = 0; i < 3; i++)
            {
                float y = 1.3f + i * 0.28f, dir = (i % 2 == 0) ? 1f : -1f;
                v.Box(V(dir > 0 ? 0f : -0.95f, y, -0.04f), V(dir > 0 ? 0.95f : 0f, y + 0.2f, 0.04f), Pick(cols, seed + i, 1));
                v.Box(V(dir > 0 ? 0.95f : -1.1f, y + 0.05f, -0.03f), V(dir > 0 ? 1.1f : -0.95f, y + 0.15f, 0.03f), Pick(cols, seed + i, 1));
            }
            v.Ball(V(0, 2.15f, 0), 0.1f, Gold);
            Mesh(v, "Указатель", V(p.x, Mathf.Round(G(p) * 4f) / 4f, p.y), yaw);
        }

        // ================= трамвай =================

        static readonly List<Vector3[]> tramLines = new List<Vector3[]>();

        /// <summary>Ось дороги: точка мира, которую шум дороги (как в Island.RoadDist) переносит на ломаную.</summary>
        static Vector2 RoadAxis(Vector2 c)
        {
            var q = c;
            for (int it = 0; it < 5; it++)
                q = c - new Vector2((Mathf.PerlinNoise(q.x * 0.02f + 2f, q.y * 0.02f) - 0.5f) * 7f, (Mathf.PerlinNoise(q.x * 0.02f, q.y * 0.02f + 8f) - 0.5f) * 7f);
            return q;
        }

        static void PlanTram()
        {
            tramLines.Clear();
            foreach (int ri in new[] { 0, 1 })
            {
                var r = Island.Roads[ri];
                var pts = new List<Vector3>();
                for (int i = 0; i + 1 < r.Length; i++)
                {
                    float len = (r[i + 1] - r[i]).magnitude;
                    for (float d = 0; d < len; d += 1.5f)
                    {
                        var c = RoadAxis(Vector2.Lerp(r[i], r[i + 1], d / len));
                        float h = Mathf.Max(0.6f, Mathf.Round(G(c) * 4f) / 4f);
                        pts.Add(V(c.x, h, c.y));
                    }
                }
                // рельсы не повторяют каждую ступеньку земли: сглаживаем, но не ниже земли
                var ys = new float[pts.Count];
                for (int i = 0; i < pts.Count; i++)
                {
                    float s = 0, mx = 0; int n = 0;
                    for (int k = Mathf.Max(0, i - 4); k <= Mathf.Min(pts.Count - 1, i + 4); k++) { s += pts[k].y; n++; }
                    for (int k = Mathf.Max(0, i - 1); k <= Mathf.Min(pts.Count - 1, i + 1); k++) mx = Mathf.Max(mx, pts[k].y);
                    ys[i] = Mathf.Max(s / n, mx - 0.15f);
                }
                for (int i = 0; i < pts.Count; i++) pts[i] = V(pts[i].x, ys[i] + 0.04f, pts[i].z);
                if (pts.Count < 4) continue;
                var line = pts.ToArray();
                tramLines.Add(line);
                int seed = 6000 + ri;
                Add(new Vector2(line[0].x, line[0].z), 0f, l => l.TramLine(line, seed));
            }
        }

        public void TramLine(Vector3[] line, int seed)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color32>(); var t = new List<int>();
            var rail = H("#8E959C"); var sleeper = H("#7A5534"); var post = StoneDark;
            for (int i = 0; i + 1 < line.Length; i++)
            {
                var a = line[i]; var b = line[i + 1];
                var d = b - a; float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                var side = Quaternion.Euler(0, yaw, 0) * Vector3.right;
                var mid = (a + b) * 0.5f;
                float len = new Vector2(d.x, d.z).magnitude;
                // шпала
                IslandFoliage.Box(v, n, c, t, a + Vector3.down * 0.02f, V(2.1f, 0.12f, 0.35f), yaw, sleeper);
                foreach (var sx in new[] { -0.72f, 0.72f })
                {
                    var p0 = a + side * sx + Vector3.up * 0.1f;
                    IslandFoliage.Box(v, n, c, t, (p0 + b + side * sx + Vector3.up * 0.1f) * 0.5f - Vector3.up * 0.0f, V(0.14f, 0.14f, len + 0.05f), yaw, rail);
                }
                // над водой и ямами — опоры
                float gh = G(mid.x, mid.z);
                if (mid.y - gh > 0.8f && i % 3 == 0)
                    IslandFoliage.Box(v, n, c, t, V(mid.x, Mathf.Min(gh, -2.5f), mid.z), V(1.6f, mid.y - Mathf.Min(gh, -2.5f) - 0.05f, 0.6f), yaw, post);
            }
            // наклонные рельсы: коробки ставятся горизонтально, поэтому на подъёмах чуть «ступенчато» — издалека незаметно
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, name = "vox" };
            mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetColors(c); mesh.SetTriangles(t, 0); mesh.RecalculateBounds();
            var go = new GameObject("Трамвайные пути");
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // вагончик
            var car = TramCar(seed);
            if (car != null) { var m = car.AddComponent<TramMover>(); m.line = line; m.phase = Hs(seed, 1, 1); }
        }

        GameObject TramCar(int seed)
        {
            var body = seed % 2 == 0 ? H("#C94A3F") : H("#3D7FA6"); var cream = H("#F4E8D2");
            var v = new Vox(V(-1.5f, 0f, -4f), V(1.5f, 3.9f, 4f), 0.125f, seed);
            v.Box(V(-1.2f, 0.1f, -3.3f), V(1.2f, 0.5f, 3.3f), H("#3E4A45"));
            foreach (var sz in new[] { -2.4f, 2.4f }) foreach (var sx in new[] { -0.75f, 0.75f }) v.Seg(V(sx - 0.1f, 0.35f, sz), V(sx + 0.1f, 0.35f, sz), 0.33f, H("#2E3236"));
            v.Box(V(-1.25f, 0.5f, -3.6f), V(1.25f, 3f, 3.6f), q => q.y > 1.4f && q.y < 2.5f ? cream : body);
            for (float z = -3f; z <= 3f; z += 1.2f)
                foreach (var sx in new[] { -1.26f, 1.26f })
                    v.Paint(V(sx - 0.2f, 1.55f, z - 0.4f), V(sx + 0.2f, 2.35f, z + 0.4f), q => WarmWin);
            foreach (var sz in new[] { -3.61f, 3.61f }) v.Paint(V(-0.9f, 1.5f, sz - 0.2f), V(0.9f, 2.4f, sz + 0.2f), q => WarmWin);
            v.Box(V(-1.35f, 3f, -3.75f), V(1.35f, 3.25f, 3.75f), H("#EDE2CF"));
            v.Seg(V(0, 3.25f, -0.5f), V(0, 3.85f, 0.4f), 0.05f, H("#2E3236")); v.Box(V(-0.5f, 3.75f, 0.3f), V(0.5f, 3.85f, 0.5f), H("#2E3236"));
            v.Ball(V(0, 1f, 3.62f), 0.18f, Lamp); v.Ball(V(0, 1f, -3.62f), 0.18f, Lamp);
            return Mesh(v, "Трамвай", Vector3.zero, 0);
        }

        /// <summary>Вагончик ездит туда-обратно по линии, с остановками на концах.</summary>
        public class TramMover : MonoBehaviour
        {
            public Vector3[] line; public float phase; float[] acc; float total;
            const float Speed = 6f, Stop = 8f;
            void Start()
            {
                acc = new float[line.Length];
                for (int i = 1; i < line.Length; i++) acc[i] = acc[i - 1] + (line[i] - line[i - 1]).magnitude;
                total = acc[line.Length - 1];
            }
            void Update()
            {
                if (acc == null || total < 1f) return;
                float cyc = total / Speed * 2f + Stop * 2f;
                float t = Mathf.Repeat(Time.time + phase * cyc, cyc);
                float s;
                if (t < Stop) s = 0;
                else if (t < Stop + total / Speed) s = (t - Stop) * Speed;
                else if (t < Stop * 2f + total / Speed) s = total;
                else s = total - (t - Stop * 2f - total / Speed) * Speed;
                int i = System.Array.BinarySearch(acc, s);
                if (i < 0) i = Mathf.Clamp(~i, 1, line.Length - 1); else i = Mathf.Clamp(i, 1, line.Length - 1);
                float k = Mathf.InverseLerp(acc[i - 1], acc[i], s);
                var p = Vector3.Lerp(line[i - 1], line[i], k);
                int j0 = Mathf.Max(0, i - 3), j1 = Mathf.Min(line.Length - 1, i + 2);
                var d = line[j1] - line[j0]; d.y = 0;
                transform.position = p + Vector3.up * 0.15f;
                if (d.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(d);
            }
        }
    }
}

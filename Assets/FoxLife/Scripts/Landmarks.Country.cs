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
                    if (Island.ValleyWeight(c.x, c.y) > 0.3f || !Ok(c, 16f) || Hs(ix, iz, 3) < 0.25f) continue;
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
                    WorldGraph.AddNode(WorldGraph.NodeKind.Hamlet, "хутор (" + Island.ZoneNames[zone] + ")", c);
                }
            // особые места
            var circle = Best(Island.M(0.30f, 0.20f), 140f, 5101, q => (Island.ZoneAt(q.x, q.y) == Zone.Meadow || Island.ZoneAt(q.x, q.y) == Zone.Blossom || Island.ZoneAt(q.x, q.y) == Zone.Birchwood) && Ok(q, 9f) ? G(q) : -9999f);
            Add("StoneCircle", circle, 10f, l => l.StoneCircle(circle, 5101));
            var circle2 = Best(Island.M(0.70f, 0.62f), 120f, 5102, q => Island.ZoneAt(q.x, q.y) == Zone.Highlands && Ok(q, 9f) ? G(q) : -9999f);
            Add("StoneCircle", circle2, 10f, l => l.StoneCircle(circle2, 5102));
            Spots["круг"] = circle;
            Sight("Каменный круг", circle); Sight("Каменный круг на нагорье", circle2);
            var chapel = Best(Island.M(0.40f, 0.43f), 90f, 5103, q => Ok(q, 8f) && Island.RoadDist(q.x, q.y) > 10f && Island.ValleyWeight(q.x, q.y) == 0f && Slope(q) < 1.4f ? -Island.RoadDist(q.x, q.y) - Slope(q) * 6f : -9999f);
            float chapelYaw = Q90(FaceYaw(RoadDir(chapel)));
            Add("Chapel", chapel, 8f, l => l.Chapel(chapel, chapelYaw), chapelYaw);
            Spots["часовня"] = chapel;
            Sight("Часовня", chapel);
            var tower = Best(Island.M(0.66f, 0.36f), 110f, 5104, q => Ok(q, 7f) && Island.ZoneAt(q.x, q.y) != Zone.Mosslight ? G(q) : -9999f);
            Add("WizardTower", tower, 6f, l => l.WizardTower(tower));
            Spots["башня"] = tower;
            Sight("Башня волшебника", tower);
            // стоянки с костром: в перелесках, у воды
            for (int i = 0; i < 4; i++)
            {
                int sd = 5200 + i;
                var camp = Best(Island.M(0.2f + i * 0.2f, 0.45f + (i % 2) * 0.2f), 160f, sd, q => Ok(q, 7f) && Island.ZoneAt(q.x, q.y) is var cz && cz != Zone.Capital && cz != Zone.Fields && Island.ValleyWeight(q.x, q.y) == 0f && Slope(q) < 1f
                    ? -Mathf.Min(Island.StreamDist(q.x, q.y), Island.LakeDist(q.x, q.y) * 60f) * 0.2f + Mathf.PerlinNoise(q.x * 0.011f + 31f, q.y * 0.011f + 7f) * 20f : -9999f);
                Add("Campsite", camp, 6f, l => l.Campsite(camp, sd));
                Sight("Стоянка", camp);
                if (i == 0) Spots["стоянка"] = camp;
            }
            // рыбацкие хижины по берегу озера
            for (int i = 0; i < 3; i++)
            {
                float ang = 40f + i * 115f;
                var d = Dir(ang);
                var p = Island.LakeC + new Vector2(d.x * 112f, d.y * 67f) * 1.12f;
                p = Best(p, 25f, 5300 + i, q => Ok(q, 4.5f) && Island.LakeDist(q.x, q.y) < 1.3f ? -Island.LakeDist(q.x, q.y) - Slope(q) * 0.25f : -9999f);
                if (Slope(p) > 2.5f) continue; // на круче хижина встала бы на высокий постамент
                if (Overlaps(p, 4.5f)) continue;
                var toLake = (Island.LakeC - p).normalized; int sd = 5300 + i;
                AddHome(p, 4.5f, FaceYaw(-toLake), sd, HouseKind.Keeper);
                var pier = p + toLake * 6f;
                Add("Pier", pier + toLake * 6f, 1.5f, l => l.Pier(pier, toLake, 12f, 2f, false));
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
                Add("Signpost", sp, 1f, l => l.Signpost(sp, yaw, sd));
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
                Add("FoxStatue", sp, 2f, l => l.PFoxStatue(V(sp.x, G(sp) - 0.1f, sp.y), yaw, reading));
            }
            PlanTram();
            PlanBalloons();
            PlanSprings();
        }

        /// <summary>Достопримечательность: место в графе и тропинка к ней от дороги.</summary>
        static void Sight(string name, Vector2 p)
        {
            WorldGraph.AddNode(WorldGraph.NodeKind.Landmark, name, p);
            pendingLanes.Add(("к месту «" + name + "»", p)); // тропинку проложим, когда все постройки встанут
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
                if (!Ok(p, 4.6f) || !WorldGraph.Reachable(p, face)) continue; // на плато среди круч к дому не подойти
                float yaw = FaceYaw(face) + (Hs(seed, i, 4) - 0.5f) * 50f; int sd = seed + i;
                AddHome(p, 4.6f, yaw, sd, kind);
                homes.Add(p);
            }
            if (homes.Count == 0) return;
            // огород за домом
            var gp = homes[0] - face * 10f + new Vector2(face.y, -face.x) * (Hs(seed, 5, 5) - 0.5f) * 8f;
            if (Ok(gp, 4.5f) && Slope(gp) < 1.2f) { float gy = FaceYaw(face) + (Hs(seed, 6, 6) - 0.5f) * 20f; int sd = seed + 10; Add("Garden", gp, 5.5f, l => l.Garden(gp, gy, sd)); } // огород 8,6 × 6,6 м: круг — по его углам
            // ульи, дрова, колодец
            var xp = homes[0] + new Vector2(face.y, -face.x) * 8f + face * 2f;
            if (Ok(xp, 2.5f) && Slope(xp) < 1.2f)
            {
                int sd = seed + 20; float r = Hs(seed, 7, 7);
                if (r < 0.35f) Add("Beehives", xp, 3f, l => l.Beehives(xp, sd)); // ульи повёрнуты как угодно: круг по углам
                else if (r < 0.7f) Add("WoodPile", xp, 2.5f, l => l.WoodPile(xp, FaceYaw(face), sd));
                else Add("Well", xp, 2.5f, l => l.PWell(V(xp.x, G(xp), xp.y), FaceYaw(face)));
            }
        }

        // ================= постройки =================

        public void Garden(Vector2 p, float yaw, int seed)
        {
            if (Rec("Garden", p, yaw, seed)) return;
            float y0 = Ground(p, 8f, 6f, yaw, out float low, captureHeight);
            y0 = Mathf.Round((y0 + low) * 0.5f * 4f) / 4f;
            var v = new Vox(V(-4.5f, low - y0 - 0.5f, -3.5f), V(4.5f, 1.5f, 3.5f), 0.25f, seed);
            // основание до самого верха: на склоне огород — терраса на сухой каменной кладке, плетень стоит на ней, а не висит
            v.Box(V(-4.3f, low - y0 - 0.5f, -3.3f), V(4.3f, 0f, 3.3f), q => Mathf.Abs(q.x) > 4f || Mathf.Abs(q.z) > 3f
                ? (((Mathf.FloorToInt(q.y * 2.5f) + Mathf.FloorToInt((q.x + q.z) * 1.6f)) & 1) == 0 ? StoneDark : Stone) : H("#7A5A40"));
            var soil = H("#8E6A4E");
            // гряды приподняты на воксел: верх земли тоже на сетке 0,25 м, и вровень с ней грядка мерцала бы (z-fighting);
            // на склоне не висят — земля под ними до низа
            const float bed = 0.25f;
            v.Box(V(-4f, -1.5f, -3f), V(4f, bed, 3f), soil);
            for (int row = 0; row < 5; row++) { float z = -2.4f + row * 1.2f; v.Paint(V(-4f, 0f, z + 0.45f), V(4f, bed, z + 0.75f), q => H("#7A5A40")); } // межи между грядами
            var crops = new[] { H("#6FB04F"), H("#9ACB5A"), H("#E8873E"), H("#D9534F"), H("#B98BE0") };
            for (int row = 0; row < 5; row++)
            {
                float z = -2.4f + row * 1.2f;
                var crop = Pick(crops, seed + row, 1);
                bool big = crop == crops[2]; // тыквы
                for (float x = -3.4f; x <= 3.4f; x += big ? 1.1f : 0.5f)
                    if (Hs(seed, (int)(x * 4), row) < 0.85f)
                    {
                        if (big) v.Ball(V(x, bed + 0.3f, z), new Vector3(0.38f, 0.3f, 0.38f), q => crop);
                        else v.Box(V(x - 0.15f, bed, z - 0.2f), V(x + 0.15f, bed + 0.3f + Hs(seed, (int)(x * 4), row + 9) * 0.3f, z + 0.2f), crop);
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
            if (Rec("Beehives", p, seed)) return;
            var v = new Vox(V(-2.5f, -0.5f, -1.5f), V(2.5f, 1.6f, 1.5f), 0.125f, seed);
            for (int i = 0; i < 3; i++)
            {
                float x = -1.6f + i * 1.6f + (Hs(seed, i, 1) - 0.5f) * 0.4f;
                v.Box(V(x - 0.45f, -0.5f, -0.45f), V(x + 0.45f, 0.2f, 0.45f), WoodDark);
                v.Box(V(x - 0.4f, 0.2f, -0.4f), V(x + 0.4f, 1.1f, 0.4f), q => Mathf.Repeat(q.y, 0.3f) < 0.125f ? H("#E0B04E") : Pick(new[] { White, H("#BFE3EC"), H("#F2CFC6") }, seed + i, 2));
                v.Box(V(x - 0.5f, 1.1f, -0.5f), V(x + 0.5f, 1.25f, 0.5f), H("#B65A45"));
                v.Box(V(x - 0.15f, 0.25f, -0.42f), V(x + 0.15f, 0.35f, -0.38f), H("#3A3432"));
            }
            Mesh(v, "Ульи", V(p.x, Mathf.Round(ModelHeight(p) * 4f) / 4f, p.y), Hs(seed, 5, 5) * 360f);
        }

        public void WoodPile(Vector2 p, float yaw, int seed)
        {
            if (Rec("WoodPile", p, yaw, seed)) return;
            var v = new Vox(V(-1.8f, -0.5f, -1f), V(1.8f, 1.6f, 1f), 0.125f, seed);
            for (int row = 0; row < 4; row++)
                for (int i = 0; i < 7 - row; i++)
                {
                    float x = -1.3f + i * 0.4f + row * 0.2f, y = 0.2f + row * 0.36f;
                    v.Seg(V(x, y, -0.7f), V(x, y, 0.7f), 0.18f, q => Mathf.Abs(q.z) > 0.6f ? H("#E3C49A") : H("#8A6142"));
                }
            Mesh(v, "Поленница", V(p.x, Mathf.Round(ModelHeight(p) * 4f) / 4f - 0.1f, p.y), yaw + 90f);
        }

        public void StoneCircle(Vector2 p, int seed)
        {
            if (Rec("StoneCircle", p, seed)) return;
            float y0 = Mathf.Round(ModelHeight(p) * 4f) / 4f;
            // каждый камень стоит на земле под собой (круг бывает и на склоне), а не на высоте середины
            var gy = new float[9]; float lo = -2f, hi = 5f;
            for (int i = 0; i < 9; i++)
            {
                var a = Dir(i * 40f + Hs(seed, i, 1) * 10f) * (5.8f + Hs(seed, i, 2) * 0.8f);
                gy[i] = ModelHeight(p + a) - y0;
                lo = Mathf.Min(lo, gy[i] - 2f); hi = Mathf.Max(hi, gy[i] + 4.5f);
            }
            var v = new Vox(V(-8f, lo, -8f), V(8f, hi, 8f), 0.25f, seed);
            for (int i = 0; i < 9; i++)
            {
                var a = Dir(i * 40f + Hs(seed, i, 1) * 10f) * (5.8f + Hs(seed, i, 2) * 0.8f);
                float h = 2.2f + Hs(seed, i, 3) * 1.8f, w = 0.7f + Hs(seed, i, 4) * 0.4f;
                float lean = (Hs(seed, i, 5) - 0.5f) * 0.6f;
                float gi = gy[i];
                v.Seg(V(a.x, gi - 1.5f, a.y), V(a.x + lean, gi + h, a.y + lean * 0.5f), w, q => q.y - gi > 0.6f && q.y - gi < 1.1f && Mathf.Repeat(q.x + q.z, 0.8f) < 0.25f ? Vox.Glow(H("#9FE3D6"), 0.8f) : (Color)(Hs(Mathf.FloorToInt(q.x * 4), Mathf.FloorToInt(q.y * 4), Mathf.FloorToInt(q.z * 4)) < 0.15f ? H("#8FB07A") : H("#A9A39E")), w * 0.85f);
            }
            v.Cyl(V(0, -0.5f, 0), 1.2f, 0.7f, H("#C4BDB0"));
            v.Ball(V(0, 0.45f, 0), 0.35f, Vox.Glow(H("#B48CF0"), 1f));
            Mesh(v, "Каменный круг", V(p.x, y0, p.y), 0);
        }

        public void Campsite(Vector2 p, int seed)
        {
            if (Rec("Campsite", p, seed)) return;
            float y0 = Mathf.Round(ModelHeight(p) * 4f) / 4f;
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
            else if (captureMesh != null)
                DescribeComponent("Light", null, -2, V(0, 0.8f, 0), Quaternion.identity,
                    new[] { 9f, 1.6f, 0f, 1f, 0.7f, 0.4f }, (int)LightType.Point);
            var tp = p + Dir(Hs(seed, 2, 2) * 360f) * 4f;
            var cols = new[] { "#E8504A", "#5FB3C9", "#F6D365", "#7FC97F" };
            Props.Tent(root, V(tp.x, Mathf.Round(ModelHeight(tp) * 4f) / 4f, tp.y), FaceYaw((p - tp).normalized), cols[seed % cols.Length]);
        }

        public void Chapel(Vector2 p, float yaw)
        {
            if (Rec("Chapel", p, yaw)) return;
            float y0 = Ground(p, 7f, 11f, yaw, out float low, captureHeight), found = y0 - low + 0.8f;
            var v = new Vox(V(-4.5f, -found - 0.5f, -8.5f), V(4.5f, 18.5f, 7f), 0.25f, 31);
            v.Box(V(-3.75f, -found, -6f), V(3.75f, 0.5f, 6.25f), Stone);
            v.Box(V(-3.5f, 0.5f, -5.75f), V(3.5f, 5f, 6f), q => Mathf.Abs(q.x) > 3.25f && Mathf.Abs(q.z) > 5.5f ? Stone : White);
            for (int i = 0; i < 4; i++)
            {
                float z = -3.5f + i * 2.7f;
                foreach (var sx in new[] { -3.5f, 3.5f }) v.Paint(V(sx - 0.3f, 1.6f, z - 0.45f), V(sx + 0.3f, 3.9f, z + 0.45f), q => q.y > 3.5f && Mathf.Abs(q.z - z) > 0.2f ? White : (Color?)(Hs((int)(q.y * 4), i, 1) < 0.5f ? Vox.Glow(H("#9FC3E8"), 0.6f) : Vox.Glow(H("#F2A7C6"), 0.6f)));
            }
            // крыша — коньком вдоль нефа (фронтоны — над входом и алтарём), а не поперёк
            {
                const float hx = 3.5f + 0.35f, pitch = 1.1f; float y0r = 5f;
                v.Shape(V(-hx, y0r, -6.1f), V(hx, y0r + hx * pitch + 0.3f, 6.35f), q => Mathf.Abs(q.x) <= hx - (q.y - y0r) / pitch, q =>
                {
                    float half = hx - (q.y - y0r) / pitch;
                    bool shell = Mathf.Abs(q.x) > half - 0.55f || Mathf.Abs(q.z) > 5.75f;
                    if (!shell) return White;
                    return Mathf.Repeat(q.y * 2.2f, 1f) < 0.5f ? H("#5A7FA3") : H("#4E7094");
                });
            }
            // колокольня перед входом — выше конька (колокол слышно издалека), вход — в её основании
            v.Box(V(-1.6f, 0.5f, -7.4f), V(1.6f, 12.5f, -4.3f), q => Mathf.Abs(q.x) > 1.35f && (q.z < -7.15f || q.z > -4.55f) ? Stone : White);
            v.Erase(V(-1.3f, 10.2f, -7.5f), V(1.3f, 11.6f, -4.2f), q => Mathf.Abs(q.x) < 0.8f || Mathf.Abs(q.z + 5.85f) < 0.8f);
            v.Ball(V(0, 10.5f, -5.85f), 0.55f, Gold);
            {
                // шатёр — на самой колокольне (её середина — z = −5,85), а не над серединой нефа
                const float cz = -5.85f, hw = 1.85f, hd = 1.8f, ys = 12.5f, hs = 4.2f;
                v.Shape(V(-hw, ys, cz - hd), V(hw, ys + hs, cz + hd), q => { float k = 1f - (q.y - ys) / hs; return Mathf.Abs(q.x) <= hw * k && Mathf.Abs(q.z - cz) <= hd * k; },
                    q => Mathf.Repeat(q.y * 2.2f, 1f) < 0.5f ? H("#5A7FA3") : H("#4E7094"));
            }
            v.Seg(V(0, 16.4f, -5.85f), V(0, 17.8f, -5.85f), 0.12f, Gold); v.Box(V(-0.5f, 17.1f, -5.95f), V(0.5f, 17.25f, -5.75f), Gold);
            v.Paint(V(-0.8f, 0.5f, -7.5f), V(0.8f, 3.2f, -7.2f), q => q.y > 2.9f ? White : (Color?)H("#8B5A35"));
            v.Box(V(-1.2f, 0.25f, -8.1f), V(1.2f, 0.5f, -7.4f), Stone); // ступень у входа
            Mesh(v, "Часовня", V(p.x, y0, p.y), yaw);
        }

        public void WizardTower(Vector2 p)
        {
            if (Rec("WizardTower", p)) return;
            float y0 = Ground(p, 6f, 6f, 0, out float low, captureHeight), found = y0 - low + 1f;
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
            if (Rec("Signpost", p, yaw, seed)) return;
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
            Mesh(v, "Указатель", V(p.x, Mathf.Round(ModelHeight(p) * 4f) / 4f, p.y), yaw);
        }

        // ================= пути: мосты, тропинки к домам, места в графе =================

        /// <summary>
        /// После плана: мосты там, где дороги и тропинки пересекают воду, тропинки к домам, до которых не доходит
        /// ни одна дорога, и места графа мира (поселения, ориентиры).
        /// </summary>
        /// <summary>Точки только для снимков автотеста (не места на карте).</summary>
        public static float TunnelYaw;

        static bool IsTechSpot(string k) => k == "рельсы на склоне" || k == "тоннель" || k == "переезд";

        static readonly List<(string name, Vector2 p)> pendingLanes = new List<(string, Vector2)>();
        public static float LanesMs;

        static void PlanWays()
        {
            var lw = System.Diagnostics.Stopwatch.StartNew();
            // занятые постройками клетки (для проверок «можно ли уйти пешком»)
            Routes.ClearBlocks();
            foreach (var st in sites) if (!st.way && st.r > 0.5f) Routes.BlockCircle(st.p, st.r + 1.5f);
            WorldGraph.AddNode(WorldGraph.NodeKind.Village, "Лисья Долина", Island.ValleyC);
            for (int i = 0; i < Island.Settlements.Length; i++)
                WorldGraph.AddNode(i == 0 ? WorldGraph.NodeKind.Town : WorldGraph.NodeKind.Village, Island.Settlements[i].name, Island.Settlements[i].c);
            foreach (var kv in Spots)
                if (!kv.Key.StartsWith("станция") && !IsTechSpot(kv.Key)) WorldGraph.AddNode(WorldGraph.NodeKind.Landmark, kv.Key, kv.Value);
            // двери — к дорогам и улицам (до троп: тропа начинается у той двери, что останется)
            WorldGraph.BuildLaneGrid();
            FixDoors();
            // тропы — по трафику: кто, куда и как часто ходит (Landmarks.Trails.cs)
            var unreachable = PlanTrails();
            pendingLanes.Clear(); walkEnds.Clear();
            // дом, к которому не подойти пешком, не ставим (место остаётся пустым, без сборки)
            if (unreachable.Count > 0)
            {
                foreach (var h in unreachable)
                {
                    if (h.site >= 0 && h.site < sites.Count) { var st = sites[h.site]; st.build = null; st.kind = "Removed"; st.r = 0f; st.box = Vector2.zero; st.home = -1; sites[h.site] = st; }
                    TransportLog.Add($"дом в {h.p.x:0},{h.p.y:0} убран: к нему не дойти пешком");
                }
                var newIdx = new Dictionary<WorldGraph.Home, int>();
                var keep = new List<WorldGraph.Home>();
                foreach (var h in WorldGraph.Homes) if (!unreachable.Contains(h)) { newIdx[h] = keep.Count; keep.Add(h); }
                var old = new List<WorldGraph.Home>(WorldGraph.Homes);
                WorldGraph.Homes.Clear(); WorldGraph.Homes.AddRange(keep);
                for (int i = 0; i < sites.Count; i++)
                    if (sites[i].home >= 0 && sites[i].home < old.Count)
                    { var st = sites[i]; st.home = newIdx.TryGetValue(old[st.home], out int ni) ? ni : -1; sites[i] = st; }
            }
            WorldGraph.BuildLaneGrid();
            WorldGraph.GradeLanes(); // дальше земля под тропинками — по их профилю (ступеньки ниже — уже по ней)
            LanesMs = lw.ElapsedMilliseconds;
            // мосты, задуманные поселением, по которым никто не ходит (поездки перешли воду в другом месте), — убираем:
            // мост стоит там, где через воду ходят, а не «потому что так задумано»
            if (TrailT != null)
                for (int bi = bridgeSpans.Count - 1; bi >= 0; bi--)
                {
                    var bs = bridgeSpans[bi]; float tmin = float.MaxValue;
                    for (float u = -0.3f; u <= 0.31f; u += 0.15f)
                    {
                        int cc = TrailGrid.Cell(bs.c + bs.dir * u * bs.len), ci = cc % TrailGrid.w, ck = cc / TrailGrid.w; float tm = 0f;
                        for (int dk = -2; dk <= 2; dk++) for (int di = -2; di <= 2; di++)
                            {
                                int ii = ci + di, kk = ck + dk;
                                if (ii >= 0 && kk >= 0 && ii < TrailGrid.w && kk < TrailGrid.h) tm = Mathf.Max(tm, TrailT[ii + kk * TrailGrid.w]);
                            }
                        tmin = Mathf.Min(tmin, tm);
                    }
                    if (tmin >= Traffic.Visible) continue;
                    var side = new Vector2(bs.dir.y, -bs.dir.x);
                    for (int i = 0; i < sites.Count; i++)
                    {
                        var st = sites[i]; if (st.kind != "Bridge" && st.kind != "BridgeDeck") continue;
                        var q = st.p - bs.c;
                        if (Mathf.Abs(Vector2.Dot(q, bs.dir)) > bs.len * 0.5f + 0.6f || Mathf.Abs(Vector2.Dot(q, side)) > 0.6f) continue;
                        st.build = null; st.kind = "Removed"; st.r = 0f; st.box = Vector2.zero; sites[i] = st;
                    }
                    bridgeSpans.RemoveAt(bi); sindex = null;
                    TransportLog.Add($"мост поселения в {bs.c.x:0},{bs.c.y:0} убран: через него никто не ходит");
                }
            // мосты — только над настоящей водой (река, ручей, пруд), только поперёк неё, от сухого берега до сухого
            var bridges = new List<Vector2>();
            // насколько точка дальше края воды (в воде — меньше нуля); озеро — только «в воде или нет»
            float WetD(Vector2 q)
            {
                if (Island.CoastDist(q.x, q.y) <= 6f) return 99f;
                float d = 99f;
                float a0 = Island.WaterNear(q.x, q.y, out float hw, out _, out _, out float wt);
                if (wt > 6f) d = Mathf.Min(d, a0 - hw - 0.4f);
                d = Mathf.Min(d, Island.RiverDist(q.x, q.y) - Island.RiverHalf(q.y) - 0.5f);
                d = Mathf.Min(d, Town.CreekDist(q.x, q.y) - Town.Creek.half - 0.3f);
                d = Mathf.Min(d, Town.PondDist(q.x, q.y) - Town.PondR);
                if (d > 0f && Island.LakeDist(q.x, q.y) < 1.0f && G(q) < -0.15f) d = -0.5f;
                return d;
            }
            void Cross(Vector2[] line, float width, int kind)
            {
                int start = -1;
                for (int i = 0; i < line.Length; i++)
                {
                    // вода под отрезком (а не только в его точках: шаг пути 2–3 м, узкий ручей проскакивал между ними —
                    // и дорога шла через русло без моста); вся вода острова, и ручей Лисьей Долины тоже
                    bool wet = false;
                    if (i < line.Length - 1)
                        for (int sub = 0; sub < 6 && !wet; sub++) wet = WetD(Vector2.Lerp(line[i], line[i + 1], sub / 6f)) < 0f;
                    if (wet && start < 0) start = i;
                    if (!wet && start >= 0)
                    {
                        var a = line[start]; var b = line[i]; int run0 = start;
                        start = -1;
                        float L = (b - a).magnitude;
                        if (L > 45f || L < 0.5f) continue;
                        // место перехода — где путь глубже всего в воде (у оси русла)
                        var c = (a + b) * 0.5f; float wmin = 99f;
                        for (int k = Mathf.Max(0, run0 - 1); k < i; k++)
                            for (int sub = 0; sub <= 8; sub++) { var q = Vector2.Lerp(line[k], line[k + 1], sub / 8f); float wd = WetD(q); if (wd < wmin) { wmin = wd; c = q; } }
                        // мост — всегда поперёк воды: по самой короткой хорде через воду в этом месте (путь мог пересечь
                        // узкий ручей наискось, почти вдоль, — мост вдоль русла выглядел бы нелепо), от сухого берега до сухого
                        float Chord(Vector2 d, out float e0, out float e1)
                        {
                            e0 = 0f; e1 = 0f;
                            while (e0 < 30f && WetD(c - d * e0) < 0.8f) e0 += 0.25f;
                            while (e1 < 30f && WetD(c + d * e1) < 0.8f) e1 += 0.25f;
                            return e0 + e1;
                        }
                        var dir = (b - a) / L; float best = Chord(dir, out float be0, out float be1);
                        for (int ang = 0; ang < 180; ang += 10)
                        {
                            var d = new Vector2(Mathf.Cos(ang * Mathf.Deg2Rad), Mathf.Sin(ang * Mathf.Deg2Rad));
                            if (Vector2.Dot(d, dir) < 0f) d = -d; // в ту же сторону, что путь
                            float ch = Chord(d, out float f0, out float f1);
                            if (ch < best * 0.77f) { best = ch; be0 = f0; be1 = f1; dir = d; }
                        }
                        if (be0 >= 30f || be1 >= 30f || best > 45f) continue;
                        c += dir * (be1 - be0) * 0.5f; float span = best;
                        bool near = false;
                        foreach (var o in bridges) if ((o - c).magnitude < 8f) near = true;
                        foreach (var o in bridgeSpans) if ((o.c - c).magnitude < o.len * 0.5f + 4f) near = true; // мост поселения уже стоит
                        if (near) continue;
                        bridges.Add(c);
                        // мост — по размеру пути: бревно, деревянный мостик, каменный мостик, большой мост (длина — с берегами)
                        BridgeSite(c, dir, span + (kind == 3 ? 5f : kind == 0 ? 1.5f : 2.5f), width, kind);
                    }
                }
            }
            for (int ri = 0; ri < Island.Roads.Length; ri++)
            {
                float mw = 0f; foreach (var w in Island.RoadHalf[ri]) mw = Mathf.Max(mw, w);
                Cross(Island.Roads[ri], mw * 2f + 1.2f, mw > 1.6f ? 3 : 2); // мост — по ширине дороги (у тракта шире, к деревне уже)
            }
            foreach (var l in WorldGraph.Lanes)
                Cross(l.p, l.t < 4f ? 0.7f : l.t < 25f ? Mathf.Max(1.4f, l.W(0) * 2f + 0.4f) : Mathf.Max(2f, l.W(0) * 2f + 0.6f), l.t < 4f ? 0 : l.t < 25f ? 1 : 2); // тропка — бревно, тропа — мостик, дорожка — каменный
            // ступеньки — где тропинка по итоговой земле круче ~30 % (не по «природной» высоте: под ней могли
            // выровнять площадку, дорогу или рельсы); каждый пролёт — по изгибам самой тропинки
            foreach (var l in WorldGraph.Lanes)
            {
                l.stairs.Clear();
                for (int i = 0; i + 1 < l.p.Length; i++)
                {
                    // ступеньки — только где правда круто (~35 % и больше): на пологом склоне хватает самой тропинки,
                    // каменная лестница там — не удобство, а препятствие
                    var a = l.p[i]; var b = l.p[i + 1]; float len = Mathf.Max(0.5f, (b - a).magnitude);
                    // по дороге или улице (тропа идёт вдоль неё) — лестница не нужна: там и так ходят
                    var m = (a + b) * 0.5f;
                    if (Island.RoadEdge(m.x, m.y) < 0.6f || (TownNear(m.x - 2f, m.y - 2f, 4f) && StreetEdge(m, 3f, -1, out _, out _, out _) < 0.6f)) continue;
                    float whole = Mathf.Abs(G(b) - G(a)) / len;
                    float halfGr = Mathf.Max(Mathf.Abs(G((a + b) * 0.5f) - G(a)), Mathf.Abs(G(b) - G((a + b) * 0.5f))) / (len * 0.5f);
                    // широкая тропа (много ходят) — пологая, обходит кручу; ступеньки — у узких горных троп
                    if (l.t > 40f) continue;
                    if (whole > 0.36f || halfGr > 0.58f) l.stairs.Add(i);
                }
                for (int i = 0; i < l.stairs.Count; i++)
                {
                    int a = l.stairs[i], b = a + 1;
                    while (i + 1 < l.stairs.Count && l.stairs[i + 1] <= b + 1) { b = l.stairs[i + 1] + 1; i++; } // разрыв в один шаг — тоже ступеньки
                    b = Mathf.Min(b, l.p.Length - 1);
                    var run = new Vector3[b - a + 1];
                    for (int k = a; k <= b; k++) run[k - a] = new Vector3(l.p[k].x, 0f, l.p[k].y);
                    if (Mathf.Abs(G(l.p[b]) - G(l.p[a])) < 0.7f) continue; // перепад меньше трёх ступенек — хватит самой земли
                    var mid = l.p[(a + b) / 2];
                    AddWay("Stairs", mid, 0.8f, lm => lm.Stairs(run));
                }
            }
            // горный транспорт: фуникулёр — к местам на кручах без тропинки, висячие мостики — над ущельями
            TransportLog.Clear();
            PlanFuniculars();
            PlanGorgeBridges();
        }

        // ================= трамвай =================

        /// <summary>Трамвайные линии из графа мира: пути, перроны станций, вагончики.</summary>
        static void PlanTram()
        {
            int seed = 6000;
            foreach (var line in WorldGraph.Trams)
            {
                var ln = line; int sd = seed++;
                // пути — кусками по ~120 м (свои сетки; ближние к камере собираются первыми)
                for (int a = 0; a < ln.pts.Length - 1; a += 80)
                {
                    int i0 = a, i1 = Mathf.Min(ln.pts.Length - 1, a + 80);
                    var mid = ln.pts[(i0 + i1) / 2];
                    Add("Rails", new Vector2(mid.x, mid.z), 0f, l => l.Rails(ln, i0, i1));
                }
                WorldGraph.AddCatchmentStops(ln); // промежуточные — только где рядом живут
                // разворотные кольца за конечными (одна колея)
                foreach (int end in new[] { 0, 1 })
                {
                    int e = end;
                    if ((e == 0 ? ln.loopA : ln.loopB) != null)
                    {
                        var lp = e == 0 ? ln.loopA : ln.loopB; var mid = lp[lp.Length / 2];
                        Add("RailLoop", new Vector2(mid.x, mid.z), 0f, l => l.RailLoop(ln, e));
                    }
                }
                foreach (var st in ln.stations)
                {
                    var s = st;
                    // конечная — одна платформа перед кольцом, у колеи, по которой приходят (дальше вагон огибает кольцо)
                    bool termEnd = st == ln.stations[ln.stations.Count - 1], termStart = st == ln.stations[0];
                    if (termEnd) s.s = ln.Length - 10f; else if (termStart) s.s = 10f;
                    bool valley = Island.ValleyWeight(s.pos.x, s.pos.z) > 0.5f;
                    float off = valley ? 2.4f : 3.6f + WorldGraph.TrackGap;
                    // место для перрона: рядом с заданным, по земле, не на дороге и не на постройке
                    Vector2 side = Vector2.zero, pc = Vector2.zero; bool found = false;
                    foreach (float dl in new[] { 0f, 6f, -6f, 12f, -12f, 18f, -18f, 24f, -24f, 32f, -32f })
                    {
                        float ss = Mathf.Clamp(s.s + dl, 6f, ln.Length - 6f);
                        var pp = ln.At(ss, out var dd3); var dd = new Vector2(dd3.x, dd3.z).normalized;
                        if (ln.ModeAt(ss) != 0) continue;
                        foreach (float sg in termStart ? new[] { -1f } : termEnd ? new[] { 1f } : new[] { 1f, -1f })
                        {
                            var sd2 = new Vector2(dd.y, -dd.x) * sg; var c2 = new Vector2(pp.x, pp.z) + sd2 * off;
                            var e1 = c2 + dd * 6.5f; var e2 = c2 - dd * 6.5f; // перрон длиной 12 м — оба конца не на дороге
                            // перроны — у обеих колей: и этот, и напротив — на суше и не на дороге
                            var o2 = new Vector2(pp.x, pp.z) - sd2 * off;
                            bool Good(Vector2 cc) => Land(cc, 1f) && !OverlapsSites(cc, 3f) && StreetEdge(cc, 8f, -1, out _, out _, out _) > 5f && Island.RoadDist(cc.x, cc.y) > 5.5f && Island.RoadDist(cc.x + dd.x * 6.5f, cc.y + dd.y * 6.5f) > 3f && Island.RoadDist(cc.x - dd.x * 6.5f, cc.y - dd.y * 6.5f) > 3f;
                            bool good = valley ? Town.LotIdAt(c2.x, c2.y) < 0 : Good(c2) && (termEnd || termStart || Good(o2));
                            if (!good) continue;
                            s.s = ss; s.pos = pp; s.dir = dd; side = sd2; pc = c2; found = true; break;
                        }
                        if (found) break;
                    }
                    if (!found) { side = new Vector2(s.dir.y, -s.dir.x); pc = new Vector2(s.pos.x, s.pos.z) + side * off; }
                    if (valley) AddWay("ValleyStop", pc, 1f, l => l.ValleyStop(s, side, ln.color)); // в долине — столбик с табличкой у мостовой
                    else
                    {
                        // два перрона — у каждой колеи свой (вагон в каждую сторону останавливается у своего)
                        foreach (float sg in termEnd || termStart ? new[] { 1f } : new[] { 1f, -1f })
                        {
                            var sd3 = side * sg; var pc3 = new Vector2(s.pos.x, s.pos.z) + sd3 * off;
                            Add("TramStop", pc3, 2.6f, l => l.TramStop(s, sd3, ln.color)); // перрон — препятствие и для тропинок (по всей длине)
                            Add("Platform", pc3 + s.dir * 4.5f, 2.4f, null); Add("Platform", pc3 - s.dir * 4.5f, 2.4f, null);
                            // земля у перрона — на уровне путей: перрон не засыпан откосом выемки и не висит над насыпью
                            var hb = new Vector2(Mathf.Abs(s.dir.x) * 6.5f + Mathf.Abs(sd3.x) * 2.2f, Mathf.Abs(s.dir.y) * 6.5f + Mathf.Abs(sd3.y) * 2.2f);
                            AddPadAt(pc3, hb, s.pos.y - 0.1f, 2.5f);
                        }
                    }
                    WorldGraph.AddNode(WorldGraph.NodeKind.Station, s.name + " (" + ln.name + ")", pc);
                    pendingLanes.Add(("к станции «" + s.name + "»", pc + s.dir * 7.6f + side * 0.6f)); // к перрону — тропинка от дороги (с торца)
                }
                var s0 = ln.stations[ln.stations.Count / 2];
                Spots["станция " + ln.name] = new Vector2(s0.pos.x, s0.pos.z);
                int cars = Mathf.Clamp(Mathf.RoundToInt(ln.Length / 450f), 1, 4);
                for (int k = 0; k < cars; k++)
                {
                    float ph = k / (float)cars; int cs = sd * 10 + k;
                    Add("TramCarOn", new Vector2(ln.pts[0].x, ln.pts[0].z), 0f, l => l.TramCarOn(ln, cs, ph));
                }
            }
            // самое крутое место путей — для снимка автотеста
            float steep = 0; Vector2 sp = Island.CapitalC;
            foreach (var ln in WorldGraph.Trams)
                for (int i = 4; i + 4 < ln.pts.Length; i++)
                {
                    float g = Mathf.Abs(ln.pts[i + 4].y - ln.pts[i - 4].y);
                    if (g > steep && Island.ValleyWeight(ln.pts[i].x, ln.pts[i].z) < 0.1f) { steep = g; sp = new Vector2(ln.pts[i].x, ln.pts[i].z); }
                }
            Spots["рельсы на склоне"] = sp;
            foreach (var ln in WorldGraph.Trams)
                for (int i = 1; i < ln.pts.Length; i++)
                {
                    if (!Spots.ContainsKey("тоннель") && ln.mode[i] == 2 && ln.mode[i - 1] != 2)
                    {
                        var td = new Vector2(ln.pts[i].x - ln.pts[i - 1].x, ln.pts[i].z - ln.pts[i - 1].z).normalized;
                        Spots["тоннель"] = new Vector2(ln.pts[i - 1].x, ln.pts[i - 1].z) - td * 6f;
                        TunnelYaw = Mathf.Atan2(td.x, td.y) * Mathf.Rad2Deg; // камера смотрит вдоль путей — в тоннель
                    }
                    if (!Spots.ContainsKey("переезд") && ln.inValley[i]) Spots["переезд"] = new Vector2(ln.pts[i].x, ln.pts[i].z);
                }
        }

        /// <summary>Коробка, повёрнутая как угодно (рельсы и шпалы на уклоне лежат вдоль склона).</summary>
        static void OBox(List<Vector3> v, List<Vector3> n, List<Color32> c, List<int> t, Vector3 center, Vector3 size, Quaternion q, Color col)
        {
            Vector3 hx = q * Vector3.right * size.x * 0.5f, hy = q * Vector3.up * size.y * 0.5f, hz = q * Vector3.forward * size.z * 0.5f;
            void Face(Vector3 nrm, Vector3 a, Vector3 b, Vector3 cc, Vector3 d, Color fc)
            {
                int i0 = v.Count;
                v.Add(a); v.Add(b); v.Add(cc); v.Add(d);
                for (int k = 0; k < 4; k++) { n.Add(nrm.normalized); c.Add(fc); }
                if (Vector3.Dot(Vector3.Cross(b - a, cc - a), nrm) > 0) { t.Add(i0); t.Add(i0 + 1); t.Add(i0 + 2); t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 3); }
                else { t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 1); t.Add(i0); t.Add(i0 + 3); t.Add(i0 + 2); }
            }
            var o = center;
            Color top = Color.Lerp(col, Color.white, 0.06f), side = col * 0.9f; side.a = 1f;
            Face(hy, o + hy - hx - hz, o + hy - hx + hz, o + hy + hx + hz, o + hy + hx - hz, top);
            Face(-hy, o - hy - hx - hz, o - hy + hx - hz, o - hy + hx + hz, o - hy - hx + hz, side);
            Face(hx, o + hx - hy - hz, o + hx + hy - hz, o + hx + hy + hz, o + hx - hy + hz, side);
            Face(-hx, o - hx - hy - hz, o - hx - hy + hz, o - hx + hy + hz, o - hx + hy - hz, side);
            Face(hz, o + hz - hx - hy, o + hz + hx - hy, o + hz + hx + hy, o + hz - hx + hy, col);
            Face(-hz, o - hz - hx - hy, o - hz - hx + hy, o - hz + hx + hy, o - hz + hx - hy, col);
        }

        /// <summary>
        /// Кусок путей: по земле — щебёночная насыпь, шпалы и рельсы вдоль уклона; на виадуке — каменный настил на опорах
        /// с перилами; в тоннеле рельсов не видно, у входа — каменный портал; в долине — рельсы вровень с мостовой.
        /// </summary>
        /// <summary>Разворотное кольцо за конечной: одна колея на щебне по кривой кольца (end: 0 — у начала, 1 — у конца).</summary>
        public void RailLoop(WorldGraph.TramLine line, int end)
        {
            if (Rec("RailLoop", line, end)) return;
            var lp = end == 0 ? line.loopA : line.loopB;
            if (lp == null || lp.Length < 2) return;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color32>(); var t = new List<int>();
            var rail = H("#8E959C"); var sleeper = H("#7A5534"); var ballast = H("#A39A8E");
            for (int i = 0; i + 1 < lp.Length; i++)
            {
                var a = lp[i]; var b = lp[i + 1]; var d = b - a; float len = d.magnitude;
                if (len < 0.01f) continue;
                var q = Quaternion.LookRotation(d / len, Vector3.up); var mid = (a + b) * 0.5f;
                OBox(v, n, c, t, mid + q * new Vector3(0, -0.12f, 0), new Vector3(2.8f, 0.3f, len + 0.08f), q, ballast);
                OBox(v, n, c, t, a + q * new Vector3(0, 0.06f, 0), new Vector3(2.1f, 0.12f, 0.35f), q, sleeper);
                foreach (var sx in new[] { -0.72f, 0.72f }) OBox(v, n, c, t, mid + q * new Vector3(sx, 0.18f, 0), new Vector3(0.14f, 0.14f, len + 0.1f), q, rail);
            }
            if (v.Count == 0) { CapturePolygonMesh(v, n, c, t); return; }
            if (CapturePolygonMesh(v, n, c, t)) return;
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, name = "vox" };
            mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetColors(c); mesh.SetTriangles(t, 0); mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            var go = new GameObject("Разворотное кольцо"); go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        public void Rails(WorldGraph.TramLine line, int i0, int i1)
        {
            if (Rec("Rails", line, i0, i1)) return;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color32>(); var t = new List<int>();
            var rail = H("#8E959C"); var sleeper = H("#7A5534"); var ballast = H("#A39A8E"); var post = StoneDark;
            for (int i = i0; i < i1; i++)
            {
                var a = line.pts[i]; var b = line.pts[i + 1];
                var d = b - a; float len = d.magnitude;
                if (len < 0.01f) continue;
                var q = Quaternion.LookRotation(d / len, Vector3.up);
                var mid = (a + b) * 0.5f;
                int m0 = line.mode[i], m1 = line.mode[i + 1];
                if (m0 != 2 && m1 == 2) TunnelPortal(b, d / len); // рельсы — до самого входа
                if (m0 == 2 && m1 != 2) TunnelPortal(a, -d / len);
                if (m0 == 2 && m1 == 2) continue; // в тоннеле
                bool valley = line.inValley[i] && line.inValley[i + 1];
                float gh = ModelHeight(new Vector2(mid.x, mid.z));
                bool bridge = !valley && (m0 == 1 || m1 == 1 || gh < 0.2f || mid.y - gh > 1.2f);
                // двойной путь: две колеи на общей насыпи — встречные вагоны расходятся
                const float gap = WorldGraph.TrackGap;
                if (!valley) OBox(v, n, c, t, mid + q * new Vector3(0, -0.12f, 0), new Vector3(bridge ? 6.4f : 6.0f, 0.3f, len + 0.08f), q, bridge ? Stone : ballast);
                foreach (var tx in new[] { -gap, gap })
                {
                    OBox(v, n, c, t, a + q * new Vector3(tx, valley ? 0.0f : 0.06f, 0), new Vector3(2.1f, 0.12f, 0.35f), q, sleeper);
                    foreach (var sx in new[] { -0.72f, 0.72f })
                        OBox(v, n, c, t, mid + q * new Vector3(tx + sx, valley ? 0.1f : 0.18f, 0), new Vector3(0.14f, 0.14f, len + 0.04f), q, rail);
                }
                if (bridge)
                {
                    if (i % 4 == 0)
                    {
                        float foot = Mathf.Min(gh, -2.5f);
                        IslandFoliage.Box(v, n, c, t, V(mid.x, foot, mid.z), V(5.4f, mid.y - 0.27f - foot, 0.9f), Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, post);
                    }
                    foreach (var sx in new[] { -3.15f, 3.15f })
                        OBox(v, n, c, t, mid + q * new Vector3(sx, 0.35f, 0), new Vector3(0.12f, 0.6f, len + 0.04f), q, White);
                }
            }
            if (v.Count == 0) { CapturePolygonMesh(v, n, c, t); return; }
            if (CapturePolygonMesh(v, n, c, t)) return;
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, name = "vox" };
            mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetColors(c); mesh.SetTriangles(t, 0); mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            var go = new GameObject("Трамвайные пути");
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>Вход в тоннель: каменная арка с замковым камнем, внутри — темнота; dir смотрит в тоннель.</summary>
        public void TunnelPortal(Vector3 p, Vector3 dir)
        {
            var flat = new Vector2(dir.x, dir.z).normalized;
            float yaw = Mathf.Atan2(flat.x, flat.y) * Mathf.Rad2Deg;
            // проём — на обе колеи (двойной путь): полуовал шириной 7,4 м
            const float AW = 3.7f, AH = 2.6f;
            bool Hole(Vector3 q) => new Vector2(q.x / AW, (q.y - 2.3f) / AH).magnitude < 1f || (Mathf.Abs(q.x) < AW && q.y < 2.3f);
            var v = new Vox(V(-6f, -1f, -1f), V(6f, 7.5f, 5f), 0.25f, 71);
            v.Shape(V(-5.6f, -0.5f, -1.0f), V(5.6f, 6.9f, 1.2f), q => q.y < 6.7f - Mathf.Abs(q.x) * 0.3f,
                q => Hole(q) ? (Color?)null : ((Mathf.FloorToInt(q.y * 2f) + Mathf.FloorToInt(q.x * 1.3f)) & 1) == 0 ? Stone : StoneDark);
            v.Box(V(-0.4f, 4.6f, -0.7f), V(0.4f, 5.3f, 1.2f), Cream); // замковый камень
            v.Shape(V(-AW - 0.05f, -0.5f, -0.9f), V(AW + 0.05f, 5.0f, -0.3f), Hole, q => H("#121016")); // проём — темнота (тоннель уходит в гору)
            v.Box(V(-AW - 0.3f, -0.5f, 1.2f), V(-AW, 4.9f, 4f), StoneDark); v.Box(V(AW, -0.5f, 1.2f), V(AW + 0.3f, 4.9f, 4f), StoneDark);
            v.Box(V(-AW - 0.3f, 4.6f, 1.2f), V(AW + 0.3f, 5.1f, 4f), StoneDark);
            Mesh(v, "Вход в тоннель", V(p.x, p.y - 0.1f, p.z), yaw);
        }

        /// <summary>Остановка в долине: столбик с табличкой цвета линии, фонарь и скамейка у мостовой.</summary>
        public void ValleyStop(WorldGraph.Station s, Vector2 side, Color lineCol)
        {
            if (Rec("ValleyStop", s, side, lineCol)) return;
            var pc = new Vector2(s.pos.x, s.pos.z) + side * 2.4f;
            float yaw = FaceYaw(-side);
            var v = new Vox(V(-1.6f, -0.5f, -0.8f), V(1.6f, 3.4f, 0.8f), 0.125f, 63);
            v.Box(V(-0.1f, 0f, -0.1f), V(0.1f, 2.9f, 0.1f), H("#3E4A45"));
            v.Box(V(-0.5f, 2.1f, -0.12f), V(0.5f, 2.7f, 0.12f), lineCol);
            v.Box(V(-0.35f, 2.25f, -0.14f), V(0.35f, 2.55f, 0.14f), White);
            v.Ball(V(0, 3.05f, 0), 0.18f, Lamp);
            v.Box(V(0.5f, 0f, -0.25f), V(1.5f, 0.45f, 0.35f), WoodLight); v.Box(V(0.5f, 0.45f, 0.25f), V(1.5f, 0.85f, 0.35f), WoodLight);
            Mesh(v, "Остановка «" + s.name + "»", V(pc.x, G(pc), pc.y), yaw);
        }

        /// <summary>
        /// Каменные ступеньки на крутом участке тропинки — вровень с землёй, как врезанные в склон: верх каждой
        /// ступени — верх столбика земли под ней (на 3 см выше — без мерцания), ступени прямоугольные, шириной
        /// 1,4 м вдоль самой тропинки (по её изгибам), с бортиками из тёмного камня; основание уходит в землю.
        /// Не торчат над газоном и не висят.
        /// </summary>
        public void Stairs(Vector3[] path)
        {
            if (Rec("Stairs", path)) return;
            if (path == null || path.Length < 2) return;
            var pts = new List<Vector2>();
            for (int i = 0; i + 1 < path.Length; i++)
            {
                var a = new Vector2(path[i].x, path[i].z); var b = new Vector2(path[i + 1].x, path[i + 1].z);
                int n = Mathf.Max(1, Mathf.CeilToInt((b - a).magnitude / 0.25f));
                for (int k = 0; k < n; k++) pts.Add(Vector2.Lerp(a, b, k / (float)n));
            }
            pts.Add(new Vector2(path[path.Length - 1].x, path[path.Length - 1].z));
            int m = pts.Count;
            var top = new float[m];
            for (int i = 0; i < m; i++) top[i] = Mathf.Round(ModelHeight(pts[i]) * 4f) / 4f;
            var o = pts[0]; float y0 = top[0];
            float lo = float.MaxValue, hi = float.MinValue, x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            for (int i = 0; i < m; i++)
            {
                lo = Mathf.Min(lo, top[i]); hi = Mathf.Max(hi, top[i]);
                x0 = Mathf.Min(x0, pts[i].x); x1 = Mathf.Max(x1, pts[i].x); z0 = Mathf.Min(z0, pts[i].y); z1 = Mathf.Max(z1, pts[i].y);
            }
            const float half = 0.7f, depth = 0.5f;
            float minY = -Mathf.Ceil((y0 - lo + depth + 0.25f) * 4f) / 4f; // клетки — ровно по сетке 0,25 от верха земли
            float maxY = hi - y0 + 0.5f;
            int nx = Mathf.CeilToInt((x1 - x0 + 2f) / 0.25f), ny = Mathf.CeilToInt((maxY - minY) / 0.25f);
            int nz = Mathf.CeilToInt((z1 - z0 + 2f) / 0.25f);
            if (nx <= 0 || ny <= 0 || nz <= 0 || nx > ushort.MaxValue || ny > ushort.MaxValue || nz > ushort.MaxValue || (long)nx * ny * nz > 1024 * 1024)
                throw new InvalidOperationException($"Лестница ({m} точек, {nx}×{ny}×{nz} = {(long)nx * ny * nz} клеток) превышает безопасный предел 1 048 576 до выделения сетки.");
            var v = new Vox(V(x0 - o.x - 1f, minY, z0 - o.y - 1f), V(x1 - o.x + 1f, hi - y0 + 0.5f, z1 - o.y + 1f), 0.25f, 64);
            int Near(Vector3 q, out float d)
            {
                int bi = 0; float bd = float.MaxValue;
                for (int i = 0; i < m; i++) { float dd = (pts[i].x - o.x - q.x) * (pts[i].x - o.x - q.x) + (pts[i].y - o.y - q.z) * (pts[i].y - o.y - q.z); if (dd < bd) { bd = dd; bi = i; } }
                d = Mathf.Sqrt(bd); return bi;
            }
            v.Shape(v.Min, v.Max, q =>
            {
                int j = Near(q, out float d);
                // на концах — не шире самой тропинки: без «лопаты» камня перед первой ступенью
                if (d > half || (j == 0 || j == m - 1) && d > 0.3f) return false;
                float t = top[j] - y0;
                return q.y < t && q.y > t - depth;
            }, q =>
            {
                int j = Near(q, out float d);
                float t = top[j] - y0;
                if (d > half - 0.2f) return StoneDark; // бортики
                if (q.y < t - 0.25f) return StoneDark;
                return (Mathf.RoundToInt(top[j] * 4f) & 1) == 0 ? Stone : Mortar; // ступени чередуются тоном — видно каждую
            });
            Mesh(v, "Ступеньки", V(o.x, y0 + 0.03f, o.y), 0f);
        }

        /// <summary>Остановка: перрон вдоль путей, навес со скамейкой, столб с табличкой цвета линии и фонарём.</summary>
        public void TramStop(WorldGraph.Station s, Vector2 side, Color lineCol)
        {
            if (Rec("TramStop", s, side, lineCol)) return;
            var right = new Vector2(s.dir.y, -s.dir.x);
            float yaw = Mathf.Atan2(s.dir.x, s.dir.y) * Mathf.Rad2Deg + (Vector2.Dot(side, right) > 0 ? 0f : 180f); // пути — по локальной −X
            var pc = new Vector2(s.pos.x, s.pos.z) + side * (3.6f + WorldGraph.TrackGap);
            float y0 = s.pos.y;
            float low = Mathf.Min(ModelHeight(pc), ModelHeight(pc + s.dir * 6f), ModelHeight(pc - s.dir * 6f));
            float found = Mathf.Max(0.5f, y0 - low + 0.6f);
            var v = new Vox(V(-2.4f, -found - 0.5f, -6.5f), V(2.2f, 3.6f, 6.5f), 0.125f, 61);
            // перрон: каменное основание, светлая плитка, жёлтая полоса у края
            v.Box(V(-1.95f, -found, -6f), V(1.7f, 0.32f, 6f), Stone);
            v.Box(V(-1.95f, 0.32f, -6f), V(1.7f, 0.45f, 6f), q => q.x < -1.7f ? H("#F2CF5B") : (Mathf.FloorToInt(q.z * 2f) + Mathf.FloorToInt(q.x * 2f) & 1) == 0 ? H("#E6DDCF") : H("#D9CFBF"));
            // навес
            foreach (var sz in new[] { -2.6f, 2.6f })
            {
                v.Box(V(-1.0f, 0.45f, sz - 0.1f), V(-0.8f, 2.7f, sz + 0.1f), H("#3E4A45"));
                v.Box(V(1.35f, 0.45f, sz - 0.1f), V(1.55f, 2.9f, sz + 0.1f), H("#3E4A45"));
            }
            v.Box(V(1.4f, 0.45f, -2.6f), V(1.55f, 2.6f, 2.6f), q => q.y > 1.4f && q.y < 2.3f ? Glass : Wood);
            v.Shape(V(-1.3f, 2.6f, -3f), V(1.8f, 3.2f, 3f), q => q.y < 2.7f + (q.x + 1.3f) * 0.12f, q => lineCol);
            v.Box(V(0.7f, 0.45f, -1.6f), V(1.3f, 0.9f, 1.6f), WoodLight); // скамейка
            v.Box(V(1.2f, 0.9f, -1.6f), V(1.35f, 1.4f, 1.6f), WoodLight);
            // столб с табличкой цвета линии и фонарём
            v.Box(V(-1.2f, 0.45f, 4.6f), V(-1.0f, 3.1f, 4.8f), H("#3E4A45"));
            v.Box(V(-1.25f, 2.3f, 4.2f), V(-0.95f, 2.9f, 5.2f), lineCol);
            v.Box(V(-1.27f, 2.45f, 4.4f), V(-0.93f, 2.75f, 5.0f), White);
            v.Ball(V(-1.1f, 3.25f, 4.7f), 0.2f, Lamp);
            Mesh(v, "Остановка «" + s.name + "»", V(pc.x, y0, pc.y), yaw);
        }

        public void TramCarOn(WorldGraph.TramLine line, int seed, float phase)
        {
            if (Rec("TramCarOn", line, seed, phase)) return;
            var car = TramCar(seed);
            if (car == null) return;
            var m = car.AddComponent<TramMover>(); m.line = line; m.phase = phase;
        }

        GameObject TramCar(int seed)
        {
            var body = seed % 3 == 0 ? H("#C94A3F") : seed % 3 == 1 ? H("#3D7FA6") : H("#4E8F55"); var cream = H("#F4E8D2");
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

        /// <summary>
        /// Вагончик ходит по линии туда и обратно и стоит на каждой станции (плавно разгоняется и тормозит).
        /// Позже лисички будут садиться на станциях — расписание считается от времени, поэтому его легко предсказать.
        /// </summary>
        public class TramMover : MonoBehaviour
        {
            public WorldGraph.TramLine line; public float phase;
            const float Speed = 8f, Acc = 0.9f, Dwell = 12f; // разгон и торможение — как у настоящего трамвая (~0,9 м/с²)
            Vector3[] path; float[] acc; float[] stops; float cycle, total;

            /// <summary>
            /// Замкнутый маршрут вагона: прямая колея (справа по ходу) — кольцо за конечной — обратная колея — кольцо у
            /// начала. Остановки: на промежуточных станциях — у своего перрона в каждую сторону; на конечной — одна,
            /// перед кольцом (там выходят и садятся), дальше вагон огибает кольцо и уходит, не останавливаясь снова.
            /// </summary>
            void Start()
            {
                var pts = new List<Vector3>();
                int n = line.pts.Length;
                Vector3 Right(int i, float sgn)
                {
                    var d = line.pts[Mathf.Min(n - 1, i + 1)] - line.pts[Mathf.Max(0, i - 1)]; d.y = 0;
                    var r = new Vector3(d.z, 0f, -d.x); return r.sqrMagnitude > 1e-6f ? r.normalized * WorldGraph.TrackGap * sgn : Vector3.zero;
                }
                for (int i = 0; i < n; i++) pts.Add(line.pts[i] + Right(i, 1f));
                float outLen = Len(pts);
                if (line.loopB != null) pts.AddRange(line.loopB);
                float backStart = Len(pts);
                for (int i = n - 1; i >= 0; i--) pts.Add(line.pts[i] + Right(i, 1f) * -1f);
                if (line.loopA != null) pts.AddRange(line.loopA);
                path = pts.ToArray();
                acc = new float[path.Length];
                for (int i = 1; i < path.Length; i++) acc[i] = acc[i - 1] + (path[i] - path[i - 1]).magnitude;
                total = acc[acc.Length - 1];
                var st = new List<float>();
                int last = line.stations.Count - 1, backFrom = path.Length - (line.loopA != null ? line.loopA.Length : 0) - n;
                // остановка — точно напротив перрона: ближайшая точка своей колеи (колея на кривой длиннее или короче оси)
                float Project(int from, int count, Vector3 q)
                {
                    float best = 1e9f, bs = 0f;
                    for (int i = from; i + 1 < from + count; i++)
                    {
                        Vector3 a = path[i], b = path[i + 1]; var ab = b - a; ab.y = 0; var aq = q - a; aq.y = 0;
                        float u = Mathf.Clamp01(Vector3.Dot(aq, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                        var pq = aq - ab * u; float dd = pq.sqrMagnitude;
                        if (dd < best) { best = dd; bs = acc[i] + (acc[i + 1] - acc[i]) * u; }
                    }
                    return bs;
                }
                for (int i = 0; i <= last; i++) if (i > 0) st.Add(Project(0, n, line.stations[i].pos)); // туда (у начала — не стоим: уже стояли перед кольцом)
                for (int i = last; i >= 0; i--) if (i < last) st.Add(Project(backFrom, n, line.stations[i].pos)); // обратно
                st.Sort();
                stops = st.ToArray();
                cycle = 0;
                for (int i = 0; i < stops.Length; i++) cycle += Dwell + Leg(i);
            }
            static float Len(List<Vector3> p) { float s = 0; for (int i = 1; i < p.Count; i++) s += (p[i] - p[i - 1]).magnitude; return s; }
            float Gap(int i) => i + 1 < stops.Length ? stops[i + 1] - stops[i] : total - stops[i] + stops[0];
            // время перегона и путь от остановки: разгон — ход — торможение (короткий перегон — без хода на полной скорости)
            float Leg(int i) { float g = Gap(i); return g >= Speed * Speed / Acc ? g / Speed + Speed / Acc : 2f * Mathf.Sqrt(g / Acc); }
            float Run(int i, float t)
            {
                float g = Gap(i), ta = Speed / Acc, da = 0.5f * Speed * ta;
                if (g >= 2f * da)
                {
                    float tc = (g - 2f * da) / Speed;
                    if (t < ta) return 0.5f * Acc * t * t;
                    if (t < ta + tc) return da + Speed * (t - ta);
                    float t3 = Mathf.Min(t - ta - tc, ta); return da + Speed * tc + Speed * t3 - 0.5f * Acc * t3 * t3;
                }
                float vm = Mathf.Sqrt(g * Acc), th = vm / Acc;
                if (t < th) return 0.5f * Acc * t * t;
                float t2 = Mathf.Min(t - th, th); return g * 0.5f + vm * t2 - 0.5f * Acc * t2 * t2;
            }
            Vector3 At(float s)
            {
                s = Mathf.Repeat(s, total);
                int i = System.Array.BinarySearch(acc, s); if (i < 0) i = ~i;
                i = Mathf.Clamp(i, 1, path.Length - 1);
                return Vector3.Lerp(path[i - 1], path[i], Mathf.InverseLerp(acc[i - 1], acc[i], s));
            }
            void Update()
            {
                if (stops == null || stops.Length < 1 || cycle <= 0) return;
                float t = Mathf.Repeat(Time.time + phase * cycle, cycle), s = stops[0];
                for (int i = 0; i < stops.Length; i++)
                {
                    if (t < Dwell) { s = stops[i]; break; }
                    t -= Dwell;
                    float L = Leg(i);
                    if (t < L) { s = stops[i] + Mathf.Min(Gap(i), Run(i, t)); break; }
                    t -= L;
                }
                var p = At(s); var d = At(s + 3.5f) - At(s - 3.5f);
                transform.position = p + Vector3.up * 0.25f;
                if (d.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(d.normalized, Vector3.up); // и наклон вдоль склона
            }
        }

        // ================= воздушные шары =================

        static readonly List<(string name, Vector2 p)> ports = new List<(string, Vector2)>();

        /// <summary>Причальная башня воздушных шаров: место в графе.</summary>
        static void Port(string name, Vector2 p)
        {
            ports.Add((name, p));
            WorldGraph.AddNode(WorldGraph.NodeKind.BalloonPort, name, p);
        }

        /// <summary>
        /// Причальные башни в деревнях и кольцевой рейс шаров через них (по кругу вокруг острова). Шары на кольце
        /// разнесены по времени: у одной башни никогда не стоят два шара сразу.
        /// </summary>
        static void PlanBalloons()
        {
            foreach (int si in new[] { 1, 2, 3, 4, 5, 6 })
            {
                var c = Island.Settlements[si].c; float r = Island.Settlements[si].r;
                // в деревнях с улицами — на окраине у улицы, а не посреди домов
                bool streetsHere = si <= 3 || si == 5;
                var p = Best(c, r * 2f + 30f, 7700 + si, q =>
                {
                    if (!Ok(q, 6f) || (q - c).magnitude < r * 0.5f || !FlatSpot(q, 4.5f, 1.6f)) return -9999f; // площадка наверху — шире основания (фонари на 5 м); башня — на ровном
                    if (!streetsHere) return -(q - c).magnitude * 0.2f - Slope(q) * 3f;
                    float e = StreetEdge(q, 20f, -1, out _, out _, out _);
                    if (e < 3f || e > 16f) return -9999f;
                    return -Mathf.Abs((q - c).magnitude - r * 1.3f) * 0.3f - e * 0.2f - Slope(q) * 3f;
                }, 300);
                if (!Ok(p, 6f) || !FlatSpot(p, 4.5f, 1.6f)) { TransportLog.Add($"башня шаров у «{Island.Settlements[si].name}»: нет ровного места"); continue; }
                var pp = p;
                Add("BalloonTower", pp, 6f, l => l.BalloonTower(pp, false));
                Port(Island.Settlements[si].name, pp);
                pendingLanes.Add(("к причалу шаров", pp));
            }
            if (ports.Count < 2) return;
            var mid = Island.M(0.5f, 0.5f);
            ports.Sort((a, b) => Mathf.Atan2(a.p.y - mid.y, a.p.x - mid.x).CompareTo(Mathf.Atan2(b.p.y - mid.y, b.p.x - mid.x)));
            var docks = new Vector3[ports.Count];
            for (int i = 0; i < ports.Count; i++) docks[i] = V(ports[i].p.x, TowerTop(ports[i].p), ports[i].p.y);
            for (int i = 0; i < ports.Count; i++)
            {
                int j = (i + 1) % ports.Count;
                WorldGraph.Balloons.Add(new WorldGraph.BalloonRoute { from = ports[i].name, to = ports[j].name, a = docks[i], b = docks[j] });
            }
            int n = Mathf.Min(4, ports.Count - 1);
            for (int k = 0; k < n; k++)
            {
                float ph = k / (float)n; int sd = 1300 + k;
                Add("Balloon", ports[0].p, 0f, l => l.BalloonShuttleOn(docks, sd, ph));
            }
            Spots["причал шаров"] = ports[0].p;
        }

        /// <summary>Шар летит по кольцу причалов: стоит у башни, поднимается, летит, опускается на следующую.</summary>
        public class BalloonShuttle : MonoBehaviour
        {
            public Vector3[] docks; public float phase;
            const float Speed = 7f, Dwell = 14f;
            float cycle;
            float Leg(int i) { var a = docks[i]; var b = docks[(i + 1) % docks.Length]; return new Vector2(b.x - a.x, b.z - a.z).magnitude / Speed + 16f; }
            void Start() { for (int i = 0; i < docks.Length; i++) cycle += Dwell + Leg(i); }
            void Update()
            {
                if (docks == null || docks.Length < 2 || cycle <= 0) return;
                float t = Mathf.Repeat(Time.time + phase * cycle, cycle);
                Vector3 p = docks[0]; float bob = 0f;
                for (int i = 0; i < docks.Length; i++)
                {
                    if (t < Dwell) { p = docks[i]; break; }
                    t -= Dwell;
                    float L = Leg(i);
                    if (t < L)
                    {
                        var a = docks[i]; var b = docks[(i + 1) % docks.Length];
                        float u = t / L, e = u * u * (3f - 2f * u);
                        float lift = 28f + new Vector2(b.x - a.x, b.z - a.z).magnitude * 0.04f;
                        p = Vector3.Lerp(a, b, e);
                        p.y += lift * Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Clamp01(u * 1.15f - 0.075f)), 0.6f);
                        bob = Mathf.Sin(Mathf.PI * u);
                        break;
                    }
                    t -= L;
                }
                p.y += Mathf.Sin(Time.time * 0.5f + phase * 9f) * 0.4f * bob;
                transform.position = p;
                transform.rotation = Quaternion.Euler(0, Time.time * 2f + phase * 90f, 0);
            }
        }

        // ================= родники =================

        /// <summary>У каждой реки и ручья — родник: кольцо замшелых камней и чаша, из которой бежит вода.</summary>
        static void PlanSprings()
        {
            int seed = 7900;
            foreach (var w in Island.Waterways)
            {
                if (!w.spring) continue;
                var p = w.p[0]; int sd = seed++;
                var outDir = (w.p[Mathf.Min(3, w.p.Length - 1)] - w.p[0]).normalized; float lvl = w.surf[0] - 0.05f;
                Add("Spring", p, 4f, l => l.Spring(p, sd, outDir, lvl)); // с камнями кольца (до 3,8 м) — растения и тропинки вокруг, а не сквозь
                WorldGraph.AddNode(WorldGraph.NodeKind.Spring, "Родник: " + w.name, p);
                if (w.name.StartsWith("Лисий")) Spots["родник"] = p;
            }
            {
                // родник Лисьего ручья — на гряде над долиной, у начала ручья
                var p = Town.Creek.PointAt(0f); var outDir = (Town.Creek.PointAt(4f) - p).normalized; float lvl = Town.CreekLevel(0f) - 0.05f;
                int sd = seed++;
                Add("Spring", p, 4f, l => l.Spring(p, sd, outDir, lvl));
                WorldGraph.AddNode(WorldGraph.NodeKind.Spring, "Родник: Лисий ручей", p);
                Spots["родник"] = p;
            }
        }

        public void Spring(Vector2 p, int seed, Vector2 outDir, float level)
        {
            if (Rec("Spring", p, seed, outDir, level)) return;
            // на склоне чаша — у нижнего края (не висит над обрывом), камни кольца — каждый на своей земле:
            // сверху они уходят в склон, и вода будто выходит из горы. В сторону стока в кольце — проём: из чаши вода
            // переливается в ручей (лента ручья начинается у края чаши), а не исчезает за камнями
            float yaw = Mathf.Atan2(outDir.x, outDir.y) * Mathf.Rad2Deg; var rot = Quaternion.Euler(0, yaw, 0); // локальная +Z — к стоку
            float y0 = Mathf.Round((level - 0.25f) * 4f) / 4f, top = 0f;
            var stones = new (Vector2 a, float r, float gy)[7];
            for (int i = 0; i < 7; i++)
            {
                // семь камней по дуге 300°, проём 60° — к стоку (локальная +Z)
                var a = Dir(30f + 25f + i * 42f + Hs(seed, i, 1) * 12f) * (2.2f + Hs(seed, i, 2) * 0.6f);
                var w = rot * V(a.x, 0, a.y);
                float gy = ModelHeight(p + new Vector2(w.x, w.z)) - y0;
                stones[i] = (a, 0.5f + Hs(seed, i, 3) * 0.45f, gy);
                top = Mathf.Max(top, gy);
            }
            var v = new Vox(V(-3.5f, -2.5f, -3.5f), V(3.5f, top + 2f, 3.5f), 0.25f, seed);
            var moss = H("#6F9E5B"); var water = Vox.Glow(H("#9FD8F0"), 0.92f);
            foreach (var (a, r, gy) in stones)
            {
                float cy = Mathf.Max(gy, 0f) + r * 0.5f - 0.2f;
                v.Ball(V(a.x, cy, a.y), new Vector3(r, r * 0.8f, r), q => q.y > cy + r * 0.25f ? moss : Hs(Mathf.FloorToInt(q.x * 4), Mathf.FloorToInt(q.y * 4), Mathf.FloorToInt(q.z * 4)) < 0.5f ? Stone : StoneDark);
                if (gy < -0.3f) v.Cyl(V(a.x, gy - 0.3f, a.y), r * 0.8f, cy - gy + 0.3f, StoneDark); // под камнем на спуске — опора из камня
            }
            v.Cyl(V(0, -2f, 0), 1.3f, 2.25f, q => q.y > 0f && q.x * q.x + q.z * q.z < 1.0f ? water : StoneDark);
            v.Erase(V(-0.9f, 0.1f, -0.9f), V(0.9f, 0.5f, 0.9f));
            // каменный жёлоб-перелив к ручью: низкий край чаши в сторону стока
            v.Box(V(-0.45f, -0.6f, 1.0f), V(0.45f, 0.1f, 2.4f), q => Mathf.Abs(q.x) < 0.25f && q.y > -0.05f ? water : StoneDark);
            Mesh(v, "Родник", V(p.x, y0, p.y), yaw);
        }
    }
}

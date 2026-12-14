using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>Где что стоит: план построек по зонам острова (детерминированно, без случайностей между запусками).</summary>
    public partial class Landmarks
    {
        static Vector2 Nudge(Vector2 p, float r, int seed, float search = 30f)
            => Best(p, search, seed, q => Land(q, r) && DryOfRiver(q, r) && !Overlaps(q, r) && !OnWay(q, r) ? -(q - p).magnitude : -9999f, 120);

        /// <summary>Мост: строится одним куском, а место под ним занято по всей длине — дома на мост не встанут.</summary>
        static void BridgeSite(Vector2 c, Vector2 dir, float len, float width, int kind = 3)
        {
            float yaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
            AddWay("Bridge", c, width * 0.5f + 0.5f, l => l.Bridge(c, yaw, len, width, kind), yaw);
            bridgeSpans.Add((c, dir, len, width));
            for (float t = -len * 0.5f; t <= len * 0.5f + 0.01f; t += 3f)
                if (Mathf.Abs(t) > 1f) AddWay("BridgeDeck", c + dir * t, width * 0.5f + 0.5f, null);
        }

        static bool Ok(Vector2 p, float r) => Land(p, r) && DryOfRiver(p, r) && !Overlaps(p, r) && !OnWay(p, r) && !NearStation(p, r + 9f);

        /// <summary>Идём от точки в сторону dir, пока не дойдём до моря (возвращает последнюю точку на суше).</summary>
        static Vector2 WalkToSea(Vector2 from, Vector2 dir, float max = 500f)
        {
            var p = from;
            for (float d = 0; d < max; d += 2f)
            {
                var q = from + dir * d;
                if (Island.CoastDist(q.x, q.y) < 1.5f) return p;
                p = q;
            }
            return p;
        }

        static Vector2 shoreAt(Vector2 c) => WalkToSea(c, Vector2.right, 500f);

        static void Ring(Vector2 c, int n, float r0, float r1, int seed, float fp, System.Action<Vector2, float, int> place, System.Func<Vector2, bool> fits = null)
        {
            int placed = 0;
            for (int i = 0; i < n * 6 && placed < n; i++)
            {
                float a = i * 137.5f + Hs(seed, i, 1) * 40f;
                var p = c + Dir(a) * Mathf.Lerp(r0, r1, Hs(seed, i, 2));
                if (!Ok(p, fp) || (fits != null && !fits(p))) continue;
                place(p, FaceYaw((c - p).normalized), seed + i * 17);
                placed++;
            }
        }

        /// <summary>Ровное ли место: разброс высот в круге r не больше drop.</summary>
        static bool FlatSpot(Vector2 p, float r, float drop)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            for (int k = 0; k < 13; k++)
            {
                var q = k == 0 ? p : p + Dir(k * 30f) * (k % 2 == 0 ? r : r * 0.55f);
                float y = G(q); lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
            }
            return hi - lo <= drop;
        }

        // Хартбрук и деревни — Landmarks.Towns.cs

        /// <summary>Направление к ближайшей улице столицы.</summary>
        static Vector2 StreetDir(Vector2 p)
        {
            const float e = 2f;
            var g = new Vector2(StreetDist(p.x + e, p.y) - StreetDist(p.x - e, p.y), StreetDist(p.x, p.y + e) - StreetDist(p.x, p.y - e));
            return g.sqrMagnitude < 1e-6f ? Vector2.down : -g.normalized;
        }

        public void BalloonTower(Vector2 p) => BalloonTower(p, true);

        /// <summary>Высота площадки башни воздушных шаров (корзина садится сюда).</summary>
        static float TowerTop(Vector2 p) => Ground(p, 6f, 6f, 0, out _) + 14.4f;

        public void BalloonTower(Vector2 p, bool withBalloon)
        {
            if (Rec("BalloonTower", p, withBalloon)) return;
            float y0 = Ground(p, 6f, 6f, 0, out float low, captureHeight), found = y0 - low + 0.5f;
            var v = new Vox(V(-3.5f, -found - 0.5f, -3.5f), V(3.5f, 17f, 3.5f), 0.25f, 81);
            v.Box(V(-3f, -found, -3f), V(3f, 0.5f, 3f), Stone);
            foreach (var sx in new[] { -1f, 1f }) foreach (var sz in new[] { -1f, 1f })
                    v.Seg(V(sx * 2.4f, 0.5f, sz * 2.4f), V(sx * 1.5f, 14f, sz * 1.5f), 0.25f, Wood);
            for (float y = 3f; y < 14f; y += 3.5f)
            {
                float k = Mathf.Lerp(2.4f, 1.5f, (y - 0.5f) / 13.5f);
                v.Box(V(-k, y, -k - 0.1f), V(k, y + 0.25f, -k + 0.15f), WoodDark); v.Box(V(-k, y, k - 0.15f), V(k, y + 0.25f, k + 0.1f), WoodDark);
                v.Box(V(-k - 0.1f, y, -k), V(-k + 0.15f, y + 0.25f, k), WoodDark); v.Box(V(k - 0.15f, y, -k), V(k + 0.1f, y + 0.25f, k), WoodDark);
            }
            v.Box(V(-2.6f, 14f, -2.6f), V(2.6f, 14.4f, 2.6f), q => Mathf.Repeat(q.x, 0.75f) < 0.25f ? WoodDark : Wood);
            v.Shape(V(-2.6f, 14.4f, -2.6f), V(2.6f, 15.4f, 2.6f), q => Mathf.Abs(q.x) > 2.35f || Mathf.Abs(q.z) > 2.35f, q => q.y > 15.1f || Mathf.Repeat(q.x + q.z, 0.75f) < 0.25f ? WoodDark : (Color?)null);
            foreach (var sx in new[] { -1f, 1f }) foreach (var sz in new[] { -1f, 1f }) v.Ball(V(sx * 2.5f, 15.7f, sz * 2.5f), 0.25f, Lamp);
            // флажки на растяжках
            for (int i = 0; i < 8; i++) v.Box(V(-2.4f + i * 0.65f, 13.4f, -2.65f), V(-2.15f + i * 0.65f, 13.9f, -2.45f), Pick(new[] { H("#E8504A"), H("#F6D365"), H("#5FB3C9"), H("#F27C9B") }, i, 3));
            Mesh(v, "Башня воздушных шаров", V(p.x, y0, p.y), 0);
            if (!withBalloon) return;
            var b = Balloon(V(p.x, y0 + 14.4f, p.y), 5);
            if (captureMesh != null)
                DescribeComponent("Bob", null, -2, Vector3.zero, Quaternion.identity,
                    new[] { 0.35f, 0.5f, 1.5f, 8.5f });
            else if (b != null) b.AddComponent<Bob>().Set(0.35f, 0.5f, 1.5f, 5);
        }

        // ================= гавань столицы =================

        static void PlanHarbor()
        {
            var shores = new List<(Vector2 p, Vector2 dir)>();
            foreach (var u in new[] { 0.533f, 0.552f, 0.598f, 0.615f })
            {
                var p = WalkToSea(Island.M(u, 0.70f), Vector2.down, 400f);
                if (Island.CoastDist(p.x, p.y) > 6f || !DryOfRiver(p, 10f)) continue;
                var sdir = SeaDir(p);
                // причал — у низкого пологого берега, откуда можно уйти на набережную (не под обрывом)
                if (G(p - sdir * 12f) > 4.5f || G(p - sdir * 6f) - G(p) > 2.5f) continue;
                bool near = false; foreach (var o in shores) if ((o.p - p).magnitude < 22f) near = true;
                if (near) continue;
                shores.Add((p, sdir));
            }
            int seed = 3000;
            for (int k = 0; k < shores.Count; k++)
            {
                var (p, dir) = shores[k];
                var perp = new Vector2(dir.y, -dir.x);
                float len = 24f + Hs(k, 1, 31) * 12f;
                var pp = p - dir * 2f;
                Add("Pier", pp + dir * len * 0.5f, 2f, l => l.Pier(pp, dir, len, 3f, false));
                walkEnds.Add((p - dir * 1.5f, -dir)); // с берега к набережной — тропинка
                // лодки у причала
                // у борта: полширины настила + полширины корпуса (большой с запасом 3,4 м — стоял на причале, малый 1,1) + метр воды; малая лодка повёрнута на 8°
                bool big = k % 2 == 0;
                var bpos = p + dir * (len - 5f) + perp * (1.5f + (big ? 3.4f : 1.1f + 0.45f) + 1.1f); float byaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg; int bs = seed++;
                Add("Ship", bpos, 0f, l => l.ShipBob(V(bpos.x, big ? -0.35f : -0.3f, bpos.y), byaw + (big ? 0 : 8f), bs, big, 0.08f, 0.9f, big ? 0.8f : 2f));
                // склады и дома на набережной — лицом к морю
                for (int j = -2; j <= 2; j++)
                {
                    var c = p - dir * (11f + Hs(seed, j, 3) * 5f) + perp * (j * 10.5f + (Hs(seed, j, 4) - 0.5f) * 3f);
                    if (!Ok(c, 4.3f)) continue;
                    float yaw = FaceYaw(dir); int sd = seed++;
                    AddHome(c, 4.3f, yaw, sd, Hs(sd, 2, 2) < 0.5f ? HouseKind.Shop : HouseKind.Town);
                }
            }
            // парусники в заливе и в море
            if (shores.Count > 0) Spots["гавань"] = shores[0].p;
            var bay = Best(Island.BayC + new Vector2(0, -60f), 90f, 33, q => Island.CoastDist(q.x, q.y) < -36f ? -(q - Island.BayC).magnitude : -9999f);
            AddSailing(bay, 28f, 3.2f, 501, true);
            AddSailing(Island.M(-0.05f, 0.55f), 60f, -3f, 502, true);
            AddSailing(Island.M(0.70f, 1.0f), 48f, 2.6f, 503, true);
            AddSailing(Island.M(1.04f, 0.62f), 30f, -2.2f, 504, false);
        }

        static void AddSailing(Vector2 c, float r, float speed, int seed, bool big)
        {
            Add("Ship", c, 0f, l => l.ShipDrift(c, r, speed, seed, big));
        }

        // ================= мыс Маяка и деревня на сваях =================

        static void PlanCape()
        {
            var tip = Island.M(0.972f, 0.45f);
            var lh = Best(tip, 110f, 21, q => { float cd = Island.CoastDist(q.x, q.y); return cd > 8f && cd < 24f ? G(q) - cd * 0.08f : -9999f; }, 400);
            Add("Lighthouse", lh, 5f, l => l.Lighthouse(lh));
            Spots["маяк"] = lh; Spots["сваи"] = shoreAt(Island.Settlements[4].c);
            var kp = Best(lh, 30f, 22, q => Land(q, 8f) && !Overlaps(q, 4.5f) && (q - lh).magnitude > 9f ? -Mathf.Abs((q - lh).magnitude - 13f) : -9999f);
            AddHome(kp, 4.5f, FaceYaw((lh - kp).normalized) + 90f, 2201, HouseKind.Keeper);

            var c = Island.Settlements[4].c;
            var shore = WalkToSea(c, Vector2.right, 500f);
            // ось деревни — по сетке (дома ортогональны): dir — к морю, perp — вдоль берега
            var dir = Dir(Q90(FaceYaw(-SeaDir(shore)))); var perp = new Vector2(dir.y, -dir.x);
            int seed = 4000;
            StiltVillage(shore, dir, perp, ref seed);
            // рыбацкие домики на берегу
            for (int j = -2; j <= 2; j++)
            {
                var p = shore - dir * (10f + Hs(seed, j, 5) * 8f) + perp * (j * 12f + 5f + (Hs(seed, j, 6) - 0.5f) * 5f);
                if (!Ok(p, 4f)) continue;
                float yaw = FaceYaw(dir) + (Hs(seed, j, 7) - 0.5f) * 30f; int sd = seed++;
                AddHome(p, 4f, yaw, sd, HouseKind.Keeper);
            }
        }

        /// <summary>
        /// Деревня на сваях: мостки от удобного места на берегу (откуда можно уйти пешком, а не со скалы) уходят
        /// в воду, от них вдоль берега — настил, а дома стоят по обе стороны настила дверями к нему.
        /// </summary>
        static void StiltVillage(Vector2 shore, Vector2 dir, Vector2 perp, ref int seed)
        {
            const float ya = 2.25f, bw = 2f; // высота настила (как крыльцо дома на сваях) и ширина мостков
            bool found = false; Vector2 land = shore, mid = shore;
            for (int j = 0; j <= 70 && !found; j++)
            {
                float t = ((j & 1) == 0 ? j / 2 : -(j + 1) / 2) * 2f;
                // с моря к берегу: первая сухая точка — место, где мостки выходят на землю
                var s0 = shore + perp * t + dir * 30f; Vector2 l = s0; bool dry = false;
                for (float u = 0f; u < 60f; u += 0.5f) { var q = s0 - dir * u; if (G(q) > 0.3f && Island.CoastDist(q.x, q.y) > 1.5f) { l = q - dir; dry = true; break; } }
                if (!dry) continue;
                // от берега в море — до глубины, где стоят сваи
                Vector2 e = l; bool deep = false;
                for (float u = 0f; u < 30f; u += 0.5f) { e = l + dir * u; if (OverlapsSites(e, 1.5f)) break; if (G(e) < -0.6f) { deep = true; break; } }
                if (!deep || !WorldGraph.Reachable(l, -dir)) continue;
                land = l; mid = e + dir * 5f; found = true;
            }
            if (!found) return;
            void Walk(Vector2 a, Vector2 b)
            {
                var m = (a + b) * 0.5f; var ab = b - a; float len = ab.magnitude;
                var half = Mathf.Abs(ab.x) > Mathf.Abs(ab.y) ? new Vector2(len * 0.5f, bw * 0.5f) : new Vector2(bw * 0.5f, len * 0.5f);
                AddWay("Boardwalk", m, len * 0.5f, l => l.Boardwalk(a, b, ya, bw), FaceYaw(-ab), half);
            }
            Walk(mid, land);
            walkEnds.Add((land, -dir));
            // настил вдоль берега — пока под ним вода и место свободно
            var ends = new List<(Vector2 d, float len)>();
            foreach (var sgn in new[] { 1f, -1f })
            {
                float len = 0f;
                for (float u = 1f; u <= 30f; u += 1f)
                {
                    var q = mid + perp * sgn * u;
                    if (G(q) > -0.3f || OverlapsSites(q, 1.2f) && u > 3f) break;
                    len = u;
                }
                if (len < 4f) continue;
                Walk(mid, mid + perp * sgn * len);
                ends.Add((perp * sgn, len));
            }
            // дома — по обе стороны настила, дверями к нему; не ровным рядом
            // места вдоль настила: с морской стороны — у развилки и через 9,5 м, с береговой — в стороне от мостков
            var spots = new (float along, bool sea)[] { (0f, true), (8f, false), (9.5f, true), (-8f, false), (-9.5f, true),
                (17.5f, false), (19f, true), (-17.5f, false), (-19f, true), (28.5f, true), (-28.5f, true) };
            int homes = 0;
            for (int k = 0; k < spots.Length && homes < 7; k++)
            {
                var (along, sea) = spots[k];
                along += (Hs(seed, k, 1) - 0.5f) * 1.2f;
                bool onWalk = Mathf.Abs(along) < 1f;
                foreach (var (d, len) in ends) if (Vector2.Dot(d, perp) * along > 0f && Mathf.Abs(along) <= len - 1f) onWalk = true;
                if (!onWalk) continue;
                int sd = seed + 7 * k;
                HouseSize(HouseKind.Stilt, sd, out _, out float hd, out _);
                var side = sea ? dir : -dir;
                var p = mid + perp * along + side * (bw * 0.5f + 2.4f + hd * 0.5f - 0.3f - Hs(seed, k, 2) * 0.5f); // крыльцо чуть заходит на настил — дома не по линейке
                float h = G(p);
                if (h > -0.3f || h < -2.6f) continue;
                int n0 = WorldGraph.Homes.Count;
                AddHome(p, 4f, FaceYaw(-side), sd, HouseKind.Stilt);
                if (WorldGraph.Homes.Count > n0) homes++;
            }
            seed += 100;
        }

        /// <summary>Концы мостков на берегу: от них — тропинка к ближайшему пути (как от двери дома).</summary>
        static readonly List<(Vector2 p, Vector2 dir)> walkEnds = new List<(Vector2, Vector2)>();

        // ================= Золотые поля =================

        static void PlanFields()
        {
            var fc = Island.Settlements[1].c;
            var vil = PlanVillage(1, HouseKind.Farm, 52, 1.7f, HouseKind.Cottage, 0.3f);
            if (NearStreetSpot(vil, 13f, 9f, 51, out var b, out float barnYaw))
            {
                Spots["ферма"] = b;
                Add("Barn", b, 8f, l => l.Barn(b, barnYaw), barnYaw, BoxFor(barnYaw, 13f, 9f));
            }
            for (int i = 0; i < 9; i++)
            {
                var p = Best(Island.FieldsC, 150f, 60 + i, q => Land(q, 10f) && Island.ZoneAt(q.x, q.y) == Zone.Fields && !Overlaps(q, 5f) ? Hs(Mathf.RoundToInt(q.x), i, Mathf.RoundToInt(q.y)) : -9999f, 30);
                if (Overlaps(p, 5f)) continue;
                int sd = 600 + i;
                Add("HayBales", p, 5f, l => l.HayBales(p, sd));
            }
            var mills = new List<Vector2>();
            for (int i = 0; i < 3; i++)
            {
                var p = Best(Island.FieldsC, 155f, 70 + i, q =>
                {
                    if (!Land(q, 12f) || !DryOfRiver(q, 6f) || Overlaps(q, 7f) || Slope(q) > 1.4f) return -9999f;
                    foreach (var m in mills) if ((m - q).magnitude < 60f) return -9999f;
                    return G(q) - Slope(q) * 8f; // на холме, но на ровной макушке, а не на склоне
                }, 300);
                mills.Add(p);
                float yaw = Q90(30f + i * 50f);
                Add("Windmill", p, 7f, l => l.Windmill(p, yaw), yaw);
            }
        }

        // ================= Цветущие холмы =================

        static void PlanBlossom()
        {
            var bc = Island.Settlements[2].c;
            PlanVillage(2, HouseKind.Cottage, 81, 1.7f, HouseKind.Farm, 0.2f);
            var s = Best(Island.BlossomC, 130f, 31, q => Land(q, 20f) && Island.ZoneAt(q.x, q.y) == Zone.Blossom && !Overlaps(q, 11f) ? G(q) : -9999f, 400);
            Add("GiantBlossom", s, 11f, l => l.GiantBlossom(s, 31));
            Spots["сакура"] = s;
            var gz = Best(s, 28f, 32, q => Land(q, 6f) && !Overlaps(q, 4f) && (q - s).magnitude > 14f ? G(q) : -9999f);
            Add("Gazebo", gz, 4f, l => l.Gazebo(gz, H("#D98B9C")));
            var mill = Best(Island.BlossomC, 140f, 33, q => Land(q, 12f) && !Overlaps(q, 7f) && (q - s).magnitude > 50f && Slope(q) < 1.4f ? G(q) - Slope(q) * 8f : -9999f, 300);
            Add("Windmill", mill, 7f, l => l.Windmill(mill, 180f), 180f);
        }

        // ================= Морозные пики =================

        static void PlanFrost()
        {
            var fc = Island.Settlements[3].c;
            PlanVillage(3, HouseKind.Chalet, 91, 1.9f);
            // горячие источники — только на ровных уступах (чаша воды на склоне выглядит пролитой)
            Ring(fc, 3, 30f, 58f, 92, 4.5f, (p, yaw, sd) => Add("HotSpring", p, 4.5f, l => l.HotSpring(p, sd)), q => FlatSpot(q, 4.5f, 1.2f));
            var o = Best(Island.FrostC, 220f, 41, q => Island.MountainMask(q.x, q.y) > 0.5f && Island.CoastDist(q.x, q.y) > 25f ? G(q) : -9999f, 700);
            Add("Observatory", o, 5f, l => l.Observatory(o));
            Spots["обсерватория"] = o; Spots["приют"] = fc;
        }

        // ================= озеро Мистмир =================

        static void PlanLake()
        {
            var r = new Vector2(Island.Islets[1].x, Island.Islets[1].y);
            Add("Ruins", r, 8f, l => l.Ruins(r, 7));
            Spots["руины"] = r;
            var bp = Island.LakeC + new Vector2(-18f, 26f);
            Add("Ship", bp, 0f, l => l.ShipBob(V(bp.x, -0.3f, bp.y), 40f, 9, false, 0.06f, 0.8f, 1.5f));
        }

        // ================= Старолесье: Корни =================

        static void PlanElder()
        {
            var c = Island.Settlements[6].c;
            var decks = new List<Vector3>();
            Spots["корни"] = c;
            int seed = 700;
            for (int i = 0; i < 6 && decks.Count < 5; i++)
            {
                var p = c + Dir(i * 72f + Hs(seed, i, 1) * 20f) * (19f + Hs(seed, i, 2) * 7f);
                if (!Land(p, 8f) || Overlaps(p, 7f) || OnWay(p, 7f) || !DryRing(p, 7f)) continue;
                int sd = seed + i; p = Snap(p);
                float y = Mathf.Round(G(p) * 4f) / 4f + 7.5f + Hs(sd, 1, 1) * 3f;
                decks.Add(V(p.x, y, p.y));
                Add("TreeHouse", p, 7f, l => l.TreeHouse(p, sd, out _));
                AddHomeNode(p, 0f, HouseKind.Cottage, p + new Vector2(0f, -5f), 7f); // домик на дереве — тоже жилой (лестница с юга)
            }
            for (int i = 0; i < decks.Count; i++)
            {
                var a = decks[i]; var b = decks[(i + 1) % decks.Count];
                if (decks.Count < 3 && i == decks.Count - 1) break;
                var dd = new Vector2(b.x - a.x, b.z - a.z);
                if (dd.magnitude > 40f || dd.magnitude < 12f) continue;
                var n = dd.normalized;
                var a2 = a + V(n.x, 0, n.y) * 5f; var b2 = b - V(n.x, 0, n.y) * 5f;
                Add("RopeBridge", new Vector2((a.x + b.x) * 0.5f, (a.z + b.z) * 0.5f), 0f, l => l.RopeBridge(a2, b2));
            }
        }

        // ================= Мшистый лес =================

        static void PlanMoss()
        {
            var mc = Island.MossC;
            int seed = 800;
            for (int i = 0, placed = 0; i < 60 && placed < 6; i++)
            {
                var p = mc + Dir(Hs(seed, i, 1) * 360f) * (16f + Hs(seed, i, 2) * 75f);
                if (!Ok(p, 5.5f) || Island.ZoneAt(p.x, p.y) != Zone.Mosslight || !DryRing(p, 5.5f)) continue;
                int sd = seed + i; placed++; p = Snap(p);
                float my = DoorYaw(p, 5.5f, Hs(sd, 4, 4) * 360f);
                var box = new[] { my };
                Add("MushroomHouse", p, 5.5f, l => l.MushroomHouse(p, sd, box[0]), my);
                AddHomeNode(p, my, HouseKind.Cottage, p + new Vector2(-Mathf.Sin(my * Mathf.Deg2Rad), -Mathf.Cos(my * Mathf.Deg2Rad)) * 4f, 5.5f);
                WorldGraph.Homes[WorldGraph.Homes.Count - 1].yawBox = box;
            }
            for (int i = 0, placed = 0; i < 60 && placed < 4; i++)
            {
                var p = mc + Dir(Hs(seed, i, 3) * 360f) * (12f + Hs(seed, i, 4) * 70f);
                if (!Ok(p, 6f) || Island.ZoneAt(p.x, p.y) != Zone.Mosslight || !DryRing(p, 6f)) continue;
                int sd = seed + 100 + i; placed++; p = Snap(p); float yaw = DoorYaw(p, 6f, Hs(sd, 1, 1) * 360f);
                Add("Burrow", p, 6f, l => l.Burrow(p, yaw, sd));
                AddHomeNode(p, yaw, HouseKind.Cottage, p + new Vector2(-Mathf.Sin(yaw * Mathf.Deg2Rad), -Mathf.Cos(yaw * Mathf.Deg2Rad)) * 6.8f, 6f);
            }
            var cave = Best(mc, 100f, 55, q =>
            {
                if (!Ok(q, 8f) || Island.ZoneAt(q.x, q.y) != Zone.Mosslight) return -9999f;
                return Mathf.Abs(G(q.x + 4f, q.y) - G(q.x - 4f, q.y)) + Mathf.Abs(G(q.x, q.y + 4f) - G(q.x, q.y - 4f));
            }, 300);
            var grad = new Vector2(G(cave.x + 4f, cave.y) - G(cave.x - 4f, cave.y), G(cave.x, cave.y + 4f) - G(cave.x, cave.y - 4f));
            float cy = FaceYaw(grad.sqrMagnitude > 1e-4f ? -grad.normalized : Vector2.down);
            Add("CaveArch", cave, 8f, l => l.CaveArch(cave, cy, H("#FFD27A"), true, 56));
            Spots["рынок"] = cave + Dir(cy + 180f) * 9f; // у входа: сюда и ведёт тропинка
        }

        // ================= Хрустальная лощина =================

        static void PlanCrystal()
        {
            var cc = Island.CrystalC;
            int seed = 900;
            for (int i = 0, placed = 0; i < 80 && placed < 16; i++)
            {
                var p = cc + Dir(Hs(seed, i, 1) * 360f) * (8f + Hs(seed, i, 2) * 92f);
                if (!Ok(p, 4f)) continue;
                var z = Island.ZoneAt(p.x, p.y);
                if (z != Zone.Crystal && z != Zone.Meadow && z != Zone.Highlands) continue;
                int sd = seed + i; float size = placed < 4 ? 1.6f + Hs(sd, 3, 3) * 0.6f : 0.7f + Hs(sd, 3, 3) * 0.7f; placed++;
                Add("Crystals", p, 3f * size, l => l.Crystals(p, sd, size));
            }
            var cave = Best(cc, 80f, 95, q => Ok(q, 8f) ? Mathf.Abs(G(q.x + 4f, q.y) - G(q.x - 4f, q.y)) + Mathf.Abs(G(q.x, q.y + 4f) - G(q.x, q.y - 4f)) : -9999f, 300);
            var grad = new Vector2(G(cave.x + 4f, cave.y) - G(cave.x - 4f, cave.y), G(cave.x, cave.y + 4f) - G(cave.x, cave.y - 4f));
            float cy = FaceYaw(grad.sqrMagnitude > 1e-4f ? -grad.normalized : Vector2.down);
            Add("CaveArch", cave, 8f, l => l.CaveArch(cave, cy, H("#B48CF0"), false, 96));
            var mouth = Dir(cy + 180f);
            for (int i = 0; i < 4; i++)
            {
                var p = cave + mouth * (9f + Hs(i, 97, 1) * 5f) + new Vector2(mouth.y, -mouth.x) * ((i - 1.5f) * 6f);
                if (Overlaps(p, 2.5f)) continue;
                int sd = 970 + i; float size = 1.3f + Hs(sd, 2, 2) * 0.8f;
                Add("Crystals", p, 2.5f, l => l.Crystals(p, sd, size));
            }
            Spots["кристаллы"] = cave;
        }

        // ================= Солнечный берег =================

        static void PlanSunshell()
        {
            var sc = Island.Settlements[5].c;
            PlanVillage(5, HouseKind.Beach, 1105, 1.9f, HouseKind.Cottage, 0.35f);
            var d0 = SeaDir(sc);
            var shore = WalkToSea(sc, d0, 300f);
            var dir = SeaDir(shore); var perp = new Vector2(dir.y, -dir.x);
            int seed = 1100;
            for (int j = -5; j <= 5; j++)
            {
                var p = shore - dir * (10f + Hs(seed, j, 1) * 4f) + perp * (j * 7.5f + (Hs(seed, j, 2) - 0.5f) * 2.5f);
                if (j == 0 || G(p) < 0.3f || Overlaps(p, 2.8f)) continue;
                float yaw = FaceYaw(dir) + (Hs(seed, j, 3) - 0.5f) * 16f; int sd = seed++;
                AddHome(p, 2.8f, yaw, sd, HouseKind.Beach);
            }
            var cols = new[] { "#E8504A", "#5FB3C9", "#F6D365", "#F27C9B", "#7FC97F" };
            for (int j = 0; j < 7; j++)
            {
                var p = shore - dir * (3f + Hs(seed, j, 4) * 3f) + perp * ((Hs(seed, j, 5) - 0.5f) * 70f);
                if (G(p) < 0.1f || Overlaps(p, 1.5f)) continue;
                string col = cols[j % cols.Length];
                Add("Parasol", p, 1.5f, l => l.PParasol(V(p.x, G(p), p.y), col));
            }
            var pp = shore - dir * 2f;
            Spots["пляж"] = shore;
            Add("Pier", shore + dir * 20f, 2f, l => l.Pier(pp, dir, 45f, 3f, true));
            walkEnds.Add((shore - dir * 3.5f, -dir));
            AddSailing(shore + dir * 95f + perp * 20f, 26f, 2f, 1150, false);
        }

        // ================= летающие острова и шары =================

        static void PlanSky()
        {
            var spots = new (Vector2 p, float h, float r, bool house)[]
            {
                (Island.M(0.05f, 0.16f), 62f, 16f, true), // главный — с храмом (Island.M(0.115f, 0.085f), 80f, 10f, false),
                (Island.M(0.012f, 0.28f), 48f, 7f, false), (Island.M(0.17f, 0.04f), 95f, 6f, false),
            };
            for (int i = 0; i < spots.Length; i++)
            {
                var s = spots[i]; int sd = 1200 + i;
                Add("SkyIslet", s.p, 0f, l => l.SkyIslet(V(s.p.x, s.h, s.p.y), s.r, sd, s.house));
            }
            // воздушные шары летают рейсами между причальными башнями — см. PlanBalloons
        }
    }
}

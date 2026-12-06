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
        static void BridgeSite(Vector2 c, Vector2 dir, float len, float width)
        {
            float yaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
            AddWay("Bridge", c, width * 0.5f + 0.5f, l => l.Bridge(c, yaw, len, width), yaw);
            bridgeSpans.Add((c, dir, len, width));
            for (float t = -len * 0.5f; t <= len * 0.5f + 0.01f; t += 3f)
                if (Mathf.Abs(t) > 1f) AddWay("BridgeDeck", c + dir * t, width * 0.5f + 0.5f, null);
        }

        static bool Ok(Vector2 p, float r) => Land(p, r) && DryOfRiver(p, r) && !Overlaps(p, r) && !OnWay(p, r);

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

        static void Ring(Vector2 c, int n, float r0, float r1, int seed, float fp, System.Action<Vector2, float, int> place)
        {
            int placed = 0;
            for (int i = 0; i < n * 6 && placed < n; i++)
            {
                float a = i * 137.5f + Hs(seed, i, 1) * 40f;
                var p = c + Dir(a) * Mathf.Lerp(r0, r1, Hs(seed, i, 2));
                if (!Ok(p, fp)) continue;
                place(p, FaceYaw((c - p).normalized), seed + i * 17);
                placed++;
            }
        }

        // ================= Хартбрук =================

        static void PlanCapital()
        {
            var C = Island.Settlements[0].c;
            Square = Best(C, 45f, 11, p => Land(p, 40f) && DryOfRiver(p, 30f) ? -(p - C).magnitude * 0.3f - Mathf.Abs(G(p) - G(C)) * 4f : -9999f);
            var sq = Square;
            Add("Fountain", sq, 4f, l => l.Fountain(sq));
            for (int i = 0; i < 6; i++)
            {
                var sp = sq + Dir(i * 60f + 25f + Hs(i, 3, 3) * 14f) * (9.5f + Hs(i, 4, 4) * 2f);
                float yaw = FaceYaw((sq - sp).normalized) + 180f; int si = i;
                if (OnWay(sp, 1.8f)) continue;
                Add("MarketStall", sp, 1.8f, l => Props.MarketStall(l.root, V(sp.x, G(sp), sp.y), yaw, si));
            }
            var tower = Nudge(sq + new Vector2(-4f, SquareR + 5.5f), 5f, 12, 12f);
            Add("ClockTower", tower, 5.5f, l => l.ClockTower(tower, FaceYaw((sq - tower).normalized)), FaceYaw((sq - tower).normalized));
            var hall = Nudge(sq + new Vector2(-(SquareR + 10f), -3f), 9f, 13, 15f);
            Add("DomeHall", hall, 10f, l => l.DomeHall(hall, FaceYaw((sq - hall).normalized)), FaceYaw((sq - hall).normalized));
            var bt = Nudge(sq + new Vector2(8f, -(SquareR + 11f)), 4f, 14, 15f);
            Add("BalloonTower", bt, 4f, l => l.BalloonTower(bt, false));
            Port("Хартбрук", bt);

            // улицы: лучи от площади и кольцо
            streets.Clear(); segA = segB = null;
            for (int i = 0; i < 6; i++)
            {
                float a0 = 15f + i * 60f + (Hs(i, 5, 5) - 0.5f) * 36f;
                var pts = new List<Vector2>();
                float len = 80f + Hs(i, 6, 6) * 25f;
                for (float r = SquareR - 2f; r <= len; r += 8f)
                    pts.Add(sq + Dir(a0 + Mathf.Sin(r * 0.03f + i * 1.7f) * 24f + (Hs(i, (int)r, 7) - 0.5f) * 6f) * r);
                streets.Add(pts.ToArray());
            }
            var ring = new List<Vector2>();
            for (int i = 0; i <= 28; i++)
            {
                float a = i * 360f / 28f;
                ring.Add(sq + Dir(a) * (52f + (Mathf.PerlinNoise(i * 0.4f, 3f) - 0.5f) * 10f));
            }
            streets.Add(ring.ToArray());

            // мосты там, где улицы пересекают реку
            var capBridges = new List<Vector2>();
            for (int si = 0; si < streets.Count; si++)
            {
                var s = streets[si];
                float best = 999f; Vector2 bp = Vector2.zero, bd = Vector2.zero;
                for (int i = 0; i + 1 < s.Length; i++)
                    for (float t = 0; t < 1f; t += 0.05f)
                    {
                        var q = Vector2.Lerp(s[i], s[i + 1], t);
                        float rd = Island.RiverDist(q.x, q.y);
                        if (rd < best) { best = rd; bp = q; bd = (s[i + 1] - s[i]).normalized; }
                    }
                if (best < Island.RiverHalf(bp.y) + 1f)
                {
                    float len = Island.RiverHalf(bp.y) * 2f + 10f, yaw = Mathf.Atan2(bd.x, bd.y) * Mathf.Rad2Deg;
                    var b = bp;
                    bool near = false;
                    foreach (var o in capBridges) if ((o - b).magnitude < 16f) near = true;
                    if (near) continue; // две улицы сходятся у реки — хватит одного моста
                    capBridges.Add(b);
                    BridgeSite(b, Dir(yaw), len, 5f);
                }
            }

            // дома вокруг площади — лавки лицом к ней
            int seed = 1000;
            for (float a = 0; a < 360f; a += 21f)
            {
                var p = sq + Dir(a + Hs((int)a, 6, 6) * 6f) * (SquareR + 6.5f);
                if (!Ok(p, 4.2f) || StreetDist(p.x, p.y) < 4.5f) continue;
                float yaw = FaceYaw((sq - p).normalized); int sd = seed++;
                AddHome(p, 4.2f, yaw, sd, HouseKind.Shop);
            }
            // дома вдоль улиц
            foreach (var s in streets)
            {
                float carry = 0;
                for (int i = 0; i + 1 < s.Length; i++)
                {
                    var a = s[i]; var b = s[i + 1]; var t = (b - a).normalized; float len = (b - a).magnitude;
                    for (float u = carry; u < len; u += 9.5f + Hs(seed, i, 7) * 3f)
                    {
                        var q = a + t * u;
                        foreach (var side in new[] { -1f, 1f })
                        {
                            var n = new Vector2(t.y, -t.x) * side;
                            var c = q + n * (6.2f + Hs(seed, (int)u, 8) * 1.2f) + t * (Hs(seed, (int)u, 9) - 0.5f) * 2f;
                            float dc = (c - sq).magnitude;
                            if (dc < SquareR + 7f || dc > 98f) continue;
                            if (!Ok(c, 4.3f) || StreetDist(c.x, c.y) < 4.4f) continue;
                            float yaw = FaceYaw(-n) + (Hs(seed, (int)u, 10) - 0.5f) * 6f; int sd = seed++;
                            var kind = dc < 60f && Hs(sd, 1, 12) < 0.45f ? HouseKind.Shop : HouseKind.Town;
                            AddHome(c, 4.3f, yaw, sd, kind);
                        }
                    }
                    carry = 0;
                }
            }
            // дома во дворах между улицами: город плотный, а не «звезда» из рядов
            for (int i = 0; i < 260; i++)
            {
                var c = sq + Dir(Hs(i, 71, 1) * 360f) * (SquareR + 8f + Mathf.Sqrt(Hs(i, 71, 2)) * 70f);
                float sdist = StreetDist(c.x, c.y);
                if (sdist < 5.5f || sdist > 22f || !Ok(c, 4.3f)) continue;
                float yaw = FaceYaw(StreetDir(c)) + (Hs(i, 71, 3) - 0.5f) * 20f; int sd = seed++;
                AddHome(c, 4.3f, yaw, sd, HouseKind.Town);
            }
            // фонари вдоль улиц
            int lamps = 0;
            foreach (var s in streets)
                for (int i = 1; i < s.Length && lamps < 34; i += 2)
                {
                    var t = (s[Mathf.Min(s.Length - 1, i + 1)] - s[i - 1]).normalized;
                    var lp = s[i] + new Vector2(t.y, -t.x) * 3.1f;
                    if (!Land(lp, 3f) || !DryOfRiver(lp, 2f) || Overlaps(lp, 0.8f)) continue;
                    float yaw = FaceYaw(-new Vector2(t.y, -t.x)); lamps++;
                    Add("StreetLamp", lp, 0.8f, l => Props.StreetLamp(l.root, V(lp.x, G(lp), lp.y), yaw));
                }
        }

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
            float y0 = Ground(p, 6f, 6f, 0, out float low), found = y0 - low + 0.5f;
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
            if (b != null) b.AddComponent<Bob>().Set(0.35f, 0.5f, 1.5f, 5);
        }

        // ================= гавань столицы =================

        static void PlanHarbor()
        {
            var shores = new List<(Vector2 p, Vector2 dir)>();
            foreach (var u in new[] { 0.533f, 0.552f, 0.598f, 0.615f })
            {
                var p = WalkToSea(Island.M(u, 0.70f), Vector2.down, 400f);
                if (Island.CoastDist(p.x, p.y) > 6f || !DryOfRiver(p, 10f)) continue;
                shores.Add((p, SeaDir(p)));
            }
            int seed = 3000;
            for (int k = 0; k < shores.Count; k++)
            {
                var (p, dir) = shores[k];
                var perp = new Vector2(dir.y, -dir.x);
                float len = 24f + Hs(k, 1, 31) * 12f;
                var pp = p - dir * 2f;
                Add("Pier", pp + dir * len * 0.5f, 2f, l => l.Pier(pp, dir, len, 3f, false));
                // лодки у причала
                var bpos = p + dir * (len - 5f) + perp * 3.6f; float byaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg; int bs = seed++;
                bool big = k % 2 == 0;
                Add("Ship", bpos, 0f, l => { var go = l.Ship(V(bpos.x, big ? -0.35f : -0.3f, bpos.y), byaw + (big ? 0 : 8f), bs, big); if (go != null) go.AddComponent<Bob>().Set(0.08f, 0.9f, big ? 0.8f : 2f, bs); });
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
            Add("Ship", c, 0f, l =>
            {
                var go = l.Ship(V(c.x, -0.35f, c.y), 0, seed, big);
                if (go == null) return;
                var d = go.AddComponent<Drift>();
                d.center = V(c.x, big ? -0.35f : -0.3f, c.y); d.radius = r; d.speed = speed; d.phase = Hs(seed, 1, 1) * 6.28f; d.bob = 0.12f; d.faceAlong = true;
            });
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
            var dir = SeaDir(shore); var perp = new Vector2(dir.y, -dir.x);
            int seed = 4000;
            for (int j = -3; j <= 3; j++)
            {
                var p = shore + perp * (j * 11f + (Hs(seed, j, 1) - 0.5f) * 5f) + dir * (6f + Hs(seed, j, 2) * 11f);
                float h = G(p);
                if (h > -0.3f || h < -2.2f || Overlaps(p, 4f)) continue;
                float yaw = FaceYaw(-dir) + (Hs(seed, j, 3) - 0.5f) * 40f; int sd = seed++;
                AddHome(p, 4f, yaw, sd, HouseKind.Stilt);
            }
            // рыбацкие домики на берегу
            for (int j = -2; j <= 2; j++)
            {
                var p = shore - dir * (10f + Hs(seed, j, 5) * 8f) + perp * (j * 12f + 5f + (Hs(seed, j, 6) - 0.5f) * 5f);
                if (!Ok(p, 4f)) continue;
                float yaw = FaceYaw(dir) + (Hs(seed, j, 7) - 0.5f) * 30f; int sd = seed++;
                AddHome(p, 4f, yaw, sd, HouseKind.Keeper);
            }
        }

        // ================= Золотые поля =================

        static void PlanFields()
        {
            var fc = Island.Settlements[1].c;
            var b = Nudge(fc + new Vector2(14f, 6f), 9f, 51, 25f);
            Spots["ферма"] = b;
            Add("Barn", b, 10f, l => l.Barn(b, FaceYaw((fc - b).normalized)), FaceYaw((fc - b).normalized));
            Ring(fc, 5, 16f, 34f, 52, 4.5f, (p, yaw, sd) => AddHome(p, 4.5f, yaw, sd, HouseKind.Farm));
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
                    if (!Land(q, 12f) || !DryOfRiver(q, 6f) || Overlaps(q, 7f)) return -9999f;
                    foreach (var m in mills) if ((m - q).magnitude < 60f) return -9999f;
                    return G(q);
                }, 300);
                mills.Add(p);
                float yaw = 30f + i * 50f;
                Add("Windmill", p, 7f, l => l.Windmill(p, yaw), yaw);
            }
        }

        // ================= Цветущие холмы =================

        static void PlanBlossom()
        {
            var bc = Island.Settlements[2].c;
            Ring(bc, 6, 13f, 34f, 81, 4.5f, (p, yaw, sd) => AddHome(p, 4.5f, yaw, sd, HouseKind.Cottage));
            var s = Best(Island.BlossomC, 130f, 31, q => Land(q, 20f) && Island.ZoneAt(q.x, q.y) == Zone.Blossom && !Overlaps(q, 11f) ? G(q) : -9999f, 400);
            Add("GiantBlossom", s, 11f, l => l.GiantBlossom(s, 31));
            Spots["сакура"] = s;
            var gz = Best(s, 28f, 32, q => Land(q, 6f) && !Overlaps(q, 4f) && (q - s).magnitude > 14f ? G(q) : -9999f);
            Add("Gazebo", gz, 4f, l => l.Gazebo(gz, H("#D98B9C")));
            var mill = Best(Island.BlossomC, 140f, 33, q => Land(q, 12f) && !Overlaps(q, 7f) && (q - s).magnitude > 50f ? G(q) : -9999f, 300);
            Add("Windmill", mill, 7f, l => l.Windmill(mill, 210f), 210f);
        }

        // ================= Морозные пики =================

        static void PlanFrost()
        {
            var fc = Island.Settlements[3].c;
            Ring(fc, 6, 11f, 30f, 91, 4.8f, (p, yaw, sd) => AddHome(p, 4.8f, yaw, sd, HouseKind.Chalet));
            Ring(fc, 3, 32f, 46f, 92, 4.5f, (p, yaw, sd) => Add("HotSpring", p, 4.5f, l => l.HotSpring(p, sd)));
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
            Add("Ship", bp, 0f, l => { var go = l.Ship(V(bp.x, -0.3f, bp.y), 40f, 9, false); if (go != null) go.AddComponent<Bob>().Set(0.06f, 0.8f, 1.5f, 9); });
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
                int sd = seed + i;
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
                int sd = seed + i; placed++;
                float my = Hs(sd, 4, 4) * 360f;
                var box = new[] { my };
                Add("MushroomHouse", p, 5.5f, l => l.MushroomHouse(p, sd, box[0]), my);
                AddHomeNode(p, my, HouseKind.Cottage, p + new Vector2(-Mathf.Sin(my * Mathf.Deg2Rad), -Mathf.Cos(my * Mathf.Deg2Rad)) * 4f, 5.5f);
                WorldGraph.Homes[WorldGraph.Homes.Count - 1].yawBox = box;
            }
            for (int i = 0, placed = 0; i < 60 && placed < 4; i++)
            {
                var p = mc + Dir(Hs(seed, i, 3) * 360f) * (12f + Hs(seed, i, 4) * 70f);
                if (!Ok(p, 6f) || Island.ZoneAt(p.x, p.y) != Zone.Mosslight || !DryRing(p, 6f)) continue;
                int sd = seed + 100 + i; placed++; float yaw = Hs(sd, 1, 1) * 360f;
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
                Add("Parasol", p, 1.5f, l => Props.Parasol(l.root, V(p.x, G(p), p.y), col));
            }
            var pp = shore - dir * 2f;
            Spots["пляж"] = shore;
            Add("Pier", shore + dir * 20f, 2f, l => l.Pier(pp, dir, 45f, 3f, true));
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

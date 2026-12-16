using System;
using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>Рецепт украшения долины на объекте: по нему запекание пишет запись в карту.</summary>
    public class PropRecipe : MonoBehaviour { public WorldFile.VPropRec rec; }

    /// <summary>
    /// Украшения Лисьей Долины (часовая башня, колодец, мельница, древнее дерево, мосты, фонари, изгороди,
    /// почтовые ящики, вывески, купол обсерватории, палатки). Генератор пишет записи (вид, место, поворот,
    /// параметры, занятые клетки), запекание кладёт их в карту мира, игра строит по записям — как постройки острова.
    /// </summary>
    public static partial class Town
    {
        static readonly Vector2 Campfire = new Vector2(-77.5f, -23.5f);

        /// <summary>Генератор украшений долины — только для запекания карты.</summary>
        public static void GenValleyProps(VoxelTerrain t, Action<WorldFile.VPropRec> put)
        {
            BenchProbe.Hit(WorldSource.ValleyProps, WorldStep.Generate);
            WorldFile.RequireBake();
            float G(float x, float z) => t.GroundAt(x, z);
            Vector3 At(float x, float z) => new Vector3(x, G(x, z), z);
            Vector3 Low(float x, float z, float r)
            {
                float y = G(x, z);
                for (int a = 0; a < 8; a++) y = Mathf.Min(y, G(x + Mathf.Cos(a * 0.785f) * r, z + Mathf.Sin(a * 0.785f) * r));
                return new Vector3(x, y, z);
            }
            Vector3 OnLot(int lot, float x, float z) => new Vector3(x, LotElev(lot), z);
            WorldFile.VPropRec P(string k, Vector3 pos, float yaw = 0f, int lot = -1, LotKind lk = LotKind.Home, string s = null, params float[] a)
            {
                var r = new WorldFile.VPropRec { k = k, name = k, x = pos.x, y = pos.y, z = pos.z, yaw = yaw, lot = lot, lk = (int)lk, s = s, a = a,
                    le = lot >= 0 ? LotElev(lot) : 0f };
                put(r);
                return r;
            }
            void Block(WorldFile.VPropRec r, params int[] rects) => r.blk = rects;

            // мосты
            foreach (var b in Bridges())
                P("Bridge", new Vector3(b.c.x, b.y, b.c.y), b.yaw, -1, 0, b.wooden ? "w" : null, b.length, b.width);

            // площадь Часов
            if (Alive(8, LotKind.Square))
            {
                const int L = 8; const LotKind K = LotKind.Square;
                Block(P("ClockTower", OnLot(L, 16.5f, -10.5f), 180f, L, K), 15, -12, 3, 3);
                Block(P("Well", OnLot(L, 16.5f, -19.5f), 30f, L, K), 16, -20, 1, 1);
                var poles = new[] { OnLot(L, 2.3f, -9.3f), OnLot(L, 17.7f, -22.7f), OnLot(L, 2.3f, -22.7f), OnLot(L, 13.6f, -9.3f) };
                foreach (var p in poles) P("Pole", p, 0f, L, K, null, 3.4f);
                var top = Vector3.up * 3.4f;
                var tower = OnLot(L, 16.5f, -10.5f) + Vector3.up * 6.2f;
                void Bunt(Vector3 a, Vector3 b) => P("Bunting", a, 0f, L, K, null, b.x, b.y, b.z);
                Bunt(poles[0] + top, poles[3] + top);
                Bunt(poles[0] + top, poles[2] + top);
                Bunt(poles[2] + top, poles[1] + top);
                Bunt(poles[3] + top, tower);
                Bunt(poles[1] + top, tower);
                foreach (var p in new[] { OnLot(L, 2.5f, -21f), OnLot(L, 17.5f, -14f) }) P("StreetLamp", p, 90f, L, K);
                foreach (var tx in new[] { 3, 13 }) P("Parasol", OnLot(L, tx + 1f, -20.5f), 0f, L, K, tx == 3 ? "#E57373" : "#64B5F6");
            }

            // древнее дерево: ствол занимает круг клеток
            {
                var r = P("AncientTree", At(AncientPos.x, AncientPos.y) - Vector3.up * 0.2f);
                var rects = new List<int>();
                for (int x = -3; x <= 3; x++)
                {
                    int dz = Mathf.FloorToInt(Mathf.Sqrt(Mathf.Max(0f, 10 - x * x)));
                    rects.AddRange(new[] { (int)AncientPos.x + x, (int)AncientPos.y - dz, 1, dz * 2 + 1 });
                }
                r.blk = rects.ToArray();
            }
            // мельница на холме: крылья (локальная −Z) — к тропе, стоит по нижнему краю основания
            {
                var toRoad = new Vector2(10f, 33f) - MillPos;
                P("Windmill", Low(MillPos.x, MillPos.y, 2.6f) - Vector3.up * 0.3f, Mathf.Atan2(-toRoad.x, -toRoad.y) * Mathf.Rad2Deg);
            }
            // статуи
            if (Alive(4, LotKind.Park)) Block(P("FoxStatue", OnLot(4, -20.5f, -17.5f), 200f, 4, LotKind.Park, null, 0f), -21, -18, 1, 1);
            if (Alive(6, LotKind.Library)) Block(P("FoxStatue", OnLot(6, 31.5f, -19.5f), 180f, 6, LotKind.Library, null, 1f), 31, -20, 1, 1);
            // пруд
            P("LilyPads", new Vector3(PondCenter.x, -0.25f, PondCenter.y), 0f, -1, 0, null, 5f);

            // фонари вдоль улиц и тропинок (только в долине — в лесу и горах их нет)
            int li = 0;
            foreach (var s in Streets)
            {
                float step = s.footpath ? 7f : 9f;
                for (float tt = step * 0.5f; tt < s.Length; tt += step)
                {
                    li++;
                    var q0 = s.PointAt(tt);
                    var dir = (s.PointAt(Mathf.Min(s.Length, tt + 0.5f)) - s.PointAt(Mathf.Max(0, tt - 0.5f))).normalized;
                    float sd = (li & 1) == 0 ? 1 : -1;
                    var side = new Vector2(dir.y, -dir.x) * sd;
                    // фонари не стоят по линейке: немного вдоль улицы и от края
                    var q = q0 + side * (s.half + 0.5f + Hash01(li, 3) * 0.3f) + dir * ((Hash01(li, 4) - 0.5f) * 1.2f);
                    if (InForest(q.x, q.y) || MountainMask(q.x, q.y) > 0.4f) continue;
                    int lot = LotIdAt(q.x, q.y);
                    if (OnRoad(q.x, q.y) || OnBridge(q.x, q.y) || IsCreek(q.x, q.y) || OnLotPath(q.x, q.y)) continue;
                    if (lot >= 0 && Lots[lot].kind == LotKind.Home) continue;
                    if (q.x < VMinX + 1 || q.x > VMinX + VW - 1 || q.y < VMinZ + 1 || q.y > VMinZ + VH - 1) continue;
                    bool near = false;
                    foreach (var b2 in Bridges()) if ((b2.c - q).magnitude < 5f) near = true;
                    if (near) continue;
                    if ((q - MillPos).magnitude < 6f || (q - AncientPos).magnitude < 4f) continue; // не в мельнице и не в стволе великана
                    float yaw = Mathf.Atan2(-side.x, -side.y) * Mathf.Rad2Deg;
                    Block(P("StreetLamp", At(q.x, q.y), yaw), Mathf.FloorToInt(q.x), Mathf.FloorToInt(q.y), 1, 1);
                }
            }

            // у домов: живая изгородь вдоль улицы, арка над дорожкой, почтовый ящик
            for (int i = 1; i < Lots.Length; i++)
            {
                var l = Lots[i];
                if (l.kind != LotKind.Home || l.removed || l.template < 0) continue; // у пустых участков — ничего лишнего
                float e = LotElev(i);
                int row = l.frontSouth ? l.rect.yMin : l.rect.yMax - 1;
                float zc = row + 0.5f;
                int gapA = Mathf.FloorToInt(l.pathX - 1.5f), gapB = Mathf.FloorToInt(l.pathX + 1.5f);
                if (gapA - l.rect.xMin > 1)
                {
                    float x0 = l.rect.xMin + 0.5f, x1 = gapA;
                    Block(P("Hedge", new Vector3((x0 + x1) / 2f, e, zc), 0f, i, LotKind.Home, null, x1 - x0, i * 10), l.rect.xMin, row, gapA - l.rect.xMin, 1);
                }
                if (l.rect.xMax - gapB > 2)
                {
                    float x0 = gapB + 1, x1 = l.rect.xMax - 0.5f;
                    Block(P("Hedge", new Vector3((x0 + x1) / 2f, e, zc), 0f, i, LotKind.Home, null, x1 - x0, i * 10 + 5), gapB + 1, row, l.rect.xMax - gapB - 1, 1);
                }
                P("FlowerArch", new Vector3(l.pathX, e, zc), 0f, i, LotKind.Home);
                P("Mailbox", new Vector3(l.pathX + 1.2f, e, zc), l.frontSouth ? 180f : 0f, i, LotKind.Home, i % 2 == 0 ? "#6FA3D9" : "#E57373");
            }
            // вывески и маркизы
            if (Alive(5, LotKind.Cafe))
            {
                P("Sign", OnLot(5, 7.6f, -23.94f) + Vector3.up * 2f, 180f, 5, LotKind.Cafe, null, 0f);
                P("Awning", OnLot(5, 2.5f, -23.93f) + Vector3.up * 1.9f, 180f, 5, LotKind.Cafe, "#E57373", 3.2f);
                P("Awning", OnLot(5, 10.5f, -23.93f) + Vector3.up * 1.9f, 180f, 5, LotKind.Cafe, "#E57373", 3.2f);
            }
            if (Alive(6, LotKind.Library)) P("Sign", OnLot(6, 36.6f, -19.94f) + Vector3.up * 2f, 180f, 6, LotKind.Library, null, 1f);

            // обсерватория: купол на крыше
            if (Alive(12, LotKind.Observatory)) P("Dome", OnLot(12, 32f, 53f) + Vector3.up * 2.35f, 0f, 12, LotKind.Observatory);

            // кусты в парке
            foreach (var p in new[] { new Vector2(-35, -33), new Vector2(-25, -27), new Vector2(-34, -26), new Vector2(-43, -35), new Vector2(-19, -22) })
                P("Bush", Low(p.x, p.y, 0.6f), 0f, -1, 0, null, (int)(p.x * 7 + p.y));
            // палатки на лесной поляне — входом к костру
            if (Alive(13, LotKind.Camp))
            {
                foreach (var (tp, col, i, bx, bz) in new[] { (new Vector2(-82.5f, -26f), "#E9A93E", 0, -84, -28), (new Vector2(-70.5f, -27f), "#7FA36B", 1, -72, -29) })
                {
                    var d = Campfire - tp;
                    float yaw = Mathf.Atan2(-d.x, -d.y) * Mathf.Rad2Deg + (Hash01(i, 7) - 0.5f) * 24f;
                    Block(P("Tent", OnLot(13, tp.x, tp.y), yaw, 13, LotKind.Camp, col), bx, bz, 3, 3);
                }
            }
            // лесная тропа выходит к ручью: валун — в стороне, не на тропе
            P("Rock", Low(-95f, 57f, 2.2f) - Vector3.up * 0.9f, 0f, -1, 0, null, 3f, 2f); // по нижнему краю всего валуна
        }

        static float Hash01(int a, int b)
        {
            uint h = (uint)(a * 73856093) ^ (uint)(b * 19349663) ^ 0x9E3779B9u;
            h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15;
            return (h & 0xFFFFFF) / 16777216f;
        }

        /// <summary>Строит украшение долины по записи карты (если его участок цел).</summary>
        internal static int BakedValleyRecipeCalls;

        internal static bool ResolvePropPosition(House h, WorldFile.VPropRec r, out Vector3 pos)
        {
            pos = new Vector3(r.x, r.y, r.z);
            if (r.lot >= 0)
            {
                if (!Alive(r.lot, (LotKind)r.lk)) return false;
                if ((LotKind)r.lk == LotKind.Home && Lots[r.lot].template < 0) return false;
                pos.y += LotElev(r.lot) - r.le; // участок подняли или опустили в редакторе — украшение вместе с ним
            }
            else if (WorldFile.Loaded && LiveAt(r.x, r.z)) // без карты (запекание) LiveAt — везде; высота — из записи
            {
                // правка редактора города: на новом жилом участке, дороге или в ручье украшений не бывает
                int lot = LotIdAt(r.x, r.z);
                if (r.k == "StreetLamp" && ((lot >= 0 && Lots[lot].kind == LotKind.Home) || OnRoad(r.x, r.z) || IsCreek(r.x, r.z))) return false;
                if (r.k != "Bridge" && r.k != "LilyPads" && r.k != "Windmill" && r.k != "AncientTree") pos.y = h.terrain.GroundAt(r.x, r.z);
            }
            return true;
        }

        // Общий вход для исходного рецепта и захвата его геометрии при запекании.
        internal static Styleable CreateValleyProp(Transform root, WorldFile.VPropRec r, Vector3 pos)
        {
            float A(int i, float def = 0f) => r.a != null && i < r.a.Length ? r.a[i] : def;
            switch (r.k)
            {
                case "Bridge": return Props.Bridge(root, pos, r.yaw, A(0), A(1), r.s == "w");
                case "ClockTower": return Props.ClockTower(root, pos, r.yaw);
                case "Well": return Props.Well(root, pos, r.yaw);
                case "Pole": return Props.Pole(root, pos, A(0, 3.4f));
                case "Bunting": return Props.Bunting(root, pos, new Vector3(A(0), A(1), A(2)) + (pos - new Vector3(r.x, r.y, r.z)));
                case "StreetLamp": return Props.StreetLamp(root, pos, r.yaw);
                case "Parasol": return Props.Parasol(root, pos, r.s);
                case "AncientTree": return Props.AncientTree(root, pos);
                case "Windmill": return Props.Windmill(root, pos, r.yaw);
                case "FoxStatue": return Props.FoxStatue(root, pos, r.yaw, A(0) > 0.5f);
                case "LilyPads": return Props.LilyPads(root, pos, (int)A(0, 5));
                case "Hedge": return Props.Hedge(root, pos, r.yaw, A(0), (int)A(1));
                case "FlowerArch": return Props.FlowerArch(root, pos, r.yaw);
                case "Mailbox": return Props.Mailbox(root, pos, r.yaw, r.s);
                case "Sign": return Props.Sign(root, pos, r.yaw, (int)A(0));
                case "Awning": return Props.Awning(root, pos, r.yaw, A(0), r.s);
                case "Dome": return Props.Dome(root, pos);
                case "Tent": return Props.Tent(root, pos, r.yaw, r.s);
                case "Bush": return Props.Bush(root, pos, (int)A(0));
                case "Rock": return Props.Rock(root, pos, (int)A(0), A(1, 1f));
                default: return null;
            }
        }

        static void PlayProp(House h, WorldFile.VPropRec r)
        {
            if (!ResolvePropPosition(h, r, out var pos)) return;
            var root = h.propsRoot;
            BenchProbe.Hit(WorldSource.ValleyProps, WorldStep.Represent);
            Styleable st;
            if (r.baked?.k == WorldFile.BakedEditable)
                st = Landmarks.RestoreEditable(r.baked, WorldFile.Data.strings, root, pos - new Vector3(r.x, r.y, r.z));
            else
            {
                if (WorldFile.Loaded && WorldFile.IsBakedValleyKind(r.k)) BakedValleyRecipeCalls++;
                BenchProbe.Hit(WorldSource.ValleyProps, WorldStep.Generate);
                st = CreateValleyProp(root, r, pos);
                if (st == null) { Debug.LogWarning("FoxLife: неизвестное украшение долины " + r.k); return; }
            }
            if (r.k == "Dome") h.RoofProp(r.lot, st.gameObject);
            st.gameObject.AddComponent<PropRecipe>().rec = r;
            if (r.blk != null)
                for (int i = 0; i + 3 < r.blk.Length; i += 4)
                    for (int x = r.blk[i]; x < r.blk[i] + r.blk[i + 2]; x++)
                        for (int z = r.blk[i + 1]; z < r.blk[i + 1] + r.blk[i + 3]; z++)
                            h.blocked.Add(new Vector2Int(x, z));
        }
    }
}

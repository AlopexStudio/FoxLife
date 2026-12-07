using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// План острова как данные — единый источник и для игры, и для карты.
    /// <list type="bullet">
    /// <item>Места построек — <see cref="Landmarks.Sites"/> (вид сборки, место, радиус, поворот); по ним же собирается мир.</item>
    /// <item>Участки (<see cref="Lots"/>) — у каждого жилого дома; у остальных крупных построек — «будущие» участки
    ///   (все здания острова станут жилыми), дверь — к ближайшему пути.</item>
    /// <item>Пути — дороги, тропинки, рельсы (по земле, виадук, тоннель), реки — из <see cref="WorldGraph"/> и <see cref="Island"/>.</item>
    /// <item>Проверки (<see cref="Check"/>): дом в воде, на дороге, на круче; дверь не к дороге; к дому нет пути;
    ///   постройки налезают друг на друга; участки соседей пересекаются; дорога и рельсы через воду без моста;
    ///   мелкий тоннель, глубокая выемка, высокая насыпь; всё из <see cref="WorldGraph.Check"/>.</item>
    /// </list>
    /// Снимок плана — <see cref="ToJson"/> (worldplan.json), картинки — <see cref="WorldMap"/> (<c>-foxmap</c>).
    /// Порядок работы: правка плана → карта и список проблем → исправление → только потом облёт в 3D.
    /// </summary>
    public static class WorldPlan
    {
        public class Lot
        {
            public int home = -1, site = -1;     // дом в графе мира (−1 — будущий участок постройки)
            public string kind;
            public Vector2 c;                     // центр постройки
            public float yaw, hw, front, back;    // поворот, полуширина, глубина перед лицом (−Z) и за спиной
            public Vector2 door;
            public bool future;
            public string use;                    // «жилой» или «общественный»: пустых декораций на острове нет
            public int x0, z0, x1, z1;            // участок на сетке 1 м (ортогональный), если grid
            public bool grid;
            /// <summary>Точка участка: lx — вправо, lz — назад (+Z постройки).</summary>
            public Vector2 Local(float lx, float lz)
            {
                float s = Mathf.Sin(yaw * Mathf.Deg2Rad), co = Mathf.Cos(yaw * Mathf.Deg2Rad);
                return c + new Vector2(lx * co + lz * s, -lx * s + lz * co);
            }
            public Vector2[] Corners() => grid ? new[] { new Vector2(x0, z0), new Vector2(x1, z0), new Vector2(x1, z1), new Vector2(x0, z1) }
                : new[] { Local(-hw, -front), Local(hw, -front), Local(hw, back), Local(-hw, back) };
        }

        public class Problem
        {
            public int id, sev;                   // 2 — надо чинить, 1 — посмотреть
            public string kind, text;
            public Vector2 p;
        }

        /// <summary>Постройки, которые потом станут жилыми (у них — будущие участки).</summary>
        public static readonly HashSet<string> FutureHomes = new HashSet<string>
            { "ClockTower", "DomeHall", "Lighthouse", "Barn", "Windmill", "Observatory", "Chapel", "WizardTower" };

        /// <summary>Не стоят на земле или сами — путь: проверки «в воде» и «налезает» их не касаются.</summary>
        static readonly HashSet<string> Floating = new HashSet<string>
            { "Ship", "Balloon", "TramCarOn", "Rails", "SkyIslet", "RopeBridge", "GorgeBridge", "Funicular", "Pier", "Bridge", "BridgeDeck", "Platform", "Ruins", "ValleyStop", "Stairs", "Spring" };

        static List<Lot> lots;
        public static List<Lot> Lots { get { if (lots == null) MakeLots(); return lots; } }

        /// <summary>Вода в точке: море, озеро, река, ручей, пруд долины (с запасом margin от берега).</summary>
        public static bool Wet(float x, float z, float margin = 0f)
        {
            if (Island.LakeDist(x, z) < 1f) return true;
            if (Island.RiverDist(x, z) < Island.RiverHalf(z) + margin) return true;
            if (Island.WaterNear(x, z, out float half) < half + margin) return true;
            if (Island.ValleyWeight(x, z) > 0.3f && (Town.CreekDist(x, z) < Town.Creek.half + margin || Town.PondDist(x, z) < Town.PondR + margin)) return true;
            return Town.Height(x, z) < -0.3f;
        }

        static Vector2 Face(float yaw) => new Vector2(-Mathf.Sin(yaw * Mathf.Deg2Rad), -Mathf.Cos(yaw * Mathf.Deg2Rad));
        static float FaceYaw(Vector2 dir) => Mathf.Atan2(-dir.x, -dir.y) * Mathf.Rad2Deg;

        /// <summary>Общественные постройки (остальные участки — жилые).</summary>
        public static readonly HashSet<string> PublicKinds = new HashSet<string>
            { "ClockTower", "DomeHall", "Lighthouse", "Barn", "Windmill", "Observatory", "Chapel" };

        static void MakeLots()
        {
            Landmarks.EnsurePlan();
            lots = new List<Lot>();
            if (WorldFile.Loaded)
            {
                // участки — из карты мира
                foreach (var r in WorldFile.Data.lots)
                    lots.Add(new Lot { kind = r.kind, home = r.home, site = r.site, future = r.future, use = r.use, c = new Vector2(r.x, r.z), yaw = r.yaw, hw = r.hw, front = r.front, back = r.back,
                        door = new Vector2(r.doorX, r.doorZ), x0 = r.x0, z0 = r.z0, x1 = r.x1, z1 = r.z1, grid = r.x1 > r.x0 });
                return;
            }
            var sites = Landmarks.Sites;
            for (int hi = 0; hi < WorldGraph.Homes.Count; hi++)
            {
                var h = WorldGraph.Homes[hi];
                string kind = h.site >= 0 ? sites[h.site].kind : "House";
                float r = h.r > 0 ? h.r : 4.5f, hw, f, b;
                bool town = h.kind == Landmarks.HouseKind.Town || h.kind == Landmarks.HouseKind.Shop;
                if (town) { hw = r * 0.85f + 0.5f; f = r * 0.75f + 1.5f; b = r * 0.75f + 1.5f; }
                else if (h.kind == Landmarks.HouseKind.Beach) { hw = r + 1.5f; f = r + 2f; b = r + 1.5f; }
                else { hw = r + 3f; f = r + 3.5f; b = r + 4f; }
                if (h.site >= 0 && sites[h.site].box.x > 0f)
                {
                    // дом по сетке (улица поселения): двор по бокам и сад за домом, перед домом — до улицы
                    Local(sites[h.site], h.yaw, out float lx, out float lz);
                    hw = lx + (town ? 1.2f : 2.5f); f = lz + (town ? 3.5f : 5f); b = lz + (town ? 3.5f : 6f);
                }
                lots.Add(new Lot { home = hi, site = h.site, kind = kind == "House" ? "House:" + h.kind : kind, c = h.p, yaw = h.yaw, hw = hw, front = f, back = b, door = h.door });
            }
            for (int si = 0; si < sites.Count; si++)
            {
                var s = sites[si];
                if (!FutureHomes.Contains(s.kind) || s.home >= 0) continue;
                float yaw = s.yaw;
                if (float.IsNaN(yaw))
                {
                    // поворот неизвестен (круглая башня) — дверь к ближайшему пути, одна из четырёх сторон
                    float best = 1e9f; Vector2 bd = Vector2.down;
                    for (int a = 0; a < 4; a++)
                    {
                        var d = new Vector2(Mathf.Sin(a * 90f * Mathf.Deg2Rad), Mathf.Cos(a * 90f * Mathf.Deg2Rad));
                        var q = s.p + d * (s.r + 6f);
                        float pd = WorldGraph.PathDist(q.x, q.y);
                        if (pd < best) { best = pd; bd = d; }
                    }
                    yaw = FaceYaw(bd);
                }
                yaw = Landmarks.Q90(yaw);
                lots.Add(new Lot { site = si, kind = s.kind, c = s.p, yaw = yaw, hw = s.r + 2f, front = s.r + 3f, back = s.r + 2f, door = s.p + Face(yaw) * (s.r + 1.2f), future = true });
            }
            FitLots();
            GridLots();
            foreach (var l in lots)
                l.use = l.future ? (PublicKinds.Contains(l.kind) ? "общественный" : "жилой")
                    : l.home >= 0 && WorldGraph.Homes[l.home].kind == Landmarks.HouseKind.Shop ? "общественный" : "жилой";
        }

        /// <summary>
        /// Участки — на сетку 1 м: поворот ортогональный, края округляются (но дом с крыльцом всегда внутри),
        /// потом соседи, налезшие друг на друга после округления, делят полосу пополам.
        /// </summary>
        static void GridLots()
        {
            var keep = new RectInt[lots.Count];
            for (int i = 0; i < lots.Count; i++)
            {
                var l = lots[i];
                l.yaw = Landmarks.Q90(l.yaw);
                Aabb(l.Corners(), out float ax0, out float az0, out float ax1, out float az1);
                MinSize(l, out float mhw, out float mf, out float mb);
                var m = new Lot { c = l.c, yaw = l.yaw, hw = mhw, front = mf, back = mb };
                Aabb(m.Corners(), out float mx0, out float mz0, out float mx1, out float mz1);
                l.x0 = Mathf.Min(Mathf.RoundToInt(ax0), Mathf.FloorToInt(mx0)); l.x1 = Mathf.Max(Mathf.RoundToInt(ax1), Mathf.CeilToInt(mx1));
                l.z0 = Mathf.Min(Mathf.RoundToInt(az0), Mathf.FloorToInt(mz0)); l.z1 = Mathf.Max(Mathf.RoundToInt(az1), Mathf.CeilToInt(mz1));
                keep[i] = new RectInt(Mathf.FloorToInt(mx0), Mathf.FloorToInt(mz0), Mathf.CeilToInt(mx1) - Mathf.FloorToInt(mx0), Mathf.CeilToInt(mz1) - Mathf.FloorToInt(mz0));
                l.grid = true;
            }
            for (int i = 0; i < lots.Count; i++)
                for (int j = i + 1; j < lots.Count; j++)
                {
                    Lot a = lots[i], b = lots[j];
                    int ox = Mathf.Min(a.x1, b.x1) - Mathf.Max(a.x0, b.x0), oz = Mathf.Min(a.z1, b.z1) - Mathf.Max(a.z0, b.z0);
                    if (ox <= 0 || oz <= 0) continue;
                    // режем по той оси, где налезают меньше; граница — посередине, но не внутрь самих домов
                    if (ox <= oz)
                    {
                        bool aLeft = a.c.x < b.c.x; var L = aLeft ? a : b; var R = aLeft ? b : a; var kL = aLeft ? keep[i] : keep[j]; var kR = aLeft ? keep[j] : keep[i];
                        int cut = Mathf.Clamp(Mathf.RoundToInt((Mathf.Max(L.x0, R.x0) + Mathf.Min(L.x1, R.x1)) * 0.5f), kL.xMax, Mathf.Max(kL.xMax, kR.xMin));
                        L.x1 = Mathf.Min(L.x1, cut); R.x0 = Mathf.Max(R.x0, cut);
                    }
                    else
                    {
                        bool aLow = a.c.y < b.c.y; var L = aLow ? a : b; var R = aLow ? b : a; var kL = aLow ? keep[i] : keep[j]; var kR = aLow ? keep[j] : keep[i];
                        int cut = Mathf.Clamp(Mathf.RoundToInt((Mathf.Max(L.z0, R.z0) + Mathf.Min(L.z1, R.z1)) * 0.5f), kL.yMax, Mathf.Max(kL.yMax, kR.yMin));
                        L.z1 = Mathf.Min(L.z1, cut); R.z0 = Mathf.Max(R.z0, cut);
                    }
                }
        }

        static void Aabb(Vector2[] cs, out float x0, out float z0, out float x1, out float z1)
        {
            x0 = z0 = float.MaxValue; x1 = z1 = float.MinValue;
            foreach (var q in cs) { x0 = Mathf.Min(x0, q.x); z0 = Mathf.Min(z0, q.y); x1 = Mathf.Max(x1, q.x); z1 = Mathf.Max(z1, q.y); }
        }

        /// <summary>Полуразмеры постройки-прямоугольника в её собственных осях (x — вдоль фасада, z — вглубь).</summary>
        static void Local(Landmarks.Site s, float yaw, out float lx, out float lz)
        {
            bool rot = Mathf.Abs(Mathf.Sin(yaw * Mathf.Deg2Rad)) > 0.5f;
            lx = rot ? s.box.y : s.box.x; lz = rot ? s.box.x : s.box.y;
        }

        /// <summary>Самый маленький участок: дом и полметра вокруг, перед дверью — крыльцо.</summary>
        static void MinSize(Lot l, out float hw, out float front, out float back)
        {
            var s = Landmarks.Sites[l.site];
            float r = l.home >= 0 && WorldGraph.Homes[l.home].r > 0 ? WorldGraph.Homes[l.home].r : s.r;
            hw = r * 0.72f + 0.6f; back = r * 0.72f + 0.6f;
            if (s.box.x > 0f) { Local(s, l.yaw, out float lx, out float lz); hw = lx + 0.3f; back = lz + 0.3f; }
            front = Mathf.Max(s.box.x > 0f ? back + 0.5f : r * 0.72f + 0.6f, (l.door - l.c).magnitude + 0.4f);
        }

        /// <summary>Участок задевает дорогу, рельсы (не тоннель) или воду — кроме полосы у калитки (там дорожка к улице).</summary>
        static int LotHits(Lot l, bool wetToo)
        {
            int n = 0;
            for (float lz = -l.front + 1.5f; lz <= l.back; lz += 2f)
                for (float lx = -l.hw; lx <= l.hw; lx += 2f)
                {
                    var q = l.Local(lx, lz);
                    if (Island.RoadDist(q.x, q.y) < 1.7f || Landmarks.StreetEdge(q.x, q.y, 2f, out _) < 0.2f) n++;
                    else if (WorldGraph.RailDist(q.x, q.y, out _, out int m) < 2f && m != 2) n++;
                    else if (wetToo && Wet(q.x, q.y)) n++;
                }
            return n;
        }

        /// <summary>
        /// Участки подгоняются под место: сначала — желаемый размер (в столице тесно, на хуторе — двор), потом
        /// сжимаются, пока не перестанут задевать соседей, дороги и рельсы (но не меньше самого дома).
        /// </summary>
        static void FitLots()
        {
            var min = new (float hw, float f, float b)[lots.Count];
            for (int i = 0; i < lots.Count; i++) { MinSize(lots[i], out float a, out float b, out float c); min[i] = (a, b, c); }
            void Shrink(int i)
            {
                var l = lots[i];
                l.hw = Mathf.Max(min[i].hw, Mathf.Lerp(min[i].hw, l.hw, 0.8f) - 0.05f);
                l.front = Mathf.Max(min[i].f, Mathf.Lerp(min[i].f, l.front, 0.8f) - 0.05f);
                l.back = Mathf.Max(min[i].b, Mathf.Lerp(min[i].b, l.back, 0.8f) - 0.05f);
            }
            bool AtMin(int i) => lots[i].hw <= min[i].hw + 0.01f && lots[i].front <= min[i].f + 0.01f && lots[i].back <= min[i].b + 0.01f;
            for (int it = 0; it < 14; it++)
            {
                bool changed = false;
                for (int i = 0; i < lots.Count; i++)
                {
                    if (!AtMin(i) && LotHits(lots[i], !(lots[i].home >= 0 && WorldGraph.Homes[lots[i].home].kind == Landmarks.HouseKind.Stilt)) > 0) { Shrink(i); changed = true; }
                    for (int j = i + 1; j < lots.Count; j++)
                    {
                        if ((lots[i].c - lots[j].c).magnitude > 60f) continue;
                        if (ObbOverlap(lots[i], lots[j]) > 0.2f && !(AtMin(i) && AtMin(j))) { Shrink(i); Shrink(j); changed = true; }
                    }
                }
                if (!changed) break;
            }
        }

        public static void Clear() { lots = null; problems = null; }

        static List<Problem> problems;

        /// <summary>Все проблемы плана (считаются один раз; несколько секунд).</summary>
        public static List<Problem> Check()
        {
            if (problems != null) return problems;
            Landmarks.EnsurePlan();
            var res = new List<Problem>();
            void P(int sev, string kind, Vector2 p, string text) => res.Add(new Problem { sev = sev, kind = kind, p = p, text = text });
            var sites = Landmarks.Sites;
            string Where(Vector2 p) => $"{p.x:0},{p.y:0}";

            // ---------- дома ----------
            foreach (var lot in Lots)
            {
                if (lot.future) continue;
                var h = WorldGraph.Homes[lot.home];
                float r = h.r > 0 ? h.r : 4.5f;
                bool stilt = h.kind == Landmarks.HouseKind.Stilt, tree = lot.kind == "TreeHouse";
                string name = lot.kind.StartsWith("House:") ? "дом " + h.kind : lot.kind;
                // вода под домом
                int wet = 0;
                for (int a = 0; a < 9; a++)
                {
                    var q = a == 0 ? h.p : h.p + new Vector2(Mathf.Sin(a * 45f * Mathf.Deg2Rad), Mathf.Cos(a * 45f * Mathf.Deg2Rad)) * r * 0.7f;
                    if (Wet(q.x, q.y)) wet++;
                }
                if (!stilt && wet > 0) P(2, "дом в воде", h.p, $"{name} в {Where(h.p)}: под ним вода ({wet} из 9 точек)");
                // дорога и рельсы
                float rd = Island.RoadDist(h.p.x, h.p.y);
                if (rd - r * 0.8f < 2f) P(2, "дом на дороге", h.p, $"{name} в {Where(h.p)} стоит на дороге (до оси {rd:0.0} м при радиусе {r:0.0})");
                float rl = WorldGraph.RailDist(h.p.x, h.p.y, out _, out int mode);
                if (mode != 2 && rl - r * 0.8f < 2.2f) P(2, "дом на рельсах", h.p, $"{name} в {Where(h.p)} стоит на рельсах (до оси {rl:0.0} м)");
                // круча под домом
                if (!stilt && !tree && lot.kind != "Burrow") // нора нарочно в склоне холма
                {
                    float lo = 1e9f, hi = -1e9f;
                    for (int a = 0; a < 9; a++)
                    {
                        var q = a == 0 ? h.p : h.p + new Vector2(Mathf.Sin(a * 45f * Mathf.Deg2Rad), Mathf.Cos(a * 45f * Mathf.Deg2Rad)) * r * 0.8f;
                        float y = Town.Height(q.x, q.y); lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
                    }
                    if (hi - lo > 3f) P(1, "дом на круче", h.p, $"{name} в {Where(h.p)}: перепад под домом {hi - lo:0.0} м");
                }
                if (stilt) continue;
                // дверь: к пути, а не спиной
                var face = (h.door - h.p).normalized;
                var back = h.p - face * (r * 0.75f + 1.2f);
                // путь — дорога, тропинка, улица поселения или его площадь (лужайка): дома вокруг площади смотрят на неё
                float Way(Vector2 q, Vector2 f)
                {
                    float d = WorldGraph.PathDist(q.x, q.y);
                    d = Mathf.Min(d, Mathf.Max(0f, Landmarks.StreetEdge(q.x, q.y, 16f, out _)));
                    for (float t = 0; t < d; t += 2f) if (Landmarks.PlazaAt(q.x + f.x * t, q.y + f.y * t, out _)) { d = t; break; }
                    return d;
                }
                float pdDoor = Way(h.door, face), pdBack = Way(back, -face);
                if (pdDoor > 5f && pdDoor < 14f && pdBack + 2f < pdDoor) P(1, "дверь не к дороге", h.door, $"{name} в {Where(h.p)}: дверь смотрит от пути (у двери до пути {pdDoor:0.0} м, за домом {pdBack:0.0} м)");
                if (Wet(h.door.x, h.door.y)) P(2, "дверь в воду", h.door, $"{name} в {Where(h.p)}: дверь выходит в воду");
                else
                {
                    float dy = Mathf.Abs(Town.Height(h.door.x, h.door.y) - Town.Height(h.p.x, h.p.y));
                    if (!tree && dy > 2.2f) P(1, "дверь над обрывом", h.door, $"{name} в {Where(h.p)}: у двери перепад {dy:0.0} м");
                }
                // к дому должен вести путь
                bool lane = pdDoor < 14f;
                if (!lane) foreach (var l in WorldGraph.Lanes) if ((l.p[0] - h.door).magnitude < 3f || (l.p[l.p.Length - 1] - h.door).magnitude < 3f) { lane = true; break; }
                if (!lane) P(2, "нет пути к дому", h.door, $"{name} в {Where(h.p)}: к двери не ведёт ни дорога, ни тропинка (до пути {pdDoor:0} м)");
            }

            // ---------- постройки налезают друг на друга ----------
            for (int i = 0; i < sites.Count; i++)
            {
                var a = sites[i];
                if (a.way || a.r < 1.2f || a.build == null || Floating.Contains(a.kind)) continue;
                for (int j = i + 1; j < sites.Count; j++)
                {
                    var b = sites[j];
                    if (b.way || b.r < 1.2f || b.build == null || Floating.Contains(b.kind)) continue;
                    float over = Landmarks.SiteOverlap(a, b);
                    if (over > 1f) P(over > 3f ? 2 : 1, "налезают", (a.p + b.p) * 0.5f, $"{a.kind} в {Where(a.p)} и {b.kind} в {Where(b.p)} налезают на {over:0.0} м");
                }
                if (!a.kind.StartsWith("House") && Wet(a.p.x, a.p.y)) P(2, "в воде", a.p, $"{a.kind} в {Where(a.p)} стоит в воде");
                if (!a.kind.StartsWith("House"))
                {
                    float rd = Island.RoadDist(a.p.x, a.p.y);
                    if (a.r >= 2f && rd - a.r * 0.8f < 1.7f) P(2, "на дороге", a.p, $"{a.kind} в {Where(a.p)} стоит на дороге (до оси {rd:0.0} м)");
                }
            }

            // ---------- участки ----------
            var L = Lots;
            for (int i = 0; i < L.Count; i++)
                for (int j = i + 1; j < L.Count; j++)
                {
                    if ((L[i].c - L[j].c).magnitude > 60f) continue;
                    float pen = ObbOverlap(L[i], L[j]);
                    if (pen > 1.5f) P(1, "участки пересекаются", (L[i].c + L[j].c) * 0.5f, $"участки {LotName(L[i])} и {LotName(L[j])} пересекаются на {pen:0.0} м");
                }
            foreach (var lot in L)
            {
                int n = 0, wetN = 0, road = 0, rail = 0;
                foreach (var q in Samples(lot))
                {
                    n++;
                    if (Wet(q.x, q.y)) wetN++;
                    if (Island.RoadDist(q.x, q.y) < 1.7f) road++;
                    if (WorldGraph.RailDist(q.x, q.y, out _, out int m) < 2f && m != 2) rail++;
                }
                if (n == 0) continue;
                bool stilt = lot.home >= 0 && WorldGraph.Homes[lot.home].kind == Landmarks.HouseKind.Stilt;
                if (!stilt && wetN > n * 0.2f) P(1, "участок в воде", lot.c, $"участок {LotName(lot)}: {wetN * 100 / n} % под водой");
                if (road > 0) P(1, "участок на дороге", lot.c, $"через участок {LotName(lot)} идёт дорога ({road * 4} м²)");
                if (rail > 0) P(1, "участок на рельсах", lot.c, $"через участок {LotName(lot)} идут рельсы ({rail * 4} м²)");
            }

            // ---------- дороги через воду без моста ----------
            bool NearBridge(Vector2 q)
            {
                foreach (var b in Landmarks.bridgeSpans)
                {
                    var d = q - b.c; float along = Vector2.Dot(d, b.dir), across = Mathf.Abs(d.x * b.dir.y - d.y * b.dir.x);
                    if (Mathf.Abs(along) < b.len * 0.5f + 2f && across < b.width * 0.5f + 2f) return true;
                }
                return false;
            }
            for (int ri = 0; ri < Island.Roads.Length; ri++)
            {
                var r = Island.Roads[ri]; int run = 0; Vector2 first = Vector2.zero;
                for (int i = 0; i <= r.Length; i++)
                {
                    bool bad = i < r.Length && Island.ValleyWeight(r[i].x, r[i].y) < 0.3f && Wet(r[i].x, r[i].y, -0.3f) && !NearBridge(r[i]);
                    if (bad) { if (run == 0) first = r[i]; run++; }
                    else if (run > 0) { P(2, "дорога через воду", first, $"дорога «{Island.RoadNames[ri]}» идёт через воду без моста в {Where(first)} ({run} точек)"); run = 0; }
                }
            }
            for (int li = 0; li < WorldGraph.Lanes.Count; li++)
            {
                var l = WorldGraph.Lanes[li]; int run = 0; Vector2 first = Vector2.zero;
                for (int i = 0; i <= l.p.Length; i++)
                {
                    bool bad = i < l.p.Length && Island.ValleyWeight(l.p[i].x, l.p[i].y) < 0.3f && Wet(l.p[i].x, l.p[i].y, -0.3f) && !NearBridge(l.p[i]);
                    if (bad) { if (run == 0) first = l.p[i]; run++; }
                    else if (run > 0) { P(1, "тропинка через воду", first, $"тропинка «{l.name}» идёт через воду в {Where(first)} ({run} точек)"); run = 0; }
                }
            }

            // ---------- рельсы ----------
            foreach (var t in WorldGraph.Trams)
            {
                string cur = null; Vector2 first = Vector2.zero; float worst = 0; int run = 0;
                void Flush()
                {
                    if (cur == null) return;
                    float len = run * 1.5f;
                    if (len >= 3f) P(cur == "рельсы по воде" ? 2 : 1, cur, first, $"{t.name}: {cur} в {Where(first)} — {len:0} м, до {worst:0.0} м");
                    cur = null; run = 0; worst = 0;
                }
                for (int i = 0; i < t.pts.Length; i++)
                {
                    var q = t.pts[i]; var q2 = new Vector2(q.x, q.z);
                    if (t.inValley[i]) { Flush(); continue; }
                    float nat = Routes.Nat(q.x, q.z);
                    string kind = null; float v = 0;
                    if (t.mode[i] == 0 && Wet(q.x, q.z, -0.3f) && !NearBridge(q2)) { kind = "рельсы по воде"; v = 0; }
                    else if (t.mode[i] == 2 && nat - q.y < 2.5f) { kind = "мелкий тоннель"; v = nat - q.y; }
                    else if (t.mode[i] == 0 && nat - q.y > 6f) { kind = "глубокая выемка"; v = nat - q.y; }
                    else if (t.mode[i] == 0 && q.y - nat > 5f) { kind = "высокая насыпь"; v = q.y - nat; }
                    if (kind != cur) { Flush(); if (kind != null) { cur = kind; first = q2; } }
                    if (kind != null) { run++; worst = Mathf.Max(worst, v); }
                }
                Flush();
            }

            // ---------- тропинки: по обрыву, недостроенные ----------
            foreach (var l in WorldGraph.Lanes)
            {
                // короткая крутая лестница (до ~2 м) — нормально; обрыв — когда круто подряд выше 2,5 м
                float run = 0f; Vector2 runAt = Vector2.zero; float worst = 0f;
                for (int i = 0; i + 1 < l.p.Length; i++)
                {
                    var a = l.p[i]; var b = l.p[i + 1]; float len = Mathf.Max(0.5f, (b - a).magnitude);
                    float rise = Mathf.Abs(Town.Height(b.x, b.y) - Town.Height(a.x, a.y)), gr = rise / len;
                    if (gr > 0.85f && Island.ValleyWeight(a.x, a.y) < 0.3f) { if (run == 0f) runAt = a; run += rise; worst = Mathf.Max(worst, gr); }
                    else run = 0f;
                    if (run > 2.5f)
                    {
                        P(1, "тропинка по обрыву", runAt, $"тропинка «{l.name}» в {Where(runAt)}: подъём {run:0.0} м при уклоне до {worst * 100:0} % — даже ступенькам круто");
                        break;
                    }
                }
            }
            foreach (var (name, from) in WorldGraph.NoLane)
                P(1, "нет тропинки", from, $"тропинка «{name}» от {Where(from)}: путь по земле не найден (прямой линией не рисуем)");

            // ---------- постройки на склоне, дома вплотную, постройки у станций ----------
            for (int ai = 0; ai < sites.Count; ai++)
            {
                var a = sites[ai];
                if (a.way || a.build == null || a.r < 1.2f || Floating.Contains(a.kind)) continue;
                if (Landmarks.PadKinds.Contains(a.kind))
                {
                    // под огородом, стоянкой, сараем земля должна быть выровнена: перепад по габариту
                    float lo = 1e9f, hi = -1e9f; float rr = a.box.x > 0f ? Mathf.Min(a.box.x, a.box.y) : a.r * 0.7f;
                    for (int k = 0; k < 9; k++)
                    {
                        var q = k == 0 ? a.p : a.p + new Vector2(Mathf.Sin(k * 45f * Mathf.Deg2Rad), Mathf.Cos(k * 45f * Mathf.Deg2Rad)) * rr;
                        float y = Town.Height(q.x, q.y); lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
                    }
                    if (hi - lo > 1.2f && lo > 0.3f) P(1, "на склоне", a.p, $"{a.kind} в {Where(a.p)}: перепад земли под ним {hi - lo:0.0} м (площадка не выровнена)");
                }
                if (a.kind != "TramStop" && a.kind != "Signpost" && Island.ValleyWeight(a.p.x, a.p.y) < 0.3f && Landmarks.NearStation(a.p, a.r + 4f))
                    P(1, "у станции", a.p, $"{a.kind} в {Where(a.p)} стоит на перроне или вплотную к станции");
                if (a.home < 0 || a.box.x <= 0f) continue;
                for (int bi = ai + 1; bi < sites.Count; bi++)
                {
                    var b = sites[bi];
                    if (b.home < 0 || b.box.x <= 0f || (a.p - b.p).sqrMagnitude > 900f) continue;
                    float gx = Mathf.Abs(a.p.x - b.p.x) - a.box.x - b.box.x, gz = Mathf.Abs(a.p.y - b.p.y) - a.box.y - b.box.y;
                    float gap = Mathf.Max(gx, gz);
                    if (gap < 0.9f && gap > -1f) P(1, "дома вплотную", (a.p + b.p) * 0.5f, $"дома в {Where(a.p)} и {Where(b.p)}: между стенами {Mathf.Max(0f, gap):0.0} м");
                }
            }

            // ---------- рельсы: крутые повороты, станции на изгибе и у порталов ----------
            foreach (var t in WorldGraph.Trams)
            {
                float rad = WorldGraph.MinRadius(t, out var at);
                if (rad < 22f) P(1, "крутой поворот рельсов", at, $"{t.name}: радиус поворота {rad:0} м в {Where(at)} (вагон так не повернёт)");
                foreach (var st in t.stations)
                {
                    var sp = new Vector2(st.pos.x, st.pos.z);
                    int bestI = 0; float bd = 1e9f;
                    for (int i = 0; i < t.pts.Length; i++) { float d = (new Vector2(t.pts[i].x, t.pts[i].z) - sp).sqrMagnitude; if (d < bd) { bd = d; bestI = i; } }
                    bool portal = false; float turn = 0f;
                    for (int i = Mathf.Max(1, bestI - 6); i < Mathf.Min(t.pts.Length - 1, bestI + 6); i++)
                    {
                        if (t.mode[i] != 0 && !t.inValley[i]) portal = true;
                        var d0 = t.pts[i] - t.pts[i - 1]; var d1 = t.pts[i + 1] - t.pts[i];
                        turn += Vector2.Angle(new Vector2(d0.x, d0.z), new Vector2(d1.x, d1.z));
                    }
                    if (portal) P(1, "станция у портала", sp, $"{t.name}: станция «{st.name}» в {Where(sp)} — рядом тоннель или виадук");
                    else if (turn > 24f) P(1, "станция на изгибе", sp, $"{t.name}: станция «{st.name}» в {Where(sp)} на изгибе {turn:0}° (перрон прямой)");
                }
            }

            // ---------- ручей долины: уровень воды без ступенек ----------
            for (float d = 0; d + 1f <= Town.Creek.Length; d += 1f)
            {
                float drop = Town.CreekLevel(d) - Town.CreekLevel(d + 1f);
                if (drop > 0.35f) { P(1, "ручей ступенькой", Town.Creek.PointAt(d), $"ручей долины в {Where(Town.Creek.PointAt(d))}: вода падает на {drop:0.00} м за метр"); break; }
            }

            // ---------- проверки графа мира ----------
            foreach (var s in WorldGraph.Check())
            {
                var m = System.Text.RegularExpressions.Regex.Match(s, @"(-?\d+),(-?\d+)");
                var p = m.Success ? new Vector2(float.Parse(m.Groups[1].Value), float.Parse(m.Groups[2].Value)) : new Vector2(float.NaN, float.NaN);
                P(s.Contains("крутая") || s.Contains("закрыт") ? 1 : 2, "граф", p, s);
            }

            res.Sort((a, b) => b.sev != a.sev ? b.sev.CompareTo(a.sev) : string.CompareOrdinal(a.kind, b.kind));
            for (int i = 0; i < res.Count; i++) res[i].id = i + 1;
            problems = res;
            return res;
        }

        public static string LotName(Lot l) => (l.kind.StartsWith("House:") ? "дома " + l.kind.Substring(6) : l.kind) + $" ({l.c.x:0},{l.c.y:0})";

        /// <summary>Насколько пересекаются участки (метры по самой узкой оси; 0 — не пересекаются).</summary>
        /// <summary>Точки участка через 2 м, кроме полосы 1,5 м у калитки (там дорожка к улице).</summary>
        static IEnumerable<Vector2> Samples(Lot l)
        {
            if (!l.grid)
            {
                for (float lz = -l.front + 1.5f; lz <= l.back; lz += 2f)
                    for (float lx = -l.hw; lx <= l.hw; lx += 2f) yield return l.Local(lx, lz);
                yield break;
            }
            var f = Face(l.yaw);
            for (float z = l.z0 + 1f; z < l.z1; z += 2f)
                for (float x = l.x0 + 1f; x < l.x1; x += 2f)
                {
                    float fromGate = f.y < -0.5f ? z - l.z0 : f.y > 0.5f ? l.z1 - z : f.x < -0.5f ? x - l.x0 : l.x1 - x;
                    if (fromGate >= 1.5f) yield return new Vector2(x, z);
                }
        }

        static float ObbOverlap(Lot a, Lot b)
        {
            var ca = a.Corners(); var cb = b.Corners();
            float best = float.MaxValue;
            foreach (var poly in new[] { ca, cb })
                for (int e = 0; e < 2; e++)
                {
                    var ax = (poly[e + 1] - poly[e]).normalized;
                    var n = new Vector2(-ax.y, ax.x);
                    float a0 = float.MaxValue, a1 = float.MinValue, b0 = float.MaxValue, b1 = float.MinValue;
                    foreach (var q in ca) { float d = Vector2.Dot(q, n); a0 = Mathf.Min(a0, d); a1 = Mathf.Max(a1, d); }
                    foreach (var q in cb) { float d = Vector2.Dot(q, n); b0 = Mathf.Min(b0, d); b1 = Mathf.Max(b1, d); }
                    float o = Mathf.Min(a1, b1) - Mathf.Max(a0, b0);
                    if (o <= 0) return 0;
                    best = Mathf.Min(best, o);
                }
            return best;
        }

        // ================= снимок плана в JSON =================

        static string F(float v) => float.IsNaN(v) ? "null" : v.ToString("0.##", CultureInfo.InvariantCulture);
        static string Q(string s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        static void Pts(StringBuilder sb, Vector2[] p, float step = 0f)
        {
            sb.Append('[');
            float acc = 0; bool firstPt = true;
            for (int i = 0; i < p.Length; i++)
            {
                if (i > 0) acc += (p[i] - p[i - 1]).magnitude;
                if (step > 0 && i > 0 && i < p.Length - 1 && acc < step) continue;
                acc = 0;
                if (!firstPt) sb.Append(',');
                firstPt = false;
                sb.Append('[').Append(F(p[i].x)).Append(',').Append(F(p[i].y)).Append(']');
            }
            sb.Append(']');
        }

        /// <summary>Весь план острова одним JSON: границы, места, участки, дороги, тропинки, рельсы, реки, поселения, проблемы.</summary>
        public static string ToJson()
        {
            Landmarks.EnsurePlan();
            var sb = new StringBuilder();
            sb.Append("{\n\"bounds\":{\"x0\":").Append(Island.X0).Append(",\"z0\":").Append(Island.Z0).Append(",\"w\":").Append(Island.W).Append(",\"h\":").Append(Island.H).Append("},\n");
            sb.Append("\"valley\":{\"x0\":").Append(F(Town.VMinX)).Append(",\"z0\":").Append(F(Town.VMinZ)).Append(",\"w\":").Append(F(Town.VW)).Append(",\"h\":").Append(F(Town.VH)).Append("},\n");
            sb.Append("\"sites\":[\n");
            var sites = Landmarks.Sites;
            bool first = true;
            for (int i = 0; i < sites.Count; i++)
            {
                var s = sites[i];
                if (s.build == null && s.kind != "Platform") continue;
                if (!first) sb.Append(",\n");
                first = false;
                sb.Append("{\"i\":").Append(i).Append(",\"kind\":").Append(Q(s.kind)).Append(",\"x\":").Append(F(s.p.x)).Append(",\"z\":").Append(F(s.p.y))
                  .Append(",\"r\":").Append(F(s.r)).Append(",\"yaw\":").Append(F(s.yaw)).Append(",\"way\":").Append(s.way ? "true" : "false")
                  .Append(",\"y\":").Append(F(Town.Height(s.p.x, s.p.y))).Append(",\"home\":").Append(s.home).Append('}');
            }
            sb.Append("\n],\n\"lots\":[\n");
            for (int i = 0; i < Lots.Count; i++)
            {
                var l = Lots[i];
                if (i > 0) sb.Append(",\n");
                sb.Append("{\"kind\":").Append(Q(l.kind)).Append(",\"home\":").Append(l.home).Append(",\"site\":").Append(l.site).Append(",\"future\":").Append(l.future ? "true" : "false").Append(",\"use\":").Append(Q(l.use ?? ""))
                  .Append(",\"x\":").Append(F(l.c.x)).Append(",\"z\":").Append(F(l.c.y)).Append(",\"yaw\":").Append(F(l.yaw))
                  .Append(",\"hw\":").Append(F(l.hw)).Append(",\"front\":").Append(F(l.front)).Append(",\"back\":").Append(F(l.back))
                  .Append(",\"door\":[").Append(F(l.door.x)).Append(',').Append(F(l.door.y)).Append("],\"corners\":");
                Pts(sb, l.Corners());
                sb.Append('}');
            }
            sb.Append("\n],\n\"roads\":[\n");
            for (int ri = 0; ri < Island.Roads.Length; ri++)
            {
                if (ri > 0) sb.Append(",\n");
                sb.Append("{\"name\":").Append(Q(Island.RoadNames[ri])).Append(",\"p\":");
                Pts(sb, Island.Roads[ri], 4f);
                sb.Append('}');
            }
            sb.Append("\n],\n\"streets\":[\n");
            first = true;
            foreach (var s in Town.Streets) { if (!first) sb.Append(",\n"); first = false; sb.Append("{\"half\":").Append(F(s.half)).Append(",\"p\":"); Pts(sb, s.p); sb.Append('}'); }
            for (int si = 0; si < Landmarks.Streets.Count; si++) { if (!first) sb.Append(",\n"); first = false; sb.Append("{\"half\":").Append(F(Landmarks.StreetHalf[si])).Append(",\"dirt\":").Append(Landmarks.StreetDirt[si] ? "true" : "false").Append(",\"p\":"); Pts(sb, Landmarks.Streets[si]); sb.Append('}'); }
            sb.Append("\n],\n\"lanes\":[\n");
            for (int i = 0; i < WorldGraph.Lanes.Count; i++)
            {
                if (i > 0) sb.Append(",\n");
                sb.Append("{\"name\":").Append(Q(WorldGraph.Lanes[i].name)).Append(",\"p\":");
                Pts(sb, WorldGraph.Lanes[i].p, 3f);
                sb.Append('}');
            }
            sb.Append("\n],\n\"rails\":[\n");
            for (int ti = 0; ti < WorldGraph.Trams.Count; ti++)
            {
                var t = WorldGraph.Trams[ti];
                if (ti > 0) sb.Append(",\n");
                sb.Append("{\"name\":").Append(Q(t.name)).Append(",\"color\":").Append(Q("#" + ColorUtility.ToHtmlStringRGB(t.color))).Append(",\"length\":").Append(F(t.Length));
                // куски одного способа: [способ, [[x,z,y]...]]
                sb.Append(",\"runs\":[");
                int start = 0;
                for (int i = 1; i <= t.pts.Length; i++)
                {
                    if (i < t.pts.Length && t.mode[i] == t.mode[start]) continue;
                    if (start > 0) sb.Append(',');
                    sb.Append("{\"mode\":").Append(t.mode[start]).Append(",\"p\":[");
                    for (int k = Mathf.Max(0, start - 1); k < i; k += (k + 2 < i ? 2 : 1))
                    {
                        if (k > Mathf.Max(0, start - 1)) sb.Append(',');
                        sb.Append('[').Append(F(t.pts[k].x)).Append(',').Append(F(t.pts[k].z)).Append(',').Append(F(t.pts[k].y)).Append(']');
                    }
                    sb.Append("]}");
                    start = i;
                }
                sb.Append("],\"stations\":[");
                for (int i = 0; i < t.stations.Count; i++)
                {
                    var st = t.stations[i];
                    if (i > 0) sb.Append(',');
                    sb.Append("{\"name\":").Append(Q(st.name)).Append(",\"x\":").Append(F(st.pos.x)).Append(",\"z\":").Append(F(st.pos.z)).Append(",\"s\":").Append(F(st.s)).Append('}');
                }
                sb.Append("]}");
            }
            sb.Append("\n],\n\"rivers\":[\n");
            first = true;
            foreach (var w in Island.Waterways) { if (!first) sb.Append(",\n"); first = false; sb.Append("{\"name\":").Append(Q(w.name)).Append(",\"half\":").Append(F((w.half0 + w.half1) * 0.5f)).Append(",\"p\":"); Pts(sb, w.p, 4f); sb.Append('}'); }
            sb.Append(",\n{\"name\":\"Река Мистмир (нижнее течение)\",\"half\":5,\"p\":"); Pts(sb, Island.River); sb.Append('}');
            sb.Append(",\n{\"name\":\"Лисий ручей (в долине)\",\"half\":").Append(F(Town.Creek.half)).Append(",\"p\":"); Pts(sb, Town.Creek.p); sb.Append('}');
            sb.Append("\n],\n\"bridges\":[\n");
            first = true;
            foreach (var b in Landmarks.bridgeSpans)
            {
                if (!first) sb.Append(",\n");
                first = false;
                var a = b.c - b.dir * b.len * 0.5f; var e = b.c + b.dir * b.len * 0.5f;
                sb.Append("{\"a\":[").Append(F(a.x)).Append(',').Append(F(a.y)).Append("],\"b\":[").Append(F(e.x)).Append(',').Append(F(e.y)).Append("],\"width\":").Append(F(b.width)).Append('}');
            }
            sb.Append("\n],\n\"balloons\":[\n");
            first = true;
            foreach (var b in WorldGraph.Balloons) { if (!first) sb.Append(",\n"); first = false; sb.Append("{\"from\":").Append(Q(b.from)).Append(",\"to\":").Append(Q(b.to)).Append(",\"a\":[").Append(F(b.a.x)).Append(',').Append(F(b.a.z)).Append("],\"b\":[").Append(F(b.b.x)).Append(',').Append(F(b.b.z)).Append("]}"); }
            sb.Append("\n],\n\"places\":[\n");
            first = true;
            foreach (var n in WorldGraph.Nodes) { if (!first) sb.Append(",\n"); first = false; sb.Append("{\"name\":").Append(Q(n.name)).Append(",\"kind\":").Append(Q(n.kind.ToString())).Append(",\"x\":").Append(F(n.p.x)).Append(",\"z\":").Append(F(n.p.y)).Append('}'); }
            sb.Append("\n],\n\"problems\":[\n");
            var pr = Check();
            for (int i = 0; i < pr.Count; i++)
            {
                if (i > 0) sb.Append(",\n");
                sb.Append("{\"id\":").Append(pr[i].id).Append(",\"sev\":").Append(pr[i].sev).Append(",\"kind\":").Append(Q(pr[i].kind)).Append(",\"text\":").Append(Q(pr[i].text))
                  .Append(",\"x\":").Append(F(pr[i].p.x)).Append(",\"z\":").Append(F(pr[i].p.y)).Append('}');
            }
            sb.Append("\n]\n}\n");
            return sb.ToString();
        }
    }
}

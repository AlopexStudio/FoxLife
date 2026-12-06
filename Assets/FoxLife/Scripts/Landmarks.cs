using System;
using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Постройки и чудеса острова (ориентиры, которые видно издалека): столица Хартбрук с часовой башней, куполом,
    /// рынком, мостами и гаванью; маяк на мысу и деревня на сваях; мельницы, ферма и деревни; хижины Солнечного берега;
    /// приют в горах с обсерваторией и горячими источниками; руины на острове озера; домики на деревьях Старолесья;
    /// грибные дома Мшистого леса; кристаллы Хрустальной лощины; летающие острова с водопадами; воздушные шары и парусники.
    /// План (места) считается один раз и детерминированно — по нему же растения обходят постройки (<see cref="Free"/>),
    /// а земля рисует улицы и площадь столицы (<see cref="StreetDist"/>, <see cref="InPlaza"/>).
    /// Сами постройки собираются из вокселов (<see cref="Vox"/>) по одной за кадр после загрузки.
    /// </summary>
    public partial class Landmarks : MonoBehaviour
    {
        Material mat;
        Transform root;
        public static int BuiltCount, PlannedCount;

        /// <summary>
        /// Место плана: что за постройка (<c>kind</c> — имя сборки), где, радиус, поворот (если известен), стоит ли на пути.
        /// Из этого списка собирается и игра (<see cref="BuildAll"/>), и карта острова (<see cref="WorldPlan"/>, <c>-foxmap</c>).
        /// </summary>
        public struct Site { public string kind; public Vector2 p; public float r; public float yaw; public Action<Landmarks> build; public bool way; public int home; public Vector2 box; }

        /// <summary>Насколько точка q дальше края постройки (прямоугольник box, если задан, иначе круг r); внутри — меньше нуля.</summary>
        public static float SiteDist(in Site s, Vector2 q)
        {
            if (s.box.x <= 0f) return (q - s.p).magnitude - s.r;
            float dx = Mathf.Abs(q.x - s.p.x) - s.box.x, dz = Mathf.Abs(q.y - s.p.y) - s.box.y;
            return dx > 0 || dz > 0 ? new Vector2(Mathf.Max(dx, 0), Mathf.Max(dz, 0)).magnitude : Mathf.Max(dx, dz);
        }

        /// <summary>На сколько метров налезают друг на друга две постройки (0 — не налезают).</summary>
        public static float SiteOverlap(in Site a, in Site b)
        {
            if (a.box.x > 0f && b.box.x > 0f)
                return Mathf.Max(0f, Mathf.Min(a.box.x + b.box.x - Mathf.Abs(a.p.x - b.p.x), a.box.y + b.box.y - Mathf.Abs(a.p.y - b.p.y)));
            if (a.box.x > 0f) return Mathf.Max(0f, b.r - SiteDist(a, b.p));
            if (b.box.x > 0f) return Mathf.Max(0f, a.r - SiteDist(b, a.p));
            return Mathf.Max(0f, a.r + b.r - (a.p - b.p).magnitude);
        }
        static List<Site> sites;
        /// <summary>Мосты плана: середина, направление, длина, ширина (для карты и проверки «дорога через воду»).</summary>
        public static readonly List<(Vector2 c, Vector2 dir, float len, float width)> bridgeSpans = new List<(Vector2, Vector2, float, float)>();
        /// <summary>Весь план острова (только чтение).</summary>
        public static IReadOnlyList<Site> Sites { get { Ensure(); return sites; } }
        static Dictionary<long, List<int>> cells;

        static float G(float x, float z) => Town.Height(x, z);
        static float G(Vector2 p) => Town.Height(p.x, p.y);
        static float Hs(int a, int b, int c) => VoxelTerrain.Hash(a, b, c);
        static Color H(string hex) { ColorUtility.TryParseHtmlString(hex, out var c); return c; }
        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);
        static Vector2 Dir(float deg) => new Vector2(Mathf.Sin(deg * Mathf.Deg2Rad), Mathf.Cos(deg * Mathf.Deg2Rad));
        /// <summary>Поворот, при котором лицо постройки (−Z) смотрит в сторону dir.</summary>
        static float FaceYaw(Vector2 dir) => Mathf.Atan2(-dir.x, -dir.y) * Mathf.Rad2Deg;
        /// <summary>Поворот на 0, 90, 180 или 270° — дома и участки острова ортогональны, как сетка стройки (1 м).</summary>
        public static float Q90(float yaw) => Mathf.Repeat(Mathf.Round(yaw / 90f) * 90f, 360f);
        /// <summary>Место дома — на сетке 0,5 м (тогда стены и участок ложатся на клетки).</summary>
        static Vector2 Snap(Vector2 p) => new Vector2(Mathf.Round(p.x * 2f) * 0.5f, Mathf.Round(p.y * 2f) * 0.5f);

        /// <summary>
        /// Ортогональный поворот с дверью к ближайшему пути: из четырёх сторон та, перед которой путь ближе
        /// (своя сторона — с запасом 2 м), не в воду и не к обрыву.
        /// </summary>
        static float DoorYaw(Vector2 p, float r, float yaw)
        {
            float q = Q90(yaw), best = 1e9f, by = q;
            for (int a = 0; a < 4; a++)
            {
                float y = q + a * 90f;
                var fp = p + new Vector2(-Mathf.Sin(y * Mathf.Deg2Rad), -Mathf.Cos(y * Mathf.Deg2Rad)) * (r * 0.75f + 3f);
                if (WorldPlan.Wet(fp.x, fp.y, 0.3f)) continue;
                var dp = p + (fp - p) * ((r * 0.75f + 1.2f) / (r * 0.75f + 3f)); // у самой двери
                float d = WorldGraph.PathDist(fp.x, fp.y) + (a == 0 ? 0f : 2f) + (Mathf.Abs(G(dp) - G(p)) > 2f ? 50f : 0f); // не к обрыву
                if (d < best) { best = d; by = y; }
            }
            return Mathf.Repeat(by, 360f);
        }

        // ================= план и места =================

        static void Ensure()
        {
            if (sites != null) return;
            sites = new List<Site>();
            bridgeSpans.Clear();
            ClearStreets();
            cells = new Dictionary<long, List<int>>();
            WorldGraph.Clear();
            if (WorldFile.Loaded)
            {
                // план — из карты мира: места, постройки, дома, тропинки, улицы столицы
                try { LoadMap(WorldFile.Data); }
                catch (Exception e) { Debug.LogWarning("Landmarks map: " + e); }
            }
            else
            {
                try { MakePlan(); }
                catch (Exception e) { Debug.LogWarning("Landmarks plan: " + e); }
                try { PlanWays(); }
                catch (Exception e) { Debug.LogWarning("Landmarks ways: " + e); }
                WorldGraph.AddRivers();
            }
            WorldGraph.BuildLaneGrid();
            PlannedCount = 0;
            foreach (var st in sites) if (st.build != null) PlannedCount++;
        }

        /// <summary>План построек и граф мира готовы (считаются один раз).</summary>
        public static void EnsurePlan() => Ensure();

        /// <summary>Жилой дом: место в плане и в графе мира (дверь — на стороне лица, −Z).</summary>
        static void AddHome(Vector2 p, float r, float yaw, int seed, HouseKind kind)
        {
            p = Snap(p);
            if (kind != HouseKind.Stilt && Slope(p) > 2.2f) return; // на круче дом стоял бы на высоком постаменте
            // поворот — ортогональный, дверь — к ближайшему пути
            yaw = kind != HouseKind.Stilt && kind != HouseKind.Beach ? DoorYaw(p, r, yaw) : Q90(yaw);
            if (kind != HouseKind.Stilt && Island.RoadDist(p.x, p.y) < r * 0.72f + 3.2f) return; // стена дома у самой проезжей части
            var box = new[] { yaw }; // поворот можно поправить после прокладки тропинок (FixDoors)
            Add("House", p, r, l => l.House(p, box[0], seed, kind), yaw);
            var face = new Vector2(-Mathf.Sin(yaw * Mathf.Deg2Rad), -Mathf.Cos(yaw * Mathf.Deg2Rad));
            AddHomeNode(p, yaw, kind, p + face * (r * 0.75f + 1.2f), r);
            WorldGraph.Homes[WorldGraph.Homes.Count - 1].yawBox = box;
        }

        /// <summary>Жилой дом в графе мира — привязан к последнему месту плана.</summary>
        static void AddHomeNode(Vector2 p, float yaw, HouseKind kind, Vector2 door, float r)
        {
            WorldGraph.Homes.Add(new WorldGraph.Home { p = p, yaw = yaw, kind = kind, door = door, r = r, site = sites.Count - 1 });
            var s = sites[sites.Count - 1]; s.home = WorldGraph.Homes.Count - 1; if (float.IsNaN(s.yaw)) s.yaw = yaw; sites[sites.Count - 1] = s;
        }

        static HashSet<long> hamletCells;

        /// <summary>Рядом хутор или дом (~22 м): поля здесь — двор и лужайка.</summary>
        public static bool NearHamlet(float x, float z)
        {
            Ensure();
            if (hamletCells == null)
            {
                hamletCells = new HashSet<long>();
                foreach (var h in WorldGraph.Homes)
                    for (int i = Mathf.FloorToInt((h.p.x - 22f) / 8f); i <= Mathf.FloorToInt((h.p.x + 22f) / 8f); i++)
                        for (int k = Mathf.FloorToInt((h.p.y - 22f) / 8f); k <= Mathf.FloorToInt((h.p.y + 22f) / 8f); k++)
                            if (new Vector2(i * 8f + 4f - h.p.x, k * 8f + 4f - h.p.y).magnitude < 20f) hamletCells.Add(Key(i, k));
            }
            return hamletCells.Contains(Key(Mathf.FloorToInt(x / 8f), Mathf.FloorToInt(z / 8f)));
        }

        /// <summary>Место на дороге или рельсах (с запасом r): постройки сюда не ставим.</summary>
        static bool OnWay(Vector2 p, float r) => Island.RoadDist(p.x, p.y) < r + 2.2f || WorldGraph.RailDist(p.x, p.y) < r + 2.6f;

        static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

        /// <summary>Постройка, которая сама стоит на пути (мост, перрон, ступеньки): проверка «путь закрыт» её не считает.</summary>
        static void AddWay(string kind, Vector2 p, float r, Action<Landmarks> build, float yaw = float.NaN)
        {
            Add(kind, p, r, build, yaw);
            var s = sites[sites.Count - 1]; s.way = true; sites[sites.Count - 1] = s;
        }

        /// <summary>Насколько точка дальше края ближайшей постройки (метры; отрицательно — внутри).</summary>
        public static float ClearanceAt(float x, float z) => Clearance(x, z);

        /// <summary>Ближайшая постройка, которая закрывает путь (не мост и не перрон): насколько точка от её края.</summary>
        public static float BlockClearance(float x, float z)
        {
            Ensure();
            float best = 999f;
            if (!cells.TryGetValue(Key(Mathf.FloorToInt(x / 32f), Mathf.FloorToInt(z / 32f)), out var l)) return best;
            foreach (int i in l) { var s = sites[i]; if (s.way || s.r <= 0.01f) continue; best = Mathf.Min(best, SiteDist(s, new Vector2(x, z))); }
            return best;
        }

        /// <summary>Что за постройка закрывает место (для журнала проверки).</summary>
        public static string BlockName(float x, float z)
        {
            Ensure();
            if (!cells.TryGetValue(Key(Mathf.FloorToInt(x / 32f), Mathf.FloorToInt(z / 32f)), out var l)) return "";
            foreach (int i in l)
            {
                var s = sites[i];
                if (s.way || s.r <= 0.01f || SiteDist(s, new Vector2(x, z)) > -0.3f) continue;
                return s.kind + $" r={s.r:0.0} в {s.p.x:0},{s.p.y:0}";
            }
            return "";
        }

        static void Add(string kind, Vector2 p, float r, Action<Landmarks> build, float yaw = float.NaN, Vector2 box = default)
        {
            int idx = sites.Count;
            if (box.x > 0f) r = Mathf.Max(r, box.magnitude);
            sites.Add(new Site { kind = kind, p = p, r = r, build = build, yaw = yaw, home = -1, box = box });
            int c0x = Mathf.FloorToInt((p.x - r) / 32f), c1x = Mathf.FloorToInt((p.x + r) / 32f);
            int c0z = Mathf.FloorToInt((p.y - r) / 32f), c1z = Mathf.FloorToInt((p.y + r) / 32f);
            for (int i = c0x; i <= c1x; i++)
                for (int k = c0z; k <= c1z; k++)
                {
                    if (!cells.TryGetValue(Key(i, k), out var l)) cells[Key(i, k)] = l = new List<int>();
                    l.Add(idx);
                }
        }

        /// <summary>Место свободно от построек (для деревьев и кустов).</summary>
        public static bool Free(float x, float z)
        {
            if (Clearance(x, z) <= 2.5f) return false; // с запасом: кроны и шляпки не залезают на дома
            if (WorldGraph.Blocked(x, z)) return false; // на дорогах, рельсах и тропинках деревья не растут
            // в деревнях (кроме лесных Корней) — поляна
            for (int i = 1; i < Island.Settlements.Length; i++)
            {
                if (i == 6) continue;
                var s = Island.Settlements[i];
                if ((new Vector2(x, z) - s.c).sqrMagnitude < s.r * s.r * 0.55f) return false;
            }
            return true;
        }

        /// <summary>Насколько точка дальше края ближайшей постройки (метры; отрицательно — внутри).</summary>
        static float Clearance(float x, float z)
        {
            Ensure();
            float best = 999f;
            if (!cells.TryGetValue(Key(Mathf.FloorToInt(x / 32f), Mathf.FloorToInt(z / 32f)), out var l)) return best;
            foreach (int i in l)
            {
                best = Mathf.Min(best, SiteDist(sites[i], new Vector2(x, z)));
            }
            return best;
        }

        // ---------- улицы и площади поселений (данные и запросы — Landmarks.Towns.cs) ----------

        static readonly List<Vector2[]> streets = new List<Vector2[]>();
        /// <summary>Улицы поселений (оси).</summary>
        public static IReadOnlyList<Vector2[]> Streets { get { Ensure(); return streets; } }
        public static Vector2 Square;
        /// <summary>Главные ориентиры (для облёта в автотесте): имя → место.</summary>
        public static readonly Dictionary<string, Vector2> Spots = new Dictionary<string, Vector2>();
        public const float SquareR = 21f;

        static bool Land(Vector2 p, float margin = 6f) => Island.CoastDist(p.x, p.y) > margin && G(p) > 0.4f && Island.LakeDist(p.x, p.y) > 1.1f;
        /// <summary>
        /// Двери — к путям: когда все тропинки проложены, дом, у которого путь за спиной ближе, чем перед дверью,
        /// разворачивается (если с той стороны сухо и свободно). Свои тропинки у таких домов не прокладывались (путь был рядом).
        /// </summary>
        static void FixDoors()
        {
            foreach (var h in WorldGraph.Homes)
            {
                if (h.yawBox == null || h.kind == HouseKind.Stilt || h.kind == HouseKind.Beach || AtStreet(h.door)) continue;
                var f = h.door - h.p;
                var back = h.p - f;
                float pf = WorldGraph.PathDist(h.door.x, h.door.y), pb = WorldGraph.PathDist(back.x, back.y);
                if (pf >= 14f || pb + 2f >= pf || WorldPlan.Wet(back.x, back.y, 0.3f) || Mathf.Abs(G(back) - G(h.p)) > 2f) continue;
                bool blocked = false;
                if (cells.TryGetValue(Key(Mathf.FloorToInt(back.x / 32f), Mathf.FloorToInt(back.y / 32f)), out var l))
                    foreach (int i in l) if (i != h.site && !sites[i].way && sites[i].r > 0.01f && (back - sites[i].p).magnitude < sites[i].r - 0.3f) blocked = true;
                if (blocked) continue;
                h.yaw += 180f; h.yawBox[0] = h.yaw; h.door = back;
                var s = sites[h.site]; s.yaw = h.yaw; sites[h.site] = s;
                DoorsFixed++;
            }
        }
        public static int DoorsFixed;

        /// <summary>Дверь выходит на улицу или площадь поселения — тропинка и разворот не нужны.</summary>
        static bool AtStreet(Vector2 door)
        {
            if (StreetEdge(door, 12f, -1, out _, out _, out _) < 9f) return true;
            for (int a = 0; a < 8; a++)
                for (float t = 2f; t < 10f; t += 3f) { var q = door + Dir(a * 45f) * t; if (PlazaAt(q.x, q.y, out _)) return true; }
            return false;
        }

        /// <summary>Под постройкой нет воды (центр и кольцо на 0,7 радиуса).</summary>
        static bool DryRing(Vector2 p, float r)
        {
            if (WorldPlan.Wet(p.x, p.y, 0.5f)) return false;
            for (int a = 0; a < 8; a++)
            {
                var q = p + new Vector2(Mathf.Sin(a * 45f * Mathf.Deg2Rad), Mathf.Cos(a * 45f * Mathf.Deg2Rad)) * r * 0.7f;
                if (WorldPlan.Wet(q.x, q.y, 0.5f)) return false;
            }
            return true;
        }

        /// <summary>Ближайшая к p сухая точка (для конца тропинки к роднику, причалу и т. п.).</summary>
        static Vector2 DryNear(Vector2 p)
        {
            if (!WorldPlan.Wet(p.x, p.y, 0.8f)) return p;
            for (float d = 2f; d <= 14f; d += 1.5f)
                for (int a = 0; a < 12; a++)
                {
                    var q = p + new Vector2(Mathf.Sin(a * 30f * Mathf.Deg2Rad), Mathf.Cos(a * 30f * Mathf.Deg2Rad)) * d;
                    if (!WorldPlan.Wet(q.x, q.y, 0.8f)) return q;
                }
            return p;
        }

        static bool DryOfRiver(Vector2 p, float extra) => Island.RiverDist(p.x, p.y) > Island.RiverHalf(p.y) + extra && Island.StreamDist(p.x, p.y) > 4f + extra;

        /// <summary>Лучшая точка вокруг center (детерминированный перебор).</summary>
        static Vector2 Best(Vector2 center, float radius, int seed, Func<Vector2, float> score, int tries = 260)
        {
            Vector2 best = center; float bs = float.MinValue;
            for (int i = 0; i < tries; i++)
            {
                float a = Hs(i, seed, 1) * 360f, r = Mathf.Sqrt(Hs(i, seed, 2)) * radius;
                var p = center + Dir(a) * r;
                float s = score(p);
                if (s > bs) { bs = s; best = p; }
            }
            return best;
        }

        /// <summary>Направление к морю (по убыванию расстояния до берега).</summary>
        static Vector2 SeaDir(Vector2 p)
        {
            const float e = 6f;
            var g = new Vector2(Island.CoastDist(p.x + e, p.y) - Island.CoastDist(p.x - e, p.y), Island.CoastDist(p.x, p.y + e) - Island.CoastDist(p.x, p.y - e));
            return g.sqrMagnitude < 1e-6f ? Vector2.down : -g.normalized;
        }

        /// <summary>Место занято постройкой — или там дорога или рельсы (на путях ничего не ставим).</summary>
        static bool Overlaps(Vector2 p, float r) => OverlapsSites(p, r) || OnWay(p, r);

        static bool OverlapsSites(Vector2 p, float r)
        {
            foreach (var s in sites) if ((s.p - p).sqrMagnitude < (s.r + r) * (s.r + r) && SiteDist(s, p) < r) return true;
            return false;
        }

        static void MakePlan()
        {
            ports.Clear(); pendingLanes.Clear();
            PlanCapital();
            PlanHarbor();
            PlanCape();
            PlanFields();
            PlanBlossom();
            PlanFrost();
            PlanLake();
            PlanElder();
            PlanMoss();
            PlanCrystal();
            PlanSunshell();
            PlanSky();
            PlanCountry();
        }

        // ================= сборка =================

        public void Init(Material m)
        {
            mat = m;
            root = new GameObject("постройки острова").transform;
            root.SetParent(transform, false);
            BuiltCount = 0;
            Ensure();
            StartCoroutine(BuildAll());
        }

        System.Collections.IEnumerator BuildAll()
        {
            // ближние к камере — первыми
            var order = new List<int>();
            for (int i = 0; i < sites.Count; i++) if (sites[i].build != null) order.Add(i);
            var f = Game.I != null && Game.I.cam != null ? new Vector2(Game.I.cam.target.x, Game.I.cam.target.z) : Island.ValleyC;
            order.Sort((a, b) => (sites[a].p - f).sqrMagnitude.CompareTo((sites[b].p - f).sqrMagnitude));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            foreach (int i in order)
            {
                try { sites[i].build(this); }
                catch (Exception e) { Debug.LogWarning($"Landmarks build {i}: {e}"); }
                BuiltCount++;
                if (watch.ElapsedMilliseconds > 5) { yield return null; watch.Restart(); } // не больше ~5 мс построек за кадр
            }
        }

        GameObject Mesh(Vox v, string name, Vector3 pos, float yaw, bool shadows = true) => v.Mesh(mat, root, name, pos, yaw, shadows);

        void OnDestroy()
        {
            // свои воксельные сетки удаляем; сетки реквизита (мельницы, прилавки) — общие из кэша, их не трогаем
            if (root == null) return;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null && mf.sharedMesh.name == "vox") Destroy(mf.sharedMesh);
        }

        // ================= палитра =================

        static readonly Color Stone = H("#CFC4B4"), StoneDark = H("#ABA092"), StoneWarm = H("#D9C7AE"), Mortar = H("#BDB2A3");
        static readonly Color Wood = H("#9A6B45"), WoodDark = H("#6E4A2E"), WoodLight = H("#C29467"), Timber = H("#7A5236");
        static readonly Color Glass = H("#A9CBE0"), WarmWin = Vox.Glow(H("#F2D08A"), 0.85f), Lamp = Vox.Glow(H("#FFE3A0"), 1f);
        static readonly Color White = H("#FBF6EE"), Cream = H("#F4E8D2"), Gold = H("#D8B04E"), Patina = H("#74B9B4"), PatinaB = H("#5FA3A2");
        static readonly Color[] Walls = { H("#F6EBD7"), H("#FBF6EE"), H("#F5DFA8"), H("#F2CFC6"), H("#CFE0EC"), H("#D4EAD5"), H("#F3D9B8"), H("#EAD9F0") };
        static readonly Color[] RoofsA = { H("#C8664F"), H("#B65A45"), H("#5A7FA3"), H("#4F8F8A"), H("#D27A4E"), H("#8E5A78") };
        static readonly Color Leaf = H("#78B25E"), LeafB = H("#8CC26E"), Pink = H("#F2A7C6"), PinkB = H("#F7C6DA"), Grass = H("#8FC36F");
    }
}

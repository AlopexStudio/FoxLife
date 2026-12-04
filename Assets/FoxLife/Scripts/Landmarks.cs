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

        struct Site { public Vector2 p; public float r; public Action<Landmarks> build; public bool way; }
        static List<Site> sites;
        static Dictionary<long, List<int>> cells;

        static float G(float x, float z) => Town.Height(x, z);
        static float G(Vector2 p) => Town.Height(p.x, p.y);
        static float Hs(int a, int b, int c) => VoxelTerrain.Hash(a, b, c);
        static Color H(string hex) { ColorUtility.TryParseHtmlString(hex, out var c); return c; }
        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);
        static Vector2 Dir(float deg) => new Vector2(Mathf.Sin(deg * Mathf.Deg2Rad), Mathf.Cos(deg * Mathf.Deg2Rad));
        /// <summary>Поворот, при котором лицо постройки (−Z) смотрит в сторону dir.</summary>
        static float FaceYaw(Vector2 dir) => Mathf.Atan2(-dir.x, -dir.y) * Mathf.Rad2Deg;

        // ================= план и места =================

        static void Ensure()
        {
            if (sites != null) return;
            sites = new List<Site>();
            cells = new Dictionary<long, List<int>>();
            WorldGraph.Clear();
            try { MakePlan(); }
            catch (Exception e) { Debug.LogWarning("Landmarks plan: " + e); }
            try { PlanWays(); }
            catch (Exception e) { Debug.LogWarning("Landmarks ways: " + e); }
            WorldGraph.AddRivers();
            WorldGraph.BuildLaneGrid();
            PlannedCount = 0;
            foreach (var st in sites) if (st.build != null) PlannedCount++;
        }

        /// <summary>План построек и граф мира готовы (считаются один раз).</summary>
        public static void EnsurePlan() => Ensure();

        /// <summary>Жилой дом: место в плане и в графе мира (дверь — на стороне лица, −Z).</summary>
        static void AddHome(Vector2 p, float r, float yaw, int seed, HouseKind kind)
        {
            if (kind != HouseKind.Stilt && Slope(p) > 2.2f) return; // на круче дом стоял бы на высоком постаменте
            Add(p, r, l => l.House(p, yaw, seed, kind));
            var face = new Vector2(-Mathf.Sin(yaw * Mathf.Deg2Rad), -Mathf.Cos(yaw * Mathf.Deg2Rad));
            WorldGraph.Homes.Add(new WorldGraph.Home { p = p, yaw = yaw, kind = kind, door = p + face * (r * 0.75f + 1.2f) });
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
        static void AddWay(Vector2 p, float r, Action<Landmarks> build)
        {
            Add(p, r, build);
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
            foreach (int i in l) { var s = sites[i]; if (s.way || s.r <= 0.01f) continue; best = Mathf.Min(best, new Vector2(x - s.p.x, z - s.p.y).magnitude - s.r); }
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
                if (s.way || s.r <= 0.01f || new Vector2(x - s.p.x, z - s.p.y).magnitude - s.r > -0.3f) continue;
                return (s.build != null ? s.build.Method.Name : "?") + $" r={s.r:0.0} в {s.p.x:0},{s.p.y:0}";
            }
            return "";
        }

        static void Add(Vector2 p, float r, Action<Landmarks> build)
        {
            int idx = sites.Count;
            sites.Add(new Site { p = p, r = r, build = build });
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
                var s = sites[i];
                best = Mathf.Min(best, new Vector2(x - s.p.x, z - s.p.y).magnitude - s.r);
            }
            return best;
        }

        // ---------- улицы и площадь столицы ----------

        static readonly List<Vector2[]> streets = new List<Vector2[]>();
        public static Vector2 Square;
        /// <summary>Главные ориентиры (для облёта в автотесте): имя → место.</summary>
        public static readonly Dictionary<string, Vector2> Spots = new Dictionary<string, Vector2>();
        public const float SquareR = 21f;

        public static bool InPlaza(float x, float z)
        {
            Ensure();
            float d = new Vector2(x - Square.x, z - Square.y).magnitude + (Mathf.PerlinNoise(x * 0.15f, z * 0.15f) - 0.5f) * 1.5f;
            return d < SquareR;
        }

        /// <summary>Расстояние до ближайшей улицы столицы; дальше max — просто max (так в разы быстрее: отрезки отсекаются рамками).</summary>
        public static float StreetDist(float x, float z, float max = 999f)
        {
            Ensure();
            if (new Vector2(x - Square.x, z - Square.y).sqrMagnitude > 170f * 170f) return max;
            if (segA == null)
            {
                var la = new List<Vector2>(); var lb = new List<Vector2>();
                foreach (var s in streets) for (int i = 0; i + 1 < s.Length; i++) { la.Add(s[i]); lb.Add(s[i + 1]); }
                segA = la.ToArray(); segB = lb.ToArray();
            }
            float d = max;
            for (int i = 0; i < segA.Length; i++)
            {
                var a = segA[i]; var b = segB[i];
                if (x < Mathf.Min(a.x, b.x) - d || x > Mathf.Max(a.x, b.x) + d || z < Mathf.Min(a.y, b.y) - d || z > Mathf.Max(a.y, b.y) + d) continue;
                var ab = b - a; var p = new Vector2(x, z);
                float k = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                d = Mathf.Min(d, (a + ab * k - p).magnitude);
            }
            return d;
        }
        static Vector2[] segA, segB;

        static bool Land(Vector2 p, float margin = 6f) => Island.CoastDist(p.x, p.y) > margin && G(p) > 0.4f && Island.LakeDist(p.x, p.y) > 1.1f;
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
            foreach (var s in sites) if ((s.p - p).sqrMagnitude < (s.r + r) * (s.r + r)) return true;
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

using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Отладка: запуск с аргументом «-foxshots папка» проходит по всем режимам,
    /// сохраняет скриншоты и журнал, затем закрывает игру. В обычной игре не активен.
    /// </summary>
    public partial class AutoShots : MonoBehaviour
    {
        string dir;
        StreamWriter log;
        bool wardrobeOnly, keysOnly;
        public static bool Active; // «-foxwardrobe папка»: только снимки одежды крупным планом (быстро)

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            if (WorldFile.BakeMode)
            {
                var bake = new GameObject("AutoShots").AddComponent<AutoShots>();
                bake.dir = Path.Combine(WorldFile.BakeOutput, ".bake-" + System.Guid.NewGuid().ToString("N"));
                bake.worldBake = true;
                return;
            }
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-foxshots")
                {
                    var go = new GameObject("AutoShots");
                    go.AddComponent<AutoShots>().dir = args[i + 1];
                }
                else if (args[i] == "-foxkeys")
                {
                    var a = new GameObject("AutoShots").AddComponent<AutoShots>();
                    a.dir = args[i + 1];
                    a.keysOnly = true;
                }
                else if (args[i] == "-foxnethost" || args[i] == "-foxnetjoin")
                {
                    var a = new GameObject("AutoShots").AddComponent<AutoShots>();
                    a.dir = args[i + 1];
                    a.netHost = args[i] == "-foxnethost";
                    a.netJoin = !a.netHost;
                }
                else if (args[i] == "-foxcatalog")
                {
                    var a = new GameObject("AutoShots").AddComponent<AutoShots>();
                    a.dir = args[i + 1];
                    a.catalogOnly = true;
                }
                else if (args[i] == "-foxisland")
                {
                    var a = new GameObject("AutoShots").AddComponent<AutoShots>();
                    a.dir = args[i + 1];
                    a.islandOnly = true;
                }
                else if (args[i] == "-foxmap")
                {
                    // карта острова из плана без 3D: слои, участки, подземный слой, профили, проверки (~1 минута)
                    var a = new GameObject("AutoShots").AddComponent<AutoShots>();
                    a.dir = args[i + 1];
                    a.mapOnly = true;
                }
                else if (args[i] == "-foxworld")
                {
                    // быстрая проверка графа мира и видов земли: картинка графа, проверки и десяток снимков
                    var a = new GameObject("AutoShots").AddComponent<AutoShots>();
                    a.dir = args[i + 1];
                    a.islandOnly = true; a.worldQuick = true;
                }
                else if (args[i] == "-foxspots")
                {
                    // снимки мест для проверки глазами: проблемы плана и выборка «опасных» мест (или spots.txt в папке)
                    var a = new GameObject("AutoShots").AddComponent<AutoShots>();
                    a.dir = args[i + 1];
                    a.spotsOnly = true;
                }
                else if (args[i] == "-foxwardrobe")
                {
                    var a = new GameObject("AutoShots").AddComponent<AutoShots>();
                    a.dir = args[i + 1];
                    a.wardrobeOnly = true;
                }
        }

        void Start()
        {
            Active = true;
            Directory.CreateDirectory(dir);
            Application.runInBackground = true; // чтобы прогон не вставал на паузу без фокуса окна
            SaveSystem.PathOverride = Path.Combine(dir, "test_save.json"); // не трогаем настоящее сохранение
            if (SaveSystem.PathToSave != SaveSystem.PathOverride)
                throw new System.InvalidOperationException("Автотесту нужен отдельный файл сохранения.");
            log = new StreamWriter(Path.Combine(dir, "run.log")) { AutoFlush = true };
            Application.logMessageReceived += (c, st, t) =>
            {
                if (t == LogType.Exception || t == LogType.Error || t == LogType.Assert)
                {
                    log.WriteLine($"[{t}] {c}\n{st}");
                    if (report != null)
                    {
                        report.runtimeErrors++;
                        QueueReport();
                    }
                }
                else log.WriteLine($"[{t}] {c}");
            };
            if (StopOnMapError()) return;
            log.WriteLine(WorldFile.Loaded ? $"КАРТА МИРА загружена за {WorldFile.LoadMs:0} мс (запечена {WorldFile.Data.baked}, мест {WorldFile.Data.sites.Count})"
                : "КАРТА МИРА режим разработки -worldbake");
            if (wardrobeOnly) { StartCoroutine(WardrobeShots()); return; }
            if (catalogOnly) { StartCoroutine(CatalogShots()); return; }
            if (islandOnly) { StartCoroutine(IslandOnly()); return; }
            if (spotsOnly) { StartCoroutine(SpotsOnly()); return; }
            if (mapOnly) { StartCoroutine(MapOnly()); return; }
            if (worldBake) { StartCoroutine(WorldBake()); return; }
            if (keysOnly) { StartCoroutine(KeysOnly()); return; }
            if (netHost) { StartCoroutine(NetHostTest()); return; }
            if (netJoin) { StartCoroutine(NetJoinTest()); return; }
            StartReport();
            StartCoroutine(Run());
            StartCoroutine(Fps());
        }

        void Update() => StopOnMapError();

        bool StopOnMapError()
        {
            if (Game.I == null || Game.I.MapError == null || log == null) return false;
            log.WriteLine("КАРТА МИРА запуск остановлен. " + Game.I.MapError);
            StopAllCoroutines();
            enabled = false;
            Application.Quit(1);
            return true;
        }

        IEnumerator Fps()
        {
            while (true)
            {
                int f0 = Time.frameCount;
                float t0 = Time.realtimeSinceStartup;
                yield return new WaitForSecondsRealtime(5f);
                float dt = Time.realtimeSinceStartup - t0;
                log.WriteLine($"FPS {(Time.frameCount - f0) / dt:0.0} at {Time.realtimeSinceStartup:0}s, game {(Game.I != null ? Game.I.ClockText : "")}");
            }
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png"));
            yield return new WaitForSeconds(0.5f);
        }

        IEnumerator CheckWallRug(Game g, Vector2Int corner)
        {
            var def = Catalog.Get("wallrug");
            var anchor = corner + new Vector2Int(4, 4);
            if (!Expect("rug.mount", def != null && g.CanPlace(def, anchor, 0, null, 0) && !g.CanPlace(def, anchor, 2, null, 0),
                    "Ковёр крепится только правильной стороной к стене."))
            {
                SkipGroup("Проверка крепления ковра не прошла.", "rug.support", "rug.preference", "rug.walls-down", "rug.walls-up");
                yield break;
            }
            var rug = g.SpawnFurniture(def, anchor, 0, false);
            g.DemolishWall(0, (anchor.x, anchor.y + 1, false));
            Expect("rug.support", !g.CanPlace(def, anchor, 0, null, 0) && g.house.GetEdge(anchor.x, anchor.y + 1, false) == EdgeKind.Wall,
                "Нельзя поставить второй ковёр в то же место или снести его опору.");

            var fox = g.selected;
            int openness = fox.pers.O;
            fox.pers[Trait.Openness] = 2;
            float score = fox.ScoreInteraction(def.actions[0], rug);
            fox.pers[Trait.Openness] = 9;
            bool stronger = fox.ScoreInteraction(def.actions[0], rug) > score;
            fox.pers[Trait.Openness] = openness;
            Expect("rug.preference", stronger, "Творческие лисички охотнее рассматривают ковёр.");

            g.cam.Focus(rug.transform.position + Vector3.forward * 0.38f);
            g.cam.dist = 4.4f;
            g.cam.yaw = 0f;
            g.cam.pitch = 18f;
            g.cam.Snap();
            g.house.wallMode = House.WallMode.Down;
            yield return new WaitForEndOfFrame();
            Expect("rug.walls-down", !rug.gameObject.activeSelf, "Ковёр скрыт с опущенными стенами.");
            g.house.wallMode = House.WallMode.Up;
            yield return new WaitForEndOfFrame();
            Expect("rug.walls-up", rug.gameObject.activeSelf, "Ковёр виден с поднятыми стенами.");
            g.cam.target = rug.transform.position + new Vector3(0f, 0.8f, 0.38f);
            g.cam.Snap();
            yield return null;
            g.OpenFurnitureMenu(rug, new Vector3(Screen.width * 0.77f, Screen.height * 0.60f));
            yield return Shot("9e_wall_rug");
            g.ui.CloseMenu();
            log.WriteLine("КОВЁР: крепление, опускание стен и предпочтение творческих лисичек проверены.");
        }

        bool CheckCenteredOpenings(Game g, Vector2Int corner)
        {
            int x = corner.x, z = corner.y;
            var doorCenter = new Vector3(x + 2, 0, z);
            var windowCenter = new Vector3(x + 7, 0, z + 2);
            var door = g.SnapOpening(0, (x + 2, z, false), doorCenter, EdgeKind.Door, out bool doorCentered);
            var window = g.SnapOpening(0, (x + 7, z + 2, true), windowCenter, EdgeKind.Window, out bool windowCentered);
            if (!doorCentered || !windowCentered || !g.PlaceOpening(0, door, EdgeKind.Door, true) ||
                !g.PlaceOpening(0, window, EdgeKind.Window, true)) return false;

            var grid = g.house.grids[0];
            var walk = grid.FindPath(new Vector2Int(x + 1, z - 1), new Vector2Int(x + 1, z));
            if (walk == null || !walk.Exists(p => p.x == doorCenter.x && p.z == doorCenter.z) ||
                !grid.EdgeBlocked(new Vector2Int(x + 6, z + 2), new Vector2Int(x + 7, z + 2)) ||
                !g.house.doors.Exists(d => d.pivot != null && d.pivot.gameObject.activeInHierarchy &&
                    d.center.x == doorCenter.x && d.center.z == doorCenter.z)) return false;

            g.StartMovingOpening(0, window);
            g.CancelPlacing();
            if (g.MovingOpening || g.house.GetEdge(0, window.x, window.z, window.v) != EdgeKind.CenterWindow) return false;
            g.StartMovingOpening(0, window);
            if (!g.MoveOpening(0, House.AlongEdge(window, 1), EdgeKind.Window, false) ||
                g.house.GetEdge(0, window.x, window.z, window.v) != EdgeKind.Wall) return false;
            g.Undo();
            if (g.house.GetEdge(0, window.x, window.z, window.v) != EdgeKind.CenterWindow) return false;

            var tail = House.AlongEdge(door, 1);
            g.DemolishOpening(0, door);
            if (g.house.GetEdge(0, door.x, door.z, door.v) != EdgeKind.Wall || g.house.GetEdge(0, tail.x, tail.z, tail.v) != EdgeKind.Wall) return false;
            g.Undo();
            g.DemolishWall(0, tail);
            if (g.house.GetEdge(0, door.x, door.z, door.v) != EdgeKind.Wall || g.house.GetEdge(0, tail.x, tail.z, tail.v) != EdgeKind.None) return false;
            g.Undo();
            return g.house.GetEdge(0, door.x, door.z, door.v) == EdgeKind.CenterDoor && g.house.GetEdge(0, tail.x, tail.z, tail.v) == EdgeKind.OpeningEnd;
        }

        static bool CheckQuickBuild(Game g)
        {
            const string option = "foxlife.developer";
            bool hadOption = PlayerPrefs.HasKey(option);
            int previous = PlayerPrefs.GetInt(option);
            try
            {
                g.SetMode(Mode.Live);
                PlayerPrefs.SetInt(option, 0);
                g.QuickBuild();
                if (g.mode != Mode.Live) return false;
                PlayerPrefs.SetInt(option, 1);
                g.QuickBuild();
                return g.mode == Mode.Build;
            }
            finally
            {
                if (hadOption) PlayerPrefs.SetInt(option, previous);
                else PlayerPrefs.DeleteKey(option);
            }
        }

        static bool CheckBuildEyedropper(Game g, Furniture chair, Vector2Int corner)
        {
            g.SetViewLevel(0);
            var part = StyleData.Make("Гладкий", "#709FC9");
            chair.style.SetStyle(0, part);
            var source = chair.anchor;
            chair.Place(source, 1);
            var target = source + new Vector2Int(0, 2);
            if (!g.CanPlace(chair.def, target, chair.rot, null, 0) || !g.SampleBuildFurniture(chair)) return false;
            if (g.ghost == chair || g.ghost.def != chair.def || g.ghost.rot != chair.rot || g.ghost.style.Get(0).c1 != part.c1) return false;

            bool free = g.freeBuild;
            float money = g.money;
            g.freeBuild = false;
            var duplicate = g.ghost;
            duplicate.Place(target, duplicate.rot);
            g.CommitFurniturePlacement(true);
            bool correct = g.furniture.Contains(duplicate) && g.furniture.Contains(chair) && chair.anchor == source &&
                g.money == money - chair.def.price && g.ghost != null && g.ghost.style.Get(0).c1 == part.c1;
            g.Undo();
            g.freeBuild = free;
            if (!correct || g.furniture.Contains(duplicate) || g.ghost != null || g.money != money) return false;

            return g.SampleBuildWall(0, (corner.x + 2, corner.y, false)) && g.wallTool == Game.WallTool.Door && g.ui.buildTab == 1;
        }

        bool CheckInteriorArch(Game g, Vector2Int corner)
        {
            int x = corner.x + 3, z = corner.y;
            for (int i = 0; i < 5; i++) g.house.SetEdge(0, x, z + i, true, EdgeKind.Wall);
            g.house.Rebuild();
            var left = new Vector2Int(x - 1, z + 1);
            var right = new Vector2Int(x, z + 1);
            if (g.house.RoomAt(left) == null || g.house.RoomAt(right) == null || g.house.RoomAt(left) == g.house.RoomAt(right)) return false;

            var arch = g.SnapOpening(0, (x, z + 2, true), new Vector3(x, 0, z + 2), EdgeKind.Arch, out bool centered);
            if (!centered || !g.PlaceOpening(0, arch, EdgeKind.Arch, true)) return false;
            var walk = g.house.grid.FindPath(left, right);
            if (walk == null || !walk.Exists(p => p.x == x && p.z == z + 2)) return false;

            var openings = g.house.openings;
            Renderer frame = null;
            foreach (var part in openings.GetComponentsInChildren<StyleRef>(true))
                if (part.part == House.ArchFramePart && g.house.TryHitEdge(part.transform, 0, out var hit, out bool opening) && opening && hit == arch)
                { frame = part.transform.parent.Find("voxels")?.GetComponent<Renderer>(); break; }
            if (frame == null) return false;
            var color = new Color(0.36f, 0.07f, 0.04f);
            var properties = new MaterialPropertyBlock();
            g.house.SetBuildHighlight(0, arch, true, color);
            frame.GetPropertyBlock(properties);
            if (properties.GetColor("_Highlight").r < 0.3f) return false;
            g.house.ClearBuildHighlight();
            frame.GetPropertyBlock(properties);
            if (properties.GetColor("_Highlight").r > 0f) return false;
            openings.SetStyle(House.ArchFramePart, StyleData.Make("Гладкий", "#C5A3BA"));

            g.StartMovingOpening(0, arch);
            if (!g.MoveOpening(0, (x, z + 3, true), EdgeKind.Arch, false)) return false;
            g.DemolishOpening(0, (x, z + 3, true));
            if (g.house.GetEdge(0, x, z + 3, true) != EdgeKind.Wall) return false;
            g.Undo();
            g.Undo();
            return g.house.GetEdge(0, arch.x, arch.z, arch.v) == EdgeKind.CenterArch;
        }

        bool CheckFootpath(Game g, out Vector3 show)
        {
            var lot = g.house.PlayerLot.rect;
            var terrain = g.house.terrain;
            float radius = g.brushRadius;
            g.brushRadius = 0.8f;
            foreach (var direction in new[] { Vector3.forward, Vector3.right, Vector3.back, Vector3.left })
            {
                float extent = direction.x != 0 ? lot.width * 0.5f : lot.height * 0.5f;
                var boundary = new Vector3(lot.center.x, 0, lot.center.y) + direction * extent;
                var outside = boundary + direction * 1.25f;
                var inside = boundary - direction * 1.25f;
                if (Town.LotIdAt(outside.x, outside.z) >= 0 || Town.StreetKind(outside.x, outside.z) != 0) continue;
                var material = direction.x != 0 ? VoxelTerrain.Paint.StonesX : VoxelTerrain.Paint.Stones;
                if (!g.PaintFootpath(outside, material, inside) || terrain.PaintAt(outside.x, outside.z) != material ||
                    terrain.PaintAt(inside.x, inside.z) != material) continue;
                bool erased = g.PaintFootpath(outside, VoxelTerrain.Paint.None, inside) && terrain.PaintAt(outside.x, outside.z) == VoxelTerrain.Paint.None;
                g.PaintFootpath(outside, material, inside);
                g.brushRadius = radius;
                show = boundary;
                return erased;
            }
            g.brushRadius = radius;
            show = new Vector3(lot.center.x, 0, lot.center.y);
            return false;
        }

        void Dump()
        {
            var g = Game.I;
            log.WriteLine($"--- {g.ClockText}, тарелок: {g.PlateCount}, монет: {g.money:0}");
            foreach (var f in g.foxes)
                log.WriteLine($"{f.foxName} [{f.Summary}, {f.StageName}{(f.carried ? ", НЕСУТ" : "")}{(f.heldKind != null ? ", во рту " + f.heldKind : "")}]: {f.ActivityText} | настр {f.Mood:0} | нужды {string.Join(",", System.Array.ConvertAll(f.needs, n => n.ToString("0")))} | здоровье {f.health:0} менталка {f.mental:0} комфорт {f.comfort:0}{(f.Sick ? " БОЛЕЕТ" : "")} | увлечения {string.Join(",", f.interests)} | навыки {string.Join(",", f.skillLvl)} | работа {(f.career != null ? f.JobTitle + " " + f.performance.ToString("0") : "-")} | счастье {f.happiness} | желания: {string.Join("; ", f.wants.ConvertAll(w => w.DisplayText))} | страх {f.fearId} | мечта {(f.Dream != null ? f.Dream.name + " ур." + (f.dreamLevel + 1) + " " + Mathf.RoundToInt(Dreams.Progress(f, f.Dream) * 100) + "%" : "-")}{(f.running ? " | бежит" : "")}");
        }

        /// <summary>Кадр без постобработки: ищем NaN/бесконечность и сверхъяркие пиксели и под ними — объект.</summary>
        void FindBadPixels(string tag)
        {
            var cam = Camera.main;
            var cd = UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(cam);
            bool was = cd.renderPostProcessing;
            cd.renderPostProcessing = false;
            int w = 800, h = 450;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBFloat);
            var old = cam.targetTexture;
            cam.targetTexture = rt;
            PostFX.RenderTo(cam, rt);
            cam.targetTexture = old;
            cd.renderPostProcessing = was;
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBAFloat, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            RenderTexture.active = prev;
            var px = tex.GetPixels();
            int nan = 0, hot = 0, neg = 0, logged = 0;
            var groups = new System.Collections.Generic.Dictionary<string, int>();
            string Path2(Transform t) { string r = t.name; for (int k = 0; k < 3 && t.parent != null; k++) { t = t.parent; r = t.name + "/" + r; } return r; }
            float maxL = 0;
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i];
                bool bad = float.IsNaN(c.r) || float.IsNaN(c.g) || float.IsNaN(c.b) || float.IsInfinity(c.r) || float.IsInfinity(c.g) || float.IsInfinity(c.b);
                bool n = c.r < -0.001f || c.g < -0.001f || c.b < -0.001f;
                float l = bad ? 0 : Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                if (!bad) maxL = Mathf.Max(maxL, l);
                if (bad) nan++; else if (n) neg++; else if (l > 3f) hot++;
                if (l > 1.3f && (i % 3) == 0)
                {
                    float sx2 = (i % w) / (float)w * Screen.width, sy2 = (i / w) / (float)h * Screen.height;
                    var ray2 = cam.ScreenPointToRay(new Vector3(sx2, sy2, 0));
                    string what2 = Physics.Raycast(ray2, out var hit2, 500f) ? Path2(hit2.collider.transform) : "небо";
                    groups.TryGetValue(what2, out int cnt); groups[what2] = cnt + 1;
                }
                if ((bad || n || l > 3f) && logged < 6)
                {
                    logged++;
                    float sx = (i % w) / (float)w * Screen.width, sy = (i / w) / (float)h * Screen.height;
                    var ray = cam.ScreenPointToRay(new Vector3(sx, sy, 0));
                    string what = Physics.Raycast(ray, out var hit, 500f) ? hit.collider.name + " / " + (hit.collider.transform.parent != null ? hit.collider.transform.parent.name : "-") + " / " + (hit.collider.transform.root.name) : "ничего";
                    log.WriteLine($"ПИКСЕЛЬ {tag}: ({i % w},{i / w}) = {c.r},{c.g},{c.b} — {what}");
                }
            }
            foreach (var kv in groups) if (kv.Value >= 3) log.WriteLine($"ЯРКО {tag}: {kv.Key} — {kv.Value}");
            log.WriteLine($"ПИКСЕЛИ {tag}: NaN/inf {nan}, отрицательных {neg}, ярче 3: {hot}, максимум {maxL:0.00}");
            Destroy(tex);
            rt.Release();
        }

        /// <summary>Вся одежда на лисичке крупным планом, спереди и сбоку.</summary>
        IEnumerator WardrobeShots()
        {
            var g = Game.I;
            while (g.loading) yield return null;
            g.NewGame();
            yield return new WaitForSeconds(0.3f);
            while (g.loading) yield return null;
            g.PlayFamily(0);
            yield return new WaitForSeconds(2f);
            g.SetSpeed(0);
            var f = g.Household[0];
            var sq = g.house.lots.Find(l => l.kind == LotKind.Square || l.kind == LotKind.Park);
            if (sq != null) { var c = GridMap.Center(sq.entry); f.transform.position = c + Vector3.up * g.house.FloorY(0, sq.entry); }
            f.queue.Clear();
            g.cam.minDist = 1.2f;
            var heads = Wardrobe.ForSlot(ClothSlot.Head); var necks = Wardrobe.ForSlot(ClothSlot.Neck);
            var bodies = Wardrobe.ForSlot(ClothSlot.Body); var eyes = Wardrobe.ForSlot(ClothSlot.Eyes);
            int n = Mathf.Max(Mathf.Max(heads.Count, necks.Count), Mathf.Max(bodies.Count, eyes.Count));
            for (int i = 0; i < n; i++)
            {
                f.SetItem(0, ClothSlot.Head, heads[i % heads.Count].id);
                f.SetItem(0, ClothSlot.Neck, necks[i % necks.Count].id);
                f.SetItem(0, ClothSlot.Body, bodies[i % bodies.Count].id);
                f.SetItem(0, ClothSlot.Eyes, eyes[i % eyes.Count].id);
                f.Wear(0);
                log.WriteLine($"ГАРДЕРОБ {i}: {heads[i % heads.Count].id}, {necks[i % necks.Count].id}, {bodies[i % bodies.Count].id}, {eyes[i % eyes.Count].id}");
                for (int k = 0; k < 3; k++)
                {
                    g.cam.target = f.transform.position + Vector3.up * 0.2f; g.cam.dist = k == 2 ? 1.3f : 2.6f; g.cam.pitch = k == 2 ? 18f : 22f;
                    g.cam.yaw = f.transform.eulerAngles.y + (k == 0 ? 150f : k == 1 ? 60f : 180f);
                    g.cam.Snap();
                    yield return new WaitForSeconds(0.3f);
                    yield return Shot($"w{i:00}_{k}");
                }
            }
            Application.Quit();
        }

        IEnumerator KeysOnly()
        {
            var g = Game.I;
            while (g.loading) yield return null;
            g.NewGame();
            yield return new WaitForSeconds(0.3f);
            while (g.loading) yield return null;
            g.PlayFamily(0);
            yield return new WaitForSeconds(2f);
            yield return KeyTest();
            foreach (var e in g.log) log.WriteLine("ЖУРНАЛ " + e.time + " " + e.text);
            Application.Quit();
        }

        IEnumerator KeyTest()
        {
            var g = Game.I;
            var me = g.Household[0];
            var nb = g.foxes.Find(o => o != null && o.home != House.PlayerLotId && o.home >= 0 && Fox.LotLocked(o.home) && o.stage >= LifeStage.Teen && g.house.LotAt(o.Cell) != null && g.house.LotAt(o.Cell).id == o.home && !o.sleeping && !o.atWork);
            if (nb == null) { log.WriteLine("КЛЮЧИ: соседей дома нет"); yield break; }
            int lotId = nb.home;
            log.WriteLine($"КЛЮЧИ: {me.foxName} → {g.house.LotById(lotId).name}: войти можно {me.CanEnter(lotId)}, видно внутри {g.HouseholdCanEnter(lotId)}, входная дверь {(g.house.FrontDoor(lotId) != null)}");
            foreach (var m in g.foxes) if (m != null && m.home == lotId && m != me) Social.AddRel(me, m, 75f);
            me.CommandKnock(lotId, null);
            g.SetSpeed(3);
            float t0 = Time.realtimeSinceStartup;
            string last = null;
            while (Time.realtimeSinceStartup - t0 < 50f && me.KeyTo(lotId) == KeyKind.None)
            {
                if (me.ActivityText != last) { last = me.ActivityText; log.WriteLine($"КЛЮЧИ ход: {g.ClockText} {last}, клетка {me.Cell}"); }
                yield return new WaitForSecondsRealtime(0.25f);
            }
            log.WriteLine($"КЛЮЧИ: получен ключ {me.KeyTo(lotId)}, {me.foxName}: {me.ActivityText}, видно внутри {g.HouseholdCanEnter(lotId)}");
            yield return new WaitForSecondsRealtime(4f);
            g.SetSpeed(1);
            g.cam.target = me.transform.position; g.cam.dist = 14f; g.cam.pitch = 45f;
            yield return new WaitForSeconds(1.5f);
            yield return Shot("26_keys");
            foreach (var m in g.foxes) if (m != null && m.home == lotId && m != me) Social.AddRel(me, m, -150f);
            g.SetSpeed(3);
            t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 40f && me.KeyTo(lotId) == KeyKind.Trusted) yield return new WaitForSecondsRealtime(0.5f);
            g.SetSpeed(1);
            log.WriteLine($"КЛЮЧИ: после ссоры ключ {me.KeyTo(lotId)} (через {Time.realtimeSinceStartup - t0:0} с), нужно для гостя {nb.GuestNeed:0}, для ключа {nb.TrustNeed:0}");
        }

        IEnumerator Run()
        {
            var g = Game.I;
            yield return new WaitForSeconds(1f);
            yield return Shot("00_loading");
            while (g.loading) yield return null;
            yield return new WaitForSeconds(2f);
            string titleFrame = "0_title.png";
            yield return Shot(Path.GetFileNameWithoutExtension(titleFrame));
            string titlePath = Path.Combine(dir, titleFrame);
            float captureDeadline = Time.realtimeSinceStartup + 5f;
            while (!File.Exists(titlePath) && Time.realtimeSinceStartup < captureDeadline) yield return null;
            Expect("visual.title-frame", HasVisibleFrame(titlePath), "На титульном PNG есть различимые пиксели.");
            g.NewGame();
            yield return new WaitForSeconds(0.3f);
            while (g.loading) yield return null;
            yield return CheckBakedFoliage(g);
            var town = g.townRestorer;
            Expect("baked.town-no-recipes", town != null && town.GeneratedDuringRestore == 0,
                "Исходные дома и мебель загружены без процедурных рецептов.");
            Expect("baked.town-furniture", town != null && town.RestoredFurniture == g.furniture.Count && g.furniture.Count > 0,
                $"Из карты восстановлено {town?.RestoredFurniture} предметов из {g.furniture.Count}.");
            var upstairs = g.furniture.FindAll(f => f.level > 0);
            Expect("baked.town-upper-slots", upstairs.Count > 0 && upstairs.TrueForAll(f => f.Slots.Count == f.def.slots.Count),
                $"Предметов на верхнем этаже: {upstairs.Count}.");
            bool CanUseTownFurniture(int level)
            {
                if (g.foxes.Count == 0) return false;
                var fox = g.foxes[0];
                var original = fox.transform.position;
                try
                {
                    foreach (var f in g.furniture)
                    {
                        if (f.level != level || f.def.actions.Count == 0) continue;
                        foreach (var slot in f.Slots)
                            foreach (var stand in slot.stands)
                            {
                                var cell = f.LocalToCell(stand);
                                var grid = g.house.grids[level];
                                if (!grid.IsFree(cell)) continue;
                                fox.transform.position = GridMap.Center(cell) + Vector3.up * grid.HeightAt(cell);
                                if (fox.Level == level && f.FindSlot(fox, g.house, out int index, out var target, out var path) &&
                                    index >= 0 && path != null && target == cell)
                                    return true;
                            }
                    }
                    return false;
                }
                finally { fox.transform.position = original; }
            }
            Expect("baked.town-interactions", CanUseTownFurniture(0) && CanUseTownFurniture(1),
                "Лисичка находит доступные слоты мебели на первом и втором этажах.");
            Furniture townFirst = null, townSecond = null;
            foreach (var f in g.furniture) { if (townFirst == null) townFirst = f; else if (f.def == townFirst.def) { townSecond = f; break; } }
            Expect("baked.town-materials", townSecond != null && townFirst.style.parts[0].mat != townSecond.style.parts[0].mat,
                "У экземпляров мебели отдельные материалы.");
            bool townMaterials = town != null;
            if (townMaterials)
                for (int i = 0; i < g.furniture.Count; i++)
                {
                    var binding = WorldFile.TownData.furniture[i];
                    var parts = WorldFile.TownData.styles[binding.style].parts;
                    for (int p = 0; p < parts.Length; p++)
                    {
                        var mat = g.furniture[i].style.parts[p].mat;
                        if (mat.HasProperty("_Voxel") && (Mathf.Abs(mat.GetFloat("_Voxel") - parts[p].voxel) > 0.00001f ||
                            Mathf.Abs(mat.GetFloat("_UseAO") - parts[p].ao) > 0.00001f)) townMaterials = false;
                    }
                }
            Expect("baked.town-voxel-materials", townMaterials, "Параметры вокселей и затенения восстановлены по частям.");
            var originalTown = JsonUtility.FromJson<SaveGame>(WorldFile.TownJson);
            bool sameLayout = TownScene.MatchesLayout(originalTown);
            if (originalTown.edges.Count > 0) originalTown.edges.RemoveAt(0);
            Expect("baked.town-layout-match", sameLayout && !TownScene.MatchesLayout(originalTown),
                "Для сохранений распознаётся исходная планировка и изменение стены.");
            var savedTown = JsonUtility.FromJson<SaveGame>(SaveSystem.ToJson(g, false));
            Expect("baked.town-saved-layout", TownScene.MatchesLayout(savedTown), "Сохранение исходной планировки распознаётся.");
            {
                var changedLots = JsonUtility.FromJson<SaveGame>(WorldFile.TownJson);
                int moved = changedLots.lots.FindIndex(1, l => !l.removed);
                if (moved >= 0)
                {
                    changedLots.lots[moved].x += 1000;
                    var selection = TownScene.SelectMappedLots(changedLots);
                    Expect("baked.town-lot-edit", selection != null && !selection[moved] &&
                        System.Array.FindAll(selection, x => x).Length > 0,
                        "Перенос участка сохраняет геометрию остальных домов.");
                }
                else Expect("baked.town-lot-edit", false, "Не найден участок для проверки.");
            }
            if (savedTown.furniture.Count > 0 && savedTown.furniture[0].styles.Count > 0)
            {
                savedTown.furniture[0].styles[0].gloss = 0.42f;
                int street = g.furniture.FindIndex(f => f.def.id == "bench" && f.level == 0);
                var streetBinding = street >= 0 ? WorldFile.TownData.furniture[street] : null;
                Vector3 originalPosition = streetBinding != null ? streetBinding.position : Vector3.zero;
                Vector3 shiftedPosition = originalPosition + Vector3.up * 0.375f;
                if (streetBinding != null) streetBinding.position = shiftedPosition;
                bool loadedTown = false;
                yield return SaveSystem.LoadAsync(g, ok => loadedTown = ok, json: JsonUtility.ToJson(savedTown));
                bool streetHeight = loadedTown && streetBinding != null && street < g.furniture.Count &&
                    Vector3.Distance(g.furniture[street].transform.position, shiftedPosition) < 0.001f;
                if (streetBinding != null) streetBinding.position = originalPosition;
                if (streetHeight) g.furniture[street].transform.position = originalPosition;
                Expect("baked.town-street-transform", streetHeight, "Городской предмет сохраняет высоту из карты.");
                Expect("baked.town-save-reload", loadedTown && g.townRestorer != null &&
                    g.townRestorer.RestoredFurniture == WorldFile.TownData.furniture.Count &&
                    Mathf.Abs(g.furniture[0].style.Get(0).gloss - 0.42f) < 0.001f,
                    "Сохранённая перекраска и исходные меши восстановлены.");
            }
            int editableMapRecipeCallsAfterLoad = Landmarks.EditableMapRecipeCalls;
            int staticMapRecipeCallsAfterLoad = Landmarks.StaticMapRecipePlaybackCalls;
            Expect("baked.editable-props-no-recipes", editableMapRecipeCallsAfterLoad == 0,
                $"При загрузке не запускались рецепты перенесённых объектов (вызовов {editableMapRecipeCallsAfterLoad}).");
            Expect("baked.static-landmarks-no-recipes", staticMapRecipeCallsAfterLoad == 0,
                $"При загрузке не запускались генераторы статических Landmarks (вызовов {staticMapRecipeCallsAfterLoad}).");
            yield return new WaitForSeconds(2f);
            yield return Shot("0c_town");
            g.ui.townLot = 0;
            yield return new WaitForSeconds(1f);
            yield return Shot("0d_town_lot");
            // строительство города: границы участков, городские вещи в каталоге
            g.TownMode(1);
            g.ui.buildTab = 3;
            g.cam.target = new Vector3(10f, 0, -8f); g.cam.dist = 60f; g.cam.pitch = 55f;
            yield return new WaitForSeconds(1.5f);
            yield return Shot("0f_builder_lots");
            g.ui.lotsEdit = 0;
            yield return Shot("0fa_lot_cases");
            g.ui.lotsEdit = -1;
            g.ui.buildTab = 0;
            {
                var lampDef = Catalog.Get("p_ancient");
                if (lampDef != null && g.CanPlace(lampDef, new Vector2Int(-20, 30), 0, null, 0)) { g.SpawnFurniture(lampDef, new Vector2Int(-20, 30), 0, false); log.WriteLine("ГОРОД: древнее дерево поставлено"); }
                else log.WriteLine("ГОРОД: древнее дерево не встало");
                g.cam.target = new Vector3(-17f, 2f, 33f); g.cam.dist = 30f; g.cam.pitch = 30f;
            }
            yield return new WaitForSeconds(1.5f);
            yield return Shot("0g_builder_prop");
            {
                var bdef = Catalog.Get("p_bridge2");
                var cq = Town.Creek.PointAt(108.2f); // то же место, что до продления ручья
                bool bridgeOk = false;
                for (int rot = 0; rot < 2 && !bridgeOk; rot++)
                {
                    var e = Furniture.Size(bdef, rot);
                    var a = new Vector2Int(Mathf.RoundToInt(cq.x - e.x / 2f), Mathf.RoundToInt(cq.y - e.y / 2f));
                    if (g.CanPlace(bdef, a, rot, null, 0)) { g.SpawnFurniture(bdef, a, rot, false); bridgeOk = true; log.WriteLine($"ГОРОД: мост через ручей в {a}, поворот {rot}, проход над водой {g.house.HasFloor(0, new Vector2Int(Mathf.FloorToInt(cq.x), Mathf.FloorToInt(cq.y)))}"); }
                }
                if (!bridgeOk) log.WriteLine("ГОРОД: мост не встал");
                for (int i = 0; i < 12; i++) g.house.terrain.PaintBrush(new Vector3(cq.x + 4f + i * 0.6f, 0, cq.y + 3f + Mathf.Sin(i * 0.5f)), 0.9f, VoxelTerrain.Paint.Path);
                for (int i = 0; i < 14; i++) g.house.terrain.PaintBrush(new Vector3(cq.x - 6f - i * 0.5f, 0, cq.y - 4f + i * 0.35f), 1.5f, VoxelTerrain.Paint.Road);
                for (int i = 0; i < 10; i++) g.house.terrain.PaintBrush(new Vector3(cq.x + 3f, 0, cq.y - 6f - i * 0.6f), 0.8f, VoxelTerrain.Paint.Stones);
                g.cam.target = new Vector3(cq.x - 2f, 0, cq.y - 3f); g.cam.dist = 22f; g.cam.pitch = 62f; g.cam.yaw = 0f;
                yield return new WaitForSeconds(1.5f);
                yield return Shot("0h_builder_bridge");
            }
            g.TownMode(0);
            yield return new WaitForSeconds(1f);
            g.ui.townEditing = true;
            g.ui.townEditFox = g.FamilyOf(0)[0];
            var nameFox = g.ui.townEditFox;
            string nameFoxId = nameFox.id;
            string cases = Phrases.Fill("{me}, {me:gen}, {me:dat}, {me:acc}, {me:ins}, {me:prep}", nameFox, null);
            Expect("names.ryzhik", cases == "Рыжик, Рыжика, Рыжику, Рыжика, Рыжиком, Рыжике", cases);
            Expect("names.default-forms", Names.DefaultForm("Огонёк", NameCase.Genitive) == "Огонька" &&
                Names.DefaultForm("Корица", NameCase.Instrumental) == "Корицей" &&
                Names.DefaultForm("Лисичка 12", NameCase.Dative) == "Лисичке 12" &&
                Names.DefaultForm("Чэнь", NameCase.Dative) == "Чэнь", "Готовые формы и подстановка для своего имени.");
            g.cam.Focus(g.ui.townEditFox.transform.position, 5f); g.cam.pitch = 25f;
            yield return new WaitForSeconds(1.5f);
            yield return Shot("0e_family_edit");
            nameFox.nameOverrides = new[] { "Рыжи", null, null, null, null };
            g.ui.townEditing = false;
            g.PlayFamily(0);
            log.WriteLine($"ИГРАЕМ: режим {g.mode}, семья {Game.FamilyTitle(g.Household)}, started {g.started}");
            yield return new WaitForSeconds(2f);
            yield return Shot("1_live");
            int oldDisliked = nameFox.dislikedWeather;
            nameFox.dislikedWeather = (int)WeatherKind.Storm;
            Expect("weather.storm", Fox.WeatherName(WeatherKind.Storm) == "гроза" &&
                Fox.WeatherName(WeatherKind.Storm, accusative: true) == "грозу", "Гроза и грозу.");
            yield return null;
            g.Select(nameFox);
            yield return null;
            g.ui.ThinkAboutSelf(2);
            yield return new WaitForSeconds(0.5f);
            g.ui.foxScroll = new Vector2(0, 10000);
            yield return Shot("1b_weather_thought");
            g.ui.infoOpen = false;
            nameFox.dislikedWeather = oldDisliked;
            var speaker = g.Household[1];
            string speakerId = speaker.id;
            var chat = Social.All.Find(d => d.name == "Поболтать");
            var compliment = Social.All.Find(d => d.name == "Сделать комплимент");
            var hug = Social.All.Find(d => d.name == "Обнять");
            Expect("social.menu-labels", g.SocialItem(speaker, nameFox, chat).label == "Поговорить" &&
                g.SocialItem(speaker, nameFox, hug).label == "Обнять" &&
                new PieItem("Подумать") { sub = new System.Collections.Generic.List<PieItem>() }.DisplayLabel == "Подумать…",
                "Короткие команды без имени и многоточие без пробела.");
            var act = FoxAction.ForSocial(chat, nameFox);
            var queued = FoxAction.ForSocial(compliment, nameFox);
            var receive = new FoxAction { kind = ActKind.BeTalkedTo, social = chat, other = nameFox };
            Expect("social.action-cases", act.DisplayText(true) == "Говорит с Рыжиком" && receive.DisplayText(true) == "Говорит с Рыжиком" &&
                queued.DisplayText() == "Сделать комплимент Рыжику" && hug.ActivityText(nameFox) == "Обнимает Рыжика" &&
                Social.TakeKey.ActivityText(nameFox) == "Забирает ключ у Рыжи" &&
                Fox.PhoneText(Fox.PhoneMode.Chat, nameFox, true) == "Говорит с Рыжиком по телефону", "Падежи в тексте действий.");
            var missingForms = Social.All.FindAll(def => def.CommandText(nameFox) == def.name || def.ActivityText(nameFox) == def.name);
            Expect("social.action-forms", missingForms.Count == 0, missingForms.Count == 0 ? "У всех действий есть формы."
                : "Отсутствуют формы: " + string.Join(", ", missingForms.ConvertAll(def => def.name)));
            var savedAction = speaker.current;
            int savedSpeed = g.speedIndex;
            g.SetSpeed(0);
            g.Select(speaker);
            act.stage = 2;
            speaker.current = act;
            speaker.queue.Insert(0, queued);
            log.WriteLine("ОБЩЕНИЕ: " + speaker.ActivityText + " · " + queued.DisplayText());
            yield return Shot("1c_social_cases");
            g.OpenSocialMenu(nameFox);
            yield return Shot("1d_social_menu");
            g.ui.CloseMenu();
            var selfItems = g.SelfMenuItems(speaker);
            g.ui.OpenPie(new Vector3(Screen.width * 0.5f, Screen.height * 0.56f), speaker.foxName, selfItems);
            g.ui.EnterPieCategory(selfItems[0]);
            yield return Shot("1e_thought_menu");
            g.ui.CloseMenu();
            var oldCareer = speaker.career;
            int oldCareerLevel = speaker.careerLevel;
            speaker.career = Careers.Get("art"); speaker.careerLevel = 0;
            Expect("career.case", speaker.WorkDescription.StartsWith("Работает уличным художником "), speaker.WorkDescription);
            speaker.career = oldCareer; speaker.careerLevel = oldCareerLevel;
            speaker.current = savedAction;
            speaker.queue.Remove(queued);
            g.Select(nameFox);
            g.SetSpeed(savedSpeed);

            // город: общий вид, кафе, парк, библиотека, соседи; поход в кафе по команде
            log.WriteLine($"ГОРОД: лисичек {g.foxes.Count}, наших {g.Household.Count}, мебели {g.furniture.Count}, участков {g.house.lots.Count}, комнат {g.house.rooms.Count}");
            foreach (var l in g.house.lots)
                log.WriteLine($"  участок {l.id} {l.name}: вход {l.entry}, мебели {g.furniture.FindAll(f => f.lot == l.id).Count}, жителей {g.HomeCount(l.id)}, комнат {g.house.rooms.FindAll(r => r.lot == l.id).Count}");
            var counter = g.furniture.Find(f => f.def.id == "cafecounter");
            var visitor = g.foxes[2];
            if (counter != null) visitor.Command(new FoxAction { kind = ActKind.UseObject, furn = counter, inter = counter.def.actions[0], label = "Какао" });
            (Vector3 t, float yaw, float pitch, float dist, string name)[] views =
            {
                (new Vector3(15f, 0, -8f), 0, 50, 48, "20_town"),
                (new Vector3(10f, 0, -16f), 20, 38, 20, "26_square"),
                (new Vector3(6f, 0, -28f), 15, 45, 20, "21_cafe"),
                (new Vector3(-28f, 0, -24f), -20, 40, 24, "22_park"),
                (new Vector3(35f, 0, -26f), 10, 42, 22, "23_library"),
                (new Vector3(-17f, 0, 8f), 200, 30, 22, "24_neighbors"),
                (new Vector3(44f, 0, 10f), 160, 28, 26, "27_turret"),
                (new Vector3(30f, 2f, 22f), 200, 18, 30, "28_mill"),
                (new Vector3(-32f, 0, -6f), 60, 30, 14, "29_bridge"),
                (new Vector3(10f, 0, -2f), 180, 20, 34, "30_street"),
                (new Vector3(-76f, 0, -22f), 20, 40, 28, "32_camp"),
                (new Vector3(-8f, 5f, -16f), 200, 18, 40, "32b_ancient"),
                (new Vector3(32f, 6f, 50f), 200, 25, 34, "33_mountains"),
                (new Vector3(99f, 0, -19f), 10, 45, 24, "34_school"),
                (new Vector3(99f, 0, 9f), 200, 40, 24, "35_market"),
                (new Vector3(-61f, 0, 8f), 200, 35, 22, "36_workshop"),
                (new Vector3(-60f, 0, 30f), 120, 22, 40, "37_forest"),
                (new Vector3(60f, 0, -10f), 340, 14, 60, "38_valley"),
            };
            foreach (var v in views)
            {
                g.cam.target = v.t; g.cam.yaw = v.yaw; g.cam.pitch = v.pitch; g.cam.dist = v.dist;
                yield return new WaitForSeconds(1.5f);
                yield return Shot(v.name);
                yield return new WaitForEndOfFrame();
                FindBadPixels(v.name);
            }
            {
                float keep = g.minutes;
                g.SetSpeed(0);
                g.minutes = Mathf.Floor(g.minutes / 1440f) * 1440f + 21.6f * 60f;
                g.cam.target = new Vector3(10f, 0, -14f); g.cam.yaw = 200; g.cam.pitch = 30; g.cam.dist = 26f;
                yield return new WaitForSeconds(1.5f);
                int registeredStreetLampLights = 0;
                var nightLamps = FindObjectsByType<Styleable>(FindObjectsSortMode.None)
                    .Where(s => s != null && s.fromBakedEditable && s.displayName == "Фонарь").ToArray();
                bool streetLampNight = nightLamps.Length == 153;
                foreach (var lamp in nightLamps)
                {
                    var light = lamp.GetComponentInChildren<Light>();
                    var glass = lamp.parts.Count > 1 ? lamp.parts[1].mat : null;
                    streetLampNight &= light != null && light.enabled && Props.LampLights.Contains(light) &&
                        Mathf.Abs(light.range - 8f) < 0.01f && Mathf.Abs(light.intensity - 1.3f * Props.LightK) < 0.01f &&
                        glass != null && Props.Lanterns.Contains(glass) && glass.GetColor("_Highlight").maxColorComponent > 0.01f;
                    if (light != null && Props.LampLights.Contains(light)) registeredStreetLampLights++;
                }
                Expect("baked.street-lamp-night-light", streetLampNight && registeredStreetLampLights == 153,
                    $"Ночью включены все фонари ({registeredStreetLampLights}/153), стекло зарегистрировано и светится.");
                var campsiteLights = FindObjectsByType<Light>(FindObjectsSortMode.None)
                    .Where(light => light != null && light.gameObject.name == "огонь" &&
                        light.transform.parent != null && light.transform.parent.name == "Костёр").ToArray();
                bool campsiteNight = campsiteLights.Length == 4 && campsiteLights.All(light => light.enabled &&
                    light.type == LightType.Point && Mathf.Abs(light.range - 9f) < 0.01f &&
                    Mathf.Abs(light.intensity - 1.6f * Props.LightK) < 0.01f && Props.LampLights.Contains(light) &&
                    Mathf.Abs(light.color.r - 1f) < 0.01f &&
                    Mathf.Abs(light.color.g - 0.7f) < 0.01f && Mathf.Abs(light.color.b - 0.4f) < 0.01f);
                Expect("baked.campsite-night-firelight", campsiteNight,
                    $"Все костры кемпингов ({campsiteLights.Length}/4) зарегистрированы и освещают ночь. " +
                    string.Join("; ", campsiteLights.Select(light => $"{light.type}, дальность {light.range:0.00}, " +
                        $"яркость {light.intensity:0.00}, включён {light.enabled}, зарегистрирован {Props.LampLights.Contains(light)}")));
                yield return Shot("31_night");
                yield return new WaitForEndOfFrame();
                FindBadPixels("31_night");
                g.minutes = keep;
                g.SetSpeed(1);
            }
            foreach (var wk in new[] { WeatherKind.Fog, WeatherKind.Rain, WeatherKind.Storm, WeatherKind.Cloudy })
            {
                g.weather.Set(wk, 3f); g.weather.Snap();
                g.cam.target = new Vector3(10f, 0, -8f); g.cam.yaw = 200; g.cam.pitch = 28; g.cam.dist = 34f;
                yield return new WaitForSeconds(wk == WeatherKind.Storm ? 1.2f : 2f);
                yield return Shot("40_weather_" + wk);
                yield return new WaitForEndOfFrame();
                FindBadPixels("40_weather_" + wk);
            }
            g.weather.Set(WeatherKind.Clear, 6f); g.weather.Snap();
            {
                var vac = g.VacantHomes();
                log.WriteLine($"ПЕРЕЕЗД: свободно {vac.Count}: {string.Join(", ", vac.ConvertAll(l => l.name + " " + g.BuyPrice(l.id)))}, продажа своего {g.SellPrice(House.PlayerLotId)}");
                foreach (var ev in TownEvents.All) log.WriteLine($"СОБЫТИЕ {ev.name}: дни {string.Join(",", ev.days)} {TownEvents.Hours(ev)}");
            }
            var guest = g.foxes.Find(x => x.home != 0 && x.stage >= LifeStage.Adult && x.career == null);
            if (guest != null) g.foxes[1].InviteOver(guest);
            g.SetSpeed(3);
            yield return new WaitForSeconds(6f);
            var vl = g.house.LotAt(visitor.Cell);
            log.WriteLine($"ГОСТИ: {(guest != null ? guest.foxName + " — " + guest.ActivityText + ", участок " + (g.house.LotAt(guest.Cell) != null ? g.house.LotAt(guest.Cell).name : "улица") + ", гость у дома " + guest.guestLot : "нет")}");
            log.WriteLine($"КАФЕ: {visitor.foxName} — {visitor.ActivityText}, участок {(vl != null ? vl.name : "улица")}, клетка {visitor.Cell}, монет {g.money:0}");
            g.cam.target = new Vector3(10f, 0, -15f); g.cam.yaw = 0; g.cam.pitch = 40; g.cam.dist = 26f;
            yield return new WaitForSeconds(1.5f);
            yield return Shot("25_outing");
            // транспорт: скейтборд и ролики — на улице быстрее, в доме убираются
            {
                var sk = g.Household.Count > 0 ? g.Household[0] : null;
                var rl = g.Household.Count > 1 ? g.Household[1] : null;
                int sp0 = g.speedIndex;
                g.SetSpeed(1);
                var start = GridMap.Center(g.house.PlayerLot.entry) + new Vector3(0, 0, -3f);
                var goal = start + new Vector3(14f, 0, -4f);
                foreach (var (fx, id, dx) in new[] { (sk, "skateboard", 0f), (rl, "rollers", 1.2f) })
                {
                    if (fx == null) continue;
                    fx.SetItem(0, ClothSlot.Ride, id);
                    fx.CancelCurrentPublic(); fx.queue.Clear();
                    fx.transform.position = start + new Vector3(dx, 0, 0);
                    fx.Command(new FoxAction { kind = ActKind.Move, moveTarget = goal + new Vector3(dx, 0, 0), label = "Катается" });
                }
                yield return new WaitForSeconds(0.6f);
                var p0 = sk != null ? sk.transform.position : Vector3.zero;
                float t0r = Time.time;
                yield return new WaitForSeconds(1.2f);
                g.cam.target = sk != null ? sk.transform.position : start; g.cam.yaw = 20; g.cam.pitch = 30; g.cam.dist = 7f;
                yield return new WaitForSeconds(0.5f);
                if (sk != null) log.WriteLine($"ТРАНСПОРТ: {sk.foxName} {sk.RideId} катится={sk.Riding}, скорость {Vector3.Distance(p0, sk.transform.position) / Mathf.Max(0.01f, Time.time - t0r):0.0} м/с; {(rl != null ? rl.foxName + " " + rl.RideId + " катится=" + rl.Riding : "")}");
                yield return Shot("25b_ride");
                foreach (var fx in new[] { sk, rl }) if (fx != null) fx.SetItem(0, ClothSlot.Ride, null);
                g.SetSpeed(sp0);
            }
            g.SetSpeed(1);

            yield return KeyTest();
            g.cam.target = new Vector3(7f, 0, 4f); g.cam.yaw = 0; g.cam.pitch = 48; g.cam.dist = 15f;

            // телевизор и мольберт: вокселы экрана и холста
            {
                var tv = g.furniture.Find(f => f.def.id == "tv" && f.lot == House.PlayerLotId);
                var easelM = g.furniture.Find(f => f.def.id == "easel" && f.lot == House.PlayerLotId);
                var fam = g.Household;
                if (tv != null && fam.Count > 0) fam[0].Command(new FoxAction { kind = ActKind.UseObject, furn = tv, inter = tv.def.actions[0], label = "тв", byPlayer = true });
                if (easelM != null && fam.Count > 1) { var pi = easelM.def.actions.Find(x => x.name == "Рисовать"); fam[1].Command(new FoxAction { kind = ActKind.UseObject, furn = easelM, inter = pi, label = "рисует", byPlayer = true }); }
                g.SetSpeed(2);
                yield return new WaitForSeconds(9f);
                g.SetSpeed(1);
                log.WriteLine($"МЕДИА: {(fam.Count > 0 ? fam[0].ActivityText : "-")} / {(fam.Count > 1 ? fam[1].ActivityText : "-")}, мольберт {(easelM != null)}");
                foreach (var mf in Object.FindObjectsByType<MediaFX>(FindObjectsSortMode.None)) log.WriteLine("МЕДИА-ВИД: " + mf.DebugState);
                for (int k = 0; k < 2; k++)
                {
                    if (tv != null) { g.cam.target = tv.transform.TransformPoint(new Vector3(0, 0.7f, -1.6f)); g.cam.dist = 1.4f; g.cam.yaw = tv.transform.eulerAngles.y + k * 180f; g.cam.pitch = 8f; }
                    yield return new WaitForSeconds(1f);
                    yield return Shot("41_tv" + k);
                    if (easelM != null) { g.cam.target = easelM.transform.TransformPoint(new Vector3(0, 0.9f, -1.4f)); g.cam.dist = 1.2f; g.cam.yaw = easelM.transform.eulerAngles.y + k * 180f; g.cam.pitch = 8f; }
                    yield return new WaitForSeconds(1f);
                    yield return Shot("42_easel" + k);
                }
                var comp = g.furniture.Find(f => f.def.id == "computer" && f.lot == House.PlayerLotId);
                if (comp != null && fam.Count > 0)
                {
                    if (fam[0].current != null) fam[0].Cancel(fam[0].current);
                    fam[0].Command(new FoxAction { kind = ActKind.UseObject, furn = comp, inter = comp.def.actions[0], label = "комп", byPlayer = true });
                    g.SetSpeed(2);
                    yield return new WaitForSeconds(8f);
                    g.SetSpeed(1);
                    foreach (var mf in Object.FindObjectsByType<MediaFX>(FindObjectsSortMode.None)) if (mf.furn == comp) log.WriteLine("КОМПЬЮТЕР: " + mf.DebugState + " / " + fam[0].ActivityText);
                    g.cam.target = comp.transform.TransformPoint(new Vector3(0, 0.95f, -1.4f)); g.cam.dist = 1.3f; g.cam.yaw = comp.transform.eulerAngles.y; g.cam.pitch = 8f;
                    yield return new WaitForSeconds(1f);
                    yield return Shot("43_computer");
                }
                g.cam.target = new Vector3(7f, 0, 4f); g.cam.yaw = 0; g.cam.pitch = 48; g.cam.dist = 15f;
            }

            g.SetMode(Mode.Style);
            var sofa = g.furniture.Find(f => f.def.id == "sofa");
            g.styleTarget = sofa.style;
            g.stylePart = 1;
            yield return new WaitForSeconds(1f);
            yield return Shot("2_style");

            g.SetMode(Mode.Create);
            yield return new WaitForSeconds(1.5f);
            g.ui.outfitTab = 1;
            yield return new WaitForSeconds(1f);
            yield return Shot("3b_create_pajama");
            g.ui.outfitTab = 0;
            g.ui.casTab = 3;
            yield return Shot("3b_create_pajama_tab");
            g.ui.casTab = 0;
            g.ui.nameFormsOpen = true;
            yield return Shot("3_create");
            g.ui.nameFormsOpen = false;
            for (int tab = 1; tab <= 6; tab++) { g.ui.casTab = tab; yield return new WaitForSeconds(0.4f); yield return Shot("3t" + tab + "_create_tab"); }
            g.ui.casTab = 0;
            // Редактор меняет Шишку. Проверка загрузки использует формы и имя Рыжика.
            yield return CheckCasUndo(g, speaker);
            // каталог стройки карточками с картинками
            g.SetMode(Mode.Build);
            g.ui.buildTab = 0;
            yield return new WaitForSeconds(2.5f);
            yield return Shot("4b_catalog");
            g.ui.buildTab = 1; yield return new WaitForSeconds(0.6f); yield return Shot("4c_walls");
            g.ui.buildTab = 2; yield return new WaitForSeconds(0.6f); yield return Shot("4d_land");
            g.ui.buildTab = 0;

            // дом снаружи с поднятыми стенами — проверка окон и двери
            g.SetMode(Mode.Live);
            g.cam.Focus(g.foxes[2].transform.position, 3.2f);
            yield return new WaitForSeconds(1.5f);
            yield return Shot("3c_closeup");
            foreach (var fx in g.foxes) log.WriteLine($"НАРЯД {fx.foxName}: {string.Join(", ", fx.outfits[0].items.ConvertAll(it => it.id))} | пижама: {string.Join(", ", fx.outfits[1].items.ConvertAll(it => it.id))}");

            g.house.wallMode = House.WallMode.Up;
            g.cam.target = new Vector3(6f, 0, 3f); g.cam.yaw = 15f; g.cam.pitch = 22f; g.cam.dist = 15f;
            yield return new WaitForSeconds(1.5f);
            yield return Shot("13_exterior");
            {
                var nm = g.ui.NameMode; var pm = g.ui.PhraseMode;
                g.ui.TestLabels(GameUI.LabelMode.Visible, GameUI.LabelMode.Visible);
                yield return new WaitForSeconds(0.5f);
                var seen = g.foxes.FindAll(x => g.ui.FoxSeen(x)).ConvertAll(x => x.foxName);
                var hid = g.foxes.FindAll(x => !g.ui.FoxSeen(x) && x.home == House.PlayerLotId).ConvertAll(x => x.foxName);
                log.WriteLine($"ПОДПИСИ: заслоняющих {g.ui.OccluderCount}, видно {seen.Count}: {string.Join(", ", seen)}; своих не видно: {string.Join(", ", hid)}");
                // лисичка за передней стеной (не видна) и перед ней (видна)
                var tf = g.Household.Count > 0 ? g.Household[0] : null;
                var pl = g.house.PlayerLot;
                if (tf != null)
                {
                    int sp0 = g.speedIndex;
                    g.SetSpeed(0);
                    int cx = pl.entry.x + 3, cz = -999;
                    for (int z = pl.rect.yMin; z < pl.rect.yMax && cz == -999; z++) if (g.house.RoomIndexAt(0, new Vector2Int(cx, z)) >= 0) cz = z;
                    if (cz != -999)
                    {
                        var keep = tf.transform.position;
                        tf.transform.position = GridMap.Center(new Vector2Int(cx, cz + 1)) + Vector3.up * g.house.FloorY(0, new Vector2Int(cx, cz + 1));
                        g.ui.TestLabels(GameUI.LabelMode.Visible, GameUI.LabelMode.Visible);
                        yield return new WaitForSeconds(0.4f);
                        bool behind = g.ui.FoxSeen(tf);
                        yield return Shot("13c_label_behind_wall");
                        tf.transform.position = GridMap.Center(new Vector2Int(cx, cz - 2)) + Vector3.up * g.house.FloorY(0, new Vector2Int(cx, cz - 2));
                        g.ui.TestLabels(GameUI.LabelMode.Visible, GameUI.LabelMode.Visible);
                        yield return new WaitForSeconds(0.4f);
                        bool front = g.ui.FoxSeen(tf);
                        yield return Shot("13d_label_front");
                        log.WriteLine($"ПОДПИСИ: {tf.foxName} за стеной видна={behind} (надо False), перед домом видна={front} (надо True)");
                        tf.transform.position = keep;
                    }
                    g.SetSpeed(sp0);
                }
                yield return Shot("13b_exterior_labels");
                g.ui.TestLabels(nm, pm);
            }
            g.house.wallMode = House.WallMode.Auto;

            g.SetMode(Mode.Build);
            g.StartPlacing(Catalog.Get("doublebed"));
            yield return new WaitForSeconds(1f);
            yield return Shot("4_build");
            g.CancelPlacing();
            // отмена и повтор: продали предмет — вернули — снова продали; перекрасили — вернули цвет
            {
                var victim = g.furniture.Find(f => f.lot == House.PlayerLotId && f.def.id == "plant");
                int n0 = g.furniture.Count; float m0 = g.money;
                if (victim != null)
                {
                    g.SellFurniture(victim);
                    int n1 = g.furniture.Count;
                    g.Undo(); int n2 = g.furniture.Count; float m2 = g.money;
                    g.Redo(); int n3 = g.furniture.Count;
                    g.Undo();
                    Expect("build.sale-undo", n1 == n0 - 1 && n2 == n0 && n3 == n1 && m2 == m0,
                        $"Мебели {n0} → {n1} → {n2} → {n3}, монет после отмены {m2:0} вместо исходных {m0:0}.");
                }
                else Skip("build.sale-undo", "На домашнем участке нет предмета для пробной продажи.");
                var sofaSt = g.furniture.Find(f => f.def.id == "sofa")?.style;
                if (sofaSt != null)
                {
                    var c0 = sofaSt.Get(0).c1;
                    var ns = sofaSt.Get(0).Clone(); ns.c1 = Color.magenta;
                    g.StyleEdit(sofaSt, 0, ns);
                    g.Undo();
                    Expect("style.undo", sofaSt.Get(0).c1 == c0, "После отмены вернулся исходный цвет.");
                }
                else Skip("style.undo", "Нет дивана с настраиваемым стилем.");
            }

            // команды игрока и перекраска — проверяем, что ничего не падает
            var rf = g.foxes[0];
            var easel = g.furniture.Find(f => f.def.id == "easel");
            rf.Command(new FoxAction { kind = ActKind.UseObject, furn = easel, inter = easel.def.actions[0], label = "Рисует" });
            rf.Command(new FoxAction { kind = ActKind.Social, other = g.foxes[1], social = Social.All[1], label = "Пошутить" });
            rf.Command(new FoxAction { kind = ActKind.Move, moveTarget = new Vector3(11.5f, 0, 2.5f), label = "Идёт сюда" });
            g.CopyStyle(sofa.style, 1);
            var arm = g.furniture.Find(f => f.def.id == "armchair");
            arm.style.PasteAll(sofa.style);
            g.furniture.Find(f => f.def.id == "bed").style.SetStyle(1, g.clipboard);
            g.house.RoomAt(new Vector2Int(1, 1)).st.SetStyle(1, StyleData.Make("Кирпич", "#B5651D", "#EFE6DA"));
            // стройка: новая комната во дворе с дверью и окном
            for (int x = 15; x < 19; x++) { g.house.SetEdge(x, 1, false, EdgeKind.Wall); g.house.SetEdge(x, 5, false, EdgeKind.Wall); }
            for (int z = 1; z < 5; z++) { g.house.SetEdge(15, z, true, EdgeKind.Wall); g.house.SetEdge(19, z, true, EdgeKind.Wall); }
            g.house.SetEdge(16, 1, false, EdgeKind.Door);
            g.house.SetEdge(19, 3, true, EdgeKind.Window);
            g.house.SetEdge(17, 5, false, EdgeKind.Window);
            g.house.Rebuild();
            log.WriteLine("КОМНАТЫ: " + string.Join(", ", g.house.rooms.ConvertAll(r => r.name + " " + r.cells.Count)));
            g.house.wallMode = House.WallMode.Up;
            g.cam.target = new Vector3(13f, 0, 3f); g.cam.yaw = 25f; g.cam.pitch = 30f; g.cam.dist = 18f;
            yield return new WaitForSeconds(1.5f);
            yield return Shot("14_built");
            g.house.wallMode = House.WallMode.Auto;
            g.cam.yaw = 0; g.cam.pitch = 48; g.cam.dist = 15;
            yield return new WaitForSeconds(1.5f);
            yield return Shot("15_cutaway");

            // второй этаж: комната над гостиной, лестница, лисичка поднимается наверх
            for (int x = 4; x < 9; x++) { g.house.SetEdge(1, x, 0, false, EdgeKind.Wall); g.house.SetEdge(1, x, 6, false, EdgeKind.Wall); }
            for (int z = 0; z < 6; z++) { g.house.SetEdge(1, 4, z, true, EdgeKind.Wall); g.house.SetEdge(1, 9, z, true, EdgeKind.Wall); }
            g.house.SetEdge(1, 6, 0, false, EdgeKind.Window);
            g.house.SetEdge(1, 9, 3, true, EdgeKind.Window);
            g.house.Rebuild();
            var stairs = Catalog.Get("stairs");
            bool canStairs = g.CanPlace(stairs, new Vector2Int(8, 1), 2, null, 0);
            if (canStairs) g.SpawnFurniture(stairs, new Vector2Int(8, 1), 2, false, 0);
            bool canPlant = g.CanPlace(Catalog.Get("plant"), new Vector2Int(5, 4), 0, null, 1);
            if (canPlant) g.SpawnFurniture(Catalog.Get("plant"), new Vector2Int(5, 4), 0, false, 1);
            log.WriteLine($"ЭТАЖ 2: комнат {g.house.rooms.FindAll(r => r.level == 1).Count}, лестница {canStairs}, растение {canPlant}");
            var climber = g.foxes[2];
            climber.Command(new FoxAction { kind = ActKind.Move, moveTarget = new Vector3(5.5f, House.WallH, 2.5f), label = "Наверх" });
            for (int k = 0; k < 20 && climber.Level == 0; k++) yield return new WaitForSeconds(0.5f);
            log.WriteLine($"ПОДЪЁМ: {climber.foxName} этаж {climber.Level + 1}, y={climber.transform.position.y:0.00}, {climber.ActivityText}");
            g.SetViewLevel(1);
            g.cam.target = new Vector3(6.5f, 2f, 3f); g.cam.yaw = 20f; g.cam.pitch = 45f; g.cam.dist = 13f;
            yield return new WaitForSeconds(1.5f);
            yield return Shot("16_upstairs");
            g.house.showRoof = true; g.house.ApplyVisibility();
            g.cam.target = new Vector3(8f, 0, 5f); g.cam.yaw = 30f; g.cam.pitch = 28f; g.cam.dist = 22f;
            yield return new WaitForSeconds(1.5f);
            yield return Shot("17_roof");
            log.WriteLine("КРЫШИ: " + g.house.RoofInfo());

            // веранда-беседка во дворе и разные крыши
            for (int x = 15; x < 19; x++) { g.house.SetEdge(0, x, 9, false, EdgeKind.Railing); g.house.SetEdge(0, x, 13, false, EdgeKind.Railing); }
            for (int z = 9; z < 13; z++) { g.house.SetEdge(0, 15, z, true, EdgeKind.Railing); g.house.SetEdge(0, 19, z, true, EdgeKind.None); g.house.SetEdge(0, 19, z, true, EdgeKind.Railing); }
            g.house.SetEdge(0, 16, 9, false, EdgeKind.None); // вход в беседку
            g.house.SetEdge(0, 16, 9, false, EdgeKind.Railing);
            g.house.SetEdge(0, 17, 9, false, EdgeKind.RailingOpen);
            g.house.Rebuild();
            var up = g.house.RoomAt(1, new Vector2Int(5, 2));
            if (up != null) { up.roofType = (int)House.RoofType.Shed; up.roofDir = 0; }
            var living2 = g.house.RoomAt(0, new Vector2Int(1, 1));
            if (living2 != null) { living2.roofType = (int)House.RoofType.Hip; living2.roofPitch = 0.5f; }
            var yardRoom = g.house.RoomAt(0, new Vector2Int(16, 2));
            if (yardRoom != null) { yardRoom.roofType = (int)House.RoofType.Flat; }
            g.house.RebuildRoofs();
            log.WriteLine("ВЕРАНДА: " + string.Join(", ", g.house.rooms.ConvertAll(r => r.name + " " + House.RoofTypeNames[r.roofType])));
            log.WriteLine("КРЫШИ2: " + g.house.RoofInfo());
            g.cam.target = new Vector3(11f, 1f, 7f); g.cam.yaw = 35f; g.cam.pitch = 32f; g.cam.dist = 24f;
            yield return new WaitForSeconds(1.5f);
            yield return Shot("19_roof_types");

            // ландшафт и сад
            var tr = g.house.terrain;
            for (int i = 0; i < 5; i++) tr.ApplyBrush(new Vector3(-6f, 0, 5f), 2.6f, VoxelTerrain.Brush.Raise, 0);
            tr.ApplyBrush(new Vector3(17.5f, 0, 15f), 1.2f, VoxelTerrain.Brush.Pond, 0);
            g.house.UpdateGrid();
            for (int i = 0; i < 6; i++) tr.AddFlowers(new Vector3(10f + i * 0.6f, 0, 14.5f), 500 + i);
            g.house.PlantTree(new Vector3(3f, 0, 14f), 1.1f, false);
            g.house.SettleTrees(new Vector3(-6f, 0, 5f), 3f);
            bool pondWater = tr.IsWaterCell(new Vector2Int(17, 15));
            int placed = 0;
            foreach (var (id, x, z) in new[] { ("bench", 11, 12), ("swing", 6, 12), ("gardenlamp", 9, 11), ("flowerbed", 14, 11), ("birdbath", 3, 12) })
            {
                var d = Catalog.Get(id);
                if (g.CanPlace(d, new Vector2Int(x, z), 0, null, 0)) { g.SpawnFurniture(d, new Vector2Int(x, z), 0, false, 0); placed++; }
            }
            log.WriteLine($"САД: пруд на участке {pondWater}, на воде можно ходить: {g.house.grids[0].IsFree(new Vector2Int(17, 15))}, садовых предметов {placed}, деревьев {g.house.trees.Count}, кустиков {tr.flowers.Count}");
            g.house.showRoof = true; g.house.ApplyVisibility();
            g.cam.target = new Vector3(5f, 0.5f, 10f); g.cam.yaw = 200f; g.cam.pitch = 32f; g.cam.dist = 26f;
            yield return new WaitForSeconds(1.5f);
            yield return Shot("20_garden");
            g.house.showRoof = false; g.house.ApplyVisibility();
            g.cam.target = new Vector3(7f, 2f, 5f); g.cam.yaw = 210f; g.cam.pitch = 35f; g.cam.dist = 20f;
            yield return new WaitForSeconds(1.5f);
            yield return Shot("18_roof_back");
            g.house.showRoof = false; g.SetViewLevel(0);
            g.cam.yaw = 0; g.cam.pitch = 48; g.cam.dist = 15;
            g.foxes[2].style.SetStyle(0, StyleData.Make("Полоска", "#D8B07A", "#A8743F", 1.5f));
            var nf = g.AddRandomFox();
            log.WriteLine("Новая лисичка: " + nf.foxName + " " + string.Join(",", nf.pers.v));
            g.foxes[0].TakeJob(Careers.Get("art"));
            g.foxes[1].TakeJob(Careers.Get("cook"));
            // семья: свадьба и скорые лисята
            var ry = g.foxes[0]; var sh = g.foxes[1];
            Social.AddRom(ry, sh, 85);
            g.MakeCouple(ry, sh);
            g.Marry(ry, sh);
            g.StartPregnancy(ry, sh);
            sh.pregnantMinutes = 2860f;
            g.AdoptKit(g.foxes[2]);

            g.SetMode(Mode.Live);
            g.cam.Focus(new Vector3(7, 0, 5), 20f);
            g.cam.dist = 17f;
            g.SetSpeed(3);
            Fox kit2() => g.foxes.Find(x => x.stage == LifeStage.Kit && x.motherId == sh.id);
            for (int i = 0; i < 24; i++)
            {
                yield return new WaitForSeconds(5f);
                if (i == 8)
                {
                    var kit = g.foxes.Find(x => x.stage == LifeStage.Kit && x.motherId == sh.id);
                    var carry = Social.All.Find(d => d.name == "Поносить лисёнка");
                    g.autonomy = false;
                    if (kit != null && kit.current != null) kit.Cancel(kit.current);
                    if (kit != null) { kit.queue.Clear(); kit.needs[1] = 100; }
                    if (kit != null) ry.Command(new FoxAction { kind = ActKind.Social, other = kit, social = carry, label = "Поносить лисёнка" });
                    log.WriteLine("КОМАНДА: поносить " + (kit != null ? kit.foxName : "НЕТ ЛИСЁНКА"));
                }
                if (i == 8)
                {
                    for (int k = 0; k < 6; k++)
                    {
                        yield return new WaitForSeconds(0.4f);
                        log.WriteLine($"CARRY {k}: {ry.ActivityText} | лисёнок: {(kit2() != null ? kit2().ActivityText + (kit2().carried ? " НЕСУТ" : "") : "-")}");
                        if (kit2() != null && kit2().carried) { g.cam.Focus(ry.transform.position, 5f); yield return new WaitForSeconds(0.3f); yield return Shot("12_carry"); break; }
                    }
                    g.autonomy = true;
                }
                Dump();
            }
            g.SetSpeed(1);
            yield return Shot("5_later");

            g.Select(g.foxes[0]);
            g.ui.infoOpen = true; g.ui.foxTab = 0; yield return new WaitForSeconds(0.5f); yield return Shot("7b_states");
            g.ui.foxTab = 3; yield return new WaitForSeconds(0.5f); yield return Shot("8_skills");
            g.ui.foxTab = 4; yield return new WaitForSeconds(0.5f); yield return Shot("9_work");
            g.ui.foxTab = 5; yield return new WaitForSeconds(0.5f); yield return Shot("10_wants");
            g.ui.foxTab = 7; yield return new WaitForSeconds(0.5f); yield return Shot("11_family");
            g.ui.foxTab = 8; yield return new WaitForSeconds(0.5f); yield return Shot("11_diary");
            // старение: короткая жизнь и пара прожитых дней
            g.lifespan = Lifespan.Short;
            for (int d = 0; d < 3; d++) { g.minutes += 1440f; yield return null; }
            foreach (var f in g.foxes) log.WriteLine($"ВОЗРАСТ {f.foxName}: {f.StageName}, {f.ageDays} дн., школа/работа: {(f.career != null ? f.career.name : "-")}");
            g.ui.foxTab = 0;

            foreach (var e in g.log) log.WriteLine($"LOG {e.time} {e.text}");
            log.WriteLine($"ПОСУДА: немытых тарелок сейчас {g.PlateCount}");
            // сохранение и загрузка
            string before = $"{g.money:0} мон, {g.foxes[0].JobTitle}, навыки {string.Join(",", g.foxes[0].skillLvl)}, желаний {g.foxes[0].wants.Count}, {g.foxes.Count} лис, {g.furniture.Count} предметов, стены {ColorUtility.ToHtmlStringRGB(g.house.RoomAt(new Vector2Int(1, 1)).st.Get(1).c1) + " комнат " + g.house.rooms.Count}, {g.ClockText}";
            bool saveInputs = PrepareSaveChecks(g, nameFox, speaker);
            const int customLot = 3;
            g.RenameLot(customLot, "Дом у сада");
            Town.Lots[customLot].nameOverrides = "Дома у сада|Дому у сада|Дом у сада|Домом у сада|Доме у сада".Split('|');
            Town.Lots[customLot].preposition = LotPreposition.In;
            g.cam.Follow(null);
            g.cam.target = new Vector3(14f, g.house.GroundUnder(new Vector3(14, 0, 8)), 8f);
            g.cam.yaw = 123f; g.cam.pitch = 37f; g.cam.dist = 11f;
            g.cam.Snap();
            if (!Expect("save.write", g.SaveGame(), "Запись тестового сохранения."))
            {
                g.started = false;
                FinishReport(false, "Запись тестового сохранения не удалась.");
                yield break;
            }
            bool fixtureData = false;
            if (saveInputs)
                fixtureData = CheckSavedRecords(nameFoxId, speakerId);
            else Skip("save.fixture-data", "Не выполнены предпосылки проверки имени и желания.");
            g.ReturnToTitle(null);
            while (g.loading) yield return null;
            var mappedTown = JsonUtility.FromJson<SaveGame>(WorldFile.TownJson);
            Expect("map.title-replay", g.TitleSceneActive && g.ui.screen == GameUI.MenuScreen.Title &&
                g.furniture.Count == mappedTown.furniture.Count && !Town.Edited && Island.MapBuildMs == 0f,
                $"В меню восстановлен город карты: вещей {g.furniture.Count} из {mappedTown.furniture.Count}, рельеф из генератора {Island.MapBuildMs:0} мс.");
            g.SetupTitleScene(0);
            yield return Shot("0_title_saved");
            g.ContinueGame();
            yield return new WaitForSeconds(0.2f);
            while (g.loading) yield return null;
            if (!Expect("save.reload", g.started && g.ui.screen == GameUI.MenuScreen.None, "Загрузка через «Продолжить» на титульном экране."))
            {
                g.started = false;
                FinishReport(false, "Загрузка тестового сохранения не удалась.");
                yield break;
            }
            string after = $"{g.money:0} мон, {g.foxes[0].JobTitle}, навыки {string.Join(",", g.foxes[0].skillLvl)}, желаний {g.foxes[0].wants.Count}, {g.foxes.Count} лис, {g.furniture.Count} предметов, стены {ColorUtility.ToHtmlStringRGB(g.house.RoomAt(new Vector2Int(1, 1)).st.Get(1).c1) + " комнат " + g.house.rooms.Count}, {g.ClockText}";
            log.WriteLine($"SAVE True LOAD True\n  до:    {before}\n  после: {after}");
            var lotWithForms = g.house.LotById(customLot);
            Expect("save.lot-name", lotWithForms?.At == "в Доме у сада" && lotWithForms.Into == "в Дом у сада" &&
                lotWithForms.NameIn(NameCase.Genitive) == "Дома у сада", $"Формы участка: {lotWithForms?.At}, {lotWithForms?.Into}.");
            Expect("save.camera", Mathf.Abs(g.cam.target.x - 14) <= 0.05f && Mathf.Abs(g.cam.target.z - 8) <= 0.05f &&
                Mathf.Abs(Mathf.DeltaAngle(g.cam.yaw, 123)) <= 0.05f && Mathf.Abs(g.cam.pitch - 37) <= 0.05f && Mathf.Abs(g.cam.dist - 11) <= 0.05f,
                $"Камера: цель {g.cam.target}, углы {g.cam.yaw:0.0}/{g.cam.pitch:0.0}, дистанция {g.cam.dist:0.0}.");
            if (fixtureData) CheckLoadedRecords(g, nameFoxId, speakerId);
            else SkipGroup("На диске не подтверждены данные фикстуры имени и желания.", "save.manual-name", "save.legacy-want");
            yield return new WaitForSeconds(1f);
            yield return Shot("6_loaded");
            g.cam.Restore(g, null);
            Expect("camera.legacy-fallback", g.selected != null && Vector2.Distance(new Vector2(g.cam.target.x, g.cam.target.z),
                    new Vector2(g.selected.transform.position.x, g.selected.transform.position.z)) <= 0.05f,
                "Без сохранённого ракурса камера открывается у выбранной лисички.");
            g.ui.screen = GameUI.MenuScreen.Pause;
            yield return new WaitForSeconds(0.5f);
            yield return Shot("7_pause");
            g.ui.screen = GameUI.MenuScreen.None;
            // переезд на свободный участок
            {
                g.freeBuild = true;
                var vac = g.VacantHomes();
                var target = vac.Find(l => !g.house.rooms.Exists(r => r.lot == l.id)) ?? (vac.Count > 0 ? vac[0] : null);
                if (target != null && g.LotIsEmpty(target.id))
                {
                    int grant = g.MoveInGrant(target.id);
                    Expect("move.empty-lot-grant", grant == 6000, $"Подъёмные за пустой участок: {grant}, ожидается 6000.");
                }
                else Skip("move.empty-lot-grant", "Нет свободного пустого участка.");
                bool moved = target != null && g.MoveTo(target.id);
                Expect("move.success", moved, "Семья переехала на свободный участок.");
                if (!moved)
                {
                    g.started = false;
                    FinishReport(false, "Семья не переехала на тестовый участок для следующего этапа.");
                    yield break;
                }
                log.WriteLine($"ПЕРЕЕЗД: {moved}, теперь дом: {g.house.PlayerLot.name}, семья: {string.Join(", ", g.Household.ConvertAll(f => f.foxName + " " + g.house.LotAt(f.Cell)?.name))}");
                yield return new WaitForSeconds(2f);
                yield return Shot("8_moved");
                // и стройка на новом месте: маленький домик
                var pl = g.house.PlayerLot.rect;
                for (int x = pl.xMin + 3; x < pl.xMin + 9; x++) { g.house.SetEdge(x, pl.yMin + 3, false, EdgeKind.Wall); g.house.SetEdge(x, pl.yMin + 8, false, EdgeKind.Wall); }
                for (int z = pl.yMin + 3; z < pl.yMin + 8; z++) { g.house.SetEdge(pl.xMin + 3, z, true, EdgeKind.Wall); g.house.SetEdge(pl.xMin + 9, z, true, EdgeKind.Wall); }
                g.house.SetEdge(pl.xMin + 5, pl.yMin + 8, false, EdgeKind.Door);
                g.house.Rebuild();
                log.WriteLine($"НОВЫЙ ДОМ: комнат на участке {g.house.rooms.FindAll(r => r.lot == House.PlayerLotId).Count}, высота пола {(g.house.rooms.Find(r => r.lot == House.PlayerLotId)?.elev ?? -99):0.00}");
                int houseGrant = g.MoveInGrant(House.PlayerLotId);
                Expect("move.empty-house-grant", houseGrant == 4000, $"Подъёмные за пустой дом: {houseGrant}, ожидается 4000.");
                g.cam.Focus(new Vector3(pl.xMin + 6, 0, pl.yMin + 5), 16f);
                yield return new WaitForSeconds(2f);
                yield return Shot("9_newhouse");
                {
                    var origin = new Vector2Int(pl.xMin + 3, pl.yMin + 3);
                    var offset = new Vector2Int(3, -1);
                    var partition = origin + new Vector2Int(2, 2);
                    g.house.SetEdge(0, partition.x, partition.y, true, EdgeKind.Wall);
                    g.house.Rebuild();
                    var room = g.house.RoomAt(origin);
                    var chair = g.SpawnFurniture(Catalog.Get("chair"), origin + Vector2Int.one, 0, false);
                    var plan = g.PlanRoom(room, new RectInt(origin + offset, new Vector2Int(6, 5)), default, offset, out string reason);
                    if (!Expect("room.move-plan", plan != null, plan != null ? "План переноса построен." : reason))
                    {
                        Skip("room.move-contents", "Нет плана переноса комнаты.");
                        Skip("room.stretch-plan", "Комната не перенесена.");
                        SkipAfterStretch("Комната не перенесена.");
                    }
                    else
                    {
                        g.ApplyRoomPlan(room, plan, true);
                        var start = origin + offset;
                        var next = g.house.RoomAt(start);
                        Expect("room.move-contents", next?.cells.Count == 30 && chair.anchor == start + Vector2Int.one &&
                            g.house.GetEdge(0, partition.x + offset.x, partition.y + offset.y, true) == EdgeKind.Wall &&
                            g.house.GetEdge(0, partition.x, partition.y, true) == EdgeKind.None &&
                            g.house.GetEdge(0, start.x + 2, start.y + 5, false) == EdgeKind.Door,
                            "Перенос сохраняет площадь, стены, дверь и мебель.");
                        var stretch = next == null ? null : g.PlanRoom(next, new RectInt(start, new Vector2Int(7, 5)), Vector2Int.right, Vector2Int.right, out reason);
                        if (!Expect("room.stretch-plan", stretch != null, stretch != null ? "План растяжения построен." : reason ?? "Нет комнаты после переноса."))
                            SkipAfterStretch("Нет плана растяжения комнаты.");
                        else
                        {
                            g.ApplyRoomPlan(next, stretch, false);
                            Expect("room.stretch-area", g.house.RoomAt(start)?.cells.Count == 35, "Площадь после растяжения — 35 м².");
                            g.Undo();
                            Expect("room.stretch-undo", g.house.RoomAt(start)?.cells.Count == 30, "Площадь после отмены — 30 м².");
                            g.Redo();
                            Expect("room.stretch-redo", g.house.RoomAt(start)?.cells.Count == 35, "Площадь после повтора — 35 м².");
                            g.house.wallMode = House.WallMode.Up;
                            Expect("build.centered-openings", CheckCenteredOpenings(g, start), "Дверь и окно на стыке, путь, перенос, отмена и снос.");
                            Expect("build.interior-arch", CheckInteriorArch(g, start), "Стык стен, проход, курсор, подсветка, перенос и снос.");
                            Expect("build.footpath", CheckFootpath(g, out var pathView), "Мощение внутри и снаружи участка, стирание восстанавливает покрытие.");
                            g.SetHour(13);
                            g.cam.Focus(new Vector3(start.x + 3.5f, 0, start.y + 2.5f), 15f);
                            if (!Expect("build.quick-entry", CheckQuickBuild(g), "Быстрый вход доступен в режиме разработчика."))
                                g.SetMode(Mode.Build);
                            Expect("build.eyedropper", CheckBuildEyedropper(g, chair, start), "Копия с цветом и поворотом, оплата, отмена и выбор двери на стыке.");
                            g.SetWallTool(Game.WallTool.Sledgehammer);
                            yield return Shot("9c_center_openings");
                            g.SetWallTool(Game.WallTool.None);
                            g.ui.buildTab = 2;
                            g.cam.Focus(pathView, 20f);
                            yield return Shot("9d_path_grid");
                            g.ui.buildTab = 0;
                            g.SetMode(Mode.Live);
                            yield return CheckWallRug(g, start);
                        }
                    }
                    g.ChangeWalls(10);
                    Expect("walls.up", g.house.wallMode == House.WallMode.Up, "Стены поднимаются.");
                    g.ChangeWalls(-1);
                    Expect("walls.auto", g.house.wallMode == House.WallMode.Auto, "Существует автоматический режим стен.");
                    g.ChangeWalls(-1);
                    Expect("walls.down", g.house.wallMode == House.WallMode.Down, "Стены опускаются.");
                    g.ChangeWalls(1);
                    string previousSave = SaveSystem.PathToSave;
                    if (Expect("save.second-slot", SaveSystem.SaveAs(g, "Тестовая копия") && SaveSystem.PathToSave != previousSave &&
                        SaveSystem.ListSaves().Exists(s => s.name == "Тестовая копия") && File.Exists(previousSave),
                        "Новая копия и исходный слот существуют отдельно."))
                    {
                        g.ui.screen = GameUI.MenuScreen.Pause;
                        g.ui.OpenSaves();
                        yield return Shot("9b_save_slots");
                        g.ui.CloseMenuOverlay();
                        g.ui.screen = GameUI.MenuScreen.None;
                    }
                    SaveSystem.SelectSave(previousSave, null);
                }
            }
            // город: выселить соседей в архив и заселить их на свободный участок
            {
                g.EnterTown();
                var fam = g.FamilyOf(1);
                g.EvictFamily(1);
                var groups = g.StoredGroups();
                log.WriteLine($"АРХИВ: выселено {fam.Count}, групп {groups.Count}, лис в городе {g.foxes.Count}");
                var free = g.house.lots.Find(l => l.kind == LotKind.Home && g.FamilyOf(l.id).Count == 0 && l.id != 1 && l.id != House.PlayerLotId);
                if (groups.Count > 0 && free != null) g.SettleStored(groups[0], free.id);
                log.WriteLine($"ЗАСЕЛЕНИЕ: {free?.name}: {Game.FamilyTitle(g.FamilyOf(free != null ? free.id : -1))}");
                var emptyLot = g.house.lots.Find(l => !l.removed && l.kind == LotKind.Home && g.LotIsEmpty(l.id));
                log.WriteLine($"ДЕНЬГИ НОВОЙ СЕМЬИ: на участке 1 {g.NewFamilyMoney(1)}, на пустом {(emptyLot != null ? emptyLot.name + " " + g.NewFamilyMoney(emptyLot.id) : "нет пустого")}");
                g.SetLotMoney(1, 3333);
                var newFam = g.CreateFamily(1);
                log.WriteLine($"НОВАЯ СЕМЬЯ: {(newFam != null ? newFam.foxName : "нет")} на участке 1, денег {g.MoneyOf(1):0} (задано 3333)");
                g.SetLotMoney(1, null);
                g.ui.townLot = 1;
                yield return new WaitForSeconds(1.5f);
                yield return Shot("9b_town_after");
                // пути долины — по участкам: на пустом участке теперь живут → после перезагрузки тропы пересчитаны
                if (free != null)
                {
                    string tmp = System.IO.Path.Combine(dir, "valley_paths.json");
                    bool ok = SaveSystem.Save(g, tmp);
                    if (ok) yield return SaveSystem.LoadAsync(g, r => ok = r, tmp);
                    Expect("save.valley-reload", ok, $"Сохранение и загрузка долины после заселения участка «{free.name}».");
                    log.WriteLine($"ПУТИ ДОЛИНЫ: перезагрузка {(ok ? "да" : "нет")}, участок «{free.name}», троп {WorldGraph.Lanes.Count}");
                    g.EnterTown(); g.ui.townLot = free.id;
                    var lr = Town.Lots[free.id].rect;
                    g.cam.target = new Vector3(lr.center.x, Town.Height(lr.center.x, lr.center.y), lr.center.y); g.cam.dist = 45f; g.cam.pitch = 60f;
                    yield return new WaitForSeconds(2.5f);
                    yield return Shot("9e_valley_paths");
                }
                else Skip("save.valley-reload", "Нет свободного участка для заселения архивной семьи.");
            }
            // мечта всей жизни и кнопки этажей сбоку (в режиме жизни)
            {
                g.PlayFamily(House.PlayerLotId);
                g.SetMode(Mode.Live);
                g.ui.showViewTools = true;
                var me = g.Household.Find(x => x.stage >= LifeStage.Teen);
                if (me != null) { g.Select(me); yield return null; yield return null; g.ui.ThinkAboutSelf(5); }
                yield return new WaitForSeconds(1.5f);
                yield return Shot("98_dream");
            }
            // остров: вид сверху и зоны (земля и растения подгружаются вокруг камеры)
            yield return IslandTour();
            bool stylePartIndices = false;
            var indexFixture = new GameObject("Проверка порядка частей стиля");
            try
            {
                var style = indexFixture.AddComponent<Styleable>(); style.displayName = "Проверка";
                style.AddPart("Первая", StyleData.Make("Гладкий", "#FF0000"));
                style.AddPart("Вторая", StyleData.Make("Гладкий", "#00FF00"));
                // Сначала создаём часть 2, затем часть 1; вычитание удаляет часть 1 до захвата.
                var second = Shapes.Box(style, 1, style.transform, new Vector3(1, 0, 0), Vector3.one * 0.5f);
                var first = Shapes.Box(style, 0, style.transform, new Vector3(-1, 0, 0), Vector3.one * 0.5f);
                var cutter = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cutter.transform.SetParent(style.transform, false); cutter.transform.localPosition = new Vector3(-1, 0, 0);
                cutter.transform.localScale = Vector3.one;
                Voxelizer.BakedGrid captured = null;
                Voxelizer.GridCaptured = (owner, grid) => { if (owner == style) captured = grid; };
                try
                {
                    Voxelizer.BakeRenderers(style.transform,
                        new List<Renderer> { second.GetComponent<Renderer>(), first.GetComponent<Renderer>() }, 0.125f,
                        null, new List<Renderer> { cutter.GetComponent<Renderer>() });
                }
                finally { Voxelizer.GridCaptured = null; }
                stylePartIndices = captured != null && captured.cells.Length > 0 &&
                    captured.cells.All(cell => cell == 0 || cell == 2) && captured.cells.Contains((byte)2) &&
                    !captured.cells.Contains((byte)1);
            }
            finally { Destroy(indexFixture); }
            Expect("voxelizer.style-part-index-order", stylePartIndices,
                "Материалы примитивов записаны по индексам Styleable.parts; захват учитывает вычитание геометрии.");
            var bakedStyles = FindObjectsByType<Styleable>(FindObjectsSortMode.None)
                .Where(s => s != null && s.fromBakedEditable).ToArray();
            var editableProps = bakedStyles.Where(s => s.displayName == "Колодец" || s.displayName == "Зонтик" ||
                s.displayName == "Фонарь" || s.displayName == "Рыночный прилавок").ToArray();
            var wells = editableProps.Where(s => s.displayName == "Колодец").ToArray();
            var parasols = editableProps.Where(s => s.displayName == "Зонтик").ToArray();
            var streetLamps = editableProps.Where(s => s.displayName == "Фонарь").ToArray();
            // После заселения и пересчёта троп фонари на новых участках и дорогах исчезают.
            int expectedLamps = WorldFile.Data.sites.Sum(site => site.objs.Count(obj =>
                obj.k == WorldFile.BakedEditable && obj.displayName == "Фонарь")) +
                WorldFile.Data.valleyProps.Count(p => p.k == "StreetLamp" && Town.ResolvePropPosition(g.house, p, out _));
            var marketStalls = editableProps.Where(s => s.displayName == "Рыночный прилавок").ToArray();
            var windmills = bakedStyles.Where(s => s.displayName == "Мельница").ToArray();
            var tents = bakedStyles.Where(s => s.displayName == "Палатка" && s.GetComponent<PropRecipe>() == null).ToArray();
            Expect("baked.editable-prop-counts", wells.Length == 12 && parasols.Length == 3 &&
                streetLamps.Length == expectedLamps && marketStalls.Length == 7,
                $"Запечено редактируемых объектов: колодцев {wells.Length}/12, зонтиков {parasols.Length}/3, " +
                $"фонарей {streetLamps.Length}/{expectedLamps}, прилавков {marketStalls.Length}/7.");
            bool tentsReady = tents.Length == 4 && tents.All(t => t.parts.Count == 4 &&
                new[] { "Ткань", "Вход", "Коврик", "Колышки" }.Select((name, i) => t.parts[i].name == name &&
                    t.parts[i].renderers.Count > 0 && t.parts[i].renderers.All(r => r != null &&
                        r.GetComponent<StyleRef>()?.owner == t &&
                        ((r.GetComponent<MeshFilter>()?.sharedMesh?.triangles.Length ?? 0) > 0) ==
                            (r.GetComponent<MeshCollider>() != null))).All(v => v));
            var campfires = FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                .Where(r => r != null && r.gameObject.name == "Костёр").ToArray();
            bool tentPlacement = tentsReady && campfires.Length == 4 && tents.All(t =>
            {
                float nearest = campfires.Min(c => Vector2.Distance(new Vector2(t.transform.position.x, t.transform.position.z),
                    new Vector2(c.transform.position.x, c.transform.position.z)));
                return Mathf.Abs(nearest - 4f) < 0.03f;
            });
            Expect("baked.campsite-tent-geometry-position", tentPlacement,
                $"Все палатки ({tents.Length}/4) сохраняют четыре редактируемые части и стоят в 4 м от костров ({campfires.Length}/4).");
            var allMillSpinners = FindObjectsByType<Spinner>(FindObjectsSortMode.None)
                .Where(s => s != null && s.GetComponentInParent<Styleable>()?.displayName == "Мельница").ToArray();
            var millSpinners = allMillSpinners.Where(s => s.GetComponentInParent<Styleable>()?.fromBakedEditable == true).ToArray();
            var millRotations = millSpinners.Select(s => s.transform.localRotation).ToArray();
            var millAxisValid = millSpinners.Select(s => Mathf.Abs(s.speed - 25f) < 0.001f &&
                s.transform.parent != null &&
                (s.transform.localPosition - new Vector3(0, 6.5f, -2f)).sqrMagnitude < 0.0001f &&
                Mathf.Abs(s.transform.lossyScale.x - 1.35f) < 0.001f).ToArray();
            bool millAxes = windmills.Length == 4 && millSpinners.Length == 4 && millAxisValid.All(valid => valid);
            yield return new WaitForSeconds(1f);
            var millAngles = millSpinners.Select((s, i) => Quaternion.Angle(millRotations[i], s.transform.localRotation)).ToArray();
            bool millsRotate = millAxes && millAngles.All(angle => angle > 5f);
            string millAxisDetails = string.Join("; ", millSpinners.Select(s => s.transform.parent == null ? "нет оси" :
                $"ось {s.transform.localPosition}, scale {s.transform.lossyScale.x:0.000}, " +
                $"корень {s.transform.parent.name}, скорость {s.speed:0.0}"));
            Expect("baked.windmill-axis-and-rotation", millsRotate,
                $"Крылья вращаются ({millSpinners.Length}/4), оси: {millAxisDetails}; " +
                $"положение осей прошло: {string.Join(", ", millAxisValid)}; углы за 1 с: " +
                string.Join(", ", millAngles.Select(angle => angle.ToString("0.0"))) +
                $"; всего Spinner у мельниц: {allMillSpinners.Length}");
            var valleyBaked = WorldFile.Data.valleyProps.Where(p => WorldFile.IsBakedValleyKind(p.k)).ToArray();
            bool valleyIdentity = valleyBaked.Length == 103 && valleyBaked.All(p => p.baked?.k == WorldFile.BakedEditable) &&
                valleyBaked.Select(p => p.baked.id).Distinct().Count() == 103 &&
                valleyBaked.All(p => p.baked.partIds.Length == p.baked.styles.Length);
            Expect("baked.valley-shared-geometry-and-ids", valleyIdentity && Town.BakedValleyRecipeCalls == 0,
                $"Записи долины: {valleyBaked.Length}, вызовы перенесённых рецептов: {Town.BakedValleyRecipeCalls}.");
            bool shared = valleyBaked.Where(p => p.k == "StreetLamp").Select(p => p.baked.i[0]).Distinct().Count() == 1 &&
                valleyBaked.Where(p => p.k == "Parasol").Select(p => p.baked.i[0]).Distinct().Count() == 1;
            Expect("baked.valley-shared-grid", shared, "Одинаковые фонари и зонтики используют общую сетку.");
            var migratedCounts = new System.Collections.Generic.Dictionary<string, int> {
                { "Pole", 4 }, { "Bunting", 5 }, { "FoxStatue", 2 }, { "LilyPads", 1 }, { "FlowerArch", 5 },
                { "Mailbox", 5 }, { "Sign", 2 }, { "Awning", 2 }, { "Tent", 2 }
            };
            var valleyObjects = FindObjectsByType<PropRecipe>(FindObjectsSortMode.None)
                .Where(p => p.rec != null && migratedCounts.ContainsKey(p.rec.k)).ToArray();
            bool placements = migratedCounts.All(pair => valleyBaked.Count(p => p.k == pair.Key) == pair.Value);
            bool links = true, materials = true;
            foreach (var item in valleyObjects)
            {
                var rec = item.rec; var style = item.GetComponent<Styleable>();
                var expected = WorldFile.ValleyBakedTransform(rec);
                bool resolved = Town.ResolvePropPosition(g.house, rec, out var pos);
                var target = new Vector3(expected[0], expected[1], expected[2]) + pos - new Vector3(rec.x, rec.y, rec.z);
                placements &= resolved && (item.transform.position - target).sqrMagnitude < 0.0001f &&
                    Quaternion.Angle(item.transform.rotation, Quaternion.Euler(0, expected[3], 0)) < 0.05f;
                links &= style != null && style.fromBakedEditable && style.bakedId == rec.baked.id &&
                    Game.MatchesPropKey(item.transform, style.bakedId) &&
                    Game.MatchesPropKey(item.transform, Game.LegacyPropKey(item.transform)) &&
                    style.parts.Select(p => p.id).SequenceEqual(rec.baked.partIds);
            }
            foreach (var group in valleyObjects.GroupBy(p => p.rec.k))
            {
                var styles = group.Select(p => p.GetComponent<Styleable>()).ToArray();
                if (styles.Length < 2) continue;
                for (int i = 0; i < styles[0].parts.Count; i++)
                    materials &= styles.Select(s => s.parts[i].mat).Distinct().Count() == styles.Length;
            }
            bool variants = valleyBaked.Where(p => p.k == "Bunting").Select(p => p.baked.i[0]).Distinct().Count() == 5 &&
                valleyBaked.Where(p => p.k == "FoxStatue").Select(p => p.baked.i[0]).Distinct().Count() == 2 &&
                valleyBaked.Where(p => p.k == "Sign").Select(p => p.baked.i[0]).Distinct().Count() == 2;
            Expect("baked.valley-variants-and-placement", placements && variants &&
                valleyObjects.Length == valleyBaked.Count(p => migratedCounts.ContainsKey(p.k) && Town.ResolvePropPosition(g.house, p, out _)),
                $"Проверены варианты, концы гирлянд и положения {valleyObjects.Length} украшений.");
            Expect("baked.valley-editor-links-and-materials", links && materials,
                "Связи редактора, прежние ключи и отдельные материалы сохранены.");
            Expect("baked.valley-excluded-recipes", WorldFile.Data.valleyProps.Where(p =>
                p.k == "ClockTower" || p.k == "AncientTree" || p.k == "Windmill" || p.k == "Dome")
                .All(p => p.baked == null || string.IsNullOrEmpty(p.baked.k)),
                "Часовая башня, древнее дерево, мельница и купол остаются на прежних рецептах.");
            var lampMeshes = streetLamps.Select(t => t.parts[0].renderers[0].GetComponent<MeshFilter>().sharedMesh).Distinct().Count();
            bool separateMaterials = streetLamps.Select(t => t.parts[0].mat).Distinct().Count() == streetLamps.Length;
            Expect("baked.valley-shared-mesh-independent-material", lampMeshes == 1 && separateMaterials,
                $"Общих мешей фонарей: {lampMeshes}, отдельных материалов: {streetLamps.Select(t => t.parts[0].mat).Distinct().Count()}.");
            bool savedStyles = false, oldKeys = false, lotEdits = false;
            var valleyLamps = streetLamps.Where(t => t.bakedId != null && t.bakedId.StartsWith("map/valley/")).ToArray();
            if (valleyLamps.Length >= 2 && wells.Length > 0)
            {
                var one = valleyLamps[0]; var two = valleyLamps[1];
                var beforeOne = one.Get(0).Clone(); var beforeTwo = two.Get(0).Clone();
                var changed = beforeOne.Clone(); changed.c1 = new Color(0.11f, 0.32f, 0.71f, 1);
                bool notify = Styleable.notify; Styleable.notify = false;
                try
                {
                    SaveSystem.ApplySurfaceStyles(new System.Collections.Generic.List<Styleable> { one, two },
                        new System.Collections.Generic.List<SaveSurface> {
                            new SaveSurface { name = "Фонарь", styles = new System.Collections.Generic.List<StyleData> { changed } }
                        });
                    bool legacy = one.Get(0).c1 == changed.c1 && two.Get(0).c1 == beforeTwo.c1;
                    one.SetStyle(0, beforeOne);
                    SaveSystem.ApplySurfaceStyles(new System.Collections.Generic.List<Styleable> { two, one },
                        new System.Collections.Generic.List<SaveSurface> {
                            new SaveSurface { name = "Прежнее имя", id = one.bakedId,
                                partIds = new[] { one.parts[0].id },
                                styles = new System.Collections.Generic.List<StyleData> { changed } }
                        });
                    savedStyles = legacy && one.Get(0).c1 == changed.c1 && two.Get(0).c1 == beforeTwo.c1;
                    var pr = one.GetComponent<PropRecipe>();
                    oldKeys = pr != null && Game.MatchesPropKey(one.transform, one.bakedId) &&
                        Game.MatchesPropKey(one.transform, Game.LegacyPropKey(one.transform));
                }
                finally { one.SetStyle(0, beforeOne); Styleable.notify = notify; }
                var wellRec = wells.Select(w => w.GetComponent<PropRecipe>()).FirstOrDefault(p => p != null && p.rec.lot >= 0);
                if (wellRec != null)
                {
                    var r = wellRec.rec; int lot = r.lot;
                    var probe = new WorldFile.VPropRec { x = r.x, y = r.y, z = r.z, lot = lot, lk = r.lk, le = r.le - 1f };
                    bool removed = Town.Lots[lot].removed;
                    try
                    {
                        bool moved = Town.ResolvePropPosition(g.house, probe, out var p) &&
                            Mathf.Abs(p.y - (r.y + Town.LotElev(lot) - r.le + 1f)) < 0.001f;
                        Town.Lots[lot].removed = true;
                        lotEdits = moved && !Town.ResolvePropPosition(g.house, probe, out _);
                    }
                    finally { Town.Lots[lot].removed = removed; }
                }
            }
            Expect("baked.valley-save-compatibility", savedStyles && oldKeys,
                "Старые стили и ключи удаления распознаются, новые стили сопоставляются по идентификаторам.");
            Expect("baked.valley-lot-edits", lotEdits,
                "Украшение следует за высотой участка и исчезает при его удалении.");
            Expect("baked.editable-props-no-recipes-stayed", Landmarks.EditableMapRecipeCalls == editableMapRecipeCallsAfterLoad,
                $"После загрузки не запускались рецепты перенесённых объектов ({Landmarks.EditableMapRecipeCalls} вызовов).");
            Expect("baked.static-landmarks-no-recipes-stayed", Landmarks.StaticMapRecipePlaybackCalls == staticMapRecipeCallsAfterLoad,
                $"После загрузки не запускались генераторы статических Landmarks ({Landmarks.StaticMapRecipePlaybackCalls} вызовов).");
            bool isolatedStyle = true;
            foreach (var group in new[] { wells, streetLamps, marketStalls })
            {
                if (group.Length < 2 || group[0].parts.Count == 0 || group[1].parts.Count == 0) { isolatedStyle = false; break; }
                var otherStyle = group[1].Get(0).Clone();
                var material = group[1].parts[0].mat;
                var firstStyle = group[0].Get(0).Clone();
                Styleable.notify = false;
                var changed = firstStyle.Clone(); changed.c1 = new Color(0.13f, 0.47f, 0.79f, 1f);
                group[0].SetStyle(0, changed);
                isolatedStyle &= group[1].parts[0].mat == material && group[1].Get(0).c1 == otherStyle.c1 &&
                    group[1].Get(0).pattern == otherStyle.pattern && group[1].Get(0).scale == otherStyle.scale;
                group[0].SetStyle(0, firstStyle);
            }
            bool millStyleIsolation = windmills.Length == 4 && windmills.All(m => m.parts.Count == 5 &&
                m.parts[3].name == "Крылья" && Enumerable.Range(0, 5).All(i => m.parts[i].renderers.Count > 0 &&
                    m.parts[i].renderers.All(r => r != null && r.sharedMaterial == m.parts[i].mat))) &&
                Enumerable.Range(0, 5).All(i => windmills.Select(m => m.parts[i].mat).Distinct().Count() == 4);
            if (millStyleIsolation)
            {
                var original = windmills[0].Get(3).Clone();
                var other = windmills[1].Get(3).Clone();
                var changed = original.Clone(); changed.c1 = new Color(0.83f, 0.22f, 0.56f, 1f);
                windmills[0].SetStyle(3, changed);
                millStyleIsolation = windmills[0].parts[3].renderers.All(r => r.sharedMaterial == windmills[0].parts[3].mat) &&
                    windmills[1].Get(3).c1 == other.c1 && windmills[1].parts[3].mat != windmills[0].parts[3].mat;
                windmills[0].SetStyle(3, original);
            }
            Expect("baked.windmill-wing-style-isolation", millStyleIsolation,
                "Корпус и крылья мельницы используют общие материалы её частей, а перекраска крыльев не затрагивает другие мельницы.");
            Styleable.notify = true;
            Expect("baked.editable-prop-style-isolation", isolatedStyle,
                "Перекраска одного колодца, фонаря или прилавка не меняет материал и стиль другого экземпляра.");
            int raySelectedParts = 0, nonEmptyParts = 0, emptyParts = 0;
            bool partRenderersValid = true, lampFlowersEmpty = streetLamps.Length == expectedLamps;
            foreach (var editable in editableProps)
                for (int partIndex = 0; partIndex < editable.parts.Count; partIndex++)
                {
                    var part = editable.parts[partIndex];
                    partRenderersValid &= part.renderers.Count == 1 && part.renderers[0] != null &&
                        part.renderers[0].sharedMaterial == part.mat;
                    if (part.renderers.Count != 1 || part.renderers[0] == null) continue;
                    var renderer = part.renderers[0]; var filter = renderer.GetComponent<MeshFilter>();
                    var mesh = filter != null ? filter.sharedMesh : null;
                    var collider = renderer.GetComponent<MeshCollider>(); var styleRef = renderer.GetComponent<StyleRef>();
                    partRenderersValid &= styleRef != null && styleRef.owner == editable && styleRef.part == partIndex;
                    bool hasGeometry = mesh != null && mesh.GetTriangles(0).Length > 0;
                    if (!hasGeometry)
                    {
                        emptyParts++;
                        partRenderersValid &= collider == null;
                        if (editable.displayName == "Фонарь" && partIndex == 2)
                            lampFlowersEmpty &= renderer != null && collider == null && part.renderers.Count == 1;
                        continue;
                    }
                    nonEmptyParts++;
                    if (collider == null || styleRef == null) continue;
                    var triangles = mesh.GetTriangles(0); var vertices = mesh.vertices;
                    bool selectedPart = false;
                    for (int triangle = 0; triangle + 2 < triangles.Length && !selectedPart; triangle += 3)
                    {
                        var a = vertices[triangles[triangle]]; var b = vertices[triangles[triangle + 1]];
                        var c = vertices[triangles[triangle + 2]];
                        var normal = Vector3.Cross(b - a, c - a).normalized;
                        if (normal.sqrMagnitude < 0.5f) continue;
                        var trianglePoint = collider.transform.TransformPoint((a + b + c) / 3f);
                        normal = collider.transform.TransformDirection(normal).normalized;
                        float reach = collider.bounds.extents.magnitude + 0.5f;
                        foreach (var direction in new[] { normal, -normal })
                        {
                            var ray = new Ray(trianglePoint + direction * reach, -direction);
                            if (collider.Raycast(ray, out var hit, reach * 2f) && hit.collider == collider &&
                                styleRef.owner == editable && styleRef.part == partIndex)
                            { selectedPart = true; break; }
                        }
                    }
                    if (selectedPart) raySelectedParts++;
                }
            Expect("baked.editable-prop-ray-selection", partRenderersValid && raySelectedParts == nonEmptyParts &&
                lampFlowersEmpty && emptyParts >= streetLamps.Length,
                $"Луч выбирает StyleRef каждой геометрической части ({raySelectedParts}/{nonEmptyParts}); " +
                $"пустых частей {emptyParts}, у фонарей «Цветы» остаются без сетки и коллайдера.");
            var floatingIslets = FindObjectsByType<Landmarks.Bob>(FindObjectsSortMode.None)
                .Where(b => b != null && b.gameObject.name == "Летающий остров" && b.GetComponentInChildren<MeshRenderer>() != null)
                .ToArray();
            int testedWaterfalls = 0;
            int movingWaterfalls = 0;
            foreach (var testedIslet in floatingIslets)
            {
                var waterfall = testedIslet.transform.Find("водопад");
                if (waterfall == null) continue;
                testedWaterfalls++;
                Vector3 islandBefore = testedIslet.transform.position, localBefore = waterfall.localPosition;
                Quaternion rotationBefore = waterfall.localRotation;
                yield return new WaitForSeconds(1.5f);
                Vector3 islandDelta = testedIslet.transform.position - islandBefore;
                bool waterfallMoves = waterfall.parent == testedIslet.transform && islandDelta.sqrMagnitude > 0.000001f &&
                    Vector3.Distance(localBefore, waterfall.localPosition) < 0.00001f &&
                    Quaternion.Angle(rotationBefore, waterfall.localRotation) < 0.001f;
                if (waterfallMoves) movingWaterfalls++;
            }
            Expect("baked.sky-islet-waterfall-motion", testedWaterfalls == floatingIslets.Length && movingWaterfalls == testedWaterfalls,
                $"Проверены водопады всех летающих островов: движутся {movingWaterfalls} из {testedWaterfalls}, островов с Bob {floatingIslets.Length}.");
            var marks = BridgeMark.All.FindAll(m => m != null && m.Live && m.length > 0 && m.width > 0);
            bool bridgeWalkable = marks.Count > 0;
            foreach (var mark in marks)
            {
                for (int along = -4; along <= 4 && bridgeWalkable; along++)
                    for (int across = -2; across <= 2 && bridgeWalkable; across++)
                    {
                        float z = mark.length * 0.45f * along / 4f;
                        float x = Mathf.Max(0f, mark.width * 0.5f - 0.35f) * across / 2f;
                        var p = mark.transform.TransformPoint(new Vector3(x, 0, z));
                        float deck = Town.BridgeDeck(p.x, p.z);
                        bridgeWalkable = mark.Covers(p.x, p.z, 0.2f) && Town.OnBridge(p.x, p.z) &&
                            float.IsFinite(deck) && Mathf.Abs(deck - (mark.transform.position.y + 0.11f)) < 0.01f;
                    }
            }
            Expect("baked.bridge-walkability", marks.Count > 0 && bridgeWalkable,
                $"Проверены все восстановленные мосты ({marks.Count}): покрытие настила, проход и высота земли по 45 точкам каждого.");
            var turn = FindObjectsByType<Landmarks.Turn>(FindObjectsSortMode.None)
                .FirstOrDefault(t => t.speed == 36f);
            var point = turn != null ? turn.GetComponent<Light>() : null;
            var spot = turn != null ? turn.GetComponentsInChildren<Light>().FirstOrDefault(l => l.type == LightType.Spot) : null;
            Vector3 beamDirection = spot != null ? spot.transform.forward : Vector3.zero;
            yield return new WaitForSeconds(0.6f);
            bool beamRotated = spot != null && Vector3.Angle(beamDirection, spot.transform.forward) > 0.5f;
            bool lighthouseOk = turn != null && point != null && spot != null && spot != point &&
                turn.transform == point.transform && spot.transform.parent == turn.transform && point.type == LightType.Point &&
                Mathf.Abs(point.range - 30f) < 0.01f && Mathf.Abs(point.intensity - 3f * Props.LightK) < 0.01f &&
                spot.type == LightType.Spot && Mathf.Abs(spot.range - 160f) < 0.01f &&
                Mathf.Abs(spot.spotAngle - 14f) < 0.01f && Mathf.Abs(spot.intensity - 30f * Props.LightK) < 0.01f &&
                Mathf.Abs(Quaternion.Angle(spot.transform.localRotation, Quaternion.Euler(4f, 0, 0))) < 0.1f &&
                beamRotated &&
                Props.LampLights.Contains(point) && Props.LampLights.Contains(spot);
            Expect("baked.lighthouse-components", lighthouseOk,
                lighthouseOk ? "Фонарь и прожектор восстановлены; за 0,6 с фактическое направление луча изменилось." : "Не восстановлена иерархия, вращение или параметры маяка.");
            bool crystalLight = Props.LampLights.Exists(l => l != null && l.type == LightType.Point &&
                Mathf.Abs(l.range - 10f) < 0.01f && Mathf.Abs(l.intensity - 1.4f * Props.LightK) < 0.01f);
            Expect("baked.crystal-light", crystalLight, "Точечное освещение кристаллов зарегистрировано в Props.LampLights.");
            // времена года и свет: весна, лето, осень, зима; закат, туман, снегопад
            {
                float m0 = g.minutes;
                var w = g.weather;
                bool lk = w.locked;
                w.locked = true;
                int sp0 = g.speedIndex;
                g.SetSpeed(0);
                g.ui.infoOpen = false; g.cam.target = new Vector3(4f, 0, -14f); g.cam.yaw = 10f; g.cam.pitch = 48f; g.cam.dist = 40f;
                string[] sn = { "spring", "summer", "autumn", "winter" };
                for (int s = 0; s < 4; s++)
                {
                    g.minutes = (s * 7 + 3) * 1440f + 13 * 60f;
                    w.Set(WeatherKind.Clear); w.Snap();
                    yield return new WaitForSeconds(1.2f);
                    log.WriteLine($"СЕЗОН: {g.SeasonName}, день {g.Day}, снег {g.SnowCover:0.00}, погода {w.Label}");
                    yield return Shot("50_season_" + s + "_" + sn[s]);
                }
                w.Set(WeatherKind.Rain); w.Snap();
                yield return new WaitForSeconds(2.5f);
                log.WriteLine($"СНЕГОПАД: {w.Label}, идёт снег {w.Snowing}");
                yield return Shot("51_snowfall");
                g.minutes = (1 * 7 + 3) * 1440f + 19.6f * 60f;
                w.Set(WeatherKind.Clear); w.Snap();
                yield return new WaitForSeconds(1.2f);
                yield return Shot("52_golden_hour");
                g.minutes = (1 * 7 + 3) * 1440f + 7.5f * 60f;
                w.Set(WeatherKind.Fog); w.Snap();
                yield return new WaitForSeconds(1.2f);
                yield return Shot("53_fog_morning");
                g.minutes = (2 * 7 + 3) * 1440f + 15f * 60f;
                w.Set(WeatherKind.Rain); w.Snap();
                yield return new WaitForSeconds(1.5f);
                yield return Shot("54_rain_autumn");
                g.minutes = m0;
                w.Set(WeatherKind.Clear); w.Snap();
                w.locked = lk;
                g.SetSpeed(sp0);
            }
            // главное меню: семья из сохранения у костра и у ручья
            {
                g.PlayFamily(House.PlayerLotId);
                g.SaveGame();
                log.WriteLine($"МЕНЮ: в сохранении семья из {SaveSystem.LastFamily().Count}");
                g.ui.screen = GameUI.MenuScreen.Title;
                for (int k = 0; k < 2; k++)
                {
                    g.SetupTitleScene(k);
                    yield return new WaitForSeconds(3f);
                    yield return Shot("99_title_" + g.titlePlace);
                }
            }
            // Изменение одного дома сохраняет геометрию карты на остальных участках.
            {
                var edited = JsonUtility.FromJson<SaveGame>(WorldFile.TownJson);
                var edge = edited.edges.Find(e => e.kind == (int)EdgeKind.Window);
                if (edge != null)
                {
                    edge.kind = (int)EdgeKind.Wall;
                    var selectedLots = TownScene.SelectMappedLots(edited);
                    int retained = selectedLots == null ? 0 : System.Array.FindAll(selectedLots, x => x).Length;
                    int lotId = TownScene.SourceEdgeOwner(edge.x, edge.z, edge.v);
                    var lot = lotId >= 0 ? edited.lots[lotId] : null;
                    int item = lot == null ? -1 : edited.furniture.FindIndex(f =>
                        f.x >= lot.x && f.z >= lot.z && f.x < lot.x + lot.w && f.z < lot.z + lot.h);
                    var binding = item >= 0 ? WorldFile.TownData.furniture[item] : null;
                    Vector3 original = binding != null ? binding.position : Vector3.zero;
                    Vector3 shifted = original + Vector3.up * 0.375f;
                    if (binding != null) binding.position = shifted;
                    bool loaded = false;
                    yield return SaveSystem.LoadAsync(g, ok => loaded = ok, json: JsonUtility.ToJson(edited));
                    bool keptHeight = loaded && binding != null && item < g.furniture.Count &&
                        Vector3.Distance(g.furniture[item].transform.position, shifted) < 0.001f;
                    if (binding != null) binding.position = original;
                    Expect("baked.town-edited-support", keptHeight, "Смещение мебели сохраняется после правки стены.");
                    Expect("baked.town-partial-edit", loaded && retained > 0 && retained < edited.lots.Count &&
                        g.townRestorer != null && g.townRestorer.GeneratedDuringRestore > 0 &&
                        g.townRestorer.RestoredFurniture == edited.furniture.Count &&
                        g.house.GetEdge(edge.level, edge.x, edge.z, edge.v) == EdgeKind.Wall,
                        $"После правки стены сохранена геометрия карты на {retained} участках.");
                }
                else Expect("baked.town-partial-edit", false, "В исходном городе не найдено окно.");
            }
            {
                var outside = JsonUtility.FromJson<SaveGame>(WorldFile.TownJson);
                int item = outside.furniture.FindIndex(f => f.id == "bench" && f.level == 0);
                var def = item >= 0 ? Catalog.Get(outside.furniture[item].id) : null;
                var cell = new Vector2Int();
                bool found = false;
                if (def != null)
                    for (int x = Town.VMinX; x < Town.VMinX + Town.VW && !found; x += 2)
                        for (int z = Town.VMinZ; z < Town.VMinZ + Town.VH && !found; z += 2)
                        {
                            var candidate = new Vector2Int(x, z);
                            if (g.house.LotAt(candidate) == null && g.CanPlace(def, candidate, outside.furniture[item].rot, null, allowOutsideLot: true))
                            { cell = candidate; found = true; }
                        }
                bool restored = false;
                if (found)
                {
                    var src = WorldFile.TownSource.furniture[item];
                    var saved = outside.furniture[item];
                    var binding = WorldFile.TownData.furniture[item];
                    int oldX = src.x, oldZ = src.z;
                    Vector3 oldPosition = binding.position;
                    src.x = saved.x = cell.x; src.z = saved.z = cell.y;
                    var size = Furniture.Size(def, saved.rot);
                    Vector3 position = new Vector3(cell.x + size.x / 2f, g.house.FurnitureY(def, cell, saved.rot, 0) + 0.375f, cell.y + size.y / 2f);
                    binding.position = position;
                    bool loaded = false;
                    yield return SaveSystem.LoadAsync(g, ok => loaded = ok, json: JsonUtility.ToJson(outside));
                    restored = loaded && item < g.furniture.Count && g.furniture[item].lot < 0 &&
                        Vector3.Distance(g.furniture[item].transform.position, position) < 0.001f;
                    src.x = oldX; src.z = oldZ; binding.position = oldPosition;
                }
                Expect("baked.town-outside-save", restored, "Предмет за пределами участков сохраняет положение при загрузке.");
            }
            {
                var legacy = JsonUtility.FromJson<SaveGame>(WorldFile.TownJson);
                legacy.version = 9;
                legacy.camera = null;
                bool loaded = false;
                yield return SaveSystem.LoadAsync(g, ok => loaded = ok, json: JsonUtility.ToJson(legacy));
                Expect("save.legacy-layout", loaded && g.house.PlayerLot.id == 0 &&
                    g.furniture.Count > 0 && g.foxes.Count > 0,
                    "Сохранение прежней версии с одним домашним участком загружается.");
            }
            g.started = false; // чтобы выход не перезаписал тестовый файл
            foreach (var e in g.log) log.WriteLine($"LOG {e.time} {e.text}");
            FinishReport(true, "finished");
        }

        static bool HasVisibleFrame(string path)
        {
            if (!File.Exists(path)) return false;
            var texture = new Texture2D(2, 2);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(path))) return false;
                var pixels = texture.GetPixels32();
                var first = pixels[0];
                foreach (var pixel in pixels)
                    if (pixel.r != first.r || pixel.g != first.g || pixel.b != first.b) return true;
                return false;
            }
            finally { Destroy(texture); }
        }
    }
}

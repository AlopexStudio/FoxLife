using System;
using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Постройки как данные карты. Каждая сборка (<c>House</c>, <c>Windmill</c>, <c>Bridge</c>…) начинается с <see cref="Rec"/>:
    /// при запекании карты (<c>-worldbake</c>) вызов не строит, а записывает вид и параметры в <see cref="WorldFile.ObjRec"/>;
    /// в игре <see cref="Play"/> восстанавливает запечённые постройки из готовых вокселей.
    /// Новая сборка: первая строка — <c>if (Rec("Имя", параметры…)) return;</c> и ветка в <see cref="Play"/>.
    /// Параметры: float, int, bool, перечисления, Vector2/3, Color, Vector3[], линия трамвая и станция (номерами).
    /// </summary>
    public partial class Landmarks
    {
        static List<WorldFile.ObjRec> recTo;
        internal static int EditableMapRecipeCalls;
        internal static int StaticMapRecipePlaybackCalls;

        static bool Rec(string kind, params object[] a)
        {
            if (recTo == null) return false;
            var f = new List<float>(); var n = new List<int>();
            foreach (var o in a)
                switch (o)
                {
                    case float v: f.Add(v); break;
                    case int v: n.Add(v); break;
                    case bool v: n.Add(v ? 1 : 0); break;
                    case HouseKind v: n.Add((int)v); break;
                    case Vector2 v: f.Add(v.x); f.Add(v.y); break;
                    case Vector3 v: f.Add(v.x); f.Add(v.y); f.Add(v.z); break;
                    case Color v: f.Add(v.r); f.Add(v.g); f.Add(v.b); f.Add(v.a); break;
                    case string v: n.Add(Strings(v)); break;
                    case Vector3[] v: n.Add(v.Length); foreach (var q in v) { f.Add(q.x); f.Add(q.y); f.Add(q.z); } break;
                    case WorldGraph.TramLine v: n.Add(WorldGraph.Trams.IndexOf(v)); break;
                    case WorldGraph.Station v:
                    {
                        int li = -1, si = -1;
                        for (int t = 0; t < WorldGraph.Trams.Count && li < 0; t++) { si = WorldGraph.Trams[t].stations.IndexOf(v); if (si >= 0) li = t; }
                        n.Add(li); n.Add(si); break;
                    }
                    default: Debug.LogWarning($"FoxLife: запись постройки {kind}: тип {o?.GetType().Name} не поддержан"); break;
                }
            recTo.Add(new WorldFile.ObjRec { k = kind, f = f.ToArray(), i = n.ToArray() });
            return true;
        }

        // строки (цвета зонтиков) — в общий список карты
        static readonly List<string> recStrings = new List<string>();
        static int Strings(string s) { int i = recStrings.IndexOf(s); if (i < 0) { recStrings.Add(s); i = recStrings.Count - 1; } return i; }

        /// <summary>Записи всех сборок места плана (для запекания карты).</summary>
        static List<WorldFile.ObjRec> Record(Site s, Landmarks l)
        {
            var list = new List<WorldFile.ObjRec>();
            if (s.build == null) return list;
            recTo = list;
            try { s.build(l); }
            finally { recTo = null; }
            return list;
        }

        sealed class Reader
        {
            readonly WorldFile.ObjRec o; int fi, ii;
            readonly IList<WorldGraph.TramLine> tramLines;
            public Reader(WorldFile.ObjRec o, IList<WorldGraph.TramLine> tramLines = null) { this.o = o; this.tramLines = tramLines; }
            public float F() => o.f[fi++];
            public int I() => o.i[ii++];
            public bool B() => o.i[ii++] != 0;
            public Vector2 V2() => new Vector2(F(), F());
            public Vector3 V3() => new Vector3(F(), F(), F());
            public Color C() => new Color(F(), F(), F(), F());
            public Vector3[] VA() { var a = new Vector3[I()]; for (int k = 0; k < a.Length; k++) a[k] = V3(); return a; }
            public WorldGraph.TramLine Line() => (tramLines ?? WorldGraph.Trams)[I()];
            public WorldGraph.Station Station() { var t = (tramLines ?? WorldGraph.Trams)[I()]; return t.stations[I()]; }
        }

        /// <summary>Собрать постройку по записи карты.</summary>
        public void Play(WorldFile.ObjRec o, IList<string> strings)
        {
            if (o.k == WorldFile.BakedHouse || o.k == WorldFile.BakedModel || o.k == WorldFile.BakedRail ||
                o.k == WorldFile.BakedEditable || o.k == WorldFile.BakedComposite)
            {
                if (o.k == WorldFile.BakedRail) { PlayBakedRail(o, strings); return; }
                if (o.k == WorldFile.BakedEditable) { PlayBakedEditable(o, strings); return; }
                if (o.k == WorldFile.BakedComposite) { PlayBakedComposite(o, strings); return; }
                PlayBaked(o, strings);
                return;
            }
            if (WorldFile.IsStaticRecipe(o.k))
            {
                if (WorldFile.Loaded) StaticMapRecipePlaybackCalls++;
                WorldFile.RequireBake(); // след построек при запекании карты
            }
            PlayRecipe(o, strings);
        }

        void PlayRecipe(WorldFile.ObjRec o, IList<string> strings)
        {
            var source = o.k == "Ship" || o.k == "ShipBob" || o.k == "ShipDrift" || o.k == "Balloon" ||
                o.k == "BalloonShuttleOn" || o.k == "TramCarOn" ? WorldSource.DynamicEntities : WorldSource.Landmarks;
            BenchProbe.Hit(source, WorldStep.Generate);
            BenchProbe.Hit(source, WorldStep.Represent);
            var r = new Reader(o, captureTrams);
            switch (o.k)
            {
                case "House": House(r.V2(), r.F(), r.I(), (HouseKind)r.I(), r.I()); break; // только -worldbake, для следа
                case "ClockTower": ClockTower(r.V2(), r.F()); break;
                case "DomeHall": DomeHall(r.V2(), r.F()); break;
                case "Fountain": Fountain(r.V2()); break;
                case "Bridge": Bridge(r.V2(), r.F(), r.F(), r.F(), r.I()); break;
                case "Pier": Pier(r.V2(), r.V2(), r.F(), r.F(), r.B()); break;
                case "Boardwalk": Boardwalk(r.V2(), r.V2(), r.F(), r.F()); break;
                case "Lighthouse": Lighthouse(r.V2()); break;
                case "Barn": Barn(r.V2(), r.F()); break;
                case "HayBales": HayBales(r.V2(), r.I()); break;
                case "Windmill": Windmill(r.V2(), r.F()); break;
                case "GiantBlossom": GiantBlossom(r.V2(), r.I()); break;
                case "Gazebo": Gazebo(r.V2(), r.C()); break;
                case "HotSpring": HotSpring(r.V2(), r.I()); break;
                case "Observatory": Observatory(r.V2()); break;
                case "Ruins": Ruins(r.V2(), r.I()); break;
                case "TreeHouse": TreeHouse(r.V2(), r.I(), out _); break;
                case "RopeBridge": RopeBridge(r.V3(), r.V3()); break;
                case "GorgeBridge": GorgeBridge(r.V2(), r.V2(), r.I()); break;
                case "Funicular": Funicular(r.V2(), r.V2(), r.I()); break;
                case "MushroomHouse": MushroomHouse(r.V2(), r.I(), r.F()); break;
                case "Burrow": Burrow(r.V2(), r.F(), r.I()); break;
                case "CaveArch": CaveArch(r.V2(), r.F(), r.C(), r.B(), r.I()); break;
                case "Crystals": Crystals(r.V2(), r.I(), r.F()); break;
                case "SkyIslet": SkyIslet(r.V3(), r.F(), r.I(), r.B()); break;
                case "Balloon": Balloon(r.V3(), r.I()); break;
                case "Ship": Ship(r.V3(), r.F(), r.I(), r.B()); break;
                case "Garden": Garden(r.V2(), r.F(), r.I()); break;
                case "Beehives": Beehives(r.V2(), r.I()); break;
                case "WoodPile": WoodPile(r.V2(), r.F(), r.I()); break;
                case "StoneCircle": StoneCircle(r.V2(), r.I()); break;
                case "Campsite": Campsite(r.V2(), r.I()); break;
                case "Chapel": Chapel(r.V2(), r.F()); break;
                case "WizardTower": WizardTower(r.V2()); break;
                case "Signpost": Signpost(r.V2(), r.F(), r.I()); break;
                case "Rails": Rails(r.Line(), r.I(), r.I()); break;
                case "RailLoop": RailLoop(r.Line(), r.I()); break;
                case "ValleyStop": ValleyStop(r.Station(), r.V2(), r.C()); break;
                case "Stairs": Stairs(r.VA()); break;
                case "TramStop": TramStop(r.Station(), r.V2(), r.C()); break;
                case "TramCarOn": TramCarOn(r.Line(), r.I(), r.F()); break;
                case "Spring": Spring(r.V2(), r.I(), r.V2(), r.F()); break;
                case "BalloonTower": BalloonTower(r.V2(), r.B()); break;
                case "PMarketStall": PMarketStall(r.V3(), r.F(), r.I()); break;
                case "PStreetLamp": PStreetLamp(r.V3(), r.F()); break;
                case "PParasol": PParasol(r.V3(), (strings ?? recStrings)[r.I()]); break;
                case "PWell": PWell(r.V3(), r.F()); break;
                case "PFoxStatue": PFoxStatue(r.V3(), r.F(), r.B()); break;
                case "ShipBob": ShipBob(r.V3(), r.F(), r.I(), r.B(), r.F(), r.F(), r.F()); break;
                case "ShipDrift": ShipDrift(r.V2(), r.F(), r.F(), r.I(), r.B()); break;
                case "BalloonShuttleOn": BalloonShuttleOn(r.VA(), r.I(), r.F()); break;
                default: Debug.LogWarning("FoxLife: неизвестная постройка в карте: " + o.k); break;
            }
        }

        Func<float, float, float> captureHeight;
        Action<Vox, string, Vector3, float, bool> captureMesh;
        Action<List<Vector3>, List<Vector3>, List<Color32>, List<int>> capturePolygonMesh;
        Action<string, int, int, Vector3, Quaternion, float[], int> captureComponent;
        Action<Transform, float> captureSpinner;
        int capturePartCount;
        int captureComponentPartOverride = -1;
        Vector3 captureLastPosition;
        IList<WorldGraph.TramLine> captureTrams;

        float ModelHeight(Vector2 p) => captureHeight == null ? G(p) : captureHeight(p.x, p.y);

        internal void CaptureStaticModel(WorldFile.ObjRec recipe, Func<float, float, float> height,
            Action<Vox, string, Vector3, float, bool> mesh, Action<string, int, int, Vector3, Quaternion, float[], int> component,
            IList<WorldGraph.TramLine> tramLines = null,
            Action<List<Vector3>, List<Vector3>, List<Color32>, List<int>> polygonMesh = null,
            Action<Styleable, Voxelizer.BakedGrid> editableGrid = null, IList<string> recipeStrings = null,
            Action<Styleable, Voxelizer.BakedGrid, Transform> compositeGrid = null,
            Action<Transform, float> spinner = null, Action play = null)
        {
            if ((play == null ? !WorldFile.IsStaticRecipe(recipe.k) && recipe.k != "Rails" && recipe.k != "RailLoop"
                : !WorldFile.IsBakedValleyKind(recipe.k)) || captureMesh != null || recTo != null)
                throw new InvalidOperationException($"Нельзя снять геометрию рецепта «{recipe.k}».");
            captureHeight = height;
            captureMesh = mesh;
            captureComponent = component;
            capturePolygonMesh = polygonMesh;
            Voxelizer.GridCaptured = editableGrid;
            Voxelizer.GridSpaceCaptured = compositeGrid;
            captureSpinner = spinner;
            capturePartCount = 0;
            capturedDescriptorCount = 0;
            captureTrams = tramLines;
            try { if (play != null) play(); else PlayRecipe(recipe, recipeStrings); }
            finally { captureMesh = null; capturePolygonMesh = null; captureComponent = null; captureSpinner = null;
                captureHeight = null; captureTrams = null; Voxelizer.GridCaptured = null; Voxelizer.GridSpaceCaptured = null; }
        }

        bool CapturePolygonMesh(List<Vector3> vertices, List<Vector3> normals, List<Color32> colors, List<int> triangles)
        {
            if (capturePolygonMesh == null) return false;
            capturePolygonMesh(vertices, normals, colors, triangles);
            return true;
        }

        int restoredParts, peakPartArrayBytes;
        long decodeTicks, meshTicks, decodeArrayBytes;

        void PlayBakedEditable(WorldFile.ObjRec obj, IList<string> strings)
        {
            BenchProbe.Hit(WorldSource.Landmarks, WorldStep.Represent);
            RestoreEditable(obj, strings, root, Vector3.zero);
            restoredParts++;
        }

        // Один способ восстановления для построек острова и украшений долины.
        internal static Styleable RestoreEditable(WorldFile.ObjRec obj, IList<string> strings, Transform parent, Vector3 offset)
        {
            var go = new GameObject(obj.displayName); go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(obj.f[0], obj.f[1], obj.f[2]) + offset;
            go.transform.rotation = Quaternion.Euler(0, obj.f[3], 0);
            var style = go.AddComponent<Styleable>(); style.displayName = obj.displayName;
            style.kind = SurfaceKind.Outdoor; style.fromBakedEditable = true; style.bakedId = obj.id;
            for (int i = 0; i < obj.styles.Length; i++)
            {
                int k = i * 10; var d = new StyleData { pattern = obj.patterns[i],
                    c1 = new Color(obj.styleData[k], obj.styleData[k + 1], obj.styleData[k + 2], obj.styleData[k + 3]),
                    c2 = new Color(obj.styleData[k + 4], obj.styleData[k + 5], obj.styleData[k + 6], obj.styleData[k + 7]),
                    scale = obj.styleData[k + 8], gloss = obj.styleData[k + 9] };
                style.AddPart(strings[obj.styles[i]], d);
                if (obj.partIds != null) style.parts[i].id = obj.partIds[i];
            }
            Voxelizer.RestoreGrid(style, WorldFile.ReadEditableGrid(obj.i[0]));
            if (obj.lanternParts != null)
                foreach (int part in obj.lanternParts) Props.RegisterLantern(style.parts[part].mat);
            if (obj.components != null)
                foreach (var c in obj.components)
                {
                    var target = new GameObject(c.kind); target.transform.SetParent(go.transform, false);
                    target.transform.localPosition = ToV(c.p); target.transform.localRotation = ToQ(c.r);
                    var light = target.AddComponent<Light>(); light.type = (LightType)c.type;
                    light.range = c.v[0]; light.intensity = c.v[1] * Props.LightK; light.spotAngle = c.v[2];
                    light.color = new Color(c.v[3], c.v[4], c.v[5]); light.enabled = false;
                    Props.LampLights.Add(light);
                }
            return style;
        }

        void PlayBakedComposite(WorldFile.ObjRec obj, IList<string> strings)
        {
            BenchProbe.Hit(WorldSource.Landmarks, WorldStep.Represent);
            int first = obj.i[0], voxelCount = obj.i[1], gridCount = obj.i[2];
            var made = new GameObject[voxelCount];
            for (int partIndex = 0; partIndex < voxelCount; partIndex++)
            {
                int i = first + partIndex;
                string name = strings[obj.i[3 + gridCount + partIndex]];
                long begin = System.Diagnostics.Stopwatch.GetTimestamp();
                var part = WorldFile.ReadVoxelPart(i);
                long decoded = System.Diagnostics.Stopwatch.GetTimestamp();
                decodeArrayBytes += part.arrayBytes;
                peakPartArrayBytes = Math.Max(peakPartArrayBytes, part.arrayBytes);
                made[partIndex] = part.vox.Mesh(LayerMat(part.depth * 0.25f), root, name, part.pos, part.yaw, part.shadows);
                if (made[partIndex] == null)
                    throw new InvalidOperationException($"Составная запечённая модель №{i} не дала меш.");
                decodeTicks += decoded - begin;
                meshTicks += System.Diagnostics.Stopwatch.GetTimestamp() - decoded;
                restoredParts++;
            }

            var styleRoot = new GameObject(obj.displayName); styleRoot.transform.SetParent(root, false);
            styleRoot.transform.position = new Vector3(obj.f[0], obj.f[1], obj.f[2]);
            styleRoot.transform.rotation = Quaternion.Euler(0, obj.f[3], 0);
            styleRoot.transform.localScale = new Vector3(obj.f[4], obj.f[5], obj.f[6]);
            var style = styleRoot.AddComponent<Styleable>();
            style.displayName = obj.displayName; style.kind = SurfaceKind.Outdoor; style.fromBakedEditable = true; style.bakedId = obj.id;
            for (int i = 0; i < obj.styles.Length; i++)
            {
                int k = i * 10; var d = new StyleData { pattern = obj.patterns[i],
                    c1 = new Color(obj.styleData[k], obj.styleData[k + 1], obj.styleData[k + 2], obj.styleData[k + 3]),
                    c2 = new Color(obj.styleData[k + 4], obj.styleData[k + 5], obj.styleData[k + 6], obj.styleData[k + 7]),
                    scale = obj.styleData[k + 8], gloss = obj.styleData[k + 9] };
                style.AddPart(strings[obj.styles[i]], d);
                if (obj.partIds != null) style.parts[i].id = obj.partIds[i];
            }
            if (obj.lanternParts != null)
                foreach (int part in obj.lanternParts) Props.RegisterLantern(style.parts[part].mat);

            var componentObjects = new GameObject[obj.components.Count];
            for (int componentIndex = 0; componentIndex < obj.components.Count; componentIndex++)
            {
                var c = obj.components[componentIndex];
                if (c.kind == "Grid")
                {
                    var host = new GameObject("Сетка " + c.part); host.transform.SetParent(styleRoot.transform, false);
                    host.transform.localPosition = ToV(c.p); host.transform.localRotation = ToQ(c.r);
                    componentObjects[componentIndex] = host;
                    Voxelizer.RestoreGrid(style, WorldFile.ReadEditableGrid(obj.i[3 + c.part]), host.transform);
                }
                else if (c.kind == "Spinner")
                {
                    if (c.parent < 0 || c.parent >= componentObjects.Length || componentObjects[c.parent] == null)
                        throw new InvalidOperationException("У вращения сетки отсутствует ось.");
                    componentObjects[componentIndex] = componentObjects[c.parent];
                    componentObjects[c.parent].AddComponent<Spinner>().speed = c.v[0];
                }
                else if (c.kind == "Light")
                {
                    var host = made[c.part];
                    var target = new GameObject("огонь"); target.transform.SetParent(host.transform, false);
                    target.transform.localPosition = ToV(c.p); target.transform.localRotation = ToQ(c.r);
                    var light = target.AddComponent<Light>(); light.type = (LightType)c.type;
                    light.range = c.v[0]; light.intensity = c.v[1] * Props.LightK; light.spotAngle = c.v[2];
                    light.color = new Color(c.v[3], c.v[4], c.v[5]); light.enabled = false; Props.LampLights.Add(light);
                    componentObjects[componentIndex] = target;
                }
            }
        }

        void PlayBaked(WorldFile.ObjRec obj, IList<string> strings)
        {
            BenchProbe.Hit(obj.k == WorldFile.BakedHouse ? WorldSource.OriginalHouses : WorldSource.Landmarks, WorldStep.Represent);
            int first = obj.i[0], count = WorldFile.PartCount(obj);
            var made = new GameObject[count];
            for (int partIndex = 0; partIndex < count; partIndex++)
            {
                int i = first + partIndex;
                string name = obj.k == WorldFile.BakedHouse ? "дом" : strings[obj.i[partIndex + 1]];
                long begin = System.Diagnostics.Stopwatch.GetTimestamp();
                var part = WorldFile.ReadVoxelPart(i);
                long decoded = System.Diagnostics.Stopwatch.GetTimestamp();
                decodeArrayBytes += part.arrayBytes;
                peakPartArrayBytes = Math.Max(peakPartArrayBytes, part.arrayBytes);
                made[partIndex] = part.vox.Mesh(LayerMat(part.depth * 0.25f), root, name, part.pos, part.yaw, part.shadows);
                if (made[partIndex] == null)
                    throw new InvalidOperationException($"Запечённая модель №{i} не дала меш.");
                decodeTicks += decoded - begin;
                meshTicks += System.Diagnostics.Stopwatch.GetTimestamp() - decoded;
                restoredParts++;
            }
            if (obj.components == null) return;
            var componentObjects = new GameObject[obj.components.Count];
            for (int componentIndex = 0; componentIndex < obj.components.Count; componentIndex++)
            {
                var c = obj.components[componentIndex];
                if (c == null || c.part < 0 || c.part >= made.Length) continue;
                if (c.kind == "Bob")
                {
                    componentObjects[componentIndex] = made[c.part];
                    made[c.part].AddComponent<Bob>().Set(c.v[0], c.v[1], c.v[2], c.v[3]);
                    continue;
                }
                if (c.kind == "ModelChild")
                {
                    int child = c.v != null && c.v.Length == 1 ? Mathf.RoundToInt(c.v[0]) : -1;
                    if (child < 0 || child >= made.Length) throw new InvalidOperationException("Неверная дочерняя часть модели.");
                    made[child].transform.SetParent(made[c.part].transform, false);
                    made[child].transform.localPosition = ToV(c.p);
                    made[child].transform.localRotation = ToQ(c.r);
                    componentObjects[componentIndex] = made[child];
                    continue;
                }
                var host = made[c.part];
                GameObject target;
                if (c.parent >= 0)
                {
                    if (c.parent >= componentObjects.Length || componentObjects[c.parent] == null) continue;
                    if (c.kind == "Turn") target = componentObjects[c.parent];
                    else
                    {
                        target = new GameObject(c.kind); target.transform.SetParent(componentObjects[c.parent].transform, false);
                        target.transform.localPosition = ToV(c.p); target.transform.localRotation = ToQ(c.r);
                    }
                }
                else { target = new GameObject(c.kind); target.transform.SetParent(host.transform, false); target.transform.localPosition = ToV(c.p); target.transform.localRotation = ToQ(c.r); }
                componentObjects[componentIndex] = target;
                if (c.kind == "BridgeMark")
                {
                    var mark = target.AddComponent<BridgeMark>(); mark.length = c.v[0]; mark.width = c.v[1];
                }
                else if (c.kind == "Light")
                {
                    var light = target.AddComponent<Light>(); light.type = (LightType)c.type;
                    light.range = c.v[0]; light.intensity = c.v[1] * Props.LightK; light.spotAngle = c.v[2];
                    light.color = new Color(c.v[3], c.v[4], c.v[5]); light.enabled = false; Props.LampLights.Add(light);
                }
                else if (c.kind == "Turn") target.AddComponent<Turn>().speed = c.v[0];
                else if (c.kind == "Bob") target.AddComponent<Bob>().Set(c.v[0], c.v[1], c.v[2], c.v[3]);
            }
        }

        void PlayBakedRail(WorldFile.ObjRec obj, IList<string> strings)
        {
            BenchProbe.Hit(WorldSource.Landmarks, WorldStep.Represent);
            var source = WorldFile.ReadPolygonMesh(obj.i[0]);
            decodeArrayBytes += source.arrayBytes;
            peakPartArrayBytes = Math.Max(peakPartArrayBytes, source.arrayBytes);
            var go = new GameObject("Трамвайные пути");
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = source.mesh;
            var renderer = go.AddComponent<MeshRenderer>(); renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            restoredParts++;
            int first = obj.i[1], count = obj.i[2];
            for (int i = 0; i < count; i++)
            {
                var part = WorldFile.ReadVoxelPart(first + i);
                decodeArrayBytes += part.arrayBytes;
                peakPartArrayBytes = Math.Max(peakPartArrayBytes, part.arrayBytes);
                var portal = part.vox.Mesh(LayerMat(part.depth * 0.25f), root, strings[obj.i[3 + i]], part.pos, part.yaw, part.shadows);
                if (portal == null) throw new InvalidOperationException($"Запечённый портал №{first + i} не дал меш.");
                restoredParts++;
            }
        }

        int capturedDescriptorCount;
        void DescribeComponent(string kind, GameObject host, int parent, Vector3 localPosition, Quaternion localRotation, float[] values, int type = 0)
        {
            if (captureMesh != null)
            {
                captureComponent?.Invoke(kind, captureComponentPartOverride >= 0 ? captureComponentPartOverride : capturePartCount - 1,
                    parent, localPosition, localRotation, values, type);
                capturedDescriptorCount++;
                return;
            }
            var target = host;
            if (parent == -2 || kind == "Light") { target = new GameObject(kind); target.transform.SetParent(host.transform, false); }
            target.transform.localPosition = localPosition; target.transform.localRotation = localRotation;
            if (kind == "BridgeMark") { var m = target.AddComponent<BridgeMark>(); m.length = values[0]; m.width = values[1]; }
            else if (kind == "Light") { var l = target.AddComponent<Light>(); l.type = (LightType)type; l.range = values[0]; l.intensity = values[1] * Props.LightK; l.spotAngle = values[2]; l.color = new Color(values[3], values[4], values[5]); l.enabled = false; Props.LampLights.Add(l); }
            else if (kind == "Turn") target.AddComponent<Turn>().speed = values[0];
            else if (kind == "Bob") target.AddComponent<Bob>().Set(values[0], values[1], values[2], values[3]);
        }

        void DescribeSpinner(Transform host, float speed)
        {
            if (captureMesh != null) captureSpinner?.Invoke(host, speed);
        }

        static Vector3 ToV(float[] a) => new Vector3(a[0], a[1], a[2]);
        static Quaternion ToQ(float[] a) => new Quaternion(a[0], a[1], a[2], a[3]);

        // ---------- обёртки: городские мелочи из Props и движущиеся корабли и шары ----------

        public void PMarketStall(Vector3 pos, float yaw, int seed) { if (Rec("PMarketStall", pos, yaw, seed)) return; if (WorldFile.Loaded) EditableMapRecipeCalls++; Props.MarketStall(root, pos, yaw, seed); }
        public void PStreetLamp(Vector3 pos, float yaw)
        {
            if (Rec("PStreetLamp", pos, yaw)) return;
            if (WorldFile.Loaded) EditableMapRecipeCalls++;
            var style = Props.StreetLamp(root, pos, yaw, captureMesh == null);
            if (captureMesh != null)
            {
                captureComponentPartOverride = 1; // стекло — часть, с которой связан свет
                DescribeComponent("Light", style.gameObject, -2, new Vector3(0, 2.05f, 0.5f), Quaternion.identity,
                    new[] { 8f, 1.3f, 0f, 1f, 0.82f, 0.55f }, (int)LightType.Point);
                captureComponentPartOverride = -1;
            }
        }
        public void PParasol(Vector3 pos, string color) { if (Rec("PParasol", pos, color)) return; if (WorldFile.Loaded) EditableMapRecipeCalls++; Props.Parasol(root, pos, color); }
        public void PWell(Vector3 pos, float yaw) { if (Rec("PWell", pos, yaw)) return; if (WorldFile.Loaded) EditableMapRecipeCalls++; Props.Well(root, pos, yaw); }
        public void PFoxStatue(Vector3 pos, float yaw, bool reading) { if (Rec("PFoxStatue", pos, yaw, reading)) return; Props.FoxStatue(root, pos, yaw, reading); }

        /// <summary>Лодка у причала: покачивается на месте.</summary>
        public void ShipBob(Vector3 pos, float yaw, int seed, bool big, float amp, float speed, float roll)
        {
            if (Rec("ShipBob", pos, yaw, seed, big, amp, speed, roll)) return;
            var go = Ship(pos, yaw, seed, big);
            if (go != null) go.AddComponent<Bob>().Set(amp, speed, roll, seed);
        }

        /// <summary>Парусник ходит по кругу в заливе.</summary>
        public void ShipDrift(Vector2 c, float r, float speed, int seed, bool big)
        {
            if (Rec("ShipDrift", c, r, speed, seed, big)) return;
            var go = Ship(V(c.x, -0.35f, c.y), 0, seed, big);
            if (go == null) return;
            var d = go.AddComponent<Drift>();
            d.center = V(c.x, big ? -0.35f : -0.3f, c.y); d.radius = r; d.speed = speed; d.phase = Hs(seed, 1, 1) * 6.28f; d.bob = 0.12f; d.faceAlong = true;
        }

        /// <summary>Воздушный шар летает по кольцу причалов.</summary>
        public void BalloonShuttleOn(Vector3[] docks, int seed, float phase)
        {
            if (Rec("BalloonShuttleOn", docks, seed, phase)) return;
            var go = Balloon(docks[0], seed);
            if (go == null) return;
            var s = go.AddComponent<BalloonShuttle>(); s.docks = docks; s.phase = phase;
        }

        // ================= карта мира: запись плана и загрузка =================

        const float NoYaw = -9999f;

        /// <summary>План острова — в карту: места с записями сборок, дома, места графа, тропинки, улицы, мосты.</summary>
        public static void BakeInto(WorldFile.WorldJson d, Landmarks l)
        {
            Ensure();
            recStrings.Clear();
            foreach (var s in sites)
                d.sites.Add(new WorldFile.SiteRec { kind = s.kind, x = s.p.x, z = s.p.y, r = s.r, yaw = float.IsNaN(s.yaw) ? NoYaw : s.yaw, way = s.way, home = s.home, bx = s.box.x, bz = s.box.y, objs = Record(s, l) });
            d.strings = new List<string>(recStrings);
            foreach (var h in WorldGraph.Homes)
                d.homes.Add(new WorldFile.HomeRec { x = h.p.x, z = h.p.y, dx = h.door.x, dz = h.door.y, yaw = h.yaw, r = h.r, kind = (int)h.kind, site = h.site });
            foreach (var n in WorldGraph.Nodes) d.nodes.Add(new WorldFile.NodeRec { kind = (int)n.kind, name = n.name, x = n.p.x, z = n.p.y });
            foreach (var tr in TripLog) d.trips.Add(new WorldFile.TripRec { ax = tr.a.x, az = tr.a.y, bx = tr.b.x, bz = tr.b.y, w = tr.w, why = tr.why, ok = tr.ok });
            foreach (var ln in WorldGraph.Lanes) d.lanes.Add(new WorldFile.PathRec { name = ln.name, p = WorldFile.Flat(ln.p), y = ln.y, w = ln.w, t = new[] { ln.t }, stairs = ln.stairs.ToArray() });
            foreach (var b in WorldGraph.Balloons) d.balloons.Add(new WorldFile.BalloonRec { from = b.from, to = b.to, ax = b.a.x, ay = b.a.y, az = b.a.z, bx = b.b.x, by = b.b.y, bz = b.b.z });
            foreach (var r in WorldGraph.Rivers) d.rivers.Add(new WorldFile.RiverRec { name = r.name, source = r.source, mouth = r.mouth, p = WorldFile.Flat(r.p) });
            for (int i = 0; i < streets.Count; i++) d.streets.Add(new WorldFile.PathRec { p = WorldFile.Flat(streets[i]), half = streetHalf[i], dirt = streetDirt[i], w = i < streetW.Count ? streetW[i] : null });
            for (int i = 0; i < plazas.Count; i++) d.plazas.Add(new WorldFile.PlazaRec { p = WorldFile.Flat(plazas[i]), cobble = plazaCobble[i], culture = plazaCulture[i] });
            foreach (var b in bridgeSpans) d.bridges.Add(new WorldFile.BridgeRec { cx = b.c.x, cz = b.c.y, dx = b.dir.x, dz = b.dir.y, len = b.len, width = b.width });
            foreach (var kv in Spots) d.spots.Add(new WorldFile.SpotRec { name = kv.Key, x = kv.Value.x, z = kv.Value.y });
            d.squareX = Square.x; d.squareZ = Square.y; d.tunnelYaw = TunnelYaw; d.doorsFixed = DoorsFixed;
        }

        /// <summary>
        /// След построек для карты: каждая постройка собирается по своим записям, её вокселы ложатся в сетку 0,5 м
        /// (номер места, низ и верх); сама постройка сразу удаляется. begin(i) — перед местом i.
        /// </summary>
        public void BakeFootprints(WorldFile.WorldJson d, Action<int> begin)
        {
            for (int i = 0; i < d.sites.Count; i++)
            {
                if (d.sites[i].objs == null || d.sites[i].objs.Count == 0) continue;
                begin(i);
                foreach (var o in d.sites[i].objs) Play(o, d.strings);
                for (int c = root.childCount - 1; c >= 0; c--) { var g = root.GetChild(c).gameObject; VoxelTerrain.KillMeshes(g); Destroy(g); }
            }
        }

        /// <summary>План из карты (вместо генераторов плана).</summary>
        static void LoadMap(WorldFile.WorldJson d)
        {
            var strings = d.strings;
            foreach (var r in d.sites)
            {
                var objs = r.objs;
                Action<Landmarks> build = null;
                if (objs != null && objs.Count > 0) build = l => { foreach (var o in objs) l.Play(o, strings); };
                Add(r.kind, new Vector2(r.x, r.z), r.r, build, r.yaw == NoYaw ? float.NaN : r.yaw, new Vector2(r.bx, r.bz));
                var s = sites[sites.Count - 1]; s.way = r.way; s.home = r.home; sites[sites.Count - 1] = s;
            }
            foreach (var h in d.homes)
                WorldGraph.Homes.Add(new WorldGraph.Home { p = new Vector2(h.x, h.z), door = new Vector2(h.dx, h.dz), yaw = h.yaw, r = h.r, kind = (HouseKind)h.kind, site = h.site });
            foreach (var n in d.nodes) WorldGraph.Nodes.Add(new WorldGraph.Node { kind = (WorldGraph.NodeKind)n.kind, name = n.name, p = new Vector2(n.x, n.z) });
            foreach (var ln in d.lanes) WorldGraph.Lanes.Add(new WorldGraph.Lane { name = ln.name, p = WorldFile.V2s(ln.p), y = ln.y != null && ln.y.Length > 0 ? ln.y : null, w = ln.w != null && ln.w.Length == ln.p.Length / 2 ? ln.w : null, t = ln.t != null && ln.t.Length > 0 ? ln.t[0] : 1f, stairs = new List<int>(ln.stairs ?? new int[0]) });
            foreach (var b in d.balloons) WorldGraph.Balloons.Add(new WorldGraph.BalloonRoute { from = b.from, to = b.to, a = new Vector3(b.ax, b.ay, b.az), b = new Vector3(b.bx, b.by, b.bz) });
            foreach (var r in d.rivers) WorldGraph.Rivers.Add(new WorldGraph.River { name = r.name, source = r.source, mouth = r.mouth, p = WorldFile.V2s(r.p) });
            ClearStreets();
            foreach (var st in d.streets) { AddStreet(WorldFile.V2s(st.p), st.half > 0 ? st.half : 3f, st.dirt); streetW.Add(st.w != null && st.w.Length == st.p.Length / 2 ? st.w : null); }
            foreach (var pl in d.plazas) AddPlaza(WorldFile.V2s(pl.p), pl.cobble, pl.culture);
            foreach (var b in d.bridges) bridgeSpans.Add((new Vector2(b.cx, b.cz), new Vector2(b.dx, b.dz), b.len, b.width));
            Spots.Clear();
            foreach (var sp in d.spots) Spots[sp.name] = new Vector2(sp.x, sp.z);
            Square = new Vector2(d.squareX, d.squareZ); TunnelYaw = d.tunnelYaw; DoorsFixed = d.doorsFixed;
        }
    }
}

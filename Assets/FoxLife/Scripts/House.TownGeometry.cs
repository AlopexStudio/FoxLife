using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace FoxLife
{
    public partial class House
    {
        readonly List<Styleable> yardStyles = new List<Styleable>();
        internal bool LoadingMapped { get; private set; }
        internal Transform TownWalls => wallsRoot;
        internal Transform TownRoofs => roofsRoot;
        internal Styleable TownStyle(int id, int slot)
        {
            var l = LotById(id);
            if (l == null) return null;
            return slot switch { 0 => l.facade, 1 => l.openings, 2 => l.fence, 3 => l.roof, 4 => l.railing, 5 => l.ground, _ => null };
        }

        internal void CaptureTown(TownScene.Writer w, IList<Furniture> furniture)
        {
            // Запекаем все этажи и проёмы в исходном положении, независимо от камеры.
            focusLot = -1; showRoof = true; viewLevel = Levels - 1;
            ApplyVisibility();
            foreach (var kv in edges)
            {
                var e = kv.Value;
                if (e.needCut) EnsureCut(e, kv.Key.z / 2);
                if (e.root != null) { e.root.SetActive(true); foreach (var col in e.root.GetComponentsInChildren<Collider>(true)) col.enabled = true; }
                if (e.full != null) { e.full.SetActive(true); ShadowOnly(e.full, false); }
                if (e.cut != null) e.cut.SetActive(false);
                if (e.opening != null) e.opening.SetActive(true);
                foreach (var slab in e.lowSlabs) SetHeight(slab, e.baseY, WallH);
            }
            foreach (var door in doors) if (door.pivot != null) { door.angle = 0; door.pivot.localRotation = Quaternion.identity; }
            foreach (var l in lots)
                for (int slot = 0; slot < 6; slot++) w.AddStyle(TownStyle(l.id, slot), 0, l.id, slot: slot);
            foreach (var r in rooms)
                if (r.cells.Count > 0)
                {
                    int style = w.AddStyle(r.st, 1, r.level, r.cells[0].x, r.cells[0].y);
                    w.data.rooms.Add(new TownScene.RoomBinding { id = r.id, lot = r.lot, level = r.level, style = style,
                        name = r.name, elevation = r.elev, roofType = r.roofType, roofDir = r.roofDir, roofPitch = r.roofPitch, cells = r.cells.ToArray() });
                }
            foreach (var st in yardStyles) w.AddStyle(st, 3);
            for (int i = 0; i < furniture.Count; i++) w.AddStyle(furniture[i].style, 2, i);

            var ordered = new List<KeyValuePair<Vector3Int, Edge>>(edges);
            ordered.Sort((a, b) => { int c = a.Key.z.CompareTo(b.Key.z); if (c != 0) return c;
                c = a.Key.x.CompareTo(b.Key.x); return c != 0 ? c : a.Key.y.CompareTo(b.Key.y); });
            foreach (var r in rooms)
                foreach (Transform child in r.st.transform) w.Root(child, TownScene.Anchor.Room,
                    w.AddStyle(r.st, 1, r.level, r.cells[0].x, r.cells[0].y));
            foreach (var kv in ordered)
            {
                var e = kv.Value;
                if (e.needCut) EnsureCut(e, kv.Key.z / 2);
                w.Root(e.root != null ? e.root.transform : null, TownScene.Anchor.Walls);
                w.Root(e.opening != null ? e.opening.transform : null, TownScene.Anchor.Openings, e.lot);
                var b = new TownScene.EdgeBinding { x = kv.Key.x, z = kv.Key.y, level = kv.Key.z / 2,
                    vertical = kv.Key.z % 2, root = w.Index(e.root != null ? e.root.transform : null),
                    full = w.Index(e.full != null ? e.full.transform : null), cut = w.Index(e.cut != null ? e.cut.transform : null),
                    opening = w.Index(e.opening != null ? e.opening.transform : null), baseY = e.baseY,
                    slabs = e.lowSlabs.ConvertAll(w.Index).ToArray() };
                w.data.edges.Add(b);
            }
            foreach (var r in roofs)
            {
                int room = r.room == null || r.room.cells.Count == 0 ? -1 :
                    w.AddStyle(r.room.st, 1, r.room.level, r.room.cells[0].x, r.room.cells[0].y);
                int node = w.Root(r.go.transform, TownScene.Anchor.Roofs);
                w.data.roofs.Add(new TownScene.RoofBinding { node = node, level = r.level, lot = r.lot, room = room });
            }
            foreach (var st in yardStyles)
                w.Root(st.transform, TownScene.Anchor.Yard, st.transform.parent == null ? 0 : PlayerLotId, w.AddStyle(st, 3));
            foreach (var d in doors)
            {
                int node = w.Index(d.pivot);
                if (node < 0) continue;
                w.data.doors.Add(new TownScene.DoorBinding { node = node, lot = d.lot, level = d.level,
                    center = d.center, ax = d.a.x, az = d.a.y, bx = d.b.x, bz = d.b.y });
            }
            for (int i = 0; i < furniture.Count; i++)
            {
                var f = furniture[i];
                int si = w.AddStyle(f.style, 2, i);
                int node = w.Root(f.model, TownScene.Anchor.Furniture, i);
                int lamp = f.lamp != null ? w.Index(f.lamp.transform) : -1;
                if (lamp >= 0) { w.data.nodes[lamp].lightData[1] = f.OriginalLightRange; w.data.nodes[lamp].lightData[2] = f.OriginalLightIntensity; }
                w.data.furniture.Add(new TownScene.FurnitureBinding { id = f.def.id, style = si, root = node, screen = f.screenPart,
                    position = f.transform.position, rotation = f.transform.rotation, scale = f.transform.localScale,
                    w = f.def.w, d = f.def.d, walkable = f.def.walkable, stair = f.def.stair, wallMounted = f.def.wallMounted,
                    slots = f.Slots.ToArray(), actions = f.def.actions.ConvertAll(a => a.name).ToArray(),
                    lightRange = f.OriginalLightRange, lightIntensity = f.OriginalLightIntensity });
            }
        }

        internal void PrepareMappedLayout(bool[] mappedLots)
        {
            LoadingMapped = true;
            var data = WorldFile.TownData ?? throw new InvalidDataException("Нет комнат долины.");
            foreach (var b in data.rooms)
            {
                if (b.lot >= mappedLots.Length || !mappedLots[b.lot]) continue;
                if (LotById(b.lot) == null || roomById.ContainsKey(b.id)) throw new InvalidDataException("Неверная привязка комнаты.");
                var r = new Room { id = b.id, lot = b.lot, level = b.level, name = b.name, elev = b.elevation,
                    roofType = b.roofType, roofDir = b.roofDir, roofPitch = b.roofPitch };
                r.st = NewStyleable(r.name, SurfaceKind.Floor, roomsRoot);
                var spec = data.styles[b.style];
                foreach (var p in spec.parts) r.st.AddPart(p.name, p.style, p.glass);
                foreach (var c in b.cells)
                {
                    if (!InTown(c) || roomOf[b.level][c.x - Town.MinX, c.y - Town.MinZ] != 0) throw new InvalidDataException("Неверная клетка комнаты.");
                    roomOf[b.level][c.x - Town.MinX, c.y - Town.MinZ] = b.id; r.cells.Add(c);
                }
                rooms.Add(r); roomById.Add(r.id, r); nextRoomId = Mathf.Max(nextRoomId, r.id + 1);
            }
            foreach (var l in lots) if (mappedLots[l.id]) NormalizeOpeningHalves(l.id);
        }

        internal System.Collections.IEnumerator RebuildUnmappedTownLots(bool[] mappedLots)
        {
            foreach (var l in lots)
                if (!mappedLots[l.id]) { Rebuild(l); yield return null; }
        }

        internal void BuildUnmappedYard() => BuildYard();

        internal void BindTownScene(TownScene.Data d, GameObject[] nodes, bool[] mappedLots)
        {
            GameObject N(int i) => i >= 0 ? nodes[i] : null;
            foreach (var l in lots) { BenchProbe.Hit(WorldSource.OriginalHouses, WorldStep.Decode); BenchProbe.Hit(WorldSource.OriginalHouses, WorldStep.Represent); }
            foreach (var b in d.edges)
            {
                int lot = TownScene.SourceEdgeOwner(b.x, b.z, b.vertical != 0);
                if (lot < 0 || lot >= mappedLots.Length || !mappedLots[lot]) continue;
                var key = Key(b.level, b.x, b.z, b.vertical != 0);
                if (!edges.TryGetValue(key, out var e) || N(b.root) == null) throw new InvalidDataException("Не совпало ребро дома.");
                e.root = N(b.root); e.full = N(b.full); e.cut = N(b.cut); e.opening = N(b.opening);
                e.baseY = b.baseY; e.needCut = false; e.state = -1;
                e.lowSlabs.Clear();
                foreach (int slab in b.slabs) { if (N(slab) == null) throw new InvalidDataException("Нет части стены."); e.lowSlabs.Add(N(slab).transform); }
                edgeHits[e.root.transform] = key;
                if (e.opening != null) edgeHits[e.opening.transform] = key;
            }
            foreach (var r in d.roofs)
            {
                if (r.lot >= mappedLots.Length || !mappedLots[r.lot]) continue;
                Room room = null;
                if (r.room >= 0) { var s = d.styles[r.room]; room = RoomAt(s.a, new Vector2Int(s.b, s.c)); }
                roofs.Add((N(r.node), r.level, room, r.lot));
            }
            foreach (var b in d.doors)
            {
                if (b.lot >= mappedLots.Length || !mappedLots[b.lot]) continue;
                doors.Add(new DoorLeaf { pivot = N(b.node).transform, lot = b.lot, level = b.level,
                    center = b.center, a = new Vector2Int(b.ax, b.az), b = new Vector2Int(b.bx, b.bz) });
            }
            foreach (var l in lots)
            {
                terrain.SetLowered(l.rect, (x, z) => { var r = RoomAt(0, new Vector2Int(x, z)); return r != null ? r.elev : float.NaN; });
                FindEntry(l);
            }
            UpdateGrid(TownRect);
            ApplyVisibility();
        }

        internal void FinishMappedLayout(bool[] mappedLots)
        {
            // Полы с лестничными проёмами собираются после размещения мебели.
            var stairs = new HashSet<int>();
            foreach (var f in WorldFile.TownSource.furniture)
                if (Catalog.Get(f.id)?.stair == true)
                {
                    var l = LotAt(new Vector2Int(f.x, f.z));
                    if (l != null && !mappedLots[l.id]) stairs.Add(l.id);
                }
            foreach (var f in Game.I.furniture)
                if (f.def.stair && f.lot >= 0 && !mappedLots[f.lot]) stairs.Add(f.lot);
            foreach (int id in stairs) Rebuild(LotById(id));
            LoadingMapped = false;
            UpdateGrid(TownRect);
            ApplyVisibility();
        }
    }
}

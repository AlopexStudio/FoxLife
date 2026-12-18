using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace FoxLife
{
    public static partial class WorldFile
    {
        /// <summary>
        /// Черновик карты из генераторов (<c>FoxLife.exe -worldbake папка</c>, несколько минут): план построек с записями
        /// сборок, пути, рельсы, реки, участки, высоты (1 м), зоны (2 м) и вид поверхности каждого столбика (25 см).
        /// Слои записываются только во временное поколение, открытое издателем карты.
        /// </summary>
        internal static WorldJson Bake(GenerationWriter writer, VoxelTerrain t, Landmarks l, Action<string> log)
        {
            if (!BakeMode) throw new InvalidOperationException("Для запекания карты нужен режим -worldbake.");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var d = WorldJson.ForBake();
            d.baked = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            Landmarks.EnsurePlan();
            var trams = WorldGraph.Trams;
            Landmarks.BakeInto(d, l);
            for (int ri = 0; ri < Island.Roads.Length; ri++)
                d.roads.Add(new PathRec { name = Island.RoadNames[ri], p = Flat(Island.Roads[ri]), y = Island.RoadHeights[ri], w = Island.RoadHalf[ri], t = Island.RoadTrafficAt[ri] });
            foreach (var w in Island.Waterways)
                d.waterways.Add(new WayRec { name = w.name, mouth = w.mouth, p = Flat(w.p), surf = w.surf, half0 = w.half0, half1 = w.half1, depth = w.depth, length = w.length, spring = w.spring });
            foreach (var tl in trams)
            {
                var r = new TramRec { name = tl.name, r = tl.color.r, g = tl.color.g, b = tl.color.b, acc = tl.acc, mode = tl.mode, inValley = tl.inValley, pts = new float[tl.pts.Length * 3], stations = new List<StationRec>(), loopA = Flat3(tl.loopA), loopB = Flat3(tl.loopB) };
                for (int i = 0; i < tl.pts.Length; i++) { r.pts[i * 3] = tl.pts[i].x; r.pts[i * 3 + 1] = tl.pts[i].y; r.pts[i * 3 + 2] = tl.pts[i].z; }
                foreach (var s in tl.stations) r.stations.Add(new StationRec { name = s.name, s = s.s, x = s.pos.x, y = s.pos.y, z = s.pos.z, dx = s.dir.x, dz = s.dir.y });
                d.trams.Add(r);
            }
            foreach (var lot in WorldPlan.Lots)
                d.lots.Add(new LotRec { kind = lot.kind, home = lot.home, site = lot.site, future = lot.future, use = lot.use, x0 = lot.x0, z0 = lot.z0, x1 = lot.x1, z1 = lot.z1, x = lot.c.x, z = lot.c.y, yaw = lot.yaw, hw = lot.hw, front = lot.front, back = lot.back, doorX = lot.door.x, doorZ = lot.door.y });
            // долина: участки, по которым запечена земля, ручей с уровнем воды по метрам, пруд, деревья
            foreach (var vs in Town.Streets) d.valleyStreets.Add(new PathRec { name = vs.footpath ? "тропа долины" : "улица долины", p = Flat(vs.p), half = vs.half, dirt = vs.footpath });
            foreach (var vl in Town.Lots)
                d.valleyLots.Add(new VLotRec { name = vl.name, x = vl.rect.x, z = vl.rect.y, w = vl.rect.width, h = vl.rect.height, kind = (int)vl.kind, removed = vl.removed });
            {
                int n = Mathf.CeilToInt(Town.Creek.Length) + 2;
                var lv = new float[n];
                for (int i = 0; i < n; i++) lv[i] = Town.CreekLevel(i);
                d.creek = new CreekRec { p = Flat(Town.Creek.p), level = lv, half = Town.Creek.half, pondX = Town.PondCenter.x, pondZ = Town.PondCenter.y, pondR = Town.PondR };
            }
            var tg = Town.GenTownTrees((p, sc, pine) => d.valleyTrees.Add(new TreeRec { x = p.x, z = p.z, s = sc, pine = pine }));
            while (tg.MoveNext()) { }
            Town.GenValleyDecor((k, x, z, arg, seed) => d.valleyDecor.Add(new DecorRec { k = k, x = x, z = z, a = arg, seed = seed }));
            VoxelTerrain.GenValleyFlowers((x, z, seed) => d.valleyFlowers.Add(new FlowerRec { x = x, z = z, seed = seed }));
            int objs = 0, empty = 0;
            foreach (var s in d.sites) { objs += s.objs.Count; if (s.objs.Count == 0 && s.kind != "Platform" && s.kind != "BridgeDeck" && s.kind != "Removed") empty++; }
            foreach (var tl in Landmarks.TransportLog) log("КАРТА МИРА транспорт: " + tl);
            log($"КАРТА МИРА план: мест {d.sites.Count}, деревьев долины {d.valleyTrees.Count}, записей сборок {objs} (мест без сборки {empty}), домов {d.homes.Count}, участков {d.lots.Count}, дорог {d.roads.Count}, тропинок {d.lanes.Count}, линий {d.trams.Count} — {sw.ElapsedMilliseconds} мс");

            // высота земли (весь остров с долиной) по сетке 1 м и зоны по сетке 2 м
            sw.Restart();
            var hg = new short[HW * HH];
            for (int k = 0; k < HH; k++)
                for (int i = 0; i < HW; i++)
                    hg[i + k * HW] = (short)Mathf.Clamp(Mathf.RoundToInt(Town.Height(Island.X0 + i, Island.Z0 + k) * 100f), short.MinValue, short.MaxValue);
            var hb = new byte[hg.Length * 2];
            Buffer.BlockCopy(hg, 0, hb, 0, hb.Length);
            writer.Write("height.bin", Deflate(hb));
            var zg = new byte[ZW * ZH];
            for (int k = 0; k < ZH; k++)
                for (int i = 0; i < ZW; i++)
                    zg[i + k * ZW] = (byte)Island.ZoneAt(Island.X0 + i * 2f, Island.Z0 + k * 2f);
            writer.Write("zone.bin", Deflate(zg));
            log($"КАРТА МИРА высоты и зоны — {sw.ElapsedMilliseconds} мс");

            // земля по столбикам 25 см: верх и вид поверхности с оттенком — весь остров вместе с долиной
            sw.Restart();
            var top = new short[Region * Region];
            var surfB = new byte[Region * Region];
            var allTop = new short[CX * CZ]; var allSurf = new byte[CX * CZ]; // весь остров — для растений ниже
            var parts = new List<byte[]>();
            for (int rz = 0; rz < RZ; rz++)
                for (int rx = 0; rx < RX; rx++)
                {
                    t.BakeGround(rx * Region, rz * Region, Region, top, surfB);
                    for (int kk = 0; kk < Region && rz * Region + kk < CZ; kk++)
                        for (int ii = 0; ii < Region && rx * Region + ii < CX; ii++)
                        {
                            int j = rx * Region + ii + (rz * Region + kk) * CX;
                            allTop[j] = top[ii + kk * Region]; allSurf[j] = surfB[ii + kk * Region];
                        }
                }
            long groundMs = sw.ElapsedMilliseconds;

            // след построек по сетке 0,5 м: номер места + 1 (старший бит — тут же и другое место), низ и верх в сантиметрах
            sw.Restart();
            int fw = Island.W * 2, fh = Island.H * 2, cur = 0, cells = 0;
            var fSite = new ushort[fw * fh]; var fLo = new short[fw * fh]; var fHi = new short[fw * fh];
            var overlap = new Dictionary<long, int>(); // пары мест, чьи вокселы заняли одну клетку
            Vox.Foot = (b, hi) =>
            {
                int i = Mathf.FloorToInt((b.x - Island.X0) * 2f), k = Mathf.FloorToInt((b.z - Island.Z0) * 2f);
                if (i < 0 || k < 0 || i >= fw || k >= fh) return;
                int j = i + k * fw;
                short lo = (short)Mathf.Clamp(Mathf.RoundToInt(b.y * 100f), -32000, 32000), up = (short)Mathf.Clamp(Mathf.RoundToInt(hi * 100f), -32000, 32000);
                if (fSite[j] == 0) { fSite[j] = (ushort)(cur + 1); fLo[j] = lo; fHi[j] = up; cells++; return; }
                int other = (fSite[j] & 0x7FFF) - 1;
                if (other != cur)
                {
                    fSite[j] |= 0x8000;
                    long key = (long)Mathf.Min(other, cur) << 32 | (uint)Mathf.Max(other, cur);
                    overlap.TryGetValue(key, out int oc); overlap[key] = oc + 1;
                }
                fLo[j] = (short)Mathf.Min(fLo[j], lo); fHi[j] = (short)Mathf.Max(fHi[j], up);
            };
            try { l.BakeFootprints(d, i => cur = i); }
            catch { Vox.Foot = null; throw; }
            // украшения долины (часовая башня, мельница, мосты, фонари…): место, габарит и след частей
            var house = Game.I != null ? Game.I.house : null;
            var extraPlants = new List<IslandFoliage.Plant>(); // кусты, изгороди и валуны долины — растения и камни, как на всём острове
            if (house != null && house.propsRoot != null)
                foreach (Transform c in house.propsRoot)
                {
                    if (c.name == "Куст" || c.name == "Живая изгородь" || c.name == "Валун")
                    {
                        // не «украшение-постройка», а растение карты (как куст или камень в любом другом месте острова)
                        var bb = new Bounds(); bool has = false;
                        foreach (var rr in c.GetComponentsInChildren<Renderer>()) { if (!has) { bb = rr.bounds; has = true; } else bb.Encapsulate(rr.bounds); }
                        if (!has) continue;
                        byte kind = c.name == "Валун" ? IslandFoliage.KindRock : IslandFoliage.KindBush;
                        float len = Mathf.Max(bb.size.x, bb.size.z), wid = Mathf.Min(bb.size.x, bb.size.z);
                        int n = c.name == "Живая изгородь" ? Mathf.Max(1, Mathf.RoundToInt(len / 1.3f)) : 1;
                        var ax = bb.size.x >= bb.size.z ? Vector3.right : Vector3.forward;
                        for (int k = 0; k < n; k++)
                        {
                            var p = bb.center + ax * ((n == 1 ? 0f : (k / (float)(n - 1) - 0.5f)) * (len - 1.2f));
                            extraPlants.Add(new IslandFoliage.Plant { x = p.x, z = p.z, kind = kind, seed = (byte)(VoxelTerrain.Hash(Mathf.RoundToInt(p.x * 4), 7, Mathf.RoundToInt(p.z * 4)) * 255f),
                                yaw = VoxelTerrain.Hash(Mathf.RoundToInt(p.x * 4), 8, Mathf.RoundToInt(p.z * 4)) * 360f, sc = Mathf.Clamp(Mathf.Max(wid, n == 1 ? len : wid) / 1.6f, 0.7f, 1.5f) });
                        }
                        continue;
                    }
                    cur = d.sites.Count + d.valleyProps.Count;
                    var pr = c.GetComponent<PropRecipe>(); // украшение по рецепту — запись сохраняет и рецепт (игра строит по нему)
                    var rec = pr != null ? pr.rec : new VPropRec { x = c.position.x, z = c.position.z, yaw = c.eulerAngles.y };
                    rec.name = c.name; rec.bridge = c.GetComponent<BridgeMark>() != null;
                    bool any = false; var all = new Bounds();
                    foreach (var rr in c.GetComponentsInChildren<Renderer>())
                    {
                        if (rr is ParticleSystemRenderer || !rr.enabled) continue;
                        var b = rr.bounds;
                        if (!any) { all = b; any = true; } else all.Encapsulate(b);
                        for (float fx = b.min.x + 0.25f; fx < b.max.x; fx += 0.5f)
                            for (float fz = b.min.z + 0.25f; fz < b.max.z; fz += 0.5f)
                                Vox.Foot(new Vector3(fx, b.min.y, fz), b.max.y);
                    }
                    if (!any) { if (pr != null) d.valleyProps.Add(rec); continue; }
                    rec.y0 = all.min.y; rec.y1 = all.max.y; rec.bx = all.size.x; rec.bz = all.size.z; rec.cx = all.center.x; rec.cz = all.center.z;
                    d.valleyProps.Add(rec);
                }
            Vox.Foot = null;
            foreach (var kv in overlap) d.overlaps.Add(new OverlapRec { a = (int)(kv.Key >> 32), b = (int)(kv.Key & 0xFFFFFFFF), cells = kv.Value });
            var fb = new byte[fw * fh * 6];
            Buffer.BlockCopy(fSite, 0, fb, 0, fw * fh * 2);
            Buffer.BlockCopy(fLo, 0, fb, fw * fh * 2, fw * fh * 2);
            Buffer.BlockCopy(fHi, 0, fb, fw * fh * 4, fw * fh * 2);
            writer.Write("build.bin", Deflate(fb));
            BakeStaticGeometry(writer, d, hg, l, log);
            log($"КАРТА МИРА след построек: {cells} клеток 0,5 м, украшений долины {d.valleyProps.Count} — {sw.ElapsedMilliseconds} мс");
            // растения острова плитками 64 м: стоят ровно на верху своего столбика; на путях, в воде и в постройках — нет
            sw.Restart();
            var tiles = new List<IslandFoliage.Plant>[IslandFoliage.TilesX * IslandFoliage.TilesZ];
            var gen = new List<IslandFoliage.Plant>();
            int plants = 0, dropped = 0;
            for (int ti = 0; ti < tiles.Length; ti++)
            {
                tiles[ti] = new List<IslandFoliage.Plant>();
                gen.Clear();
                IslandFoliage.GenTile(ti % IslandFoliage.TilesX, ti / IslandFoliage.TilesX, gen);
                foreach (var ep in extraPlants)
                    if (Mathf.FloorToInt((ep.x - Island.X0) / IslandFoliage.Tile) == ti % IslandFoliage.TilesX && Mathf.FloorToInt((ep.z - Island.Z0) / IslandFoliage.Tile) == ti / IslandFoliage.TilesX) gen.Add(ep);
                foreach (var pl0 in gen)
                {
                    var pl = pl0;
                    // не ровно на границе столбиков: в карте место хранится с точностью 1 мм, столбик должен быть однозначен
                    float Snap(float v, float o) { float c = Mathf.Floor((v - o) * 4f); return o + (c + Mathf.Clamp((v - o) * 4f - c, 0.04f, 0.96f)) * 0.25f; }
                    pl.x = Snap(pl.x, Island.X0); pl.z = Snap(pl.z, Island.Z0);
                    int ci = Mathf.FloorToInt((pl.x - Island.X0) * 4f), ck = Mathf.FloorToInt((pl.z - Island.Z0) * 4f);
                    if (ci < 0 || ck < 0 || ci >= CX || ck >= CZ) { dropped++; continue; }
                    float g = -2f + allTop[ci + ck * CX] * 0.25f;
                    int sv = allSurf[ci + ck * CX] & 31;
                    bool reed = pl.kind == IslandFoliage.KindReed, small = reed || pl.kind == IslandFoliage.KindFlowers;
                    if (!small && IslandFoliage.OnWaySurf(sv) || g < -0.3f && !reed) { dropped++; continue; }
                    int fi = Mathf.FloorToInt((pl.x - Island.X0) * 2f), fk = Mathf.FloorToInt((pl.z - Island.Z0) * 2f);
                    if (fSite[fi + fk * fw] != 0 && fHi[fi + fk * fw] * 0.01f > g + 0.3f) { dropped++; continue; }
                    pl.y = g - (pl.kind == IslandFoliage.KindRock ? 0.3f : small ? 0.05f : 0f);
                    tiles[ti].Add(pl);
                }
                plants += tiles[ti].Count;
            }
            // лесная подстилка — только под кронами: тёмная земля без деревьев над ней ничем не объяснима
            sw.Restart();
            int litterOff = 0, litterOn = 0;
            {
                var canopy = new byte[Island.W * Island.H]; // 1 м: 2 — под кроной, 1 — у края кроны
                void Crown(float x, float z, float r)
                {
                    int i0 = Mathf.FloorToInt(x - r - Island.X0), i1 = Mathf.CeilToInt(x + r - Island.X0), k0 = Mathf.FloorToInt(z - r - Island.Z0), k1 = Mathf.CeilToInt(z + r - Island.Z0);
                    for (int k = Mathf.Max(0, k0); k <= Mathf.Min(Island.H - 1, k1); k++)
                        for (int i = Mathf.Max(0, i0); i <= Mathf.Min(Island.W - 1, i1); i++)
                        {
                            float dd = new Vector2(Island.X0 + i + 0.5f - x, Island.Z0 + k + 0.5f - z).magnitude;
                            byte v = dd < r * 0.8f ? (byte)2 : dd < r * 1.25f ? (byte)1 : (byte)0;
                            if (v > canopy[i + k * Island.W]) canopy[i + k * Island.W] = v;
                        }
                }
                foreach (var tl in tiles) foreach (var pl in tl) if (IslandFoliage.IsTree(pl.kind)) Crown(pl.x, pl.z, 2.1f * pl.sc);
                foreach (var tr in d.valleyTrees) Crown(tr.x, tr.z, 2.3f * tr.s);
                const int SGrass = 0, SForest = 7, SElder = 17, SWild = 10;
                for (int ck = 0; ck < CZ; ck++)
                    for (int ci = 0; ci < CX; ci++)
                    {
                        int j = ci + ck * CX; int sv = allSurf[j] & 31, hi = allSurf[j] & ~31;
                        int cv = canopy[Mathf.Min(Island.W - 1, ci >> 2) + Mathf.Min(Island.H - 1, ck >> 2) * Island.W];
                        float hsh = VoxelTerrain.Hash(ci, 97, ck);
                        if ((sv == SForest || sv == SElder) && (cv == 0 || cv == 1 && hsh < 0.5f)) { allSurf[j] = (byte)(hi | (hsh < 0.12f ? SWild : SGrass)); litterOff++; }
                        else if (sv == SGrass && (cv == 2 && hsh < 0.55f || cv == 1 && hsh < 0.18f)) { allSurf[j] = (byte)(hi | SForest); litterOn++; }
                    }
            }
            long bytes = 0;
            for (int rz = 0; rz < RZ; rz++)
                for (int rx = 0; rx < RX; rx++)
                {
                    for (int kk = 0; kk < Region; kk++)
                        for (int ii = 0; ii < Region; ii++)
                        {
                            int gi = rx * Region + ii, gk = rz * Region + kk;
                            bool inside = gi < CX && gk < CZ;
                            top[ii + kk * Region] = inside ? allTop[gi + gk * CX] : (short)0; surfB[ii + kk * Region] = inside ? allSurf[gi + gk * CX] : (byte)0;
                        }
                    parts.Add(EncodeRegion(rx, rz, top, surfB, hg));
                }
            writer.Write("ground.bin", stream =>
            {
                using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
                w.Write(parts.Count);
                int off = 0;
                w.Write(off);
                foreach (var p in parts) { off += p.Length; w.Write(off); }
                foreach (var p in parts) { w.Write(p); bytes += p.Length; }
            });
            log($"КАРТА МИРА земля: {RX * RZ} кусков, {bytes / 1024} КБ — {groundMs + sw.ElapsedMilliseconds} мс; подстилка под кронами: убрано {litterOff}, добавлено {litterOn} столбиков");
            sw.Restart();
            var pb = WritePlants(tiles);
            writer.Write("plants.bin", pb);
            log($"КАРТА МИРА растения: {plants} (убрано с путей, воды и построек {dropped}), {pb.Length / 1024} КБ — {sw.ElapsedMilliseconds} мс");
            d.plants = plants;
            // Запекаем сетки по тем же квантованным данным, которые прочитает игра.
            WriteFoliage(writer, ReadPackedPlants(pb, plants), pb, log);

            return d;
        }
    }
}

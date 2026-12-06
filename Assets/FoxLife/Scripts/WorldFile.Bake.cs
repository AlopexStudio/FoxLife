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
        /// Папку потом копируют в <c>Assets/StreamingAssets/World</c> — дальше игра живёт по карте.
        /// </summary>
        public static void Bake(string dir, VoxelTerrain t, Landmarks l, Action<string> log)
        {
            Directory.CreateDirectory(dir);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var d = new WorldJson { baked = DateTime.Now.ToString("yyyy-MM-dd HH:mm") };
            Landmarks.EnsurePlan();
            var trams = WorldGraph.Trams;
            Landmarks.BakeInto(d, l);
            for (int ri = 0; ri < Island.Roads.Length; ri++)
                d.roads.Add(new PathRec { name = Island.RoadNames[ri], p = Flat(Island.Roads[ri]), y = Island.RoadHeights[ri] });
            foreach (var w in Island.Waterways)
                d.waterways.Add(new WayRec { name = w.name, mouth = w.mouth, p = Flat(w.p), surf = w.surf, half0 = w.half0, half1 = w.half1, depth = w.depth, length = w.length, spring = w.spring });
            foreach (var tl in trams)
            {
                var r = new TramRec { name = tl.name, r = tl.color.r, g = tl.color.g, b = tl.color.b, acc = tl.acc, mode = tl.mode, inValley = tl.inValley, pts = new float[tl.pts.Length * 3] };
                for (int i = 0; i < tl.pts.Length; i++) { r.pts[i * 3] = tl.pts[i].x; r.pts[i * 3 + 1] = tl.pts[i].y; r.pts[i * 3 + 2] = tl.pts[i].z; }
                foreach (var s in tl.stations) r.stations.Add(new StationRec { name = s.name, s = s.s, x = s.pos.x, y = s.pos.y, z = s.pos.z, dx = s.dir.x, dz = s.dir.y });
                d.trams.Add(r);
            }
            foreach (var lot in WorldPlan.Lots)
                d.lots.Add(new LotRec { kind = lot.kind, home = lot.home, site = lot.site, future = lot.future, use = lot.use, x0 = lot.x0, z0 = lot.z0, x1 = lot.x1, z1 = lot.z1, x = lot.c.x, z = lot.c.y, yaw = lot.yaw, hw = lot.hw, front = lot.front, back = lot.back, doorX = lot.door.x, doorZ = lot.door.y });
            int objs = 0, empty = 0;
            foreach (var s in d.sites) { objs += s.objs.Count; if (s.objs.Count == 0 && s.kind != "Platform" && s.kind != "BridgeDeck") empty++; }
            File.WriteAllText(Path.Combine(dir, "world.json"), JsonUtility.ToJson(d));
            log($"КАРТА МИРА план: мест {d.sites.Count}, записей сборок {objs} (мест без сборки {empty}), домов {d.homes.Count}, участков {d.lots.Count}, дорог {d.roads.Count}, тропинок {d.lanes.Count}, линий {d.trams.Count} — {sw.ElapsedMilliseconds} мс");

            // высота острова по сетке 1 м и зоны по сетке 2 м
            sw.Restart();
            var hg = new short[HW * HH];
            for (int k = 0; k < HH; k++)
                for (int i = 0; i < HW; i++)
                    hg[i + k * HW] = (short)Mathf.Clamp(Mathf.RoundToInt(Island.IslandHeight(Island.X0 + i, Island.Z0 + k) * 100f), short.MinValue, short.MaxValue);
            var hb = new byte[hg.Length * 2];
            Buffer.BlockCopy(hg, 0, hb, 0, hb.Length);
            File.WriteAllBytes(Path.Combine(dir, "height.bin"), Deflate(hb));
            var zg = new byte[ZW * ZH];
            for (int k = 0; k < ZH; k++)
                for (int i = 0; i < ZW; i++)
                    zg[i + k * ZW] = (byte)Island.ZoneAt(Island.X0 + i * 2f, Island.Z0 + k * 2f);
            File.WriteAllBytes(Path.Combine(dir, "zone.bin"), Deflate(zg));
            log($"КАРТА МИРА высоты и зоны — {sw.ElapsedMilliseconds} мс");

            // вид поверхности каждого столбика
            sw.Restart();
            var buf = new byte[Region * Region];
            var parts = new List<byte[]>();
            for (int rz = 0; rz < RZ; rz++)
                for (int rx = 0; rx < RX; rx++)
                {
                    t.BakeSurf(rx * Region, rz * Region, Region, buf);
                    parts.Add(Deflate(buf));
                }
            long bytes = 0;
            using (var w = new BinaryWriter(File.Create(Path.Combine(dir, "surf.bin"))))
            {
                w.Write(parts.Count);
                int off = 0;
                w.Write(off);
                foreach (var p in parts) { off += p.Length; w.Write(off); }
                foreach (var p in parts) { w.Write(p); bytes += p.Length; }
            }
            log($"КАРТА МИРА вид земли: {RX * RZ} кусков, {bytes / 1024} КБ — {sw.ElapsedMilliseconds} мс");
        }
    }
}

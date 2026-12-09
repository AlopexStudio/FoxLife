using System;
using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Тропы острова по трафику (<see cref="Traffic"/>): кто, куда и как часто ходит — и где от этого протоптались тропы.
    /// <list type="bullet">
    /// <item>Из каждого дома — на площадь своего поселения (каждый день); с хутора — в ближайшее поселение (через день);</item>
    /// <item>из поселений — к станциям трамвая, причалам шаров, к гавани и мосткам, к местам для прогулок
    ///   (часовня, маяк, сакура, каменные круги, стоянки) — у каждого места свой «вес»: к стоянке ходят редко,
    ///   и тропы к ней может не быть совсем (примятая трава).</item>
    /// </list>
    /// Цена шага — время пешком (Тоблер), по пашне и чужим дворам — в обход, через ручей — где уже есть переправа,
    /// по протоптанному — дешевле. Ширина каждой тропы и улицы — от трафика.
    /// </summary>
    public partial class Landmarks
    {
        /// <summary>Растр трафика троп (сетка 2 м) — при запекании, для карты и проверок.</summary>
        public static float[] TrailT;
        public static Traffic.Grid TrailGrid;
        /// <summary>Поездки (для журнала и карты): откуда, куда, зачем, сколько раз в день.</summary>
        public static readonly List<(Vector2 a, Vector2 b, string why, float w, bool ok)> TripLog = new List<(Vector2, Vector2, string, float, bool)>();

        /// <summary>Сколько раз в день лисички ходят к месту (по его названию); 0 — место не цель прогулок.</summary>
        static float SpotWeight(string name)
        {
            if (name.StartsWith("к станции")) return 2.5f;
            if (name.StartsWith("к причалу шаров")) return 0.8f;
            if (name.Contains("Часовня") || name.Contains("часовня")) return 0.7f;
            if (name.Contains("Каменный круг на нагорье")) return 0.2f;
            if (name.Contains("Каменный круг") || name.Contains("круг")) return 0.25f;
            if (name.Contains("Башня волшебника") || name.Contains("башня")) return 0.35f;
            if (name.Contains("Стоянка") || name.Contains("стоянка")) return 0.12f;
            if (name.Contains("гавань")) return 3f;
            if (name.Contains("рынок")) return 1.5f;
            if (name.Contains("ферма")) return 1f;
            if (name.Contains("сакура")) return 0.8f;
            if (name.Contains("пляж")) return 0.8f;
            if (name.Contains("маяк")) return 0.5f;
            if (name.Contains("обсерватория")) return 0.5f;
            if (name.Contains("кристаллы")) return 0.4f;
            if (name.Contains("руины")) return 0.3f;
            if (name.Contains("родник")) return 0.1f;
            return 0f;
        }

        /// <summary>Общественное место: куда ходят (вход), как часто из одного дома (в день, вблизи) и как быстро охота
        /// идти туда пропадает с расстоянием (D, м пути).</summary>
        struct Place { public string name; public Vector2 p; public float w, D; }

        /// <summary>Вес общественного места по виду постройки (вблизи, проходов в день из одного дома) и дальность охоты.</summary>
        static bool PlaceKind(string kind, out float w, out float D)
        {
            switch (kind)
            {
                case "MarketStall": w = 0.8f; D = 600f; return true;  // рынок — каждый день за едой
                case "Fountain": case "ClockTower": w = 0.5f; D = 350f; return true; // площадь с фонтаном и часами — встречи, новости
                case "DomeHall": w = 0.4f; D = 600f; return true;     // Совет и книги
                case "Well": w = 0.7f; D = 110f; return true;         // колодец — за водой, только соседи
                case "Chapel": w = 0.35f; D = 500f; return true;
                case "Windmill": case "Barn": w = 0.4f; D = 300f; return true; // работа: мельница, амбар
                case "Pier": w = 0.4f; D = 400f; return true;         // рыбалка
                case "Lighthouse": case "Observatory": w = 0.12f; D = 600f; return true; // работа немногих
                case "HotSpring": w = 0.2f; D = 500f; return true;
                case "GiantBlossom": w = 0.2f; D = 600f; return true;
                case "Gazebo": w = 0.08f; D = 500f; return true;
                case "WizardTower": case "Ruins": w = 0.06f; D = 500f; return true;
                case "StoneCircle": w = 0.05f; D = 500f; return true;
                case "Campsite": w = 0.04f; D = 500f; return true;
                case "Spring": w = 0.03f; D = 300f; return true;
                case "Crystals": w = 0.05f; D = 500f; return true;
            }
            w = 0; D = 0; return false;
        }

        /// <summary>Вес общественного участка долины.</summary>
        static bool LotPlace(LotKind k, out float w, out float D)
        {
            switch (k)
            {
                case LotKind.School: w = 1.0f; D = 700f; return true;  // школа нужна всем лисятам — главная цель
                case LotKind.Market: w = 0.8f; D = 600f; return true;
                case LotKind.Cafe: w = 0.6f; D = 400f; return true;
                case LotKind.Square: w = 0.5f; D = 350f; return true;
                case LotKind.Library: w = 0.4f; D = 500f; return true;
                case LotKind.Park: w = 0.4f; D = 300f; return true;
                case LotKind.Workshop: w = 0.3f; D = 300f; return true;
                case LotKind.Observatory: w = 0.12f; D = 600f; return true;
                case LotKind.Camp: w = 0.06f; D = 500f; return true;
            }
            w = 0; D = 0; return false;
        }

        const float VisitW = 0.08f, VisitD = 130f, Floor = 0.001f; // в гости: к соседу — часто, на другой конец острова — почти никогда, но не ноль

        /// <summary>
        /// Все пути острова — из поездок (Traffic): из каждого дома в каждый (в гости) и из каждого дома к общественным
        /// местам (школа, рынок, кафе, колодец, работа, места прогулок), с весом места и затуханием по длине пути
        /// (к далёкому ходят реже, но не никогда); трамвай и шар — быстрее ног (тропы к станциям появляются сами).
        /// Пустые участки не участвуют. Протаптывание — в несколько проходов. Из растра трафика: дороги (большой
        /// трафик), тропы, улицы Лисьей Долины и площади — где сходятся пути к рынку, фонтану, часам.
        /// Возвращает дома, к которым не дойти.
        /// </summary>
        static List<WorldGraph.Home> PlanTrails()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var gd = new Traffic.Grid(Island.X0, Island.Z0, Island.W, Island.H, 2f);
            int n = gd.w * gd.h;
            var h = new float[n]; var fac = new float[n]; var wet = new bool[n]; var paved = new bool[n]; var river = new bool[n];
            float snowLine = Island.SnowLine;
            // ---------- кто живёт и куда ходят ----------
            var homes = new List<(Vector2 door, WorldGraph.Home home, string name)>();
            foreach (var hm in WorldGraph.Homes)
            {
                if (hm.kind == HouseKind.Stilt) continue; // дома на сваях — с общего настила (его конец — ниже)
                homes.Add((hm.door, hm, "дом"));
            }
            foreach (var (pe, dir) in walkEnds) homes.Add((pe, null, "мостки")); // настилы деревни на сваях — её «двери» на сушу
            for (int li = 0; li < Town.Lots.Length; li++)
            {
                var l = Town.Lots[li];
                if (l.removed || l.kind != LotKind.Home || l.template < 0) continue; // пустой участок — заготовка, не дом
                homes.Add((LotDoor(l), null, l.name));
            }
            var places = new List<Place>();
            foreach (var st in sites)
            {
                if (!PlaceKind(st.kind, out float w, out float D)) continue;
                // рядом одинаковые постройки (прилавки рынка, друзы) — одно место
                bool dup = false;
                for (int i = 0; i < places.Count; i++) if (places[i].name == st.kind && (places[i].p - st.p).sqrMagnitude < 400f) { dup = true; break; }
                if (dup) continue;
                places.Add(new Place { name = st.kind, p = st.p, w = w, D = D });
            }
            for (int li = 0; li < Town.Lots.Length; li++)
            {
                var l = Town.Lots[li];
                if (l.removed || !LotPlace(l.kind, out float w, out float D)) continue;
                places.Add(new Place { name = l.name, p = LotDoor(l), w = w, D = D });
            }
            foreach (var kv in Spots)
            {
                // места без постройки (гавань, пляж, ферма): тоже цели
                float w = 0f, D = 400f;
                if (kv.Key == "гавань") w = 0.5f; else if (kv.Key == "пляж") w = 0.3f; else if (kv.Key == "ферма") w = 0.4f;
                if (w > 0f) places.Add(new Place { name = kv.Key, p = DryNear(kv.Value), w = w, D = D });
            }
            // ---------- сетка: высоты и цена земли ----------
            var door = new bool[n];
            void Door(Vector2 p, float r)
            {
                int c0 = gd.Cell(p), ci = c0 % gd.w, ck = c0 / gd.w, rr = Mathf.CeilToInt(r / gd.step);
                for (int dk = -rr; dk <= rr; dk++) for (int di = -rr; di <= rr; di++)
                    {
                        int ii = ci + di, kk = ck + dk;
                        if (ii >= 0 && kk >= 0 && ii < gd.w && kk < gd.h && (di * di + dk * dk) * gd.step * gd.step <= r * r) door[ii + kk * gd.w] = true;
                    }
            }
            foreach (var hm in homes) Door(hm.door, 2.6f);
            foreach (var pl in places) Door(pl.p, 4f);
            // дворы домов острова: вокруг дома (кроме стороны двери) — свой двор
            var yard = new bool[n];
            foreach (var hm in WorldGraph.Homes)
            {
                if (hm.kind == HouseKind.Stilt) continue;
                var face = (hm.door - hm.p).normalized; float R = hm.r + 3.5f;
                int c0 = gd.Cell(hm.p), ci = c0 % gd.w, ck = c0 / gd.w, rr = Mathf.CeilToInt(R / gd.step);
                for (int dk = -rr; dk <= rr; dk++) for (int di = -rr; di <= rr; di++)
                    {
                        int ii = ci + di, kk = ck + dk; if (ii < 0 || kk < 0 || ii >= gd.w || kk >= gd.h) continue;
                        var q = gd.P(ii + kk * gd.w) - hm.p;
                        if (q.magnitude < R && Vector2.Dot(q, face) < hm.r * 0.6f) yard[ii + kk * gd.w] = true;
                    }
            }
            for (int idx = 0; idx < n; idx++)
            {
                float x = gd.X(idx % gd.w), z = gd.Z(idx / gd.w);
                float cd = Island.CoastDist(x, z);
                if ((cd < 0.5f && Island.SeaIsletAt(x, z) < 0) || Island.LakeDist(x, z) < 1.02f) { fac[idx] = float.PositiveInfinity; continue; }
                float y = Town.Height(x, z); h[idx] = y;
                bool isRiver = cd >= 15f && Island.RiverDist(x, z) < Island.RiverHalf(z) + 0.4f;
                if (y < -0.3f && !door[idx] && !isRiver) { fac[idx] = float.PositiveInfinity; continue; }
                // мосты, которые поселения уже построили через реку
                bool onBridge = false;
                foreach (var b in bridgeSpans)
                {
                    var q = new Vector2(x, z) - b.c;
                    if (Mathf.Abs(Vector2.Dot(q, b.dir)) < b.len * 0.5f + 3f && Mathf.Abs(Vector2.Dot(q, new Vector2(b.dir.y, -b.dir.x))) < b.width * 0.5f)
                    {
                        onBridge = true;
                        h[idx] = Mathf.Max(Town.Height(b.c.x + b.dir.x * b.len * 0.5f, b.c.y + b.dir.y * b.len * 0.5f), Town.Height(b.c.x - b.dir.x * b.len * 0.5f, b.c.y - b.dir.y * b.len * 0.5f)); // по настилу, а не по дну
                        break;
                    }
                }
                if (onBridge) { paved[idx] = true; fac[idx] = 1f; continue; }
                float f = 1f;
                if (BlockClearance(x, z) < 0.35f && !door[idx]) { fac[idx] = float.PositiveInfinity; continue; }
                // через реку — где переходят многие, там и мост (Cross ставит его после): дорого, но можно; у моря — нельзя
                if (Island.RiverDist(x, z) < Island.RiverHalf(z) + 0.4f) { if (cd < 15f) { fac[idx] = float.PositiveInfinity; continue; } river[idx] = true; wet[idx] = true; }
                if (Island.WaterNear(x, z, out float half) < half + 0.4f || Town.CreekDist(x, z) < Town.Creek.half + 0.3f) wet[idx] = true;
                float rd = WorldGraph.RailDist(x, z, out float ry, out int mode);
                if (rd < WorldGraph.RailHalf + 0.6f)
                {
                    // переезд: рельсы не стена через весь остров — перейти можно, но неудобно (через насыпь или выемку — тем
                    // более), поэтому переходы собираются в нескольких местах, а землю там выровняют под тропу
                    if (mode == 0) f *= Mathf.Abs(ry - y) > 0.5f ? 6f : 3f;
                    else if (mode == 1 && ry - y < 3.2f) { fac[idx] = float.PositiveInfinity; continue; } // под виадуком — только где высоко
                }
                var zn = Island.ZoneAt(x, z);
                if (zn == Zone.Fields)
                {
                    int id = Island.FieldCell(x, z, out float border, out Vector2 site);
                    if (border > 1.4f && HamletEdge(x, z) > 0f && Island.FieldInfo(id, site).x <= 0.15f) f *= 3f; // пашню не топчут — по межам
                }
                else if (zn == Zone.Elderwood || zn == Zone.Mosslight) f *= 1.2f;
                else if (zn == Zone.Crystal) f *= 1.1f;
                if (y > snowLine) f *= 1.35f;
                int lid = Town.LotIdAt(x, z);
                if (lid >= 0 && !door[idx] && !EmptyLot(Town.Lots[lid])) f *= 20f; // чужие дворы — в обход (участок — свой двор, а не проход); пустой участок — луг
                if (yard[idx] && !door[idx]) f *= 4f; // за домом и сбоку — двор, огород: туда не ходят насквозь
                fac[idx] = f;
            }
            Debug.Log($"FoxLife: тропы: сетка {gd.w}×{gd.h} — {sw.ElapsedMilliseconds} мс; домов {homes.Count}, мест {places.Count}");
            float Tob(float s) { s = Mathf.Abs(s); return 0.5f * (Mathf.Exp(3.5f * (s + 0.05f)) + Mathf.Exp(3.5f * Mathf.Abs(s - 0.05f))) / 1.1912f; }
            var F = new float[n];
            Traffic.Grid.Cost cost = (a, b, len) =>
            {
                float fb = fac[b];
                if (float.IsInfinity(fb)) return float.PositiveInfinity;
                float sl = Mathf.Abs(h[b] - h[a]) / len;
                if (sl > 0.95f && !(paved[a] || paved[b]) && !(river[a] || river[b])) return float.PositiveInfinity; // обрыв — в обход (к настилу моста и к воде под будущим мостом — можно)
                float c = len * fb * Tob(sl) * (sl > 0.45f ? 1f + 4f * (sl - 0.45f) : 1f);
                if (wet[b] && !wet[a]) c += river[b] ? 150f : 60f; // ручей вброд, реку — мостом: где уже переходят (там и встанет мост)
                if (wet[b]) c *= 4f; // и по воде вдоль русла не бредут: переходят поперёк
                // по протоптанному идти легче (притяжение троп): чуть в сторону к общей тропе — лучше, чем своя по траве
                return c * (1f - 0.45f * (1f - Mathf.Exp(-F[b] / 2f)));
            };
            // ---------- переезды: трамвай и шары быстрее ног ----------
            var extra = new Dictionary<int, List<(int, float)>>();
            void Link(Vector2 a, Vector2 b, float c)
            {
                int ca = gd.Cell(a), cb = gd.Cell(b);
                if (!extra.TryGetValue(ca, out var la)) extra[ca] = la = new List<(int, float)>();
                if (!extra.TryGetValue(cb, out var lb)) extra[cb] = lb = new List<(int, float)>();
                la.Add((cb, c)); lb.Add((ca, c));
            }
            var stationAt = new Dictionary<string, Vector2>();
            foreach (var (name, p) in pendingLanes) if (name.StartsWith("к станции «")) stationAt[name.Substring(11).TrimEnd('»')] = p;
            foreach (var t in WorldGraph.Trams)
                for (int i = 0; i + 1 < t.stations.Count; i++)
                    if (stationAt.TryGetValue(t.stations[i].name, out var a) && stationAt.TryGetValue(t.stations[i + 1].name, out var b))
                    {
                        Door(a, 3f); Door(b, 3f);
                        Link(a, b, Mathf.Abs(t.stations[i + 1].s - t.stations[i].s) * 0.15f + 40f); // ехать впятеро быстрее, плюс ожидание
                    }
            var ports = new List<Vector2>();
            foreach (var (name, p) in pendingLanes) if (name.StartsWith("к причалу шаров")) { ports.Add(p); Door(p, 3f); }
            foreach (var bl in WorldGraph.Balloons)
            {
                Vector2 A = new Vector2(bl.a.x, bl.a.z), B = new Vector2(bl.b.x, bl.b.z), pa = A, pb = B; float da = 1e9f, db = 1e9f;
                foreach (var q in ports) { if ((q - A).sqrMagnitude < da) { da = (q - A).sqrMagnitude; pa = q; } if ((q - B).sqrMagnitude < db) { db = (q - B).sqrMagnitude; pb = q; } }
                Link(pa, pb, (B - A).magnitude * 0.2f + 60f);
            }
            // ---------- поездки и протаптывание ----------
            var hc = new int[homes.Count]; for (int i = 0; i < homes.Count; i++) hc[i] = gd.Cell(homes[i].door);
            var pc = new int[places.Count]; for (int i = 0; i < places.Count; i++) pc[i] = gd.Cell(places[i].p);
            var T = new float[n];
            var lost = new List<WorldGraph.Home>();
            var keep = new HashSet<int>(); foreach (int c in hc) keep.Add(c); foreach (int c in pc) keep.Add(c);
            TripLog.Clear();
            var logged = new List<(Vector2 a, Vector2 b, string why, float w, bool ok)>();
            float Decay(float c, float D) => 1f / (1f + (c / D) * (c / D)) + Floor;
            // задуманные улицы поселений (и долины) — общественный простор между домами: на первом проходе по ним
            // идти чуть легче, как по протоптанному (пути ими пользуются, если удобно, но не обязаны)
            for (int idx = 0; idx < n; idx++)
            {
                float x = gd.X(idx % gd.w), z = gd.Z(idx / gd.w);
                if (TownNear(x - 2f, z - 2f, 4f) && StreetEdgePlanned(x, z, 3f) < 0f) F[idx] = 4f;
                else if (x > Town.VMinX && x < Town.VMinX + Town.VW && z > Town.VMinZ && z < Town.VMinZ + Town.VH)
                    foreach (var l in Town.StreetHints) if (l.Dist(x, z) < l.half) { F[idx] = 4f; break; }
            }
            for (int it = 0; it < 3; it++)
            {
                if (it == 2)
                {
                    // переправы: лисички сначала переходили воду где придётся; там, где переходили больше всего
                    // (самое оживлённое место в округе 30 м), ставят мост — и дальше все идут к мостам, а не вброд
                    // (иначе тропа вдоль ручья петляла через каждую излучину, а рядом с мостом шла вторая переправа)
                    var lab = new int[n]; var peaks = new List<(int c, float t, int id)>(); var q = new Queue<int>(); int nid = 0;
                    for (int s0 = 0; s0 < n; s0++)
                    {
                        if (!wet[s0] || door[s0] || paved[s0] || T[s0] <= 0f || lab[s0] != 0) continue;
                        int best = s0; nid++; lab[s0] = nid; q.Enqueue(s0);
                        while (q.Count > 0)
                        {
                            int c = q.Dequeue(); if (T[c] > T[best]) best = c;
                            int ci = c % gd.w, ck = c / gd.w;
                            for (int dk = -1; dk <= 1; dk++) for (int di = -1; di <= 1; di++)
                                {
                                    int ii = ci + di, kk = ck + dk; if (ii < 0 || kk < 0 || ii >= gd.w || kk >= gd.h) continue;
                                    int nn = ii + kk * gd.w;
                                    if (wet[nn] && !door[nn] && !paved[nn] && T[nn] > 0f && lab[nn] == 0) { lab[nn] = nid; q.Enqueue(nn); }
                                }
                        }
                        peaks.Add((best, T[best], nid));
                    }
                    peaks.Sort((a, b) => b.t.CompareTo(a.t));
                    var kept = new List<(int c, float t, int id)>();
                    foreach (var pk in peaks)
                    {
                        bool close = false; var pp = gd.P(pk.c);
                        foreach (var k in kept) if ((gd.P(k.c) - pp).sqrMagnitude < 3600f) { close = true; break; }
                        if (!close) kept.Add(pk);
                    }
                    // переправа — сам след перехода через всю ширину воды (клетки этой переправы с заметным трафиком
                    // в 25 м от самого оживлённого места, на клетку шире), остальная вода — нет
                    var ford = new bool[n];
                    foreach (var k in kept)
                    {
                        var kp = gd.P(k.c);
                        for (int i = 0; i < n; i++)
                        {
                            if (lab[i] != k.id || T[i] < k.t * 0.3f || (gd.P(i) - kp).sqrMagnitude > 625f) continue;
                            int ci = i % gd.w, ck = i / gd.w;
                            for (int dk = -1; dk <= 1; dk++) for (int di = -1; di <= 1; di++)
                                {
                                    int ii = ci + di, kk = ck + dk;
                                    if (ii >= 0 && kk >= 0 && ii < gd.w && kk < gd.h) ford[ii + kk * gd.w] = true;
                                }
                        }
                    }
                    int closed = 0;
                    for (int i = 0; i < n; i++)
                        if (wet[i] && !door[i] && !paved[i] && !ford[i] && !float.IsInfinity(fac[i])) { fac[i] = float.PositiveInfinity; closed++; }
                    Debug.Log($"FoxLife: тропы: переправ {kept.Count} (из {peaks.Count}), вода без переправы закрыта ({closed} клеток)");
                }
                if (it > 0)
                {
                    // притяжение — от протоптанного на прошлом проходе, слегка размытое (соседние в шаг тропы сливаются)
                    for (int i = 0; i < n; i++) F[i] = 0f;
                    for (int k = 1; k < gd.h - 1; k++)
                        for (int i = 1; i < gd.w - 1; i++)
                        {
                            int idx = i + k * gd.w; float t0 = T[idx]; if (t0 <= 0f) continue;
                            F[idx] += t0 * 0.5f;
                            F[idx - 1] += t0 * 0.125f; F[idx + 1] += t0 * 0.125f; F[idx - gd.w] += t0 * 0.125f; F[idx + gd.w] += t0 * 0.125f;
                        }
                }
                Array.Clear(T, 0, n);
                lost.Clear();
                int nth = Mathf.Clamp(Environment.ProcessorCount, 1, 8);
                var Tt = new float[nth][]; var lostT = new List<WorldGraph.Home>[nth]; var logT = new List<(Vector2 a, Vector2 b, string why, float w, bool ok)>[nth];
                var ths = new System.Threading.Thread[nth]; Exception thErr = null; int pass = it;
                for (int th = 0; th < nth; th++)
                {
                    int me = th;
                    Tt[me] = new float[n]; lostT[me] = new List<WorldGraph.Home>(); logT[me] = new List<(Vector2 a, Vector2 b, string why, float w, bool ok)>();
                    var g = me == 0 ? gd : new Traffic.Grid(Island.X0, Island.Z0, Island.W, Island.H, 2f);
                    ths[me] = new System.Threading.Thread(() =>
                    {
                        try { Walk(me, nth, g, Tt[me], new float[n], lostT[me], logT[me], pass); }
                        catch (Exception e) { thErr = e; }
                    }, 64 << 20);
                    ths[me].Start();
                }
                foreach (var t0 in ths) t0.Join();
                if (thErr != null) throw thErr;
                for (int th = 0; th < nth; th++) { var a = Tt[th]; for (int i = 0; i < n; i++) T[i] += a[i]; lost.AddRange(lostT[th]); if (pass == 2) logged.AddRange(logT[th]); }
                Debug.Log($"FoxLife: тропы: проход {it + 1} — {sw.ElapsedMilliseconds} мс ({nth} потоков)");
            }
            void Walk(int me, int nth, Traffic.Grid gd, float[] T, float[] acc, List<WorldGraph.Home> lost, List<(Vector2 a, Vector2 b, string why, float w, bool ok)> logged, int it)
            {
                for (int si = me; si < homes.Count; si += nth)
                {
                    gd.Dijkstra(hc[si], cost, extra);
                    // в гости — к каждому дому (пара — один раз, но ходят в обе стороны), к каждому месту
                    for (int ti = si + 1; ti < homes.Count; ti++)
                    {
                        float c = gd.Dist(hc[ti]); if (float.IsInfinity(c)) continue;
                        float w = 2f * VisitW * Decay(c, VisitD);
                        acc[hc[ti]] += w;
                        if (it == 2 && w > 0.2f && logged.Count < 400 / nth) logged.Add((homes[si].door, homes[ti].door, "в гости", w, true));
                    }
                    bool any = false;
                    for (int pi = 0; pi < places.Count; pi++)
                    {
                        float c = gd.Dist(pc[pi]); if (float.IsInfinity(c)) continue;
                        any = true;
                        float w = places[pi].w * Decay(c, places[pi].D);
                        acc[pc[pi]] += w;
                        if (it == 2 && w > 0.15f && logged.Count < 900 / nth) logged.Add((homes[si].door, places[pi].p, "к месту «" + places[pi].name + "»", w, true));
                    }
                    if (!any && homes[si].home != null) lost.Add(homes[si].home);
                    // вес целей — вдоль путей к ним (от дальних клеток к источнику): трафик каждой клетки пути
                    var order = gd.Order;
                    for (int oi = order.Count - 1; oi > 0; oi--)
                    {
                        int c = order[oi]; float a = acc[c]; if (a <= 0f) continue;
                        T[c] += a; int par = gd.Parent(c);
                        if (par >= 0)
                        {
                            acc[par] += a;
                            // шаг по диагонали — тропа идёт и через соседнюю клетку (линия растра без разрывов)
                            int di = c % gd.w - par % gd.w, dk = c / gd.w - par / gd.w;
                            if (di != 0 && dk != 0 && Mathf.Abs(di) + Mathf.Abs(dk) == 2) T[par + di] += a * 0.5f;
                        }
                        acc[c] = 0f;
                    }
                    if (order.Count > 0) { T[order[0]] += acc[order[0]]; acc[order[0]] = 0f; }
                }
            }
            foreach (var lg in logged) TripLog.Add(lg);
            TrailT = T; TrailGrid = gd;
            // ---------- площади: где сходятся пути к рынку, фонтану, часам — а не «потому что так задумано» ----------
            ReshapePlazas(gd, T);
            // ---------- сеть: дороги (большой трафик), тропы, улицы долины ----------
            var chains = Traffic.Network(gd, T, Traffic.Visible, keep, 10f, 200, c => float.IsInfinity(fac[c]) || yard[c] || fac[c] >= 4f);
            WorldGraph.Lanes.Clear();
            var roadLegs = new List<(List<Vector2> p, List<float> t, string name)>();
            var valley = new List<Town.Line>();
            int seed = 0;
            foreach (var ch in chains)
            {
                if (ch.T < Traffic.Visible) continue; // хвост скелета, где почти не ходят, — не тропа
                var mid = ch.p[ch.p.Count / 2];
                bool inValley = mid.x > Town.VMinX && mid.x < Town.VMinX + Town.VW && mid.y > Town.VMinZ && mid.y < Town.VMinZ + Town.VH;
                bool town = inValley || TownNear(mid.x - 2f, mid.y - 2f, 4f);
                if (ch.T >= RoadT && !town)
                {
                    string nm = inValley ? "улица Лисьей Долины" : RoadNameNear(mid);
                    roadLegs.Add((new List<Vector2>(ch.p), new List<float>(ch.t), nm));
                }
                else AddTrail(ch.p, ch.t, ch.T, seed++);
                if (inValley) valley.Add(new Town.Line(Mathf.Max(0.8f, Traffic.Half(ch.T)), ch.T < 15f, Routes.Resample(new List<Vector2>(ch.p), 1.5f)));
            }
            Island.SetRoadNet(roadLegs);
            if (valley.Count > 0) Town.SetStreets(valley.ToArray());
            // концы троп — точно к дверям и ко входам мест
            foreach (var e0 in homes) SnapLaneEnd(e0.door);
            foreach (var pl in places) SnapLaneEnd(pl.p);
            WorldGraph.BuildLaneGrid();
            TransportLog.Add($"пути по поездкам: домов {homes.Count}, мест {places.Count}, дорог {Island.Roads.Length}, троп {WorldGraph.Lanes.Count}, улиц долины {valley.Count} — {sw.ElapsedMilliseconds} мс");
            return lost;
        }

        /// <summary>Пустой жилой участок — заготовка под дом: пока это просто луг, через него ходят.</summary>
        public static bool EmptyLot(Town.LotDef l) => l.kind == LotKind.Home && l.template < 0;

        /// <summary>С какого трафика путь — дорога (возят повозки: уклон пологий, мосты под ширину), а не тропа.</summary>
        const float RoadT = 110f;

        /// <summary>Вход участка долины: середина дорожки у края участка со стороны улицы.</summary>
        static Vector2 LotDoor(Town.LotDef l) => new Vector2(l.pathX, l.frontSouth ? l.rect.yMin - 0.6f : l.rect.yMax + 0.6f);

        static string RoadNameNear(Vector2 p)
        {
            float d = Island.RoadDist(p.x, p.y); // черновые дороги (по ним названия): ближайшая
            int bi = -1; float bd = 30f;
            for (int r = 0; r < Island.Roads.Length; r++)
                foreach (var q in Island.Roads[r]) { float dd = (q - p).magnitude; if (dd < bd) { bd = dd; bi = r; } }
            return bi >= 0 ? Island.RoadNames[bi] : "Дорога";
        }

        /// <summary>Конец ближайшей тропы — точно к двери или входу (скелет растра мог отойти на клетку).</summary>
        static void SnapLaneEnd(Vector2 e)
        {
            float bd = 5f; int bl = -1; bool atStart = false;
            for (int li = 0; li < WorldGraph.Lanes.Count; li++)
            {
                var p = WorldGraph.Lanes[li].p;
                float d0 = (p[0] - e).magnitude, d1 = (p[p.Length - 1] - e).magnitude;
                if (d0 < bd) { bd = d0; bl = li; atStart = true; }
                if (d1 < bd) { bd = d1; bl = li; atStart = false; }
            }
            if (bl < 0 || bd < 0.6f) return;
            var l = WorldGraph.Lanes[bl];
            var np = new List<Vector2>(l.p); var nw = new List<float>(l.w);
            if (atStart) { np.Reverse(); nw.Reverse(); }
            while (np.Count > 2 && (np[np.Count - 2] - e).sqrMagnitude <= (np[np.Count - 1] - e).sqrMagnitude) { np.RemoveAt(np.Count - 1); nw.RemoveAt(nw.Count - 1); }
            if ((np[np.Count - 1] - e).sqrMagnitude > 0.36f) { np.Add(e); nw.Add(nw[nw.Count - 1]); }
            if (atStart) { np.Reverse(); nw.Reverse(); }
            l.p = np.ToArray(); l.w = nw.ToArray();
        }

        /// <summary>
        /// Площадь — там, где есть зачем приходить (рынок, фонтан, часы) и где сходятся пути: мощёная часть — по трафику
        /// вокруг этих мест (где ходят много — мостят), край — по нему, не шире задуманного простора. Площадь без такой
        /// причины (колодец посреди хутора) — не площадь: там просто сходятся тропы к колодцу.
        /// </summary>
        static void ReshapePlazas(Traffic.Grid gd, float[] T)
        {
            for (int pi = plazas.Count - 1; pi >= 0; pi--)
            {
                var poly = plazas[pi];
                var center = PolyCenter(poly);
                Vector2 sum = Vector2.zero; int cnt = 0;
                foreach (var st in sites)
                    if ((st.kind == "MarketStall" || st.kind == "Fountain" || st.kind == "ClockTower") && PolyDist(poly, st.p) < 6f) { sum += st.p; cnt++; }
                if (cnt == 0) { plazas.RemoveAt(pi); plazaCobble.RemoveAt(pi); plazaCulture.RemoveAt(pi); continue; }
                var c = (sum / cnt + center) * 0.5f;
                float Tc = 0f;
                for (float r = 0; r < 6f; r += 2f) for (int a = 0; a < 8; a++) Tc = Mathf.Max(Tc, T[gd.Cell(c + Dir(a * 45f) * r)]);
                float thr = Mathf.Max(Traffic.Visible * 4f, Tc * 0.18f);
                var np = new List<Vector2>();
                const int N = 18;
                var rad = new float[N];
                for (int a = 0; a < N; a++)
                {
                    var d = Dir(a * 360f / N + (Hs(a, pi, 3) - 0.5f) * 8f); float r = 3f;
                    for (; r < 22f; r += 0.5f)
                    {
                        var q = c + d * r;
                        float tq = 0f; int cq = gd.Cell(q);
                        for (int dk = -1; dk <= 1; dk++) for (int di = -1; di <= 1; di++) { int ii = cq + di + dk * gd.w; if (ii >= 0 && ii < T.Length) tq = Mathf.Max(tq, T[ii]); }
                        if (HouseNear(q, 1f) || WorldPlan.Wet(q.x, q.y, 0.5f) || PolyDist(poly, q) > 4f || (tq < thr && r > 7f)) break;
                    }
                    rad[a] = r;
                }
                for (int a = 0; a < N; a++)
                {
                    float rs = (rad[(a + N - 1) % N] + rad[a] * 2f + rad[(a + 1) % N]) * 0.25f; // край — плавный
                    np.Add(c + Dir(a * 360f / N) * Mathf.Max(4f, rs));
                }
                float area = 0; for (int i = 0; i < np.Count; i++) { var p0 = np[i]; var p1 = np[(i + 1) % np.Count]; area += p0.x * p1.y - p1.x * p0.y; }
                if (area < 0) np.Reverse();
                plazas[pi] = np.ToArray();
            }
            sindex = null;
        }

        /// <summary>Тропа из куска сети: плавные дуги, лёгкое виляние (больше у узких троп), ширина — от трафика.</summary>
        static void AddTrail(List<Vector2> run, List<float> runT, float chainT, int seed)
        {
            Func<Vector2, bool> free = q => !WorldPlan.Wet(q.x, q.y, 0.2f) && BlockClearance(q.x, q.y) > 0.3f;
            float amp = Mathf.Lerp(0.9f, 0.3f, Mathf.InverseLerp(0.5f, 12f, chainT));
            // сглаживание срезает углы: серпантин — по круче, поворот между домами — сквозь угол дома.
            // Где так вышло, сглаживаем меньше (но не до «лесенки» сетки — в крайнем случае один проход Чайкина)
            bool Bad(Vector2[] p)
            {
                if (WorldGraph.MaxGrade(p) > 0.75f) return true;
                for (int i = 0; i < p.Length; i++)
                    if ((p[i] - p[0]).sqrMagnitude > 9f && (p[i] - p[p.Length - 1]).sqrMagnitude > 9f && BlockClearance(p[i].x, p[i].y) < 0.1f) return true;
                return false;
            }
            var pts = Island.SquareCrossings(Routes.Organic(run, 1.5f, amp, 16f, seed * 7 + 3, free, 0.9f));
            if (Bad(pts)) pts = Island.SquareCrossings(Routes.Organic(run, 1.5f, 0f, 16f, seed * 7 + 3, free, 0.5f));
            if (Bad(pts)) pts = Routes.Resample(Routes.Smooth(new List<Vector2>(run), 1), 1.5f);
            float hw = Traffic.Half(chainT);
            var w = new float[pts.Length];
            for (int i = 0; i < pts.Length; i++) w[i] = hw * (0.9f + 0.2f * Mathf.PerlinNoise(pts[i].x * 0.13f + seed, pts[i].y * 0.13f));
            WorldGraph.Lanes.Add(new WorldGraph.Lane { name = chainT < 4f ? "тропка" : chainT < 25f ? "тропа" : "дорожка", p = pts, w = w, t = chainT });
        }

        /// <summary>Рядом дом или большая постройка (край площади — у стен; прилавки, фонтан и фонари стоят на самой площади).</summary>
        static bool HouseNear(Vector2 q, float r)
        {
            foreach (var st in sites)
            {
                if (st.way || st.r <= 0.5f) continue;
                if (st.kind != "House" && st.kind != "DomeHall" && st.kind != "Chapel" && st.kind != "Barn" && st.kind != "Windmill" && st.kind != "BalloonTower") continue;
                if ((st.p - q).sqrMagnitude > (st.r + r + 8f) * (st.r + r + 8f)) continue;
                if (SiteDist(st, q) < r) return true;
            }
            return false;
        }

        static Vector2 PolyCenter(Vector2[] poly) { var s = Vector2.zero; foreach (var q in poly) s += q; return s / Mathf.Max(1, poly.Length); }
    }
}

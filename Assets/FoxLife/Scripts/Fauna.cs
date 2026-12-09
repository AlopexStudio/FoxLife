using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Живность острова вокруг камеры: зайцы, олени, овцы, утки, бабочки, стайки птиц, чайки, рыбы и светлячки ночью.
    /// Появляются плитками 40 м в радиусе ~110 м от камеры (по зоне: на лугах — зайцы и бабочки, в лесу — олени,
    /// на полях — овцы, на воде — утки и рыбы, у моря — чайки), дальше исчезают. Расстановка детерминированная,
    /// движение — простое и дешёвое: одно Update на всех. Это украшение мира: лисички их не видят, кликнуть нельзя.
    /// </summary>
    public class Fauna : MonoBehaviour
    {
        enum Kind { Rabbit, Deer, Sheep, Duck, Butterfly, Bird, Gull, Fish, Firefly }

        class Animal
        {
            public Kind kind; public Transform t; public Vector3 home, pos, target; public float wait, speed, phase, y, range; public int seed;
        }

        const float Tile = 40f;
        Material mat;
        readonly Dictionary<Kind, Mesh[]> protos = new Dictionary<Kind, Mesh[]>();
        readonly Dictionary<Vector2Int, List<Animal>> tiles = new Dictionary<Vector2Int, List<Animal>>();
        readonly List<Animal> all = new List<Animal>();
        float timer;
        public int Count => all.Count;

        static Color H(string hex) { ColorUtility.TryParseHtmlString(hex, out var c); return c; }
        static float Hs(int a, int b, int c) => VoxelTerrain.Hash(a, b, c);
        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        public void Init(Material m)
        {
            mat = m;
            protos[Kind.Rabbit] = new[] { Rabbit(H("#B08A68")), Rabbit(H("#D9D2C8")), Rabbit(H("#8E7A6A")) };
            protos[Kind.Deer] = new[] { Deer(false), Deer(true) };
            protos[Kind.Sheep] = new[] { Sheep(H("#F6F2EA")), Sheep(H("#E9E1D2")) };
            protos[Kind.Duck] = new[] { Duck(true), Duck(false) };
            protos[Kind.Butterfly] = new[] { Butterfly(H("#F6D365")), Butterfly(H("#F27C9B")), Butterfly(H("#8FC9F0")), Butterfly(H("#FFFFFF")) };
            protos[Kind.Bird] = new[] { Bird(H("#4A4040")) };
            protos[Kind.Gull] = new[] { Bird(H("#F4F4F2")) };
            protos[Kind.Fish] = new[] { Fish(H("#F08A3E")), Fish(H("#A9C7D8")) };
            protos[Kind.Firefly] = new[] { Firefly() };
        }

        Mesh Make(Vox v)
        {
            var go = v.Mesh(mat, transform, "заготовка", Vector3.zero, 0, false);
            var mesh = go.GetComponent<MeshFilter>().sharedMesh;
            Destroy(go);
            return mesh;
        }

        // ---------- заготовки (лицо — +Z: так смотрит вперёд по ходу) ----------

        Mesh Rabbit(Color fur)
        {
            var v = new Vox(V(-0.3f, 0, -0.4f), V(0.3f, 0.7f, 0.4f), 0.07f, 1);
            v.Ball(V(0, 0.2f, -0.05f), new Vector3(0.16f, 0.15f, 0.22f), q => fur);
            v.Ball(V(0, 0.33f, 0.16f), new Vector3(0.11f, 0.11f, 0.12f), q => fur);
            v.Box(V(-0.08f, 0.42f, 0.12f), V(-0.02f, 0.62f, 0.18f), fur); v.Box(V(0.02f, 0.42f, 0.12f), V(0.08f, 0.62f, 0.18f), fur);
            v.Ball(V(0, 0.22f, -0.27f), 0.07f, Color.white);
            v.Box(V(-0.08f, 0.34f, 0.25f), V(-0.04f, 0.38f, 0.29f), H("#2E2A2A")); v.Box(V(0.04f, 0.34f, 0.25f), V(0.08f, 0.38f, 0.29f), H("#2E2A2A"));
            return Make(v);
        }

        Mesh Deer(bool stag)
        {
            var fur = H("#B9824F"); var spot = H("#F3E6D2"); var dark = H("#5E4330");
            var v = new Vox(V(-0.6f, 0, -1f), V(0.6f, 2.2f, 1.1f), 0.1f, 2);
            v.Box(V(-0.25f, 0.75f, -0.55f), V(0.25f, 1.25f, 0.55f), q => VoxelTerrain.Hash(Mathf.FloorToInt(q.x * 10), Mathf.FloorToInt(q.y * 10), Mathf.FloorToInt(q.z * 10)) < 0.1f && q.y > 1.1f ? spot : fur);
            foreach (var sx in new[] { -0.15f, 0.15f }) foreach (var sz in new[] { -0.45f, 0.45f }) v.Box(V(sx - 0.06f, 0f, sz - 0.06f), V(sx + 0.06f, 0.8f, sz + 0.06f), dark);
            v.Seg(V(0, 1.15f, 0.5f), V(0, 1.6f, 0.75f), 0.12f, fur);
            v.Box(V(-0.13f, 1.5f, 0.65f), V(0.13f, 1.75f, 1f), fur);
            v.Box(V(-0.05f, 1.55f, 0.95f), V(0.05f, 1.62f, 1.03f), dark);
            v.Ball(V(0, 1.05f, -0.6f), 0.09f, Color.white);
            if (stag) { v.Seg(V(-0.08f, 1.75f, 0.7f), V(-0.3f, 2.1f, 0.6f), 0.04f, H("#E8D9B8")); v.Seg(V(0.08f, 1.75f, 0.7f), V(0.3f, 2.1f, 0.6f), 0.04f, H("#E8D9B8")); }
            return Make(v);
        }

        Mesh Sheep(Color wool)
        {
            var dark = H("#3A3432");
            var v = new Vox(V(-0.5f, 0, -0.6f), V(0.5f, 1f, 0.75f), 0.08f, 3);
            v.Ball(V(0, 0.6f, 0), new Vector3(0.36f, 0.3f, 0.48f), q => VoxelTerrain.Hash(Mathf.FloorToInt(q.x * 12), Mathf.FloorToInt(q.y * 12), Mathf.FloorToInt(q.z * 12)) < 0.3f ? Color.Lerp(wool, Color.white, 0.4f) : wool);
            v.Box(V(-0.11f, 0.5f, 0.42f), V(0.11f, 0.78f, 0.66f), dark);
            foreach (var sx in new[] { -0.17f, 0.17f }) foreach (var sz in new[] { -0.28f, 0.28f }) v.Box(V(sx - 0.05f, 0, sz - 0.05f), V(sx + 0.05f, 0.35f, sz + 0.05f), dark);
            return Make(v);
        }

        Mesh Duck(bool drake)
        {
            var body = drake ? H("#E7E2D8") : H("#A98A68"); var head = drake ? H("#3F8F5A") : H("#8E7258");
            var v = new Vox(V(-0.25f, -0.1f, -0.35f), V(0.25f, 0.5f, 0.4f), 0.05f, 4);
            v.Ball(V(0, 0.08f, 0), new Vector3(0.14f, 0.1f, 0.22f), q => body);
            v.Ball(V(0, 0.27f, 0.15f), 0.08f, head);
            v.Box(V(-0.03f, 0.24f, 0.22f), V(0.03f, 0.27f, 0.3f), H("#F0A23E"));
            return Make(v);
        }

        Mesh Butterfly(Color c)
        {
            var v = new Vox(V(-0.25f, -0.05f, -0.15f), V(0.25f, 0.05f, 0.15f), 0.04f, 5);
            v.Box(V(-0.22f, -0.01f, -0.1f), V(-0.02f, 0.02f, 0.12f), q => Vox.Glow(c, 0.1f));
            v.Box(V(0.02f, -0.01f, -0.1f), V(0.22f, 0.02f, 0.12f), q => Vox.Glow(c, 0.1f));
            v.Box(V(-0.02f, -0.02f, -0.12f), V(0.02f, 0.03f, 0.12f), H("#3A3432"));
            return Make(v);
        }

        Mesh Bird(Color c)
        {
            var v = new Vox(V(-0.6f, -0.1f, -0.25f), V(0.6f, 0.2f, 0.3f), 0.06f, 6);
            v.Ball(V(0, 0.04f, 0), new Vector3(0.09f, 0.08f, 0.22f), q => c);
            v.Seg(V(-0.05f, 0.05f, 0), V(-0.55f, 0.14f, -0.08f), 0.05f, c); v.Seg(V(0.05f, 0.05f, 0), V(0.55f, 0.14f, -0.08f), 0.05f, c);
            v.Box(V(-0.02f, 0.02f, 0.2f), V(0.02f, 0.05f, 0.27f), H("#F0A23E"));
            return Make(v);
        }

        Mesh Fish(Color c)
        {
            var v = new Vox(V(-0.1f, -0.15f, -0.35f), V(0.1f, 0.15f, 0.35f), 0.05f, 7);
            v.Ball(V(0, 0, 0.05f), new Vector3(0.07f, 0.1f, 0.2f), q => c);
            v.Box(V(-0.02f, -0.1f, -0.3f), V(0.02f, 0.1f, -0.15f), c);
            return Make(v);
        }

        Mesh Firefly()
        {
            var v = new Vox(V(-0.06f, -0.06f, -0.06f), V(0.06f, 0.06f, 0.06f), 0.05f, 8);
            v.Box(V(-0.05f, -0.05f, -0.05f), V(0.05f, 0.05f, 0.05f), Vox.Glow(H("#EFFF9A"), 1f));
            return Make(v);
        }

        // ---------- кто где живёт ----------

        void Populate(Vector2Int key, List<Animal> list)
        {
            float x0 = Town.MinX + key.x * Tile, z0 = Town.MinZ + key.y * Tile;
            float cx = x0 + Tile * 0.5f, cz = z0 + Tile * 0.5f;
            var zone = Island.ZoneAt(cx, cz);
            if (zone == Zone.Valley) zone = Zone.Meadow; // в Лисьей Долине — те же зайцы и бабочки, что на лугах вокруг
            int s = key.x * 7919 + key.y * 104729;
            float day = Game.I != null ? Game.I.DaylightNow : 1f;
            void Spawn(Kind k, int n, float range, float minH = 0.3f)
            {
                for (int i = 0; i < n; i++)
                {
                    float x = x0 + Hs(s, i, (int)k) * Tile, z = z0 + Hs(s, i + 50, (int)k) * Tile;
                    float h = Town.Height(x, z);
                    bool water = k == Kind.Duck || k == Kind.Fish;
                    if (water ? h > -0.6f : h < minH) continue;
                    if (!water && !Landmarks.Free(x, z)) continue;
                    var arr = protos[k];
                    var go = new GameObject(k.ToString());
                    go.transform.SetParent(transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = arr[(int)(Hs(s, i, 99) * arr.Length) % arr.Length];
                    var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat;
                    mr.shadowCastingMode = k == Kind.Deer || k == Kind.Sheep ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
                    var a = new Animal { kind = k, t = go.transform, home = V(x, 0, z), pos = V(x, 0, z), target = V(x, 0, z), range = range, seed = s + i * 31 + (int)k, phase = Hs(s, i, 7) * 6.28f };
                    a.speed = k == Kind.Rabbit ? 2.2f : k == Kind.Deer ? 1.1f : k == Kind.Sheep ? 0.5f : k == Kind.Duck ? 0.35f : k == Kind.Butterfly ? 1.2f : k == Kind.Bird ? 9f : k == Kind.Gull ? 7f : 0f;
                    a.y = water ? -0.25f : Mathf.Round(h * 4f) / 4f;
                    a.wait = Hs(s, i, 8) * 3f;
                    a.t.position = V(x, a.y, z);
                    a.t.localScale = Vector3.one * (0.85f + Hs(s, i, 9) * 0.3f);
                    list.Add(a); all.Add(a);
                }
            }
            bool night = day < 0.35f;
            float cd = Island.CoastDist(cx, cz);
            switch (zone)
            {
                case Zone.Lake: Spawn(Kind.Duck, 3, 12f); Spawn(Kind.Fish, 2, 10f); break;
                case Zone.Sea: if (cd > -60f) { Spawn(Kind.Gull, 2, 25f, -10f); Spawn(Kind.Fish, 1, 15f); } break;
                case Zone.Fields: Spawn(Kind.Sheep, Hs(s, 1, 1) < 0.5f ? 5 : 0, 10f); Spawn(Kind.Rabbit, 2, 12f); Spawn(Kind.Butterfly, 3, 6f); break;
                case Zone.Blossom: Spawn(Kind.Butterfly, 5, 6f); Spawn(Kind.Rabbit, 2, 12f); break;
                case Zone.Meadow: case Zone.Capital: Spawn(Kind.Rabbit, 2, 12f); Spawn(Kind.Butterfly, 3, 6f); if (Hs(s, 2, 2) < 0.35f) Spawn(Kind.Deer, 2, 14f); break;
                case Zone.Elderwood: Spawn(Kind.Deer, 2, 14f); Spawn(Kind.Rabbit, 1, 10f); break;
                case Zone.Highlands: Spawn(Kind.Sheep, Hs(s, 1, 1) < 0.6f ? 6 : 0, 12f); Spawn(Kind.Rabbit, 2, 12f); break;
                case Zone.Birchwood: Spawn(Kind.Deer, Hs(s, 2, 2) < 0.5f ? 2 : 0, 14f); Spawn(Kind.Butterfly, 3, 6f); Spawn(Kind.Rabbit, 1, 10f); break;
                case Zone.Frostpeak: if (Hs(s, 3, 3) < 0.4f) Spawn(Kind.Deer, 2, 16f); break;
                case Zone.Coast: case Zone.Sunshell: case Zone.Cape: Spawn(Kind.Gull, 1, 25f, -10f); Spawn(Kind.Butterfly, 1, 6f); break;
                case Zone.Mosslight: Spawn(Kind.Butterfly, 2, 6f); Spawn(Kind.Firefly, night ? 10 : 3, 6f); break;
            }
            if (night && zone != Zone.Sea && zone != Zone.Lake && zone != Zone.Mosslight) Spawn(Kind.Firefly, 5, 6f);
            if (Hs(s, 4, 4) < 0.12f && zone != Zone.Sea) Spawn(Kind.Bird, 5, 30f);
            // ручьи и река — тоже утки
            if (Island.RiverDist(cx, cz) < 20f) Spawn(Kind.Duck, 2, 6f);
        }

        void Update()
        {
            var g = Game.I;
            if (mat == null || g == null || g.cam == null || g.loading) return;
            timer -= Time.unscaledDeltaTime;
            var f = g.cam.target;
            if (timer <= 0)
            {
                timer = 0.5f;
                // вблизи — живность, с высоты её не видно
                float radius = g.cam.dist > 160f || !GfxSettings.Fauna ? 0f : 110f;
                var want = new HashSet<Vector2Int>();
                int i0 = Mathf.FloorToInt((f.x - radius - Town.MinX) / Tile), i1 = Mathf.FloorToInt((f.x + radius - Town.MinX) / Tile);
                int k0 = Mathf.FloorToInt((f.z - radius - Town.MinZ) / Tile), k1 = Mathf.FloorToInt((f.z + radius - Town.MinZ) / Tile);
                if (radius > 0)
                    for (int i = i0; i <= i1; i++)
                        for (int k = k0; k <= k1; k++)
                        {
                            var c = new Vector2(Town.MinX + (i + 0.5f) * Tile - f.x, Town.MinZ + (k + 0.5f) * Tile - f.z);
                            if (c.magnitude < radius) want.Add(new Vector2Int(i, k));
                        }
                var gone = new List<Vector2Int>();
                foreach (var kv in tiles) if (!want.Contains(kv.Key)) gone.Add(kv.Key);
                foreach (var k in gone)
                {
                    foreach (var a in tiles[k]) { all.Remove(a); if (a.t != null) Destroy(a.t.gameObject); }
                    tiles.Remove(k);
                }
                int made = 0;
                foreach (var k in want)
                {
                    if (tiles.ContainsKey(k)) continue;
                    var l = new List<Animal>();
                    Populate(k, l);
                    tiles[k] = l;
                    if (++made >= 3) break; // не всё сразу
                }
            }
            float dt = Mathf.Min(Time.deltaTime, 0.1f), time = Time.time;
            foreach (var a in all) Step(a, dt, time);
        }

        void Step(Animal a, float dt, float time)
        {
            switch (a.kind)
            {
                case Kind.Rabbit: case Kind.Deer: case Kind.Sheep:
                {
                    if (a.wait > 0)
                    {
                        a.wait -= dt;
                        if (a.kind == Kind.Deer) a.t.rotation = Quaternion.LookRotation(Flat(a.target - a.pos) + Vector3.forward * 0.001f) * Quaternion.Euler(Mathf.Sin(time * 0.7f + a.phase) > 0.3f ? 14f : 0f, 0, 0); // щиплет траву
                        if (a.wait <= 0)
                        {
                            float ang = VoxelTerrain.Hash(a.seed, Mathf.FloorToInt(time), 3) * 360f, r = VoxelTerrain.Hash(a.seed, Mathf.FloorToInt(time), 4) * a.range;
                            var tg = a.home + Quaternion.Euler(0, ang, 0) * Vector3.forward * r;
                            float th = Town.Height(tg.x, tg.z);
                            if (th < 0.3f || !Landmarks.Free(tg.x, tg.z)) { a.wait = 1f; break; }
                            a.target = tg;
                        }
                        break;
                    }
                    var d = Flat(a.target - a.pos);
                    float step = a.speed * dt;
                    if (d.magnitude <= step)
                    {
                        a.pos = a.target;
                        a.wait = a.kind == Kind.Rabbit ? 0.6f + VoxelTerrain.Hash(a.seed, Mathf.FloorToInt(time * 3f), 5) * 2.5f : 2f + VoxelTerrain.Hash(a.seed, Mathf.FloorToInt(time), 5) * 6f;
                    }
                    else a.pos += d.normalized * step;
                    // высота — не каждый кадр: раз в шаг по 0,5 м
                    a.y = Mathf.Lerp(a.y, Mathf.Round(Town.Height(a.pos.x, a.pos.z) * 4f) / 4f, Mathf.Min(1f, dt * 8f));
                    float hop = a.kind == Kind.Rabbit ? Mathf.Abs(Mathf.Sin(time * 9f + a.phase)) * 0.25f : a.kind == Kind.Sheep ? Mathf.Abs(Mathf.Sin(time * 5f + a.phase)) * 0.03f : 0f;
                    a.t.position = new Vector3(a.pos.x, a.y + hop, a.pos.z);
                    if (d.sqrMagnitude > 1e-4f) a.t.rotation = Quaternion.LookRotation(d);
                    break;
                }
                case Kind.Duck:
                {
                    float ang = time * a.speed / Mathf.Max(1f, a.range) + a.phase;
                    var p = a.home + new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang)) * a.range * 0.6f;
                    a.t.position = new Vector3(p.x, -0.27f + Mathf.Sin(time * 2f + a.phase) * 0.02f, p.z);
                    a.t.rotation = Quaternion.LookRotation(new Vector3(-Mathf.Sin(ang), 0, Mathf.Cos(ang)));
                    break;
                }
                case Kind.Fish:
                {
                    // прыгает из воды раз в несколько секунд
                    float cyc = Mathf.Repeat(time * 0.25f + a.phase, 1f);
                    if (cyc < 0.12f)
                    {
                        float k = cyc / 0.12f;
                        a.t.position = a.home + new Vector3(k * 1.4f - 0.7f, -0.3f + Mathf.Sin(k * Mathf.PI) * 0.9f, 0);
                        a.t.rotation = Quaternion.Euler(Mathf.Lerp(-50f, 50f, k), 90f, 0);
                    }
                    else a.t.position = a.home + Vector3.down * 2f;
                    break;
                }
                case Kind.Butterfly: case Kind.Firefly:
                {
                    float sp = a.kind == Kind.Butterfly ? 0.6f : 0.3f;
                    var p = a.home + new Vector3(Mathf.Sin(time * sp + a.phase) * a.range * 0.5f + Mathf.Sin(time * 1.7f + a.phase * 2f), 0, Mathf.Cos(time * sp * 0.8f + a.phase) * a.range * 0.5f);
                    float h = a.y + (a.kind == Kind.Butterfly ? 0.6f : 0.8f) + Mathf.Sin(time * 2.3f + a.phase) * 0.35f;
                    a.t.position = new Vector3(p.x, h, p.z);
                    if (a.kind == Kind.Butterfly)
                    {
                        a.t.rotation = Quaternion.Euler(0, time * 40f + a.phase * 50f, 0);
                        a.t.localScale = new Vector3(0.3f + Mathf.Abs(Mathf.Sin(time * 14f + a.phase)) * 0.7f, 1f, 1f);
                    }
                    break;
                }
                case Kind.Bird: case Kind.Gull:
                {
                    float ang = time * a.speed / Mathf.Max(1f, a.range) + a.phase;
                    var p = a.home + new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang)) * a.range;
                    float alt = (a.kind == Kind.Bird ? 18f : 10f) + Mathf.Sin(ang * 2f) * 2f + Mathf.Max(0f, a.y);
                    a.t.position = new Vector3(p.x, alt, p.z);
                    a.t.rotation = Quaternion.LookRotation(new Vector3(-Mathf.Sin(ang), 0, Mathf.Cos(ang))) * Quaternion.Euler(0, 0, -18f);
                    a.t.localScale = new Vector3(1f, 1f + Mathf.Sin(time * 10f + a.phase) * 0.6f, 1f);
                    break;
                }
            }
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v; }

        void OnDestroy()
        {
            foreach (var arr in protos.Values) foreach (var m in arr) if (m != null) Destroy(m);
        }
    }
}

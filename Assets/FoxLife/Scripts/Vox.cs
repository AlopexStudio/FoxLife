using System;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Воксельный «скульптор» для построек острова: объём в метрах (локальные координаты, лицо постройки — −Z),
    /// который заполняется фигурами (коробки, цилиндры, конусы, шары, отрезки, двускатные крыши), а потом
    /// превращается в одну сетку с цветом в вершинах (<see cref="VoxelTerrain.MeshColored"/>).
    /// Альфа цвета &lt; 255 — свечение ночью (окна, фонари, кристаллы), см. шейдер FoxLife/VoxelColor.
    /// </summary>
    public class Vox
    {
        public readonly float s;
        readonly Vector3 min;
        readonly int nx, ny, nz;
        readonly Color32[] col;
        readonly bool[] on;
        int seed;

        public Vox(Vector3 min, Vector3 max, float s = 0.25f, int seed = 0)
            : this(min, s, Mathf.Max(1, Mathf.CeilToInt((max.x - min.x) / s)),
                Mathf.Max(1, Mathf.CeilToInt((max.y - min.y) / s)),
                Mathf.Max(1, Mathf.CeilToInt((max.z - min.z) / s)))
        {
            this.seed = seed;
        }

        internal Vox(Vector3 min, float s, int nx, int ny, int nz)
        {
            this.s = s; this.min = min;
            this.nx = nx; this.ny = ny; this.nz = nz;
            col = new Color32[nx * ny * nz];
            on = new bool[nx * ny * nz];
        }

        internal (int x, int y, int z) BakedSize => (nx, ny, nz);
        internal bool BakedCell(int i, out Color32 color) { color = col[i]; return on[i]; }
        internal void SetBakedCell(int i, Color32 color) { on[i] = true; col[i] = color; }

        int Idx(int x, int y, int z) => (y * nz + z) * nx + x;
        /// <summary>Рамка сетки (локальные метры).</summary>
        public Vector3 Min => min;
        public Vector3 Max => min + new Vector3(nx * s, ny * s, nz * s);
        public Vector3 Center(int x, int y, int z) => min + new Vector3((x + 0.5f) * s, (y + 0.5f) * s, (z + 0.5f) * s);

        /// <summary>Свечение ночью: 0 — нет, 1 — ярко (хранится в альфе).</summary>
        public static Color Glow(Color c, float g) { c.a = 1f - Mathf.Clamp01(g) * 0.9f; return c; }

        Color32 Vary(Color c, int x, int y, int z, float a)
        {
            float k = (VoxelTerrain.Hash(x + seed * 31, y, z) - 0.5f) * 2f * a;
            return new Color(Mathf.Clamp01(c.r + k), Mathf.Clamp01(c.g + k), Mathf.Clamp01(c.b + k * 0.8f), c.a);
        }

        /// <summary>
        /// Главная операция: все клетки в рамке [a, b], для которых inside(p) — красим color(p). null — клетку не трогаем
        /// (так задают половину шара — купол, шляпку гриба); стирать — только <see cref="Erase"/>. Раньше null стирал,
        /// и нижняя половина купола вырезала барабан обсерватории и верх ножки грибного дома.
        /// </summary>
        public void Shape(Vector3 a, Vector3 b, Func<Vector3, bool> inside, Func<Vector3, Color?> color, float vary = 0.035f, bool onlyExisting = false)
            => Apply(a, b, inside, color, vary, onlyExisting, false);

        void Apply(Vector3 a, Vector3 b, Func<Vector3, bool> inside, Func<Vector3, Color?> color, float vary, bool onlyExisting, bool erase)
        {
            int x0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, b.x) - min.x) / s)), x1 = Mathf.Min(nx - 1, Mathf.CeilToInt((Mathf.Max(a.x, b.x) - min.x) / s));
            int y0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.y, b.y) - min.y) / s)), y1 = Mathf.Min(ny - 1, Mathf.CeilToInt((Mathf.Max(a.y, b.y) - min.y) / s));
            int z0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.z, b.z) - min.z) / s)), z1 = Mathf.Min(nz - 1, Mathf.CeilToInt((Mathf.Max(a.z, b.z) - min.z) / s));
            Vector3 lo = Vector3.Min(a, b), hi = Vector3.Max(a, b);
            for (int y = y0; y <= y1; y++)
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        var p = Center(x, y, z);
                        if (p.x < lo.x || p.x > hi.x || p.y < lo.y || p.y > hi.y || p.z < lo.z || p.z > hi.z) continue;
                        if (inside != null && !inside(p)) continue;
                        int i = Idx(x, y, z);
                        if (erase) { on[i] = false; continue; }
                        if (onlyExisting && !on[i]) continue;
                        var c = color(p);
                        if (c == null) continue;
                        on[i] = true;
                        col[i] = Vary(c.Value, x, y, z, vary);
                    }
        }

        public void Box(Vector3 a, Vector3 b, Color c, float vary = 0.035f) => Shape(a, b, null, p => c, vary);
        public void Box(Vector3 a, Vector3 b, Func<Vector3, Color?> c, float vary = 0.035f) => Shape(a, b, null, c, vary);
        public void Erase(Vector3 a, Vector3 b, Func<Vector3, bool> inside = null) => Apply(a, b, inside, null, 0f, false, true);
        /// <summary>Перекрасить только уже занятые клетки (окна, полосы, надписи).</summary>
        public void Paint(Vector3 a, Vector3 b, Func<Vector3, Color?> c, Func<Vector3, bool> inside = null) => Shape(a, b, inside, c, 0.03f, true);

        /// <summary>Цилиндр (или усечённый конус r0 → r1) от точки основания вверх на h.</summary>
        public void Cyl(Vector3 c, float r0, float h, Func<Vector3, Color?> color, float r1 = -1f, float vary = 0.035f)
        {
            if (r1 < 0) r1 = r0;
            float rm = Mathf.Max(r0, r1);
            Shape(c - new Vector3(rm, 0, rm), c + new Vector3(rm, h, rm), p =>
            {
                float r = Mathf.Lerp(r0, r1, (p.y - c.y) / Mathf.Max(0.01f, h));
                return (p.x - c.x) * (p.x - c.x) + (p.z - c.z) * (p.z - c.z) <= r * r;
            }, color, vary);
        }
        public void Cyl(Vector3 c, float r0, float h, Color color, float r1 = -1f) => Cyl(c, r0, h, p => color, r1);

        /// <summary>Шар (эллипсоид с полуосями r * k).</summary>
        public void Ball(Vector3 c, Vector3 r, Func<Vector3, Color?> color, float vary = 0.035f)
            => Shape(c - r, c + r, p => { var d = p - c; return (d.x * d.x) / (r.x * r.x) + (d.y * d.y) / (r.y * r.y) + (d.z * d.z) / (r.z * r.z) <= 1f; }, color, vary);
        public void Ball(Vector3 c, float r, Color color) => Ball(c, Vector3.one * r, p => color);

        /// <summary>Толстый отрезок от a до b (столбы, наклонные опоры, кристаллы, канаты).</summary>
        public void Seg(Vector3 a, Vector3 b, float r, Func<Vector3, Color?> color, float r1 = -1f)
        {
            if (r1 < 0) r1 = r;
            float rm = Mathf.Max(r, r1);
            var ab = b - a; float l2 = Mathf.Max(1e-4f, ab.sqrMagnitude);
            Shape(Vector3.Min(a, b) - Vector3.one * rm, Vector3.Max(a, b) + Vector3.one * rm, p =>
            {
                float k = Mathf.Clamp01(Vector3.Dot(p - a, ab) / l2);
                float rr = Mathf.Lerp(r, r1, k);
                return (a + ab * k - p).sqrMagnitude <= rr * rr;
            }, color);
        }
        public void Seg(Vector3 a, Vector3 b, float r, Color color, float r1 = -1f) => Seg(a, b, r, p => color, r1);

        /// <summary>Двускатная крыша над прямоугольником (конёк вдоль X): скаты черепицей, фронтоны цветом стен.</summary>
        public void Gable(float w, float d, float y0, float pitch, Color roofA, Color roofB, Color gable, float over = 0.35f)
        {
            float hd = d * 0.5f + over, h = hd * pitch;
            Shape(new Vector3(-w * 0.5f - over, y0, -hd), new Vector3(w * 0.5f + over, y0 + h + 0.3f, hd), p =>
            {
                float half = hd - (p.y - y0) / pitch;
                return Mathf.Abs(p.z) <= half;
            }, p =>
            {
                float half = hd - (p.y - y0) / pitch;
                bool shell = Mathf.Abs(p.z) > half - 0.55f || Mathf.Abs(p.x) > w * 0.5f;
                if (!shell) return gable;
                return Mathf.Repeat(p.y * 2.2f, 1f) < 0.5f ? roofA : roofB;
            });
        }

        /// <summary>Шатровая крыша (пирамида) над квадратом.</summary>
        public void Hip(float w, float d, float y0, float h, Color a, Color b, float over = 0.3f)
        {
            float hw = w * 0.5f + over, hd = d * 0.5f + over;
            Shape(new Vector3(-hw, y0, -hd), new Vector3(hw, y0 + h, hd), p =>
            {
                float k = 1f - (p.y - y0) / h;
                return Mathf.Abs(p.x) <= hw * k && Mathf.Abs(p.z) <= hd * k;
            }, p => Mathf.Repeat(p.y * 2.2f, 1f) < 0.5f ? a : b);
        }

        /// <summary>Запекание следа построек в карту: (низ, верх) каждого столбика вокселов в мире.</summary>
        public static Action<Vector3, float> Foot;

        public GameObject Mesh(Material mat, Transform parent, string name, Vector3 pos, float yaw, bool shadows = true)
        {
            if (Foot != null)
            {
                var rot = Quaternion.Euler(0, yaw, 0);
                for (int z = 0; z < nz; z++)
                    for (int x = 0; x < nx; x++)
                    {
                        int lo = -1, hi = -1;
                        for (int y = 0; y < ny; y++) if (on[Idx(x, y, z)]) { if (lo < 0) lo = y; hi = y; }
                        if (lo < 0) continue;
                        var b = pos + rot * (Center(x, lo, z) - new Vector3(0, s * 0.5f, 0));
                        Foot(b, pos.y + Center(x, hi, z).y + s * 0.5f);
                    }
            }
            var go = VoxelTerrain.MeshColored((x, y, z) => x >= 0 && y >= 0 && z >= 0 && x < nx && y < ny && z < nz && on[Idx(x, y, z)],
                (x, y, z) => col[Idx(x, y, z)], 0, 0, 0, nx, ny, nz, s, min, mat, parent, name);
            if (go == null) return null;
            var vm = go.GetComponent<MeshFilter>().sharedMesh;
            vm.name = "vox"; // своя сетка: удаляется вместе с постройками (Landmarks.OnDestroy)
            vm.UploadMeshData(true); // копия в памяти процессора не нужна — экономим ОЗУ
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0, yaw, 0);
            if (!shadows) go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }
    }
}

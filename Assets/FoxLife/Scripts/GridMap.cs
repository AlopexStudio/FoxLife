using System.Collections.Generic;
using UnityEngine;

namespace FoxLife
{
    /// <summary>
    /// Клеточная карта одного этажа всего мира (1 клетка = 1 м): мебель, стены между клетками, пол, поиск пути.
    /// Клетки задаются мировыми координатами; MinX/MinZ — левый нижний угол карты (может быть отрицательным).
    /// Остров большой, поэтому карта хранится блоками 32×32 клетки, которые появляются по требованию:
    /// новый блок заполняет <see cref="init"/> (дом: пол, высота, стены). Блоки не выгружаются — в них мебель.
    /// </summary>
    public class GridMap
    {
        public readonly int W, H, MinX, MinZ;
        public const float MaxStep = 0.8f; // выше этого перепада между соседними клетками не шагнуть
        public float baseY;
        /// <summary>Заполнить новый блок (прямоугольник клеток мира): пол, высоты, стены.</summary>
        public System.Action<GridMap, RectInt> init;

        const int B = 32;
        class Block
        {
            public readonly Furniture[] occ = new Furniture[B * B];
            public readonly bool[] wallX = new bool[B * B];   // ребро между (x-1,z) и (x,z)
            public readonly bool[] wallZ = new bool[B * B];   // ребро между (x,z-1) и (x,z)
            public readonly bool[] structX = new bool[B * B], structZ = new bool[B * B]; // любая постройка на ребре
            public readonly bool[] noFloor = new bool[B * B]; // нет пола (вода, дыра, второй этаж вне комнат)
            public readonly float[] height = new float[B * B]; // на какой высоте стоит лисичка в клетке
        }

        readonly Dictionary<int, Block> blocks = new Dictionary<int, Block>();
        readonly Dictionary<Vector3Int, Vector3> doorCrossings = new Dictionary<Vector3Int, Vector3>();
        Block lastBlock; int lastKey = -1;

        public GridMap(int minX, int minZ, int w, int h) { MinX = minX; MinZ = minZ; W = w; H = h; }

        int Key(int ix, int iz) => (ix / B) * 4096 + iz / B;
        static int Idx(int ix, int iz) => (ix & (B - 1)) + (iz & (B - 1)) * B;

        Block Blk(int x, int z)
        {
            int ix = x - MinX, iz = z - MinZ;
            int key = Key(ix, iz);
            if (key == lastKey) return lastBlock;
            if (!blocks.TryGetValue(key, out var b))
            {
                b = new Block();
                blocks[key] = b;
                for (int i = 0; i < B * B; i++) b.height[i] = baseY;
                lastKey = key; lastBlock = b;
                int bx = (ix / B) * B + MinX, bz = (iz / B) * B + MinZ;
                init?.Invoke(this, new RectInt(bx, bz, Mathf.Min(B, MinX + W - bx), Mathf.Min(B, MinZ + H - bz)));
            }
            lastKey = key; lastBlock = b;
            return b;
        }

        int I(int x, int z) => Idx(x - MinX, z - MinZ);

        /// <summary>Блок с этой клеткой уже есть (иначе его ещё не трогали — он заполнится свежими данными сам).</summary>
        public bool Exists(Vector2Int c) => InBounds(c) && blocks.ContainsKey(Key(c.x - MinX, c.y - MinZ));

        /// <summary>Части прямоугольника, попадающие в уже созданные блоки.</summary>
        public List<RectInt> ExistingParts(RectInt r)
        {
            var l = new List<RectInt>();
            foreach (var kv in blocks)
            {
                int bx = (kv.Key / 4096) * B + MinX, bz = (kv.Key % 4096) * B + MinZ;
                int x0 = Mathf.Max(r.xMin, bx), z0 = Mathf.Max(r.yMin, bz), x1 = Mathf.Min(r.xMax, bx + B), z1 = Mathf.Min(r.yMax, bz + B);
                if (x0 < x1 && z0 < z1) l.Add(new RectInt(x0, z0, x1 - x0, z1 - z0));
            }
            return l;
        }

        public bool InBounds(Vector2Int c) => c.x >= MinX && c.y >= MinZ && c.x < MinX + W && c.y < MinZ + H;
        public Furniture At(Vector2Int c) => InBounds(c) ? Blk(c.x, c.y).occ[I(c.x, c.y)] : null;
        public bool IsFree(Vector2Int c) { if (!InBounds(c)) return false; var b = Blk(c.x, c.y); int i = I(c.x, c.y); return b.occ[i] == null && !b.noFloor[i]; }
        public void SetOcc(Vector2Int c, Furniture f) { if (InBounds(c)) Blk(c.x, c.y).occ[I(c.x, c.y)] = f; }

        public void Clear(Furniture f)
        {
            foreach (var b in blocks.Values)
                for (int i = 0; i < b.occ.Length; i++)
                    if (b.occ[i] == f) b.occ[i] = null;
        }

        public void SetNoFloor(Vector2Int c, bool v) { if (InBounds(c)) Blk(c.x, c.y).noFloor[I(c.x, c.y)] = v; }
        public bool HasFloorAt(Vector2Int c) => InBounds(c) && !Blk(c.x, c.y).noFloor[I(c.x, c.y)];
        public void SetHeight(Vector2Int c, float h) { if (InBounds(c)) Blk(c.x, c.y).height[I(c.x, c.y)] = h; }
        public float HeightAt(Vector2Int c) => InBounds(c) ? Blk(c.x, c.y).height[I(c.x, c.y)] : baseY;
        bool StepOk(Vector2Int a, Vector2Int b) => Mathf.Abs(HeightAt(a) - HeightAt(b)) <= MaxStep;

        /// <summary>Сбросить стены и пол в прямоугольнике мира (при пересборке одного участка). Несозданные блоки не трогаем.</summary>
        public void ClearWalls(RectInt r)
        {
            if (doorCrossings.Count > 0)
            {
                var removed = new List<Vector3Int>();
                foreach (var key in doorCrossings.Keys)
                    if (key.x >= r.xMin && key.x <= r.xMax && key.y >= r.yMin && key.y <= r.yMax) removed.Add(key);
                foreach (var key in removed) doorCrossings.Remove(key);
            }
            foreach (var part in ExistingParts(new RectInt(r.xMin, r.yMin, r.width + 1, r.height + 1)))
                for (int x = part.xMin; x < part.xMax; x++)
                    for (int z = part.yMin; z < part.yMax; z++)
                    {
                        var b = Blk(x, z); int i = I(x, z);
                        b.wallX[i] = b.structX[i] = b.wallZ[i] = b.structZ[i] = false;
                        if (x < r.xMax && z < r.yMax) b.noFloor[i] = false;
                    }
        }

        public void SetWallX(int x, int z, bool blocks, bool structure)
        {
            if (!InBounds(new Vector2Int(x, z))) return; // ребро на восточной границе мира — за краем, там никто не ходит
            var b = Blk(x, z); int i = I(x, z);
            b.wallX[i] = blocks; b.structX[i] = structure;
        }

        public void SetWallZ(int x, int z, bool blocks, bool structure)
        {
            if (!InBounds(new Vector2Int(x, z))) return;
            var b = Blk(x, z); int i = I(x, z);
            b.wallZ[i] = blocks; b.structZ[i] = structure;
        }

        bool WallX(int x, int z, bool structure) { if (!InBounds(new Vector2Int(x, z))) return false; var b = Blk(x, z); int i = I(x, z); return structure ? b.structX[i] : b.wallX[i]; }
        bool WallZ(int x, int z, bool structure) { if (!InBounds(new Vector2Int(x, z))) return false; var b = Blk(x, z); int i = I(x, z); return structure ? b.structZ[i] : b.wallZ[i]; }

        /// <summary>Есть ли на ребре между соседними клетками что-то построенное (мебель не должна его пересекать).</summary>
        public bool HasStructure(Vector2Int a, Vector2Int b)
        {
            if (a.y == b.y && Mathf.Abs(a.x - b.x) == 1) return WallX(Mathf.Max(a.x, b.x), a.y, true);
            if (a.x == b.x && Mathf.Abs(a.y - b.y) == 1) return WallZ(a.x, Mathf.Max(a.y, b.y), true);
            return false;
        }

        public bool EdgeBlocked(Vector2Int a, Vector2Int b)
        {
            if (a.y == b.y && Mathf.Abs(a.x - b.x) == 1) return WallX(Mathf.Max(a.x, b.x), a.y, false);
            if (a.x == b.x && Mathf.Abs(a.y - b.y) == 1) return WallZ(a.x, Mathf.Max(a.y, b.y), false);
            return false;
        }

        internal void SetDoorCrossing(int x, int z, bool v, Vector3 center) => doorCrossings[new Vector3Int(x, z, v ? 1 : 0)] = center;

        bool DoorCrossing(Vector2Int a, Vector2Int b, out Vector3 center)
        {
            center = default;
            if (doorCrossings.Count == 0) return false;
            if (a.y == b.y) return doorCrossings.TryGetValue(new Vector3Int(Mathf.Max(a.x, b.x), a.y, 1), out center);
            return a.x == b.x && doorCrossings.TryGetValue(new Vector3Int(a.x, Mathf.Max(a.y, b.y), 0), out center);
        }

        public static Vector2Int CellOf(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.z));
        public static Vector3 Center(Vector2Int c) => new Vector3(c.x + 0.5f, 0, c.y + 0.5f);

        public Vector2Int ClampCell(Vector2Int c) => new Vector2Int(Mathf.Clamp(c.x, MinX, MinX + W - 1), Mathf.Clamp(c.y, MinZ, MinZ + H - 1));

        static readonly Vector2Int[] Dirs =
        {
            new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
            new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1),
        };

        bool Passable(Vector2Int c, Vector2Int start)
        {
            if (!InBounds(c)) return false;
            if (c == start) return true;
            var b = Blk(c.x, c.y); int i = I(c.x, c.y);
            return b.occ[i] == null && !b.noFloor[i];
        }

        bool CanStep(Vector2Int a, Vector2Int d, Vector2Int start)
        {
            var b = a + d;
            if (!Passable(b, start)) return false;
            if (!InBounds(a) || !StepOk(a, b)) return false;
            if (d.x == 0 || d.y == 0) return !EdgeBlocked(a, b);
            var h = new Vector2Int(a.x + d.x, a.y);
            var v = new Vector2Int(a.x, a.y + d.y);
            if (!Passable(h, start) || !Passable(v, start)) return false;
            if (!StepOk(a, h) || !StepOk(a, v) || !StepOk(h, b) || !StepOk(v, b)) return false;
            return !EdgeBlocked(a, h) && !EdgeBlocked(h, b) && !EdgeBlocked(a, v) && !EdgeBlocked(v, b) &&
                !DoorCrossing(a, h, out _) && !DoorCrossing(h, b, out _) && !DoorCrossing(a, v, out _) && !DoorCrossing(v, b, out _);
        }

        // поиск: словари вместо массивов на весь остров
        readonly Dictionary<int, float> gCost = new Dictionary<int, float>();
        readonly Dictionary<int, int> came = new Dictionary<int, int>();
        readonly HashSet<int> closed = new HashSet<int>();
        readonly List<(float f, int i)> heap = new List<(float, int)>();

        void Push(float f, int i)
        {
            heap.Add((f, i));
            int k = heap.Count - 1;
            while (k > 0)
            {
                int p = (k - 1) / 2;
                if (heap[p].f <= heap[k].f) break;
                (heap[p], heap[k]) = (heap[k], heap[p]);
                k = p;
            }
        }

        (float f, int i) Pop()
        {
            var top = heap[0];
            var last = heap[heap.Count - 1];
            heap.RemoveAt(heap.Count - 1);
            if (heap.Count > 0)
            {
                heap[0] = last;
                int k = 0;
                while (true)
                {
                    int l = k * 2 + 1, r = l + 1, m = k;
                    if (l < heap.Count && heap[l].f < heap[m].f) m = l;
                    if (r < heap.Count && heap[r].f < heap[m].f) m = r;
                    if (m == k) break;
                    (heap[m], heap[k]) = (heap[k], heap[m]);
                    k = m;
                }
            }
            return top;
        }

        /// <summary>
        /// Путь из центров клеток (без стартовой). null — дороги нет (или она слишком далека для пешехода:
        /// поиск ограничен, чтобы недостижимая цель не перебирала весь остров).
        /// </summary>
        public List<Vector3> FindPath(Vector2Int start, Vector2Int goal)
        {
            start = ClampCell(start);
            if (!InBounds(goal)) return null;
            if (start == goal) return new List<Vector3>();
            if (!IsFree(goal)) return null;

            int Idx2(Vector2Int c) => (c.y - MinZ) * W + (c.x - MinX);
            Vector2Int Cell(int i) => new Vector2Int(i % W + MinX, i / W + MinZ);
            float G(int i) => gCost.TryGetValue(i, out var g) ? g : float.MaxValue;
            float Hf(Vector2Int c) { float dx = Mathf.Abs(c.x - goal.x), dz = Mathf.Abs(c.y - goal.y); return Mathf.Max(dx, dz) + 0.4142f * Mathf.Min(dx, dz); }

            gCost.Clear(); came.Clear(); closed.Clear(); heap.Clear();
            int s = Idx2(start), gi = Idx2(goal);
            gCost[s] = 0; came[s] = -1;
            Push(Hf(start), s);
            float h0 = Hf(start);
            int budget = Mathf.Clamp(20000 + (int)(h0 * h0 * 0.8f), 20000, 450000);
            bool found = false;
            int guard = 0;
            while (heap.Count > 0 && guard++ < budget)
            {
                var (_, cur) = Pop();
                if (cur == gi) { found = true; break; }
                if (!closed.Add(cur)) continue;
                var cc = Cell(cur);
                float gc = G(cur);
                foreach (var d in Dirs)
                {
                    if (!CanStep(cc, d, start)) continue;
                    var nb = cc + d;
                    int ni = Idx2(nb);
                    if (closed.Contains(ni)) continue;
                    float cost = gc + ((d.x != 0 && d.y != 0) ? 1.4142f : 1f);
                    if (cost < G(ni))
                    {
                        gCost[ni] = cost;
                        came[ni] = cur;
                        Push(cost + Hf(nb), ni);
                    }
                }
            }
            if (!found) return null;
            var path = new List<Vector3>();
            for (int i = gi; i != s; i = came[i])
            {
                var cc = Cell(i);
                path.Add(Center(cc) + Vector3.up * HeightAt(cc));
                if (DoorCrossing(Cell(came[i]), cc, out var center)) path.Add(center);
            }
            path.Reverse();
            return path;
        }
    }
}

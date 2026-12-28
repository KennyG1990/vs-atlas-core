using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    /// <summary>
    /// A block that somebody has worked down to a board, a trough or a slope: what of it is wood, and where air and water get through what is left open, a sixteenth of a block at a time.
    /// The open part is cut into pools. Within a pool water spreads freely, and to get from one to the next it has to stand as high as the ridge between them.
    /// So a thin board keeps a hull as dry as a whole block, and a gap as wide as a finger lets the sea in.
    /// </summary>
    internal sealed class Carved
    {
        public const int N = 16;
        /// <summary>The faces, in the order the hull search looks at them: east, west, up, down, south, north.</summary>
        public static int Opposite(int d) => d ^ 1;

        public sealed class Pool
        {
            /// <summary>Lowest and highest row it reaches, and how many of its bits lie in each row.</summary>
            public int Base = N, Top = -1; public readonly int[] Row = new int[N]; public int Bits;
            /// <summary>Where it comes to each face of the block, one row of bits each. Rows count upwards on the sides, southwards on top and bottom. Nothing: it does not get there.</summary>
            public readonly ushort[][] Gate = new ushort[6][];
            /// <summary>The lowest open row of each gate.</summary>
            public readonly int[] Sill = new int[6];
            public int X0 = N, X1 = -1, Z0 = N, Z1 = -1;
            /// <summary>Pools it runs over into, and how high the ridge between them is.</summary>
            public readonly List<(int Pool, int Ridge)> Next = new();
            /// <summary>How much of it lies below this height, in cubic metres.</summary>
            public double Below(int row) { int n = 0; for (int y = 0; y < System.Math.Min(row, N); y++) n += Row[y]; return n / 4096.0; }
        }

        public Pool[] Pools;
        /// <summary>Of every bit which pool it belongs to. Less than nothing: wood.</summary>
        short[] bits;
        /// <summary>Nothing gets from one side of it to the other, east to west, up to down or south to north: for wind and water it is a wall.</summary>
        public bool Wall;
        /// <summary>The lowest and the highest bit of wood, in blocks.</summary>
        public double Low, High;

        static readonly Dictionary<string, Carved> known = new();

        /// <summary>Which blocks are looked at so closely: chiselled ones, slabs, stairs and glass panes. Wooden doors, fences and all the rest let water through.</summary>
        public static bool Counts(Block b)
        {
            if (b is Vintagestory.GameContent.BlockMicroBlock || b.BlockMaterial == EnumBlockMaterial.Glass || b.Attributes?["atlasCarved"].AsBool(false) == true) return true;
            string first = b.FirstCodePart(); return first.EndsWith("slab", StringComparison.Ordinal) || first.EndsWith("stairs", StringComparison.Ordinal);
        }

        public static Carved Of(Cuboidf[] boxes)
        {
            static int At(float v) => System.Math.Clamp((int)System.Math.Round(v * N), 0, N);
            var key = new char[boxes.Length * 2]; for (int i = 0; i < boxes.Length; i++) { var b = boxes[i]; key[i * 2] = (char)(At(b.X1) | At(b.Y1) << 5 | At(b.Z1) << 10); key[i * 2 + 1] = (char)(At(b.X2) | At(b.Y2) << 5 | At(b.Z2) << 10); }
            string name = new(key); lock (known) if (known.TryGetValue(name, out var had)) return had;
            var wood = new bool[N * N * N]; foreach (var b in boxes) for (int y = At(b.Y1); y < At(b.Y2); y++) for (int z = At(b.Z1); z < At(b.Z2); z++) for (int x = At(b.X1); x < At(b.X2); x++) wood[(y * N + z) * N + x] = true;
            var made = Cut(wood); lock (known) { if (known.Count > 4000) known.Clear(); known[name] = made; } return made;
        }

        static Carved Cut(bool[] wood)
        {
            var pools = new List<Pool>(); var into = new List<int>(); var pool = new int[wood.Length]; Array.Fill(pool, -1); var layer = new List<int>(); var below = new List<int>(); var todo = new Stack<int>();
            int Root(int p) { while (into[p] != p) p = into[p] = into[into[p]]; return p; }
            // From the bottom up, a row at a time: what hangs together there joins the pool under it, two pools that meet become a new one, and what has none under it begins one.
            for (int y = 0; y < N; y++)
                for (int s = y * N * N; s < (y + 1) * N * N; s++)
                {
                    if (wood[s] || pool[s] >= 0) continue; layer.Clear(); below.Clear(); pool[s] = int.MaxValue; todo.Push(s);
                    while (todo.TryPop(out int i))
                    {
                        layer.Add(i); int x = i % N, z = i / N % N; if (y > 0 && pool[i - N * N] is >= 0 and var u) { int r = Root(u); if (!below.Contains(r)) below.Add(r); }
                        void To(int j) { if (!wood[j] && pool[j] < 0) { pool[j] = int.MaxValue; todo.Push(j); } }
                        if (x > 0) To(i - 1); if (x < N - 1) To(i + 1); if (z > 0) To(i - N); if (z < N - 1) To(i + N);
                    }
                    int own; if (below.Count == 1) own = below[0]; else { own = pools.Count; pools.Add(new Pool()); into.Add(own); foreach (int r in below) { pools[r].Next.Add((own, y)); pools[own].Next.Add((r, y)); into[r] = own; } }
                    foreach (int i in layer) pool[i] = own;
                }
            for (int i = 0; i < pool.Length; i++)
            {
                if (pool[i] < 0) continue; var p = pools[pool[i]]; int x = i % N, z = i / N % N, y = i / (N * N);
                p.Base = System.Math.Min(p.Base, y); p.Top = System.Math.Max(p.Top, y); p.Row[y]++; p.Bits++; p.X0 = System.Math.Min(p.X0, x); p.X1 = System.Math.Max(p.X1, x); p.Z0 = System.Math.Min(p.Z0, z); p.Z1 = System.Math.Max(p.Z1, z);
                void Opens(int d, int row, int bit) { if (p.Gate[d] == null) { p.Gate[d] = new ushort[N]; p.Sill[d] = row; } p.Gate[d][row] |= (ushort)(1 << bit); p.Sill[d] = System.Math.Min(p.Sill[d], row); }
                if (x == N - 1) Opens(0, y, z); if (x == 0) Opens(1, y, z); if (y == N - 1) Opens(2, z, x); if (y == 0) Opens(3, z, x); if (z == N - 1) Opens(4, y, x); if (z == 0) Opens(5, y, x);
            }
            var made = new Carved { Pools = pools.ToArray(), Low = 1, High = 0, bits = System.Array.ConvertAll(pool, p => (short)(p < 0 ? -1 : p)) }; for (int i = 0; i < wood.Length; i++) if (wood[i]) { int y = i / (N * N); made.Low = System.Math.Min(made.Low, y / 16.0); made.High = System.Math.Max(made.High, (y + 1) / 16.0); }
            if (made.High <= made.Low) (made.Low, made.High) = (0, 1);
            bool Through(int d) { var a = new HashSet<int>(); for (int i = 0; i < pools.Count; i++) if (pools[i].Gate[d] != null) a.Add(Root(i)); for (int i = 0; i < pools.Count; i++) if (pools[i].Gate[d ^ 1] != null && a.Contains(Root(i))) return true; return false; }
            made.Wall = !Through(0) || !Through(2) || !Through(4); return made;
        }

        /// <summary>
        /// What of it pushes water aside: the wood, and each pool as far up as it is dry. In columns, whole ones or quarters, each cut where it gets wider or narrower.
        /// So a trough lies as deep in the water as the block it was made of would with that weight.
        /// </summary>
        public void Columns(int[] dry, bool quarters, System.Action<double, double, double, double, double> add)
        {
            int cut = quarters ? 2 : 1, wide = N / cut; Span<int> row = stackalloc int[N];
            for (int qz = 0; qz < cut; qz++) for (int qx = 0; qx < cut; qx++)
            {
                for (int y = 0; y < N; y++) { int n = 0; for (int z = qz * wide; z < (qz + 1) * wide; z++) for (int x = qx * wide; x < (qx + 1) * wide; x++) { int p = bits[(y * N + z) * N + x]; if (p < 0 || dry != null && y < dry[p]) n++; } row[y] = n; }
                for (int y = 0; y < N;) { int from = y, sum = 0; for (; y < N && System.Math.Abs(row[y] - row[from]) <= wide / 4; y++) sum += row[y]; if (sum > 0) add((qx + .5) / cut, (from + y) / 32.0, (qz + .5) / cut, sum / 4096.0, (y - from) / 32.0); }
            }
        }

        /// <summary>How many bits wide the way through two gates is.</summary>
        public static int Wide(ushort[] a, ushort[] b) { int n = 0; for (int r = 0; r < N; r++) n += System.Numerics.BitOperations.PopCount((uint)(a[r] & (b?[r] ?? 0xffff))); return n; }

        /// <summary>The lowest row in which two gates that lie against each other are both open. Nothing: they are not open anywhere together.</summary>
        public static int Meet(ushort[] a, ushort[] b) { for (int r = 0; r < N; r++) if ((a[r] & b[r]) != 0) return r; return -1; }
    }
}

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Common;

namespace AtlasCore.Physics
{
    /// <summary>A rotation as nine numbers: cheap to use a thousand times.</summary>
    internal readonly struct M3
    {
        readonly double a, b, c, d, e, f, g, h, i;
        public M3(AtlasCore.Math.QuaternionD q)
        {
            double xx = q.X * q.X, yy = q.Y * q.Y, zz = q.Z * q.Z, xy = q.X * q.Y, xz = q.X * q.Z, yz = q.Y * q.Z, wx = q.W * q.X, wy = q.W * q.Y, wz = q.W * q.Z;
            (a, b, c, d, e, f, g, h, i) = (1 - 2 * (yy + zz), 2 * (xy - wz), 2 * (xz + wy), 2 * (xy + wz), 1 - 2 * (xx + zz), 2 * (yz - wx), 2 * (xz - wy), 2 * (yz + wx), 1 - 2 * (xx + yy));
        }
        public V3 Out(double x, double y, double z) => new(a * x + b * y + c * z, d * x + e * y + f * z, g * x + h * y + i * z);
        public V3 Out(V3 v) => Out(v.X, v.Y, v.Z);
        public V3 In(V3 v) => new(a * v.X + d * v.Y + g * v.Z, b * v.X + e * v.Y + h * v.Z, c * v.X + f * v.Y + i * v.Z);
        /// <summary>Half the room that a box of these halves takes up in the world.</summary>
        public V3 Room(V3 half) => new(Abs(a) * half.X + Abs(b) * half.Y + Abs(c) * half.Z, Abs(d) * half.X + Abs(e) * half.Y + Abs(f) * half.Z, Abs(g) * half.X + Abs(h) * half.Y + Abs(i) * half.Z);
        /// <summary>And the other way round: how much room a box of the world takes up in here.</summary>
        public V3 RoomIn(V3 half) => new(Abs(a) * half.X + Abs(d) * half.Y + Abs(g) * half.Z, Abs(b) * half.X + Abs(e) * half.Y + Abs(h) * half.Z, Abs(c) * half.X + Abs(f) * half.Y + Abs(i) * half.Z);
        static double Abs(double v) => System.Math.Abs(v);
    }

    /// <summary>
    /// Where the world near the ships has something solid, and where it is wet, one bit for every block. A ship asks about ten thousand places forty times a second,
    /// and nearly always the answer is: nothing there. A bit says so a hundred times faster than the block itself. Only where a bit is set the real block is asked.
    /// Each chunk is read once, when a ship first comes near, and from then on hears of every block that changes in it.
    /// </summary>
    internal sealed class Land
    {
        sealed class Section
        {
            public ulong[] Solid, Wet;                          // 32 x 32 x 32 bits, nothing at all where there is nothing
            public ulong[] SolidParts, WetParts;                // the same for parts of 4 x 4 x 4
            public IWorldChunk Chunk; public ChunkData Data;
            public long Checked = -1; public double Read; public volatile bool Stale, Stirred;
            public readonly List<int> Changed = new();          // single blocks that are not what they were
        }

        static readonly ConditionalWeakTable<ChunkData, Section> watched = new();
        /// <summary>False when the game could not be hooked: then every chunk is read again a few times a second.</summary>
        internal static bool Hears;

        /// <summary>A block of a chunk has changed, or many.</summary>
        internal static void Touched(ChunkData data) { if (watched.TryGetValue(data, out var s)) s.Stale = true; }
        /// <summary>One block of a chunk has changed. A tree that comes down through its neighbours does this a hundred times a second, and reading the whole chunk for each of them would cost more than the fall.</summary>
        internal static void Touched(ChunkData data, int index)
        {
            if (!watched.TryGetValue(data, out var s) || s.Stale) return;
            lock (s.Changed) { if (s.Changed.Count < 500) s.Changed.Add(index); else s.Stale = true; } s.Stirred = true;
        }

        readonly Dictionary<(int, int, int), Section> sections = new();
        readonly IBlockAccessor ba; readonly IWorldAccessor world;
        byte[] kind = System.Array.Empty<byte>();               // of every block of the game: 1 something to bump into, 2 water, 4 solid ice and the like in the place of water
        long turn; double now; Section last; (int, int, int) lastAt;

        public Land(IWorldAccessor world) { this.world = world; ba = world.BlockAccessor; }

        /// <summary>Once a tick.</summary>
        public void Begin(double dt)
        {
            turn++; now += dt; last = null;
            if (turn % 600 == 0) foreach (var k in new List<(int, int, int)>(sections.Keys)) if (turn - sections[k].Checked > 600) sections.Remove(k);
        }

        void Kinds()
        {
            var all = world.Blocks; kind = new byte[all.Count];
            for (int i = 1; i < kind.Length; i++)
            {
                var b = all[i]; if (b == null || b.Id == 0) continue;
                if (b.IsLiquid()) { if (b.BlockMaterial != EnumBlockMaterial.Lava) kind[i] = 2; continue; }
                // A block that has its own way to say what one bumps into is asked every time.
                bool own = b.GetType().GetMethod(nameof(Block.GetCollisionBoxes), new[] { typeof(IBlockAccessor), typeof(BlockPos) })?.DeclaringType != typeof(Block) || b.EntityClass != null;
                if (own || b.CollisionBoxes is { Length: > 0 }) kind[i] = (byte)(b.SideSolid.Any ? 5 : 1);
            }
        }

        Section At(int cx, int cy, int cz)
        {
            var at = (cx, cy, cz); if (last != null && lastAt == at && !last.Stale && !last.Stirred) return last;
            if (!sections.TryGetValue(at, out var s)) sections[at] = s = new Section();
            if (s.Checked != turn || s.Stale || s.Stirred)
            {
                s.Checked = turn; var chunk = cy < 0 ? null : ba.GetChunk(cx, cy, cz);
                if (chunk == null) { s.Chunk = null; s.Data = null; s.Solid = s.Wet = s.SolidParts = s.WetParts = null; }
                else
                {
                    chunk.Unpack_ReadOnly(); var data = chunk.Data as ChunkData;
                    // Now and then it is read again even if nothing was heard, so that nothing unheard of stays wrong for long.
                    if (s.Stale || !ReferenceEquals(s.Chunk, chunk) || !ReferenceEquals(s.Data, data) || now - s.Read > (Hears ? 20 + (cx * 7 + cy * 3 + cz) % 5 : .25)) Read(s, chunk, data); else if (s.Stirred) Amend(s, data);
                }
            }
            (last, lastAt) = (s, at); return s;
        }

        void Amend(Section s, ChunkData data)
        {
            int[] now; lock (s.Changed) { s.Stirred = false; now = s.Changed.ToArray(); s.Changed.Clear(); }
            foreach (int k in now)
            {
                int block = data.GetSolidBlock(k), fluid = data.GetFluid(k); bool Is(int id, int want) => id > 0 && id < kind.Length && (kind[id] & want) != 0;
                Put(Is(block, 1) || Is(fluid, 4), k, ref s.Solid, ref s.SolidParts); Put(Is(fluid, 2), k, ref s.Wet, ref s.WetParts);
            }
        }

        /// <summary>A part that has lost a block may have others, so it goes on saying that there is something until the chunk is read again.</summary>
        static void Put(bool there, int k, ref ulong[] bits, ref ulong[] parts)
        {
            if (!there) { if (bits != null) bits[k >> 6] &= ~(1UL << (k & 63)); return; }
            bits ??= new ulong[512]; parts ??= new ulong[8]; bits[k >> 6] |= 1UL << (k & 63); int x = k & 31, z = k >> 5 & 31, y = k >> 10, p = (y >> 2) * 64 + (z >> 2) * 8 + (x >> 2); parts[p >> 6] |= 1UL << (p & 63);
        }

        void Read(Section s, IWorldChunk chunk, ChunkData data)
        {
            if (kind.Length == 0) Kinds();
            if (!ReferenceEquals(s.Data, data)) { if (s.Data != null) watched.Remove(s.Data); if (data != null) watched.AddOrUpdate(data, s); }
            lock (s.Changed) { s.Changed.Clear(); s.Stirred = false; }
            (s.Chunk, s.Data, s.Read, s.Stale) = (chunk, data, now, false); s.Solid = s.Wet = s.SolidParts = s.WetParts = null; if (data == null) return;
            Layer(data.blocksLayer, 1, ref s.Solid, ref s.SolidParts); Layer(data.fluidsLayer, 2, ref s.Wet, ref s.WetParts); Layer(data.fluidsLayer, 4, ref s.Solid, ref s.SolidParts);
        }

        void Layer(BlockChunkDataLayer layer, int want, ref ulong[] bits, ref ulong[] parts)
        {
            var palette = layer?.palette; if (palette == null) return;
            bool any = false; for (int i = 0; i < palette.Length && i < layer.paletteCount && !any; i++) any = palette[i] < kind.Length && (kind[palette[i]] & want) != 0; if (!any) return;
            bits ??= new ulong[512]; parts ??= new ulong[8];
            for (int k = 0; k < 32768; k++)
            {
                int id = layer.GetUnsafe(k); if (id == 0 || id >= kind.Length || (kind[id] & want) == 0) continue;
                bits[k >> 6] |= 1UL << (k & 63); int x = k & 31, z = k >> 5 & 31, y = k >> 10, p = (y >> 2) * 64 + (z >> 2) * 8 + (x >> 2); parts[p >> 6] |= 1UL << (p & 63);
            }
        }

        static bool Bit(ulong[] bits, int k) => bits != null && (bits[k >> 6] >> (k & 63) & 1) != 0;
        public bool Loaded(int x, int y, int z) => y >= 0 && At(x >> 5, y >> 5, z >> 5).Chunk != null;
        /// <summary>Single-lookup water-surface state for wave fetch rays: -1 unloaded, 0 dry/blocked, 1 open water.</summary>
        public int SurfaceState(int x, int y, int z)
        {
            if (y < 0) return 0;
            int cy = y >> 5, ly = y & 31, k = ly << 10 | (z & 31) << 5 | x & 31;
            var s = At(x >> 5, cy, z >> 5);
            if (s.Chunk == null) return -1;
            if (!Bit(s.Wet, k) || Bit(s.Solid, k)) return 0;
            if (ly < 31) return Bit(s.Solid, k + 1024) ? 0 : 1;
            var above = At(x >> 5, cy + 1, z >> 5);
            return above.Chunk != null && Bit(above.Solid, (z & 31) << 5 | x & 31) ? 0 : 1;
        }
        public bool Solid(int x, int y, int z) => y >= 0 && Bit(At(x >> 5, y >> 5, z >> 5).Solid, (y & 31) << 10 | (z & 31) << 5 | x & 31);
        public bool Wet(int x, int y, int z) => y >= 0 && Bit(At(x >> 5, y >> 5, z >> 5).Wet, (y & 31) << 10 | (z & 31) << 5 | x & 31);

        /// <summary>
        /// Is there anything solid, or anything wet, in this room? It may say yes for something just outside of it.
        /// Nothing that floats or flies is anywhere near as large as four thousand chunks. Whoever asks for more has lost its way, and gets a no: every chunk of it would be looked up and kept, and the server would stand still over it.
        /// </summary>
        public bool Any(V3 lo, V3 hi, bool wet = false)
        {
            int x0 = Floor(lo.X) >> 2, x1 = Floor(hi.X) >> 2, y0 = System.Math.Max(0, Floor(lo.Y)) >> 2, y1 = Floor(hi.Y) >> 2, z0 = Floor(lo.Z) >> 2, z1 = Floor(hi.Z) >> 2;
            double wide = (double)(x1 >> 3) - (x0 >> 3) + 1, high = (double)(y1 >> 3) - (y0 >> 3) + 1, deep = (double)(z1 >> 3) - (z0 >> 3) + 1; if (wide > 0 && high > 0 && deep > 0 && wide * high * deep > 4096) return false;
            for (int cy = y0 >> 3; cy <= y1 >> 3; cy++) for (int cz = z0 >> 3; cz <= z1 >> 3; cz++) for (int cx = x0 >> 3; cx <= x1 >> 3; cx++)
            {
                var s = At(cx, cy, cz); var parts = wet ? s.WetParts : s.SolidParts; if (parts == null) continue;
                int xa = System.Math.Max(x0, cx << 3), xb = System.Math.Min(x1, (cx << 3) + 7);
                for (int y = System.Math.Max(y0, cy << 3); y <= y1 && y >> 3 == cy; y++) for (int z = System.Math.Max(z0, cz << 3); z <= z1 && z >> 3 == cz; z++)
                    if ((parts[y & 7] >> ((z & 7) * 8 + (xa & 7)) & (1UL << (xb - xa + 1)) - 1) != 0) return true;
            }
            return false;
        }

        /// <summary>The highest wet block of a column between two heights, or less than nothing.</summary>
        public int Wettest(int x, int z, int hi, int lo)
        {
            for (int y = hi; y >= System.Math.Max(0, lo);)
            {
                var s = At(x >> 5, y >> 5, z >> 5); if (s.Wet == null) { y = (y >> 5 << 5) - 1; continue; }
                if (Bit(s.Wet, (y & 31) << 10 | (z & 31) << 5 | x & 31)) return y;
                y--;
            }
            return -1;
        }

        static int Floor(double v) => (int)System.Math.Floor(v);
    }
}

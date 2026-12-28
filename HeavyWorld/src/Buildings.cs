using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AtlasCore.Api;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace HeavyWorld
{
    /// <summary>
    /// Server: buildings stand on natural ground, or they tip and fall as heavy rigid bodies.
    /// Step 1: flood-fill downward-first to natural ground (resumable across ticks within a 1.5 ms/tick budget;
    /// pieces capped at 3,000 blocks and assembled at most one per tick so even a 15,000-block castle never stalls the server).
    /// Step 2: real Euler-Bernoulli bending moment check on cantilevered spans using <see cref="Matter.JointMoment"/> and <see cref="Weights"/>.
    /// </summary>
    public sealed class Buildings
    {
        public const string Is = "heavyBuilding";
        const double Gravity = 9.81, CreakSec = 0.15;
        const int LocalMaxBlocks = 1500, LocalMaxReach = 24;

        sealed class State { public long Blocks = -1; public double Age, Rest, Fast; public bool Down; }

        sealed class Trigger
        {
            public BlockPos Removed;
            public BlockPos Seed;
            public IPlayer By;
            public bool Placed;
            public int Retries;
        }

        sealed class SearchJob
        {
            public readonly Trigger Source;
            public readonly BlockPos Start;
            public readonly Dictionary<int, Queue<BlockPos>> Buckets = new();
            public int MinY = int.MaxValue;
            public readonly HashSet<BlockPos> Visited = new();
            public readonly List<BlockPos> Component = new();
            public readonly HashSet<BlockPos> ComponentSet = new();
            public bool Anchored, ClaimBlocked;

            public SearchJob(Trigger source, BlockPos start)
            {
                Source = source;
                Start = start;
                Push(start);
            }

            public void Push(BlockPos p)
            {
                if (!Visited.Add(p)) return;
                if (!Buckets.TryGetValue(p.Y, out var q)) Buckets[p.Y] = q = new Queue<BlockPos>();
                q.Enqueue(p);
                if (p.Y < MinY) MinY = p.Y;
            }

            public bool TryPopLowest(out BlockPos p)
            {
                while (Buckets.Count > 0)
                {
                    if (!Buckets.TryGetValue(MinY, out var q)) { MinY = Buckets.Keys.Min(); q = Buckets[MinY]; }
                    if (q.Count > 0) { p = q.Dequeue(); if (q.Count == 0) { Buckets.Remove(MinY); MinY = Buckets.Count > 0 ? Buckets.Keys.Min() : int.MaxValue; } return true; }
                    Buckets.Remove(MinY);
                    MinY = Buckets.Count > 0 ? Buckets.Keys.Min() : int.MaxValue;
                }
                p = null;
                return false;
            }
        }

        sealed class PendingDrop
        {
            public List<BlockPos> Blocks;
            public Vec3d Anchor;
            public IPlayer By;
            public double Wait;
            public bool Sounded;
        }

        sealed class SplitJob
        {
            public readonly Queue<List<BlockPos>> Pieces = new();
            public readonly Vec3d Anchor;
            public readonly IPlayer By;

            /// <summary>
            /// Partitions a huge unsupported structure cleanly along spatial grid planes (bottom layers first)
            /// in O(N) time with zero tiny slivers, capping every piece at &lt;= <paramref name="cap"/> blocks.
            /// </summary>
            public SplitJob(List<BlockPos> blocks, Vec3d anchor, IPlayer by, int cap)
            {
                (Anchor, By) = (anchor, by);
                int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
                foreach (var p in blocks)
                {
                    if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
                    if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
                    if (p.Z < minZ) minZ = p.Z; if (p.Z > maxZ) maxZ = p.Z;
                }
                int need = Math.Max(2, (blocks.Count + cap - 1) / cap);
                int sx = Math.Max(1, maxX - minX + 1), sy = Math.Max(1, maxY - minY + 1), sz = Math.Max(1, maxZ - minZ + 1);
                int gx = 1, gy = 1, gz = 1;
                while (gx * gy * gz < need)
                {
                    double rx = (double)sx / gx, ry = (double)sy / gy, rz = (double)sz / gz;
                    if (ry >= rx && ry >= rz) gy++;
                    else if (rx >= rz) gx++;
                    else gz++;
                }
                var buckets = new Dictionary<(int Iy, int Ix, int Iz), List<BlockPos>>();
                foreach (var p in blocks)
                {
                    int ix = Math.Min(gx - 1, (p.X - minX) * gx / sx);
                    int iy = Math.Min(gy - 1, (p.Y - minY) * gy / sy);
                    int iz = Math.Min(gz - 1, (p.Z - minZ) * gz / sz);
                    var key = (iy, ix, iz);
                    if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<BlockPos>();
                    list.Add(p);
                }
                // Enqueue bottom-most sections first so lower pieces fall clear before upper sections detach.
                foreach (var kv in buckets.OrderBy(k => k.Key.Iy).ThenBy(k => k.Key.Ix).ThenBy(k => k.Key.Iz))
                {
                    var list = kv.Value;
                    for (int i = 0; i < list.Count; i += cap)
                        Pieces.Enqueue(list.GetRange(i, Math.Min(cap, list.Count - i)));
                }
            }
        }

        readonly ICoreServerAPI api;
        readonly IAtlasPhysicsApi atlas;
        readonly Settings settings;
        readonly Dictionary<Guid, State> known = new();
        readonly Queue<Trigger> pending = new();
        readonly HashSet<(int X, int Y, int Z, bool Placed)> queued = new();
        readonly Queue<SearchJob> jobs = new();
        readonly Queue<Trigger> cantilevers = new();
        readonly Queue<PendingDrop> drops = new();
        readonly Queue<SplitJob> splits = new();
        readonly HashSet<BlockPos> collapsing = new();
        SearchJob active;
        double look;

        /// <summary>Set while HeavyWorld itself removes blocks to avoid re-entrant BreakBlock notifications.</summary>
        [ThreadStatic] public static bool SuppressHooks;

        IBlockAccessor Ba => api.World.BlockAccessor;
        internal IBlockAccessor ServerAccessor => Ba;

        public Buildings(ICoreServerAPI api, IAtlasPhysicsApi atlas, Settings settings)
        {
            (this.api, this.atlas, this.settings) = (api, atlas, settings);
            api.Event.RegisterGameTickListener(Tick, 50);
        }

        public static bool IsBuilding(ISubGridBody b) => b.Tags.ContainsKey(Is);
        public bool IsCollapsing(BlockPos p) => p != null && collapsing.Contains(p);
        public bool Busy => active != null || jobs.Count > 0 || cantilevers.Count > 0 || pending.Count > 0 || drops.Count > 0 || splits.Count > 0;
        /// <summary>Last tick's structural search duration in milliseconds (excluding Atlas Assemble).</summary>
        public double LastSearchMs { get; private set; }
        /// <summary>Last tick's piece-assembly duration in milliseconds.</summary>
        public double LastAssembleMs { get; private set; }

        // ------------------------------------------------------------ block classification

        /// <summary>Empty or non-structural ground cover (air, liquids, grass, flowers, leaves, snow layers).</summary>
        public static bool IsVoid(Block b)
        {
            if (b == null || b.Id == 0 || b.IsLiquid()) return true;
            if (b.BlockMaterial is EnumBlockMaterial.Air or EnumBlockMaterial.Water or EnumBlockMaterial.Lava or EnumBlockMaterial.Fire or EnumBlockMaterial.Leaves) return true;
            if (b.FirstCodePart() is "spiderweb" or "cobweb") return true;
            return Underfoot.GivesWay(b);
        }

        /// <summary>Whether removing this block could have been carrying load for anything else.</summary>
        public static bool CanSupport(Block b)
        {
            if (IsVoid(b)) return false;
            return b.CollisionBoxes is { Length: > 0 } || b.SideSolid.Any || b is Vintagestory.GameContent.BlockMicroBlock || b.FirstCodePart().StartsWith("slantedroofing") || b.FirstCodePart().StartsWith("suppportbeam") || b.FirstCodePart().StartsWith("supportbeam");
        }

        /// <summary>Natural terrain and living standing trees. Crafted earthen/stone blocks (cobble, mudbrick, daub, rammed earth) are buildings, not ground.</summary>
        public static bool IsNatural(Block b)
        {
            if (b == null || b.Id == 0) return false;
            if (b.BlockMaterial is EnumBlockMaterial.Mantle or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand or EnumBlockMaterial.Ore) return true;
            if (Tree.Grown(b)) return true;
            string path = b.Code?.Path ?? "";
            return path.StartsWith("rock-") || path.StartsWith("ore-") || path.StartsWith("crackedrock-")
                || path.StartsWith("soil-") || path.StartsWith("forestfloor-") || path.StartsWith("rawclay-")
                || path.StartsWith("muddygravel") || path.StartsWith("sludgygravel")
                || path.StartsWith("peat-") || path.StartsWith("bonysoil") || path.StartsWith("farmland-")
                || path.StartsWith("glacierice") || path.StartsWith("packedglacierice")
                || path.StartsWith("meteorite") || path.StartsWith("suevite");
        }

        /// <summary>Natural ground that sits solidly on earth below it (not an unsupported mine ceiling or dirt bridge over air).</summary>
        public static bool IsGrounded(IBlockAccessor ba, BlockPos p, Block b = null)
        {
            b ??= ba.GetBlock(p, BlockLayersAccess.Solid);
            if (!IsNatural(b)) return false;
            if (b.BlockMaterial == EnumBlockMaterial.Mantle || p.Y <= 1 || Tree.Grown(b)) return true;
            // Solid earth has continuous natural ground beneath it (3 blocks down, or down to bedrock).
            // A 1–3 block mine ceiling over air hits the mine cavern and must rely on walls or props.
            var probe = new BlockPos(p.X, p.Y, p.Z, 0);
            for (int k = 1; k <= 3; k++)
            {
                if (p.Y - k <= 0) return true;
                probe.Y = p.Y - k;
                if (!IsNatural(ba.GetBlock(probe, BlockLayersAccess.Solid))) return false;
            }
            return true;
        }

        static bool IsPitched(Block b)
        {
            if (b == null) return false;
            string c = b.FirstCodePart();
            return c.StartsWith("slantedroofing") || c.Contains("stairs") || c.StartsWith("beam-") || b.Attributes?["atlasSewn"].AsBool(false) == true;
        }

        static readonly (int X, int Y, int Z)[] Faces = { (0, -1, 0), (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1), (0, 1, 0) };
        static readonly (int X, int Y, int Z)[] Horiz = { (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1) };
        static readonly (int X, int Y, int Z)[] RoofDiag = { (1, 1, 0), (-1, 1, 0), (0, 1, 1), (0, 1, -1), (1, -1, 0), (-1, -1, 0), (0, -1, 1), (0, -1, -1) };

        bool IsLooseGround(Block b) => HeavyWorldSystem.SlidesOn(api.World) && Slides.IsManaged(b);

        bool Permitted(BlockPos p, IPlayer by)
        {
            var claims = api.World.Claims;
            if (claims == null) return true;
            if (by == null) return claims.Get(p) is not { Length: > 0 };
            return claims.TestAccess(by, p, EnumBlockAccessFlags.BuildOrBreak) == EnumWorldAccessResponse.Granted;
        }

        // ------------------------------------------------------------ triggers

        public void OnRemoved(BlockPos pos, int oldBlockId, IPlayer by = null)
        {
            if (SuppressHooks || pos == null || pos.dimension != 0 || !HeavyWorldSystem.BuildingsOn(api.World)) return;
            if (collapsing.Contains(pos)) return;
            if (oldBlockId > 0 && api.World.GetBlock(oldBlockId) is { } old && !CanSupport(old)) return;
            var p = pos.Copy();
            if (!queued.Add((p.X, p.Y, p.Z, false))) return;
            pending.Enqueue(new Trigger { Removed = p, Seed = p, By = by, Placed = false });
        }

        public void OnPlaced(BlockPos pos, IPlayer by = null)
        {
            if (SuppressHooks || pos == null || pos.dimension != 0 || !HeavyWorldSystem.BuildingsOn(api.World)) return;
            var b = Ba.GetBlock(pos, BlockLayersAccess.Solid);
            if (!CanSupport(b) || IsGrounded(Ba, pos, b) || IsLooseGround(b)) return;
            var p = pos.Copy();
            if (!queued.Add((p.X, p.Y, p.Z, true))) return;
            pending.Enqueue(new Trigger { Removed = p, Seed = p, By = by, Placed = true });
        }

        // ------------------------------------------------------------ tick (budgeted <= 1.5 ms search + <= 1 piece assemble)

        public void Tick(float dt)
        {
            double budgetMs = Math.Clamp(settings.BuildingBudgetMs, 0.2, 10.0);
            var sw = Stopwatch.StartNew();

            if (HeavyWorldSystem.BuildingsOn(api.World))
            {
                // 1. Advance incremental piece splitting (at most one piece extracted per tick within budget)
                // and resumable structural searches within the tick budget.
                if (splits.Count > 0 && drops.Count < 2 && sw.Elapsed.TotalMilliseconds < budgetMs)
                    StepSplit(splits.Peek());

                while (sw.Elapsed.TotalMilliseconds < budgetMs)
                {
                    if (active != null)
                    {
                        if (!Advance(active, sw, budgetMs)) break;
                        Finish(active);
                        active = null;
                        continue;
                    }
                    if (cantilevers.Count > 0)
                    {
                        var cTrig = cantilevers.Dequeue();
                        if (!collapsing.Contains(cTrig.Seed)) CheckCantilever(cTrig, sw, budgetMs);
                        continue;
                    }
                    if (jobs.Count > 0)
                    {
                        var next = jobs.Dequeue();
                        if (collapsing.Contains(next.Start)) continue;
                        active = next;
                        continue;
                    }
                    if (pending.Count == 0) break;
                    var trig = pending.Dequeue();
                    queued.Remove((trig.Seed.X, trig.Seed.Y, trig.Seed.Z, trig.Placed));
                    StartTrigger(trig);
                }

                LastSearchMs = sw.Elapsed.TotalMilliseconds;
                LastAssembleMs = 0;

                // 2. Advance pending creak timers and assemble at most one piece per tick.
                if (drops.Count > 0)
                {
                    var head = drops.Peek();
                    if (!head.Sounded) { head.Sounded = true; Creak(head.Blocks, head.Anchor); }
                    head.Wait -= dt;
                    if (head.Wait <= 0)
                    {
                        drops.Dequeue();
                        double t0 = sw.Elapsed.TotalMilliseconds;
                        AssembleDrop(head);
                        LastAssembleMs = sw.Elapsed.TotalMilliseconds - t0;
                    }
                }
            }
            else if (active != null || jobs.Count > 0 || cantilevers.Count > 0 || pending.Count > 0 || drops.Count > 0 || splits.Count > 0)
            {
                active = null; jobs.Clear(); cantilevers.Clear(); pending.Clear(); queued.Clear(); drops.Clear(); splits.Clear(); collapsing.Clear();
                LastSearchMs = 0;
            }

            // 3. Monitor active falling building pieces (thud, split on mining, settle out of sight).
            var bodies = atlas.GetAllBodies().Where(IsBuilding).ToList();
            if (bodies.Count == 0) { if (known.Count > 0) known.Clear(); return; }
            foreach (var id in known.Keys.Where(k => bodies.All(b => b.Id != k)).ToList()) known.Remove(id);
            foreach (var b in bodies)
            {
                if (!known.TryGetValue(b.Id, out var s)) known[b.Id] = s = new State { Blocks = b.BlocksVersion };
                s.Age += dt;
                if (b.IsSleeping) s.Rest += dt;
                else
                {
                    s.Rest = 0;
                    double fast = b.LinearVelocity.Length() + b.AngularVelocity.Length() * b.BoundingRadius;
                    if (s.Fast > 4 && fast < s.Fast * .55 && !s.Down) { s.Down = true; Thud(b, s.Fast); }
                    s.Fast = Math.Max(fast, s.Fast * .7);
                }
                if (b.BlocksVersion != s.Blocks) { SplitParts(b, s); s.Blocks = b.BlocksVersion; }
            }
            if ((look -= dt) > 0) return;
            look = 3;
            Tidy(bodies);
        }

        void StartTrigger(Trigger trig)
        {
            if (trig.Placed)
            {
                var b = Ba.GetBlock(trig.Seed, BlockLayersAccess.Solid);
                if (IsVoid(b) || IsGrounded(Ba, trig.Seed, b) || IsLooseGround(b)) return;
                // Placing a block on an overhang only runs a quick connectivity + cantilever snap check.
                jobs.Enqueue(new SearchJob(trig, trig.Seed));
                return;
            }

            // Enqueue every qualifying structural neighbor into the resumable job queue so budget yields never drop a neighbor.
            foreach (var (dx, dy, dz) in Faces)
            {
                var n = trig.Removed.AddCopy(dx, dy, dz);
                if (n.Y < 1 || n.Y >= Ba.MapSizeY || collapsing.Contains(n)) continue;
                var b = Ba.GetBlock(n, BlockLayersAccess.Solid);
                if (IsVoid(b) || Tree.Grown(b) || IsLooseGround(b)) continue;
                if (IsNatural(b))
                {
                    // Natural rock/soil below what was broken never lost support; solid earth is anchored.
                    if (dy < 0 || IsGrounded(Ba, n, b)) continue;
                }
                var sub = new Trigger { Removed = trig.Removed, Seed = n, By = trig.By, Placed = false };
                jobs.Enqueue(new SearchJob(sub, n));
            }
        }

        // ------------------------------------------------------------ Step 1: downward-first ground search

        bool Advance(SearchJob job, Stopwatch sw, double budgetMs)
        {
            int steps = 0;
            var probe = new BlockPos(0);
            while (job.TryPopLowest(out var p))
            {
                if ((++steps & 15) == 0 && sw.Elapsed.TotalMilliseconds >= budgetMs) { job.Buckets.TryAdd(p.Y, new Queue<BlockPos>()); job.Buckets[p.Y].Enqueue(p); job.MinY = Math.Min(job.MinY, p.Y); return false; }
                if (collapsing.Contains(p)) continue;
                if (Ba.GetChunkAtBlockPos(p) == null) { job.Anchored = true; return true; }
                var b = Ba.GetBlock(p, BlockLayersAccess.Solid);
                if (IsVoid(b)) continue;
                if (IsGrounded(Ba, p, b)) { job.Anchored = true; return true; }
                if (!Permitted(p, job.Source.By)) { job.ClaimBlocked = true; job.Anchored = true; return true; }

                job.Component.Add(p);
                job.ComponentSet.Add(p);
                bool nat = IsNatural(b);
                bool pitched = IsPitched(b);

                foreach (var (dx, dy, dz) in Faces)
                {
                    // Natural rock/soil cannot hang in tension from a block above it (mine ceilings rely on walls or props below).
                    if (nat && dy > 0) continue;
                    int nx = p.X + dx, ny = p.Y + dy, nz = p.Z + dz;
                    if (ny < 1 || ny >= Ba.MapSizeY) continue;
                    probe.Set(nx, ny, nz);
                    if (job.Visited.Contains(probe)) continue;
                    var nb = Ba.GetBlock(probe, BlockLayersAccess.Solid);
                    if (IsVoid(nb)) continue;
                    if (IsGrounded(Ba, probe, nb)) { job.Anchored = true; return true; }
                    if (IsLooseGround(nb)) { if (HeavyWorldSystem.Ground?.IsStampedBlock(nx, ny, nz) == true) { job.Anchored = true; return true; } continue; }
                    if (!Permitted(probe, job.Source.By)) { job.ClaimBlocked = true; job.Anchored = true; return true; }
                    job.Push(new BlockPos(nx, ny, nz, 0));
                }

                foreach (var (dx, dy, dz) in RoofDiag)
                {
                    if (nat && dy > 0) continue;
                    if (dy < 0 && !pitched) continue;
                    int nx = p.X + dx, ny = p.Y + dy, nz = p.Z + dz;
                    if (ny < 1 || ny >= Ba.MapSizeY) continue;
                    probe.Set(nx, ny, nz);
                    if (job.Visited.Contains(probe)) continue;
                    var nb = Ba.GetBlock(probe, BlockLayersAccess.Solid);
                    if (IsVoid(nb)) continue;
                    if (dy > 0 && !IsPitched(nb)) continue;
                    if (IsGrounded(Ba, probe, nb)) { job.Anchored = true; return true; }
                    if (IsLooseGround(nb)) { if (HeavyWorldSystem.Ground?.IsStampedBlock(nx, ny, nz) == true) { job.Anchored = true; return true; } continue; }
                    if (!Permitted(probe, job.Source.By)) { job.ClaimBlocked = true; job.Anchored = true; return true; }
                    job.Push(new BlockPos(nx, ny, nz, 0));
                }
            }
            return true;
        }

        void Finish(SearchJob job)
        {
            if (!job.Anchored && !job.ClaimBlocked)
            {
                if (job.Component.Count > 0) QueuePieces(job.Component, job.ComponentSet, Center(job.Source.Removed), job.Source.By);
                return;
            }
            // Step 1 found ground. Queue Step 2 (cantilever bending strength check) so it runs with a clean tick budget instead of aborting on tail budget.
            if (!job.ClaimBlocked) cantilevers.Enqueue(job.Source);
        }

        // ------------------------------------------------------------ Step 2: real bending moment & iterative crack propagation

        /// <summary>
        /// Checks whether any overhanging blocks near the edited block exceed the real bending moment capacity
        /// (<see cref="Matter.JointMoment"/>) of their supporting joint. Bounded strictly to overhanging spans
        /// (stops at grounded walls/columns so editing one room of a 15,000-block castle only inspects that room).
        /// </summary>
        void CheckCantilever(Trigger trig, Stopwatch sw, double budgetMs)
        {
            var seed = trig.Seed;
            var seedBlock = Ba.GetBlock(seed, BlockLayersAccess.Solid);
            if (IsVoid(seedBlock) || IsGrounded(Ba, seed, seedBlock) || IsLooseGround(seedBlock)) return;
            var colCache = new Dictionary<(int, int, int), bool>();
            if (IsCompressionColumn(seed, colCache)) return;

            // 1. Collect the local overhanging region bounded by Root Supports (grounded earth + vertical compression columns).
            var overhang = new Dictionary<BlockPos, Block>();
            var roots = new HashSet<BlockPos>();
            var frontier = new Queue<BlockPos>();
            frontier.Enqueue(seed);
            overhang[seed] = seedBlock;
            var probe = new BlockPos(0);
            int visitedChecks = 0;

            double maxMs = budgetMs * 2.5;
            while (frontier.Count > 0 && overhang.Count < LocalMaxBlocks)
            {
                if ((++visitedChecks & 31) == 0 && sw.Elapsed.TotalMilliseconds >= maxMs)
                {
                    if (trig.Retries < 3) { trig.Retries++; cantilevers.Enqueue(trig); }
                    return;
                }
                var p = frontier.Dequeue();
                var b = overhang[p];
                bool nat = IsNatural(b), pitched = IsPitched(b);

                foreach (var (dx, dy, dz) in Faces)
                {
                    if (nat && dy > 0) continue;
                    int nx = p.X + dx, ny = p.Y + dy, nz = p.Z + dz;
                    if (ny < 1 || ny >= Ba.MapSizeY) continue;
                    probe.Set(nx, ny, nz);
                    if (overhang.ContainsKey(probe) || roots.Contains(probe)) continue;
                    var nb = Ba.GetBlock(probe, BlockLayersAccess.Solid);
                    if (IsVoid(nb)) continue;
                    var np = new BlockPos(nx, ny, nz, 0);
                    if (IsLooseGround(nb))
                    {
                        if (IsGrounded(Ba, np, nb) || HeavyWorldSystem.Ground?.IsStampedBlock(nx, ny, nz) == true) roots.Add(np);
                        continue;
                    }
                    if (Math.Abs(nx - seed.X) > LocalMaxReach || Math.Abs(ny - seed.Y) > LocalMaxReach || Math.Abs(nz - seed.Z) > LocalMaxReach
                        || IsGrounded(Ba, np, nb) || !Permitted(np, trig.By) || IsCompressionColumn(np, colCache))
                    {
                        roots.Add(np);
                        continue;
                    }
                    overhang[np] = nb;
                    frontier.Enqueue(np);
                }

                foreach (var (dx, dy, dz) in RoofDiag)
                {
                    if (nat && dy > 0) continue;
                    if (dy < 0 && !pitched) continue;
                    int nx = p.X + dx, ny = p.Y + dy, nz = p.Z + dz;
                    if (ny < 1 || ny >= Ba.MapSizeY) continue;
                    probe.Set(nx, ny, nz);
                    if (overhang.ContainsKey(probe) || roots.Contains(probe)) continue;
                    var nb = Ba.GetBlock(probe, BlockLayersAccess.Solid);
                    if (IsVoid(nb) || (dy > 0 && !IsPitched(nb))) continue;
                    var np = new BlockPos(nx, ny, nz, 0);
                    if (IsLooseGround(nb))
                    {
                        if (IsGrounded(Ba, np, nb) || HeavyWorldSystem.Ground?.IsStampedBlock(nx, ny, nz) == true) roots.Add(np);
                        continue;
                    }
                    if (Math.Abs(nx - seed.X) > LocalMaxReach || Math.Abs(ny - seed.Y) > LocalMaxReach || Math.Abs(nz - seed.Z) > LocalMaxReach
                        || IsGrounded(Ba, np, nb) || !Permitted(np, trig.By) || IsCompressionColumn(np, colCache))
                    {
                        roots.Add(np);
                        continue;
                    }
                    overhang[np] = nb;
                    frontier.Enqueue(np);
                }
            }

            if (overhang.Count == 0 || overhang.Count >= LocalMaxBlocks) return;
            if (roots.Count == 0) { QueuePieces(overhang.Keys.ToList(), null, Center(trig.Removed), trig.By); return; }

            // Precompute real weight (N) and single-layer joint moment capacity (N·m) once per overhanging block.
            if (sw.Elapsed.TotalMilliseconds >= maxMs)
            {
                if (trig.Retries < 3) { trig.Retries++; cantilevers.Enqueue(trig); }
                return;
            }
            var weight = new Dictionary<BlockPos, double>(overhang.Count);
            var cap1 = new Dictionary<BlockPos, double>(overhang.Count);
            int wCount = 0;
            foreach (var (pos, blk) in overhang)
            {
                if ((++wCount & 31) == 0 && sw.Elapsed.TotalMilliseconds >= maxMs)
                {
                    if (trig.Retries < 3) { trig.Retries++; cantilevers.Enqueue(trig); }
                    return;
                }
                var be = Ba.GetBlockEntity(pos);
                var boxes = blk.GetCollisionBoxes(Ba, pos);
                double kg = Weights.Of(be) ?? Weights.Of(blk, boxes);
                weight[pos] = kg * Gravity;
                cap1[pos] = Matter.JointMoment(blk);
            }

            foreach (var r in roots) cap1[r] = Matter.JointMoment(Ba.GetBlock(r, BlockLayersAccess.Solid));

            // 2. Iterative stress redistribution: build shortest horizontal-reach load tree from roots,
            // compute exact subtree bending moments M = W * r across every horizontal/diagonal joint,
            // crack overstressed joints, and re-route until stable or detached.
            var cracked = new HashSet<(BlockPos From, BlockPos To)>();
            var parent = new Dictionary<BlockPos, BlockPos>(overhang.Count);
            var order = new List<BlockPos>(overhang.Count);
            var dist = new Dictionary<BlockPos, int>(overhang.Count);
            Vec3d snapPoint = null;
            int snapCount = 0;

            for (int iter = 0; iter < 32; iter++)
            {
                if (sw.Elapsed.TotalMilliseconds >= budgetMs * 2.5) break;
                parent.Clear(); order.Clear(); dist.Clear();
                // 0-1 BFS: stepping straight UP/DOWN on a beam adds 0 horizontal reach; horizontal/diagonal adds +1.
                var q0 = new Queue<BlockPos>();
                var q1 = new Queue<BlockPos>();
                foreach (var r in roots) { dist[r] = 0; q0.Enqueue(r); }

                while (q0.Count > 0 || q1.Count > 0)
                {
                    var cur = q0.Count > 0 ? q0.Dequeue() : q1.Dequeue();
                    int d0 = dist[cur];
                    bool curRoot = roots.Contains(cur);
                    Block curBlock = curRoot ? Ba.GetBlock(cur, BlockLayersAccess.Solid) : overhang[cur];
                    bool curPitched = IsPitched(curBlock);

                    foreach (var (dx, dy, dz) in Faces)
                    {
                        var np = cur.AddCopy(dx, dy, dz);
                        if (!overhang.TryGetValue(np, out var nb)) continue;
                        // Natural rock/soil cannot hang below a support above it.
                        if (dy < 0 && IsNatural(nb)) continue;
                        if (cracked.Contains((cur, np)) || cracked.Contains((np, cur))) continue;
                        int step = dx == 0 && dz == 0 ? 0 : 1;
                        int nd = d0 + step;
                        if (dist.TryGetValue(np, out int old) && old <= nd) continue;
                        dist[np] = nd;
                        parent[np] = cur;
                        if (step == 0) q0.Enqueue(np); else q1.Enqueue(np);
                    }
                    foreach (var (dx, dy, dz) in RoofDiag)
                    {
                        if (dy < 0 && !curPitched) continue;
                        var np = cur.AddCopy(dx, dy, dz);
                        if (!overhang.TryGetValue(np, out var nb)) continue;
                        if (dy > 0 && !IsPitched(nb)) continue;
                        if (dy < 0 && IsNatural(nb)) continue;
                        if (cracked.Contains((cur, np)) || cracked.Contains((np, cur))) continue;
                        int nd = d0 + 1;
                        if (dist.TryGetValue(np, out int old) && old <= nd) continue;
                        dist[np] = nd;
                        parent[np] = cur;
                        q1.Enqueue(np);
                    }
                }

                // Exact topological tree order from roots via parent links (handles loads both above and hanging below a beam).
                var kids = new Dictionary<BlockPos, List<BlockPos>>();
                foreach (var (u, par) in parent)
                {
                    if (!kids.TryGetValue(par, out var list)) kids[par] = list = new List<BlockPos>(2);
                    list.Add(u);
                }
                var tq = new Queue<BlockPos>();
                foreach (var r in roots) if (kids.ContainsKey(r)) tq.Enqueue(r);
                while (tq.Count > 0)
                {
                    var cur = tq.Dequeue();
                    if (!kids.TryGetValue(cur, out var list)) continue;
                    foreach (var ch in list) { order.Add(ch); tq.Enqueue(ch); }
                }

                var subW = new Dictionary<BlockPos, double>(order.Count);
                var subWx = new Dictionary<BlockPos, double>(order.Count);
                var subWz = new Dictionary<BlockPos, double>(order.Count);
                foreach (var p in order) { double w = weight[p]; subW[p] = w; subWx[p] = w * (p.X + .5); subWz[p] = w * (p.Z + .5); }

                // First accumulate full subtree weights & horizontal moments up to the root so every joint sees its real load.
                for (int i = order.Count - 1; i >= 0; i--)
                {
                    var u = order[i];
                    var par = parent[u];
                    if (subW.ContainsKey(par)) { subW[par] += subW[u]; subWx[par] += subWx[u]; subWz[par] += subWz[u]; }
                }

                // Then crack root-most overstressed joints (where Euler-Bernoulli bending moment M is maximum).
                var newlyCracked = new List<(BlockPos From, BlockPos To)>();
                var severed = new HashSet<BlockPos>();
                for (int i = 0; i < order.Count; i++)
                {
                    var u = order[i];
                    var par = parent[u];
                    if (severed.Contains(par)) { severed.Add(u); continue; }
                    double w = subW[u];
                    if (w <= 0) continue;
                    if (u.X != par.X || u.Z != par.Z)
                    {
                        double jx = (u.X + par.X) * .5 + .5, jz = (u.Z + par.Z) * .5 + .5;
                        double cx = subWx[u] / w, cz = subWz[u] / w;
                        double arm = Math.Sqrt((cx - jx) * (cx - jx) + (cz - jz) * (cz - jz));
                        double moment = w * arm;
                        double parCap = cap1.TryGetValue(par, out double pc) ? pc : Matter.JointMoment(Ba.GetBlock(par, BlockLayersAccess.Solid));
                        // A beam socketed into a grounded compression root (e.g. oak timber resting on a stone wall) is governed by the beam's own bending capacity;
                        // an overhang cantilevered off a weaker overhanging block is limited by the weaker parent.
                        double baseCap = roots.Contains(par) ? cap1[u] : Math.Min(cap1[u], parCap);
                        double depth = JointDepth(u, par, baseCap, overhang, roots, cap1, cracked);
                        double capacity = baseCap * depth * depth;
                        if (moment > capacity)
                        {
                            newlyCracked.Add((par, u));
                            severed.Add(u);
                            snapPoint = (snapPoint ?? new Vec3d()).Add(jx, u.Y + .5, jz);
                            snapCount++;
                        }
                    }
                }

                if (newlyCracked.Count == 0) break;
                foreach (var e in newlyCracked) cracked.Add(e);
            }

            if (cracked.Count == 0) return;

            // Final reachability check with cracked joints removed: everything unreachable from roots falls.
            var alive = new HashSet<BlockPos>(roots);
            var bfs = new Queue<BlockPos>(roots);
            while (bfs.Count > 0)
            {
                var cur = bfs.Dequeue();
                Block curBlock = roots.Contains(cur) ? Ba.GetBlock(cur, BlockLayersAccess.Solid) : overhang[cur];
                bool curPitched = IsPitched(curBlock);
                foreach (var (dx, dy, dz) in Faces)
                {
                    var np = cur.AddCopy(dx, dy, dz);
                    if (!overhang.TryGetValue(np, out var nb) || alive.Contains(np)) continue;
                    if (dy < 0 && IsNatural(nb)) continue;
                    if (cracked.Contains((cur, np)) || cracked.Contains((np, cur))) continue;
                    alive.Add(np);
                    bfs.Enqueue(np);
                }
                foreach (var (dx, dy, dz) in RoofDiag)
                {
                    if (dy < 0 && !curPitched) continue;
                    var np = cur.AddCopy(dx, dy, dz);
                    if (!overhang.TryGetValue(np, out var nb) || alive.Contains(np)) continue;
                    if (dy > 0 && !IsPitched(nb)) continue;
                    if (dy < 0 && IsNatural(nb)) continue;
                    if (cracked.Contains((cur, np)) || cracked.Contains((np, cur))) continue;
                    alive.Add(np);
                    bfs.Enqueue(np);
                }
            }

            var fallen = overhang.Keys.Where(p => !alive.Contains(p) && Permitted(p, trig.By)).ToList();
            if (fallen.Count == 0) return;
            var anchor = snapCount > 0 ? snapPoint * (1.0 / snapCount) : Center(trig.Removed);
            QueuePieces(fallen, null, anchor, trig.By);
        }

        /// <summary>
        /// Effective vertical depth H (in blocks) of a continuous composite wall/beam section across the horizontal joint par → u.
        /// Uses transformed-section weighting √(cap_layer / baseCap) capped at 1 per layer so matching structural courses build H²
        /// section modulus while weak layers (hay/glass) add negligible stiffness.
        /// </summary>
        double JointDepth(BlockPos u, BlockPos par, double baseCap, Dictionary<BlockPos, Block> overhang, HashSet<BlockPos> roots, Dictionary<BlockPos, double> cap1, HashSet<(BlockPos, BlockPos)> cracked)
        {
            int dx = par.X - u.X, dz = par.Z - u.Z;
            double h = 1.0;
            double LayerWeight(int y)
            {
                var a = new BlockPos(u.X, y, u.Z, 0);
                var b = new BlockPos(u.X + dx, y, u.Z + dz, 0);
                if (!overhang.ContainsKey(a) && !roots.Contains(a)) return 0;
                if (!overhang.ContainsKey(b) && !roots.Contains(b)) return 0;
                if (cracked.Contains((b, a)) || cracked.Contains((a, b))) return 0;
                double ca = cap1.TryGetValue(a, out double va) ? va : Matter.JointMoment(Ba.GetBlock(a, BlockLayersAccess.Solid));
                double cb = cap1.TryGetValue(b, out double vb) ? vb : Matter.JointMoment(Ba.GetBlock(b, BlockLayersAccess.Solid));
                double w = Math.Min(ca, cb) / Math.Max(1.0, baseCap);
                return w < 0.05 ? 0 : Math.Min(1.0, Math.Sqrt(w));
            }
            for (int y = u.Y + 1; h < 6.0; y++) { double lw = LayerWeight(y); if (lw <= 0) break; h += lw; }
            for (int y = u.Y - 1; h < 6.0; y--) { double lw = LayerWeight(y); if (lw <= 0) break; h += lw; }
            return Math.Min(6.0, h);
        }

        /// <summary>True when p stands on a solid vertical column straight down to grounded earth (pure compression, zero overhang).</summary>
        bool IsCompressionColumn(BlockPos p, Dictionary<(int, int, int), bool> cache)
        {
            var key = (p.X, p.Y, p.Z);
            if (cache.TryGetValue(key, out bool cached)) return cached;
            var probe = new BlockPos(p.X, p.Y, p.Z, 0);
            bool ok = true;
            for (int y = p.Y; y >= 1; y--)
            {
                var k = (p.X, y, p.Z);
                if (cache.TryGetValue(k, out bool c)) { ok = c; break; }
                probe.Y = y;
                var b = Ba.GetBlock(probe, BlockLayersAccess.Solid);
                if (!CanSupport(b)) { ok = false; break; }
                if (IsGrounded(Ba, probe, b)) { ok = true; break; }
            }
            cache[key] = ok;
            return ok;
        }

        // ------------------------------------------------------------ piece splitting & assembly

        void QueuePieces(List<BlockPos> blocks, HashSet<BlockPos> set, Vec3d anchor, IPlayer by)
        {
            foreach (var p in blocks) collapsing.Add(p);
            int cap = Math.Clamp(settings.MaxPieceBlocks, 100, 3000);
            if (blocks.Count <= cap)
            {
                drops.Enqueue(new PendingDrop { Blocks = blocks, Anchor = anchor, By = by, Wait = CreakSec });
                return;
            }
            // Large collapses split along spatial sections (<= 650/piece, well within the 3,000 cap, zero slivers)
            // and assemble at most one section every 0.25 s so lower pieces fall clear and no single server tick exceeds 50 ms.
            splits.Enqueue(new SplitJob(blocks, anchor, by, Math.Min(cap, 650)));
        }

        /// <summary>Queues one pre-split spatial section per tick.</summary>
        void StepSplit(SplitJob job)
        {
            if (job.Pieces.Count == 0) { splits.Dequeue(); return; }
            var part = job.Pieces.Dequeue();
            if (part.Count > 0) drops.Enqueue(new PendingDrop { Blocks = part, Anchor = job.Anchor, By = job.By, Wait = drops.Count == 0 ? CreakSec : 0.25 });
            if (job.Pieces.Count == 0) splits.Dequeue();
        }

        void AssembleDrop(PendingDrop drop)
        {
            // Re-verify blocks are still present and permitted before assembling.
            var live = new List<BlockPos>(drop.Blocks.Count);
            foreach (var p in drop.Blocks)
            {
                collapsing.Remove(p);
                var b = Ba.GetBlock(p, BlockLayersAccess.Solid);
                if (IsVoid(b) || !Permitted(p, drop.By)) continue;
                live.Add(p);
            }
            if (live.Count == 0) return;

            SuppressHooks = true;
            ISubGridBody body;
            try
            {
                body = atlas.Assemble("building", live, new Dictionary<string, string> { [Is] = "1", ["atlasSimple"] = "1" });
            }
            finally { SuppressHooks = false; }
            if (body == null) return;

            // Tip away from where the last support was.
            var com = body.Position;
            double dx = com.X - drop.Anchor.X, dz = com.Z - drop.Anchor.Z, len = Math.Sqrt(dx * dx + dz * dz);
            Vec3d axis;
            if (len > .05) axis = new Vec3d(dz / len, 0, -dx / len);
            else { double a = api.World.Rand.NextDouble() * GameMath.TWOPI; axis = new Vec3d(Math.Cos(a), 0, Math.Sin(a)); }
            double spin = Math.Clamp(.22 / Math.Max(1, Math.Sqrt(body.BoundingRadius)), .04, .2);
            body.AngularVelocity = axis * spin;
            body.LinearVelocity = new Vec3d(0, -.08, 0);
            body.Wake();
            known[body.Id] = new State { Blocks = body.BlocksVersion };
        }

        // ------------------------------------------------------------ cutting up & settling out of sight

        void SplitParts(ISubGridBody b, State s)
        {
            var cells = b.GetBlockPositions();
            if (cells.Count == 0) { atlas.RemoveBody(b.Id); return; }
            var free = new HashSet<(int X, int Y, int Z)>(cells.Select(c => (c.X, c.Y, c.Z)));
            var groups = new List<List<BlockPos>>();
            while (free.Count > 0)
            {
                var first = free.First(); free.Remove(first);
                var g = new List<BlockPos>();
                var stack = new Stack<(int X, int Y, int Z)>();
                stack.Push(first);
                while (stack.TryPop(out var c))
                {
                    g.Add(new BlockPos(c.X, c.Y, c.Z, 0));
                    foreach (var (dx, dy, dz) in Faces)
                    {
                        var n = (c.X + dx, c.Y + dy, c.Z + dz);
                        if (free.Remove(n)) stack.Push(n);
                    }
                }
                groups.Add(g);
            }
            if (groups.Count < 2) return;
            foreach (var g in groups.OrderByDescending(x => x.Count).Skip(1).ToList())
                if (atlas.Part(b.Id, g) is { } made) known[made.Id] = new State { Blocks = made.BlocksVersion, Down = s.Down };
        }

        void Tidy(List<ISubGridBody> bodies)
        {
            var lying = bodies.Where(b => b.IsSleeping && b.OnGround && b.SubmergedBlocks <= b.BlockCount * .05 && known.TryGetValue(b.Id, out var s) && s.Rest > 20)
                .OrderByDescending(b => known[b.Id].Rest).ToList();
            int over = bodies.Count - settings.FallingAtMost;
            foreach (var b in lying)
            {
                var near = api.World.NearestPlayer(b.Position.X, b.Position.Y, b.Position.Z)?.Entity;
                bool seen = near != null && near.Pos.SquareDistanceTo(b.Position) < 72 * 72;
                if (seen && over <= 0) continue;
                if (atlas.Settle(b.Id, TurnBlock, 2)) { over--; known.Remove(b.Id); }
                else known[b.Id].Rest = 0;
            }
        }

        Block TurnBlock(Block b, System.Func<Vec3i, Vec3i> turn)
        {
            if (b.Variant?["rotation"] is { } was && (was is "ud" or "ns" or "we"))
            {
                var a = turn(was == "ud" ? new Vec3i(0, 1, 0) : was == "ns" ? new Vec3i(0, 0, 1) : new Vec3i(1, 0, 0));
                string now = a.Y != 0 ? "ud" : a.Z != 0 ? "ns" : "we";
                return api.World.GetBlock(b.CodeWithVariant("rotation", now)) ?? b;
            }
            // Rotate horizontal-facing blocks (stairs, roofs, doors, chests) by nearest 90° yaw when upright.
            if (turn(new Vec3i(0, 1, 0)).Y == 1)
            {
                var east = turn(new Vec3i(1, 0, 0));
                int deg = east.X == 1 ? 0 : east.Z == 1 ? 90 : east.X == -1 ? 180 : east.Z == -1 ? 270 : 0;
                if (deg != 0 && b.GetRotatedBlockCode(deg) is { } code && api.World.GetBlock(code) is { Id: not 0 } rotated) return rotated;
            }
            return b;
        }

        // ------------------------------------------------------------ sounds

        void Creak(List<BlockPos> blocks, Vec3d at)
        {
            int wood = 0, stone = 0;
            for (int i = 0; i < blocks.Count && i < 32; i++)
            {
                var m = Ba.GetBlock(blocks[i], BlockLayersAccess.Solid).BlockMaterial;
                if (m == EnumBlockMaterial.Wood) wood++; else if (m is EnumBlockMaterial.Stone or EnumBlockMaterial.Brick or EnumBlockMaterial.Ceramic or EnumBlockMaterial.Ore) stone++;
            }
            string sound = stone > wood ? "sounds/effect/rockslide" : $"sounds/block/creak/woodcreak_long{1 + api.World.Rand.Next(3)}";
            Sound(sound, at, .85f, 40, (float)Math.Clamp(blocks.Count / 40.0, .4, 1));
        }

        void Thud(ISubGridBody b, double fast)
        {
            float loud = (float)Math.Clamp(b.Mass / 5000 * fast / 8, .35, 1);
            Sound("sounds/effect/stonecrush", b.Position, .65f, 64, loud);
            Sound("sounds/block/planks", b.Position, .45f, 48, loud * .7f);
        }

        void Sound(string what, Vec3d at, float pitch, float range, float loud) =>
            api.World.PlaySoundAt(new AssetLocation(what), at.X, at.Y, at.Z, null, pitch, range, loud);

        static Vec3d Center(BlockPos p) => new(p.X + .5, p.Y + .5, p.Z + .5);
    }
}

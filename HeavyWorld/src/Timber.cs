using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace HeavyWorld
{
    /// <summary>
    /// Server: trees on their way down, and what lies there afterwards. A tree is a body like a ship: its weight comes from its wood, it tips over the edge of its stump by that weight alone, and what it falls on stops it.
    /// </summary>
    public sealed class Timber
    {
        const string Is = "heavyTree", Hinge = "heavyHinge";
        /// <summary>Let go of the stump at this angle, in radians. From there on it falls freely.</summary>
        const double Free = 1.2, Gravity = 9.81;
        sealed class State { public long Blocks = -1; public double Age, Rest, Fast, Next; public float Leaf = 1; public List<BlockPos> Leaves, Wood; public bool Down; }

        readonly ICoreServerAPI api; readonly IAtlasPhysicsApi atlas; readonly Settings settings; readonly Dictionary<Guid, State> known = new(); double look;
        IBlockAccessor Ba => api.World.BlockAccessor;

        public Timber(ICoreServerAPI api, IAtlasPhysicsApi atlas, Settings settings) { (this.api, this.atlas, this.settings) = (api, atlas, settings); api.Event.RegisterGameTickListener(Tick, 100); }

        public static bool IsTree(ISubGridBody b) => b.Tags.ContainsKey(Is);
        static bool Leafy(Block b) => b?.BlockMaterial == EnumBlockMaterial.Leaves;
        Block In(ISubGridBody b, BlockPos c) => b.GetBlockCode(c.X, c.Y, c.Z) is { } code ? api.World.GetBlock(new AssetLocation(code)) : null;
        static Vec3d Mid(BlockPos c) => new(c.X + .5, c.Y + .5, c.Z + .5);

        // ------------------------------------------------------------ cutting it loose

        public ISubGridBody Fell(Tree tree, Entity by)
        {
            var seed = tree.Foot[0]; double low = seed.Y, x = tree.Foot.Average(p => p.X + .5), z = tree.Foot.Average(p => p.Z + .5);
            // Where its weight hangs, as seen from the stump. The leaves count for little and the wood for all of it, so the wood will do.
            double leanX = tree.Wood.Average(p => p.X + .5) - x, leanZ = tree.Wood.Average(p => p.Z + .5) - z, high = tree.Wood.Average(p => p.Y + .5) - low; int tall = tree.Wood.Max(p => p.Y) - seed.Y + 1;
            var wind = Ba.GetWindSpeedAt(new Vec3d(x, low + high, z)); double ax = x - by.Pos.X, az = z - by.Pos.Z, far = Math.Sqrt(ax * ax + az * az); if (far < .01) (ax, az, far) = (1, 0, 1);
            double wx = ax / far + leanX * .4 + wind.X * .5, wz = az / far + leanZ * .4 + wind.Z * .5; var way = Clear(tree, x, z, low, tall, Math.Atan2(wz, wx)); double dx = Math.Cos(way), dz = Math.Sin(way);

            var all = new List<BlockPos> { seed }; all.AddRange(tree.All.Where(p => !p.Equals(seed)));
            var body = atlas.Assemble("tree", all, new Dictionary<string, string> { [Is] = "1", ["atlasBrushes"] = "1", ["atlasStood"] = FormattableString.Invariant($"{seed.X} {seed.Y} {seed.Z}") }); if (body == null) return null;
            // Anything built onto the tree (a treehouse, say) loses its anchor when the tree goes.
            if (HeavyWorldSystem.Structures is { } st && HeavyWorldSystem.BuildingsOn(api.World))
                foreach (var p in tree.Wood) foreach (var f in BlockFacing.ALLFACES) { var n = p.AddCopy(f); var nb = Ba.GetBlock(n, BlockLayersAccess.Solid); if (!Buildings.IsVoid(nb) && !Buildings.IsNatural(nb)) { st.OnRemoved(p, 0, (by as EntityPlayer)?.Player); break; } }
            // It turns about the edge of its foot on the side it falls to.
            double reach = tree.Foot.Max(p => Math.Max((p.X - x) * dx, (p.X + 1 - x) * dx) + Math.Max((p.Z - z) * dz, (p.Z + 1 - z) * dz)); Vec3d edge = new(x + dx * reach, low, z + dz * reach), axis = new(dz, 0, -dx);
            Vec3d com = body.LocalToWorld(body.LocalCenterOfMass) - edge; double out_ = com.X * dx + com.Z * dz, up = Math.Max(.5, com.Y), arm = Math.Sqrt(out_ * out_ + up * up), about = body.Inertia.X * axis.X * axis.X + body.Inertia.Z * axis.Z * axis.Z + body.Mass * arm * arm;
            var joint = new JointSpec { Type = JointType.Axle, BodyAId = body.Id, LocalAnchorA = edge - new Vec3d(seed.X, seed.Y, seed.Z), LocalAnchorB = edge.Clone(), LocalAxisA = axis.Clone(), LocalAxisB = axis.Clone() };
            if (atlas.TryCreateJoint(joint, out _, out string error)) body.SetTag(Hinge, joint.Id.ToString("N")); else api.Logger.Warning($"[heavyworld] a tree falls without holding on to its stump: {error}");
            // The last stroke gets it over the point of balance, and hardly more than that. Everything after it is weight.
            double fall = Math.Sqrt(body.Mass * Gravity * arm / about), over = Math.Max(0, Math.Atan2(-out_, up)); body.AngularVelocity = axis * Math.Max(.06, 1.35 * fall * over); body.Wake();
            known[body.Id] = new State { Blocks = body.BlocksVersion, Next = api.World.Rand.NextDouble() * .3 };
            Sound("sounds/effect/treefell", new Vec3d(x, low, z), 1, 48, (float)Math.Clamp(tree.All.Count / 100.0, .4, 1)); Sound($"sounds/block/woodcreak_{1 + api.World.Rand.Next(4)}", new Vec3d(x, low, z), .8f, 24, 1);
            return body;
        }

        /// <summary>The way it is meant to fall, or the nearest one to it with room to come down: nobody fells a tree into a cliff or into its neighbour.</summary>
        double Clear(Tree tree, double x, double z, double low, int tall, double want)
        {
            var own = new HashSet<BlockPos>(tree.All) { tree.Stump }; double best = want, most = double.MinValue; var p = new BlockPos(0);
            foreach (int off in new[] { 0, 15, -15, 30, -30, 50, -50, 75, -75, 105, -105, 140, -140, 180 })
            {
                double way = want + off * GameMath.DEG2RAD, open = 0;
                foreach (double lean in new[] { 12.0, 25, 40, 55, 70 })
                {
                    bool free = true; double s = Math.Sin(lean * GameMath.DEG2RAD), c = Math.Cos(lean * GameMath.DEG2RAD);
                    for (double r = 1.5; r < tall && free; r += .8) { p.Set((int)Math.Floor(x + Math.Cos(way) * r * s), (int)Math.Floor(low + r * c + .5), (int)Math.Floor(z + Math.Sin(way) * r * s)); if (own.Contains(p)) continue; var b = Ba.GetBlock(p); free = Leafy(b) || b.Id == 0 || b.CollisionBoxes is not { Length: > 0 }; }
                    if (!free) break; open = lean;
                }
                double worth = open * 2 - Math.Abs(off); if (worth > most) (most, best) = (worth, way);
            }
            return best;
        }

        // ------------------------------------------------------------ on its way, and on the ground

        /// <summary>The game calls it ten times a second.</summary>
        public void Tick(float dt)
        {
            var trees = atlas.GetAllBodies().Where(IsTree).ToList(); if (trees.Count == 0) { if (known.Count > 0) known.Clear(); return; }
            foreach (var id in known.Keys.Where(k => trees.All(t => t.Id != k)).ToList()) known.Remove(id);
            foreach (var b in trees)
            {
                if (!known.TryGetValue(b.Id, out var s)) known[b.Id] = s = new State { Blocks = b.BlocksVersion, Leaf = .03f }; s.Age += dt;
                if (b.Tags.TryGetValue(Hinge, out var h)) Hold(b, s, h);
                if (b.IsSleeping) s.Rest += dt; else { s.Rest = 0; Meet(b, s, dt); }
                if (b.BlocksVersion != s.Blocks) { s.Leaves = s.Wood = null; Pieces(b, s); s.Blocks = b.BlocksVersion; }
            }
            if ((look -= dt) > 0) return; look = 3; Tidy(trees);
        }

        void Hold(ISubGridBody b, State s, string hinge)
        {
            var j = Guid.TryParseExact(hinge, "N", out var id) ? atlas.GetJoint(id) : null;
            if (j != null && Math.Abs(j.CurrentAngleRad) < Free && j.Struck <= 0 && s.Age < 20) return;
            if (j != null) atlas.RemoveJoint(id); b.SetTag(Hinge, null); b.Wake();
        }

        void Sort(ISubGridBody b, State s)
        {
            if (s.Leaves != null) return; (s.Leaves, s.Wood) = (new(), new()); foreach (var c in b.GetBlockPositions()) (Leafy(In(b, c)) ? s.Leaves : s.Wood).Add(c);
        }

        /// <summary>Leaves break off on whatever is hard, and wood breaks off the leaves of others. What grows on the ground is pressed flat.</summary>
        void Meet(ISubGridBody b, State s, double dt)
        {
            double fast = b.LinearVelocity.Length() + b.AngularVelocity.Length() * b.BoundingRadius;
            if (s.Fast > 6 && fast < s.Fast * .55 && !s.Down) { s.Down = true; Thud(b, s.Fast); }
            s.Fast = Math.Max(fast, s.Fast * .7); if (fast < .3) return; Sort(b, s);
            // Not all at once: what comes off is told to everybody, and the body is worked out anew.
            var shaken = new List<(Block, Vec3d)>(); var off = new List<BlockPos>(); var p = new BlockPos(0); bool now = s.Age >= s.Next; if (now) s.Next = s.Age + .3;
            if (now) foreach (var c in s.Leaves)
            {
                var w = b.LocalToWorld(Mid(c)); p.Set((int)Math.Floor(w.X), (int)Math.Floor(w.Y), (int)Math.Floor(w.Z)); var there = Ba.GetBlock(p, BlockLayersAccess.MostSolid);
                if (there.Id != 0 && !Leafy(there) && !there.IsLiquid() && there.CollisionBoxes is { Length: > 0 } boxes && boxes.Max(x => x.Y2) > w.Y - p.Y) off.Add(c);
            }
            foreach (var c in off) { var w = b.LocalToWorld(Mid(c)); if (In(b, c) is { } leaf) { shaken.Add((leaf, w)); Drop(leaf, w, s); } }
            int left = 60;
            foreach (var c in s.Wood)
            {
                var w = b.LocalToWorld(Mid(c)); if (left <= 0) break; if (b.VelocityAt(w).Length() < 1) continue; p.Set((int)Math.Floor(w.X), (int)Math.Floor(w.Y), (int)Math.Floor(w.Z)); var there = Ba.GetBlock(p); bool leaf = Leafy(there);
                if (!leaf && !(there.BlockMaterial == EnumBlockMaterial.Plant && there.Replaceable >= 6000) || api.World.Claims?.Get(p) is { Length: > 0 }) continue;
                left--; shaken.Add((there, w)); if (leaf) Ba.BreakBlock(p, null, .15f); else Ba.SetBlock(0, p);
            }
            if (off.Count > 0) atlas.Take(b.Id, off); Show(shaken);
        }

        /// <summary>The game gives the more leaves for a tree the fewer it has given already. The whole of one is worth as much here.</summary>
        void Drop(Block leaf, Vec3d at, State s)
        {
            float share = s.Leaf; if (share > .03f) s.Leaf *= .85f;
            try { foreach (var stack in leaf.GetDrops(api.World, at.AsBlockPos, null, share) ?? Array.Empty<ItemStack>()) if (stack is { StackSize: > 0 }) api.World.SpawnItemEntity(stack, at.AddCopy(0, .6, 0)); } catch (Exception e) { api.Logger.Debug($"[heavyworld] {leaf.Code} drops nothing: {e.Message}"); }
        }

        void Show(List<(Block Leaf, Vec3d At)> shaken)
        {
            if (shaken.Count == 0) return; int step = Math.Max(1, shaken.Count / 60); var some = shaken.Where((_, i) => i % step == 0).ToList(); var o = some[0].At;
            var m = new Shaken { X = o.X, Y = o.Y, Z = o.Z, Blocks = some.Select(k => k.Leaf.Id).ToArray(), At = some.SelectMany(k => new[] { (float)(k.At.X - o.X), (float)(k.At.Y - o.Y), (float)(k.At.Z - o.Z) }).ToArray() };
            var near = api.World.AllOnlinePlayers.OfType<IServerPlayer>().Where(p => p.ConnectionState == EnumClientState.Playing && p.Entity != null && p.Entity.Pos.SquareDistanceTo(o) < 96 * 96).ToArray(); if (near.Length > 0) api.Network.GetChannel("heavyworld").SendPacket(m, near);
        }

        void Thud(ISubGridBody b, double fast)
        {
            float loud = (float)Math.Clamp(b.Mass / 4000 * fast / 10, .3, 1); Sound("sounds/block/planks", b.Position, .45f, 64, loud); Sound("sounds/block/dirt1", b.Position, .5f, 64, loud); Sound("sounds/block/leafy-picking", b.Position, .7f, 40, loud);
        }
        void Sound(string what, Vec3d at, float pitch, float range, float loud) => api.World.PlaySoundAt(new AssetLocation(what), at.X, at.Y, at.Z, null, pitch, range, loud);

        // ------------------------------------------------------------ cut up

        /// <summary>Only wood holds. Where it has been cut through, each side goes its own way, with the leaves that are nearest to it. Leaves without any wood fall apart.</summary>
        void Pieces(ISubGridBody b, State s)
        {
            Sort(b, s); var of = new Dictionary<(int, int, int), int>(); var free = new HashSet<(int, int, int)>(s.Wood.Select(c => (c.X, c.Y, c.Z))); var edge = new Queue<(int X, int Y, int Z)>(); int parts = 0;
            IEnumerable<(int, int, int)> Around((int X, int Y, int Z) c) { for (int i = 0; i < 27; i++) if (i != 13) yield return (c.X + i % 3 - 1, c.Y + i / 3 % 3 - 1, c.Z + i / 9 - 1); }
            while (free.Count > 0)
            {
                var first = free.First(); free.Remove(first); var todo = new Stack<(int, int, int)>(); todo.Push(first);
                while (todo.TryPop(out var c)) { of[c] = parts; edge.Enqueue(c); foreach (var n in Around(c)) if (free.Remove(n)) todo.Push(n); }
                parts++;
            }
            var bare = new HashSet<(int, int, int)>(s.Leaves.Select(c => (c.X, c.Y, c.Z))); while (edge.TryDequeue(out var c)) foreach (var n in Around(c)) if (bare.Remove(n)) { of[n] = of[c]; edge.Enqueue(n); }
            if (bare.Count > 0)
            {
                var off = bare.Select(c => new BlockPos(c.Item1, c.Item2, c.Item3, 0)).ToList(); var shaken = new List<(Block, Vec3d)>(); foreach (var c in off) if (In(b, c) is { } leaf) { var w = b.LocalToWorld(Mid(c)); shaken.Add((leaf, w)); Drop(leaf, w, s); }
                Show(shaken); if (parts == 0) { atlas.RemoveBody(b.Id); return; } atlas.Take(b.Id, off);
            }
            if (parts < 2) return;
            foreach (var g in of.GroupBy(o => o.Value).OrderByDescending(g => g.Count()).Skip(1).ToList())
                if (atlas.Part(b.Id, g.Select(c => new BlockPos(c.Key.Item1, c.Key.Item2, c.Key.Item3, 0)).ToList()) is { } made) known[made.Id] = new State { Blocks = made.BlocksVersion, Leaf = .03f, Down = s.Down };
        }

        // ------------------------------------------------------------ out of sight

        /// <summary>A trunk that nobody has come back for becomes ordinary blocks when nobody is looking, and the server is rid of it. With too many of them that goes for the oldest at once. What floats stays afloat: blocks do not.</summary>
        void Tidy(List<ISubGridBody> trees)
        {
            var lying = trees.Where(b => b.OnGround && b.SubmergedBlocks <= b.BlockCount * .05 && known.TryGetValue(b.Id, out var s) && s.Rest > 20).OrderByDescending(b => known[b.Id].Rest).ToList(); int over = trees.Count - settings.LyingAtMost;
            foreach (var b in lying)
            {
                var near = api.World.NearestPlayer(b.Position.X, b.Position.Y, b.Position.Z)?.Entity; bool seen = near != null && near.Pos.SquareDistanceTo(b.Position) < 72 * 72; if (seen && over <= 0) continue;
                if (atlas.Settle(b.Id, Lying, 2)) { over--; known.Remove(b.Id); } else known[b.Id].Rest = 0;
            }
        }

        /// <summary>A log that lies is another block than one that stands, and no longer part of a tree: whoever puts an axe to it gets that one.</summary>
        internal Block Lying(Block b, System.Func<Vec3i, Vec3i> turn)
        {
            if (b.Variant?["rotation"] is not { } was) return b; var a = turn(was == "ud" ? new Vec3i(0, 1, 0) : was == "ns" ? new Vec3i(0, 0, 1) : new Vec3i(1, 0, 0)); string now = a.Y != 0 ? "ud" : a.Z != 0 ? "ns" : "we";
            Block Get(string path) => api.World.GetBlock(new AssetLocation(b.Code.Domain, path)); string wood = b.Variant["wood"], code = b.FirstCodePart();
            return (code == "log" ? Get($"log-placed-{wood}-{now}") : code == "logsection" ? Get($"logsection-placed-{wood}-{b.Variant["segment"]}-{now}") : null) ?? api.World.GetBlock(b.CodeWithVariant("rotation", now)) ?? b;
        }
    }
}

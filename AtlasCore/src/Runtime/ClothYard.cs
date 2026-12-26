using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using AtlasCore.Net;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AtlasCore.Runtime
{
    /// <summary>
    /// Cloth on the server. It works out only what matters to more than the eye: what a sheet pulls on a ship or a load, and whether the wind tears it. What hangs on land costs a sum now and then.
    /// </summary>
    internal sealed class ClothYard
    {
        readonly ICoreServerAPI sapi; readonly SideRegistry reg; readonly RopeYard ropes; readonly List<string> gone = new();
        public event Action<AtlasClothsPacket> News; public event Action<Cloth> Tore; public event Action<Cloth, int> CameOff;
        public ClothYard(ICoreServerAPI sapi, SideRegistry reg, RopeYard ropes) => (this.sapi, this.reg, this.ropes) = (sapi, reg, ropes);

        public Cloth Add(ClothSpec spec, IReadOnlyList<RopeEnd> corners, double slack, IReadOnlyList<Vec3d> cut)
        {
            if (spec == null || corners == null || corners.Count is < 3 or > 4) return null;
            var at = new V3[4]; for (int k = 0; k < 4; k++) { int i = System.Math.Min(k, corners.Count - 1); if (cut != null) at[k] = Rope.Of(cut[System.Math.Min(i, cut.Count - 1)]); else if (ropes.Knot(corners[i]) is { } p) at[k] = p; else return null; if (!at[k].Sound) return null; }
            var c = new Cloth(spec, corners, at, System.Math.Clamp(slack, 0, 1)); if (c.Area < .05) return null; reg.Cloths[c.Id] = c; return c;
        }

        public void Remove(Guid id) { if (reg.Cloths.TryRemove(id, out _)) gone.Add(id.ToString("N")); }

        public void Tie(Guid id, int corner, RopeEnd to)
        {
            if (to == null || corner is < 0 or > 3 || !reg.Cloths.TryGetValue(id, out var c)) return;
            bool point = corner >= 2 && (c.Cut[2] - c.Cut[3]).Length < .01; if (point) c.Ends[2] = c.Ends[3] = to; else c.Ends[corner] = to; c.Were = null; c.Changed = true;
        }

        void Retie(System.Func<RopeEnd, RopeEnd> to) { foreach (var c in reg.Cloths.Values) for (int k = 0; k < 4; k++) if (to(c.Ends[k]) is { } e) { c.Ends[k] = e; c.Were = null; c.Changed = true; } }
        /// <summary>Blocks turned into a ship: what was tied to them now sails.</summary>
        public void Aboard(SubGridBody body, IEnumerable<BlockPos> blocks, System.Func<Vec3d, Vec3d> toLocal, System.Func<BlockPos, BlockPos> toCell) { if (reg.Cloths.IsEmpty) return; var set = new HashSet<BlockPos>(blocks); Retie(e => e.Tie == RopeTie.World && e.Cell != null && set.Contains(e.Cell) ? RopeEnd.ToBody(body.Id, toLocal(e.At), toCell(e.Cell)) : null); }
        public void Ashore(Guid body, System.Func<Vec3d, Vec3d> knot, System.Func<BlockPos, BlockPos> block) => Retie(e => e.Tie == RopeTie.Body && e.BodyId == body ? RopeEnd.ToWorld(knot(e.At), e.Cell == null ? null : block(e.Cell)) : null);

        /// <summary>One step, before the ropes: what it pulls belongs to what pushes a ship during this step.</summary>
        public void Step(double dt)
        {
            foreach (var c in reg.Cloths.Values)
            {
                if ((c.CheckIn -= dt) <= 0) { c.CheckIn = .5 + sapi.World.Rand.NextDouble() * .1; Look(c); }
                if (!c.Awake) continue;
                var now = new V3?[4]; for (int k = 0; k < 4; k++) now[k] = ropes.Knot(c.Ends[k]);
                if (c.Were == null) { c.Were = new V3[4]; for (int k = 0; k < 4; k++) c.Were[k] = now[k] ?? c.Net.P[Cloth.Corner(c.Net, k)]; c.Net.Spread(c.Were[0], c.Were[1], c.Were[2], c.Were[3]); }
                if (Enumerable.Range(0, 4).Any(k => now[k] is { } p && (p - c.Were[k]).Length > 12)) { c.Were = null; continue; }      // set down somewhere else altogether
                c.Hold(c.Net, k => now[k], c.Were, dt); var mid = c.Net.P[c.Net.At(c.Net.U / 2, c.Net.V / 2)]; int holes = c.Net.Torn ? c.Net.Whole.Count(w => !w) : 0;
                c.Net.Step(dt, ropes.Wind(mid), Air.Density(15, mid.Y - sapi.World.SeaLevel));
                if (!c.Net.P.All(p => p.Sound)) { c.Were = null; continue; }
                if (c.Net.Torn && c.Net.Whole.Count(w => !w) != holes) { c.Changed = true; Tore?.Invoke(c); }
                System.Array.Clear(c.Pulls); int i = 0; bool point = (c.Cut[2] - c.Cut[3]).Length < .01;
                for (int k = 0; k < 4; k++) if (now[k] is { } p) { c.Were[k] = p; if (i < c.Net.Pull.Length) c.Pulls[k] = c.Net.Pull[i++]; }
                if (point) for (; i < c.Net.Pull.Length; i++) c.Pulls[3] += c.Net.Pull[i];
                for (int k = 0; k < 4; k++)
                {
                    if (c.Ends[k].Tie != RopeTie.Body || !reg.Bodies.TryGetValue(c.Ends[k].BodyId, out var b) || b.IsAnchored || now[k] is not { } at) continue;
                    double most = b.Mass * 40; var f = c.Pulls[k]; if (f.Length > most) f *= most / f.Length;                    // whatever happens in the net, no cloth throws a ship about
                    if (b.IsSleeping) { if (f.Length < b.Mass * .02) continue; b.Wake(); }
                    b.AddAmbientForce(Rope.Of(f), Rope.Of(at));
                }
            }
        }

        /// <summary>Is everything still there that it is tied to, and is there anything to work out?</summary>
        void Look(Cloth c)
        {
            for (int k = 0; k < 4; k++) if (!ropes.There(c.Ends[k])) { c.Ends[k] = RopeEnd.Loose(); c.Were = null; c.Changed = true; CameOff?.Invoke(c, k); if (!reg.Cloths.ContainsKey(c.Id)) return; }
            bool moves = c.Ends.Any(e => e.Tie == RopeTie.Body && reg.Bodies.TryGetValue(e.BodyId, out var b) && !b.IsAnchored);
            if (!moves)
            {
                // Tied to land. How hard the wind pulls at it is what it presses times how wide it is, and only when that comes near to what the cloth bears does it have to be known exactly.
                var at = c.Ends.Select(ropes.Knot).FirstOrDefault(p => p != null); if (at is not { } p) { c.Awake = false; return; }
                double blows = ropes.Wind(p).Length, wide = System.Math.Max((c.Cut[1] - c.Cut[0]).Length, (c.Cut[3] - c.Cut[0]).Length); moves = .6 * 1.225 * blows * blows * wide > .5 * c.Spec.Breaks;
            }
            if (c.Awake != moves) { c.Awake = moves; c.Were = null; System.Array.Clear(c.Pulls); }
        }

        public void Tell(double time)
        {
            AtlasClothsPacket pkt = null; if (gone.Count > 0) { pkt = new() { Gone = new(gone) }; gone.Clear(); }
            foreach (var c in reg.Cloths.Values) if (c.Changed) { c.Changed = false; ((pkt ??= new()).Cloths ??= new()).Add(c.Pack()); }
            if (pkt != null) News?.Invoke(pkt);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Server;

namespace AtlasCore.Runtime
{
    /// <summary>One of them in the savegame. Without a body it is a place in the world.</summary>
    [ProtoContract]
    public sealed class AtlasAwayDto
    {
        [ProtoMember(1)] public string Player;
        [ProtoMember(2)] public string Body;
        [ProtoMember(3)] public double X;
        [ProtoMember(4)] public double Y;
        [ProtoMember(5)] public double Z;
        /// <summary>Their head was under water when they left.</summary>
        [ProtoMember(6)] public bool Wet;
        /// <summary>They stood on a load, which is a thing that others carry off.</summary>
        [ProtoMember(7)] public bool Load;
        /// <summary>They came with this ship, and may open her doors in anybody's harbour.</summary>
        [ProtoMember(8)] public bool Came;
        /// <summary>Where the ship lay when they left.</summary>
        [ProtoMember(9)] public double? FromX;
        [ProtoMember(10)] public double? FromZ;
    }

    /// <summary>
    /// Who left the game aboard a body, and where on it they stood. The game only knows the place in the world and puts them back there: in the air or in the water, when others have sailed on meanwhile.
    /// Kept by player, because the number of an entity does not outlast a visit, and saved with the bodies.
    /// </summary>
    internal sealed class Away
    {
        readonly record struct Spot(Guid Body, Vec3d At, bool Wet, bool Load, bool Came, Vec2d From);
        readonly Dictionary<string, Spot> spots = new();
        /// <summary>Who was put aboard while their game still loads. Where somebody else decides where they appear, they stay there.</summary>
        readonly HashSet<string> placed = new();
        /// <summary>Of these, who came up at the surface, because their place is under water now. They are not aboard.</summary>
        readonly HashSet<string> swim = new();

        internal void Clear() { spots.Clear(); aboard.Clear(); placed.Clear(); swim.Clear(); }

        /// <summary>Do they still stand there? Whoever flies off through everything keeps the deck they stood on last, and must not be brought back to it.</summary>
        internal static bool Still(Physics.SubGridBody body, Vec3d at, EntityPos now) => at != null && now.Dimension == 0 && body.LocalToWorld(at).SquareDistanceTo(now.XYZ) <= 12 * 12;

        /// <summary>They leave. Whoever gives up while the game still loads has never been away from where they were.</summary>
        internal void Leaves(string player, (Guid Body, Vec3d At)? stood, bool wet = false, bool load = false, bool came = false, Vec3d ship = null)
        {
            if (player == null) return; swim.Remove(player); if (placed.Remove(player)) return;
            if (stood is { } s) spots[player] = new(s.Body, s.At.Clone(), wet, load, came, ship == null ? null : new Vec2d(ship.X, ship.Z)); else spots.Remove(player);
        }

        /// <summary>Where they appear when they come back. Nothing when they did not leave aboard anything.</summary>
        /// <param name="welcome">May they be there? Asked about a load alone: others carry it off, also into their own house. A ship takes along who is aboard.</param>
        internal Vec3d Where(SideRegistry reg, string player, IBlockAccessor ba, System.Func<Vec3d, bool> welcome = null)
        {
            if (player == null || !spots.TryGetValue(player, out var s)) return null;
            var at = reg.Bodies.TryGetValue(s.Body, out var body) ? body.LocalToWorld(s.At) : s.Body == Guid.Empty ? Below(ba, s.At) : null;
            placed.Remove(player); swim.Remove(player); if (at == null || s.Load && welcome?.Invoke(at) == false) return null;
            // A ship has sunk with its deck. Divers were under water before, and expect to be there again.
            if (!s.Wet && Over(reg, ba, body, at) is { } up) { at = up; swim.Add(player); }
            placed.Add(player); return at;
        }

        /// <summary>Have they come up over a deck that lies under water now?</summary>
        internal bool Swims(string player) => player != null && swim.Contains(player);

        const double Sailed = 100;
        /// <summary>Their game has loaded. From here on they ride along like everybody aboard.</summary>
        /// <param name="lies">Where a ship lies now. Whoever slept aboard while she sailed somewhere else came there with her.</param>
        internal (Guid Body, Vec3d At, bool Came)? Returns(string player, System.Func<Guid, Vec3d> lies = null)
        {
            bool put = placed.Remove(player) & !swim.Remove(player); return spots.Remove(player, out var s) && put && s.Body != Guid.Empty ? (s.Body, s.At, s.Came || s.From != null && lies?.Invoke(s.Body) is { } now && (now.X - s.From.X) * (now.X - s.From.X) + (now.Z - s.From.Y) * (now.Z - s.From.Y) > Sailed * Sailed) : null;
        }

        /// <summary>The body lands or is gone, and what was a place on it is one in the world.</summary>
        internal void Ends(Guid body, System.Func<Vec3d, Vec3d> place) { foreach (var (who, s) in spots.Where(x => x.Value.Body == body).ToList()) spots[who] = s with { Body = Guid.Empty, At = place(s.At) }; }

        /// <summary>Blocks become a body, a ship is launched again for instance. Whoever left while she was afloat before, and has their place on one of these blocks, is aboard once more.</summary>
        internal void Begins(Guid body, HashSet<BlockPos> blocks, System.Func<Vec3d, Vec3d> local)
        {
            const double half = .3; var pos = new BlockPos(0);
            foreach (var (who, s) in spots.Where(x => x.Value.Body == Guid.Empty).ToList())
                foreach (var (x, z) in new[] { (0.0, 0.0), (-half, -half), (half, -half), (-half, half), (half, half) })
                {
                    pos.Set((int)System.Math.Floor(s.At.X + x), (int)System.Math.Floor(s.At.Y - .1), (int)System.Math.Floor(s.At.Z + z)); if (!blocks.Contains(pos)) continue;
                    spots[who] = s with { Body = body, At = local(s.At) }; break;
                }
        }

        /// <summary>A part has come off a body. Its blocks keep their numbers, and whoever stood on them goes with them.</summary>
        internal void Parts(Guid body, Guid part, System.Func<int, int, int, bool> has)
        {
            foreach (var (who, s) in spots.Where(x => x.Value.Body == body).ToList())
                if (has((int)System.Math.Floor(s.At.X), (int)System.Math.Floor(s.At.Y - .1), (int)System.Math.Floor(s.At.Z))) spots[who] = s with { Body = part };
        }

        readonly Dictionary<string, Spot> aboard = new();
        /// <summary>Who is in the game and aboard while it is saved. When the server falls over before they leave, the save knows where on the ship they were. For this one save only.</summary>
        internal void Aboard(string player, (Guid Body, Vec3d At)? stood, bool wet, bool load, bool came, Vec3d ship = null) { if (player != null && stood is { } s) aboard[player] = new(s.Body, s.At.Clone(), wet, load, came, ship == null ? null : new Vec2d(ship.X, ship.Z)); }
        internal void Saved() => aboard.Clear();

        internal List<AtlasAwayDto> Pack() => spots.Concat(aboard.Where(x => !spots.ContainsKey(x.Key))).Select(x => new AtlasAwayDto { Player = x.Key, Body = x.Value.Body == Guid.Empty ? null : x.Value.Body.ToString("N"), X = x.Value.At.X, Y = x.Value.At.Y, Z = x.Value.At.Z, Wet = x.Value.Wet, Load = x.Value.Load, Came = x.Value.Came, FromX = x.Value.From?.X, FromZ = x.Value.From?.Y }).ToList();
        internal void Unpack(List<AtlasAwayDto> from)
        {
            Clear(); foreach (var d in from ?? new()) if (d.Player != null && new Vec3d(d.X, d.Y, d.Z) is var at && Physics.SubGridBody.IsFinite(at)) spots[d.Player] = new(Guid.TryParse(d.Body, out var id) ? id : Guid.Empty, at, d.Wet, d.Load, d.Came, d.FromX is { } fx && d.FromZ is { } fz ? new Vec2d(fx, fz) : null);
        }

        /// <summary>The ground or the water right below. The same place as long as the land there is not loaded: the game asks once more when it is. It loads only the one column for that, so what lies next to it need not be there.</summary>
        static Vec3d Below(IBlockAccessor ba, Vec3d at)
        {
            const double half = .3; var pos = new BlockPos(0);
            for (int y = (int)System.Math.Floor(at.Y + .1); y > 0; y--)
            {
                pos.Set((int)System.Math.Floor(at.X), y, (int)System.Math.Floor(at.Z)); if (ba.GetChunkAtBlockPos(pos) == null) return at;
                double top = double.MinValue;
                for (int x = (int)System.Math.Floor(at.X - half); x <= (int)System.Math.Floor(at.X + half); x++)
                    for (int z = (int)System.Math.Floor(at.Z - half); z <= (int)System.Math.Floor(at.Z + half); z++)
                    {
                        pos.Set(x, y, z); if (ba.GetChunkAtBlockPos(pos) == null) continue;
                        if (ba.GetBlock(pos, BlockLayersAccess.Fluid)?.IsLiquid() == true) top = System.Math.Max(top, y + .5);
                        foreach (var b in ba.GetBlock(pos, BlockLayersAccess.Solid)?.GetCollisionBoxes(ba, pos) ?? Array.Empty<Cuboidf>())
                            if (b != null && x + b.X1 < at.X + half && x + b.X2 > at.X - half && z + b.Z1 < at.Z + half && z + b.Z2 > at.Z - half) top = System.Math.Max(top, y + b.Y2);
                    }
                if (top > double.MinValue && top <= at.Y + .6) return new Vec3d(at.X, top + .01, at.Z);
            }
            return at;
        }

        const double Eyes = 1.6;
        /// <summary>Would their head be under water there? Inside a hull there is none, unless it has flooded.</summary>
        internal static bool Under(SideRegistry reg, IBlockAccessor ba, Vec3d feet)
        {
            var pos = new BlockPos((int)System.Math.Floor(feet.X), (int)System.Math.Floor(feet.Y + Eyes), (int)System.Math.Floor(feet.Z), 0);
            return ba.GetChunkAtBlockPos(pos) != null && ba.GetBlock(pos, BlockLayersAccess.Fluid)?.IsLiquid() == true && !CollisionPatches.Dry(reg, feet.X, feet.Y + Eyes, feet.Z);
        }

        /// <summary>The surface over a place that has gone under, or the ice on it. Nothing when their head is out of the water, or when there is rock over it. If the hull itself is up there, on top of that.</summary>
        static Vec3d Over(SideRegistry reg, IBlockAccessor ba, Physics.SubGridBody body, Vec3d at)
        {
            if (!Under(reg, ba, at)) return null; var pos = new BlockPos((int)System.Math.Floor(at.X), 0, (int)System.Math.Floor(at.Z), 0); bool ice = false;
            for (int y = (int)System.Math.Floor(at.Y + Eyes) + 1; y < ba.MapSizeY; y++)
            {
                pos.Y = y; var b = ba.GetBlock(pos, BlockLayersAccess.Fluid); var solid = ba.GetBlock(pos, BlockLayersAccess.Solid); bool frozen = b?.BlockMaterial == EnumBlockMaterial.Ice || solid?.BlockMaterial == EnumBlockMaterial.Ice; if (frozen || b?.IsLiquid() == true) { ice = frozen; continue; }
                if (solid?.GetCollisionBoxes(ba, pos) is { Length: > 0 }) return null;
                var up = new Vec3d(at.X, ice ? y + .01 : y - .5, at.Z); bool In(double high) { var l = body.WorldToLocal(up.AddCopy(0, high, 0)); return body.HasCell((int)System.Math.Floor(l.X), (int)System.Math.Floor(l.Y), (int)System.Math.Floor(l.Z)); }
                if (body != null) for (int k = 0; k < 64 && (In(.05) || In(1) || In(1.8)); k++) up.Y += .5; return up;
            }
            return null;
        }

        /// <summary>The game asks where somebody appears who joins, once before it loads the land there and once after.</summary>
        internal static void AfterJoinPosition(ServerMain __instance, ConnectedClient client, ref EntityPos __result)
        {
            // A role can have a place of its own where everybody appears. That stays.
            if (__result == null || client?.Entityplayer is not { Alive: true } me || !ReferenceEquals(__result, me.Pos) || AtlasGridRegistry.ForSide(EnumAppSide.Server) is not { } reg) return;
            var world = (IWorldAccessor)__instance; bool Welcome(Vec3d p) => client.Player == null || world.Claims?.TestAccess(client.Player, p.AsBlockPos, EnumBlockAccessFlags.Use) != EnumWorldAccessResponse.LandClaimed;
            if (reg.Away.Where(reg, me.PlayerUID, world.BlockAccessor, Welcome) is not { } at) return;
            var to = new EntityPos(); to.SetFrom(me.Pos); to.Dimension = 0; to.SetPos(at.X, at.Y, at.Z); to.Motion.Set(0, 0, 0); __result = to;
        }
    }
}

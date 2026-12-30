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
    }

    /// <summary>
    /// Who left the game aboard a body, and where on it they stood. The game only knows the place in the world and puts them back there: in the air or in the water, when others have sailed on meanwhile.
    /// Kept by player, because the number of an entity does not outlast a visit, and saved with the bodies.
    /// </summary>
    internal sealed class Away
    {
        readonly Dictionary<string, (Guid Body, Vec3d At)> spots = new();
        /// <summary>Who was put aboard while their game still loads. Where somebody else decides where they appear, they stay there.</summary>
        readonly HashSet<string> placed = new();

        internal void Clear() { spots.Clear(); placed.Clear(); }

        /// <summary>Do they still stand there? Whoever flies off through everything keeps the deck they stood on last, and must not be brought back to it.</summary>
        internal static bool Still(Physics.SubGridBody body, Vec3d at, EntityPos now) => at != null && now.Dimension == 0 && body.LocalToWorld(at).SquareDistanceTo(now.XYZ) <= 12 * 12;

        /// <summary>They leave. Whoever gives up while the game still loads has never been away from where they were.</summary>
        internal void Leaves(string player, (Guid Body, Vec3d At)? stood)
        {
            if (player == null || placed.Remove(player)) return;
            if (stood is { } s) spots[player] = (s.Body, s.At.Clone()); else spots.Remove(player);
        }

        /// <summary>Where they appear when they come back. Nothing when they did not leave aboard anything.</summary>
        internal Vec3d Where(SideRegistry reg, string player, IBlockAccessor ba)
        {
            if (player == null || !spots.TryGetValue(player, out var s)) return null;
            var at = reg.Bodies.TryGetValue(s.Body, out var body) ? body.LocalToWorld(s.At) : s.Body == Guid.Empty ? Below(ba, s.At) : null;
            if (at != null) placed.Add(player); return at;
        }

        /// <summary>Their game has loaded. From here on they ride along like everybody aboard.</summary>
        internal (Guid Body, Vec3d At)? Returns(string player)
        {
            bool put = placed.Remove(player); return spots.Remove(player, out var s) && put && s.Body != Guid.Empty ? s : null;
        }

        /// <summary>The body lands or is gone, and what was a place on it is one in the world.</summary>
        internal void Ends(Guid body, System.Func<Vec3d, Vec3d> place) { foreach (var (who, s) in spots.Where(x => x.Value.Body == body).ToList()) spots[who] = (Guid.Empty, place(s.At)); }

        /// <summary>A part has come off a body. Its blocks keep their numbers, and whoever stood on them goes with them.</summary>
        internal void Parts(Guid body, Guid part, System.Func<int, int, int, bool> has)
        {
            foreach (var (who, s) in spots.Where(x => x.Value.Body == body).ToList())
                if (has((int)System.Math.Floor(s.At.X), (int)System.Math.Floor(s.At.Y - .1), (int)System.Math.Floor(s.At.Z))) spots[who] = (part, s.At);
        }

        internal List<AtlasAwayDto> Pack() => spots.Select(x => new AtlasAwayDto { Player = x.Key, Body = x.Value.Body == Guid.Empty ? null : x.Value.Body.ToString("N"), X = x.Value.At.X, Y = x.Value.At.Y, Z = x.Value.At.Z }).ToList();
        internal void Unpack(List<AtlasAwayDto> from)
        {
            Clear(); foreach (var d in from ?? new()) if (d.Player != null && new Vec3d(d.X, d.Y, d.Z) is var at && Physics.SubGridBody.IsFinite(at)) spots[d.Player] = (Guid.TryParse(d.Body, out var id) ? id : Guid.Empty, at);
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

        /// <summary>The game asks where somebody appears who joins, once before it loads the land there and once after.</summary>
        internal static void AfterJoinPosition(ServerMain __instance, ConnectedClient client, ref EntityPos __result)
        {
            // A role can have a place of its own where everybody appears. That stays.
            if (__result == null || client?.Entityplayer is not { Alive: true } me || !ReferenceEquals(__result, me.Pos) || AtlasGridRegistry.ForSide(EnumAppSide.Server) is not { } reg) return;
            if (reg.Away.Where(reg, me.PlayerUID, ((IWorldAccessor)__instance).BlockAccessor) is not { } at) return;
            var to = new EntityPos(); to.SetFrom(me.Pos); to.Dimension = 0; to.SetPos(at.X, at.Y, at.Z); to.Motion.Set(0, 0, 0); __result = to;
        }
    }
}

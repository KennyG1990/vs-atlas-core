using System;
using System.Linq;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AtlasCore.Runtime
{
    /// <summary>
    /// A land claim protects what stands on it, also a ship or a sled. While that is a body its blocks stand in the hidden dimension, where nobody owns land, so the game would let everybody at them.
    /// Asked about such a block, this looks at the claims at the place where it is in the world. The game asks here for chests, doors and breaking alike.
    /// Only for bodies that say whose they are: their owners get at their own things in anybody's harbour. The crew belongs in that list as well. Who is not in it can open nothing aboard, not even a cabin door, as long as the ship lies in a claim that does not let them.
    /// </summary>
    static class Rights
    {
        /// <summary>The tag with the owners of a body: their player ids, with commas between them. It also decides whether a body may turn into blocks on claimed land.</summary>
        internal const string Owners = "atlasClaimOwners";

        internal static void Watch(ICoreAPI api) => api.Event.OnTestBlockAccess += (IPlayer player, BlockSelection sel, EnumBlockAccessFlags what, ref string claimant, EnumWorldAccessResponse so) =>
        {
            if (so != EnumWorldAccessResponse.Granted || player == null || Foreign(api, player, sel?.Position, what) is not { } claim) return so;
            claimant = claim.LastKnownOwnerName; return EnumWorldAccessResponse.LandClaimed;
        };

        /// <summary>The claim that keeps this player from this block aboard. Nothing when they may, and for every block that is not aboard.</summary>
        static LandClaim Foreign(ICoreAPI api, IPlayer player, BlockPos pos, EnumBlockAccessFlags what)
        {
            if (Berths.At(api.Side, pos) is not { } body || !body.Tags.TryGetValue(Owners, out var owners) || string.IsNullOrWhiteSpace(owners)) return null;
            if (owners.Split(',').Any(o => o.Trim() == player.PlayerUID)) return null;
            bool use = what == EnumBlockAccessFlags.Use;
            if (player.WorldData?.CurrentGameMode == EnumGameMode.Creative && player.HasPrivilege(use ? Privilege.useblockseverywhere : Privilege.buildblockseverywhere)) return null;
            if (Berths.Real(api.Side, pos) is not { } at || api.World.Claims?.Get(at) is not { Length: > 0 } claims) return null;
            // A door is one that people may walk through where the claim lets them pass. Its upper half only knows where the door itself is, and the game asks there.
            bool Way(BlockPos p) => api.World.BlockAccessor.GetBlock(p)?.GetInterface<IClaimTraverseable>(api.World, p) is { } way && way.AllowTraverse();
            bool door = use && (Way(pos) || api.World.BlockAccessor.GetBlock(pos) is IMultiblockOffset part && part.GetControlBlockPos(pos) is { } whole && Way(whole));
            foreach (var c in claims)
            {
                if (use && c.AllowUseEveryone || door && (c.AllowTraverseEveryone || c.TestPlayerAccess(player, EnumBlockAccessFlags.Traverse) != EnumPlayerAccessResult.Denied)) continue;
                if (c.TestPlayerAccess(player, what) == EnumPlayerAccessResult.Denied) return c;
            }
            return null;
        }
    }
}

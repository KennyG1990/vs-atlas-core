using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AtlasCore.Runtime
{
    /// <summary>
    /// A land claim protects what stands on it, also a ship or a sled. While that is a body its blocks stand in the hidden dimension, where nobody owns land, so the game would let everybody at them.
    /// Asked about such a block, this looks at the claims at the place where it is in the world. The game asks here for chests, doors and breaking alike.
    /// Only for bodies that say whose they are: their owners get at their own things in anybody's harbour. The crew belongs in that list as well, or in a group that the body names. Who is not in it can open nothing aboard, not even a cabin door, as long as the ship lies in a claim that does not let them.
    /// </summary>
    static class Rights
    {
        /// <summary>The tag with the owners of a body: their player ids, with commas between them. It also decides whether a body may turn into blocks on claimed land.</summary>
        internal const string Owners = "atlasClaimOwners";
        /// <summary>The same for groups of the game, by their numbers: a crew. Whoever joins the group tomorrow belongs to it at once.</summary>
        internal const string Groups = "atlasClaimGroups";
        /// <summary>A body with this tag loses no blocks when it strikes something. With 0 as value it does, also when it says whose it is. Without the tag, one that says whose it is stays whole.</summary>
        internal const string Stays = "atlasWhole";

        internal static bool Whole(SubGridBody body) => body.Tags.TryGetValue(Stays, out var v) ? v?.Trim() != "0" : body.Tags.ContainsKey(Owners) || body.Tags.ContainsKey(Groups);

        /// <summary>What a tag with commas in it names, and nothing for one that is not there.</summary>
        internal static IEnumerable<string> Named(SubGridBody body, string key) => body.Tags.TryGetValue(key, out var all) && all != null ? all.Split(',').Select(o => o.Trim()).Where(o => o.Length > 0) : Array.Empty<string>();
        internal static IEnumerable<int> GroupsOf(SubGridBody body) => Named(body, Groups).Select(g => int.TryParse(g, out int id) ? id : 0).Where(id => id > 0);

        internal static void Watch(ICoreAPI api) => api.Event.OnTestBlockAccess += (IPlayer player, BlockSelection sel, EnumBlockAccessFlags what, ref string claimant, EnumWorldAccessResponse so) =>
        {
            if (so != EnumWorldAccessResponse.Granted || player == null || Foreign(api, player, sel?.Position, what) is not { } claim) return so;
            claimant = claim.LastKnownOwnerName; return EnumWorldAccessResponse.LandClaimed;
        };

        /// <summary>
        /// Is this player in a group with one of the owners right now? The game knows that of owners who are not there as well, so no mod has to keep a list of its crew.
        /// Only the server knows it. A player's own game lets whoever is in any group at all try, and the server has the last word.
        /// </summary>
        static bool Mates(ICoreAPI api, IPlayer player, IEnumerable<string> owners)
        {
            var mine = player.Groups?.Where(g => g is { GroupUid: > 0, Level: not EnumPlayerGroupMemberShip.None }).Select(g => g.GroupUid).ToList(); if (mine is not { Count: > 0 }) return false; if (api is not ICoreServerAPI server) return true;
            return owners.Any(o => server.PlayerData.GetPlayerDataByUid(o)?.PlayerGroupMemberships is { } theirs && mine.Any(g => theirs.TryGetValue(g, out var m) && m is { Level: not EnumPlayerGroupMemberShip.None }));
        }

        /// <summary>The claim that keeps this player from this block aboard. Nothing when they may, and for every block that is not aboard.</summary>
        static LandClaim Foreign(ICoreAPI api, IPlayer player, BlockPos pos, EnumBlockAccessFlags what)
        {
            if (Berths.At(api.Side, pos) is not { } body || !Named(body, Owners).Any() && !GroupsOf(body).Any()) return null;
            if (Named(body, Owners).Contains(player.PlayerUID) || GroupsOf(body).Any(g => player.GetGroup(g) is { Level: not EnumPlayerGroupMemberShip.None }) || Mates(api, player, Named(body, Owners))) return null;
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

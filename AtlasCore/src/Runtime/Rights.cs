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
            if (Berths.Real(api.Side, pos) is not { } at || api.World.Claims?.Get(at) is not { Length: > 0 }) return null;
            // A door is one that people may walk through where the claim lets them pass. Its upper half only knows where the door itself is, and the game asks there.
            bool Way(BlockPos p) => api.World.BlockAccessor.GetBlock(p)?.GetInterface<IClaimTraverseable>(api.World, p) is { } way && way.AllowTraverse();
            bool door = use && (Way(pos) || api.World.BlockAccessor.GetBlock(pos) is IMultiblockOffset part && part.GetControlBlockPos(pos) is { } whole && Way(whole));
            // Whoever came with the ship is not locked in. Only the server knows who that is: a player's own game lets everybody aboard try.
            if (door && (api.Side == EnumAppSide.Client ? Inside(body, player.Entity) : AtlasGridRegistry.ForSide(EnumAppSide.Server)?.Guests.Came(player.PlayerUID, body.Id) == true)) return null;
            return Closed(api, player, at, what, door);
        }

        /// <summary>Are they within the ship, as far as she reaches? On a ladder or in the middle of a jump they stand on nothing, and still are aboard.</summary>
        internal static bool Inside(SubGridBody body, Vintagestory.API.Common.Entities.Entity who)
        {
            if (who == null || body.BlockCount == 0) return false; var l = body.WorldToLocal(Berths.Real(who).XYZ);
            return l.X > body.LocalMin.X - .5 && l.X < body.LocalMax.X + .5 && l.Z > body.LocalMin.Z - .5 && l.Z < body.LocalMax.Z + .5 && l.Y > body.LocalMin.Y - .5 && l.Y < body.LocalMax.Y + 2.5;
        }

        /// <summary>The claim that keeps this player from doing that at this place in the world.</summary>
        internal static LandClaim Closed(ICoreAPI api, IPlayer player, BlockPos at, EnumBlockAccessFlags what, bool door = false)
        {
            bool use = what == EnumBlockAccessFlags.Use;
            foreach (var c in api.World.Claims?.Get(at) ?? Array.Empty<LandClaim>())
            {
                if (use && c.AllowUseEveryone || door && (c.AllowTraverseEveryone || c.TestPlayerAccess(player, EnumBlockAccessFlags.Traverse) != EnumPlayerAccessResult.Denied)) continue;
                if (c.TestPlayerAccess(player, what) == EnumPlayerAccessResult.Denied) return c;
            }
            return null;
        }
    }

    /// <summary>
    /// Who came with a ship: whoever is aboard, and was so at some place where no claim keeps them from anything. In somebody's harbour they may open the doors and hatches of this ship, and nothing else, or they would sit in a cabin that is locked.
    /// Whoever steps aboard in that harbour did not come with her. It ends when they leave the ship, and is kept with their place on deck when they leave the game.
    /// </summary>
    internal sealed class Guests
    {
        readonly Dictionary<string, (Guid Body, bool Came)> aboard = new(); double lookedAt;

        internal void Clear() { aboard.Clear(); lookedAt = 0; }
        internal bool Came(string player, Guid body) => player != null && aboard.TryGetValue(player, out var g) && g.Came && g.Body == body;

        /// <summary>They stand on this body, or are back on it with what was known of them when they left the game.</summary>
        internal void On(string player, Guid body, bool came = false) { if (player != null && (!aboard.TryGetValue(player, out var g) || g.Body != body || came && !g.Came)) aboard[player] = (body, came); }

        /// <summary>Once a second: who has left the ship, and who is at a place by now where nobody minds them.</summary>
        internal void Look(ICoreAPI api, SideRegistry reg, double time)
        {
            if (time - lookedAt < 1 && time >= lookedAt) return; lookedAt = time;
            foreach (var (who, g) in aboard.ToArray())
            {
                if (api.World.PlayerByUid(who) is not { Entity: { } e } p || !reg.Bodies.TryGetValue(g.Body, out var body) || !Rights.Inside(body, e)) { aboard.Remove(who); continue; }
                if (!g.Came && Rights.Closed(api, p, Berths.Real(e).AsBlockPos, EnumBlockAccessFlags.Use) == null) aboard[who] = (g.Body, true);
            }
        }
    }
}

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
        /// A group that anybody can join by themselves is no crew. Only the server knows all this, and tells a player's own game about the ships near them.
        /// </summary>
        static bool Mates(ICoreAPI api, IPlayer player, SubGridBody body)
        {
            if (api is not ICoreServerAPI server) return AtlasGridRegistry.ForSide(EnumAppSide.Client)?.Guests.ToldCrew.Contains(body.Id) == true;
            bool Open(int id) => server.Groups?.PlayerGroupsById is { } all && all.TryGetValue(id, out var g) && string.Equals(g?.JoinPolicy, "everyone", StringComparison.OrdinalIgnoreCase);
            var mine = player.Groups?.Where(g => g is { GroupUid: > 0, Level: not EnumPlayerGroupMemberShip.None } && !Open(g.GroupUid)).Select(g => g.GroupUid).ToList(); if (mine is not { Count: > 0 }) return false;
            return Named(body, Owners).Any(o => server.PlayerData.GetPlayerDataByUid(o)?.PlayerGroupMemberships is { } theirs && mine.Any(g => theirs.TryGetValue(g, out var m) && m is { Level: not EnumPlayerGroupMemberShip.None }));
        }

        internal static bool Owned(SubGridBody body) => Named(body, Owners).Any() || GroupsOf(body).Any();
        /// <summary>Is she theirs, or are they of her crew?</summary>
        internal static bool Crew(ICoreAPI api, IPlayer player, SubGridBody body) => Named(body, Owners).Contains(player.PlayerUID) || GroupsOf(body).Any(g => player.GetGroup(g) is { Level: not EnumPlayerGroupMemberShip.None }) || Mates(api, player, body);

        /// <summary>The claim that keeps this player from this block aboard. Nothing when they may, and for every block that is not aboard.</summary>
        static LandClaim Foreign(ICoreAPI api, IPlayer player, BlockPos pos, EnumBlockAccessFlags what)
        {
            if (Berths.At(api.Side, pos) is not { } body || !Owned(body) || Crew(api, player, body)) return null;
            bool use = what == EnumBlockAccessFlags.Use;
            if (player.WorldData?.CurrentGameMode == EnumGameMode.Creative && player.HasPrivilege(use ? Privilege.useblockseverywhere : Privilege.buildblockseverywhere)) return null;
            if (Berths.Real(api.Side, pos) is not { } at || api.World.Claims?.Get(at) is not { Length: > 0 }) return null;
            // A door is one that people may walk through where the claim lets them pass. Its upper half only knows where the door itself is, and the game asks there.
            bool Way(BlockPos p) => api.World.BlockAccessor.GetBlock(p)?.GetInterface<IClaimTraverseable>(api.World, p) is { } way && way.AllowTraverse();
            bool door = use && (Way(pos) || api.World.BlockAccessor.GetBlock(pos) is IMultiblockOffset part && part.GetControlBlockPos(pos) is { } whole && Way(whole));
            // Whoever came with the ship is not locked in. Only the server knows who that is, and tells their own game.
            if (door && AtlasGridRegistry.ForSide(api.Side)?.Guests is { } guests && (api.Side == EnumAppSide.Client ? guests.ToldCame.Contains(body.Id) : guests.Came(player.PlayerUID, body.Id))) return null;
            return Closed(api, player, at, what, door);
        }

        /// <summary>Are they within the ship, as far as she reaches? On a ladder or in the middle of a jump they stand on nothing, and still are aboard.</summary>
        internal static bool Inside(SubGridBody body, Vintagestory.API.Common.Entities.Entity who)
        {
            if (who == null || body.BlockCount == 0) return false; var l = body.WorldToLocal(Berths.Real(who).XYZ);
            return l.X > body.LocalMin.X - .5 && l.X < body.LocalMax.X + .5 && l.Z > body.LocalMin.Z - .5 && l.Z < body.LocalMax.Z + .5 && l.Y > body.LocalMin.Y - .5 && l.Y < body.LocalMax.Y + 2.5;
        }

        /// <summary>Does she lie, all of her, where nobody minds this player?</summary>
        internal static bool Free(ICoreAPI api, IPlayer player, SubGridBody body)
        {
            Vec3d lo = body.LocalMin, hi = body.LocalMax, mid = body.LocalToWorld((lo + hi) * .5); var room = body.Turn.Room(Rope.Of((hi - lo) * .5));
            // From her keel to the top of her mast, or a balloon above the roofs would be all that counts.
            var box = new Cuboidi((int)System.Math.Floor(mid.X - room.X), (int)System.Math.Floor(mid.Y - room.Y), (int)System.Math.Floor(mid.Z - room.Z), (int)System.Math.Ceiling(mid.X + room.X), (int)System.Math.Ceiling(mid.Y + room.Y), (int)System.Math.Ceiling(mid.Z + room.Z));
            foreach (var c in api.World.Claims?.All ?? new List<LandClaim>()) if (c.Intersects(box) && Shuts(c, player, EnumBlockAccessFlags.Use)) return false;
            return true;
        }

        /// <summary>The claim that keeps this player from doing that at this place in the world.</summary>
        internal static LandClaim Closed(ICoreAPI api, IPlayer player, BlockPos at, EnumBlockAccessFlags what, bool door = false)
        {
            foreach (var c in api.World.Claims?.Get(at) ?? Array.Empty<LandClaim>()) if (Shuts(c, player, what, door)) return c;
            return null;
        }
        static bool Shuts(LandClaim c, IPlayer player, EnumBlockAccessFlags what, bool door = false) =>
            !(what == EnumBlockAccessFlags.Use && c.AllowUseEveryone || door && (c.AllowTraverseEveryone || c.TestPlayerAccess(player, EnumBlockAccessFlags.Traverse) != EnumPlayerAccessResult.Denied)) && c.TestPlayerAccess(player, what) == EnumPlayerAccessResult.Denied;
    }

    /// <summary>
    /// Who came with a ship: whoever is aboard, and was so while all of her lay where no claim keeps them from anything. In somebody's harbour they may open the doors and hatches of this ship, and nothing else, or they would sit in a cabin that is locked.
    /// Whoever steps aboard in that harbour did not come with her. It ends when they leave the ship, and is kept with their place on deck when they leave the game. On a crate on her deck they are still aboard her.
    /// </summary>
    internal sealed class Guests
    {
        readonly Dictionary<(string Player, Guid Body), bool> aboard = new(); readonly Dictionary<string, string> told = new(); double lookedAt;
        /// <summary>In a player's own game: the ships near them whose crew they are, and those they came with.</summary>
        internal readonly HashSet<Guid> ToldCrew = new(), ToldCame = new();

        internal void Clear() { aboard.Clear(); told.Clear(); ToldCrew.Clear(); ToldCame.Clear(); lookedAt = 0; }
        internal bool Came(string player, Guid body) => player != null && aboard.TryGetValue((player, body), out bool came) && came;

        /// <summary>They stand on this body, or are back on it with what was known of them when they left the game.</summary>
        internal void On(string player, Guid body, bool came = false) { if (player != null && (!aboard.TryGetValue((player, body), out bool had) || came && !had)) aboard[(player, body)] = came; }

        /// <summary>A part has come off a body. Whoever came with the whole came with the part, if they are on it: who is not is taken out at the next look.</summary>
        internal void Parts(Guid body, Guid part) { foreach (var (k, came) in aboard.Where(x => x.Key.Body == body).ToList()) On(k.Player, part, came); }

        /// <summary>Once a second: who has left the ship, and who is on one by now that lies where nobody minds them. What changes for somebody their own game is told, so that no door opens there and shuts again.</summary>
        internal void Look(ICoreAPI api, SideRegistry reg, double time, System.Action<IServerPlayer, AtlasRightsPacket> tell = null)
        {
            if (time - lookedAt < 1 && time >= lookedAt) return; lookedAt = time;
            foreach (var (k, came) in aboard.ToArray())
            {
                if (api.World.PlayerByUid(k.Player) is not { Entity: { } e } p || !reg.Bodies.TryGetValue(k.Body, out var body) || !Rights.Inside(body, e)) { aboard.Remove(k); continue; }
                if (!came && Rights.Free(api, p, body)) aboard[k] = true;
            }
            if (tell == null) return; var owned = reg.Bodies.Values.Where(b => b.BlockCount > 0 && Rights.Owned(b)).ToList(); var there = new HashSet<string>();
            foreach (var p in api.World.AllOnlinePlayers.OfType<IServerPlayer>())
            {
                if (p.ConnectionState != EnumClientState.Playing || p.Entity is not { } e) continue; there.Add(p.PlayerUID); var at = Berths.Real(e).XYZ;
                var near = owned.FindAll(b => b.Position.SquareDistanceTo(at) < (b.BoundingRadius + 24) * (b.BoundingRadius + 24)); string[] Of(System.Predicate<SubGridBody> which) => near.FindAll(which).Select(b => b.Id.ToString("N")).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                var now = new AtlasRightsPacket { Crew = Of(b => Rights.Crew(api, p, b)), Came = Of(b => Came(p.PlayerUID, b.Id)) }; string all = string.Join(",", now.Crew) + "|" + string.Join(",", now.Came);
                if (told.TryGetValue(p.PlayerUID, out var had) && had == all) continue; told[p.PlayerUID] = all; tell(p, now);
            }
            foreach (var gone in told.Keys.Where(k => !there.Contains(k)).ToList()) told.Remove(gone);
        }

        /// <summary>What was told, to be put back when all bodies are named anew. The server does not say it twice.</summary>
        internal AtlasRightsPacket Said() => new() { Crew = ToldCrew.Select(b => b.ToString("N")).ToArray(), Came = ToldCame.Select(b => b.ToString("N")).ToArray() };
        internal void Told(AtlasRightsPacket m)
        {
            void Take(HashSet<Guid> into, string[] from) { into.Clear(); foreach (var s in from ?? Array.Empty<string>()) if (Guid.TryParse(s, out var id)) into.Add(id); }
            Take(ToldCrew, m?.Crew); Take(ToldCame, m?.Came);
        }
    }
}

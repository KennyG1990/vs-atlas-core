// Whose a ship is, and what a player's own game knows of it (no game required): run with -- whose
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using AtlasCore.Api;
using AtlasCore.Net;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

static class WhoseBench
{
    /// <summary>A player of the server without a game behind it, as in the checks on a server.</summary>
    class Person : Vintagestory.Server.ServerPlayer
    {
        string uid; Person() : base(null, null) { }
        public static Person Called(string who)
        {
            void Set(Type on, object it, string field, object to) => on.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(it, to);
            var e = (EntityPlayer)RuntimeHelpers.GetUninitializedObject(typeof(EntityPlayer)); foreach (var f in typeof(Entity).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).Where(f => f.FieldType == typeof(EntityPos))) f.SetValue(e, new EntityPos(10, 101, 10));
            var data = new Vintagestory.Server.ServerWorldPlayerData { GameMode = EnumGameMode.Survival }; Set(data.GetType(), data, "Entityplayer", e); Set(data.GetType(), data, "connected", true);
            var p = (Person)RuntimeHelpers.GetUninitializedObject(typeof(Person)); p.uid = who; p.serverdata = new Vintagestory.Server.ServerPlayerData(); Set(typeof(Vintagestory.Server.ServerPlayer), p, "worlddata", data); return p;
        }
        public override string PlayerUID => uid;
        public override IPlayerRole Role { get => new Vintagestory.Common.PlayerRole(); set { } }
        public override EnumClientState ConnectionState => EnumClientState.Playing;
    }

    public static int All()
    {
        int bad = 0; void Check(string what, bool good, FormattableString how) { if (!good) bad++; Console.WriteLine($"{(good ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(how)}"); }
        HungBench.Yard.Known.Clear(); HungBench.Yard.At.Clear(); HungBench.Yard.Blocks = DispatchProxy.Create<IBlockAccessor, HungBench.Yard>(); var world = DispatchProxy.Create<IWorldAccessor, HungBench.Yard>(); HungBench.Make(2, "planks", 0, EnumBlockMaterial.Wood, false);

        // A ship twenty long with a mast of twenty, at a quay that somebody has claimed. She lies at 100 blocks, the claim reaches from the ground to 110.
        var claims = new List<LandClaim>(); var api = (ICoreServerAPI)HandsBench.Any.Of(typeof(ICoreServerAPI)); var stranger = Person.Called("stranger"); HandsBench.Any.Tells["get_All"] = _ => claims; HandsBench.Any.Tells["Get"] = a => a[0] is BlockPos p ? claims.Where(c => c.PositionInside(p)).ToArray() : null;
        var ship = new SubGridBody(Guid.NewGuid(), "ship", new Vec3d(), world); for (int x = 0; x < 20; x++) for (int z = 0; z < 5; z++) ship.SetBlock(x, 0, z, "game:planks"); for (int y = 1; y < 21; y++) ship.SetBlock(10, y, 2, "game:planks"); ship.SetPose(ship.Position + (new Vec3d(0, 100, 0) - ship.LocalToWorld(new Vec3d())), new AtlasQuatD(0, 0, 0, 1)); ship.SetTag(Rights.Owners, "owner");
        LandClaim Claim(int x1, int x2, int y2) { var c = LandClaim.CreateClaim("somebody"); c.OwnedByPlayerUid = "somebody"; c.AddArea(new Cuboidi(x1, 0, -50, x2, y2, 50)); return c; }
        string told = ""; bool right = true; foreach (var (what, claim, free) in new[] { ("no claim", null, true), ("all of the quay", Claim(-50, 50, 110), false), ("a jetty a third along her", Claim(5, 8, 110), false), ("the land right beside her", Claim(21, 90, 110), true), ("land far below her", Claim(-50, 50, 90), true) })
        {
            claims.Clear(); if (claim != null) claims.Add(claim); bool is0 = Rights.Free(api, stranger, ship); right &= is0 == free; told += $" {what}: {(is0 ? "free" : "not free")};";
        }
        Check("a ship lies free only when no part of her is in a claim", right, $"{told}");

        // What the server says about a ship outlasts the next full account of all bodies, and whoever joins is told even that there is nothing.
        var mine = AtlasGridRegistry.ForSide(EnumAppSide.Client); if (mine == null) { foreach (var f in typeof(AtlasGridRegistry).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).Where(f => f.FieldType == typeof(SideRegistry) && f.Name.Contains("lient"))) f.SetValue(null, new SideRegistry(EnumAppSide.Client)); mine = AtlasGridRegistry.ForSide(EnumAppSide.Client); }
        var mod = RuntimeHelpers.GetUninitializedObject(typeof(AtlasCore.AtlasPhysicsModSystem)); var sync = typeof(AtlasCore.AtlasPhysicsModSystem).GetMethod("OnFullSyncPacket", BindingFlags.Instance | BindingFlags.NonPublic); Guid one = Guid.NewGuid(), two = Guid.NewGuid();
        mine.Guests.Told(new AtlasRightsPacket { Crew = new[] { one.ToString("N") }, Came = new[] { two.ToString("N") } }); sync.Invoke(mod, new object[] { new AtlasFullSyncPacket() }); Check("a new account of all ships leaves a player what they were told", mine.Guests.ToldCrew.Contains(one) && mine.Guests.ToldCame.Contains(two), $"crew {mine.Guests.ToldCrew.Count}, came with {mine.Guests.ToldCame.Count}");
        HandsBench.Any.Tells["get_AllOnlinePlayers"] = _ => new IPlayer[] { stranger }; var there = new SideRegistry(EnumAppSide.Server); int words = 0; for (int k = 1; k < 6; k++) there.Guests.Look(api, there, k * 2, (_, _) => words++); Check("whoever joins hears once how it is, and then only what changes", words == 1, $"{words} in five looks");
        foreach (var k in new[] { "get_All", "Get", "get_AllOnlinePlayers" }) HandsBench.Any.Tells.Remove(k);
        Console.WriteLine(bad == 0 ? "WHOSE_BENCH ALL PASS" : $"WHOSE_BENCH {bad} FAILED"); return bad;
    }
}

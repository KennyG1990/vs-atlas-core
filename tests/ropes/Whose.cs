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

        // Settle ground-support guard: unanchored/simple bodies (such as Heavy World falling posts) must never freeze in mid-air or teleport down through an unsettled body beneath them,
        // while grounded bodies (including 1-block-down overhang/snow rounding and multi-block structures) and explicitly anchored boats settle cleanly.
        {
            var savedTells = new Dictionary<string, System.Func<object[], object>>(HandsBench.Any.Tells);
            var srv = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            srv.ClearAll();
            try
            {
                HungBench.Yard.Known.Clear(); HungBench.Yard.At.Clear();
                HungBench.Yard.Blocks = DispatchProxy.Create<IBlockAccessor, HungBench.Yard>();
                var w = DispatchProxy.Create<IWorldAccessor, HungBench.Yard>();
                var rock = HungBench.Make(1, "rock", 0, EnumBlockMaterial.Stone, false);
                var postBlk = HungBench.Make(2, "anchor", 0, EnumBlockMaterial.Wood, false);
                var plank = HungBench.Make(3, "planks", 0, EnumBlockMaterial.Wood, false);
                var leafBlk = HungBench.Make(4, "leaves", 0, EnumBlockMaterial.Leaves, false);

                var claimList = new List<LandClaim>();
                HandsBench.Any.Tells["get_All"] = _ => claimList;
                HandsBench.Any.Tells["Get"] = a => Array.Empty<LandClaim>();
                HandsBench.Any.Tells["get_AllOnlinePlayers"] = _ => Array.Empty<IPlayer>();
                HandsBench.Any.Tells["get_BlockAccessor"] = _ => HungBench.Yard.Blocks;
                HandsBench.Any.Tells["GetBlock"] = a => a[0] switch { int id => HungBench.Yard.Known.Values.FirstOrDefault(b => b.BlockId == id) ?? HungBench.Yard.None, AssetLocation c => HungBench.Yard.Known.GetValueOrDefault(c.ToString(), HungBench.Yard.None), BlockPos p => HungBench.Yard.At.GetValueOrDefault((p.X, p.Y, p.Z), HungBench.Yard.None), _ => HungBench.Yard.None };
                HandsBench.Any.Tells["GetChunkAtBlockPos"] = _ => HandsBench.Any.Of(typeof(IWorldChunk));
                HandsBench.Any.Tells["GetEntityById"] = _ => null;

                var sapi2 = (ICoreServerAPI)HandsBench.Any.Of(typeof(ICoreServerAPI));
                var sys = (AtlasCore.AtlasPhysicsModSystem)RuntimeHelpers.GetUninitializedObject(typeof(AtlasCore.AtlasPhysicsModSystem));
                const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(AtlasCore.AtlasPhysicsModSystem).GetField("sapi", priv).SetValue(sys, sapi2);
                var ry = new RopeYard(sapi2, srv);
                typeof(AtlasCore.AtlasPhysicsModSystem).GetField("ropes", priv).SetValue(sys, ry);
                typeof(AtlasCore.AtlasPhysicsModSystem).GetField("cloths", priv).SetValue(sys, new ClothYard(sapi2, srv, ry));
                typeof(AtlasCore.AtlasPhysicsModSystem).GetField("spans", priv).SetValue(sys, new SpanYard(sapi2, srv, ry));
                typeof(AtlasCore.AtlasPhysicsModSystem).GetField("players", priv).SetValue(sys, Activator.CreateInstance(typeof(AtlasCore.AtlasPhysicsModSystem).GetField("players", priv).FieldType));
                typeof(AtlasCore.AtlasPhysicsModSystem).GetField("trodden", priv).SetValue(sys, Activator.CreateInstance(typeof(AtlasCore.AtlasPhysicsModSystem).GetField("trodden", priv).FieldType));
                typeof(AtlasCore.AtlasPhysicsModSystem).GetField("chunkReqAt", priv).SetValue(sys, new Dictionary<Guid, double>());

                // Flat rock floor at y = 21
                for (int x = 0; x <= 20; x++) for (int z = 0; z <= 20; z++) HungBench.Yard.At[(x, 21, z)] = rock;

                SubGridBody AddBody(string name, Vec3d pos, bool simple, bool anchored, params (int X, int Y, int Z, string Code)[] cells)
                {
                    var b = new SubGridBody(Guid.NewGuid(), name, new Vec3d(), w);
                    foreach (var c in cells) b.SetBlock(c.X, c.Y, c.Z, c.Code);
                    b.SetPose(pos, new AtlasQuatD(0, 0, 0, 1));
                    if (simple) b.SetTag("atlasSimple", "1");
                    b.IsAnchored = anchored;
                    srv.Bodies[b.Id] = b;
                    return b;
                }

                // 1. Unanchored simple post floating 3 blocks above ground (y = 25, air at 24..22, floor at 21) -> refuses to settle in mid-air
                var airPost = AddBody("air-post", new Vec3d(2.5, 25.5, 2.5), true, false, (0, 0, 0, "game:anchor"));
                bool airSettled = sys.Settle(airPost.Id, null, 2);
                Check("an unanchored simple body over air refuses to settle mid-air",
                    !airSettled && srv.Bodies.ContainsKey(airPost.Id) && !HungBench.Yard.At.ContainsKey((2, 25, 2)),
                    $"settled={airSettled}, stillBody={srv.Bodies.ContainsKey(airPost.Id)}");

                // 2. Post resting on top of an unsettled shale lump body (y = 23, lump at y = 22, floor at y = 21): Footing.Level = 1, GroundedOnWorld = false -> refuses
                var lump = AddBody("shale-lump", new Vec3d(5.5, 22.5, 5.5), true, false, (0, 0, 0, "game:rock"));
                lump.Grounded = lump.GroundedOnWorld = true; lump.Footing.Level = 0;
                var stackedPost = AddBody("stacked-post", new Vec3d(5.5, 23.5, 5.5), true, false, (0, 0, 0, "game:anchor"));
                stackedPost.Grounded = true; stackedPost.GroundedOnWorld = false; stackedPost.Footing.Level = 1;
                bool stackedRefused = !sys.Settle(stackedPost.Id, null, 2);

                // 3. Even if Footing.Level == Far (e.g. immediately after save/reload), ClearOfBodies prevents dy = -1 teleporting through the unsettled lump
                stackedPost.Footing.Level = Footing.Far;
                bool reloadRefused = !sys.Settle(stackedPost.Id, null, 2);

                // 4. Once the lower lump settles into world rock at (5, 22, 5), the post at (5, 23, 5) settles cleanly on top of rock
                bool lumpSettled = sys.Settle(lump.Id, null, 2);
                stackedPost.GroundedOnWorld = true; stackedPost.Footing.Level = 0;
                bool postOnShale = sys.Settle(stackedPost.Id, null, 2);
                Check("a post stacked on an unsettled rubble body waits for it, then settles onto real blocks",
                    stackedRefused && reloadRefused && lumpSettled && postOnShale && HungBench.Yard.At.GetValueOrDefault((5, 22, 5)) == rock && HungBench.Yard.At.GetValueOrDefault((5, 23, 5)) == postBlk,
                    $"stackedRefused={stackedRefused}, reloadRefused={reloadRefused}, lumpSettled={lumpSettled}, postOnShale={postOnShale}");

                // 5. Overhanging/rounded post 1 block above solid floor with NO unsettled body beneath -> drops 1 block (dy = -1) cleanly onto floor (8, 22, 8)
                var dropPost = AddBody("drop-post", new Vec3d(8.5, 23.05, 8.5), true, false, (0, 0, 0, "game:anchor"));
                dropPost.Grounded = dropPost.GroundedOnWorld = true; dropPost.Footing.Level = 0;
                bool dropSettled = sys.Settle(dropPost.Id, null, 2);
                Check("a grounded body rounded 1 block above floor settles onto dy = -1 over real ground",
                    dropSettled && HungBench.Yard.At.GetValueOrDefault((8, 22, 8)) == postBlk && !HungBench.Yard.At.ContainsKey((8, 23, 8)),
                    $"settled={dropSettled}, at22={HungBench.Yard.At.GetValueOrDefault((8, 22, 8))?.Code}, at23={HungBench.Yard.At.GetValueOrDefault((8, 23, 8))?.Code}");

                // 6. Multi-block structure partially cantilevered over air (only x=12 supported at y=22, x=13..14 over air) -> settles cleanly
                HungBench.Yard.At[(12, 22, 12)] = rock;
                var beam = AddBody("beam", new Vec3d(13.5, 23.5, 12.5), true, false, (0, 0, 0, "game:planks"), (1, 0, 0, "game:planks"), (2, 0, 0, "game:planks"));
                beam.Grounded = beam.GroundedOnWorld = true; beam.Footing.Level = 0;
                bool beamSettled = sys.Settle(beam.Id, null, 2);
                Check("a multi-block fallen structure with ground support under any block settles cleanly",
                    beamSettled && HungBench.Yard.At.GetValueOrDefault((12, 23, 12)) == plank && HungBench.Yard.At.GetValueOrDefault((14, 23, 12)) == plank,
                    $"settled={beamSettled}");

                // 7. Explicitly anchored non-loose boat (Away.cs contract) 4 blocks above floor still settles cleanly
                var boat = AddBody("anchored-boat", new Vec3d(16.5, 25.5, 16.5), false, true, (0, 0, 0, "game:planks"), (1, 0, 0, "game:planks"));
                bool boatSettled = sys.Settle(boat.Id, null, 1);
                Check("an anchored non-loose body preserves explicit Settle contract",
                    boatSettled && HungBench.Yard.At.GetValueOrDefault((16, 25, 16)) == plank,
                    $"settled={boatSettled}");

                // 8. Non-anchored fallen log with an underside Leafy cell resting directly on rock floor settles cleanly (rock untouched, leaf skipped), while the same leafy log floating over air refuses
                var leafyGrounded = AddBody("leafy-grounded", new Vec3d(10.5, 22.5, 10.5), false, false, (0, 1, 0, "game:planks"), (0, 0, 0, "game:leaves"));
                leafyGrounded.SetPose(leafyGrounded.Position + (new Vec3d(10.5, 22.5, 10.5) - leafyGrounded.LocalToWorld(new Vec3d(0.5, 1.5, 0.5))), new AtlasQuatD(0, 0, 0, 1));
                leafyGrounded.Grounded = leafyGrounded.GroundedOnWorld = true; leafyGrounded.Footing.Level = 0;
                bool leafySettled = sys.Settle(leafyGrounded.Id, null, 2);
                Check("a fallen log with an underside leafy cell on rock settles cleanly without displacing rock",
                    leafySettled && HungBench.Yard.At.GetValueOrDefault((10, 22, 10)) == plank && HungBench.Yard.At.GetValueOrDefault((10, 21, 10)) == rock,
                    $"settled={leafySettled}, at22={HungBench.Yard.At.GetValueOrDefault((10, 22, 10))?.Code}, at21={HungBench.Yard.At.GetValueOrDefault((10, 21, 10))?.Code}");

                var leafyAir = AddBody("leafy-air", new Vec3d(14.5, 26.5, 14.5), false, false, (0, 1, 0, "game:planks"), (0, 0, 0, "game:leaves"));
                leafyAir.SetPose(leafyAir.Position + (new Vec3d(14.5, 26.5, 14.5) - leafyAir.LocalToWorld(new Vec3d(0.5, 1.5, 0.5))), new AtlasQuatD(0, 0, 0, 1));
                bool leafyAirSettled = sys.Settle(leafyAir.Id, null, 2);
                Check("a fallen log with an underside leafy cell floating over air refuses to settle",
                    !leafyAirSettled && srv.Bodies.ContainsKey(leafyAir.Id) && !HungBench.Yard.At.ContainsKey((14, 26, 14)) && !HungBench.Yard.At.ContainsKey((14, 25, 14)),
                    $"settled={leafyAirSettled}, stillBody={srv.Bodies.ContainsKey(leafyAir.Id)}");
            }
            finally
            {
                srv.ClearAll();
                HandsBench.Any.Tells.Clear();
                foreach (var kv in savedTells) HandsBench.Any.Tells[kv.Key] = kv.Value;
            }
        }

        Console.WriteLine(bad == 0 ? "WHOSE_BENCH ALL PASS" : $"WHOSE_BENCH {bad} FAILED"); return bad;
    }
}

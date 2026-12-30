using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore;
using AtlasCore.Api;
using AtlasCore.Persistence;
using AtlasCore.Runtime;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Server;

public sealed partial class FieldChecks
{
    // Somebody leaves the game on a ship that sails on. The game itself is asked where they appear when they come back: on the same spot of the deck, wherever that is by now.
    void AwayAboard()
    {
        var hidden=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;var system=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>();var physics=system.Api;
        var reg=AtlasGridRegistry.ForSide(EnumAppSide.Server);var leaves=typeof(AtlasPhysicsModSystem).GetMethod("Leaves",hidden);var game=(ServerMain)api.World;int rock=Id("rock-granite");
        for(int x=-4;x<=40;x++)for(int z=-4;z<=60;z++)ba.SetBlock(rock,P(x,20,z));
        ISubGridBody Deck(string name,Vec3d at)
        {
            var b=physics.CreateBody(name,at);for(int x=0;x<5;x++)for(int z=0;z<5;z++)b.SetBlock(x,0,z,"game:planks-oak-ud");b.IsAnchored=true;b.SetPose(b.Position+(at-b.LocalToWorld(new Vec3d())),new AtlasQuatD(0,0,0,1));return b;
        }
        long next=880001;var stood=new Vec3d(1.5,1,3.5);
        (Person Who,ConnectedClient Client) Somebody(string name,Vec3d at,ISubGridBody on)
        {
            var who=Person.Called(name);var e=who.Entity;e.EntityId=next++;e.WatchedAttributes.SetString("playerUID",name);e.Pos.SetPos(at);
            if(on!=null)reg.EntityCarriers[e.EntityId]=new CarrierState{BodyId=on.Id,LastLocalPos=on.WorldToLocal(at),LastContactMs=api.World.ElapsedMilliseconds};
            var client=new ConnectedClient(9000+(int)(next-880001)){Player=who};typeof(ConnectedClient).GetField("worlddata",hidden).SetValue(client,who.WorldData);return (who,client);
        }
        void Leave(Person who){leaves.Invoke(system,new object[]{who});reg.EntityCarriers.TryRemove(who.Entity.EntityId,out _);}
        double Off(Vec3d a,Vec3d b)=>Math.Sqrt(a.SquareDistanceTo(b));

        var ship=Deck("away",new Vec3d(o.X,o.Y+40,o.Z));var sailor=Somebody("sailor",ship.LocalToWorld(stood),ship);Leave(sailor.Who);
        ship.SetPose(ship.Position.AddCopy(20,7,9),new AtlasQuatD(0,Math.Sin(.6),0,Math.Cos(.6)));
        var back=game.GetJoinPosition(sailor.Client).XYZ;Log($"came back {Off(back,ship.LocalToWorld(stood)):F3} from the spot on deck, {Off(back,sailor.Who.Entity.Pos.XYZ):F1} from where the ship was");
        Check(Off(back,ship.LocalToWorld(stood))<.01 && Off(back,sailor.Who.Entity.Pos.XYZ)>15,"who left on a ship comes back on its deck, wherever it is by now");
        Leave(sailor.Who);Check(Off(game.GetJoinPosition(sailor.Client).XYZ,ship.LocalToWorld(stood))<.01,"who gives up while the game loads has not lost their place");

        // Another world from the same save.
        var other=new SideRegistry(EnumAppSide.Server);AtlasSaveStore.DeserializeInto(AtlasSaveStore.Serialize(reg),other,api.World);var away=typeof(SideRegistry).GetProperty("Away",hidden).GetValue(other);
        var saved=(Vec3d)away.GetType().GetMethod("Where",hidden).Invoke(away,new object[]{other,"sailor",ba,null});Check(saved!=null && Off(saved,ship.LocalToWorld(stood))<.01,"the place aboard is in the save");
        // The server falls over while somebody is aboard. Nobody has left, and still the last save knows where they stood.
        var pilot=Somebody("pilot",ship.LocalToWorld(stood),ship);var guests=typeof(SideRegistry).GetProperty("Guests",hidden).GetValue(reg);guests.GetType().GetMethod("On",hidden).Invoke(guests,new object[]{"pilot",ship.Id,true});system.GetType().GetMethod("KeepAboard",hidden).Invoke(system,new object[]{reg,new IServerPlayer[]{pilot.Who}});var fell=new SideRegistry(EnumAppSide.Server);AtlasSaveStore.DeserializeInto(AtlasSaveStore.Serialize(reg),fell,api.World);
        object Kept(SideRegistry r)=>typeof(SideRegistry).GetProperty("Away",hidden).GetValue(r);Vec3d Of(SideRegistry r)=>(Vec3d)Kept(r).GetType().GetMethod("Where",hidden).Invoke(Kept(r),new object[]{r,"pilot",ba,null});Kept(reg).GetType().GetMethod("Saved",hidden).Invoke(Kept(reg),null);
        Check(Of(fell) is {} p1 && Off(p1,ship.LocalToWorld(stood))<.01 && Of(reg)==null,"after a crash the crew is aboard the ship that comes back, and nobody else is");var known=((Guid,Vec3d,bool)?)Kept(fell).GetType().GetMethod("Returns",hidden).Invoke(Kept(fell),new object[]{"pilot",null});Check(known is {Item3:true} k && k.Item1==ship.Id,"and it is still known that they came with her");reg.EntityCarriers.TryRemove(pilot.Who.Entity.EntityId,out _);

        // The ship is gone: the ground below it, not the air.
        var where=ship.LocalToWorld(stood);physics.RemoveBody(ship.Id);back=game.GetJoinPosition(sailor.Client).XYZ;Log($"without a ship they are {back.Y-o.Y-21:F2} above the land");
        Check(Math.Abs(back.X-where.X)<.01 && Math.Abs(back.Z-where.Z)<.01 && Math.Abs(back.Y-o.Y-21)<.05,"when the ship is gone they stand on the ground below");

        // The ship lands and is blocks again.
        var boat=Deck("away lands",new Vec3d(o.X+10,o.Y+24,o.Z+26));var mate=Somebody("mate",boat.LocalToWorld(stood),boat);Leave(mate.Who);
        boat.SetPose(boat.Position.AddCopy(3,0,2),new AtlasQuatD(0,0,0,1));bool landed=physics.Settle(boat.Id);back=game.GetJoinPosition(mate.Client).XYZ;var under=ba.GetBlock(new BlockPos((int)Math.Floor(back.X),(int)Math.Floor(back.Y-.2),(int)Math.Floor(back.Z),0));
        Log($"landed {landed}, under their feet is {under.Code}");Check(landed && under.Code.Path.StartsWith("planks") && back.Y-Math.Floor(back.Y)<.1,"when the ship has landed they stand on its blocks");

        // Another mod lays the ship up by itself: she came in at an angle, and her blocks stand squared to the grid.
        var berth=Deck("away berth",new Vec3d(o.X+22,o.Y+24,o.Z+26));var cook=Somebody("cook",berth.LocalToWorld(stood),berth);Leave(cook.Who);
        berth.SetPose(berth.Position,new AtlasQuatD(0,Math.Sin(.26),0,Math.Cos(.26)));int oak=Id("planks-oak-ud");var corner=P(22,24,26);for(int x=0;x<5;x++)for(int z=0;z<5;z++)ba.SetBlock(oak,corner.AddCopy(x,0,z));
        var lay=berth.LocalToWorld(stood);physics.MoveRopesAshore(berth.Id,l=>corner.ToVec3d().Add(l.X,l.Y,l.Z),c=>corner.AddCopy(c.X,c.Y,c.Z));physics.RemoveBody(berth.Id);back=game.GetJoinPosition(cook.Client).XYZ;var want=corner.ToVec3d().Add(stood.X,stood.Y,stood.Z);
        Log($"laid up at an angle: {Off(back,want):F2} from the spot on the blocks, {Off(lay,want):F2} would be where the deck lay last");Check(Off(back,want)<.1 && Off(lay,want)>.5,"when a mod has laid the ship up they stand on their spot of its blocks");
        // In the morning she is launched again and sails.
        Leave(cook.Who);var planks=Enumerable.Range(0,25).Select(i=>corner.AddCopy(i%5,0,i/5)).ToList();var again=physics.Assemble("away again",planks,new Dictionary<string,string>());again.IsAnchored=true;again.SetPose(again.Position.AddCopy(9,6,4),new AtlasQuatD(0,0,0,1));
        back=game.GetJoinPosition(cook.Client).XYZ;Log($"launched again and moved: {Off(back,again.LocalToWorld(stood)):F2} from the spot on deck");Check(Off(back,again.LocalToWorld(stood))<.1,"when the ship is launched again they are aboard again");physics.RemoveBody(again.Id);

        // She has sunk: twenty blocks of water over her deck.
        int water=Id("water-still-7");var wreck=Deck("away sunk",new Vec3d(o.X+30,o.Y+22,o.Z+40));var cabin=Somebody("cabin",wreck.LocalToWorld(stood),wreck);Leave(cabin.Who);var diver=Somebody("diver",wreck.LocalToWorld(stood),wreck);
        void Sea(int with){for(int y=22;y<44;y++)for(int x=29;x<36;x++)for(int z=39;z<46;z++)ba.SetBlock(with,P(x,y,z),BlockLayersAccess.Fluid);}
        Sea(water);Leave(diver.Who);var swims=game.GetJoinPosition(cabin.Client).XYZ;var dives=game.GetJoinPosition(diver.Client).XYZ;Sea(0);
        Log($"the deck is at {wreck.LocalToWorld(stood).Y-o.Y:F2}, the sea at 44: the sailor comes up at {swims.Y-o.Y:F2}, the diver at {dives.Y-o.Y:F2}");
        Check(swims.Y-o.Y>43 && swims.Y-o.Y<44.5,"who left on a ship that has sunk since comes up at the surface");Check(Off(dives,wreck.LocalToWorld(stood))<.01,"who left under water is under water again");

        // A load is no ship: somebody else has taken it home.
        var load=Deck("away load",new Vec3d(o.X+34,o.Y+30,o.Z+8));load.SetTag("atlasLoose","1");var rider=Somebody("rider",load.LocalToWorld(stood),load);Leave(rider.Who);load.SetPose(load.Position.AddCopy(-20,0,40),new AtlasQuatD(0,0,0,1));
        bool Along()=>!ReferenceEquals(game.GetJoinPosition(rider.Client),rider.Who.Entity.Pos);bool open=Along();var at=load.Position.AsBlockPos;var house=LandClaim.CreateClaim("House",1);house.OwnedByPlayerUid="house";house.Areas.Add(new Cuboidi(at.AddCopy(-6,-6,-6),at.AddCopy(6,6,6)));
        api.World.Claims.Add(house);bool shut=Along();api.World.Claims.Remove(house);Check(open && !shut,"who stood on a load comes along with it, but not into somebody's claim");physics.RemoveBody(load.Id);

        // Whoever flies through everything keeps the deck they stood on last. They left somewhere else.
        var high=Deck("away high",new Vec3d(o.X+4,o.Y+60,o.Z+8));var ghost=Somebody("ghost",high.LocalToWorld(stood),high);ghost.Who.Entity.Pos.SetPos(o.X+4,o.Y+100,o.Z+8);Leave(ghost.Who);
        Check(ReferenceEquals(game.GetJoinPosition(ghost.Client),ghost.Who.Entity.Pos),"who flew off a ship comes back where they left, not on its deck");

        // On land nothing changes.
        var farmer=Somebody("farmer",P(2,21,2).ToVec3d(),null);Leave(farmer.Who);Check(ReferenceEquals(game.GetJoinPosition(farmer.Client),farmer.Who.Entity.Pos),"who left on land comes back as before");
        Done();
    }
}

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
        var saved=(Vec3d)away.GetType().GetMethod("Where",hidden).Invoke(away,new object[]{other,"sailor",ba});Check(saved!=null && Off(saved,ship.LocalToWorld(stood))<.01,"the place aboard is in the save");

        // The ship is gone: the ground below it, not the air.
        var where=ship.LocalToWorld(stood);physics.RemoveBody(ship.Id);back=game.GetJoinPosition(sailor.Client).XYZ;Log($"without a ship they are {back.Y-o.Y-21:F2} above the land");
        Check(Math.Abs(back.X-where.X)<.01 && Math.Abs(back.Z-where.Z)<.01 && Math.Abs(back.Y-o.Y-21)<.05,"when the ship is gone they stand on the ground below");

        // The ship lands and is blocks again.
        var boat=Deck("away lands",new Vec3d(o.X+10,o.Y+24,o.Z+26));var mate=Somebody("mate",boat.LocalToWorld(stood),boat);Leave(mate.Who);
        boat.SetPose(boat.Position.AddCopy(3,0,2),new AtlasQuatD(0,0,0,1));bool landed=physics.Settle(boat.Id);back=game.GetJoinPosition(mate.Client).XYZ;var under=ba.GetBlock(new BlockPos((int)Math.Floor(back.X),(int)Math.Floor(back.Y-.2),(int)Math.Floor(back.Z),0));
        Log($"landed {landed}, under their feet is {under.Code}");Check(landed && under.Code.Path.StartsWith("planks") && back.Y-Math.Floor(back.Y)<.1,"when the ship has landed they stand on its blocks");

        // Whoever flies through everything keeps the deck they stood on last. They left somewhere else.
        var high=Deck("away high",new Vec3d(o.X+4,o.Y+60,o.Z+8));var ghost=Somebody("ghost",high.LocalToWorld(stood),high);ghost.Who.Entity.Pos.SetPos(o.X+4,o.Y+100,o.Z+8);Leave(ghost.Who);
        Check(ReferenceEquals(game.GetJoinPosition(ghost.Client),ghost.Who.Entity.Pos),"who flew off a ship comes back where they left, not on its deck");

        // On land nothing changes.
        var farmer=Somebody("farmer",P(2,21,2).ToVec3d(),null);Leave(farmer.Who);Check(ReferenceEquals(game.GetJoinPosition(farmer.Client),farmer.Who.Entity.Pos),"who left on land comes back as before");
        Done();
    }
}

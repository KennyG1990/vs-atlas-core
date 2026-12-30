using System.Linq;
using AtlasCore;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

public sealed partial class FieldChecks
{
    // What belongs to a build, and what is only the land it stands on.
    void Builds()
    {
        var physics=api.ModLoader.GetModSystem<AtlasPhysicsModSystem>().Api;
        int deck=Id("planks-oak-ud");
        var wild=new[]{"tallgrass-tall-free","leaves-grown1-oak","log-grown-oak-ud","soil-medium-normal","loosestones-granite-free"};
        for(int x=0;x<3;x++)for(int z=0;z<3;z++)ba.SetBlock(deck,P(x,20,z));
        int made=9;
        foreach(var (code,x,z) in new[]{("hay-normal-ud",0,0),("hay-normal-ns",1,0),("hay-aged-ud",2,0)}){ba.SetBlock(Id(code),P(x,21,z));made++;}
        // On top of one another, as they are stacked.
        ba.SetBlock(Id("hay-normal-ud"),P(0,22,0));made++;
        for(int i=0;i<wild.Length;i++)
        {
            var b=api.World.GetBlock(new AssetLocation(wild[i]));
            if(b==null){Log("no such block here: "+wild[i]);continue;}
            ba.SetBlock(b.Id,i<3?P(-1,20,i):P(3,20,i-3));
        }
        // A reef around it, of stone and more than the scan would take. A fence of coral on deck is somebody's work.
        var reef=new[]{"reefblock","reefstructure","reefledge","coral-brain","coral-branched","coral-shelf"}.Select(s=>api.World.Blocks.FirstOrDefault(b=>b.Code!=null && b.Id>0 && b.BlockMaterial==EnumBlockMaterial.Stone && b.Code.Path.StartsWith(s))).ToArray();
        Check(reef.All(b=>b!=null),"the game has reefs and corals of stone");
        for(int i=0;i<12;i++){ba.SetBlock(reef[i%reef.Length].Id,P(i%4,20,3+i/4));ba.SetBlock(reef[(i+1)%reef.Length].Id,P(i%4,20,-1-i/4));}
        var fence=api.World.Blocks.First(b=>b.Code!=null && b.Id>0 && b.Code.Path.StartsWith("fencecoral"));ba.SetBlock(fence.Id,P(2,21,2));made++;
        bool ok=physics.TryScanBuild(P(1,20,1),8,out var found,out string why);
        Log($"{found.Count} blocks, {made} were made: {string.Join(", ",found.GroupBy(p=>ba.GetBlock(p).Code.Path).Select(g=>g.Count()+" "+g.Key))} {why}");
        Check(ok && found.Count(p=>ba.GetBlock(p).Code.Path.StartsWith("hay-"))==4,"hay bales on deck come along");
        Check(!found.Any(p=>wild.Contains(ba.GetBlock(p).Code.Path) && ba.GetBlock(p).Code.Path!="log-grown-oak-ud"),"grass, leaves, soil and loose stones around it stay");
        Check(!found.Any(p=>reef.Any(r=>r.Id==ba.GetBlock(p).Id)) && found.Any(p=>ba.GetBlock(p).Id==fence.Id),"the reef beside it stays too, and a fence of coral on deck comes along");
        var body=physics.Assemble("Hay cart",found,new System.Collections.Generic.Dictionary<string,string>());
        Check(body.BlockCount==found.Count && ba.GetBlock(P(0,22,0)).Id==0,"and nothing of the load is left standing");
        Log($"mass {body.Mass:F0} kg");
        Claimed(physics);
        Done();
    }

    // A ship in somebody's claimed harbour. The game is asked for a chest and for breaking a block aboard, by a stranger, by the owner of the ship and by the owner of the harbour.
    void Claimed(IAtlasPhysicsApi physics)
    {
        int deck=Id("planks-oak-ud");var spot=P(60,20,0);var doorAt=spot.UpCopy();var over=doorAt.UpCopy();ba.SetBlock(deck,spot);
        ba.SetBlock(api.World.Blocks.First(b=>b?.Code!=null && b.Code.Path.StartsWith("door-solid-") && b.Attributes?["height"].AsInt(0) is 0 or 2).Id,doorAt);ba.SetBlock(Id("multiblock-monolithic-0-p1-0"),over);
        var ship=physics.Assemble("Claimed",new[]{spot,doorAt,over},new System.Collections.Generic.Dictionary<string,string>());ship.IsAnchored=true;
        var block=physics.LivePos(ship.Id,0,0,0);Check(block!=null,"the block aboard has a place of its own");
        var claims=api.World.Claims;var harbour=LandClaim.CreateClaim("Harbour",1);harbour.OwnedByPlayerUid="harbour";harbour.Areas.Add(new Cuboidi(spot.AddCopy(-5,-5,-5),spot.AddCopy(5,5,5)));claims.Add(harbour);
        // What the game asks last, for a click as well as for breaking, and for a chest once more when it is opened.
        bool May(string who,EnumBlockAccessFlags what)=>claims.TestAccess(Person.Called(who),block,what)==EnumWorldAccessResponse.Granted;
        string Who(EnumBlockAccessFlags what)=>string.Join(" ",new[]{"stranger","owner","mate","harbour"}.Where(w=>May(w,what)));
        try
        {
            string all="stranger owner mate harbour",use=Who(EnumBlockAccessFlags.Use),hack=Who(EnumBlockAccessFlags.BuildOrBreak);
            Log($"without an owner: use {use}, break {hack}");Check(use==all && hack==all,"a body that says nothing of its owners stays open");
            // A crew is a group. Who is in it needs no name on the ship, and a ship may name groups alone.
            ship.SetTag("atlasClaimGroups","7, 9");string crew=string.Join(" ",new[]{"stranger","crew","left","harbour"}.Where(w=>May(w,EnumBlockAccessFlags.Use)));Log($"with a group: use {crew}");Check(crew=="crew harbour","who is in the group of a ship gets at what is aboard, who has left it does not");
            bool Whole()=>(bool)typeof(AtlasCore.AtlasPhysicsModSystem).Assembly.GetType("AtlasCore.Runtime.Rights").GetMethod("Whole",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,new object[]{ship});
            bool named=Whole();ship.SetTag("atlasWhole","0");bool rams=Whole();ship.SetTag("atlasClaimGroups",null);ship.SetTag("atlasWhole",null);Check(named && !rams && !Whole(),"a ship may say whose she is and break all the same");
            // The owner is in group 9 and not there today. Whoever is in it now gets at what is aboard, though the ship names the owner alone.
            var known=((Vintagestory.API.Server.ICoreServerAPI)api).PlayerData.PlayerDataByUid;var data=new Vintagestory.Server.ServerPlayerData();(data.PlayerGroupMemberShips??=new())[9]=new PlayerGroupMembership{GroupUid=9,GroupName="Crew",Level=EnumPlayerGroupMemberShip.Member};
            known["owner"]=data;ship.SetTag("atlasClaimOwners","owner");crew=string.Join(" ",new[]{"stranger","crew","left","harbour"}.Where(w=>May(w,EnumBlockAccessFlags.Use)));known.Remove("owner");string alone=string.Join(" ",new[]{"stranger","crew","left","harbour"}.Where(w=>May(w,EnumBlockAccessFlags.Use)));
            Log($"in a group with the owner: use {crew}, without: {alone}");Check(crew=="crew harbour" && alone=="harbour","who is in a group with an owner of the ship gets at what is aboard, as long as both are in it");
            ship.SetTag("atlasClaimOwners","owner, mate");use=Who(EnumBlockAccessFlags.Use);hack=Who(EnumBlockAccessFlags.BuildOrBreak);
            Log($"with owners: use {use}, break {hack}");Check(use=="owner mate harbour" && hack=="owner mate harbour","a claim keeps strangers from what is aboard, and nobody else");
            // Where a claim lets everybody pass, a cabin door opens, whichever half of it one clicks on, and nothing else does.
            BlockPos lower=physics.LivePos(ship.Id,0,1,0),upper=physics.LivePos(ship.Id,0,2,0);string Doors()=>string.Join(" ",new[]{lower,upper,block}.Select(p=>p!=null && claims.TestAccess(Person.Called("stranger"),p,EnumBlockAccessFlags.Use)==EnumWorldAccessResponse.Granted));
            string shut=Doors();harbour.AllowTraverseEveryone=true;string pass=Doors();harbour.AllowTraverseEveryone=false;Log($"a stranger at the door below, above and the deck: {shut}, where they may pass {pass}");
            Check(shut=="False False False" && pass=="True True False","both halves of a cabin door open where a claim lets everybody pass");
            // Whoever came with this ship gets out of her cabin in anybody's harbour, and gets at nothing else. Who came with another one does not.
            var guests=typeof(AtlasCore.Runtime.SideRegistry).GetProperty("Guests",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(AtlasCore.Runtime.AtlasGridRegistry.ForSide(EnumAppSide.Server));void Guest(System.Guid on,bool came)=>guests.GetType().GetMethod("On",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(guests,new object[]{"stranger",on,came});
            Guest(ship.Id,false);string stepped=Doors();Guest(ship.Id,true);string came=Doors();Guest(System.Guid.NewGuid(),true);string other=Doors();Log($"stepped aboard in the harbour {stepped}, came with her {came}, with another {other}");
            Check(stepped=="False False False" && came=="True True False" && other=="False False False","whoever came with a ship gets out of her cabin in a foreign harbour, and gets at nothing else");
            harbour.AllowUseEveryone=true;use=Who(EnumBlockAccessFlags.Use);hack=Who(EnumBlockAccessFlags.BuildOrBreak);
            Check(use==all && hack=="owner mate harbour","what a claim allows everybody it allows aboard too");harbour.AllowUseEveryone=false;
            ship.SetPose(ship.Position.AddCopy(0,40,0),new AtlasQuatD(0,0,0,1));Check(Who(EnumBlockAccessFlags.Use)==all,"outside the claim everybody can use it");
        }
        finally{claims.Remove(harbour);physics.RemoveBody(ship.Id);}
    }

    // A player of the server without a game behind it: as much of one as the game asks about before it looks at the claims.
    class Person : Vintagestory.Server.ServerPlayer
    {
        string uid;
        Person() : base(null,null) {}
        public static Person Called(string who)
        {
            void Set(System.Type on,object it,string field,object to)=>on.GetField(field,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(it,to);
            var data=new Vintagestory.Server.ServerWorldPlayerData{GameMode=EnumGameMode.Survival};Set(typeof(Vintagestory.Server.ServerWorldPlayerData),data,"Entityplayer",new EntityPlayer());Set(typeof(Vintagestory.Server.ServerWorldPlayerData),data,"connected",true);
            var p=(Person)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Person));p.uid=who;p.serverdata=new Vintagestory.Server.ServerPlayerData();if(who is "crew" or "left")(p.serverdata.PlayerGroupMemberShips??=new())[9]=new PlayerGroupMembership{GroupUid=9,GroupName="Crew",Level=who=="crew"?EnumPlayerGroupMemberShip.Member:EnumPlayerGroupMemberShip.None};Set(typeof(Vintagestory.Server.ServerPlayer),p,"worlddata",data);return p;
        }
        public override string PlayerUID=>uid;
        public override IPlayerRole Role {get=>new Vintagestory.Common.PlayerRole();set{}}
        public override bool HasPrivilege(string code)=>code==Privilege.useblock || code==Privilege.buildblocks;
    }
}

using System.Linq;
using AtlasCore;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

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
        Done();
    }
}

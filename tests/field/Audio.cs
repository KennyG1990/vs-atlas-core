using System;
using System.Reflection;
using AtlasCore.Impact;
using Material=Vintagestory.API.Common.EnumBlockMaterial;

public sealed partial class FieldChecks
{
    void Audio()
    {
        var metals=Material.Metal;
        var families=new (Material id,string name)[] {
            (Material.Glass,"glass"),(Material.Gravel,"gravel"),(metals,"metal"),
            (Material.Sand,"sand"),(Material.Snow,"snow"),(Material.Soil,"soil"),
            (Material.Stone,"stone"),(Material.Wood,"wood") };
        foreach(var owner in new[]{typeof(KineticImpacts),typeof(Trebuchet.Machine)})
        {
            var type=owner.Assembly.GetType(owner.Namespace+".ImpactSound",true);
            var select=type.GetMethod("Select",BindingFlags.NonPublic|BindingFlags.Static);
            var pair=type.GetProperty("Pair");
            var clip=type.GetProperty("Clip");
            string Sound(Material a,Material b,bool broken)
            {
                var value=select.Invoke(null,new object[]{a,b,broken});
                return (string)clip.GetValue(value);
            }
            bool correct=true;
            for(int i=0;i<families.Length;i++)
            for(int j=0;j<families.Length;j++)
            {
                var (a,from)=families[i];
                var (b,to)=families[j];
                var hit=i<=j?from+"-"+to:to+"-"+from;
                var failure=select.Invoke(null,new object[]{a,b,true});
                var expected=b==Material.Metal||b==Material.Snow?hit:from+"-"+to+"-break";
                correct&=Sound(a,b,false)==hit && (string)pair.GetValue(failure)==hit &&
                    (string)clip.GetValue(failure)==expected;
            }
            Check(correct,owner.Namespace+" ordered contacts and break direction");
            Check(Sound(Material.Ice,Material.Ore,false)=="glass-stone" &&
                Sound(Material.Brick,Material.Leaves,true)=="stone-soil-break" &&
                Sound(Material.Ceramic,Material.Wood,false)=="stone-wood",
                owner.Namespace+" secondary material families");
        }
    }
}

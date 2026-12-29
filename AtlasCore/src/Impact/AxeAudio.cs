using System;
using HarmonyLib;
using Vintagestory.API.Common;

namespace AtlasCore.Impact;

// Replace only the sound chosen for an actual swing. Vanilla still controls
// cadence, pitch, range, position, tool condition and block resistance.
internal static class AxeAudio
{
    [ThreadStatic] static IPlayer chopping;
    internal static void Install(Harmony hooks)
    {
        hooks.Patch(AccessTools.Method(typeof(Block),nameof(Block.OnGettingBroken)),
            prefix:new HarmonyMethod(typeof(AxeAudio),nameof(Begin)),
            finalizer:new HarmonyMethod(typeof(AxeAudio),nameof(End)));
        foreach(var method in new[]{nameof(BlockSounds.GetHitSound),nameof(BlockSounds.GetBreakSound)})
            hooks.Patch(AccessTools.Method(typeof(BlockSounds),method,new[]{typeof(IPlayer)}),
                postfix:new HarmonyMethod(typeof(AxeAudio),nameof(Replace)));
    }

    static void Begin(Block __instance,IPlayer __0,ItemSlot __2,out IPlayer __state)
    {
        __state=chopping;
        chopping=__instance.BlockMaterial==EnumBlockMaterial.Wood && __0?.Entity?.World?.Side==EnumAppSide.Client &&
            __2?.Itemstack?.Item?.Tool==EnumTool.Axe ? __0 : null;
    }
    static void End(IPlayer __state) => chopping=__state;

    static void Replace(IPlayer __0,ref SoundAttributes __result)
    {
        if(chopping==null || chopping!=__0 || __result.Location==null)return;
        var tool=__0.InventoryManager?.ActiveHotbarSlot?.Itemstack?.Item;
        if(Clip(__0.Entity.World.Api,tool) is { } sound)__result.Location=sound;
    }

    internal static AssetLocation Clip(ICoreAPI api,Item tool)
    {
        if(tool?.Tool!=EnumTool.Axe)return null;
        string material=tool.Variant?["material"];
        if(material?.StartsWith("bone-",StringComparison.Ordinal)==true)material=material[5..];
        string family=material switch
        {
            "granite" or "chert" or "andesite" or "basalt" or "obsidian" or "peridotite" or "flint"=>"stone",
            "scrap" or "copper" or "tinbronze" or "bismuthbronze" or "blackbronze" or "gold" or
                "silver" or "iron" or "meteoriciron" or "steel" or "ruined"=>"metal",
            _=>null
        };
        return family==null ? null : new AssetLocation("atlasphysics","sounds/impact/"+ImpactSound.Take(api,family+"-wood-axe"));
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace HeavyWorld
{
    /// <summary>A standing tree, cut through just above the block that the axe went into. That block is the stump.</summary>
    public sealed class Tree
    {
        public BlockPos Stump; public List<BlockPos> All, Wood, Foot;

        /// <summary>The wood of something that grew. Beams and logs that somebody has put up are none.</summary>
        public static bool Grown(Block b) => b is { Id: not 0, BlockMaterial: EnumBlockMaterial.Wood } && b.FirstCodePart().StartsWith("log") && b.Attributes?["treeFellingGroupCode"].Exists == true;

        /// <summary>What the game itself takes for this tree. Null: there is no more of it above the cut than a log.</summary>
        public static Tree At(ItemAxe axe, IWorldAccessor world, BlockPos cut)
        {
            var ba = world.BlockAccessor; if (cut == null || cut.dimension != 0 || !Grown(ba.GetBlock(cut))) return null;
            var all = axe.FindTree(world, cut, out _, out _).Where(p => !p.Equals(cut)).Select(p => p.Copy()).ToList(); var wood = all.Where(p => ba.GetBlock(p).BlockMaterial == EnumBlockMaterial.Wood).ToList(); if (wood.Count == 0 || all.Count < 3) return null; Hanging(ba, all, wood, cut);
            int low = wood.Min(p => p.Y); var foot = wood.Where(p => p.Y == low).OrderBy(p => p.HorDistanceSqTo(cut.X, cut.Z)).ToList(); foot = foot.Where(p => p.HorDistanceSqTo(foot[0].X, foot[0].Z) < 6).ToList();
            return new Tree { Stump = cut.Copy(), All = all, Wood = wood, Foot = foot };
        }

        /// <summary>The game looks for a tree in a cone above the cut, and passes over branches that reach far out or hang low. They hang on this tree and nothing else, so they come along. What reaches down below the cut stands by itself.</summary>
        static void Hanging(IBlockAccessor ba, List<BlockPos> all, List<BlockPos> wood, BlockPos cut)
        {
            var mine = new HashSet<BlockPos>(all) { cut }; string group = ba.GetBlock(cut).Attributes["treeFellingGroupCode"].AsString(); var seen = new HashSet<BlockPos>();
            IEnumerable<BlockPos> Around(BlockPos p) { foreach (var o in Vec3i.DirectAndIndirectNeighbours) yield return p.AddCopy(o.X, o.Y, o.Z); }
            foreach (var w in wood.ToList()) foreach (var first in Around(w))
            {
                if (mine.Contains(first) || !seen.Add(first) || !Same(first)) continue; var part = new List<BlockPos>(); var todo = new Stack<BlockPos>(); todo.Push(first); bool stands = false;
                while (todo.TryPop(out var p) && part.Count < 400) { part.Add(p); stands |= p.Y <= cut.Y; foreach (var n in Around(p)) if (!mine.Contains(n) && !seen.Contains(n) && Same(n)) { seen.Add(n); todo.Push(n); } }
                if (stands || part.Count >= 400) continue; foreach (var p in part) { mine.Add(p); all.Add(p); wood.Add(p); }
                // And the leaves right on them.
                foreach (var p in part) foreach (var n in Around(p)) if (n.Y > cut.Y && !mine.Contains(n) && ba.GetBlock(n) is { BlockMaterial: EnumBlockMaterial.Leaves } l && l.Attributes?["treeFellingGroupCode"].AsString()?.EndsWith(group) == true) { mine.Add(n); all.Add(n); }
            }
            bool Same(BlockPos p) => ba.GetBlock(p) is { } b && Grown(b) && b.Attributes["treeFellingGroupCode"].AsString() == group;
        }
    }

    /// <summary>What an axe does, on both sides alike: the player's own game must not take the tree away before the server says so.</summary>
    static class Felling
    {
        public static bool Cut(ItemAxe __instance, IWorldAccessor world, Entity byEntity, ItemSlot itemslot, BlockSelection blockSel, float dropQuantityMultiplier, ref bool __result)
        {
            if (blockSel?.Position is not { } pos || !HeavyWorldSystem.Trees(world) || HeavyWorldSystem.Atlas(world.Api) is not { } atlas || !Tree.Grown(world.BlockAccessor.GetBlock(pos))) return true;
            bool lies = atlas.TryFindAboard(pos, out _, out _); var tree = lies ? null : Tree.At(__instance, world, pos); if (!lies && tree == null) return true;
            // A trunk that lies there comes off log by log. What is left on either side of the cut goes its own way then.
            if (lies) world.BlockAccessor.BreakBlock(pos, (byEntity as EntityPlayer)?.Player, dropQuantityMultiplier); else if (world.Side == EnumAppSide.Server) HeavyWorldSystem.Woods?.Fell(tree, byEntity);
            if (itemslot?.Itemstack != null && __instance.GetDamagedBy(itemslot)?.Contains(EnumItemDamageSource.BlockBreaking) == true) __instance.DamageItem(world, byEntity, itemslot);
            __result = true; return false;
        }

        /// <summary>The game makes one cut as long as the whole tree is hard. Here the cut takes a part of that, and each log on the ground its own time.</summary>
        public static void Chop(IPlayer player, BlockSelection blockSel, ItemSlot itemslot, float remainingResistance, ref float __result)
        {
            float did = remainingResistance - __result; var world = player?.Entity?.World; if (did <= 0 || world == null || blockSel?.Position == null || !HeavyWorldSystem.Trees(world) || !Tree.Grown(world.BlockAccessor.GetBlock(blockSel.Position))) return;
            float whole = itemslot?.Itemstack?.TempAttributes.GetFloat("treeResistance", 1) ?? 1; if (whole <= 1) return;
            bool lies = HeavyWorldSystem.Atlas(world.Api)?.TryFindAboard(blockSel.Position, out _, out _) == true; __result = remainingResistance - did * (lies ? whole : (float)Math.Min(whole, 1 / HeavyWorldSystem.FellingTime(world)));
        }
    }
}

using System;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace AtlasCore.Runtime
{
    /// <summary>
    /// Local-space block and block-entity container accessor for SubGridBody instances (Core 1.1).
    /// </summary>
    internal sealed class SubGridBlockAccessor
    {
        readonly SubGridBody body;
        readonly IWorldAccessor world;
        readonly int maxBlocksPerGrid;

        public SubGridBlockAccessor(SubGridBody body, IWorldAccessor world, int maxBlocksPerGrid = 1500)
        {
            this.body = body ?? throw new ArgumentNullException(nameof(body));
            this.world = world;
            this.maxBlocksPerGrid = System.Math.Clamp(maxBlocksPerGrid, 1, 8192);
        }

        public string GetBlockCode(int lx, int ly, int lz) => body.GetBlockCode(lx, ly, lz);

        public bool TrySetBlock(int lx, int ly, int lz, string blockCode, byte[] nbt, out string error)
        {
            bool remove = string.IsNullOrWhiteSpace(blockCode) || blockCode == "game:air" || blockCode == "air";
            if (!remove && body.GetBlockCode(lx, ly, lz) == null && body.BlockCount >= maxBlocksPerGrid)
            {
                error = $"Grid block limit ({maxBlocksPerGrid}) reached.";
                return false;
            }
            if (!remove && world != null)
            {
                var blk = world.GetBlock(new AssetLocation(blockCode));
                if (blk == null || blk.Id == 0)
                {
                    error = $"Unknown block code '{blockCode}'.";
                    return false;
                }
            }
            bool ok = body.SetBlock(lx, ly, lz, blockCode, nbt);
            error = ok ? null : "Block unchanged.";
            return ok;
        }

        public static byte[] CreateChestNbtWithCopper(ICoreAPI api, int ingots)
        {
            if (api?.World == null) return Array.Empty<byte>();
            var inv = new InventoryGeneric(16, "chest-atlas", null, api);
            var item = api.World.GetItem(new AssetLocation("game:ingot-copper"));
            if (item != null && ingots > 0)
            {
                inv[0].Itemstack = new ItemStack(item, ingots);
                inv[0].Itemstack.ResolveBlockOrItem(api.World);
            }
            var beTree = new TreeAttribute();
            var invTree = new TreeAttribute();
            inv.ToTreeAttributes(invTree);
            beTree["inventory"] = invTree;
            return beTree.ToBytes();
        }

        public int MutateOrReadChestCopper(int lx, int ly, int lz, int addIngots, ICoreAPI api)
        {
            if (api?.World == null) return 0;
            byte[] raw = body.GetBlockEntityData(lx, ly, lz);
            var inv = new InventoryGeneric(16, "chest-atlas", null, api);
            var beTree = new TreeAttribute();
            if (raw != null && raw.Length > 0)
            {
                beTree.FromBytes(raw);
                if (beTree["inventory"] is TreeAttribute invTree)
                    inv.FromTreeAttributes(invTree);
            }

            int current = 0;
            for (int i = 0; i < inv.Count; i++)
            {
                var st = inv[i].Itemstack;
                if (st != null) current += st.StackSize;
            }

            if (addIngots != 0)
            {
                var item = api.World.GetItem(new AssetLocation("game:ingot-copper"));
                if (item != null)
                {
                    if (inv[0].Itemstack == null)
                    {
                        inv[0].Itemstack = new ItemStack(item, System.Math.Max(0, addIngots));
                        inv[0].Itemstack.ResolveBlockOrItem(api.World);
                    }
                    else
                    {
                        inv[0].Itemstack.StackSize = System.Math.Max(0, inv[0].Itemstack.StackSize + addIngots);
                    }
                    current = System.Math.Max(0, current + addIngots);
                    var outInv = new TreeAttribute();
                    inv.ToTreeAttributes(outInv);
                    beTree["inventory"] = outInv;
                    body.SetBlockEntityData(lx, ly, lz, beTree.ToBytes());
                }
            }
            return current;
        }
    }
}

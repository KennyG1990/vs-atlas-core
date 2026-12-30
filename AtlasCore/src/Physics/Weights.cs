using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace AtlasCore.Physics
{
    /// <summary>
    /// What a block weighs: how much of it is there, times what its material weighs (<see cref="Matter"/>). Nobody writes weights down. How much is there the model of a block says, since every model is put together from little boxes:
    /// half a block of stone weighs half, a fence what its posts and rails weigh, a chiselled block what is left of it. Two things about models are not to be taken at their word. The smallest line in them is six centimetres wide, so whatever people make,
    /// a chair or a ladder, is drawn about three times as thick as it is. And chests and jars are drawn solid: whatever can hold something is counted by its walls, and things of metal as sheet.
    /// A part of a mod can say how many cubic metres of its material are in it (atlasBoard) and what else it weighs (atlasMass).
    /// </summary>
    public static class Weights
    {
        /// <summary>Set when the game starts: where the models are.</summary>
        internal static ICoreAPI Api;

        /// <summary>How thick the walls are of a thing that is hollow.</summary>
        static double Wall(EnumBlockMaterial m) => m switch
        {
            EnumBlockMaterial.Wood => .02, EnumBlockMaterial.Ceramic or EnumBlockMaterial.Brick => .007, EnumBlockMaterial.Metal => .001, EnumBlockMaterial.Stone => .08, EnumBlockMaterial.Glass => .005, _ => .01
        };
        // Metal that is cast or stacked, not sheet.
        static readonly string[] cast = { "metalblock", "anvil", "anvilpart", "ingotpile", "platepile" };

        /// <summary>Parts of made things that are drawn thinner than this, in blocks, are really a third as thick.</summary>
        const double Thin = .24, Really = 1 / 3.0;
        static bool Crafted(Block b) => b.BlockMaterial is not (EnumBlockMaterial.Stone or EnumBlockMaterial.Ore or EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand or EnumBlockMaterial.Ice or EnumBlockMaterial.Snow or EnumBlockMaterial.Plant or EnumBlockMaterial.Leaves) && !cast.Contains(b.FirstCodePart());
        /// <summary>Roofs are drawn as solid wedges. A square metre of tiles, shingles, sheet or thatch is this thick.</summary>
        static double Roof(EnumBlockMaterial m) => m switch { EnumBlockMaterial.Metal => .001, EnumBlockMaterial.Plant => .25, _ => .02 };

        /// <summary>A model measured: cubic metres and the square metres of its outside.</summary>
        readonly struct Size { public readonly double Volume, Skin; public Size(double v, double s) { Volume = v; Skin = s; } }
        static readonly Dictionary<int, Size?> sizes = new();

        /// <summary>How many cubic metres boxes take up. Never quite nothing, so that everything floats or sinks somehow.</summary>
        public static double Volume(Cuboidf[] boxes)
        {
            double v = 0; if (boxes != null) foreach (var x in boxes) if (x != null) v += System.Math.Max(0, x.X2 - x.X1) * System.Math.Max(0, x.Y2 - x.Y1) * System.Math.Max(0, x.Z2 - x.Z1); return System.Math.Clamp(v, .001, 1);
        }
        static double Skin(Cuboidf[] boxes) { double s = 0; if (boxes != null) foreach (var x in boxes) if (x != null) { double a = x.X2 - x.X1, b = x.Y2 - x.Y1, c = x.Z2 - x.Z1; s += 2 * (a * b + a * c + b * c); } return s; }

        public static double Of(Block b, Cuboidf[] boxes)
        {
            if (b == null || b.Id == 0) return 0; var at = b.Attributes; double own = at?["atlasMass"].AsDouble(0) ?? 0, board = at?["atlasBoard"].AsDouble(0) ?? 0; if (board > 0) return own + board * Matter.Density(b); if (own > 0) return own;
            Size size; if (Whole(b) || b is BlockMicroBlock) size = new Size(Volume(boxes), Skin(boxes)); else if (Measure(b) is { } m) size = m; else if (boxes is { Length: > 0 }) size = new Size(Volume(boxes), Skin(boxes)); else size = new Size(.001, .05);
            double cubes = size.Volume; if (b.FirstCodePart().StartsWith("slantedroofing")) cubes = System.Math.Min(cubes, size.Skin / 2 * Roof(b.BlockMaterial)); else if (Hollow(b)) cubes = System.Math.Min(cubes, size.Skin * Wall(b.BlockMaterial));
            return System.Math.Clamp(cubes * Matter.Density(b), .05, 25000);
        }

        /// <summary>How much of a square metre these boxes fill where they are thinnest, from above: a fence a sixteenth, a full block and a slab all of it. Looked at sixteen heights, as fine as a chisel cuts.</summary>
        public static double Bears(Cuboidf[] boxes)
        {
            double least = 1; bool any = false;
            for (int k = 0; k < 16; k++)
            {
                double y = (k + .5) / 16, a = 0; foreach (var x in boxes) if (x != null && y >= x.Y1 && y <= x.Y2) a += System.Math.Max(0, x.X2 - x.X1) * System.Math.Max(0, x.Z2 - x.Z1);
                if (a > 0) { any = true; least = System.Math.Min(least, a); }
            }
            return any ? System.Math.Max(.001, least) : .001;
        }

        /// <summary>What a chiselled block bears when it is bent, in newtons for a square metre: as much as the weakest of what it is made of.</summary>
        public static double? Strength(BlockEntity be) => be is BlockEntityMicroBlock { BlockIds: { Length: > 0 } ids } && be.Api != null ? ids.Min(id => Matter.Strength(be.Api.World.GetBlock(id))) : null;

        /// <summary>Nominal solid stowage volume represented by one full container slot, in cubic metres (~0.20 m³ per 16-slot chest -> ~540 kg of stone/ore).</summary>
        public const double CargoSlotVolume = 0.0125;
        /// <summary>Hard safety cap on cargo mass inside any single container block cell, in kilograms.</summary>
        public const double MaxContainerCargoKg = 2500.0;

        static double EffectiveCargoDensity(double rho) => rho <= 3000 ? System.Math.Clamp(rho, 50, 3000) : System.Math.Min(5000, 3000 + (rho - 3000) * 0.25);

        /// <summary>Bounded gameplay weight of one item or liquid stack inside a container, in kilograms.</summary>
        public static double StackCargoKg(ItemStack stack)
        {
            if (stack == null || stack.StackSize <= 0 || stack.Collectible == null) return 0;
            var wt = stack.Collectible.Attributes?["waterTightContainerProps"];
            if (wt != null && wt.Exists)
            {
                double ipl = wt["itemsPerLitre"].AsDouble(0);
                if (ipl > 0)
                {
                    double litres = stack.StackSize / ipl;
                    return double.IsFinite(litres) && litres > 0 ? System.Math.Clamp(litres, 0, MaxContainerCargoKg) : 0;
                }
            }
            int maxStack = System.Math.Max(1, stack.Collectible.MaxStackSize);
            double fill = System.Math.Clamp((double)stack.StackSize / maxStack, 0.0, 1.0);
            double kg = fill * CargoSlotVolume * EffectiveCargoDensity(Matter.Density(stack.Collectible));
            if (stack.Block != null)
            {
                double raw = Of(stack.Block, stack.Block.CollisionBoxes) * stack.StackSize;
                if (double.IsFinite(raw) && raw > 0 && raw < kg) kg = raw;
            }
            return double.IsFinite(kg) && kg > 0 ? kg : 0;
        }

        /// <summary>Total bounded weight of the items and liquids stored inside a container block entity, in kilograms.</summary>
        public static double ContainerCargoKg(IBlockEntityContainer container)
        {
            if (container?.Inventory is not { } inv) return 0;
            double total = 0;
            int count = inv.Count;
            for (int i = 0; i < count; i++)
            {
                ItemSlot slot;
                try { slot = inv[i]; } catch { continue; }
                if (slot == null || slot.Empty || slot.Itemstack == null) continue;
                total += StackCargoKg(slot.Itemstack);
                if (total >= MaxContainerCargoKg) return MaxContainerCargoKg;
            }
            return System.Math.Clamp(total, 0, MaxContainerCargoKg);
        }

        /// <summary>A block entity that weighs differently from a plain block: custom IWeighs, chiselled microblocks, or containers with cargo.</summary>
        public static double? Of(BlockEntity be) => Of(be, out _);

        /// <summary>Total weight of a block entity (empty shell plus cargo), outputting the cargo-only share in <paramref name="cargoKg"/>.</summary>
        public static double? Of(BlockEntity be, out double cargoKg)
        {
            cargoKg = 0;
            if (be == null) return null;
            if (be is AtlasCore.Api.IWeighs own) return own.Kg;
            if (be is BlockEntityMicroBlock { VoxelCuboids: { Count: > 0 } cubes, BlockIds: { Length: > 0 } made } && be.Api != null)
            {
                double kg = 0; var box = new CuboidWithMaterial();
                foreach (uint u in cubes) { BlockEntityMicroBlock.FromUint(u, box); double v = (box.X2 - box.X1) * (box.Y2 - box.Y1) * (box.Z2 - box.Z1) / 4096.0; kg += v * Matter.Density(be.Api.World.GetBlock(made[System.Math.Min(box.Material, made.Length - 1)])); }
                return kg;
            }
            if (be is IBlockEntityContainer cont)
            {
                cargoKg = ContainerCargoKg(cont);
                double shell = be.Block != null ? Of(be.Block, be.Block.CollisionBoxes) : 0;
                return shell + cargoKg;
            }
            return null;
        }

        /// <summary>A plain cube, a slab, stairs: its boxes are what it is.</summary>
        static bool Whole(Block b) => b.DrawType is EnumDrawType.Cube or EnumDrawType.TopSoil || (b.Shape?.Base?.Path is "block/basic/cube" or "block/basic/cube-masonry" || b.SideSolid.All && b.EntityClass == null) && b.Attributes?["shape"].Exists != true;

        static readonly Dictionary<int, bool> hollow = new();
        static bool Hollow(Block b)
        {
            lock (hollow)
            {
                if (hollow.TryGetValue(b.Id, out bool was)) return was; bool is_ = b.BlockMaterial == EnumBlockMaterial.Metal ? !cast.Contains(b.FirstCodePart()) : b is BlockContainer; 
                if (!is_ && b.EntityClass != null) try { is_ = typeof(IBlockEntityContainer).IsAssignableFrom(Api?.ClassRegistry.GetBlockEntity(b.EntityClass)); } catch { }
                if (!is_ && b.BlockMaterial is (EnumBlockMaterial.Glass or EnumBlockMaterial.Ceramic) && !Whole(b) && b is not BlockStairs) is_ = true; hollow[b.Id] = is_; return is_;
            }
        }

        // ------------------------------------------------------------ measuring a model

        static Size? Measure(Block b)
        {
            lock (sizes)
            {
                if (sizes.TryGetValue(b.Id, out var known)) return known; Size? found = null;
                try { found = Measure(Models(b).ToList(), Crafted(b)); } catch (Exception e) { Api?.Logger.Debug($"[atlasphysics] {b.Code} has a model that cannot be measured: {e.Message}"); }
                return sizes[b.Id] = found;
            }
        }

        static IEnumerable<Shape> Models(Block b)
        {
            if (Api == null) yield break; Shape Load(AssetLocation a) => a == null ? null : Shape.TryGet(Api, a.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"));
            // Chests and their like keep their models by kind.
            if (b.Attributes?["shape"] is { Exists: true } kinds)
            {
                string kind = b.Attributes["defaultType"].AsString(), path = kinds.Token is Newtonsoft.Json.Linq.JObject o ? (kind != null && o[kind] != null ? o[kind] : o.Properties().FirstOrDefault()?.Value)?.ToString() : kinds.AsString();
                if (path != null && Load(AssetLocation.Create(path, b.Code.Domain)) is { } s) { yield return s; yield break; }
            }
            if (b.Shape is not { } c || c.Format != EnumShapeFormat.VintageStory) yield break; if (Load(c.Base) is { } main) yield return main;
            if (c.Overlays != null) foreach (var l in c.Overlays) if (Load(l.Base) is { } more) yield return more;
        }

        /// <summary>Fills a grid with every box of the model, so that what lies inside another box counts once. Boards thinner than the grid are counted by themselves.</summary>
        static Size? Measure(List<Shape> models, bool crafted)
        {
            var parts = new List<(double[] Back, Vec3d Size, Vec3d Lo, Vec3d Hi, float Share)>(); double Slim(double d) => crafted && d < Thin ? Really : 1; double thin = 0, thinSkin = 0; Vec3d lo = new(9, 9, 9), hi = new(-9, -9, -9);
            void Walk(ShapeElement[] all, double[] at)
            {
                if (all == null) return;
                foreach (var e in all)
                {
                    if (e?.From == null || e.To == null) continue; var o = e.RotationOrigin ?? new double[3]; var m = Mat4d.CloneIt(at);
                    Mat4d.Translate(m, m, o[0] / 16, o[1] / 16, o[2] / 16); if (e.RotationX != 0) Mat4d.RotateX(m, m, e.RotationX * GameMath.DEG2RAD); if (e.RotationY != 0) Mat4d.RotateY(m, m, e.RotationY * GameMath.DEG2RAD); if (e.RotationZ != 0) Mat4d.RotateZ(m, m, e.RotationZ * GameMath.DEG2RAD);
                    Mat4d.Scale(m, m, new[] { e.ScaleX, e.ScaleY, e.ScaleZ }); Mat4d.Translate(m, m, (e.From[0] - o[0]) / 16, (e.From[1] - o[1]) / 16, (e.From[2] - o[2]) / 16);
                    double a = System.Math.Abs(e.To[0] - e.From[0]) / 16, b = System.Math.Abs(e.To[1] - e.From[1]) / 16, c = System.Math.Abs(e.To[2] - e.From[2]) / 16, sx = a * System.Math.Abs(e.ScaleX), sy = b * System.Math.Abs(e.ScaleY), sz = c * System.Math.Abs(e.ScaleZ);
                    if (e.Faces is { Count: > 0 } || e.FacesResolved != null && e.FacesResolved.Any(f => f != null))
                    {
                        if (System.Math.Min(sx, System.Math.Min(sy, sz)) < 1 / 24.0) { thin += System.Math.Max(sx, .0005) * System.Math.Max(sy, .0005) * System.Math.Max(sz, .0005) * Slim(sx) * Slim(sy) * Slim(sz); thinSkin += 2 * (sx * sy + sy * sz + sx * sz); }
                        else
                        {
                            Vec3d l = new(9, 9, 9), h = new(-9, -9, -9); for (int k = 0; k < 8; k++) { var p = Mat4d.MulWithVec4(m, new[] { (k & 1) * a, (k >> 1 & 1) * b, (k >> 2 & 1) * c, 1 }); l.Set(System.Math.Min(l.X, p[0]), System.Math.Min(l.Y, p[1]), System.Math.Min(l.Z, p[2])); h.Set(System.Math.Max(h.X, p[0]), System.Math.Max(h.Y, p[1]), System.Math.Max(h.Z, p[2])); }
                            var back = Mat4d.Invert(Mat4d.Create(), m); if (back == null) continue; parts.Add((back, new Vec3d(a, b, c), l, h, (float)(Slim(sx) * Slim(sy) * Slim(sz)))); lo.Set(System.Math.Min(lo.X, l.X), System.Math.Min(lo.Y, l.Y), System.Math.Min(lo.Z, l.Z)); hi.Set(System.Math.Max(hi.X, h.X), System.Math.Max(hi.Y, h.Y), System.Math.Max(hi.Z, h.Z));
                        }
                    }
                    Walk(e.Children, m);
                }
            }
            foreach (var s in models) Walk(s.Elements, Mat4d.Create()); if (parts.Count == 0) return thin > 0 ? new Size(thin, thinSkin) : null;
            double most = System.Math.Max(hi.X - lo.X, System.Math.Max(hi.Y - lo.Y, hi.Z - lo.Z)); int fine = most <= 1.6 ? 32 : most <= 3.2 ? 16 : 8; int nx = Cells(hi.X - lo.X), ny = Cells(hi.Y - lo.Y), nz = Cells(hi.Z - lo.Z); int Cells(double d) => (int)System.Math.Ceiling(d * fine) + 2; var grid = new float[nx * ny * nz];
            foreach (var (back, size, l, h, share) in parts)
                for (int y = At(l.Y, lo.Y); y <= At(h.Y, lo.Y); y++) for (int z = At(l.Z, lo.Z); z <= At(h.Z, lo.Z); z++) for (int x = At(l.X, lo.X); x <= At(h.X, lo.X); x++)
                {
                    int i = (y * nz + z) * nx + x; if (grid[i] >= share) continue; double wx = lo.X + (x - .5) / fine, wy = lo.Y + (y - .5) / fine, wz = lo.Z + (z - .5) / fine;
                    double px = back[0] * wx + back[4] * wy + back[8] * wz + back[12], py = back[1] * wx + back[5] * wy + back[9] * wz + back[13], pz = back[2] * wx + back[6] * wy + back[10] * wz + back[14];
                    if (px >= 0 && px <= size.X && py >= 0 && py <= size.Y && pz >= 0 && pz <= size.Z) grid[i] = share;
                }
            int At(double w, double from) => System.Math.Max(1, (int)System.Math.Floor((w - from) * fine) + 1);
            // How much is filled, and how big it looks from the three sides: twice that is its outside, however hollow it is within.
            double full = 0; int seen = 0; for (int i = 0; i < grid.Length; i++) full += grid[i];
            for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++) { bool any = false; for (int y = 0; y < ny && !any; y++) any = grid[(y * nz + z) * nx + x] > 0; if (any) seen++; }
            for (int y = 0; y < ny; y++) for (int x = 0; x < nx; x++) { bool any = false; for (int z = 0; z < nz && !any; z++) any = grid[(y * nz + z) * nx + x] > 0; if (any) seen++; }
            for (int y = 0; y < ny; y++) for (int z = 0; z < nz; z++) { bool any = false; for (int x = 0; x < nx && !any; x++) any = grid[(y * nz + z) * nx + x] > 0; if (any) seen++; }
            return new Size(full / (fine * fine * fine) + thin, 2.0 * seen / (fine * fine) + thinSkin / 2);
        }
    }
}

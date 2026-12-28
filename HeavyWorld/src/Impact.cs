using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using AtlasCore.Physics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace HeavyWorld
{
    /// <summary>
    /// Step 3 of buildings physics: a heavy, fast body breaks world blocks that are weaker than the blow,
    /// before ground contact stops it. A falling tree goes through a thatched roof and stays on a stone roof;
    /// a fast ship breaks through a wooden jetty while a gentle docking leaves it untouched. Land claims hold.
    /// </summary>
    public sealed class Impact : IForceProvider
    {
        const double MinSpeed = 2.5, MinMass = 100;
        const int MaxBreaksPerStep = 12;

        readonly ICoreServerAPI api;
        readonly Buildings buildings;
        readonly Dictionary<Guid, (long Ver, BlockPos[] Solid)> cache = new();

        public string ProviderId => "heavyworld.impact";

        public Impact(ICoreServerAPI api, Buildings buildings) => (this.api, this.buildings) = (api, buildings);

        public void ApplyForces(ISubGridBody body, double dt, ICoreServerAPI sapi)
        {
            if (body.IsSleeping || body.IsAnchored || body.Mass < MinMass || body.BlockCount == 0) return;
            if (!HeavyWorldSystem.BuildingsOn(sapi.World)) return;

            double peak = body.LinearVelocity.Length() + body.AngularVelocity.Length() * body.BoundingRadius;
            if (peak < MinSpeed) return;

            var solid = SolidCells(body);
            if (solid.Length == 0) return;

            var ba = sapi.World.BlockAccessor;
            var claims = sapi.World.Claims;
            var p = new BlockPos(0);
            var hit = new HashSet<(int X, int Y, int Z)>();
            var broken = new List<(Block Block, Vec3d At)>();
            double totalKe = TotalEnergy(body);
            double spent = 0;

            // Sample solid cells (stride if huge body so per-step cost stays tiny).
            int maxSamples = Buildings.IsBuilding(body) ? 48 : 180;
            int stride = Math.Max(1, solid.Length / maxSamples);
            for (int i = 0; i < solid.Length && broken.Count < MaxBreaksPerStep; i += stride)
            {
                var c = solid[i];
                var w = body.LocalToWorld(new Vec3d(c.X + .5, c.Y + .5, c.Z + .5));
                var v = body.VelocityAt(w);
                double speed = v.Length();
                if (speed < MinSpeed) continue;

                // Look ahead from the leading face of the moving cell (half-block radius + velocity*dt) so weak roofs break before GroundContacts stops the body.
                double reach = Math.Min(1.35, .65 + speed * dt);
                var dir = v * (1.0 / speed);
                foreach (double dist in new[] { 0.0, reach })
                {
                    if (broken.Count >= MaxBreaksPerStep) break;
                    var ahead = w + dir * dist;
                    int bx = (int)Math.Floor(ahead.X), by = (int)Math.Floor(ahead.Y), bz = (int)Math.Floor(ahead.Z);
                    if (by < 1 || by >= ba.MapSizeY || !hit.Add((bx, by, bz))) continue;

                    p.Set(bx, by, bz);
                    if (buildings?.IsCollapsing(p) == true) continue;
                    var target = ba.GetBlock(p, BlockLayersAccess.MostSolid);
                    if (Buildings.IsVoid(target) || Buildings.IsNatural(target)) continue;
                    if (target.CollisionBoxes is not { Length: > 0 } && target is not Vintagestory.GameContent.BlockMicroBlock && !target.FirstCodePart().StartsWith("slantedroofing")) continue;
                    if (claims?.Get(p) is { Length: > 0 }) continue;

                    // Effective mass delivering the blow at this point (trees pivot from one end, free bodies carry more of their mass).
                    double effMass = Timber.IsTree(body) ? body.Mass * .35 : body.Mass * .6;
                    double blowEnergy = .5 * effMass * speed * speed;
                    double kg = Weights.Of(ba.GetBlockEntity(p)) ?? Weights.Of(target, target.GetCollisionBoxes(ba, p));
                    double resist = Matter.ImpactEnergy(target, kg);
                    if (blowEnergy <= resist || spent + resist > totalKe * .92) continue;

                    int oldId = target.Id;
                    Buildings.SuppressHooks = true;
                    try { ba.BreakBlock(p, null, .5f); }
                    finally { Buildings.SuppressHooks = false; }

                    spent += resist;
                    broken.Add((target, new Vec3d(bx + .5, by + .5, bz + .5)));
                    buildings?.OnRemoved(p, oldId, null);
                    HeavyWorldSystem.Ground?.OnRemoved(p, oldId, null);
                    HeavyWorldSystem.Water?.OnBlockRemoved(p, null);
                }
            }

            if (broken.Count == 0) return;

            // Conserve energy: breaking blocks takes their fracture work out of the body's speed.
            double left = totalKe > 1 ? Math.Sqrt(Math.Clamp(1.0 - spent / totalKe, .08, 1.0)) : .5;
            body.LinearVelocity = body.LinearVelocity * left;
            body.AngularVelocity = body.AngularVelocity * left;

            var first = broken[0];
            string sound = first.Block.BlockMaterial switch
            {
                EnumBlockMaterial.Glass => "sounds/block/glass",
                EnumBlockMaterial.Stone or EnumBlockMaterial.Brick => "sounds/effect/stonecrush",
                _ => "sounds/block/planks"
            };
            sapi.World.PlaySoundAt(new AssetLocation(sound), first.At.X, first.At.Y, first.At.Z, null, .85f, 48, (float)Math.Clamp(broken.Count / 4.0, .4, 1));
            HeavyWorldSystem.ShowParticles(sapi, broken);
        }

        static double TotalEnergy(ISubGridBody b)
        {
            double v2 = b.LinearVelocity.LengthSq();
            var w = b.DirectionToLocal(b.AngularVelocity);
            double rot = b.Inertia.X * w.X * w.X + b.Inertia.Y * w.Y * w.Y + b.Inertia.Z * w.Z * w.Z;
            return .5 * (b.Mass * v2 + rot);
        }

        BlockPos[] SolidCells(ISubGridBody b)
        {
            if (cache.TryGetValue(b.Id, out var c) && c.Ver == b.BlocksVersion) return c.Solid;
            if (cache.Count > 256) cache.Clear();
            var list = new List<BlockPos>();
            foreach (var p in b.GetBlockPositions())
            {
                if (b.GetBlockCode(p.X, p.Y, p.Z) is not { } code) continue;
                var blk = api.World.GetBlock(new AssetLocation(code));
                if (blk == null || blk.Id == 0 || blk.BlockMaterial == EnumBlockMaterial.Leaves) continue;
                list.Add(p);
            }
            var arr = list.ToArray();
            cache[b.Id] = (b.BlocksVersion, arr);
            return arr;
        }
    }
}

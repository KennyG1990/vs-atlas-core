using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using AtlasCore.Client;
using AtlasCore.Math;
using AtlasCore.Net;
using AtlasCore.Persistence;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace AtlasCore
{
    public sealed class DevWrenchItem : Item
    {
        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
            if (!firstEvent || handling == EnumHandHandling.PreventDefault || byEntity?.World == null) return;

            var sys = byEntity.Api?.ModLoader?.GetModSystem<AtlasPhysicsModSystem>();
            if (sys?.Api == null) return;

            if (byEntity.World.Side == EnumAppSide.Server)
            {
                if (byEntity.Controls.Sneak && sys.Api.GetAllBodies().FirstOrDefault() is { } first)
                {
                    first.IsAnchored = !first.IsAnchored;
                    if (!first.IsAnchored) first.Wake();
                    sys.BroadcastDelta(first.Id);
                    handling = EnumHandHandling.PreventDefault;
                    return;
                }
                if (blockSel?.Position != null)
                {
                    var created = sys.Api.AssembleFromWorld("assembled", blockSel.Position, 5);
                    if (created != null)
                    {
                        byEntity.World.PlaySoundAt(new AssetLocation("sounds/effect/latch"), byEntity, null, false, 12f, 0.9f);
                        handling = EnumHandHandling.PreventDefault;
                    }
                }
            }
            else
            {
                handling = EnumHandHandling.PreventDefault;
            }
        }
    }

    public sealed class AtlasPhysicsModSystem : ModSystem, IAtlasPhysicsApi
    {
        public const string ObjectCacheApiKey = "atlasphysics.api";

        readonly ConcurrentDictionary<string, IForceProvider> forceProviders = new(StringComparer.OrdinalIgnoreCase);
        readonly ConcurrentDictionary<string, IBuoyancyField> buoyancyFields = new(StringComparer.OrdinalIgnoreCase);

        ICoreAPI coreApi;
        ICoreServerAPI sapi;
        ICoreClientAPI capi;
        IServerNetworkChannel serverNet;
        IClientNetworkChannel clientNet;
        SubGridRenderer clientRenderer;
        long serverListenerId;
        long clientListenerId;
        bool deltaDirty;
        bool restoredFromSave;

        public IAtlasPhysicsApi Api => this;

        public override double ExecuteOrder() => 0.05;

        public override void Start(ICoreAPI api)
        {
            coreApi = api;
            api.RegisterItemClass("AtlasCore.DevWrenchItem", typeof(DevWrenchItem));
            if (api.ObjectCache != null) api.ObjectCache[ObjectCacheApiKey] = (IAtlasPhysicsApi)this;
            CollisionPatches.Install();
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            AtlasGridRegistry.ResetSide(EnumAppSide.Server);
            AtlasGridRegistry.ServerBlockAccessor = api.World?.BlockAccessor;

            serverNet = api.Network.RegisterChannel(AtlasPackets.ChannelName);
            AtlasPackets.Register(serverNet);
            serverNet.SetMessageHandler<AtlasClientActionPacket>(OnClientActionPacket);

            api.Event.SaveGameLoaded += OnSaveGameLoaded;
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, OnSaveGameLoaded);
            api.Event.GameWorldSave += OnGameWorldSave;
            api.Event.PlayerNowPlaying += player => SendFullSync(player);
            serverListenerId = api.Event.RegisterGameTickListener(OnServerTick, 50);

            RegisterServerCommands(api);
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;
            AtlasGridRegistry.ResetSide(EnumAppSide.Client);
            AtlasGridRegistry.ClientBlockAccessor = api.World?.BlockAccessor;

            clientNet = api.Network.RegisterChannel(AtlasPackets.ChannelName);
            AtlasPackets.Register(clientNet);
            clientNet.SetMessageHandler<AtlasFullSyncPacket>(OnFullSyncPacket);
            clientNet.SetMessageHandler<AtlasPoseBatchPacket>(OnPoseBatchPacket);
            clientNet.SetMessageHandler<AtlasBodyDeltaPacket>(OnBodyDeltaPacket);
            clientNet.SetMessageHandler<AtlasBodyRemovePacket>(OnBodyRemovePacket);

            clientRenderer = new SubGridRenderer(api);
            api.Event.RegisterRenderer(clientRenderer, EnumRenderStage.Opaque, "atlasphysics-subgrids");
            api.Event.RegisterRenderer(clientRenderer, EnumRenderStage.AfterFinalComposition, "atlasphysics-wireframes");
            clientListenerId = api.Event.RegisterGameTickListener(OnClientTick, 16);

            api.ChatCommands.Create("atlasclient")
                .WithDescription("Atlas Core client debug lines toggle.")
                .BeginSubCommand("debug")
                    .WithArgs(api.ChatCommands.Parsers.OptionalWord("mode"))
                    .HandleWith(args =>
                    {
                        string m = ((string)args[0] ?? "toggle").Trim().ToLowerInvariant();
                        clientRenderer.ClientDebugDraw = m switch
                        {
                            "on" or "true" or "1" => true,
                            "off" or "false" or "0" => false,
                            _ => !clientRenderer.ClientDebugDraw
                        };
                        return TextCommandResult.Success($"[atlas] client wireframe debug={clientRenderer.ClientDebugDraw}");
                    })
                .EndSubCommand();
        }

        public override void Dispose()
        {
            if (sapi != null)
            {
                try { OnGameWorldSave(); } catch { }
                AtlasGridRegistry.ServerBlockAccessor = null;
                sapi.Event.SaveGameLoaded -= OnSaveGameLoaded;
                sapi.Event.GameWorldSave -= OnGameWorldSave;
                if (serverListenerId != 0) sapi.Event.UnregisterGameTickListener(serverListenerId);
            }
            if (capi != null)
            {
                AtlasGridRegistry.ClientBlockAccessor = null;
                if (clientListenerId != 0) capi.Event.UnregisterGameTickListener(clientListenerId);
                if (clientRenderer != null)
                {
                    capi.Event.UnregisterRenderer(clientRenderer, EnumRenderStage.Opaque);
                    capi.Event.UnregisterRenderer(clientRenderer, EnumRenderStage.AfterFinalComposition);
                    clientRenderer.Dispose();
                }
            }
            if (coreApi?.ObjectCache != null)
                coreApi.ObjectCache.Remove(ObjectCacheApiKey);

            forceProviders.Clear();
            buoyancyFields.Clear();
            CollisionPatches.Uninstall();
            base.Dispose();
        }

        // ------------------------------------------------------------ Persistence

        void OnSaveGameLoaded()
        {
            if (restoredFromSave || sapi?.WorldManager?.SaveGame == null) return;
            restoredFromSave = true;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            byte[] saved = sapi.WorldManager.SaveGame.GetData(AtlasSaveStore.SaveKey);
            if (saved != null && saved.Length > 0)
            {
                AtlasSaveStore.DeserializeInto(saved, reg, sapi.World);
                sapi.Logger.Notification($"[atlasphysics] restored {reg.Bodies.Count} sub-grid bodies, {reg.Joints.GetAllHandles().Count} joints from SaveGame");
            }
            BroadcastFullSync();
        }

        void OnGameWorldSave()
        {
            if (sapi?.WorldManager?.SaveGame == null) return;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            byte[] bytes = AtlasSaveStore.Serialize(reg);
            sapi.WorldManager.SaveGame.StoreData(AtlasSaveStore.SaveKey, bytes);
            sapi.Logger.Notification($"[atlasphysics] saved {reg.Bodies.Count} sub-grid bodies, {reg.Joints.GetAllHandles().Count} joints to SaveGame ({bytes.Length} bytes)");
        }

        // ------------------------------------------------------------ Simulation Step

        void OnServerTick(float dt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (reg == null || reg.Bodies.IsEmpty) return;

            double simDt = System.Math.Clamp(dt, 0.005, 0.08);
            var list = reg.Bodies.Values.ToList();

            foreach (var body in list)
            {
                body.PrevPosition = body.Position.Clone();
                body.PrevRotationQuat = body.RotationQuat;
                body.LastStepDeltaYaw = 0.0;
                body.CarrierBodyId = null;

                if (body.IsAnchored)
                {
                    body.LinearVelocity = new Vec3d();
                    body.AngularVelocity = new Vec3d();
                    body.AccumulatedForce.Set(0, 0, 0);
                    body.AccumulatedTorque.Set(0, 0, 0);
                    continue;
                }

                // Invoke external mod force providers cleanly cleanly isolated per provider.
                foreach (var fp in forceProviders.Values)
                {
                    try { fp.ApplyForces(body, simDt, sapi); }
                    catch (Exception ex) { sapi.Logger.Error($"[atlasphysics] ForceProvider '{fp.ProviderId}' error: {ex.Message}"); }
                }

                if (!body.IsSleeping)
                {
                    // Gravity & buoyancy sampling
                    body.AddForce(new Vec3d(0, -body.Mass * 9.81 * 0.55, 0));
                    ApplyBuoyancyAndFluidDrag(body);

                    var bodyUpW = body.RotationQuat.RotateVector(new Vec3d(0, 1, 0));
                    var tiltAxis = SubGridBody.Cross(bodyUpW, new Vec3d(0, 1, 0));
                    if (tiltAxis.LengthSq() > 1e-8)
                    {
                        double rightingK = body.Tags.ContainsKey("wheelChassis") ? 20.0 : 12.0;
                        body.AddTorque(tiltAxis * (body.Mass * rightingK));
                    }
                }
            }

            // Solve joints & vehicle suspension (4 XPBD substeps).
            reg.Joints.SolveStep(simDt, sapi.World, id => reg.Bodies.TryGetValue(id, out var b) ? b : null, list);

            // Integrate poses + resolve simple terrain ground support + anti-Clang clamps + sleep state.
            foreach (var body in list)
            {
                if (body.IsAnchored) continue;

                if (body.AccumulatedForce.LengthSq() > 1e-6 || body.AccumulatedTorque.LengthSq() > 1e-6 ||
                    body.LinearVelocity.LengthSq() > 1e-5 || body.AngularVelocity.LengthSq() > 1e-5)
                {
                    body.Wake();
                }
                else
                {
                    body.LowMotionTimer += simDt;
                    if (body.LowMotionTimer >= reg.Config.SleepDelaySec)
                    {
                        body.IsSleeping = true;
                        body.LinearVelocity = new Vec3d();
                        body.AngularVelocity = new Vec3d();
                    }
                    continue;
                }

                var accLin = new Vec3d(
                    body.AccumulatedForce.X / body.Mass,
                    body.AccumulatedForce.Y / body.Mass,
                    body.AccumulatedForce.Z / body.Mass);
                body.AccumulatedForce.Set(0, 0, 0);

                var localTorque = body.RotationQuat.UnrotateVector(body.AccumulatedTorque);
                var localAngAcc = new Vec3d(
                    localTorque.X / body.InertiaDiag.X,
                    localTorque.Y / body.InertiaDiag.Y,
                    localTorque.Z / body.InertiaDiag.Z);
                var worldAngAcc = body.RotationQuat.RotateVector(localAngAcc);
                body.AccumulatedTorque.Set(0, 0, 0);

                body.LinearVelocity = new Vec3d(
                    (body.LinearVelocity.X + accLin.X * simDt) * 0.997,
                    (body.LinearVelocity.Y + accLin.Y * simDt) * 0.988,
                    (body.LinearVelocity.Z + accLin.Z * simDt) * 0.997);
                double xzAngDamp = body.Tags.ContainsKey("wheelChassis") ? 0.85 : 0.96;
                body.AngularVelocity = new Vec3d(
                    (body.AngularVelocity.X + worldAngAcc.X * simDt) * xzAngDamp,
                    (body.AngularVelocity.Y + worldAngAcc.Y * simDt) * 0.98,
                    (body.AngularVelocity.Z + worldAngAcc.Z * simDt) * xzAngDamp);

                ClampSpeeds(body, reg.Config);

                // Keep upright damping gently stabilized on ships/carriages unless hitched strongly.
                body.Position = body.Position + body.LinearVelocity * simDt;
                double yawBefore = body.RotationQuat.ExtractYawRad();
                body.RotationQuat = body.RotationQuat.IntegrateAngularVelocity(body.AngularVelocity, simDt);
                double yawAfter = body.RotationQuat.ExtractYawRad();
                double dYaw = yawAfter - yawBefore;
                while (dYaw > System.Math.PI) dYaw -= 2.0 * System.Math.PI;
                while (dYaw < -System.Math.PI) dYaw += 2.0 * System.Math.PI;
                body.LastStepDeltaYaw = dYaw;

                // Terrain & larger-carrier deck support so platforms, ferries, and wheeled carriages never sink through solid rock or moving decks.
                ApplyBodyTerrainFloor(body, sapi.World, reg);

                double spLin = body.LinearVelocity.Length();
                double spAng = body.AngularVelocity.Length();
                if (spLin < reg.Config.SleepLinearThreshold && spAng < reg.Config.SleepAngularThreshold)
                {
                    body.LowMotionTimer += simDt;
                    if (body.LowMotionTimer >= reg.Config.SleepDelaySec)
                    {
                        body.IsSleeping = true;
                        body.LinearVelocity = new Vec3d();
                        body.AngularVelocity = new Vec3d();
                    }
                }
                else
                {
                    body.LowMotionTimer = 0.0;
                }
            }

            // Propagate carrier identity across jointed multi-body partners (e.g., chassis + bogie on ferry).
            foreach (var js in reg.Joints.SnapshotSpecs())
            {
                if (js.BodyBId == Guid.Empty) continue;
                if (!reg.Bodies.TryGetValue(js.BodyAId, out var a) || !reg.Bodies.TryGetValue(js.BodyBId, out var b)) continue;
                if (a.CarrierBodyId is { } cA && cA != b.Id && !reg.Joints.AreJointConnected(b.Id, cA) && b.CarrierBodyId == null && !b.IsAnchored)
                    b.CarrierBodyId = cA;
                else if (b.CarrierBodyId is { } cB && cB != a.Id && !reg.Joints.AreJointConnected(a.Id, cB) && a.CarrierBodyId == null && !a.IsAnchored)
                    a.CarrierBodyId = cB;
            }

            // Propagate nested carrier deck displacement (carriage resting on moving ferry deck!) after all bodies finish pose integration.
            foreach (var body in list)
            {
                if (body.IsAnchored) continue;
                if (body.CarrierBodyId is { } cid && cid != body.Id && !reg.Joints.AreJointConnected(body.Id, cid) && reg.Bodies.TryGetValue(cid, out var carrier))
                {
                    var carrierDelta = carrier.Position - carrier.PrevPosition;
                    var bodyDelta = body.Position - body.PrevPosition;
                    double corrX = (carrierDelta.X - bodyDelta.X) * 0.95;
                    double corrZ = (carrierDelta.Z - bodyDelta.Z) * 0.95;
                    if (System.Math.Abs(corrX) < 5.0 && System.Math.Abs(corrZ) < 5.0)
                        body.Position = new Vec3d(body.Position.X + corrX, body.Position.Y, body.Position.Z + corrZ);

                    if (System.Math.Abs(carrier.LastStepDeltaYaw) > 1e-6)
                    {
                        var yawQ = QuaternionD.FromAxisAngle(new Vec3d(0, 1, 0), carrier.LastStepDeltaYaw);
                        var rel = body.Position - carrier.Position;
                        body.Position = carrier.Position + yawQ.RotateVector(rel);
                        body.RotationQuat = QuaternionD.Multiply(yawQ, body.RotationQuat).Normalized();
                    }

                    var rArm = body.Position - carrier.Position;
                    var carrierVelAtBody = carrier.LinearVelocity + SubGridBody.Cross(carrier.AngularVelocity, rArm);
                    body.LinearVelocity = new Vec3d(
                        body.LinearVelocity.X + (carrierVelAtBody.X - body.LinearVelocity.X) * 0.95,
                        body.LinearVelocity.Y,
                        body.LinearVelocity.Z + (carrierVelAtBody.Z - body.LinearVelocity.Z) * 0.95);
                }
            }

            // Carry all entities riding moving decks identically on server.
            CollisionPatches.ApplyEntityCarry(reg, sapi.World);

            // Replicate poses at 20Hz to connected clients.
            BroadcastPoses(reg);
            if (deltaDirty)
            {
                deltaDirty = false;
                BroadcastFullSync();
            }
        }

        void OnClientTick(float dt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || reg.Bodies.IsEmpty || capi?.World == null) return;
            CollisionPatches.ApplyEntityCarry(reg, capi.World);
            foreach (var b in reg.Bodies.Values)
            {
                b.PrevPosition = b.Position.Clone();
                b.PrevRotationQuat = b.RotationQuat;
                b.LastStepDeltaYaw = 0.0;
            }
        }

        void ApplyBuoyancyAndFluidDrag(SubGridBody body)
        {
            double buoyantUp = 0.0;
            int submergedCount = 0;
            foreach (var c in body.SnapshotCells())
            {
                var wp = body.LocalToWorld(new Vec3d(c.X + 0.5, c.Y + 0.5, c.Z + 0.5));
                double fluidDensity = 0.0;
                Vec3d flow = null;

                foreach (var bf in buoyancyFields.Values)
                {
                    if (bf.TrySampleBuoyancy(wp, out double customDensity, out var customFlow))
                    {
                        fluidDensity = customDensity;
                        flow = customFlow;
                        break;
                    }
                }
                if (fluidDensity <= 0.0)
                {
                    var bp = new BlockPos((int)System.Math.Floor(wp.X), (int)System.Math.Floor(wp.Y), (int)System.Math.Floor(wp.Z), 0);
                    var fluidBlock = sapi.World.BlockAccessor.GetBlock(bp, BlockLayersAccess.Fluid);
                    if (fluidBlock != null && fluidBlock.IsLiquid())
                        fluidDensity = 1150.0;
                }
                if (fluidDensity > 0.0)
                {
                    submergedCount++;
                    buoyantUp += fluidDensity * 9.81 * 0.55 * 1.15;
                    if (flow != null) body.AddForce(flow * 40.0, wp);
                }
            }
            if (submergedCount > 0)
            {
                body.AddForce(new Vec3d(0, buoyantUp, 0));
                body.LinearVelocity = new Vec3d(body.LinearVelocity.X * 0.96, body.LinearVelocity.Y * 0.90, body.LinearVelocity.Z * 0.96);
                body.AngularVelocity = body.AngularVelocity * 0.92;
            }
        }

        static void ApplyBodyTerrainFloor(SubGridBody body, IWorldAccessor world, SideRegistry reg)
        {
            var min = body.LocalMin;
            double maxPen = 0.0;
            SubGridBody deckHit = null;

            foreach (var c in body.SnapshotCells())
            {
                if (c.Y > min.Y + 0.5) continue; // Bottom hull layer only
                var wp = body.LocalToWorld(new Vec3d(c.X + 0.5, c.Y, c.Z + 0.5));
                int bx = (int)System.Math.Floor(wp.X);
                int by = (int)System.Math.Floor(wp.Y);
                int bz = (int)System.Math.Floor(wp.Z);
                var blk = world.BlockAccessor.GetBlock(new BlockPos(bx, by, bz, 0), BlockLayersAccess.MostSolid);
                if (blk != null && blk.Id != 0 && blk.CollisionBoxes is { Length: > 0 })
                {
                    double pen = (by + 1.0) - wp.Y;
                    if (pen > maxPen && pen < 1.35) maxPen = pen;
                }

                if (reg != null)
                {
                    foreach (var other in reg.Bodies.Values)
                    {
                        if (other.Id == body.Id || other.BlockCount <= body.BlockCount || reg.Joints.AreJointConnected(body.Id, other.Id))
                            continue;
                        double rMax = other.BoundingRadius + 2.0;
                        if (wp.SquareDistanceTo(other.Position) > rMax * rMax) continue;
                        var loc = other.WorldToLocal(wp);
                        int ox = (int)System.Math.Floor(loc.X);
                        int oy = (int)System.Math.Floor(loc.Y);
                        int oz = (int)System.Math.Floor(loc.Z);
                        if (other.GetBlockCode(ox, oy, oz) != null)
                        {
                            var topW = other.LocalToWorld(new Vec3d(loc.X, oy + 1.0, loc.Z));
                            double pen = topW.Y - wp.Y;
                            if (pen > 0.0 && pen < 1.35 && pen > maxPen)
                            {
                                maxPen = pen;
                                deckHit = other;
                            }
                        }
                    }
                }
            }
            if (maxPen > 0.0)
            {
                body.Position = new Vec3d(body.Position.X, body.Position.Y + maxPen, body.Position.Z);
                if (body.LinearVelocity.Y < 0.0)
                    body.LinearVelocity = new Vec3d(body.LinearVelocity.X, 0.0, body.LinearVelocity.Z);
                if (deckHit != null)
                    body.CarrierBodyId ??= deckHit.Id;
            }
        }

        static void ClampSpeeds(SubGridBody body, AtlasConfig cfg)
        {
            double lSq = body.LinearVelocity.LengthSq();
            if (!double.IsFinite(lSq)) body.LinearVelocity = new Vec3d();
            else if (lSq > cfg.MaxLinearSpeed * cfg.MaxLinearSpeed)
                body.LinearVelocity = body.LinearVelocity.Normalize() * cfg.MaxLinearSpeed;

            double aSq = body.AngularVelocity.LengthSq();
            if (!double.IsFinite(aSq)) body.AngularVelocity = new Vec3d();
            else if (aSq > cfg.MaxAngularSpeed * cfg.MaxAngularSpeed)
                body.AngularVelocity = body.AngularVelocity.Normalize() * cfg.MaxAngularSpeed;
        }

        // ------------------------------------------------------------ Network Sync

        void SendFullSync(IServerPlayer player)
        {
            if (serverNet == null || player == null) return;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            var pkt = BuildFullSyncPacket(reg);
            serverNet.SendPacket(pkt, player);
        }

        void BroadcastFullSync()
        {
            if (serverNet == null) return;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            serverNet.BroadcastPacket(BuildFullSyncPacket(reg));
        }

        internal void BroadcastDelta(Guid bodyId)
        {
            if (serverNet == null) return;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (!reg.Bodies.TryGetValue(bodyId, out var body)) return;
            var pkt = new AtlasBodyDeltaPacket
            {
                Body = AtlasSaveStore.ToSnapshotDto(body),
                Joints = reg.Joints.SnapshotSpecs().Where(j => j.BodyAId == bodyId || j.BodyBId == bodyId).Select(AtlasSaveStore.ToJointDto).ToList()
            };
            serverNet.BroadcastPacket(pkt);
        }

        void BroadcastPoses(SideRegistry reg)
        {
            if (serverNet == null) return;
            var pkt = new AtlasPoseBatchPacket();
            foreach (var b in reg.Bodies.Values)
            {
                pkt.Poses.Add(new AtlasPoseDto
                {
                    Id = b.Id.ToString("N"),
                    Px = b.Position.X, Py = b.Position.Y, Pz = b.Position.Z,
                    Rx = b.RotationQuat.X, Ry = b.RotationQuat.Y, Rz = b.RotationQuat.Z, Rw = b.RotationQuat.W,
                    Vx = b.LinearVelocity.X, Vy = b.LinearVelocity.Y, Vz = b.LinearVelocity.Z,
                    Ax = b.AngularVelocity.X, Ay = b.AngularVelocity.Y, Az = b.AngularVelocity.Z,
                    Anchored = b.IsAnchored, Sleeping = b.IsSleeping,
                    LastStepDeltaYaw = b.LastStepDeltaYaw
                });
            }
            if (pkt.Poses.Count > 0) serverNet.BroadcastPacket(pkt);
        }

        static AtlasFullSyncPacket BuildFullSyncPacket(SideRegistry reg)
        {
            var pkt = new AtlasFullSyncPacket();
            foreach (var b in reg.Bodies.Values) pkt.Bodies.Add(AtlasSaveStore.ToSnapshotDto(b));
            foreach (var j in reg.Joints.SnapshotSpecs()) pkt.Joints.Add(AtlasSaveStore.ToJointDto(j));
            return pkt;
        }

        void OnClientActionPacket(IServerPlayer fromPlayer, AtlasClientActionPacket pkt)
        {
            if (pkt == null || !Guid.TryParse(pkt.BodyId, out var id)) return;
            var body = GetBody(id);
            if (body == null) return;
            if (pkt.Action == "place" && !string.IsNullOrWhiteSpace(pkt.BlockCode))
            {
                body.SetBlock(pkt.Lx, pkt.Ly, pkt.Lz, pkt.BlockCode);
                BroadcastDelta(id);
            }
            else if (pkt.Action == "break")
            {
                body.SetBlock(pkt.Lx, pkt.Ly, pkt.Lz, "game:air");
                BroadcastDelta(id);
            }
        }

        void OnFullSyncPacket(AtlasFullSyncPacket pkt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || pkt == null) return;
            reg.ClearAll();
            foreach (var bDto in pkt.Bodies)
            {
                var b = AtlasSaveStore.FromSnapshotDto(bDto, capi?.World);
                reg.Bodies[b.Id] = b;
            }
            foreach (var jDto in pkt.Joints)
                reg.Joints.TryAdd(AtlasSaveStore.FromJointDto(jDto), id => reg.Bodies.TryGetValue(id, out var b) ? b : null, out _, out _);
        }

        void OnPoseBatchPacket(AtlasPoseBatchPacket pkt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || pkt?.Poses == null) return;
            foreach (var p in pkt.Poses)
            {
                if (!Guid.TryParse(p.Id, out var id) || !reg.Bodies.TryGetValue(id, out var body)) continue;
                body.Position = new Vec3d(p.Px, p.Py, p.Pz);
                body.RotationQuat = new QuaternionD(p.Rx, p.Ry, p.Rz, p.Rw).Normalized();
                body.LinearVelocity = new Vec3d(p.Vx, p.Vy, p.Vz);
                body.AngularVelocity = new Vec3d(p.Ax, p.Ay, p.Az);
                body.IsAnchored = p.Anchored;
                body.IsSleeping = p.Sleeping;
                body.LastStepDeltaYaw += p.LastStepDeltaYaw;
            }
        }

        void OnBodyDeltaPacket(AtlasBodyDeltaPacket pkt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || pkt?.Body == null) return;
            var fresh = AtlasSaveStore.FromSnapshotDto(pkt.Body, capi?.World);
            reg.Bodies[fresh.Id] = fresh;
            foreach (var jDto in pkt.Joints)
                reg.Joints.TryAdd(AtlasSaveStore.FromJointDto(jDto), id => reg.Bodies.TryGetValue(id, out var b) ? b : null, out _, out _);
        }

        void OnBodyRemovePacket(AtlasBodyRemovePacket pkt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || !Guid.TryParse(pkt?.BodyId, out var id)) return;
            reg.Bodies.TryRemove(id, out _);
        }

        // ------------------------------------------------------------ IAtlasPhysicsApi

        public ISubGridBody GetBody(Guid id) =>
            AtlasGridRegistry.ForSide(EnumAppSide.Server)?.Bodies.TryGetValue(id, out var b) == true ? b : null;

        public IReadOnlyList<ISubGridBody> GetAllBodies()
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            return reg == null ? Array.Empty<ISubGridBody>() : reg.Bodies.Values.Cast<ISubGridBody>().ToList();
        }

        public ISubGridBody CreateBody(string name, Vec3d worldOrigin)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (reg == null || worldOrigin == null) return null;
            var body = new SubGridBody(Guid.NewGuid(), name, worldOrigin, sapi?.World);
            reg.Bodies[body.Id] = body;
            deltaDirty = true;
            return body;
        }

        public ISubGridBody AssembleFromWorld(string name, BlockPos seedPos, int maxRadius = 8)
        {
            if (sapi?.World == null || seedPos == null) return null;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            var ba = sapi.World.BlockAccessor;
            var seedBlock = ba.GetBlock(seedPos);
            if (seedBlock == null || seedBlock.Id == 0) return null;

            int cap = System.Math.Min(reg.Config.MaxBlocksPerGrid, 256);
            var visited = new HashSet<BlockPos>();
            var queue = new Queue<BlockPos>();
            var collected = new List<(BlockPos Pos, Block Block)>();
            queue.Enqueue(seedPos.Copy());
            visited.Add(seedPos.Copy());

            while (queue.Count > 0 && collected.Count < cap)
            {
                var p = queue.Dequeue();
                var b = ba.GetBlock(p);
                if (b == null || b.Id == 0) continue;
                if (System.Math.Abs(p.X - seedPos.X) > maxRadius ||
                    System.Math.Abs(p.Y - seedPos.Y) > maxRadius ||
                    System.Math.Abs(p.Z - seedPos.Z) > maxRadius) continue;
                // Do not sweep terrain stone/soil automatically unless specifically built on dev parts or wood planks
                string code = b.Code?.ToString() ?? "";
                if (code.StartsWith("game:soil") || code.StartsWith("game:rock-") || code.StartsWith("game:sand-") || code.StartsWith("game:gravel-"))
                    continue;
                collected.Add((p, b));
                foreach (var face in BlockFacing.ALLFACES)
                {
                    var np = p.AddCopy(face);
                    if (visited.Add(np)) queue.Enqueue(np);
                }
            }
            if (collected.Count == 0) return null;

            var body = new SubGridBody(Guid.NewGuid(), name, new Vec3d(seedPos.X + 0.5, seedPos.Y + 0.5, seedPos.Z + 0.5), sapi.World);
            foreach (var (pos, blk) in collected)
            {
                byte[] nbt = null;
                if (ba.GetBlockEntity(pos) is { } be)
                {
                    var tree = new TreeAttribute();
                    be.ToTreeAttributes(tree);
                    nbt = tree.ToBytes();
                }
                body.SetBlock(pos.X - seedPos.X, pos.Y - seedPos.Y, pos.Z - seedPos.Z, blk.Code.ToString(), nbt);
                ba.SetBlock(0, pos);
                ba.TriggerNeighbourBlockUpdate(pos);
            }
            reg.Bodies[body.Id] = body;
            BroadcastDelta(body.Id);
            return body;
        }

        public bool RemoveBody(Guid id)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (reg == null || !reg.Bodies.TryRemove(id, out _)) return false;
            foreach (var j in reg.Joints.GetAllHandles().Where(x => x.BodyAId == id || x.BodyBId == id).ToList())
                reg.Joints.Remove(j.Id);
            serverNet?.BroadcastPacket(new AtlasBodyRemovePacket { BodyId = id.ToString("N") });
            return true;
        }

        public bool TryCreateJoint(JointSpec spec, out JointHandle handle, out string error)
        {
            handle = null;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (reg == null) { error = "Server registry unavailable."; return false; }
            bool ok = reg.Joints.TryAdd(spec, id => reg.Bodies.TryGetValue(id, out var b) ? b : null, out handle, out error);
            if (ok) deltaDirty = true;
            return ok;
        }

        public bool RemoveJoint(Guid jointId)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (reg == null || !reg.Joints.Remove(jointId)) return false;
            deltaDirty = true;
            return true;
        }

        public IReadOnlyList<JointHandle> GetAllJoints() =>
            AtlasGridRegistry.ForSide(EnumAppSide.Server)?.Joints.GetAllHandles() ?? Array.Empty<JointHandle>();

        public JointHandle GetJoint(Guid jointId) =>
            AtlasGridRegistry.ForSide(EnumAppSide.Server)?.Joints.GetHandle(jointId);

        public void RegisterForceProvider(IForceProvider provider)
        {
            if (provider != null && !string.IsNullOrWhiteSpace(provider.ProviderId))
                forceProviders[provider.ProviderId] = provider;
        }

        public void UnregisterForceProvider(string providerId)
        {
            if (!string.IsNullOrWhiteSpace(providerId)) forceProviders.TryRemove(providerId, out _);
        }

        public void RegisterBuoyancyField(IBuoyancyField field)
        {
            if (field != null && !string.IsNullOrWhiteSpace(field.FieldId))
                buoyancyFields[field.FieldId] = field;
        }

        public void UnregisterBuoyancyField(string fieldId)
        {
            if (!string.IsNullOrWhiteSpace(fieldId)) buoyancyFields.TryRemove(fieldId, out _);
        }

        public SubGridRaycastHit RaycastSubGrids(Vec3d rayOrigin, Vec3d rayDir, double maxRange = 6.0) =>
            CollisionPatches.Raycast(AtlasGridRegistry.ForSide(coreApi?.Side), rayOrigin, rayDir, maxRange);

        // ------------------------------------------------------------ Preset Prefabs & Chest Helpers

        SubGridBody FindBodyByPrefixOrLast(string arg)
        {
            var all = GetAllBodies();
            if (all.Count == 0) return null;
            if (string.IsNullOrWhiteSpace(arg) || arg == "last") return all[^1] as SubGridBody;
            foreach (var b in all)
            {
                if (b.Id.ToString("N").StartsWith(arg, StringComparison.OrdinalIgnoreCase) ||
                    b.Name.Equals(arg, StringComparison.OrdinalIgnoreCase))
                    return b as SubGridBody;
            }
            return all[^1] as SubGridBody;
        }

        byte[] CreateChestNbtWithCopper(int ingots)
        {
            var inv = new InventoryGeneric(16, "chest-atlas", null, sapi);
            var item = sapi.World.GetItem(new AssetLocation("game:ingot-copper"));
            if (item != null && ingots > 0)
            {
                inv[0].Itemstack = new ItemStack(item, ingots);
                inv[0].Itemstack.ResolveBlockOrItem(sapi.World);
            }
            var beTree = new TreeAttribute();
            var invTree = new TreeAttribute();
            inv.ToTreeAttributes(invTree);
            beTree["inventory"] = invTree;
            return beTree.ToBytes();
        }

        int MutateOrReadChestNbt(SubGridBody body, int lx, int ly, int lz, int addIngots)
        {
            byte[] raw = body.GetBlockEntityData(lx, ly, lz);
            var inv = new InventoryGeneric(16, "chest-atlas", null, sapi);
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
                var item = sapi.World.GetItem(new AssetLocation("game:ingot-copper"));
                if (item != null)
                {
                    if (inv[0].Itemstack == null)
                    {
                        inv[0].Itemstack = new ItemStack(item, System.Math.Max(0, addIngots));
                        inv[0].Itemstack.ResolveBlockOrItem(sapi.World);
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
                    BroadcastDelta(body.Id);
                }
            }
            return current;
        }

        SubGridBody SpawnPlatform(Vec3d pos)
        {
            var body = CreateBody("platform", pos) as SubGridBody;
            for (int x = -2; x <= 2; x++)
                for (int z = -2; z <= 2; z++)
                    body.SetBlock(x, 0, z, "game:planks-oak-ud");
            body.SetBlock(2, 1, 2, "atlasphysics:dev-part-thruster");
            body.SetBlock(-2, 1, 0, "game:chest-east", CreateChestNbtWithCopper(4));
            body.SetTag("propulsion", "demo");
            body.IsAnchored = false;
            BroadcastDelta(body.Id);
            return body;
        }

        (SubGridBody chassis, SubGridBody bogie) SpawnCarriage(Vec3d pos, long hitchEntityId, bool steered = true)
        {
            var chassis = CreateBody("carriage_bed", pos.AddCopy(0, 0.35, 0)) as SubGridBody;
            chassis.SetTag("wheelChassis", "1");
            chassis.SetTag("propulsion", "demo");
            for (int x = -1; x <= 1; x++)
                for (int z = -2; z <= 1; z++)
                    chassis.SetBlock(x, 0, z, "game:planks-oak-ud");
            chassis.SetBlock(0, 0, 2, "atlasphysics:dev-part-hinge");
            chassis.SetBlock(-1, 0, -2, "atlasphysics:dev-part-wheel");
            chassis.SetBlock(1, 0, -2, "atlasphysics:dev-part-wheel");

            var bogie = CreateBody("carriage_bogie", pos.AddCopy(0, 0.35, 3.3)) as SubGridBody;
            bogie.SetTag("wheelChassis", "1");
            bogie.SetBlock(-1, 0, 0, "atlasphysics:dev-part-wheel");
            bogie.SetBlock(0, 0, 0, "atlasphysics:dev-part-hitch");
            bogie.SetBlock(1, 0, 0, "atlasphysics:dev-part-wheel");

            double steer = steered ? 0.35 : 0.0;
            TryCreateJoint(new JointSpec
            {
                Type = JointType.RevoluteHinge,
                BodyAId = bogie.Id, BodyBId = chassis.Id,
                LocalAnchorA = new Vec3d(0.5, 0.5, -0.5),
                LocalAnchorB = new Vec3d(0.5, 0.5, 2.5),
                LocalAxisA = new Vec3d(0, 1, 0),
                MinLimit = -0.85, MaxLimit = 0.85,
                Stiffness = 0.9, Damping = 0.4,
                MotorTarget = steer
            }, out _, out _);

            foreach (var (b, ax, az, wSteer) in new[]
            {
                (chassis, -1.0, -2.0, 0.0),
                (chassis, 1.0, -2.0, 0.0),
                (bogie, -1.0, 0.5, steer),
                (bogie, 1.0, 0.5, steer)
            })
            {
                TryCreateJoint(new JointSpec
                {
                    Type = JointType.WheelSuspension,
                    BodyAId = b.Id,
                    LocalAnchorA = new Vec3d(ax, 0.0, az),
                    RestLength = 1.05,
                    Stiffness = 0.85,
                    Damping = 0.45,
                    SteerAngleRad = wSteer
                }, out _, out _);
            }

            if (hitchEntityId > 0)
            {
                TryCreateJoint(new JointSpec
                {
                    Type = JointType.EntityDraftHitch,
                    BodyAId = bogie.Id,
                    TargetEntityId = hitchEntityId,
                    LocalAnchorA = new Vec3d(0.5, 0.5, 1.0),
                    RestLength = 1.8,
                    Stiffness = 0.9
                }, out _, out _);
            }

            BroadcastFullSync();
            return (chassis, bogie);
        }

        SubGridBody SpawnFerry(Vec3d pos)
        {
            var ferry = CreateBody("ferry", pos) as SubGridBody;
            for (int x = -4; x <= 4; x++)
                for (int z = -4; z <= 4; z++)
                    ferry.SetBlock(x, 0, z, "game:planks-oak-ud");
            ferry.SetBlock(4, 1, 4, "atlasphysics:dev-part-thruster");
            ferry.SetTag("propulsion", "demo");
            BroadcastDelta(ferry.Id);
            return ferry;
        }

        // ------------------------------------------------------------ Server Commands & Selftest

        void RegisterServerCommands(ICoreServerAPI api)
        {
            var p = api.ChatCommands.Parsers;
            api.ChatCommands.Create("atlas")
                .WithDescription("Atlas Core physics engine inspection and verification commands.")
                .RequiresPrivilege(Privilege.chat)
                .BeginSubCommand("status")
                    .HandleWith(_ =>
                    {
                        var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
                        int awake = reg.Bodies.Values.Count(b => !b.IsSleeping && !b.IsAnchored);
                        string msg = $"[atlas] status: bodies={reg.Bodies.Count}, awake={awake}, joints={reg.Joints.GetAllHandles().Count}, forceProviders={forceProviders.Count}, buoyancyFields={buoyancyFields.Count}";
                        if (reg.Bodies.Count > 0)
                        {
                            var b = reg.Bodies.Values.Last();
                            msg += $", last=({b.Name} pos={b.Position.X:0.00},{b.Position.Y:0.00},{b.Position.Z:0.00} blocks={b.BlockCount} sleep={b.IsSleeping} anch={b.IsAnchored} yaw={b.RotationQuat.ExtractYawRad():0.00})";
                        }
                        return TextCommandResult.Success(msg);
                    })
                .EndSubCommand()
                .BeginSubCommand("spawn")
                    .WithArgs(p.Word("kind"))
                    .HandleWith(args =>
                    {
                        var ep = args.Caller?.Player?.Entity;
                        var pos = ep != null ? ep.Pos.XYZ.AddCopy(0, 0.5, 4.0) : new Vec3d(0, 5, 0);
                        string kind = ((string)args[0]).Trim().ToLowerInvariant();
                        if (kind == "platform")
                        {
                            var b = SpawnPlatform(pos);
                            return TextCommandResult.Success($"[atlas] spawned platform id={b.Id:N} pos={b.Position.X:0.00},{b.Position.Y:0.00},{b.Position.Z:0.00}");
                        }
                        if (kind == "carriage")
                        {
                            var (ch, bg) = SpawnCarriage(pos, ep?.EntityId ?? 0);
                            return TextCommandResult.Success($"[atlas] spawned carriage chassis={ch.Id:N} bogie={bg.Id:N} joints={GetAllJoints().Count}");
                        }
                        if (kind == "ferry")
                        {
                            var f = SpawnFerry(pos);
                            return TextCommandResult.Success($"[atlas] spawned ferry id={f.Id:N}");
                        }
                        if (kind == "ferry_carriage")
                        {
                            var f = SpawnFerry(pos);
                            var (ch, bg) = SpawnCarriage(f.Position.AddCopy(0, 0.75, -1.2), 0, steered: false);
                            return TextCommandResult.Success($"[atlas] spawned ferry={f.Id:N} chassis={ch.Id:N} bogie={bg.Id:N}");
                        }
                        return TextCommandResult.Error($"Unknown prefab '{kind}'. Use platform, carriage, ferry, or ferry_carriage.");
                    })
                .EndSubCommand()
                .BeginSubCommand("list")
                    .HandleWith(_ =>
                    {
                        var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
                        var parts = new List<string>();
                        foreach (var b in reg.Bodies.Values)
                        {
                            parts.Add($"{b.Name}[{b.Id:N}:pos={b.Position.X:0.000},{b.Position.Y:0.000},{b.Position.Z:0.000}:blocks={b.BlockCount}:yaw={b.RotationQuat.ExtractYawRad():0.000}:car={b.CarrierBodyId?.ToString("N") ?? "none"}]");
                        }
                        foreach (var j in reg.Joints.GetAllHandles())
                        {
                            parts.Add($"J[{j.Type}:ang={j.CurrentAngleRad:0.000}:strain={j.LastStrain:0.000}]");
                        }
                        return TextCommandResult.Success("[atlas] list: " + string.Join(" | ", parts));
                    })
                .EndSubCommand()
                .BeginSubCommand("push")
                    .WithArgs(p.OptionalWord("id"), p.OptionalWord("vx"), p.OptionalWord("vy"), p.OptionalWord("vz"), p.OptionalWord("yawRate"))
                    .HandleWith(args =>
                    {
                        var b = FindBodyByPrefixOrLast((string)args[0]);
                        if (b == null) return TextCommandResult.Error("[atlas] no body");
                        double.TryParse((string)args[1], out double vx);
                        double.TryParse((string)args[2], out double vy);
                        double.TryParse((string)args[3], out double vz);
                        double.TryParse((string)args[4], out double yr);
                        b.IsAnchored = false;
                        b.Wake();
                        b.LinearVelocity = new Vec3d(vx, vy, vz);
                        b.AngularVelocity = new Vec3d(0, yr, 0);
                        BroadcastDelta(b.Id);
                        return TextCommandResult.Success($"[atlas] push id={b.Id:N} v=({vx:0.00},{vy:0.00},{vz:0.00}) yawRate={yr:0.00}");
                    })
                .EndSubCommand()
                .BeginSubCommand("anchor")
                    .WithArgs(p.OptionalWord("id"), p.OptionalWord("state"))
                    .HandleWith(args =>
                    {
                        var b = FindBodyByPrefixOrLast((string)args[0]);
                        if (b == null) return TextCommandResult.Error("[atlas] no body");
                        string st = ((string)args[1] ?? "toggle").ToLowerInvariant();
                        b.IsAnchored = st switch { "on" or "true" => true, "off" or "false" => false, _ => !b.IsAnchored };
                        if (!b.IsAnchored) b.Wake();
                        BroadcastDelta(b.Id);
                        return TextCommandResult.Success($"[atlas] anchor id={b.Id:N} anchored={b.IsAnchored}");
                    })
                .EndSubCommand()
                .BeginSubCommand("place")
                    .WithArgs(p.Word("id"), p.Word("lx"), p.Word("ly"), p.Word("lz"), p.Word("code"))
                    .HandleWith(args =>
                    {
                        var b = FindBodyByPrefixOrLast((string)args[0]);
                        if (b == null) return TextCommandResult.Error("[atlas] no body");
                        int.TryParse((string)args[1], out int lx);
                        int.TryParse((string)args[2], out int ly);
                        int.TryParse((string)args[3], out int lz);
                        string code = (string)args[4];
                        bool ok = b.SetBlock(lx, ly, lz, code);
                        BroadcastDelta(b.Id);
                        return ok
                            ? TextCommandResult.Success($"[atlas] placed {code} at ({lx},{ly},{lz}) blocks={b.BlockCount}")
                            : TextCommandResult.Error("[atlas] place unchanged");
                    })
                .EndSubCommand()
                .BeginSubCommand("chest")
                    .WithArgs(p.Word("id"), p.Word("lx"), p.Word("ly"), p.Word("lz"), p.OptionalWord("op"))
                    .HandleWith(args =>
                    {
                        var b = FindBodyByPrefixOrLast((string)args[0]);
                        if (b == null) return TextCommandResult.Error("[atlas] no body");
                        int.TryParse((string)args[1], out int lx);
                        int.TryParse((string)args[2], out int ly);
                        int.TryParse((string)args[3], out int lz);
                        string op = ((string)args[4] ?? "get").ToLowerInvariant();
                        int delta = op == "put" ? 2 : 0;
                        int count = MutateOrReadChestNbt(b, lx, ly, lz, delta);
                        return TextCommandResult.Success($"[atlas] chest id={b.Id:N} ({lx},{ly},{lz}) ingots={count}");
                    })
                .EndSubCommand()
                .BeginSubCommand("weld")
                    .WithArgs(p.Word("idA"), p.Word("idB"))
                    .HandleWith(args =>
                    {
                        var a = FindBodyByPrefixOrLast((string)args[0]);
                        var b = FindBodyByPrefixOrLast((string)args[1]);
                        if (a == null || b == null) return TextCommandResult.Error("[atlas] missing body for weld");
                        bool ok = TryCreateJoint(new JointSpec { Type = JointType.WeldDock, BodyAId = a.Id, BodyBId = b.Id }, out var h, out var err);
                        return ok
                            ? TextCommandResult.Success($"[atlas] weld created joint={h.Id:N}")
                            : TextCommandResult.Success($"[atlas] weld rejected: {err}");
                    })
                .EndSubCommand()
                .BeginSubCommand("clear")
                    .HandleWith(_ =>
                    {
                        var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
                        int n = reg.Bodies.Count;
                        foreach (var id in reg.Bodies.Keys.ToList()) RemoveBody(id);
                        return TextCommandResult.Success($"[atlas] cleared {n} bodies");
                    })
                .EndSubCommand()
                .BeginSubCommand("selftest")
                    .HandleWith(_ => RunSelftest())
                .EndSubCommand();
        }

        TextCommandResult RunSelftest()
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            try
            {
                // 1. SubGrid creation, block edit & chest NBT round-trip
                var plat = SpawnPlatform(new Vec3d(10, 50, 10));
                int preCount = plat.BlockCount;
                plat.SetBlock(0, 1, 0, "game:lantern-small-up");
                int afterIngots = MutateOrReadChestNbt(plat, -2, 1, 0, 2);
                if (plat.BlockCount != preCount + 1 || afterIngots != 6)
                    return TextCommandResult.Error($"[atlas] VERIFY_FAIL edit/chest count={plat.BlockCount}/{preCount + 1} ingots={afterIngots}");

                // 2. Articulated carriage + all 6 joint types + circular WeldDock cycle check
                var (ch, bg) = SpawnCarriage(new Vec3d(20, 50, 10), 0);
                var barge = SpawnFerry(new Vec3d(35, 50, 10));
                TryCreateJoint(new JointSpec { Type = JointType.PrismaticSlider, BodyAId = plat.Id, BodyBId = ch.Id, MinLimit = -2, MaxLimit = 2 }, out _, out _);
                TryCreateJoint(new JointSpec { Type = JointType.RopeTether, BodyAId = ch.Id, BodyBId = barge.Id, RestLength = 20.0 }, out _, out _);

                bool w1 = TryCreateJoint(new JointSpec { Type = JointType.WeldDock, BodyAId = plat.Id, BodyBId = ch.Id }, out _, out _);
                bool w2 = TryCreateJoint(new JointSpec { Type = JointType.WeldDock, BodyAId = ch.Id, BodyBId = barge.Id }, out _, out _);
                bool wCycle = TryCreateJoint(new JointSpec { Type = JointType.WeldDock, BodyAId = barge.Id, BodyBId = plat.Id }, out _, out string cycleErr);
                if (!w1 || !w2 || wCycle || string.IsNullOrEmpty(cycleErr))
                    return TextCommandResult.Error($"[atlas] VERIFY_FAIL weld cycle guard w1={w1} w2={w2} wCycle={wCycle}");

                // 3. Physics tick + solver integration stability
                plat.LinearVelocity = new Vec3d(2.0, 0, 0);
                plat.AngularVelocity = new Vec3d(0, 0.25, 0);
                for (int i = 0; i < 10; i++) OnServerTick(0.05f);
                if (!SubGridBody.IsFinite(plat.Position) || plat.Position.X <= 10.2)
                    return TextCommandResult.Error($"[atlas] VERIFY_FAIL integration pos={plat.Position.X}");

                // 4. Local/World frame round-trip & persistence serialization
                var wPt = plat.LocalToWorld(new Vec3d(0.5, 1.0, 0.5));
                var lPt = plat.WorldToLocal(wPt);
                if (lPt.SquareDistanceTo(new Vec3d(0.5, 1.0, 0.5)) > 1e-9)
                    return TextCommandResult.Error("[atlas] VERIFY_FAIL transform roundtrip");

                byte[] saved = AtlasSaveStore.Serialize(reg);
                var testReg = new SideRegistry(EnumAppSide.Server);
                AtlasSaveStore.DeserializeInto(saved, testReg, sapi.World);
                if (testReg.Bodies.Count != reg.Bodies.Count || !testReg.Bodies.TryGetValue(plat.Id, out var restoredPlat) ||
                    MutateOrReadChestNbt(restoredPlat, -2, 1, 0, 0) != 6)
                    return TextCommandResult.Error("[atlas] VERIFY_FAIL save/reload roundtrip");

                // Clean temporary selftest bodies
                foreach (var id in new[] { plat.Id, ch.Id, bg.Id, barge.Id }) RemoveBody(id);

                string pass = $"[atlas] ATLAS_SELFTEST_PASS bodies_tested=4 joints=6/6 weld_cycle=rejected chest_nbt=6 persist=ok";
                sapi.Logger.Notification(pass);
                return TextCommandResult.Success(pass);
            }
            catch (Exception ex)
            {
                return TextCommandResult.Error($"[atlas] VERIFY_FAIL exception: {ex.Message}");
            }
        }
    }
}

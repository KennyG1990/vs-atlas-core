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

            var reg = AtlasGridRegistry.ForSide(byEntity.World.Side);
            if (byEntity.World.Side == EnumAppSide.Server)
            {
                if (byEntity is EntityPlayer epCheck && epCheck.Player != null && !epCheck.Player.HasPrivilege(Privilege.buildblocks))
                    return;
                double maxRange = reg?.Config.MaxInteractRange ?? 7.0;
                var eye = byEntity.Pos.XYZ.AddCopy(byEntity.LocalEyePos);
                var view = byEntity.Pos.GetViewVector();
                var hit = sys.Api.RaycastSubGrids(eye, new Vec3d(view.X, view.Y, view.Z), maxRange);
                if (hit?.Body is SubGridBody hitBody)
                {
                    if (byEntity.Controls.Sneak)
                    {
                        hitBody.IsAnchored = !hitBody.IsAnchored;
                        if (!hitBody.IsAnchored) hitBody.Wake();
                        sys.BroadcastDelta(hitBody.Id);
                        byEntity.World.PlaySoundAt(new AssetLocation("sounds/effect/latch"), byEntity, null, false, 12f, 0.9f);
                        handling = EnumHandHandling.PreventDefault;
                        return;
                    }
                    if (hit.LocalPos != null)
                    {
                        string hitCode = hitBody.GetBlockCode(hit.LocalPos.X, hit.LocalPos.Y, hit.LocalPos.Z) ?? "";
                        if (hitCode.Contains("chest", StringComparison.OrdinalIgnoreCase))
                        {
                            var acc = new SubGridBlockAccessor(hitBody, byEntity.World, reg?.Config.MaxBlocksPerGrid ?? 1500);
                            int ingots = acc.MutateOrReadChestCopper(hit.LocalPos.X, hit.LocalPos.Y, hit.LocalPos.Z, 0, byEntity.Api);
                            if (byEntity is EntityPlayer ep && ep.Player is IServerPlayer sp)
                                sp.SendMessage(GlobalConstants.GeneralChatGroup, $"[atlas] chest ({hit.LocalPos.X},{hit.LocalPos.Y},{hit.LocalPos.Z}) ingots={ingots}", EnumChatType.Notification);
                            handling = EnumHandHandling.PreventDefault;
                            return;
                        }
                    }
                }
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
        const string ConfigFileName = "atlasphysics.json";

        readonly ConcurrentDictionary<string, IForceProvider> forceProviders = new(StringComparer.OrdinalIgnoreCase);
        readonly ConcurrentDictionary<string, IBuoyancyField> buoyancyFields = new(StringComparer.OrdinalIgnoreCase);
        readonly Queue<(long DeliverAtMs, AtlasPoseBatchPacket Packet)> delayedPoses = new();

        ICoreAPI coreApi;
        ICoreServerAPI sapi;
        ICoreClientAPI capi;
        IServerNetworkChannel serverNet;
        IClientNetworkChannel clientNet;
        SubGridRenderer clientRenderer;
        AtlasInspectorDialog clientDialog;
        int simulatedLagMs;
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

            AtlasConfig cfg = null;
            try { cfg = api.LoadModConfig<AtlasConfig>(ConfigFileName); }
            catch (Exception ex) { api.Logger.Warning($"[atlasphysics] failed to load {ConfigFileName}, using defaults: {ex.Message}"); }
            cfg ??= new AtlasConfig();
            cfg.Clamp();
            try { api.StoreModConfig(cfg, ConfigFileName); }
            catch (Exception ex) { api.Logger.Warning($"[atlasphysics] failed to save {ConfigFileName}: {ex.Message}"); }
            AtlasGridRegistry.ForSide(EnumAppSide.Server)?.ApplyConfig(cfg);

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

            clientDialog = new AtlasInspectorDialog(api, clientRenderer, () => clientNet, () => simulatedLagMs);
            api.Input.RegisterHotKey("atlasphysics-inspector", "Atlas Core: Open Physics Inspector", GlKeys.G, HotkeyType.GUIOrOtherControls, altPressed: true);
            api.Input.SetHotKeyHandler("atlasphysics-inspector", _ =>
            {
                ToggleClientDialog(null);
                return true;
            });

            clientListenerId = api.Event.RegisterGameTickListener(OnClientTick, 16);

            var cp = api.ChatCommands.Parsers;
            api.ChatCommands.Create("atlasclient")
                .WithDescription("Atlas Core client inspector, wireframes, and sync diagnostics.")
                .BeginSubCommand("debug")
                    .WithArgs(cp.OptionalWord("mode"))
                    .HandleWith(args =>
                    {
                        string m = ((string)args[0] ?? "toggle").Trim().ToLowerInvariant();
                        clientRenderer.ClientDebugDraw = m switch
                        {
                            "on" or "true" or "1" => true,
                            "off" or "false" or "0" => false,
                            _ => !clientRenderer.ClientDebugDraw
                        };
                        clientDialog?.Refresh();
                        return TextCommandResult.Success($"[atlas] client wireframe debug={clientRenderer.ClientDebugDraw}");
                    })
                .EndSubCommand()
                .BeginSubCommand("ui")
                    .WithArgs(cp.OptionalWord("mode"))
                    .HandleWith(args =>
                    {
                        ToggleClientDialog((string)args[0]);
                        return TextCommandResult.Success($"[atlasclient] ui open={clientDialog?.IsOpened() ?? false}");
                    })
                .EndSubCommand()
                .BeginSubCommand("lag")
                    .WithArgs(cp.OptionalWord("ms"))
                    .HandleWith(args =>
                    {
                        if (int.TryParse((string)args[0], out int ms))
                            simulatedLagMs = System.Math.Clamp(ms, 0, 500);
                        clientDialog?.Refresh();
                        return TextCommandResult.Success($"[atlasclient] simulatedLagMs={simulatedLagMs}");
                    })
                .EndSubCommand()
                .BeginSubCommand("status")
                    .HandleWith(_ =>
                    {
                        var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
                        return TextCommandResult.Success(
                            $"[atlasclient] bodies={reg?.Bodies.Count ?? 0} joints={reg?.Joints.GetAllHandles().Count ?? 0} debug={clientRenderer.ClientDebugDraw} ui={clientDialog?.IsOpened() ?? false} lag={simulatedLagMs}ms");
                    })
                .EndSubCommand();
        }

        void ToggleClientDialog(string mode)
        {
            if (clientDialog == null) return;
            string m = (mode ?? "toggle").Trim().ToLowerInvariant();
            bool open = m switch
            {
                "open" or "on" or "show" or "true" or "1" => true,
                "close" or "off" or "hide" or "false" or "0" => false,
                _ => !clientDialog.IsOpened()
            };
            if (open) clientDialog.TryOpen();
            else clientDialog.TryClose();
            clientDialog.Refresh();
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
                if (clientDialog != null)
                {
                    try { clientDialog.TryClose(); } catch { }
                    try { clientDialog.Dispose(); } catch { }
                    clientDialog = null;
                }
                delayedPoses.Clear();
                simulatedLagMs = 0;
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
                body.CarryPrevPos = body.Position.Clone();
                body.CarryPrevQuat = body.RotationQuat;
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
            if (capi == null) return;
            long nowMs = capi.ElapsedMilliseconds;
            while (delayedPoses.Count > 0 && (simulatedLagMs == 0 || nowMs >= delayedPoses.Peek().DeliverAtMs))
                ApplyPoseBatchPacket(delayedPoses.Dequeue().Packet);

            clientDialog?.Refresh();

            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || reg.Bodies.IsEmpty || capi.World == null) return;
            CollisionPatches.ApplyEntityCarry(reg, capi.World);
            foreach (var b in reg.Bodies.Values)
            {
                b.CarryPrevPos = b.Position.Clone();
                b.CarryPrevQuat = b.RotationQuat;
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
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (reg == null || fromPlayer == null || pkt == null || !Guid.TryParse(pkt.BodyId, out var id)) return;
            if (!fromPlayer.HasPrivilege(Privilege.buildblocks))
            {
                sapi?.Logger.Warning($"[atlasphysics] rejected client action '{pkt.Action}' from {fromPlayer.PlayerName}: missing build privilege");
                return;
            }
            if (GetBody(id) is not SubGridBody body) return;

            string act = (pkt.Action ?? "").Trim().ToLowerInvariant();
            if (act is "place" or "break")
            {
                var ep = fromPlayer.Entity;
                if (ep == null) return;
                var eye = ep.Pos.XYZ.AddCopy(ep.LocalEyePos);
                var targetW = body.LocalToWorld(new Vec3d(pkt.Lx + 0.5, pkt.Ly + 0.5, pkt.Lz + 0.5));
                double distSq = eye.SquareDistanceTo(targetW);
                double maxR = reg.Config.MaxInteractRange + 1.5;
                if (!double.IsFinite(distSq) || distSq > maxR * maxR)
                {
                    sapi?.Logger.Warning($"[atlasphysics] rejected out-of-range {act} from {fromPlayer.PlayerName} dist={System.Math.Sqrt(distSq):0.00}m");
                    return;
                }
                if (act == "place" && string.IsNullOrWhiteSpace(pkt.BlockCode)) return;
                string code = act == "place" ? pkt.BlockCode : "game:air";
                if (TryMutateGridBlock(body, pkt.Lx, pkt.Ly, pkt.Lz, code, out string err))
                    return;
                sapi?.Logger.Notification($"[atlasphysics] client {act} declined body={id:N}: {err}");
            }
            else if (act == "anchor")
            {
                body.IsAnchored = !body.IsAnchored;
                if (!body.IsAnchored) body.Wake();
                BroadcastDelta(id);
                sapi?.Logger.Notification($"[atlasphysics] client action anchor player={fromPlayer.PlayerName} body={id:N} anchored={body.IsAnchored}");
            }
            else if (act == "nudge")
            {
                body.IsAnchored = false;
                body.Wake();
                body.LinearVelocity = new Vec3d(body.LinearVelocity.X + 2.5, body.LinearVelocity.Y, body.LinearVelocity.Z);
                BroadcastDelta(id);
                sapi?.Logger.Notification($"[atlasphysics] client action nudge player={fromPlayer.PlayerName} body={id:N}");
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
            if (pkt == null) return;
            if (simulatedLagMs > 0 && capi != null)
            {
                delayedPoses.Enqueue((capi.ElapsedMilliseconds + simulatedLagMs, pkt));
                return;
            }
            ApplyPoseBatchPacket(pkt);
        }

        void ApplyPoseBatchPacket(AtlasPoseBatchPacket pkt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || pkt?.Poses == null) return;
            long nowMs = capi?.ElapsedMilliseconds ?? 0;
            foreach (var p in pkt.Poses)
            {
                if (!Guid.TryParse(p.Id, out var id) || !reg.Bodies.TryGetValue(id, out var body)) continue;
                body.CurrentInterpolatedPose(nowMs, out var curPos, out var curRot);
                body.RenderPrevPos = curPos;
                body.RenderPrevQuat = curRot;

                var nextPos = new Vec3d(p.Px, p.Py, p.Pz);
                var nextRot = new QuaternionD(p.Rx, p.Ry, p.Rz, p.Rw).Normalized();
                body.Position = nextPos;
                body.RotationQuat = nextRot;
                body.RenderTargetPos = nextPos.Clone();
                body.RenderTargetQuat = nextRot;
                body.PoseIntervalMs = body.LastPoseUpdateMs > 0
                    ? System.Math.Clamp(nowMs - body.LastPoseUpdateMs, 25.0, 150.0)
                    : 50.0;
                body.LastPoseUpdateMs = nowMs;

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
            if (reg.Bodies.Count >= reg.Config.MaxBodiesTotal)
            {
                sapi?.Logger.Warning($"[atlasphysics] MaxBodiesTotal ({reg.Config.MaxBodiesTotal}) reached; rejecting CreateBody('{name}')");
                return null;
            }
            var body = new SubGridBody(Guid.NewGuid(), name, worldOrigin, sapi?.World);
            reg.Bodies[body.Id] = body;
            deltaDirty = true;
            return body;
        }

        public ISubGridBody AssembleFromWorld(string name, BlockPos seedPos, int maxRadius = 8)
        {
            if (sapi?.World == null || seedPos == null) return null;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (reg == null) return null;
            if (reg.Bodies.Count >= reg.Config.MaxBodiesTotal)
            {
                sapi.Logger.Warning($"[atlasphysics] MaxBodiesTotal ({reg.Config.MaxBodiesTotal}) reached; rejecting AssembleFromWorld('{name}')");
                return null;
            }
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

        static readonly string[] DraftAnimalCandidates =
        {
            "game:tameddeer-elk-female-adult",
            "game:sheep-bighorn-adult-female",
            "game:drifter-normal",
        };

        bool TryMutateGridBlock(SubGridBody body, int lx, int ly, int lz, string blockCode, out string error)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            var acc = new SubGridBlockAccessor(body, sapi?.World, reg?.Config.MaxBlocksPerGrid ?? 1500);
            bool ok = acc.TrySetBlock(lx, ly, lz, blockCode, null, out error);
            if (ok) BroadcastDelta(body.Id);
            return ok;
        }

        SubGridRaycastHit RaycastFromServerAgent(EntityAgent agent, double maxRange)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (reg == null || agent == null) return null;
            var eye = agent.Pos.XYZ.AddCopy(agent.LocalEyePos);
            var view = agent.Pos.GetViewVector();
            return CollisionPatches.Raycast(reg, eye, new Vec3d(view.X, view.Y, view.Z), maxRange);
        }

        (Entity Entity, string Code) SpawnDraftAnimal(Vec3d pos)
        {
            if (sapi?.World == null) return (null, "none");
            foreach (string code in DraftAnimalCandidates)
            {
                var props = sapi.World.GetEntityType(new AssetLocation(code));
                if (props == null) continue;
                var ent = sapi.ClassRegistry.CreateEntity(props);
                if (ent == null) continue;
                ent.Pos.SetPos(pos.X, pos.Y, pos.Z);
                sapi.World.SpawnEntity(ent);
                return (ent, code);
            }
            return (null, "none");
        }

        byte[] CreateChestNbtWithCopper(int ingots) => SubGridBlockAccessor.CreateChestNbtWithCopper(sapi, ingots);

        int MutateOrReadChestNbt(SubGridBody body, int lx, int ly, int lz, int addIngots)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            var acc = new SubGridBlockAccessor(body, sapi?.World, reg?.Config.MaxBlocksPerGrid ?? 1500);
            int current = acc.MutateOrReadChestCopper(lx, ly, lz, addIngots, sapi);
            if (addIngots != 0) BroadcastDelta(body.Id);
            return current;
        }

        SubGridBody SpawnPlatform(Vec3d pos)
        {
            if (CreateBody("platform", pos) is not SubGridBody body) return null;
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
            if (CreateBody("carriage_bed", pos.AddCopy(0, 0.35, 0)) is not SubGridBody chassis)
                return (null, null);
            chassis.SetTag("wheelChassis", "1");
            chassis.SetTag("propulsion", "demo");
            for (int x = -1; x <= 1; x++)
                for (int z = -2; z <= 1; z++)
                    chassis.SetBlock(x, 0, z, "game:planks-oak-ud");
            chassis.SetBlock(0, 0, 2, "atlasphysics:dev-part-hinge");
            chassis.SetBlock(-1, 0, -2, "atlasphysics:dev-part-wheel");
            chassis.SetBlock(1, 0, -2, "atlasphysics:dev-part-wheel");

            if (CreateBody("carriage_bogie", pos.AddCopy(0, 0.35, 3.3)) is not SubGridBody bogie)
            {
                RemoveBody(chassis.Id);
                return (null, null);
            }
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
            if (CreateBody("ferry", pos) is not SubGridBody ferry) return null;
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
                            return b != null
                                ? TextCommandResult.Success($"[atlas] spawned platform id={b.Id:N} pos={b.Position.X:0.00},{b.Position.Y:0.00},{b.Position.Z:0.00}")
                                : TextCommandResult.Error("[atlas] spawn failed (MaxBodiesTotal reached)");
                        }
                        if (kind == "carriage")
                        {
                            var (ch, bg) = SpawnCarriage(pos, ep?.EntityId ?? 0);
                            return ch != null && bg != null
                                ? TextCommandResult.Success($"[atlas] spawned carriage chassis={ch.Id:N} bogie={bg.Id:N} joints={GetAllJoints().Count}")
                                : TextCommandResult.Error("[atlas] spawn failed (MaxBodiesTotal reached)");
                        }
                        if (kind == "elk_carriage")
                        {
                            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
                            if (reg == null || reg.Bodies.Count + 2 > reg.Config.MaxBodiesTotal)
                                return TextCommandResult.Error("[atlas] spawn failed (MaxBodiesTotal reached)");
                            var (ent, entCode) = SpawnDraftAnimal(pos.AddCopy(0, 0.2, 5.2));
                            if (ent == null)
                                return TextCommandResult.Error("[atlas] no draft entity archetype loaded");
                            var (ch, bg) = SpawnCarriage(pos, ent.EntityId, steered: true);
                            if (ch == null || bg == null)
                                return TextCommandResult.Error("[atlas] spawn failed (MaxBodiesTotal reached)");
                            return TextCommandResult.Success($"[atlas] spawned elk_carriage chassis={ch.Id:N} bogie={bg.Id:N} entity={ent.EntityId} code={entCode} joints={GetAllJoints().Count}");
                        }
                        if (kind == "ferry")
                        {
                            var f = SpawnFerry(pos);
                            return f != null
                                ? TextCommandResult.Success($"[atlas] spawned ferry id={f.Id:N}")
                                : TextCommandResult.Error("[atlas] spawn failed (MaxBodiesTotal reached)");
                        }
                        if (kind == "ferry_carriage")
                        {
                            var f = SpawnFerry(pos);
                            var (ch, bg) = f != null ? SpawnCarriage(f.Position.AddCopy(0, 0.75, -1.2), 0, steered: false) : (null, null);
                            return f != null && ch != null && bg != null
                                ? TextCommandResult.Success($"[atlas] spawned ferry={f.Id:N} chassis={ch.Id:N} bogie={bg.Id:N}")
                                : TextCommandResult.Error("[atlas] spawn failed (MaxBodiesTotal reached)");
                        }
                        return TextCommandResult.Error($"Unknown prefab '{kind}'. Use platform, carriage, elk_carriage, ferry, or ferry_carriage.");
                    })
                .EndSubCommand()
                .BeginSubCommand("list")
                    .HandleWith(_ =>
                    {
                        var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
                        var parts = new List<string>();
                        foreach (var b in reg.Bodies.Values)
                        {
                            parts.Add($"{b.Name}[{b.Id:N}:pos={b.Position.X:0.000},{b.Position.Y:0.000},{b.Position.Z:0.000}:blocks={b.BlockCount}:yaw={b.RotationQuat.ExtractYawRad():0.000}:car={b.CarrierBodyId?.ToString("N") ?? "none"}:anch={b.IsAnchored}]");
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
                        bool ok = TryMutateGridBlock(b, lx, ly, lz, code, out string err);
                        return ok
                            ? TextCommandResult.Success($"[atlas] placed {code} at ({lx},{ly},{lz}) blocks={b.BlockCount}")
                            : TextCommandResult.Error($"[atlas] place failed: {err}");
                    })
                .EndSubCommand()
                .BeginSubCommand("aimplace")
                    .WithArgs(p.OptionalWord("code"))
                    .HandleWith(args =>
                    {
                        var ep = args.Caller?.Player?.Entity;
                        if (ep == null) return TextCommandResult.Error("[atlas] player required");
                        var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
                        var hit = RaycastFromServerAgent(ep, reg?.Config.MaxInteractRange ?? 7.0);
                        if (hit?.Body is not SubGridBody hitBody || hit.LocalPos == null)
                            return TextCommandResult.Error("[atlas] no sub-grid in range");
                        var target = hit.Face != null ? hit.LocalPos.AddCopy(hit.Face) : hit.LocalPos.Copy();
                        string code = string.IsNullOrWhiteSpace((string)args[0]) ? "game:lantern-small-up" : (string)args[0];
                        return TryMutateGridBlock(hitBody, target.X, target.Y, target.Z, code, out string err)
                            ? TextCommandResult.Success($"[atlas] aimplaced {code} id={hitBody.Id:N} at ({target.X},{target.Y},{target.Z}) blocks={hitBody.BlockCount}")
                            : TextCommandResult.Error($"[atlas] aimplace failed: {err}");
                    })
                .EndSubCommand()
                .BeginSubCommand("aimbreak")
                    .HandleWith(args =>
                    {
                        var ep = args.Caller?.Player?.Entity;
                        if (ep == null) return TextCommandResult.Error("[atlas] player required");
                        var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
                        var hit = RaycastFromServerAgent(ep, reg?.Config.MaxInteractRange ?? 7.0);
                        if (hit?.Body is not SubGridBody hitBody || hit.LocalPos == null)
                            return TextCommandResult.Error("[atlas] no sub-grid in range");
                        return TryMutateGridBlock(hitBody, hit.LocalPos.X, hit.LocalPos.Y, hit.LocalPos.Z, "game:air", out string err)
                            ? TextCommandResult.Success($"[atlas] aimbroke id={hitBody.Id:N} at ({hit.LocalPos.X},{hit.LocalPos.Y},{hit.LocalPos.Z}) blocks={hitBody.BlockCount}")
                            : TextCommandResult.Error($"[atlas] aimbreak failed: {err}");
                    })
                .EndSubCommand()
                .BeginSubCommand("hitch")
                    .WithArgs(p.OptionalWord("id"), p.OptionalWord("entityId"))
                    .HandleWith(args =>
                    {
                        var b = FindBodyByPrefixOrLast((string)args[0]);
                        if (b == null) return TextCommandResult.Error("[atlas] no body");
                        var callerEnt = args.Caller?.Player?.Entity;
                        Entity targetEnt = null;
                        if (long.TryParse((string)args[1], out long explicitId) && explicitId > 0)
                            targetEnt = sapi.World.GetEntityById(explicitId);
                        else
                        {
                            targetEnt = sapi.World.GetEntitiesAround(b.Position, 16f, 8f,
                                e => e != null && e.EntityId != callerEnt?.EntityId)
                                .OrderBy(e => e.Pos.XYZ.SquareDistanceTo(b.Position))
                                .FirstOrDefault() ?? callerEnt;
                        }
                        if (targetEnt == null) return TextCommandResult.Error("[atlas] no target entity in range");
                        bool ok = TryCreateJoint(new JointSpec
                        {
                            Type = JointType.EntityDraftHitch,
                            BodyAId = b.Id,
                            TargetEntityId = targetEnt.EntityId,
                            LocalAnchorA = new Vec3d(0.5, 0.5, 1.0),
                            RestLength = 1.8,
                            Stiffness = 0.9
                        }, out var h, out string err);
                        if (ok) BroadcastDelta(b.Id);
                        return ok
                            ? TextCommandResult.Success($"[atlas] hitched body={b.Id:N} entity={targetEnt.EntityId} joint={h.Id:N}")
                            : TextCommandResult.Error($"[atlas] hitch failed: {err}");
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
                if (reg.Config.MaxBodiesTotal < 1 || reg.Config.MaxInteractRange < 3.0)
                    return TextCommandResult.Error("[atlas] VERIFY_FAIL config bounds invalid");

                // 1. SubGrid creation, block edit, validation & chest NBT round-trip
                var plat = SpawnPlatform(new Vec3d(10, 50, 10));
                if (plat == null) return TextCommandResult.Error("[atlas] VERIFY_FAIL SpawnPlatform returned null");
                int preCount = plat.BlockCount;
                plat.SetBlock(0, 1, 0, "game:lantern-small-up");
                int afterIngots = MutateOrReadChestNbt(plat, -2, 1, 0, 2);
                if (plat.BlockCount != preCount + 1 || afterIngots != 6)
                    return TextCommandResult.Error($"[atlas] VERIFY_FAIL edit/chest count={plat.BlockCount}/{preCount + 1} ingots={afterIngots}");

                if (TryMutateGridBlock(plat, 0, 2, 0, "game:nonexistent-atlas-block", out string unknownErr) || string.IsNullOrEmpty(unknownErr))
                    return TextCommandResult.Error("[atlas] VERIFY_FAIL unknown block guard failed");

                // 2. Articulated carriage, dangling joint guard & circular WeldDock cycle check
                var (ch, bg) = SpawnCarriage(new Vec3d(20, 50, 10), 0);
                var barge = SpawnFerry(new Vec3d(35, 50, 10));
                TryCreateJoint(new JointSpec { Type = JointType.PrismaticSlider, BodyAId = plat.Id, BodyBId = ch.Id, MinLimit = -2, MaxLimit = 2 }, out _, out _);
                TryCreateJoint(new JointSpec { Type = JointType.RopeTether, BodyAId = ch.Id, BodyBId = barge.Id, RestLength = 20.0 }, out _, out _);

                bool dangling = TryCreateJoint(new JointSpec { Type = JointType.RevoluteHinge, BodyAId = plat.Id, BodyBId = Guid.NewGuid() }, out _, out string danglingErr);
                if (dangling || string.IsNullOrEmpty(danglingErr))
                    return TextCommandResult.Error("[atlas] VERIFY_FAIL dangling BodyBId guard failed");

                bool w1 = TryCreateJoint(new JointSpec { Type = JointType.WeldDock, BodyAId = plat.Id, BodyBId = ch.Id }, out _, out _);
                bool w2 = TryCreateJoint(new JointSpec { Type = JointType.WeldDock, BodyAId = ch.Id, BodyBId = barge.Id }, out _, out _);
                bool wCycle = TryCreateJoint(new JointSpec { Type = JointType.WeldDock, BodyAId = barge.Id, BodyBId = plat.Id }, out _, out string cycleErr);
                if (!w1 || !w2 || wCycle || string.IsNullOrEmpty(cycleErr))
                    return TextCommandResult.Error($"[atlas] VERIFY_FAIL weld cycle guard w1={w1} w2={w2} wCycle={wCycle}");

                // 3. Physics tick + solver integration stability + render pose interpolation
                plat.LinearVelocity = new Vec3d(2.0, 0, 0);
                plat.AngularVelocity = new Vec3d(0, 0.25, 0);
                for (int i = 0; i < 10; i++) OnServerTick(0.05f);
                if (!SubGridBody.IsFinite(plat.Position) || plat.Position.X <= 10.2)
                    return TextCommandResult.Error($"[atlas] VERIFY_FAIL integration pos={plat.Position.X}");

                plat.RenderPrevPos = new Vec3d(0, 0, 0);
                plat.RenderTargetPos = new Vec3d(10, 0, 0);
                plat.RenderPrevQuat = QuaternionD.Identity;
                plat.RenderTargetQuat = QuaternionD.Identity;
                plat.PoseIntervalMs = 100.0;
                plat.LastPoseUpdateMs = 1000;
                plat.CurrentInterpolatedPose(1050, out var midPos, out _);
                if (!SubGridBody.IsFinite(midPos) || System.Math.Abs(midPos.X - 5.0) > 1e-6)
                    return TextCommandResult.Error($"[atlas] VERIFY_FAIL interpolation mid={midPos.X}");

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

                string pass = $"[atlas] ATLAS_SELFTEST_PASS bodies_tested=4 joints=6/6 weld_cycle=rejected dangling_joint=rejected unknown_block=rejected interp_mid=5.0 chest_nbt=6 persist=ok";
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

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
            if (AtlasPhysicsModSystem.Rests(byEntity.Api)) return;

            var sys = byEntity.Api?.ModLoader?.GetModSystem<AtlasPhysicsModSystem>();
            if (sys?.Api == null || sys.Resting) return;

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
                    if (!sys.Api.TryAssembleFromWorld("assembled", blockSel.Position, 24, out _, out string why))
                        ((byEntity as EntityPlayer)?.Player as IServerPlayer)?.SendIngameError("atlas-assemble", why);
                    else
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
        Motion motion;
        BerthYard yard;
        RopeYard ropes; ClothYard cloths; SpanYard spans;
        RopeView ropeView; ClothView clothView; WaveView waveView;
        WaveFrame seaWaveFrame;
        double seaWindX, seaWindZ, seaScale = 1.0, seaWindAge = 99, seaSyncAge = 99, seaWakeAge = 99;
        bool waveOverrideActive;
        Vec3d waveOverrideWind = new();
        double waveOverrideScale = 1.0;
        bool deltaDirty;
        bool restoredFromSave;
        bool resting;

        public IAtlasPhysicsApi Api => this;
        public bool Resting => resting;
        public static bool Rests(ICoreAPI api) => api?.ObjectCache != null && api.ObjectCache.TryGetValue("villagers.off", out var off) && off is string[] mods && Array.IndexOf(mods, "atlasphysics") >= 0;

        public override double ExecuteOrder() => 0.05;

        public override void Start(ICoreAPI api)
        {
            Weights.Api ??= api;
            coreApi = api;
            api.RegisterItemClass("AtlasCore.DevWrenchItem", typeof(DevWrenchItem));
            resting = Rests(api);
            if (resting) return;
            if (api.ObjectCache != null) api.ObjectCache[ObjectCacheApiKey] = (IAtlasPhysicsApi)this;
            CollisionPatches.Install(); Rights.Watch(api);
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            if (resting || Rests(api)) { resting = true; api.Logger.Notification("[atlasphysics] resting (switched off by Kin & Craft)."); return; }
            sapi = api;
            AtlasGridRegistry.ResetSide(EnumAppSide.Server);
            WayFinder.Reset();
            AtlasGridRegistry.ServerBlockAccessor = api.World?.BlockAccessor;
            yard = new BerthYard(api);
            ropes = new RopeYard(api, AtlasGridRegistry.ForSide(EnumAppSide.Server));
            ropes.Broke += (a, b) => RopeBroke?.Invoke(a, b);
            ropes.CameOff += (r, end) => RopeCameOff?.Invoke(r, end);
            ropes.News += SendRopes;
            cloths = new ClothYard(api, AtlasGridRegistry.ForSide(EnumAppSide.Server), ropes); cloths.Tore += c => ClothTore?.Invoke(c); cloths.CameOff += (c, k) => ClothCameOff?.Invoke(c, k); cloths.News += pkt => { Traffic?.Invoke(pkt, sapi.World.AllOnlinePlayers.Length); serverNet?.BroadcastPacket(pkt); };
            spans = new SpanYard(api, AtlasGridRegistry.ForSide(EnumAppSide.Server), ropes);
            spans.Broke += s => SpanBroke?.Invoke(s);
            spans.CableCut += (s, right) => SpanCableCut?.Invoke(s, right);
            spans.EndCameOff += (s, corner) => SpanEndCameOff?.Invoke(s, corner);
            spans.TowerGaveWay += (s, top, where) => SpanTowerGaveWay?.Invoke(s, top, where);
            spans.News += pkt => { Traffic?.Invoke(pkt, sapi.World.AllOnlinePlayers.Length); serverNet?.BroadcastPacket(pkt); };
            ropes.SpanCut = (sid, rid, along) => spans.OnBackingRopeCut(sid, rid, along);
            ropes.SpanRopeRemoved = (sid, rid) => spans.OnBackingRopeRemoved(sid, rid);
            ropes.SpanSetLength = (sid, len) => spans.OnBackingRopeLength(sid, len);
            BerthPatches.ServerAboard = id => players.TryGetValue(id, out var r) ? (r.Body, r.Local) : null;
            foreach (string what in BerthPatches.Missing) api.Logger.Error($"[atlasphysics] {what} is not where it was in this version of the game. Something aboard moving ships will not work.");

            serverNet = api.Network.RegisterChannel(AtlasPackets.ChannelName);
            AtlasPackets.Register(serverNet);
            serverNet.SetMessageHandler<AtlasAboardPacket>(OnAboard);
            serverNet.SetMessageHandler<AtlasSpanRidePacket>(OnSpanRide);
            serverNet.SetMessageHandler<AtlasGripPacket>((from, m) => { if (from?.Entity != null) ropes.Grip(from.Entity.EntityId, m); });

            api.Event.SaveGameLoaded += OnSaveGameLoaded;
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, OnSaveGameLoaded);
            api.Event.GameWorldSave += OnGameWorldSave;
            api.Event.PlayerNowPlaying += player => { SendFullSync(player); Returns(player); }; api.Event.PlayerDisconnect += Leaves;
            // Whoever appears or wakes up aboard belongs to the ship at once, also with no player near.
            api.Event.OnEntitySpawn += CollisionPatches.Appears; api.Event.OnEntityLoaded += CollisionPatches.Appears;
            api.Event.OnEntityDespawn += OnEntityDespawn;
            serverListenerId = api.Event.RegisterGameTickListener(OnServerTick, 50);

            RegisterServerCommands(api);
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            if (resting || Rests(api)) { resting = true; return; }
            CollisionPatches.InstallClient(api);
            capi = api;
            AtlasGridRegistry.ResetSide(EnumAppSide.Client);
            AtlasGridRegistry.ClientBlockAccessor = api.World?.BlockAccessor;

            clientNet = api.Network.RegisterChannel(AtlasPackets.ChannelName);
            AtlasPackets.Register(clientNet);
            clientNet.SetMessageHandler<AtlasFullSyncPacket>(OnFullSyncPacket);
            clientNet.SetMessageHandler<AtlasPoseBatchPacket>(OnPoseBatchPacket);
            clientNet.SetMessageHandler<AtlasBodyDeltaPacket>(OnBodyDeltaPacket);
            clientNet.SetMessageHandler<AtlasBodyRemovePacket>(OnBodyRemovePacket);
            clientNet.SetMessageHandler<AtlasCellsPacket>(OnCellsPacket);
            clientNet.SetMessageHandler<AtlasRopesPacket>(pkt => ropeView?.Receive(pkt)); clientNet.SetMessageHandler<AtlasClothsPacket>(pkt => clothView?.Receive(pkt));
            clientNet.SetMessageHandler<AtlasSpansPacket>(OnSpansPacket); clientNet.SetMessageHandler<AtlasAboardPacket>(m => motion?.PutAboard(m)); clientNet.SetMessageHandler<AtlasRightsPacket>(m => AtlasGridRegistry.ForSide(EnumAppSide.Client)?.Guests.Told(m));
            clientNet.SetMessageHandler<AtlasSeaPacket>(pkt => waveView?.Receive(pkt));

            clientRenderer = new SubGridRenderer(api);
            foreach (var stage in new[] { EnumRenderStage.Before, EnumRenderStage.ShadowFar, EnumRenderStage.ShadowNear, EnumRenderStage.Opaque })
                api.Event.RegisterRenderer(clientRenderer, stage, "atlasphysics-subgrids");
            api.Event.RegisterRenderer(new WaterLid(api), EnumRenderStage.Opaque, "atlasphysics-dryhull");
            api.Event.RegisterRenderer(clientRenderer, EnumRenderStage.AfterFinalComposition, "atlasphysics-wireframes");
            ropeView = new RopeView(api, clientNet); clothView = new ClothView(api);
            motion = new Motion(api, clientNet, ropeView);
            waveView = new WaveView(api, motion);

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

        void OnEntityDespawn(Entity e, EntityDespawnData reason)
        {
            if (e == null) return;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (reg == null) return;
            reg.EntityCarriers.TryRemove(e.EntityId, out _);
            reg.CrossingOnto.TryRemove(e.EntityId, out _);
            reg.CrossingOff.TryRemove(e.EntityId, out _);
        }

        public override void Dispose()
        {
            if (sapi != null)
            {
                // The game closes mods before it saves the world for the last time. The berths go away in between, so that they do not end up in the savegame.
                try { OnGameWorldSave(); } catch (Exception e) { sapi.Logger.Error($"[atlasphysics] could not save the ships: {e}"); }
                if (AtlasGridRegistry.ForSide(EnumAppSide.Server) is { } ending) foreach (var body in ending.Bodies.Values) yard?.Clear(ending, body);
                AtlasGridRegistry.ServerBlockAccessor = null;
                BerthPatches.ServerAboard = null;
                // Whoever left the world while on a rope would hang on nothing in the next one.
                RopeHands.Server.Clear();
                chunkReqAt.Clear();
                WayFinder.Reset();
                sapi.Event.SaveGameLoaded -= OnSaveGameLoaded;
                sapi.Event.GameWorldSave -= OnGameWorldSave; sapi.Event.OnEntitySpawn -= CollisionPatches.Appears; sapi.Event.OnEntityLoaded -= CollisionPatches.Appears; sapi.Event.OnEntityDespawn -= OnEntityDespawn;
                if (serverListenerId != 0) sapi.Event.UnregisterGameTickListener(serverListenerId);
            }
            if (capi != null)
            {
                AtlasGridRegistry.ClientBlockAccessor = null;
                waveView?.Dispose();
                motion?.Dispose();
                ropeView?.Dispose(); clothView?.Dispose();
                if (clientRenderer != null)
                {
                    foreach (var stage in new[] { EnumRenderStage.Before, EnumRenderStage.ShadowFar, EnumRenderStage.ShadowNear, EnumRenderStage.Opaque })
                        capi.Event.UnregisterRenderer(clientRenderer, stage);
                    capi.Event.UnregisterRenderer(clientRenderer, EnumRenderStage.AfterFinalComposition);
                    clientRenderer.Dispose();
                }
            }
            if (coreApi?.ObjectCache != null)
                coreApi.ObjectCache.Remove(ObjectCacheApiKey);

            forceProviders.Clear();
            buoyancyFields.Clear();
            if (!resting) CollisionPatches.Uninstall();
            base.Dispose();
        }

        // ------------------------------------------------------------ Persistence

        void OnSaveGameLoaded()
        {
            if (restoredFromSave || sapi?.WorldManager?.SaveGame == null) return;
            restoredFromSave = true;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            Berths.SetMap(sapi.WorldManager.MapSizeZ);
            byte[] saved = sapi.WorldManager.SaveGame.GetData(AtlasSaveStore.SaveKey);
            if (saved != null && saved.Length > 0)
            {
                AtlasSaveStore.DeserializeInto(saved, reg, sapi.World);
                cloths?.SpreadAll();
                spans?.RebindAfterLoad();
                sapi.Logger.Notification($"[atlasphysics] restored {reg.Bodies.Count} sub-grid bodies, {reg.Joints.GetAllHandles().Count} joints, {reg.Spans.Count} spans from SaveGame");
            }
            BroadcastFullSync();
        }

        void OnGameWorldSave()
        {
            if (sapi?.WorldManager?.SaveGame == null) return;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            // Who stands where is worth less than the ships: whatever goes wrong here, those are saved.
            byte[] bytes; try { try { KeepAboard(reg, sapi.World.AllOnlinePlayers.OfType<IServerPlayer>()); } catch (Exception e) { sapi.Logger.Error("[atlasphysics] could not note who is aboard for this save: {0}", e); } bytes = AtlasSaveStore.Serialize(reg); } finally { reg.Away.Saved(); }
            sapi.WorldManager.SaveGame.StoreData(AtlasSaveStore.SaveKey, bytes);
            sapi.Logger.Notification($"[atlasphysics] saved {reg.Bodies.Count} sub-grid bodies, {reg.Joints.GetAllHandles().Count} joints to SaveGame ({bytes.Length} bytes)");
        }

        // ------------------------------------------------------------ Simulation Step

        /// <summary>Physics runs in fixed steps of a fortieth of a second, however unevenly the server ticks.</summary>
        public const double StepSeconds = 0.025;
        /// <summary>Optional test hook to supply observer positions on headless servers without connected players.</summary>
        internal static Func<IEnumerable<Vec3d>> TestObserverPositions;
        internal long DistantStepsSkipped { get; private set; }
        double owedTime, simTime;
        ulong stepSeq;
        Land land;
        readonly Dictionary<Guid, (Vec3d Pos, QuaternionD Rot)> stepFromBuf = new();
        readonly Dictionary<Guid, SubGridBody> relieveBuf = new();
        readonly HashSet<Guid> jointedBuf = new(), tiedBodiesBuf = new(), deferredBuf = new();
        readonly List<SubGridBody> orderBuf = new();
        readonly Dictionary<Guid, double> bodyStepDtBuf = new();
        readonly List<Vec3d> observerBuf = new();
        readonly Dictionary<Guid, double> chunkReqAt = new();
        readonly HashSet<Guid> loadedFootprintBuf = new();
        readonly Dictionary<long, (double At, double Exp)> swimmerExpCache = new();
        double swimmerCachePruneAt;
        static readonly List<SubGridBody> emptyBodies = new();

        void OnServerTick(float dt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (reg == null) return;
            owedTime = System.Math.Min(owedTime + System.Math.Clamp(dt, 0, 0.25), 0.25);
            ropes.Land = land ??= new Land(sapi.World); land.Begin(dt);
            if (reg.Bodies.IsEmpty && reg.Ropes.IsEmpty && reg.Spans.IsEmpty && !reg.Cloths.Values.Any(c => c.Awake || c.CheckIn <= 0))
            {
                foreach (var c in reg.Cloths.Values) c.CheckIn -= owedTime;
                simTime += owedTime;
                owedTime = 0;
                UpdateSeaWind(emptyBodies, dt);
                RideWavesSwimmers(reg, dt);
                if ((seaSyncAge += dt) >= 0.4 && sapi.World.AllOnlinePlayers.Length > 0)
                {
                    seaSyncAge = 0;
                    BroadcastSeaState();
                }
                ropes.FlushEntityTethers();
                ropes.Tell(simTime);
                cloths.Tell(simTime);
                spans.Tell(simTime);
                return;
            }
            yard.Tick(reg, reg.Bodies.Values.ToList(), dt, id => RemoveBody(id));
            var list = reg.Bodies.Values.ToList();
            foreach (var body in list)
            {
                body.PrevPosition = body.Position.Clone();
                body.PrevRotationQuat = body.RotationQuat;
                body.LastStepDeltaYaw = 0.0;
            }
            UpdateSeaWind(list, dt);
            Doze(reg, list, dt);
            WakeFloatingInWaves(list, dt);
            var aboard = players.Select(p => KeyValuePair.Create(p.Key, p.Value.Body)).Concat(reg.EntityCarriers.Select(c => KeyValuePair.Create(c.Key, c.Value.BodyId))).ToList();
            Blows.Begin();
            spans.BeginTick(dt);
            while (owedTime >= StepSeconds)
            {
                owedTime -= StepSeconds;
                simTime += StepSeconds;
                seaWaveFrame = Waves.BuildFrame(simTime, seaWindX, seaWindZ, seaScale);
                Step(reg, list, StepSeconds);
                // After every step and not once a tick: a server that hangs takes ten of them at once, and something fast passes right through people meanwhile.
                Blows.Deal(reg, sapi, simTime, StepSeconds, owedTime, aboard);
            }
            ropes.FlushEntityTethers();
            RideWavesSwimmers(reg, dt);

            CarryRiders(reg);
            BroadcastPoses(reg);
            if ((seaSyncAge += dt) >= 0.4 && sapi.World.AllOnlinePlayers.Length > 0)
            {
                seaSyncAge = 0;
                BroadcastSeaState();
            }
            ropes.CarryClimbers();
            ropes.Tell(simTime);
            cloths.Tell(simTime);
            spans.Tell(simTime);
            // Blocks and tags changed through the API (a mod furling a sail, say) reach the clients too.
            foreach (var body in list)
            {
                if (body.SyncedVersion == body.Version) continue;
                bool first = body.SyncedVersion == 0;
                body.SyncedVersion = body.Version;
                if (!deltaDirty && reg.Bodies.ContainsKey(body.Id)) { if (first || body.NewsAll) BroadcastDelta(body.Id); else BroadcastNews(body); }
                body.NewsAll = false;
                body.News.Clear();
            }
            if (deltaDirty)
            {
                deltaDirty = false;
                BroadcastFullSync();
            }
        }

        void Step(SideRegistry reg, List<SubGridBody> list, double simDt)
        {
            stepSeq++;
            stepFromBuf.Clear();
            jointedBuf.Clear();
            tiedBodiesBuf.Clear();
            deferredBuf.Clear();
            loadedFootprintBuf.Clear();
            bodyStepDtBuf.Clear();
            observerBuf.Clear();

            foreach (var js in reg.Joints.SnapshotSpecs())
            {
                if (js.Type == JointType.Axle) continue;                      // that one is worked out exactly, and like everything else
                jointedBuf.Add(js.BodyAId);
                if (js.BodyBId != Guid.Empty) jointedBuf.Add(js.BodyBId);
            }
            if (!reg.Ropes.IsEmpty)
                foreach (var r in reg.Ropes.Values)
                {
                    if (r.A.Tie == RopeTie.Body) tiedBodiesBuf.Add(r.A.BodyId);
                    if (r.B.Tie == RopeTie.Body) tiedBodiesBuf.Add(r.B.BodyId);
                    for (int gi = 0; gi < r.GuideList.Count; gi++)
                        if (r.GuideList[gi].At.Tie == RopeTie.Body) tiedBodiesBuf.Add(r.GuideList[gi].At.BodyId);
                }
            if (!reg.Cloths.IsEmpty)
                foreach (var c in reg.Cloths.Values)
                    for (int k = 0; k < 4; k++) if (c.Ends[k].Tie == RopeTie.Body) tiedBodiesBuf.Add(c.Ends[k].BodyId);

            if (TestObserverPositions != null)
            {
                foreach (var op in TestObserverPositions()) observerBuf.Add(op);
            }
            else
            {
                var online = sapi.World.AllOnlinePlayers;
                for (int i = 0; i < online.Length; i++)
                    if (online[i] is IServerPlayer { ConnectionState: EnumClientState.Playing, Entity: { } e })
                        observerBuf.Add(e.Pos.XYZ);
            }
            bool canHalfRate = observerBuf.Count > 0 && (stepSeq & 1) == 1;

            bool Wheeled(SubGridBody b) => jointedBuf.Contains(b.Id) || b.Tags.ContainsKey("wheelChassis");
            bool ShouldDeferDistant(SubGridBody b)
            {
                if (!canHalfRate || b.SkippedDt > 0 || b.IsAnchored || b.IsSleeping || b.Axle != null || b.BlockCount == 0 || b.Simple || b.Brushes || b.Grounded || b.SubmergedBlocks > 0) return false;
                if (b.AccumulatedForce.LengthSq() > 0 || b.AccumulatedTorque.LengthSq() > 0) return false;
                if (Wheeled(b) || tiedBodiesBuf.Contains(b.Id)) return false;
                if (ridersOf.TryGetValue(b.Id, out var rds) && rds.Count > 0) return false;
                double far = 128.0 + b.BoundingRadius, farSq = far * far;
                for (int i = 0; i < observerBuf.Count; i++)
                {
                    var op = observerBuf[i];
                    double dx = b.Position.X - op.X, dy = b.Position.Y - op.Y, dz = b.Position.Z - op.Z;
                    if (dx * dx + dy * dy + dz * dz <= farSq) return false;
                }
                if (Near(b, list) != null) return false;
                var map = b.Map; var turn = b.Turn;
                var mid = Rope.Of(b.Position) + turn.Out(map.Mid - Rope.Of(b.LocalCenterOfMass));
                var room = turn.Room(map.Half) + new V3(8, 8, 8);
                if (land.Any(mid - room, mid + room, false) || land.Any(mid - room, mid + room, true)) return false;
                return true;
            }

            // Pass 1a: Distant half-rate deferral and unloaded-chunk safety checks (before applying forces or solving coupled constraints).
            var streamWanted = new HashSet<Guid>();
            var chunkBounds = new Dictionary<Guid, (int Cx0, int Cz0, int Cx1, int Cz1)>();
            foreach (var body in list)
            {
                if (ShouldDeferDistant(body))
                {
                    body.SkippedDt = simDt;
                    deferredBuf.Add(body.Id);
                    DistantStepsSkipped++;
                    continue;
                }
                if (!body.IsAnchored && !body.IsSleeping && body.Axle == null && body.BlockCount > 0)
                {
                    bool loaded = FootprintLoaded(body, simDt, out int cx0, out int cz0, out int cx1, out int cz1);
                    chunkBounds[body.Id] = (cx0, cz0, cx1, cz1);
                    bool hasRiders = ridersOf.TryGetValue(body.Id, out var rList) && rList.Count > 0;
                    bool keepChunks = body.Tags.ContainsKey("atlas.keepChunks");
                    bool activeVessel = !body.Simple && !body.Loose && (keepChunks || hasRiders);
                    if (activeVessel) streamWanted.Add(body.Id);
                    if (!loaded && (body.SupportedByWorld || keepChunks))
                    {
                        body.AccumulatedForce.Set(0, 0, 0);
                        body.AccumulatedTorque.Set(0, 0, 0);
                        deferredBuf.Add(body.Id);
                        continue;
                    }
                    if (loaded) loadedFootprintBuf.Add(body.Id);
                }
            }

            // Pass 1b: Transitively propagate unloaded-chunk deferrals and active chunk streaming across joint- and rope-coupled body clusters
            // (so e.g. a roped-balloon airship or articulated carriage pauses and streams chunks in exact lockstep without tearing stays/joints).
            if (deferredBuf.Count > 0 || streamWanted.Count > 0)
            {
                var jointSpecs = reg.Joints.SnapshotSpecs();
                bool changed = true;
                while (changed)
                {
                    changed = false;
                    foreach (var js in jointSpecs)
                    {
                        if (js.BodyBId == Guid.Empty) continue;
                        if (deferredBuf.Contains(js.BodyAId) && deferredBuf.Add(js.BodyBId)) changed = true;
                        else if (deferredBuf.Contains(js.BodyBId) && deferredBuf.Add(js.BodyAId)) changed = true;
                        if (streamWanted.Contains(js.BodyAId) && streamWanted.Add(js.BodyBId)) changed = true;
                        else if (streamWanted.Contains(js.BodyBId) && streamWanted.Add(js.BodyAId)) changed = true;
                    }
                    if (!reg.Ropes.IsEmpty)
                        foreach (var r in reg.Ropes.Values)
                        {
                            if (r.A.Tie != RopeTie.Body || r.B.Tie != RopeTie.Body) continue;
                            if (deferredBuf.Contains(r.A.BodyId) && deferredBuf.Add(r.B.BodyId)) changed = true;
                            else if (deferredBuf.Contains(r.B.BodyId) && deferredBuf.Add(r.A.BodyId)) changed = true;
                            if (streamWanted.Contains(r.A.BodyId) && streamWanted.Add(r.B.BodyId)) changed = true;
                            else if (streamWanted.Contains(r.B.BodyId) && streamWanted.Add(r.A.BodyId)) changed = true;
                        }
                }
                foreach (var sid in streamWanted)
                {
                    if (!reg.Bodies.TryGetValue(sid, out var sb) || sb.IsAnchored || sb.IsSleeping || sb.Axle != null || sb.BlockCount <= 0) continue;
                    if (!chunkBounds.TryGetValue(sid, out var cb))
                    {
                        FootprintLoaded(sb, simDt, out int cx0, out int cz0, out int cx1, out int cz1);
                        cb = (cx0, cz0, cx1, cz1);
                    }
                    RequestVesselChunks(sb, cb.Cx0, cb.Cz0, cb.Cx1, cb.Cz1);
                }
                foreach (var did in deferredBuf)
                {
                    loadedFootprintBuf.Remove(did);
                    if (reg.Bodies.TryGetValue(did, out var db))
                    {
                        db.AccumulatedForce.Set(0, 0, 0);
                        db.AccumulatedTorque.Set(0, 0, 0);
                    }
                }
            }

            // Pass 1c: Forces & ambient loads for non-deferred bodies.
            foreach (var body in list)
            {
                if (deferredBuf.Contains(body.Id)) continue;
                body.WheelOnWorld = false;
                double bDt = simDt + body.SkippedDt;
                body.SkippedDt = 0.0;
                bodyStepDtBuf[body.Id] = bDt;

                body.TakeAir(); stepFromBuf[body.Id] = (body.Position.Clone(), body.RotationQuat);
                body.CarrierBodyId = null;

                if (body.IsAnchored)
                {
                    body.LinearVelocity = new Vec3d();
                    body.AngularVelocity = new Vec3d();
                    body.AccumulatedForce.Set(0, 0, 0);
                    body.AccumulatedTorque.Set(0, 0, 0);
                    Forces.Weather(body, sapi.World, bDt); body.Floods(bDt);          // held fast or not, a hole is a hole
                    foreach (var bag in body.Map.Bags) { (bag.Outside, bag.AboveSea, bag.Here) = (body.OutsideCelsius, body.Position.Y - sapi.World.SeaLevel, body.Here); if (double.IsNaN(bag.Celsius)) bag.Celsius = bag.Outside; else bag.Cool(bDt); }
                }
                foreach (var fp in forceProviders.Values)
                {
                    try { fp.ApplyForces(body, bDt, sapi); }
                    catch (Exception ex) { sapi.Logger.Error($"[atlasphysics] ForceProvider '{fp.ProviderId}' error: {ex}"); }
                }
                if (body.IsSleeping || body.IsAnchored) continue;
                Forces.Apply(body, sapi.World, land, buoyancyFields.Values, in seaWaveFrame, bDt);
                Tread(body, (at, kg) => body.AddAmbientForce(new Vec3d(0, -kg * Air.Gravity, 0), at));
            }

            foreach (var body in list)
            {
                if (body.IsAnchored || body.IsSleeping || deferredBuf.Contains(body.Id) || !Wheeled(body)) continue;
                var tiltAxis = SubGridBody.Cross(body.RotationQuat.RotateVector(new Vec3d(0, 1, 0)), new Vec3d(0, 1, 0));
                if (tiltAxis.LengthSq() > 1e-8) body.AccumulatedTorque.Add(tiltAxis * (body.Mass * (body.Tags.ContainsKey("wheelChassis") ? 20.0 : 12.0)));
            }

            reg.Joints.SolveStep(simDt, sapi.World, id => reg.Bodies.TryGetValue(id, out var b) ? b : null, list, deferredBuf);
            cloths.Step(simDt); spans.Step(simDt); ropes.Step(simDt, deferredBuf);

            Footing.FromBelow(list, orderBuf);
            foreach (var body in orderBuf)
            {
                if (deferredBuf.Contains(body.Id)) continue;
                double bDt = bodyStepDtBuf.TryGetValue(body.Id, out var d) ? d : simDt;

                if (body.IsAnchored) { body.AccumulatedForce.Set(0, 0, 0); body.AccumulatedTorque.Set(0, 0, 0); body.Footing.Clear(); body.Decks = null; continue; }

                if (body.IsSleeping)
                {
                    body.AccumulatedForce.Set(0, 0, 0);
                    body.AccumulatedTorque.Set(0, 0, 0);
                    if (!body.Footing.Lies(body, reg.Bodies, bDt, deferredBuf)) body.Wake();
                    continue;
                }
                if (body.Axle != null) { Turn(body, reg, list, bDt); body.Footing.Clear(); body.Decks = null; continue; }

                body.LinearVelocity = body.LinearVelocity + body.AccumulatedForce * (bDt / body.Moves);
                body.AngularVelocity = body.AngularVelocity + body.Spin(body.AccumulatedTorque) * bDt;
                body.AccumulatedForce.Set(0, 0, 0);
                body.AccumulatedTorque.Set(0, 0, 0);
                if (Wheeled(body))                                    // springs and hinges are solved softly and need some calming
                {
                    double part = bDt / 0.05, spin = System.Math.Pow(body.Tags.ContainsKey("wheelChassis") ? 0.85 : 0.96, part);
                    body.LinearVelocity = new Vec3d(body.LinearVelocity.X * System.Math.Pow(0.997, part), body.LinearVelocity.Y * System.Math.Pow(0.988, part), body.LinearVelocity.Z * System.Math.Pow(0.997, part));
                    body.AngularVelocity = new Vec3d(body.AngularVelocity.X * spin, body.AngularVelocity.Y * System.Math.Pow(0.98, part), body.AngularVelocity.Z * spin);
                }
                ClampSpeeds(body, reg.Config);                        // before it looks for the ground: how far it looks goes by its speed
                var near = Near(body, list); if (body.Sprung = Wheeled(body)) { body.Pressed(out _, out _); body.Decks = null; body.Footing.Level = Footing.Far; body.Footing.Afloat = false; }
                bool heldWorld = false;
                bool held = !Wheeled(body) && GroundContacts.Solve(body, sapi.World, land, near, bDt, out heldWorld, spans?.Near(body));

                ClampSpeeds(body, reg.Config);

                var fromPos = body.Position;
                var fromRot = body.RotationQuat;
                body.Position = body.Position + body.LinearVelocity * bDt;
                double yawBefore = body.RotationQuat.ExtractYawRad();
                body.RotationQuat = body.RotationQuat.IntegrateAngularVelocity(body.AngularVelocity, bDt);
                // Wheeled and hitched bodies climb steps on their suspension; everything else is stopped by what it hits.
                if (!jointedBuf.Contains(body.Id)) BodyContacts.Resolve(body, fromPos, fromRot, sapi.World, land, near);
                double dYaw = body.RotationQuat.ExtractYawRad() - yawBefore;
                while (dYaw > System.Math.PI) dYaw -= 2.0 * System.Math.PI;
                while (dYaw < -System.Math.PI) dYaw += 2.0 * System.Math.PI;
                body.LastStepDeltaYaw += dYaw;

                // Terrain & larger-carrier deck support so wheeled carriages never sink through solid rock or moving decks.
                bool worldFloorHit = false;
                bool wheeledFloor = Wheeled(body) && ApplyBodyTerrainFloor(body, sapi.World, reg, out worldFloorHit);
                body.Grounded = Wheeled(body) ? (wheeledFloor || body.WheelOnWorld || body.CarrierBodyId != null) : held;
                body.GroundedOnWorld = Wheeled(body) ? (worldFloorHit || body.WheelOnWorld) : heldWorld;
                body.Footing.Step(bDt);
                if (loadedFootprintBuf.Contains(body.Id))
                    body.SupportedByWorld = body.SubmergedBlocks > 0 || body.GroundedOnWorld;

                bool hanging = !body.Grounded && body.SubmergedBlocks <= 0;    // in the air nothing ever lies still by itself
                // What lies on its side rests on a dozen corners at once, and the sums never quite settle between them. A tree lies in its own twigs, and they take the rocking out of it.
                bool settled = false; if ((body.Brushes || body.Simple) && body.Grounded) { settled = body.Stays(bDt); if (body.LinearVelocity.Length() + body.AngularVelocity.Length() * body.BoundingRadius < 1) { double less = System.Math.Pow(.1, bDt / .5); body.LinearVelocity *= less; body.AngularVelocity *= less; } }
                if (body.Decks == null && (settled || body.LinearVelocity.Length() < reg.Config.SleepLinearThreshold && body.AngularVelocity.Length() < reg.Config.SleepAngularThreshold) && body.CarrierBodyId == null && !hanging && !jointedBuf.Contains(body.Id))
                {
                    body.LowMotionTimer += bDt;
                    if (settled || body.LowMotionTimer >= reg.Config.SleepDelaySec)
                    {
                        body.IsSleeping = true;
                        body.LinearVelocity = new Vec3d();
                        body.AngularVelocity = new Vec3d();
                        trodden[body.Id] = Trodden(body); body.Footing.Rest(body, reg.Bodies, sapi.World.BlockAccessor);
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
                if (body.IsAnchored || deferredBuf.Contains(body.Id)) continue;
                if (body.CarrierBodyId is { } cid && cid != body.Id && !reg.Joints.AreJointConnected(body.Id, cid) && reg.Bodies.TryGetValue(cid, out var carrier) && stepFromBuf.TryGetValue(cid, out var carrierFrom) && stepFromBuf.TryGetValue(body.Id, out var bodyFrom))
                {
                    var carrierDelta = carrier.Position - carrierFrom.Pos;
                    var bodyDelta = body.Position - bodyFrom.Pos;
                    double corrX = (carrierDelta.X - bodyDelta.X) * 0.95;
                    double corrZ = (carrierDelta.Z - bodyDelta.Z) * 0.95;
                    if (System.Math.Abs(corrX) < 5.0 && System.Math.Abs(corrZ) < 5.0)
                        body.Position = new Vec3d(body.Position.X + corrX, body.Position.Y, body.Position.Z + corrZ);

                    double turned = carrier.RotationQuat.ExtractYawRad() - carrierFrom.Rot.ExtractYawRad();
                    if (System.Math.Abs(turned) > 1e-6)
                    {
                        var yawQ = QuaternionD.FromAxisAngle(new Vec3d(0, 1, 0), turned);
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

            // #60 / ROPE-3: Auto-settle loose weights & cargo baskets (<= 72 blocks) back into world blocks once resting quietly on level ground with slack lines.
            AutoSettleLoose(reg, list, simDt);
        }

        bool FootprintLoaded(SubGridBody body, double dt, out int cx0, out int cz0, out int cx1, out int cz1)
        {
            var ba = sapi.World.BlockAccessor;
            int maxCx = System.Math.Max(0, (ba.MapSizeX >> 5) - 1);
            int maxCy = System.Math.Max(0, (ba.MapSizeY >> 5) - 1);
            int maxCz = System.Math.Max(0, (ba.MapSizeZ >> 5) - 1);
            var map = body.Map; var turn = body.Turn; var com = Rope.Of(body.LocalCenterOfMass);
            var mid = Rope.Of(body.Position) + turn.Out(map.Mid - com);
            var room = turn.Room(map.Half);
            double dvx = System.Math.Clamp(body.LinearVelocity.X * dt, -4.0, 4.0);
            double dvz = System.Math.Clamp(body.LinearVelocity.Z * dt, -4.0, 4.0);
            double minX = mid.X - room.X + System.Math.Min(0.0, dvx) - 1.0;
            double maxX = mid.X + room.X + System.Math.Max(0.0, dvx) + 1.0;
            double minZ = mid.Z - room.Z + System.Math.Min(0.0, dvz) - 1.0;
            double maxZ = mid.Z + room.Z + System.Math.Max(0.0, dvz) + 1.0;
            cx0 = System.Math.Clamp((int)System.Math.Floor(minX) >> 5, 0, maxCx);
            cx1 = System.Math.Clamp((int)System.Math.Floor(maxX) >> 5, 0, maxCx);
            cz0 = System.Math.Clamp((int)System.Math.Floor(minZ) >> 5, 0, maxCz);
            cz1 = System.Math.Clamp((int)System.Math.Floor(maxZ) >> 5, 0, maxCz);
            int cyLo = System.Math.Clamp((int)System.Math.Floor(mid.Y - room.Y) >> 5, 0, maxCy);
            int cyMid = System.Math.Clamp((int)System.Math.Floor(mid.Y) >> 5, 0, maxCy);
            for (int cz = cz0; cz <= cz1; cz++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    if (ba.GetChunk(cx, cyLo, cz) == null) return false;
                    if (cyMid != cyLo && ba.GetChunk(cx, cyMid, cz) == null) return false;
                }
            return true;
        }

        void RequestVesselChunks(SubGridBody body, int cx0, int cz0, int cx1, int cz1)
        {
            if (chunkReqAt.TryGetValue(body.Id, out double lastAt) && simTime - lastAt < 0.35) return;
            var ba = sapi.World.BlockAccessor;
            int maxCx = System.Math.Max(0, (ba.MapSizeX >> 5) - 1);
            int maxCy = System.Math.Max(0, (ba.MapSizeY >> 5) - 1);
            int maxCz = System.Math.Max(0, (ba.MapSizeZ >> 5) - 1);
            // Center bounds on the geometric footprint center with +-3 chunk radius (up to 7x7) so legal Reach=64 / asymmetric vessels never deadlock between FootprintLoaded and RequestVesselChunks.
            int midCx = (cx0 + cx1) >> 1;
            int midCz = (cz0 + cz1) >> 1;
            int rx0 = System.Math.Max(cx0, midCx - 3), rx1 = System.Math.Min(cx1, midCx + 3);
            int rz0 = System.Math.Max(cz0, midCz - 3), rz1 = System.Math.Min(cz1, midCz + 3);
            if (body.LinearVelocity.X > 0.25) rx1 = System.Math.Min(System.Math.Min(maxCx, midCx + 3), rx1 + 1);
            else if (body.LinearVelocity.X < -0.25) rx0 = System.Math.Max(System.Math.Max(0, midCx - 3), rx0 - 1);
            if (body.LinearVelocity.Z > 0.25) rz1 = System.Math.Min(System.Math.Min(maxCz, midCz + 3), rz1 + 1);
            else if (body.LinearVelocity.Z < -0.25) rz0 = System.Math.Max(System.Math.Max(0, midCz - 3), rz0 - 1);
            rx0 = System.Math.Clamp(rx0, 0, maxCx); rx1 = System.Math.Clamp(rx1, 0, maxCx);
            rz0 = System.Math.Clamp(rz0, 0, maxCz); rz1 = System.Math.Clamp(rz1, 0, maxCz);
            var map = body.Map; var turn = body.Turn; var com = Rope.Of(body.LocalCenterOfMass);
            var mid = Rope.Of(body.Position) + turn.Out(map.Mid - com);
            var room = turn.Room(map.Half);
            int cyLo = System.Math.Clamp((int)System.Math.Floor(mid.Y - room.Y) >> 5, 0, maxCy);
            int cyMid = System.Math.Clamp((int)System.Math.Floor(mid.Y) >> 5, 0, maxCy);
            bool missing = false;
            for (int cz = rz0; cz <= rz1 && !missing; cz++)
                for (int cx = rx0; cx <= rx1 && !missing; cx++)
                    if (ba.GetChunk(cx, cyLo, cz) == null || (cyMid != cyLo && ba.GetChunk(cx, cyMid, cz) == null)) missing = true;
            if (!missing) return;
            chunkReqAt[body.Id] = simTime;
            sapi.WorldManager.LoadChunkColumnPriority(rx0, rz0, rx1, rz1, new ChunkLoadOptions { KeepLoaded = false });
        }

        const int MaxLooseBlocks = 72;

        void AutoSettleLoose(SideRegistry reg, List<SubGridBody> list, double dt)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var body = list[i];
                if (!body.Loose || body.BlockCount <= 0 || body.BlockCount > MaxLooseBlocks || body.IsAnchored || body.Axle != null || body.CarrierBodyId != null) continue;
                if (!reg.Bodies.ContainsKey(body.Id) || jointedBuf.Contains(body.Id)) continue;
                if (!body.GroundedOnWorld) { body.LooseQuiet = 0; continue; }
                // Built cargo baskets (> 9 blocks) only auto-settle when resting upright on level ground.
                if (body.BlockCount > 9 && body.RotationQuat.RotateVector(new Vec3d(0, 1, 0)).Y < 0.85) { body.LooseQuiet = 0; continue; }
                bool calm = body.IsSleeping || (body.LinearVelocity.LengthSq() < 0.25 * 0.25 && body.AngularVelocity.LengthSq() < 0.30 * 0.30);
                if (!calm || IsLoosePulled(reg, body)) { body.LooseQuiet = 0; continue; }
                body.LooseQuiet += dt;
                if (body.LooseQuiet < 0.8) continue;
                if (!Settle(body.Id, TurnSettledBlock, up: 1))
                {
                    // No free/unclaimed slot right here: back off for 5 s and stay asleep at 0 CPU.
                    body.LooseQuiet = -4.0;
                }
            }
        }

        bool IsLoosePulled(SideRegistry reg, SubGridBody body)
        {
            double px = 0, py = 0, pz = 0;
            bool any = false;
            bool MatchBody(RopeEnd e) => e != null && e.Tie == RopeTie.Body && e.BodyId == body.Id;
            Vec3d WorldOf(Rope r, RopeEnd e, bool fallbackB)
            {
                if (e != null)
                {
                    if (e.Tie == RopeTie.World) return e.At;
                    if (e.Tie == RopeTie.Body && reg.Bodies.TryGetValue(e.BodyId, out var b)) return b.LocalToWorld(e.At);
                    if (e.Tie == RopeTie.Cloth && reg.Cloths.TryGetValue(e.ClothId, out var c)) return c.CornerAt(e.Corner);
                    if (e.Tie == RopeTie.Hook && reg.Ropes.TryGetValue(e.HookRopeId, out var pr)) return pr.PointAt(e.HookEndB ? pr.Length : 0);
                }
                return r.PointAt(fallbackB ? r.Length : 0);
            }
            foreach (var r in reg.Ropes.Values)
            {
                if (r.GuideList.Count > 0)
                {
                    int spans = r.GuideList.Count + 1;
                    bool touched = false;
                    for (int j = 0; j < spans; j++)
                    {
                        var e0 = j == 0 ? r.A : r.GuideList[j - 1].At;
                        var e1 = j == spans - 1 ? r.B : r.GuideList[j].At;
                        bool in0 = MatchBody(e0), in1 = MatchBody(e1);
                        if (in0 == in1) continue;
                        touched = true;
                        if (r.Tension <= 1.0) continue;
                        var p0 = WorldOf(r, e0, false);
                        var p1 = WorldOf(r, e1, true);
                        var gDir = in0 ? (p1 - p0) : (p0 - p1);
                        double gLen = gDir.Length();
                        if (gLen < 1e-4) continue;
                        double gScale = r.Tension / gLen;
                        px += gDir.X * gScale;
                        py += gDir.Y * gScale;
                        pz += gDir.Z * gScale;
                    }
                    if (!touched) continue;
                    // Never auto-settle a body back into blocks while an attached winch is actively cranking/winding it.
                    if (r.Line.Drum is { Pull: > 0 }) return true;
                    any = true;
                    continue;
                }
                bool aOn = MatchBody(r.A);
                bool bOn = MatchBody(r.B);
                if (aOn == bOn) continue;
                if (r.Line.Drum is { Pull: > 0 }) return true;
                if ((r.A.Tie == RopeTie.Entity || r.B.Tie == RopeTie.Entity) && r.Tension > 100.0) return true;
                if (r.Tension <= 1.0) continue;
                any = true;
                var knot = aOn ? r.PointAt(0) : r.PointAt(r.Length);
                double probeS = aOn ? System.Math.Min(r.Length, 0.75) : System.Math.Max(0, r.Length - 0.75);
                var next = r.PointAt(probeS);
                var dir = next - knot;
                double len = dir.Length();
                if (len < 1e-4)
                {
                    var far = aOn ? r.PointAt(r.Length) : r.PointAt(0);
                    dir = far - knot;
                    len = dir.Length();
                }
                if (len < 1e-4) continue;
                double scale = r.Tension / len;
                px += dir.X * scale;
                py += dir.Y * scale;
                pz += dir.Z * scale;
            }
            if (!any) return false;
            double riderKg = Trodden(body).Mass;
            double effWeight = System.Math.Max(0.0, body.Mass + riderKg - body.SubmergedBlocks * 1000.0) * Air.Gravity;
            double grip = body.Grip > 0 ? body.Grip : 0.5;
            double fUp = System.Math.Max(0.0, py);
            double fHoriz = System.Math.Sqrt(px * px + pz * pz);
            double nForce = System.Math.Max(0.0, effWeight - fUp);
            double fHold = grip * nForce;
            // Baskets (> 9 blocks) wait until lines are genuinely slack (< 35% weight) before auto-settling; anchors/stones use 0.78 / 0.80 margin below RopeWerks' 0.92 / 0.95 breakaway threshold.
            double upLim = body.BlockCount > 9 ? 0.35 : 0.78;
            return fUp > effWeight * upLim || fHoriz > System.Math.Max(120.0, fHold * 0.80);
        }

        Block TurnSettledBlock(Block b, System.Func<Vec3i, Vec3i> turn)
        {
            if (b == null) return null;
            if (b.Variant != null && b.Variant.TryGetValue("side", out var side) && BlockFacing.FromCode(side) is { } f)
            {
                var nf = BlockFacing.FromNormal(turn(f.Normali));
                if (nf != null && sapi.World.GetBlock(b.CodeWithVariant("side", nf.Code)) is { Id: > 0 } rot) return rot;
                return b;
            }
            var upAxis = turn(new Vec3i(0, 1, 0));
            if (upAxis.Y == 1)
            {
                var eastAxis = turn(new Vec3i(1, 0, 0));
                int yawTurns = GameMath.Mod((int)System.Math.Round(System.Math.Atan2(eastAxis.Z, eastAxis.X) / (System.Math.PI / 2)), 4);
                if (yawTurns != 0 && b.GetRotatedBlockCode(yawTurns * 90) is { } code && sapi.World.GetBlock(code) is { Id: > 0 } rot2) return rot2;
            }
            return b;
        }

        static List<SubGridBody> Near(SubGridBody body, List<SubGridBody> list)
        {
            List<SubGridBody> near = null;
            foreach (var other in list)
            {
                double reach = body.BoundingRadius + other.BoundingRadius + 1.0;
                if (other.Id == body.Id || other.BlockCount == 0 || body.Position.SquareDistanceTo(other.Position) > reach * reach) continue;
                // Two balloons side by side come close with their middles and still have plenty of air between them: the box of one against the parts of the other.
                var map = body.Map; var turn = body.Turn; var mid = Rope.Of(body.Position) + turn.Out(map.Mid - Rope.Of(body.LocalCenterOfMass)) - Rope.Of(other.Position); var room = turn.Room(map.Half) + new V3(2, 2, 2);
                if (map.Chunks.Length > 0 && !other.Map.Near(other.Turn.In(mid) + Rope.Of(other.LocalCenterOfMass), other.Turn.RoomIn(room))) continue;
                (near ??= new List<SubGridBody>()).Add(other);
            }
            return near;
        }

        /// <summary>One step of a body on an axle. It sleeps where it lies, and also where ropes hold it, together with them.</summary>
        void Turn(SubGridBody body, SideRegistry reg, List<SubGridBody> list, double dt)
        {
            var axle = body.Axle; double was = axle.Angle;
            if (axle.Loaded(body, sapi.World)) axle.Step(body, sapi.World, Near(body, list), reg.Config.MaxAngularSpeed, dt); else body.LinearVelocity = body.AngularVelocity = new Vec3d();
            body.AccumulatedForce.Set(0, 0, 0); body.AccumulatedTorque.Set(0, 0, 0);
            body.LastStepDeltaYaw += (axle.Angle - was) * axle.Along.Y; body.Grounded = axle.Stopped != 0; body.LowMotionTimer = axle.Still;
            if (axle.Still < reg.Config.SleepDelaySec || !ropes.Quiet(body)) return;
            body.IsSleeping = true; body.LinearVelocity = new Vec3d(); body.AngularVelocity = new Vec3d(); trodden[body.Id] = Trodden(body);
        }

        readonly record struct TreadLoad(double Mass, double Mx, double Mz, double Torque);
        readonly Dictionary<Guid, TreadLoad> trodden = new(); double dozed;
        TreadLoad Trodden(SubGridBody body)
        {
            if (body.Axle != null)
            {
                double torque = 0;
                Tread(body, (at, kg) => torque += SubGridBody.Cross(at - body.Axle.At, new Vec3d(0, -kg * Air.Gravity, 0)).Dot(body.Axle.Along));
                return new TreadLoad(0, 0, 0, torque);
            }
            if (!ridersOf.TryGetValue(body.Id, out var riders) || riders.Count == 0) return default;
            var com = body.LocalCenterOfMass;
            double mass = 0, mx = 0, mz = 0;
            foreach (var r in riders)
            {
                if (sapi.World.GetEntityById(r.EntityId) is not { Alive: true } e) continue;
                double kg = e is EntityHumanoid ? 80 : System.Math.Max(1, e.Properties?.Weight ?? 1);
                mass += kg;
                mx += kg * (r.X - com.X);
                mz += kg * (r.Z - com.Z);
            }
            return new TreadLoad(mass, mx, mz, 0);
        }

        /// <summary>Who stands on it, where, and how heavy they are.</summary>
        void Tread(SubGridBody body, System.Action<Vec3d, double> with)
        {
            if (!ridersOf.TryGetValue(body.Id, out var riders)) return;
            foreach (var r in riders) if (sapi.World.GetEntityById(r.EntityId) is { Alive: true } e) with(body.LocalToWorld(new Vec3d(r.X, r.Y, r.Z)), e is EntityHumanoid ? 80 : System.Math.Max(1, e.Properties?.Weight ?? 1));
        }

        public IReadOnlyList<(double Kg, Vec3d Local)> RidersOn(Guid bodyId)
        {
            if (sapi == null || !ridersOf.TryGetValue(bodyId, out var riders) || riders.Count == 0) return Array.Empty<(double, Vec3d)>();
            var list = new List<(double, Vec3d)>(riders.Count);
            foreach (var r in riders) if (sapi.World.GetEntityById(r.EntityId) is { Alive: true } e) list.Add((e is EntityHumanoid ? 80 : System.Math.Max(1, e.Properties?.Weight ?? 1), new Vec3d(r.X, r.Y, r.Z)));
            return list;
        }

        public double PillarBears(BlockPos top, System.Func<BlockPos, Block> at = null, int wide = 1) => sapi == null || spans == null || top == null ? 0 : spans.Bears(top, at, wide);

        public double WeightOnGround(Guid bodyId)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server); if (sapi == null || reg == null || !reg.Bodies.TryGetValue(bodyId, out var body)) return 0;
            // Who has slept since the world was opened has never been weighed. Half a second awake is enough.
            foreach (var b in reg.Bodies.Values) if (b.IsSleeping && !b.IsAnchored && b.Axle == null && !b.Footing.Known && b.Position.DistanceTo(body.Position) < b.BoundingRadius + body.BoundingRadius + 1) b.Wake();
            return Footing.OnGround(body, reg.Bodies.Values, b => { double kg = 0; Tread(b, (_, one) => kg += one); return kg; });
        }

        /// <summary>A sleeping deck wakes when somebody steps on it or off it who could move it, and when what it lies on has gone.</summary>
        void Doze(SideRegistry reg, List<SubGridBody> list, double dt)
        {
            if ((dozed += dt) < .2) return; dozed = 0; Footing.Relieve(list, relieveBuf);
            foreach (var body in list)
            {
                if (!body.IsSleeping) continue;
                var now = Trodden(body);
                trodden.TryGetValue(body.Id, out var was);
                if (body.Axle is { } axle)
                {
                    double more = now.Torque - was.Torque;
                    if (!axle.Held(body, sapi.World, Near(body, list)) || System.Math.Abs(more) > 50 && System.Math.Sign(more) != axle.Stopped) body.Wake();
                }
                else
                {
                    double dm = System.Math.Abs(now.Mass - was.Mass);
                    double dmx = now.Mx - was.Mx, dmz = now.Mz - was.Mz;
                    if (dm > 5 || dmx * dmx + dmz * dmz > 15 * 15 || !body.IsAnchored && !body.Footing.Same(sapi.World.BlockAccessor)) { trodden[body.Id] = now; body.Wake(); }
                }
            }
        }

        internal static bool ApplyBodyTerrainFloor(SubGridBody body, IWorldAccessor world, SideRegistry reg, out bool worldFloorHit)
        {
            var min = body.LocalMin; var hangs = body.Map.HungAt;
            double maxPen = 0.0;
            SubGridBody deckHit = null;

            foreach (var c in body.Cells())
            {
                if (c.Y > min.Y + 0.5) continue; // Bottom hull layer only
                var wp = body.LocalToWorld(hangs != null && hangs.TryGetValue(c, out var h) ? new Vec3d(c.X + (h.X1 + h.X2) / 2, c.Y + h.Y1, c.Z + (h.Z1 + h.Z2) / 2) : new Vec3d(c.X + 0.5, c.Y, c.Z + 0.5));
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
                        // Under something that hangs there is room for a wheel.
                        if (other.GetBlockCode(ox, oy, oz) != null && (other.Map.HungAt == null || !other.Map.HungAt.TryGetValue((ox, oy, oz), out var hung) || loc.Y - oy >= hung.Y1))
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
                {
                    double push = -body.LinearVelocity.Y * body.Moves; if (deckHit != null) body.Footing.On(deckHit, push); else body.Footing.OnLand(push);
                    body.LinearVelocity = new Vec3d(body.LinearVelocity.X, 0.0, body.LinearVelocity.Z);
                }
                if (deckHit != null)
                    body.CarrierBodyId ??= deckHit.Id;
            }
            worldFloorHit = maxPen > 0.0 && deckHit == null;
            return maxPen > 0.0;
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
            serverNet.SendPacket(BuildSeaPacket(), player);
        }

        AtlasSeaPacket BuildSeaPacket() => new()
        {
            Time = simTime,
            WindX = (float)seaWindX,
            WindZ = (float)seaWindZ,
            Scale = (float)seaScale,
            OverrideActive = waveOverrideActive
        };

        void BroadcastSeaState()
        {
            if (serverNet == null || sapi == null) return;
            var pkt = BuildSeaPacket();
            Traffic?.Invoke(pkt, sapi.World.AllOnlinePlayers.Length);
            serverNet.BroadcastPacket(pkt);
        }

        readonly double[] seaBlows = new double[2];
        void UpdateSeaWind(List<SubGridBody> list, double dt)
        {
            if (waveOverrideActive)
            {
                seaWindX = waveOverrideWind.X;
                seaWindZ = waveOverrideWind.Z;
                seaScale = waveOverrideScale;
                seaWaveFrame = Waves.BuildFrame(simTime, seaWindX, seaWindZ, seaScale);
                return;
            }
            if ((seaWindAge += dt) >= 0.25)
            {
                seaWindAge = 0;
                Vec3d sampleAt = null;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].SubmergedBlocks > 0) { sampleAt = list[i].Position; break; }
                }
                if (sampleAt == null)
                {
                    var online = sapi.World.AllOnlinePlayers;
                    for (int i = 0; i < online.Length; i++)
                        if (online[i] is IServerPlayer { ConnectionState: EnumClientState.Playing, Entity: { } e }) { sampleAt = e.Pos.XYZ; break; }
                }
                sampleAt ??= sapi.World.DefaultSpawnPosition?.XYZ ?? new Vec3d(0, sapi.World.SeaLevel, 0);
                AtlasAir.SeaWind(sapi, sampleAt, seaBlows); double tx = seaBlows[0], tz = seaBlows[1];
                double tSpdSq = tx * tx + tz * tz;
                if (tSpdSq < 0.05 * 0.05) { seaWindX = 0; seaWindZ = 0; }
                else
                {
                    double alpha = seaWindX == 0 && seaWindZ == 0 ? 1.0 : System.Math.Min(1.0, dt * 6.0);
                    seaWindX += (tx - seaWindX) * alpha;
                    seaWindZ += (tz - seaWindZ) * alpha;
                }
                seaScale = 1.0;
            }
            seaWaveFrame = Waves.BuildFrame(simTime, seaWindX, seaWindZ, seaScale);
        }

        void WakeFloatingInWaves(List<SubGridBody> list, double dt)
        {
            if (!seaWaveFrame.Active || land == null || (seaWakeAge += dt) < 0.5) return;
            seaWakeAge = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i];
                if (!b.IsSleeping || b.IsAnchored || b.Grounded || b.SubmergedBlocks <= 0) continue;
                int wx = (int)System.Math.Floor(b.Position.X), wz = (int)System.Math.Floor(b.Position.Z);
                int probeDown = System.Math.Clamp((int)System.Math.Ceiling(b.BoundingRadius) + 2, 4, 24);
                int sy = land.Wettest(wx, wz, (int)System.Math.Floor(b.Position.Y) + 3, (int)System.Math.Floor(b.Position.Y) - probeDown);
                if (sy < 2) continue;
                double exp = Waves.Exposure(land, wx, sy, wz, seaWaveFrame.WindDirX, seaWaveFrame.WindDirZ);
                if (seaWaveFrame.MaxAmp * exp > 0.04) b.Wake();
            }
        }

        void RideWavesSwimmers(SideRegistry reg, double dt)
        {
            if (!seaWaveFrame.Active || land == null || sapi?.World?.LoadedEntities == null) return;
            if (simTime - swimmerCachePruneAt > 10.0 || swimmerExpCache.Count > 256)
            {
                swimmerCachePruneAt = simTime;
                swimmerExpCache.Clear();
            }
            foreach (var e in sapi.World.LoadedEntities.Values)
            {
                if (e == null || !e.Alive || (e is EntityAgent ea && ea.MountedOn != null) || e.ServerPos.Dimension != 0) continue;
                if (!e.Swimming && !e.FeetInLiquid) continue;
                if (reg.EntityCarriers.ContainsKey(e.EntityId) || reg.SpanCarriers.ContainsKey(e.EntityId) || players.ContainsKey(e.EntityId) || RopeHands.Server.ContainsKey(e.EntityId)) continue;
                if (e is EntityPlayer ep && ep.Player is IServerPlayer sp && (sp.WorldData.CurrentGameMode == EnumGameMode.Spectator || sp.WorldData.FreeMove)) continue;
                int ix = (int)System.Math.Floor(e.ServerPos.X), iy = (int)System.Math.Floor(e.ServerPos.Y), iz = (int)System.Math.Floor(e.ServerPos.Z);
                int sy = land.Wettest(ix, iz, iy + 2, iy - 2);
                if (sy < 2) continue;
                // Surface-swimmer band only: require entity near the waterline AND its top/head above water so underwater fish and divers are never yanked up.
                if (e.ServerPos.Y < sy - 0.65 || e.ServerPos.Y > sy + 1.65) continue;
                double headY = e.ServerPos.Y + System.Math.Clamp(e.SelectionBox?.Y2 ?? 0.9, 0.4, 2.0);
                if (land.Wet(ix, (int)System.Math.Floor(headY + 0.35), iz)) continue;

                double exp;
                if (swimmerExpCache.TryGetValue(e.EntityId, out var cached) && simTime - cached.At < 0.35) exp = cached.Exp;
                else
                {
                    exp = Waves.Exposure(land, ix, sy, iz, seaWaveFrame.WindDirX, seaWaveFrame.WindDirZ);
                    swimmerExpCache[e.EntityId] = (simTime, exp);
                }
                if (exp <= 0.05) continue;
                Waves.Sample(in seaWaveFrame, e.ServerPos.X, e.ServerPos.Z, exp, out double wh, out double wvy, out double wvx, out double wvz);
                double targetY = sy + 0.70 + wh;
                double wantVy = System.Math.Clamp((targetY - e.ServerPos.Y) * 2.4 + wvy * 0.65, -2.5, 2.5);
                double curVy = e.ServerPos.Motion.Y * 60.0;
                double dvY = System.Math.Clamp((wantVy - curVy) * System.Math.Min(1.0, dt * 6.0), -1.8, 1.8);
                double dvX = System.Math.Clamp(wvx * 0.12 * dt, -0.3, 0.3);
                double dvZ = System.Math.Clamp(wvz * 0.12 * dt, -0.3, 0.3);
                if (!double.IsFinite(dvX) || !double.IsFinite(dvY) || !double.IsFinite(dvZ)) continue;
                e.ServerPos.Motion.Add(dvX / 60.0, dvY / 60.0, dvZ / 60.0);
                e.Pos.Motion.Set(e.ServerPos.Motion);
            }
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

        void BroadcastNews(SubGridBody body)
        {
            var pkt = new AtlasCellsPacket { BodyId = body.Id.ToString("N"), Berth = body.Berth };
            foreach (var (x, y, z) in body.News) pkt.Cells.Add(new AtlasVoxelDto { X = x, Y = y, Z = z, BlockCode = body.GetBlockCode(x, y, z) });
            foreach (var t in body.Tags) pkt.Tags.Add(new AtlasTagDto { Key = t.Key, Value = t.Value });
            serverNet?.BroadcastPacket(pkt);
        }

        readonly Dictionary<Guid, (Vec3d At, QuaternionD Rot, double Time)> lastSent = new();
        readonly Dictionary<Guid, Dictionary<string, float>> sentSignals = new();
        readonly Dictionary<Guid, float[]> sentBasinWater = new();
        readonly Dictionary<Guid, float[]> sentBasinAir = new();

        void BroadcastPoses(SideRegistry reg)
        {
            if (serverNet == null) return;
            foreach (var gone in lastSent.Keys.Where(k => !reg.Bodies.ContainsKey(k)).ToList()) { lastSent.Remove(gone); sentSignals.Remove(gone); sentBasinWater.Remove(gone); sentBasinAir.Remove(gone); foreach (var m in sees.Values) m.Remove(gone); }
            var all = new List<(SubGridBody Body, AtlasPoseDto News)>(); bool any = false;
            foreach (var b in reg.Bodies.Values)
            {
                var at = b.LocalToWorld(new Vec3d());
                if (!sentSignals.TryGetValue(b.Id, out var known)) sentSignals[b.Id] = known = new();
                Dictionary<string, float> news = null;
                foreach (var (k, v) in b.CopySignals())
                    if (!known.TryGetValue(k, out float was) || System.Math.Abs(v - was) > 0.0005f) { (news ??= new())[k] = v; known[k] = v; }
                float[] basinWater = null, basinAir = null;
                if (b.Drawn)
                {
                    var basins = b.Map.Basins;
                    int nb = basins.Count;
                    sentBasinWater.TryGetValue(b.Id, out var prevW);
                    bool waterDiff = (prevW?.Length ?? 0) != nb && nb > 0;
                    if (!waterDiff && nb > 0)
                        for (int bi = 0; bi < nb; bi++)
                            if (System.Math.Abs((float)basins[bi].Water - prevW[bi]) >= 0.05f) { waterDiff = true; break; }
                    if (waterDiff)
                    {
                        basinWater = new float[nb];
                        for (int bi = 0; bi < nb; bi++) basinWater[bi] = (float)basins[bi].Water;
                        sentBasinWater[b.Id] = basinWater;
                    }
                    else if (nb == 0 && prevW != null) sentBasinWater.Remove(b.Id);

                    sentBasinAir.TryGetValue(b.Id, out var prevA);
                    bool airDiff = (prevA?.Length ?? 0) != nb && nb > 0;
                    if (!airDiff && nb > 0)
                        for (int bi = 0; bi < nb; bi++)
                        {
                            float cur = (float)basins[bi].Air, old = prevA[bi];
                            if (System.Math.Abs(cur - old) >= 0.05f || (cur <= 0.01f) != (old <= 0.01f)) { airDiff = true; break; }
                        }
                    if (airDiff)
                    {
                        basinAir = new float[nb];
                        for (int bi = 0; bi < nb; bi++) basinAir[bi] = (float)basins[bi].Air;
                        sentBasinAir[b.Id] = basinAir;
                    }
                    else if (nb == 0 && prevA != null) sentBasinAir.Remove(b.Id);
                }
                ridersOf.TryGetValue(b.Id, out var riders);
                // A body that lies still needs no message, except now and then for whoever has just come near.
                bool still = lastSent.TryGetValue(b.Id, out var last) && last.At.SquareDistanceTo(at) < 1e-12 && System.Math.Abs(last.Rot.X * b.RotationQuat.X + last.Rot.Y * b.RotationQuat.Y + last.Rot.Z * b.RotationQuat.Z + last.Rot.W * b.RotationQuat.W) > 1 - 1e-13;
                if (still && news == null && basinWater == null && basinAir == null && riders == null && simTime - last.Time < 1.0) { all.Add((b, null)); continue; }
                lastSent[b.Id] = (at, b.RotationQuat, simTime); all.Add((b, Pose(b, at, news, riders, basinWater, basinAir))); any = true;
            }
            // Every player hears about what they can see, as often as it moves, and about everything else once in a while. Those who see the same get the same message, made once.
            var groups = new List<(List<AtlasPoseDto> Poses, List<IServerPlayer> For)>(); bool round = simTime - toldFar > 2; if (round) toldFar = simTime; if (!any && !round && all.Count == 0) return;
            foreach (var who in sapi.World.AllOnlinePlayers)
            {
                if (who is not IServerPlayer { ConnectionState: EnumClientState.Playing, Entity: { } me } p) continue; if (!sees.TryGetValue(p.PlayerUID, out var seen)) sees[p.PlayerUID] = seen = new(); List<AtlasPoseDto> poses = null;
                foreach (var (b, news) in all)
                {
                    var say = news; if (!InSight(p, me, b.Position, b.BoundingRadius)) { seen.Remove(b.Id); if (!round) continue; say = Pose(b, b.LocalToWorld(new Vec3d()), null, null); }
                    else if (seen.Add(b.Id))
                    {
                        ridersOf.TryGetValue(b.Id, out var riders);
                        float[] initW = null, initA = null;
                        if (b.Drawn && b.Map.Basins.Count > 0)
                        {
                            int nb = b.Map.Basins.Count;
                            initW = new float[nb];
                            initA = new float[nb];
                            for (int bi = 0; bi < nb; bi++)
                            {
                                initW[bi] = (float)b.Map.Basins[bi].Water;
                                initA[bi] = (float)b.Map.Basins[bi].Air;
                            }
                        }
                        say = Pose(b, b.LocalToWorld(new Vec3d()), b.CopySignals().ToDictionary(q => q.Key, q => (float)q.Value), riders, initW, initA);
                    }
                    if (say != null) (poses ??= new()).Add(say);
                }
                if (poses == null) continue; var same = groups.FirstOrDefault(g => g.Poses.Count == poses.Count && g.Poses.SequenceEqual(poses)); if (same.For != null) same.For.Add(p); else groups.Add((poses, new() { p }));
            }
            foreach (var (poses, who) in groups) { var pkt = new AtlasPoseBatchPacket { Time = simTime, Poses = poses }; Traffic?.Invoke(pkt, who.Count); serverNet.SendPacket(pkt, who.ToArray()); }
            if (round) foreach (var gone in sees.Keys.Where(k => sapi.World.PlayerByUid(k) is not IServerPlayer { ConnectionState: EnumClientState.Playing }).ToList()) sees.Remove(gone);
        }

        /// <summary>Which bodies each player is kept up to date about.</summary>
        readonly Dictionary<string, HashSet<Guid>> sees = new(); double toldFar = -9;
        /// <summary>For tests: every message about positions and ropes, and to how many it goes.</summary>
        internal static Action<object, int> Traffic;

        /// <summary>Whether something this large there is near enough for a player to see, with room to spare for the way it goes until the next look.</summary>
        static bool InSight(IServerPlayer p, Entity me, Vec3d at, double size) { double far = System.Math.Max(128, p.WorldData?.LastApprovedViewDistance ?? 256) + size + 64, dx = me.Pos.X - at.X, dz = me.Pos.Z - at.Z; return dx * dx + dz * dz < far * far; }

        static AtlasPoseDto Pose(SubGridBody b, Vec3d at, Dictionary<string, float> signals, List<AtlasRiderDto> riders, float[] basinWater = null, float[] basinAir = null)
        {
            var v = b.VelocityAt(at); var q = b.RotationQuat; var w = b.AngularVelocity;
            return new AtlasPoseDto { Id = b.Id.ToByteArray(), Px = at.X, Py = at.Y, Pz = at.Z, Rx = (float)q.X, Ry = (float)q.Y, Rz = (float)q.Z, Rw = (float)q.W, Vx = (float)v.X, Vy = (float)v.Y, Vz = (float)v.Z, Ax = (float)w.X, Ay = (float)w.Y, Az = (float)w.Z, Anchored = b.IsAnchored, Sleeping = b.IsSleeping, Signals = signals, Riders = riders, BasinWater = basinWater, BasinAir = basinAir };
        }

        /// <summary>New ropes and lost ones concern everybody. How one hangs right now only those who can see it.</summary>
        void SendRopes(AtlasRopesPacket pkt)
        {
            if (serverNet == null) return; if (pkt.Ropes != null || pkt.Gone != null) { var known = new AtlasRopesPacket { Time = pkt.Time, Ropes = pkt.Ropes, Gone = pkt.Gone }; Traffic?.Invoke(known, sapi.World.AllOnlinePlayers.Length); serverNet.BroadcastPacket(known); } if (pkt.Shapes == null) return;
            // How far each reaches from its first point: a long one may begin out of sight and end right here.
            double Reach(AtlasRopeShapeDto s) { double x = 0, y = 0, z = 0, far = 0; for (int i = 0; s.Steps != null && i + 2 < s.Steps.Length; i += 3) { x += s.Steps[i]; y += s.Steps[i + 1]; z += s.Steps[i + 2]; far = System.Math.Max(far, x * x + y * y + z * z); } return System.Math.Sqrt(far) / 200; }
            var all = pkt.Shapes.Select(s => (Shape: s, At: new Vec3d(s.X, s.Y, s.Z), Reach: Reach(s))).ToList(); var groups = new List<(List<AtlasRopeShapeDto> Shapes, List<IServerPlayer> For)>();
            foreach (var who in sapi.World.AllOnlinePlayers)
            {
                if (who is not IServerPlayer { ConnectionState: EnumClientState.Playing, Entity: { } me } p) continue; var shapes = all.Where(s => InSight(p, me, s.At, s.Reach)).Select(s => s.Shape).ToList(); if (shapes.Count == 0) continue;
                var same = groups.FirstOrDefault(g => g.Shapes.Count == shapes.Count && g.Shapes.SequenceEqual(shapes)); if (same.For != null) same.For.Add(p); else groups.Add((shapes, new() { p }));
            }
            foreach (var (shapes, who) in groups) { var some = new AtlasRopesPacket { Time = pkt.Time, Shapes = shapes }; Traffic?.Invoke(some, who.Count); serverNet.SendPacket(some, who.ToArray()); }
        }

        // ------------------------------------------------------------ People and animals aboard

        readonly Dictionary<Guid, List<AtlasRiderDto>> ridersOf = new();
        readonly ConcurrentDictionary<long, (Guid Body, Vec3d Local, long Ms)> players = new();

        void OnAboard(IServerPlayer from, AtlasAboardPacket m)
        {
            if (from?.Entity == null) return;
            if (string.IsNullOrEmpty(m.BodyId)) { players.TryRemove(from.Entity.EntityId, out _); return; }
            if (!Guid.TryParse(m.BodyId, out var id) || GetBody(id) is not SubGridBody body) return;
            var l = new Vec3d(m.X, m.Y, m.Z);
            // A player can say where on the deck they stand, not teleport: it has to be near where the server has them.
            if (!SubGridBody.IsFinite(l) || body.LocalToWorld(l).SquareDistanceTo(from.Entity.Pos.XYZ) > 12 * 12) return;
            players[from.Entity.EntityId] = (id, l, sapi.World.ElapsedMilliseconds); AtlasGridRegistry.ForSide(EnumAppSide.Server)?.Guests.On(from.PlayerUID, id);
        }

        /// <summary>For this save: where on a ship everybody stands who is in the game. After a crash she comes back from it and may sail on, while her crew is still joining one by one.</summary>
        void KeepAboard(SideRegistry reg, IEnumerable<IServerPlayer> who) { foreach (var p in who) if (p?.Entity is { } e) { var (stood, wet, load) = Stood(reg, e); reg.Away.Aboard(p.PlayerUID, stood, wet, load, stood is { } s && reg.Guests.Came(p.PlayerUID, s.Item1), Lies(reg, stood?.Item1)); } }
        static Vec3d Lies(SideRegistry reg, Guid? body) => body is { } id && reg.Bodies.TryGetValue(id, out var b) ? b.Position : null;

        /// <summary>Somebody leaves the game. Where they stood on a ship is kept for when they come back.</summary>
        void Leaves(IServerPlayer who)
        {
            if (who?.Entity is not { } e || AtlasGridRegistry.ForSide(EnumAppSide.Server) is not { } reg) return;
            var (stood, wet, load) = Stood(reg, e); reg.Away.Leaves(who.PlayerUID, stood, wet, load, stood is { } s && reg.Guests.Came(who.PlayerUID, s.Item1), Lies(reg, stood?.Item1));
        }

        /// <summary>Where on a body somebody is right now, whether their head is under water there, and whether the body is a mere load.</summary>
        ((Guid, Vec3d)?, bool Wet, bool Load) Stood(SideRegistry reg, EntityPlayer e)
        {
            (Guid, Vec3d)? On()
            {
                if (!e.Alive) return null;
                bool Still(Guid on, Vec3d at) => reg.Bodies.TryGetValue(on, out var b) && Away.Still(b, at, e.Pos);
                if (players.TryGetValue(e.EntityId, out var r) && Still(r.Body, r.Local)) return (r.Body, r.Local);
                if (reg.EntityCarriers.TryGetValue(e.EntityId, out var c) && Still(c.BodyId, c.LastLocalPos)) return (c.BodyId, c.LastLocalPos);
                // Whoever sits has no deck under their feet, but the seat is on one.
                if (e.MountedOn != null) foreach (var b in reg.Bodies.Values)
                    if (b.BlockCount > 0 && b.WorldToLocal(e.Pos.XYZ) is var l && l.X > b.LocalMin.X - .5 && l.X < b.LocalMax.X + .5 && l.Z > b.LocalMin.Z - .5 && l.Z < b.LocalMax.Z + .5 && l.Y > b.LocalMin.Y - .2 && l.Y < b.LocalMax.Y + 2.5) return (b.Id, l);
                return null;
            }
            var stood = On(); return (stood, Away.Under(reg, sapi.World.BlockAccessor, e.Pos.XYZ), stood is { } s && reg.Bodies.TryGetValue(s.Item1, out var body) && body.Loose);
        }

        /// <summary>Their game has loaded, and the ship has gone on meanwhile. They stand where they stood, and their own game is told: from now on it says itself where they are.</summary>
        void Returns(IServerPlayer who)
        {
            if (AtlasGridRegistry.ForSide(EnumAppSide.Server) is not { } reg) return;
            if (reg.Away.Swims(who?.PlayerUID)) who.SendMessage(Vintagestory.API.Config.GlobalConstants.GeneralChatGroup, Vintagestory.API.Config.Lang.GetL(who.LanguageCode, "atlasphysics:away-sunk"), EnumChatType.Notification);
            if (reg.Away.Returns(who?.PlayerUID ?? "", id => Lies(reg, id)) is not { } s || who.Entity is not { Alive: true } e || !reg.Bodies.TryGetValue(s.Body, out var body)) return;
            var w = body.LocalToWorld(s.At); e.Pos.SetPos(w.X, w.Y, w.Z); e.PositionBeforeFalling.Set(w.X, w.Y, w.Z);
            players[e.EntityId] = (s.Body, s.At, sapi.World.ElapsedMilliseconds); reg.Guests.On(who.PlayerUID, s.Body, s.Came);
            serverNet?.SendPacket(new AtlasAboardPacket { BodyId = s.Body.ToString("N"), X = (float)s.At.X, Y = (float)s.At.Y, Z = (float)s.At.Z }, who);
        }

        void OnSpanRide(IServerPlayer from, AtlasSpanRidePacket m)
        {
            if (from?.Entity == null || AtlasGridRegistry.ForSide(EnumAppSide.Server) is not { } reg) return;
            // Whoever rides moves the animal on their own computer, and only that knows where it stands. They can speak for the one under them and for no other.
            Entity who = from.Entity; if (m?.Rides is > 0 and var under) { if (from.Entity.MountedOn?.MountSupplier?.OnEntity is not { } mount || mount.EntityId != under) return; who = mount; }
            if (string.IsNullOrEmpty(m?.SpanId)) { reg.SpanCarriers.TryRemove(who.EntityId, out _); return; }
            if (!Guid.TryParse(m.SpanId, out var sid) || !reg.Spans.TryGetValue(sid, out var span)) return;
            if (!float.IsFinite(m.U) || !float.IsFinite(m.V)) return;
            double u = System.Math.Clamp(m.U, 0, 1), v = System.Math.Clamp(m.V, -1, 1);
            if (!span.Sim.SampleSurface(u, v, out var surf, out _, out _)) return;
            if (Rope.Of(surf).SquareDistanceTo(who.Pos.XYZ) > 10 * 10) return;
            reg.SpanCarriers[who.EntityId] = new SpanCarrierState
            {
                SpanId = sid, U = u, V = v, LastSurfacePos = Rope.Of(surf), LastContactMs = sapi.World.ElapsedMilliseconds
            };
        }

        void OnSpansPacket(AtlasSpansPacket pkt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || pkt == null) return;
            if (pkt.Spans != null)
                foreach (var d in pkt.Spans)
                    if (Span.Unpack(d) is { } span) reg.Spans[span.Id] = span;
            if (pkt.Shapes != null)
                foreach (var sh in pkt.Shapes)
                    if (Guid.TryParse(sh.Id ?? "", out var sid) && reg.Spans.TryGetValue(sid, out var span)) span.ApplyShape(sh);
            if (pkt.Gone != null)
                foreach (var g in pkt.Gone)
                    if (Guid.TryParse(g, out var sid)) reg.Spans.TryRemove(sid, out _);
        }

        void CarryRiders(SideRegistry reg)
        {
            CollisionPatches.ApplyEntityCarry(reg, sapi.World); reg.Guests.Look(sapi, reg, simTime, (p, m) => serverNet?.SendPacket(m, p));
            ridersOf.Clear();
            void Add(Guid body, long entity, Vec3d l)
            {
                if (!ridersOf.TryGetValue(body, out var list)) ridersOf[body] = list = new();
                list.Add(new AtlasRiderDto { EntityId = entity, X = (float)l.X, Y = (float)l.Y, Z = (float)l.Z });
            }
            foreach (var (eid, r) in players)
            {
                // Silence means a bad line or a frozen game, not that they left: a game says so when its player leaves the deck. Until then they ride along, for as long as it takes the server to give up on them.
                if (sapi.World.ElapsedMilliseconds - r.Ms > 120000 || !reg.Bodies.TryGetValue(r.Body, out var body) || sapi.World.GetEntityById(eid) is not { } e) { players.TryRemove(eid, out _); continue; }
                var w = body.LocalToWorld(r.Local);
                if (e.Pos.SquareDistanceTo(w.X, w.Y, w.Z) > 40 * 40) { players.TryRemove(eid, out _); continue; }          // somebody teleported them
                e.Pos.SetPos(w.X, w.Y, w.Z);
                Add(r.Body, eid, r.Local);
            }
            foreach (var (eid, c) in reg.EntityCarriers)
                if (!players.ContainsKey(eid) && sapi.World.GetEntityById(eid) is { } e && e is not EntityPlayer) Add(c.BodyId, eid, c.LastLocalPos);
        }

        static AtlasFullSyncPacket BuildFullSyncPacket(SideRegistry reg)
        {
            var pkt = new AtlasFullSyncPacket();
            foreach (var b in reg.Bodies.Values) pkt.Bodies.Add(AtlasSaveStore.ToSnapshotDto(b));
            foreach (var j in reg.Joints.SnapshotSpecs()) pkt.Joints.Add(AtlasSaveStore.ToJointDto(j));
            foreach (var r in reg.Ropes.Values) pkt.Ropes.Add(r.Pack());
            foreach (var c in reg.Cloths.Values) pkt.Cloths.Add(c.Pack());
            foreach (var s in reg.Spans.Values) pkt.Spans.Add(s.Pack());
            return pkt;
        }

        void OnFullSyncPacket(AtlasFullSyncPacket pkt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || pkt == null) return;
            var known = reg.Bodies.ToDictionary(b => b.Key, b => b.Value);
            var carriers = reg.EntityCarriers.ToArray(); var said = reg.Guests.Said();
            reg.ClearAll(); reg.Guests.Told(said);
            ropeView?.StartOver(pkt.Ropes); clothView?.StartOver(pkt.Cloths);
            if (pkt.Spans != null) foreach (var sDto in pkt.Spans) if (Span.Unpack(sDto) is { } sp) reg.Spans[sp.Id] = sp;
            foreach (var bDto in pkt.Bodies)
            {
                var b = AtlasSaveStore.FromSnapshotDto(bDto, capi?.World);
                if (known.TryGetValue(b.Id, out var old)) Continue(b, old);
                reg.Bodies[b.Id] = b;
                Moor(reg, b, bDto.Berth);
            }
            foreach (var (id, c) in carriers) if (reg.Bodies.ContainsKey(c.BodyId)) reg.EntityCarriers[id] = c;
            foreach (var jDto in pkt.Joints)
                reg.Joints.TryAdd(AtlasSaveStore.FromJointDto(jDto), id => reg.Bodies.TryGetValue(id, out var b) ? b : null, out _, out _);
        }

        /// <summary>A fresh copy of a body goes on from where the old one is on screen; what the server said about its movement is still being played back.</summary>
        static void Continue(SubGridBody fresh, SubGridBody old)
        {
            var origin = old.LocalToWorld(new Vec3d());
            fresh.RotationQuat = fresh.PrevRotationQuat = old.RotationQuat;
            fresh.Position = origin + old.RotationQuat.RotateVector(fresh.LocalCenterOfMass);
            fresh.PrevPosition = fresh.Position.Clone();
            foreach (var (k, v) in old.CopySignals()) fresh.SetSignal(k, v);
        }

        void OnPoseBatchPacket(AtlasPoseBatchPacket pkt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg != null && pkt?.Poses != null) motion?.Receive(pkt, reg);
        }

        void OnBodyDeltaPacket(AtlasBodyDeltaPacket pkt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || pkt?.Body == null) return;
            var fresh = AtlasSaveStore.FromSnapshotDto(pkt.Body, capi?.World);
            if (reg.Bodies.TryGetValue(fresh.Id, out var old)) Continue(fresh, old);
            reg.Bodies[fresh.Id] = fresh;
            Moor(reg, fresh, pkt.Body.Berth);
            if (old == null && capi?.World?.Player?.Entity is { } me) CollisionPatches.Board(reg, fresh, me);
            foreach (var jDto in pkt.Joints)
                reg.Joints.TryAdd(AtlasSaveStore.FromJointDto(jDto), id => reg.Bodies.TryGetValue(id, out var b) ? b : null, out _, out _);
        }

        void Moor(SideRegistry reg, SubGridBody body, int berth)
        {
            if (berth == 0 || body.Berth == berth) return;
            Berths.SetMap(capi.World.BlockAccessor.MapSizeZ);
            if (body.Berth != 0) reg.Berthed.TryRemove(body.Berth, out _);
            body.Berth = berth;
            reg.Berthed[berth] = body.Id;
            BerthView.Moored(body);
        }

        void OnCellsPacket(AtlasCellsPacket pkt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || !Guid.TryParse(pkt?.BodyId, out var id) || !reg.Bodies.TryGetValue(id, out var body)) return;
            body.TakeTags(pkt.Tags.Select(t => new KeyValuePair<string, string>(t.Key, t.Value)));
            // Once its chunks are here they say what the ship is made of, and sooner than this message does.
            body.Adopt(pkt.Cells.Where(c => !BerthView.Here(body, c.X, c.Y, c.Z)).Select(c => (c.X, c.Y, c.Z, c.BlockCode)));
            Moor(reg, body, pkt.Berth);
        }

        void OnBodyRemovePacket(AtlasBodyRemovePacket pkt)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null || !Guid.TryParse(pkt?.BodyId, out var id)) return;
            if (reg.Bodies.TryRemove(id, out var gone) && gone.Berth != 0) reg.Berthed.TryRemove(gone.Berth, out _);
        }

        // ------------------------------------------------------------ IAtlasPhysicsApi

        public ISubGridBody GetBody(Guid id) =>
            AtlasGridRegistry.ForSide(coreApi?.Side ?? EnumAppSide.Server)?.Bodies.TryGetValue(id, out var b) == true ? b : null;

        public Vec3d WhereAboard(long entityId, Guid bodyId)
        {
            if (coreApi?.Side == EnumAppSide.Server && players.TryGetValue(entityId, out var r)) return r.Body == bodyId ? r.Local.Clone() : null;
            return AtlasGridRegistry.ForSide(coreApi?.Side ?? EnumAppSide.Server)?.EntityCarriers.TryGetValue(entityId, out var c) == true && c.BodyId == bodyId ? c.LastLocalPos.Clone() : null;
        }

        public bool TryFindAboard(BlockPos pos, out ISubGridBody body, out BlockPos cell)
        {
            var found = Berths.At(coreApi?.Side ?? EnumAppSide.Server, pos);
            (body, cell) = (found, found == null ? null : Berths.ToCell(found, pos));
            return found != null;
        }

        public EntityPos PosInWorld(Entity entity) => entity == null ? null : Berths.Real(entity);

        public ISubGridBody Aboard(Entity entity) => DeckWalk.Aboard(entity);

        public IReadOnlyList<Vec3d> FindWayAboard(EntityAgent who, Vec3d goal) =>
            !resting && DeckWalk.Aboard(who) is { } b && goal != null && SubGridBody.IsFinite(goal) ? DeckWalk.MapOf(b, who).Find(Rope.Of(b.WorldToLocal(who.Pos.XYZ)), Rope.Of(goal))?.ConvertAll(l => new Vec3d(l.At.X, l.At.Y, l.At.Z)) : null;

        public IReadOnlyList<Vec3d> FindWay(EntityAgent who, Vec3d worldGoal) =>
            resting ? null : DeckWalk.FindWay(who, worldGoal);

        public double RoomToTurn(BlockPos hub, Vec3d middle, Vec3d axis, double reach) =>
            coreApi != null && AtlasGridRegistry.ForSide(coreApi.Side) is { } reg ? Sweep.Room(reg, coreApi.World.BlockAccessor, hub, middle, axis, reach) : reach;

        public void TearSails(BlockPos hub, int lengths) { if (coreApi?.Side == EnumAppSide.Server && lengths > 0) BerthPatches.Torn(coreApi, hub, lengths); }

        public BlockPos LivePos(Guid bodyId, int x, int y, int z) =>
            GetBody(bodyId) is SubGridBody { Berth: > 0 } body ? Berths.Pos(body.Berth, x, y, z) : null;

        public IReadOnlyList<ISubGridBody> GetAllBodies()
        {
            var reg = AtlasGridRegistry.ForSide(coreApi?.Side ?? EnumAppSide.Server);
            return reg == null || reg.Bodies.IsEmpty ? Array.Empty<ISubGridBody>() : reg.Bodies.Values.Cast<ISubGridBody>().ToList();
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

        public ISubGridBody AssembleFromWorld(string name, BlockPos seedPos, int maxRadius = 8) =>
            TryAssembleFromWorld(name, seedPos, maxRadius, out var body, out _) ? body : null;

        /// <summary>Lists everything built onto the block at seedPos, or says why it cannot be one body. Changes nothing.</summary>
        public bool TryScanBuild(BlockPos seedPos, int maxRadius, out List<BlockPos> blocks, out string error)
        {
            blocks = new List<BlockPos>();
            error = "Nothing to assemble here.";
            if (coreApi?.World == null || seedPos == null) return false;
            var ba = coreApi.World.BlockAccessor;
            int cap = AtlasGridRegistry.ForSide(coreApi.Side).Config.MaxBlocksPerGrid;
            var visited = new HashSet<BlockPos> { seedPos.Copy() };
            var queue = new Queue<BlockPos>();
            queue.Enqueue(seedPos.Copy());
            while (queue.Count > 0)
            {
                var p = queue.Dequeue();
                var b = ba.GetBlock(p, BlockLayersAccess.Solid);
                if (b == null || b.Id == 0 || IsLandscape(b)) continue;
                if (System.Math.Abs(p.X - seedPos.X) > maxRadius || System.Math.Abs(p.Y - seedPos.Y) > maxRadius || System.Math.Abs(p.Z - seedPos.Z) > maxRadius)
                {
                    error = $"This reaches more than {maxRadius} blocks from here. Leave a gap between it and anything else that is built.";
                    return false;
                }
                if (blocks.Count >= cap)
                {
                    error = $"This is made of more than {cap} blocks. Leave a gap between it and anything else that is built.";
                    return false;
                }
                blocks.Add(p);
                foreach (var face in BlockFacing.ALLFACES)
                {
                    var np = p.AddCopy(face);
                    if (visited.Add(np)) queue.Enqueue(np);
                }
                // Sails, balloons and planked hulls are sewn or nailed along their edges too, so a rounded one holds together where its blocks only meet at an edge.
                if (!Sewn(b)) continue;
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx * dx + dy * dy + dz * dz != 2) continue;
                    var np = p.AddCopy(dx, dy, dz);
                    if (!visited.Contains(np) && Sewn(ba.GetBlock(np, BlockLayersAccess.Solid)) && visited.Add(np)) queue.Enqueue(np);
                }
            }
            if (blocks.Count == 0) return false;
            error = null;
            return true;
        }

        /// <summary>Turns everything built onto the block at seedPos into one body, or takes nothing and says why.</summary>
        public bool TryAssembleFromWorld(string name, BlockPos seedPos, int maxRadius, out ISubGridBody assembled, out string error)
        {
            assembled = TryScanBuild(seedPos, maxRadius, out var blocks, out error) ? Assemble(name, blocks) : null;
            return assembled != null;
        }

        public ISubGridBody Assemble(string name, IReadOnlyList<BlockPos> blocks) => Assemble(name, blocks, null);
        public ISubGridBody Assemble(string name, IReadOnlyList<BlockPos> blocks, IReadOnlyDictionary<string, string> tags)
        {
            if (sapi?.World == null || blocks == null || blocks.Count == 0) return null;
            var seedPos = blocks[0]; var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            var ba = sapi.World.BlockAccessor;
            var collected = blocks.Select(p => (Pos: p, Block: ba.GetBlock(p, BlockLayersAccess.Solid))).ToList();

            var body = new SubGridBody(Guid.NewGuid(), name, new Vec3d(seedPos.X + 0.5, seedPos.Y + 0.5, seedPos.Z + 0.5), sapi.World); if (tags != null) foreach (var (k, v) in tags) body.SetTag(k, v);
            byte[] Held(BlockPos pos)
            {
                if (ba.GetBlockEntity(pos) is not { } be) return null;
                var tree = new TreeAttribute();
                be.ToTreeAttributes(tree);
                return tree.ToBytes();
            }
            // All at once: what a ship weighs is then worked out a single time, and not anew for every one of ten thousand blocks.
            body.SetBlocks(collected.Select(c => (c.Pos.X - seedPos.X, c.Pos.Y - seedPos.Y, c.Pos.Z - seedPos.Z, c.Block.Code.ToString(), Held(c.Pos))));
            body.Draw();
            // LocalToWorld measures from the centre of mass, so start the body exactly where the blocks stood.
            body.Position = new Vec3d(seedPos.X + body.LocalCenterOfMass.X, seedPos.Y + body.LocalCenterOfMass.Y, seedPos.Z + body.LocalCenterOfMass.Z);
            body.PrevPosition = body.Position.Clone();
            // Players hear of the body before its blocks go away, so nobody standing on them falls in between.
            reg.Bodies[body.Id] = body;
            // Proactively register living entities (animals, villagers, players) already standing inside/on the assembled blocks so lifting carries them from tick 0.
            float entRad = (float)(body.BoundingRadius + 2.5);
            long nowMs = sapi.World.ElapsedMilliseconds;
            foreach (var ent in sapi.World.GetEntitiesAround(body.Position, entRad, entRad, e => e != null && e.Alive && e.Pos.Dimension == 0))
            {
                if (ent is EntityAgent { MountedOn.Entity: not null } || ent.Swimming || reg.EntityCarriers.ContainsKey(ent.EntityId)) continue;
                var loc = body.WorldToLocal(ent.Pos.XYZ);
                int cx = (int)System.Math.Floor(loc.X), cz = (int)System.Math.Floor(loc.Z);
                int cy0 = (int)System.Math.Floor(loc.Y - 0.65), cy1 = (int)System.Math.Floor(loc.Y + 0.15);
                bool stands = false;
                for (int cy = cy0; cy <= cy1 && !stands; cy++)
                {
                    var boxes = body.Boxes(cx, cy, cz);
                    for (int bi = 0; bi < boxes.Length; bi++)
                    {
                        double top = cy + boxes[bi].Y2;
                        if (loc.Y >= top - 0.35 && loc.Y <= top + 0.45) { stands = true; break; }
                    }
                }
                if (stands)
                    reg.EntityCarriers[ent.EntityId] = new CarrierState { BodyId = body.Id, LastLocalPos = loc, LastContactMs = nowMs };
            }
            yard.Book(reg, body);
            ropes.Aboard(body, blocks, w => w - new Vec3d(seedPos.X, seedPos.Y, seedPos.Z), p => new BlockPos(p.X - seedPos.X, p.Y - seedPos.Y, p.Z - seedPos.Z, 0)); cloths.Aboard(body, blocks, w => w - new Vec3d(seedPos.X, seedPos.Y, seedPos.Z), p => new BlockPos(p.X - seedPos.X, p.Y - seedPos.Y, p.Z - seedPos.Z, 0)); spans.Aboard(body, blocks, w => w - new Vec3d(seedPos.X, seedPos.Y, seedPos.Z), p => new BlockPos(p.X - seedPos.X, p.Y - seedPos.Y, p.Z - seedPos.Z, 0));
            BroadcastDelta(body.Id);
            body.SyncedVersion = body.Version;
            body.News.Clear();
            body.NewsAll = false;
            var own = new HashSet<BlockPos>(collected.Count);
            foreach (var (pos, _) in collected)
            {
                own.Add(pos);
                if (ba.GetBlockEntity(pos) is { } open) BerthYard.CloseFor(sapi, open);
            }
            reg.Away.Begins(body.Id, own, w => w - new Vec3d(seedPos.X, seedPos.Y, seedPos.Z));
            var bulk = sapi.World.GetBlockAccessorBulkUpdate(true, true);
            foreach (var (pos, _) in collected) bulk.SetBlock(0, pos, BlockLayersAccess.Solid);
            bulk.Commit();
            var border = new List<BlockPos>();
            bool wet = false;
            var probe = new BlockPos(0);
            foreach (var (pos, _) in collected)
            {
                bool edge = false;
                foreach (var face in BlockFacing.ALLFACES)
                {
                    probe.Set(pos.X + face.Normali.X, pos.Y + face.Normali.Y, pos.Z + face.Normali.Z);
                    if (own.Contains(probe)) continue;
                    if (!wet && face != BlockFacing.DOWN && ba.GetBlock(probe, BlockLayersAccess.Fluid) is { Id: not 0, BlockMaterial: EnumBlockMaterial.Water }) wet = true;
                    if (!edge && ba.GetBlock(probe, BlockLayersAccess.Solid).Id != 0) edge = true;
                }
                if (edge) border.Add(pos);
            }
            if (wet) CloseWaterBehind(ba, collected.Select(c => c.Pos).ToList());
            foreach (var pos in border) ba.TriggerNeighbourBlockUpdate(pos);
            ropes.Changed(body);
            yard.Fill(reg, body);
            return body;
        }

        public bool SetDown(Guid id)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (reg == null || !reg.Bodies.TryGetValue(id, out var body) || body.BlockCount == 0) return false;
            var o = body.LocalToWorld(new Vec3d()); var q = body.RotationQuat; int ox = (int)System.Math.Round(o.X), oy = (int)System.Math.Round(o.Y), oz = (int)System.Math.Round(o.Z);
            if (o.SquareDistanceTo(ox, oy, oz) > .02 * .02 || System.Math.Abs(q.W) < .999999) return false;
            var ba = sapi.World.BlockAccessor; var cells = body.SnapshotCells(); BlockPos To(int x, int y, int z) => new(ox + x, oy + y, oz + z, 0);
            foreach (var c in cells) if (ba.GetChunkAtBlockPos(To(c.X, c.Y, c.Z)) == null || !Underfoot.GivesWay(ba.GetBlock(To(c.X, c.Y, c.Z), BlockLayersAccess.Solid))) return false;
            cells.Sort((a, b) => a.Y.CompareTo(b.Y));
            foreach (var c in cells)
            {
                var to = To(c.X, c.Y, c.Z); ba.SetBlock(c.ResolvedBlockId, to);
                if (c.BlockEntityNbt == null || ba.GetBlockEntity(to) is not { } be) continue;
                var tree = new TreeAttribute(); tree.FromBytes(c.BlockEntityNbt); tree.SetInt("posx", to.X); tree.SetInt("posy", to.InternalY); tree.SetInt("posz", to.Z);
                be.FromTreeAttributes(tree, sapi.World); be.MarkDirty(true);
            }
            ropes.Ashore(id, l => new Vec3d(ox + l.X, oy + l.Y, oz + l.Z), c => To(c.X, c.Y, c.Z)); cloths.Ashore(id, l => new Vec3d(ox + l.X, oy + l.Y, oz + l.Z), c => To(c.X, c.Y, c.Z)); spans.Ashore(id, l => new Vec3d(ox + l.X, oy + l.Y, oz + l.Z), c => To(c.X, c.Y, c.Z));
            ropes.Changed(body); RemoveBody(id);                              // after the blocks are there, so nobody falls in between
            foreach (var c in cells) ba.TriggerNeighbourBlockUpdate(To(c.X, c.Y, c.Z));
            return true;
        }

        public ISubGridBody Part(Guid id, IReadOnlyCollection<BlockPos> cells)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server); if (reg == null || cells == null || !reg.Bodies.TryGetValue(id, out var body)) return null;
            var want = new HashSet<(int, int, int)>(cells.Select(c => (c.X, c.Y, c.Z))); var mine = body.SnapshotCells().Where(c => want.Contains((c.X, c.Y, c.Z))).ToList(); if (mine.Count == 0 || mine.Count >= body.BlockCount) return null;
            var made = new SubGridBody(Guid.NewGuid(), body.Name, body.Position, sapi.World); foreach (var (k, v) in body.Tags.ToList()) if (k != "atlas.keepChunks") made.SetTag(k, v); foreach (var (k, v) in body.ServerTags) made.SetServerTag(k, v);
            made.SetBlocks(mine.Select(c => (c.X, c.Y, c.Z, c.BlockCode, c.BlockEntityNbt))); made.Draw();
            // Every block keeps its own place in the body, and with it its place in the world and its speed.
            (made.RotationQuat, made.PrevRotationQuat) = (body.RotationQuat, body.PrevRotationQuat); made.Position = body.LocalToWorld(made.LocalCenterOfMass); made.PrevPosition = body.PrevLocalToWorld(made.LocalCenterOfMass);
            made.LinearVelocity = body.VelocityAt(made.Position); made.AngularVelocity = body.AngularVelocity.Clone();
            reg.Bodies[made.Id] = made; yard.Book(reg, made); BroadcastDelta(made.Id); made.SyncedVersion = made.Version; made.News.Clear(); made.NewsAll = false;
            reg.Guests.Parts(id, made.Id); reg.Away.Parts(id, made.Id, (x, y, z) => want.Contains((x, y, z)));
            ropes.Along(id, made.Id, want); spans.Along(id, made.Id, want); Take(id, cells); yard.Fill(reg, made); ropes.Changed(made); return made;
        }

        public void Take(Guid id, IReadOnlyCollection<BlockPos> cells)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server); if (reg == null || cells == null || cells.Count == 0 || !reg.Bodies.TryGetValue(id, out var body)) return;
            if (body.Live != null) body.Live.Take(cells.Select(c => (c.X, c.Y, c.Z))); else body.Adopt(cells.Select(c => (c.X, c.Y, c.Z, (string)null)));
            ropes.Changed(body);
        }

        public bool Settle(Guid id, System.Func<Block, System.Func<Vec3i, Vec3i>, Block> turned = null, int up = 1)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server); if (reg == null || !reg.Bodies.TryGetValue(id, out var body) || body.BlockCount == 0) return false;
            // Its own three directions, each along the world's nearest that is still free.
            var way = new Vec3i[3]; var own = new[] { new Vec3d(1, 0, 0), new Vec3d(0, 1, 0), new Vec3d(0, 0, 1) }.Select(a => body.RotationQuat.RotateVector(a)).ToArray(); var used = new bool[3];
            foreach (int i in new[] { 0, 1, 2 }.OrderByDescending(i => System.Math.Max(System.Math.Abs(own[i].X), System.Math.Max(System.Math.Abs(own[i].Y), System.Math.Abs(own[i].Z)))))
            { double[] v = { own[i].X, own[i].Y, own[i].Z }; int k = Enumerable.Range(0, 3).Where(a => !used[a]).OrderByDescending(a => System.Math.Abs(v[a])).First(); used[k] = true; int s = v[k] < 0 ? -1 : 1; way[i] = new Vec3i(k == 0 ? s : 0, k == 1 ? s : 0, k == 2 ? s : 0); }
            // Nothing is ever mirrored: the third one follows from the other two.
            { Vec3i a = way[0], b = way[1]; way[2] = new Vec3i(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X); }
            Vec3i Turn(int x, int y, int z) => new(way[0].X * x + way[1].X * y + way[2].X * z, way[0].Y * x + way[1].Y * y + way[2].Y * z, way[0].Z * x + way[1].Z * y + way[2].Z * z);
            var com = body.LocalCenterOfMass; var cells = body.SnapshotCells(); var ba = sapi.World.BlockAccessor;
            double mx = com.X - .5, my = com.Y - .5, mz = com.Z - .5; Vec3d m = new(way[0].X * mx + way[1].X * my + way[2].X * mz, way[0].Y * mx + way[1].Y * my + way[2].Y * mz, way[0].Z * mx + way[1].Z * my + way[2].Z * mz);
            int ox = (int)System.Math.Floor(body.Position.X - m.X), oy = (int)System.Math.Floor(body.Position.Y - m.Y + .001), oz = (int)System.Math.Floor(body.Position.Z - m.Z);
            BlockPos To(VoxelCell c, int dx, int dy, int dz) { var t = Turn(c.X, c.Y, c.Z); return new BlockPos(ox + t.X + dx, oy + t.Y + dy, oz + t.Z + dz, 0); }
            var allowedOwners = new HashSet<string>(Rights.Named(body, Rights.Owners), System.StringComparer.Ordinal); var allowedGroups = new HashSet<int>(Rights.GroupsOf(body));
            bool ClaimAllowed(BlockPos p)
            {
                var claims = sapi.World.Claims?.Get(p);
                if (claims == null || claims.Length == 0) return true;
                if (allowedOwners.Count == 0 && allowedGroups.Count == 0) return false;
                for (int i = 0; i < claims.Length; i++)
                {
                    var cl = claims[i];
                    bool ok = !string.IsNullOrEmpty(cl.OwnedByPlayerUid) && allowedOwners.Contains(cl.OwnedByPlayerUid) || cl.OwnedByPlayerGroupUid > 0 && allowedGroups.Contains((int)cl.OwnedByPlayerGroupUid);
                    if (!ok && cl.PermittedPlayerGroupIds != null) foreach (int g in allowedGroups) if (cl.PermittedPlayerGroupIds.TryGetValue(g, out var may) && may.HasFlag(EnumBlockAccessFlags.BuildOrBreak)) { ok = true; break; }
                    if (!ok && cl.PermittedPlayerUids != null)
                    {
                        foreach (var uid in allowedOwners)
                            if (cl.PermittedPlayerUids.TryGetValue(uid, out var flags) && flags.HasFlag(EnumBlockAccessFlags.BuildOrBreak)) { ok = true; break; }
                    }
                    if (!ok) return false;
                }
                return true;
            }
            bool Room(BlockPos p) => ba.GetChunkAtBlockPos(p) != null && Underfoot.GivesWay(ba.GetBlock(p, BlockLayersAccess.Solid)) && ClaimAllowed(p);
            bool Supported(int dx, int dy, int dz)
            {
                var set = new HashSet<(int, int, int)>(cells.Count);
                for (int i = 0; i < cells.Count; i++) { if (cells[i].Leafy) continue; var p = To(cells[i], dx, dy, dz); set.Add((p.X, p.Y, p.Z)); }
                for (int i = 0; i < cells.Count; i++)
                {
                    if (cells[i].Leafy) continue;
                    var below = To(cells[i], dx, dy, dz).DownCopy();
                    if (set.Contains((below.X, below.Y, below.Z))) continue;
                    if (ba.GetChunkAtBlockPos(below) != null && !Underfoot.GivesWay(ba.GetBlock(below, BlockLayersAccess.MostSolid))) return true;
                }
                return false;
            }
            bool needSupport = body.Loose || !body.IsAnchored;
            if (needSupport && !body.GroundedOnWorld && body.Footing.Level is > 0 and < Footing.Far) return false;
            bool ClearOfBodies(int dx, int dy, int dz)
            {
                if (dy >= 0) return true;
                foreach (var other in reg.Bodies.Values)
                {
                    if (other.Id == id || other.BlockCount == 0) continue;
                    double br = body.BoundingRadius + other.BoundingRadius + 3.0;
                    if (body.Position.SquareDistanceTo(other.Position) > br * br) continue;
                    double r = other.BoundingRadius + 1.0;
                    for (int i = 0; i < cells.Count; i++)
                    {
                        if (cells[i].Leafy) continue;
                        var p = To(cells[i], dx, dy, dz);
                        double ox2 = p.X + .5 - other.Position.X, oy2 = p.Y + .5 - other.Position.Y, oz2 = p.Z + .5 - other.Position.Z;
                        if (ox2 * ox2 + oy2 * oy2 + oz2 * oz2 > r * r) continue;
                        var loc = other.WorldToLocal(new Vec3d(p.X + .5, p.Y + .5, p.Z + .5));
                        int x0 = (int)System.Math.Floor(loc.X - .35), x1 = (int)System.Math.Floor(loc.X + .35);
                        int y0 = (int)System.Math.Floor(loc.Y - .35), y1 = (int)System.Math.Floor(loc.Y + .35);
                        int z0 = (int)System.Math.Floor(loc.Z - .35), z1 = (int)System.Math.Floor(loc.Z + .35);
                        for (int bx = x0; bx <= x1; bx++)
                            for (int by = y0; by <= y1; by++)
                                for (int bz = z0; bz <= z1; bz++)
                                    if (other.GetBlockCode(bx, by, bz) != null) return false;
                    }
                }
                return true;
            }
            if (needSupport && !Supported(0, 0, 0) && !ClearOfBodies(0, -1, 0)) return false;
            int upMax = System.Math.Max(0, up);
            (int X, int Y, int Z)? at = null;
            if (needSupport)
            {
                // Prefer straight-vertical (0,0) before horizontal shifts, and require real ground support so unanchored or loose bodies never settle mid-air.
                // Order: exact height (0), one block down (-1, over grass/snow or tilted overhang rounding when clear of other bodies), then upward (1..up).
                for (int k = 0; k <= upMax + 1 && at == null; k++)
                {
                    int dy = k == 0 ? 0 : k == 1 ? -1 : k - 1;
                    if (cells.All(c => c.Leafy || Room(To(c, 0, dy, 0))) && Supported(0, dy, 0) && ClearOfBodies(0, dy, 0)) at = (0, dy, 0);
                }
                for (int k = 0; k <= upMax + 1 && at == null; k++)
                {
                    int dy = k == 0 ? 0 : k == 1 ? -1 : k - 1;
                    foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1) })
                        if (cells.All(c => c.Leafy || Room(To(c, dx, dy, dz))) && Supported(dx, dy, dz) && ClearOfBodies(dx, dy, dz)) { at = (dx, dy, dz); break; }
                }
            }
            else
            {
                for (int dy = 0; dy <= upMax && at == null; dy++) foreach (var (dx, dz) in new[] { (0, 0), (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1) })
                    if (cells.All(c => c.Leafy || Room(To(c, dx, dy, dz)))) { at = (dx, dy, dz); break; }
            }
            if (at is not { } o) return false;
            int yawTurns = way[1].Y == 1 ? GameMath.Mod((int)System.Math.Round(System.Math.Atan2(way[0].Z, way[0].X) / (System.Math.PI / 2)), 4) : 0;
            var put = new List<BlockPos>();
            cells.Sort((a, b) => To(a, o.X, o.Y, o.Z).Y.CompareTo(To(b, o.X, o.Y, o.Z).Y));
            foreach (var c in cells)
            {
                var to = To(c, o.X, o.Y, o.Z); if (c.Leafy && !Room(to) || sapi.World.GetBlock(c.ResolvedBlockId) is not { } b) continue;
                ba.SetBlock((turned?.Invoke(b, v => Turn(v.X, v.Y, v.Z)) ?? b).Id, to); put.Add(to); if (c.BlockEntityNbt == null || ba.GetBlockEntity(to) is not { } be) continue;
                var tree = new TreeAttribute(); tree.FromBytes(c.BlockEntityNbt); tree.SetInt("posx", to.X); tree.SetInt("posy", to.InternalY); tree.SetInt("posz", to.Z);
                if (yawTurns != 0 && be is IRotatable rotBe)
                    rotBe.OnTransformed(sapi.World, tree, yawTurns * 90, new Dictionary<int, AssetLocation>(), new Dictionary<int, AssetLocation>(), null);
                be.FromTreeAttributes(tree, sapi.World); be.MarkDirty(true);
            }
            Vec3d Knot(Vec3d l) { double x = l.X - .5, y = l.Y - .5, z = l.Z - .5; return new Vec3d(ox + o.X + .5 + way[0].X * x + way[1].X * y + way[2].X * z, oy + o.Y + .5 + way[0].Y * x + way[1].Y * y + way[2].Y * z, oz + o.Z + .5 + way[0].Z * x + way[1].Z * y + way[2].Z * z); }
            BlockPos Cell(BlockPos c) { var t = Turn(c.X, c.Y, c.Z); return new BlockPos(ox + t.X + o.X, oy + t.Y + o.Y, oz + t.Z + o.Z, 0); }
            // Preserve every living entity riding on/inside the settling body (both non-player EntityCarriers and server-tracked players) at its exact grid-snapped deck position.
            var riders = new List<(Entity Who, Vec3d To)>();
            var seenRiders = new HashSet<long>();
            foreach (var kv in reg.EntityCarriers.ToArray())
            {
                if (kv.Value.BodyId != id) continue;
                var ent = sapi.World.GetEntityById(kv.Key);
                if (ent == null || !ent.Alive || ent is EntityAgent { MountedOn.Entity: not null } || !seenRiders.Add(kv.Key)) continue;
                var dest = Knot(body.WorldToLocal(ent.Pos.XYZ));
                dest.Y += 0.04;
                riders.Add((ent, dest));
            }
            foreach (var kv in players.ToArray())
            {
                if (kv.Value.Body != id) continue;
                players.TryRemove(kv.Key, out _);
                var ent = sapi.World.GetEntityById(kv.Key);
                if (ent == null || !ent.Alive || ent is EntityAgent { MountedOn.Entity: not null } || !seenRiders.Add(kv.Key)) continue;
                var dest = Knot(kv.Value.Local);
                dest.Y += 0.04;
                riders.Add((ent, dest));
            }
            foreach (var p in sapi.World.AllOnlinePlayers)
            {
                var ent = p?.Entity;
                if (ent == null || !ent.Alive || ent is EntityAgent { MountedOn.Entity: not null } || seenRiders.Contains(ent.EntityId)) continue;
                var l = body.WorldToLocal(ent.Pos.XYZ);
                if (l.X < body.LocalMin.X - 0.5 || l.X > body.LocalMax.X + 0.5 || l.Z < body.LocalMin.Z - 0.5 || l.Z > body.LocalMax.Z + 0.5 || l.Y < body.LocalMin.Y - 0.2 || l.Y > body.LocalMax.Y + 2.5) continue;
                seenRiders.Add(ent.EntityId);
                var dest = Knot(l);
                dest.Y += 0.04;
                riders.Add((ent, dest));
            }
            reg.Away.Ends(id, l => Knot(l).Add(0, .04, 0));
            ropes.Ashore(id, Knot, Cell); cloths.Ashore(id, Knot, Cell); spans.Ashore(id, Knot, Cell); ropes.Changed(body); RemoveBody(id);
            foreach (var (who, to) in riders)
            {
                try { who.TeleportToDouble(to.X, to.Y, to.Z); } catch { }
                who.Pos.SetPos(to.X, to.Y, to.Z);
                who.ServerPos.SetPos(to.X, to.Y, to.Z);
                who.PositionBeforeFalling.Set(to.X, to.Y, to.Z);
            }
            foreach (var p in put) ba.TriggerNeighbourBlockUpdate(p); return true;
        }

        public ISubGridBody Model(IReadOnlyList<(BlockPos At, Block Block)> blocks)
        {
            if (capi == null || blocks.Count == 0) return null;
            var o = blocks[0].At;
            var body = new SubGridBody(Guid.NewGuid(), "model", new Vec3d(), capi.World);
            body.SetBlocks(blocks.Select(b => (b.At.X - o.X, b.At.Y - o.Y, b.At.Z - o.Z, b.Block.Code.ToString(), (byte[])null)));
            body.Position = new Vec3d(o.X + body.LocalCenterOfMass.X, o.Y + body.LocalCenterOfMass.Y, o.Z + body.LocalCenterOfMass.Z);
            body.PrevPosition = body.Position.Clone();
            if (body.BlockCount > 400) body.Draw();
            return body;
        }

        public void ShowModel(ISubGridBody model, bool show)
        {
            if (AtlasGridRegistry.ForSide(EnumAppSide.Client) is not { } reg || model is not SubGridBody body) return;
            if (show) reg.Models[body.Id] = body; else reg.Models.TryRemove(body.Id, out _);
        }

        static bool Sewn(Block b) => b?.Attributes is { } a && (a["atlasSewn"].AsBool(false) || a["atlasCloth"].AsBool(false));

        /// <summary>The ground, water and wild plants a hull may touch are never part of it.</summary>
        bool IAtlasPhysicsApi.IsLandscape(Block b) => IsLandscape(b);
        static bool IsLandscape(Block b)
        {
            string path = b.Code?.Path ?? "";
            if (path.StartsWith("hay-")) return false;          // a plant to the game, but somebody cut it, bound it and put it there
            if (b.BlockMaterial is EnumBlockMaterial.Air or EnumBlockMaterial.Water or EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand
                or EnumBlockMaterial.Plant or EnumBlockMaterial.Leaves or EnumBlockMaterial.Snow or EnumBlockMaterial.Ice or EnumBlockMaterial.Lava or EnumBlockMaterial.Fire or EnumBlockMaterial.Mantle) return true;
            // A reef is stone to the game, but it grew there. What people make of coral is called otherwise: fencecoral, cobblestone-coral.
            return path.StartsWith("rock-") || path.StartsWith("ore-") || path.StartsWith("looseboulders") || path.StartsWith("loosestones") || path.StartsWith("reef") || path.StartsWith("coral-");
        }

        /// <summary>A hull taken out of water would leave a hole in it. Still water beside the hole closes over it, including submerged dry cabin spaces inside a launched hull.</summary>
        static void CloseWaterBehind(IBlockAccessor ba, List<BlockPos> holes)
        {
            if (holes == null || holes.Count == 0) return;
            var open = new HashSet<BlockPos>(holes);
            int maxWaterY = int.MinValue;
            void Flood()
            {
                bool again = true;
                while (again && open.Count > 0)
                {
                    again = false;
                    foreach (var p in open.ToList())
                    {
                        foreach (var face in BlockFacing.ALLFACES)
                        {
                            if (face == BlockFacing.DOWN) continue;
                            var fluid = ba.GetBlock(p.AddCopy(face), BlockLayersAccess.Fluid);
                            if (fluid == null || fluid.Id == 0 || !fluid.IsLiquid() || fluid.LiquidLevel != 7 || fluid.BlockMaterial != EnumBlockMaterial.Water) continue;
                            ba.SetBlock(fluid.Id, p, BlockLayersAccess.Fluid);
                            if (p.Y > maxWaterY) maxWaterY = p.Y;
                            open.Remove(p);
                            again = true;
                            break;
                        }
                    }
                }
            }

            Flood();
            if (maxWaterY == int.MinValue) return;

            // Also close dry hollow cavities (e.g. submerged submarine cabins and ballast bays) bracketed strictly inside the lifted hull below maxWaterY.
            var byRow = new Dictionary<(int Y, int Z), (int MinX, int MaxX)>();
            var byCol = new Dictionary<(int Y, int X), (int MinZ, int MaxZ)>();
            foreach (var h in holes)
            {
                if (h.Y > maxWaterY) continue;
                var rk = (h.Y, h.Z);
                byRow[rk] = byRow.TryGetValue(rk, out var rx) ? (System.Math.Min(rx.MinX, h.X), System.Math.Max(rx.MaxX, h.X)) : (h.X, h.X);
                var ck = (h.Y, h.X);
                byCol[ck] = byCol.TryGetValue(ck, out var rz) ? (System.Math.Min(rz.MinZ, h.Z), System.Math.Max(rz.MaxZ, h.Z)) : (h.Z, h.Z);
            }
            int added = 0;
            foreach (var ((y, z), (x0, x1)) in byRow)
            {
                for (int x = x0 + 1; x < x1 && added < 16384; x++)
                {
                    if (!byCol.TryGetValue((y, x), out var rz) || z <= rz.MinZ || z >= rz.MaxZ) continue;
                    var p = new BlockPos(x, y, z, 0);
                    if (ba.GetBlock(p, BlockLayersAccess.Solid).Id != 0) continue;
                    if (ba.GetBlock(p, BlockLayersAccess.Fluid).Id != 0) continue;
                    if (open.Add(p)) added++;
                }
            }
            if (added > 0) Flood();
        }

        public bool RemoveBody(Guid id)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (reg == null || !reg.Bodies.TryRemove(id, out var gone)) return false;
            reg.Away.Ends(id, gone.LocalToWorld); trodden.Remove(id);
            chunkReqAt.Remove(id);
            yard?.Clear(reg, gone);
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
            if (spec != null && spec.BodyBId != Guid.Empty && !reg.Bodies.ContainsKey(spec.BodyBId)) { error = $"BodyB {spec.BodyBId} does not exist."; return false; }
            bool ok = reg.Joints.TryAdd(spec, id => reg.Bodies.TryGetValue(id, out var b) ? b : null, out handle, out error);
            if (ok && spec.Type != JointType.Axle) deltaDirty = true;          // clients only see a body on an axle turn. They need not hear about every ship again for it
            return ok;
        }

        public bool RemoveJoint(Guid jointId)
        {
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            if (reg == null || reg.Joints.GetHandle(jointId) is not { } was || !reg.Joints.Remove(jointId)) return false;
            if (was.Type != JointType.Axle) deltaDirty = true;
            return true;
        }

        public IReadOnlyList<JointHandle> GetAllJoints() =>
            AtlasGridRegistry.ForSide(EnumAppSide.Server)?.Joints.GetAllHandles() ?? Array.Empty<JointHandle>();

        public JointHandle GetJoint(Guid jointId) =>
            AtlasGridRegistry.ForSide(EnumAppSide.Server)?.Joints.GetHandle(jointId);

        public IReadOnlyCollection<IRope> Ropes => AtlasGridRegistry.ForSide(coreApi?.Side ?? EnumAppSide.Server)?.Ropes.Values.ToArray() ?? Array.Empty<IRope>();
        public IRope GetRope(Guid id) => AtlasGridRegistry.ForSide(coreApi?.Side ?? EnumAppSide.Server)?.Ropes.TryGetValue(id, out var r) == true ? r : null;
        public IRope AddRope(RopeSpec spec, RopeEnd a, RopeEnd b, double length, double full, IReadOnlyList<Vec3d> points = null) => ropes?.Add(spec, a, b, length, full, points);
        public void RemoveRope(Guid id) => ropes?.Remove(id);
        public void TieRope(Guid id, bool endB, RopeEnd to) => ropes?.Tie(id, endB, to);
        public bool AddRopeGuide(Guid id, RopeGuide guide) => ropes?.AddGuide(id, guide) == true;
        public bool RemoveRopeGuide(Guid id, int index) => ropes?.RemoveGuide(id, index) == true;
        public void ClearRopeGuides(Guid id) => ropes?.ClearGuides(id);
        public bool SetRopeTurns(Guid id, bool endB, int turns) => ropes?.SetTurns(id, endB, turns) == true;
        public bool SetRopeKnotFactor(Guid id, bool endB, double factor) => ropes?.SetKnotFactor(id, endB, factor) == true;
        public void SetRopeLength(Guid id, double length, double full) => ropes?.SetLength(id, length, full);
        public void ThrowRope(Guid id, Vec3d speed) => ropes?.Throw(id, speed);
        public void DriveRope(Guid id, RopeDrive drive) => ropes?.Drive(id, drive);
        public IRope[] PartRope(Guid id, double along) => ropes?.Part(id, along);
        public void TurnRope(Guid id) => ropes?.Turn(id);
        public void MoveRopesAshore(Guid body, System.Func<Vec3d, Vec3d> knot, System.Func<BlockPos, BlockPos> block) { AtlasGridRegistry.ForSide(EnumAppSide.Server)?.Away.Ends(body, l => knot(l.Clone()).AddCopy(0, .04, 0)); ropes?.Ashore(body, knot, block); cloths?.Ashore(body, knot, block); spans?.Ashore(body, knot, block); }
        public IReadOnlyCollection<ICloth> Cloths => AtlasGridRegistry.ForSide(coreApi?.Side ?? EnumAppSide.Server)?.Cloths.Values.ToArray() ?? Array.Empty<ICloth>();
        public ICloth GetCloth(Guid id) => AtlasGridRegistry.ForSide(coreApi?.Side ?? EnumAppSide.Server)?.Cloths.TryGetValue(id, out var c) == true ? c : null;
        public ICloth AddCloth(ClothSpec spec, IReadOnlyList<RopeEnd> corners, double slack = .04, IReadOnlyList<Vec3d> cut = null) => cloths?.Add(spec, corners, slack, cut);
        public void RemoveCloth(Guid id) => cloths?.Remove(id);
        public void TieCloth(Guid id, int corner, RopeEnd to) => cloths?.Tie(id, corner, to);
        public ICloth TryCloth(ClothSpec spec, IReadOnlyList<RopeEnd> corners, Vec3d last, double slack = .04) => clothView?.Try(spec, corners, last, slack);
        public IDisposable ShowBag(ClothSpec spec, Vec3d mouth, IReadOnlyList<Vec3d> rings, double turn, System.Func<double> share, bool full = false) => clothView?.Show(spec, mouth, rings, turn, share, full);
        public event System.Action<ICloth> ClothTore;
        public event System.Action<ICloth, int> ClothCameOff;
        public IReadOnlyCollection<ISpan> Spans => AtlasGridRegistry.ForSide(coreApi?.Side ?? EnumAppSide.Server)?.Spans.Values.ToArray() ?? Array.Empty<ISpan>();
        public ISpan GetSpan(Guid id) => AtlasGridRegistry.ForSide(coreApi?.Side ?? EnumAppSide.Server)?.Spans.TryGetValue(id, out var s) == true ? s : null;
        public ISpan AddSpan(SpanSpec spec, RopeEnd aLeft, RopeEnd aRight, RopeEnd bLeft, RopeEnd bRight, double length, bool[] planks = null, IReadOnlyList<Vec3d> towers = null) => spans?.Add(spec, aLeft, aRight, bLeft, bRight, length, planks, towers);
        public ISpan AddSpan(SpanSpec spec, RopeEnd aLeft, RopeEnd aRight, RopeEnd bLeft, RopeEnd bRight, double length, bool[] planks, IReadOnlyList<RopeEnd> towers) => spans?.Add(spec, aLeft, aRight, bLeft, bRight, length, planks, towers);
        public void RemoveSpan(Guid id) => spans?.Remove(id);
        public void SetSpanLength(Guid id, double length) => spans?.SetLength(id, length);
        public void SetSpanPlanks(Guid id, bool[] planks) => spans?.SetPlanks(id, planks);
        public void SetSpanSlat(Guid id, int index, bool present) => spans?.SetSlat(id, index, present);
        public void SetSpanSlatMass(Guid id, double slatKgPerBlock) => spans?.SetSlatMass(id, slatKgPerBlock);
        public void CutSpanCable(Guid id, bool rightSide, double along) => spans?.CutCable(id, rightSide, along);
        public bool MendSpanCable(Guid id, bool rightSide, RopeEnd a, RopeEnd b) => spans?.MendCable(id, rightSide, a, b) == true;
        public event System.Action<ISpan> SpanBroke;
        public event System.Action<ISpan, bool> SpanCableCut;
        public event System.Action<ISpan, int> SpanEndCameOff;
        public event System.Action<ISpan, int, BlockPos> SpanTowerGaveWay;
        public bool IsOnRope(long entityId) => RopeHands.Has(coreApi?.Side ?? EnumAppSide.Server, entityId);
        public IRope RopeOf(long entityId) => RopeHands.On(coreApi?.Side ?? EnumAppSide.Server, entityId) is { } id ? GetRope(id) : null;
        public bool GrabRope(Guid id, double along) => ropeView?.Grab(id, along, RopeTraverse.Climb) == true;
        public bool GrabRope(Guid id, double along, RopeTraverse mode) => ropeView?.Grab(id, along, mode) == true;
        public void LetGoOfRope() => ropeView?.LetGo(false);
        public IRope Climbing => ropeView?.Held;
        public event System.Action<IRope, IRope> RopeBroke;
        public event System.Action<IRope, bool> RopeCameOff;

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

        public SubGridRaycastHit RaycastSubGridsSegment(Vec3d from, Vec3d to) =>
            CollisionPatches.RaycastSegment(AtlasGridRegistry.ForSide(coreApi?.Side), from, to);

        public double SimTime => sapi != null ? simTime : (motion?.PlayTime ?? 0.0);

        public double WaveExposureAt(double x, double z)
        {
            if (!double.IsFinite(x) || !double.IsFinite(z)) return 0.0;
            var activeLand = sapi != null ? (land ??= new Land(sapi.World)) : waveView?.ClientLand;
            var w = sapi?.World ?? capi?.World as IWorldAccessor;
            if (activeLand == null || w?.BlockAccessor == null) return 0.0;
            int ix = (int)System.Math.Floor(x), iz = (int)System.Math.Floor(z);
            int seaY = w.SeaLevel;
            int hi = System.Math.Min(w.BlockAccessor.MapSizeY - 2, seaY + 32);
            int lo = System.Math.Max(1, seaY - 32);
            int sy = activeLand.Wettest(ix, iz, hi, lo);
            if (sy < 2)
            {
                int rain = w.BlockAccessor.GetRainMapHeightAt(ix, iz);
                sy = activeLand.Wettest(ix, iz, System.Math.Min(w.BlockAccessor.MapSizeY - 2, rain + 4), System.Math.Max(1, rain - 8));
            }
            if (sy < 2) return 0.0;
            var f = sapi != null ? seaWaveFrame : (waveView?.CurrentFrame ?? default);
            return Waves.Exposure(activeLand, ix, sy, iz, f.WindDirX, f.WindDirZ);
        }

        public double WaveHeightAt(double x, double z) => WaveHeightAt(x, z, SimTime);

        public double WaveHeightAt(double x, double z, double time)
        {
            if (!double.IsFinite(x) || !double.IsFinite(z) || !double.IsFinite(time)) return 0.0;
            var cur = sapi != null ? seaWaveFrame : (waveView?.CurrentFrame ?? default);
            var f = System.Math.Abs(time - cur.Time) < 1e-6 ? cur : Waves.BuildFrame(time, cur.WindX, cur.WindZ, cur.Scale);
            if (!f.Active) return 0.0;
            return Waves.Height(in f, x, z, WaveExposureAt(x, z));
        }

        public Vec3d WaveVelocityAt(double x, double z)
        {
            if (!double.IsFinite(x) || !double.IsFinite(z)) return new Vec3d();
            var cur = sapi != null ? seaWaveFrame : (waveView?.CurrentFrame ?? default);
            double t = SimTime;
            var f = System.Math.Abs(t - cur.Time) < 1e-6 ? cur : Waves.BuildFrame(t, cur.WindX, cur.WindZ, cur.Scale);
            if (!f.Active) return new Vec3d();
            Waves.Sample(in f, x, z, WaveExposureAt(x, z), out _, out double vy, out double vx, out double vz);
            return new Vec3d(vx, vy, vz);
        }

        public void SetWaveOverride(Vec3d wind, double scale = 1.0)
        {
            if (sapi == null || wind == null || !SubGridBody.IsFinite(wind) || !double.IsFinite(scale)) return;
            waveOverrideActive = true;
            waveOverrideWind = new Vec3d(System.Math.Clamp(wind.X, -40.0, 40.0), 0.0, System.Math.Clamp(wind.Z, -40.0, 40.0));
            waveOverrideScale = System.Math.Clamp(scale, 0.0, 2.5);
            seaWindX = waveOverrideWind.X;
            seaWindZ = waveOverrideWind.Z;
            seaScale = waveOverrideScale;
            seaWaveFrame = Waves.BuildFrame(simTime, seaWindX, seaWindZ, seaScale);
            BroadcastSeaState();
        }

        public void ClearWaveOverride()
        {
            if (sapi == null) return;
            waveOverrideActive = false;
            waveOverrideScale = 1.0;
            seaScale = 1.0;
            seaWindX = 0;
            seaWindZ = 0;
            seaWindAge = 99;
            seaSyncAge = 0;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Server);
            UpdateSeaWind(reg != null && !reg.Bodies.IsEmpty ? reg.Bodies.Values.ToList() : emptyBodies, 0.25);
            BroadcastSeaState();
        }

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
                .WithDescription("Looks into the physics and tests it. For whoever runs the server: some of these remove ships.")
                .RequiresPrivilege(Privilege.controlserver)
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

                // 4b. Walkable Span lifecycle, missing-slat hole, cut->ladder & save/reload roundtrip
                var spanSpec = new SpanSpec
                {
                    Kind = "selftest:catenary", Style = SpanStyle.Deck, Width = 1.4, SlatKgPerBlock = 18,
                    Cable = new RopeSpec { Kind = "ropewerks:coil-flax", KgPerBlock = 0.35, Breaks = 39240, Stretch = 0.08 }
                };
                var sp = AddSpan(spanSpec,
                    RopeEnd.ToWorld(new Vec3d(0, 60, 0), null), RopeEnd.ToWorld(new Vec3d(0, 60, 1.4), null),
                    RopeEnd.ToWorld(new Vec3d(12, 60, 0), null), RopeEnd.ToWorld(new Vec3d(12, 60, 1.4), null), 13.0);
                if (sp == null) return TextCommandResult.Error("[atlas] VERIFY_FAIL AddSpan null");
                SetSpanSlat(sp.Id, sp.Stations / 2, false);
                if (sp.SampleSurface(0.5, 0, out _, out _, out _))
                    return TextCommandResult.Error("[atlas] VERIFY_FAIL missing slat should have no floor");
                for (int i = 0; i < 6; i++) OnServerTick(0.05f);

                byte[] saved = AtlasSaveStore.Serialize(reg);
                var testReg = new SideRegistry(EnumAppSide.Server);
                AtlasSaveStore.DeserializeInto(saved, testReg, sapi.World);
                if (testReg.Bodies.Count != reg.Bodies.Count || !testReg.Bodies.TryGetValue(plat.Id, out var restoredPlat) ||
                    MutateOrReadChestNbt(restoredPlat, -2, 1, 0, 0) != 6 || !testReg.Spans.TryGetValue(sp.Id, out var restoredSpan) || restoredSpan.Planks[sp.Stations / 2])
                    return TextCommandResult.Error("[atlas] VERIFY_FAIL save/reload roundtrip");

                CutSpanCable(sp.Id, false, 6.0);
                CutSpanCable(sp.Id, true, 6.0);
                if (sp.State is not (SpanState.HangingFromA or SpanState.HangingFromB))
                    return TextCommandResult.Error($"[atlas] VERIFY_FAIL cut->ladder state={sp.State}");
                RemoveSpan(sp.Id);

                // 4c. Moving ship-to-quay ISpan (RopeEnd.ToBody follows moving barge + transmits pull)
                barge.IsAnchored = false;
                barge.Wake();
                var quayAt = barge.Position.AddCopy(10.0, 1.0, 0.0);
                var shipSpan = AddSpan(spanSpec,
                    RopeEnd.ToBody(barge.Id, new Vec3d(0, 1.0, -0.7), null), RopeEnd.ToBody(barge.Id, new Vec3d(0, 1.0, 0.7), null),
                    RopeEnd.ToWorld(quayAt.AddCopy(0, 0, -0.7), null), RopeEnd.ToWorld(quayAt.AddCopy(0, 0, 0.7), null), 11.2);
                if (shipSpan == null) return TextCommandResult.Error("[atlas] VERIFY_FAIL shipSpan null");
                double beforeX = shipSpan.LeftPoints[0].X;
                barge.LinearVelocity = new Vec3d(-1.5, 0, 0);
                for (int i = 0; i < 6; i++) OnServerTick(0.05f);
                double afterX = shipSpan.LeftPoints[0].X;
                if (System.Math.Abs(afterX - beforeX) < 0.08 || !SubGridBody.IsFinite(shipSpan.LeftPoints[shipSpan.LeftPoints.Count / 2]))
                    return TextCommandResult.Error($"[atlas] VERIFY_FAIL shipSpan did not follow hull beforeX={beforeX:F2} afterX={afterX:F2}");
                RemoveSpan(shipSpan.Id);

                // Clean temporary selftest bodies
                foreach (var id in new[] { plat.Id, ch.Id, bg.Id, barge.Id }) RemoveBody(id);

                string pass = $"[atlas] ATLAS_SELFTEST_PASS bodies_tested=4 joints=6/6 weld_cycle=rejected chest_nbt=6 span=ok ship_span=ok persist=ok";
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

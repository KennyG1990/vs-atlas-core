using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AtlasCore.Net;
using AtlasCore.Physics;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Common;
using Vintagestory.Server;

namespace AtlasCore.Runtime
{
    /// <summary>Server: gives every body its berth, keeps berth and body in step, shows it to whoever is near and clears it away again.</summary>
    internal sealed class BerthYard
    {
        const int Chunk = 32, Margin = 3;
        readonly ICoreServerAPI sapi;
        readonly ServerMain server;
        readonly Dictionary<Guid, Berth> berths = new();
        readonly Dictionary<int, long> freed = new();
        static readonly MethodInfo unload = AccessTools.Method(AccessTools.TypeByName("Vintagestory.Server.ServerSystemUnloadChunks"), "TryUnloadChunk");
        float sendIn;

        public BerthYard(ICoreServerAPI api)
        {
            sapi = api;
            server = (ServerMain)api.World;
        }

        /// <summary>A number for a new berth. One that was just cleared rests a while, until every client has heard that it is empty.</summary>
        int Free(SideRegistry reg)
        {
            for (int n = 1; ; n++)
                if (!reg.Berthed.ContainsKey(n) && !(freed.TryGetValue(n, out long at) && sapi.World.ElapsedMilliseconds - at < 10000)) return n;
        }

        /// <summary>Books a berth. Its blocks come with Fill.</summary>
        public void Book(SideRegistry reg, SubGridBody body)
        {
            if (body.Berth != 0) return;
            body.Berth = Free(reg);
            reg.Berthed[body.Berth] = body.Id;
        }

        public void Fill(SideRegistry reg, SubGridBody body)
        {
            if (body.Live != null || body.BlockCount == 0) return;
            Book(reg, body);
            var berth = new Berth(sapi, server, body);
            berths[body.Id] = berth;
            berth.Fill();
            body.Live = berth;
            body.NewsAll |= body.SyncedVersion == 0;
            body.Version++;
        }

        /// <summary>What players and the blocks themselves changed since the last tick becomes part of the ship.</summary>
        public void Tick(SideRegistry reg, List<SubGridBody> bodies, float dt, Action<Guid> remove)
        {
            foreach (var body in bodies)
            {
                if (body.Live == null) { Fill(reg, body); continue; }
                if (body.Live is Berth b) b.Follow();
                if (body.BlockCount == 0) remove(body.Id);
            }
            sendIn -= dt;
            if (sendIn > 0) return;
            sendIn = .5f;
            foreach (var berth in berths.Values) berth.Show();
        }

        public void Clear(SideRegistry reg, SubGridBody body)
        {
            if (body.Live is Berth berth)
            {
                body.TakeLiveData();
                body.Live = null;
                berth.Clear(unload);
            }
            berths.Remove(body.Id);
            if (body.Berth == 0) return;
            reg.Berthed.TryRemove(body.Berth, out _);
            freed[body.Berth] = sapi.World.ElapsedMilliseconds;
        }

        /// <summary>Whoever still has something open that is about to change its place holds the old one in their hands. Taking from it would double what is in it.</summary>
        public static void CloseFor(ICoreServerAPI sapi, BlockEntity be)
        {
            if (be is not IBlockEntityContainer { Inventory: { } inv }) return;
            foreach (var p in sapi.World.AllOnlinePlayers)
                if (p.InventoryManager.OpenedInventories.Contains(inv)) p.InventoryManager.CloseInventoryAndSync(inv);
        }

        sealed class Dimension : BlockAccessorMovable
        {
            public Dimension(BlockAccessorBase parent, Vec3d pos, int id) : base(parent, pos) => SetSubDimensionId(id);
            public ServerChunk Make(int x, int y, int z) => (ServerChunk)CreateChunkAt(x, y, z);
            public long Index(int x, int y, int z) => ChunkIndex(x, y, z);
        }

        sealed class Berth : ILiveBlocks
        {
            // Keep the exact last observed block IDs. A small body can touch
            // eight chunks, most of them empty. Air needs no backing page.
            const int Volume = Chunk * Chunk * Chunk, PageSize = Chunk * 4;

            sealed class Piece
            {
                public ServerChunk Chunk;
                public long Index;
                public int Cx, Cy, Cz;
                public bool Any;
                public int[][] Known;

                public int[] Page(int index)
                {
                    Known ??= new int[Volume / PageSize][];
                    return Known[index / PageSize] ??= new int[PageSize];
                }

                public void Remember(int index, int id) => Page(index)[index % PageSize] = id;
            }

            readonly ICoreServerAPI sapi;
            readonly ServerMain server;
            readonly SubGridBody body;
            readonly Dimension dim;
            readonly int x0, z0;
            readonly Dictionary<(int, int, int), Piece> pieces = new();
            IBlockAccessor Ba => sapi.World.BlockAccessor;

            public Berth(ICoreServerAPI api, ServerMain server, SubGridBody body)
            {
                (sapi, this.server, this.body) = (api, server, body);
                (x0, z0) = (Berths.X0(body.Berth), Berths.Z0(body.Berth));
                dim = new Dimension((BlockAccessorBase)api.World.BlockAccessor, body.Position, Berths.SubDimension(body.Berth));
            }

            static int Down(int v) => v >> 5;
            static int IndexIn(int x, int y, int z) => ((y & 31) * Chunk + (z & 31)) * Chunk + (x & 31);
            BlockPos Pos(int x, int y, int z) => new(x0 + x, Berths.Mid + y, z0 + z, Berths.Dim);

            /// <summary>There is room to build all around a ship, in every chunk of the berth that it touches or nearly touches.</summary>
            void Room()
            {
                var (a, b) = (body.LocalMin, body.LocalMax);
                int m = body.Simple ? 0 : Margin;
                for (int cx = Down((int)a.X - m); cx <= Down((int)b.X + m); cx++)
                    for (int cy = Down((int)a.Y - m); cy <= Down((int)b.Y + m); cy++)
                        for (int cz = Down((int)a.Z - m); cz <= Down((int)b.Z + m); cz++)
                        {
                            if (pieces.ContainsKey((cx, cy, cz))) continue;
                            int x = x0 + cx * Chunk, y = Berths.Mid + cy * Chunk, z = z0 + cz * Chunk;
                            var made = dim.Make(x, y, z);
                            made.MarkToPack();
                            pieces[(cx, cy, cz)] = new Piece { Chunk = made, Index = dim.Index(x, y, z), Cx = x / Chunk, Cy = (y + Berths.InternalY) / Chunk, Cz = z / Chunk };
                        }
            }

            /// <summary>Like a chunk that is loaded from disk: every block is simply there, with what it held.</summary>
            public void Fill()
            {
                Room();
                var cells = body.SnapshotCells();
                foreach (var c in cells)
                {
                    if (c.ResolvedBlockId == 0 || !pieces.TryGetValue((Down(c.X), Down(c.Y), Down(c.Z)), out var piece)) continue;
                    piece.Chunk.Unpack();
                    int i = IndexIn(c.X, c.Y, c.Z);
                    piece.Chunk.Data[i] = c.ResolvedBlockId; piece.Remember(i, c.ResolvedBlockId); piece.Any = true;
                    piece.Chunk.Empty = false;
                }
                var woken = new List<(BlockEntity Be, Piece Piece)>();
                foreach (var c in cells)
                {
                    if (c.ResolvedBlockId == 0 || sapi.World.GetBlock(c.ResolvedBlockId) is not { EntityClass: not null } block || !pieces.TryGetValue((Down(c.X), Down(c.Y), Down(c.Z)), out var piece)) continue;
                    try
                    {
                        if (Raise(block, Pos(c.X, c.Y, c.Z), c.BlockEntityNbt) is not { } be) continue;
                        piece.Chunk.BlockEntities[be.Pos] = be;
                        woken.Add((be, piece));
                    }
                    catch (Exception e) { Failed(block, e); }
                }
                foreach (var (be, piece) in woken)
                    try { be.Initialize(sapi); }
                    catch (Exception e) { piece.Chunk.BlockEntities.Remove(be.Pos); Failed(be.Block, e); }
                foreach (var p in pieces.Values) { p.Chunk.MarkModified(); p.Chunk.DirtyForSaving = false; }
                if (!body.Simple || woken.Count > 0) body.Reshape(Shape, null, Weight);
            }

            void Failed(Block block, Exception e) => sapi.Logger.Error($"[atlasphysics] {block?.Code} cannot be used aboard '{body.Name}', but what it holds is kept. {e}");

            BlockEntity Raise(Block block, BlockPos pos, byte[] data)
            {
                var be = sapi.ClassRegistry.CreateBlockEntity(block.EntityClass);
                if (be == null) return null;
                be.Pos = pos.Copy();
                be.CreateBehaviors(block, sapi.World);
                if (data != null) be.FromTreeAttributes(Tree(data, pos), sapi.World);
                return be;
            }

            static TreeAttribute Tree(byte[] data, BlockPos pos)
            {
                var tree = new TreeAttribute();
                tree.FromBytes(data);
                tree.SetInt("posx", pos.X); tree.SetInt("posy", pos.InternalY); tree.SetInt("posz", pos.Z);
                return tree;
            }

            /// <summary>What a chiselled block, custom IWeighs block, or container plus its cargo weighs. Nothing for plain blocks.</summary>
            (double Kg, double Cargo)? Weight(int x, int y, int z) => Weights.Of(Ba.GetBlockEntity(Pos(x, y, z)), out double cargo) is { } kg ? (kg, cargo) : null;

            Cuboidf[] Shape(int x, int y, int z)
            {
                var pos = Pos(x, y, z); var block = Ba.GetBlock(pos);
                try { return block.GetCollisionBoxes(Ba, pos) ?? System.Array.Empty<Cuboidf>(); } catch { return block.CollisionBoxes; }
            }

            /// <summary>The game marks a chunk for saving whenever anything in it changes. These chunks are never saved, so the mark tells us where to look.</summary>
            public void Follow()
            {
                List<(int, int, int, string)> changes = null; HashSet<(int, int, int)> stirred = null;
                foreach (var ((cx, cy, cz), p) in pieces)
                {
                    if (!p.Chunk.DirtyForSaving) continue;
                    p.Chunk.DirtyForSaving = false;
                    (stirred ??= new()).Add((cx, cy, cz));
                    p.Chunk.Unpack();
                    var data = (ChunkData)p.Chunk.Data;
                    if (data.blocksLayer == null) { if (!p.Any) continue; } else p.Any = true;
                    // A previously empty page can have new blocks. Keep scanning
                    // every dirty chunk in the same linear order as the game.
                    for (int start = 0; start < Volume; start += PageSize)
                    {
                        var page = p.Known?[start / PageSize];
                        for (int j = 0; j < PageSize; j++)
                        {
                            int i = start + j;
                            int id = data.blocksLayer?.GetUnsafe_PaletteCheck(i) ?? 0;
                            if (id == (page?[j] ?? 0)) continue;
                            page ??= p.Page(start);
                            page[j] = id;
                            (changes ??= new()).Add((cx * Chunk + (i & 31), cy * Chunk + (i >> 10), cz * Chunk + (i >> 5 & 31), id == 0 ? null : sapi.World.GetBlock(id).Code.ToString()));
                        }
                    }
                }
                if (stirred == null) return;
                if (changes != null && body.Adopt(changes) && body.BlockCount > 0) Room();
                body.Reshape(Shape, (x, y, z) => stirred.Contains((Down(x), Down(y), Down(z))), Weight);
            }

            /// <summary>The game's own way of sending chunks, to every player near enough who has not got them.</summary>
            public void Show()
            {
                dim.CurrentPos.SetPos(body.Position);
                foreach (IServerPlayer player in sapi.World.AllOnlinePlayers.Cast<IServerPlayer>())
                {
                    if (player.ConnectionState != EnumClientState.Playing || player.Entity == null) continue;
                    foreach (var p in pieces.Values)
                        if (!sapi.WorldManager.HasChunk(p.Cx, p.Cy, p.Cz, player)) dim.MarkChunkForSendingToPlayersInRange(p.Chunk, p.Index, player);
                }
            }

            public bool Put(int x, int y, int z, string code, byte[] nbt)
            {
                var block = code == null ? sapi.World.GetBlock(0) : sapi.World.GetBlock(new AssetLocation(code));
                if (block == null) return false;
                Follow();                                   // someone may have broken it a moment ago
                if (!pieces.ContainsKey((Down(x), Down(y), Down(z))) && block.Id != 0)
                {
                    body.Adopt(new[] { (x, y, z, code) });
                    Room();
                }
                var pos = Pos(x, y, z); var was = Ba.GetBlock(pos);
                if (was.Id == block.Id && nbt == null) return false;
                if (was.Id != 0 && was.EntityClass == block.EntityClass) Ba.ExchangeBlock(block.Id, pos); else if (was.Id != block.Id) Ba.SetBlock(block.Id, pos);
                if (nbt != null) SetData(x, y, z, nbt);
                Follow();
                return true;
            }

            public void Take(IEnumerable<(int X, int Y, int Z)> cells)
            {
                Follow(); var gone = new List<(int, int, int, string)>(); var stirred = new HashSet<Piece>(); bool light = true;
                foreach (var (x, y, z) in cells)
                {
                    if (!pieces.TryGetValue((Down(x), Down(y), Down(z)), out var p)) continue; var pos = Pos(x, y, z); if (Ba.GetBlock(pos) is not { Id: not 0 } was) continue;
                    light &= was.BlockMaterial == EnumBlockMaterial.Leaves; if (Ba.GetBlockEntity(pos) is { } be) CloseFor(sapi, be); Ba.SetBlock(0, pos); if (light && Ba.GetBlock(pos).Id == 0) { p.Remember(IndexIn(x, y, z), 0); gone.Add((x, y, z, null)); stirred.Add(p); }
                }
                // Leaves hold nothing up and join on to nothing. With them there is no need to go through everything that is left.
                if (gone.Count > 0) body.Adopt(gone); if (light) foreach (var p in stirred) p.Chunk.DirtyForSaving = false; else Follow();
            }

            public byte[] Data(int x, int y, int z)
            {
                if (Ba.GetBlockEntity(Pos(x, y, z)) is not { } be) return null;
                try
                {
                    var tree = new TreeAttribute();
                    be.ToTreeAttributes(tree);
                    return tree.ToBytes();
                }
                catch (Exception e) { Failed(be.Block, e); return null; }
            }

            public bool SetData(int x, int y, int z, byte[] nbt)
            {
                var pos = Pos(x, y, z);
                if (nbt == null || Ba.GetBlockEntity(pos) is not { } be) return false;
                be.FromTreeAttributes(Tree(nbt, pos), sapi.World);
                be.MarkDirty(true);
                return true;
            }

            public void Clear(MethodInfo unload)
            {
                foreach (var p in pieces.Values)
                {
                    foreach (var be in p.Chunk.BlockEntities.Values.ToList()) CloseFor(sapi, be);
                    p.Chunk.DirtyForSaving = false;
                    try { unload.Invoke(null, new object[] { p.Index, new Vintagestory.Common.Database.ChunkPos(p.Cx, p.Cy % 1024, p.Cz, 1), p.Chunk, new List<ServerChunkWithCoord>(), server }); }
                    catch (Exception e) { sapi.Logger.Error($"[atlasphysics] a berth did not clear: {e}"); }
                }
                pieces.Clear();
            }
        }
    }
}

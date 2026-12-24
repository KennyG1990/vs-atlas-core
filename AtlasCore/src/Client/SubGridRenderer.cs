using System;
using System.Collections.Generic;
using AtlasCore.Api;
using AtlasCore.Math;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Client
{
    internal sealed class CachedBodyMesh : IDisposable
    {
        public long MeshVersion;
        public MultiTextureMeshRef MeshRef;
        public void Dispose()
        {
            MeshRef?.Dispose();
            MeshRef = null;
        }
    }

    internal sealed class SubGridRenderer : IRenderer
    {
        const string DebugLinesCacheKey = "atlasphysics.debug.lines";
        const string HostWantDebugKey = "vs.debug.want";

        readonly ICoreClientAPI capi;
        readonly Dictionary<Guid, CachedBodyMesh> meshCache = new();
        readonly float[] modelMat = Mat4f.Create();
        readonly float[] rotMat = Mat4f.Create();
        readonly List<double[]> debugLines = new();

        public bool ClientDebugDraw { get; set; }
        public double RenderOrder => 0.45;
        public int RenderRange => 256;

        public SubGridRenderer(ICoreClientAPI capi) => this.capi = capi;

        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            if (capi?.World?.Player?.Entity == null) return;
            var reg = AtlasGridRegistry.ForSide(EnumAppSide.Client);
            if (reg == null) return;

            if (stage == EnumRenderStage.Opaque)
            {
                RenderOpaqueBodies(reg, deltaTime);
            }
            else if (stage == EnumRenderStage.AfterFinalComposition)
            {
                PublishAndDrawWireframes(reg);
            }
        }

        void RenderOpaqueBodies(SideRegistry reg, float deltaTime)
        {
            PruneStaleMeshes(reg);
            if (reg.Bodies.IsEmpty) return;

            var cam = capi.World.Player.Entity.CameraPos;
            var render = capi.Render;
            long nowMs = capi.ElapsedMilliseconds;

            foreach (var body in reg.Bodies.Values)
            {
                if (body.BlockCount == 0) continue;
                var mmr = EnsureMesh(body);
                if (mmr == null || mmr.Disposed || mmr.meshrefs == null || mmr.meshrefs.Length == 0) continue;

                body.CurrentInterpolatedPose(nowMs, out var pos, out var rot);
                rot.ToMat4f(rotMat);

                var com = body.LocalCenterOfMass;
                Mat4f.Identity(modelMat);
                Mat4f.Translate(modelMat, modelMat,
                    (float)(pos.X - cam.X),
                    (float)(pos.Y - cam.Y),
                    (float)(pos.Z - cam.Z));
                Mat4f.Mul(modelMat, modelMat, rotMat);
                Mat4f.Translate(modelMat, modelMat, (float)(-com.X), (float)(-com.Y), (float)(-com.Z));

                int bx = (int)System.Math.Floor(pos.X);
                int by = System.Math.Floor(pos.Y) is double y ? (int)System.Math.Clamp(y, 1, 250) : 128;
                int bz = (int)System.Math.Floor(pos.Z);

                var prog = render.PreparedStandardShader(bx, by, bz);
                prog.ModelMatrix = modelMat;
                prog.ViewMatrix = render.CameraMatrixOriginf;
                prog.ProjectionMatrix = render.CurrentProjectionMatrix;
                prog.NormalShaded = 1;
                for (int i = 0; i < mmr.meshrefs.Length; i++)
                {
                    if (mmr.meshrefs[i] == null || mmr.meshrefs[i].Disposed) continue;
                    prog.Tex2D = mmr.textureids[i];
                    render.RenderMesh(mmr.meshrefs[i]);
                }
                prog.Stop();
            }
        }

        MultiTextureMeshRef EnsureMesh(SubGridBody body)
        {
            if (meshCache.TryGetValue(body.Id, out var entry) && entry.MeshVersion == body.MeshVersion && entry.MeshRef != null && !entry.MeshRef.Disposed)
                return entry.MeshRef;

            body.AttachWorld(capi.World);
            MeshData combined = null;
            foreach (var cell in body.SnapshotCells())
            {
                if (cell.ResolvedBlockId <= 0) continue;
                var block = capi.World.Blocks[cell.ResolvedBlockId];
                if (block == null || block.Id == 0) continue;
                MeshData part = null;
                try { capi.Tesselator.TesselateBlock(block, out part); } catch { part = null; }
                if (part == null || part.VerticesCount == 0)
                {
                    var fallback = capi.World.GetBlock(new AssetLocation("atlasphysics:dev-part-anchor"));
                    if (fallback != null && fallback.Id != 0)
                    {
                        try { capi.Tesselator.TesselateBlock(fallback, out part); } catch { part = null; }
                    }
                }
                if (part == null || part.VerticesCount == 0) continue;
                combined ??= part.EmptyClone();
                combined.AddMeshData(part, cell.X, cell.Y, cell.Z);
            }

            entry?.Dispose();
            if (combined == null || combined.VerticesCount == 0)
            {
                meshCache.Remove(body.Id);
                return null;
            }

            var uploaded = capi.Render.UploadMultiTextureMesh(combined);
            meshCache[body.Id] = new CachedBodyMesh { MeshVersion = body.MeshVersion, MeshRef = uploaded };
            return uploaded;
        }

        void PruneStaleMeshes(SideRegistry reg)
        {
            if (meshCache.Count == 0) return;
            List<Guid> toRemove = null;
            foreach (var kv in meshCache)
            {
                if (!reg.Bodies.ContainsKey(kv.Key))
                {
                    toRemove ??= new List<Guid>();
                    toRemove.Add(kv.Key);
                }
            }
            if (toRemove != null)
            {
                foreach (var id in toRemove)
                {
                    if (meshCache.TryGetValue(id, out var cached)) cached.Dispose();
                    meshCache.Remove(id);
                }
            }
        }

        void PublishAndDrawWireframes(SideRegistry reg)
        {
            bool hostWants = capi.ObjectCache != null && capi.ObjectCache.ContainsKey(HostWantDebugKey);
            bool anyWant = ClientDebugDraw || hostWants;
            if (!anyWant || reg.Bodies.IsEmpty)
            {
                debugLines.Clear();
                capi.ObjectCache?.Remove(DebugLinesCacheKey);
                return;
            }

            debugLines.Clear();
            void AddSeg(Vec3d a, Vec3d b, int argb)
            {
                if (debugLines.Count >= 1024) return;
                debugLines.Add(new[] { a.X, a.Y, a.Z, b.X, b.Y, b.Z, (double)unchecked((int)argb) });
            }

            long nowMs = capi.ElapsedMilliseconds;
            foreach (var body in reg.Bodies.Values)
            {
                if (body.BlockCount == 0) continue;
                body.CurrentInterpolatedPose(nowMs, out var bPos, out var bRot);
                var corners = body.WorldObbCornersAt(bPos, bRot);
                int col = body.IsAnchored ? unchecked((int)0xFF8899FF) : (body.IsSleeping ? unchecked((int)0xFF55AA99) : unchecked((int)0xFF38E8D8));
                int[][] edges =
                {
                    new[]{0,1}, new[]{1,2}, new[]{2,3}, new[]{3,0},
                    new[]{4,5}, new[]{5,6}, new[]{6,7}, new[]{7,4},
                    new[]{0,4}, new[]{1,5}, new[]{2,6}, new[]{3,7}
                };
                foreach (var e in edges) AddSeg(corners[e[0]], corners[e[1]], col);

                // CoM marker + velocity ray
                AddSeg(bPos - new Vec3d(0.25, 0, 0), bPos + new Vec3d(0.25, 0, 0), unchecked((int)0xFFFFD844));
                AddSeg(bPos - new Vec3d(0, 0.25, 0), bPos + new Vec3d(0, 0.25, 0), unchecked((int)0xFFFFD844));
                if (body.LinearVelocity.LengthSq() > 1e-4)
                    AddSeg(bPos, bPos + body.LinearVelocity * 0.6, unchecked((int)0xFFFFAA22));
            }

            foreach (var jSpec in reg.Joints.SnapshotSpecs())
            {
                if (!reg.Bodies.TryGetValue(jSpec.BodyAId, out var a)) continue;
                a.CurrentInterpolatedPose(nowMs, out var aPos, out var aRot);
                var pA = aPos + aRot.RotateVector(jSpec.LocalAnchorA - a.LocalCenterOfMass);
                Vec3d pB = null;
                if (jSpec.BodyBId != Guid.Empty && reg.Bodies.TryGetValue(jSpec.BodyBId, out var b))
                {
                    b.CurrentInterpolatedPose(nowMs, out var bPos, out var bRot);
                    pB = bPos + bRot.RotateVector(jSpec.LocalAnchorB - b.LocalCenterOfMass);
                }
                else if (jSpec.TargetEntityId > 0 && capi.World.GetEntityById(jSpec.TargetEntityId) is { } ent)
                    pB = new Vec3d(ent.Pos.X, ent.Pos.Y + 0.5, ent.Pos.Z);
                else if (jSpec.Type == JointType.WheelSuspension)
                    pB = pA + aRot.RotateVector(new Vec3d(0, -jSpec.RestLength, 0));

                if (pB != null)
                {
                    int jCol = jSpec.Type == JointType.WheelSuspension ? unchecked((int)0xFF66FF66) : unchecked((int)0xFFFF7043);
                    AddSeg(pA, pB, jCol);
                }
            }

            if (capi.ObjectCache != null)
                capi.ObjectCache[DebugLinesCacheKey] = debugLines;

            // If user toggled .atlasclient debug on standalone client (without an overlay host), draw lines directly too.
            if (ClientDebugDraw && !hostWants)
            {
                var ep = capi.World.Player.Entity.Pos;
                var origin = new BlockPos((int)System.Math.Floor(ep.X), (int)System.Math.Floor(ep.Y), (int)System.Math.Floor(ep.Z), ep.Dimension);
                foreach (var seg in debugLines)
                {
                    capi.Render.RenderLine(
                        origin,
                        (float)(seg[0] - origin.X), (float)(seg[1] - origin.Y), (float)(seg[2] - origin.Z),
                        (float)(seg[3] - origin.X), (float)(seg[4] - origin.Y), (float)(seg[5] - origin.Z),
                        unchecked((int)(long)seg[6]));
                }
            }
        }

        public void Dispose()
        {
            foreach (var entry in meshCache.Values) entry.Dispose();
            meshCache.Clear();
            debugLines.Clear();
            capi?.ObjectCache?.Remove(DebugLinesCacheKey);
        }
    }
}

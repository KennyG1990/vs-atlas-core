using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using AtlasCore.Math;
using AtlasCore.Physics;
using AtlasCore.Runtime;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace AtlasCore.Client
{
    /// <summary>
    /// Flames, sparks and splinters aboard live among the ship's blocks, where they bounce on the deck, and are carried over to where the ship is only when they are drawn.
    /// The game draws most particles from a queue that runs a quarter of a second late. A moving ship would leave them behind otherwise. Smoke belongs to the air and stays there.
    /// </summary>
    internal static class BerthParticles
    {
        /// <summary>How late the queue is: it holds up to four steps of a sixteenth of a second, and the one being drawn.</summary>
        const double Late = 4.5 / 16;

        /// <summary>A particle aboard in one step of the queue: its place in the list, where it was on the ship and how far the step takes it.</summary>
        readonly record struct Rider(int Index, int Berth, double X, double Y, double Z, float Dx, float Dy, float Dz);
        static readonly ConcurrentDictionary<MeshData, List<Rider>> queue = new(ReferenceEqualityComparer.Instance as IEqualityComparer<MeshData>);

        sealed class Reading { public int Position = -1; public float Part; }
        static readonly Dictionary<ParticlePoolQuads, Reading> readings = new();
        static AccessTools.FieldRef<ParticlePoolQuads, MeshData[]> buffers;
        static AccessTools.FieldRef<ParticlePoolQuads, float[]> stepTimes;
        static AccessTools.FieldRef<ParticlePoolQuads, int> readPosition;
        static AccessTools.FieldRef<ParticlePoolQuads, ClientMain> gameOf;

        public static void Install(Harmony h)
        {
            queue.Clear(); readings.Clear();
            try
            {
                buffers = AccessTools.FieldRefAccess<ParticlePoolQuads, MeshData[]>("updateBuffers");
                stepTimes = AccessTools.FieldRefAccess<ParticlePoolQuads, float[]>("tickTimes");
                readPosition = AccessTools.FieldRefAccess<ParticlePoolQuads, int>("readPosition");
                gameOf = AccessTools.FieldRefAccess<ParticlePoolQuads, ClientMain>("game");
            }
            catch (Exception) { BerthPatches.Missing.Add("ParticlePoolQuads"); return; }
            BerthPatches.Hook(h, AccessTools.Method(typeof(ParticleGeneric), "Spawned"), "ParticleGeneric.Spawned", typeof(BerthParticles), nameof(Born));
            BerthPatches.Hook(h, AccessTools.Method(typeof(ParticleGeneric), "UpdateBuffers"), "ParticleGeneric.UpdateBuffers", typeof(BerthParticles), nameof(BeforeListed), nameof(Listed));
            BerthPatches.Hook(h, AccessTools.Method(typeof(ParticlePoolQuads), "ProcessParticlesFromOffThread"), "ParticlePoolQuads.ProcessParticlesFromOffThread", typeof(BerthParticles), postfix: nameof(Drawn));
        }

        static bool Queued => Environment.CurrentManagedThreadId != RuntimeEnv.MainThreadId;

        static void Born(ParticleGeneric __instance)
        {
            var p = __instance.Position;
            if (!Berths.South(p.Z)) return;
            if (p.Y < Berths.InternalY) p.Y += Berths.InternalY;
            bool smoke = (__instance.VertexFlags & VertexFlags.GlowLevelBitMask) == 0 && __instance.GravityStrength <= 0;
            if (!smoke || !Berths.Real(EnumAppSide.Client, p.X, p.Y, p.Z, out var body, out var w)) return;
            if (Queued) w += body.VelocityAt(w) * Late;
            p.Set(w.X, w.Y, w.Z);
            var v = body.DirectionToWorld(new Vec3d(__instance.Velocity.X, __instance.Velocity.Y, __instance.Velocity.Z));
            __instance.Velocity.Set((float)v.X, (float)v.Y, (float)v.Z);
            __instance.StartingVelocity.Set(__instance.Velocity);
        }

        static void BeforeListed(MeshData buffer, int posPosition)
        {
            if (posPosition == 0 && queue.TryGetValue(buffer, out var list)) list.Clear();
        }

        static void Listed(ParticleGeneric __instance, MeshData buffer, Vec3d cameraPos, int posPosition)
        {
            var p = __instance.Position;
            if (!Berths.South(p.Z)) return;
            int at = posPosition - 4, berth = Berths.NumberAt((int)p.X, (int)p.Z); float left = 1 - __instance.prevPosAdvance; var to = buffer.CustomFloats.Values;
            var r = new Rider(at / 4, berth, p.X - Berths.X0(berth) - __instance.prevPosDeltaX * left, p.Y - Berths.InternalY - Berths.Mid - __instance.prevPosDeltaY * left, p.Z - Berths.Z0(berth) - __instance.prevPosDeltaZ * left,
                __instance.prevPosDeltaX, __instance.prevPosDeltaY, __instance.prevPosDeltaZ);
            if (Queued) { to[at] = to[at + 1] = to[at + 2] = 0; queue.GetOrAdd(buffer, _ => new List<Rider>()).Add(r); }
            else Put(r, 0, to, cameraPos);
        }

        static void Put(in Rider r, float part, float[] to, Vec3d cameraPos)
        {
            int at = r.Index * 4;
            if (Berths.At(EnumAppSide.Client, Berths.X0(r.Berth), Berths.Z0(r.Berth)) is not { } body) { to[at + 3] = 0; return; }       // its ship is gone
            var w = body.LocalToWorld(new Vec3d(r.X + r.Dx * part, r.Y + r.Dy * part, r.Z + r.Dz * part));
            to[at] = (float)(w.X - cameraPos.X); to[at + 1] = (float)(w.Y - cameraPos.Y); to[at + 2] = (float)(w.Z - cameraPos.Z);
        }

        /// <summary>The game has moved the list on by one frame. What is aboard goes to where the ship is in this very frame.</summary>
        static void Drawn(ParticlePoolQuads __instance, float dt, Vec3d cameraPos)
        {
            int read = readPosition(__instance);
            if (!readings.TryGetValue(__instance, out var now)) readings[__instance] = now = new Reading();
            if (now.Position != read) { now.Position = read; now.Part = 0; }
            now.Part += dt / stepTimes(__instance)[read];
            var buffer = buffers(__instance)[read];
            if (!queue.TryGetValue(buffer, out var list) || list.Count == 0) return;
            var to = buffer.CustomFloats.Values;
            foreach (var r in list) if (r.Index < buffer.VerticesCount) Put(r, now.Part, to, cameraPos);
            gameOf(__instance).Platform.UpdateMesh(__instance.Model, buffer);
        }
    }
}

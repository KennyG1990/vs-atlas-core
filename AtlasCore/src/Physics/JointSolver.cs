using System;
using System.Collections.Generic;
using AtlasCore.Api;
using AtlasCore.Math;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AtlasCore.Physics
{
    internal sealed class JointState
    {
        public JointSpec Spec { get; }
        public JointHandle Handle { get; }
        /// <summary>The body that hangs on this axle.</summary>
        public SubGridBody Turns { get; set; }

        public JointState(JointSpec spec)
        {
            Spec = spec;
            Handle = new JointHandle
            {
                Id = spec.Id,
                Type = spec.Type,
                BodyAId = spec.BodyAId,
                BodyBId = spec.BodyBId,
                TargetEntityId = spec.TargetEntityId
            };
        }
    }

    /// <summary>
    /// Deterministic sub-stepped XPBD constraint & vehicle suspension solver with weld-cycle rejection and anti-Clang clamping.
    /// </summary>
    internal sealed class JointSolver
    {
        readonly object gate = new();
        readonly Dictionary<Guid, JointState> joints = new();
        readonly AtlasConfig config;

        public JointSolver(AtlasConfig config) => this.config = config;

        public IReadOnlyList<JointHandle> GetAllHandles()
        {
            lock (gate)
            {
                var list = new List<JointHandle>(joints.Count);
                foreach (var j in joints.Values) list.Add(j.Handle);
                return list;
            }
        }

        public List<JointSpec> SnapshotSpecs()
        {
            lock (gate)
            {
                var list = new List<JointSpec>(joints.Count);
                foreach (var j in joints.Values) list.Add(j.Spec);
                return list;
            }
        }

        public JointHandle GetHandle(Guid id)
        {
            lock (gate) return joints.TryGetValue(id, out var j) ? j.Handle : null;
        }

        public bool Remove(Guid id)
        {
            lock (gate) { if (!joints.Remove(id, out var j)) return false; Loosen(j); return true; }
        }

        public void Clear()
        {
            lock (gate) { foreach (var j in joints.Values) Loosen(j); joints.Clear(); }
        }

        static void Loosen(JointState j) { if (j.Turns?.Axle is { } a && a.Handle == j.Handle) { j.Turns.Axle = null; j.Turns.Wake(); } }

        public bool TryAdd(JointSpec spec, System.Func<Guid, SubGridBody> lookup, out JointHandle handle, out string error)
        {
            handle = null;
            if (spec == null) { error = "JointSpec is null."; return false; }
            var bodyA = lookup(spec.BodyAId);
            if (bodyA == null) { error = $"BodyA {spec.BodyAId} does not exist."; return false; }
            if (spec.BodyBId != Guid.Empty && spec.BodyBId == spec.BodyAId) { error = "Cannot connect a body to itself."; return false; }
            if (spec.Type == JointType.Axle && (spec.BodyBId != Guid.Empty || bodyA.Axle is { } has && has.Handle.Id != spec.Id || !(spec.LocalAxisA?.LengthSq() > 1e-6) || !(spec.LocalAxisB?.LengthSq() > 1e-6))) { error = "An axle holds one body to the world."; return false; }

            lock (gate)
            {
                int countA = 0, countB = 0;
                foreach (var existing in joints.Values)
                {
                    if (existing.Spec.BodyAId == spec.BodyAId || existing.Spec.BodyBId == spec.BodyAId) countA++;
                    if (spec.BodyBId != Guid.Empty && (existing.Spec.BodyAId == spec.BodyBId || existing.Spec.BodyBId == spec.BodyBId)) countB++;
                }
                if (countA >= config.MaxJointsPerBody || (spec.BodyBId != Guid.Empty && countB >= config.MaxJointsPerBody))
                {
                    error = $"Joint limit ({config.MaxJointsPerBody}) exceeded.";
                    return false;
                }

                if (spec.Type == JointType.WeldDock && spec.BodyBId != Guid.Empty && WouldCreateWeldCycleLocked(spec.BodyAId, spec.BodyBId))
                {
                    error = "WeldDock rejected: circular weld graph detected.";
                    return false;
                }

                if (spec.Id == Guid.Empty) spec.Id = Guid.NewGuid();
                var state = new JointState(spec);
                joints[spec.Id] = state;
                if (spec.Type == JointType.Axle) { state.Turns = bodyA; bodyA.Axle = new Axle(spec, state.Handle, bodyA); }
                handle = state.Handle;
                error = null;
                bodyA.Wake();
                if (spec.BodyBId != Guid.Empty) lookup(spec.BodyBId)?.Wake();
                return true;
            }
        }

        bool WouldCreateWeldCycleLocked(Guid a, Guid b)
        {
            var visited = new HashSet<Guid>();
            var stack = new Stack<Guid>();
            stack.Push(a);
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                if (cur == b) return true;
                if (!visited.Add(cur)) continue;
                foreach (var j in joints.Values)
                {
                    if (j.Spec.Type != JointType.WeldDock) continue;
                    if (j.Spec.BodyAId == cur && j.Spec.BodyBId != Guid.Empty) stack.Push(j.Spec.BodyBId);
                    else if (j.Spec.BodyBId == cur) stack.Push(j.Spec.BodyAId);
                }
            }
            return false;
        }

        public bool AreJointConnected(Guid aId, Guid bId)
        {
            if (aId == Guid.Empty || bId == Guid.Empty) return false;
            if (aId == bId) return true;
            lock (gate)
            {
                if (joints.Count == 0) return false;
                var visited = new HashSet<Guid> { aId };
                var queue = new Queue<Guid>();
                queue.Enqueue(aId);
                while (queue.Count > 0)
                {
                    var cur = queue.Dequeue();
                    foreach (var j in joints.Values)
                    {
                        if (j.Spec.BodyBId == Guid.Empty) continue;
                        Guid next = Guid.Empty;
                        if (j.Spec.BodyAId == cur) next = j.Spec.BodyBId;
                        else if (j.Spec.BodyBId == cur) next = j.Spec.BodyAId;
                        if (next == Guid.Empty) continue;
                        if (next == bId) return true;
                        if (visited.Add(next)) queue.Enqueue(next);
                    }
                }
            }
            return false;
        }

        public void SolveStep(
            double dt,
            IWorldAccessor world,
            System.Func<Guid, SubGridBody> getBody,
            IReadOnlyCollection<SubGridBody> allBodies,
            IReadOnlySet<Guid> deferred = null)
        {
            var active = new List<JointState>();
            lock (gate) foreach (var j in joints.Values) if (j.Turns == null) active.Add(j);       // what hangs on an axle needs no solving
            if (active.Count == 0) return;

            const int subSteps = 4;
            const double forceScale = 1.0 / subSteps;
            double subDt = System.Math.Max(dt / subSteps, 1e-4);

            for (int step = 0; step < subSteps; step++)
            {
                foreach (var j in active)
                {
                    var bodyA = getBody(j.Spec.BodyAId);
                    if (bodyA == null) continue;
                    var bodyB = j.Spec.BodyBId != Guid.Empty ? getBody(j.Spec.BodyBId) : null;
                    if (bodyB == null && j.Spec.BodyBId != Guid.Empty) continue;      // the other one has gone, or has not arrived yet. That does not make it a joint to the world
                    if (deferred != null && (deferred.Contains(bodyA.Id) || (bodyB != null && deferred.Contains(bodyB.Id)))) continue;

                    switch (j.Spec.Type)
                    {
                        case JointType.RevoluteHinge:
                            SolvePositionalLink(j, bodyA, bodyB, subDt, forceScale, lockOrientation: false);
                            SolveHingeAngle(j, bodyA, bodyB, subDt, forceScale);
                            break;
                        case JointType.EntityDraftHitch:
                            SolveEntityHitch(j, bodyA, world, subDt, forceScale);
                            break;
                        case JointType.PrismaticSlider:
                            SolveSlider(j, bodyA, bodyB, subDt, forceScale);
                            break;
                        case JointType.WheelSuspension:
                            SolveWheelSuspension(j, bodyA, world, allBodies, subDt, forceScale);
                            break;
                        case JointType.RopeTether:
                            SolveRope(j, bodyA, bodyB, subDt, forceScale);
                            break;
                        case JointType.WeldDock:
                            SolvePositionalLink(j, bodyA, bodyB, subDt, forceScale, lockOrientation: true);
                            break;
                    }
                }
            }
        }

        void ApplyBoundedImpulsePair(SubGridBody a, SubGridBody b, Vec3d ptA, Vec3d ptB, Vec3d impulse)
        {
            double mag = impulse.Length();
            if (!double.IsFinite(mag) || mag < 1e-7) return;
            if (mag > config.MaxImpulsePerStep) impulse *= config.MaxImpulsePerStep / mag;

            if (!a.IsAnchored)
            {
                a.Wake();
                a.AddImpulse(impulse, ptA);
            }
            if (b != null && !b.IsAnchored)
            {
                b.Wake();
                b.AddImpulse(new Vec3d(-impulse.X, -impulse.Y, -impulse.Z), ptB);
            }
        }

        void SolvePositionalLink(JointState j, SubGridBody a, SubGridBody b, double subDt, double forceScale, bool lockOrientation)
        {
            var ptA = a.LocalToWorld(j.Spec.LocalAnchorA);
            var ptB = b != null ? b.LocalToWorld(j.Spec.LocalAnchorB) : j.Spec.LocalAnchorB;
            var err = ptB - ptA;
            double dist = err.Length();
            j.Handle.LastStrain = dist;

            double invMass = (a.IsAnchored ? 0.0 : 1.0 / a.Moves) + (b == null || b.IsAnchored ? 0.0 : 1.0 / b.Moves);
            if (invMass <= 0.0) return;

            var stiffness = System.Math.Clamp(j.Spec.Stiffness, 0.05, 1.0);
            double fullDt = subDt * 4.0;
            double beta = 0.22 * stiffness;
            var vA = a.LinearVelocity + SubGridBody.Cross(a.AngularVelocity, ptA - a.Position);
            var vB = b != null ? b.LinearVelocity + SubGridBody.Cross(b.AngularVelocity, ptB - b.Position) : new Vec3d();
            var relVel = vB - vA;
            var vCorr = new Vec3d(
                relVel.X + err.X * (beta / fullDt),
                relVel.Y + err.Y * (beta / fullDt),
                relVel.Z + err.Z * (beta / fullDt));

            ApplyBoundedImpulsePair(a, b, ptA, ptB, vCorr * (forceScale / invMass));

            if (lockOrientation && !a.IsAnchored)
            {
                var targetQ = b != null ? b.RotationQuat : QuaternionD.Identity;
                var qErr = QuaternionD.Multiply(targetQ, a.RotationQuat.Conjugate());
                if (qErr.W < 0) qErr = new QuaternionD(-qErr.X, -qErr.Y, -qErr.Z, -qErr.W);
                var angImp = new Vec3d(qErr.X * 2.0, qErr.Y * 2.0, qErr.Z * 2.0) * (a.Mass * 0.2);
                a.AddTorque(angImp * forceScale);
            }
        }

        void SolveHingeAngle(JointState j, SubGridBody a, SubGridBody b, double subDt, double forceScale)
        {
            double yawA = a.RotationQuat.ExtractYawRad();
            double yawB = b != null ? b.RotationQuat.ExtractYawRad() : 0.0;
            double relYaw = WrapAngle(yawA - yawB);
            j.Handle.CurrentAngleRad = relYaw;

            double target = j.Spec.MotorTarget;
            if (j.Spec.MaxLimit > j.Spec.MinLimit)
                target = System.Math.Clamp(target, j.Spec.MinLimit, j.Spec.MaxLimit);

            double err = WrapAngle(target - relYaw);
            if (System.Math.Abs(err) > 1e-4)
            {
                double relOmegaY = a.AngularVelocity.Y - (b?.AngularVelocity.Y ?? 0.0);
                double torque = System.Math.Clamp(err * 10000.0 * j.Spec.Stiffness - relOmegaY * 450.0, -10000.0, 10000.0);
                var axisW = a.RotationQuat.RotateVector(j.Spec.LocalAxisA).Normalize();
                var torqVec = axisW * (torque * forceScale);
                if (!a.IsAnchored) a.AddTorque(torqVec);
                if (b != null && !b.IsAnchored) b.AddTorque(new Vec3d(-torqVec.X, -torqVec.Y, -torqVec.Z));
            }
        }

        void SolveEntityHitch(JointState j, SubGridBody a, IWorldAccessor world, double subDt, double forceScale)
        {
            if (world == null || j.Spec.TargetEntityId <= 0 || a.IsAnchored) return;
            var entity = world.GetEntityById(j.Spec.TargetEntityId);
            if (entity == null) return;

            var hitchW = a.LocalToWorld(j.Spec.LocalAnchorA);
            var targetW = new Vec3d(entity.Pos.X, entity.Pos.Y + 0.5, entity.Pos.Z);
            var diff = targetW - hitchW;
            double dist = diff.Length();
            j.Handle.LastStrain = dist;

            double rest = System.Math.Max(0.4, j.Spec.RestLength);
            if (dist <= rest) return;

            var dir = diff / dist;
            double stretch = dist - rest;
            double forceMag = System.Math.Min(stretch * 4200.0 * j.Spec.Stiffness, 14000.0);
            var pull = dir * (forceMag * forceScale);
            a.AddForce(pull, hitchW);

            // Track gentle steer alignment angle toward hitch entity.
            j.Handle.CurrentAngleRad = WrapAngle(System.Math.Atan2(dir.X, dir.Z) - a.RotationQuat.ExtractYawRad());
        }

        void SolveSlider(JointState j, SubGridBody a, SubGridBody b, double subDt, double forceScale)
        {
            var ptA = a.LocalToWorld(j.Spec.LocalAnchorA);
            var ptB = b != null ? b.LocalToWorld(j.Spec.LocalAnchorB) : j.Spec.LocalAnchorB;
            var axisW = (b != null ? b.RotationQuat.RotateVector(j.Spec.LocalAxisB) : j.Spec.LocalAxisB).Normalize();
            var delta = ptA - ptB;
            double along = delta.Dot(axisW);
            j.Handle.CurrentAngleRad = along;

            double clamped = System.Math.Clamp(along, j.Spec.MinLimit, j.Spec.MaxLimit);
            var targetPos = ptB + axisW * clamped;
            var err = targetPos - ptA;
            j.Handle.LastStrain = err.Length();
            if (err.Length() > 1e-4 && !a.IsAnchored)
                a.AddImpulse(err * (a.Mass * 0.35 * forceScale), ptA);
        }

        void SolveWheelSuspension(JointState j, SubGridBody a, IWorldAccessor world, IReadOnlyCollection<SubGridBody> allBodies, double subDt, double forceScale)
        {
            if (a.IsAnchored || world == null) return;
            var mountW = a.LocalToWorld(j.Spec.LocalAnchorA);
            var downW = new Vec3d(0, -1, 0);
            double restLen = System.Math.Clamp(j.Spec.RestLength, 0.35, 2.5);

            double hitDist = double.MaxValue;
            SubGridBody carrierHit = null;

            // 1. Sample static terrain along suspension ray.
            for (int i = 1; i <= 12; i++)
            {
                double d = restLen * (i / 12.0);
                var sample = mountW + downW * d;
                var bpos = new BlockPos((int)System.Math.Floor(sample.X), (int)System.Math.Floor(sample.Y), (int)System.Math.Floor(sample.Z), 0);
                var block = world.BlockAccessor.GetBlock(bpos, BlockLayersAccess.MostSolid);
                if (block != null && block.Id != 0 && block.CollisionBoxes is { Length: > 0 })
                {
                    hitDist = d;
                    break;
                }
            }

            // 2. Also sample other moving SubGridBody decks (enables nested carriage-on-ferry!).
            foreach (var other in allBodies)
            {
                if (other.Id == a.Id || other.BlockCount <= a.BlockCount || AreJointConnected(a.Id, other.Id)) continue;
                if (mountW.SquareDistanceTo(other.Position) > (other.BoundingRadius + restLen + 2.0) * (other.BoundingRadius + restLen + 2.0))
                    continue;
                for (int i = 0; i <= 10; i++)
                {
                    double d = restLen * (i / 10.0);
                    double clampedD = System.Math.Max(0.05, d);
                    var sampleW = mountW + downW * d;
                    var loc = other.WorldToLocal(sampleW);
                    int lx = (int)System.Math.Floor(loc.X);
                    int ly = (int)System.Math.Floor(loc.Y);
                    int lz = (int)System.Math.Floor(loc.Z);
                    if (other.GetBlockCode(lx, ly, lz) != null)
                    {
                        if (clampedD <= hitDist + 0.05)
                        {
                            hitDist = clampedD;
                            carrierHit = other;
                        }
                        break;
                    }
                }
            }

            if (hitDist > restLen) { j.Handle.LastStrain = 0.0; return; }

            double comp = restLen - hitDist;
            j.Handle.LastStrain = comp;
            if (carrierHit != null) a.CarrierBodyId = carrierHit.Id;
            else a.WheelOnWorld = true;

            var upW = new Vec3d(0, 1, 0);
            var ptVel = a.LinearVelocity + SubGridBody.Cross(a.AngularVelocity, mountW - a.Position);
            double carrierVelY = carrierHit != null ? carrierHit.LinearVelocity.Y : 0.0;
            double vN = ptVel.Dot(upW) - carrierVelY;
            double k = a.Mass * 13.6 * j.Spec.Stiffness;
            double c = a.Mass * 8.8 * j.Spec.Damping;
            double normalForce = System.Math.Max(0.0, k * comp - c * vN);
            a.AddForce(upW * (normalForce * forceScale), mountW);
            double push = normalForce * forceScale * subDt * 4; if (push > 0) { if (carrierHit != null) a.Footing.On(carrierHit, push); else a.Footing.OnLand(push); }

            // Lateral tire grip scaled by steer angle so bogies turn cleanly instead of sliding sideways.
            var rightLocal = new Vec3d(System.Math.Cos(j.Spec.SteerAngleRad), 0, -System.Math.Sin(j.Spec.SteerAngleRad));
            var rightW = a.RotationQuat.RotateVector(rightLocal).Normalize();
            double latVel = ptVel.Dot(rightW) - (carrierHit != null ? carrierHit.LinearVelocity.Dot(rightW) : 0.0);
            a.AddForce(rightW * (-latVel * a.Mass * 3.5 * forceScale), mountW);
        }

        void SolveRope(JointState j, SubGridBody a, SubGridBody b, double subDt, double forceScale)
        {
            var ptA = a.LocalToWorld(j.Spec.LocalAnchorA);
            var ptB = b != null ? b.LocalToWorld(j.Spec.LocalAnchorB) : j.Spec.LocalAnchorB;
            var diff = ptB - ptA;
            double dist = diff.Length();
            double maxLen = System.Math.Max(0.25, j.Spec.RestLength);
            if (dist <= maxLen || dist < 1e-6) { j.Handle.LastStrain = 0.0; return; }

            j.Handle.LastStrain = dist - maxLen;
            var err = (diff / dist) * (dist - maxLen);
            ApplyBoundedImpulsePair(a, b, ptA, ptB, err * (a.Mass * 0.35 * j.Spec.Stiffness * forceScale));
        }

        static double WrapAngle(double a)
        {
            while (a > System.Math.PI) a -= 2.0 * System.Math.PI;
            while (a < -System.Math.PI) a += 2.0 * System.Math.PI;
            return a;
        }
    }
}

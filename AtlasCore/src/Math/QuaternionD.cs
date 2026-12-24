using System;
using AtlasCore.Api;
using Vintagestory.API.MathTools;

namespace AtlasCore.Math
{
    /// <summary>Double-precision quaternion avoiding precision loss on moving voxel sub-grids.</summary>
    public readonly struct QuaternionD
    {
        public readonly double X;
        public readonly double Y;
        public readonly double Z;
        public readonly double W;

        public static QuaternionD Identity => new(0.0, 0.0, 0.0, 1.0);

        public QuaternionD(double x, double y, double z, double w)
        {
            X = x; Y = y; Z = z; W = w;
        }

        public AtlasQuatD ToApi() => new(X, Y, Z, W);

        public static QuaternionD FromApi(AtlasQuatD q) => new QuaternionD(q.X, q.Y, q.Z, q.W).Normalized();

        public QuaternionD Normalized()
        {
            double lenSq = X * X + Y * Y + Z * Z + W * W;
            if (!double.IsFinite(lenSq) || lenSq < 1e-18) return Identity;
            double inv = 1.0 / System.Math.Sqrt(lenSq);
            return new QuaternionD(X * inv, Y * inv, Z * inv, W * inv);
        }

        public QuaternionD Conjugate() => new(-X, -Y, -Z, W);

        public static QuaternionD Multiply(QuaternionD a, QuaternionD b) => new(
            a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
            a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
            a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z
        );

        public static QuaternionD FromAxisAngle(Vec3d axis, double angleRad)
        {
            double len = axis.Length();
            if (!double.IsFinite(len) || len < 1e-12 || !double.IsFinite(angleRad)) return Identity;
            double half = 0.5 * angleRad;
            double s = System.Math.Sin(half) / len;
            return new QuaternionD(axis.X * s, axis.Y * s, axis.Z * s, System.Math.Cos(half)).Normalized();
        }

        public static QuaternionD FromYawPitchRoll(double yawRad, double pitchRad, double rollRad)
        {
            var qy = FromAxisAngle(new Vec3d(0, 1, 0), yawRad);
            var qx = FromAxisAngle(new Vec3d(1, 0, 0), pitchRad);
            var qz = FromAxisAngle(new Vec3d(0, 0, 1), rollRad);
            return Multiply(Multiply(qy, qx), qz).Normalized();
        }

        public Vec3d Rotate(Vec3d v) => RotateVector(v);

        public Vec3d RotateVector(Vec3d v)
        {
            double tx = 2.0 * (Y * v.Z - Z * v.Y);
            double ty = 2.0 * (Z * v.X - X * v.Z);
            double tz = 2.0 * (X * v.Y - Y * v.X);
            return new Vec3d(
                v.X + W * tx + (Y * tz - Z * ty),
                v.Y + W * ty + (Z * tx - X * tz),
                v.Z + W * tz + (X * ty - Y * tx)
            );
        }

        public Vec3d UnrotateVector(Vec3d v) => Conjugate().RotateVector(v);

        public double ExtractYawRad()
        {
            var fwd = RotateVector(new Vec3d(0, 0, 1));
            return System.Math.Atan2(fwd.X, fwd.Z);
        }

        public QuaternionD IntegrateAngularVelocity(Vec3d omega, double dt)
        {
            double speed = omega.Length();
            if (!double.IsFinite(speed) || speed < 1e-12 || dt <= 0.0) return this;
            var delta = FromAxisAngle(omega, speed * dt);
            return Multiply(delta, this).Normalized();
        }

        public static QuaternionD Slerp(QuaternionD a, QuaternionD b, double t)
        {
            t = System.Math.Clamp(t, 0.0, 1.0);
            double dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
            if (dot < 0.0)
            {
                b = new QuaternionD(-b.X, -b.Y, -b.Z, -b.W);
                dot = -dot;
            }
            if (dot > 0.9995)
            {
                return new QuaternionD(
                    a.X + t * (b.X - a.X),
                    a.Y + t * (b.Y - a.Y),
                    a.Z + t * (b.Z - a.Z),
                    a.W + t * (b.W - a.W)).Normalized();
            }
            double theta = System.Math.Acos(System.Math.Clamp(dot, -1.0, 1.0));
            double sinTheta = System.Math.Sin(theta);
            double w1 = System.Math.Sin((1.0 - t) * theta) / sinTheta;
            double w2 = System.Math.Sin(t * theta) / sinTheta;
            return new QuaternionD(
                w1 * a.X + w2 * b.X,
                w1 * a.Y + w2 * b.Y,
                w1 * a.Z + w2 * b.Z,
                w1 * a.W + w2 * b.W).Normalized();
        }

        /// <summary>Column-major 4x4 rotation matrix compatible with Vintage Story Mat4f.</summary>
        public void ToMat4f(float[] m)
        {
            double xx = X * X, yy = Y * Y, zz = Z * Z;
            double xy = X * Y, xz = X * Z, yz = Y * Z;
            double wx = W * X, wy = W * Y, wz = W * Z;

            m[0] = (float)(1.0 - 2.0 * (yy + zz));
            m[1] = (float)(2.0 * (xy + wz));
            m[2] = (float)(2.0 * (xz - wy));
            m[3] = 0f;

            m[4] = (float)(2.0 * (xy - wz));
            m[5] = (float)(1.0 - 2.0 * (xx + zz));
            m[6] = (float)(2.0 * (yz + wx));
            m[7] = 0f;

            m[8] = (float)(2.0 * (xz + wy));
            m[9] = (float)(2.0 * (yz - wx));
            m[10] = (float)(1.0 - 2.0 * (xx + yy));
            m[11] = 0f;

            m[12] = 0f; m[13] = 0f; m[14] = 0f; m[15] = 1f;
        }
    }
}

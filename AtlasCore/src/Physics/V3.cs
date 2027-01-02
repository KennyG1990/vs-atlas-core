using System.Runtime.CompilerServices;

namespace AtlasCore.Physics
{
    /// <summary>Three numbers without the garbage collector: ropes do a lot of sums.</summary>
    internal struct V3
    {
        public double X, Y, Z;
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static V3 operator +(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static V3 operator -(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public static V3 operator *(V3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public readonly double Dot(V3 b) => X * b.X + Y * b.Y + Z * b.Z;
        [MethodImpl(MethodImplOptions.AggressiveInlining)] public readonly V3 Cross(V3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public readonly double Length { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => System.Math.Sqrt(X * X + Y * Y + Z * Z); }
        public readonly bool Sound => double.IsFinite(X + Y + Z);
        public double this[int axis] { readonly get => axis == 0 ? X : axis == 1 ? Y : Z; set { if (axis == 0) X = value; else if (axis == 1) Y = value; else Z = value; } }
        public override readonly string ToString() => $"{X:0.00} {Y:0.00} {Z:0.00}";
    }
}

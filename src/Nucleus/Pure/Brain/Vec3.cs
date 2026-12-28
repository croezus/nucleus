using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// A plain 3D vector for the brain's pure logic (no Unity). Axes as in the game: x east, y up, z north.
    /// Positions are global (floating-origin independent); the Unity layer converts to and from <c>GlobalPosition</c> / <c>Vector3</c>.
    /// </summary>
    public struct Vec3 : IEquatable<Vec3>
    {
        public float X;
        public float Y;
        public float Z;

        public Vec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static readonly Vec3 Zero = new Vec3(0f, 0f, 0f);
        public static readonly Vec3 Up = new Vec3(0f, 1f, 0f);

        public float Length => (float)Math.Sqrt(X * X + Y * Y + Z * Z);

        public float SqrLength => X * X + Y * Y + Z * Z;

        /// <summary>Unit vector; zero stays zero.</summary>
        public Vec3 Normalized
        {
            get
            {
                float l = Length;
                return l > 1e-6f ? new Vec3(X / l, Y / l, Z / l) : Zero;
            }
        }

        /// <summary>The horizontal part (y = 0).</summary>
        public Vec3 Flat => new Vec3(X, 0f, Z);

        public bool IsFinite => !(float.IsNaN(X) || float.IsNaN(Y) || float.IsNaN(Z) || float.IsInfinity(X) || float.IsInfinity(Y) || float.IsInfinity(Z));

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        public static Vec3 operator -(Vec3 a) => new Vec3(-a.X, -a.Y, -a.Z);

        public static Vec3 operator *(Vec3 a, float k) => new Vec3(a.X * k, a.Y * k, a.Z * k);

        public static Vec3 operator *(float k, Vec3 a) => new Vec3(a.X * k, a.Y * k, a.Z * k);

        public static Vec3 operator /(Vec3 a, float k) => new Vec3(a.X / k, a.Y / k, a.Z / k);

        public static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public static Vec3 Cross(Vec3 a, Vec3 b) => new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        public static float Distance(Vec3 a, Vec3 b) => (a - b).Length;

        /// <summary>Angle between two vectors, degrees (0 when either is zero).</summary>
        public static float Angle(Vec3 a, Vec3 b)
        {
            float la = a.Length;
            float lb = b.Length;
            if (la < 1e-6f || lb < 1e-6f)
            {
                return 0f;
            }
            float c = Dot(a, b) / (la * lb);
            c = c < -1f ? -1f : c > 1f ? 1f : c;
            return (float)(Math.Acos(c) * 180.0 / Math.PI);
        }

        /// <summary>Rotates a vector about the vertical axis by <paramref name="degrees"/> (positive = clockwise seen from above, x east, z north).</summary>
        public static Vec3 RotateY(Vec3 v, float degrees)
        {
            double r = degrees * Math.PI / 180.0;
            float c = (float)Math.Cos(r);
            float s = (float)Math.Sin(r);
            return new Vec3(v.X * c + v.Z * s, v.Y, -v.X * s + v.Z * c);
        }

        public bool Equals(Vec3 other) => X == other.X && Y == other.Y && Z == other.Z;

        public override bool Equals(object obj) => obj is Vec3 v && Equals(v);

        public override int GetHashCode() => X.GetHashCode() ^ (Y.GetHashCode() << 2) ^ (Z.GetHashCode() >> 2);

        public override string ToString() => "(" + X.ToString("0.#") + ", " + Y.ToString("0.#") + ", " + Z.ToString("0.#") + ")";
    }
}

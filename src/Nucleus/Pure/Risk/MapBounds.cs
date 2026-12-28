using System;

namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// Pure, Unity-free map-border utilities for clamping friendly orbits/stations inside map bounds
    /// and steering evading aircraft back toward the map interior.
    /// Map coordinates are centred on the global origin: <c>[-sizeX/2, +sizeX/2] x [-sizeZ/2, +sizeZ/2]</c>.
    /// </summary>
    public static class MapBounds
    {
        /// <summary>Default inward safety margin (m) kept inside map borders for friendly orbits and evasion.</summary>
        public const double DefaultMarginMeters = 4000.0;

        /// <summary>
        /// True when <paramref name="p"/> lies within the map bounds inset by <paramref name="margin"/> metres.
        /// Returns <c>true</c> when map dimensions are non-positive (unknown).
        /// </summary>
        public static bool Contains(XZ p, double sizeX, double sizeZ, double margin = 0.0)
        {
            if (!(sizeX > 0.0) || !(sizeZ > 0.0))
            {
                return true;
            }
            double halfX = EffectiveHalf(sizeX, margin);
            double halfZ = EffectiveHalf(sizeZ, margin);
            return p.X >= -halfX && p.X <= halfX && p.Z >= -halfZ && p.Z <= halfZ;
        }

        /// <summary>
        /// Clamps <paramref name="p"/> inside map bounds inset by <paramref name="margin"/> metres.
        /// Returns <paramref name="p"/> unchanged when map dimensions are non-positive.
        /// </summary>
        public static XZ Clamp(XZ p, double sizeX, double sizeZ, double margin = DefaultMarginMeters)
        {
            if (!(sizeX > 0.0) || !(sizeZ > 0.0))
            {
                return p;
            }
            double halfX = EffectiveHalf(sizeX, margin);
            double halfZ = EffectiveHalf(sizeZ, margin);
            double cx = p.X < -halfX ? -halfX : (p.X > halfX ? halfX : p.X);
            double cz = p.Z < -halfZ ? -halfZ : (p.Z > halfZ ? halfZ : p.Z);
            return new XZ(cx, cz);
        }

        /// <summary>
        /// Returns <c>true</c> with a unit horizontal vector (<paramref name="bx"/>, <paramref name="bz"/>) pointing back
        /// into the map interior whenever <paramref name="p"/> is at or beyond <c>half - margin</c> on either axis.
        /// </summary>
        public static bool InwardBias(XZ p, double sizeX, double sizeZ, double margin, out double bx, out double bz)
        {
            bx = 0.0;
            bz = 0.0;
            if (!(sizeX > 0.0) || !(sizeZ > 0.0))
            {
                return false;
            }
            double halfX = EffectiveHalf(sizeX, margin);
            double halfZ = EffectiveHalf(sizeZ, margin);
            double dx = 0.0;
            double dz = 0.0;
            if (p.X > halfX)
            {
                dx = -(p.X - halfX);
            }
            else if (p.X < -halfX)
            {
                dx = -halfX - p.X;
            }
            if (p.Z > halfZ)
            {
                dz = -(p.Z - halfZ);
            }
            else if (p.Z < -halfZ)
            {
                dz = -halfZ - p.Z;
            }
            double lenSq = dx * dx + dz * dz;
            if (!(lenSq > 1e-6))
            {
                return false;
            }
            double inv = 1.0 / Math.Sqrt(lenSq);
            bx = dx * inv;
            bz = dz * inv;
            return true;
        }

        private static double EffectiveHalf(double size, double margin)
        {
            double half = size * 0.5;
            double m = margin > 0.0 ? margin : 0.0;
            if (half <= m)
            {
                return half * 0.5;
            }
            return half - m;
        }
    }
}

using System;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// An AWACS that is jammed near the edge of the jammer's range moves its orbit out of it (tracker #97). Deep inside it stays: the way
    /// out would take too long and leave the station empty.
    /// </summary>
    public static class AwacsJamEscape
    {
        /// <summary>The orbit keeps this distance to the edge of the jamming range, m.</summary>
        public const float Margin = 3000f;
        /// <summary>This long without jamming, the AWACS tries its station again.</summary>
        public const double QuietSeconds = 180.0;

        /// <summary>An AWACS already on its way out turns back only when it is this much deeper, m.</summary>
        public const float DepthHysteresis = 5000f;
        /// <summary>A point in use is kept up to this much more risk, so that it does not jump with every map update.</summary>
        public const float KeepRiskFactor = 1.4f;

        /// <summary>Straight away from the jammer first.</summary>
        private static readonly double[] Angles = { 0, 20, -20, 40, -40, 60, -60 };

        /// <param name="distance">From the AWACS to the jammer, m.</param>
        /// <param name="moving">It is already leaving.</param>
        public static bool CanGetOut(double distance, float range, float maxDepth, bool moving)
            => range - distance <= maxDepth + (moving ? DepthHysteresis : 0f);

        public static bool ShouldReturn(bool jammerAlive, double secondsSinceJam) => !jammerAlive || secondsSinceJam > QuietSeconds;

        /// <summary>
        /// The orbit's centre moved away from the jammer until the whole orbit is out of its range, or as far as allowed if that takes at
        /// least the centre out. False = the orbit is out of range anyway, or there is no such point.
        /// </summary>
        /// <param name="orbit">The normal place of the orbit; the shift is measured from it.</param>
        /// <param name="previous">The point in use, kept while the jammer does not reach the orbit there.</param>

        public static bool TryFind(XZ orbit, XZ jammer, float range, float orbitRadius, float maxShift, float alr, Func<XZ, float> risk,
            double mapX, double mapZ, bool hasPrevious, XZ previous, out XZ point)
        {
            point = orbit;
            double clear = range + orbitRadius + Margin;
            double vx = orbit.X - jammer.X;
            double vz = orbit.Z - jammer.Z;
            double len = Math.Sqrt(vx * vx + vz * vz);
            if (len >= clear || len < 1.0)
            {
                return false;
            }
            if (hasPrevious && XZ.Distance(previous, jammer) >= range + orbitRadius && XZ.Distance(previous, orbit) <= maxShift
                && risk(previous) <= alr * KeepRiskFactor)
            {
                point = previous;
                return true;
            }
            for (int i = 0; i < Angles.Length; i++)
            {
                double a = Angles[i] * Math.PI / 180.0;
                double ux = (vx * Math.Cos(a) - vz * Math.Sin(a)) / len;
                double uz = (vx * Math.Sin(a) + vz * Math.Cos(a)) / len;
                double along = vx * ux + vz * uz;
                double shift = Math.Min(maxShift, -along + Math.Sqrt(along * along - len * len + clear * clear));
                var p = new XZ(orbit.X + ux * shift, orbit.Z + uz * shift);
                if (XZ.Distance(p, jammer) >= range && MapBounds.Contains(p, mapX, mapZ, MapBounds.DefaultMarginMeters) && risk(p) <= alr)
                {
                    point = p;
                    return true;
                }
            }
            return false;
        }
    }
}

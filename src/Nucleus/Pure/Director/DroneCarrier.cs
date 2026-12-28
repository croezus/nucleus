using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// A C-75 Mercator that carries Q-4D drones to a strike and launches them in flight (DC1, tracker #103): when it is worth it, where it
    /// launches them, and what it does when its strike is over.
    /// </summary>
    public static class DroneCarrier
    {
        /// <summary>Drones of the game's only drone loadout, two with A-A and two with A-G missiles.</summary>
        public const int Drones = 4;
        public const double MinRelease = 25000.0;
        public const double MaxRelease = 60000.0;
        /// <summary>A point in use is kept up to this much more risk, so that it does not jump with every map update.</summary>
        public const float KeepRiskFactor = 1.4f;
        /// <summary>A target that moved farther than this needs a new point, m.</summary>
        public const double MaxTargetMove = 8000.0;
        private const double RangeStep = 5000.0;
        private const double PathStep = 4000.0;
        /// <summary>The first part of the way is over the own airbase, whatever the map says.</summary>
        private const double PathSkip = 8000.0;

        /// <summary>From the own side outwards; past 90° the point would lie behind the target.</summary>
        private static readonly double[] Angles = { 0, 15, -15, 30, -30, 45, -45, 60, -60, 75, -75, 90, -90 };

        /// <summary>The point nearest to the target on the own side with an acceptable risk there and on the straight way to it.</summary>
        /// <param name="home">Where the carrier comes from: its airbase, or its position in flight.</param>
        public static bool TryFindRelease(XZ target, XZ home, float alr, Func<XZ, float> risk, double mapX, double mapZ, out XZ point)
        {
            point = home;
            double dx = home.X - target.X;
            double dz = home.Z - target.Z;
            double len = Math.Sqrt(dx * dx + dz * dz);
            if (len < 1.0)
            {
                return false;
            }
            for (double r = MinRelease; r <= MaxRelease + 1.0; r += RangeStep)
            {
                for (int i = 0; i < Angles.Length; i++)
                {
                    double a = Angles[i] * Math.PI / 180.0;
                    double ux = (dx * Math.Cos(a) - dz * Math.Sin(a)) / len;
                    double uz = (dx * Math.Sin(a) + dz * Math.Cos(a)) / len;
                    var p = new XZ(target.X + ux * r, target.Z + uz * r);
                    if (MapBounds.Contains(p, mapX, mapZ, MapBounds.DefaultMarginMeters) && risk(p) <= alr && PathRisk(home, p, risk) <= alr)
                    {
                        point = p;
                        return true;
                    }
                }
            }
            return false;
        }

        /// <param name="droneBaseDistance">From the target to the nearest own airbase that launches the drones; infinite when there is none.</param>
        public static bool WorthIt(double droneBaseDistance, double releaseDistance, float minGain)
            => droneBaseDistance - releaseDistance >= minGain;

        public static bool Keeps(float risk, float alr, double targetMoved)
            => risk <= alr * KeepRiskFactor && targetMoved <= MaxTargetMove;

        /// <summary>Index of the nearest target with a safe release point, -1 = none: the carrier goes home.</summary>
        public static int PickNext(XZ self, IReadOnlyList<XZ> targets, Func<int, bool> reachable)
        {
            int best = -1;
            double bestDist = double.MaxValue;
            for (int i = 0; i < targets.Count; i++)
            {
                double d = XZ.Distance(self, targets[i]);
                if (d < bestDist && reachable(i))
                {
                    best = i;
                    bestDist = d;
                }
            }
            return best;
        }

        private static float PathRisk(XZ from, XZ to, Func<XZ, float> risk)
        {
            double len = XZ.Distance(from, to);
            float worst = 0f;
            for (double d = PathSkip; d < len; d += PathStep)
            {
                double t = d / len;
                worst = Math.Max(worst, risk(new XZ(from.X + (to.X - from.X) * t, from.Z + (to.Z - from.Z) * t)));
            }
            return worst;
        }
    }
}

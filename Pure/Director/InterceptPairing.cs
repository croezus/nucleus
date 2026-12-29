using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>An aircraft on its way to an intercept, or free and about to get one, that may still be sent elsewhere.</summary>
    public struct InterceptorOnTask
    {
        public XZ Pos;
        /// <summary>Distance to its present target, m.</summary>
        public double TargetDistance;
        /// <summary>Priority of its present request, without age.</summary>
        public float Priority;
        /// <summary>Its present target is a rear intruder or close to an own airbase or HVT.</summary>
        public bool Critical;
    }

    /// <summary>
    /// Tracker #101: which intercept suits which aircraft by distance. The requests are ordered by the threat to own bases alone, so
    /// without this an aircraft flies past close enemies to a far one.
    /// </summary>
    public static class InterceptPairing
    {
        /// <summary>A target nearer than this is close enough: no change for another one, m.</summary>
        public const double MinCurrentDistance = 30000.0;

        /// <summary>The closer target has at least this share of the present one's priority.</summary>
        public const float MinCloserPriorityShare = 0.8f;

        /// <summary>A free aircraft goes to the closer of two requests when that one has at least this share of the first one's priority.</summary>
        public const float MinOtherPriorityShare = 0.75f;

        /// <summary>With the best free aircraft farther away than this, aircraft that have a task are considered too, m.</summary>
        public const double FarFreeDistance = 60000.0;

        /// <summary>True when a target at <paramref name="next"/> is much closer than the one at <paramref name="current"/>.</summary>
        public static bool Closer(double current, double next)
            => current > MinCurrentDistance && next <= current * ReassignPolicy.InterceptCloserShare;

        /// <summary>A rear intruder or an enemy close to an own airbase or HVT is left only for another such enemy.</summary>
        public static bool MayYield(bool critical, bool otherCritical) => !critical || otherCritical;

        /// <summary>True when the free aircraft chosen for a request should go to the other request instead.</summary>
        public static bool PrefersOther(double distance, float priority, bool critical, double otherDistance, float otherPriority, bool otherCritical)
            => MayYield(critical, otherCritical) && Closer(distance, otherDistance) && otherPriority >= priority * MinOtherPriorityShare;

        /// <summary>
        /// The enemy that threatens a defended point, is not <paramref name="taken"/> and is the closest to an interceptor for which it is
        /// much closer than its present target and that may leave that target for it.
        /// </summary>
        public static bool PickCloser(IReadOnlyList<InterceptCandidate> enemies, IReadOnlyList<DefendPointInfo> defendPoints, float interceptRadius,
            float baseAircraftPriority, IReadOnlyList<InterceptorOnTask> flying, Predicate<uint> taken, out InterceptSelection best)
        {
            best = default;
            double bestDistance = double.MaxValue;
            for (int i = 0; flying.Count > 0 && i < enemies.Count; i++)
            {
                InterceptCandidate e = enemies[i];
                if (taken(e.Id) || !InterceptPolicy.TryScore(in e, i, defendPoints, interceptRadius, baseAircraftPriority, out InterceptSelection s))
                {
                    continue;
                }
                for (int k = 0; k < flying.Count; k++)
                {
                    double d = XZ.Distance(flying[k].Pos, e.Pos);
                    if (d < bestDistance && MayYield(flying[k].Critical, s.IsRearIntruder || s.IsUrgent) && Closer(flying[k].TargetDistance, d) && s.BasePriority >= flying[k].Priority * MinCloserPriorityShare)
                    {
                        bestDistance = d;
                        best = s;
                    }
                }
            }
            return bestDistance < double.MaxValue;
        }
    }
}

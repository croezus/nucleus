using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>Observable tracked enemy aircraft input for <see cref="InterceptPolicy"/>.</summary>
    public struct InterceptCandidate
    {
        public uint Id;
        public XZ Pos;
        public float VelX;
        public float VelZ;
        /// <summary>m ASL.</summary>
        public float Altitude;
        /// <summary>Seconds since the faction last saw it.</summary>
        public float TrackAge;
        /// <summary>Observable airframe class: strategic bomber, heavy attacker, or Mercator-class support plane.</summary>
        public bool IsHeavyOrBomber;
        /// <summary>Observable AWACS / radome aircraft.</summary>
        public bool IsAwacs;
        /// <summary>High-value class (<see cref="HvtPolicy.ClassifyEnemy"/>); None for fighters.</summary>
        public HvtKind Hvt;
        /// <summary>Unit value, $M.</summary>
        public float Value;
    }

    /// <summary>Friendly defended point input for <see cref="InterceptPolicy"/>.</summary>
    public struct DefendPointInfo
    {
        public XZ Pos;
        /// <summary>True when this defended point lies behind the frontline (&gt; <c>DefenceRearDepth</c> from nearest enemy airbase).</summary>
        public bool IsRear;
        /// <summary>True for airbases, ships, factories, and aircraft spawn structures.</summary>
        public bool IsHvt;
    }

    /// <summary>Selected intercept target produced by <see cref="InterceptPolicy.Select"/>.</summary>
    public struct InterceptSelection
    {
        public int CandidateIndex;
        public uint TargetId;
        public XZ TargetPos;
        public double NearestDefendDist;
        public bool IsRearIntruder;
        /// <summary>Within <see cref="InterceptPolicy.HvtPanicDistance"/> of an own airbase or another HVT.</summary>
        public bool IsUrgent;
        /// <summary>Base priority before mission-type weight and player-complement multiplier.</summary>
        public float BasePriority;
    }

    /// <summary>
    /// Pure, Unity-free intruder threat scoring and intercept-slot selection policy.
    /// Prevents frontline dogfight clutter from starving rear/deep-strike intruders by:
    /// <list type="bullet">
    /// <item>Expanding detection radius around rear defended points for closing or heavy/AWACS intruders.</item>
    /// <item>Scoring rear penetration, closing geometry, and heavy/bomber/AWACS airframes above cold frontline traffic.</item>
    /// <item>Reserving at least 1 intercept slot (when <c>maxIntercepts &gt;= 2</c>) for the highest-priority rear intruder.</item>
    /// </list>
    /// </summary>
    public static class InterceptPolicy
    {
        /// <summary>Minimum expanded detection radius (m) around rear defended points for closing / heavy / AWACS intruders.</summary>
        public const float MinRearInterceptRadius = 65000f;

        /// <summary>Minimum frontline detection radius (m) for high-value heavy/bomber/AWACS airframes (e.g. off-map Mercator/Darkreach).</summary>
        public const float MinHeavyFrontInterceptRadius = 55000f;

        /// <summary>Multiplier on <c>interceptRadius</c> for rear defended points (clamped at least <see cref="MinRearInterceptRadius"/>).</summary>
        public const float RearRadiusMultiplier = 1.6f;

        /// <summary>Inner rear-HVT panic distance (m) where rear intruder bonus ramps from base to maximum.</summary>
        public const float RearPanicDistance = 25000f;

        /// <summary>An enemy this close (m) to an own airbase or HVT, front or rear, is urgent.</summary>
        public const float HvtPanicDistance = 25000f;

        /// <summary>Bonus right over an HVT, falling to 0 at <see cref="HvtPanicDistance"/>. A rear point uses its own, larger bonus instead.</summary>
        public const float HvtMaxBonus = 45f;

        public const float RearBaseBonus = 45f;
        public const float RearMaxBonus = 70f;
        public const float HeavyOrBomberBonus = 20f;
        public const float AwacsBonus = 15f;
        public const float ClosingBonus = 15f;
        public const float ColdMultiplier = 0.70f;

        /// <summary>
        /// Evaluates <paramref name="enemies"/> against <paramref name="defendPoints"/> and populates <paramref name="output"/>
        /// with up to <paramref name="maxIntercepts"/> highest-priority intercept targets.
        /// </summary>
        public static void Select(
            IReadOnlyList<InterceptCandidate> enemies,
            IReadOnlyList<DefendPointInfo> defendPoints,
            float interceptRadius,
            float baseAircraftPriority,
            int maxIntercepts,
            List<InterceptSelection> output)
        {
            output.Clear();
            if (enemies == null || defendPoints == null || enemies.Count == 0 || defendPoints.Count == 0
                || interceptRadius <= 0f || maxIntercepts <= 0)
            {
                return;
            }

            var scored = new List<InterceptSelection>(enemies.Count);
            for (int i = 0; i < enemies.Count; i++)
            {
                InterceptCandidate e = enemies[i];
                if (TryScore(in e, i, defendPoints, interceptRadius, baseAircraftPriority, out InterceptSelection one))
                {
                    scored.Add(one);
                }
            }

            if (scored.Count == 0)
            {
                return;
            }

            // Highest priority first; break ties by closest distance.
            scored.Sort((a, b) =>
            {
                int cmp = b.BasePriority.CompareTo(a.BasePriority);
                return cmp != 0 ? cmp : a.NearestDefendDist.CompareTo(b.NearestDefendDist);
            });

            int limit = Math.Min(maxIntercepts, scored.Count);
            bool[] used = new bool[scored.Count];

            // Reserve 1 slot for the highest-priority rear intruder when maxIntercepts >= 2 so frontline clutter never starves rear defence.
            if (maxIntercepts >= 2)
            {
                for (int i = 0; i < scored.Count; i++)
                {
                    if (scored[i].IsRearIntruder)
                    {
                        used[i] = true;
                        output.Add(scored[i]);
                        break;
                    }
                }
            }

            for (int i = 0; i < scored.Count && output.Count < limit; i++)
            {
                if (used[i])
                {
                    continue;
                }
                used[i] = true;
                output.Add(scored[i]);
            }
        }

        /// <summary>The threat of one enemy to the defended points; false when it threatens none.</summary>
        public static bool TryScore(in InterceptCandidate e, int index, IReadOnlyList<DefendPointInfo> defendPoints, float interceptRadius,
            float baseAircraftPriority, out InterceptSelection selection)
        {
            float basePrio = baseAircraftPriority > 0f ? baseAircraftPriority : 50f;
            float rearRadius = Math.Max(interceptRadius * RearRadiusMultiplier, MinRearInterceptRadius);
            double speedSq = (double)e.VelX * e.VelX + (double)e.VelZ * e.VelZ;
            double speed = speedSq > 100.0 ? Math.Sqrt(speedSq) : 0.0;
            double dirX = speed > 0.0 ? e.VelX / speed : 0.0;
            double dirZ = speed > 0.0 ? e.VelZ / speed : 0.0;

            float bestPrio = -1f;
            double bestDist = double.MaxValue;
            bool bestIsRear = false;
            bool urgent = false;

            for (int k = 0; k < defendPoints.Count; k++)
            {
                DefendPointInfo dp = defendPoints[k];
                double dx = dp.Pos.X - e.Pos.X;
                double dz = dp.Pos.Z - e.Pos.Z;
                double d = Math.Sqrt(dx * dx + dz * dz);

                double closingDot = 0.0;
                if (speed > 0.0 && d > 1.0)
                {
                    closingDot = (dirX * dx + dirZ * dz) / d;
                }
                bool closing = closingDot > 0.25;
                bool strongClosing = closingDot > 0.35;
                bool cold = speed > 0.0 && closingDot < -0.35 && d > 15000.0;

                float effRadius = EffectiveRadius(in e, in dp, closing, interceptRadius, rearRadius);
                if (d > effRadius)
                {
                    continue;
                }

                float prio = basePrio + ProximityUrgency.InterceptBonus(d, effRadius);
                if (dp.IsRear)
                {
                    float panicFrac = d < RearPanicDistance
                        ? (float)(1.0 - d / RearPanicDistance)
                        : 0f;
                    prio += RearBaseBonus + panicFrac * (RearMaxBonus - RearBaseBonus);
                    if (dp.IsHvt)
                    {
                        prio += 10f;
                    }
                }
                else if (dp.IsHvt && d < HvtPanicDistance)
                {
                    prio += (float)(1.0 - d / HvtPanicDistance) * HvtMaxBonus;
                }
                urgent |= dp.IsHvt && d < HvtPanicDistance;
                if (e.IsHeavyOrBomber || (e.Hvt != HvtKind.None && !e.IsAwacs))
                {
                    prio += HeavyOrBomberBonus;
                }
                if (e.IsAwacs)
                {
                    prio += AwacsBonus;
                }
                if (strongClosing)
                {
                    prio += ClosingBonus;
                }
                else if (cold)
                {
                    prio *= ColdMultiplier;
                }

                if (prio > bestPrio || (Math.Abs(prio - bestPrio) < 0.01f && d < bestDist))
                {
                    bestPrio = prio;
                    bestDist = d;
                    bestIsRear = dp.IsRear;
                }
            }

            selection = new InterceptSelection
            {
                CandidateIndex = index,
                TargetId = e.Id,
                TargetPos = e.Pos,
                NearestDefendDist = bestDist,
                IsRearIntruder = bestIsRear,
                IsUrgent = urgent,
                BasePriority = bestPrio,
            };
            return bestPrio > 0f;
        }

        /// <summary>
        /// True while an aircraft that is already being intercepted is within <paramref name="margin"/> × the detection radius of a
        /// defended point. Rear points use the closing radius whatever its heading: a target that turns is not a new situation.
        /// </summary>
        public static bool Threatens(in InterceptCandidate e, IReadOnlyList<DefendPointInfo> defendPoints, float interceptRadius, float margin)
        {
            if (interceptRadius <= 0f)
            {
                return false;
            }
            float rearRadius = Math.Max(interceptRadius * RearRadiusMultiplier, MinRearInterceptRadius);
            for (int k = 0; k < defendPoints.Count; k++)
            {
                DefendPointInfo dp = defendPoints[k];
                if (XZ.Distance(dp.Pos, e.Pos) <= EffectiveRadius(in e, in dp, true, interceptRadius, rearRadius) * margin)
                {
                    return true;
                }
            }
            return false;
        }

        private static float EffectiveRadius(in InterceptCandidate e, in DefendPointInfo dp, bool closing, float interceptRadius, float rearRadius)
        {
            bool big = e.IsHeavyOrBomber || e.IsAwacs || e.Hvt != HvtKind.None;
            if (dp.IsRear && (closing || big))
            {
                return rearRadius;
            }
            return big ? Math.Max(interceptRadius, MinHeavyFrontInterceptRadius) : interceptRadius;
        }
    }
}

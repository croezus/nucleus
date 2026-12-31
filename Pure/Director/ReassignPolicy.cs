using System;

namespace Nucleus.Pure.Director
{
    public struct ReassignCheckInput
    {
        public MissionType CurrentRole;
        public bool CurrentIsStanding;
        /// <summary>Priorities of both requests with age; between two intercepts without it, else the longest flight would be the hardest to change.</summary>
        public float CurrentPriority;
        public MissionType NewRole;
        public float NewPriority;
        public bool NewIsStanding;
        /// <summary>True when the new Intercept target is inside this CAP aircraft's own patrol engagement ring.</summary>
        public bool InsideCapRing;
        /// <summary>True when the new request is an urgent rear-intruder or AWACS/Mercator intercept.</summary>
        public bool UrgentRearIntercept;
        /// <summary>True when the new Intercept target is close to an own airbase or HVT (<see cref="InterceptSelection.IsUrgent"/>).</summary>
        public bool UrgentHvtIntercept;
        /// <summary>True when the current task is an ordinary intercept, not one of an HVT, an AWACS or missiles.</summary>
        public bool CurrentIsPlainIntercept;
        /// <summary>True when the current target is an urgent one or a rear intruder: only another urgent target takes the aircraft away.</summary>
        public bool CurrentIsUrgentIntercept;
        /// <summary>True when the new request is an ordinary intercept.</summary>
        public bool NewIsPlainIntercept;
        /// <summary>True while an own missile is in flight or needs support.</summary>
        public bool SupportsMissile;
        /// <summary>Distance from this aircraft to its current target and to the new one, m.</summary>
        public float CurrentTargetDistance;
        public float NewTargetDistance;
        /// <summary>True when the new request is the escort of an HVT with a threat close to it.</summary>
        public bool UrgentHvtEscort;
        /// <summary>True when the new request is a high-priority Piledriver laser BMD intercept (<c>tbm:laser</c>).</summary>
        public bool NewIsLaserBmd;
        /// <summary>True when this airborne aircraft carries a high-power BMD laser (e.g. C-75 Mercator 1.1 MW turret).</summary>
        public bool HasBmdLaser;

        public bool IsAwacs;
        public bool IsStratobomb;
        /// <summary>Flies a raid: it ends that first.</summary>
        public bool IsRaid;
        public bool IsBusyInCombat;
        public bool ShouldRtb;
        public bool CommittedOnFinal;

        public double Now;
        public double LastReassignedAt;
        public double AssignedAt;
        public float DwellSeconds;
        /// <summary>PC1: the dwell between two tasks of the same attack role, s.</summary>
        public float SameRoleDwellSeconds;
        /// <summary>The aircraft still has the weapons of its current attack role.</summary>
        public bool SurfaceStoresLeft;
        public float PriorityRatio;
    }

    /// <summary>
    /// Pure anti-thrash preemption policy for reassigning already-airborne Director aircraft to higher-priority
    /// requests when their remaining loadout and fuel fit. Zero Unity dependencies.
    /// </summary>
    public static class ReassignPolicy
    {
        public const float DefaultDwellSeconds = 25f;
        /// <summary>PC1: a loaded striker or SEAD aircraft keeps its task this long before it gets another of the same kind.</summary>
        public const float DefaultSameRoleDwellSeconds = 120f;
        public const float StandingDwellSeconds = 5f;
        public const float DefaultPriorityRatio = 1.35f;

        /// <summary>An interceptor changes to an urgent target only when it is at most this share of the current distance away.</summary>
        public const float InterceptCloserShare = 0.6f;

        public static bool CanPreempt(in ReassignCheckInput inp)
        {
            if (inp.NewIsStanding || inp.IsStratobomb || inp.IsRaid || inp.IsBusyInCombat || inp.ShouldRtb || inp.CommittedOnFinal)
            {
                return false;
            }
            // Airborne BMD-laser AWACS (e.g. C-75 Mercator) may immediately drop its AWACS orbit to intercept tracked Piledrivers.
            if (inp.NewIsLaserBmd && inp.HasBmdLaser && inp.CurrentRole == MissionType.Awacs)
            {
                return true;
            }
            if (inp.IsAwacs || inp.CurrentRole == MissionType.Awacs)
            {
                return false;
            }
            if (inp.CurrentRole == MissionType.Intercept)
            {
                if (inp.NewRole != MissionType.Intercept || !inp.CurrentIsPlainIntercept || inp.SupportsMissile
                    || inp.Now - Math.Max(inp.LastReassignedAt, inp.AssignedAt) < Math.Max(DefaultDwellSeconds, inp.DwellSeconds))
                {
                    return false;
                }
                // Tracker #65: from an ordinary target to a much closer one that threatens an own airbase or HVT.
                if (inp.UrgentHvtIntercept && inp.NewTargetDistance <= inp.CurrentTargetDistance * InterceptCloserShare
                    && inp.NewPriority >= inp.CurrentPriority)
                {
                    return true;
                }
                // Tracker #101: from a far ordinary target to any much closer one of similar weight.
                return inp.NewIsPlainIntercept && !inp.CurrentIsUrgentIntercept
                    && InterceptPairing.Closer(inp.CurrentTargetDistance, inp.NewTargetDistance)
                    && inp.NewPriority >= inp.CurrentPriority * InterceptPairing.MinCloserPriorityShare;
            }

            bool capLocalIntercept = inp.CurrentRole == MissionType.Cap
                && inp.NewRole == MissionType.Intercept
                && inp.InsideCapRing;
            bool capUrgentRearIntercept = inp.CurrentRole == MissionType.Cap
                && inp.NewRole == MissionType.Intercept
                && inp.UrgentRearIntercept;
            bool capUrgentHvtEscort = inp.CurrentRole == MissionType.Cap
                && inp.NewRole == MissionType.Escort
                && inp.UrgentHvtEscort;
            double lastTouch = Math.Max(inp.LastReassignedAt, inp.AssignedAt);
            double since = inp.Now - lastTouch;
            float minDwell = (inp.CurrentIsStanding || capLocalIntercept)
                ? StandingDwellSeconds
                : capUrgentRearIntercept || capUrgentHvtEscort
                    ? 8f
                    : Math.Max(5f, inp.DwellSeconds > 0f ? inp.DwellSeconds : DefaultDwellSeconds);
            if (!inp.CurrentIsStanding && inp.SurfaceStoresLeft && inp.NewRole == inp.CurrentRole
                && (inp.CurrentRole == MissionType.Strike || inp.CurrentRole == MissionType.Sead))
            {
                minDwell = Math.Max(minDwell, inp.SameRoleDwellSeconds); // PC1: 11 strike tasks for one aircraft, none flown to the end
            }
            if (since < minDwell)
            {
                return false;
            }

            // Standing filler tasks (standing:cap / standing:sweep / standing:strike) always yield to real missions.
            if (inp.CurrentIsStanding)
            {
                return inp.NewPriority > inp.CurrentPriority;
            }

            // A DEF PATROL / CAP fighter should immediately scramble onto an Intercept intruder inside its own patrol ring.
            if (capLocalIntercept)
            {
                return inp.NewPriority >= inp.CurrentPriority * 0.85f;
            }

            // An idle CAP fighter should also divert quickly to an urgent rear-intruder or AWACS/Mercator intercept, or to an HVT in danger.
            if (capUrgentRearIntercept || capUrgentHvtEscort)
            {
                return inp.NewPriority >= inp.CurrentPriority * 1.05f;
            }

            float ratio = inp.PriorityRatio > 1.05f ? inp.PriorityRatio : DefaultPriorityRatio;
            if (inp.CurrentRole == MissionType.Cap || inp.CurrentRole == MissionType.Soj)
            {
                return inp.NewPriority >= inp.CurrentPriority * ratio + 15f;
            }

            // Uncommitted Strike / SEAD / Escort requires a steeper priority margin to avoid churn.
            return inp.NewPriority >= inp.CurrentPriority * (ratio + 0.15f) + 25f;
        }
    }
}

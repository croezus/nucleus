using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Director
{
    /// <summary>What keeps a flying request alive when its producer did not name it this tick.</summary>
    public enum FlyingReason : byte
    {
        /// <summary>Nothing but the producer (CAP stations, standing fillers, support orbits).</summary>
        Producer,
        /// <summary>The ground target: alive, hostile and known to the faction.</summary>
        GroundTarget,
        /// <summary>The enemy aircraft: known and still near what it threatens.</summary>
        AirThreat,
        /// <summary>The enemy aircraft or missile itself, wherever it is (AWACS hunts, TBM intercepts).</summary>
        AirTarget,
    }

    /// <summary>
    /// When a flying request ends (N-19, N-21) and which packages still have a job (N-22). Producers name only their best few
    /// targets each tick; dropping out of that short list is no reason to call a sortie back.
    /// </summary>
    public static class RequestLife
    {
        /// <summary>The target of a request was destroyed. "gone" = its producer stopped asking for another reason.</summary>
        public const string TargetDead = "target_dead";
        public const string StandingPrefix = "standing:";
        public const string RearInterceptPrefix = "intercept:rear:";

        /// <summary>A flying intercept is kept to this multiple of the radius that starts one, so it does not flicker at the edge.</summary>
        public const float InterceptKeepMargin = 1.25f;

        public static bool IsStanding(string taskId) => Starts(taskId, StandingPrefix);

        public static FlyingReason ReasonOf(MissionType type, string taskId)
        {
            if (IsStanding(taskId) || HvtPolicy.IsHvtTask(taskId))
            {
                return FlyingReason.Producer; // the HVT producers name what is being flown first
            }
            switch (type)
            {
                case MissionType.Strike:
                case MissionType.Sead:
                    return FlyingReason.GroundTarget;
                case MissionType.Intercept:
                    return Starts(taskId, "tbm:") || Starts(taskId, "awacs_") || RaidPolicy.IsRaid(taskId) ? FlyingReason.AirTarget : FlyingReason.AirThreat;
                default:
                    return FlyingReason.Producer;
            }
        }

        /// <summary>
        /// True when a flying request its producer did not name still has its reason. <paramref name="targetKnown"/>: the target is
        /// alive and in the faction's picture; <paramref name="threatens"/>: an enemy aircraft is still near a defended point.
        /// </summary>
        public static bool KeepFlying(FlyingReason reason, bool targetKnown, bool threatens)
        {
            switch (reason)
            {
                case FlyingReason.GroundTarget:
                case FlyingReason.AirTarget:
                    return targetKnown;
                case FlyingReason.AirThreat:
                    return targetKnown && threatens;
                default:
                    return false;
            }
        }

        /// <summary>
        /// The flying request of <paramref name="type"/> and <paramref name="taskId"/> whose target is one of <paramref name="members"/>
        /// (first member first), or null. A strike under way stays the cluster's strike when the cluster's best unit changes.
        /// </summary>
        public static MissionRequest FlyingAmong(RequestQueue queue, MissionType type, string taskId, IReadOnlyList<uint> members)
        {
            IReadOnlyList<MissionRequest> items = queue.Items;
            for (int m = 0; m < members.Count; m++)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    MissionRequest r = items[i];
                    if (r.State == RequestState.Flying && r.Type == type && r.TargetId == members[m]
                        && string.Equals(r.TaskId, taskId, StringComparison.Ordinal))
                    {
                        return r;
                    }
                }
            }
            return null;
        }

        /// <summary>The flying plain or rear intercept of an enemy aircraft, or null (AWACS hunts and TBM tasks have their own keys).</summary>
        public static MissionRequest FlyingIntercept(RequestQueue queue, uint targetId)
        {
            IReadOnlyList<MissionRequest> items = queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                if (r.State == RequestState.Flying && r.Type == MissionType.Intercept && r.TargetId == targetId
                    && ReasonOf(r.Type, r.TaskId) == FlyingReason.AirThreat)
                {
                    return r;
                }
            }
            return null;
        }

        /// <summary>True when an HVT intercept is after this aircraft already.</summary>
        public static bool HvtInterceptFlying(RequestQueue queue, uint targetId)
        {
            IReadOnlyList<MissionRequest> items = queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                if (r.State == RequestState.Flying && r.TargetId == targetId && HvtPolicy.IsIntercept(r.TaskId))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary><paramref name="wanted"/>, or <paramref name="other"/> when only that task is already flying.</summary>
        public static string FlyingTask(RequestQueue queue, MissionType type, string wanted, string other)
        {
            bool otherFlying = false;
            IReadOnlyList<MissionRequest> items = queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                if (r.State != RequestState.Flying || r.Type != type)
                {
                    continue;
                }
                if (string.Equals(r.TaskId, wanted, StringComparison.Ordinal))
                {
                    return wanted;
                }
                otherFlying |= string.Equals(r.TaskId, other, StringComparison.Ordinal);
            }
            return otherFlying ? other : wanted;
        }

        /// <summary>True when a package has members and every one of them is an escort: nobody is left to escort.</summary>
        public static bool OnlyEscorts(int members, int escorts) => members > 0 && escorts == members;

        private static bool Starts(string s, string prefix) => s != null && s.StartsWith(prefix, StringComparison.Ordinal);
    }
}

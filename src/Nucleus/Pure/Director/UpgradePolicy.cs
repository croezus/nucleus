using System;

namespace Nucleus.Pure.Director
{
    public struct UpgradeTuning
    {
        public float MinFlightSeconds;
        public float LowImpactSeconds;
        public float SuitabilityRatio;
        public float LowImpactSuitabilityRatio;
        public float CooldownSeconds;
        /// <summary>So long after takeoff a striker with a task and unfired weapons is left alone; later it counts as stalled.</summary>
        public float StrikeHoldSeconds;

        public static UpgradeTuning Default => new UpgradeTuning
        {
            MinFlightSeconds = 180f,
            LowImpactSeconds = 240f,
            SuitabilityRatio = 1.55f,
            LowImpactSuitabilityRatio = 1.25f,
            CooldownSeconds = 90f,
            StrikeHoldSeconds = 900f,
        };
    }

    public struct UpgradeInput
    {
        public bool UnderThreat;
        public bool InActiveCombat;
        public bool HasActiveTarget;
        public bool IsAwacs;
        public bool IsStratobomb;
        public bool IsIdle;
        public MissionType Role;
        /// <summary>Since takeoff (<see cref="SinceTakeoff"/>).</summary>
        public float FlightSeconds;
        /// <summary>Since the last target, at most since takeoff.</summary>
        public float TimeSinceLastEngagement;
        /// <summary>On a strike task with weapons that can still do it: sending it home throws the whole load away (tracker #108).</summary>
        public bool HasUnfiredStrikeStores;
        public float CurrentSuitability;
        public float BestStockedSuitability;
        public bool HasOpenDemands;
        public float SecondsSinceFactionUpgrade;
        public int ActiveUpgradeRtbCount;
    }

    /// <summary>
    /// Pure airframe-upgrade / low-impact RTB evaluator: decides when an airborne bot in a suboptimal or stalled
    /// airframe should safely RTB to free its AI slot for a significantly more capable stocked airframe.
    /// </summary>
    public static class UpgradePolicy
    {
        /// <summary>
        /// Seconds since <paramref name="at"/>, but not more than since takeoff: the time on the ground counts for nothing.
        /// An unknown takeoff time (NaN: a bot that began in the air) falls back to the spawn.
        /// </summary>
        public static float SinceTakeoff(double now, double at, double airborneAt, double spawnedAt)
        {
            double from = double.IsNaN(airborneAt) ? spawnedAt : airborneAt;
            return (float)Math.Max(0.0, now - Math.Max(at, from));
        }

        public static bool ShouldUpgrade(in UpgradeInput input, in UpgradeTuning t, out string reason)
        {
            reason = null;
            if (input.UnderThreat || input.InActiveCombat || input.HasActiveTarget
                || input.IsAwacs || input.IsStratobomb)
            {
                return false;
            }
            if (input.ActiveUpgradeRtbCount >= 1)
            {
                return false;
            }
            if (input.SecondsSinceFactionUpgrade < t.CooldownSeconds)
            {
                return false;
            }
            if (input.FlightSeconds < t.MinFlightSeconds)
            {
                return false;
            }
            if (input.HasUnfiredStrikeStores && input.FlightSeconds < t.StrikeHoldSeconds)
            {
                return false;
            }
            if (!(input.BestStockedSuitability > 0f))
            {
                return false;
            }
            float cur = Math.Max(0.05f, input.CurrentSuitability);
            float ratio = input.BestStockedSuitability / cur;

            // Trigger A: significantly better airframe is stocked and ready for this role.
            if (ratio >= t.SuitabilityRatio
                && (input.IsIdle || input.Role == MissionType.Cap || input.TimeSinceLastEngagement >= t.LowImpactSeconds))
            {
                reason = "better_airframe";
                return true;
            }

            // Trigger B: low-impact / stalled sortie while open demands wait and a moderately better airframe is stocked.
            if (input.HasOpenDemands
                && input.TimeSinceLastEngagement >= t.LowImpactSeconds
                && ratio >= t.LowImpactSuitabilityRatio)
            {
                reason = "low_impact";
                return true;
            }

            return false;
        }
    }
}

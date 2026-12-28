using System;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Logistics
{
    /// <summary>Lifecycle phase for a ground vehicle temporarily shuttling to a nearby rearmer and back.</summary>
    public enum RearmShuttlePhase : byte
    {
        GoingToAmmo = 0,
        Rearming = 1,
        Returning = 2,
    }

    /// <summary>
    /// Pure, deterministic eligibility and geometry helpers for the temporary ground-vehicle rearm-shuttle
    /// waypoint system. Keeps mobile depleted units (e.g. Boltstrike SAMs, artillery, armor) able to drive into
    /// range of nearby dropped munition containers/rearmers and return to their original position.
    /// </summary>
    public static class RearmShuttlePolicy
    {
        public const float MinMissingAmmoValue = 2f;
        public const float DefaultStuckMoveMeters = 10f;
        public const double DefaultStuckSeconds = 45.0;

        /// <summary>
        /// True when a depleted ground vehicle is eligible to temporarily shuttle to a nearby rearmer.
        /// Strictly excludes player-commanded, player-hold, slung, immobile (e.g. Stratolance trailer),
        /// utility (repair/radar/rearm), or already-assigned vehicles.
        /// </summary>
        public static bool IsEligibleForShuttle(GroundRole role, bool isMobile, bool isSlung,
            bool playerCommanded, bool playerHold, bool alreadyAssigned, float missingAmmoValue)
        {
            if (!isMobile || isSlung || playerCommanded || playerHold || alreadyAssigned)
            {
                return false;
            }
            if (missingAmmoValue < MinMissingAmmoValue)
            {
                return false;
            }
            switch (role)
            {
                case GroundRole.Repair:
                case GroundRole.Radar:
                case GroundRole.LandRearm:
                case GroundRole.NavalRearm:
                    return false;
                default:
                    return true;
            }
        }

        /// <summary>
        /// Computes a safe stop point inside <paramref name="rearmerRange"/> short of <paramref name="rearmerPos"/>
        /// along the approach line from <paramref name="unitPos"/> so the vehicle reaches rearm range without colliding
        /// with a dropped munition container or truck.
        /// </summary>
        public static XZ ComputeRearmStopPoint(XZ unitPos, XZ rearmerPos, float rearmerRange)
        {
            double dx = unitPos.X - rearmerPos.X;
            double dz = unitPos.Z - rearmerPos.Z;
            double dist = Math.Sqrt(dx * dx + dz * dz);
            float safeRange = Math.Max(15f, rearmerRange);
            float maxOffset = Math.Max(12f, safeRange - 12f);
            float offset = Math.Min(safeRange * 0.55f, maxOffset);
            if (dist <= offset + 1.0)
            {
                return unitPos;
            }
            double scale = offset / dist;
            return new XZ(
                (float)(rearmerPos.X + dx * scale),
                (float)(rearmerPos.Z + dz * scale));
        }

        public const double RetryCooldownSeconds = 300.0;

        /// <summary>True when a vehicle whose last shuttle failed at <paramref name="failedAt"/> may be sent again.</summary>
        public static bool CanRetry(double failedAt, double now)
        {
            return now - failedAt >= RetryCooldownSeconds;
        }

        /// <summary>True when a shuttling vehicle has failed to make meaningful progress within the stuck window.</summary>
        public static bool ShouldAbortForStuck(float movedMeters, double elapsedSinceProgressSeconds,
            double maxStuckSeconds = DefaultStuckSeconds, float minProgressMeters = DefaultStuckMoveMeters)
        {
            return elapsedSinceProgressSeconds >= maxStuckSeconds && movedMeters < minProgressMeters;
        }
    }
}

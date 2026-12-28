using System;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>Result of evaluating whether a Strike/SEAD + Escort package should hold at Rendezvous or push.</summary>
    public enum FormUpVerdict : byte
    {
        /// <summary>No live Escort in the package; fall back to standard timer push.</summary>
        NoEscort = 0,
        /// <summary>Keep Strike/SEAD orbiting at Rendezvous until Escort closes in.</summary>
        Hold = 1,
        /// <summary>Escort has formed up with Lead (or both are at Rendezvous): push immediately.</summary>
        ReadyPush = 2,
        /// <summary>Max wait past PushTime elapsed: release Strike/SEAD so the package never deadlocks.</summary>
        TimeoutPush = 3,
    }

    /// <summary>
    /// 0.22.9: pure Strike/SEAD + Escort package rendezvous form-up gate and forward escort sweep geometry.
    /// Zero Unity dependencies, zero allocations, unit-tested.
    /// </summary>
    public static class PackageFormUp
    {
        public const float DefaultFormUpRadius = 12000f;
        public const float DefaultFormUpMaxWait = 120f;
        public const float DefaultLeadAhead = 6000f;
        public const float DefaultLateralOffset = 1500f;
        public const float DefaultAheadWeaveMargin = 3000f;

        /// <summary>
        /// Evaluates whether a package with an Escort should hold at Rendezvous or push toward the target.
        /// Allows an immediate early push once Escort is formed up (and <paramref name="seadLeadSatisfied"/> is true),
        /// holds past <paramref name="pushTime"/> if Escort has not yet closed in, and releases on timeout.
        /// </summary>
        public static FormUpVerdict Evaluate(
            bool hasLiveEscort,
            double leadToEscortDist,
            double leadToRendezvousDist,
            double escortToRendezvousDist,
            double now,
            double pushTime,
            float formUpRadius,
            float atRendezvous,
            float maxWaitAfterPush,
            bool seadLeadSatisfied = true)
        {
            if (!hasLiveEscort)
            {
                return FormUpVerdict.NoEscort;
            }
            float radius = formUpRadius > 1000f ? formUpRadius : DefaultFormUpRadius;
            float rv = atRendezvous > 1000f ? atRendezvous : 10000f;
            bool formedUp = leadToEscortDist <= radius
                || (leadToRendezvousDist <= rv && escortToRendezvousDist <= rv);
            if (formedUp && seadLeadSatisfied)
            {
                return FormUpVerdict.ReadyPush;
            }
            float maxWait = maxWaitAfterPush >= 0f ? maxWaitAfterPush : DefaultFormUpMaxWait;
            if (now >= pushTime + maxWait)
            {
                return FormUpVerdict.TimeoutPush;
            }
            return FormUpVerdict.Hold;
        }

        /// <summary>
        /// Computes a forward sweep point <paramref name="leadAhead"/> metres ahead of <paramref name="lead"/> along
        /// <c>lead → target</c> (clamped to 75% of remaining distance so Escort never overshoots past the target),
        /// offset laterally by <paramref name="lateralOffset"/> (+ right, − left).
        /// </summary>
        public static XZ ForwardEscortPoint(XZ lead, XZ target, float leadAhead, float lateralOffset)
        {
            double dx = target.X - lead.X;
            double dz = target.Z - lead.Z;
            double dist = Math.Sqrt(dx * dx + dz * dz);
            if (dist < 100.0)
            {
                return lead;
            }
            double ux = dx / dist;
            double uz = dz / dist;
            double ahead = Math.Min(Math.Max(0f, leadAhead), dist * 0.75);
            // Perpendicular right-hand vector: (uz, -ux)
            double px = uz;
            double pz = -ux;
            return new XZ(lead.X + ux * ahead + px * lateralOffset, lead.Z + uz * ahead + pz * lateralOffset);
        }

        /// <summary>
        /// True only when <paramref name="escort"/> is already well ahead of <paramref name="lead"/> along the target axis
        /// (<c>projection &gt; leadAhead + aheadMargin</c>, e.g., a fast fighter escorting a slow striker), indicating it should
        /// weave gently instead of pulling away; otherwise Escort flies directly to the forward sweep point without orbiting behind Lead.
        /// </summary>
        public static bool ShouldEscortWeave(XZ escort, XZ lead, XZ target, float leadAhead, float aheadMargin = DefaultAheadWeaveMargin)
        {
            double dx = target.X - lead.X;
            double dz = target.Z - lead.Z;
            double dist = Math.Sqrt(dx * dx + dz * dz);
            if (dist < 1000.0)
            {
                return true;
            }
            double ux = dx / dist;
            double uz = dz / dist;
            double proj = (escort.X - lead.X) * ux + (escort.Z - lead.Z) * uz;
            return proj > Math.Max(0f, leadAhead) + Math.Max(500f, aheadMargin);
        }
    }
}

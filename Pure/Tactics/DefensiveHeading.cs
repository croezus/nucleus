using System;
using Nucleus.Pure.Brain;

namespace Nucleus.Pure.Tactics
{
    /// <summary>The kind of defensive turn: which headings, relative to the bearing of the threat, are worth comparing.</summary>
    public enum DefenceTurn : byte
    {
        /// <summary>Across the line of sight, on either side.</summary>
        Beam,
        /// <summary>Straight away from the threat.</summary>
        Drag,
        /// <summary>At the given angle off the threat, on either side (the radar keeps it).</summary>
        Crank,
        /// <summary>Along a wanted heading (no threat geometry): the escape of a separation or an egress.</summary>
        Escape,
    }

    /// <summary>
    /// Map-aware choice of a defensive heading. Each candidate is scored by how good it is against the threat, how long the turn to it is,
    /// the air-defence risk along the next seconds of flight and how far it leads off the route. The threat decides while it is close:
    /// under <see cref="GeometryOnlySeconds"/> the map only breaks ties, its weight then grows to full at <see cref="FullMapSeconds"/>.
    /// Survival beats the route: the route term never outweighs a real difference in risk.
    /// </summary>
    public static class DefensiveHeading
    {
        public const float GeometryOnlySeconds = 6f;
        public const float FullMapSeconds = 20f;

        /// <summary>Weight of the map with a threat at the last moment: enough to break a tie, no more.</summary>
        public const float TieWeight = 0.04f;

        /// <summary>A new heading must be this much better than the held one.</summary>
        public const float Hysteresis = 0.12f;

        private const float TurnWeight = 0.35f;
        private const float RouteWeight = 0.10f;
        private const float RiskWeight = 1.5f;

        /// <summary>Largest number of candidates <see cref="Angles"/> writes.</summary>
        public const int MaxCandidates = 6;

        /// <summary>
        /// Candidate headings, degrees clockwise from the reference (the threat's bearing; for <see cref="DefenceTurn.Escape"/> the wanted
        /// heading). <paramref name="crankDeg"/> is used by the crank only. Returns the count.
        /// </summary>
        public static int Angles(DefenceTurn turn, float crankDeg, float[] into)
        {
            switch (turn)
            {
                case DefenceTurn.Beam:
                    into[0] = 90f;
                    into[1] = -90f;
                    into[2] = 110f;
                    into[3] = -110f;
                    into[4] = 130f;
                    into[5] = -130f;
                    return 6;
                case DefenceTurn.Drag:
                    into[0] = 180f;
                    into[1] = 155f;
                    into[2] = -155f;
                    return 3;
                case DefenceTurn.Crank:
                    into[0] = crankDeg;
                    into[1] = -crankDeg;
                    return 2;
                default:
                    into[0] = 0f;
                    into[1] = 30f;
                    into[2] = -30f;
                    into[3] = 60f;
                    into[4] = -60f;
                    return 5;
            }
        }

        /// <summary>How well a candidate serves the turn, 0…1 (1 = the textbook angle).</summary>
        public static float Quality(DefenceTurn turn, float angleDeg)
        {
            float a = Math.Abs(angleDeg);
            float off;
            switch (turn)
            {
                case DefenceTurn.Beam:
                    off = Math.Abs(a - 90f) / 80f;
                    break;
                case DefenceTurn.Drag:
                    off = (180f - a) / 90f;
                    break;
                case DefenceTurn.Crank:
                    return 1f;
                default:
                    off = a / 120f;
                    break;
            }
            return Math.Max(0f, 1f - off);
        }

        /// <summary>Weight of the map for a time to impact (NaN or infinite = no missile in the air: full weight).</summary>
        public static float MapWeight(float timeToImpact)
        {
            if (float.IsNaN(timeToImpact) || timeToImpact >= FullMapSeconds)
            {
                return 1f;
            }
            if (timeToImpact <= GeometryOnlySeconds)
            {
                return TieWeight;
            }
            float t = (timeToImpact - GeometryOnlySeconds) / (FullMapSeconds - GeometryOnlySeconds);
            return TieWeight + (1f - TieWeight) * t;
        }

        /// <summary>
        /// Index of the best candidate. <paramref name="reference"/> is the direction the angles count from, <paramref name="risks"/> the
        /// air-defence risk (0…1) along each heading, <paramref name="toRoute"/> the way to the next checkpoint (zero = none),
        /// <paramref name="held"/> the angle flown now (NaN = none yet).
        /// </summary>
        public static int Choose(DefenceTurn turn, float[] angles, float[] risks, int count, Vec3 reference, Vec3 velocity, Vec3 toRoute,
            float timeToImpact, float held)
        {
            float map = MapWeight(timeToImpact);
            Vec3 r = reference.Flat.Normalized;
            Vec3 v = velocity.Flat;
            Vec3 route = toRoute.Flat;
            int best = -1;
            float bestCost = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                Vec3 dir = Vec3.RotateY(r, angles[i]);
                float risk = float.IsNaN(risks[i]) ? 1f : Math.Min(1f, Math.Max(0f, risks[i]));
                float cost = 1f - Quality(turn, angles[i]) + map * RiskWeight * risk;
                if (v.SqrLength > 1f)
                {
                    cost += TurnWeight * Vec3.Angle(v, dir) / 180f;
                }
                if (route.SqrLength > 1f)
                {
                    cost += map * RouteWeight * Vec3.Angle(route, dir) / 180f;
                }
                if (!float.IsNaN(held) && Math.Abs(held - angles[i]) < 0.5f)
                {
                    cost -= Hysteresis;
                }
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = i;
                }
            }
            return best;
        }
    }
}

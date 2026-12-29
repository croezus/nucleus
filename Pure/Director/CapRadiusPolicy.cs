using System;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// Pure capability-scaled CAP engagement radius policy: scales a CAP aircraft's intercept consideration ring
    /// by its top speed, A-A missile reach, and thrust-to-weight ratio within <c>[MinRadiusMeters, maxCapRadius]</c>.
    /// </summary>
    public static class CapRadiusPolicy
    {
        public const float MinRadiusMeters = 12000f;

        /// <summary>
        /// Computes effective CAP intercept radius in metres from aircraft kinematics and live A-A reach.
        /// </summary>
        public static float EffectiveRadius(float maxCapRadius, float maxSpeedMps, float aaRangeMeters, float thrustWeight)
        {
            if (!(maxCapRadius > 0f))
            {
                return MinRadiusMeters;
            }
            float floor = Math.Min(MinRadiusMeters, maxCapRadius);
            float speedNorm = Clamp01((maxSpeedMps - 150f) / 380f);
            float rangeNorm = Clamp01((aaRangeMeters - 12000f) / 68000f);
            float twNorm = thrustWeight > 0f ? Clamp01((thrustWeight - 0.50f) / 0.70f) : speedNorm;
            float score = 0.50f * speedNorm + 0.35f * rangeNorm + 0.15f * twNorm;
            float scaled = maxCapRadius * (0.35f + 0.65f * score);
            if (scaled < floor) return floor;
            if (scaled > maxCapRadius) return maxCapRadius;
            return scaled;
        }

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}

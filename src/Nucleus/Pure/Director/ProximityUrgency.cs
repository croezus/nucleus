using System;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// 0.22.4: proximity-based urgency bonuses for CAS/Strike (enemies closing on friendly units or friendly HVTs like
    /// airbases and factories) and CAP/Intercept (enemy aircraft approaching friendly defended points / HVTs).
    /// Pure math, zero game references.
    /// </summary>
    public static class ProximityUrgency
    {
        /// <summary>Radius around a friendly HVT (airbase, factory, ship) where enemy ground units trigger urgent CAS.</summary>
        public const float HvtThreatRadius = 15000f;

        /// <summary>Maximum priority bonus for an enemy ground unit right next to a friendly HVT (tapers linearly to 0).</summary>
        public const float HvtMaxBonus = 90f;

        /// <summary>Radius around any friendly ground unit where enemy ground units trigger frontline CAS urgency.</summary>
        public const float FriendlyThreatRadius = 8000f;

        /// <summary>Maximum priority bonus for an enemy ground unit in close contact with friendly troops.</summary>
        public const float FriendlyMaxBonus = 45f;

        /// <summary>Maximum priority bonus for an enemy aircraft closing on a defended friendly airbase / HVT.</summary>
        public const float InterceptMaxBonus = 60f;

        /// <summary>
        /// Priority bonus for a known enemy ground unit based on its distance to the nearest friendly HVT (airbase, factory,
        /// strategic building, ship) and nearest friendly ground unit. Pass <c>double.PositiveInfinity</c> when none exist.
        /// </summary>
        public static float GroundBonus(double distToHvt, double distToFriendly)
        {
            float hvt = 0f;
            if (distToHvt >= 0.0 && distToHvt < HvtThreatRadius)
            {
                hvt = (float)(1.0 - distToHvt / HvtThreatRadius) * HvtMaxBonus;
            }
            float friendly = 0f;
            if (distToFriendly >= 0.0 && distToFriendly < FriendlyThreatRadius)
            {
                friendly = (float)(1.0 - distToFriendly / FriendlyThreatRadius) * FriendlyMaxBonus;
            }
            return hvt >= friendly ? hvt : friendly;
        }

        /// <summary>
        /// Priority bonus for an enemy aircraft approaching a defended point (airbase, factory, threatened objective)
        /// inside <paramref name="interceptRadius"/>: closer aircraft receive higher intercept priority.
        /// </summary>
        public static float InterceptBonus(double distToDefendPoint, float interceptRadius)
        {
            if (interceptRadius <= 1f || distToDefendPoint < 0.0 || distToDefendPoint >= interceptRadius)
            {
                return 0f;
            }
            return (float)(1.0 - distToDefendPoint / interceptRadius) * InterceptMaxBonus;
        }
    }
}

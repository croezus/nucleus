namespace Nucleus.Pure.Element
{
    /// <summary>
    /// 0.18.0: WVR mutual support (Clear-Six for pair partners and nearby friendly strikers/bombers) and universal friendly-fire guard.
    /// </summary>
    public static class WvrSupport
    {
        /// <summary>
        /// True when a free armed fighter should break off to clear a hostile fighter off a friendly's six: within 4 km of the friendly, or within
        /// the reach of the weapon he uses (<paramref name="attackerReach"/>, V33).
        /// </summary>
        public static bool ShouldClearSix(
            float distToFriendly,
            float maxAssistRange,
            float attackerRangeToFriendly,
            float attackerHisAta,
            bool selfArmed,
            bool selfDefending,
            float attackerReach = 0f)
        {
            if (!selfArmed || selfDefending || maxAssistRange <= 0f)
            {
                return false;
            }
            return distToFriendly <= maxAssistRange
                && attackerRangeToFriendly <= System.Math.Max(4000f, attackerReach)
                && attackerHisAta <= 45f;
        }

        /// <summary>
        /// Universal friendly-fire guard for A-A missile launches: blocks firing when a friendly aircraft lies within
        /// <see cref="FireLineMeters"/> of the line of fire closer than <paramref name="targetDist"/> + 500 m (V31: near the shooter also
        /// inside 10°, so that a wingman abeam does not count; the bare 10° cone was ±4.4 km wide at 25 km), or as near to the target.
        /// </summary>
        public static bool IsFriendlyInFireLine(
            float friendlyDist,
            float targetDist,
            float angleToFriendlyDeg,
            float friendlyToTargetDist)
        {
            bool ahead = friendlyDist > 10f && friendlyDist <= targetDist + 500f && angleToFriendlyDeg <= 10f;
            if (ahead && friendlyDist * (float)System.Math.Sin(angleToFriendlyDeg * System.Math.PI / 180.0) <= FireLineMeters)
            {
                return true;
            }
            return friendlyToTargetDist <= FireLineMeters;
        }

        /// <summary>V31: a friend this near to the line of fire or to the target holds the shot, m.</summary>
        public const float FireLineMeters = 350f;
    }
}

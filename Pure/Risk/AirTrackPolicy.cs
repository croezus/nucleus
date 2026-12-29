namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// How long a lost enemy aircraft counts on the risk map. The vanilla tracking database never ages a record: it goes only with the
    /// unit, so without a limit an aircraft last seen long ago is stamped at full strength at its old position every cycle and the
    /// layer's memory never starts to fade.
    /// </summary>
    public static class AirTrackPolicy
    {
        /// <summary>True when a track last updated <paramref name="ageSeconds"/> ago is still stamped. A limit of 0 or less = no limit.</summary>
        public static bool IsCurrent(float ageSeconds, float maxAgeSeconds)
        {
            return !(maxAgeSeconds > 0f) || ageSeconds <= maxAgeSeconds;
        }

        /// <summary>The limit for an airborne radar: an all-round (AWACS) one orbits slowly, so its old position stays useful for longer.</summary>
        public static float RadarMaxAge(bool allRound, float aircraftMaxAge, float awacsMaxAge)
        {
            return allRound ? awacsMaxAge : aircraftMaxAge;
        }
    }
}

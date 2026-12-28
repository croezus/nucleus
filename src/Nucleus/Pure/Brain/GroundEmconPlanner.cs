namespace Nucleus.Pure.Brain
{
    /// <summary>What the pilot's state says about being on the ground.</summary>
    public enum GroundPhase : byte
    {
        /// <summary>In flight: combat, transport and other states.</summary>
        Flying = 0,

        /// <summary>Taxiing.</summary>
        Taxi = 1,

        /// <summary>Taking off or landing, plane or helicopter: the height decides.</summary>
        Runway = 2,

        /// <summary>Parked or without a pilot state.</summary>
        Parked = 3,
    }

    /// <summary>
    /// Radar off on the ground (tracker #17). A radar that does not emit cannot be chosen as an ARAD target at all. Switching it off
    /// only after the warning is too late there: <c>ARMSeeker</c> flies on to the last known position, and a taxiing aircraft is still near it.
    /// </summary>
    public static class GroundEmconPlanner
    {
        /// <summary>Below this height a landing aircraft is down, m.</summary>
        public const float DownMeters = 2f;

        /// <summary>Above this height an aircraft is airborne, m. The gap keeps a bounce from switching the radar.</summary>
        public const float AirborneMeters = 8f;

        /// <summary>True when the radar has to be off.</summary>
        /// <param name="silent">Whether it is off for this reason now.</param>
        public static bool WantsSilence(GroundPhase phase, float radarAlt, bool silent)
        {
            switch (phase)
            {
                case GroundPhase.Taxi:
                    return true;
                case GroundPhase.Runway:
                    return radarAlt < (silent ? AirborneMeters : DownMeters);
                case GroundPhase.Parked:
                    return silent;
                default:
                    return false;
            }
        }
    }
}

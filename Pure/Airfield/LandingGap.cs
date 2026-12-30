namespace Nucleus.Pure.Airfield
{
    /// <summary>
    /// QL1 (tracker #133): an approach behind a plane that is turning off onto the grass. Vanilla goes around as soon as the closing speed is more
    /// than a tenth of the distance less 200 m, whether or not the runway will be free in time.
    /// </summary>
    public static class LandingGap
    {
        /// <summary>The one ahead is off the runway at least this long before the other gets there, s.</summary>
        public const float Margin = 3f;

        /// <param name="clearIn">Seconds until the one ahead is off the runway (<see cref="GrassStop.ClearIn"/>); NaN or infinite = not known.</param>
        /// <param name="distance">Metres to it.</param>
        /// <param name="speed">Of the one that lands, m/s.</param>
        /// <param name="landingSpeed">Its speed at the touchdown, m/s.</param>
        public static bool Keeps(float clearIn, float distance, float speed, float landingSpeed)
        {
            float mean = landingSpeed > 0f && landingSpeed < speed ? 0.5f * (speed + landingSpeed) : speed;
            return mean > 1f && clearIn + Margin <= distance / mean;
        }
    }
}

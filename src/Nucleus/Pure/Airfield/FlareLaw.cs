using System;

namespace Nucleus.Pure.Airfield
{
    /// <summary>
    /// LA2: the flare of a plane that reaches the runway too high or climbing. Vanilla sets its correction once from the vertical speed,
    /// <c>-(vy + 1) * 4</c> metres, and then changes it by 4 m/s at most: an aircraft that climbs at that moment is aimed below the runway and
    /// hits it at 8-12 m/s. A normal flare stays vanilla.
    /// </summary>
    public static class FlareLaw
    {
        /// <summary>Vanilla starts the flare about 9 m above the runway.</summary>
        public const float MaxVanillaHeight = 13f;
        public const float MaxVanillaClimb = 0.5f;
        public const float MaxSink = 4.5f;
        public const float TouchSink = 1f;
        public const float SinkPerMeter = 0.4f;
        private const float Gain = 0.5f;

        public static bool Needed(float height, float verticalSpeed)
        {
            return height > MaxVanillaHeight || verticalSpeed > MaxVanillaClimb;
        }

        /// <summary>Wanted sink rate, m/s down.</summary>
        public static float Sink(float height)
        {
            return Math.Min(MaxSink, TouchSink + SinkPerMeter * Math.Max(0f, height));
        }

        /// <summary>
        /// Metres to add to the aim point. <paramref name="aimBelow"/> = height of the vanilla aim point relative to the aircraft (negative =
        /// below), <paramref name="aimDistance"/> = horizontal distance to it.
        /// </summary>
        public static float Correction(float height, float verticalSpeed, float speed, float aimBelow, float aimDistance)
        {
            float wanted = -Sink(height);
            float path = wanted + Gain * (wanted - verticalSpeed);
            return path / Math.Max(speed, 1f) * aimDistance - aimBelow;
        }
    }
}

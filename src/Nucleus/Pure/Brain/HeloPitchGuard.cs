using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// Pitch and collective guard for transport helicopters (HP1, HP2). Above ~43 m/s vanilla <c>AutopilotHelo.AutoAim</c> steers the flight
    /// path with the pitch stick and has no attitude limit: the path follows the nose late, the stick stays pushed until it does, and an
    /// undamaged UH-90 went to −52° and into the ground. The game's helicopter fly-by-wire reads the stick as a pitch rate, so the guard works
    /// on that rate. It is the last step before the fly-by-wire. Signs are the game's: stick and rate + = nose down; pitch and AoA + = nose up.
    /// </summary>
    public static class HeloPitchGuard
    {
        public const float MinSpeed = 25f;
        public const float NoseDownDeg = -20f;
        public const float NoseUpDeg = 25f;
        /// <summary>Nose-down limit when the ground is less than <see cref="ImpactSeconds"/> away.</summary>
        public const float NoseDownLowDeg = -8f;
        public const float ImpactSeconds = 5f;
        public const float LeadSeconds = 0.5f;
        /// <summary>Stick per rad of room left in the envelope.</summary>
        public const float EnvelopeGain = 2f;
        /// <summary>Stick per rad the nose is away from the flight path, beyond <see cref="AoaDeadbandDeg"/>.</summary>
        public const float PathDamping = 1f;
        public const float AoaDeadbandDeg = 5f;
        public const float SinkFloor = 6f;
        public const float SinkMinAgl = 5f;
        public const float SinkCollective = 0.8f;

        private const float Rad = (float)(Math.PI / 180.0);

        /// <param name="stick">The raw stick, −1 (pull) … 1 (push).</param>
        /// <param name="aoaDeg">Nose against the flight path, + = nose above it.</param>
        /// <param name="pitchRate">Local angular velocity around x, rad/s, + = nose down.</param>
        /// <param name="acted">The nose is, or within <see cref="LeadSeconds"/> will be, outside the envelope.</param>
        public static float Stick(float stick, float pitchDeg, float aoaDeg, float pitchRate, float radarAlt, float verticalSpeed, out bool acted)
        {
            float beyond = aoaDeg - Clamp(aoaDeg, -AoaDeadbandDeg, AoaDeadbandDeg);
            float s = Clamp(stick, -1f, 1f) + PathDamping * beyond * Rad;

            float ahead = pitchDeg - pitchRate / Rad * LeadSeconds;
            float down = ImpactIn(radarAlt, verticalSpeed) < ImpactSeconds ? NoseDownLowDeg : NoseDownDeg;
            float maxPush = Clamp(EnvelopeGain * (ahead - down) * Rad, -1f, 1f);
            float maxPull = Clamp(EnvelopeGain * (ahead - NoseUpDeg) * Rad, -1f, 1f);
            acted = ahead < down || ahead > NoseUpDeg;
            return Clamp(s, maxPull, maxPush);
        }

        /// <summary>
        /// Vanilla sets the collective from speed and distance to the destination, down to 0 while braking, whatever the sink rate. Close to the
        /// ground a fast sink gets lift back.
        /// </summary>
        public static float Collective(float collective, float radarAlt, float verticalSpeed, out bool acted)
        {
            acted = verticalSpeed < -SinkFloor && radarAlt > SinkMinAgl && ImpactIn(radarAlt, verticalSpeed) < ImpactSeconds
                && collective < SinkCollective;
            return acted ? SinkCollective : collective;
        }

        private static float ImpactIn(float radarAlt, float verticalSpeed) =>
            verticalSpeed < -0.1f ? radarAlt / -verticalSpeed : float.PositiveInfinity;

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}

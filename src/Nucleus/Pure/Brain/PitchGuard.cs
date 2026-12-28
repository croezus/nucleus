using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// Pitch stick guard for airframes with a very high G limit (Q-4D Hammerhead, 12 G), flight assist on (TV3). The game's fly-by-wire
    /// moves its own output by 2 per second at most, so full-stick swings from the autopilot, the terrain avoidance and the fight controller
    /// arrive late and grow into a loss of control (18:38 match: +5 / −10 G within 2 s, then AoA 75°). The guard is the last step
    /// before the fly-by-wire: it damps the pitch rate near the ground, limits the push, takes the pull away at high AoA and lets the
    /// nose drop out of a stall. Signs are the game's: stick and rate + = nose down.
    /// </summary>
    public static class PitchGuard
    {
        /// <summary>Only airframes with at least this G limit; the others do not show the problem.</summary>
        public const float MinGLimit = 11f;
        public const float MaxPushG = 2.5f;
        public const float AlphaFadeStart = 18f;
        public const float AlphaFadeEnd = 28f;
        public const float AlphaRecover = 30f;
        public const float NegAlphaFadeStart = 8f;
        public const float NegAlphaFadeEnd = 16f;
        public const float NegAlphaRecover = 18f;
        public const float MaxRecover = 0.15f;
        /// <summary>Stick taken off per rad/s of pitch rate. Costs turn rate, so only below <see cref="DampBelowAgl"/>.</summary>
        public const float RateDamping = 0.5f;
        public const float DampBelowAgl = 600f;
        public const float DampFullAgl = 400f;
        public const float SlewPerSecond = 5f;

        /// <param name="stick">The raw stick, −1 (pull) … 1 (push).</param>
        /// <param name="previous">The last output (NaN = first call).</param>
        /// <param name="aoaDeg">Angle of attack, + = nose above the flight path.</param>
        /// <param name="pitchRate">Local angular velocity around x, rad/s, + = nose down.</param>
        public static float Stick(float stick, float previous, float aoaDeg, float pitchRate, float radarAlt, float gLimit, float dt)
        {
            float damp = RateDamping * Clamp((DampBelowAgl - radarAlt) / (DampBelowAgl - DampFullAgl), 0f, 1f);
            float up = -stick + damp * pitchRate; // + = pull from here on; a nose-up rate (negative) takes pull off
            float max = 1f - Clamp((aoaDeg - AlphaFadeStart) / (AlphaFadeEnd - AlphaFadeStart), 0f, 1f);
            if (aoaDeg > AlphaRecover)
            {
                max = -Math.Min(MaxRecover, (aoaDeg - AlphaRecover) * 0.02f);
            }
            float push = MaxPushG / Math.Max(gLimit, 1f);
            float min = -push * (1f - Clamp((-aoaDeg - NegAlphaFadeStart) / (NegAlphaFadeEnd - NegAlphaFadeStart), 0f, 1f));
            if (aoaDeg < -NegAlphaRecover)
            {
                min = Math.Min(MaxRecover, (-aoaDeg - NegAlphaRecover) * 0.02f);
            }
            up = Clamp(up, Math.Min(min, max), max);
            if (!float.IsNaN(previous))
            {
                float step = SlewPerSecond * dt;
                up = Clamp(up, -previous - step, -previous + step);
            }
            return -up;
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}

using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// Fine gun tracking on the stick (0.15.4). <c>AutoAim</c> is a roll-first lift-vector pursuit: for a fast target it always rolls the lift
    /// vector onto the aim point, so an aim point a fraction of a degree below or beside the nose makes it roll hard (full roll stick) while
    /// it cuts the pitch to 10 % (NUC_Guns1v1 aim traces: the error cycled around 2° and never settled). Inside a few degrees this controller
    /// flies the error instead: pitch (PI + rate) on the error above / below the gun axis, which may push; rudder on the error to the side;
    /// and only a small roll that moves the lift vector towards a lasting side error. The executor's stick adapter applies it.
    /// Internally the pull is positive; the output is in the game's signs (pitch &lt; 0 pulls, roll &gt; 0 right, yaw &gt; 0 right).
    /// </summary>
    public struct FineTrack
    {
        /// <summary>Enter below this aim error, leave above <see cref="ExitDeg"/>.</summary>
        public const float EnterDeg = 6f;
        public const float ExitDeg = 9f;

        public const float PitchP = 0.06f;      // stick per degree of error
        public const float PitchD = 0.04f;      // stick per degree per second
        public const float PitchI = 0.08f;      // trim change per degree-second
        public const float YawP = 0.15f;
        public const float YawD = 0.05f;
        // G9: stronger roll alignment on sustained side error so lateral aim settles as fast as vertical.
        public const float RollP = 0.14f;
        public const float RollD = 0.05f;
        public const float RollLimit = 0.65f;
        public const float RateTau = 0.1f;      // s, smoothing of the error rates

        public bool Active;
        /// <summary>Pull (positive = nose up), not the game's pitch sign.</summary>
        public float Trim;
        public float LastUp;
        public float LastRight;
        public float UpRate;
        public float RightRate;

        /// <summary>Start from the stick the autopilot was holding (the game's pitch; its pull is the load the turn needs).</summary>
        public void Begin(float pitchStick, float up, float right)
        {
            Active = true;
            Trim = Clamp(-pitchStick, -0.3f, 1f);
            LastUp = up;
            LastRight = right;
            UpRate = 0f;
            RightRate = 0f;
        }

        /// <summary>Hysteresis on the aim error: enter below <see cref="EnterDeg"/>, leave above <see cref="ExitDeg"/>.</summary>
        public static bool Want(bool active, float aimOffDeg) => aimOffDeg < (active ? ExitDeg : EnterDeg);

        /// <summary>
        /// One step. <paramref name="up"/> / <paramref name="right"/>: the aim point's angle above / right of the gun axis in body axes, deg;
        /// <paramref name="dt"/>: s since the last step. Returns the stick in [-1, 1].
        /// </summary>
        public void Step(float up, float right, float dt, out float pitch, out float roll, out float yaw)
        {
            if (dt > 0f && dt < 0.5f)
            {
                float k = Math.Min(1f, dt / RateTau);
                UpRate += ((up - LastUp) / dt - UpRate) * k;
                RightRate += ((right - LastRight) / dt - RightRate) * k;
                Trim = Clamp(Trim + PitchI * up * dt, -0.3f, 1f);
            }
            LastUp = up;
            LastRight = right;

            float pull = Clamp(Trim + PitchP * up + PitchD * UpRate, -1f, 1f);
            pitch = -pull;
            yaw = Clamp(YawP * right + YawD * RightRate, -1f, 1f);
            // Rolling right swings a pull to the right and a push to the left.
            float sign = pull >= 0f ? 1f : -1f;
            roll = Clamp(sign * (RollP * right + RollD * RightRate), -RollLimit, RollLimit);
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}

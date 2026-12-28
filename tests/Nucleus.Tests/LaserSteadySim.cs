using System;
using Nucleus.Pure.Brain;

namespace Nucleus.Tests
{
    /// <summary>
    /// The course and the bank of a C-75 that rolls out of a turn onto the straight course for its laser, steered by the game's
    /// <c>AutopilotPlane.AutoAim</c> (IL 0.35: the bank comes from the direction to the aim point plus 0.2 up). The roll response is read
    /// from Tacview (38 deg/s, 0.8 s); the PID factors of the prefab are not known, so the tests run several.
    /// </summary>
    public sealed class LaserSteadySim
    {
        private const float Dt = 0.02f;
        private const float Deg = 57.29578f;
        private const float RollRate = 38f;
        private const float RollTau = 0.8f;
        private const float Speed = 228f;
        private const float PointAhead = 8000f;

        /// <summary>The build before: course taken at once, no bank limit, the point ahead at the orbit's height.</summary>
        public bool Old;
        public float RollP = 0.02f;
        public float RollD = 0.01f;
        public float Bank = 41f;
        public float Height = 7620f;
        public float OrbitHeight = 7620f;
        /// <summary>Slope of the flight path, up positive.</summary>
        public float Climb = 0.05f;

        /// <summary>Last time the turret could not follow: rolling faster than 5 deg/s.</summary>
        public float LastRolling;
        /// <summary>Steepest bank to the other side.</summary>
        public float Overshoot;

        public void Run(float seconds)
        {
            float side = Math.Sign(Bank), rate = 0f, heading = 0f, course = 0f, lastError = float.NaN, nextSteer = 0f;
            bool settled = false;
            for (float t = 0f; t < seconds; t += Dt)
            {
                if (t >= nextSteer) // DirectorSteer: once a second
                {
                    nextSteer += 1f;
                    if (!settled)
                    {
                        course = heading;
                        settled = Old || LaserSteerPolicy.CourseSettled(false, Bank);
                    }
                }
                float limit = Old ? 180f : LaserSteerPolicy.SteadyBankDeg;
                float pointHeight = Old ? OrbitHeight : LaserSteerPolicy.SteadyHeight(Height, OrbitHeight);
                float up = 0.2f + (pointHeight - Height) / PointAhead - Climb;
                float wanted = (float)Math.Atan2(Math.Sin((course - heading) / Deg), up) * Deg;
                float error = Math.Max(-limit, Math.Min(limit, wanted)) - Bank;
                float change = float.IsNaN(lastError) ? 0f : (error - lastError) / Dt;
                lastError = error;
                float stick = Math.Max(-1f, Math.Min(1f, RollP * Math.Max(-60f, Math.Min(60f, error)) + RollD * change));
                rate += (RollRate * stick - rate) / RollTau * Dt;
                Bank += rate * Dt;
                heading += 9.81f * (float)Math.Tan(Math.Max(-80f, Math.Min(80f, Bank)) / Deg) / Speed * Deg * Dt;
                LastRolling = Math.Abs(rate) > 5f ? t : LastRolling;
                Overshoot = Math.Max(Overshoot, -side * Bank);
            }
        }
    }
}

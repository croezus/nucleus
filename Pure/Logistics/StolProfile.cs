using System;

namespace Nucleus.Pure.Logistics
{
    /// <summary>
    /// Landing and take-off of a C-75 with rockets (JAL in front, JATO at the back) away from an airbase. Forces: IL 0.35 and the runs of
    /// <c>NUC_StolBrake</c>. SI units, mass in kg.
    /// </summary>
    public static class StolProfile
    {
        public const float RocketThrust = 1000000f;
        public const float RocketSeconds = 6f;
        public const float IgnitionDelay = 0.5f;
        public const float FullThrust = 940000f;
        public const float ReverseShare = 0.7f;
        public const float GlideSlope = 0.05f;
        /// <summary>Touchdown point behind the start of a field, m.</summary>
        public const float TouchdownMeters = 40f;
        /// <summary>The same on a hilltop: past the rounded edge, which breaks the wheels.</summary>
        public const float HilltopTouchdownMeters = 28f;
        /// <summary>Rolling and wheel braking together, m/s².</summary>
        public const float WheelBraking = 5.5f;
        /// <summary>Drag / mass at 1 m/s with gear, flaps and air brakes out, as a force per (m/s)².</summary>
        public const float DragFactor = 40f;
        /// <summary>The wheels touch up to this far behind the point aimed at, m (59 to 113 m behind the start of a field).</summary>
        public const float TouchdownSpread = 50f;
        /// <summary>Room kept beyond the computed stop.</summary>
        public const float StopMargin = 1.25f;
        /// <summary>Approach speed against vanilla's, on a field and on a hilltop.</summary>
        public const float FieldSpeedShare = 0.9f;
        public const float HilltopSpeedShare = 0.8f;
        /// <summary>A hilltop: at least this long, and nothing heavier (268 t stopped 67 to 109 m behind the start; heavier was never flown).</summary>
        public const float HilltopMeters = 160f;
        public const float HilltopMaxMass = 275000f;
        /// <summary>The heaviest that was flown into a field.</summary>
        public const float FieldMaxMass = 321000f;
        private const float Step = 0.05f;

        /// <summary>Approach speed for the mass, as vanilla.</summary>
        public static float ApproachSpeed(float mass, float maxMass, float landingSpeed)
        {
            return (float)Math.Sqrt(Math.Max(0.1f, mass / maxMass)) * landingSpeed;
        }

        /// <summary>Height above the sea of the runs the speeds above come from, m.</summary>
        public const float ReferenceAltitude = 300f;
        private const float MaxSpeedFactor = 1.25f;

        /// <summary>
        /// How much faster it has to fly for the same lift in the thin air of a mountain (<c>NUC_StolInverno</c>: without it 14 of 15 flew away
        /// from tops at 700 to 1000 m, 1 of 15 from tops at 1700 to 2000 m; with it 15 and 6). Densities in any one unit.
        /// </summary>
        public static float SpeedFactor(float referenceDensity, float density)
        {
            return referenceDensity > 0f && density > 0f ? Math.Min(MaxSpeedFactor, Math.Max(1f, (float)Math.Sqrt(referenceDensity / density))) : 1f;
        }

        /// <summary>Metres from touchdown to a stop with the rockets lit at touchdown, reverse thrust and brakes.</summary>
        public static float StopMeters(float mass, float speed, bool rockets = true)
        {
            float x = 0f;
            float t = 0f;
            while (speed > 0.5f && t < 120f)
            {
                float force = FullThrust * ReverseShare * Math.Min(1f, t / 3f) + DragFactor * speed * speed;
                if (rockets && t < RocketSeconds)
                {
                    force += RocketThrust;
                }
                speed -= (force / mass + WheelBraking) * Step;
                x += Math.Max(0f, speed) * Step;
                t += Step;
            }
            return x;
        }

        /// <summary>Whether a C-75 of this mass may land there.</summary>
        public static bool Fits(float length, float mass, float maxMass, float landingSpeed, bool hilltop, float speedFactor = 1f)
        {
            if (hilltop)
            {
                return length >= HilltopMeters && mass <= HilltopMaxMass;
            }
            float speed = ApproachSpeed(mass, maxMass, landingSpeed) * FieldSpeedShare * speedFactor;
            return mass <= FieldMaxMass && TouchdownMeters + TouchdownSpread + StopMeters(mass, speed) * StopMargin <= length;
        }

        /// <summary>The heaviest C-75 that may land there, kg, in steps of 5 t; 0 = none.</summary>
        public static float MaxMass(float length, float maxMass, float landingSpeed, bool hilltop, float speedFactor = 1f)
        {
            float mass = hilltop ? HilltopMaxMass : FieldMaxMass;
            while (mass > 0f && !Fits(length, mass, maxMass, landingSpeed, hilltop, speedFactor))
            {
                mass -= 5000f;
            }
            return Math.Max(0f, mass);
        }

        /// <summary>
        /// Nose angle, degrees, that keeps <paramref name="wantedSink"/> while the braking rockets burn: the angle of attack of the steady approach
        /// (<paramref name="alpha"/> at <paramref name="alphaSpeed"/>) grows with the square of the speed lost.
        /// </summary>
        public static float BurnPitch(float wantedSink, float sink, float speed, float alphaSpeed, float alpha, float gain)
        {
            const float deg = 57.29578f;
            float v = Math.Max(20f, speed);
            float carry = alpha * alphaSpeed * alphaSpeed / (v * v);
            return (float)Math.Atan(wantedSink / v) * deg + carry + gain * (wantedSink - sink) / v * deg;
        }

        /// <summary>Speed the rockets and the engines together add while the rockets burn, m/s.</summary>
        public static float RocketSpeedGain(float mass) => (RocketThrust + 0.85f * FullThrust) / mass * RocketSeconds;

        /// <summary>Metres of ground run up to <paramref name="liftOff"/> with full thrust and the rear rockets lit at the start.</summary>
        public static float RunMeters(float mass, float liftOff, bool rockets = true)
        {
            float v = 0f;
            float x = 0f;
            float t = 0f;
            while (v < liftOff && t < 60f)
            {
                float force = FullThrust - 0.5f * DragFactor * v * v + (rockets && t < RocketSeconds ? RocketThrust : 0f);
                v += (force / mass - 0.4f) * Step;
                x += v * Step;
                t += Step;
            }
            return v >= liftOff ? x : float.PositiveInfinity;
        }

        /// <summary>
        /// Slope of the way in: <see cref="GlideSlope"/> far out, <paramref name="shallow"/> near the strip, changing evenly over
        /// <paramref name="blend"/> metres around <paramref name="shallowMeters"/>.
        /// </summary>
        public static float PathSlope(float left, float shallow, float shallowMeters, float blend)
        {
            float half = 0.5f * Math.Max(1f, blend);
            float share = Math.Max(0f, Math.Min(1f, (left - shallowMeters + half) / (2f * half)));
            return shallow + (GlideSlope - shallow) * share;
        }

        /// <summary>Height of that path <paramref name="left"/> metres before the touchdown point (the integral of <see cref="PathSlope"/>).</summary>
        public static float PathHeight(float left, float shallow, float shallowMeters, float blend)
        {
            float half = 0.5f * Math.Max(1f, blend);
            float into = Math.Max(0f, Math.Min(2f * half, left - shallowMeters + half));
            float steep = into * into / (4f * half) + Math.Max(0f, left - shallowMeters - half);
            return Math.Max(0f, left) * shallow + (GlideSlope - shallow) * steep;
        }

        /// <summary>Wanted vertical speed close to the ground: the glide path, flattened out over the last metres.</summary>
        public static float FlareSink(float height, float speed, float rate, float least)
        {
            return -Math.Max(least, Math.Min(GlideSlope * speed, height * rate));
        }
    }
}

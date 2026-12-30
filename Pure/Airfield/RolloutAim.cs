using System;

namespace Nucleus.Pure.Airfield
{
    /// <summary>
    /// LA4: where the nose of a plane points after the touchdown. Vanilla aims at a fixed height, that of the glide path 300 m before the
    /// touchdown point: first nose up, so the plane leaves the ground again, and on a rising runway nose down once it has climbed past it.
    /// </summary>
    public static class RolloutAim
    {
        /// <summary>With the nose up the main wheels roll while the radar altitude stays at 0.5 to 0.7 m.</summary>
        public const float AirborneHeight = 0.8f;
        /// <summary>Highest nose above the slope of the ground.</summary>
        public const float MaxNoseDegrees = 5f;
        private const float BaseNose = 1.5f;
        private const float NosePerDegree = 3f;
        private const float MaxSlope = 0.1f;
        private const float ToDegrees = 57.29578f;

        /// <summary>Wanted sink rate over the ground after a bounce, m/s down.</summary>
        public static float Sink(float height) => 0.8f + 0.2f * Math.Min(6f, Math.Max(0f, height));

        /// <summary>
        /// Height of the aim point above the aircraft, <paramref name="distance"/> metres ahead. <paramref name="slope"/> = rise of the ground
        /// per metre. On the wheels the nose is parallel to the ground; in the air it is never below that, so that the nose leg does not hit first.
        /// </summary>
        public static float Rise(float height, float verticalSpeed, float speed, float slope, float distance)
        {
            slope = Math.Max(-MaxSlope, Math.Min(MaxSlope, slope));
            double nose = Math.Atan(slope);
            if (height > AirborneHeight)
            {
                float v = Math.Max(speed, 20f);
                float climb = verticalSpeed - slope * v;
                float up = BaseNose + NosePerDegree * (-Sink(height) - climb) / v * ToDegrees;
                nose += Math.Max(0f, Math.Min(MaxNoseDegrees, up)) / ToDegrees;
            }
            return (float)(Math.Tan(nose) * distance);
        }
    }

    /// <summary>LA4: one landing roll: the brakes, which wait for the wheels, and what the trace says about its bounces.</summary>
    public sealed class Rollout
    {
        private const float BrakePerSecond = 2f;

        private double _last;
        private double _contactAt;
        private bool _airborne;

        public bool Started { get; private set; }
        /// <summary>Time off the ground since the touchdown.</summary>
        public double AirSeconds { get; private set; }
        public float MaxHeight { get; private set; }
        /// <summary>Highest sink rate over the ground at a contact after a bounce, m/s; 0 = it never bounced.</summary>
        public float HardestSink { get; private set; }

        /// <summary>Every physics step after the touchdown; <paramref name="climb"/> = vertical speed over the ground.</summary>
        public void Update(double now, float height, float climb)
        {
            if (!Started)
            {
                Started = true;
                _contactAt = now;
            }
            else if (_airborne)
            {
                AirSeconds += now - _last;
            }
            bool airborne = height > RolloutAim.AirborneHeight;
            if (_airborne && !airborne)
            {
                _contactAt = now;
                HardestSink = Math.Max(HardestSink, -climb);
            }
            _airborne = airborne;
            _last = now;
            MaxHeight = Math.Max(MaxHeight, height);
        }

        /// <summary>Most brake allowed now: vanilla counts the seconds in the air as well and comes down again on locked wheels.</summary>
        public float Brake(double now)
        {
            return _airborne ? 0f : Math.Min(1f, (float)(now - _contactAt) * BrakePerSecond);
        }

        public void Restart()
        {
            Started = _airborne = false;
            AirSeconds = _last = _contactAt = 0.0;
            MaxHeight = HardestSink = 0f;
        }
    }
}

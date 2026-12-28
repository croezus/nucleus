using System;

namespace Nucleus.Pure.Logistics
{
    /// <summary>
    /// Speeds, nozzle angles and lift of a jet that lands and takes off vertically in the field (tracker #99). Nozzle angle: 0 = straight
    /// back, 90 = straight down. The wing speed is the airframe's landing speed: from there on the wing alone carries it.
    /// </summary>
    public static class VtolProfile
    {
        public const float HoverMeters = 130f;
        /// <summary>Faster than this at the point: it cannot stop there.</summary>
        public const float MaxHoverEntrySpeed = 60f;
        public const float HoverHeight = 12f;
        private const float GlideSlope = 0.06f;
        private const float MaxGlideHeight = 250f;
        private const float EndSpeed = 25f;
        private const float SpeedPerRootMeter = 1.2f;
        private const float LiftOffAngle = 80f;
        private const float TransitionAngle = 45f;
        /// <summary>Part of the wing speed up to which the nozzles stay well down.</summary>
        private const float TransitionShare = 0.6f;
        /// <summary>Past straight down the nozzles brake, deg; an airframe that cannot turn them that far stops at its own limit.</summary>
        private const float BrakingAngle = 110f;

        /// <summary>Wanted speed on the way in, m/s: a braking of about 0.7 m/s².</summary>
        public static float ApproachSpeed(float meters)
        {
            return EndSpeed + SpeedPerRootMeter * (float)Math.Sqrt(Math.Max(0f, meters - 50f));
        }

        /// <summary>Wanted height above the landing place, m.</summary>
        public static float ApproachHeight(float meters)
        {
            return HoverHeight + Math.Min(MaxGlideHeight, Math.Max(0f, meters - HoverMeters) * GlideSlope);
        }

        /// <summary>
        /// Nozzles on the way in: back while the wing carries, down as it slows, further down when too fast. Below the wing speed the engine
        /// has to run for the lift, so they go past straight down to brake (FR2: a Vagrant came to the point with 64 m/s at most 60 allowed).
        /// </summary>
        public static float ApproachNozzle(float speed, float wanted, float wingSpeed)
        {
            float slow = 1f - Clamp01((speed - TransitionShare * wingSpeed) / ((1f - TransitionShare) * wingSpeed));
            return Clamp(40f + 25f * slow + (speed - wanted) * 3f, 0f, speed < wingSpeed ? BrakingAngle : 90f);
        }

        /// <summary>
        /// Throttle on the way in. While the wing carries it may close; below that the thrust is lift and must not go under 0.6 (vanilla's floor).
        /// </summary>
        /// <param name="heightError">Metres above the wanted height.</param>
        public static float ApproachThrottle(float speed, float wanted, float wingSpeed, float heightError)
        {
            float slow = 1f - Clamp01((speed - TransitionShare * wingSpeed) / ((1f - TransitionShare) * wingSpeed));
            float throttle = 0.7f - (speed - wanted) * 0.05f - Clamp(heightError * 0.04f, -0.4f, 0.4f);
            return Clamp(throttle, 0.6f * slow, 1f);
        }

        /// <summary>Nozzles while it gains speed after lifting off; down again when it sinks.</summary>
        public static float ClimbNozzle(float speed, float wingSpeed, float climbRate)
        {
            float end = TransitionShare * wingSpeed;
            float angle = speed <= end
                ? LiftOffAngle - (LiftOffAngle - TransitionAngle) * Clamp01(speed / end)
                : TransitionAngle * (1f - Clamp01((speed - end) / (wingSpeed - end)));
            return Math.Min(90f, angle + Clamp(-climbRate * 6f, 0f, 30f));
        }

        /// <summary>
        /// Lift of a jet with a fan in front of the centre of mass and a swivelling nozzle behind it: the fan pushes as hard as the balance of
        /// moments asks for. 0 = the distances make no sense.
        /// </summary>
        public static float BalancedLift(float nozzleThrust, float nozzleArm, float fanArm)
        {
            return nozzleThrust > 0f && nozzleArm > 0.2f && fanArm > 0.2f ? nozzleThrust * (1f + nozzleArm / fanArm) : 0f;
        }

        private static float Clamp01(float x) => Clamp(x, 0f, 1f);

        private static float Clamp(float x, float min, float max) => x < min ? min : x > max ? max : x;
    }
}

using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// Rules of <see cref="BrainMode.Navigate"/>: how far from a target the brain hands the attack run to vanilla, when a bot hurries, and
    /// when an AWACS is taken back to its station.
    /// </summary>
    public static class NavigatePolicy
    {
        public const float HandOverFactor = 1.3f;
        /// <summary>After a hand-over the brain takes the bot back only this much further out.</summary>
        public const float TakeBackFactor = 1.15f;
        public const float LeashReturnFraction = 0.8f;
        public const float LeashDoneFraction = 0.6f;

        /// <summary>
        /// Distance at which vanilla's attack logic must have the bot. Vanilla starts a bomb run at 2 × altitude + 5 km and a gun run at
        /// 2 × the gun's range, both beyond the weapon's own range.
        /// </summary>
        public static float HandOverDistance(float weaponRange, bool gravityBomb, bool gun, float radarAlt)
        {
            float d = Math.Max(0f, weaponRange) * HandOverFactor;
            if (gravityBomb)
            {
                d = Math.Max(d, Math.Max(0f, radarAlt) * 2f + 7000f);
            }
            if (gun)
            {
                d = Math.Max(d, weaponRange * 2.3f);
            }
            return d;
        }

        public static bool FliesToTarget(float distance, float handOver, bool handedOver)
        {
            return distance > handOver * (handedOver ? TakeBackFactor : 1f);
        }

        public const float MinClimbDeg = 5f;
        public const float MaxClimbDeg = 15f;

        /// <summary>
        /// Climb angle (deg) a transport-like thrust-to-weight can sustain: <see cref="MinClimbDeg"/> up to 0.6 × corner speed, rising to
        /// <paramref name="maxDeg"/> at 1.1 ×. Never level or down: after takeoff the bot is under 100 m above the ground.
        /// </summary>
        public static float ClimbPitchDeg(float speed, float corner, float maxDeg = MaxClimbDeg)
        {
            float safeCorner = corner > 60f ? corner : 160f;
            float t = (speed / safeCorner - 0.6f) / 0.5f;
            return MinClimbDeg + (maxDeg - MinClimbDeg) * Math.Max(0f, Math.Min(1f, t));
        }

        /// <summary>
        /// The hold altitude (m AGL) without a steep zoom: near the ground vanilla's terrain following steers at the hold altitude a short
        /// way ahead, so a station height of 7600 m commanded 83°. A lower <paramref name="height"/> is unchanged.
        /// </summary>
        public static float ClimbHold(float height, float radarAlt, float speed, float corner, float gLimit, float maxDeg = MaxClimbDeg)
        {
            return Math.Min(height, StratobombLogic.ClimbHoldAgl(radarAlt, ClimbPitchDeg(speed, corner, maxDeg), speed, gLimit));
        }

        /// <summary>The same limit for a destination flown to directly: lowers it to the climb angle, never raises it.</summary>
        public static Vec3 ClimbPoint(Vec3 self, Vec3 goal, float speed, float corner, float maxDeg = MaxClimbDeg)
        {
            float top = self.Y + (goal - self).Flat.Length * (float)Math.Tan(ClimbPitchDeg(speed, corner, maxDeg) * Math.PI / 180.0);
            return goal.Y > top ? new Vec3(goal.X, top, goal.Z) : goal;
        }

        /// <summary>At this speed the bot reaches the rendezvous only after the push.</summary>
        public static bool LateForPush(float distance, float speed, double secondsToPush)
        {
            return secondsToPush > 0.0 && distance / Math.Max(50f, speed) > secondsToPush;
        }

        /// <summary>An AWACS that drifted or chased towards its leash is taken back, until it is well inside again.</summary>
        public static bool ReturnToStation(float distance, float leash, bool returning)
        {
            return leash > 0f && distance > leash * (returning ? LeashDoneFraction : LeashReturnFraction);
        }
    }
}

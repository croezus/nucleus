using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// The final attack of a raid (BZ2): the pilot does not turn away from a missile, he only weaves around the course to the target so
    /// that a missile late in its flight has to spend its energy, and keeps the countermeasures on.
    /// </summary>
    public static class PressDefence
    {
        /// <summary>Largest angle off the target against a radar missile, on the side where the missile comes closer to the beam, deg.</summary>
        public const float RadarWide = 40f;
        /// <summary>The angle to the other side of the target, deg.</summary>
        public const float RadarNarrow = 25f;
        public const float SideSeconds = 3f;
        public const float IrWeave = 18f;
        public const float IrPeriodSeconds = 5f;
        /// <summary>So long before the release point the nose stays near the target, s.</summary>
        public const float AimSeconds = 8f;
        public const float AimAngle = 10f;
        /// <summary>Past the release point the target has to stay in front of the seekers, deg.</summary>
        public const float InsideAngle = 25f;

        /// <summary>
        /// Course to fly, degrees from the bearing to the target (positive = <see cref="Vec3.RotateY"/>).
        /// <paramref name="secondsToRelease"/>: 0 or less = the release point has been passed. <paramref name="phase"/>: seconds, different
        /// for each pilot.
        /// </summary>
        public static float Offset(Vec3 self, Vec3 target, Vec3 missile, bool radar, float now, float phase, float secondsToRelease)
        {
            float limit = secondsToRelease <= 0f ? InsideAngle : secondsToRelease <= AimSeconds ? AimAngle : RadarWide;
            float t = now + phase;
            float offset;
            if (radar)
            {
                float wide = BeamSide(self, target, missile);
                bool first = ((long)Math.Floor(t / SideSeconds) & 1L) == 0L;
                offset = first ? wide * RadarWide : -wide * RadarNarrow;
            }
            else
            {
                offset = IrWeave * (float)Math.Sin(2.0 * Math.PI * t / IrPeriodSeconds);
            }
            return Math.Max(-limit, Math.Min(limit, offset));
        }

        /// <summary>The side of the target course on which the missile is nearer to the beam: +1 or -1.</summary>
        public static float BeamSide(Vec3 self, Vec3 target, Vec3 missile)
        {
            Vec3 course = (target - self).Flat;
            Vec3 line = (missile - self).Flat;
            float plus = Math.Abs(Vec3.Angle(Vec3.RotateY(course, RadarWide), line) - 90f);
            float minus = Math.Abs(Vec3.Angle(Vec3.RotateY(course, -RadarWide), line) - 90f);
            return minus < plus ? -1f : 1f;
        }

        /// <summary>Seconds until the release point at the present speed; 0 = inside it.</summary>
        public static float SecondsToRelease(float distance, float release, float speed)
            => Math.Max(0f, distance - release) / Math.Max(50f, speed);

        /// <summary>From here on a surface attack is flown by the attack run itself, with the countermeasures beside it.</summary>
        public static bool InAttackRun(float distance, float release, float speed)
            => SecondsToRelease(distance, release, speed) <= AimSeconds;
    }
}

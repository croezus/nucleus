using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>What a gun turret on an aircraft can reach (TU1). <see cref="Range"/> 0 = no such turret.</summary>
    public struct TurretGun
    {
        public float Range;
        /// <summary>The game does not aim it by itself at a faster target, m/s (0 = no limit). A player who aims by hand may.</summary>
        public float MaxTargetSpeed;
        /// <summary>To either side of the nose, deg (180 or more = all round).</summary>
        public float TraverseDeg;
        /// <summary>Against the plane of the aircraft, deg (down is negative).</summary>
        public float MinElevationDeg;
        public float MaxElevationDeg;
    }

    /// <summary>
    /// TU1 (tracker #167): the chin gun of a Chicane shoots to the side, so the nose of the helicopter says nothing about the danger. The
    /// limits of the turret do: 2 km, 120° to either side, 10° up, 60° down.
    /// </summary>
    public static class TurretThreat
    {
        /// <summary>A shot this long ago still counts: the pilot sees the tracers, and the gun fires in bursts, s.</summary>
        public const float FiredSeconds = 1.5f;

        /// <summary>
        /// The barrel points this close to us, deg: it fires at us and not at a tank. The lead on a crossing target of 150 m/s is up to
        /// about 11° at 800 m/s of muzzle speed.
        /// </summary>
        public const float BarrelDeg = 15f;

        /// <summary>Length of the way out between two jinks, s: about the flight time of the shells, so it is no straight line for long.</summary>
        public const float LegMinSeconds = 1f;
        public const float LegMaxSeconds = 2f;

        /// <summary>Path that one degree of turn costs, m (150 m/s and 5 G: a radius of about 450 m).</summary>
        private const float TurnMetersPerDeg = 7f;
        private const float ClimbSin = 0.5f, ClimbCos = 0.866f;
        private const float MarginDeg = 2f;
        private const float Rad = (float)(Math.PI / 180.0);

        /// <summary>Can the turret point at <paramref name="self"/>? All directions in one frame, the axes are those of the aircraft that carries it.</summary>
        public static bool InEnvelope(in TurretGun gun, Vec3 turret, Vec3 fwd, Vec3 up, Vec3 self)
        {
            Vec3 to = self - turret;
            float range = to.Length;
            if (!(gun.Range > 0f) || !(range <= gun.Range))
            {
                return false;
            }
            if (range < 1f)
            {
                return true;
            }
            Angles(to, fwd, up, out float azimuth, out float elevation);
            return Math.Abs(azimuth) <= gun.TraverseDeg && elevation <= gun.MaxElevationDeg && elevation >= gun.MinElevationDeg;
        }

        /// <summary>The turret shoots at us now. <paramref name="sinceFired"/> = seconds since its last shot; <paramref name="speed"/> = ours.</summary>
        public static bool Trigger(in TurretGun gun, Vec3 turret, Vec3 fwd, Vec3 up, Vec3 barrel, float sinceFired, bool playerAims,
            Vec3 self, float speed)
        {
            if (!(sinceFired >= 0f) || sinceFired > FiredSeconds || !InEnvelope(in gun, turret, fwd, up, self))
            {
                return false;
            }
            if (!playerAims && gun.MaxTargetSpeed > 0f && speed > gun.MaxTargetSpeed)
            {
                return false;
            }
            return Vec3.Angle(barrel, self - turret) <= BarrelDeg;
        }

        /// <summary>
        /// The shortest way out of its reach: away from it, round its tail, or over it (<paramref name="canClimb"/>: speed to spare). Never
        /// down. The turn from the present course counts as part of the way.
        /// </summary>
        public static Vec3 EscapeDir(in TurretGun gun, Vec3 turret, Vec3 fwd, Vec3 up, Vec3 self, Vec3 vel, bool canClimb)
        {
            Vec3 to = self - turret;
            Vec3 course = vel.Flat.Length > 1f ? vel.Flat.Normalized : fwd.Flat.Normalized;
            float flat = to.Flat.Length;
            Vec3 away = flat > 1f ? to.Flat.Normalized : course;
            Vec3 best = away;
            float cost = Math.Max(0f, gun.Range - to.Length) + Turn(course, away);

            Angles(to, fwd, up, out float azimuth, out float elevation);
            if (gun.TraverseDeg < 180f)
            {
                // The side that leads to his tail: the tangent that points away from his nose.
                var side = new Vec3(away.Z, 0f, -away.X);
                if (Vec3.Dot(side, fwd.Flat) > 0f)
                {
                    side = -side;
                }
                float arc = Math.Max(0f, gun.TraverseDeg + MarginDeg - Math.Abs(azimuth)) * Rad * flat + Turn(course, side);
                if (arc < cost)
                {
                    cost = arc;
                    best = side;
                }
            }
            float top = (gun.MaxElevationDeg + MarginDeg) * Rad;
            float slope = top < 1.4f ? (float)Math.Tan(top) : float.MaxValue;
            if (canClimb && slope < 0.8f * ClimbSin / ClimbCos)
            {
                float height = flat * (float)Math.Tan(Math.Max(-80f, Math.Min(80f, elevation)) * Rad);
                float climb = Math.Max(0f, slope * flat - height) / (ClimbSin - ClimbCos * slope) + Turn(course, away);
                if (climb < cost)
                {
                    best = away * ClimbCos + Vec3.Up * ClimbSin;
                }
            }
            return best;
        }

        /// <summary>
        /// Reach of the turret for the risk map at <paramref name="refAlt"/> over the ground (the helicopter flies low). 0 in the bands above it.
        /// </summary>
        public static float BandRange(float range, float refAlt) =>
            range > refAlt ? (float)Math.Sqrt(range * range - refAlt * refAlt) : 0f;

        private static float Turn(Vec3 course, Vec3 dir) => Vec3.Angle(course, dir) * TurnMetersPerDeg;

        private static void Angles(Vec3 to, Vec3 fwd, Vec3 up, out float azimuth, out float elevation)
        {
            Vec3 right = Vec3.Cross(up, fwd);
            float x = Vec3.Dot(to, right), y = Vec3.Dot(to, up), z = Vec3.Dot(to, fwd);
            azimuth = (float)Math.Atan2(x, z) / Rad;
            elevation = (float)Math.Atan2(y, Math.Sqrt(x * x + z * z)) / Rad;
        }
    }
}

using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>Air-combat geometry on <see cref="Vec3"/> (x east, y up, z north). Angles in degrees, distances in metres.</summary>
    public static class Geometry
    {
        public const float G = 9.81f;

        /// <summary>Antenna train angle: how far off <paramref name="forward"/> the point is (0 = on the nose).</summary>
        public static float OffNose(Vec3 from, Vec3 forward, Vec3 point) => Vec3.Angle(forward, point - from);

        /// <summary>His nose on us: the angle between his forward vector and the line from him to us (0 = pointing straight at us).</summary>
        public static float HisNoseOnUs(Vec3 him, Vec3 hisForward, Vec3 us) => Vec3.Angle(hisForward, us - him);

        /// <summary>We are behind his 3/9 line.</summary>
        public static bool BehindHis39(Vec3 us, Vec3 him, Vec3 hisForward) => Vec3.Dot(hisForward, us - him) < 0f;

        /// <summary>
        /// AutoAim (IL 0.34.6) raises its aim point by <c>2000 · clamp01(speed / corner − 1)</c> m when the destination is closer than 2 km, more
        /// than 60° off the nose and less than 1 km below us. The distance is used nowhere else, so a point moved out along the same line
        /// to <see cref="EnergyClimbClear"/> keeps the turn and drops only that climb (0.15.7: two bots in a guns fight climbed 4 → 7.4 km).
        /// </summary>
        public static Vec3 OutsideEnergyClimb(Vec3 self, Vec3 point)
        {
            Vec3 d = point - self;
            float len = d.Length;
            if (len >= EnergyClimbClear || len < 1f)
            {
                return point;
            }
            return self + d * (EnergyClimbClear / len);
        }

        public const float EnergyClimbClear = 2100f;

        /// <summary>Closure rate (positive = range decreasing), m/s.</summary>
        public static float Closure(Vec3 own, Vec3 ownVel, Vec3 tgt, Vec3 tgtVel)
        {
            Vec3 los = (tgt - own).Normalized;
            return Vec3.Dot(los, ownVel - tgtVel);
        }

        /// <summary>Turn radius at speed <paramref name="speed"/> and load factor <paramref name="g"/>.</summary>
        public static float TurnRadius(float speed, float g)
        {
            float n = Math.Max(1.05f, g);
            return speed * speed / (G * (float)Math.Sqrt(n * n - 1f));
        }

        /// <summary>Turn rate, deg/s.</summary>
        public static float TurnRate(float speed, float g)
        {
            float n = Math.Max(1.05f, g);
            return (float)(G * Math.Sqrt(n * n - 1f) / Math.Max(speed, 30f) * 180.0 / Math.PI);
        }

        /// <summary>
        /// A point <paramref name="distance"/> away along the target bearing turned by <paramref name="offsetDeg"/> (positive = right of the
        /// bearing, clockwise from above), at altitude <paramref name="altitude"/>. Pursuit = 0°, crank ≈ radar gimbal, notch = 90°, pump = 180°.
        /// </summary>
        public static Vec3 OffsetPoint(Vec3 own, Vec3 target, float offsetDeg, float distance, float altitude)
        {
            Vec3 bearing = (target - own).Flat.Normalized;
            if (bearing.SqrLength < 0.5f)
            {
                bearing = new Vec3(0f, 0f, 1f);
            }
            Vec3 dir = Vec3.RotateY(bearing, offsetDeg);
            Vec3 p = own + dir * distance;
            p.Y = altitude;
            return p;
        }

        /// <summary>
        /// Side (+1 right / −1 left of the bearing to <paramref name="target"/>) that is the shorter turn from our current horizontal velocity.
        /// </summary>
        public static float ShorterSide(Vec3 own, Vec3 ownVel, Vec3 target)
        {
            Vec3 bearing = (target - own).Flat;
            Vec3 right = Vec3.RotateY(bearing, 90f);
            return Vec3.Dot(right, ownVel.Flat) >= 0f ? 1f : -1f;
        }

        /// <summary>Horizontal perpendicular to the line of sight to <paramref name="threat"/>, on the side of our velocity (shorter turn).</summary>
        public static Vec3 BeamDirection(Vec3 own, Vec3 ownVel, Vec3 threat)
        {
            Vec3 line = (threat - own).Flat.Normalized;
            if (line.SqrLength < 0.5f)
            {
                line = ownVel.Flat.Normalized;
            }
            Vec3 beam = Vec3.Cross(Vec3.Up, line).Normalized;
            return Vec3.Dot(beam, ownVel.Flat) >= 0f ? beam : -beam;
        }

        /// <summary>
        /// Horizontal unit direction for a 3D Doppler notch against <paramref name="radarPos"/> on the latched <paramref name="beamSide"/>
        /// (+1 right / -1 left of the bearing to the radar). Compensates for vertical velocity <paramref name="ownVelY"/> so the 3D radial
        /// speed <c>|Dot((own - radarPos).Normalized, vel3D)|</c> stays inside the notch even while descending into clutter, then applies
        /// skill <paramref name="errorDeg"/>.
        /// </summary>
        public static Vec3 NotchDirection(Vec3 own, Vec3 radarPos, float beamSide, float ownVelY, float ownSpeed, float errorDeg)
        {
            Vec3 fromRadar = own - radarPos;
            float dist = fromRadar.Length;
            Vec3 toRadarFlat = (-fromRadar).Flat.Normalized;
            if (toRadarFlat.SqrLength < 0.5f)
            {
                toRadarFlat = new Vec3(0f, 0f, 1f);
            }
            float side = beamSide < 0f ? -1f : 1f;
            Vec3 beam = Vec3.RotateY(toRadarFlat, side * 90f);

            // Cancel vertical velocity projection onto 3D LOS:
            // Dot(los3D, vel3D) = Dot(losH, velH) + losY * ownVelY = 0
            // Note: fromRadarFlat = -toRadarFlat, and turning toward toRadarFlat by angle alpha gives
            // Dot(fromRadarFlat, dir) = -sin(alpha), so:
            //   -sin(alpha) * losH * vH + losY * ownVelY = 0  =>  sin(alpha) = (losY * ownVelY) / (losH * vH)
            float compDeg = 0f;
            if (dist > 10f && Math.Abs(ownVelY) > 1f)
            {
                float losY = fromRadar.Y / dist;
                float losH = fromRadar.Flat.Length / dist;
                float vH = (float)Math.Sqrt(Math.Max(0f, ownSpeed * ownSpeed - ownVelY * ownVelY));
                if (losH > 0.25f && vH > 60f)
                {
                    float sinAlpha = (losY * ownVelY) / (losH * vH);
                    if (sinAlpha > 0.35f) sinAlpha = 0.35f;
                    else if (sinAlpha < -0.35f) sinAlpha = -0.35f;
                    float alphaDeg = (float)(Math.Asin(sinAlpha) * (180.0 / Math.PI));
                    // Rotating beam toward toRadarFlat is -side * alphaDeg.
                    compDeg = -side * alphaDeg;
                }
            }
            return Vec3.RotateY(beam, compDeg + errorDeg).Flat.Normalized;
        }

        /// <summary>
        /// Terminal orthogonal snap direction to defeat <c>GetLeadVectorWithAccel</c>:
        /// pulls perpendicular to BOTH our current velocity and the missile's flight path (out-of-plane jink),
        /// falling back to a 90° horizontal break on <paramref name="beamSide"/> when head-on/tail-on.
        /// Never pulls downward below 900 m AGL; above 900 m reverses vertical acceleration (pulls up if diving steeply, dives if level/climbing).
        /// </summary>
        public static Vec3 LastDitchDirection(Vec3 ownPos, Vec3 ownVel, Vec3 missilePos, Vec3 missileVel, float radarAlt, float beamSide)
        {
            Vec3 mv = missileVel.SqrLength >= 1f ? missileVel.Normalized : (ownPos - missilePos).Normalized;
            if (mv.SqrLength < 0.5f)
            {
                mv = new Vec3(0f, 0f, 1f);
            }
            Vec3 v = ownVel.SqrLength >= 1f ? ownVel.Normalized : new Vec3(0f, 0f, 1f);

            // Out-of-plane normal: maximally orthogonal to both ownVel and missileVel (|ortho| ≈ 1 when beaming).
            Vec3 ortho = Vec3.Cross(v, mv);
            if (ortho.Length >= 0.35f)
            {
                ortho = ortho.Normalized;
                bool wantUp = radarAlt < 900f || ownVel.Y < -25f;
                if (wantUp && ortho.Y < 0f)
                {
                    ortho = -ortho;
                }
                else if (!wantUp && ortho.Y > 0f)
                {
                    ortho = -ortho;
                }
                return ortho;
            }

            // Head-on or tail-on (v nearly parallel to mv): hard horizontal 90° break on beamSide.
            Vec3 flatMv = mv.Flat.Normalized;
            if (flatMv.SqrLength < 0.5f)
            {
                flatMv = new Vec3(0f, 0f, 1f);
            }
            float side = beamSide < 0f ? -1f : 1f;
            Vec3 horiz = Vec3.RotateY(flatMv, side * 90f).Normalized;
            if (radarAlt < 500f)
            {
                horiz = new Vec3(horiz.X, 0.15f, horiz.Z).Normalized;
            }
            return horiz;
        }

        /// <summary>First-order lead: where the target will be when something at <paramref name="speed"/> gets there (≤ <paramref name="maxSeconds"/>).</summary>
        public static Vec3 Lead(Vec3 own, Vec3 tgt, Vec3 tgtVel, float speed, float maxSeconds)
        {
            float t = Vec3.Distance(own, tgt) / Math.Max(speed, 50f);
            if (t > maxSeconds)
            {
                t = maxSeconds;
            }
            return tgt + tgtVel * t;
        }

        /// <summary>
        /// Time for a nose to come onto a point: angle off the nose / turn rate at <paramref name="speed"/> and <paramref name="g"/>, s
        /// (FreeFalcon gun-defence trigger compares his and ours).
        /// </summary>
        public static float TimeToPoint(float angleOffNose, float speed, float g) => angleOffNose / Math.Max(1f, TurnRate(speed, g));

        /// <summary>Time to impact at the given closure, s (∞ when opening).</summary>
        public static float TimeToGo(float range, float closure) => closure > 1f ? range / closure : float.PositiveInfinity;
    }
}

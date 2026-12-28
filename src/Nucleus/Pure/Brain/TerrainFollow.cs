using System;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Brain
{
    /// <summary>Where the aircraft is and how it moves, for <see cref="TerrainFollow"/>. Global metres and m/s.</summary>
    public struct TerrainFollowInput
    {
        public double X;
        public double Z;
        public float Y;
        public float RadarAlt;
        public float VelX;
        public float VelY;
        public float VelZ;
        /// <summary>Horizontal direction the autopilot turns to (any length; zero = along the velocity).</summary>
        public float DirX;
        public float DirZ;
        /// <summary>Height above the ground to hold, m.</summary>
        public float Hold;
        public float CornerSpeed;
        /// <summary>LT2: load taken off the wings over a crest, G; 0 = <see cref="TerrainFollow.PushG"/>.</summary>
        public float Push;
        /// <summary>LT3: the track turns by this, deg (right = positive), at <see cref="TurnRateDeg"/> per second, then goes straight. A rate of 0:
        /// not known, the ground straight ahead and that towards <see cref="DirX"/> are both cleared.</summary>
        public float TurnDeg;
        public float TurnRateDeg;
    }

    /// <summary>
    /// Terrain following on the DEM. Replaces vanilla <c>Autopilot.TerrainWaypoint</c>, which looks at one point 6 s ahead and adds
    /// 120 / 390 / 870 m when a fold of the ground hides it. Here the ground of the next seconds gives the lowest path that clears all of
    /// it by the hold height and goes over each crest with a gentle push; the result is the flight-path angle onto that path.
    /// </summary>
    public static class TerrainFollow
    {
        /// <summary>Holds above this are climbs, not terrain following.</summary>
        public const float MaxHold = 300f;
        public const float MinHold = 25f;
        private const float LookSeconds = 12f;
        private const float StepMeters = 100f;
        private const int MaxSamples = 48;
        /// <summary>Half width of the strip of ground looked at, m.</summary>
        private const float Swath = 40f;
        /// <summary>LT3: growth of that half width along a turn, m per m.</summary>
        private const float ArcSpread = 0.05f;
        /// <summary>Share of 1 g taken off the wings when going over a crest.</summary>
        public const float PushG = 1f;
        private const float MinClimbDeg = 8f;
        private const float MaxClimbDeg = 25f;
        /// <summary>Added to the climb of an aircraft faster than its corner speed; all of it from <see cref="FastFactor"/> on.</summary>
        private const float FastClimbDeg = 10f;
        private const float FastFactor = 1.3f;
        private const float MaxDescentDeg = 25f;
        /// <summary>Over this distance the error of the DEM under the aircraft fades out, m.</summary>
        private const float OffsetFade = 600f;
        private const float DegToRad = (float)Math.PI / 180f;

        [ThreadStatic] private static float[] _ground;

        /// <summary>Whether terrain at this hold is followed on the DEM; <paramref name="landingSpeed"/> keeps takeoffs and landings out.</summary>
        public static bool Applies(float hold, float radarAlt, float speed, float landingSpeed)
        {
            return hold > 0f && hold <= MaxHold && radarAlt > 20f && radarAlt < 3000f && speed > Math.Max(70f, landingSpeed * 1.2f);
        }

        /// <summary>Steepest climb worth asking for at this speed, deg.</summary>
        public static float ClimbLimitDeg(float speed, float corner)
        {
            float k = corner > 10f ? (speed / corner - 0.5f) / 0.5f : 1f;
            float fast = corner > 10f ? (speed / corner - 1f) / (FastFactor - 1f) : 0f;
            return MinClimbDeg + (MaxClimbDeg - MinClimbDeg) * Math.Max(0f, Math.Min(1f, k)) + FastClimbDeg * Math.Max(0f, Math.Min(1f, fast));
        }

        /// <summary>Flight-path angle to fly now, deg (positive = climb).</summary>
        public static float PathAngleDeg(TerrainGrid terrain, in TerrainFollowInput p)
        {
            float speed = (float)Math.Sqrt(p.VelX * p.VelX + p.VelZ * p.VelZ);
            float limit = ClimbLimitDeg(speed, p.CornerSpeed);
            if (terrain == null || speed < 1f)
            {
                return 0f;
            }
            float vx = p.VelX / speed;
            float vz = p.VelZ / speed;
            bool arc = p.TurnRateDeg > 0.1f && Math.Abs(p.TurnDeg) > 1f;
            float tan = AlongTan(terrain, in p, vx, vz, speed, limit, arc);
            float len = (float)Math.Sqrt(p.DirX * p.DirX + p.DirZ * p.DirZ);
            if (len > 1e-3f && !arc)
            {
                float dx = p.DirX / len;
                float dz = p.DirZ / len;
                if (dx * vx + dz * vz < 0.999f)
                {
                    tan = Math.Max(tan, AlongTan(terrain, in p, dx, dz, speed, limit, false)); // in a turn: clear both ways
                }
            }
            float deg = (float)Math.Atan(tan) / DegToRad;
            return Math.Max(-MaxDescentDeg, Math.Min(limit, deg));
        }

        private static float AlongTan(TerrainGrid terrain, in TerrainFollowInput p, float dx, float dz, float speed, float limitDeg, bool arc)
        {
            float[] ground = _ground ?? (_ground = new float[MaxSamples + 1]);
            int n = Math.Max(4, Math.Min(MaxSamples, (int)Math.Ceiling(speed * LookSeconds / StepMeters)));
            float offset = DemOffset(terrain, p.X, p.Z, p.Y, p.RadarAlt);
            double x = p.X;
            double z = p.Z;
            float left = arc ? Math.Abs(p.TurnDeg) * DegToRad : 0f;
            float bend = arc ? Math.Sign(p.TurnDeg) * p.TurnRateDeg * DegToRad * StepMeters / speed : 0f;
            for (int i = 0; i <= n; i++)
            {
                float d = i * StepMeters;
                // The real turn is a little wider or tighter than the one foreseen.
                ground[i] = SwathHeight(terrain, x, z, dx, dz, arc ? Swath + ArcSpread * d : Swath) + offset * Math.Max(0f, 1f - d / OffsetFade);
                if (left > 0f)
                {
                    float a = Math.Min(left, Math.Abs(bend)) * Math.Sign(bend);
                    left -= Math.Abs(a);
                    float cos = (float)Math.Cos(a);
                    float sin = (float)Math.Sin(a);
                    float nx = dx * cos + dz * sin;
                    dz = dz * cos - dx * sin;
                    dx = nx;
                }
                x += dx * StepMeters;
                z += dz * StepMeters;
            }
            float pushRadius = speed * speed / ((p.Push > 0f ? p.Push : PushG) * 9.81f);
            float maxSlope = (float)Math.Tan(limitDeg * DegToRad);
            float hold = Math.Max(MinHold, p.Hold);
            float best = float.NegativeInfinity;
            // The path is reached 1.5-4.5 s ahead: closer is a stick jerk, farther cuts through the valleys.
            for (int k = 0; k < 7; k++)
            {
                float d = speed * (1.5f + 0.5f * k);
                float path = float.NegativeInfinity;
                for (int i = 0; i <= n; i++)
                {
                    path = Math.Max(path, ground[i] - CrestDrop(Math.Abs(i * StepMeters - d), pushRadius, maxSlope));
                }
                best = Math.Max(best, (path + hold - p.Y) / d);
            }
            return best;
        }

        /// <summary>How far below a crest the path may be at distance <paramref name="s"/> from it: an arc flown at the push limit, then straight.</summary>
        private static float CrestDrop(float s, float radius, float maxSlope)
        {
            float bend = radius * maxSlope;
            return s <= bend ? s * s / (2f * radius) : bend * maxSlope * 0.5f + (s - bend) * maxSlope;
        }

        private static float SwathHeight(TerrainGrid terrain, double x, double z, float dx, float dz, float width)
        {
            float h = terrain.SampleHeight(x, z);
            h = Math.Max(h, terrain.SampleHeight(x - dz * width, z + dx * width));
            return Math.Max(h, terrain.SampleHeight(x + dz * width, z - dx * width));
        }

        /// <summary>Real ground under the aircraft minus the DEM's; a building or a bridge under it does not count in full.</summary>
        private static float DemOffset(TerrainGrid terrain, double x, double z, float y, float radarAlt)
        {
            float off = y - radarAlt - terrain.SampleHeight(x, z);
            return Math.Max(-10f, Math.Min(40f, off));
        }

        /// <summary>
        /// Smallest height above the ground in a recovery started now: straight on for <paramref name="react"/> s, then a pull at
        /// <paramref name="g"/> into a climb. This is what <see cref="GroundAvoid"/> checks while terrain is followed: near the ground a
        /// limit on the sink rate alone would forbid every descent into a valley.
        /// </summary>
        public static float RecoveryClearance(TerrainGrid terrain, in TerrainFollowInput p, float react, float g)
        {
            float flat = (float)Math.Sqrt(p.VelX * p.VelX + p.VelZ * p.VelZ);
            float speed = (float)Math.Sqrt(flat * flat + p.VelY * p.VelY);
            if (terrain == null || speed < 10f || flat < 1f)
            {
                return p.RadarAlt;
            }
            const float dt = 0.2f;
            float dx = p.VelX / flat;
            float dz = p.VelZ / flat;
            float offset = DemOffset(terrain, p.X, p.Z, p.Y, p.RadarAlt);
            float gamma = (float)Math.Atan2(p.VelY, flat);
            float top = MaxClimbDeg * DegToRad;
            float rate = Math.Max(1f, g - 1f) * 9.81f / speed;
            float d = 0f;
            float y = p.Y;
            float min = p.RadarAlt;
            for (float t = dt; t <= 6f; t += dt)
            {
                float before = gamma;
                if (t > react)
                {
                    gamma = Math.Max(gamma, Math.Min(top, gamma + rate * Math.Min(dt, t - react)));
                }
                float mid = 0.5f * (before + gamma);
                d += speed * (float)Math.Cos(mid) * dt;
                y += speed * (float)Math.Sin(mid) * dt;
                float h = terrain.SampleHeight(p.X + dx * d, p.Z + dz * d) + offset * Math.Max(0f, 1f - d / OffsetFade);
                min = Math.Min(min, y - h);
            }
            return min;
        }
    }
}

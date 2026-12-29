using System;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// V50: room to go down near the ground, read from the terrain map ahead instead of the height under the aircraft. Over a crest the ground falls
    /// away: the player of 192316 rolled over and pulled down after it, the bot saw 160 m under itself, pushed level and stood 350 m above him.
    /// </summary>
    public static class LowRoom
    {
        /// <summary>Lowest clearance of a pull-out the ground override accepts, m.</summary>
        public const float Clear = 25f;

        /// <summary>Lowest flight of a chase over the map, m (the user's 45 m of LT4).</summary>
        public const float Floor = 45f;

        /// <summary>Steepest descent and climb asked for, sine.</summary>
        public const float MaxSink = 0.6f;
        private const float MaxClimb = 0.65f;

        /// <summary>Reaction before the pull-out of <see cref="Sink"/>, s.</summary>
        private const float React = 0.6f;
        /// <summary>Share of the G limit the planned pull-out has; the override itself counts on less.</summary>
        private const float PullShare = 0.7f;
        private const float Dt = 0.15f;
        private const float Look = 5f;
        /// <summary>Half width of the strip looked at, m.</summary>
        private const float Swath = 30f;
        private const float OffsetFade = 600f;

        /// <summary>
        /// Lowest height over the map if the descent goes on (and steepens by <paramref name="accelY"/>) for <paramref name="react"/> s and is then
        /// pulled out at <paramref name="g"/>. <paramref name="dir"/> = horizontal direction, any length.
        /// </summary>
        public static float Clearance(TerrainGrid grid, Vec3 pos, float radarAlt, Vec3 dir, float speed, float sinPath, float accelY, float react, float g)
        {
            float len = dir.Flat.Length;
            if (grid == null || len < 1e-3f || speed < 10f)
            {
                return radarAlt;
            }
            float dx = dir.X / len, dz = dir.Z / len;
            float offset = Clamp(pos.Y - radarAlt - grid.SampleHeight(pos.X, pos.Z), -10f, 40f);
            float path = (float)Math.Asin(Clamp(sinPath, -0.98f, 0.98f));
            float rate = Math.Max(1f, g - 1f) * 9.81f / speed;
            float top = 0.7f, y = pos.Y, d = 0f, min = radarAlt;
            for (float t = 0f; t < Look; t += Dt)
            {
                path = t < react ? Math.Max(-1.4f, path + Math.Min(0f, accelY) / speed * Dt) : Math.Max(path, Math.Min(top, path + rate * Dt));
                d += speed * (float)Math.Cos(path) * Dt;
                y += speed * (float)Math.Sin(path) * Dt;
                double x = pos.X + dx * d, z = pos.Z + dz * d;
                float h = grid.SampleHeight(x, z);
                h = Math.Max(h, Math.Max(grid.SampleHeight(x - dz * Swath, z + dx * Swath), grid.SampleHeight(x + dz * Swath, z - dx * Swath)));
                min = Math.Min(min, y - h - offset * Math.Max(0f, 1f - d / OffsetFade));
                if (path >= top)
                {
                    break;
                }
            }
            return min;
        }

        /// <summary>Sine of the steepest descent (negative = the climb a ridge asks for) whose pull-out keeps <paramref name="floor"/> m, straight on and
        /// towards <paramref name="to"/>.</summary>
        public static float Sink(TerrainGrid grid, Vec3 pos, float radarAlt, Vec3 vel, Vec3 to, float gLimit, float floor)
        {
            float speed = vel.Length;
            float g = Math.Max(GroundAvoid.EffectiveG(gLimit), PullShare * gLimit);
            bool turn = to.Flat.Length > 1f && Vec3.Angle(to.Flat, vel.Flat) is float a && a > 3f && a < 70f;
            float lo = -MaxClimb, hi = MaxSink;
            for (int i = 0; i < 7; i++)
            {
                float mid = 0.5f * (lo + hi);
                bool clear = Holds(grid, pos, radarAlt, vel, speed, mid, g, floor) && (!turn || Holds(grid, pos, radarAlt, to, speed, mid, g, floor));
                if (clear)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }
            return lo;
        }

        private static bool Holds(TerrainGrid grid, Vec3 pos, float radarAlt, Vec3 dir, float speed, float sink, float g, float floor)
        {
            // Below the floor already: only the way ahead counts.
            float under = Math.Max(0f, floor - radarAlt);
            float c = Clearance(grid, pos, radarAlt + under, dir, speed, -sink, 0f, React, g);
            return sink > 0f && under > 0f ? false : c >= Math.Min(floor, floor - under * 0.7f);
        }

        /// <summary>Seconds from a bank to the pull-out, for the ground override.</summary>
        public static float CheckReact(float bankDeg) => bankDeg / GroundAvoid.MapRollRateDeg + 0.3f;

        /// <summary>Largest bank of a turn downwards: past the vertical by what the descent has to spare, inverted with a lot of it.</summary>
        public static float DownBankDeg(float sinkRoom, float speed, float velY)
        {
            float spare = sinkRoom + velY / Math.Max(speed, 10f);
            float bank = BfmStick.UprightBankDeg + (GroundAvoid.MaxDownBankDeg - BfmStick.UprightBankDeg) * Clamp(spare / 0.12f, 0f, 1f);
            return bank + (BfmStick.OverBankDeg - GroundAvoid.MaxDownBankDeg) * Clamp((spare - 0.12f) / 0.1f, 0f, 1f);
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}

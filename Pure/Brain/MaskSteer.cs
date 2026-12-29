using System;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Brain
{
    /// <summary>A known radar the aircraft hides from.</summary>
    public struct MaskEye
    {
        public double X;
        public float Y;
        public double Z;
        public float Range;
    }

    /// <summary>
    /// Terrain-masking steering inside a leg: the A* route says which way, this picks the valley. Headings up to 35 deg off the goal are
    /// scored over the next 6 km by the height of the ground, by how much of the way the known radars see, and by the detour.
    /// </summary>
    public static class MaskSteer
    {
        /// <summary>Offsets from the bearing to the goal, deg (positive = right); the straight way first.</summary>
        public static readonly float[] Offsets = { 0f, -12f, 12f, -24f, 24f, -35f, 35f };
        public const int MaxEyes = 3;
        public const float LookMeters = 6000f;
        /// <summary>Closer to the goal than this the aircraft flies straight to it.</summary>
        public const float MinGoalMeters = 9000f;

        private const float StepMeters = 500f;
        private const float RiseWeight = 0.4f; // per 100 m of ground above the lowest candidate
        private const float SeenWeight = 1f; // the whole way seen by one radar
        private const float DetourWeight = 1.5f;
        private const float HoldBonus = 0.12f;
        /// <summary>A detour must beat the straight way by this much.</summary>
        private const float MinGain = 0.15f;
        /// <summary>Another heading on the same side as the last choice keeps part of its bonus, so equal ways left and right do not alternate.</summary>
        private const float SideBonus = 0.08f;

        [ThreadStatic] private static float[] _ground;

        /// <summary>Mean of the ground's average and highest height on the way, m.</summary>
        public static float GroundCost(TerrainGrid terrain, double x, double z, float dx, float dz)
        {
            float sum = 0f;
            float max = 0f;
            int n = 0;
            for (float d = StepMeters; d <= LookMeters; d += StepMeters)
            {
                float h = terrain.SampleHeight(x + dx * d, z + dz * d);
                sum += h;
                max = Math.Max(max, h);
                n++;
            }
            return 0.5f * (sum / n + max);
        }

        /// <summary>Radars that see the aircraft, averaged over the way (0 = hidden all the way, 2 = two of them see all of it).</summary>
        public static float SeenShare(TerrainGrid terrain, double x, double z, float dx, float dz, float hold, MaskEye[] eyes, int count)
        {
            int seen = 0;
            int n = 0;
            for (float d = 2f * StepMeters; d <= LookMeters; d += 2f * StepMeters)
            {
                n++;
                double px = x + dx * d;
                double pz = z + dz * d;
                float py = terrain.SampleHeight(px, pz) + hold;
                for (int i = 0; i < count; i++)
                {
                    double ex = px - eyes[i].X;
                    double ez = pz - eyes[i].Z;
                    if (ex * ex + ez * ez <= (double)eyes[i].Range * eyes[i].Range
                        && terrain.HasLineOfSight(eyes[i].X, eyes[i].Y, eyes[i].Z, px, py, pz))
                    {
                        seen++;
                    }
                }
            }
            return (float)seen / n;
        }

        /// <summary>
        /// Index in <see cref="Offsets"/> of the heading to fly. (<paramref name="gx"/>, <paramref name="gz"/>) = unit direction to the goal,
        /// <paramref name="current"/> = the last choice, <paramref name="risk"/> = the risk map's value on each heading: one above the
        /// straight way is not taken.
        /// </summary>
        public static int Choose(TerrainGrid terrain, double x, double z, float gx, float gz, float hold, MaskEye[] eyes, int eyeCount,
            float[] risk, int current)
        {
            float[] ground = _ground ?? (_ground = new float[Offsets.Length]);
            float lowest = float.MaxValue;
            for (int i = 0; i < Offsets.Length; i++)
            {
                Rotate(gx, gz, Offsets[i], out float dx, out float dz);
                ground[i] = GroundCost(terrain, x, z, dx, dz);
                lowest = Math.Min(lowest, ground[i]);
            }
            int best = 0;
            float straight = 0f;
            float bestCost = float.MaxValue;
            for (int i = 0; i < Offsets.Length; i++)
            {
                if (i > 0 && risk != null && risk[i] > risk[0] + 0.02f)
                {
                    continue;
                }
                Rotate(gx, gz, Offsets[i], out float dx, out float dz);
                float cost = RiseWeight * (ground[i] - lowest) / 100f
                    + DetourWeight * (1f - (float)Math.Cos(Offsets[i] * Math.PI / 180.0))
                    + SeenWeight * SeenShare(terrain, x, z, dx, dz, hold, eyes, eyeCount)
                    - (i == current ? HoldBonus : Offsets[i] * Offsets[current] > 0f ? SideBonus : 0f);
                if (i == 0)
                {
                    straight = cost;
                }
                if (cost < bestCost - 1e-4f)
                {
                    bestCost = cost;
                    best = i;
                }
            }
            return best != current && straight - bestCost < MinGain ? 0 : best;
        }

        /// <summary>Turns a horizontal direction by <paramref name="deg"/> to the right (x east, z north).</summary>
        public static void Rotate(float x, float z, float deg, out float rx, out float rz)
        {
            double a = deg * Math.PI / 180.0;
            float cos = (float)Math.Cos(a);
            float sin = (float)Math.Sin(a);
            rx = x * cos + z * sin;
            rz = z * cos - x * sin;
        }
    }
}

using System;

namespace Nucleus.Pure.Logistics
{
    /// <summary>Ground height at a global position, m; NaN = water or no ground.</summary>
    public delegate float GroundHeight(double x, double z);

    /// <summary>A strip away from any airbase where a C-75 lands with rockets: its start, direction and length.</summary>
    public struct StolSite
    {
        public double X;
        public double Z;
        public float Y;
        /// <summary>Degrees, the direction of landing and take-off.</summary>
        public float Heading;
        public float Length;
        /// <summary>A level top that falls away behind its end; the rockets burn before its edge.</summary>
        public bool Hilltop;
    }

    /// <summary>
    /// Which ground a C-75 can use with rockets. A field is level for the whole take-off run. A hilltop is level or slightly rising, has no kink
    /// (it breaks the legs) and falls away steeply behind its end, where the aircraft gains the rest of its speed. Limits from the runs of
    /// <c>NUC_StolField</c>, <c>NUC_StolHill</c> and <c>NUC_StolCycle</c>.
    /// </summary>
    public static class StolSites
    {
        public const float FieldMeters = 500f;
        /// <summary>Lift-off came 560 to 730 m behind the start of the field.</summary>
        public const float FieldRunMeters = 760f;
        public const float HilltopMeters = StolProfile.HilltopMeters;
        /// <summary>The stages of <see cref="Check"/>, cheapest first; one per frame.</summary>
        public const int Stages = 4;

        private const float Step = 10f;
        /// <summary>A hilltop with a bend of 0.7 m broke the wheels on every landing, those up to 0.4 m on none (<c>NUC_StolCycle</c>).</summary>
        private const float MaxKink = 0.5f;
        private const float MaxSideKink = 0.9f;
        private const float ClearFar = 3000f;
        private const float FinalFar = 8500f;

        /// <summary>
        /// A first look on the coarse terrain grid (cells of 100 m), which cannot show kinks, walls or trees: is it worth the exact check?
        /// </summary>
        public static bool Promising(GroundHeight ground, in StolSite s)
        {
            Direction(s.Heading, out double dx, out double dz);
            float level = s.Hilltop ? s.Length : FieldRunMeters;
            float start = ground(s.X, s.Z);
            float end = ground(s.X + dx * level, s.Z + dz * level);
            if (!(start > 2f) || !(end > 2f))
            {
                return false;
            }
            float slope = (end - start) / level;
            if (slope < (s.Hilltop ? -0.04f : -0.02f) || slope > 0.05f)
            {
                return false;
            }
            for (float a = 100f; a < level; a += 100f)
            {
                float h = ground(s.X + dx * a, s.Z + dz * a);
                if (!(Math.Abs(h - start - slope * a) < (s.Hilltop ? 4f : 5f)))
                {
                    return false;
                }
            }
            if (s.Hilltop && !(ground(s.X + dx * (level + 150f), s.Z + dz * (level + 150f)) < end - 12f
                && ground(s.X + dx * (level + 400f), s.Z + dz * (level + 400f)) < end - 15f))
            {
                return false;
            }
            for (float a = 300f; a <= ClearFar; a += 150f)
            {
                if (ground(s.X - dx * a, s.Z - dz * a) > start + 0.05f * a - 3f
                    || ground(s.X + dx * (level + a), s.Z + dz * (level + a)) > end + 0.05f * a)
                {
                    return false;
                }
            }
            // The long final comes from 9 km out, wide enough for the turn onto it.
            for (float a = 3500f; a <= FinalFar; a += 500f)
            {
                for (int row = -1; row <= 1; row++)
                {
                    if (ground(s.X - dx * a + dz * row * 400f, s.Z - dz * a - dx * row * 400f) > start + 0.05f * a - 60f)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>How rough a hilltop is that passed, the lowest first: bumps break the wheels, a steep end helps the take-off.</summary>
        public static float Roughness(GroundHeight ground, in StolSite s)
        {
            Direction(s.Heading, out double dx, out double dz);
            float end = ground(s.X + dx * s.Length, s.Z + dz * s.Length);
            float bend = Kink(ground, in s, dx, dz, s.Length, 0f) + 0.3f * (Kink(ground, in s, dx, dz, s.Length, 6f) + Kink(ground, in s, dx, dz, s.Length, -6f));
            float fall = end - ground(s.X + dx * (s.Length + 300f), s.Z + dz * (s.Length + 300f));
            return bend * 10f - Math.Min(float.IsNaN(fall) ? 30f : fall, 30f) * 0.1f;
        }

        /// <summary>One stage of the exact check. Null = passed, otherwise why the ground is no good.</summary>
        public static string Check(GroundHeight ground, in StolSite s, int stage)
        {
            float level = s.Hilltop ? s.Length : FieldRunMeters;
            Direction(s.Heading, out double dx, out double dz);
            float start = ground(s.X, s.Z);
            float end = ground(s.X + dx * level, s.Z + dz * level);
            if (float.IsNaN(start) || float.IsNaN(end))
            {
                return "no_ground";
            }
            float slope = (end - start) / level;
            switch (stage)
            {
                case 0:
                    return Line(ground, in s, dx, dz, level, start, slope);
                case 1:
                    return Sides(ground, in s, dx, dz, level, start, slope);
                case 2:
                    return Approach(ground, in s, dx, dz, start);
                default:
                    return Departure(ground, in s, dx, dz, level, end);
            }
        }

        private static string Line(GroundHeight ground, in StolSite s, double dx, double dz, float level, float start, float slope)
        {
            if (slope < -0.015f || slope > 0.035f) // downhill it floats past the touchdown point
            {
                return "slope";
            }
            float before = float.NaN;
            float last = float.NaN;
            for (float a = 0f; a <= level; a += Step)
            {
                float h = ground(s.X + dx * a, s.Z + dz * a);
                // A long wave does no harm on the run; where it touches down the ground has to be where the glide path ends.
                float maxOff = s.Hilltop ? 2f : a <= 200f ? 1.8f : 4f;
                if (!(Math.Abs(h - start - slope * a) <= maxOff))
                {
                    return "uneven";
                }
                if (!s.Hilltop && a <= 300f && h < start - 0.015f * a - 0.5f)
                {
                    return "slope";
                }
                if (Math.Abs(before - 2f * last + h) > MaxKink)
                {
                    return "kink";
                }
                before = last;
                last = h;
            }
            return Kink(ground, in s, dx, dz, level, 6f) > MaxSideKink || Kink(ground, in s, dx, dz, level, -6f) > MaxSideKink ? "kink" : null;
        }

        /// <summary>The largest bend between three points 10 m apart, m.</summary>
        private static float Kink(GroundHeight ground, in StolSite s, double dx, double dz, float level, float side)
        {
            float worst = 0f;
            float before = float.NaN;
            float last = float.NaN;
            for (float a = 0f; a <= level; a += Step)
            {
                float h = ground(s.X + dx * a + dz * side, s.Z + dz * a - dx * side);
                worst = Math.Max(worst, float.IsNaN(before) ? 0f : Math.Abs(before - 2f * last + h));
                before = last;
                last = h;
            }
            return worst;
        }

        /// <summary>The wheels stand 6 m apart, the wings reach 38 m to each side, well above the ground.</summary>
        private static string Sides(GroundHeight ground, in StolSite s, double dx, double dz, float level, float start, float slope)
        {
            for (float a = 0f; a <= level; a += 2f * Step)
            {
                float middle = s.Hilltop ? start + slope * a : ground(s.X + dx * a, s.Z + dz * a);
                for (int k = 0; k < 6; k++)
                {
                    float side = k < 2 ? 6f : k < 4 ? 20f : 40f;
                    side = (k & 1) == 0 ? side : -side;
                    float off = ground(s.X + dx * a + dz * side, s.Z + dz * a - dx * side) - middle;
                    float above = k < 2 ? 1.5f : k < 4 ? 2.5f : 4f;
                    float below = k < 2 ? 1.5f : k < 4 && !s.Hilltop ? 3f : float.MaxValue;
                    if (float.IsNaN(off) ? k < 4 : off > above || off < -below)
                    {
                        return "sides";
                    }
                }
            }
            return null;
        }

        private static string Approach(GroundHeight ground, in StolSite s, double dx, double dz, float start)
        {
            for (float a = 40f; a <= ClearFar; a += a < 600f ? 40f : 100f)
            {
                // A hilltop is met on a nearly level line, see FieldStolState.
                float line = s.Hilltop ? (a < 500f ? 0.015f * a - 1f : 6.5f + 0.05f * (a - 500f)) : 1.5f + 0.05f * a;
                float free = line - Math.Min(a * 0.02f, 12f);
                for (int row = -2; row <= 2; row++)
                {
                    if (ground(s.X - dx * a + dz * row * 20f, s.Z - dz * a - dx * row * 20f) > start + free)
                    {
                        return "approach";
                    }
                }
            }
            return null;
        }

        private static string Departure(GroundHeight ground, in StolSite s, double dx, double dz, float level, float end)
        {
            for (float a = 40f; a <= ClearFar; a += a < 600f ? 20f : 100f)
            {
                bool drop = s.Hilltop && a <= 600f;
                float free = drop ? -Math.Min(0.15f * a, 20f) : s.Hilltop ? 0.03f * a - 25f : 1.5f + 0.04f * a;
                for (int row = -2; row <= 2; row++)
                {
                    if (drop && (row == -2 || row == 2))
                    {
                        continue;
                    }
                    if (ground(s.X + dx * (level + a) + dz * row * 20f, s.Z + dz * (level + a) - dx * row * 20f) > end + free)
                    {
                        return "departure";
                    }
                }
            }
            return null;
        }

        /// <summary>Order of the candidates: near the place the cargo is for, a field before a hilltop unless <paramref name="wantHeight"/>.</summary>
        public static float Score(in StolSite s, double x, double z, float maxMeters, bool wantHeight)
        {
            double d = Math.Sqrt((s.X - x) * (s.X - x) + (s.Z - z) * (s.Z - z));
            return 1f - (float)(d / Math.Max(1f, maxMeters)) + (s.Hilltop == wantHeight ? 0.5f : 0f);
        }

        public static void Direction(float heading, out double dx, out double dz)
        {
            dx = Math.Sin(heading * Math.PI / 180.0);
            dz = Math.Cos(heading * Math.PI / 180.0);
        }
    }
}

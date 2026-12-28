using System;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Logistics
{
    /// <summary>How a parachute drop is flown: over which point and on which heading.</summary>
    public struct DropPlan
    {
        public XZ Aim;
        public double DirX;
        public double DirZ;
        /// <summary>Not the heading the aircraft came on, or not the point it was sent to.</summary>
        public bool Turned;
    }

    /// <summary>
    /// Ground a parachute load comes down on (tracker #128). A load is a string several hundred metres long, so beside a pit or a cliff the
    /// heading decides whether all of it can drive to its places. Heights come from the terrain bake; null = no map, everything is fine.
    /// </summary>
    public static class DropGround
    {
        /// <summary>In the match of the ticket vehicles drove up 13 degrees and stayed below a wall of 43 (measured in the 100 m bake).</summary>
        public const float MaxGradeDegrees = 28f;
        private const double StepMeters = 25.0;
        /// <summary>The aircraft is seldom exactly on its line.</summary>
        private const double SideMeters = 60.0;
        /// <summary>The first unit may leave late.</summary>
        private const double LateSlackMeters = 100.0;
        private const int Headings = 16;
        private const double ShiftStepMeters = 300.0;
        private const int ShiftBearings = 8;
        private static readonly double MaxRise = Math.Tan(MaxGradeDegrees * Math.PI / 180.0);

        /// <summary>Steepest part of the straight way between two points, degrees.</summary>
        public static float PathGrade(Func<double, double, float> height, XZ from, XZ to) =>
            (float)(Math.Atan(Steepest(height, from, to, double.MaxValue)) * 180.0 / Math.PI);

        /// <summary>True when a vehicle can drive straight from one point to the other without a wall in between.</summary>
        public static bool IsReachable(Func<double, double, float> height, XZ from, XZ to) => Steepest(height, from, to, MaxRise) <= MaxRise;

        private static double Steepest(Func<double, double, float> height, XZ from, XZ to, double stopAbove)
        {
            double length = XZ.Distance(from, to);
            if (height == null || length < 1.0)
            {
                return 0.0;
            }
            int steps = Math.Max(1, (int)Math.Ceiling(length / StepMeters));
            double worst = 0.0;
            float before = height(from.X, from.Z);
            for (int i = 1; i <= steps && worst <= stopAbove; i++)
            {
                double t = (double)i / steps;
                float h = height(from.X + (to.X - from.X) * t, from.Z + (to.Z - from.Z) * t);
                worst = Math.Max(worst, Math.Abs(h - before) / (length / steps));
                before = h;
            }
            return worst;
        }

        /// <summary>Farthest a unit of the string can come down from the aim, m.</summary>
        public static float Reach(int units, float aimIndex, float spacing)
        {
            double along = Math.Max(aimIndex * spacing, (Math.Max(1, units) - 1 - aimIndex) * spacing + LateSlackMeters);
            return (float)Math.Sqrt(along * along + SideMeters * SideMeters);
        }

        /// <summary>True when every unit of the string can drive to <paramref name="aim"/>, also with the string a little beside or behind it.</summary>
        /// <param name="aimIndex">The unit meant for the aim, see <see cref="AirdropRun.AimIndex"/>.</param>
        public static bool StringIsSafe(Func<double, double, float> height, XZ aim, double dirX, double dirZ, int units, float aimIndex, float spacing)
        {
            if (height == null)
            {
                return true;
            }
            int count = Math.Max(1, units);
            for (int i = 0; i <= count; i++)
            {
                double along = i < count ? (i - aimIndex) * spacing : (count - 1 - aimIndex) * spacing + LateSlackMeters;
                for (int side = -1; side <= 1; side++)
                {
                    var p = new XZ(aim.X + dirX * along + dirZ * side * SideMeters, aim.Z + dirZ * along - dirX * side * SideMeters);
                    if (!IsReachable(height, p, aim))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// The heading the aircraft is on when that is safe, else the safe one nearest to it, else the same over the nearest point within
        /// <paramref name="maxShift"/> from which vehicles can drive to the target. False = there is no such ground.
        /// </summary>
        public static bool TryPlan(Func<double, double, float> height, XZ target, double dirX, double dirZ, int units, float aimIndex, float spacing,
            float maxShift, out DropPlan plan)
        {
            if (TryHeading(height, target, dirX, dirZ, units, aimIndex, spacing, out plan))
            {
                return true;
            }
            for (double r = ShiftStepMeters; r <= maxShift; r += ShiftStepMeters)
            {
                for (int k = 0; k < ShiftBearings; k++)
                {
                    double a = 2.0 * Math.PI * k / ShiftBearings;
                    var p = new XZ(target.X + Math.Sin(a) * r, target.Z + Math.Cos(a) * r);
                    if (IsReachable(height, p, target) && TryHeading(height, p, dirX, dirZ, units, aimIndex, spacing, out plan))
                    {
                        plan.Turned = true;
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool TryHeading(Func<double, double, float> height, XZ aim, double dirX, double dirZ, int units, float aimIndex, float spacing,
            out DropPlan plan)
        {
            plan = default;
            for (int k = 0; k <= Headings; k++)
            {
                // 0, +1, -1, +2, -2 ... steps away from the present heading.
                double a = 2.0 * Math.PI / Headings * ((k + 1) / 2) * (k % 2 == 0 ? -1 : 1);
                double x = dirX * Math.Cos(a) + dirZ * Math.Sin(a);
                double z = dirZ * Math.Cos(a) - dirX * Math.Sin(a);
                if (StringIsSafe(height, aim, x, z, units, aimIndex, spacing))
                {
                    plan = new DropPlan { Aim = aim, DirX = x, DirZ = z, Turned = k > 0 };
                    return true;
                }
            }
            return false;
        }

        /// <summary>Where the straight line over the aim begins.</summary>
        public static XZ RunStart(XZ aim, double dirX, double dirZ, float meters) => new XZ(aim.X - dirX * meters, aim.Z - dirZ * meters);

        /// <summary>Point on the line over the aim, <paramref name="ahead"/> metres in front of the aircraft: flying to it leads back to the line.</summary>
        public static XZ OnLine(XZ self, XZ aim, double dirX, double dirZ, float ahead)
        {
            double along = (self.X - aim.X) * dirX + (self.Z - aim.Z) * dirZ + ahead;
            return new XZ(aim.X + dirX * along, aim.Z + dirZ * along);
        }

        /// <summary>Distance from the line over the aim, m.</summary>
        public static float OffLine(XZ self, XZ aim, double dirX, double dirZ) =>
            (float)Math.Abs((self.X - aim.X) * dirZ - (self.Z - aim.Z) * dirX);
    }
}

using System;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Risk
{
    /// <summary>A place to wait for and launch long-range anti-radar missiles from.</summary>
    public struct SeadPoint
    {
        public XZ Pos;
        /// <summary>Altitude (m ASL) from which the radar is in line of sight there, at least the general band's.</summary>
        public float Msl;
        public float Risk;
        /// <summary>Distance to the radar, m.</summary>
        public float Distance;
    }

    /// <summary>What <see cref="SeadLaunchPoint.Find"/> needs to know.</summary>
    public struct SeadPointQuery
    {
        public RiskGrid Grid;
        public RiskMask Mask;
        public TerrainGrid Dem;
        public XZ Self;
        public float SelfMsl;
        public XZ Target;
        public float TargetMsl;
        public float WeaponRange;
        /// <summary>Height above ground flown in the general band, and its top.</summary>
        public float GeneralRef;
        public float GeneralTop;
        /// <summary>Highest altitude (m ASL) the engines allow.</summary>
        public float CeilingMsl;
        public float Alr;
        public double MapX;
        public double MapZ;
    }

    /// <summary>
    /// Where a heavy SEAD aircraft waits, climbs and launches (tracker #52): far out in its missile's range, on its own side, at an altitude
    /// that sees the radar over the terrain. Vanilla launches an ARAD in line of sight only, and at 50 km that may need 7-8 km of altitude.
    /// </summary>
    public static class SeadLaunchPoint
    {
        /// <summary>Climb of a loaded heavy aircraft as height over distance (0.24 measured in the trace of tracker #52).</summary>
        public const float ClimbSlope = 0.2f;
        public const float SightMargin = 300f;
        /// <summary>A point in use is kept until its risk is this many times the ALR.</summary>
        public const float KeepRiskFactor = 1.2f;
        /// <summary>Longest wait at the point for altitude, s.</summary>
        public const float MaxWaitSeconds = 180f;

        private static readonly float[] Rings = { 0.85f, 0.75f, 0.65f };
        private const int BearingSteps = 9;
        private const double BearingStep = Math.PI / 12.0;
        /// <summary>Metres of extra way accepted for each metre further from the radar.</summary>
        private const double StandoffWeight = 0.5;
        /// <summary>Metres of extra way accepted to go from a point at the ALR to one without risk.</summary>
        private const double RiskWeight = 20000.0;
        /// <summary>A bot that goes in without seeing the radar turns back this far inside the point, and climbs this much more, m.</summary>
        public const float TurnBackMeters = 5000f;
        public const float TurnBackClimb = 1000f;
        /// <summary>A salvo with missiles left counts as over after this pause (up to 2.6 s between launches in the traces), s.</summary>
        public const float SalvoPauseSeconds = 4f;
        private const float ReadySlack = 150f;
        private const float ReadyLoss = 1000f;

        /// <summary>
        /// The point the bot is ready at soonest (the longer of the way there and the climb), further out and less risk preferred; at 65-85 % of the range
        /// and up to 60° off its own bearing. False = none is safe, inside the map and under the ceiling.
        /// </summary>
        public static bool Find(in SeadPointQuery q, out SeadPoint best)
        {
            best = default;
            if (q.Grid == null || q.Dem == null || q.WeaponRange <= 0f)
            {
                return false;
            }
            double baseAngle = Math.Atan2(q.Self.Z - q.Target.Z, q.Self.X - q.Target.X);
            double bestCost = double.MaxValue;
            for (int i = 0; i < Rings.Length; i++)
            {
                double radius = q.WeaponRange * Rings[i];
                for (int k = 0; k < BearingSteps; k++)
                {
                    int step = (k + 1) / 2 * ((k & 1) == 1 ? 1 : -1);
                    double a = baseAngle + step * BearingStep;
                    var pos = new XZ(q.Target.X + radius * Math.Cos(a), q.Target.Z + radius * Math.Sin(a));
                    if (!Evaluate(in q, pos, q.Alr, out SeadPoint p))
                    {
                        continue;
                    }
                    double cost = Math.Max(XZ.Distance(q.Self, pos), (p.Msl - q.SelfMsl) / ClimbSlope)
                        + (q.WeaponRange * Rings[0] - radius) * StandoffWeight
                        + (q.Alr > 0f ? p.Risk / q.Alr * RiskWeight : 0.0);
                    if (cost < bestCost - 1.0)
                    {
                        bestCost = cost;
                        best = p;
                    }
                }
            }
            return bestCost < double.MaxValue;
        }

        /// <summary>Risk and altitude of one point; false = outside the map, above the ceiling or the general band, or riskier than <paramref name="maxRisk"/>.</summary>
        public static bool Evaluate(in SeadPointQuery q, XZ pos, float maxRisk, out SeadPoint point)
        {
            point = default;
            if (!MapBounds.Contains(pos, q.MapX, q.MapZ, MapBounds.DefaultMarginMeters))
            {
                return false;
            }
            float risk = q.Grid.RiskAt(pos.X, pos.Z, RiskBands.General, q.Mask);
            if (risk > maxRisk)
            {
                return false;
            }
            float ground = q.Dem.SampleHeight(pos.X, pos.Z);
            float sight = q.Dem.MinVisibleHeight(q.Target.X, q.TargetMsl, q.Target.Z, pos.X, pos.Z) + SightMargin;
            float msl = Math.Max(Math.Min(ground + q.GeneralRef, q.CeilingMsl), sight);
            if (msl > q.CeilingMsl || msl > ground + q.GeneralTop)
            {
                return false;
            }
            point = new SeadPoint { Pos = pos, Msl = msl, Risk = risk, Distance = (float)XZ.Distance(pos, q.Target) };
            return true;
        }

        /// <summary>High enough to go in from the point; one that was is so until it has lost 1000 m (a defence).</summary>
        public static bool HighEnough(float selfMsl, float needMsl, bool was)
        {
            return selfMsl >= needMsl - (was ? ReadyLoss : ReadySlack);
        }

        /// <summary>The bot went in from the point, but the radar is still behind terrain: back to the point, and higher.</summary>
        public static bool TurnsBack(float distance, float pointDistance, bool obscured)
        {
            return obscured && distance < pointDistance - TurnBackMeters;
        }

        /// <summary>After a launch closer than the point: turn away, whatever the risk, once the salvo is out.</summary>
        public static bool ShouldLeave(float distance, float pointDistance, float sinceLaunch, int aradsLeft)
        {
            return distance < pointDistance && (aradsLeft <= 0 || sinceLaunch >= SalvoPauseSeconds);
        }
    }
}

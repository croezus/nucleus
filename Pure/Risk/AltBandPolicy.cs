using System;

namespace Nucleus.Pure.Risk
{
    /// <summary>A searched altitude band: the result of its route search.</summary>
    public struct BandOption
    {
        public int Band;
        public float Max;
        /// <summary>A route was found and its detour is within the limit.</summary>
        public bool Valid;

        public BandOption(int band, float max, bool valid)
        {
            Band = band;
            Max = max;
            Valid = valid;
        }
    }

    /// <summary>
    /// Altitude-band choice for routes: an aircraft flies as low as it can and goes up only when the lower bands are above its acceptable
    /// risk. Stealth jets with a high ceiling may cruise at <see cref="RiskBands.VeryHigh"/>. Also computes the flameout-safe
    /// stratospheric cruise altitude.
    /// </summary>
    public static class AltBandPolicy
    {
        public const float DefaultMinRouteMeters = 25000f;
        public const float DefaultFlameoutMarginMeters = 305f;
        public const float MinCeilingMarginMeters = 300f;

        /// <summary>
        /// True when an aircraft is eligible to evaluate a <see cref="RiskBands.VeryHigh"/> route:
        /// fixed-wing stealth airframe (not AWACS/SOJ/helo), engine flameout ceiling above
        /// <paramref name="highTopMeters"/> + safety margin, and route leg long enough to justify the climb.
        /// </summary>
        public static bool CanEvaluateVeryHigh(
            bool isPlane,
            bool isSupport,
            bool hasStealth,
            bool isStealthRcs,
            float flameoutAltMeters,
            float highTopMeters,
            double routeDistMeters,
            float minRouteMeters = DefaultMinRouteMeters)
        {
            if (!isPlane || isSupport || !hasStealth || !isStealthRcs)
            {
                return false;
            }
            if (!(flameoutAltMeters >= highTopMeters + MinCeilingMarginMeters))
            {
                return false;
            }
            return routeDistMeters >= minRouteMeters;
        }

        /// <summary>From this <c>Unit.maxRadius</c> on an aircraft is too big to hide in the terrain, m.</summary>
        public const float HeavyMinRadius = 12f;
        /// <summary>Shortest leg worth a climb to <see cref="RiskBands.VeryHigh"/> for a heavy SEAD aircraft, m.</summary>
        public const float HighSeadMinRouteMeters = 60000f;

        /// <summary>
        /// Whether an aircraft flies its SEAD sortie high when that is safe: a big plane with anti-radar missiles, which are launched from
        /// far out. Its bands are searched from the highest down.
        /// </summary>
        public static bool IsHighSead(bool isPlane, bool seadRole, int armStores, float maxRadius)
        {
            return isPlane && seadRole && armStores > 0 && maxRadius >= HeavyMinRadius;
        }

        /// <summary>
        /// The <see cref="RiskBands.VeryHigh"/> check of a heavy SEAD aircraft: engine ceiling, and a leg long enough to climb the
        /// <paramref name="climbMeters"/> on it; it needs no stealth.
        /// </summary>
        public static bool CanHighSeadVeryHigh(float flameoutAltMeters, float highTopMeters, double routeDistMeters, float climbMeters)
        {
            return flameoutAltMeters >= highTopMeters + MinCeilingMarginMeters && routeDistMeters >= HighSeadMinRouteMeters
                && routeDistMeters * SeadLaunchPoint.ClimbSlope >= climbMeters;
        }

        /// <summary>
        /// <see cref="ChooseBand"/> for options listed from the highest band down. The first one under the ALR wins; when none is, height
        /// is no advantage: on a near tie the lowest band is flown, unless the aircraft already holds the chosen one.
        /// </summary>
        public static int ChooseBandHighFirst(BandOption[] options, int count, float alr, int committed)
        {
            int pick = ChooseBand(options, count, alr, committed, false);
            if (pick < 0 || options[pick].Max <= alr || options[pick].Band == committed)
            {
                return pick;
            }
            int low = pick;
            for (int i = 0; i < count; i++)
            {
                if (options[i].Valid && options[i].Band < options[low].Band && options[i].Max <= options[pick].Max + ClimbGain)
                {
                    low = i;
                }
            }
            return low;
        }

        /// <summary>A higher band is left for a lower one only when the lower one is under this share of the ALR (no flip-flop at the limit).</summary>
        public const float DescendFraction = 0.8f;
        /// <summary>With every band above the ALR a later option must be this much safer to win.</summary>
        public const float ClimbGain = 0.08f;
        private const float LeaveGain = 0.12f;
        private const float StealthTolerance = 0.04f;

        /// <summary>Whether the search may stop at this option: it is safe, and safe enough to leave a higher band for.</summary>
        public static bool IsSafe(in BandOption o, float alr, bool committedHigher)
        {
            return o.Valid && o.Max <= (committedHigher ? alr * DescendFraction : alr);
        }

        /// <summary>
        /// Index of the option to fly. <paramref name="options"/> are in the order of preference (lowest first), and the first one under
        /// the ALR wins; when none is, the safest, the earlier one on a near tie. <paramref name="committed"/> is the band flown now by
        /// order of the last plan (−1 = none). −1 = no valid option.
        /// </summary>
        public static int ChooseBand(BandOption[] options, int count, float alr, int committed, bool preferVeryHigh)
        {
            int current = -1;
            int veryHigh = -1;
            int best = -1;
            float lowestOther = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                if (!options[i].Valid)
                {
                    continue;
                }
                if (options[i].Band == committed)
                {
                    current = i;
                }
                if (options[i].Band == RiskBands.VeryHigh)
                {
                    veryHigh = i;
                }
                else
                {
                    lowestOther = Math.Min(lowestOther, options[i].Max);
                }
                if (best < 0 || options[i].Max < options[best].Max - ClimbGain)
                {
                    best = i;
                }
            }
            if (best < 0)
            {
                return -1;
            }
            if (veryHigh >= 0)
            {
                float vh = options[veryHigh].Max;
                // Committed to the climb: stay unless something below is clearly safer.
                if (veryHigh == current && !(lowestOther <= alr && vh > alr) && lowestOther >= vh - LeaveGain)
                {
                    return veryHigh;
                }
                if (preferVeryHigh && vh <= alr && vh <= lowestOther + StealthTolerance)
                {
                    return veryHigh;
                }
            }
            for (int i = 0; i < count; i++)
            {
                if (IsSafe(in options[i], alr, current > i))
                {
                    return i;
                }
            }
            // Nothing safe enough: hold the band flown now unless another is clearly safer.
            if (current >= 0 && (options[current].Max <= alr || options[best].Max >= options[current].Max - LeaveGain))
            {
                return current;
            }
            return best;
        }

        /// <summary>
        /// Synthetic waypoint along <paramref name="self"/> → <paramref name="goal"/> placed inside
        /// <paramref name="terminalRadius"/> so a straight-line altitude-override route holds its commanded
        /// altitude band all the way until the route hands off at terminal range.
        /// </summary>
        public static XZ ApproachPoint(XZ self, XZ goal, float terminalRadius)
        {
            double dx = goal.X - self.X;
            double dz = goal.Z - self.Z;
            double dist = Math.Sqrt(dx * dx + dz * dz);
            if (dist < 1.0)
            {
                return goal;
            }
            double stopShort = Math.Max(500.0, terminalRadius * 0.5);
            double leg = dist - stopShort;
            if (leg < dist * 0.5)
            {
                leg = dist * 0.5;
            }
            double t = leg / dist;
            return new XZ(self.X + dx * t, self.Z + dz * t);
        }

        /// <summary>
        /// Computes a flameout-safe stratospheric cruise altitude (m MSL) inside the <see cref="RiskBands.VeryHigh"/> band.
        /// </summary>
        public static float TargetVeryHighMsl(
            float groundY,
            float highTopMeters,
            float veryHighRefMeters,
            float flameoutAltMeters,
            float marginMeters = DefaultFlameoutMarginMeters)
        {
            float margin = marginMeters > 50f ? marginMeters : DefaultFlameoutMarginMeters;
            float maxSafeMsl = flameoutAltMeters > 1000f
                ? flameoutAltMeters - margin
                : Math.Max(veryHighRefMeters, highTopMeters + 500f);
            float floorMsl = groundY + highTopMeters + 200f;
            float desiredMsl = groundY + veryHighRefMeters;
            if (desiredMsl < floorMsl)
            {
                desiredMsl = floorMsl;
            }
            return desiredMsl > maxSafeMsl ? maxSafeMsl : desiredMsl;
        }
    }
}

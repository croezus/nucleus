using System;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>How the two aircraft of a surface raid go in.</summary>
    public enum RaidPairPlan : byte
    {
        /// <summary>One aircraft, or two without a common plan.</summary>
        None,
        /// <summary>From two sides at the same time: the defence has to share its fire.</summary>
        Pincer,
        /// <summary>The one with a jammer goes first and draws the fire.</summary>
        Decoy,
    }

    /// <summary>
    /// A raid of two aircraft (BZ5): where each begins its attack and when. Both fly to an entry point just outside the attack distance and
    /// go in from there.
    /// </summary>
    public static class RaidPair
    {
        /// <summary>Smallest angle between the two ways in, degrees.</summary>
        public const float MinSeparation = 60f;
        /// <summary>Entry points are this much farther out than the attack distance.</summary>
        public const float EntryFactor = 1.25f;
        /// <summary>The decoy is ahead by this much, s.</summary>
        public const double DecoyLead = 12.0;
        /// <summary>An aircraft at its entry point waits for the other one only while that is no farther away than this, s.</summary>
        public const float MaxWait = 90f;
        /// <summary>A way round longer than this against the straight one is not flown for a better angle.</summary>
        public const float MaxDetour = 1.5f;

        private const int Bearings = 24;
        /// <summary>What a point with a certain loss costs, as metres of detour.</summary>
        private const double RiskMeters = 150000.0;

        /// <summary>
        /// Entry points for aircraft at <paramref name="a"/> and <paramref name="b"/>: at least <see cref="MinSeparation"/> apart as seen from
        /// the target, with the least detour and risk. <paramref name="risk"/>: risk at a point, above <paramref name="maxRisk"/> = not usable.
        /// </summary>
        public static bool TryEntries(XZ target, XZ a, XZ b, double distance, Func<XZ, float> risk, float maxRisk, out XZ entryA, out XZ entryB)
        {
            var points = new XZ[Bearings];
            var costA = new double[Bearings];
            var costB = new double[Bearings];
            for (int i = 0; i < Bearings; i++)
            {
                double angle = 2.0 * Math.PI * i / Bearings;
                points[i] = new XZ(target.X + distance * Math.Sin(angle), target.Z + distance * Math.Cos(angle));
                float r = risk(points[i]);
                double danger = r > maxRisk ? double.PositiveInfinity : r * RiskMeters;
                costA[i] = danger + Detour(a, points[i], target, distance);
                costB[i] = danger + Detour(b, points[i], target, distance);
            }
            double best = double.PositiveInfinity;
            entryA = entryB = target;
            for (int i = 0; i < Bearings; i++)
            {
                for (int k = 0; k < Bearings; k++)
                {
                    int steps = Math.Abs(i - k);
                    float apart = Math.Min(steps, Bearings - steps) * (360f / Bearings);
                    double cost = costA[i] + costB[k];
                    if (apart >= MinSeparation - 0.1f && cost < best)
                    {
                        best = cost;
                        entryA = points[i];
                        entryB = points[k];
                    }
                }
            }
            return !double.IsPositiveInfinity(best);
        }

        private static double Detour(XZ from, XZ entry, XZ target, double distance)
        {
            double straight = XZ.Distance(from, target);
            double around = XZ.Distance(from, entry) + distance;
            return around > Math.Max(straight, distance) * MaxDetour ? double.PositiveInfinity : around - straight;
        }

        /// <summary>
        /// Whether the attack of the pair begins now. An aircraft that is ready does not wait for one that is far behind, nor under fire.
        /// </summary>
        public static bool Begin(bool readyA, bool readyB, float etaA, float etaB, bool underFire)
        {
            if (underFire || (readyA && readyB))
            {
                return true;
            }
            return (readyA && etaB > MaxWait) || (readyB && etaA > MaxWait);
        }

        /// <summary>Whether the second aircraft may go in <paramref name="sinceBegin"/> seconds after the attack began.</summary>
        public static bool SecondGoes(RaidPairPlan plan, double sinceBegin) => plan != RaidPairPlan.Decoy || sinceBegin >= DecoyLead;
    }
}

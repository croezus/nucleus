using System;
using Nucleus.Pure.Brain;

namespace Nucleus.Pure.Element
{
    /// <summary>What the lead's pair profile choice looks at (0.18.0 on PilotSkill 0…4).</summary>
    public struct PairInputs
    {
        public float LeadSkill;
        public float OwnBestRange;
        public float HisBestRange;

        /// <summary>The solo additive score (<see cref="BvrProfile.Score"/>) of the lead against the primary bandit.</summary>
        public int Score;

        public bool DefensiveRole;

        /// <summary>The lead was sent to fight aircraft (<see cref="BvrProfile.AirTask"/>).</summary>
        public bool AirTask;
        public bool OwnNonFighter;
        public bool TargetNonFighter;

        public float Range;
        public float Dor;
        public float Rlaunch;

        public bool OffsetOn;
        public bool PincerOn;
        public bool GrinderOn;
    }

    /// <summary>
    /// The lead's profile for a new contact group on <see cref="PilotSkill"/> (0…4):
    /// Wall &lt; Skate &lt; Offset &lt; Pincer &lt; Grinder, gated by lead skill and missile range comparison.
    /// </summary>
    public static class PairChoice
    {
        /// <summary>Offset only while the bandit is beyond this many launch ranges (else commit at once).</summary>
        public const float OffsetRangeFactor = 1.15f;

        public static PairProfile Choose(in PairInputs p, double roll)
        {
            if (p.DefensiveRole || p.OwnNonFighter || BvrProfile.ScoreDefends(p.Score, p.AirTask, p.OwnNonFighter))
            {
                return PairProfile.Defensive;
            }
            if (p.TargetNonFighter)
            {
                return PairProfile.Wall;
            }
            float sk = PilotSkill.Clamp(p.LeadSkill);
            if (BvrProfile.Outranged(p.OwnBestRange, p.HisBestRange))
            {
                // Outranged: split so the bandit can only point at one member of the pair.
                return sk >= 0.7f && p.PincerOn && p.Range > p.Dor ? PairProfile.Pincer : PairProfile.Wall;
            }
            int maxTier = (int)Math.Floor(PilotSkill.PairMaxTier.At(sk) + 0.001f);
            double r = roll < 0.0 ? 0.0 : roll >= 1.0 ? 0.999999 : roll;
            int cap = Math.Min(4, (int)Math.Floor(r * (maxTier + 1)));
            for (int pick = cap; pick > 0; pick--)
            {
                if (Valid((PairProfile)(pick + 1), in p))
                {
                    return (PairProfile)(pick + 1);
                }
            }
            return PairProfile.Wall;
        }

        private static bool Valid(PairProfile profile, in PairInputs p)
        {
            switch (profile)
            {
                case PairProfile.Skate:
                    return BvrProfile.Outranged(p.HisBestRange, p.OwnBestRange);
                case PairProfile.Offset:
                    return p.OffsetOn && p.Range > p.Rlaunch * OffsetRangeFactor;
                case PairProfile.Pincer:
                    return p.PincerOn && p.Range > p.Dor;
                case PairProfile.Grinder:
                    return p.GrinderOn;
                default:
                    return false;
            }
        }
    }
}

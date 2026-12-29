using System;

namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// Risk of attacking a ground target (ROADMAP phase 4, risk-aware target choice): the bot must get within its weapon's range
    /// of the target, so the question is whether any point at that distance is acceptable. The lowest risk on a ring around the
    /// target answers it (the target's own air defence and its neighbours' are in the grid alike).
    /// </summary>
    public static class AttackRisk
    {
        /// <summary>
        /// Lowest risk on a ring of <paramref name="radius"/> around <paramref name="target"/> in <paramref name="band"/>, sampled at
        /// <paramref name="samples"/> bearings; <paramref name="best"/> is that point (the first bearing faces <paramref name="from"/>,
        /// so ties keep the nearest side).
        /// </summary>
        public static float BestOnRing(RiskGrid grid, XZ target, XZ from, float radius, int band, int samples, out XZ best, RiskMask mask = null)
        {
            if (samples < 1)
            {
                samples = 1;
            }
            double baseAngle = Math.Atan2(from.Z - target.Z, from.X - target.X);
            best = target;
            float bestRisk = float.MaxValue;
            for (int k = 0; k < samples; k++)
            {
                // 0, +1, -1, +2, -2 ... steps from the bearing to the attacker.
                int step = (k + 1) / 2 * ((k & 1) == 1 ? 1 : -1);
                double a = baseAngle + step * 2.0 * Math.PI / samples;
                var p = new XZ(target.X + radius * Math.Cos(a), target.Z + radius * Math.Sin(a));
                float r = grid.RiskAt(p.X, p.Z, band, mask);
                if (r < bestRisk)
                {
                    bestRisk = r;
                    best = p;
                }
            }
            return bestRisk;
        }

        /// <summary>
        /// True when the target is too dangerous to attack with a weapon of <paramref name="weaponRange"/>: the bot is still outside
        /// <paramref name="commitRange"/> (0 = the weapon's range; inside it, it is committed) and no attack point at
        /// <paramref name="ringFraction"/> of the weapon's range, or at the bot's own distance if that is less, has a risk at or below
        /// <paramref name="alr"/>.
        /// </summary>
        public static bool TooHot(RiskGrid grid, XZ target, XZ self, float weaponRange, float ringFraction, int band, float alr, int samples,
            out float ringRisk, RiskMask mask = null, float commitRange = 0f)
        {
            ringRisk = 0f;
            double distance = XZ.Distance(self, target);
            if (grid == null || weaponRange <= 0f || distance <= (commitRange > 0f ? commitRange : weaponRange))
            {
                return false;
            }
            ringRisk = BestOnRing(grid, target, self, AttackCommit.RingRadius(weaponRange, ringFraction, distance), band, samples, out _, mask);
            return ringRisk > alr;
        }
    }
}

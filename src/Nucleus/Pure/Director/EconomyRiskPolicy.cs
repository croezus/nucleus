using System;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// Pure, deterministic economy-driven risk tolerance and defensive posture policy.
    /// Scales strategic mission ALR (<c>FactionDirector.Check</c>), live sortie ALR (<c>RiskRoutes.AlrOf</c>),
    /// air-to-air BVR caution (<c>BvrMode</c> / <c>BvrProfile</c>), and <c>RolePools</c> defensive shift
    /// based on paid-hull status, airframe reserve scarcity, budget posture, and mission economy generosity.
    /// Zero Unity or game references.
    /// </summary>
    public static class EconomyRiskPolicy
    {
        public const float MinAlrMultiplier = 0.65f;
        public const float MaxAlrMultiplier = 1.05f;
        public const float MinBvrBraveryScale = 0.75f;
        public const int MaxBvrDefensiveBonus = 15;
        public const float MaxPoolDefenceShift = 0.20f;

        /// <summary>
        /// Strategic ALR multiplier applied in <c>FactionDirector.Check</c> before accepting or requesting SEAD for a mission.
        /// Exempts urgent survival/support roles (<c>Intercept</c>, <c>Awacs</c>, <c>Soj</c>) so home defence is never refused.
        /// </summary>
        public static float StrategicAlrMultiplier(in EconomyContext ctx, MissionType role)
        {
            if (!ctx.Enabled || !ctx.EconomyRiskScaling)
            {
                return 1f;
            }
            float strength = Clamp(ctx.EconomyRiskStrength, 0f, 2f);
            if (strength <= 0.001f)
            {
                return 1f;
            }
            if (role == MissionType.Intercept || role == MissionType.Awacs || role == MissionType.Soj)
            {
                return 1f;
            }

            float gen = ctx.EffectiveMissionGenerosity;
            float missionMult = gen < 1f
                ? 1f - (1f - gen) * 0.27f   // 0.25 generosity -> ~0.80x
                : 1f + Math.Min(0.50f, gen - 1f) * 0.08f; // 1.50+ -> 1.04x

            float scarcity = Clamp(ctx.HullScarcity, 0f, 1f);
            float scarcityPenalty = ctx.Posture == BudgetPosture.Flush ? 0.05f : 0.12f;
            float scarcityMult = 1f - scarcity * scarcityPenalty;

            float postureMult;
            switch (ctx.Posture)
            {
                case BudgetPosture.Flush: postureMult = 1.00f; break;
                case BudgetPosture.Frugal: postureMult = 0.90f; break;
                case BudgetPosture.Austerity: postureMult = 0.80f; break;
                default: postureMult = 0.98f; break; // Balanced
            }

            float raw = missionMult * scarcityMult * postureMult;
            float scaled = 1f + (raw - 1f) * strength;
            return Clamp(scaled, MinAlrMultiplier, MaxAlrMultiplier);
        }

        /// <summary>
        /// Live per-sortie ALR multiplier applied in <c>RiskRoutes.AlrOf</c>.
        /// Cash-purchased hulls (<see cref="SortieHullSource.Bought"/>) fly noticeably safer (especially when bought
        /// out of necessity outside Flush); Director-owned hangar reuses (<see cref="SortieHullSource.OwnedReuse"/>)
        /// fly moderately safer; free faction surplus stays near baseline unless reserves are depleted or weapons are expensive.
        /// </summary>
        public static float SortieAlrMultiplier(
            SortieHullSource hullSource,
            float hullPaid,
            float weaponsPaid,
            in EconomyContext ctx,
            MissionType role,
            bool isSupportAirframe)
        {
            if (!ctx.Enabled || !ctx.EconomyRiskScaling || isSupportAirframe
                || role == MissionType.Awacs || role == MissionType.Soj)
            {
                return 1f;
            }
            float strength = Clamp(ctx.EconomyRiskStrength, 0f, 2f);
            if (strength <= 0.001f)
            {
                return 1f;
            }

            float scarcity = Clamp(ctx.HullScarcity, 0f, 1f);
            float hullMult;
            switch (hullSource)
            {
                case SortieHullSource.Bought:
                    // Voluntary Flush purchase gets a mild caution; forced purchase (Balanced/Frugal/Austerity) flies noticeably safer.
                    hullMult = ctx.Posture == BudgetPosture.Flush ? 0.90f : 0.78f;
                    break;
                case SortieHullSource.OwnedReuse:
                    hullMult = 0.90f;
                    break;
                default: // Free / Mission
                    bool strained = ctx.Posture == BudgetPosture.Frugal || ctx.Posture == BudgetPosture.Austerity;
                    hullMult = (strained && scarcity >= 0.80f) ? 0.94f : 1.00f;
                    break;
            }

            // Expensive ordnance loadouts (e.g. $20M+ cruise/standoff salvo) add a small extra caution margin.
            float weaponMult = weaponsPaid >= 20f ? 0.96f : 1.00f;

            // Dampened mission generosity factor so live routing/target gates reflect harsh economies without double-penalizing StrategicAlrMultiplier.
            float gen = ctx.EffectiveMissionGenerosity;
            float missionMult = gen < 1f
                ? 1f - (1f - gen) * 0.16f   // 0.25 generosity -> ~0.88x
                : 1f + Math.Min(0.50f, gen - 1f) * 0.04f; // 1.50+ -> 1.02x

            // Urgent intercepts keep a milder floor so cash-bought interceptors can still contest bombers near friendly bases.
            float raw = hullMult * weaponMult * missionMult;
            if (role == MissionType.Intercept && raw < 0.85f)
            {
                raw = 0.85f + (raw - 0.85f) * 0.50f;
            }

            float scaled = 1f + (raw - 1f) * strength;
            return Clamp(scaled, MinAlrMultiplier, MaxAlrMultiplier);
        }

        /// <summary>
        /// Multiplicative BVR bravery scale in [0.75, 1.00] for commit/MAR discipline.
        /// Cash-bought and owned hulls respect enemy MAR more strictly instead of diving headfirst into trades.
        /// </summary>
        public static float BvrBraveryScale(SortieHullSource hullSource, in EconomyContext ctx)
        {
            if (!ctx.Enabled || !ctx.EconomyRiskScaling)
            {
                return 1f;
            }
            float strength = Clamp(ctx.EconomyRiskStrength, 0f, 2f);
            if (strength <= 0.001f)
            {
                return 1f;
            }

            float raw = 1f;
            if (hullSource == SortieHullSource.Bought)
            {
                raw = ctx.Posture == BudgetPosture.Flush ? 0.88f : 0.80f;
            }
            else if (hullSource == SortieHullSource.OwnedReuse)
            {
                raw = 0.88f;
            }
            else if (ctx.EffectiveMissionGenerosity < 0.70f
                || ctx.Posture == BudgetPosture.Frugal
                || ctx.Posture == BudgetPosture.Austerity)
            {
                raw = 0.90f;
            }

            float scaled = 1f - (1f - raw) * strength;
            return Clamp(scaled, MinBvrBraveryScale, 1f);
        }

        /// <summary>
        /// Additive defensive score in [0, 15] for <c>BvrProfile.Score</c>, nudging cash-bought or harsh-economy
        /// fighters toward <c>Offset</c> / <c>CrankNotch</c> instead of reckless head-on <c>Wall</c>.
        /// </summary>
        public static int BvrDefensiveScoreBonus(SortieHullSource hullSource, in EconomyContext ctx)
        {
            if (!ctx.Enabled || !ctx.EconomyRiskScaling)
            {
                return 0;
            }
            float strength = Clamp(ctx.EconomyRiskStrength, 0f, 2f);
            if (strength <= 0.001f)
            {
                return 0;
            }

            float raw = 0f;
            if (hullSource == SortieHullSource.Bought)
            {
                raw = ctx.Posture == BudgetPosture.Flush ? 8f : 12f;
            }
            else if (hullSource == SortieHullSource.OwnedReuse)
            {
                raw = 8f;
            }
            else if (ctx.EffectiveMissionGenerosity < 0.70f
                || ctx.Posture == BudgetPosture.Frugal
                || ctx.Posture == BudgetPosture.Austerity)
            {
                raw = 6f;
            }

            int bonus = (int)Math.Round(raw * strength);
            if (bonus < 0) return 0;
            if (bonus > MaxBvrDefensiveBonus) return MaxBvrDefensiveBonus;
            return bonus;
        }

        /// <summary>
        /// Complementary fraction in [0, 0.20] shifted from <c>Offence</c> toward <c>Defence</c>/<c>Flex</c> in
        /// <see cref="RolePools.Split"/> when funds are tight, airframe reserves are empty, or mission kill rewards are poor.
        /// </summary>
        public static float PoolDefenceShift(in EconomyContext ctx)
        {
            if (!ctx.Enabled || !ctx.EconomyRiskScaling)
            {
                return 0f;
            }
            float strength = Clamp(ctx.EconomyRiskStrength, 0f, 2f);
            if (strength <= 0.001f)
            {
                return 0f;
            }

            float shift = 0f;
            if (ctx.Posture == BudgetPosture.Frugal)
            {
                shift += 0.08f;
            }
            else if (ctx.Posture == BudgetPosture.Austerity)
            {
                shift += 0.15f;
            }

            if (ctx.HullScarcity >= 0.80f || ctx.EffectiveMissionGenerosity <= 0.55f)
            {
                shift += 0.05f;
            }

            return Clamp(shift * strength, 0f, MaxPoolDefenceShift);
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }
}

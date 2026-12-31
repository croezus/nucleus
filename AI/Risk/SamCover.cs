using Nucleus.Core;
using Nucleus.Pure.Risk;

namespace Nucleus.AI.Risk
{
    /// <summary>
    /// Fighters do not chase into SAM cover (phase 10 item 6, <c>RiskMap.Targets.AirInSamCover</c>). An enemy aircraft whose position,
    /// at its own altitude band, lies in air-defence risk above the fighter's ALR is a poor target: in 0.6.x NUC_Package the FS-12s
    /// followed bandits into the IR SAM cover and died there. Air defence only — the aircraft layer is left out, or every enemy fighter's
    /// own position would count as hot. The threats the bot's package suppresses are left out as for its routes (see <see cref="AdRisk"/>).
    /// Since 0.15.2 a fight that drifts into the cover is left (<c>Brain.Separation.SamCover</c>), above ALR × <c>AirSamCoverAlrFactor</c>.
    /// </summary>
    internal static class SamCover
    {
        private static readonly RiskMask AdOnly = new RiskMask { IgnoreAir = true };

        public static bool On => RiskConfig.On && RiskConfig.AirInSamCover != null && RiskConfig.AirInSamCover.Value;

        /// <summary>True when a fight at <paramref name="p"/> (radar altitude <paramref name="radarAlt"/>) is above the bot's ALR.</summary>
        public static bool Hot(BotState bot, RiskGrid grid, GlobalPosition p, float radarAlt, out float risk)
        {
            risk = 0f;
            if (!On || grid == null || bot == null)
            {
                return false;
            }
            risk = AdRisk(bot, grid, p.x, p.z, radarAlt);
            return risk > Threshold(bot);
        }

        /// <summary>V35: how far ahead a fighter looks for the cover, s.</summary>
        private const float AheadSeconds = 8f;

        /// <summary>V35: air-defence risk for this bot where it is and where it will be in <see cref="AheadSeconds"/>; 0 without a map.</summary>
        public static void RiskHereAndAhead(BotState bot, RiskGrid grid, GlobalPosition p, float velX, float velZ, float radarAlt,
            out float here, out float ahead)
        {
            here = 0f;
            ahead = 0f;
            if (!On || grid == null || bot == null)
            {
                return;
            }
            here = AdRisk(bot, grid, p.x, p.z, radarAlt);
            ahead = AdRisk(bot, grid, p.x + velX * AheadSeconds, p.z + velZ * AheadSeconds, radarAlt);
        }

        /// <summary>
        /// The risk above which an air fight is in SAM cover for this bot: its ALR × <c>AirSamCoverAlrFactor</c>, for an interceptor at most
        /// <c>InterceptCoverLimit</c>.
        /// </summary>
        public static float Threshold(BotState bot) =>
            RiskRoutes.InterceptLimit(bot, RiskRoutes.AlrOf(bot) * RiskConfig.AirSamCoverAlrFactor.Value);

        /// <summary>
        /// Air-defence risk at a point for this bot, with its package's suppressed threats left out as for its routes. Kept on purpose
        /// (0.15.2): without the mask the escorts of a pushing package refused the enemy CAP over the target SAM and the strikers were
        /// lost to it (NUC_Package x5: 11 of 25 alive, 7 A-19s to fighters, vs 20 of 25); a package that pushes into a defended target
        /// accepts the SAM it suppresses, other SAMs still count.
        /// </summary>
        public static float AdRisk(BotState bot, RiskGrid grid, double x, double z, float radarAlt)
        {
            int band = RiskConfig.Bands.Of(radarAlt);
            RiskMask mask = RiskRoutes.MaskOf(bot);
            if (mask == null)
            {
                return grid.RiskAt(x, z, band, AdOnly);
            }
            bool was = mask.IgnoreAir;
            mask.IgnoreAir = true;
            try
            {
                return grid.RiskAt(x, z, band, mask);
            }
            finally
            {
                mask.IgnoreAir = was;
            }
        }

        private static readonly float[] EscapeRisk = new float[CoverEscape.Headings];

        /// <summary>
        /// The way out of the cover from (x, z): the heading of lowest air-defence risk, the worst of two samples along it (3 and 6 km,
        /// at the bot's band), ties away from the bandit (<paramref name="awayX"/>, <paramref name="awayZ"/>). False without a grid.
        /// </summary>
        public static bool Escape(BotState bot, RiskGrid grid, double x, double z, float radarAlt, float awayX, float awayZ, out float dirX, out float dirZ)
        {
            dirX = 0f;
            dirZ = 0f;
            if (grid == null || bot == null)
            {
                return false;
            }
            for (int i = 0; i < CoverEscape.Headings; i++)
            {
                CoverEscape.Direction(i, out float hx, out float hz);
                float near = AdRisk(bot, grid, x + hx * 3000f, z + hz * 3000f, radarAlt);
                float far = AdRisk(bot, grid, x + hx * 6000f, z + hz * 6000f, radarAlt);
                EscapeRisk[i] = near > far ? near : far;
            }
            int best = CoverEscape.Best(EscapeRisk, awayX, awayZ, 0.02f);
            if (best < 0)
            {
                return false;
            }
            CoverEscape.Direction(best, out dirX, out dirZ);
            return true;
        }

        public static bool Hot(BotState bot, FactionHQ hq, Unit target, out float risk)
        {
            risk = 0f;
            if (!On || target == null || Brain.RaidControl.IsRaidTarget(bot, target) || hq == null || !hq.TryGetKnownPosition(target, out GlobalPosition p))
            {
                return false;
            }
            return Hot(bot, RiskMap.GridOf(hq), p, target.radarAlt, out risk);
        }
    }
}

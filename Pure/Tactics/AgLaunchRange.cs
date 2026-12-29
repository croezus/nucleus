using System;

namespace Nucleus.Pure.Tactics
{
    /// <summary>
    /// Contextual A-G standoff launch discipline (0.22.5): prevents bots from firing non-cruise, non-ARAD surface missiles
    /// (e.g. Tusko-B, AGM-68) at extreme max range where enemy SAMs/CIWS have plenty of time to intercept them, when the
    /// approach corridor ahead is safe (&lt;= ALR). Anti-radiation missiles (ARAD-116), over-horizon cruise missiles
    /// (AGM-99, AShM-300, ALM-C450), and nuclear munitions are never held back.
    /// Pure C#, zero Unity dependencies.
    /// </summary>
    public static class AgLaunchRange
    {
        /// <summary>Preferred effective launch fraction of <c>maxRange</c> when the approach is safe (45%, floored at 10 km).</summary>
        public const float SafeCloseFraction = 0.45f;
        public const float MinCloseMeters = 10000f;

        /// <summary>
        /// A missile at a gun air-defence vehicle is fired from here on, m (SV5): 40-55 % hit from within 8 km, 4 % from 8-12 km. The guns
        /// themselves reach 3-5.5 km.
        /// </summary>
        public const float GunDefenceCloseMeters = 7000f;

        /// <summary>
        /// Returns <c>true</c> when the bot should hold its A-G missile shot and close a bit further for higher hit/penetration
        /// probability. <paramref name="poweredAtGunDefence"/>: a powered missile at an air-defence gun. Immediately returns <c>false</c> (fire now!) if closing would enter enemy AD cover (&gt; ALR).
        /// </summary>
        public static bool ShouldHoldForCloserShot(
            float range,
            float maxRange,
            bool isArad,
            bool isOverHorizon,
            bool isNuclear,
            bool isAirTarget,
            float riskHere,
            float riskAhead,
            float alr,
            bool poweredAtGunDefence = false)
        {
            if (isAirTarget || isArad || isOverHorizon || isNuclear || (maxRange < 12000f && !poweredAtGunDefence))
            {
                return false;
            }
            float preferred = poweredAtGunDefence
                ? GunDefenceCloseMeters
                : Math.Max(MinCloseMeters, maxRange * SafeCloseFraction);
            if (range <= preferred)
            {
                return false;
            }
            // Never force a bot to fly closer into hot enemy air defence: fire at the safe standoff edge instead.
            if (riskHere > alr * 0.85f || riskAhead > alr)
            {
                return false;
            }
            return true;
        }
    }
}

using System;

namespace Nucleus.Pure.Tactics
{
    /// <summary>
    /// Contextual A-G standoff launch discipline (0.22.5): prevents bots from firing non-cruise, non-ARAD surface missiles
    /// (e.g. Tusko-B, AGM-68) at extreme max range where enemy SAMs/CIWS have plenty of time to intercept them, when the
    /// approach corridor ahead is safe (&lt;= ALR). Anti-radiation missiles (ARAD-116), over-horizon cruise missiles
    /// (AGM-99, AShM-300, ALM-C450), and nuclear munitions are never held back by it; ARADs have a rule of their own
    /// (<see cref="ShouldCloseInWithArad"/>).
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
        /// An ARAD is fired from here on when the way is safe, m (BL1, tracker #171): 19 of 27 hit from within 25 km, 3 of 62 from beyond
        /// 40 km, because the longer flight gives the defence time to shoot it down.
        /// </summary>
        public const float DefaultAradCloseMeters = 25000f;
        /// <summary>The shooter stays this many times the range of the target's own missiles away from it.</summary>
        public const float AradSamMargin = 1.2f;
        /// <summary>With a target that forces a greater distance than this (StratoLance), closing in gains nothing.</summary>
        public const float AradMaxCloseMeters = 40000f;

        /// <summary>The distance to close in to with an ARAD, m; 0 = fire from as far as possible.</summary>
        /// <param name="closeRange">Config <c>AradCloseRange</c>, 0 = off.</param>
        /// <param name="targetSamRange">Reach of the target's own air defence. The risk map hides the target itself, so it counts here.</param>
        public static float AradCloseMeters(float closeRange, float targetSamRange)
        {
            float keepOut = Math.Max(0f, targetSamRange) * AradSamMargin;
            return closeRange <= 0f || OutrangesClosing(targetSamRange) ? 0f : Math.Max(closeRange, keepOut);
        }

        /// <summary>SP2: a radar whose own missiles reach so far that closing in gains nothing (StratoLance).</summary>
        public static bool OutrangesClosing(float targetSamRange) => targetSamRange * AradSamMargin > AradMaxCloseMeters;

        /// <summary>Whether to hold an ARAD and close in to <paramref name="closeMeters"/>: only while the risk here and ahead allows it.</summary>
        public static bool ShouldCloseInWithArad(float range, float closeMeters, float riskHere, float riskAhead, float alr)
            => closeMeters > 0f && range > closeMeters && riskHere <= alr * 0.85f && riskAhead <= alr;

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

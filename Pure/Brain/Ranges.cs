using System;
using Nucleus.Pure.Compat;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// The distance model for NO (Docs/pilot-behaviour.md §3). Everything is relative to weapon range, turn radius and speed
    /// (ROADMAP §1 scale rule); absolute metres appear only as clamps.
    /// </summary>
    public static class Ranges
    {
        /// <summary>A radar missile with more reach than this is of the heavy long-range class (AAM-36 Scimitar); the AAM-29 has 35 km, m.</summary>
        public const float LongMissileMeters = 65000f;

        public static bool IsLongMissile(float maxRange) => maxRange > LongMissileMeters;

        /// <summary>
        /// Dynamic range of a missile against a target: <c>maxRange × (1 + closure / missileSpeed)</c> (vanilla <c>InterceptViability</c>),
        /// clamped to [0.5, 1.3] × maxRange. Closure positive = closing.
        /// </summary>
        public static float Rdyn(float maxRange, float closure, float missileSpeed)
        {
            if (maxRange <= 0f)
            {
                return 0f;
            }
            float k = missileSpeed > 1f ? 1f + closure / missileSpeed : 1f;
            k = Math.Max(0.5f, Math.Min(1.3f, k));
            return maxRange * k;
        }

        /// <summary>Own launch range: Rdyn × f(skill); an interceptor against a non-fighter shoots at 0.9 regardless of skill (R4).</summary>
        public static float Rlaunch(float rdyn, float skill, bool vsNonFighter)
        {
            return rdyn * (vsNonFighter ? 0.9f : PilotSkill.LaunchFraction.At(skill));
        }

        /// <summary>
        /// Own launch range bounded by the missile's static range: <c>min(Rdyn, maxRange) × f(skill)</c>. NO's maxRange is the launch
        /// limit vanilla itself uses; head-on closure must not push the brain past it.
        /// </summary>
        public static float Rlaunch(float rdyn, float maxRange, float skill, bool vsNonFighter)
        {
            float basis = maxRange > 0f ? Math.Min(rdyn, maxRange) : rdyn;
            return Rlaunch(basis, skill, vsNonFighter);
        }

        /// <summary>
        /// Launch fraction of a counter-shot: against a hot armed bandit that already has us inside his range, shoot before
        /// going defensive without wasting missiles at extreme 95% kinematic edge where they get notched or intercepted.
        /// </summary>
        public const float CounterShotFraction = 0.85f;

        /// <summary><see cref="Rlaunch(float, float, float, bool)"/>, or the counter-shot range when <paramref name="threatened"/>.</summary>
        public static float Rlaunch(float rdyn, float maxRange, float skill, bool vsNonFighter, bool threatened)
        {
            float r = Rlaunch(rdyn, maxRange, skill, vsNonFighter);
            if (!threatened)
            {
                return r;
            }
            float basis = maxRange > 0f ? Math.Min(rdyn, maxRange) : rdyn;
            return Math.Max(r, basis * CounterShotFraction);
        }

        /// <summary>Radar missiles have their own launch fraction (V4); see <see cref="Rlaunch(float, float, float, bool, bool)"/>.</summary>
        private static float RlaunchBySeeker(float rdyn, float maxRange, float skill, bool vsNonFighter, bool threatened, bool radar,
            BalanceProfile profile = null)
        {
            if (!radar || vsNonFighter)
            {
                return Rlaunch(rdyn, maxRange, skill, vsNonFighter, threatened);
            }
            float basis = maxRange > 0f ? Math.Min(rdyn, maxRange) : rdyn;
            float fraction = (profile ?? BalanceProfile.Current).LaunchFractionRadar.At(skill);
            return basis * (threatened ? Math.Max(fraction, CounterShotFraction) : fraction);
        }

        /// <summary>A target aspect past this is running away, deg (0 = nose on us).</summary>
        public const float FleeingAspectDeg = 110f;

        /// <summary>
        /// Share of the radar launch range left against a fighter that runs away (V4): it only has to keep flying. Scimitar shots at running
        /// fighters hit 0 of 9, Scythe shots from 12 km 3 of 9.
        /// </summary>
        public static float FleeingScale(float maxRange, float hisAta, bool vsNonFighter)
        {
            if (vsNonFighter || !(hisAta > FleeingAspectDeg))
            {
                return 1f;
            }
            return IsLongMissile(maxRange) ? 0.5f : 0.75f;
        }

        /// <summary>
        /// Effective maximum A-A launch envelope (0.22.5, wider since V4): prevents routine max-range shots that get easily notched or
        /// intercepted, while preserving long-range ramjet (AAM-36 Scimitar &gt; 65 km) shots at high altitude or on large
        /// maps (Ignus / Inland &gt;= 120 km).
        /// </summary>
        public static float EffectiveMaxLaunchRange(float maxRange, float ownAlt, float mapSizeKm, bool vsNonFighter,
            bool highAltAwacsHunt = false, BalanceProfile profile = null)
        {
            if (!(maxRange > 0f))
            {
                return 0f;
            }
            if (IsLongMissile(maxRange))
            {
                float cap = maxRange * (profile ?? BalanceProfile.Current).LongMissileCap;
                if (highAltAwacsHunt && ownAlt >= 5000f)
                {
                    return cap * 0.74f;
                }
                bool longRangeRegime = mapSizeKm >= 120f || ownAlt >= 3500f;
                float frac = longRangeRegime
                    ? 0.70f
                    : (vsNonFighter ? 0.62f : 0.60f);
                return cap * frac;
            }
            if (maxRange > 20000f)
            {
                return maxRange * (vsNonFighter ? 0.95f : 0.92f);
            }
            return maxRange * (vsNonFighter ? 0.90f : 0.84f);
        }

        /// <summary>Contextual launch range capped by <see cref="EffectiveMaxLaunchRange"/> for the current altitude and map.</summary>
        public static float Rlaunch(float rdyn, float maxRange, float skill, bool vsNonFighter, bool threatened,
            float ownAlt, float mapSizeKm, bool highAltAwacsHunt = false, bool radar = false, BalanceProfile profile = null)
        {
            float r = RlaunchBySeeker(rdyn, maxRange, skill, vsNonFighter, threatened, radar, profile);
            float cap = EffectiveMaxLaunchRange(maxRange, ownAlt, mapSizeKm, vsNonFighter, highAltAwacsHunt, profile);
            return cap > 0f ? Math.Min(r, cap) : r;
        }

        /// <summary>WVR entry: 2 × turn radius + 0.5 × his IR range (clamp 3–12 km); exit = entry × 1.5.</summary>
        public static float WvrEntry(float turnRadius, float hisIrRange)
        {
            float r = 2f * Math.Max(500f, turnRadius) + 0.5f * Math.Max(0f, hisIrRange);
            return Math.Max(3000f, Math.Min(12000f, r));
        }

        public static float WvrExit(float entry) => entry * 1.5f;

        /// <summary>His missile could reach us: inside his dynamic range with his nose roughly on us.</summary>
        public static bool InHisRange(float range, float hisBestRange, float closure, float hisMissileSpeed)
        {
            return hisBestRange > 0f && range <= Rdyn(hisBestRange, closure, hisMissileSpeed);
        }

        /// <summary>Minimum abort range: <c>max(0.3 × min(hisBestRange, 60 km), his IR range) × m(skill)</c>; 0 when he has no missile.</summary>
        public static float Mar(float hisBestRange, float hisIrRange, float skill)
        {
            float cappedRadar = Math.Min(60000f, Math.Max(0f, hisBestRange));
            float basis = Math.Max(0.3f * cappedRadar, Math.Max(0f, hisIrRange));
            return basis * PilotSkill.MarFactor.At(skill);
        }

        /// <summary>Decision range: MAR + closure × 20 s.</summary>
        public static float Dor(float mar, float closure) => mar + Math.Max(0f, closure) * 20f;

        /// <summary>Commit this much outside the own launch range, to have the nose on him when it opens.</summary>
        public const float CommitLaunchMargin = 1.15f;

        /// <summary>
        /// Commit range: <c>min(own Rdyn, his Rdyn) + closure × 30 s</c> (his Rdyn 0 = unarmed → own), scaled by bravery (0.9 → 1.1),
        /// bounded by the own detection range when positive. V4: never below 1.15 × <paramref name="ownLaunch"/>, else a Scimitar carrier
        /// starts the fight at the range of his shorter missile and gives its reach away.
        /// </summary>
        public static float Commit(float ownRdyn, float hisRdyn, float closure, float bravery, float detectRange, float ownLaunch = 0f)
        {
            float basis = hisRdyn > 0f ? Math.Max(Math.Min(ownRdyn, hisRdyn), CommitLaunchMargin * ownLaunch) : ownRdyn;
            float b = bravery < 0f ? 0f : bravery > 1f ? 1f : bravery;
            float r = (basis + Math.Max(0f, closure) * 30f) * (0.9f + 0.2f * b);
            return detectRange > 0f ? Math.Min(r, detectRange) : r;
        }

        /// <summary>Pump distance: fly cold until the range has opened by 0.25 × his max range (clamped 5–14 km).</summary>
        public static float PumpOpen(float hisBestRange) => Math.Min(14000f, Math.Max(5000f, 0.25f * Math.Max(0f, hisBestRange)));

        /// <summary>Pump time bounds: Δ / opening speed, clamped 10–25 s so fast jets (Ifrit) do not extend out of the fight.</summary>
        public static float PumpSeconds(float openBy, float openingSpeed)
        {
            float t = openingSpeed > 1f ? openBy / openingSpeed : 25f;
            return Math.Max(10f, Math.Min(25f, t));
        }
    }
}

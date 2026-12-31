using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>Separation and fuel rules (ROADMAP 3b.7, restored in 0.17.0 on PilotSkill 0…4).</summary>
    public static class Separation
    {
        /// <summary>V35: he can shoot now: his nose within 45° and inside his short missile's reach (guns: 4 km).</summary>
        public static bool Threatens(float range, float hisAta, float hisIrRange) => range <= Math.Max(4000f, hisIrRange) && hisAta <= 45f;

        /// <summary>V35: he sits behind us with his nose on: leaving the fight only shows him the tail for longer.</summary>
        public static bool OnTail(float range, float ownAta, float hisAta) => range <= 4000f && ownAta >= 100f && hisAta <= 60f;

        /// <summary>
        /// V35: the ban on a new fight after an exit. It holds for one bandit (<paramref name="bannedTarget"/>), or for all (0) when the reason was not
        /// the bandit (air defence, damage, the strike task), and never for one who threatens.
        /// </summary>
        public static bool FightBanned(bool active, uint bannedTarget, uint target, bool threatens) =>
            active && !threatens && (bannedTarget == 0u || bannedTarget == target);

        /// <summary>
        /// The separation can work (BMS <c>SeparateMode</c>): he cannot bring his nose on us before we are out — we are beyond twice his turn
        /// radius and not slower than him, or he is pointing more than 90° away.
        /// </summary>
        public static bool CanSeparate(float range, float hisTurnRadius, float ownSpeed, float hisSpeed, float hisAtaToUs)
        {
            return hisAtaToUs > 90f || (range > 2f * Math.Max(500f, hisTurnRadius) && ownSpeed >= 0.95f * hisSpeed);
        }

        /// <summary>
        /// 0.17.2: while separating (e.g. unarmed striker), if a hostile fighter is hot on our six within 4.5 km and we cannot outrun it,
        /// flying straight away presents a dead-six IR/gun shot — break/weave defensively instead.
        /// </summary>
        public static bool NeedsDefensiveBreak(float range, float hisAtaToUs, float ownSpeed, float hisSpeed)
        {
            return range <= 4500f && hisAtaToUs <= 45f && ownSpeed < hisSpeed * 1.15f;
        }

        /// <summary>PC2: a bot out of air-to-air missiles that still carries weapons for ground targets flies away at most this long, s.</summary>
        public const float LoadedWinchesterSeconds = 25f;

        /// <summary>
        /// PC2: whether such a bot goes back to its task: the bandit is beyond 10 km, or beyond 7 km and not <paramref name="hot"/> (nose on us).
        /// </summary>
        public static bool LoadedWinchesterOver(float elapsed, float range, bool hot)
            => elapsed >= 6f && (range > 10000f || (range > 7000f && !hot));

        /// <summary>
        /// The fight is lost or pointless: defensive for longer than 20 + 30 × bravery s with low energy, or outnumbered and slow.
        /// Weak pilots (skill &lt; 0.5) stay until shot (FreeFalcon dogfight behaviour).
        /// </summary>
        public static bool ShouldSeparate(float skill, float bravery, float defensiveSeconds, float speedRatio, bool outnumbered)
        {
            if (PilotSkill.Clamp(skill) < 0.5f)
            {
                return false;
            }
            float b = bravery < 0f ? 0f : bravery > 1f ? 1f : bravery;
            float patience = 20f + 30f * b;
            if (defensiveSeconds > patience && speedRatio < 0.8f)
            {
                return true;
            }
            return outnumbered && speedRatio < 0.7f && b < 0.8f;
        }

        /// <summary>
        /// Fuel needed to reach a base: distance / cruise speed × burn rate (fraction per second) + reserve.
        /// </summary>
        public static float FuelNeeded(float distance, float cruiseSpeed, float burnPerSecond, float reserve)
        {
            float t = distance / Math.Max(50f, cruiseSpeed);
            return t * Math.Max(0f, burnPerSecond) + reserve;
        }

        /// <summary>Fuel state with hysteresis: 0 normal, 1 joker, 2 bingo. Leaves a state only 2 % above its threshold.</summary>
        public static int FuelState(float fuel, float bingo, float joker, int previous)
        {
            const float hysteresis = 0.02f;
            if (fuel <= bingo || (previous == 2 && fuel <= bingo + hysteresis))
            {
                return 2;
            }
            if (fuel <= joker || (previous >= 1 && fuel <= joker + hysteresis))
            {
                return 1;
            }
            return 0;
        }
    }
}

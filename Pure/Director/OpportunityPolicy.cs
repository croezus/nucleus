using System;

namespace Nucleus.Pure.Director
{
    /// <summary>One known surface target and one weapon, seen by a bot that has no task.</summary>
    public struct OpportunityInput
    {
        public float Range;
        public float WeaponRange;
        public bool IsGun;
        /// <summary>Reach of the target's own air defence, m (0 = none).</summary>
        public float AdRange;
        /// <summary>Other friendly bots that already go for it.</summary>
        public int Attackers;
        /// <summary>The bot already flies to this target.</summary>
        public bool Held;
        public float Fuel;
        /// <summary>Fuel for the way to the launch point and home from there, reserve included.</summary>
        public float FuelNeeded;
        public float MaxRange;
    }

    /// <summary>
    /// A bot without a task but with surface weapons attacks what its faction knows about instead of circling and going home. What the
    /// weapon can do to the target and the risk of the launch ring are judged by the caller (<c>TargetGate</c>); here: distance, fuel for
    /// the way there and back, no crowd on one target, and staying with a target once chosen. Also when a striker still on its way may
    /// answer an air-defence unit.
    /// </summary>
    public static class OpportunityPolicy
    {
        public const int MaxAttackers = 2;
        public const float HeldBoost = 3f;
        public const float OutrangeBoost = 1.5f;
        /// <summary>How long an air-defence unit that fired at the bot counts as its attacker, s.</summary>
        public const float ShooterMemorySeconds = 20f;
        public const float AnswerMaxOffNoseDeg = 60f;
        /// <summary>Rounds a striker keeps for its own target when it answers air defence on the way.</summary>
        public const int AnswerKeepRounds = 1;

        public static bool Allowed(in OpportunityInput i)
        {
            // The gun is for the way home: it needs the bot over the target, inside everything that defends it.
            if (i.IsGun || i.Range > i.MaxRange)
            {
                return false;
            }
            if (i.Fuel < i.FuelNeeded)
            {
                return false;
            }
            return i.Held || i.Attackers < MaxAttackers;
        }

        /// <summary>Multiplier on the target score: stay with the chosen target, prefer air defence the weapon outranges.</summary>
        public static float ScoreFactor(in OpportunityInput i)
        {
            float f = i.Held ? HeldBoost : 1f;
            if (i.AdRange > 0f && i.WeaponRange > i.AdRange * 1.1f)
            {
                f *= OutrangeBoost;
            }
            return f;
        }

        /// <summary>Distance to fly: to the launch point (80 % of the weapon's range) and from the target's surroundings home.</summary>
        public static float FlightDistance(float range, float weaponRange, float targetToBase)
        {
            return Math.Max(0f, range - 0.8f * weaponRange) + Math.Max(0f, targetToBase);
        }

        /// <summary>
        /// A striker on its way (before the push) may fire at an air-defence unit that shoots at it or covers its route, when it is already in
        /// range and roughly ahead: no detour, and at least one round stays for the task (anti-radar missiles are free to go).
        /// </summary>
        public static bool AnswerAirDefence(bool firedAtUs, bool coversRoute, float range, float weaponRange, float offNoseDeg, bool isGun, bool isArm, int rounds)
        {
            return (firedAtUs || coversRoute) && !isGun && range <= weaponRange && offNoseDeg <= AnswerMaxOffNoseDeg
                && (isArm || rounds > AnswerKeepRounds);
        }
    }
}

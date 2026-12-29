using System;

namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// Distance from a ground target at which a bot is committed to its attack: closer than that it flies straight in and the risk map no
    /// longer turns it away. A long-range anti-radar missile is launched from far out, so its carrier keeps to its route until well
    /// inside the missile's range (tracker #52: a commit radius of 1.2 x 60 km covered the whole way).
    /// </summary>
    public static class AttackCommit
    {
        public const float DefaultAradFraction = 0.6f;
        /// <summary>Anti-radar missiles with a shorter range are committed like any other weapon, m.</summary>
        public const float MinAradRange = 25000f;

        public static bool IsStandoffArad(float weaponRange, bool isArad)
        {
            return isArad && weaponRange >= MinAradRange;
        }

        /// <summary>Within this distance the target is attacked whatever the risk: the weapon's range, for a long-range ARAD a fraction of it.</summary>
        public static float Range(float weaponRange, bool isArad, float aradFraction)
        {
            return IsStandoffArad(weaponRange, isArad) ? weaponRange * aradFraction : weaponRange;
        }

        /// <summary>Within this distance the route ends and the bot flies straight in.</summary>
        public static float Terminal(float weaponRange, bool isArad, float aradFraction, float terminalMin, float terminalFactor)
        {
            return Math.Max(terminalMin, IsStandoffArad(weaponRange, isArad) ? weaponRange * aradFraction : weaponRange * terminalFactor);
        }

        /// <summary>Radius of the ring of launch points: never further from the target than the bot, which would have to turn back.</summary>
        public static float RingRadius(float weaponRange, float ringFraction, double distance)
        {
            return (float)Math.Min(weaponRange * ringFraction, distance);
        }
    }
}

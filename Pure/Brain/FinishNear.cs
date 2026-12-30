using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// An enemy without air weapons close by is shot before the bot turns to an armed one that is still far (tracker #160: a Revoker left an
    /// empty Compass at 2.4 km for an armed one at 15 km). Pure.
    /// </summary>
    public static class FinishNear
    {
        /// <summary>The near enemy is never farther than this, m.</summary>
        public const float MaxRange = 5000f;

        /// <summary>Share of the own IR launch range: a shot that needs no chase.</summary>
        public const float LaunchShare = 0.5f;

        /// <summary>How long the threat may wait, s.</summary>
        public const float MaxSeconds = 15f;

        /// <summary>The same enemy gets a new try after this long without a question about it, s.</summary>
        public const float ForgetSeconds = 30f;

        /// <summary>How far the near enemy may be, m; 0 = nothing to shoot it with.</summary>
        /// <param name="irLaunch">Own IR launch range, 0 = no IR missile.</param>
        /// <param name="gunReach">Range at which the gun is worth it, 0 = no gun ammo.</param>
        public static float Reach(float irLaunch, float gunReach) =>
            Math.Min(MaxRange, Math.Max(irLaunch * LaunchShare, gunReach));

        /// <summary>The armed enemy cannot wait: it locks us, is inside its close-fight range, or its radar missile reaches us.</summary>
        public static bool ThreatFirst(float range, float wvrEntry, bool locked, bool inHisRange, float hisBest, float hisIr) =>
            locked || range <= wvrEntry || (inHisRange && hisBest > hisIr);
    }

    /// <summary>The near enemy a bot finishes now. One missile or <see cref="FinishNear.MaxSeconds"/>, then the threat has its turn.</summary>
    public struct FinishNearState
    {
        private uint _id;
        private float _since;
        private float _askedAt;
        private bool _done;

        /// <summary>True while the bot may stay on <paramref name="id"/> although an armed enemy comes.</summary>
        public bool Allows(uint id, float range, float reach, bool missileInFlight, float now)
        {
            if (!(reach > 0f) || range > reach)
            {
                return false;
            }
            if (id != _id || now - _askedAt > FinishNear.ForgetSeconds)
            {
                _id = id;
                _since = now;
                _done = false;
            }
            _askedAt = now;
            _done |= missileInFlight || now - _since > FinishNear.MaxSeconds;
            return !_done;
        }
    }
}

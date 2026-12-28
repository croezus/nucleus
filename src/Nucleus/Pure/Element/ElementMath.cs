using System;
using Nucleus.Pure.Brain;

namespace Nucleus.Pure.Element
{
    /// <summary>Small formulas of the element level (0.18.0).</summary>
    public static class ElementMath
    {
        /// <summary>V33: a pair fights only near weapon reach (his or ours), or while a missile flies; a far contact leaves it free for the director.</summary>
        public static bool InFight(bool engaged, float range, float ownBest, float hisRdyn, bool missileOut) =>
            engaged && (missileOut || range <= 1.2f * Math.Max(ownBest, hisRdyn));

        /// <summary>Pair state: winchester (both) &gt; separated &gt; defending &gt; engaged &gt; idle.</summary>
        public static PairState StateOf(bool winch0, bool winch1, bool sep0, bool sep1, bool def0, bool def1, bool eng0, bool eng1)
        {
            if (winch0 && winch1)
            {
                return PairState.Winchester;
            }
            if (sep0 || sep1)
            {
                return PairState.Separated;
            }
            if (def0 || def1)
            {
                return PairState.Defending;
            }
            return eng0 || eng1 ? PairState.Engaged : PairState.Idle;
        }
    }
}

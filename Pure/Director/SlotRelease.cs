using System.Collections.Generic;

namespace Nucleus.Pure.Director
{
    /// <summary>What an aircraft does for its faction right now, least useful first.</summary>
    public enum SlotUse : byte
    {
        /// <summary>Already on its way to land.</summary>
        GoingHome,
        NoTask,
        /// <summary>Only filling time: a standing patrol or sweep.</summary>
        Standing,
        Cap,
        /// <summary>A strike that has not fired and is not near its target.</summary>
        UnfiredStrike,
        /// <summary>Everything else: never released.</summary>
        Needed,
    }

    /// <summary>An AI aircraft that could give its slot to a Mercator.</summary>
    public struct SlotCandidate
    {
        public uint Id;
        public SlotUse Use;
        /// <summary>In a fight, under a missile, or guiding one of its own.</summary>
        public bool Busy;
        /// <summary>Takes a whole slot (an unmanned one takes half: too little for a Mercator).</summary>
        public bool WholeSlot;
        /// <summary>The settings allow sending it home.</summary>
        public bool CanLand;
        /// <summary>$M.</summary>
        public float HullValue;
        public float Suitability;
        /// <summary>Above ground, m.</summary>
        public float Height;
        /// <summary>Nearer to an own airbase than to an enemy one.</summary>
        public bool OwnSide;
        public bool HasSeat;
    }

    public enum SlotAction : byte
    {
        None,
        Land,
        Eject,
    }

    /// <summary>What the launch decision may do for the needed laser.</summary>
    public enum SlotGrant : byte
    {
        None,
        /// <summary>The freed slot is kept for it.</summary>
        Reserved,
        /// <summary>The released aircraft still flies: one above the limit.</summary>
        OverLimit,
    }

    /// <summary>
    /// Tracker #138: all AI slots are taken and a strong laser against Piledrivers is needed. The least useful aircraft gives up its slot: it
    /// flies home and the Mercator starts one above the limit, or during a salvo the pilot of a cheap one ejects.
    /// </summary>
    public static class SlotRelease
    {
        public const float DefaultEjectMaxHull = 30f;

        /// <summary>The pilot leaves only above this height, m.</summary>
        public const float EjectMinHeight = 300f;

        public const double EjectCooldownSeconds = 120.0;

        /// <summary>The slot is kept this long; if no Mercator has started by then, something else stops it, s.</summary>
        public const double HoldSeconds = 120.0;

        /// <summary>After such a failure no other aircraft gives up its slot for this long, s.</summary>
        public const double RetrySeconds = 300.0;

        /// <summary>Index of the aircraft that gives up its slot, -1 = none.</summary>
        public static int Pick(IReadOnlyList<SlotCandidate> list, LaserNeed need, bool ejectAllowed, float ejectMaxHull, double sinceEject, out SlotAction action)
        {
            action = SlotAction.None;
            if (need == LaserNeed.None)
            {
                return -1;
            }
            if (need == LaserNeed.Salvo && ejectAllowed && sinceEject >= EjectCooldownSeconds)
            {
                int cheap = Best(list, true, ejectMaxHull);
                if (cheap >= 0)
                {
                    action = SlotAction.Eject;
                    return cheap;
                }
            }
            int home = Best(list, false, 0f);
            if (home >= 0)
            {
                action = SlotAction.Land;
            }
            return home;
        }

        private static int Best(IReadOnlyList<SlotCandidate> list, bool eject, float maxHull)
        {
            int best = -1;
            for (int i = 0; i < list.Count; i++)
            {
                SlotCandidate c = list[i];
                bool ok = eject ? MayEject(in c, maxHull) : MayLand(in c);
                if (ok && (best < 0 || LessUseful(in c, list[best])))
                {
                    best = i;
                }
            }
            return best;
        }

        public static bool MayLand(in SlotCandidate c)
            => c.WholeSlot && (c.Use == SlotUse.GoingHome || (c.Use != SlotUse.Needed && !c.Busy && c.CanLand));

        public static bool MayEject(in SlotCandidate c, float maxHull)
            => c.WholeSlot && c.Use != SlotUse.Needed && !c.Busy && c.HasSeat && c.HullValue <= maxHull && c.Height > EjectMinHeight && c.OwnSide;

        private static bool LessUseful(in SlotCandidate a, in SlotCandidate b)
        {
            if (a.Use != b.Use)
            {
                return a.Use < b.Use;
            }
            return a.HullValue != b.HullValue ? a.HullValue < b.HullValue : a.Suitability < b.Suitability;
        }

        /// <summary>
        /// While a laser is wanted: one above the limit as long as the released aircraft still flies home, else its slot is kept.
        /// <paramref name="homebound"/>: alive, without a task and not ejected.
        /// </summary>
        public static SlotGrant Grant(bool active, bool laserWanted, bool homebound)
            => !active || !laserWanted ? SlotGrant.None : homebound ? SlotGrant.OverLimit : SlotGrant.Reserved;
    }
}

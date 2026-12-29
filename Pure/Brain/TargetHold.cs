namespace Nucleus.Pure.Brain
{
    /// <summary>One air target as <see cref="TargetHold"/> sees it.</summary>
    public struct HoldTarget
    {
        public float Range;
        /// <summary>Commit range against this target (<see cref="Ranges.Commit"/>), m.</summary>
        public float Commit;
        /// <summary>The director's own target of this bot.</summary>
        public bool Assigned;
    }

    public enum HoldVerdict : byte
    {
        /// <summary>Keep the current target: it is within commit range.</summary>
        HoldCommit,
        /// <summary>Keep the current target: neither is within commit range and it is the assigned one.</summary>
        HoldAssigned,
        /// <summary>Take the offered one: the current target left the commit range.</summary>
        SwitchOutOfReach,
        /// <summary>Take the offered one: it is within commit range and much closer.</summary>
        SwitchCloser,
        /// <summary>Take the offered one: the assigned target came within commit range.</summary>
        SwitchAssigned,
    }

    /// <summary>
    /// Keeps a bot on its air target when vanilla's 5 s target choice offers another aircraft (tracker #65: an interceptor turned
    /// between a fighter at 30 km and its assigned target at 64 km every 5 s and never fired). Pure.
    /// </summary>
    public static class TargetHold
    {
        /// <summary>The current target is kept to this multiple of its commit range.</summary>
        public const float KeepMargin = 1.15f;

        /// <summary>An offered target this much closer (share of the current range) is taken at once.</summary>
        public const float CloserShare = 0.6f;

        /// <summary>The assigned target replaces another one within commit range only after this long, s.</summary>
        public const float AssignedAfterSeconds = 15f;

        public static HoldVerdict Decide(in HoldTarget current, in HoldTarget offered, float heldSeconds)
        {
            bool offeredIn = offered.Range <= offered.Commit;
            if (current.Range > current.Commit * KeepMargin)
            {
                return !offeredIn && current.Assigned && !offered.Assigned ? HoldVerdict.HoldAssigned : HoldVerdict.SwitchOutOfReach;
            }
            if (offeredIn && offered.Range < current.Range * CloserShare)
            {
                return HoldVerdict.SwitchCloser;
            }
            if (offeredIn && offered.Assigned && !current.Assigned && heldSeconds >= AssignedAfterSeconds)
            {
                return HoldVerdict.SwitchAssigned;
            }
            return HoldVerdict.HoldCommit;
        }

        public static bool Holds(HoldVerdict v) => v == HoldVerdict.HoldCommit || v == HoldVerdict.HoldAssigned;
    }
}

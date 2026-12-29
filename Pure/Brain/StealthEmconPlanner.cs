namespace Nucleus.Pure.Brain
{
    /// <summary>What a stealth pilot knows when deciding whether to emit.</summary>
    public struct StealthEmconInput
    {
        /// <summary>The live RCS (with stores) is that of a stealth aircraft.</summary>
        public bool Stealth;

        /// <summary>AWACS or stand-off jammer: its radar is part of the job.</summary>
        public bool Support;

        /// <summary>Merge, guns, WVR or guns defence.</summary>
        public bool CloseFight;

        /// <summary>The radar is held on for the point-defence laser.</summary>
        public bool LaserHold;

        /// <summary>An own radar missile in flight has no other radar to rely on.</summary>
        public bool OwnMissileNeedsRadar;

        /// <summary>The bot fights or flies to an aircraft / missile.</summary>
        public bool AirTarget;

        /// <summary>Another friendly sensor sees that air target now.</summary>
        public bool AirCovered;

        /// <summary>The bot attacks or flies to a surface target.</summary>
        public bool SurfaceTarget;

        /// <summary>The surface target is not located, and switching the radar off would also switch off the detector that can find it.</summary>
        public bool SurfaceNeedsRadar;
    }

    /// <summary>Per-bot memory of <see cref="StealthEmconPlanner"/>.</summary>
    public struct StealthEmconState
    {
        public bool Silent;
        public float WantSince;
        public float EmitSince;
        public float NextCheckAt;

        public static StealthEmconState New => new StealthEmconState
        {
            WantSince = float.NaN,
            EmitSince = float.NegativeInfinity,
            NextCheckAt = float.NegativeInfinity,
        };
    }

    /// <summary>
    /// When a stealth aircraft flies with its radar off: on a ground attack (an aircraft radar gets no return from surface units), and on
    /// the way to an air target that another friendly sensor already tracks on the datalink.
    /// </summary>
    public static class StealthEmconPlanner
    {
        public const float CheckInterval = 0.5f;

        /// <summary>The reason for silence must hold this long before the radar goes off, s.</summary>
        public const float SettleSeconds = 2f;

        /// <summary>
        /// A detection older than this is no cover, s. Longer than one scan of an aircraft radar (4 s): with less, a friendly radar that
        /// sees the target on every scan still left a gap in each of them, and the own radar went on and off (tracker #44).
        /// </summary>
        public const float CoverFreshSeconds = 4.5f;

        /// <summary>
        /// Settling time for silence on the strength of another sensor, s. Longer than <see cref="CoverFreshSeconds"/>, so a single
        /// detection is never enough: the other sensor must have seen the target again.
        /// </summary>
        public const float CoverSettleSeconds = 5f;

        public const float DefaultMinOnSeconds = 6f;

        public const string NotStealth = "not_stealth";
        public const string SupportRole = "support";
        public const string CloseFight = "close_fight";
        public const string Laser = "laser";
        public const string OwnMissile = "own_missile";
        public const string AirUncovered = "air_uncovered";
        public const string AirDatalink = "air_datalink";
        public const string SurfaceSearch = "surface_search";
        public const string Surface = "surface_attack";
        public const string NoTarget = "no_target";

        /// <summary>Whether the radar should be off now, before any timing.</summary>
        public static bool WantsSilence(in StealthEmconInput s, out string reason)
        {
            reason = !s.Stealth ? NotStealth
                : s.Support ? SupportRole
                : s.CloseFight ? CloseFight
                : s.LaserHold ? Laser
                : s.OwnMissileNeedsRadar ? OwnMissile
                : s.AirTarget ? (s.AirCovered ? AirDatalink : AirUncovered)
                : s.SurfaceTarget ? (s.SurfaceNeedsRadar ? SurfaceSearch : Surface)
                : NoTarget;
            return ReferenceEquals(reason, AirDatalink) || ReferenceEquals(reason, Surface);
        }

        /// <summary>
        /// One check. The radar comes back at once; it goes off only after <see cref="SettleSeconds"/>
        /// (<see cref="CoverSettleSeconds"/> towards an air target) of a steady reason and <paramref name="minOnSeconds"/> of emitting. True when <see cref="StealthEmconState.Silent"/> changed.
        /// </summary>
        public static bool Step(ref StealthEmconState st, in StealthEmconInput s, float now, float minOnSeconds, out string reason)
        {
            if (!WantsSilence(in s, out reason))
            {
                st.WantSince = float.NaN;
                if (!st.Silent)
                {
                    return false;
                }
                st.Silent = false;
                st.EmitSince = now;
                return true;
            }
            if (st.Silent)
            {
                return false;
            }
            if (float.IsNaN(st.WantSince))
            {
                st.WantSince = now;
            }
            float settle = ReferenceEquals(reason, AirDatalink) ? CoverSettleSeconds : SettleSeconds;
            if (now - st.WantSince < settle || now - st.EmitSince < minOnSeconds)
            {
                return false;
            }
            st.Silent = true;
            return true;
        }
    }
}

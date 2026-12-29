using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// Modes of the pilot brain (ROADMAP phase 3b.1), in priority order: a lower value wins (F4 <c>AddMode</c>).
    /// <c>Delegate</c> = vanilla flies this tick (air-to-ground attacks and anything the brain does not cover).
    /// </summary>
    public enum BrainMode : byte
    {
        GunsDefence,
        MissileDefeat,
        /// <summary>Pre-warning defence: assumed shot (crank / notch) or a spike with no known emitter (beam).</summary>
        Threat,
        /// <summary>Disengaging from a fight: winchester, bingo fuel, or lost fight (0.17.0).</summary>
        Separate,
        Merge,
        Guns,
        Wvr,
        /// <summary>Supporting an own radar missile in mid-course (crank / pursuit until pitbull, 0.17.0).</summary>
        MissileEngage,
        /// <summary>Beyond visual range profile machine (wall / skate / offset / crank-notch / defensive, 0.17.0).</summary>
        Bvr,
        /// <summary>High-altitude stealth stratobombing profile (climb / cruise / dive / egress).</summary>
        Stratobomb,
        /// <summary>No fight: the brain flies the route, the station or the long way to a target (<see cref="NavigatePolicy"/>).</summary>
        Navigate,
        /// <summary>No air fight and no defence: vanilla flies (ground attack run, RTB).</summary>
        Delegate,
    }

    public static class BrainModes
    {
        public const int Count = 12;

        private static readonly string[] Names =
        {
            "guns_defence", "missile_defeat", "threat", "separate", "merge", "guns", "wvr", "missile_engage", "bvr", "stratobomb", "navigate", "delegate",
        };

        private static readonly string[] DisplayNames =
        {
            "Guns Defence", "Evading Missile", "Defending", "Disengaging", "Merging", "Using Guns", "Dogfighting", "Supporting", "BVR", "Stratobombing", "Navigating", null,
        };

        public static string Name(BrainMode m) => (int)m < Names.Length ? Names[(int)m] : "?";

        public static string Name(int m) => m >= 0 && m < Names.Length ? Names[m] : "-";

        /// <summary>Human-readable label for the game HUD (<c>PilotBaseState.stateDisplayName</c>); null for <see cref="BrainMode.Delegate"/>.</summary>
        public static string DisplayName(BrainMode m) => (int)m < DisplayNames.Length ? DisplayNames[(int)m] : null;

        /// <summary>Defensive modes are pre-empted only by a higher defensive mode.</summary>
        public static bool IsDefensive(BrainMode m) => m == BrainMode.GunsDefence || m == BrainMode.MissileDefeat || m == BrainMode.Threat;

        /// <summary>Fighting, defending or breaking off, as opposed to plain flying (<see cref="BrainMode.Navigate"/>, <see cref="BrainMode.Delegate"/>).</summary>
        public static bool IsFighting(BrainMode m) => m != BrainMode.Navigate && m != BrainMode.Delegate;

        /// <summary>
        /// Map label of a route the bot does not fly now because it fights or defends itself: "ROUTE PAUSED: BVR > Q-4D Hammerhead".
        /// Null when the mode flies the route. <paramref name="target"/> may be null, empty or "-".
        /// </summary>
        public static string RoutePauseLabel(BrainMode m, string target)
        {
            if (!IsFighting(m))
            {
                return null;
            }
            string label = "ROUTE PAUSED: " + (DisplayName(m) ?? Name(m));
            return string.IsNullOrEmpty(target) || target == "-" ? label : label + " > " + target;
        }

        public static int Bit(BrainMode m) => 1 << (int)m;

        /// <summary>"wvr+guns" from a candidate mask (trace and overlay; allocates, call only when writing an event).</summary>
        public static string MaskNames(int mask)
        {
            if (mask == 0)
            {
                return "";
            }
            string s = null;
            for (int i = 0; i < Count; i++)
            {
                if ((mask & (1 << i)) != 0)
                {
                    s = s == null ? Names[i] : s + "+" + Names[i];
                }
            }
            return s ?? "";
        }
    }

    /// <summary>Hysteresis rules of the arbiter.</summary>
    public struct ArbiterTuning
    {
        /// <summary>A non-defensive mode is kept at least this long before a lower or equal-rank switch, s.</summary>
        public float MinDwellSeconds;

        /// <summary>A mode that stopped proposing itself keeps the bot for this long (the mode's own exit hysteresis covers the rest), s.</summary>
        public float GraceSeconds;

        public static ArbiterTuning Default => new ArbiterTuning { MinDwellSeconds = 1.5f, GraceSeconds = 1.5f };
    }

    /// <summary>
    /// Mode arbitration (F4 <c>AddMode</c> / <c>ResolveModeConflicts</c>): each check proposes a candidate, the highest priority wins.
    /// Rules on top:
    /// <list type="bullet">
    /// <item>a defensive mode (guns defence, missile defeat, threat) is pre-empted only by a higher defensive mode, never by an offensive one;</item>
    /// <item>switching down to a lower-priority mode waits until the current mode has run for <see cref="ArbiterTuning.MinDwellSeconds"/>,
    /// unless the current mode is no longer proposed at all (it has nothing to do);</item>
    /// <item>switching up to a higher-priority mode is immediate;</item>
    /// <item>WVR that stops proposing itself is held for <see cref="DogfightGraceSeconds"/> before the fight ends, when the caller allows it (V6);</item>
    /// <item>no permanent lock (no F4 sticky Bugout).</item>
    /// </list>
    /// Candidates are a bit mask (<see cref="BrainModes.Bit"/>); <see cref="BrainMode.Delegate"/> is always available.
    /// </summary>
    public sealed class ModeArbiter
    {
        /// <summary>V6: how long WVR survives a dropout of its own candidate, s.</summary>
        public const double DogfightGraceSeconds = 1.0;

        /// <summary>Last tick on which the current mode proposed itself.</summary>
        private double _lastProposedAt = double.NegativeInfinity;

        public BrainMode Current { get; private set; } = BrainMode.Delegate;

        public double EnteredAt { get; private set; } = double.NegativeInfinity;

        /// <summary>Candidates that lost at the last switch (for the trace).</summary>
        public int LastLosers { get; private set; }

        public int Switches { get; private set; }

        public void Reset(BrainMode mode, double now)
        {
            Current = mode;
            EnteredAt = now;
            _lastProposedAt = now;
            LastLosers = 0;
        }

        /// <summary>
        /// Picks the mode for this tick. Returns true when the mode changed (then <see cref="LastLosers"/> holds the other candidates).
        /// <paramref name="holdDogfight"/>: the bandit is still there and the pilot may fight, so a short WVR dropout does not end the fight.
        /// </summary>
        public bool Resolve(int candidates, double now, in ArbiterTuning tuning, out BrainMode previous, bool holdDogfight = false)
        {
            previous = Current;
            candidates |= BrainModes.Bit(BrainMode.Delegate);
            BrainMode best = Highest(candidates);
            bool currentProposed = (candidates & BrainModes.Bit(Current)) != 0;
            if (currentProposed)
            {
                _lastProposedAt = now;
            }
            if (best == Current)
            {
                return false;
            }
            if (holdDogfight && Current == BrainMode.Wvr && !BrainModes.IsFighting(best) && now - _lastProposedAt < DogfightGraceSeconds)
            {
                return false;
            }
            if (Current == BrainMode.Bvr && best == BrainMode.MissileEngage && now - EnteredAt < tuning.MinDwellSeconds)
            {
                // 0.20.3: both are offensive BVR modes flown by BvrMode.Fly — respect MinDwell to prevent Bvr <-> MissileEngage flip-flop.
                return false;
            }
            if (best > Current && currentProposed)
            {
                // Going down while the current mode still has work: keep it for the dwell time.
                if (BrainModes.IsDefensive(Current) || now - EnteredAt < tuning.MinDwellSeconds)
                {
                    return false;
                }
            }
            if (best > Current && !currentProposed && BrainModes.IsDefensive(Current) && now - EnteredAt < tuning.GraceSeconds)
            {
                return false;
            }
            Current = best;
            EnteredAt = now;
            _lastProposedAt = now;
            LastLosers = candidates & ~BrainModes.Bit(best);
            Switches++;
            return true;
        }

        public static BrainMode Highest(int candidates)
        {
            for (int i = 0; i < BrainModes.Count; i++)
            {
                if ((candidates & (1 << i)) != 0)
                {
                    return (BrainMode)i;
                }
            }
            return BrainMode.Delegate;
        }
    }

    /// <summary>A threshold with separate enter and exit values (hysteresis), e.g. WVR entry 8 km / exit 12 km.</summary>
    public struct Hysteresis
    {
        public bool On;

        /// <summary>On when <paramref name="value"/> ≤ <paramref name="enter"/>, off when it rises above <paramref name="exit"/> (enter ≤ exit).</summary>
        public bool Below(float value, float enter, float exit)
        {
            if (float.IsNaN(value))
            {
                On = false;
                return false;
            }
            On = On ? value <= Math.Max(enter, exit) : value <= enter;
            return On;
        }
    }
}

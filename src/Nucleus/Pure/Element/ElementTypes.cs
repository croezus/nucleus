using Nucleus.Pure.Brain;

namespace Nucleus.Pure.Element
{
    /// <summary>When free bots form two-ship pairs (0.18.0: selective, not forced on every sortie).</summary>
    public enum PairingMode : byte
    {
        /// <summary>Compatible nearby A-A fighters (within PairRadius and speed class) plus Director packages.</summary>
        Auto,
        /// <summary>Only bots belonging to the same Director package (e.g. strike-package escorts, CAP pairs) pair; free sorties fly solo.</summary>
        PackageOnly,
    }

    /// <summary>
    /// Two-ship BVR profiles (ROADMAP phase 6, pilot-behaviour §5): the 2-ship branch of the BMS profiles. The lead picks one per
    /// contact group; each slot flies the brain's own primitives (commit, crank, offset, notch, pump, press).
    /// </summary>
    public enum PairProfile : byte
    {
        None,
        /// <summary><c>level1a</c>: both commit, both shoot (weak lead, interceptor vs non-fighter).</summary>
        Wall,
        /// <summary><c>level2a</c> / <c>level3b</c>: the shooter shoots and supports, the cover cranks; both pump, then recommit.</summary>
        Skate,
        /// <summary><c>level3a</c> (<c>SingleSideOffset</c>): both offset to one side of his azimuth, then shooter / cover.</summary>
        Offset,
        /// <summary><c>level2c</c> / <c>level3c</c>: the slots split to opposite sides, then both commit; a spiked slot notches.</summary>
        Pincer,
        /// <summary>2-ship grinder: the shooter shoots and pumps, the cover takes over as shooter; the slots alternate.</summary>
        Grinder,
        /// <summary><c>PDefensive</c>: defensive pair pursues at most 15 s, pumps when hot; the cover never commits.</summary>
        Defensive,
    }

    /// <summary>What a slot does with its weapons inside the profile.</summary>
    public enum Tactic : byte
    {
        Shooter,
        /// <summary>Holds fire (unless threatened or the shooter cannot shoot) and keeps the bandit tracked from the far side.</summary>
        Cover,
    }

    /// <summary>Pair state (ready for Director integration in Stage 5).</summary>
    public enum PairState : byte
    {
        Idle,
        Engaged,
        Defending,
        Winchester,
        Separated,
    }

    /// <summary>
    /// The element → pilot contract (ROADMAP §2 <c>ElementTask</c>): the slot's BVR step, its weapons tactic, its sorted target,
    /// and an optional WVR Clear-Six help target.
    /// </summary>
    public struct ElementTask
    {
        public bool Valid;
        public PairProfile Profile;
        public BvrStep Step;
        public Tactic Tactic;

        /// <summary>The slot's bandit from the sort (0 = none).</summary>
        public uint TargetId;

        /// <summary>0.18.0: enemy chasing a partner or nearby friendly striker dead-six (0 = none).</summary>
        public uint HelpTargetId;

        /// <summary>Mission time the step's timer runs out (0 = untimed).</summary>
        public float Until;

        /// <summary>Crank / offset / notch side: +1 = right of the bearing to the bandit, −1 = left.</summary>
        public float Side;

        /// <summary>Offset step: distance of the offset point beside the bandit, m (0 = the solo default).</summary>
        public float OffsetMeters;

        /// <summary>Offset step of a pincer split: fly this many degrees off the bearing (0 = use <see cref="OffsetMeters"/>).</summary>
        public float SplitDeg;

        /// <summary>A cover may shoot now (the shooter is defending, winchester or not engaged).</summary>
        public bool CoverMayShoot;

        public float IssuedAt;
    }

    public static class ElementNames
    {
        private static readonly string[] Profiles = { "none", "wall", "skate", "offset", "pincer", "grinder", "defensive" };
        private static readonly string[] PairProfiles = { "pair_none", "pair_wall", "pair_skate", "pair_offset", "pair_pincer", "pair_grinder", "pair_defensive" };
        private static readonly string[] Tactics = { "shooter", "cover" };
        private static readonly string[] States = { "idle", "engaged", "defending", "winchester", "separated" };

        public static string Profile(PairProfile p) => Pick(Profiles, (int)p);

        /// <summary>"pair_skate": the profile name the brain shows while it flies an element task.</summary>
        public static string PairName(PairProfile p) => Pick(PairProfiles, (int)p);

        public static string Name(Tactic t) => Pick(Tactics, (int)t);

        public static string Name(PairState s) => Pick(States, (int)s);

        private static string Pick(string[] names, int i) => i >= 0 && i < names.Length ? names[i] : "?";
    }
}

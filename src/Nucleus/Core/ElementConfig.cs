using BepInEx.Configuration;
using Nucleus.Pure.Element;

namespace Nucleus.Core
{
    /// <summary>
    /// Config of Stage 3 (0.18.0): selective two-ship elements, WVR Clear-Six ally protection, and universal friendly-fire guard.
    /// All switches apply live.
    /// </summary>
    internal static class ElementConfig
    {
        public static ConfigEntry<bool> Enabled;
        public static ConfigEntry<PairingMode> Pairing;
        public static ConfigEntry<float> PairRadius;
        public static ConfigEntry<float> MaxSpeedDiff;
        public static ConfigEntry<float> BreakRadius;
        public static ConfigEntry<float> BreakSeconds;
        public static ConfigEntry<float> RegroupSeconds;
        public static ConfigEntry<float> TickSeconds;

        public static ConfigEntry<float> GroupRadius;

        public static ConfigEntry<bool> Offset;
        public static ConfigEntry<bool> Pincer;
        public static ConfigEntry<bool> Grinder;
        public static ConfigEntry<float> PincerSplitDeg;
        public static ConfigEntry<float> PincerSplitSeconds;
        public static ConfigEntry<float> NotchSeconds;
        public static ConfigEntry<bool> CoverHoldsFire;
        public static ConfigEntry<bool> LatchOrders;

        public static ConfigEntry<bool> WvrClearSix;
        public static ConfigEntry<float> ClearSixRange;
        public static ConfigEntry<bool> FriendlyFireGuard;

        public static void Bind(ConfigFile cfg)
        {
            const string s = "Element";
            Enabled = cfg.Bind(s, "Enabled", true,
                "Stage 3 (0.18.0): selective two-ship elements (BVR profiles, target sort, shooter/cover) and ally support. Needs Brain.Enabled.");
            Pairing = cfg.Bind(s, "PairingMode", PairingMode.Auto,
                "Auto = pair compatible nearby A-A fighters (and future Director packages), leaving pure strikers/scattered sorties solo. "
                + "PackageOnly = only Director packages form 2-ships; all free sorties fly solo.");
            PairRadius = cfg.Bind(s, "PairRadiusMeters", 8000f,
                "Auto mode: two free compatible A-A fighters within this distance form a pair (tighter than 15 km so scattered sorties stay solo).");
            MaxSpeedDiff = cfg.Bind(s, "MaxSpeedDiffMps", 120f,
                "Auto mode: max top-speed difference between two free fighters to pair (m/s).");
            BreakRadius = cfg.Bind(s, "BreakRadiusMeters", 35000f,
                "A pair breaks when its members are farther apart than this for BreakSeconds.");
            BreakSeconds = cfg.Bind(s, "BreakSeconds", 30f, "How long a pair may stay beyond BreakRadiusMeters before it breaks, s.");
            RegroupSeconds = cfg.Bind(s, "RegroupSeconds", 5f, new ConfigDescription("Pairing pass interval, s.", new AcceptableValueRange<float>(1f, 60f)));
            TickSeconds = cfg.Bind(s, "TickSeconds", 0.5f, new ConfigDescription("Profile step interval per pair, s.", new AcceptableValueRange<float>(0.1f, 5f)));

            const string sort = "Element.Sort";
            GroupRadius = cfg.Bind(sort, "GroupRadiusMeters", 10000f, "Bandits within this distance of the pair's primary contact form one group for the sort.");

            const string p = "Element.Profiles";
            Offset = cfg.Bind(p, "Offset", true, "Allow the single-side offset (level3a).");
            Pincer = cfg.Bind(p, "Pincer", true, "Allow the pincer (level2c / 3c): slots split to opposite sides, then both commit.");
            Grinder = cfg.Bind(p, "Grinder", true, "Allow the 2-ship grinder: shooter and cover alternate (shoot, pump, the other takes over).");
            PincerSplitDeg = cfg.Bind(p, "PincerSplitDeg", 50f,
                new ConfigDescription("Pincer: each slot flies this far off the bearing to the bandit.", new AcceptableValueRange<float>(20f, 80f)));
            PincerSplitSeconds = cfg.Bind(p, "PincerSplitSeconds", 25f, "Pincer / offset: max split duration, s.");
            NotchSeconds = cfg.Bind(p, "NotchSeconds", 10f, "Pincer: a slot spiked by a hot bandit outside MAR notches this long, s.");
            CoverHoldsFire = cfg.Bind(p, "CoverHoldsFire", true,
                "The cover holds its missiles unless threatened or the shooter cannot shoot (shoot-look across the pair).");
            LatchOrders = cfg.Bind(p, "LatchWhileDefending", true,
                "A defending slot answers 'unable': its step and target orders are latched and applied after its defence.");

            const string sup = "Element.Support";
            WvrClearSix = cfg.Bind(sup, "WvrClearSix", true,
                "0.18.0: free A-A fighters (paired or solo) prioritize clearing a hostile fighter off a partner's or nearby friendly striker's six.");
            ClearSixRange = cfg.Bind(sup, "ClearSixRangeMeters", 8000f,
                "Max distance to a friendly in trouble to break off and clear its six, m.");
            FriendlyFireGuard = cfg.Bind(sup, "FriendlyFireGuard", true,
                "0.18.0: block A-A missile launches when a friendly aircraft lies in the line of fire (<= 10 deg) or within 350 m of an IR target.");
        }

        public static bool On => Enabled != null && Enabled.Value && BrainConfig.On;

        public static MachineTuning Tuning => new MachineTuning
        {
            PincerSplitDeg = PincerSplitDeg.Value,
            PincerSplitSeconds = PincerSplitSeconds.Value,
            NotchSeconds = NotchSeconds.Value,
            WingOffsetExtra = 1500f,
            DefensivePursuitSeconds = 15f,
            LatchOrders = LatchOrders.Value,
        };
    }
}

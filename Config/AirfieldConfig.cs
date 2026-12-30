using BepInEx.Configuration;

namespace Nucleus.Core
{
    /// <summary>Config of Stage 5b (0.20.1): runway deadlock sanitization and multi-ship formation takeoffs / landings.</summary>
    internal static class AirfieldConfig
    {
        public static ConfigEntry<bool> SanitizeRunways;
        public static ConfigEntry<bool> TaxiCenterlineFix;
        public static ConfigEntry<bool> TakeoffDirectionFix;
        public static ConfigEntry<bool> TakeoffAbort;
        public static ConfigEntry<float> QueueTimeoutSeconds;
        public static ConfigEntry<bool> KeepTaxiwaysClear;
        public static ConfigEntry<bool> QuickTakeoff;
        public static ConfigEntry<bool> QuickTakeoffFromRunway;
        public static ConfigEntry<float> QuickTakeoffMinSaving;
        public static ConfigEntry<bool> QuickLanding;
        public static ConfigEntry<bool> ShortRunways;
        public static ConfigEntry<bool> BounceGuard;
        public static ConfigEntry<bool> GoAroundLimit;
        public static ConfigEntry<bool> StableApproach;
        public static ConfigEntry<bool> FlareFix;
        public static ConfigEntry<bool> RolloutFix;
        public static ConfigEntry<bool> FormationTakeoff;
        public static ConfigEntry<bool> FormationLanding;
        public static ConfigEntry<int> MaxFormationTakeoff;
        public static ConfigEntry<float> WingtipClearanceMeters;
        public static ConfigEntry<float> RunwayEdgeMarginMeters;
        public static ConfigEntry<float> EchelonStaggerSeconds;

        public static void Bind(ConfigFile cfg)
        {
            const string s = "Airfield";
            SanitizeRunways = cfg.Bind(s, "SanitizeRunways", true,
                "0.20.1: evict airborne, destroyed, or stuck aircraft from vanilla Airbase.Runway takeoffQueue and landingList so airbases never deadlock in 'waiting for takeoff clearance'.");
            TaxiCenterlineFix = cfg.Bind(s, "TaxiCenterlineFix", true,
                "Keep taxiing AI aircraft on the yellow taxiway centerline with tight cornering and safe turn speeds so they do not cut across dirt exiting revetments.");
            TakeoffDirectionFix = cfg.Bind(s, "TakeoffDirectionFix", true,
                "A bot lined up at one end of a runway whose takeoff was assigned in the other direction (the game reuses the direction of the last aircraft for 30 s) takes off along the runway instead of off its end. A bot also keeps the runway it taxied to when the game offers a crossing one, and waits while another bot takes off from the other end.");
            TakeoffAbort = cfg.Bind(s, "TakeoffAbort", true,
                "A bot plane that has rolled off the runway too slow to fly and gains no speed for 15 s closes the throttle and brakes, instead of driving across country at full throttle.");
            QueueTimeoutSeconds = cfg.Bind(s, "QueueTimeoutSeconds", 45f,
                new ConfigDescription("Seconds a stationary aircraft may hold the head of a free runway's takeoffQueue outside AIPilotTakeoffState before being evicted. Waiting for a landing or another takeoff does not count.",
                    new AcceptableValueRange<float>(15f, 300f)));
            KeepTaxiwaysClear = cfg.Bind(s, "KeepTaxiwaysClear", true,
                "Self-propelled artillery at an own airbase drives off taxiways and runways before it opens fire. The game lets it stop and fire where it leaves the road, and planes cannot pass it. Not for vehicles on hold or under a player's order.");
            QuickTakeoff = cfg.Bind(s, "QuickTakeoff", true,
                "A bot plane takes off from the nearest straight that is long enough for its type and weight, a taxiway for example, instead of driving to the start of the runway and queueing. It looks for buildings, vehicles and other aircraft first, and pulls the nose up early.");
            QuickTakeoffFromRunway = cfg.Bind(s, "QuickTakeoffFromRunway", true,
                "Quick takeoffs also from the middle of a runway, where the taxiway meets it, when the rest of the runway is long enough.");
            QuickTakeoffMinSaving = cfg.Bind(s, "QuickTakeoffMinSaving", 5f,
                new ConfigDescription("Seconds of taxiing and waiting in the queue a quick takeoff must save; with less the bot uses the runway as usual.",
                    new AcceptableValueRange<float>(0f, 300f)));
            QuickLanding = cfg.Bind(s, "QuickLanding", true,
                "A bot plane that has touched down turns off the runway onto level grass, stops there and the crew leaves; the aircraft goes back to stock. Without a good place it taxis in as usual. Not on ships, not for vertical landings and not with cargo.");
            ShortRunways = cfg.Bind(s, "ShortRunways", true,
                "A bot jet lands at the nearest own airbase whose runway is long enough to land on (1000 m and more, by its landing speed). The game asks for the take-off distance, 1200 m for most jets, and sends them past nearer airbases. Heavy aircraft and vertical landings as in the game.");
            BounceGuard = cfg.Bind(s, "BounceGuard", true,
                "0.20.2: prevent vanilla AIPilotLandingState.TouchedDown from aborting a landing on a small gear bounce (<= 5 m AGL over the runway, e.g. FS-20 Vortex).");
            GoAroundLimit = cfg.Bind(s, "GoAroundLimit", true,
                "A bot plane whose landing was aborted tries again after 20 s (60 s when very slow). The game waits until it is faster than its corner speed, so an aircraft that cannot reach it flies straight on, off the map.");
            StableApproach = cfg.Bind(s, "StableApproach", true,
                "A bot plane that is far off the centreline, diving or banking hard 6-10 s before the touchdown point goes around (twice per flight at most) instead of hitting the runway. Not when damaged, low on fuel, or landing on a ship.");
            FlareFix = cfg.Bind(s, "FlareFix", true,
                "A bot plane that reaches the runway too high or climbing is flared by height. The game's flare aims such an aircraft below the runway.");
            RolloutFix = cfg.Bind(s, "RolloutFix", true,
                "A bot plane keeps its nose along the ground after the touchdown and brakes only on its wheels. The game holds the nose up at first, so a heavy plane leaves the ground again, and pushes it down later on a rising runway. Not for vertical landings, ships and arrestor wires.");
            FormationTakeoff = cfg.Bind(s, "FormationTakeoff", true,
                "0.20.1: allow compatible aircraft to take off together in echelon / side-by-side lanes computed from runway width and aircraft radius (land runways only, never carriers/ski-jumps).");
            FormationLanding = cfg.Bind(s, "FormationLanding", false,
                "0.20.1: allow non-VTOL pairs to use offset runway lanes on rollout (off by default: vanilla StabilizedApproach glideslope PID fights lateral offsets on final).");
            MaxFormationTakeoff = cfg.Bind(s, "MaxFormationTakeoff", 4,
                new ConfigDescription("Maximum aircraft cleared in one simultaneous echelon takeoff wave on a land runway.",
                    new AcceptableValueRange<int>(1, 6)));
            WingtipClearanceMeters = cfg.Bind(s, "WingtipClearanceMeters", 5f,
                new ConfigDescription("Minimum wingtip-to-wingtip safety clearance between side-by-side runway lanes, m.",
                    new AcceptableValueRange<float>(1f, 30f)));
            RunwayEdgeMarginMeters = cfg.Bind(s, "RunwayEdgeMarginMeters", 2.5f,
                new ConfigDescription("Safety margin kept from each edge of the runway, m.",
                    new AcceptableValueRange<float>(0f, 15f)));
            EchelonStaggerSeconds = cfg.Bind(s, "EchelonStaggerSeconds", 2.0f,
                new ConfigDescription("Takeoff roll stagger delay per formation slot behind lead, s.",
                    new AcceptableValueRange<float>(0.5f, 10f)));
        }

        public static bool SanitizeOn => SanitizeRunways != null && SanitizeRunways.Value;
        public static bool QuickTakeoffOn => QuickTakeoff != null && QuickTakeoff.Value;
        public static bool QuickLandingOn => QuickLanding != null && QuickLanding.Value;
        public static bool TaxiFixOn => TaxiCenterlineFix != null && TaxiCenterlineFix.Value;
        public static bool ShortRunwaysOn => ShortRunways != null && ShortRunways.Value;
        public static bool BounceGuardOn => BounceGuard != null && BounceGuard.Value;
        public static bool StableApproachOn => StableApproach != null && StableApproach.Value;
        public static bool FlareFixOn => FlareFix != null && FlareFix.Value;
        public static bool RolloutFixOn => RolloutFix != null && RolloutFix.Value;
        public static bool TakeoffOn => FormationTakeoff != null && FormationTakeoff.Value;
        public static bool LandingOn => FormationLanding != null && FormationLanding.Value;
    }
}

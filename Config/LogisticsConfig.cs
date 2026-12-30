using BepInEx.Configuration;
using Nucleus.Pure.Logistics;

namespace Nucleus.Core
{
    /// <summary>Config for AI logistics, a part of the AI Director (<see cref="DirectorConfig"/> is its master switch): airbase repair (M12 Jackknife), airbase AD setup, hold-position AD replacement, and Stratolance radar recovery.</summary>
    internal static class LogisticsConfig
    {
        public static ConfigEntry<bool> Enabled;
        public static ConfigEntry<float> TickSeconds;
        public static ConfigEntry<float> MaxMsPerFrame;
        public static ConfigEntry<bool> AirbaseRepair;
        public static ConfigEntry<int> MaxJackknivesPerAirbase;
        public static ConfigEntry<bool> AirbaseAd;
        public static ConfigEntry<bool> AdTerrainView;
        public static ConfigEntry<int> TargetAirbaseAdCount;
        public static ConfigEntry<float> AirbaseAdRadiusMeters;
        public static ConfigEntry<bool> HoldAdReplace;
        public static ConfigEntry<float> HoldAdReplaceCooldownSeconds;
        public static ConfigEntry<float> HoldAdSlotExpireSeconds;
        public static ConfigEntry<float> HoldAdEnemyClearMeters;
        public static ConfigEntry<bool> StratolanceRadar;
        public static ConfigEntry<bool> GroundDispatch;
        public static ConfigEntry<bool> DepotRouting;
        public static ConfigEntry<float> MaxGroundDriveMeters;
        public static ConfigEntry<bool> AirTransport;
        public static ConfigEntry<bool> LandSupply;
        public static ConfigEntry<bool> NavalSupply;
        public static ConfigEntry<bool> DirectorDeployments;
        public static ConfigEntry<bool> SituationPriorities;
        public static ConfigEntry<bool> MixedCargoPackages;
        public static ConfigEntry<bool> VanillaHeloRiskRouting;
        public static ConfigEntry<bool> OwnAirbasePadDrop;
        public static ConfigEntry<float> MinAirdropAltMeters;
        public static ConfigEntry<bool> EmergencyDrop;
        public static ConfigEntry<bool> TransportLanding;
        public static ConfigEntry<bool> AirbaseArtillery;
        public static ConfigEntry<bool> AirbaseCapture;
        public static ConfigEntry<float> MinTransportRunwayMeters;
        public static ConfigEntry<bool> FieldLanding;
        public static ConfigEntry<bool> FieldLandingHilltops;
        public static ConfigEntry<bool> AdOutposts;
        public static ConfigEntry<int> MaxAdOutposts;
        public static ConfigEntry<bool> RearmShuttle;
        public static ConfigEntry<float> RearmShuttleMaxMeters;
        public static ConfigEntry<bool> FieldRearm;
        public static ConfigEntry<bool> FieldRearmVtol;
        public static ConfigEntry<float> FieldRearmMinSavedSeconds;

        public const string Section = "Director.Logistics";

        /// <summary>The section until config version 40; <see cref="ConfigMigrations"/> moves its saved values.</summary>
        public const string OldSection = "Logistics";

        public static void Bind(ConfigFile cfg)
        {
            const string s = Section;
            Enabled = cfg.Bind(s, "Enabled", true,
                "Logistics of the AI Director (airbase repair with M12 Jackknives, airbase AD setup, hold-position AD replacement, Stratolance radar recovery). "
                + "Runs only while Director.Enabled is on, for the factions in Director.Factions.");
            TickSeconds = cfg.Bind(s, "TickSeconds", 5f,
                new ConfigDescription("Logistics evaluation interval per faction, s.", new AcceptableValueRange<float>(2f, 60f)));
            MaxMsPerFrame = cfg.Bind(s, "MaxMsPerFrame", 1f,
                new ConfigDescription("Time a logistics tick may take per rendered frame, ms (more with time acceleration). The rest goes on in the "
                    + "next frames; the other faction waits its turn.", new AcceptableValueRange<float>(0.1f, 50f)));
            AirbaseRepair = cfg.Bind(s, "AirbaseRepair", true,
                "Airlift M12 Jackknives to damaged or destroyed buildings at owned land airbases.");
            MaxJackknivesPerAirbase = cfg.Bind(s, "MaxJackknivesPerAirbase", 2,
                new ConfigDescription("Maximum live friendly M12 Jackknives per damaged airbase.", new AcceptableValueRange<int>(1, 4)));
            AirbaseAd = cfg.Bind(s, "AirbaseAd", true,
                "Deploy air-defence vehicles around owned land airbases (ground dispatch first, transport helo fallback).");
            AdTerrainView = cfg.Bind(s, "AdTerrainView", true,
                "Air defence of an airbase takes the spot with the best view over the low approaches from the nearest enemy airbase (terrain map), within 450 m of its usual ring. Off: the spot farthest from other air defence.");
            TargetAirbaseAdCount = cfg.Bind(s, "TargetAirbaseAdCount", 2,
                new ConfigDescription("Minimum of live friendly AD vehicles within AirbaseAdRadiusMeters of each owned land airbase. The mix (missile interception, mid range, long range) "
                    + "follows from the size of the airbase and the pressure on it. 0 = no airbase air defence.", new AcceptableValueRange<int>(0, 8)));
            AirbaseAdRadiusMeters = cfg.Bind(s, "AirbaseAdRadiusMeters", 1500f,
                new ConfigDescription("Radius around airbase center used to count existing friendly AD vehicles, m.", new AcceptableValueRange<float>(400f, 5000f)));
            HoldAdReplace = cfg.Bind(s, "HoldAdReplace", true,
                "Replace destroyed friendly hold-position air-defence vehicles using free/depot ground AD or transport helos.");
            HoldAdReplaceCooldownSeconds = cfg.Bind(s, "HoldAdReplaceCooldownSeconds", 180f,
                new ConfigDescription("Cooldown before attempting to replace the same destroyed hold-position AD slot again, s.", new AcceptableValueRange<float>(15f, 1200f)));
            HoldAdSlotExpireSeconds = cfg.Bind(s, "HoldAdSlotExpireSeconds", 600f,
                new ConfigDescription("Expire a lost hold-position AD slot after this many seconds if still unreplaced.", new AcceptableValueRange<float>(60f, 3600f)));
            HoldAdEnemyClearMeters = cfg.Bind(s, "HoldAdEnemyClearMeters", 1500f,
                new ConfigDescription("Skip replacing a lost hold-position AD if a known enemy ground unit is closer than this, m.", new AcceptableValueRange<float>(200f, 10000f)));
            StratolanceRadar = cfg.Bind(s, "StratolanceRadar", true,
                "Replace destroyed HLT-R radar trucks for live Stratolance batteries using free/depot radar trucks or Tarantula airlift.");
            GroundDispatch = cfg.Bind(s, "GroundDispatch", true,
                "Dispatch eligible free mobile ground vehicles (existing or newly spawned from VehicleDepots) before using transport helos.");
            DepotRouting = cfg.Bind(s, "DepotRouting", true,
                "Prefer spawning RDR and AD vehicles from the ready VehicleDepot closest to an active logistics need.");
            MaxGroundDriveMeters = cfg.Bind(s, "MaxGroundDriveMeters", LogisticsTuning.DefaultMaxGroundDriveMeters,
                new ConfigDescription("Longest drive a free or depot vehicle is sent on for a logistics need, m by road, from where it stands to its spot. "
                    + "Needs further away are left to transport aircraft; an airbase garrison only comes by road.", new AcceptableValueRange<float>(1000f, 60000f)));
            AirTransport = cfg.Bind(s, "AirTransport", true,
                "Spawn and guide transport helicopters (VL-49 Tarantula, UH-90 Ibis) and fixed-wing transports (C-75 Mercator) with targeted cargo loadouts for logistics needs.");
            LandSupply = cfg.Bind(s, "LandSupply", true,
                "Airlift munition containers or trucks to depleted friendly ground units (SAM batteries, artillery) via RearmMissionController.");
            NavalSupply = cfg.Bind(s, "NavalSupply", true,
                "Airdrop buoyant naval munition containers/pallets ahead of depleted friendly warships (Dynamo, Argus, etc.) via RearmMissionController.");
            DirectorDeployments = cfg.Bind(s, "DirectorDeployments", true,
                "Allow FactionDirector to post tactical deployment requests (ForwardAd, BaseGarrison by road, AirbaseCapture by helicopter) to LogisticsDirector.");
            SituationPriorities = cfg.Bind(s, "SituationPriorities", true,
                "Weigh every logistics need by the director's view of the war: more for the airbase most sorties start from and near active operations, "
                + "less for the calm rear and for airbases about to fall (no transport planes there). Off = each need by its own urgency only.");
            MixedCargoPackages = cfg.Bind(s, "MixedCargoPackages", true,
                "Fill spare cargo space of a transport with what the airbase lacks: ammunition, missing air-defence roles, one repair vehicle, cheap launchers against salvos. "
                + "Transport planes are then filled up with air defence, the most capable first (without a landing: what has a parachute).");
            VanillaHeloRiskRouting = cfg.Bind(s, "VanillaHeloRiskRouting", true,
                "Route vanilla AIHeloTransportState sorties (troops, supply, combat vehicles) around known SAM belts via RiskRoutes.");
            OwnAirbasePadDrop = cfg.Bind(s, "OwnAirbasePadDrop", true,
                "Unload transport helicopters directly on their spawn pad without taking off when serving their own airbase.");
            MinAirdropAltMeters = cfg.Bind(s, "MinAirdropAltMeters", 140f,
                new ConfigDescription("Minimum radar altitude (m AGL) required before AI transports release parachute cargo.", new AcceptableValueRange<float>(80f, 300f)));
            EmergencyDrop = cfg.Bind(s, "EmergencyDrop", true,
                "A transport that is about to be lost drops its vehicles on parachutes first: badly damaged over any land, under a missile only within 5 km of the "
                + "target. The crew ejects after that, 20 s later at most.");
            AirbaseArtillery = cfg.Bind(s, "AirbaseArtillery", true,
                "One artillery vehicle (MLRS, howitzer) for each safe own airbase with a known enemy ground target in range.");
            AirbaseCapture = cfg.Bind(s, "AirbaseCapture", true,
                "Take weakly held enemy or neutral airbases within 40 km while the faction is on the offensive, and undefended ones within 25 km "
                + "also when it is neither attacking nor defending: infantry (UH-90 Ibis) lands, "
                + "vehicles (VL-49 Tarantula) come down on parachutes. Distance and stock decide which of them flies.");
            TransportLanding = cfg.Bind(s, "TransportLanding", true,
                "Transport planes (C-75 Mercator) land at own airbases with a runway and unload vehicles without parachutes over the ramp. Off = airdrops only.");
            MinTransportRunwayMeters = cfg.Bind(s, "MinTransportRunwayMeters", 800f,
                new ConfigDescription("Shortest runway a loaded transport plane lands on, m. The game itself asks for 900 m; raise this to 900 if planes "
                    + "overrun the short highway strips.", new AcceptableValueRange<float>(500f, 3000f)));
            FieldLanding = cfg.Bind(s, "FieldLanding", true,
                "Transport planes (C-75 Mercator) land in fields near a need without a runway: the front rockets stop them, the rear ones lift them out. "
                + "Only for vehicles without parachutes. Needs TransportLanding.");
            FieldLandingHilltops = cfg.Bind(s, "FieldLandingHilltops", true,
                "The same on level hilltops, with light loads. About one landing in three breaks a wheel or loses the aircraft. Needs FieldLanding.");
            AdOutposts = cfg.Bind(s, "AdOutposts", true,
                "Set up new air-defence positions on hilltops and fields of the own side, in gaps of the air defence, with a view towards the enemy: "
                + "launcher, radar and close defence from one C-75. Not while the faction is on the defensive or short of money. Needs FieldLanding.");
            MaxAdOutposts = cfg.Bind(s, "MaxAdOutposts", 2,
                new ConfigDescription("Such positions a faction keeps at the same time.", new AcceptableValueRange<int>(0, 8)));
            RearmShuttle = cfg.Bind(s, "RearmShuttle", true,
                "Temporarily order depleted mobile ground vehicles to drive to nearby ammo containers/rearmers and return to their original position.");
            RearmShuttleMaxMeters = cfg.Bind(s, "RearmShuttleMaxMeters", 1200f,
                new ConfigDescription("Maximum distance (m) a depleted mobile ground vehicle will temporarily drive to reach a nearby rearmer.", new AcceptableValueRange<float>(150f, 5000f)));
            FieldRearm = cfg.Bind(s, "FieldRearm", true,
                "Combat helicopters without weapons or low on fuel land at a near ammunition or fuel point (container, truck, depot, warship without a hangar), "
                + "take on supplies and fight on, when that is faster than the way to an airbase and back. Damaged ones still go home.");
            FieldRearmVtol = cfg.Bind(s, "FieldRearmVtol", true,
                "The same for jets that land vertically (Vagrant, Vortex), when their thrust can lift them with full weapons and fuel. Needs FieldRearm.");
            FieldRearmMinSavedSeconds = cfg.Bind(s, "FieldRearmMinSavedSeconds", 60f,
                new ConfigDescription("Time a landing at a supply point has to save against the airbase, s.", new AcceptableValueRange<float>(0f, 600f)));
        }

        /// <summary>Logistics is a part of the AI Director: off with it.</summary>
        public static bool On => DirectorConfig.On && Enabled != null && Enabled.Value;

        public static bool FieldLandingOn => On && FieldLanding != null && FieldLanding.Value;

        public static float MinRunway => MinTransportRunwayMeters != null ? MinTransportRunwayMeters.Value : 800f;

        public static LogisticsTuning Tuning => new LogisticsTuning
        {
            MaxJackknivesPerAirbase = MaxJackknivesPerAirbase != null ? MaxJackknivesPerAirbase.Value : 2,
            TargetAirbaseAdCount = TargetAirbaseAdCount != null ? TargetAirbaseAdCount.Value : 2,
            AirbaseAdRadiusMeters = AirbaseAdRadiusMeters != null ? AirbaseAdRadiusMeters.Value : 1500f,
            HoldAdReplaceCooldownSeconds = HoldAdReplaceCooldownSeconds != null ? HoldAdReplaceCooldownSeconds.Value : 180f,
            HoldAdSlotExpireSeconds = HoldAdSlotExpireSeconds != null ? HoldAdSlotExpireSeconds.Value : 600f,
            HoldAdEnemyClearMeters = HoldAdEnemyClearMeters != null ? HoldAdEnemyClearMeters.Value : 1500f,
            MaxGroundDriveMeters = MaxGroundDriveMeters != null ? MaxGroundDriveMeters.Value : LogisticsTuning.DefaultMaxGroundDriveMeters,
            RadarLinkRadiusMeters = 300f,
            RadarServeExclusionMeters = 350f,
            HoldSlotCoverRadiusMeters = 250f,
        };
    }
}

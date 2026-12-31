using BepInEx.Configuration;
using Nucleus.Pure.Director;

namespace Nucleus.Core
{
    /// <summary>Who chooses the type and loadout of AI sorties (ROADMAP phase 5, item 4a).</summary>
    internal enum SortieMode
    {
        /// <summary>Vanilla: random type with stock, random standard loadout, first airbase.</summary>
        Vanilla,
        /// <summary>The director: type, loadout and airbase fit its open requests; vanilla when it has none.</summary>
        Directed,
        /// <summary>Phase 11: only the director spawns; nothing flies without a request (standing tasks keep a side active).</summary>
        Exclusive,
    }

    /// <summary>Fuel at spawn of a directed sortie (phase 11).</summary>
    internal enum StealthStores
    {
        /// <summary>External stores when the task needs them and the risk map allows it (<see cref="StealthLoadoutPolicy"/>).</summary>
        Auto,
        /// <summary>Bays only.</summary>
        Never,
    }

    internal enum FuelMode
    {
        /// <summary>The loadout's fuel ratio (vanilla).</summary>
        Loadout,
        /// <summary>Out and back at MIL plus the mission's allowance and a reserve.</summary>
        Planned,
    }

    /// <summary>Config of phase 5 (faction director, packages, sorties). All values apply live.</summary>
    internal static class DirectorConfig
    {
        public static ConfigEntry<bool> Enabled;
        public static ConfigEntry<float> TickSeconds;
        public static ConfigEntry<float> MaxMsPerFrame;
        public static ConfigEntry<string> Factions;
        public static ConfigEntry<float> CommitFraction;
        public static ConfigEntry<string> PrioritySet;
        public static ConfigEntry<bool> Objectives;
        public static ConfigEntry<bool> WorthyTargets;
        public static ConfigEntry<bool> Defence;
        public static ConfigEntry<float> ClusterRadius;
        public static ConfigEntry<float> InterceptRadius;
        public static ConfigEntry<int> MaxInterceptRequests;
        public static ConfigEntry<bool> InterceptTbms;
        public static ConfigEntry<bool> InterceptNuclearCruise;
        public static ConfigEntry<float> TbmInterceptRadius;
        public static ConfigEntry<float> TbmInterceptMinSkill;
        public static ConfigEntry<int> MaxTbmInterceptRequests;
        public static ConfigEntry<int> MaxTbmInterceptors;
        public static ConfigEntry<float> TbmSalvoRadius;
        public static ConfigEntry<float> AgeDoubleSeconds;
        public static ConfigEntry<float> RejectCooldown;
        public static ConfigEntry<bool> AllowReassign;
        public static ConfigEntry<bool> HullValueRisk;
        public static ConfigEntry<float> ReassignDwellSeconds;
        public static ConfigEntry<float> SameRoleDwellSeconds;
        public static ConfigEntry<float> ReassignPriorityRatio;

        public static ConfigEntry<float> AlrStrike;
        public static ConfigEntry<float> AlrSead;
        public static ConfigEntry<float> AlrSoj;
        public static ConfigEntry<float> AlrEscort;
        public static ConfigEntry<float> AlrCap;
        public static ConfigEntry<float> AlrIntercept;
        public static ConfigEntry<float> AlrTransport;
        public static ConfigEntry<float> AlrAwacs;

        // 0.21.0 / 0.22.9: Support, SEAD/DEAD & Helicopters.
        public static ConfigEntry<bool> SeadMissions;
        public static ConfigEntry<int> MaxSeadRequests;
        public static ConfigEntry<bool> DeadFollowUp;
        public static ConfigEntry<bool> SaturateLayeredAd;
        public static ConfigEntry<bool> AwacsEnabled;
        public static ConfigEntry<int> AwacsMinLimit;
        public static ConfigEntry<float> AwacsLeash;
        public static ConfigEntry<float> AwacsStandoff;
        public static ConfigEntry<bool> AwacsJamEscape;
        public static ConfigEntry<float> AwacsJamEscapeDepth;
        public static ConfigEntry<float> AwacsJamEscapeMaxShift;
        public static ConfigEntry<float> AwacsMinAltitude;
        public static ConfigEntry<float> AwacsMaxAltitude;
        public static ConfigEntry<float> AwacsAltitude;
        public static ConfigEntry<bool> AwacsSlowLoiter;
        public static ConfigEntry<float> AwacsLoiterSpeedMps;
        public static ConfigEntry<float> AwacsLoiterMinSkill;
        public static ConfigEntry<bool> EwEnabled;
        public static ConfigEntry<bool> JamCoverByStations;
        public static ConfigEntry<int> JamRadarsPerAircraft;
        public static ConfigEntry<float> AwacsReliefSeconds;
        public static ConfigEntry<bool> AwacsSecondStation;
        public static ConfigEntry<int> AwacsSecondStationMinLimit;
        public static ConfigEntry<bool> AwacsCoverHvts;
        public static ConfigEntry<bool> JamStationTerrain;
        public static ConfigEntry<float> AwacsStationSeparation;
        public static ConfigEntry<float> TbmAwacsMemorySeconds;
        public static ConfigEntry<float> TbmAwacsEscalationShare;
        public static ConfigEntry<bool> LaserSlotRelease;
        public static ConfigEntry<bool> LaserSlotEject;
        public static ConfigEntry<float> LaserSlotEjectMaxHull;
        public static ConfigEntry<bool> HvtEscortEnabled;
        public static ConfigEntry<bool> HvtEscortPlayers;
        public static ConfigEntry<bool> HvtInterceptEnabled;
        public static ConfigEntry<float> HvtMinValue;
        public static ConfigEntry<float> HvtThreatRadius;
        public static ConfigEntry<int> HvtMaxEscorts;
        public static ConfigEntry<int> HvtMaxIntercepts;
        public static ConfigEntry<float> HvtInterceptReach;
        public static ConfigEntry<float> HvtInterceptAlr;
        public static ConfigEntry<bool> RaidsEnabled;
        public static ConfigEntry<int> RaidMaxActive;
        public static ConfigEntry<int> RaidMaxAircraft;
        public static ConfigEntry<float> RaidMinReach;
        public static ConfigEntry<float> RaidMinReturn;
        public static ConfigEntry<float> RaidMinReturnBought;
        public static ConfigEntry<bool> RaidAllowPurchase;
        public static bool RaidsOn => RaidsEnabled != null && RaidsEnabled.Value && RaidMaxActive.Value > 0;
        public static Pure.Director.RaidTuning RaidTuning => new Pure.Director.RaidTuning
        {
            MinReach = RaidMinReach.Value, MinReturn = RaidMinReturn.Value, MinReturnBought = RaidMinReturnBought.Value,
        };
        public static ConfigEntry<bool> AwacsCounterEnabled;
        public static ConfigEntry<int> AwacsHuntMaxFlights;
        public static ConfigEntry<float> AwacsJamPriority;
        public static ConfigEntry<bool> CombinedSeadSojPackages;
        public static ConfigEntry<float> JamSyncMaxWaitSeconds;
        public static ConfigEntry<bool> AllowStealthNuclear;
        public static ConfigEntry<bool> CombatHelosInDirector;
        public static ConfigEntry<bool> AllowVanillaTransportHelos;
        public static ConfigEntry<int> MaxTransportHelos;
        public static ConfigEntry<bool> AllowVanillaTransportPlanes;
        public static ConfigEntry<int> MaxTransportPlanes;
        public static ConfigEntry<bool> DroneCarriers;
        public static ConfigEntry<float> DroneCarrierMinGainMeters;
        public static ConfigEntry<bool> AllowGunshipCas;
        public static ConfigEntry<int> MaxGunshipCas;
        public static ConfigEntry<bool> GunshipRequireAirSuperiority;
        public static ConfigEntry<bool> TarantulaInvertedGunship;
        public static ConfigEntry<bool> TarantulaBankedTurns;
        public static ConfigEntry<float> MaxCombatHeloRangeMeters;
        public static ConfigEntry<float> MaxHeloInterceptRangeMeters;
        public static ConfigEntry<int> MaxCombatHelos;
        public static ConfigEntry<bool> HeloCloseCas;
        public static ConfigEntry<float> HeloCloseCasRangeMeters;
        public static ConfigEntry<bool> AllowCap;
        public static ConfigEntry<bool> AllowObjectiveRecceCap;
        public static ConfigEntry<int> MaxDefenceCapRequests;
        public static ConfigEntry<float> DefenceFrontClusterRadius;
        public static ConfigEntry<float> DefenceRearClusterRadius;
        public static ConfigEntry<float> DefenceRearDepth;
        public static ConfigEntry<float> DefenceRearCapRadius;
        public static ConfigEntry<float> DefenceMinZoneImportance;

        public static ConfigEntry<bool> Packages;
        public static ConfigEntry<int> StrikeCount;
        public static ConfigEntry<int> StrikeCountHigh;
        public static ConfigEntry<int> EscortCount;
        public static ConfigEntry<int> CapCount;
        public static ConfigEntry<float> EscortThreatRadius;
        public static ConfigEntry<int> WaitCycles;
        public static ConfigEntry<float> RendezvousStandoffFactor;
        public static ConfigEntry<float> RendezvousMin;
        public static ConfigEntry<float> RendezvousMaxRisk;
        public static ConfigEntry<float> PushMargin;
        public static ConfigEntry<float> PushMaxWait;
        public static ConfigEntry<float> PushImmediateEta;
        public static ConfigEntry<float> SeadLead;
        public static ConfigEntry<float> SelfDefenceRadius;
        public static ConfigEntry<float> EscortTether;
        public static ConfigEntry<float> EscortLeash;
        public static ConfigEntry<float> EscortBreakOff;
        public static ConfigEntry<bool> EscortFormUp;
        public static ConfigEntry<float> EscortFormUpRadius;
        public static ConfigEntry<float> EscortFormUpMaxWait;
        public static ConfigEntry<float> EscortLeadAhead;
        public static ConfigEntry<bool> SeadEscort;
        public static ConfigEntry<bool> SeadPair;
        public static ConfigEntry<bool> RadarCoverSlots;
        public static ConfigEntry<bool> LateJoin;
        public static ConfigEntry<bool> OrderEmptySlots;
        public static ConfigEntry<int> MaxOrderedPackages;
        public static ConfigEntry<float> SlotMaxWaitSeconds;
        public static ConfigEntry<bool> OperationsEnabled;
        public static ConfigEntry<int> OperationsMaxActive;
        public static ConfigEntry<float> OperationsFollowUpMeters;
        public static ConfigEntry<int> OperationsMaxLosses;
        public static ConfigEntry<bool> CoordinatedSalvo;
        public static ConfigEntry<float> SalvoMaxWaitSeconds;
        public static ConfigEntry<float> CapRadius;
        public static ConfigEntry<float> CapMinEnemyAirbaseDistance;
        public static ConfigEntry<float> TargetRadius;
        public static ConfigEntry<float> MaxPackageSeconds;
        public static ConfigEntry<float> MinFuel;

        public static ConfigEntry<SortieMode> Sortie;
        public static ConfigEntry<float> UcavSlotWeight;
        public static ConfigEntry<float> MaxPhysicalAiMultiplier;
        public static ConfigEntry<bool> SeparateLogisticsPool;
        public static ConfigEntry<int> BonusLogisticsSlots;
        public static ConfigEntry<int> MaxUiAiLimit;
        public static ConfigEntry<bool> RespectRestrictions;
        public static ConfigEntry<bool> ShortDeckTakeoff;
        public static ConfigEntry<bool> ComposeLoadouts;
        public static ConfigEntry<bool> SortieDiversity;
        public static ConfigEntry<float> SortieDiversityBand;
        public static ConfigEntry<bool> PreferBetterAirframesOverDistance;
        public static ConfigEntry<float> TopAirframeBand;
        public static ConfigEntry<bool> LoadoutSmartCompose;
        public static ConfigEntry<int> LoadoutTopK;
        public static ConfigEntry<float> LoadoutDiversityExponent;
        public static ConfigEntry<float> LoadoutRecentPenalty;
        public static ConfigEntry<bool> LoadoutKinematicsPreference;
        public static ConfigEntry<bool> LoadoutPreserveStealthBays;
        public static ConfigEntry<float> LoadoutStealthRcsThreshold;
        public static ConfigEntry<StealthStores> StealthExternalStores;

        // Phase 11.
        public static ConfigEntry<bool> StandingTasks;
        public static ConfigEntry<bool> Roles;
        public static ConfigEntry<float> RoleBomberContested;
        public static ConfigEntry<float> RoleCostWeight;
        public static ConfigEntry<float> RoleFloor;
        public static ConfigEntry<FuelMode> Fuel;
        public static ConfigEntry<float> FuelCapMinutes;
        public static ConfigEntry<float> FuelCombatSeconds;
        public static ConfigEntry<float> FuelStrikeSeconds;
        public static ConfigEntry<float> FuelReserve;
        public static ConfigEntry<float> FuelMinFraction;
        public static ConfigEntry<float> FuelSpawnMargin;
        public static ConfigEntry<float> FuelSupportSeconds;
        public static ConfigEntry<float> FuelRouteFactor;
        public static ConfigEntry<bool> Pools;
        public static ConfigEntry<float> PoolDefence;
        public static ConfigEntry<float> PoolOffence;
        public static ConfigEntry<float> PoolFlex;
        public static ConfigEntry<float> PoolPostureShift;
        public static ConfigEntry<bool> GroundAlert;
        public static ConfigEntry<float> AlertRadiusFactor;
        public static ConfigEntry<bool> LandIdle;
        public static ConfigEntry<bool> LandMissionPlaced;
        public static ConfigEntry<float> IdleGraceSeconds;
        public static ConfigEntry<bool> OpportunityAttack;
        public static ConfigEntry<float> OpportunityMaxMeters;
        public static ConfigEntry<bool> AnswerAirDefence;
        public static ConfigEntry<bool> AllowUpgradeRtb;
        public static ConfigEntry<float> UpgradeMinFlightSeconds;
        public static ConfigEntry<float> UpgradeLowImpactSeconds;
        public static ConfigEntry<float> UpgradeSuitabilityRatio;
        public static ConfigEntry<float> UpgradeCooldownSeconds;

        // Stealth stratobombing director policy & limits.
        public static ConfigEntry<bool> StratobombEnabled;
        public static ConfigEntry<int> StratobombMaxActive;
        public static ConfigEntry<float> StratobombCooldownSeconds;
        public static ConfigEntry<float> StratobombLossCooldownSeconds;
        public static ConfigEntry<int> StratobombMinStockMargin;
        public static ConfigEntry<float> StratobombMaxCleanRcs;
        public static ConfigEntry<float> StratobombAwacsAvoidRadius;
        public static ConfigEntry<bool> StratobombHuntEnemyAwacs;
        /// <summary>Tracker #106: only ways that no known radar sees before the dive.</summary>
        public static ConfigEntry<bool> StratobombAvoidDetection;

        // Player mission recognition & complementary AI role prioritization.
        public static ConfigEntry<bool> PlayerComplementEnabled;
        public static ConfigEntry<float> PlayerComplementStrength;
        public static ConfigEntry<bool> PlayerComplementSuppressAwacs;
        public static ConfigEntry<bool> PlayerComplementSuppressEw;
        public static ConfigEntry<bool> PlayerComplementEwSupport;
        public static ConfigEntry<bool> PlayerComplementDeconflictTargets;
        public static ConfigEntry<float> PlayerComplementMaxPoolShift;

        public static void Bind(ConfigFile cfg)
        {
            const string s = "Director";
            Enabled = cfg.Bind(s, "Enabled", true,
                "Master switch of phase 5: a faction director turns objectives and known targets into mission requests, checks them "
                + "against the risk map, builds packages (strike + SEAD / SOJ + escort) and assigns bots. Off = vanilla target choice.");
            TickSeconds = cfg.Bind(s, "TickSeconds", 10f,
                new ConfigDescription("Director decision interval per faction, s (factions are staggered).", new AcceptableValueRange<float>(2f, 120f)));
            MaxMsPerFrame = cfg.Bind(s, "MaxMsPerFrame", 1.5f,
                new ConfigDescription("Time a director tick may take per rendered frame, ms (more with time acceleration). The rest goes on in the next "
                    + "frames; the other faction waits its turn. A single step (one producer, one request) is never cut.", new AcceptableValueRange<float>(0.1f, 50f)));
            Factions = cfg.Bind(s, "Factions", "",
                "Factions that get a director, comma-separated faction names (e.g. Boscali); empty = every faction. For A/B tests "
                + "of one side against vanilla.");
            PrioritySet = cfg.Bind(s, "PrioritySet", "offense",
                "Priority set of director.json (offense / defense / attrition; phase 7 will pick it from the faction's posture).");
            Objectives = cfg.Bind(s, "Objectives", true, "Requests from the faction's own active mission objectives (DestroyUnits, CaptureAirbase).");
            WorthyTargets = cfg.Bind(s, "WorthyTargets", true,
                "Strike requests against clusters of known enemy ground units worth at least director.json WorthyThreshold.");
            Defence = cfg.Bind(s, "Defence", true,
                "CAP over own units and airbases the enemy's objectives target, and intercepts of known enemy aircraft near them.");
            ClusterRadius = cfg.Bind(s, "ClusterMeters", 3000f,
                new ConfigDescription("Known enemy ground units within this distance of a cluster's seed form one target.", new AcceptableValueRange<float>(200f, 50000f)));
            InterceptRadius = cfg.Bind(s, "InterceptMeters", 40000f,
                new ConfigDescription("A known enemy aircraft within this distance of a defended point gets an intercept request.", new AcceptableValueRange<float>(0f, 300000f)));
            MaxInterceptRequests = cfg.Bind(s, "MaxInterceptRequests", 3,
                new ConfigDescription("Maximum simultaneous Intercept requests per faction (reserves 1 slot for rear/deep intruders when >= 2) so CAP (Scythe+IR) and Strike sorties are not starved.", new AcceptableValueRange<int>(1, 16)));
            InterceptTbms = cfg.Bind(s, "InterceptTbms", true,
                "Generate immediate high-priority Intercept requests for incoming enemy Piledriver TBMs (and nuclear cruise missiles when enabled) threatening friendly airbases/HVTs.");
            InterceptNuclearCruise = cfg.Bind(s, "InterceptNuclearCruise", true,
                "Include enemy nuclear cruise missiles (e.g. ALND-4, ALM-C450) alongside Piledriver TBMs in CAP and Director missile-interception.");
            TbmInterceptRadius = cfg.Bind(s, "TbmInterceptRadiusMeters", Pure.Brain.MissileIntercept.DefaultDirectorRadiusMeters,
                new ConfigDescription("Tracked enemy Piledriver TBM / nuclear cruise missile within this distance of a defended point and closing gets an immediate Intercept request.",
                    new AcceptableValueRange<float>(20000f, 250000f)));
            TbmInterceptMinSkill = cfg.Bind(s, "TbmInterceptMinSkill", Pure.Brain.MissileIntercept.DefaultMinSkill,
                new ConfigDescription("Minimum PilotSkill (0..4) for Director-assigned Piledriver TBM / nuclear cruise interception (1 = normal, 2 = strong).",
                    new AcceptableValueRange<float>(0f, 4f)));
            MaxTbmInterceptRequests = cfg.Bind(s, "MaxTbmInterceptRequests", Pure.Brain.MissileIntercept.DefaultMaxSalvoRequests,
                new ConfigDescription("Maximum simultaneous clustered munition-salvo Intercept requests per faction (prevents AGM-99/missile spam flooding).",
                    new AcceptableValueRange<int>(1, 4)));
            MaxTbmInterceptors = cfg.Bind(s, "MaxTbmInterceptors", Pure.Brain.MissileIntercept.DefaultMaxInterceptors,
                new ConfigDescription("Maximum fighters per faction assigned against incoming missile salvos at a time (one per 4 missiles of a salvo, at most 2 of them new sorties).",
                    new AcceptableValueRange<int>(1, 8)));
            TbmSalvoRadius = cfg.Bind(s, "TbmSalvoRadiusMeters", Pure.Brain.MissileIntercept.DefaultSalvoRadiusMeters,
                new ConfigDescription("Incoming interceptable missiles within this distance are grouped into a single Intercept salvo request.",
                    new AcceptableValueRange<float>(2000f, 50000f)));
            AgeDoubleSeconds = cfg.Bind(s, "AgeDoubleSeconds", 600f,
                new ConfigDescription("A waiting request's priority doubles over this time (F4 ATM ageing).", new AcceptableValueRange<float>(10f, 36000f)));
            RejectCooldown = cfg.Bind(s, "RejectCooldownSeconds", 60f,
                new ConfigDescription("A rejected request is checked again after this time.", new AcceptableValueRange<float>(5f, 3600f)));
            AllowReassign = cfg.Bind(s, "AllowReassign", true,
                "0.22.9: allow the Director to reassign already-airborne bots from standing tasks or lower-priority uncommitted packages "
                + "to higher-priority requests when their remaining loadout and fuel fit.");
            ReassignDwellSeconds = cfg.Bind(s, "ReassignDwellSeconds", ReassignPolicy.DefaultDwellSeconds,
                new ConfigDescription("Minimum seconds a bot stays on a non-standing package before it may be reassigned.", new AcceptableValueRange<float>(5f, 300f)));
            SameRoleDwellSeconds = cfg.Bind(s, "SameRoleDwellSeconds", ReassignPolicy.DefaultSameRoleDwellSeconds,
                new ConfigDescription("Minimum seconds a strike or SEAD aircraft that still has its weapons stays on its task before it may be given another of the same kind.",
                    new AcceptableValueRange<float>(5f, 600f)));
            ReassignPriorityRatio = cfg.Bind(s, "ReassignPriorityRatio", ReassignPolicy.DefaultPriorityRatio,
                new ConfigDescription("Minimum priority ratio for preempting an active non-standing package.", new AcceptableValueRange<float>(1.1f, 3.0f)));

            HullValueRisk = cfg.Bind(s, "HullValueRisk", true,
                "The price of the aircraft moves the risk it accepts on strike, CAP, escort and intercept: x0.80 for one worth several median types, up to x1.10 for a very cheap one.");

            const string alr = "Director.Alr";
            AlrStrike = cfg.Bind(alr, "Strike", 0.42f, new ConfigDescription("Acceptable level of risk of a strike.", new AcceptableValueRange<float>(0f, 1f)));
            AlrSead = cfg.Bind(alr, "SeadSoj", 0.65f, new ConfigDescription("Of SEAD (ARM) members.", new AcceptableValueRange<float>(0f, 1f)));
            AlrSoj = cfg.Bind(alr, "Soj", 0.18f, new ConfigDescription("Of stand-off jamming (SOJ) EW aircraft: keeps jammers safely behind SAM rings.", new AcceptableValueRange<float>(0f, 1f)));
            AlrEscort = cfg.Bind(alr, "Escort", 0.65f, new ConfigDescription("Of an escort.", new AcceptableValueRange<float>(0f, 1f)));
            AlrCap = cfg.Bind(alr, "Cap", 0.65f,
                new ConfigDescription("Of a CAP over contested Nuclear Option maps.",
                    new AcceptableValueRange<float>(0f, 1f)));
            AlrIntercept = cfg.Bind(alr, "Intercept", 1f, new ConfigDescription("Of an intercept (unlimited).", new AcceptableValueRange<float>(0f, 1f)));
            AlrTransport = cfg.Bind(alr, "Transport", 0.02f,
                new ConfigDescription("Of a transport helicopter's lift (phase 5b; BMS transport 1-3 %): route and landing zone, low band.",
                    new AcceptableValueRange<float>(0f, 1f)));
            AlrAwacs = cfg.Bind(alr, "Awacs", 0.08f,
                new ConfigDescription("Of an AWACS orbit (EW-25 Medusa with radome): stays safely behind the front.",
                    new AcceptableValueRange<float>(0f, 1f)));

            const string sup = "Director.Support";
            SeadMissions = cfg.Bind(sup, "SeadMissions", true,
                "0.21.0: enable SEAD packages (NeedSead) and standalone ARAD sorties against known enemy radar SAMs and search radars.");
            MaxSeadRequests = cfg.Bind(sup, "MaxSeadRequests", 3,
                new ConfigDescription("0.22.9: maximum simultaneous prioritized standalone SEAD requests per faction.", new AcceptableValueRange<int>(1, 8)));
            DeadFollowUp = cfg.Bind(sup, "DeadFollowUp", true,
                "0.22.9: when a Strike is blocked by non-radar or unsuppressible AD (Laser CIWS, IR SAM, SPAAG, outranging SAM), generate high-priority DEAD strike requests against the blocking AD.");
            SaturateLayeredAd = cfg.Bind(sup, "SaturateLayeredAd", true,
                "0.22.9: scale Strike packages to 2+ aircraft against layered air defences (2+ Radar SAMs, Laser CIWS, or 2+ CIWS/SPAAG) when slots allow.");
            CombinedSeadSojPackages = cfg.Bind(sup, "CombinedSeadSojPackages", true,
                "Pair SOJ jamming with SEAD on high-priority heavy radar SAMs (>= 15 km) and synchronize package push on active radar jamming.");
            JamSyncMaxWaitSeconds = cfg.Bind(sup, "JamSyncMaxWaitSeconds", 35f,
                new ConfigDescription("Maximum seconds a combined SOJ+SEAD/Strike package waits after SOJ push for active jamming before releasing SEAD/Strike anyway.",
                    new AcceptableValueRange<float>(10f, 90f)));
            AwacsEnabled = cfg.Bind(sup, "AwacsEnabled", true,
                "0.21.0: maintain 1 AWACS orbit (e.g. EW-25 Medusa with radome) behind the front when available.");
            AwacsMinLimit = cfg.Bind(sup, "AwacsMinLimit", 3,
                new ConfigDescription("Minimum faction AI aircraft limit before spawning an AWACS orbit.", new AcceptableValueRange<int>(1, 32)));
            AwacsLeash = cfg.Bind(sup, "AwacsLeash", 15000f,
                new ConfigDescription("0.22.5: metres an AWACS may stray from its orbit anchor (evading fighters included) before it is pulled back.",
                    new AcceptableValueRange<float>(6000f, 60000f)));
            AwacsStandoff = cfg.Bind(sup, "AwacsStandoff", Pure.Director.AwacsStandoff.DefaultStandoff,
                new ConfigDescription("An AWACS station moves back, by 40 km at most, to keep this distance (m) to known enemy fighters that fly at it above 4 km; it returns 2 minutes after the last one. 0 = off.",
                    new AcceptableValueRange<float>(0f, 150000f)));
            AwacsJamEscape = cfg.Bind(sup, "AwacsJamEscape", true,
                "An AWACS whose radar is jammed near the edge of the jammer's range moves its orbit out of it, and comes back when the jammer is gone or after 3 minutes without jamming.");
            AwacsJamEscapeDepth = cfg.Bind(sup, "AwacsJamEscapeDepthMeters", 15000f,
                new ConfigDescription("Deeper than this inside the jamming range the AWACS stays on its station.", new AcceptableValueRange<float>(0f, 50000f)));
            AwacsJamEscapeMaxShift = cfg.Bind(sup, "AwacsJamEscapeMaxShiftMeters", 25000f,
                new ConfigDescription("How far a jammed AWACS may move its orbit from the station.", new AcceptableValueRange<float>(0f, 60000f)));
            AwacsMinAltitude = cfg.Bind(sup, "AwacsMinAltitudeMeters", 5000f,
                new ConfigDescription("0.22.6: minimum AWACS/SOJ orbit & evade altitude, m MSL.", new AcceptableValueRange<float>(2000f, 10000f)));
            AwacsMaxAltitude = cfg.Bind(sup, "AwacsMaxAltitudeMeters", 8000f,
                new ConfigDescription("0.22.6: maximum AWACS/SOJ orbit & evade altitude, m MSL.", new AcceptableValueRange<float>(3000f, 12000f)));
            AwacsAltitude = cfg.Bind(sup, "AwacsAltitudeMeters", 7620f,
                new ConfigDescription("0.22.6: preferred AWACS/SOJ orbit altitude (~25,000 ft = 7620 m, clamped to Min..Max).", new AcceptableValueRange<float>(2000f, 12000f)));
            AwacsSlowLoiter = cfg.Bind(sup, "AwacsSlowLoiter", true,
                "0.22.6: Good/Ace EW-25 Medusa loiters slowly (< 250 kts) via downward thrust vectoring for tighter turn radius and wider Doppler notch angle.");
            AwacsLoiterSpeedMps = cfg.Bind(sup, "AwacsLoiterSpeedMps", 105f,
                new ConfigDescription("0.22.6: target Medusa slow-loiter speed on station, m/s (~105 m/s = 204 kts < 250 kts).", new AcceptableValueRange<float>(75f, 150f)));
            AwacsLoiterMinSkill = cfg.Bind(sup, "AwacsLoiterMinSkill", 1.0f,
                new ConfigDescription("0.22.6: minimum PilotSkill (0..4) for Medusa TVC slow loiter (1.0 = Good/Normal and above).", new AcceptableValueRange<float>(0f, 4f)));
            AwacsReliefSeconds = cfg.Bind(sup, "AwacsReliefSeconds", 300f,
                new ConfigDescription("Launch the relief this many seconds before the AWACS on station has to go home for fuel, so that the station stays manned. "
                    + "0 = only when it leaves.", new AcceptableValueRange<float>(0f, 900f)));
            AwacsSecondStation = cfg.Bind(sup, "AwacsSecondStation", true,
                "Keep a second AWACS once the first station is manned (not while the budget is Frugal or Austerity): above own high-value objects the first does not cover, or on the other flank of a wide front.");
            AwacsCoverHvts = cfg.Bind(sup, "AwacsCoverHvts", true,
                "The second AWACS goes where it covers the most own airbases, strategic buildings and ships (a stealth aircraft is seen only from about 35 km). Off: only the other flank of a wide front.");
            JamStationTerrain = cfg.Bind(sup, "JamStationTerrain", true,
                "A stand-off jammer prefers an orbit from which mountains do not hide its target (terrain map).");
            AwacsSecondStationMinLimit = cfg.Bind(sup, "AwacsSecondStationMinLimit", 8,
                new ConfigDescription("Minimum faction AI aircraft limit for the second AWACS station.", new AcceptableValueRange<int>(1, 64)));
            AwacsStationSeparation = cfg.Bind(sup, "AwacsStationSeparationMeters", 80000f,
                new ConfigDescription("The two AWACS stations must be at least this far apart; on a narrower front there is one.",
                    new AcceptableValueRange<float>(20000f, 300000f)));
            TbmAwacsMemorySeconds = cfg.Bind(sup, "TbmAwacsMemorySeconds", 600f,
                new ConfigDescription("For this many seconds after an enemy Piledriver was seen, the next AWACS is by preference an aircraft with a laser that can "
                    + "shoot them down (C-75 Mercator), if it can be paid for. 0 = off.", new AcceptableValueRange<float>(0f, 3600f)));
            TbmAwacsEscalationShare = cfg.Bind(sup, "TbmAwacsEscalationShare", Pure.Director.LaserDuty.DefaultEscalationShare,
                new ConfigDescription("The next AWACS is by preference such an aircraft also before the first launch: once the escalation has reached this share "
                    + "of the mission's strategic threshold, above which launchers may fire. 0 = off. With a FLUSH budget it is preferred at any time.",
                    new AcceptableValueRange<float>(0f, 1f)));
            LaserSlotRelease = cfg.Bind(sup, "LaserSlotRelease", true,
                "When all AI slots are taken and a C-75 Mercator is needed against Piledrivers, the least useful AI aircraft goes home, and the Mercator "
                    + "may start one above the limit until it has landed.");
            LaserSlotEject = cfg.Bind(sup, "LaserSlotEject", true,
                "While Piledrivers are in the air, the pilot of a cheap AI aircraft with an unimportant task ejects instead: its slot is free at once, the airframe is lost.");
            LaserSlotEjectMaxHull = cfg.Bind(sup, "LaserSlotEjectMaxHull", Pure.Director.SlotRelease.DefaultEjectMaxHull,
                new ConfigDescription("Highest price of an airframe given up this way, $M.", new AcceptableValueRange<float>(0f, 500f)));
            EwEnabled = cfg.Bind(sup, "EwEnabled", true,
                "0.21.0: maintain up to 1 stand-off jamming (EW/SOJ) aircraft against known enemy radar SAMs when jammer pods are available.");
            JamCoverByStations = cfg.Bind(sup, "JamCoverByStations", true,
                "A radar that an AWACS with jamming pods or another stand-off jammer reaches from its station gets no jammer of its own.");
            JamRadarsPerAircraft = cfg.Bind(sup, "JamRadarsPerAircraft", 2,
                new ConfigDescription("Radars one such aircraft is counted on for at a time (its capacitor feeds one or two pods for long).",
                    new AcceptableValueRange<int>(1, 4)));

            const string op = "Director.Operations";
            OperationsEnabled = cfg.Bind(op, "Enabled", true,
                "Lines of tasks around the main strike targets: SEAD / DEAD against several air defences first, then the strike, then the next target near it. "
                + "Their requests get a higher priority, and only their packages order aircraft for empty slots (Director.Package.OrderEmptySlots).");
            OperationsMaxActive = cfg.Bind(op, "MaxActive", OperationTuning.Default.MaxActive,
                new ConfigDescription("Operations per faction at a time (1 when the AI limit is below 12).", new AcceptableValueRange<int>(0, 6)));
            OperationsFollowUpMeters = cfg.Bind(op, "FollowUpMeters", OperationTuning.Default.FollowUpMeters,
                new ConfigDescription("The next target is looked for this far from the last one; two operations keep this far apart.",
                    new AcceptableValueRange<float>(0f, 100000f)));
            OperationsMaxLosses = cfg.Bind(op, "MaxLosses", OperationTuning.Default.MaxLosses,
                new ConfigDescription("Aircraft lost after which an operation ends.", new AcceptableValueRange<int>(1, 20)));

            const string hvt = "Director.Hvt";
            HvtEscortEnabled = cfg.Bind(hvt, "EscortEnabled", true,
                "Send a fighter to an own high-value aircraft (AWACS, loaded transport, costly aircraft without radar missiles) that a known enemy fighter endangers.");
            HvtEscortPlayers = cfg.Bind(hvt, "EscortPlayers", true, "Also escort high-value aircraft flown by players.");
            HvtInterceptEnabled = cfg.Bind(hvt, "InterceptEnabled", true,
                "Intercept tracked enemy high-value aircraft anywhere within MaxInterceptMeters, not only near defended points. Enemy AWACS are left to Director.AwacsCounter while it is on.");
            HvtMinValue = cfg.Bind(hvt, "MinValue", Pure.Director.HvtPolicy.DefaultMinValue,
                new ConfigDescription("Unit value ($M) from which an aircraft without radar missiles counts as high-value. AWACS and transports always count.",
                    new AcceptableValueRange<float>(0f, 5000f)));
            HvtThreatRadius = cfg.Bind(hvt, "ThreatMeters", Pure.Director.HvtPolicy.DefaultThreatRadius,
                new ConfigDescription("A known enemy fighter this close to the aircraft or its destination calls for an escort (1.5x for an AWACS).",
                    new AcceptableValueRange<float>(5000f, 200000f)));
            HvtMaxEscorts = cfg.Bind(hvt, "MaxEscorts", 2,
                new ConfigDescription("High-value aircraft escorted at the same time, per faction.", new AcceptableValueRange<int>(0, 8)));
            HvtMaxIntercepts = cfg.Bind(hvt, "MaxIntercepts", 2,
                new ConfigDescription("Intercepts of enemy high-value aircraft at the same time, per faction, on top of MaxInterceptRequests.",
                    new AcceptableValueRange<int>(0, 8)));
            HvtInterceptReach = cfg.Bind(hvt, "MaxInterceptMeters", Pure.Director.HvtPolicy.DefaultInterceptReach,
                new ConfigDescription("Farthest target, from the nearest own airbase or free fighter.", new AcceptableValueRange<float>(0f, 500000f)));
            HvtInterceptAlr = cfg.Bind(hvt, "InterceptAlr", Pure.Director.HvtPolicy.DefaultInterceptAlr,
                new ConfigDescription("Highest known air-defence risk at the target and on the way to it.", new AcceptableValueRange<float>(0f, 1f)));

            const string raids = "Director.Raids";
            Pure.Director.RaidTuning raid = Pure.Director.RaidTuning.Default;
            RaidsEnabled = cfg.Bind(raids, "Enabled", true,
                "Raids: attacks on very valuable targets (AWACS, radars and radar SAMs, ships, strategic buildings) that the aircraft may well not survive. "
                + "One flies only when ordinary sorties cannot do it, the target pays for the loss and there is a fair chance to release the weapons first.");
            RaidMaxActive = cfg.Bind(raids, "MaxActive", 2,
                new ConfigDescription("Raids per faction at a time.", new AcceptableValueRange<int>(0, 6)));
            RaidMaxAircraft = cfg.Bind(raids, "MaxAircraft", 2,
                new ConfigDescription("Aircraft in one raid at most.", new AcceptableValueRange<int>(1, 4)));
            RaidMinReach = cfg.Bind(raids, "MinReach", raid.MinReach,
                new ConfigDescription("Smallest chance to get to the weapon release point.", new AcceptableValueRange<float>(0.05f, 1f)));
            RaidMinReturn = cfg.Bind(raids, "MinReturn", raid.MinReturn,
                new ConfigDescription("The average gain is at least this many times the average loss (aircraft and weapons).", new AcceptableValueRange<float>(0.1f, 10f)));
            RaidMinReturnBought = cfg.Bind(raids, "MinReturnBought", raid.MinReturnBought,
                new ConfigDescription("The same when the aircraft has to be bought for the raid.", new AcceptableValueRange<float>(0.1f, 10f)));
            RaidAllowPurchase = cfg.Bind(raids, "AllowPurchase", true, "Aircraft may be bought for a raid, never in a frugal or austere economy.");

            const string awacsCounter = "Director.AwacsCounter";
            AwacsCounterEnabled = cfg.Bind(awacsCounter, "Enabled", true,
                "Proactively counter tracked enemy AWACS: request immediate EW jamming in the meantime and coordinate up to MaxFlights high-altitude Scimitar hunters from different areas.");
            AwacsHuntMaxFlights = cfg.Bind(awacsCounter, "MaxFlights", Pure.Director.AwacsCounterPolicy.DefaultMaxFlights,
                new ConfigDescription("Maximum independent Scimitar hunter flights launched against an enemy AWACS (preferring different airbases/bearings).",
                    new AcceptableValueRange<int>(0, 4)));
            AwacsJamPriority = cfg.Bind(awacsCounter, "JamPriority", Pure.Director.AwacsCounterPolicy.DefaultJamPriority,
                new ConfigDescription("JamCoordinator priority for jamming a tracked enemy AWACS in the meantime.",
                    new AcceptableValueRange<float>(50f, 150f)));

            AllowStealthNuclear = cfg.Bind(sup, "AllowStealthNuclear", true,
                "0.22.0: allow stealth RCS aircraft (CleanRcs < 0.20, e.g. Alkyon, Darkreach, Vortex, Ifrit) to carry nuclear munitions "
                + "(GPO-N, ALND-4, Piledriver 20kt) on high-value/objective/fortified/ship strikes when mission escalation & warheads allow.");

            const string helo = "Director.Helicopters";
            CombatHelosInDirector = cfg.Bind(helo, "CombatHelosInDirector", true,
                "0.21.0: include pure combat helicopters (e.g. SAH-46 Chicane) in FactionDirector, SortieFactory, RiskRoutes, and TargetGate.");
            AllowVanillaTransportHelos = cfg.Bind(helo, "AllowVanillaTransportHelos", true,
                "0.21.0: in Exclusive mode, allow transport/evacuation helicopters (e.g. VL-49 Tarantula, UH-90 Ibis) to spawn and run vanilla/logistics transport.");
            MaxTransportHelos = cfg.Bind(helo, "MaxTransportHelos", 4,
                new ConfigDescription("Maximum active transport/evac helicopters (Tarantula, Ibis) per faction in Exclusive mode.", new AcceptableValueRange<int>(0, 12)));
            AllowVanillaTransportPlanes = cfg.Bind(helo, "AllowVanillaTransportPlanes", true,
                "0.35: in Exclusive mode, allow fixed-wing cargo/drone transport planes (e.g. C-75 Mercator) to spawn for logistics airlifts and drone airdrops.");
            MaxTransportPlanes = cfg.Bind(helo, "MaxTransportPlanes", 2,
                new ConfigDescription("0.35: maximum active fixed-wing transport planes (C-75 Mercator) per faction in Exclusive mode.", new AcceptableValueRange<int>(0, 8)));
            DroneCarriers = cfg.Bind(helo, "DroneCarriers", true,
                "0.22.18: a C-75 Mercator with Q-4D drones flies for a strike request and launches them in flight at a safe point near the target. Off = vanilla drone flights without a task.");
            DroneCarrierMinGainMeters = cfg.Bind(helo, "DroneCarrierMinGainMeters", 40000f,
                new ConfigDescription("0.22.18: the launch point must be this much nearer to the target than the nearest own airbase that launches the drones, m.", new AcceptableValueRange<float>(0f, 200000f)));
            AllowGunshipCas = cfg.Bind(helo, "AllowGunshipCas", true,
                "0.22.9: allow dual-role helicopters/tiltwings (VL-49 Tarantula 76mm+AGM-48, UH-90 Ibis 12x AGM-48) to fly Director CAS/Strike sorties without affecting their logistics role.");
            MaxGunshipCas = cfg.Bind(helo, "MaxGunshipCas", 2,
                new ConfigDescription("0.22.9: maximum simultaneous combat CAS Tarantula/Ibis gunships per faction.", new AcceptableValueRange<int>(0, 6)));
            GunshipRequireAirSuperiority = cfg.Bind(helo, "GunshipRequireAirSuperiority", true,
                "0.22.9: prefer launching slow gunship CAS (Tarantula/Ibis) when enemy fighters do not outnumber friendly air in the target sector.");
            TarantulaInvertedGunship = cfg.Bind(helo, "TarantulaInvertedGunship", true,
                "0.22.9: fly VL-49 Tarantula 76mm cannon runs on a friendly-territory racetrack using inverted flight on the return leg so the left-mounted cannon aims right without orbiting into enemy airspace.");
            TarantulaBankedTurns = cfg.Bind(helo, "TarantulaBankedTurns", true,
                "0.22.9: bank VL-49 Tarantula smoothly into forward-flight turns (up to 40 deg) instead of vanilla's flat yawing turns.");
            MaxCombatHeloRangeMeters = cfg.Bind(helo, "MaxCombatHeloRangeMeters", 30000f,
                new ConfigDescription("0.22.9: maximum distance from airbase to target for spawning combat helicopters (e.g. SAH-46 Chicane); prevents slow helicopters from spawning at rear bases 60+ km away. 0 = unlimited.",
                    new AcceptableValueRange<float>(0f, 120000f)));
            MaxHeloInterceptRangeMeters = cfg.Bind(helo, "MaxHeloInterceptRangeMeters", 0f,
                new ConfigDescription("0.35: combat helicopters are excluded from Intercept by default (close air threats <= 5 km are handled by HeloBrainLoop self-defence).",
                    new AcceptableValueRange<float>(0f, 60000f)));
            MaxCombatHelos = cfg.Bind(helo, "MaxCombatHelos", 0,
                new ConfigDescription("0.35: maximum simultaneous pure combat helicopters (e.g. SAH-46 Chicane) per faction while fixed-wing planes are stocked. 0 = auto 25% of AI limit (min 1).",
                    new AcceptableValueRange<int>(0, 16)));
            HeloCloseCas = cfg.Bind(helo, "HeloCloseCas", true,
                "Light ground targets near an own airbase go to combat helicopters (e.g. SAH-46 Chicane) before any plane, when one is in stock, "
                + "MaxCombatHelos allows it and the air defence that sees a low helicopter on its way there is weak. For them a helicopter also starts "
                + "from half a free AI slot, and the first one goes before intercepts and patrols.");
            HeloCloseCasRangeMeters = cfg.Bind(helo, "HeloCloseCasRangeMeters", Pure.Director.HeloCasPolicy.DefaultRange,
                new ConfigDescription("Maximum distance from the helicopter's airbase to such a target, m.", new AcceptableValueRange<float>(1000f, 30000f)));

            const string p = "Director.Package";
            Packages = cfg.Bind(p, "Enabled", true,
                "Strike packages with SEAD / SOJ (when the target's radar SAMs need suppressing) and escort (when enemy aircraft are "
                + "known nearby), a rendezvous and one push. Off = single-role assignments, no SEAD (a request that needs it is rejected).");
            CommitFraction = cfg.Bind(p, "CommitFraction", 0.6f,
                new ConfigDescription("The request check looks for an attack point on a ring of this x the weapon's range around the "
                    + "target: where a committed striker ends up after the launch (vanilla keeps closing to guide and re-attack; 0.6.x "
                    + "runs: A-19s died at 5-7 km to IR SAMs their 8-10 km weapons nominally outranged). The bot's own target check "
                    + "keeps RiskMap.Targets.RingFraction.", new AcceptableValueRange<float>(0.3f, 1f)));
            StrikeCount = cfg.Bind(p, "StrikeCount", 1, new ConfigDescription("Strike aircraft per request.", new AcceptableValueRange<int>(1, 8)));
            StrikeCountHigh = cfg.Bind(p, "StrikeCountHighValue", 2,
                new ConfigDescription("Strike aircraft when the target is worth twice the worthy threshold or is an objective target.", new AcceptableValueRange<int>(1, 8)));
            EscortCount = cfg.Bind(p, "EscortCount", 1, new ConfigDescription("Escorts when enemy aircraft are known nearby.", new AcceptableValueRange<int>(0, 8)));
            CapCount = cfg.Bind(p, "CapCount", 1, new ConfigDescription("Fighters per CAP request.", new AcceptableValueRange<int>(1, 8)));
            EscortThreatRadius = cfg.Bind(p, "EscortThreatMeters", 60000f,
                new ConfigDescription("An escort is added when a known enemy aircraft is within this distance of the target or the rendezvous.",
                    new AcceptableValueRange<float>(0f, 300000f)));
            WaitCycles = cfg.Bind(p, "WaitCycles", 3,
                new ConfigDescription("Director ticks a package waits for its required members (F4 PackageCyclesToWait 3); then strike-only if "
                    + "safe, else rejected.", new AcceptableValueRange<int>(0, 100)));
            RendezvousStandoffFactor = cfg.Bind(p, "RendezvousThreatFactor", 1.5f,
                new ConfigDescription("The rendezvous is at most this many threat ranges short of the target; nearer where the risk map is cold (RendezvousMaxRisk).", new AcceptableValueRange<float>(0f, 10f)));
            RendezvousMin = cfg.Bind(p, "RendezvousMinMeters", 25000f,
                new ConfigDescription("Minimum distance of the rendezvous from the target.", new AcceptableValueRange<float>(0f, 200000f)));
            RendezvousMaxRisk = cfg.Bind(p, "RendezvousMaxRisk", 0.05f,
                new ConfigDescription("The package waits at the nearest place to the target where the risk from air defence is at most this on the "
                    + "whole orbit. 0 = only where no known air defence reaches.", new AcceptableValueRange<float>(0f, 1f)));
            PushMargin = cfg.Bind(p, "PushMarginSeconds", 30f, new ConfigDescription("Push = slowest member's arrival + this.", new AcceptableValueRange<float>(0f, 600f)));
            PushMaxWait = cfg.Bind(p, "PushMaxWaitSeconds", 600f, new ConfigDescription("The push is never later than this after planning.", new AcceptableValueRange<float>(0f, 3600f)));
            PushImmediateEta = cfg.Bind(p, "PushImmediateSeconds", 20f,
                new ConfigDescription("If every member reaches the rendezvous within this, push at once (small maps).", new AcceptableValueRange<float>(0f, 600f)));
            SeadLead = cfg.Bind(p, "SeadLeadSeconds", 30f, new ConfigDescription("SEAD / SOJ push this much before the strike.", new AcceptableValueRange<float>(0f, 600f)));
            SelfDefenceRadius = cfg.Bind(p, "SelfDefenceMeters", 15000f,
                new ConfigDescription("Attack roles take air targets only within this distance (BMS strike flights: ~10 nm).", new AcceptableValueRange<float>(0f, 100000f)));
            EscortTether = cfg.Bind(p, "EscortTetherMeters", 30000f,
                new ConfigDescription("An escort engages air targets within this distance of the aircraft it protects: within 20 km any, farther out only "
                    + "those that close on it.", new AcceptableValueRange<float>(1000f, 200000f)));
            EscortLeash = cfg.Bind(p, "EscortLeashMeters", Pure.Director.EscortLeash.DefaultNewFightLeash,
                new ConfigDescription("An escort farther than this from the aircraft it protects takes no new air target beyond 8 km.",
                    new AcceptableValueRange<float>(5000f, 200000f)));
            EscortBreakOff = cfg.Bind(p, "EscortBreakOffMeters", Pure.Director.EscortLeash.DefaultFightLeash,
                new ConfigDescription("Farther than this from the aircraft it protects an escort breaks off a fight and returns, unless the enemy is "
                    + "within 8 km or an own missile still needs its radar.", new AcceptableValueRange<float>(5000f, 200000f)));
            EscortFormUp = cfg.Bind(p, "EscortFormUp", true,
                "0.22.9: hold Strike/SEAD orbiting at the Rendezvous until its live Escort closes within EscortFormUpMeters (or pushes early once formed up).");
            EscortFormUpRadius = cfg.Bind(p, "EscortFormUpMeters", PackageFormUp.DefaultFormUpRadius,
                new ConfigDescription("0.22.9: distance between Lead and Escort at which the package counts as formed up and pushes.",
                    new AcceptableValueRange<float>(3000f, 40000f)));
            EscortFormUpMaxWait = cfg.Bind(p, "EscortFormUpMaxWaitSeconds", PackageFormUp.DefaultFormUpMaxWait,
                new ConfigDescription("0.22.9: maximum extra seconds past PushTime that Strike/SEAD waits for a delayed Escort before pushing anyway.",
                    new AcceptableValueRange<float>(15f, 600f)));
            EscortLeadAhead = cfg.Bind(p, "EscortLeadAheadMeters", PackageFormUp.DefaultLeadAhead,
                new ConfigDescription("0.22.9: forward sweep distance ahead of Strike/SEAD Lead along the target axis during Push.",
                    new AcceptableValueRange<float>(0f, 20000f)));
            SeadEscort = cfg.Bind(p, "SeadEscort", true,
                "0.22.9: allow standalone SEAD packages to attach an optional Escort (MinCount=0) when enemy aircraft are within EscortThreatMeters.");
            SeadPair = cfg.Bind(p, "SeadPair", true,
                "Ask for two SEAD aircraft instead of one against a radar SAM (a combined SEAD + SOJ package, or a strike that needs SEAD). The second "
                + "is optional: the package flies with one, and no sortie is spawned only for it. A free jammer joins the pair even when a SEAD aircraft "
                + "has its own.");
            RadarCoverSlots = cfg.Bind(p, "RadarCoverSlots", true,
                "A strike on a target that a radar SAM covers has a SEAD and a jammer slot even when the risk is acceptable without them. Off = only when the check needs SEAD.");
            LateJoin = cfg.Bind(p, "LateJoin", true,
                "Free aircraft take the empty slots of a strike package until its push. Off = the members are fixed when the package is planned.");
            OrderEmptySlots = cfg.Bind(p, "OrderEmptySlots", true,
                "Launch SEAD and jammer sorties for the empty slots of the main strike packages; those packages wait for them (SlotMaxWaitSeconds). Needs LateJoin.");
            MaxOrderedPackages = cfg.Bind(p, "MaxOrderedPackages", 2,
                new ConfigDescription("Strike packages per faction that may wait for ordered aircraft at a time (1 when the AI limit is below 12).",
                    new AcceptableValueRange<int>(0, 8)));
            SlotMaxWaitSeconds = cfg.Bind(p, "SlotMaxWaitSeconds", PackageSlots.DefaultMaxWait,
                new ConfigDescription("A package waits for a joining aircraft at most this long after its planned push, then goes in incomplete.",
                    new AcceptableValueRange<float>(0f, 600f)));
            CoordinatedSalvo = cfg.Bind(p, "CoordinatedSalvo", true,
                "Coordinate launch timing for SEAD and Strike packages with 2+ missile-armed attackers so missiles arrive together (corridor radar SAMs 4 s earlier). Off = independent attacks.");
            SalvoMaxWaitSeconds = cfg.Bind(p, "SalvoMaxWaitSeconds", Pure.Tactics.StrikeSalvoPlanner.DefaultMaxWaitSeconds,
                new ConfigDescription("Single timeout for coordinated salvo positioning and jamming sync, s. After this, salvo holds clear and the package attacks normally.",
                    new AcceptableValueRange<float>(10f, 180f)));
            CapRadius = cfg.Bind(p, "CapRadiusMeters", 40000f,
                new ConfigDescription("A CAP engages air targets within this distance of its station.", new AcceptableValueRange<float>(1000f, 300000f)));
            CapMinEnemyAirbaseDistance = cfg.Bind(p, "CapMinEnemyAirbaseMeters", 25000f,
                new ConfigDescription("0.35: minimum distance a CAP (Combat Air Patrol) station stays from any active enemy airbase; closer points are pulled back toward friendly territory.", new AcceptableValueRange<float>(0f, 80000f)));
            AllowCap = cfg.Bind(p, "AllowCap", true,
                "0.22.9: allow Combat Air Patrol (PATROL / SWEEP / DEF-PATROL) requests. Off = rely on Intercept and Strike Escort only.");
            AllowObjectiveRecceCap = cfg.Bind(p, "AllowObjectiveRecceCap", false,
                "0.22.9: allow spawning RECCE-PATROL requests over unspotted DestroyUnits objective markers (off by default to prevent patrols hovering near enemy bases).");
            MaxDefenceCapRequests = cfg.Bind(p, "MaxDefenceCapRequests", 2,
                new ConfigDescription("0.35: maximum simultaneous defensive CAP (defend:) patrol requests per faction so 1-2 fighters cover defense without per-depot/building spam.",
                    new AcceptableValueRange<int>(0, 8)));
            DefenceFrontClusterRadius = cfg.Bind(p, "DefenceFrontClusterMeters", 25000f,
                new ConfigDescription("0.35: merge radius for frontline threatened objects into one defensive CAP zone, m.",
                    new AcceptableValueRange<float>(10000f, 80000f)));
            DefenceRearClusterRadius = cfg.Bind(p, "DefenceRearClusterMeters", 55000f,
                new ConfigDescription("0.35: merge radius for rear threatened objects into one wide defensive CAP zone, m.",
                    new AcceptableValueRange<float>(15000f, 120000f)));
            DefenceRearDepth = cfg.Bind(p, "DefenceRearDepthMeters", DefenceZonePlanner.DefaultRearDepthMeters,
                new ConfigDescription("0.35: distance from nearest enemy airbase beyond which a defended asset is treated as Rear (larger zone & CAP radius), m.",
                    new AcceptableValueRange<float>(15000f, 150000f)));
            DefenceRearCapRadius = cfg.Bind(p, "DefenceRearCapMeters", 65000f,
                new ConfigDescription("0.35: enlarged CAP engagement radius for rear defensive zones so 1-2 aircraft cover the rear, m.",
                    new AcceptableValueRange<float>(20000f, 150000f)));
            DefenceMinZoneImportance = cfg.Bind(p, "DefenceMinZoneImportance", 2.0f,
                new ConfigDescription("0.35: minimum summed asset importance for a defensive zone to spawn a CAP request (Airbase=3, Strategic/Ship/Spawn=2, AD/Radar=1, Building/Depot=0.5).",
                    new AcceptableValueRange<float>(0.5f, 10f)));
            TargetRadius = cfg.Bind(p, "TargetRadiusMeters", 1500f,
                new ConfigDescription("Ground units within this distance of the strike's aim unit count as its target (cluster members).",
                    new AcceptableValueRange<float>(0f, 20000f)));
            MaxPackageSeconds = cfg.Bind(p, "MaxPackageSeconds", 1500f,
                new ConfigDescription("A package not done by then is released and its request re-queued.", new AcceptableValueRange<float>(60f, 7200f)));
            MinFuel = cfg.Bind(p, "MinFuel", 0.35f,
                new ConfigDescription("A bot below this fuel fraction is not tasked.", new AcceptableValueRange<float>(0f, 1f)));

            const string so = "Director.Sortie";
            Sortie = cfg.Bind(so, "Mode", SortieMode.Exclusive,
                "Vanilla: AI sorties spawn with a random type and loadout. Directed: type, loadout and airbase fit the director's open "
                + "package slots (stock, reserve and the AI limit are respected as in vanilla); vanilla when nothing is needed. Exclusive "
                + "(phase 11): only the director spawns, nothing flies without a request; StandingTasks keep a side active.");
            StandingTasks = cfg.Bind(so, "StandingTasks", true,
                "Exclusive mode: when a faction has no strike or air request of its own, its posture creates one (offense / attrition: a "
                + "strike on the best known target, else a sweep towards the nearest enemy airbase; defense: a CAP over the most threatened "
                + "own airbase). The phase 9 generator, when on, does this itself.");
            UcavSlotWeight = cfg.Bind(so, "UcavSlotWeight", Pure.Director.SortieGates.DefaultUcavSlotWeight,
                new ConfigDescription("0.35: AI slot weight of an unmanned UCAV (Pilot.Category.Mechanical, e.g. Q-4D Hammerhead, FQ-102 Hydra). "
                    + "0.5 = 2 UCAVs per 1 AI slot (also applied in RolePools); 1.0 = vanilla behavior.",
                    new AcceptableValueRange<float>(0f, 1f)));
            MaxPhysicalAiMultiplier = cfg.Bind(so, "MaxPhysicalAiMultiplier", 2.0f,
                new ConfigDescription("0.35: hard physical AI aircraft ceiling as a multiple of AIAircraftLimit (FPS safety cap when UcavSlotWeight < 1).",
                    new AcceptableValueRange<float>(1f, 4f)));
            SeparateLogisticsPool = cfg.Bind(so, "SeparateLogisticsPool", true,
                "Dedicate the mission's AIAircraftLimit strictly to combat aircraft and grant logistics/transport aircraft (Tarantula, Ibis, C-75 cargo/drones) "
                + "a separate non-burning bonus pool above the cap (active at any combat AI limit, including 0 when players fill all combat slots).");
            BonusLogisticsSlots = cfg.Bind(so, "BonusLogisticsSlots", 5,
                new ConfigDescription("Fixed extra AI aircraft slots per faction dedicated exclusively to logistics aircraft on top of the combat AIAircraftLimit when SeparateLogisticsPool is enabled (applies even when combat AI slots are 0).",
                    new AcceptableValueRange<int>(0, 16)));
            MaxUiAiLimit = cfg.Bind(so, "MaxUiAiLimit", 32,
                new ConfigDescription("Maximum value of the pre-mission Customize Mission 'AI aircraft base limit' slider (16 = vanilla cap; higher values allow testing 20+ combat AI per faction).",
                    new AcceptableValueRange<int>(16, 48)));
            RespectRestrictions = cfg.Bind(so, "RespectRestrictions", true,
                "Directed sorties skip the mission's restricted aircraft types (vanilla AI spawning ignores the restriction).");
            ShortDeckTakeoff = cfg.Bind(so, "ShortDeckTakeoff", false,
                "Let the director launch planes from a ship whose takeoff run is under 150 m and has no ski jump. Off: a VT-7 rolled off such a deck into the sea at 22 m/s. Helicopters are not affected.");
            ComposeLoadouts = cfg.Bind(so, "ComposeLoadouts", true,
                "When no standard loadout fits a slot (e.g. SEAD on an FS-12), compose one from the hardpoint options legal at the airbase, "
                + "as the vanilla AI loadout builder does, but chosen for the role.");
            SortieDiversity = cfg.Bind(so, "Diversity", true,
                "Sample among top-scoring airframe/loadout options (within DiversityBand of the best score) and apply a mild fleet-variety "
                + "penalty for already-active types, preventing a single airframe (e.g. FS-12 Revoker) from monopolizing every sortie.");
            SortieDiversityBand = cfg.Bind(so, "DiversityBand", SortieChoice.DefaultDiversityBand,
                new ConfigDescription("Minimum score fraction of the best sortie option eligible for weighted random selection.", new AcceptableValueRange<float>(0.4f, 1f)));
            PreferBetterAirframesOverDistance = cfg.Bind(so, "PreferBetterAirframesOverDistance", true,
                "Prefer higher-tier combat jets from further-away airbases over weaker airframes at closer strips "
                + "(combat helicopters, slow attackers, and local logistics transports remain proximity-driven).");

            TopAirframeBand = cfg.Bind(so, "TopAirframeBand", SortieChoice.DefaultTopAirframeBand,
                new ConfigDescription("With good money (FLUSH, or the upper half of BALANCED) only aircraft types with at least this share of the best available "
                    + "type's quality fly CAP, escort, intercept, strike and SEAD; variety then rotates among those. 0 = off.", new AcceptableValueRange<float>(0f, 1f)));

            const string lo = "Director.Loadout";
            LoadoutSmartCompose = cfg.Bind(lo, "SmartCompose", true,
                "Always compose up to 3 target-tailored loadout variants alongside vanilla standard presets instead of skipping composition whenever a standard loadout exists.");
            LoadoutTopK = cfg.Bind(lo, "TopK", 3,
                new ConfigDescription("Number of top-ranked loadout/weapon candidates eligible for weighted selection (1 = strict meta argmax, 3 = #1/#2/#3 variety).", new AcceptableValueRange<int>(1, 5)));
            LoadoutDiversityExponent = cfg.Bind(lo, "DiversityExponent", 1.5f,
                new ConfigDescription("Score ratio exponent for Top-K weighting (lower = flatter variety across #1/#2/#3, higher = stronger preference for #1).", new AcceptableValueRange<float>(0.5f, 4f)));
            LoadoutRecentPenalty = cfg.Bind(lo, "RecentPenalty", 0.22f,
                new ConfigDescription("Soft decay penalty per recent sortie using the same primary weapon family (last 4 sorties), encouraging natural rotation.", new AcceptableValueRange<float>(0f, 1f)));
            LoadoutKinematicsPreference = cfg.Bind(lo, "KinematicsPreference", true,
                "Tailor weapon preferences to airframe speed, turn rate, T/W, and stealth (e.g. slow attackers avoid heavy gravity bombs + gunpod mixes; fast jets favor glide bombs).");
            LoadoutPreserveStealthBays = cfg.Bind(lo, "PreserveStealthBays", true,
                "Keep external wing pylons empty on stealth airframes (CleanRcs < StealthRcsThreshold, e.g. Alkyon AB-4, Vortex, Ifrit, Darkreach, Chicane) whenever internal bays can fulfill the mission (exception: SOJ jammers, or SEAD jammer when no friendly EW/SOJ is airborne, or ARADs next to the jammer pods of a SEAD Medusa).");
            StealthExternalStores = cfg.Bind(lo, "StealthExternalStores", StealthStores.Auto,
                "Auto: a stealth jet also uses its external pylons on a strike, CAP, escort or intercept when its bays are too small for the task and the risk map shows "
                + "that the larger radar cross-section costs less than the extra weapons bring. Never: bays only. No effect with PreserveStealthBays = false.");
            LoadoutStealthRcsThreshold = cfg.Bind(lo, "StealthRcsThreshold", SortieChoice.StealthRcsMax,
                new ConfigDescription("Maximum RCS considered meaningfully stealthy for stealth loadout composition, stealth bonuses, nuclear stealth gating, and stealth routing (0.025 separates Vortex/Ifrit/Alkyon/Medusa/Darkreach/Chicane <= 0.02 from non-stealth Ibis 0.03, Revoker 0.08, Compass 0.12).",
                    new AcceptableValueRange<float>(0.001f, 0.10f)));

            const string ro = "Director.Roles";
            Roles = cfg.Bind(ro, "Enabled", true,
                "Phase 11: every aircraft type gets role weights at scene load from what it can carry (most A-G / A-A stores, ranges, "
                + "ARM, jammer), how it flies (turn, thrust, speed) and its cost, against the other types (percentiles). Directed sorties "
                + "prefer the type that suits the mission; director.json \"roles\" overrides per type.");
            RoleBomberContested = cfg.Bind(ro, "BomberContested", 0.15f,
                new ConfigDescription("A full strategic bomber's suitability is multiplied by this for a contested strike (enemy air or radar "
                    + "SAMs at the target): it stays back from the front.", new AcceptableValueRange<float>(0f, 1f)));
            RoleCostWeight = cfg.Bind(ro, "CostWeight", 0.3f,
                new ConfigDescription("A type above the median cost scores 1 / (1 + weight x (cost / median - 1)); the attrition posture "
                    + "doubles it.", new AcceptableValueRange<float>(0f, 5f)));
            RoleFloor = cfg.Bind(ro, "Floor", 0.1f,
                new ConfigDescription("Lowest suitability of a type whose loadout fits (it still flies when nothing better is in stock).",
                    new AcceptableValueRange<float>(0f, 1f)));

            const string fu = "Director.Fuel";
            Fuel = cfg.Bind(fu, "Mode", FuelMode.Planned,
                "Fuel at spawn of a directed sortie. Loadout: the loadout's fixed ratio (vanilla). Planned: out and back at MIL (from "
                + "the type's engine data) + the mission's allowance + the reserve; less fuel, less mass. Airborne bots are tasked only "
                + "when their fuel covers the mission.");
            FuelCapMinutes = cfg.Bind(fu, "CapMinutes", 10f,
                new ConfigDescription("CAP station time at MIL, min.", new AcceptableValueRange<float>(0f, 120f)));
            FuelCombatSeconds = cfg.Bind(fu, "CombatSeconds", 150f,
                new ConfigDescription("Air combat time in afterburner (intercept, escort, CAP), s.", new AcceptableValueRange<float>(0f, 1200f)));
            FuelStrikeSeconds = cfg.Bind(fu, "StrikeSeconds", 180f,
                new ConfigDescription("Time in the target area of a strike / SEAD / SOJ at MIL, s.", new AcceptableValueRange<float>(0f, 1800f)));
            FuelReserve = cfg.Bind(fu, "Reserve", 0.15f,
                new ConfigDescription("Reserve at landing, fraction of internal fuel.", new AcceptableValueRange<float>(0f, 0.8f)));
            FuelMinFraction = cfg.Bind(fu, "MinFraction", 0.70f,
                new ConfigDescription("Never spawn with less than this fraction.", new AcceptableValueRange<float>(0.05f, 1f)));
            FuelSpawnMargin = cfg.Bind(fu, "SpawnMargin", 1.5f,
                new ConfigDescription("Spawn with this times the planned need: bots burn more than the MIL figure.",
                    new AcceptableValueRange<float>(1f, 4f)));
            FuelSupportSeconds = cfg.Bind(fu, "SupportSeconds", 7200f,
                new ConfigDescription("AWACS and jammers spawn with fuel for this long at MIL, s, times SpawnMargin and plus the reserve, at least 40 %. Most types get full tanks; a C-75 Mercator with full tanks is too heavy to take off.",
                    new AcceptableValueRange<float>(600f, 36000f)));
            FuelRouteFactor = cfg.Bind(fu, "RouteFactor", 1.3f,
                new ConfigDescription("The flown route is this times the straight line (detours, climb).", new AcceptableValueRange<float>(1f, 3f)));

            const string po = "Director.Pools";
            Pools = cfg.Bind(po, "Enabled", true,
                "Phase 11: the AI aircraft limit is split into defence (CAP, intercept), offence (strike, SEAD, SOJ, escort) and flex "
                + "(logistics, overflow). The posture shifts the split; flex backs the pool with the more urgent unmet demand. A full pool "
                + "spawns nothing more for its missions.");
            PoolDefence = cfg.Bind(po, "Defence", 0.25f, new ConfigDescription("Base share of defence.", new AcceptableValueRange<float>(0f, 1f)));
            PoolOffence = cfg.Bind(po, "Offence", 0.5f, new ConfigDescription("Base share of offence.", new AcceptableValueRange<float>(0f, 1f)));
            PoolFlex = cfg.Bind(po, "Flex", 0.25f, new ConfigDescription("Base share of flex.", new AcceptableValueRange<float>(0f, 1f)));
            PoolPostureShift = cfg.Bind(po, "PostureShift", 0.15f,
                new ConfigDescription("Share moved from offence to defence in the defense posture (the reverse in offense).",
                    new AcceptableValueRange<float>(0f, 1f)));
            GroundAlert = cfg.Bind(po, "GroundAlert", true,
                "Defence waits on the ground: the director's defensive CAP over threatened points flies only in the defense posture or "
                + "when enemy aircraft are known within AlertRadiusFactor x InterceptMeters; intercepts spawn on demand.");
            AlertRadiusFactor = cfg.Bind(po, "AlertRadiusFactor", 1.5f,
                new ConfigDescription("Ground alert: a CAP flies when enemy aircraft are within this x InterceptMeters of the point.",
                    new AcceptableValueRange<float>(0.1f, 10f)));

            const string id = "Director.Idle";
            LandIdle = cfg.Bind(id, "LandIdle", true,
                "Exclusive mode: a bot with no assignment for GraceSeconds and no threat lands (vanilla returns the airframe to stock), "
                + "which frees its AI slot for an aircraft the director needs. Off = idle bots patrol.");
            LandMissionPlaced = cfg.Bind(id, "LandMissionPlaced", true,
                "0.20.2: also let mission-placed AI planes (not spawned by SortieFactory, e.g. bombers with unsuitable short-range bombs) "
                + "land when idle and unassigned so the director can replace them with a suitable loadout.");
            IdleGraceSeconds = cfg.Bind(id, "GraceSeconds", 45f,
                new ConfigDescription("Seconds without an assignment before an idle bot goes home.", new AcceptableValueRange<float>(0f, 3600f)));
            OpportunityAttack = cfg.Bind(id, "OpportunityAttack", true,
                "A bot with no assignment but with surface weapons attacks a known surface target it can hit, reach and leave again (fuel, risk of the launch point; "
                + "at most two bots per target). A new assignment always wins.");
            OpportunityMaxMeters = cfg.Bind(id, "OpportunityMaxMeters", 120000f,
                new ConfigDescription("OpportunityAttack: targets further away are ignored.", new AcceptableValueRange<float>(5000f, 500000f)));
            AnswerAirDefence = cfg.Bind(id, "AnswerAirDefence", true,
                "A strike / SEAD bot still on its way may fire at an air-defence unit that shoots at it or covers its route, if it is in weapon range and ahead.");
            AllowUpgradeRtb = cfg.Bind(id, "AllowUpgradeRtb", true,
                "0.22.9: allow airborne bots in suboptimal or low-impact airframes to safely RTB when a significantly better airframe is stocked and spawnable.");
            UpgradeMinFlightSeconds = cfg.Bind(id, "UpgradeMinFlightSeconds", 180f,
                new ConfigDescription("Minimum seconds a bot must be airborne before considering an airframe-upgrade RTB.", new AcceptableValueRange<float>(30f, 1800f)));
            UpgradeLowImpactSeconds = cfg.Bind(id, "UpgradeLowImpactSeconds", 240f,
                new ConfigDescription("Seconds without combat engagement before a sortie counts as low-impact for upgrade RTB.", new AcceptableValueRange<float>(60f, 1800f)));
            UpgradeSuitabilityRatio = cfg.Bind(id, "UpgradeSuitabilityRatio", 1.55f,
                new ConfigDescription("Minimum ratio of best stocked airframe suitability to current airframe suitability for upgrade RTB.", new AcceptableValueRange<float>(1.1f, 4f)));
            UpgradeCooldownSeconds = cfg.Bind(id, "UpgradeCooldownSeconds", 90f,
                new ConfigDescription("Minimum seconds between upgrade RTB orders per faction.", new AcceptableValueRange<float>(10f, 600f)));

            const string sb = "Director.Stratobomb";
            StratobombEnabled = cfg.Bind(sb, "Enabled", true,
                "Allow the AI Director to task ultra-low-RCS stealth aircraft (Vortex, Ifrit, Alkyon) with internal-bay-only high-altitude stratobombing strikes.");
            StratobombMaxActive = cfg.Bind(sb, "MaxActive", 2,
                new ConfigDescription("Maximum simultaneous stratobombing sorties per faction.", new AcceptableValueRange<int>(0, 4)));
            StratobombCooldownSeconds = cfg.Bind(sb, "CooldownSeconds", 90f,
                new ConfigDescription("Minimum seconds between stratobombing sorties per faction.", new AcceptableValueRange<float>(0f, 1800f)));
            StratobombLossCooldownSeconds = cfg.Bind(sb, "LossCooldownSeconds", 300f,
                new ConfigDescription("Cooldown after a stratobomber is destroyed before sending another.", new AcceptableValueRange<float>(0f, 1800f)));
            StratobombMinStockMargin = cfg.Bind(sb, "MinStockMargin", 1,
                new ConfigDescription("Extra stealth airframes required above reserveAirframes before risking one on stratobombing.", new AcceptableValueRange<int>(0, 10)));
            StratobombMaxCleanRcs = cfg.Bind(sb, "MaxCleanRcs", Pure.Brain.StratobombLogic.DefaultMaxCleanRcs,
                new ConfigDescription("Maximum clean aircraft RCS eligible for stratobombing (0.005 includes Vortex 0.001, Ifrit 0.0015, Alkyon 0.0025).",
                    new AcceptableValueRange<float>(0.001f, 0.02f)));
            StratobombAwacsAvoidRadius = cfg.Bind(sb, "AwacsAvoidRadiusMeters", 32000f,
                new ConfigDescription("Avoid stratobombing targets when a known enemy AWACS is within this radius of the target or cruise corridor, m.",
                    new AcceptableValueRange<float>(10000f, 120000f)));
            StratobombHuntEnemyAwacs = cfg.Bind(sb, "HuntEnemyAwacs", true,
                "Automatically issue a high-priority Intercept request against a known enemy AWACS that is blocking a stratobombing target.");

            StratobombAvoidDetection = cfg.Bind(sb, "AvoidDetection", true,
                "Stratobombers start and fly only where no known enemy radar sees them before the dive: they fly around radars, go home when a new one "
                + "closes the way, and targets without a hidden way get an ordinary strike. Off = only a rough check of the airbase and the corridor.");

            const string pc = "Director.PlayerComplement";
            PlayerComplementEnabled = cfg.Bind(pc, "Enabled", true,
                "Read-only recognition of friendly human players' missions so the AI Director prioritizes neglected support/defence roles "
                + "(AWACS, EW/SOJ, Logistics, Defence CAP) and avoids duplicating or crowding out player runs.");
            PlayerComplementStrength = cfg.Bind(pc, "Strength", 1.0f,
                new ConfigDescription("Scaling strength for player-complement priority multipliers and role-pool shifts (0 = off, 1 = normal, 2 = strong).",
                    new AcceptableValueRange<float>(0f, 2f)));
            PlayerComplementSuppressAwacs = cfg.Bind(pc, "SuppressDuplicateAwacs", true,
                "Do not demand a new AI AWACS sortie while a live friendly human player is already flying an AWACS aircraft.");
            PlayerComplementSuppressEw = cfg.Bind(pc, "SuppressDuplicateEw", true,
                "Avoid spawning a duplicate dedicated AI EW/SOJ sortie on small AI limits while a friendly human player is flying EW.");
            PlayerComplementEwSupport = cfg.Bind(pc, "PlayerStrikeEwSupport", true,
                "Automatically post high-priority JamCoordinator requests against known enemy radar SAMs ahead of friendly Strike/SEAD players.");
            PlayerComplementDeconflictTargets = cfg.Bind(pc, "DeconflictTargets", true,
                "Softly reduce priority on Strike/SEAD targets and logistics needs that a friendly human player is already heading straight toward.");
            PlayerComplementMaxPoolShift = cfg.Bind(pc, "MaxPoolShiftToDefence", 0.15f,
                new ConfigDescription("Maximum fraction of AI RolePools budget shifted from Offence toward Defence/Flex when players are focused on offence.",
                    new AcceptableValueRange<float>(0f, 0.25f)));
        }

        public static bool On => Enabled != null && Enabled.Value;

        /// <summary>Whether the faction gets a director (<see cref="Factions"/>).</summary>
        public static bool Directs(string factionName)
        {
            string list = Factions != null ? Factions.Value : null;
            if (string.IsNullOrWhiteSpace(list))
            {
                return true;
            }
            foreach (string part in list.Split(','))
            {
                if (string.Equals(part.Trim(), factionName, System.StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool PackagesOn => On && Packages.Value;

        public static bool DirectedSorties => On && (Sortie.Value == SortieMode.Directed || Sortie.Value == SortieMode.Exclusive);

        /// <summary>Phase 11: only the director spawns AI aircraft.</summary>
        public static bool ExclusiveSorties => On && Sortie.Value == SortieMode.Exclusive;

        public static RoleTuning RoleTuning => new RoleTuning
        {
            BomberContested = RoleBomberContested.Value,
            CostWeight = RoleCostWeight.Value,
            Floor = RoleFloor.Value,
        };

        public static LoadoutTuning LoadoutTuning => new LoadoutTuning
        {
            SmartCompose = LoadoutSmartCompose != null && LoadoutSmartCompose.Value,
            TopK = LoadoutTopK != null ? LoadoutTopK.Value : 3,
            DiversityBand = SortieDiversityBand != null ? SortieDiversityBand.Value : SortieChoice.DefaultDiversityBand,
            DiversityExponent = LoadoutDiversityExponent != null ? LoadoutDiversityExponent.Value : 1.5f,
            TopAirframeBand = TopAirframeBand != null ? TopAirframeBand.Value : SortieChoice.DefaultTopAirframeBand,
            RecentPenalty = LoadoutRecentPenalty != null ? LoadoutRecentPenalty.Value : 0.22f,
            KinematicsPreference = LoadoutKinematicsPreference == null || LoadoutKinematicsPreference.Value,
            PreserveStealthBays = LoadoutPreserveStealthBays == null || LoadoutPreserveStealthBays.Value,
            StealthRcsMax = LoadoutStealthRcsThreshold != null ? LoadoutStealthRcsThreshold.Value : SortieChoice.StealthRcsMax,
        };

        public static FuelTuning FuelTuning => new FuelTuning
        {
            CapSeconds = FuelCapMinutes.Value * 60f,
            CombatSeconds = FuelCombatSeconds.Value,
            StrikeSeconds = FuelStrikeSeconds.Value,
            Reserve = FuelReserve.Value,
            MinFraction = FuelMinFraction.Value,
            RouteFactor = FuelRouteFactor.Value,
            ClimbSeconds = 60f,
            SpawnMargin = FuelSpawnMargin.Value,
            SupportSeconds = FuelSupportSeconds.Value,
        };

        public static PoolTuning PoolTuning => new PoolTuning
        {
            Defence = PoolDefence.Value,
            Offence = PoolOffence.Value,
            Flex = PoolFlex.Value,
            PostureShift = PoolPostureShift.Value,
        };

        public static PlayerComplementTuning PlayerComplementTuning => new PlayerComplementTuning
        {
            Enabled = PlayerComplementEnabled == null || PlayerComplementEnabled.Value,
            Strength = PlayerComplementStrength != null ? PlayerComplementStrength.Value : 1.0f,
            SuppressDuplicateAwacs = PlayerComplementSuppressAwacs == null || PlayerComplementSuppressAwacs.Value,
            SuppressDuplicateEw = PlayerComplementSuppressEw == null || PlayerComplementSuppressEw.Value,
            PlayerStrikeEwSupport = PlayerComplementEwSupport == null || PlayerComplementEwSupport.Value,
            DeconflictStrikeTargets = PlayerComplementDeconflictTargets == null || PlayerComplementDeconflictTargets.Value,
            DeconflictLogisticsNeeds = PlayerComplementDeconflictTargets == null || PlayerComplementDeconflictTargets.Value,
            MaxPoolShiftToDefence = PlayerComplementMaxPoolShift != null ? PlayerComplementMaxPoolShift.Value : 0.15f,
        };

        public static float AlrOf(MissionType role)
        {
            switch (role)
            {
                case MissionType.Strike: return AlrStrike.Value;
                case MissionType.Sead: return AlrSead.Value;
                case MissionType.Soj: return AlrSoj != null ? AlrSoj.Value : 0.18f;
                case MissionType.Escort: return AlrEscort.Value;
                case MissionType.Cap: return AlrCap.Value;
                case MissionType.Intercept: return AlrIntercept.Value;
                case MissionType.Awacs: return AlrAwacs.Value;
                default: return AlrStrike.Value;
            }
        }
    }
}

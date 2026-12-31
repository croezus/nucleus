using BepInEx.Configuration;
using Nucleus.Pure.Risk;

namespace Nucleus.Core
{
    /// <summary>Which enemy units the risk map counts.</summary>
    internal enum RiskKnowledge
    {
        /// <summary>Only what the faction has been told (the faction's vanilla tracking database).</summary>
        Picture,
        /// <summary>Every enemy unit at its true position. For router tests only: bots then avoid SAMs nobody has seen.</summary>
        Omniscient,
    }

    /// <summary>Which layer the M-key <c>RiskMapOverlay</c> renders.</summary>
    internal enum RiskOverlayLayer
    {
        /// <summary>Detection-gated Engagement + Aircraft risk (what bots actually fly on).</summary>
        Combined = 0,
        /// <summary>Raw air-defence + aircraft weapon envelopes + assumed base / cluster danger (without Detection gating).</summary>
        Engagement = 1,
        /// <summary>Enemy surface + airborne radar Detection coverage by altitude, terrain DEM, clutter, and live aircraft RCS.</summary>
        Detection = 2,
    }

    /// <summary>
    /// Config of phase 4 (risk map, ALR) and its first consumer (risk-aware routes to ground targets and objectives).
    /// All values apply live; a new cell size rebuilds the map.
    /// </summary>
    internal static class RiskConfig
    {
        public static ConfigEntry<bool> Enabled;
        public static ConfigEntry<RiskKnowledge> Knowledge;
        public static ConfigEntry<float> CellSize;
        public static ConfigEntry<int> MaxCells;
        public static ConfigEntry<float> RebuildSeconds;
        public static ConfigEntry<int> CellsPerFrame;
        public static ConfigEntry<float> MaxMsPerFrame;
        public static ConfigEntry<float> NapTop;
        public static ConfigEntry<float> LowTop;
        public static ConfigEntry<float> MaskTop;
        public static ConfigEntry<float> GeneralTop;
        public static ConfigEntry<float> NapRef;
        public static ConfigEntry<float> LowRef;
        public static ConfigEntry<float> MaskRef;
        public static ConfigEntry<float> GeneralRef;
        public static ConfigEntry<float> VeryHighRef;

        public static ConfigEntry<float> AdMinAntiAir;
        public static ConfigEntry<float> PkSamRadar;
        public static ConfigEntry<float> PkSamIr;
        public static ConfigEntry<float> PkSamOther;
        public static ConfigEntry<float> PkGun;
        public static ConfigEntry<float> PkAircraft;
        public static ConfigEntry<float> FullFraction;
        public static ConfigEntry<float> AirMemory;
        public static ConfigEntry<float> AirTrackMaxAge;
        public static ConfigEntry<float> AwacsTrackMaxAge;
        public static ConfigEntry<float> AirExtraRange;
        public static ConfigEntry<bool> AirborneRadars;
        public static ConfigEntry<float> AirDetectionMemory;
        public static ConfigEntry<bool> StealthRcs;
        public static ConfigEntry<float> StealthRefRcs;
        public static ConfigEntry<float> StealthMinFactor;
        public static ConfigEntry<float> StealthDetectionRisk;
        public static ConfigEntry<float> JammedRiskFactor;
        public static ConfigEntry<float> JammedGraceSeconds;
        public static ConfigEntry<bool> RadarSamOwnTerrainLos;
        public static ConfigEntry<bool> ScoutClearEnabled;
        public static ConfigEntry<float> ScoutClearRangeMeters;
        public static ConfigEntry<float> ScoutClearTtlSeconds;

        public static ConfigEntry<bool> Routing;
        public static ConfigEntry<float> NodeSize;
        public static ConfigEntry<float> MaxPlanMsPerFrame;
        public static ConfigEntry<float> Weight;
        public static ConfigEntry<float> AlrPenalty;
        public static ConfigEntry<float> AlrStrike;
        public static ConfigEntry<float> AlrFighter;
        public static ConfigEntry<float> MechanicalAlrMultiplier;
        public static ConfigEntry<bool> AmmoRiskScaling;
        public static ConfigEntry<float> AmmoRiskMinMultiplier;
        public static ConfigEntry<float> CruiseSalvoAlrBonus;
        public static ConfigEntry<float> MaxDetour;
        public static ConfigEntry<bool> Checkpoints;
        public static ConfigEntry<bool> MapDefence;
        public static ConfigEntry<float> MinGain;
        public static ConfigEntry<float> ReplanSeconds;
        public static ConfigEntry<float> MinReplanSeconds;
        public static ConfigEntry<float> TerminalMin;
        public static ConfigEntry<float> TerminalRangeFactor;
        public static ConfigEntry<float> AradCommitFraction;
        public static ConfigEntry<bool> HighSead;
        public static ConfigEntry<bool> SeadPopUp;
        public static ConfigEntry<bool> SeadStandoffLaunch;
        public static ConfigEntry<float> WaypointRadius;
        public static ConfigEntry<bool> RouteTransit;
        public static ConfigEntry<bool> StrikeRouteAvoidAir;
        public static ConfigEntry<bool> StealthVeryHighRouting;
        public static ConfigEntry<float> VeryHighMinRouteMeters;
        public static ConfigEntry<bool> SafeHold;
        public static ConfigEntry<bool> AttackPoint;

        public static ConfigEntry<bool> Targets;
        public static ConfigEntry<bool> AirInSamCover;
        public static ConfigEntry<float> AirSamCoverAlrFactor;
        public static ConfigEntry<float> InterceptCoverLimit;
        public static ConfigEntry<float> RingFraction;
        public static ConfigEntry<int> RingSamples;

        public static ConfigEntry<float> DumpEverySeconds;
        public static ConfigEntry<KeyboardShortcut> KeyDump;
        public static ConfigEntry<int> SyntheticThreats;
        public static ConfigEntry<float> SyntheticAreaKm;

        // 0.20.5+: live RiskMap heatmap overlay on the M-key DynamicMap.
        public static ConfigEntry<bool> OverlayEnabled;
        public static ConfigEntry<bool> OverlayAutoBand;
        public static ConfigEntry<int> OverlayBand;
        public static ConfigEntry<RiskOverlayLayer> OverlayLayer;
        public static ConfigEntry<bool> OverlayShowAircraft;
        public static ConfigEntry<bool> OverlayShowHazards;
        public static ConfigEntry<string> OverlayFaction;
        public static ConfigEntry<float> OverlayAlpha;
        public static ConfigEntry<KeyboardShortcut> KeyOverlayToggle;
        public static ConfigEntry<KeyboardShortcut> KeyOverlayBand;
        public static ConfigEntry<KeyboardShortcut> KeyOverlayLayer;

        public static void Bind(ConfigFile cfg)
        {
            const string s = "RiskMap";
            Enabled = cfg.Bind(s, "Enabled", true,
                "Master switch of phase 4: a risk map per faction (known enemy air defence + an aircraft layer with memory) in five "
                + "altitude bands (Nap / Low / Mask / General / VeryHigh). Off = no map, no risk-aware routes (vanilla routes).");
            Knowledge = cfg.Bind(s, "Knowledge", RiskKnowledge.Picture,
                "Picture: threats known to the faction via its shared datalink (FactionHQ.trackingDatabase). Omniscient: every enemy unit (router tests only).");
            CellSize = cfg.Bind(s, "CellMeters", 2000f,
                new ConfigDescription("Risk cell size, m. Chunks of 16 x 16 cells exist only where a threat reaches.", new AcceptableValueRange<float>(250f, 20000f)));
            MaxCells = cfg.Bind(s, "MaxCells", 300000,
                new ConfigDescription("Cell budget per faction; above it the cell size doubles (ROADMAP §1.3).", new AcceptableValueRange<int>(10000, 5000000)));
            RebuildSeconds = cfg.Bind(s, "RebuildSeconds", 15f,
                new ConfigDescription("How often each faction re-reads its known threats (air defence restamped only when it changes; the "
                    + "aircraft layer every cycle).", new AcceptableValueRange<float>(2f, 120f)));
            CellsPerFrame = cfg.Bind(s, "CellsPerFrame", 1500,
                new ConfigDescription("Cells stamped per physics step for all factions together (spreads a rebuild over frames).",
                    new AcceptableValueRange<int>(200, 1000000)));
            MaxMsPerFrame = cfg.Bind(s, "MaxMsPerFrame", 1f,
                new ConfigDescription("Time the map may take per rendered frame, all factions together, ms (more with time acceleration). A lower "
                    + "value makes a rebuild take more frames. Line of sight is computed on a background thread.", new AcceptableValueRange<float>(0.1f, 20f)));

            const string bands = "RiskMap.Bands";
            NapTop = cfg.Bind(bands, "NapTopMeters", RiskBands.DefaultNapTop, "Top of the nap band (hard terrain following), m above ground (bands are AGL, as the vanilla engagement rule).");
            LowTop = cfg.Bind(bands, "LowTopMeters", RiskBands.DefaultLowTop, "Top of the low band (terrain following), m above ground.");
            MaskTop = cfg.Bind(bands, "MaskTopMeters", RiskBands.DefaultMaskTop, "Top of the mask band (hill and mountain masking), m above ground.");
            GeneralTop = cfg.Bind(bands, "GeneralTopMeters", RiskBands.DefaultGeneralTop, "Top of the general band (no terrain masking), m above ground (14630 m = 48,000 ft; from here up is VeryHigh).");
            NapRef = cfg.Bind(bands, "NapReferenceMeters", RiskBands.DefaultNapRef, "Altitude at which the nap band's coverage is computed.");
            LowRef = cfg.Bind(bands, "LowReferenceMeters", RiskBands.DefaultLowRef, "Same for the low band.");
            MaskRef = cfg.Bind(bands, "MaskReferenceMeters", RiskBands.DefaultMaskRef, "Same for the mask band; also the height flown there.");
            GeneralRef = cfg.Bind(bands, "GeneralReferenceMeters", RiskBands.DefaultGeneralRef, "Same for the general band; also the height flown there (a weapon whose maxAltitude is lower does not show in it).");
            VeryHighRef = cfg.Bind(bands, "VeryHighReferenceMeters", RiskBands.DefaultVeryHighRef, "Same for the very-high stratospheric band (short/medium SAMs drop out and 3D slant range shrinks stealth radar domes).");

            const string threats = "RiskMap.Threats";
            AdMinAntiAir = cfg.Bind(threats, "AirDefenceMinAntiAir", 0.3f,
                new ConfigDescription("A surface unit's weapon counts as air defence when its effectiveness.antiAir is at least this and not "
                    + "below antiSurface (the A-A rule of phase 2).", new AcceptableValueRange<float>(0f, 1f)));
            PkSamRadar = cfg.Bind(threats, "PkRadarSam", 0.65f,
                new ConfigDescription("Peak kill probability of a radar-guided SAM inside its inner core (decays with range; gated by surface-radar Detection).",
                    new AcceptableValueRange<float>(0f, 0.99f)));
            PkSamIr = cfg.Bind(threats, "PkIrSam", 0.48f, new ConfigDescription("Peak kill probability of an IR SAM inside its inner core (decays with range).", new AcceptableValueRange<float>(0f, 0.99f)));
            PkSamOther = cfg.Bind(threats, "PkOtherSam", 0.45f, new ConfigDescription("Same, a SAM with another seeker.", new AcceptableValueRange<float>(0f, 0.99f)));
            PkGun = cfg.Bind(threats, "PkGun", 0.78f, new ConfigDescription("Peak kill probability of SPAAG / anti-aircraft guns at close range (very lethal close up, falls off steeply with range).", new AcceptableValueRange<float>(0f, 0.99f)));
            PkAircraft = cfg.Bind(threats, "PkAircraft", 0.3f,
                new ConfigDescription("Same, a known enemy aircraft with air-to-air weapons (the aircraft layer).", new AcceptableValueRange<float>(0f, 0.99f)));
            FullFraction = cfg.Bind(threats, "FullPkFraction", 0.35f,
                new ConfigDescription("Inner core fraction where peak lethality holds before decaying with range.",
                    new AcceptableValueRange<float>(0f, 1f)));
            AirMemory = cfg.Bind(threats, "AirMemory", 0.83f,
                new ConfigDescription("Aircraft layer EMA decay per cycle after departing (immediate attack when spotted; BMS AlrAirMemoryPercent 83): a CAP that left stays "
                    + "dangerous for a while.", new AcceptableValueRange<float>(0f, 0.99f)));
            AirTrackMaxAge = cfg.Bind(threats, "AirTrackMaxAgeSeconds", 30f,
                new ConfigDescription("An enemy aircraft not detected for this long is no longer stamped at its last known position (weapons and "
                    + "directional radar); its zone then fades with AirMemory. 0 = no limit (stays until the aircraft is destroyed).",
                    new AcceptableValueRange<float>(0f, 600f)));
            AwacsTrackMaxAge = cfg.Bind(threats, "AwacsTrackMaxAgeSeconds", 120f,
                new ConfigDescription("Same for an all-round airborne radar (AWACS), which orbits slowly. 0 = no limit.",
                    new AcceptableValueRange<float>(0f, 1800f)));
            AirExtraRange = cfg.Bind(threats, "AircraftExtraMeters", 10000f,
                new ConfigDescription("An enemy aircraft's reach = its best A-A weapon range + min(this, weaponRange) (it moves).", new AcceptableValueRange<float>(0f, 100000f)));
            AirborneRadars = cfg.Bind(threats, "AirborneRadars", true,
                "0.22.9: include enemy aircraft with active unjammed radars (AWACS radomes at 1.0x, directional fighter radars at 0.75x) in the Detection layer and SAM datalink gating.");
            AirDetectionMemory = cfg.Bind(threats, "AirDetectionMemory", 0.35f,
                new ConfigDescription("Airborne-radar Detection layer EMA decay per cycle after an emitter departs, turns off, or is jammed (immediate attack when active).",
                    new AcceptableValueRange<float>(0f, 0.95f)));
            StealthRcs = cfg.Bind(threats, "StealthRcs", true,
                "A radar SAM counts for a stealth aircraft only where its own radar sees it, by the game's live Unit.RCS^0.25 law (IR SAMs and guns stay 100 %).");
            StealthRefRcs = cfg.Bind(threats, "StealthRefRcs", 1.0f,
                new ConfigDescription("Reference RCS (m²) of a non-stealth fighter (rcsFactor = 1.0).", new AcceptableValueRange<float>(0.1f, 20f)));
            StealthMinFactor = cfg.Bind(threats, "StealthMinFactor", 0.18f,
                new ConfigDescription("SAMs whose radar is not known: minimum range multiplier for very low-RCS stealth aircraft (0.18 matches 0.001^0.25 for Vortex and 0.0025^0.25 = 0.224 for Alkyon).", new AcceptableValueRange<float>(0.1f, 1f)));
            StealthDetectionRisk = cfg.Bind(threats, "StealthDetectionRisk", 0.22f,
                new ConfigDescription("Ambient radar-detection risk floor for ultra-stealth aircraft when detected by enemy surface/airborne radars so A* routes around radar domes and hugs terrain shadows without blocking targets.", new AcceptableValueRange<float>(0.03f, 0.40f)));
            JammedRiskFactor = cfg.Bind(threats, "JammedRiskFactor", 0.10f,
                new ConfigDescription("Peak kill-probability multiplier applied to an enemy radar SAM on the RiskMap while its radar is actively jammed (0.0 = fully removed, 0.10 = 90% reduced).",
                    new AcceptableValueRange<float>(0f, 1f)));
            JammedGraceSeconds = cfg.Bind(threats, "JammedGraceSeconds", 3.0f,
                new ConfigDescription("Seconds to hold a SAM's jammed state on the RiskMap after jamming drops to avoid grid thrashing on brief flickers.",
                    new AcceptableValueRange<float>(0f, 15f)));
            RadarSamOwnTerrainLos = cfg.Bind(threats, "RadarSamOwnTerrainLos", true,
                "0.22.9: apply DEM terrain line-of-sight occlusion to radar SAM engagement stamps (so the Engagement layer reflects mountain shadows).");
            ScoutClearEnabled = cfg.Bind(threats, "ScoutClearEnabled", true,
                "0.22.9: clear synthetic EnemyAirbase/EnemyCluster baseline hazards once friendly aircraft scout the area with LOS and detect no enemy air defences.");
            ScoutClearRangeMeters = cfg.Bind(threats, "ScoutClearRangeMeters", 10000f,
                new ConfigDescription("Maximum optical/recon range from a friendly aircraft to scout-clear a baseline hazard area, m.",
                    new AcceptableValueRange<float>(2000f, 30000f)));
            ScoutClearTtlSeconds = cfg.Bind(threats, "ScoutClearTtlSeconds", 0f,
                new ConfigDescription("Seconds a scouted-clear baseline hazard stays suppressed; 0 = persistent until enemy air defences are detected there.",
                    new AcceptableValueRange<float>(0f, 3600f)));

            const string routes = "RiskMap.Routes";
            Routing = cfg.Bind(routes, "Enabled", true,
                "Bots fly to a ground target (vanilla FlyToTarget, brain delegate) and the brain's transit to an objective along the safest "
                + "route on the risk map. Off = straight, as vanilla.");
            RouteTransit = cfg.Bind(routes, "BrainTransit", true, "Also route the brain's transit to its objective (task mode).");
            StrikeRouteAvoidAir = cfg.Bind(routes, "StrikeRouteAvoidAir", true,
                "0.22.9: allow Strike/SEAD transit routes to flank around known enemy aircraft engagement zones (target selection and Director planning remain AD-only).");
            StealthVeryHighRouting = cfg.Bind(routes, "StealthVeryHighRouting", true,
                "Allow stealth fixed-wing aircraft with >= 48kft engine ceiling to evaluate and fly VeryHigh stratospheric transit/attack routes when lower bands are hot.");
            VeryHighMinRouteMeters = cfg.Bind(routes, "VeryHighMinRouteMeters", AltBandPolicy.DefaultMinRouteMeters,
                new ConfigDescription("Minimum route leg length, m, to consider climbing into the General or VeryHigh band.", new AcceptableValueRange<float>(5000f, 100000f)));
            Checkpoints = cfg.Bind(routes, "Checkpoints", true,
                "Checkpoint plans for fixed-wing routing: there is always a plan (a straight "
                + "line has its risk checked too), a goal whose way is above the acceptable risk with no detour is held short of, and after a "
                + "defence the bot continues from the nearest checkpoint ahead. Off = the earlier waypoint steering.");
            MapDefence = cfg.Bind(routes, "MapDefence", true,
                "Defensive turns read the risk map: of two equal beams, cranks or escape headings the bot takes the one with less air-defence risk "
                + "over the next 15 s and nearer to its route. A missile under 6 s from impact is answered by geometry alone, the map only breaks "
                + "ties. Off = the shorter turn, as before.");
            SafeHold = cfg.Bind(routes, "SafeHold", true,
                "A bot with nothing to attack holds short of known air defence: when the point it would fly to or orbit (vanilla: the "
                + "closest objective; idle patrol; the brain's task anchor) is above its acceptable risk, it holds at the safest point of "
                + "the nearest ring around it that is under that risk. Off = it flies there, as vanilla (0.6.0 runs: free strikers "
                + "orbited an objective inside IR SAM cover and died).");
            AttackPoint = cfg.Bind(routes, "AttackPoint", false,
                "A bot flying to a ground target whose straight-in launch point (RingFraction x weapon range, on the line from the bot) "
                + "is above its acceptable risk routes to the safest point of that ring instead and attacks from there. Off = the route "
                + "ends at the terminal radius and the bot flies straight in. Off by default: in 0.6.3 runs (`NUC_PackageHot`, director off) it raised the A-19 losses to IR SAMs from 4 of 8 to 12 of 12, since a launch point that is safe by the model still commits the striker, which then closes after the launch.");
            NodeSize = cfg.Bind(routes, "NodeMeters", 4000f,
                new ConfigDescription("Node spacing of the route search (A*).", new AcceptableValueRange<float>(500f, 50000f)));
            MaxPlanMsPerFrame = cfg.Bind(routes, "MaxPlanMsPerFrame", 1f,
                new ConfigDescription("Time route planning may take per rendered frame, all bots together, ms (more with time acceleration). Plans wait "
                    + "in a queue and are spread over frames; a bot keeps its old route until the new one is ready.", new AcceptableValueRange<float>(0.1f, 20f)));
            Weight = cfg.Bind(routes, "RiskWeight", 20f,
                new ConfigDescription("Route cost per metre = 1 + weight · risk.", new AcceptableValueRange<float>(0f, 1000f)));
            AlrPenalty = cfg.Bind(routes, "AlrPenalty", 50f,
                new ConfigDescription("Extra cost per metre in cells above the acceptable risk (outside the target area).", new AcceptableValueRange<float>(0f, 10000f)));
            AlrStrike = cfg.Bind(routes, "AlrStrike", 0.42f,
                new ConfigDescription("Acceptable level of risk of a bot with air-to-ground stores.", new AcceptableValueRange<float>(0f, 1f)));
            AlrFighter = cfg.Bind(routes, "AlrFighter", 0.65f,
                new ConfigDescription("Acceptable level of risk of other bots.", new AcceptableValueRange<float>(0f, 1f)));
            MechanicalAlrMultiplier = cfg.Bind(routes, "MechanicalAlrMultiplier", 1.0f,
                new ConfigDescription("0.35: ALR multiplier for unmanned UCAVs (Pilot.Category.Mechanical, e.g. Q-4D Hammerhead). Lowered to 1.0 so small-bay UCAVs are cautious by default and improve hangar reuse.", new AcceptableValueRange<float>(0.5f, 2f)));
            AmmoRiskScaling = cfg.Bind(routes, "AmmoRiskScaling", true,
                "Scale live ALR by remaining missile count (cautious on last 1–2 missiles and small-bay loads like Hammerhead; slight confidence bonus on heavy cruise-missile salvos like Darkreach).");
            AmmoRiskMinMultiplier = cfg.Bind(routes, "AmmoRiskMinMultiplier", AmmoRiskPolicy.DefaultMinAlrMultiplier,
                new ConfigDescription("Minimum ALR multiplier when down to last/zero missiles.", new AcceptableValueRange<float>(0.30f, 1.00f)));
            CruiseSalvoAlrBonus = cfg.Bind(routes, "CruiseSalvoAlrBonus", AmmoRiskPolicy.DefaultCruiseSalvoAlrBonus,
                new ConfigDescription("Maximum ALR multiplier for heavy standoff cruise-missile salvos (>= 10 rounds, e.g. Darkreach).", new AcceptableValueRange<float>(1.00f, 1.40f)));
            MaxDetour = cfg.Bind(routes, "MaxDetour", 2f,
                new ConfigDescription("A route longer than this times the straight line is not flown.", new AcceptableValueRange<float>(1f, 10f)));
            MinGain = cfg.Bind(routes, "MinGain", 0.2f,
                new ConfigDescription("A route is flown only when its exposure is at least this fraction below the straight line's (or its "
                    + "worst cell 0.05 lower).", new AcceptableValueRange<float>(0f, 1f)));
            ReplanSeconds = cfg.Bind(routes, "ReplanSeconds", 30f,
                new ConfigDescription("A route is planned again this often.", new AcceptableValueRange<float>(5f, 600f)));
            MinReplanSeconds = cfg.Bind(routes, "MinReplanSeconds", 12f,
                new ConfigDescription("At most this often when the map or the band changed.", new AcceptableValueRange<float>(1f, 120f)));
            TerminalMin = cfg.Bind(routes, "TerminalMinMeters", 6000f,
                new ConfigDescription("Within max(this, weapon range · TerminalRangeFactor) of the target the bot flies straight (vanilla attack).",
                    new AcceptableValueRange<float>(0f, 100000f)));
            TerminalRangeFactor = cfg.Bind(routes, "TerminalRangeFactor", 1.2f,
                new ConfigDescription("See TerminalMinMeters.", new AcceptableValueRange<float>(0f, 10f)));
            AradCommitFraction = cfg.Bind(routes, "AradCommitFraction", AttackCommit.DefaultAradFraction,
                new ConfigDescription("Anti-radar missiles with a range of 25 km or more: the route ends and the bot is committed to the attack "
                    + "at this fraction of the missile's range instead of range x TerminalRangeFactor. It still launches from further out as "
                    + "soon as it sees the target.", new AcceptableValueRange<float>(0.2f, 1.2f)));
            HighSead = cfg.Bind(routes, "HighSead", true,
                "Big aircraft with anti-radar missiles on a SEAD sortie fly as high as is safe (very high, else general) and keep that height to "
                + "the launch. Off = as low as possible, like everyone else.");
            SeadStandoffLaunch = cfg.Bind(routes, "SeadStandoffLaunch", true,
                "With HighSead: these aircraft wait, climb and launch at 65-85 % of their missile's range, on their own side, at an altitude that "
                + "sees the radar over the terrain. Off = they wait at the package's rendezvous.");
            SeadPopUp = cfg.Bind(routes, "SeadPopUp", true,
                "Fighters with long-range anti-radar missiles on a SEAD sortie fly in low, climb just before their launch point until they see the "
                + "radar, fire and leave low. At a radar whose missiles reach too far for any safe launch point (StratoLance) every SEAD aircraft "
                + "goes to the least dangerous one and fires, whatever the risk. Off = fighters stay low, and such a radar is left alone.");
            WaypointRadius = cfg.Bind(routes, "WaypointRadiusMeters", 3000f,
                new ConfigDescription("A waypoint counts as reached within this distance.", new AcceptableValueRange<float>(200f, 20000f)));

            const string targets = "RiskMap.Targets";
            Targets = cfg.Bind(targets, "Enabled", true,
                "Target choice (phase 2 ChooseHQTarget replacement) skips a ground target that is too dangerous for the weapon: the bot is "
                + "outside the weapon's range and no point on a ring of RingFraction x that range around the target is under the bot's "
                + "acceptable risk (AlrStrike / AlrFighter). Stops a striker from attacking a SAM that outranges its weapons.");
            AirInSamCover = cfg.Bind(targets, "AirInSamCover", true,
                "Phase 10: an enemy aircraft inside known air-defence cover above the fighter's ALR (at the bandit's altitude band, own "
                + "suppressed threats left out) scores far lower as a target, and the brain does not commit, "
                + "intercept or turn to look at it; a fight that drifts into the cover is left (Brain.Separation.SamCover).");
            AirSamCoverAlrFactor = cfg.Bind(targets, "AirSamCoverAlrFactor", 1f,
                new ConfigDescription("Air fights count as in SAM cover above this fraction of the bot's ALR (target choice, BVR commit, the "
                    + "break-off). 0.15.2: 0.5 made escorts refuse bandits over most of a RadarSAM1's 15 km and the strikers were lost to them "
                    + "(NUC_Package-solo x5: 8 of 25 alive vs 23 of 25).", new AcceptableValueRange<float>(0.05f, 1f)));
            InterceptCoverLimit = cfg.Bind(targets, "InterceptCoverLimit", 0.5f,
                new ConfigDescription("Interceptors accept at most this air-defence risk in a fight and on the way to it, whatever their ALR; "
                    + "with the way closed they wait outside and after 60 s get another task. One radar SAM gives up to 0.65. 1 = only the ALR.",
                    new AcceptableValueRange<float>(0.05f, 1f)));
            RingFraction = cfg.Bind(targets, "RingFraction", 0.9f,
                new ConfigDescription("Attack points are checked at this fraction of the weapon's max range from the target.",
                    new AcceptableValueRange<float>(0.1f, 1f)));
            RingSamples = cfg.Bind(targets, "RingSamples", 12,
                new ConfigDescription("Bearings checked on the ring.", new AcceptableValueRange<int>(1, 72)));

            const string dev = "RiskMap.Dev";
            DumpEverySeconds = cfg.Bind(dev, "DumpEverySeconds", 0f,
                new ConfigDescription("Write every faction's grid to a JSON file this often (0 = only on the hotkey). Tools/riskmap.py draws it.",
                    new AcceptableValueRange<float>(0f, 3600f)));
            KeyDump = cfg.Bind(dev, "DumpKey", new KeyboardShortcut(UnityEngine.KeyCode.R, UnityEngine.KeyCode.LeftControl, UnityEngine.KeyCode.LeftShift),
                "Write every faction's risk grid to a JSON file now.");
            SyntheticThreats = cfg.Bind(dev, "SyntheticThreats", 0,
                new ConfigDescription("Profiling only: this many fake SAM sites per faction, spread over SyntheticAreaKm.", new AcceptableValueRange<int>(0, 5000)));
            SyntheticAreaKm = cfg.Bind(dev, "SyntheticAreaKm", 0f,
                new ConfigDescription("Side of the square the fake SAMs are spread over (0 = the map). Larger than the map = an artificially large map.",
                    new AcceptableValueRange<float>(0f, 5000f)));

            const string ov = "RiskMap.Overlay";
            OverlayEnabled = cfg.Bind(ov, "Enabled", true,
                "0.20.5: draw the active faction's RiskMap heatmap on top of the M-key tactical map (debug). Applies live.");
            OverlayAutoBand = cfg.Bind(ov, "AutoBand", true,
                "Draw the altitude band of the selected bot: the one its route is planned in, or the one it is in when it flies no route. Without a selected bot of the shown faction, Band is drawn.");
            OverlayBand = cfg.Bind(ov, "Band", 0,
                new ConfigDescription("Altitude band drawn on the map when AutoBand is off or has no bot to follow (radar altitude / AGL): 0 = Nap (< 45 m), 1 = Low (45–304 m), 2 = Mask (304–609 m), 3 = General (609–14630 m), 4 = VeryHigh (>= 14630 m / 48kft).",
                    new AcceptableValueRange<int>(0, RiskBands.Count - 1)));
            OverlayLayer = cfg.Bind(ov, "Layer", RiskOverlayLayer.Combined,
                "Layer drawn on the M-key map: Combined (Detection-gated AD + Aircraft), Engagement (raw AD + Aircraft weapon zones), or Detection (surface + airborne radar coverage).");
            OverlayShowAircraft = cfg.Bind(ov, "ShowAircraft", true,
                "Draw the weapon zones of known enemy aircraft in the Combined and Engagement layers. Changes the picture only, not the risk bots fly on.");
            OverlayShowHazards = cfg.Bind(ov, "ShowAssumedHazards", true,
                "Draw the assumed danger around enemy airbases and ground clusters in the Combined and Engagement layers. Changes the picture only, not the risk bots fly on.");
            OverlayFaction = cfg.Bind(ov, "Faction", "",
                "Faction whose RiskMap is drawn (e.g. Boscali / Primeva); empty = selected bot's faction, else player faction, else first.");
            OverlayAlpha = cfg.Bind(ov, "Alpha", 0.55f,
                new ConfigDescription("Opacity multiplier of the RiskMap heatmap overlay.", new AcceptableValueRange<float>(0.1f, 1f)));
            KeyOverlayToggle = cfg.Bind(ov, "ToggleKey", new KeyboardShortcut(UnityEngine.KeyCode.M, UnityEngine.KeyCode.LeftControl, UnityEngine.KeyCode.LeftShift),
                "Toggle the RiskMap overlay on the M-key tactical map.");
            KeyOverlayBand = cfg.Bind(ov, "CycleBandKey", new KeyboardShortcut(UnityEngine.KeyCode.V, UnityEngine.KeyCode.LeftControl, UnityEngine.KeyCode.LeftShift),
                "Cycle the RiskMap overlay altitude band (Auto -> Nap -> Low -> Mask -> General -> VeryHigh).");
            KeyOverlayLayer = cfg.Bind(ov, "CycleLayerKey", new KeyboardShortcut(UnityEngine.KeyCode.L, UnityEngine.KeyCode.LeftControl, UnityEngine.KeyCode.LeftShift),
                "Cycle the RiskMap overlay layer (Combined -> Engagement -> Detection).");
        }

        public static bool OverlayOn => On && OverlayEnabled != null && OverlayEnabled.Value;

        public static bool OverlayFollowsBand => OverlayAutoBand != null && OverlayAutoBand.Value;

        public static bool OverlayHidesAircraft => OverlayShowAircraft != null && !OverlayShowAircraft.Value;

        public static bool OverlayHidesHazards => OverlayShowHazards != null && !OverlayShowHazards.Value;

        public static bool On => Enabled != null && Enabled.Value;

        public static bool RoutingOn => On && Routing.Value;

        public static bool CheckpointsOn => RoutingOn && Checkpoints != null && Checkpoints.Value;

        public static bool MapDefenceOn => On && MapDefence != null && MapDefence.Value;

        public static bool TargetsOn => On && Targets != null && Targets.Value;

        public static RiskBands Bands => new RiskBands(
            NapTop.Value, LowTop.Value, MaskTop.Value, GeneralTop.Value,
            NapRef.Value, LowRef.Value, MaskRef.Value, GeneralRef.Value, VeryHighRef.Value);

        public static float PkOf(ThreatClass c)
        {
            switch (c)
            {
                case ThreatClass.SamRadar: return PkSamRadar.Value;
                case ThreatClass.SamIr: return PkSamIr.Value;
                case ThreatClass.SamOther: return PkSamOther.Value;
                case ThreatClass.Gun: return PkGun.Value;
                case ThreatClass.Aircraft: return PkAircraft.Value;
                default: return 0f;
            }
        }
    }
}

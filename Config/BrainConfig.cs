using BepInEx.Configuration;
using Nucleus.Pure.Brain;

namespace Nucleus.Core
{
    /// <summary>
    /// Config of phase 3b (the pilot brain) and its features. The brain needs <c>Hosting.HostCombatState</c>.
    /// Every feature has its own switch; a feature that is off simply never proposes its mode, so a lower mode (and in the end
    /// vanilla, through the <c>delegate</c> mode) flies instead. All switches apply live.
    /// </summary>
    internal static class BrainConfig
    {
        public static ConfigEntry<bool> Enabled;

        // Global skill (applied once at spawn).

        // Framework.
        public static ConfigEntry<float> MinDwell;
        public static ConfigEntry<float> SpeedGain;
        public static ConfigEntry<bool> NoEnergyClimb;
        public static ConfigEntry<bool> FullBankInFight;
        public static ConfigEntry<int> FaultLimit;
        public static ConfigEntry<float> MaxThinkMsPerFrame;

        // Missile defeat and pre-warning reactions.
        public static ConfigEntry<bool> MissileDefeat;
        public static ConfigEntry<bool> TerrainMask;
        public static ConfigEntry<bool> AradEmcon;
        public static ConfigEntry<bool> GroundRadarOff;
        public static ConfigEntry<bool> StealthRadarSilence;
        public static ConfigEntry<float> StealthRadarMinOnSeconds;
        public static ConfigEntry<float> AradEmconMinHoldSeconds;
        public static ConfigEntry<float> AradEmconMaxHoldSeconds;
        public static ConfigEntry<bool> AssumedShot;
        public static ConfigEntry<bool> SpikeReaction;
        public static ConfigEntry<bool> DefenceErrors;
        public static ConfigEntry<float> HotAngle;

        // Own launches (any mode that has a shot) and BVR (0.17.0–0.17.3).
        public static ConfigEntry<bool> Bvr;
        public static ConfigEntry<bool> BvrLowAltitude;
        public static ConfigEntry<bool> BvrAltitudeTactics;
        public static ConfigEntry<bool> ClimbForShot;
        public static ConfigEntry<float> ClimbForShotMaxMeters;

        // Low-altitude (NOE) flight doctrine (0.22.6).
        public static ConfigEntry<bool> LowAltEnabled;
        public static ConfigEntry<float> LowAltBaseMeters;
        public static ConfigEntry<float> LowAltMaxMeters;
        public static ConfigEntry<bool> LowAltPopUp;
        public static ConfigEntry<bool> CruiseLaunchClimb;
        public static ConfigEntry<bool> NapEnabled;
        public static ConfigEntry<bool> TerrainFollow;
        public static ConfigEntry<bool> AdaptiveHold;
        public static ConfigEntry<bool> LowWayHome;
        public static ConfigEntry<bool> HomeGuard;
        public static ConfigEntry<bool> MaskSteer;
        public static ConfigEntry<bool> LowTurns;
        public static ConfigEntry<float> AgileMeters;
        public static ConfigEntry<float> NapMinSkill;
        public static ConfigEntry<bool> Launch;
        public static ConfigEntry<bool> FlareHold;
        public static ConfigEntry<bool> ShotPk;
        public static ConfigEntry<float> ShotPkScale;
        public static ConfigEntry<bool> AgShotPk;
        public static ConfigEntry<float> AgShotPkMin;
        public static ConfigEntry<bool> GlideBombSingleShot;
        public static ConfigEntry<bool> PrioritizeBlockingAd;
        /// <summary>The brain flies routes and stations itself (<c>NavigateMode</c>).</summary>
        public static ConfigEntry<bool> Navigate;
        public static ConfigEntry<bool> PkEstimateCountermeasures;
        public static ConfigEntry<float> PkFogNoise;
        public static ConfigEntry<float> ShootShootChance;
        public static ConfigEntry<int> MaxMissilesPerTarget;
        public static ConfigEntry<float> AwacsHuntAltitudeMeters;
        public static ConfigEntry<float> AwacsHuntMinLaunchAltMeters;
        public static ConfigEntry<float> AwacsHuntSalvoDelaySeconds;
        public static ConfigEntry<int> AwacsHuntMaxInFlight;
        public static ConfigEntry<float> CrankMargin;
        public static ConfigEntry<float> NotchSeconds;

        // Separation and fuel (0.17.0) + Egress / SamCover (0.19.0).
        public static ConfigEntry<bool> Separate;
        public static ConfigEntry<bool> SeparateWinchester;
        public static ConfigEntry<bool> GunOnlyRtb;
        public static ConfigEntry<bool> SeparateBingo;
        public static ConfigEntry<bool> SeparateDamaged;
        public static ConfigEntry<bool> LowFlares;
        public static ConfigEntry<int> LowFlareCount;
        public static ConfigEntry<bool> SeparateLostFight;
        public static ConfigEntry<bool> SeparateSamCover;
        public static ConfigEntry<bool> Egress;
        public static ConfigEntry<float> FuelBingoReserve;
        public static ConfigEntry<float> FuelJokerMargin;

        // Is a fight worth its risk (FightWorthGate).
        public static ConfigEntry<bool> FightWorthEnabled;
        public static ConfigEntry<float> FightWorthMinRatio;
        public static ConfigEntry<bool> ShortMissilesRtb;

        // WVR / BFM.
        public static ConfigEntry<bool> Wvr;
        public static ConfigEntry<bool> NewCore;

        /// <summary>V38: dogfights are decided by <see cref="Pure.Brain.Dogfight"/>.</summary>
        public static bool DogfightCore => NewCore != null && NewCore.Value;

        // BFM direct-stick flight control, MachHold throttle, low-speed TVC and dynamic AoA (R1).
        public static ConfigEntry<bool> BfmStick;
        public static ConfigEntry<bool> MachHold;
        public static ConfigEntry<bool> Tvc;
        public static ConfigEntry<bool> OverShoulder;
        public static ConfigEntry<bool> HighAoa;
        public static ConfigEntry<bool> FlatTurn;
        public static ConfigEntry<bool> PitchGuard;
        public static ConfigEntry<bool> HeloPitchGuard;
        public static ConfigEntry<bool> YawGuard;
        public static ConfigEntry<bool> YawGuardRudders;
        public static ConfigEntry<bool> HeloTerrain;
        public static ConfigEntry<bool> SlowClimb;
        public static ConfigEntry<float> FlatTurnMaxSkill;

        // Own eyes, lookout and per-sensor memory (0.16.2, R2-R4).
        public static ConfigEntry<bool> OwnVision;
        public static ConfigEntry<float> VisionBaseMeters;
        public static ConfigEntry<float> VisionRefRadius;
        public static ConfigEntry<float> VisionMinMeters;
        public static ConfigEntry<float> VisionMaxMeters;
        public static ConfigEntry<float> VisionGazeDeg;
        public static ConfigEntry<float> VisionPeripheral;
        public static ConfigEntry<float> VisionCloseMeters;
        public static ConfigEntry<float> VisionBlindConeDeg;
        public static ConfigEntry<float> VisionAfterburner;
        public static ConfigEntry<float> VisionFlare;

        public static bool OwnVisionOn => OwnVision != null && OwnVision.Value;

        /// <summary>The <c>Brain.Vision</c> tunables as one value (read per vision tick; cheap).</summary>
        public static VisionParams Vision => new VisionParams
        {
            BaseMeters = VisionBaseMeters.Value,
            RefRadius = VisionRefRadius.Value,
            MinMeters = VisionMinMeters.Value,
            MaxMeters = VisionMaxMeters.Value,
            GazeHalfDeg = VisionGazeDeg.Value,
            PeripheralFactor = VisionPeripheral.Value,
            CloseMeters = VisionCloseMeters.Value,
            BlindConeDeg = VisionBlindConeDeg.Value,
            NightFactor = 1f,
            AfterburnerFactor = VisionAfterburner.Value,
            FlareFactor = VisionFlare.Value,
            SunGlareDeg = 0f,
            SunGlareFactor = 1f,
        };

        // Guns.
        public static ConfigEntry<bool> Guns;
        public static ConfigEntry<bool> GunDefence;
        public static ConfigEntry<bool> TurretDefence;
        public static ConfigEntry<float> BurstSeconds;
        public static ConfigEntry<float> GunSigmaScale;
        public static ConfigEntry<float> AimTraceHz;
        public static ConfigEntry<bool> FineTrack;
        public static ConfigEntry<bool> FightTrace;
        public static ConfigEntry<bool> FocusTrace;

        // Flight assist (0.14.0).
        public static ConfigEntry<bool> Gloc;
        public static ConfigEntry<bool> FlightAssist;
        public static ConfigEntry<float> AssistMinEffort;
        public static ConfigEntry<float> AssistMaxQ;
        public static ConfigEntry<float> AssistEnergyFloor;
        public static ConfigEntry<float> AssistMinAltitude;
        public static ConfigEntry<float> AssistGlocFloor;
        public static ConfigEntry<float> AssistGlocResume;
        public static ConfigEntry<float> AssistMinDwell;
        public static ConfigEntry<float> AssistEnterSpeed;
        public static ConfigEntry<float> AssistRequestHold;
        public static ConfigEntry<float> AssistAlphaMargin;
        public static ConfigEntry<float> AssistMaxOff;
        public static ConfigEntry<float> AssistMinOff;
        public static ConfigEntry<float> AssistSnapAta;
        public static ConfigEntry<float> AssistSnapMinAta;
        public static ConfigEntry<float> AssistSnapRange;
        public static ConfigEntry<bool> AssistEvasiveManeuver;
        public static ConfigEntry<float> AssistEvasiveEnterSpeed;

        // Power (0.14.0).
        public static ConfigEntry<bool> Power;
        public static ConfigEntry<float> EfficientAbRatio;
        public static ConfigEntry<bool> PowerVanilla;
        public static ConfigEntry<float> PowerVanillaFightRange;
        public static ConfigEntry<bool> PowerClimb;
        public static ConfigEntry<float> PowerClimbMin;

        // Pre-warning cues (0.14.0).
        public static ConfigEntry<float> DatalinkConeDeg;
        public static ConfigEntry<float> DatalinkMissMeters;
        public static ConfigEntry<float> DatalinkHorizonSeconds;

        // Parallel auxiliary weapon & EW channels.
        public static ConfigEntry<bool> AuxJammingPods;
        public static ConfigEntry<float> AuxJamMinDwellSeconds;
        public static ConfigEntry<float> AuxJamRadarOffHoldSeconds;
        public static ConfigEntry<float> AuxJamAcquireDelaySeconds;
        public static ConfigEntry<bool> AuxPointDefense;
        public static ConfigEntry<float> AuxLaserAllyMinCharge;
        public static ConfigEntry<float> AuxLaserAllyResumeCharge;
        public static ConfigEntry<float> AuxLaserTurretMinCharge;
        public static ConfigEntry<bool> AuxLaserInterceptOverEvade;
        public static ConfigEntry<float> AuxLaserMaxMissileSeconds;
        public static ConfigEntry<float> AuxLaserIneffectiveCooldownSeconds;
        public static ConfigEntry<float> AuxLaserMinEffectiveness;
        public static ConfigEntry<bool> AuxLaserEngageHighAltAircraft;
        public static ConfigEntry<float> AuxLaserAircraftMinAltMeters;
        public static ConfigEntry<float> AuxLaserMaxAircraftSeconds;
        public static ConfigEntry<bool> AuxLaserSteer;
        public static ConfigEntry<bool> AuxLaserSteady;
        public static ConfigEntry<bool> AuxLaserHoldForPiledriver;
        public static ConfigEntry<bool> AuxPowerSaver;
        public static ConfigEntry<bool> AuxRadarOffLowCharge;
        public static ConfigEntry<bool> ParallelLaunch;
        public static ConfigEntry<bool> RequireJamForLongRangeAg;
        public static ConfigEntry<float> JamHoldMaxSeconds;
        public static ConfigEntry<float> AradCloseRange;

        // CAP / fighter TBM & nuclear cruise missile interception.
        public static ConfigEntry<bool> TbmInterceptEnabled;
        public static ConfigEntry<float> TbmInterceptMinSkill;
        public static ConfigEntry<float> TbmInterceptRangeMeters;

        // Stealth stratobombing flight profile.
        public static ConfigEntry<bool> StratobombEnabled;
        public static ConfigEntry<bool> StratobombFullAb;
        public static ConfigEntry<float> StratobombCruiseMargin;
        public static ConfigEntry<float> StratobombClimbAngle;
        public static ConfigEntry<float> StratobombDiveAngle;
        public static ConfigEntry<float> StratobombReleaseEta;
        public static ConfigEntry<float> StratobombNukeArmMargin;
        public static ConfigEntry<float> StratobombEmergencyTti;
        public static ConfigEntry<float> StratobombRadarTti;
        public static ConfigEntry<float> StratobombPulloutFloor;
        public static ConfigEntry<float> StratobombMaxMiss;

        public static void Bind(ConfigFile cfg)
        {
            Enabled = cfg.Bind("Brain", "Enabled", true,
                "Phase 3b: the pilot brain flies every hosted AI aircraft in the combat state (needs Hosting.HostCombatState). It decides the "
                + "mode (defence, BVR, WVR, guns, task) itself and uses vanilla as the executor (autopilot, firing, countermeasures, landing) "
                + "and for air-to-ground attacks. Off = vanilla + phase 2. Applies live.");


            const string brain = "Brain.Framework";
            MinDwell = cfg.Bind(brain, "MinModeSeconds", 1.5f,
                new ConfigDescription("A mode is kept at least this long before a switch down to a lower-priority mode (no flip-flop).",
                    new AcceptableValueRange<float>(0f, 10f)));
            SpeedGain = cfg.Bind(brain, "ThrottleGain", 0.02f,
                new ConfigDescription("Speed controller: throttle change per m/s of speed error.", new AcceptableValueRange<float>(0.001f, 0.2f)));
            NoEnergyClimb = cfg.Bind(brain, "NoEnergyClimb", true,
                "AutoAim raises a track point closer than 2 km and over 60 deg off the nose by up to 2000 m when above corner speed; brain manoeuvres "
                + "move such points out to 2.1 km along the same line, which turns only that rule off (0.15.7: fights climbed 4 to 7.4 km).");
            FullBankInFight = cfg.Bind(brain, "FullBankInFight", true,
                "AutoAim halves the allowed bank while descending faster than ~4 m/s (and allows more while climbing), so turning fights drift up; "
                + "in merge / WVR / guns / guns defence above the height of a pull-out the brain lifts that limit (0.15.7).");
            FaultLimit = cfg.Bind(brain, "FaultLimit", 5,
                new ConfigDescription("After this many exceptions the brain is switched off for that bot (vanilla flies it).", new AcceptableValueRange<int>(1, 100)));
            MaxThinkMsPerFrame = cfg.Bind(brain, "MaxThinkMsPerFrame", 1f,
                new ConfigDescription("Time the scheduled thinking of all bots together (decisions, contact refresh, lookout) may take per rendered frame, ms "
                    + "(more with time acceleration). What does not fit moves to the next step, by at most 0.15 s. Flying, missile and ground "
                    + "avoidance are never postponed.", new AcceptableValueRange<float>(0.1f, 20f)));

            Navigate = cfg.Bind("Brain.Navigate", "Enabled", true,
                "The brain flies routes, stations and the long way to a target itself (planes); vanilla keeps the attack run and going home. "
                + "Off = vanilla flies every leg without a fight (delegate).");

            const string emcon = "Brain.Emcon";
            StealthRadarSilence = cfg.Bind(emcon, "StealthRadarSilence", true,
                "Stealth AI planes (live RCS below StealthRcsThreshold) fly with the radar off on ground attacks and on the way to an air target "
                + "that another friendly sensor already tracks. The radar stays on in a close fight, while an own radar missile needs it, "
                + "without a target, and for AWACS and stand-off jammers.");
            StealthRadarMinOnSeconds = cfg.Bind(emcon, "StealthRadarMinOnSeconds", Pure.Brain.StealthEmconPlanner.DefaultMinOnSeconds,
                new ConfigDescription("Once the radar is back on it stays on at least this long, s.", new AcceptableValueRange<float>(0f, 60f)));

            const string defeat = "Brain.MissileDefeat";
            MissileDefeat = cfg.Bind(defeat, "Enabled", true,
                "Missile defeat (3b.6): skill reaction on top of the vanilla missile warning, drag only in the BMS window when the missile is "
                + "slow and burnt out, otherwise beam / terrain-mask with the jammer, altitude bands, flares at the skill interval, last ditch.");
            TerrainMask = cfg.Bind(defeat, "TerrainMask", true,
                "0.17.3: while defending a missile, seek nearby terrain cover (hills/ridges that block LOS to the missile or SAM radar) to break lock or pull the missile into terrain.");
            AradEmcon = cfg.Bind(defeat, "AradEmcon", true,
                "Turn off AI aircraft radar (EMCON) when a noticed anti-radiation missile (ARAD) is homing on this aircraft, holding radar silent until the missile is destroyed, re-targets, or passes safely.");
            GroundRadarOff = cfg.Bind(defeat, "GroundRadarOff", true,
                "AI aircraft keep the radar off while taxiing, on the takeoff run and after touchdown, so that no anti-radiation missile (ARAD) can be aimed at them there.");
            AradEmconMinHoldSeconds = cfg.Bind(defeat, "AradEmconMinHoldSeconds", Pure.Brain.AradEmconPlanner.DefaultMinHoldSeconds,
                new ConfigDescription("Minimum seconds radar stays OFF while a silenced ARAD is still airborne (exceeds ARMSeeker's 4.5 s re-acquisition window).",
                    new AcceptableValueRange<float>(2f, 20f)));
            AradEmconMaxHoldSeconds = cfg.Bind(defeat, "AradEmconMaxHoldSeconds", Pure.Brain.AradEmconPlanner.DefaultMaxHoldSeconds,
                new ConfigDescription("Maximum safety hold (s) before restoring radar if a tracked ARAD never clears.",
                    new AcceptableValueRange<float>(8f, 60f)));
            // Off by default since 0.4.5 (new keys, so the saved true of the old AssumedShot / SpikeReaction keys does not carry over):
            // in NO the late break decides an ARH shot, not an early defence, and the pre-warning reactions cost the offence
            // (NUC_Skill1v1 x10: level 3.5 vs 0.5 won 4, lost 2 with them off, won 0, lost 9 with them on).
            AssumedShot = cfg.Bind(defeat, "AssumedShotReaction", false,
                "Spiked + his nose on us + inside his missile range for 6 − skill s: assume a shot (6 / 3 / 2 s at skill 0 / 1 / 2) and "
                + "crank, or crank then drag from a long shot, before any warning. Off by default: it costs more shots than it saves in NO.");
            SpikeReaction = cfg.Bind(defeat, "SpikeBeamReaction", false,
                "Painted by an aircraft radar we do not see, within 1.3 × his best missile range: beam its bearing for up to 35 s (ends when "
                + "the emitter becomes a contact or 8 s after the last spike). "
                + "Off by default: beaming loses the own radar track.");
            DefenceErrors = cfg.Bind(defeat, "DefenceErrors", true,
                "Skill error rolls on the defensive choice: PilotSkill.DefenceErrorChance, 30 / 15 / 5 / 0 % at skill 0 / 1 / 2 / 4.");
            HotAngle = cfg.Bind(defeat, "HotAngle", 50f, "His nose within this many degrees of us = hot (BMS HotNoseAngle).");

            const string bvr = "Brain.Bvr";
            Bvr = cfg.Bind(bvr, "Enabled", true,
                "BVR profile machine (0.17.0): wall / skate / offset / crank-notch / defensive, MAR / DOR / pump / recommit, ARH mid-course support (crank until pitbull).");
            BvrLowAltitude = cfg.Bind(bvr, "LowAltitude", true,
                "0.17.3: Nuclear Option low-altitude clutter-riding BVR (leaving it only when terrain blocks a shot, see ClimbForShot). Off = high-altitude BVR.");
            ClimbForShot = cfg.Bind(bvr, "ClimbForShot", true,
                "Gain altitude when a mountain blocks an air-to-air missile shot, if the air-defence risk up there is acceptable and no missile is inbound.");
            ClimbForShotMaxMeters = cfg.Bind(bvr, "ClimbForShotMaxMeters", 6000f,
                new ConfigDescription("Longest climb for such a shot (m). A shot that needs more is not climbed for.",
                    new AcceptableValueRange<float>(300f, 12000f)));
            BvrAltitudeTactics = cfg.Bind(bvr, "AltitudeTactics", true,
                "When LowAltitude is off: climb to 5.5–8.5 km for missile kinematics when matched/advantaged with ARH; stay low in clutter when outranged or IR-only.");

            const string lowAlt = "Brain.LowAlt";
            LowAltEnabled = cfg.Bind(lowAlt, "Enabled", true,
                "0.22.6: AI attempts low-altitude NOE flight (< 90 m AGL for agile aircraft, scaled up by speed and maneuverability for heavier/faster jets), "
                + "with exceptions for AWACS/SOJ, glide bombs, and pop-up attacks.");
            LowAltBaseMeters = cfg.Bind(lowAlt, "BaseMeters", LowAltPolicy.DefaultBaseMeters,
                new ConfigDescription("Base target radar altitude (m AGL) before speed/G pull-out margin.", new AcceptableValueRange<float>(35f, 200f)));
            LowAltMaxMeters = cfg.Bind(lowAlt, "MaxMeters", LowAltPolicy.DefaultMaxMeters,
                new ConfigDescription("Maximum low-altitude cruise cap (m AGL) for heavy/fast airframes.", new AcceptableValueRange<float>(80f, 500f)));
            LowAltPopUp = cfg.Bind(lowAlt, "PopUpExceptions", true,
                "Release low-altitude clamping for pop-up attacks when terrain obscures the target or during terminal bomb/laser delivery.");

            CruiseLaunchClimb = cfg.Bind(lowAlt, "CruiseLaunchClimb", true,
                "A low and slow plane (under 180 m/s) climbs to 250-300 m above the ground for a short time before it fires cruise missiles, which sink about 100 m "
                + "after release, and goes back down after the volley.");
            TerrainFollow = cfg.Bind(lowAlt, "TerrainFollow", true,
                "Follow the ground on the mod's terrain map at the ordered height (up to 300 m) instead of the vanilla look-ahead, which climbs hundreds of metres "
                + "over small folds. Also lets the ground avoidance accept that height. Off = vanilla terrain following and fixed 90-140 m floors.");
            AdaptiveHold = cfg.Bind(lowAlt, "AdaptiveHold", true,
                "Lower the height of low legs over gentle ground, down to 35 m for a slow agile aircraft; steep ground keeps the height set by BaseMeters. "
                + "Needs TerrainFollow and the pilot skill NapMinSkill.");
            AgileMeters = cfg.Bind(lowAlt, "AgileMeters", LowAltPolicy.DefaultAgileMeters,
                "Most height above the ground ordered to agile planes (6 G and more) on low legs, steep ground included, m. Needs AdaptiveHold. "
                + "Higher (60-100) if they hit trees or buildings.");
            LowWayHome = cfg.Bind(lowAlt, "LowWayHome", true,
                "Fly home as low as on other low legs (at least 90 m) until 12 km from the landing pattern; from 6 km on the vanilla pattern height. "
                + "Needs TerrainFollow. Off = the vanilla pattern height (200-300 m) all the way.");
            HomeGuard = cfg.Bind(lowAlt, "HomeGuard", true,
                "Agile planes fly home with the control and the ground protection of the other low legs: at their height (AgileMeters) until 8 km from the "
                + "landing pattern, the vanilla height from 4 km on. Needs LowWayHome and LowTurns. Off = the game's autopilot at 90 m or more until 12 km. "
                + "Turn it off if bots hit the ground on the way home.");
            MaskSteer = cfg.Bind(lowAlt, "MaskSteer", true,
                "On a low leg turn up to 35 degrees off the straight way into valleys and behind ridges that hide the aircraft from the radars its faction knows. "
                + "Needs TerrainFollow.");
            LowTurns = cfg.Bind(lowAlt, "LowTurns", true,
                "On low legs, in the long-range fight and while separating, agile planes turn at the height ordered and go over crests with a light push. "
                + "Needs TerrainFollow. Off = the game's autopilot, which climbs to about 125 m or more in a hard turn.");
            NapEnabled = cfg.Bind(lowAlt, "NapEnabled", true,
                "Fly under 45 m above the ground where the aircraft can: speed and G limit leave it room to pull out (a subsonic A-19 more often than a fast FS-12), "
                + "the ground ahead is gentle and the pilot is good enough. Off = terrain following stays above 45 m.");
            NapMinSkill = cfg.Bind(lowAlt, "NapMinSkill", LowAltPolicy.DefaultNapMinSkill,
                new ConfigDescription("Lowest pilot skill (0-4) that flies under 45 m.", new AcceptableValueRange<float>(0f, 4f)));

            const string launch = "Brain.Launch";
            Launch = cfg.Bind(launch, "Launch", true,
                "Own launch decisions in the brain's modes (BVR, WVR, and the pre-warning crank when AssumedShotReaction is on): full-spectrum weapon selection, Rdyn × skill fraction, "
                + "at most MaxMissilesPerTarget in flight, shoot-shoot or shoot-look. In delegate frames vanilla shoots.");
            FlareHold = cfg.Bind(launch, "FlareHold", true,
                "Hold IR missile shots (or switch to ARH) while the target is actively dumping flares, scaled by PilotSkill.FlareHoldChance.");
            ShotPk = cfg.Bind(launch, "ShotPk", true,
                "Evaluate estimated hit certainty (Pk) before firing A-A missiles (aspect/notch proximity, target maneuverability vs ETA, "
                + "altitude clutter, RCS/IR signature, noisy countermeasure estimates, and task saturation).");
            ShotPkScale = cfg.Bind(launch, "ShotPkScale", 1.0f,
                new ConfigDescription("Global multiplier on minimum required Pk to fire (> 1 = more selective/patient, < 1 = more aggressive).",
                    new AcceptableValueRange<float>(0.3f, 2.0f)));
            AgShotPk = cfg.Bind(launch, "AgShotPk", true,
                "0.22.9: evaluate air-to-ground hit certainty (Pk) against covering and corridor enemy air defences (SAMs, CIWS, Lasers) in TargetGate and missile release.");
            AgShotPkMin = cfg.Bind(launch, "AgShotPkMin", 0.25f,
                new ConfigDescription("Minimum A-G hit certainty before holding fire at long range to close in (when approach corridor is safe).",
                    new AcceptableValueRange<float>(0.05f, 0.80f)));
            GlideBombSingleShot = cfg.Bind(launch, "GlideBombSingleShot", true,
                "Drop one glide bomb per ground vehicle when no point defence or laser covers it, and wait for its result. Off: the vanilla count (two PAB-80LR per main battle tank).");
            PrioritizeBlockingAd = cfg.Bind(launch, "PrioritizeBlockingAd", true,
                "0.22.9: prioritize killing enemy air defence sitting next to or in front of ground targets (including buildings and HVTs) when it degrades A-G hit certainty.");
            RequireJamForLongRangeAg = cfg.Bind(launch, "RequireJamForLongRangeAg", true,
                "Hold ARAD and long-range AGM (>= 20 km / cruise) launches against active unjammed radar SAMs while an EW/SOJ aircraft is airborne or in-package, posting a priority JamRequest until jammed or JamHoldMaxSeconds elapses.");
            JamHoldMaxSeconds = cfg.Bind(launch, "JamHoldMaxSeconds", 25f,
                new ConfigDescription("Maximum seconds an aircraft holds ARAD / long-range AGM fire waiting for radar jamming before firing anyway.",
                    new AcceptableValueRange<float>(5f, 60f)));
            AradCloseRange = cfg.Bind(launch, "AradCloseRange", Pure.Tactics.AgLaunchRange.DefaultAradCloseMeters,
                new ConfigDescription("Anti-radar missiles are fired from this distance on, m, when the way there is safe: from far out most are shot down. Never closer than 1.2 times the range of the target's own missiles. 0 = fire from as far as possible.",
                    new AcceptableValueRange<float>(0f, 45000f)));
            PkEstimateCountermeasures = cfg.Bind(launch, "PkEstimateCountermeasures", true,
                "Allow noisy fog-of-war estimation of target ECM capacitor and flare count when computing ShotPk (off = assumes average CM).");
            PkFogNoise = cfg.Bind(launch, "PkFogNoise", 0.30f,
                new ConfigDescription("Base uncertainty amplitude on estimated target capacitor and flare count (scaled down by PilotSkill).",
                    new AcceptableValueRange<float>(0.0f, 0.6f)));
            ShootShootChance = cfg.Bind(launch, "ShootShootChance", 0.3f,
                new ConfigDescription("Faction doctrine: chance of a second missile 3 s after the first (else shoot-look: wait for the first).",
                    new AcceptableValueRange<float>(0f, 1f)));
            MaxMissilesPerTarget = cfg.Bind(launch, "MaxMissilesPerTarget", 2,
                new ConfigDescription("Own missiles in flight at one target.", new AcceptableValueRange<int>(1, 4)));
            AwacsHuntAltitudeMeters = cfg.Bind(launch, "AwacsHuntAltitudeMeters", Pure.Director.AwacsCounterPolicy.DefaultHuntAltitudeMeters,
                new ConfigDescription("Preferred high-altitude MSL (m) for Scimitar AWACS hunters during climb/launch.",
                    new AcceptableValueRange<float>(5000f, 11000f)));
            AwacsHuntMinLaunchAltMeters = cfg.Bind(launch, "AwacsHuntMinLaunchAltMeters", Pure.Director.AwacsCounterPolicy.DefaultMinLaunchAltMeters,
                new ConfigDescription("Altitude MSL (m) an AWACS hunter needs to fire Scimitars from 70 km and beyond; it falls to 0 at 45 km.",
                    new AcceptableValueRange<float>(3000f, 9000f)));
            AwacsHuntSalvoDelaySeconds = cfg.Bind(launch, "AwacsHuntSalvoDelaySeconds", Pure.Director.AwacsCounterPolicy.DefaultSalvoDelaySeconds,
                new ConfigDescription("Delay (s) between consecutive staggered Scimitar shots fired by an AWACS hunter.",
                    new AcceptableValueRange<float>(2f, 20f)));
            AwacsHuntMaxInFlight = cfg.Bind(launch, "AwacsHuntMaxInFlight", Pure.Director.AwacsCounterPolicy.DefaultMaxInFlight,
                new ConfigDescription("Maximum own Scimitars simultaneously in flight per AWACS hunter.",
                    new AcceptableValueRange<int>(1, 8)));
            CrankMargin = cfg.Bind(launch, "CrankMarginDeg", 5f, "Crank keeps the target this far inside the radar gimbal, degrees.");
            NotchSeconds = cfg.Bind(launch, "NotchSeconds", 15f, "A notch step lasts this long (BMS 20 s).");

            const string sep = "Brain.Separate";
            Separate = cfg.Bind(sep, "Enabled", true,
                "Disengage from a fight on Winchester (no A-A weapons), Bingo fuel, or a lost/outnumbered fight when separation is feasible (0.17.0).");
            SeparateWinchester = cfg.Bind(sep, "Winchester", true, "Separate when out of all A-A weapons with an enemy fighter nearby.");
            GunOnlyRtb = cfg.Bind(sep, "GunOnlyRtb", true,
                "Treat standard aircraft guns (< 5 km) as a last resort rather than a true mission weapon: RTB immediately when only gun ammo remains (no missiles, bombs, ARMs, radome, jammer, or >= 5 km gunship cannon). An aircraft armed with a gun only from the start fights until the gun is empty.");
            SeparateBingo = cfg.Bind(sep, "BingoFuel", true, "Separate and RTB when fuel drops to Bingo (estimated burn to nearest own airbase + reserve).");
            SeparateDamaged = cfg.Bind(sep, "DamagedRtb", true, "0.22.4: separate and RTB when damaged (engine loss, fuel fire/leak, control surface or structural damage).");
            LowFlares = cfg.Bind(sep, "LowFlares", true,
                "A combat plane with flares for about one more missile goes home when it is not in a close fight. In a close fight its position decides: with an advantage it finishes the fight, with the enemy on its six it leaves if it can.");
            LowFlareCount = cfg.Bind(sep, "LowFlareCount", LowFlarePolicy.DefaultLowCount,
                new ConfigDescription("Flares left from which the stock is low (an IR missile costs 4-6). At most half of the aircraft's full load counts.", new AcceptableValueRange<int>(0, 40)));
            SeparateLostFight = cfg.Bind(sep, "LostFight", true, "Separate when trapped defensive on low energy or outnumbered and slow.");
            SeparateSamCover = cfg.Bind(sep, "SamCover", true, "0.19.0: break off an air fight that drifts into known enemy air-defence cover above ALR.");
            Egress = cfg.Bind(sep, "Egress", true, "0.19.0: within 20 s of releasing ground weapons, a striker whose ground risk is above 0.75 × its ALR flies the safest RiskMap "
                + "route to the nearest own airbase until risk ≤ 0.35 × ALR or 60 s; 30 s before a new egress. Needs RiskMap.Enabled.");
            FuelBingoReserve = cfg.Bind(sep, "BingoReserve", 0.12f,
                new ConfigDescription("Fuel fraction kept on top of the burn to the nearest own airbase for Bingo.", new AcceptableValueRange<float>(0.05f, 0.4f)));
            FuelJokerMargin = cfg.Bind(sep, "JokerMargin", 0.10f,
                new ConfigDescription("Fuel fraction above Bingo that marks Joker (finish current attack, then RTB).", new AcceptableValueRange<float>(0.02f, 0.3f)));

            const string worth = "Brain.Worth";
            FightWorthEnabled = cfg.Bind(worth, "Enabled", true,
                "Weigh an air fight before it starts: chance to kill x price of the target against chance to die x price of the own aircraft, from missiles, reach, airframe and numbers. "
                + "An expensive, slow-turning aircraft with two short missiles refuses it, a cheap or agile one does not. Also sends a bot home when its last A-A missiles are too few for it.");
            FightWorthMinRatio = cfg.Bind(worth, "MinRatio", FightWorth.DefaultMinRatio,
                new ConfigDescription("Gain / loss from which a fight starts; it goes on down to 0.75 of this. Higher = more careful.", new AcceptableValueRange<float>(0.1f, 5f)));
            ShortMissilesRtb = cfg.Bind(worth, "ShortMissilesRtb", true,
                "An aircraft without a gun that has only a few short-range A-A missiles left (Q-4D Hammerhead after its radar missiles) goes home to rearm and gets no new air task. A close fight that is worth it is finished first.");

            const string wvr = "Brain.Wvr";
            Wvr = cfg.Bind(wvr, "Enabled", true,
                "WVR / BFM (3b.4): merge choice, roll-and-pull with energy management, defensive manoeuvres with skill errors.");

            NewCore = cfg.Bind(wvr, "NewCore", true,
                "Dogfight decisions of 0.23: attack first, turns only when the nose cannot be brought on. Off = the branches used until 0.22.55.");

            const string ctrl = "Brain.Control";
            BfmStick = cfg.Bind(ctrl, "BfmStick", true,
                "R1: fly WVR / Merge / GunsDefence through the Falcon-adapted direct-stick BFM controller + GroundAvoid instead of vanilla AutoAim.");
            MachHold = cfg.Bind(ctrl, "MachHold", true,
                "R1: Falcon MachHold throttle controller with vtDot deceleration anticipation, pitch-stick feedforward, and idle-without-airbrake separation.");
            Tvc = cfg.Bind(ctrl, "Tvc", true,
                "R1, V57: nozzles down with the stick in a slow turn of a dogfight (FS-20 Vortex, VT-7 Vagrant), reverse thrust to brake (VT-7 Vagrant).");
            OverShoulder = cfg.Bind(ctrl, "OverShoulder", true,
                "V59: a good pilot of an FS-12 Revoker with a lone pursuer behind sometimes pulls the nose over the back, fires a missile at him and dives away.");
            HighAoa = cfg.Bind(ctrl, "HighAoa", true,
                "R1: dynamic AoA envelope with FlightAssist (rate-fight FBW vs. high-AoA nose authority, deeper ceiling on pitch-TVC airframes, departure yaw damping).");
            PitchGuard = cfg.Bind(ctrl, "PitchGuard", true,
                "Airframes with a G limit of 11 or more (Q-4D Hammerhead), flight assist on: damp the pitch stick near the ground, limit the push to 2.5 G and take the pull away above 18 deg AoA, so the stick cannot swing the aircraft out of control.");
            HeloPitchGuard = cfg.Bind(ctrl, "HeloPitchGuard", true,
                "Transport helicopters (UH-90 Ibis) flying to a drop zone or landing: keep the nose between about -20 and +25 deg, damp pitch swings, and raise the collective when sinking fast close to the ground.");
            YawGuard = cfg.Bind(ctrl, "YawGuard", true,
                "Alkyon AB-4 with its wings swept back (rudders folded, above about Mach 0.88): drop the autopilot's rudder command and only damp the yaw, so the nose does not swing from side to side.");
            YawGuardRudders = cfg.Bind(ctrl, "YawGuardRudders", true,
                "The same aircraft in a sideslip over 10 deg: hold the wings about 3 deg forward, which brings the rudders out, until the slip stays small for 10 s. Not at high dynamic pressure, where they could break off.");
            HeloTerrain = cfg.Bind(ctrl, "HeloTerrain", true,
                "Helicopters use the terrain map: an attack helicopter pops up to the height from which its target is in sight, or flies low to a place that offers one; all of them hide from missiles behind ground they reach in time.");
            SlowClimb = cfg.Bind(ctrl, "SlowClimb", true,
                "A plane below 0.6 x corner speed near the ground lowers its nose to gain speed instead of pulling at high AoA, and turns away from a slope it cannot outclimb.");
            FlatTurn = cfg.Bind(ctrl, "FlatTurn", true,
                "0.16.2: a bandit behind the 3/9 line is chased in a level max-rate turn (bank acos(1 / 0.85 G)) instead of a roll-and-pull into the vertical (BMS AutoTrack, there for skill <= 1).");
            FlatTurnMaxSkill = cfg.Bind(ctrl, "FlatTurnMaxSkill", 1.5f, new ConfigDescription(
                "Flat turn only for bots at or below this skill (0 weak, 1 normal, 2 strong, 4 elite; 4 = every bot, 1 = BMS). Aces turn with the lift vector: a level turn every time is easy to read.",
                new AcceptableValueRange<float>(0f, 4f)));

            const string vis = "Brain.Vision";
            VisionParams d = VisionParams.Default;
            OwnVision = cfg.Bind(vis, "OwnVision", true,
                "0.16.2 / 0.35: a brain bot sees enemy aircraft with its own eyes (size-scaled range, afterburner / flare cues, "
                + "a lookout scan, check six, a blind cone behind and below, terrain LOS; day/night, clouds and sun glare do not penalize bots "
                + "for HUD/HMD icon parity). Brain only: nothing is written to the faction picture. Off = vanilla visual detections count as the bot's own sightings.");
            VisionBaseMeters = cfg.Bind(vis, "BaseMeters", d.BaseMeters, new ConfigDescription(
                "Day range against a target of RefRadius, m (FreeFalcon: 5 nm for an F-16).", new AcceptableValueRange<float>(500f, 40000f)));
            VisionRefRadius = cfg.Bind(vis, "RefRadius", d.RefRadius, new ConfigDescription(
                "Target radius (Unit.maxRadius) seen at BaseMeters, m.", new AcceptableValueRange<float>(1f, 50f)));
            VisionMinMeters = cfg.Bind(vis, "MinMeters", d.MinMeters, new ConfigDescription(
                "Smallest size-scaled range, m.", new AcceptableValueRange<float>(0f, 20000f)));
            VisionMaxMeters = cfg.Bind(vis, "MaxMeters", d.MaxMeters, new ConfigDescription(
                "Largest size-scaled range, m (FreeFalcon: 10 nm).", new AcceptableValueRange<float>(1000f, 60000f)));
            VisionGazeDeg = cfg.Bind(vis, "GazeHalfAngle", d.GazeHalfDeg, new ConfigDescription(
                "Half-angle of the cone the eyes look into, deg.", new AcceptableValueRange<float>(5f, 90f)));
            VisionPeripheral = cfg.Bind(vis, "PeripheralFactor", d.PeripheralFactor, new ConfigDescription(
                "Range outside the gaze cone as a fraction of the full range.", new AcceptableValueRange<float>(0f, 1f)));
            VisionCloseMeters = cfg.Bind(vis, "CloseMeters", d.CloseMeters, new ConfigDescription(
                "Anything this close is seen anywhere outside the blind cone, m.", new AcceptableValueRange<float>(0f, 10000f)));
            VisionBlindConeDeg = cfg.Bind(vis, "BlindConeDegrees", d.BlindConeDeg, new ConfigDescription(
                "Half-angle of the blind cone behind the tail and below the wings, deg.", new AcceptableValueRange<float>(0f, 90f)));
            VisionAfterburner = cfg.Bind(vis, "AfterburnerFactor", d.AfterburnerFactor, new ConfigDescription(
                "Range multiplier of a target in afterburner by day.", new AcceptableValueRange<float>(1f, 5f)));
            VisionFlare = cfg.Bind(vis, "FlareFactor", d.FlareFactor, new ConfigDescription(
                "Range multiplier of a target dropping flares.", new AcceptableValueRange<float>(1f, 5f)));

            const string guns = "Brain.Guns";
            Guns = cfg.Bind(guns, "Enabled", true, "Guns attack (3b.5): snapshot / tracking, closure control, wait for the shot, bursts, aim error.");
            GunDefence = cfg.Bind(guns, "GunDefence", true, "Guns defence: jink out of his gun plane when his nose can reach us before ours reaches him.");
            TurretDefence = cfg.Bind(guns, "TurretDefence", true, "Gun turrets of enemy aircraft (Chicane): jink and leave their reach under fire (needs GunDefence), and mark them on the risk map like an anti-aircraft gun.");
            BurstSeconds = cfg.Bind(guns, "BurstSeconds", 0.6f, "Length of one gun burst, s.");
            GunSigmaScale = cfg.Bind(guns, "AimErrorScale", 1f, new ConfigDescription("Multiplier on the per-attack aim error sigma.", new AcceptableValueRange<float>(0f, 5f)));
            FineTrack = cfg.Bind(guns, "FineTrack", true, "Inside 3° of the aim point fly the error on the stick (pitch / rudder, small roll) instead of AutoAim's roll-first pursuit.");
            AimTraceHz = cfg.Bind(guns, "AimTraceHz", 0f, new ConfigDescription("Diagnostics: brain_aim samples per second during a gun attack (0 = off).", new AcceptableValueRange<float>(0f, 50f)));
            FightTrace = cfg.Bind(guns, "FightTrace", true, "Diagnostics: a brain_fight sample per second (altitude, speed, range, closure, throttle, ammo) while an enemy aircraft is within 10 km.");
            FocusTrace = cfg.Bind("Brain.Diagnostics", "FocusTrace", true,
                "Diagnostics (0.16.1): see / lost / memory / visual events: each own detection of an enemy aircraft, its loss, the error of "
                + "the picture of an unseen bandit, the WVR visual retention.");

            Gloc = cfg.Bind("Brain.Gloc", "Enabled", true,
                "GL1: bots lose consciousness from G as a player does (about 13 s at 8.5 g, then 3-6 s without control). Good pilots ease the pull in time, weak ones do not. Planes in the combat state; unmanned aircraft never.");

            const string assist = "Brain.FlightAssist";
            FlightAssist = cfg.Bind(assist, "Enabled", true,
                "0.14.0: a pilot switches flight assist off for a snapshot below corner speed: a hard pull to bring "
                + "the nose onto a close target (WVR, guns), a defensive guns break or a missile last ditch, at most MaxOffSeconds (players can "
                + "do the same). Measured: over a sustained pull assist off turns no faster than the fly-by-wire and bleeds speed, so it is a "
                + "short nose snap only. On again at the energy floor, near the ground, or when the player's G-LOC model says it would black "
                + "out. Bots only.");
            AssistMinEffort = cfg.Bind(assist, "MinEffort", 1.2f,
                new ConfigDescription("A manoeuvre asks for assist off when its pull effort is at least this (hard pull; 1 = vanilla full).",
                    new AcceptableValueRange<float>(1f, 2f)));
            AssistMaxQ = cfg.Bind(assist, "MaxQRatio", 1.2f,
                new ConfigDescription("Off only below this dynamic pressure relative to corner speed (the game keeps the limits above 1.2).",
                    new AcceptableValueRange<float>(0.5f, 1.2f)));
            AssistEnergyFloor = cfg.Bind(assist, "EnergyFloor", 0.68f,
                new ConfigDescription("Assist on again below this fraction of corner speed.", new AcceptableValueRange<float>(0.1f, 1f)));
            AssistEnterSpeed = cfg.Bind(assist, "EnterSpeed", 0.78f,
                new ConfigDescription("Assist off only from above this fraction of corner speed (hysteresis over EnergyFloor).",
                    new AcceptableValueRange<float>(0.1f, 1.2f)));
            AssistRequestHold = cfg.Bind(assist, "RequestHoldSeconds", 0.5f,
                new ConfigDescription("A snapshot request keeps assist off this long after the manoeuvre last asked for it.",
                    new AcceptableValueRange<float>(0f, 20f)));
            AssistMaxOff = cfg.Bind(assist, "MaxOffSeconds", 3.0f,
                new ConfigDescription("Longest assist-off period, s: short high-AoA burst for a break, 1-circle snap, or kill pull (bounded by G-LOC, energy floor, altitude and gun aim).", new AcceptableValueRange<float>(0.5f, 30f)));
            AssistMinOff = cfg.Bind(assist, "MinOffSeconds", 0.3f,
                new ConfigDescription("Shortest assist-off period unless safety ends it, s.", new AcceptableValueRange<float>(0f, 5f)));
            AssistSnapAta = cfg.Bind(assist, "SnapAtaDeg", 55f,
                new ConfigDescription("WVR / guns: assist off allowed up to this angle off the nose, to bring the nose on (180 = any hard turn; it bleeds speed).",
                    new AcceptableValueRange<float>(5f, 180f)));
            AssistSnapMinAta = cfg.Bind(assist, "SnapMinAtaDeg", 12f,
                new ConfigDescription("WVR / guns: assist back on once the target is within this angle off the nose, for the shot (the game's "
                    + "gun aim assist works only with flight assist on; with assist off through the shot the ace decided 1 of 12 gun fights).",
                    new AcceptableValueRange<float>(0f, 60f)));
            AssistSnapRange = cfg.Bind(assist, "SnapRangeMeters", 1200f,
                new ConfigDescription("WVR / guns: assist off allowed inside this range to the target, m.", new AcceptableValueRange<float>(300f, 20000f)));
            AssistEvasiveManeuver = cfg.Bind(assist, "EvasiveAndManeuver", true,
                "0.35: allow Flight Assist OFF during defensive breaks (MissileDefeat, GunsDefence, Separate defensive beam, Threat spike beam) and emergency GroundAvoid pull-outs.");
            AssistEvasiveEnterSpeed = cfg.Bind(assist, "EvasiveEnterSpeed", 0.62f,
                new ConfigDescription("0.35: lower corner-speed entry threshold for Flight Assist OFF during evasive / GroundAvoid maneuvers.", new AcceptableValueRange<float>(0.3f, 1.0f)));
            AssistAlphaMargin = cfg.Bind(assist, "AlphaMarginDeg", 11f,
                new ConfigDescription("With assist off the bot's own limiter eases the stick above the type's fly-by-wire alpha limit plus this "
                    + "(a pilot pulls to the best-turn angle of attack, not into the stall).", new AcceptableValueRange<float>(0f, 30f)));
            AssistMinAltitude = cfg.Bind(assist, "MinAltitude", 300f,
                new ConfigDescription("Assist on again below this radar altitude, m (in a dogfight 150 m while there is room for the pull-out).", new AcceptableValueRange<float>(0f, 3000f)));
            AssistGlocFloor = cfg.Bind(assist, "GlocFloor", 0.62f,
                new ConfigDescription("Assist on again when the simulated blood pressure falls to this (a player's screen blacks out below 0.6).",
                    new AcceptableValueRange<float>(0.2f, 1f)));
            AssistGlocResume = cfg.Bind(assist, "GlocResume", 0.8f,
                new ConfigDescription("Assist off again only above this blood pressure.", new AcceptableValueRange<float>(0.2f, 1f)));
            AssistMinDwell = cfg.Bind(assist, "MinDwellSeconds", 2.0f,
                new ConfigDescription("Assist stays on at least this long before the next high-AoA snap/break, s.",
                    new AcceptableValueRange<float>(0f, 10f)));

            const string power = "Brain.Power";
            Power = cfg.Bind(power, "Enabled", true,
                "0.14.0: MIL power by default, afterburner only where it pays. Every brain mode since 0.16.0 is a fight or a defence, so the "
                + "cap applies to the vanilla-flown time (VanillaFlown). The MIL throttle comes from each type's engine data.");
            EfficientAbRatio = cfg.Bind(power, "EfficientAbRatio", 0.8f,
                new ConfigDescription("A type whose thrust per fuel in afterburner is at least this fraction of its MIL thrust per fuel keeps the "
                    + "afterburner in transit.", new AcceptableValueRange<float>(0f, 2f)));
            PowerVanilla = cfg.Bind(power, "VanillaFlown", true,
                "Also cap a bot the brain does not fly (vanilla transit to a ground target flies at full afterburner): MIL unless a missile "
                + "warning is up or an enemy aircraft the faction tracks is within VanillaFightRangeKm.");
            PowerVanillaFightRange = cfg.Bind(power, "VanillaFightRangeKm", 15f,
                new ConfigDescription("Vanilla-flown bots keep the afterburner while an enemy aircraft is this close, km.",
                    new AcceptableValueRange<float>(0f, 300f)));
            PowerClimb = cfg.Bind(power, "ClimbAfterburner", true,
                "Climb in afterburner while the fuel is above Joker, and use it in transit below 0.6 x corner speed.");
            PowerClimbMin = cfg.Bind(power, "ClimbMinMeters", PowerPolicy.DefaultClimbMinMeters,
                new ConfigDescription("Height still to gain that counts as a climb, m. Terrain following asks for less.",
                    new AcceptableValueRange<float>(200f, 5000f)));

            DatalinkConeDeg = cfg.Bind(defeat, "DatalinkConeDeg", 20f,
                new ConfigDescription("A datalink missile counts as aimed at the pilot when its velocity is within this angle of the line to him "
                    + "or to his lead point.", new AcceptableValueRange<float>(2f, 60f)));
            DatalinkMissMeters = cfg.Bind(defeat, "DatalinkMissMeters", 1500f,
                new ConfigDescription("Or when its straight-line closest approach is within this, m.", new AcceptableValueRange<float>(0f, 10000f)));
            DatalinkHorizonSeconds = cfg.Bind(defeat, "DatalinkHorizonSeconds", 12.5f,
                new ConfigDescription("Only a datalink missile arriving within this many seconds counts (10–12 s reaction window vs vanilla ~5 s).", new AcceptableValueRange<float>(3f, 120f)));

            const string aux = "Brain.Aux";
            AuxJammingPods = cfg.Bind(aux, "JammingPods", true,
                "Allow aircraft with offensive Radar Jamming Pods (EW-25 Medusa, Alkyon AB-4) to actively jam SARH launchers, active non-HoJ ARH missiles, "
                + "ally threats, Jam Requests, and emitting radars consistently across ALL flight modes including Delegate/orbit.");
            AuxJamMinDwellSeconds = cfg.Bind(aux, "JamMinDwellSeconds", AuxWeaponPlanner.DefaultMinJamDwellSeconds,
                new ConfigDescription("Minimum seconds a jamming pod holds its target before switching to a same-or-lower priority emitter (prevents 0.25 s flip-flopping).",
                    new AcceptableValueRange<float>(0f, 15f)));
            AuxJamRadarOffHoldSeconds = cfg.Bind(aux, "JamRadarOffHoldSeconds", AuxWeaponPlanner.DefaultJamRadarOffHoldSeconds,
                new ConfigDescription("Seconds an EW aircraft keeps jamming a target after it turns its radar off (scaled by skill with slight variation; 0 = stop immediately).",
                    new AcceptableValueRange<float>(0f, 15f)));
            AuxJamAcquireDelaySeconds = cfg.Bind(aux, "JamAcquireDelaySeconds", AuxWeaponPlanner.DefaultJamAcquireDelaySeconds,
                new ConfigDescription("Reaction delay (s) before an EW aircraft begins jamming a newly emitting non-emergency aircraft or search radar (0 = instant).",
                    new AcceptableValueRange<float>(0f, 5f)));
            AuxPointDefense = cfg.Bind(aux, "PointDefenseLaser", true,
                "Allow aircraft with point-defense energy weapons (EW-25 Medusa 120 kW Laser, C-75 Mercator 1.1 MW Laser Turret) to intercept incoming missiles "
                + "concurrently across all flight modes including Delegate/orbit.");
            AuxLaserAllyMinCharge = cfg.Bind(aux, "LaserAllyMinCharge", AuxWeaponPlanner.DefaultLaserAllyPauseCharge,
                new ConfigDescription("Capacitor reserve floor below which allied/distant missile laser intercepts of a nose laser (Medusa) pause so own defense and radar keep reserve power. "
                    + "Turret lasers: LaserTurretMinCharge.",
                    new AcceptableValueRange<float>(0.15f, 0.85f)));
            AuxLaserAllyResumeCharge = cfg.Bind(aux, "LaserAllyResumeCharge", AuxWeaponPlanner.DefaultLaserAllyResumeCharge,
                new ConfigDescription("Capacitor charge fraction required to start/resume allied/distant missile laser intercepts of a nose laser (Medusa).",
                    new AcceptableValueRange<float>(0.20f, 0.92f)));
            AuxLaserTurretMinCharge = cfg.Bind(aux, "LaserTurretMinCharge", AuxWeaponPlanner.DefaultLaserTurretMinCharge,
                new ConfigDescription("Capacitor charge down to which a turret laser (C-75 Mercator) fires at missiles; it starts again 0.10 above. "
                    + "Piledrivers and missiles about to hit are engaged below it; while a Piledriver is expected the capacitor is kept for it (LaserHoldForPiledriver).",
                    new AcceptableValueRange<float>(0.15f, 0.85f)));
            AuxLaserInterceptOverEvade = cfg.Bind(aux, "LaserInterceptOverEvade", true,
                "Allow laser-equipped aircraft (turret lasers like Mercator with a 90° cone and gimbaled nose lasers like Medusa, when turn+burn time fits before last-ditch) "
                + "to intercept incoming missiles with their laser instead of evading.");
            AuxLaserMaxMissileSeconds = cfg.Bind(aux, "LaserMaxMissileSeconds", AuxWeaponPlanner.DefaultLaserMaxMissileSeconds,
                new ConfigDescription("Maximum continuous firing seconds on a single missile before marking it ineffective and auto-switching to the next queued target.",
                    new AcceptableValueRange<float>(1f, 10f)));
            AuxLaserIneffectiveCooldownSeconds = cfg.Bind(aux, "LaserIneffectiveCooldownSeconds", AuxWeaponPlanner.DefaultLaserIneffectiveCooldownSeconds,
                new ConfigDescription("Cooldown seconds before retrying a missile that survived continuous laser firing.",
                    new AcceptableValueRange<float>(3f, 30f)));
            AuxLaserMinEffectiveness = cfg.Bind(aux, "LaserMinEffectiveness", AuxWeaponPlanner.DefaultLaserMinEffectiveness,
                new ConfigDescription("Minimum Laser.GetTheoreticalEffectiveness (density-adjusted damageAtRange) required to engage a target.",
                    new AcceptableValueRange<float>(0.05f, 0.80f)));
            AuxLaserEngageHighAltAircraft = cfg.Bind(aux, "LaserEngageHighAltAircraft", true,
                "Allow high-power turret lasers (e.g. C-75 Mercator) to harass high-altitude enemy aircraft (such as AWACS Medusas) when no missiles are in envelope and capacitor is >= 70%.");
            AuxLaserAircraftMinAltMeters = cfg.Bind(aux, "LaserAircraftMinAltMeters", AuxWeaponPlanner.DefaultLaserAircraftMinAltMeters,
                new ConfigDescription("Minimum enemy aircraft altitude MSL (m) for turret-laser harassment.",
                    new AcceptableValueRange<float>(1500f, 8000f)));
            AuxLaserMaxAircraftSeconds = cfg.Bind(aux, "LaserMaxAircraftSeconds", AuxWeaponPlanner.DefaultLaserMaxAircraftSeconds,
                new ConfigDescription("Maximum continuous firing seconds on a single high-altitude aircraft before rotating off (20 s cooldown).",
                    new AcceptableValueRange<float>(2f, 15f)));
            AuxLaserSteer = cfg.Bind(aux, "LaserSteer", true,
                "Turn a C-75 Mercator on its station towards a missile or high-altitude aircraft its laser turret cannot reach (it covers 90° around the nose), "
                + "and an EW-25 Medusa on an AWACS station towards a missile outside the 30° cone of its laser, within the leash (twice as far for Piledrivers on missile defence) and the risk limit.");
            AuxLaserSteady = cfg.Bind(aux, "LaserSteady", true,
                "A C-75 Mercator on its AWACS station flies straight on while its laser works on missiles, instead of its orbit: every change of bank "
                + "takes the slow turret off its target. Within 80 % of the leash, on defence against Piledrivers within twice the leash, and the risk limit; "
                + "evading missiles goes first.");
            AuxLaserHoldForPiledriver = cfg.Bind(aux, "LaserHoldForPiledriver", true,
                "While a Piledriver is within the laser's reach or on its way there, keep the capacitor for it: no fire at aircraft, and at missiles "
                + "aimed at allies only from 85 % charge (the EW-25 Medusa keeps defending allies)."
                + "  Missiles aimed at the aircraft itself are always engaged.");
            AuxPowerSaver = cfg.Bind(aux, "PowerSaver", true,
                "Save the capacitor of aircraft with jamming pods or a laser: fewer pods run while the charge is low (all again at 80 %, or against a radar missile "
                + "at the aircraft itself), and the engines go to full dry power in transit and on station until it is recharged.");
            AuxRadarOffLowCharge = cfg.Bind(aux, "RadarOffLowCharge", true,
                "A C-75 Mercator without charge for its laser (below 20 %) turns its radar off until it has 30 %, also when no other sensor sees the "
                + "Piledrivers: it recharges about 1.6 times faster, but the faction does not see them meanwhile. A missile at the aircraft, or a "
                + "Piledriver less than 20 s from its target, ends it at 20 %.");
            ParallelLaunch = cfg.Bind(aux, "ParallelLaunch", true,
                "Allow opportunistic self-defence A-A missile launches during Separate and MissileDefeat when an enemy crosses inside safe launch geometry.");
            TbmInterceptEnabled = cfg.Bind(aux, "TbmInterceptEnabled", true,
                "Allow skilled CAP/Intercept/Escort fighters to autonomously acquire and shoot down incoming enemy Piledriver TBMs and nuclear cruise missiles.");
            TbmInterceptMinSkill = cfg.Bind(aux, "TbmInterceptMinSkill", MissileIntercept.DefaultMinSkill,
                new ConfigDescription("Minimum PilotSkill (0..4) for autonomous CAP TBM / nuclear cruise interception (1 = normal, 2 = strong).",
                    new AcceptableValueRange<float>(0f, 4f)));
            TbmInterceptRangeMeters = cfg.Bind(aux, "TbmInterceptRangeMeters", MissileIntercept.DefaultCapRangeMeters,
                new ConfigDescription("Maximum range (m) at which CAP fighters autonomously engage incoming Piledriver TBMs / nuclear cruise missiles.",
                    new AcceptableValueRange<float>(10000f, 150000f)));

            const string strato = "Brain.Stratobomb";
            StratobombTuning sd = StratobombTuning.Default;
            StratobombEnabled = cfg.Bind(strato, "Enabled", true,
                "Enable the 4-phase high-altitude stealth stratobombing brain mode (perpendicular 50° AB climb, ceiling cruise, committed AB dive, high-speed egress).");
            StratobombFullAb = cfg.Bind(strato, "FullAfterburner", true,
                "Fly the whole stratobomb sortie in afterburner, the way home included, and plan the fuel for it. MIL power where the fuel does not cover it.");
            StratobombCruiseMargin = cfg.Bind(strato, "CruiseMarginMeters", sd.CruiseMarginMeters,
                new ConfigDescription("Altitude margin below exact engine flameout ceiling for high-altitude cruise, m (305 m ≈ 1000 ft).",
                    new AcceptableValueRange<float>(100f, 3000f)));
            StratobombClimbAngle = cfg.Bind(strato, "ClimbAngleDeg", sd.ClimbAngleDeg,
                new ConfigDescription("Steepest climb pitch angle away from frontline/enemies, deg; flown while speed is near corner speed or above, shallower when slow.",
                    new AcceptableValueRange<float>(20f, StratobombLogic.MaxClimbDeg)));
            StratobombDiveAngle = cfg.Bind(strato, "DiveAngleDeg", sd.DiveAngleDeg,
                new ConfigDescription("Dive angle onto the target from cruise altitude, deg. Steeper = less time under fire and seen later, but a higher release. A bomber that a radar sees earlier dives from farther out, at 45 deg or more. With Brain.Control.BfmStick off at most 50 deg (limit of the game's autopilot).",
                    new AcceptableValueRange<float>(30f, StratobombLogic.MaxDiveDeg)));
            StratobombReleaseEta = cfg.Bind(strato, "ReleaseEtaSeconds", sd.ReleaseEtaSeconds,
                new ConfigDescription("Target bomb fall-time (ETA) for conventional bomb release, s (lower = harder to intercept, higher = safer pull-out; always respects munition armDelay).",
                    new AcceptableValueRange<float>(2.0f, 20.0f)));
            StratobombNukeArmMargin = cfg.Bind(strato, "NukeArmMarginSeconds", sd.NukeArmMarginSeconds,
                new ConfigDescription("Fall time above the nuclear bomb's arming delay at which the GPO-N release window opens, s (it closes 1 s above the arming delay).",
                    new AcceptableValueRange<float>(1.5f, 5.0f)));
            StratobombEmergencyTti = cfg.Bind(strato, "EmergencyReleaseTti", sd.EmergencyReleaseTti,
                new ConfigDescription("Time to impact of an IR missile at or below which a diving stratobomber drops bombs that would hit without waiting for the normal window, s.",
                    new AcceptableValueRange<float>(1.0f, 8.0f)));
            StratobombRadarTti = cfg.Bind(strato, "RadarReleaseTti", sd.RadarReleaseTti,
                new ConfigDescription("Time to impact of a radar missile at or below which a stratobomber ends its dive to evade, s. It drops the bombs if they can reach the target, else it takes them home.",
                    new AcceptableValueRange<float>(3.0f, 15.0f)));
            StratobombPulloutFloor = cfg.Bind(strato, "PulloutFloorMeters", sd.PulloutFloorMeters,
                new ConfigDescription("Minimum AGL altitude in the dive before the pull-out, m; raised automatically to what the speed, angle and G limit need.",
                    new AcceptableValueRange<float>(400f, 3000f)));
            StratobombMaxMiss = cfg.Bind(strato, "MaxMissMeters", sd.MaxMissMeters,
                new ConfigDescription("Largest predicted distance between bomb impact and target for a normal release, m (nuclear: twice; at the pull-out floor: twice again).",
                    new AcceptableValueRange<float>(50f, 2000f)));
        }

        /// <summary>The stratobomb dive is flown with the direct stick; the game's autopilot cannot dive steeper than 51.6 deg.</summary>
        public static bool StratobombStick => BfmStick != null && BfmStick.Value;

        public static StratobombTuning StratobombTuning => new StratobombTuning
        {
            CruiseMarginMeters = StratobombCruiseMargin != null ? StratobombCruiseMargin.Value : StratobombTuning.Default.CruiseMarginMeters,
            ClimbAngleDeg = StratobombClimbAngle != null ? StratobombClimbAngle.Value : StratobombTuning.Default.ClimbAngleDeg,
            MinClimbSpeedFactor = StratobombTuning.Default.MinClimbSpeedFactor,
            DiveAngleDeg = System.Math.Min(StratobombDiveAngle != null ? StratobombDiveAngle.Value : StratobombTuning.Default.DiveAngleDeg,
                StratobombStick ? StratobombLogic.MaxDiveDeg : StratobombLogic.MaxAutopilotDiveDeg),
            ReleaseEtaSeconds = StratobombReleaseEta != null ? StratobombReleaseEta.Value : StratobombTuning.Default.ReleaseEtaSeconds,
            NukeArmMarginSeconds = StratobombNukeArmMargin != null ? StratobombNukeArmMargin.Value : StratobombTuning.Default.NukeArmMarginSeconds,
            ArmSafetyBufferSeconds = StratobombTuning.Default.ArmSafetyBufferSeconds,
            EmergencyReleaseTti = StratobombEmergencyTti != null ? StratobombEmergencyTti.Value : StratobombTuning.Default.EmergencyReleaseTti,
            RadarReleaseTti = StratobombRadarTti != null ? StratobombRadarTti.Value : StratobombTuning.Default.RadarReleaseTti,
            PulloutFloorMeters = StratobombPulloutFloor != null ? StratobombPulloutFloor.Value : StratobombTuning.Default.PulloutFloorMeters,
            MaxMissMeters = StratobombMaxMiss != null ? StratobombMaxMiss.Value : StratobombTuning.Default.MaxMissMeters,
            EgressClearDistMeters = StratobombTuning.Default.EgressClearDistMeters,
        };

        public static AssistTuning AssistTuning => new AssistTuning
        {
            MaxQRatio = AssistMaxQ.Value,
            EnergyFloor = AssistEnergyFloor.Value,
            EnterSpeed = AssistEnterSpeed.Value,
            GlocFloor = AssistGlocFloor.Value,
            GlocResume = System.Math.Max(AssistGlocFloor.Value, AssistGlocResume.Value),
            MinDwell = AssistMinDwell.Value,
            MaxOff = AssistMaxOff.Value,
            MinOff = AssistMinOff.Value,
        };

        public static MissileThreatTuning DatalinkTuning => new MissileThreatTuning
        {
            ConeDegrees = DatalinkConeDeg.Value,
            MissDistance = DatalinkMissMeters.Value,
            HorizonSeconds = DatalinkHorizonSeconds.Value,
            SpeedMargin = MissileThreatTuning.Default.SpeedMargin,
        };

        public static bool On => Enabled != null && Enabled.Value && NucleusConfig.HostCombatState.Value;

        public static bool OnFeature(ConfigEntry<bool> feature) => On && feature.Value;

        public static ArbiterTuning Arbiter => new ArbiterTuning { MinDwellSeconds = MinDwell.Value, GraceSeconds = 0f };
    }
}

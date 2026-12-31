namespace Nucleus.Pure.Diagnostics
{
    public enum TraceKind : byte
    {
        /// <summary>A pre-formatted JSON line in <see cref="TraceEvent.Raw"/>.</summary>
        Raw,
        /// <summary>Opens a new trace file: <see cref="TraceEvent.A"/> is the file stem, <see cref="TraceEvent.Raw"/> the header line.</summary>
        SessionStart,
        SessionEnd,
        BotSpawn,
        BotRemoved,
        BotDeath,
        PilotState,
        RecorderDump,
        Sample,
        Anomaly,
        Exception,
        Bookmark,
        Perf,
        Hosting,
        // Phase 2 (Tactics)
        Loadout,
        MissileAlert,
        PreemptiveFlare,
        Fix,
        MissileLaunch,
        MissileEnd,
        /// <summary>A line of the mod's text log (<c>ModLog</c>) during a session: level in A, message in B.</summary>
        Log,
        /// <summary>A config entry changed while the game runs (ConfigurationManager): key in A, new value in B.</summary>
        Config,
        /// <summary>Shooter side: one of a bot's own missiles left the game (vanilla deregister). Written with or without Tactics.</summary>
        MissileGone,
        // Phase 3b (Brain). See Docs/ROADMAP.md phase 3b.
        BrainMode,
        BrainDefeat,
        ThreatReact,
        BrainRoll,
        PilotReport,
        BrainFault,
        BrainLaunch,
        /// <summary>The bot has a target and does not shoot: the launch rule that said no (throttled).</summary>
        BrainLaunchHold,
        Merge,
        BrainGuns,
        BrainSeparate,
        /// <summary>Parallel auxiliary weapon channel transition (jamming pods / point-defense laser).</summary>
        BrainAux,
        /// <summary>High-altitude stealth stratobombing phase transition or bomb release.</summary>
        Stratobomb,
        // Phase 2 additions (0.4.6).
        /// <summary>BDA hold: a shot at a target held back (our missile just hit it) or vetoed (its pilot is out).</summary>
        BdaHold,
        /// <summary>One weapon type's data (effectiveness, ranges, seeker), once per weapon per session.</summary>
        Weapon,

        // Phase 8 (host + client).
        Net,

        // 0.12.0 (rework after the ROADMAP review).
        /// <summary>A deliberate bot advantage applied (Assist.*): a = which (spoof).</summary>
        Assist,

        // 0.14.0 (community feedback).
        /// <summary>Engine and fuel data of one aircraft type (MIL throttle, thrust, burn), once per type per session.</summary>
        Engines,
        /// <summary>The brain switched a bot's flight assist (off in a hard fight below corner speed, on again at a limit).</summary>
        FlightAssist,
        /// <summary>A missile noticed before the vanilla warning: pitbull ping on the RWR or a datalink track pointing at the bot.</summary>
        MissileCue,
        /// <summary>Every 60 s per brain bot: seconds dry / in afterburner in transit and in fights since spawn.</summary>
        Power,

        // 0.15.4 diagnostics.
        /// <summary>Gun aim detail at <c>Brain.Guns.AimTraceHz</c> (off by default): the aim error in body axes and the stick.</summary>
        BrainAim,
        BrainFight,

        // 0.16.1 focus diagnostics (lookout, detection, memory; AI.Brain.FocusTrace).
        /// <summary>First own detection of an enemy aircraft, or the first after a loss: sensor, range, off-nose, aspect, height difference.</summary>
        See,
        /// <summary>No own sighting of a contact for the seen memory: how long it was held.</summary>
        Lost,
        /// <summary>An unseen contact's picture error (extrapolated vs true position) at a perception refresh.</summary>
        Memory,
        /// <summary>WVR visual retention: retain / reacquired / expired.</summary>
        Visual,

        // 0.16.2.
        /// <summary>The terrain override (GroundAvoid) switched on or off: the prediction behind it.</summary>
        GroundAvoid,
        /// <summary>The lookout switched between scan, track and check six (own eyes, R2).</summary>
        Gaze,

        // 0.17.0 (BVR + Separation restored).
        /// <summary>BVR profile choice or step transition.</summary>
        BrainProfile,
        /// <summary>Fuel state change (normal / joker / bingo).</summary>
        BrainFuel,

        // 0.18.0 (Two-ship elements).
        ElemForm,
        ElemSort,
        ElemProfile,
        ElemLatch,
        ElemTask,

        // 0.19.0 (RiskMap + A* routes).
        RiskType,
        RiskThreat,
        RiskRebuild,
        RiskRoute,
        RiskTarget,
        RiskDump,

        // 0.20.0 (FactionDirector + SortieFactory).
        DirRequest,
        DirObjective,
        DirReport,
        DirCheck,
        DirPackage,
        DirAssign,
        DirPush,
        DirRelease,
        DirSortie,
        DirRoles,
        DirPools,
        IdleLand,
        AwacsStation,

        // Human player action & dogfight telemetry (isolated from AI bot stats).
        PlayerSpawn,
        PlayerDeath,
        PlayerRemoved,
        PlayerFight,
        PlayerCtrl,
        PlayerLaunch,
        PlayerGuns,
        PlayerCm,
        PlayerAssist,
        PlayerTarget,
        PlayerRadar,

        // AI Logistics (airbase repair, airbase AD, hold-position AD replacement, Stratolance radar recovery).
        Logistics,

        /// <summary>0.22.9+: battle-damage RTB decision (was a mislabelled <c>brain_separate</c> record).</summary>
        DamageRtb,

        /// <summary>Per-sortie rollup emitted on death, landing/rearm, or session end.</summary>
        SortieSummary,

        // Own navigation and ground attack.
        /// <summary>A checkpoint plan was built or changed (<c>RiskRoutes.Follow</c>).</summary>
        RoutePlan,
        /// <summary>A checkpoint passed, or the route rejoined after a defence.</summary>
        Checkpoint,
        /// <summary>A defensive turn took a heading with the risk map (<c>DefenceMap</c>).</summary>
        DefenceHeading,
        /// <summary>Coordinated pair salvo planned or replanned.</summary>
        SalvoPlan,
        /// <summary>A shooter in a coordinated salvo launched a surface missile.</summary>
        SalvoFire,
        /// <summary>A coordinated salvo aborted (timeout, shooter lost, insufficient solo Pk).</summary>
        SalvoAbort,

        /// <summary>A rendered frame much longer than the median, or one the mod spent too long in, with its most expensive parts.</summary>
        SlowFrame,
        /// <summary>Frame times, garbage collections and bots in combat over the perf report interval.</summary>
        PerfFrame,

        /// <summary>Accounts of one director sortie: launch, role, kill, return, lost (<c>DirectorEconomy</c>).</summary>
        EcoSortie,
        /// <summary>A faction's director wallet, once per distribution tick (30 s).</summary>
        EcoWallet,
        /// <summary>A bot without a task took / left a surface target (<c>OpportunityPolicy</c>).</summary>
        Opportunity,
        /// <summary>A bot starts, ends or refuses a climb for a missile shot that terrain blocks (<c>ShotClimb</c>).</summary>
        BrainClimb,
        /// <summary>A slow plane near the ground gains speed first or turns away from a slope (<c>SlowClimbPolicy</c>).</summary>
        SlowClimb,
        /// <summary>A ground attack that could be fired is held: the reason of <c>AgFireGate</c>, or an ARAD target behind terrain.</summary>
        AgHold,
        /// <summary>A heavy SEAD aircraft gets a launch point, goes in from it or gives up waiting for altitude (<c>SeadLaunchPoint</c>).</summary>
        SeadPoint,
        /// <summary>Once per match, faction and combat type: price, stock, restriction, airbases that can launch it.</summary>
        EcoType,
        /// <summary>An operation starts, changes its step, takes the next target or ends (<c>OperationPlanner</c>).</summary>
        DirOperation,
        /// <summary>At the end of a sortie: time spent following terrain, ordered and flown height, ground-avoidance overrides per trigger.</summary>
        LowFlight,
        /// <summary>With it, one per part of the flight (<see cref="LowLegKind"/>): time, ordered and flown height, slope.</summary>
        LowLeg,
        /// <summary>A bot on a low leg leaves the straight way for ground that hides it, or comes back (<c>MaskSteering</c>).</summary>
        MaskSteer,
        /// <summary>LT1: a turn begun low has ended.</summary>
        LowTurn,
        /// <summary>V52: a new turn of a guns defence near the ground.</summary>
        LowEvade,
        /// <summary>A bot refuses an air fight that is not worth its risk, or accepts it again (<c>FightWorthGate</c>).</summary>
        FightWorth,
        /// <summary>Enemy Piledrivers in the air: whether an aircraft with a laser against them is up, and why not (every 30 s).</summary>
        BmdDemand,
        /// <summary>An AWACS took over, refused or ended the laser defence against Piledrivers.</summary>
        BmdDuty,
        /// <summary>An AI aircraft gives up its slot for a needed Mercator (<c>SlotRelease</c>).</summary>
        SlotRelease,
        /// <summary>An AWACS station nobody flies: for how long and why (every 30 s).</summary>
        AwacsWait,
        AwacsPlan,
        /// <summary>A bot low on flares goes home, or goes on with its close fight (<c>LowFlares</c>).</summary>
        LowFlares,
        /// <summary>The vanilla landing state changes its mode (pattern, final, touchdown, aborted).</summary>
        LandingMode,
        /// <summary>A stealth jet launched by the director: bays only or external stores, and why (<c>StealthLoadoutPolicy</c>).</summary>
        StealthLoadout,
        /// <summary>The way of a stratobomber around known radars, or why there is none (<c>StratobombRoute</c>).</summary>
        StratoRoute,
        /// <summary>A stand-off jammer on its task: distance to its target, whether it jams it (every 10 s).</summary>
        SojStation,
        /// <summary>A jammed AWACS moves its orbit, stays or comes back (<c>AwacsJamEscape</c>; every 10 s).</summary>
        AwacsJam,
        /// <summary>A radar is left to a jammer that reaches it from its own station (FactionDirector.ClaimCover).</summary>
        JamCover,
        /// <summary>A bot on its way home chooses, refuses, reaches or leaves a supply point in the field (<c>FieldRearm</c>).</summary>
        FieldRearm,
        /// <summary>A Mercator with drones for a strike (<c>DroneCarriers</c>): launch, release, each drone, change of target, way home, why none flies.</summary>
        DroneCarrier,
        /// <summary>A parachute drop given up on this pass, and what kept the cargo aboard (<c>CargoRun</c>).</summary>
        AirdropMiss,
        /// <summary>A transport lands on rockets away from an airbase and takes off again (<c>FieldStolState</c>).</summary>
        Stol,
        /// <summary>GL1: a bot's pilot loses consciousness from G, or wakes (<c>GlocControl</c>).</summary>
        Gloc,
        /// <summary>V60: a bot's pilot leaves a lost aircraft in the air (<c>EjectRule</c>).</summary>
        Eject,
        /// <summary>QT1: a takeoff from a taxiway or the middle of a runway (<c>QuickTakeoff</c>), from the choice to the climb, or why not.</summary>
        QuickTakeoff,
        /// <summary>QL1: a landed plane turns off onto the grass and stops there (<c>QuickLanding</c>), or why not.</summary>
        QuickLanding,
        /// <summary>SV4: how the missiles of a long-range volley are shared among its targets (<c>RocketSalvoPatch</c>).</summary>
        VolleyShare,
        /// <summary>HT1, HT2: a helicopter uses the terrain map to see its target or to hide from a missile (<c>HeloBrainLoop</c>, <c>TerrainMask</c>).</summary>
        HeloTerrain,
        /// <summary>CH1: a strike sortie of the director: whether its target was close support for an attack helicopter, and why none flew.</summary>
        HeloCas,
        /// <summary>LA4: the end of a plane's landing roll: bounces, legs left, how it ended (<c>RunwayControl.TickRollout</c>).</summary>
        Rollout,
        /// <summary>CD9: a transport about to be lost drops its load (<c>CargoRun.StepEmergency</c>).</summary>
        CargoEmergency,
        /// <summary>BL4: an AWACS station gives way to a fighter, or comes back (<c>AwacsStandoff</c>).</summary>
        AwacsStandoff,
        /// <summary>YW1: sideslip of a swing-wing aircraft while its rudders are folded, every 120 s and when the wings come forward.</summary>
        YawSlip,
        /// <summary>EL1: an escort's distance from its ward, every 10 s in the push, and when it breaks off a fight (<c>EscortWard</c>).</summary>
        EscortLeash,
        /// <summary>BZ1: a raid, from its evaluation to the end (<c>FactionDirector.Raids</c>) and the brain's part of it (<c>RaidControl</c>).</summary>
        Raid,
    }

    /// <summary>
    /// One trace record. A value type with no game references, so the hot path can queue it without allocating;
    /// formatting happens on the writer thread. Field meaning per kind — <see cref="TraceSchema"/>.
    /// Strings must be immutable values that already exist (cached names), not built at the call site.
    /// </summary>
    public struct TraceEvent
    {
        /// <summary>Mission time, s.</summary>
        public double Time;
        public int Frame;
        public Subsystem Sub;
        public TraceKind Kind;

        /// <summary>Unit id (<c>PersistentID.Id</c>); 0 = not about a unit.</summary>
        public uint UnitId;
        public string UnitType;
        public string Faction;

        public string A;
        public string B;
        public string C;
        public long I0;
        public long I1;
        public long I2;
        public float F0;
        public float F1;
        public float F2;
        public float F3;
        public float F4;
        public float F5;
        public float F6;
        public float F7;
        public float F8;
        public float F9;
        public float F10;
        public float F11;
        public float F12;
        public float F13;
        public float F14;
        public float F15;
        public float F16;
        public float F17;
        public float F18;
        public float F19;
        public float F20;

        public string Raw;

        /// <summary>
        /// A new event with every <c>F</c> slot unset (NaN, written as null): a slot the call site leaves alone is not a measured 0.
        /// The integer slots start at 0, which for ids means "none".
        /// </summary>
        public static TraceEvent Of(Subsystem sub, TraceKind kind)
        {
            return new TraceEvent
            {
                Sub = sub,
                Kind = kind,
                F0 = float.NaN,
                F1 = float.NaN,
                F2 = float.NaN,
                F3 = float.NaN,
                F4 = float.NaN,
                F5 = float.NaN,
                F6 = float.NaN,
                F7 = float.NaN,
                F8 = float.NaN,
                F9 = float.NaN,
                F10 = float.NaN,
                F11 = float.NaN,
                F12 = float.NaN,
                F13 = float.NaN,
                F14 = float.NaN,
                F15 = float.NaN,
                F16 = float.NaN,
                F17 = float.NaN,
                F18 = float.NaN,
                F19 = float.NaN,
                F20 = float.NaN,
            };
        }

        public float GetF(int index)
        {
            switch (index)
            {
                case 0: return F0;
                case 1: return F1;
                case 2: return F2;
                case 3: return F3;
                case 4: return F4;
                case 5: return F5;
                case 6: return F6;
                case 7: return F7;
                case 8: return F8;
                case 9: return F9;
                case 10: return F10;
                case 11: return F11;
                case 12: return F12;
                case 13: return F13;
                case 14: return F14;
                case 15: return F15;
                case 16: return F16;
                case 17: return F17;
                case 18: return F18;
                case 19: return F19;
                case 20: return F20;
                default: return float.NaN;
            }
        }
    }
}

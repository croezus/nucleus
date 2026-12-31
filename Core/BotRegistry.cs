using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Nucleus.AI.Brain;
using Nucleus.AI.Hosting;
using Nucleus.AI.Tactics;
using Nucleus.Pure.Collections;
using Nucleus.Pure.Diagnostics;

namespace Nucleus.Core
{
    /// <summary>Mod state of one AI aircraft on the server.</summary>
    /// <summary>The last damage to a bot's pilot, by kind. A gun, a blast, a fire, or impact (over 20 G, water, a crash).</summary>
    internal struct PilotDamage
    {
        public double At;
        public float Pierce;
        public float Blast;
        public float Fire;
        public float Impact;
        public float G;
        public bool Any;
    }

    internal sealed class BotState
    {
        public Aircraft Aircraft;
        public Pilot Pilot;
        public uint Id;
        public string Type;
        public string Faction;
        public string Label;
        public bool IsPlane;
        /// <summary>0.21.0: pure combat helicopter (e.g. SAH-46 Chicane) managed by the director.</summary>
        public bool IsCombatHelo;
        /// <summary>0.21.0: transport / evacuation helicopter (e.g. VL-49 Tarantula, UH-90 Ibis) left to vanilla/logistics transport.</summary>
        public bool IsTransportHelo;
        /// <summary>0.35: fixed-wing cargo / drone transport plane (e.g. C-75 Mercator) using AIPilotTransportState.</summary>
        public bool IsTransportPlane;
        /// <summary>0.35: unmanned / mechanical pilot (e.g. Q-4D Hammerhead UCAV) — no human G-LOC or ejection seat.</summary>
        public bool IsMechanical;
        /// <summary>Operational airframe + loadout sub-classification (e.g. AwacsLaser, TransportLogiLaser, Sead, EwSoj, HeloGunship).</summary>
        public Pure.Director.AircraftSubClass SubClass;
        /// <summary>Latched when spawned in a logistics/cargo configuration so unloading cargo never reclassifies the aircraft.</summary>
        public bool LatchedLogi;
        /// <summary>Fire-time jam-hold windows per target, shared by the suppression gate and the small-salvo guard.</summary>
        public readonly Pure.Tactics.JamHoldTimer JamHold = new Pure.Tactics.JamHoldTimer();

        /// <summary>The enemy that blinded this aircraft's radar with a jamming pod, and when last (<c>RadarJamPatch</c>, AWACS only).</summary>
        public uint JammedById;
        public double JammedAt = double.NegativeInfinity;

        public bool IsDirectorCombatant => (IsPlane && !IsTransportPlane)
            || (IsCombatHelo && DirectorConfig.CombatHelosInDirector != null && DirectorConfig.CombatHelosInDirector.Value);

        /// <summary>Our combat state subclass when hosting is on; null = vanilla instance.</summary>
        public NucleusCombatState Hosted;
        /// <summary>0.35: Our combat helicopter state subclass when hosting is on; null = vanilla instance.</summary>
        public NucleusHeloCombatState HostedHelo;
        public bool IsHosted => Hosted != null || HostedHelo != null;
        /// <summary>Brain mode, else helicopter mode, else the vanilla pilot state, for the debug window.</summary>
        public string ModeLabel => Brain.Active && Brain.Mode != Pure.Brain.BrainMode.Delegate
            ? Pure.Brain.BrainModes.Name(Brain.Mode)
            : (IsCombatHelo ? HeloMode.ToString() : (LastPilotState != null ? LastPilotState.GetType().Name.Replace("AIPilot", "").Replace("State", "") : "-"));
        public Pure.Brain.HeloMode HeloMode;
        public bool HeloPopUp;
        /// <summary>HT1: height or place from which the ground target comes into sight.</summary>
        public Pure.Brain.HeloSightState HeloSight;
        /// <summary>HT2, for the trace: the missile and what was found against it last (0 nothing yet, 1 open, 2 way to cover, 3 hidden).</summary>
        public uint HeloCoverFor;
        public byte HeloCover;
        public float HeloEgressUntil;
        public float HeloLastFlareAt = float.NegativeInfinity;
        public float HeloFlareOffAt;
        public bool HeloJamOwned;
        /// <summary>CE2 (<c>RadarDefence</c>): the last chaff or decoy, and until when its trigger is held.</summary>
        public float RadarEjectAt = float.NegativeInfinity;
        public float RadarPulseUntil = float.NegativeInfinity;
        /// <summary>Next timestamp for 2 Hz server-side datalink incoming-missile scan.</summary>
        public float NextDatalinkScanAt;
        /// <summary>Independent reasons currently silencing this aircraft's radar (Stratobomb / AuxPower / AradEmcon / StealthEmcon / Ground).</summary>
        public Pure.Brain.RadarSilenceReason RadarSilenceMask;
        /// <summary>Radar-off flight of a stealth aircraft (<c>RadarControl.TickStealthEmcon</c>).</summary>
        public Pure.Brain.StealthEmconState StealthEmcon = Pure.Brain.StealthEmconState.New;
        /// <summary>Active ARAD missiles being tracked while radar is held silent (lazily allocated).</summary>
        public List<AI.Brain.AradTrack> AradTracks;
        /// <summary>Per-missile notice timestamps for non-brain helo/transport ARAD reactions (lazily allocated).</summary>
        public Dictionary<uint, float> AradPendingNotice;

        public RingBuffer<RecorderSample> Recorder = new RingBuffer<RecorderSample>(180);
        public double NextSampleTime;
        public double LastDumpTime = double.NegativeInfinity;

        /// <summary>Recent trace events of this bot, for the overlay and anomaly causal trails (kept even with the trace file off).</summary>
        public RingBuffer<TraceEvent> Recent = new RingBuffer<TraceEvent>(20);
        public RecorderSample LastSample;
        public bool HasLastSample;
        public SortieScorecard Scorecard = new SortieScorecard();
        public BehaviorAuditState Audit = new BehaviorAuditState();

        public PilotBaseState LastPilotState;
        /// <summary>Last non-null pilot state before transitioning to null (e.g. AIPilotLandingState -> none on vanilla rollout despawn).</summary>
        public PilotBaseState LastNonNullPilotState;
        public bool ParkedCleanly;
        /// <summary>The vanilla landing state is on its stabilized approach, vertical touchdown or rollout (ground contact is no crash).</summary>
        public bool OnFinal;
        /// <summary>The landing state reached <c>Touched_Down</c>; latched, vanilla resets its mode when it leaves the state.</summary>
        public bool TouchedDown;
        /// <summary>QL1: stopped on the grass beside the runway, the crew leaves an aircraft that goes back to stock.</summary>
        public bool QuickStopped;
        /// <summary>LA1: go-arounds from an unstable approach; kept for the whole flight.</summary>
        public readonly Pure.Airfield.ApproachGate Approach = new Pure.Airfield.ApproachGate();
        /// <summary>LA2: the mod flies this landing's flare (<see cref="Pure.Airfield.FlareLaw"/>).</summary>
        public bool FlareTaken;
        /// <summary>LA4: the landing roll from the touchdown on.</summary>
        public readonly Pure.Airfield.Rollout Rollout = new Pure.Airfield.Rollout();
        /// <summary>Landing gear legs at the last touchdown; 0 = not landed yet. A broken leg is destroyed.</summary>
        public int LandingLegs;
        /// <summary>The last damage the pilot took (<c>Pilot.ApplyDamage</c>), written with the death.</summary>
        public PilotDamage PilotDamage;
        public bool DeathReported;

        /// <summary>Phase 2 state (skill level, painters, missile defence, gun error, patrol).</summary>
        public TacticsState Tactics = new TacticsState();

        /// <summary>Phase 3b: the pilot brain (modes, perception, BVR / WVR state).</summary>
        public PilotBrain Brain = new PilotBrain();

        /// <summary>Stage 3 (0.18.0): this bot's two-ship element slot (null while flying solo).</summary>
        public AI.Element.ElementSlot Element;

        /// <summary>Stage 4 (0.19.0): risk-aware A* route and safe-hold cache.</summary>
        public AI.Risk.RouteState Route = new AI.Risk.RouteState();

        /// <summary>Stage 5 (0.20.0): current director package assignment (null while unassigned).</summary>
        public Pure.Director.Assignment Assignment;
        /// <summary>Request ID and role this bot was specifically spawned for by SortieFactory (0 / None once assigned or expired).</summary>
        public int SpawnRequestId;
        public Pure.Director.MissionType SpawnRole;
        /// <summary>The operation its last target belonged to, valid until <see cref="OperationUntil"/>.</summary>
        public int OperationId;
        public double OperationUntil;
        /// <summary>The same pair kept for the whole sortie, for the debug inspector (None / 0 = not spawned by the director).</summary>
        public Pure.Director.MissionType OriginalRole;
        public int OriginalRequestId;
        /// <summary>Director economy hull source &amp; upfront cash invested for this sortie (drives paid-sortie risk caution).</summary>
        public Pure.Director.SortieHullSource SortieHullSource;
        public float SortieHullPaid;
        public float SortieWeaponsPaid;
        /// <summary>0.22.9: timestamp of last Director task reassignment (anti-thrash dwell).</summary>
        public double LastReassignedAt = double.NegativeInfinity;
        /// <summary>SP3: released from SEAD with anti-radar missiles left; until then other SEAD work goes before an air task.</summary>
        public double KeepForSeadUntil = double.NegativeInfinity;
        /// <summary>PC1: requests whose task was too dangerous for this aircraft.</summary>
        public readonly Pure.Director.RefusedRequests Refused = new Pure.Director.RefusedRequests();
        /// <summary>EL1: last <c>escort_leash</c> line, and the bandit whose fight was broken off since then.</summary>
        public float EscortTraceAt = float.NegativeInfinity;
        public uint EscortBrokeOff;
        /// <summary>0.22.9: Tarantula 76 mm friendly-territory racetrack &amp; inverted-flight gunship state.</summary>
        public Pure.Brain.GunshipLoiterState GunshipLoiter;
        public bool GunshipInverted;
        public double IdleSince = double.NaN;
        public double IdleCheckAt;
        public bool IdleLandTraced;
        /// <summary>0.22.9: timestamps and flag for airframe-upgrade / low-impact RTB.</summary>
        public double SpawnedAt;
        public double LastEngagedAt;
        /// <summary>When it last left the ground (NaN = not yet). Taxiing takes minutes and is neither flight nor idleness (tracker #108).</summary>
        public double AirborneAt = double.NaN;
        public bool UpgradeRtb;
        /// <summary>Landings at supply points outside airbases.</summary>
        public readonly AI.Logistics.FieldRearmBot Field = new AI.Logistics.FieldRearmBot();
        /// <summary>An AWACS that goes home soon: its relief is on order (<c>FactionDirector.LeavesStation</c>).</summary>
        public bool LeavesStation;
        /// <summary>Surface target a bot without a task has chosen (0 = none), and when <c>TargetGate</c> last confirmed it.</summary>
        public uint OpportunityTargetId;
        public double OpportunityAt = double.NegativeInfinity;
        /// <summary>The surface unit whose missile last came at this bot.</summary>
        public uint ShooterId;
        public float ShooterAt = float.NegativeInfinity;

        /// <summary>The bot is on its way to a target of opportunity (chosen again every 5 s; a fight in between may skip a few checks).</summary>
        public bool HasOpportunity(double now) => Assignment == null && OpportunityTargetId != 0 && now - OpportunityAt <= 15.0;

        public FlipFlopDetector FlipFlop = new FlipFlopDetector();
        public GlobalPosition StuckAnchor;
        public double StuckSince;
        public bool StuckReported;
    }

    /// <summary>
    /// AI aircraft known to the mod. Filled when vanilla creates a bot's AI states, emptied in <c>Unit.OnDestroy</c> and on scene change.
    /// </summary>
    internal static class BotRegistry
    {
        private static readonly Dictionary<Aircraft, BotState> ByAircraft = new Dictionary<Aircraft, BotState>(ReferenceComparer<Aircraft>.Instance);
        private static readonly List<BotState> List = new List<BotState>();

        public static IReadOnlyList<BotState> All => List;

        public static int Count => List.Count;

        public static BotState Get(Aircraft aircraft)
        {
            if ((object)aircraft == null)
            {
                return null;
            }
            return ByAircraft.TryGetValue(aircraft, out BotState bot) ? bot : null;
        }

        public static BotState FindById(uint id)
        {
            foreach (BotState bot in List)
            {
                if (bot.Id == id)
                {
                    return bot;
                }
            }
            return null;
        }

        /// <summary>Registers the bot; returns null if it is already registered.</summary>
        public static BotState Add(Pilot pilot)
        {
            Aircraft aircraft = pilot.aircraft;
            if (ByAircraft.ContainsKey(aircraft))
            {
                return null;
            }
            AI.Director.AirframeClass cls = AI.Director.SortieFactory.Classify(aircraft.definition);
            bool isHeloPilot = pilot.pilotType == Pilot.PilotType.Helo || pilot.pilotType == Pilot.PilotType.Tiltwing
                || cls == AI.Director.AirframeClass.CombatHelo || cls == AI.Director.AirframeClass.TransportHelo
                || cls == AI.Director.AirframeClass.DualRoleHelo;
            bool hasCargo = HasCargoOrTroops(aircraft);
            Pure.Director.Capability cap = AI.Director.CapabilityReader.Of(aircraft);
            Pure.Director.AirframeKinematics kin = AI.Director.AirframeCatalog.KinematicsOf(aircraft.definition);
            bool forceLogi = cls == AI.Director.AirframeClass.TransportPlane || cls == AI.Director.AirframeClass.TransportHelo;
            if (cls == AI.Director.AirframeClass.DualRolePlane)
            {
                bool hasSupportRole = cap.Radome || cap.Jammer || cap.PointDefense || cap.AgStores > 0 || cap.AaStores > 0;
                forceLogi = hasCargo || !hasSupportRole;
            }
            Pure.Director.AircraftSubClass subClass = Pure.Director.AircraftSubClassifier.Classify(
                isHelo: isHeloPilot,
                hasCargoOrTroops: hasCargo,
                in cap,
                in kin,
                assignedRole: Pure.Director.MissionType.None,
                latchedRadomeStriker: cap.Radome && (cap.AgStores > 0 || cap.ArmStores > 0),
                latchedLogi: forceLogi);
            bool isCombatHelo = subClass == Pure.Director.AircraftSubClass.HeloCombat || subClass == Pure.Director.AircraftSubClass.HeloGunship;
            bool isTransportHelo = subClass == Pure.Director.AircraftSubClass.HeloLogi;
            bool isTransportPlane = Pure.Director.AircraftSubClassifier.IsTransportPlane(subClass);
            var bot = new BotState
            {
                Aircraft = aircraft,
                Pilot = pilot,
                Id = aircraft.persistentID.Id,
                Type = aircraft.definition != null ? aircraft.definition.unitName : aircraft.name,
                Faction = aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null ? aircraft.NetworkHQ.faction.factionName : "none",
                IsPlane = pilot.pilotType == Pilot.PilotType.Plane,
                IsCombatHelo = isCombatHelo,
                IsTransportHelo = isTransportHelo,
                IsTransportPlane = isTransportPlane,
                IsMechanical = pilot.category == Pilot.Category.Mechanical,
                SubClass = subClass,
                LatchedLogi = Pure.Director.AircraftSubClassifier.IsLogistics(subClass),
                LastPilotState = pilot.currentState,
                SpawnedAt = UnityEngine.Time.timeSinceLevelLoad,
                LastEngagedAt = UnityEngine.Time.timeSinceLevelLoad,
            };
            bot.Label = bot.Type + " #" + bot.Id;
            ByAircraft.Add(aircraft, bot);
            List.Add(bot);
            return bot;
        }

        /// <summary>Unregisters; returns the removed state or null.</summary>
        public static BotState Remove(Aircraft aircraft)
        {
            if ((object)aircraft == null || !ByAircraft.TryGetValue(aircraft, out BotState bot))
            {
                return null;
            }
            ByAircraft.Remove(aircraft);
            List.Remove(bot);
            return bot;
        }

        public static void Clear()
        {
            ByAircraft.Clear();
            List.Clear();
        }

        private static bool HasCargoOrTroops(Aircraft aircraft)
        {
            if (aircraft == null)
            {
                return false;
            }
            if (aircraft.weaponStations != null)
            {
                for (int i = 0; i < aircraft.weaponStations.Count; i++)
                {
                    WeaponStation s = aircraft.weaponStations[i];
                    if (s != null && (s.Cargo || (s.WeaponInfo != null && (s.WeaponInfo.cargo || s.WeaponInfo.troops || s.WeaponInfo.mountedUnit))))
                    {
                        return true;
                    }
                }
            }
            if (aircraft.weaponManager != null && aircraft.weaponManager.hardpointSets != null)
            {
                HardpointSet[] sets = aircraft.weaponManager.hardpointSets;
                for (int i = 0; i < sets.Length; i++)
                {
                    WeaponMount m = sets[i] != null ? sets[i].mount.WeaponMount : null;
                    if (m != null && (m.Cargo || m.Troops || (m.info != null && (m.info.cargo || m.info.troops || m.info.mountedUnit))))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class
        {
            public static readonly ReferenceComparer<T> Instance = new ReferenceComparer<T>();

            public bool Equals(T x, T y) => ReferenceEquals(x, y);

            public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}

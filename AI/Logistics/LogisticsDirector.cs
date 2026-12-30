using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.AI.Airfield;
using Nucleus.AI.Director;
using Nucleus.AI.Risk;
using Nucleus.AI.Terrain;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Nucleus.AI.Logistics
{
    /// <summary>
    /// Server-side logistics of the AI Director (driven by <see cref="FactionDirector.Tick"/>, every <c>Director.Logistics.TickSeconds</c> per
    /// directed faction):
    /// 1) Airbase repair via M12 Jackknives (Ibis / Tarantula airlift),
    /// 2) Airbase air-defence setup (free/depot ground AD first, Tarantula fallback),
    /// 3) Destroyed hold-position AD replacement (free/depot ground AD or Tarantula),
    /// 4) Stratolance battery HLT-R radar truck recovery (free/depot RDR truck first, Tarantula fallback).
    /// Strictly excludes vehicles already on hold-position, player-commanded, slung, immobile, or serving a Stratolance battery.
    /// </summary>
    internal static partial class LogisticsDirector
    {
        internal sealed class HeloTask
        {
            public FactionHQ Hq;
            public int NeedId;
            public string AnchorKey;
            public LogisticsNeedKind Kind;
            public CargoKind Cargo;
            public GlobalPosition TargetPos;
            public GlobalPosition TouchdownPos;
            public bool HasTouchdown;
            public bool HoldOnDrop;
            public bool Delivered;
            public double FirstDropAt;
            public double LastDropAt;
            public int DroppedCount;
            public uint AircraftId;
            public bool IsPlane;
            public bool DropZoneRegistered;
            public int SlotId;
            public double AssignedAt;
            public string DisplayName;
            /// <summary>What it was loaded with, for the debug window.</summary>
            public string LoadLabel;
            public uint TargetUnitId;
            public bool OverWater;
            /// <summary>Pickup range of the naval supplies aboard, see <see cref="NavalDrop"/>; 0 = not read yet.</summary>
            public float NavalReach;
            public GlobalPosition RallyPos;
            public bool HasRallyPos;
            public int GroundRecoveryCount;
            public double LastGroundRecoveryAt;
            /// <summary>Standing on the ground undelivered since this time; 0 = it is not.</summary>
            public double GroundedSince;
            /// <summary>It came down short of the landing point and unloads where it stands.</summary>
            public bool UnloadHere;
            /// <summary>No flat ground near the target.</summary>
            public bool NoSite;
            public bool DropOnSpawnPad;
            public bool PadDropClearanceChecked;
            public double LastPadDropAttemptAt;
            public int MissedPasses;
            public bool GoingAround;
            public Vector3 GoAroundDir;
            /// <summary>On the straight run of a parachute drop, see <see cref="CargoRun"/>.</summary>
            public bool RunActive;
            /// <summary>Heading and point of the drop, chosen by <see cref="CargoRun.PlanDrop"/> for the target <see cref="DropFor"/> (tracker #128).</summary>
            public bool DropPlanned;
            public bool DropPlanOk;
            public GlobalPosition DropFor;
            public GlobalPosition DropPoint;
            public Vector3 DropDir;
            /// <summary>Metres between two units of the string, as planned.</summary>
            public float DropSpacing;
            /// <summary>Not the direct way: it first flies to the beginning of its line, <see cref="DropLinedUp"/> once it is there.</summary>
            public bool DropTurned;
            public bool DropLinedUp;
            public bool RunMissed;
            /// <summary>One height above the sea for the whole run (tracker #82), and whether the plane holds it now.</summary>
            public bool HasLevel;
            public float LevelAlt;
            public bool LevelRun;
            public Vector3 RunDir;
            /// <summary>The release meant for the target, and how many there were.</summary>
            public float RunAim;
            public int RunDropped;
            public float RunLateMeters;
            /// <summary>What kept the first unit aboard on this run, and the state of the aircraft when the run was given up; for the trace.</summary>
            public string RunBlock;
            public float MissRadarAlt;
            public float MissSink;
            public float MissSpeed;
            public float MissLate;
            public float MissOffLine;
            /// <summary>A cargo plane slows down for its drop.</summary>
            public bool Braking;
            public double DoorsAt = -10.0;
            public double FireTriedAt;
            /// <summary>CD9: why the load goes out before its time, checked at <see cref="EmergencyCheckAt"/>, and what kept it aboard last.</summary>
            public EmergencyCause Emergency;
            public double EmergencyCheckAt;
            public string EmergencyBlock;
            public float MissileSeconds = float.PositiveInfinity;
            /// <summary>Units that left that way, and whether the last one can drive to the target.</summary>
            public int EmergencyUnits;
            public bool EmergencyDelivers;
            /// <summary>Since when the crew stays only for the load; 0 = it does not.</summary>
            public double CrewSince;
            /// <summary>Lets the cargo go from a hover over the target.</summary>
            public bool HoverDrop;
            public double HoverSince;
            /// <summary>Supplies: landing points changed during the approach, and the vehicle still drives away.</summary>
            public int LateFollows;
            public bool TargetMoved;
            public bool NoSiteCounted;
            public double ApproachSince;
            public float ApproachNearest = float.MaxValue;
            public float Overshoot;
            public bool ApproachTraced;
            /// <summary>Sink rate for the auto-hover in the physics step <see cref="SinkAt"/>, m/s; 0 = vanilla (CD6, tracker #83).</summary>
            public float Sink;
            public float SinkAt = -1f;
            public float SinkMax;
            /// <summary>Nearest to the landing point since the auto-hover is on, 0 = it is off (tracker #137).</summary>
            public float HoverNearest;
            public float VortexMax;
            public RotorShaft[] Rotors;
            /// <summary>Since when it is near its landing point, and how high above it was then.</summary>
            public double OverPointSince;
            public float OverPointHeight;
            public int FallingCount;
            /// <summary>Air-defence vehicles aboard by role, and every kind of cargo aboard.</summary>
            public AdCounts Load;
            public CargoMask Kinds;
            /// <summary>Launchers aboard that need a radar, together with that radar.</summary>
            public bool Battery;
            /// <summary>Vehicles that already have a spot, see <see cref="NextSlot"/>.</summary>
            public int SlotsUsed;
            /// <summary>Lands at <see cref="LandBaseKey"/> and unloads over the ramp; set while cargo without parachutes is aboard.</summary>
            public bool Land;
            public string LandBaseKey;
            public int LandAborts;
            /// <summary>Lands on <see cref="Strip"/> with rockets instead of at an airbase (<c>FieldStolState</c>).</summary>
            public bool HasStrip;
            public StolSite Strip;
            /// <summary>LR16: it cannot leave the runway and unloads where it stands.</summary>
            public bool Stranded;
            public double LegsCheckedAt;
            public double TaxiSince;
            public double UnloadSince;
            public int CargoSeen = -1;
            /// <summary>The vehicle that came out last; 0 = a container.</summary>
            public uint LastUnloadedId;
            public GlobalPosition LastUnloadAt;
            /// <summary>Its distance from the aircraft when it left the ramp, and its length.</summary>
            public float LastExitMeters;
            public float LastLength;
            /// <summary>Airbase an <see cref="LogisticsNeedKind.AirbaseCapture"/> is to take.</summary>
            public string CaptureKey;
            /// <summary>Infantry aboard: the helicopter lands and stays until the airbase is taken.</summary>
            public bool Troops;
            public double CaptureSince;
        }

        private sealed class PendingAirdrop
        {
            public FactionHQ Hq;
            public int NeedId;
            public string AnchorKey;
            public LogisticsNeedKind Kind;
            public GlobalPosition TargetPos;
            public bool HoldOnDrop;
            public GlobalPosition RallyPos;
            public bool HasRallyPos;
            public double DroppedAt;
        }

        private struct DirectorNeedEntry
        {
            public LogisticsNeed Need;
            public double ExpiresAt;
        }

        private sealed class GroundTask
        {
            public FactionHQ Hq;
            public int NeedId;
            public string AnchorKey;
            public LogisticsNeedKind Kind;
            public uint VehicleId;
            public GlobalPosition TargetPos;
            public int SlotId;
            public double AssignedAt;
            public bool CommandSent;
            public float StartDistance;
            public GlobalPosition LastProgressPos;
            public double LastProgressAt;
            /// <summary>A free vehicle taken from the front: goes back to vanilla control if it cannot get there.</summary>
            public bool ReleaseOnFail;
            /// <summary>How often a stuck delivery was sent on again.</summary>
            public int Retries;
        }

        private struct GarrisonEntry
        {
            public FactionHQ Hq;
            public string AnchorKey;
        }

        private sealed class FactionState
        {
            public double NextTick;
            public List<LogisticsNeed> Needs = new List<LogisticsNeed>(16);
            /// <summary>The list a tick in progress fills; it takes the place of <see cref="Needs"/> once it is complete.</summary>
            public List<LogisticsNeed> NextNeeds = new List<LogisticsNeed>(16);
            /// <summary>No new capture before this time.</summary>
            public double CaptureRetryAt;
            /// <summary>What was last traced about each capture request, by anchor key.</summary>
            public readonly Dictionary<string, string> CaptureTraces = new Dictionary<string, string>(4, StringComparer.Ordinal);
            public readonly List<DirectorNeedEntry> DirectorNeeds = new List<DirectorNeedEntry>(8);
            /// <summary>Weights last traced, by anchor key.</summary>
            public Dictionary<string, string> Weights = new Dictionary<string, string>(16, StringComparer.Ordinal);
            public Dictionary<string, string> NextWeights = new Dictionary<string, string>(16, StringComparer.Ordinal);
        }

        private static readonly AccessTools.FieldRef<FactionHQ, List<Unit>> UnitsNeedingRepairRef = SafeField<FactionHQ, List<Unit>>("unitsNeedingRepair");
        private static readonly AccessTools.FieldRef<FactionHQ, List<(VehicleDepot depot, float distance)>> DepotSortedRef =
            SafeField<FactionHQ, List<(VehicleDepot depot, float distance)>>("depotSorted");

        private static readonly Dictionary<FactionHQ, FactionState> States = new Dictionary<FactionHQ, FactionState>();
        internal const double LastUnitOutSeconds = 5.0;
        private static readonly List<HeloTask> ActiveHelos = new List<HeloTask>(8);
        private static readonly List<GroundTask> ActiveGround = new List<GroundTask>(16);
        private static readonly Dictionary<uint, PendingAirdrop> PendingAirdrops = new Dictionary<uint, PendingAirdrop>(16);
        private static readonly HashSet<uint> AssignedGroundIds = new HashSet<uint>();
        /// <summary>Vehicle id → time until which it is not sent again after it failed to reach its spot.</summary>
        private static readonly Dictionary<uint, double> GroundRetryAt = new Dictionary<uint, double>(8);
        /// <summary>Vehicle and need whose real route turned out too long: not tried again before this time.</summary>
        private static readonly Dictionary<(uint vehicle, int need), double> TooFarUntil = new Dictionary<(uint vehicle, int need), double>(8);
        /// <summary>Armor held at an airbase for a <c>BaseGarrison</c> request, by vehicle id; released when the request stops.</summary>
        private static readonly Dictionary<uint, GarrisonEntry> Garrison = new Dictionary<uint, GarrisonEntry>(8);
        private static readonly List<uint> GarrisonScratch = new List<uint>(8);
        /// <summary>Last seen owner of each land airbase, for the <c>base_owner</c> trace event.</summary>
        private static readonly Dictionary<string, FactionHQ> BaseOwners = new Dictionary<string, FactionHQ>(16);
        private const float RetaskMinFuel = 0.3f;
        private static readonly List<XZ> OtherHeldArmor = new List<XZ>(16);
        private static readonly List<GroundCandidate> CandidateScratch = new List<GroundCandidate>(64);
        private static readonly List<XZ> RadarlessLaunchers = new List<XZ>(16);
        private static readonly List<XZ> LiveSearchLaunchers = new List<XZ>(16);
        private static readonly AccessTools.FieldRef<GroundVehicle, PathfindingAgent> PathfinderRef =
            SafeField<GroundVehicle, PathfindingAgent>("pathfinder");
        /// <summary>Delivered air defence that holds far from its spot because it cannot get there, see <see cref="IsStray"/>.</summary>
        private static readonly HashSet<uint> Strays = new HashSet<uint>();
        private static readonly List<XZ> TakenSpots = new List<XZ>(16);
        private static readonly List<XZ> FriendlyAds = new List<XZ>(32);
        /// <summary>Air defence and radars that stand somewhere (not those on their way to a logistics spot).</summary>
        private static readonly List<AdUnit> StandingAds = new List<AdUnit>(32);
        private static readonly List<string> SurveyScratch = new List<string>(16);
        private static readonly List<XZ> FriendlyRepairers = new List<XZ>(16);
        private static readonly List<XZ> FriendlyRadars = new List<XZ>(16);
        private static readonly List<XZ> FriendlyRearmers = new List<XZ>(16);
        private static readonly List<XZ> FriendlyArtillery = new List<XZ>(16);
        private static float _artilleryRange;
        private static readonly List<BatteryCluster> BatteryScratch = new List<BatteryCluster>(8);
        private static readonly Dictionary<Airbase, (int damaged, int destroyed)> AirbaseDamageScratch = new Dictionary<Airbase, (int, int)>();
        private static int _nextNeedId = 1;

        /// <summary>The faction tick in progress. One at a time: all ticks share the scratch lists above.</summary>
        private static readonly StagedWork Work = new StagedWork(System.Diagnostics.Stopwatch.GetTimestamp);
        private static FactionHQ _running;
        private static int _workFrame = -1;
        private static bool _wasOn;
        private static readonly List<PersistentID> VehicleScratch = new List<PersistentID>(64);

        internal static AccessTools.FieldRef<T, V> SafeField<T, V>(string name)
        {
            try
            {
                return AccessTools.FieldRefAccess<T, V>(name);
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Logistics, $"LogisticsDirector: {typeof(T).Name}.{name} not found ({e.GetType().Name}).");
                return null;
            }
        }

        /// <summary>Forgets all logistics state, its helpers included.</summary>
        public static void Reset()
        {
            Work.Cancel();
            _running = null;
            _workFrame = -1;
            VehicleScratch.Clear();
            States.Clear();
            ActiveHelos.Clear();
            ActiveGround.Clear();
            PendingAirdrops.Clear();
            Strays.Clear();
            RoadReach.Reset();
            TakenSpots.Clear();
            AssignedGroundIds.Clear();
            GroundRetryAt.Clear();
            TooFarUntil.Clear();
            Garrison.Clear();
            GarrisonScratch.Clear();
            BaseOwners.Clear();
            OtherHeldArmor.Clear();
            CandidateScratch.Clear();
            RadarlessLaunchers.Clear();
            LiveSearchLaunchers.Clear();
            SpotViews.Clear();
            LastSpots.Clear();
            FriendlyAds.Clear();
            StandingAds.Clear();
            FriendlyRepairers.Clear();
            FriendlyRadars.Clear();
            FriendlyRearmers.Clear();
            BatteryScratch.Clear();
            SurveyScratch.Clear();
            AirOptions.Clear();
            HomeBound.Clear();
            FieldStrips.Reset();
            HeloLosses.Clear();
            RouteHotTracedAt.Clear();
            PlaneWaiting.Clear();
            ResetCargo();
            AirbaseSurvey.Reset();
            GroundRearmShuttle.Reset();
            ArtilleryParking.Reset();
            Airfield.Taxiways.Reset();
            HoldPositionTracker.Reset();
            LogisticsCatalog.Reset();
            OutpostsOf.Clear();
            AirbaseDamageScratch.Clear();
            _nextNeedId = 1;
        }

        /// <summary>
        /// 0.35 (Phase L2): called by <see cref="FactionDirector"/> to post operational deployment requests
        /// (<c>ForwardAd</c>, <c>BaseGarrison</c>, <c>AirbaseCapture</c>) onto the faction's logistics board.
        /// Deduplicates by <paramref name="anchorKey"/> and refreshes TTL (45 s).
        /// </summary>
        public static void PostDirectorNeed(FactionHQ hq, LogisticsNeedKind kind, CargoKind cargo, GroundRole groundRole,
            XZ pos, float priority, int desiredCount, bool holdOnDrop, string anchorKey,
            double now, XZ rallyPoint = default, bool hasRallyPoint = false, bool groundOnly = false, float minStrength = 0f,
            bool easyCapture = false)
        {
            if (!LogisticsConfig.On || (LogisticsConfig.DirectorDeployments != null && !LogisticsConfig.DirectorDeployments.Value)
                || hq == null || string.IsNullOrEmpty(anchorKey) || desiredCount <= 0)
            {
                return;
            }
            if (!States.TryGetValue(hq, out FactionState state))
            {
                state = new FactionState { NextTick = now + 2.0 };
                States[hq] = state;
            }
            double expires = now + 45.0;
            for (int i = 0; i < state.DirectorNeeds.Count; i++)
            {
                DirectorNeedEntry entry = state.DirectorNeeds[i];
                if (string.Equals(entry.Need.AnchorKey, anchorKey, StringComparison.Ordinal))
                {
                    entry.Need.Position = pos;
                    entry.Need.Priority = priority;
                    entry.Need.DesiredCount = desiredCount;
                    entry.Need.HoldOnDrop = holdOnDrop;
                    entry.Need.RallyPoint = rallyPoint;
                    entry.Need.HasRallyPoint = hasRallyPoint;
                    entry.Need.GroundOnly = groundOnly;
                    entry.Need.MinStrength = minStrength;
                    entry.Need.EasyCapture = easyCapture;
                    entry.ExpiresAt = expires;
                    state.DirectorNeeds[i] = entry;
                    return;
                }
            }
            state.DirectorNeeds.Add(new DirectorNeedEntry
            {
                Need = new LogisticsNeed
                {
                    Id = _nextNeedId++,
                    Kind = kind,
                    RequiredCargo = cargo,
                    RequiredGround = groundRole,
                    Position = pos,
                    Priority = priority,
                    DesiredCount = desiredCount,
                    CoveredCount = 0,
                    AnchorKey = anchorKey,
                    CreatedAt = now,
                    HoldOnDrop = holdOnDrop,
                    RallyPoint = rallyPoint,
                    HasRallyPoint = hasRallyPoint,
                    GroundOnly = groundOnly,
                    MinStrength = minStrength,
                    EasyCapture = easyCapture,
                },
                ExpiresAt = expires,
            });
        }

        public static void Tick()
        {
            if (!LogisticsConfig.On)
            {
                if (_wasOn)
                {
                    _wasOn = false;
                    Reset();
                    ModLog.Info(Subsystem.Logistics, "Logistics off: tasks dropped, transports and vehicles back to the vanilla AI.");
                }
                return;
            }
            if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active)
            {
                return;
            }
            if (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer)
            {
                return;
            }
            _wasOn = true;
            FieldStrips.Tick();
            TickRampExits();
            double now = Time.timeSinceLevelLoad;
            if (_workFrame != Time.frameCount)
            {
                // One budget per rendered frame: a slow frame runs several physics steps.
                _workFrame = Time.frameCount;
                Work.BeginFrame(RiskMap.FrameBudgetTicks(LogisticsConfig.MaxMsPerFrame.Value));
            }
            if (Work.Running && _running == null)
            {
                Work.Cancel(); // the faction is gone
            }
            while (Work.Running || (Work.HasTime && StartDue(now)))
            {
                if (!Work.MayStep)
                {
                    return;
                }
                long perf = Perf.Begin(Subsystem.Logistics);
                try
                {
                    using (Perf.Stage(Work.Next))
                    {
                        Work.Step();
                    }
                }
                catch (Exception e)
                {
                    PatchGuard.Report("LogisticsDirector.Tick", e);
                }
                finally
                {
                    Perf.End(Subsystem.Logistics, perf);
                }
            }
        }

        /// <summary>Begins the tick of the faction that has been due longest; false when none is.</summary>
        private static bool StartDue(double now)
        {
            FactionHQ due = null;
            FactionState dueState = null;
            int index = 0;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null)
                {
                    continue;
                }
                if (!States.TryGetValue(hq, out FactionState state))
                {
                    state = new FactionState { NextTick = now + 2.0 + index * 1.1 };
                    States[hq] = state;
                }
                index++;
                if (now < state.NextTick)
                {
                    continue;
                }
                if (!DirectorConfig.Directs(hq.faction != null ? hq.faction.factionName : "none"))
                {
                    state.NextTick = now + 5.0; // no AI Director for this faction: no logistics
                    continue;
                }
                if (dueState == null || state.NextTick < dueState.NextTick)
                {
                    due = hq;
                    dueState = state;
                }
            }
            if (due == null)
            {
                return false;
            }
            dueState.NextTick = now + (LogisticsConfig.TickSeconds != null ? LogisticsConfig.TickSeconds.Value : 5f);
            _running = due;
            Work.Start(RunStages(due, dueState, now), PerfStage.LogisticsAssignments);
            return true;
        }

        /// <summary>
        /// The tick in stages, each named before it runs. The game goes on between two steps, so only ids and positions are kept across a
        /// yield, and what other code reads (<see cref="FactionState.Needs"/>) is replaced in one step together with its assignments.
        /// </summary>
        private static IEnumerator<PerfStage> RunStages(FactionHQ hq, FactionState state, double now)
        {
            LogisticsTuning tuning = LogisticsConfig.Tuning;
            TraceBaseOwners();
            PruneAssignments(hq, now, in tuning);
            UpdateGarrison(hq, state, now);
            if (LogisticsConfig.HoldAdReplace.Value)
            {
                yield return PerfStage.LogisticsHoldAd;
                HoldPositionTracker.Scan(hq, now, in tuning);
            }

            yield return PerfStage.LogisticsUnits;
            // Collect live friendly unit positions once per faction tick.
            RadarlessLaunchers.Clear();
            LiveSearchLaunchers.Clear();
            FriendlyAds.Clear();
            StandingAds.Clear();
            FriendlyRepairers.Clear();
            FriendlyRadars.Clear();
            FriendlyRearmers.Clear();
            FriendlyArtillery.Clear();
            OtherHeldArmor.Clear();
            CandidateScratch.Clear();
            VehicleScratch.Clear();

            foreach (PersistentID pid in hq.factionUnits)
            {
                if (!UnitRegistry.TryGetUnit(pid, out Unit unit) || unit == null || unit.disabled)
                {
                    continue;
                }
                GlobalPosition gp = unit.GlobalPosition();
                XZ pos = new XZ(gp.x, gp.z);
                GroundRole role = LogisticsCatalog.RoleOf(unit.definition);
                if (unit is GroundVehicle && (role == GroundRole.AirDefence || role == GroundRole.Radar || role == GroundRole.Armor))
                {
                    VehicleScratch.Add(pid);
                }
                bool enRoute = IsEnRoute(pid.Id);
                if (IsCutOff(unit))
                {
                    continue; // on the bottom of a pit it defends and supplies nothing
                }
                if ((role == GroundRole.AirDefence || role == GroundRole.Radar) && !enRoute)
                {
                    StandingAds.Add(new AdUnit
                    {
                        Id = pid.Id,
                        Position = pos,
                        Roles = LogisticsCatalog.AdRolesOf(unit.definition),
                        NeedsRadar = LogisticsCatalog.NeedsExternalRadar(unit.definition),
                    });
                }
                if (role == GroundRole.Repair)
                {
                    FriendlyRepairers.Add(pos);
                }
                else if (role == GroundRole.Radar)
                {
                    FriendlyRadars.Add(pos);
                }
                else if (role == GroundRole.AirDefence)
                {
                    FriendlyAds.Add(pos);
                }
                else if (role == GroundRole.LandRearm)
                {
                    FriendlyRearmers.Add(pos);
                }
                else if (role == GroundRole.Artillery)
                {
                    FriendlyArtillery.Add(pos);
                }
                else if (role == GroundRole.Armor && unit is GroundVehicle armor && armor.GetHoldPosition()
                    && !Garrison.ContainsKey(pid.Id) && !GroundRearmShuttle.IsShuttling(pid.Id))
                {
                    OtherHeldArmor.Add(pos);
                }

                if (LogisticsCatalog.NeedsExternalRadar(unit.definition))
                {
                    LiveSearchLaunchers.Add(pos);
                    if (!enRoute && unit.radar == null && HasAnyAmmo(unit))
                    {
                        RadarlessLaunchers.Add(pos);
                    }
                }
            }

            // Build ground candidates with strict exclusion checks.
            if (LogisticsConfig.GroundDispatch.Value)
            {
                CollectAssignedGround(hq);
                for (int i = 0; i < VehicleScratch.Count; i += VehiclesPerStep)
                {
                    yield return PerfStage.LogisticsVehicles;
                    AddGroundCandidates(hq, now, in tuning, i, Math.Min(i + VehiclesPerStep, VehicleScratch.Count));
                }
            }

            // Advance/assign temporary ground rearm shuttles for depleted mobile units near dropped ammo.
            yield return PerfStage.LogisticsShuttle;
            GroundRearmShuttle.TickFaction(hq, now, AssignedGroundIds, HasDryPath);

            // Rebuild current needs for this faction.
            state.NextNeeds.Clear();
            if (LogisticsConfig.StratolanceRadar.Value)
            {
                yield return PerfStage.LogisticsRadar;
                CollectStratolanceNeeds(hq, state, now, in tuning);
            }
            if (LogisticsConfig.AirbaseRepair.Value)
            {
                yield return PerfStage.LogisticsRepair;
                CollectAirbaseRepairNeeds(hq, state, now, in tuning);
            }
            yield return PerfStage.LogisticsAirbaseAd;
            AirbaseSurvey.CollectThreats(hq);
            _artilleryRange = LogisticsConfig.AirbaseArtillery.Value ? LogisticsCatalog.ArtilleryRange(hq) : 0f;
            SurveyScratch.Clear();
            foreach (Airbase ab in hq.GetAirbases())
            {
                if (ab != null && !ab.AttachedAirbase && !ab.disabled)
                {
                    SurveyScratch.Add(AirbaseKey(ab));
                }
            }
            for (int i = 0; i < SurveyScratch.Count; i++)
            {
                yield return PerfStage.LogisticsAirbaseAd;
                SurveyAirbase(hq, state, SurveyScratch[i], now, in tuning);
            }
            AirbaseSurvey.Finish(hq, now, HasCaptureTarget(state, now));
            if (LogisticsConfig.HoldAdReplace.Value)
            {
                yield return PerfStage.LogisticsHoldAd;
                CollectHoldAdNeeds(hq, state, now, in tuning);
            }
            if ((LogisticsConfig.LandSupply == null || LogisticsConfig.LandSupply.Value)
                || (LogisticsConfig.NavalSupply == null || LogisticsConfig.NavalSupply.Value))
            {
                yield return PerfStage.LogisticsAmmo;
                CollectAmmoSupplyNeeds(hq, state, now);
            }
            yield return PerfStage.LogisticsBind;
            if (LogisticsConfig.DirectorDeployments == null || LogisticsConfig.DirectorDeployments.Value)
            {
                MergeDirectorNeeds(hq, state, now);
            }

            CollectOutpostNeed(hq, state, now);

            WeighNeeds(hq, state);

            // Preserve links to already-active ground/helo tasks so we don't double-dispatch.
            List<LogisticsNeed> last = state.Needs;
            state.Needs = state.NextNeeds;
            state.NextNeeds = last;
            BindExistingAssignments(hq, state);

            // Dispatch free ground vehicles first (existing or newly depot-spawned).
            if (LogisticsConfig.GroundDispatch.Value && CandidateScratch.Count > 0)
            {
                yield return PerfStage.LogisticsDispatch;
                DispatchGroundVehicles(hq, state, now, in tuning);
            }
        }

        private const int VehiclesPerStep = 24;

        private static void CollectAssignedGround(FactionHQ hq)
        {
            AssignedGroundIds.Clear();
            for (int i = 0; i < ActiveGround.Count; i++)
            {
                if (ActiveGround[i].Hq == hq)
                {
                    AssignedGroundIds.Add(ActiveGround[i].VehicleId);
                }
            }
        }

        /// <summary>Candidates among <see cref="VehicleScratch"/>[from .. to), with strict exclusion checks.</summary>
        private static void AddGroundCandidates(FactionHQ hq, double now, in LogisticsTuning tuning, int from, int to)
        {
            for (int v = from; v < to; v++)
            {
                PersistentID pid = VehicleScratch[v];
                if (!UnitRegistry.TryGetUnit(pid, out Unit unit) || unit == null || unit.disabled || unit.NetworkHQ != hq)
                {
                    continue;
                }
                if (!(unit is GroundVehicle gv))
                {
                    continue;
                }
                if (!gv.enabled || PendingAirdrops.ContainsKey(pid.Id))
                {
                    continue; // under a parachute or on a ramp: vanilla clears its route when it lands
                }
                GroundRole role = LogisticsCatalog.RoleOf(gv.definition);
                // Wait until freshly depot-spawned vehicles clear the depot rail (~25 m).
                if (IsInsideAnyDepot(hq, gv.GlobalPosition(), 25f))
                {
                    continue;
                }
                GlobalPosition gp = gv.GlobalPosition();
                XZ pos = new XZ(gp.x, gp.z);
                bool playerCmd = gv.UnitCommand != null && gv.UnitCommand.GetCommandCached().FromPlayer;
                bool serving = false;
                if (role == GroundRole.Radar)
                {
                    serving = LogisticsCatalog.HasRegisteredTurrets(gv) || AnyWithin(pos, LiveSearchLaunchers, tuning.RadarServeExclusionMeters);
                }
                CandidateScratch.Add(new GroundCandidate
                {
                    UnitId = pid.Id,
                    Role = role,
                    Position = pos,
                    HoldPosition = gv.GetHoldPosition(),
                    PlayerCommanded = playerCmd,
                    Slung = gv.IsSlung(),
                    Mobile = LogisticsCatalog.IsMobile(gv),
                    ServingBattery = serving,
                    OnRearmTrip = ImprovedAiCompat.IsOnRearmTrip(gv),
                    AlreadyAssigned = AssignedGroundIds.Contains(pid.Id)
                        || (GroundRetryAt.TryGetValue(pid.Id, out double retryAt) && now < retryAt),
                    AdRoles = LogisticsCatalog.AdRolesOf(gv.definition),
                });
            }
        }

        private static void CollectStratolanceNeeds(FactionHQ hq, FactionState state, double now, in LogisticsTuning tuning)
        {
            if (RadarlessLaunchers.Count == 0)
            {
                return;
            }
            LogisticsPlanner.ClusterLaunchers(RadarlessLaunchers, tuning.RadarLinkRadiusMeters, BatteryScratch);
            for (int i = 0; i < BatteryScratch.Count; i++)
            {
                BatteryCluster b = BatteryScratch[i];
                // Skip if a friendly radar truck is already within linkage radius (e.g. just deploying).
                if (AnyWithin(b.Center, FriendlyRadars, tuning.RadarLinkRadiusMeters) || RadarInbound(hq, b.Center))
                {
                    continue;
                }
                state.NextNeeds.Add(new LogisticsNeed
                {
                    Id = _nextNeedId++,
                    Kind = LogisticsNeedKind.StratolanceRadar,
                    RequiredCargo = CargoKind.Radar,
                    RequiredGround = GroundRole.Radar,
                    Position = b.Center,
                    Priority = LogisticsPlanner.ComputePriority(LogisticsNeedKind.StratolanceRadar, b.LauncherCount),
                    DesiredCount = 1,
                    CoveredCount = 0,
                    AnchorKey = "sl_" + ((int)b.Center.X / 200) + "_" + ((int)b.Center.Z / 200),
                    CreatedAt = now,
                    HoldOnDrop = true,
                });
            }
        }

        /// <summary>True when a transport brings a radar near <paramref name="pos"/>, e.g. the launchers of a mixed load came out first.</summary>
        private static bool RadarInbound(FactionHQ hq, XZ pos)
        {
            for (int i = 0; i < ActiveHelos.Count; i++)
            {
                HeloTask t = ActiveHelos[i];
                if (t.Hq == hq && !t.Delivered && t.Kind != LogisticsNeedKind.StratolanceRadar && t.Kinds.Carries(CargoKind.Radar)
                    && XZ.Distance(new XZ(t.TargetPos.x, t.TargetPos.z), pos) <= 1500.0)
                {
                    return true;
                }
            }
            return false;
        }

        private static void CollectAirbaseRepairNeeds(FactionHQ hq, FactionState state, double now, in LogisticsTuning tuning)
        {
            AirbaseDamageScratch.Clear();
            List<Unit> needingRepair = UnitsNeedingRepairRef != null ? UnitsNeedingRepairRef(hq) : null;
            if (needingRepair != null)
            {
                for (int i = 0; i < needingRepair.Count; i++)
                {
                    Unit u = needingRepair[i];
                    if (u == null || !(u is Building b) || !b.needsRepair)
                    {
                        continue;
                    }
                    Airbase ab = b.GetAirbase();
                    if (ab == null || ab.AttachedAirbase || ab.CurrentHQ != hq)
                    {
                        continue;
                    }
                    AirbaseDamageScratch.TryGetValue(ab, out var counts);
                    if (u.disabled)
                    {
                        counts.destroyed++;
                    }
                    else
                    {
                        counts.damaged++;
                    }
                    AirbaseDamageScratch[ab] = counts;
                }
            }
            else
            {
                // Fallback: scan owned airbases directly.
                foreach (Airbase ab in hq.GetAirbases())
                {
                    if (ab == null || ab.AttachedAirbase || ab.buildings == null)
                    {
                        continue;
                    }
                    int dmg = 0;
                    int dst = 0;
                    for (int i = 0; i < ab.buildings.Count; i++)
                    {
                        Building b = ab.buildings[i];
                        if (b != null && b.needsRepair)
                        {
                            if (b.disabled) dst++;
                            else dmg++;
                        }
                    }
                    if (dmg > 0 || dst > 0)
                    {
                        AirbaseDamageScratch[ab] = (dmg, dst);
                    }
                }
            }

            foreach (var kv in AirbaseDamageScratch)
            {
                Airbase ab = kv.Key;
                int desired = LogisticsPlanner.DesiredJackknives(kv.Value.damaged, kv.Value.destroyed, tuning.MaxJackknivesPerAirbase);
                if (desired <= 0)
                {
                    continue;
                }
                XZ center = AirbasePos(ab);
                int existing = CountWithin(center, FriendlyRepairers, 1100f);
                if (existing >= desired)
                {
                    continue;
                }
                state.NextNeeds.Add(new LogisticsNeed
                {
                    Id = _nextNeedId++,
                    Kind = LogisticsNeedKind.AirbaseRepair,
                    RequiredCargo = CargoKind.Repair,
                    RequiredGround = GroundRole.Other,
                    Position = center,
                    Priority = LogisticsPlanner.ComputePriority(LogisticsNeedKind.AirbaseRepair, kv.Value.damaged + kv.Value.destroyed * 2),
                    DesiredCount = desired,
                    CoveredCount = existing,
                    AnchorKey = "rep_" + AirbaseKey(ab),
                    CreatedAt = now,
                    HoldOnDrop = true, // Prevents GroundVehicle.CheckObstacles from sending Jackknife to enemy objectives; Repairer still drives it to damaged buildings
                });
            }
        }

        private const int MaxAirPerAirbase = 2;
        private const float UpgradeMaxPressure = 0.3f;

        /// <summary>Surveys one airbase and adds one air-defence need per missing role.</summary>
        private static void SurveyAirbase(FactionHQ hq, FactionState state, string key, double now, in LogisticsTuning tuning)
        {
            if (!TryGetOwnAirbase(hq, key, out Airbase ab))
            {
                return; // lost since the tick began
            }
            XZ center = AirbasePos(ab);
            AirbaseSurvey.BaseInfo info = AirbaseSurvey.Assess(hq, ab, key, center, StandingAds, FriendlyRearmers, FriendlyRepairers,
                FriendlyArtillery, now, in tuning);
            if (WantsArtillery(hq, info) && info.InboundAir < MaxAirPerAirbase)
            {
                state.NextNeeds.Add(new LogisticsNeed
                {
                    Id = _nextNeedId++,
                    Kind = LogisticsNeedKind.AirbaseArtillery,
                    RequiredCargo = CargoKind.Artillery,
                    RequiredGround = GroundRole.Other,
                    Position = LogisticsPlanner.ComputePerimeterSpot(center, FriendlyAds, 450f, 12),
                    Priority = LogisticsPlanner.ComputePriority(LogisticsNeedKind.AirbaseArtillery, 1),
                    DesiredCount = 1,
                    AnchorKey = "arty_" + key,
                    CreatedAt = now,
                    HoldOnDrop = true,
                    MinRange = info.NearestTarget,
                });
            }
            if (!LogisticsConfig.AirbaseAd.Value || info.Wanted.Total == 0)
            {
                return;
            }
            LogisticsStance stance = AirbaseSurvey.StanceOf(hq);
            bool airFull = info.InboundAir >= MaxAirPerAirbase;
            if (info.Barren)
            {
                if (!airFull || !info.GroundOnTheWay)
                {
                    AddAirbaseAdNeed(hq, state, info, AdRole.None, 1, upgrade: false, airFull, stance, now);
                }
                return;
            }
            if (info.Missing.Total > 0)
            {
                AddAirbaseAdNeed(hq, state, info, AdRole.Intercept, info.Missing.Intercept, upgrade: false, airFull, stance, now);
                AddAirbaseAdNeed(hq, state, info, AdRole.Mid, info.Missing.Mid, upgrade: false, airFull, stance, now);
                AddAirbaseAdNeed(hq, state, info, AdRole.Long, info.Missing.Long, upgrade: false, airFull, stance, now);
                return;
            }
            // Everything covered: a calm airbase with a runway may get a Stratolance battery on top of what it has.
            if (stance != LogisticsStance.Defensive && info.Importance != BaseImportance.Helibase && !info.HasBattery
                && info.RadarlessLaunchers == 0 && info.InboundAir == 0 && info.Pressure < UpgradeMaxPressure)
            {
                AddAirbaseAdNeed(hq, state, info, AdRole.Long, 1, upgrade: true, airFull: false, stance, now);
            }
        }

        /// <summary>One artillery vehicle for an airbase that is safe itself and has a known target in range, never on the defensive.</summary>
        private static bool WantsArtillery(FactionHQ hq, AirbaseSurvey.BaseInfo info)
        {
            return !info.HasArtillery && !info.Barren && info.Pressure < UpgradeMaxPressure && info.NearestTarget <= _artilleryRange * 0.9f
                && AirbaseSurvey.StanceOf(hq) != LogisticsStance.Defensive;
        }

        /// <summary>
        /// The spot with the best view towards the enemy (<see cref="ViewFrom"/>). Without the terrain map or an enemy airbase the one farthest
        /// from the air defence that stands there; not one below a cliff (tracker #128).
        /// </summary>
        private static XZ PerimeterSpot(FactionHQ hq, XZ center, float ring)
        {
            Func<XZ, float> view = ViewFrom(hq, center);
            if (view != null && LogisticsPlanner.TryComputeViewSpot(center, FriendlyAds, ring, p => IsFreeGround(hq, p, center), view, out XZ seeing))
            {
                return seeing;
            }
            XZ spot = LogisticsPlanner.ComputePerimeterSpot(center, FriendlyAds, ring, 12);
            return !DropGround.IsReachable(CargoRun.GroundOrNull, spot, center) && LogisticsPlanner.TryComputeFreePerimeterSpot(center, FriendlyAds, ring,
                p => DropGround.IsReachable(CargoRun.GroundOrNull, p, center), out XZ free) ? free : spot;
        }

        /// <summary>
        /// AV1: share of the low airspace towards the nearest enemy airbase that is seen from a spot; null = no terrain map, no such airbase or
        /// switched off. Kept per spot (10 m) and enemy airbase: the ground does not change, and the needs are drawn up every few seconds.
        /// </summary>
        private static Func<XZ, float> ViewFrom(FactionHQ hq, XZ center)
        {
            if (!TerrainMap.IsReady || LogisticsConfig.AdTerrainView == null || !LogisticsConfig.AdTerrainView.Value)
            {
                return null;
            }
            double nearest = double.MaxValue;
            XZ enemy = default;
            foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
            {
                if (ab == null || ab.center == null || ab.disabled || ab.AttachedAirbase || ab.CurrentHQ == null || ab.CurrentHQ == hq)
                {
                    continue;
                }
                double d = XZ.Distance(AirbasePos(ab), center);
                if (d < nearest)
                {
                    nearest = d;
                    enemy = AirbasePos(ab);
                }
            }
            if (nearest == double.MaxValue)
            {
                return null;
            }
            return p =>
            {
                var key = ((int)Math.Round(p.X / 10.0), (int)Math.Round(p.Z / 10.0), (int)Math.Round(enemy.X / 10.0), (int)Math.Round(enemy.Z / 10.0));
                if (!SpotViews.TryGetValue(key, out float v))
                {
                    if (SpotViews.Count >= MaxSpotViews)
                    {
                        SpotViews.Clear();
                    }
                    SpotViews[key] = v = OutpostPlanner.View(TerrainMap.GroundAt, p, enemy);
                }
                return v;
            };
        }

        /// <summary>One trace line when the spot for this need is new or has moved; `dist` = distance from the airbase.</summary>
        private static void TraceSpot(FactionHQ hq, string anchor, XZ center, XZ spot)
        {
            if (LastSpots.TryGetValue(anchor, out XZ before) && XZ.Distance(before, spot) < 30.0)
            {
                return;
            }
            LastSpots[anchor] = spot;
            Func<XZ, float> view = ViewFrom(hq, center);
            if (view != null)
            {
                TraceLogistics(hq, "ad_spot", "view_" + view(spot).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), 0, 0, spot,
                    (float)XZ.Distance(spot, center), 0f, FriendlyAds.Count);
            }
        }

        private const int MaxSpotViews = 8192;
        private static readonly Dictionary<(int, int, int, int), float> SpotViews = new Dictionary<(int, int, int, int), float>();
        private static readonly Dictionary<string, XZ> LastSpots = new Dictionary<string, XZ>();

        private static void AddAirbaseAdNeed(FactionHQ hq, FactionState state, AirbaseSurvey.BaseInfo info, AdRole role, int missing, bool upgrade,
            bool airFull, LogisticsStance stance, double now)
        {
            if (missing <= 0)
            {
                return;
            }
            bool barren = info.Barren && !upgrade;
            // One perimeter spot per role, so that vehicles sent at the same time do not meet on one point.
            float ring = LogisticsPlanner.AdRingMeters(role);
            string anchor = LogisticsPlanner.AirbaseAdKey(info.Key, role, upgrade);
            bool atRadar = role == AdRole.Long && info.HasRadar;
            XZ place = atRadar ? LogisticsPlanner.ComputePerimeterSpot(info.RadarPos, FriendlyAds, 120f, 12) : PerimeterSpot(hq, info.Center, ring);
            if (!atRadar)
            {
                TraceSpot(hq, anchor, info.Center, place);
            }
            state.NextNeeds.Add(new LogisticsNeed
            {
                Id = _nextNeedId++,
                Kind = LogisticsNeedKind.AirbaseAd,
                RequiredCargo = CargoKind.AirDefence,
                RequiredGround = upgrade || (barren && info.GroundOnTheWay) ? GroundRole.Other : GroundRole.AirDefence,
                Position = place,
                Priority = AirbaseAssessment.AdPriority(role, barren, upgrade, info.Importance, info.Pressure, stance),
                DesiredCount = missing,
                CoveredCount = 0,
                AnchorKey = anchor,
                CreatedAt = now,
                HoldOnDrop = true,
                Role = role,
                Upgrade = upgrade,
                GroundOnly = airFull,
            });
        }

        private static bool TryGetOwnAirbase(FactionHQ hq, string key, out Airbase airbase)
        {
            if (FactionRegistry.airbaseLookup.TryGetValue(key, out airbase) && airbase != null)
            {
                return airbase.CurrentHQ == hq && !airbase.disabled;
            }
            // Not every airbase is registered under its unique name.
            foreach (Airbase ab in hq.GetAirbases())
            {
                if (ab != null && !ab.disabled && string.Equals(AirbaseKey(ab), key, StringComparison.Ordinal))
                {
                    airbase = ab;
                    return true;
                }
            }
            airbase = null;
            return false;
        }

        private static bool HasCaptureTarget(FactionState state, double now)
        {
            for (int i = 0; i < state.DirectorNeeds.Count; i++)
            {
                if (state.DirectorNeeds[i].Need.Kind == LogisticsNeedKind.AirbaseCapture && now <= state.DirectorNeeds[i].ExpiresAt)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Everything on its way to one airbase.</summary>
        internal struct InboundLoad
        {
            public AdCounts All;
            /// <summary>What arrives soon: helicopters and vehicles close by, not planes.</summary>
            public AdCounts Soon;
            /// <summary>Vehicles that are within the airbase's radius already and drive to their spot; not launchers that need a radar.</summary>
            public AdCounts Near;
            public CargoMask Cargo;
            public bool Battery;
            public int Helos;
            public int Planes;
            public int GroundVehicles;
        }

        public static void InboundTo(FactionHQ hq, string airbaseKey, XZ center, float radius, float soonMeters, out InboundLoad load)
        {
            load = default;
            for (int i = 0; i < ActiveHelos.Count; i++)
            {
                HeloTask t = ActiveHelos[i];
                if (t.Hq != hq || t.Delivered || (!string.Equals(LogisticsPlanner.AirbaseKeyOf(t.Kind, t.AnchorKey), airbaseKey, StringComparison.Ordinal)
                    && XZ.Distance(new XZ(t.TargetPos.x, t.TargetPos.z), center) > radius))
                {
                    continue;
                }
                load.All += t.Load;
                load.Cargo |= t.Kinds;
                load.Battery |= t.Battery;
                if (t.IsPlane)
                {
                    load.Planes++;
                }
                else
                {
                    load.Helos++;
                    load.Soon += t.Load;
                }
            }
            for (int i = 0; i < ActiveGround.Count; i++)
            {
                GroundTask g = ActiveGround[i];
                if (g.Hq != hq || XZ.Distance(new XZ(g.TargetPos.x, g.TargetPos.z), center) > radius
                    || !UnitRegistry.TryGetUnit(new PersistentID { Id = g.VehicleId }, out Unit u) || u == null || u.disabled)
                {
                    continue;
                }
                AdRole roles = LogisticsCatalog.AdRolesOf(u.definition);
                load.Cargo |= VehicleRoles.MaskOf(LogisticsCatalog.CargoKindOf(u.definition));
                bool needsRadar = LogisticsCatalog.NeedsExternalRadar(u.definition);
                load.Battery |= needsRadar;
                load.All.Add(roles);
                GlobalPosition at = u.GlobalPosition();
                if (!needsRadar && XZ.Distance(new XZ(at.x, at.z), center) <= radius)
                {
                    load.Near.Add(roles);
                }
                if ((roles & (AdRole.Intercept | AdRole.Mid | AdRole.Long)) != 0)
                {
                    load.GroundVehicles++;
                    if (FastMath.Distance(at, g.TargetPos) <= soonMeters)
                    {
                        load.Soon.Add(roles);
                    }
                }
            }
        }

        private static void CollectHoldAdNeeds(FactionHQ hq, FactionState state, double now, in LogisticsTuning tuning)
        {
            List<HoldAdSlot> slots = HoldPositionTracker.SlotsOf(hq);
            if (slots == null || slots.Count == 0)
            {
                return;
            }
            for (int i = slots.Count - 1; i >= 0; i--)
            {
                HoldAdSlot slot = slots[i];
                if (IsAtOutpost(hq, slot.Position))
                {
                    continue;
                }
                bool covered = AnyWithin(slot.Position, FriendlyAds, tuning.HoldSlotCoverRadiusMeters);
                if (covered)
                {
                    HoldPositionTracker.MarkCovered(hq, slot.SlotId);
                    continue;
                }
                bool enemyClose = IsEnemyGroundNear(hq, slot.Position, tuning.HoldAdEnemyClearMeters);
                if (!LogisticsPlanner.ShouldReplaceHoldSlot(in slot, now, in tuning, enemyClose, covered))
                {
                    continue;
                }
                state.NextNeeds.Add(new LogisticsNeed
                {
                    Id = slot.SlotId, // reuse slot id for HoldAdReplace tracking
                    Kind = LogisticsNeedKind.HoldAdReplace,
                    RequiredCargo = CargoKind.AirDefence,
                    RequiredGround = GroundRole.AirDefence,
                    Position = slot.Position,
                    Priority = LogisticsPlanner.ComputePriority(LogisticsNeedKind.HoldAdReplace, 1),
                    DesiredCount = 1,
                    CoveredCount = 0,
                    AnchorKey = "hold_" + slot.SlotId,
                    CreatedAt = now,
                    HoldOnDrop = true,
                });
            }
        }

        private static void CollectAmmoSupplyNeeds(FactionHQ hq, FactionState state, double now)
        {
            RearmMissionController rmc = hq.RearmMissionController;
            if (rmc == null || rmc.UnitsNeedingRearm == null || rmc.UnitsNeedingRearm.Count == 0)
            {
                return;
            }
            bool wantLand = LogisticsConfig.LandSupply == null || LogisticsConfig.LandSupply.Value;
            bool wantNaval = LogisticsConfig.NavalSupply == null || LogisticsConfig.NavalSupply.Value;

            for (int i = 0; i < rmc.UnitsNeedingRearm.Count; i++)
            {
                Unit u = rmc.UnitsNeedingRearm[i];
                if (u == null || u.disabled || u is Aircraft || u.NetworkHQ != hq)
                {
                    continue;
                }
                if (HasActiveRearmTruckMission(rmc, u))
                {
                    continue;
                }
                float missing = u.GetAmmoValue().Missing;
                GlobalPosition gp = u.GlobalPosition();
                XZ pos = new XZ(gp.x, gp.z);

                if (u is Ship)
                {
                    if (!wantNaval || missing < 5f)
                    {
                        continue;
                    }
                    int urgency = Math.Max(1, Math.Min(6, (int)(missing / 12f) + 1));
                    state.NextNeeds.Add(new LogisticsNeed
                    {
                        Id = _nextNeedId++,
                        Kind = LogisticsNeedKind.NavalSupply,
                        RequiredCargo = CargoKind.NavalSupply,
                        RequiredGround = GroundRole.Other,
                        Position = pos,
                        Priority = LogisticsPlanner.ComputePriority(LogisticsNeedKind.NavalSupply, urgency),
                        DesiredCount = missing >= 40f ? 2 : 1,
                        CoveredCount = 0,
                        AnchorKey = "nsup_" + u.persistentID.Id,
                        CreatedAt = now,
                        HoldOnDrop = false,
                        TargetUnitId = u.persistentID.Id,
                        OverWater = true,
                    });
                }
                else if (u is GroundVehicle)
                {
                    if (!wantLand || missing < 2f || AnyWithin(pos, FriendlyRearmers, 250f)
                        || GroundRearmShuttle.IsShuttling(u.persistentID.Id) || !HasStood(u, now))
                    {
                        continue;
                    }
                    int urgency = Math.Max(1, Math.Min(6, (int)(missing / 6f) + 1));
                    state.NextNeeds.Add(new LogisticsNeed
                    {
                        Id = _nextNeedId++,
                        Kind = LogisticsNeedKind.LandSupply,
                        RequiredCargo = CargoKind.LandSupply,
                        RequiredGround = GroundRole.Other,
                        Position = pos,
                        Priority = LogisticsPlanner.ComputePriority(LogisticsNeedKind.LandSupply, urgency),
                        DesiredCount = 1,
                        CoveredCount = 0,
                        AnchorKey = "lsup_" + u.persistentID.Id,
                        CreatedAt = now,
                        HoldOnDrop = false,
                        TargetUnitId = u.persistentID.Id,
                    });
                }
            }
        }

        private static bool HasActiveRearmTruckMission(RearmMissionController rmc, Unit requester)
        {
            if (rmc.RearmersWithMissions == null)
            {
                return false;
            }
            for (int i = 0; i < rmc.RearmersWithMissions.Count; i++)
            {
                if (ReferenceEquals(rmc.RearmersWithMissions[i].RequesterUnit, requester))
                {
                    return true;
                }
            }
            return false;
        }

        private static void MergeDirectorNeeds(FactionHQ hq, FactionState state, double now)
        {
            for (int i = state.DirectorNeeds.Count - 1; i >= 0; i--)
            {
                DirectorNeedEntry entry = state.DirectorNeeds[i];
                if (now > entry.ExpiresAt)
                {
                    TraceCapture(hq, state, in entry.Need, "gone");
                    state.DirectorNeeds.RemoveAt(i);
                    continue;
                }
                LogisticsNeed n = entry.Need;
                if (IsBaseLost(hq, n.Kind, n.AnchorKey))
                {
                    // The request outlives the airbase by up to 45 s: every tick sent a vehicle there and called it back on the next.
                    state.DirectorNeeds.RemoveAt(i);
                    continue;
                }
                if (n.Kind == LogisticsNeedKind.ForwardAd && AnyWithin(n.Position, FriendlyAds, 1200f))
                {
                    continue;
                }
                if (n.Kind == LogisticsNeedKind.AirbaseCapture)
                {
                    if (FactionRegistry.airbaseLookup.TryGetValue(n.AnchorKey.Substring(CapturePrefix.Length), out Airbase target)
                        && target != null && target.CurrentHQ == hq)
                    {
                        // Taken meanwhile, by a player or by ground troops; the request would live on for up to 45 s.
                        TraceCapture(hq, state, in n, "gone");
                        state.DirectorNeeds.RemoveAt(i);
                        continue;
                    }
                    // One operation at a time, and only while the own airbases can do without it.
                    string hold = CaptureRunning(hq) ? "running"
                        : now < state.CaptureRetryAt ? "retry"
                        : !CaptureMath.Allowed(AirbaseSurvey.StanceOf(hq), n.EasyCapture) ? "stance" : null;
                    TraceCapture(hq, state, in n, hold);
                    if (hold != null)
                    {
                        continue;
                    }
                }
                if (n.Kind == LogisticsNeedKind.BaseGarrison)
                {
                    int own = 0;
                    foreach (var kv in Garrison)
                    {
                        if (kv.Value.Hq == hq && string.Equals(kv.Value.AnchorKey, n.AnchorKey, StringComparison.Ordinal))
                        {
                            own++;
                        }
                    }
                    n.CoveredCount = LogisticsPlanner.CountGarrison(own, n.Position, OtherHeldArmor);
                }
                state.NextNeeds.Add(n);
            }
        }

        /// <summary>
        /// Every need of this tick, whoever saw it, gets its place in the director's view of the war. Once per tick, before the needs are
        /// published, so road and air deliveries follow the same order.
        /// </summary>
        private static void WeighNeeds(FactionHQ hq, FactionState state)
        {
            LogisticsPicture picture = FactionDirector.LogisticsPictureOf(hq);
            state.NextWeights.Clear();
            for (int i = 0; i < state.NextNeeds.Count; i++)
            {
                LogisticsNeed n = state.NextNeeds[i];
                AirbaseSurvey.BaseInfo info = AirbaseSurvey.Get(hq, LogisticsPlanner.AirbaseKeyOf(n.Kind, n.AnchorKey));
                n.Weight = LogisticsPriorities.Weigh(in n, picture, info != null ? info.Pressure : 0f);
                n.BasePriority = n.Priority;
                n.Priority = LogisticsPriorities.Apply(n.Priority, n.Weight.Factor);
                state.NextNeeds[i] = n;
                string text = n.Weight.Describe();
                if (n.AnchorKey == null)
                {
                    continue;
                }
                state.Weights.TryGetValue(n.AnchorKey, out string before);
                if (!string.Equals(before ?? "", text, StringComparison.Ordinal))
                {
                    TraceWeight(hq, in n, 0);
                }
                if (text.Length > 0)
                {
                    state.NextWeights[n.AnchorKey] = text;
                }
            }
            Dictionary<string, string> old = state.Weights;
            state.Weights = state.NextWeights;
            state.NextWeights = old;
        }

        /// <summary>True when the need belongs to an airbase that enemy vehicles are about to take.</summary>
        private static bool IsBaseFalling(FactionHQ hq, in LogisticsNeed n)
        {
            LogisticsPicture picture = FactionDirector.LogisticsPictureOf(hq);
            return picture != null && picture.TryGetBase(LogisticsPlanner.AirbaseKeyOf(n.Kind, n.AnchorKey), out BaseSituation b) && b.Falling;
        }

        /// <summary><c>need_weight</c>: the weight changed (<paramref name="unitId"/> 0) or a delivery left with it.</summary>
        private static void TraceWeight(FactionHQ hq, in LogisticsNeed n, uint unitId)
        {
            string text = n.Weight.Describe();
            TraceLogistics(hq, "need_weight", n.Kind + " " + (text.Length > 0 ? text : "x1"), n.Id, unitId, n.Position, 0f, n.Priority, 1);
        }

        /// <summary>
        /// <c>capture_open</c>: the request may be flown; <c>capture_hold</c>: why not (<c>stance</c>, <c>retry</c>, <c>running</c>, or
        /// <c>gone</c> = no longer asked for). Only when it changes; <c>count</c> 1 = easy target.
        /// </summary>
        private static void TraceCapture(FactionHQ hq, FactionState state, in LogisticsNeed n, string hold)
        {
            if (n.Kind != LogisticsNeedKind.AirbaseCapture || n.AnchorKey == null)
            {
                return;
            }
            string text = n.AnchorKey.Substring(CapturePrefix.Length) + ":" + (hold ?? AirbaseSurvey.StanceOf(hq).ToString())
                + (n.EasyCapture ? ":easy" : "");
            if (state.CaptureTraces.TryGetValue(n.AnchorKey, out string before) && string.Equals(before, text, StringComparison.Ordinal))
            {
                return;
            }
            if (hold == "gone")
            {
                state.CaptureTraces.Remove(n.AnchorKey);
            }
            else
            {
                state.CaptureTraces[n.AnchorKey] = text;
            }
            TraceLogistics(hq, hold == null ? "capture_open" : "capture_hold", text, n.Id, 0, n.Position, 0f, n.Priority, n.EasyCapture ? 1 : 0);
        }

        private static bool CaptureRunning(FactionHQ hq)
        {
            for (int i = 0; i < ActiveHelos.Count; i++)
            {
                if (ActiveHelos[i].Hq == hq && ActiveHelos[i].Kind == LogisticsNeedKind.AirbaseCapture && !ActiveHelos[i].Delivered)
                {
                    return true;
                }
            }
            return false;
        }

        private static void DelayCapture(FactionHQ hq, double seconds)
        {
            if (hq != null && States.TryGetValue(hq, out FactionState state))
            {
                state.CaptureRetryAt = Math.Max(state.CaptureRetryAt, Time.timeSinceLevelLoad + seconds);
            }
        }

        /// <summary>Records armor sent or delivered for a <c>BaseGarrison</c> request, so it is counted and later released.</summary>
        public static void RegisterGarrison(FactionHQ hq, LogisticsNeedKind kind, string anchorKey, GroundVehicle gv)
        {
            if (kind != LogisticsNeedKind.BaseGarrison || hq == null || string.IsNullOrEmpty(anchorKey) || gv == null
                || LogisticsCatalog.RoleOf(gv.definition) != GroundRole.Armor)
            {
                return;
            }
            Garrison[gv.persistentID.Id] = new GarrisonEntry { Hq = hq, AnchorKey = anchorKey };
        }

        /// <summary>
        /// Drops garrison vehicles that died or were taken by a player, and gives the others back to vanilla control
        /// once the director has stopped asking for the garrison (threat gone or airbase lost).
        /// </summary>
        private static void UpdateGarrison(FactionHQ hq, FactionState state, double now)
        {
            GarrisonScratch.Clear();
            foreach (var kv in Garrison)
            {
                if (kv.Value.Hq == hq)
                {
                    GarrisonScratch.Add(kv.Key);
                }
            }
            for (int i = 0; i < GarrisonScratch.Count; i++)
            {
                uint id = GarrisonScratch[i];
                if (!UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit u) || !(u is GroundVehicle gv) || gv.disabled
                    || gv.NetworkHQ != hq || gv.GetHoldOrderedByPlayer()
                    || (gv.UnitCommand != null && gv.UnitCommand.GetCommandCached().FromPlayer))
                {
                    Garrison.Remove(id);
                    continue;
                }
                if (IsRequested(state, Garrison[id].AnchorKey, now) || GroundRearmShuttle.IsShuttling(id))
                {
                    continue; // a shuttle restores the hold flag when it ends: release after that
                }
                Garrison.Remove(id);
                for (int g = ActiveGround.Count - 1; g >= 0; g--)
                {
                    if (ActiveGround[g].VehicleId == id)
                    {
                        ActiveGround.RemoveAt(g);
                    }
                }
                gv.SetHoldPosition(false);
                GlobalPosition gp = gv.GlobalPosition();
                TraceLogistics(hq, "garrison_release", LogisticsNeedKind.BaseGarrison.ToString(), 0, id, new XZ(gp.x, gp.z), 0f, 0f, 1);
            }
        }

        private static bool IsRequested(FactionState state, string anchorKey, double now)
        {
            for (int i = 0; i < state.DirectorNeeds.Count; i++)
            {
                DirectorNeedEntry entry = state.DirectorNeeds[i];
                if (now <= entry.ExpiresAt && string.Equals(entry.Need.AnchorKey, anchorKey, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static void BindExistingAssignments(FactionHQ hq, FactionState state)
        {
            for (int i = 0; i < state.Needs.Count; i++)
            {
                LogisticsNeed n = state.Needs[i];
                if (n.Kind == LogisticsNeedKind.AirbaseAd)
                {
                    continue; // the survey has already taken off what is on its way
                }
                for (int g = 0; g < ActiveGround.Count; g++)
                {
                    GroundTask gt = ActiveGround[g];
                    if (gt.Hq == hq && LogisticsPlanner.AssignmentCoversNeed(gt.Kind, gt.AnchorKey, n.Kind, n.AnchorKey,
                        XZ.Distance(new XZ(gt.TargetPos.x, gt.TargetPos.z), n.Position), 500f))
                    {
                        n.AssignedGroundId = gt.VehicleId;
                        break;
                    }
                }
                for (int h = 0; h < ActiveHelos.Count; h++)
                {
                    HeloTask ht = ActiveHelos[h];
                    if (ht.Hq == hq && !ht.Delivered && LogisticsPlanner.AssignmentCoversNeed(ht.Kind, ht.AnchorKey, n.Kind, n.AnchorKey,
                        XZ.Distance(new XZ(ht.TargetPos.x, ht.TargetPos.z), n.Position), 600f))
                    {
                        // Preserve sentinel 1u while a spawned transport is still queued in a hangar (AircraftId == 0)
                        // so it is not double-dispatched on the next 5s tick.
                        n.AssignedHeloId = ht.AircraftId != 0 ? ht.AircraftId : 1u;
                        break;
                    }
                }
                state.Needs[i] = n;
            }
        }

        /// <summary>True while <paramref name="vehicleId"/> drives to its logistics spot (it is on hold only so that vanilla does not redirect it).</summary>
        public static bool IsEnRoute(uint vehicleId)
        {
            for (int i = 0; i < ActiveGround.Count; i++)
            {
                if (ActiveGround[i].VehicleId == vehicleId)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Sends a delivered vehicle to its spot, on hold so that vanilla does not redirect it. The hold also clears the old route: vanilla
        /// ignores an order to the point it already has. Where no road leads there, or only a long detour, it drives straight across dry
        /// ground. Returns the metres it has to drive.
        /// </summary>
        private static float OrderDelivery(GroundVehicle gv, GlobalPosition target)
        {
            gv.SetHoldPosition(true);
            gv.UnitCommand?.SetDestination(target, playerCommand: false);
            GlobalPosition pos = gv.GlobalPosition();
            float straight = FastMath.Distance(pos, target);
            RoadReach.SetTarget(target);
            float road = Mathf.Max(RoadReach.MetersFrom(pos), RoadReach.RouteMeters(PathfinderRef?.Invoke(gv), pos, target));
            if (PathfinderRef != null
                && LogisticsPlanner.DrivesCrossCountry(straight, road, HasDryPath(new XZ(pos.x, pos.z), new XZ(target.x, target.z)) && HasWay(pos, target)))
            {
                PathfinderRef(gv)?.Shortcut(target);
                TraceLogistics(gv.NetworkHQ, "ground_shortcut", float.IsPositiveInfinity(road) ? "no_road" : "detour", 0, gv.persistentID.Id,
                    new XZ(target.x, target.z), float.IsPositiveInfinity(road) ? straight : road, 0f, 1);
                return straight;
            }
            return float.IsPositiveInfinity(road) ? straight : road;
        }

        /// <summary>A few hundred metres across open ground, then hold (test missions).</summary>
        internal static void DriveStraight(GroundVehicle gv, GlobalPosition target)
        {
            gv.SetHoldPosition(true);
            gv.UnitCommand?.SetDestination(target, playerCommand: false);
            if (PathfinderRef != null)
            {
                PathfinderRef(gv)?.Shortcut(target);
            }
        }

        private static GlobalPosition OnGround(XZ p)
        {
            float y = TerrainMap.Grid != null ? TerrainMap.Grid.SampleHeight((float)p.X, (float)p.Z) : 0f;
            return new GlobalPosition((float)p.X, y, (float)p.Z);
        }

        /// <summary>
        /// True for delivered air defence that was stranded away from its spot. It still fights from there, but the place is no
        /// air-defence site. A player's hold order makes it one.
        /// </summary>
        public static bool IsStray(uint vehicleId)
        {
            return Strays.Contains(vehicleId);
        }

        private static void MarkStray(GroundVehicle gv, float distance)
        {
            if (LogisticsPlanner.IsStrayHold(distance) && LogisticsCatalog.RoleOf(gv.definition) == GroundRole.AirDefence)
            {
                Strays.Add(gv.persistentID.Id);
            }
        }

        private static bool IsNoLongerStray(uint id)
        {
            return !UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit u) || !(u is GroundVehicle gv) || gv.disabled
                || gv.GetHoldOrderedByPlayer();
        }

        private static void DispatchGroundVehicles(FactionHQ hq, FactionState state, double now, in LogisticsTuning tuning)
        {
            // Sort highest priority first (simple insertion order is tiny, N <= ~16).
            state.Needs.Sort((a, b) => b.Priority.CompareTo(a.Priority));
            for (int i = 0; i < state.Needs.Count; i++)
            {
                LogisticsNeed n = state.Needs[i];
                if (n.Deficit <= 0 || n.HasActiveAssignment || n.RequiredGround == GroundRole.Other || IsBaseLost(hq, n.Kind, n.AnchorKey))
                {
                    continue;
                }
                GlobalPosition dest = OffTaxiways(hq, n.Kind, ResolveDryPoint(n.Position, n.Kind == LogisticsNeedKind.StratolanceRadar ? 60f : 120f));
                RoadReach.SetTarget(dest);
                XZ destXz = new XZ(dest.x, dest.z);
                int idx = LogisticsPlanner.PickGroundCandidate(in n, CandidateScratch, tuning.MaxGroundDriveMeters, out float road,
                    g => IsTooFar(g.UnitId, n.Id, now) || !HasDryPath(g.Position, destXz) ? float.PositiveInfinity
                        : LogisticsPlanner.FreeVehicleDrive((float)XZ.Distance(g.Position, destXz), RoadReach.MetersFrom(OnGround(g.Position)), true));
                if (idx < 0)
                {
                    continue;
                }
                GroundCandidate c = CandidateScratch[idx];
                float dist = (float)XZ.Distance(c.Position, n.Position);
                if (!UnitRegistry.TryGetUnit(new PersistentID { Id = c.UnitId }, out Unit unit) || !(unit is GroundVehicle gv) || gv.disabled)
                {
                    continue;
                }
                float route = LogisticsPlanner.FreeVehicleDrive(dist, Mathf.Max(road, RoadReach.PlannedMeters(gv, dest)), true);
                if (route > tuning.MaxGroundDriveMeters)
                {
                    TooFarUntil[(c.UnitId, n.Id)] = now + LogisticsPlanner.GroundRetryCooldownSeconds;
                    TraceLogistics(hq, "ground_too_far", n.Kind.ToString(), n.Id, c.UnitId, n.Position, route, n.Priority, n.Deficit, dist);
                    continue; // another vehicle in the next tick, or a transport
                }
                float drive = OrderDelivery(gv, dest);
                c.AlreadyAssigned = true;
                CandidateScratch[idx] = c;
                n.AssignedGroundId = c.UnitId;
                state.Needs[i] = n;

                ActiveGround.Add(new GroundTask
                {
                    Hq = hq,
                    NeedId = n.Id,
                    AnchorKey = n.AnchorKey,
                    Kind = n.Kind,
                    VehicleId = c.UnitId,
                    TargetPos = dest,
                    SlotId = n.Kind == LogisticsNeedKind.HoldAdReplace ? n.Id : 0,
                    AssignedAt = now,
                    CommandSent = true,
                    StartDistance = drive,
                    LastProgressPos = gv.GlobalPosition(),
                    LastProgressAt = now,
                    ReleaseOnFail = true,
                });
                RegisterGarrison(hq, n.Kind, n.AnchorKey, gv);
                if (n.Kind == LogisticsNeedKind.HoldAdReplace)
                {
                    HoldPositionTracker.MarkAttempt(hq, n.Id, now);
                }
                TraceLogistics(hq, "ground_assign", n.Kind.ToString(), n.Id, c.UnitId, n.Position, drive, n.Priority, n.Deficit, dist);
                TraceWeight(hq, in n, c.UnitId);
            }
        }

        private static bool IsTooFar(uint vehicle, int need, double now)
        {
            return TooFarUntil.Count > 0 && TooFarUntil.TryGetValue((vehicle, need), out double until) && now < until;
        }

        private static void PruneAssignments(FactionHQ hq, double now, in LogisticsTuning tuning)
        {
            Strays.RemoveWhere(IsNoLongerStray);
            for (int i = ActiveGround.Count - 1; i >= 0; i--)
            {
                GroundTask gt = ActiveGround[i];
                if (gt.Hq != hq)
                {
                    continue;
                }
                bool alive = UnitRegistry.TryGetUnit(new PersistentID { Id = gt.VehicleId }, out Unit u) && u is GroundVehicle gv && !gv.disabled && gv.NetworkHQ == hq;
                if (!alive)
                {
                    ActiveGround.RemoveAt(i);
                    continue;
                }
                GroundVehicle vehicle = (GroundVehicle)u;
                // Release if player took over command.
                if (vehicle.UnitCommand != null && vehicle.UnitCommand.GetCommandCached().FromPlayer)
                {
                    ActiveGround.RemoveAt(i);
                    continue;
                }
                GlobalPosition vehiclePos = vehicle.GlobalPosition();
                if (IsBaseLost(hq, gt.Kind, gt.AnchorKey))
                {
                    if (LogisticsCatalog.RoleOf(vehicle.definition) == GroundRole.Repair)
                    {
                        vehicle.UnitCommand?.SetDestination(vehiclePos, playerCommand: false); // unarmed: stays where it is, on hold
                    }
                    else if (!vehicle.GetHoldOrderedByPlayer())
                    {
                        vehicle.SetHoldPosition(false);
                    }
                    Garrison.Remove(gt.VehicleId);
                    TraceLogistics(hq, "ground_abort", gt.Kind + ":base_lost", gt.NeedId, gt.VehicleId, new XZ(gt.TargetPos.x, gt.TargetPos.z),
                        FastMath.Distance(vehiclePos, gt.TargetPos), 0f, 1);
                    ActiveGround.RemoveAt(i);
                    continue;
                }
                if (FastMath.Distance(vehiclePos, gt.LastProgressPos) >= LogisticsPlanner.GroundProgressMeters)
                {
                    gt.LastProgressPos = vehiclePos;
                    gt.LastProgressAt = now;
                }
                float d = FastMath.Distance(vehiclePos, gt.TargetPos);
                GroundTaskStatus status = LogisticsPlanner.EvaluateGroundTask(
                    d, vehicle.speed, gt.StartDistance, now - gt.AssignedAt, now - gt.LastProgressAt);
                if (status == GroundTaskStatus.Arrived && !gt.ReleaseOnFail && LogisticsPlanner.StoppedShort(d) && !HasWay(vehiclePos, gt.TargetPos))
                {
                    MarkCutOff(vehicle);
                    TraceLogistics(hq, "ground_cutoff", gt.Kind.ToString(), gt.NeedId, gt.VehicleId, new XZ(gt.TargetPos.x, gt.TargetPos.z), d, 0f, 1);
                    ActiveGround.RemoveAt(i);
                    continue;
                }
                if (status == GroundTaskStatus.Arrived)
                {
                    vehicle.SetHoldPosition(true);
                    TraceLogistics(hq, "ground_arrived", gt.Kind.ToString(), gt.NeedId, gt.VehicleId, new XZ(gt.TargetPos.x, gt.TargetPos.z), d, 0f, 1);
                    ActiveGround.RemoveAt(i);
                    continue;
                }
                if (status == GroundTaskStatus.Stuck && !gt.ReleaseOnFail && gt.Retries < LogisticsPlanner.MaxDeliveryRetries
                    && !vehicle.GetHoldOrderedByPlayer() && LogisticsCatalog.RoleOf(vehicle.definition) != GroundRole.Repair)
                {
                    // A repair vehicle is left alone: vanilla's Repairer drives it to damaged buildings.
                    gt.Retries++;
                    gt.AssignedAt = now;
                    gt.LastProgressPos = vehiclePos;
                    gt.LastProgressAt = now;
                    gt.StartDistance = OrderDelivery(vehicle, gt.TargetPos);
                    TraceLogistics(hq, "ground_retry", gt.Kind.ToString(), gt.NeedId, gt.VehicleId, new XZ(gt.TargetPos.x, gt.TargetPos.z), d, 0f, gt.Retries);
                    continue;
                }
                if (status != GroundTaskStatus.Driving)
                {
                    if (!gt.ReleaseOnFail)
                    {
                        MarkStray(vehicle, d);
                    }
                    if (gt.ReleaseOnFail && !vehicle.GetHoldOrderedByPlayer())
                    {
                        vehicle.SetHoldPosition(false);
                        Garrison.Remove(gt.VehicleId);
                        bool moved = gt.LastProgressAt > gt.AssignedAt;
                        GroundRetryAt[gt.VehicleId] = now + (moved ? LogisticsPlanner.GroundRetryCooldownSeconds : LogisticsPlanner.GroundNoMoveCooldownSeconds);
                    }
                    if (vehicle.UnitCommand != null)
                    {
                        GlobalPosition ordered = vehicle.UnitCommand.GetCommandCached().position;
                        float off = FastMath.Distance(new Vector3(ordered.x, 0f, ordered.z), new Vector3(gt.TargetPos.x, 0f, gt.TargetPos.z));
                        if (off > 100f)
                        {
                            // Something else (a vanilla vehicle AI) gave it another destination on the way.
                            TraceLogistics(hq, "ground_order_lost", vehicle.definition.unitName, gt.NeedId, gt.VehicleId, new XZ(ordered.x, ordered.z), off, 0f, 1);
                        }
                    }
                    TraceLogistics(hq, "ground_expired", gt.Kind + (status == GroundTaskStatus.Stuck ? ":stuck" : ":timeout"),
                        gt.NeedId, gt.VehicleId, new XZ(gt.TargetPos.x, gt.TargetPos.z), d, 0f, 1);
                    ActiveGround.RemoveAt(i);
                }
            }

            for (int i = ActiveHelos.Count - 1; i >= 0; i--)
            {
                HeloTask ht = ActiveHelos[i];
                if (ht.Hq != hq)
                {
                    continue;
                }
                if (ht.AircraftId == 0)
                {
                    if (now - ht.AssignedAt > 90.0)
                    {
                        ActiveHelos.RemoveAt(i);
                    }
                    continue;
                }
                bool alive = UnitRegistry.TryGetUnit(new PersistentID { Id = ht.AircraftId }, out Unit u) && u is Aircraft a && !a.disabled && a.NetworkHQ == hq;
                if (!alive && ht.Kind == LogisticsNeedKind.AirbaseCapture && !ht.Delivered)
                {
                    DelayCapture(hq, CaptureLossSeconds);
                }
                if (!alive && !ht.IsPlane && !ht.Delivered && ht.FirstDropAt <= 0.0)
                {
                    int losses = HeloLosses.Lost(FactionName(hq), ht.AnchorKey, now);
                    TraceLogistics(hq, "helo_lost", ht.Kind + ":" + ht.AnchorKey, ht.NeedId, ht.AircraftId,
                        new XZ(ht.TargetPos.x, ht.TargetPos.z), 0f, 0f, losses);
                }
                // A capture helicopter still has its infantry aboard: without its task vanilla would fly it to the next enemy airbase.
                // The last unit still slides out for 1.3 s after its release: without the task it got no place to drive to (tracker #82).
                if (!alive || (ht.Delivered && !ht.Troops && now - ht.AssignedAt > 30.0 && now - ht.LastDropAt > LastUnitOutSeconds))
                {
                    ActiveHelos.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// Called by <see cref="SortieFactory"/> before spawning a random vanilla transport helo.
        /// If this faction has an unfilled logistics need that can be airlifted, spawns a transport helicopter
        /// (VL-49 Tarantula or UH-90 Ibis) with the exact cargo loadout required.
        /// </summary>
        public static bool TrySpawnLogisticsHelo(FactionHQ hq, List<(Airbase airbase, float distance)> sortedAirbases,
            int reserve, int activeCount, float limit)
        {
            return TrySpawnLogisticsAir(hq, sortedAirbases, reserve, activeCount, limit, transportPlane: false);
        }

        /// <summary>
        /// 0.35: called by <see cref="SortieFactory"/> before spawning a vanilla fixed-wing transport plane (C-75 Mercator).
        /// Spawns a C-75 loaded with airdroppable repair, AD, or Stratolance radar cargo for an unfilled logistics need.
        /// </summary>
        /// <param name="helosAllowed">Transport helicopters fly at all in this mission.</param>
        /// <param name="helosFull">As many of them are in the air as may be.</param>
        public static bool TrySpawnLogisticsPlane(FactionHQ hq, List<(Airbase airbase, float distance)> sortedAirbases,
            int reserve, int activeCount, float limit, bool helosAllowed, bool helosFull)
        {
            return TrySpawnLogisticsAir(hq, sortedAirbases, reserve, activeCount, limit, transportPlane: true, helosAllowed, helosFull);
        }

        /// <summary>True when <paramref name="hq"/> has at least one unassigned logistics need eligible for air transport.</summary>
        public static bool HasOpenAirNeed(FactionHQ hq)
        {
            if (!LogisticsConfig.On || !LogisticsConfig.AirTransport.Value || hq == null)
            {
                return false;
            }
            if (!States.TryGetValue(hq, out FactionState state) || state.Needs.Count == 0)
            {
                return false;
            }
            for (int i = 0; i < state.Needs.Count; i++)
            {
                LogisticsNeed n = state.Needs[i];
                if (n.Deficit > 0 && !n.HasActiveAssignment && !n.GroundOnly && n.RequiredCargo != CargoKind.None)
                {
                    return true;
                }
            }
            return false;
        }

        internal struct AirMissionSnapshot
        {
            public uint AircraftId;
            public bool IsPlane;
            public LogisticsNeedKind Kind;
            public CargoKind Cargo;
            public string DisplayName;
            public XZ TargetPos;
            public bool Delivered;
            public int DroppedCount;
            public float AgeSeconds;
        }

        /// <summary>Fills <paramref name="output"/> with active/queued logistics air missions for <paramref name="hq"/> (UI/map read-only).</summary>
        public static void FillAirMissions(FactionHQ hq, List<AirMissionSnapshot> output)
        {
            output.Clear();
            if (hq == null)
            {
                return;
            }
            double now = Time.timeSinceLevelLoad;
            for (int i = 0; i < ActiveHelos.Count; i++)
            {
                HeloTask ht = ActiveHelos[i];
                if (ht.Hq != hq)
                {
                    continue;
                }
                output.Add(new AirMissionSnapshot
                {
                    AircraftId = ht.AircraftId,
                    IsPlane = ht.IsPlane,
                    Kind = ht.Kind,
                    Cargo = ht.Cargo,
                    DisplayName = ht.DisplayName,
                    TargetPos = new XZ(ht.TargetPos.x, ht.TargetPos.z),
                    Delivered = ht.Delivered,
                    DroppedCount = ht.DroppedCount,
                    AgeSeconds = (float)Math.Max(0.0, now - ht.AssignedAt),
                });
            }
        }

        internal struct GroundMissionSnapshot
        {
            public uint VehicleId;
            public LogisticsNeedKind Kind;
            public XZ TargetPos;
        }

        /// <summary>The vehicles of <paramref name="hq"/> on their way to a logistics spot, for the map: read only.</summary>
        public static void FillGroundMissions(FactionHQ hq, List<GroundMissionSnapshot> output)
        {
            output.Clear();
            for (int i = 0; hq != null && i < ActiveGround.Count; i++)
            {
                GroundTask g = ActiveGround[i];
                if (g.Hq == hq)
                {
                    output.Add(new GroundMissionSnapshot { VehicleId = g.VehicleId, Kind = g.Kind, TargetPos = new XZ(g.TargetPos.x, g.TargetPos.z) });
                }
            }
        }

        /// <summary>The air tasks of <paramref name="hq"/>, for the debug window: read only.</summary>
        public static void CopyAirTasks(FactionHQ hq, List<HeloTask> output)
        {
            output.Clear();
            for (int i = 0; hq != null && i < ActiveHelos.Count; i++)
            {
                if (ActiveHelos[i].Hq == hq)
                {
                    output.Add(ActiveHelos[i]);
                }
            }
        }

        /// <summary>The unmet needs of <paramref name="hq"/>, the most urgent first.</summary>
        public static void CopyOpenNeeds(FactionHQ hq, List<LogisticsNeed> output)
        {
            output.Clear();
            if (hq == null || !States.TryGetValue(hq, out FactionState state))
            {
                return;
            }
            for (int i = 0; i < state.Needs.Count; i++)
            {
                if (state.Needs[i].Deficit > 0)
                {
                    output.Add(state.Needs[i]);
                }
            }
            output.Sort((a, b) => b.Priority.CompareTo(a.Priority));
        }

        /// <summary>Returns the count of active ground vehicle logistics dispatches for <paramref name="hq"/>.</summary>
        public static int ActiveGroundCount(FactionHQ hq)
        {
            if (hq == null)
            {
                return 0;
            }
            int n = 0;
            for (int i = 0; i < ActiveGround.Count; i++)
            {
                if (ActiveGround[i].Hq == hq)
                {
                    n++;
                }
            }
            return n;
        }

        /// <summary>Counts queued/spawning logistics air tasks for <paramref name="hq"/> not yet bound to an active aircraft.</summary>
        public static void PendingAirCount(FactionHQ hq, out int pendingHelos, out int pendingPlanes)
        {
            pendingHelos = 0;
            pendingPlanes = 0;
            if (hq == null)
            {
                return;
            }
            double now = Time.timeSinceLevelLoad;
            for (int i = 0; i < ActiveHelos.Count; i++)
            {
                HeloTask ht = ActiveHelos[i];
                if (ht.Hq == hq && ht.AircraftId == 0 && !ht.Delivered && now - ht.AssignedAt < 120.0)
                {
                    if (ht.IsPlane)
                    {
                        pendingPlanes++;
                    }
                    else
                    {
                        pendingHelos++;
                    }
                }
            }
        }

        private static bool HasSpawnableAirbase(AircraftDefinition def, List<(Airbase airbase, float distance)> sortedAirbases)
        {
            for (int a = 0; a < sortedAirbases.Count; a++)
            {
                Airbase ab = sortedAirbases[a].airbase;
                if (HangarBlocks.CanLaunch(ab, def))
                {
                    return true;
                }
            }
            return false;
        }

        private static readonly List<int> AirNeedOrderScratch = new List<int>(16);

        private static float EffectiveAirNeedPriority(FactionHQ hq, in LogisticsNeed need)
        {
            float p = need.Priority;
            if (PlayerMissionObserver.IsPlayerHeadingToTarget(hq, need.Position, logisticsOnly: true))
            {
                p *= PlayerComplementPolicy.LogisticsDeconflictMultiplier;
            }
            return p;
        }

        private static bool TrySpawnLogisticsAir(FactionHQ hq, List<(Airbase airbase, float distance)> sortedAirbases,
            int reserve, int activeCount, float limit, bool transportPlane, bool helosAllowed = false, bool helosFull = false)
        {
            if (!LogisticsConfig.On || !LogisticsConfig.AirTransport.Value || hq == null || sortedAirbases == null)
            {
                return false;
            }
            if (!States.TryGetValue(hq, out FactionState state) || state.Needs.Count == 0)
            {
                return false;
            }
            double now = Time.timeSinceLevelLoad;
            List<AircraftDefinition> types = Encyclopedia.i.aircraft;
            bool respect = DirectorConfig.RespectRestrictions == null || DirectorConfig.RespectRestrictions.Value;

            // Determine what cargo kinds are stock-available across eligible, spawnable transport airframes.
            CargoMask carries = CargoMask.None;
            for (int t = 0; t < types.Count; t++)
            {
                AircraftDefinition def = types[t];
                bool match = def != null && (transportPlane ? SortieFactory.IsTransportPlane(def) : SortieFactory.IsTransportCapable(def));
                if (!match)
                {
                    continue;
                }
                if (!hq.AircraftSupply.TryGetValue(def, out FactionHQ.RuntimeSupply sup) || !SortieGates.HasStock(sup.Count, reserve))
                {
                    continue;
                }
                if (respect && hq.restrictedAircraft.Contains(def.jsonKey))
                {
                    continue;
                }
                if (!HasSpawnableAirbase(def, sortedAirbases))
                {
                    continue;
                }
                carries |= LogisticsCatalog.GetCapabilities(hq, def, requireAirdroppable: transportPlane && !LandingOn);
            }

            // Every open need in reach of the carried kinds, the most urgent first.
            AirNeedOrderScratch.Clear();
            for (int i = 0; i < state.Needs.Count; i++)
            {
                LogisticsNeed n = state.Needs[i];
                if (n.Deficit <= 0 || n.HasActiveAssignment || n.GroundOnly || n.RequiredCargo == CargoKind.None
                    || (n.Kind == LogisticsNeedKind.AdOutpost && !transportPlane)
                    || IsBaseLost(hq, n.Kind, n.AnchorKey))
                {
                    continue;
                }
                if (n.Kind == LogisticsNeedKind.AirbaseCapture
                    ? !transportPlane && (carries.Carries(CargoKind.Troops) || carries.Carries(CargoKind.Armor))
                    : carries.Carries(n.RequiredCargo))
                {
                    AirNeedOrderScratch.Add(i);
                }
            }
            if (AirNeedOrderScratch.Count == 0)
            {
                return false;
            }
            AirNeedOrderScratch.Sort((a, b) =>
            {
                float pa = EffectiveAirNeedPriority(hq, state.Needs[a]);
                float pb = EffectiveAirNeedPriority(hq, state.Needs[b]);
                return pb.CompareTo(pa);
            });

            RiskGrid riskGrid = RiskConfig.On ? RiskMap.GridOf(hq) : null;
            float alr = TransportAlr(transportPlane);
            bool padDropEnabled = LogisticsConfig.OwnAirbasePadDrop == null || LogisticsConfig.OwnAirbasePadDrop.Value;
            bool planeStocked = !transportPlane && HasStockedPlane(hq, sortedAirbases, reserve, respect);

            LaunchRisks.Clear();
            // Urgency × usefulness of the load ÷ distance over the safe needs, all transports and all airbases.
            AirOptions.Clear();
            int considered = 0;
            for (int oi = 0; oi < AirNeedOrderScratch.Count && considered < MaxNeedsConsidered; oi++)
            {
                int needIdx = AirNeedOrderScratch[oi];
                LogisticsNeed need = state.Needs[needIdx];
                string baseKey = LogisticsPlanner.AirbaseKeyOf(need.Kind, need.AnchorKey);
                // RiskMap LZ check: never fly a transport into known danger. Unloading on the spawn pad needs no flight.
                // The same holds where helicopters were lost one after another.
                bool hot = (riskGrid != null && riskGrid.RiskAt(need.Position.X, need.Position.Z, RiskBands.Low) > alr)
                    || (!transportPlane && HeloLosses.Blocked(FactionName(hq), need.AnchorKey, now));
                if (hot && (transportPlane || !padDropEnabled || baseKey == null))
                {
                    continue;
                }
                if (transportPlane && IsBaseFalling(hq, in need))
                {
                    continue; // it would land among enemy vehicles
                }
                AirbaseSurvey.BaseInfo info = AirbaseSurvey.Get(hq, baseKey);
                bool airbaseAd = need.Kind == LogisticsNeedKind.AirbaseAd && info != null;
                if (airbaseAd && transportPlane && info.Barren && info.InboundPlanes > 0)
                {
                    continue; // one plane is on its way; only a helicopter would be faster
                }
                if (!hot)
                {
                    considered++;
                }
                CargoRequest request = RequestFor(hq, in need, info, transportPlane);
                bool outpost = need.Kind == LogisticsNeedKind.AdOutpost;
                string landKey = transportPlane && !outpost ? LandingBaseFor(hq, in need) : null;
                StolSite strip = default;
                bool hasStrip = transportPlane && landKey == null && LandingOn && TakesStrip(in need)
                    && FieldStrips.TryGet(hq, need.Position, wantHeight: outpost, out strip, out _);
                if (transportPlane && landKey == null && !hasStrip && NoDropGround.Blocked(FactionName(hq), need.AnchorKey, now))
                {
                    continue;
                }
                float priority = EffectiveAirNeedPriority(hq, in need);
                int mostStocked = 0;
                for (int t = 0; need.Kind == LogisticsNeedKind.AirbaseCapture && t < types.Count; t++)
                {
                    if (types[t] != null && SortieFactory.IsTransportCapable(types[t]) && hq.AircraftSupply.TryGetValue(types[t], out FactionHQ.RuntimeSupply s))
                    {
                        mostStocked = Math.Max(mostStocked, s.Count);
                    }
                }
                for (int t = 0; t < types.Count; t++)
                {
                    AircraftDefinition def = types[t];
                    if (def == null || !(transportPlane ? SortieFactory.IsTransportPlane(def) : SortieFactory.IsTransportCapable(def)))
                    {
                        continue;
                    }
                    // Armour is for heavy transports; light helicopters stay on repair, supply and air defence.
                    if (!transportPlane && need.RequiredCargo == CargoKind.Armor && LogisticsCatalog.IsLightTransport(def))
                    {
                        continue;
                    }
                    if (!hq.AircraftSupply.TryGetValue(def, out FactionHQ.RuntimeSupply sup) || !SortieGates.HasStock(sup.Count, reserve)
                        || (respect && hq.restrictedAircraft.Contains(def.jsonKey)))
                    {
                        continue;
                    }
                    AirOption away = default;
                    AirOption home = default;
                    for (int a = 0; a < sortedAirbases.Count; a++)
                    {
                        Airbase ab = sortedAirbases[a].airbase;
                        if (!HangarBlocks.CanLaunch(ab, def) || (need.RequiredCargo == CargoKind.NavalSupply && ab.AttachedAirbase))
                        {
                            continue; // naval supplies are not loaded on ships, as in vanilla WeaponChecker.MountAllowedAirbase (NS2)
                        }
                        // At the airbase it serves a helicopter unloads on its pad: only what drives away by itself.
                        bool atHome = !transportPlane && padDropEnabled && baseKey != null && string.Equals(AirbaseKey(ab), baseKey, StringComparison.Ordinal);
                        if (hot && !atHome)
                        {
                            continue;
                        }
                        float d = (float)XZ.Distance(AirbasePos(ab), need.Position);
                        if (airbaseAd && AirbaseAssessment.LeaveToPlane(info.Barren, info.Missing.Total, d,
                            planeStocked && now - info.GapSince < PlaneWaitSeconds))
                        {
                            continue;
                        }
                        ref AirOption option = ref (atHome ? ref home : ref away);
                        if (option.Base == null || d < option.Distance)
                        {
                            option.Base = ab;
                            option.Distance = d;
                            option.AtHome = atHome;
                        }
                    }
                    if (!outpost)
                    {
                        float typePriority = priority * (float)Math.Sqrt(LogisticsPlanner.StockFactor(sup.Count, mostStocked)); // the score takes its square
                        AddAirOption(hq, def, needIdx, in request, home, mobileOnly: true, transportPlane, landKey, typePriority);
                        AddAirOption(hq, def, needIdx, in request, away, mobileOnly: false, transportPlane, landKey, typePriority);
                    }
                    if (hasStrip)
                    {
                        AddStripOption(hq, def, needIdx, in request, away, need.Position, strip, priority, always: outpost);
                    }
                }
            }
            AirOptions.Sort((x, y) => y.Score.CompareTo(x.Score));

            for (int oi = 0; oi < AirOptions.Count; oi++)
            {
                AirOption best = AirOptions[oi];
                int needIdx = best.NeedIndex;
                LogisticsNeed need = state.Needs[needIdx];
                AircraftDefinition bestDef = best.Def;
                Airbase bestBase = best.Base;
                float bestDist = best.Distance;
                LogisticsCatalog.BuiltLoad load = best.Load;
                if (!transportPlane && !best.AtHome && riskGrid != null && LaunchRouteHot(hq, riskGrid, in need, bestBase, alr, now))
                {
                    continue;
                }

                HeloChoice helo = default;
                bool compared = transportPlane && helosAllowed && ComparesWithHelo(in need);
                if (compared)
                {
                    helo = JudgeHelo(hq, sortedAirbases, reserve, respect, helosFull, in need, best.Distance, load.Value, riskGrid, now);
                    if (helo.Answer == HeloAnswer.Better && PlaneWaiting.Wait(FactionName(hq), need.AnchorKey, now, out bool firstWait))
                    {
                        if (firstWait)
                        {
                            TraceLogistics(hq, "plane_wait_helo", need.Kind + ":" + helo.Block, need.Id, 0, need.Position, helo.Distance, need.Priority, helo.Flights);
                        }
                        continue;
                    }
                }

                GlobalPosition targetPos = need.OverWater
                    ? new GlobalPosition((float)need.Position.X, 0f, (float)need.Position.Z)
                    : OffTaxiways(hq, need.Kind, ResolveDryPoint(need.Position, need.Kind == LogisticsNeedKind.StratolanceRadar ? 90f : 220f));
                GlobalPosition rallyPos = need.HasRallyPoint
                    ? new GlobalPosition((float)need.RallyPoint.X, 0f, (float)need.RallyPoint.Z)
                    : default;
                bool cargoMobile = !transportPlane && LogisticsCatalog.IsLoadoutMobile(load.Loadout);

                var task = new HeloTask
                {
                    Hq = hq,
                    NeedId = need.Id,
                    AnchorKey = need.AnchorKey,
                    Kind = need.Kind,
                    Cargo = need.RequiredCargo,
                    TargetPos = targetPos,
                    TouchdownPos = targetPos,
                    HasTouchdown = false,
                    HoldOnDrop = need.HoldOnDrop,
                    Delivered = false,
                    AircraftId = 0,
                    IsPlane = transportPlane,
                    SlotId = need.Kind == LogisticsNeedKind.HoldAdReplace ? need.Id : 0,
                    AssignedAt = now,
                    DisplayName = DisplayNameOf(need.Kind),
                    LoadLabel = load.Label,
                    TargetUnitId = need.TargetUnitId,
                    OverWater = need.OverWater,
                    RallyPos = rallyPos,
                    HasRallyPos = need.HasRallyPoint,
                    Load = load.Counts,
                    Kinds = load.Kinds,
                    Battery = load.Battery,
                    Land = best.LandKey != null || best.HasStrip,
                    HasStrip = best.HasStrip,
                    Strip = best.Strip,
                    LandBaseKey = best.LandKey,
                    CaptureKey = need.Kind == LogisticsNeedKind.AirbaseCapture ? need.AnchorKey.Substring(CapturePrefix.Length) : null,
                    Troops = load.Troops,
                };
                ActiveHelos.Add(task);

                int livery = bestDef.aircraftParameters.GetRandomLiveryForFaction(hq.faction);
                Airbase.TrySpawnResult res;
                try
                {
                    // Keep cargoSupply: null for AI transports, matching vanilla FactionHQ.DeployAIAircraft.
                    res = bestBase.TrySpawnAircraft(null, bestDef, new LiveryKey(livery), load.Loadout, null, load.Fuel);
                }
                catch
                {
                    ActiveHelos.Remove(task);
                    throw;
                }

                if (!res.Allowed)
                {
                    ActiveHelos.Remove(task);
                    continue;
                }

                if (!transportPlane && padDropEnabled)
                {
                    // Measure from the pad the helicopter got: at a large base it can be 2 km from the spot.
                    Transform pad = res.Hangar != null ? res.Hangar.GetSpawnTransform() : null;
                    float padDist = bestDist;
                    if (pad != null)
                    {
                        GlobalPosition padPos = pad.GlobalPosition();
                        padDist = (float)XZ.Distance(new XZ(padPos.x, padPos.z), need.Position);
                    }
                    task.DropOnSpawnPad = LogisticsPlanner.ShouldDropOnSpawnPad(need.Kind, padDist, cargoMobile, need.OverWater);
                }

                uint assigned = task.AircraftId != 0 ? task.AircraftId : 1u;
                need.AssignedHeloId = assigned;
                state.Needs[needIdx] = need;
                string servedKey = LogisticsPlanner.AirbaseKeyOf(need.Kind, need.AnchorKey);
                if (servedKey != null)
                {
                    AssignAirbaseNeeds(state, servedKey, need.Kind == LogisticsNeedKind.AirbaseAd, load.Kinds.Carries(CargoKind.Artillery), assigned);
                }
                if (need.Kind == LogisticsNeedKind.HoldAdReplace)
                {
                    HoldPositionTracker.MarkAttempt(hq, need.Id, now);
                }
                TraceLogistics(hq, transportPlane ? "plane_spawn" : "helo_spawn", bestDef.unitName + " / " + load.Label, need.Id, task.AircraftId, need.Position, bestDist, need.Priority, load.Primary);
                if (compared)
                {
                    TraceLogistics(hq, "plane_over_helo", helo.Answer == HeloAnswer.Better ? "waited:" + helo.Block : helo.Answer.ToString().ToLowerInvariant(),
                        need.Id, task.AircraftId, need.Position, helo.Distance, need.Priority, helo.Flights);
                }
                PlaneWaiting.Served(FactionName(hq), need.AnchorKey);
                TraceWeight(hq, in need, assigned);
                return true;
            }
            return false;
        }

        private struct HeloChoice
        {
            public HeloAnswer Answer;
            /// <summary>Why a helicopter that would be better did not start: limit, stock, hot, route, busy.</summary>
            public string Block;
            public float Distance;
            public int Flights;
        }

        private static readonly PlaneWaits PlaneWaiting = new PlaneWaits();

        private static bool ComparesWithHelo(in LogisticsNeed need)
        {
            return need.Kind != LogisticsNeedKind.AdOutpost && need.Kind != LogisticsNeedKind.AirbaseCapture && need.RequiredCargo != CargoKind.Artillery;
        }

        /// <summary>
        /// Whether helicopters would bring what the plane is about to take, and no later (tracker #134). Stock, limit and a hot landing zone
        /// do not count against them here: they pass, and the plane waits for that a while.
        /// </summary>
        private static HeloChoice JudgeHelo(FactionHQ hq, List<(Airbase airbase, float distance)> sortedAirbases, int reserve, bool respect,
            bool helosFull, in LogisticsNeed need, float planeMeters, float planeValue, RiskGrid riskGrid, double now)
        {
            string baseKey = LogisticsPlanner.AirbaseKeyOf(need.Kind, need.AnchorKey);
            AirbaseSurvey.BaseInfo info = AirbaseSurvey.Get(hq, baseKey);
            CargoRequest request = RequestFor(hq, in need, info, transportPlane: false);
            bool padDrop = LogisticsConfig.OwnAirbasePadDrop == null || LogisticsConfig.OwnAirbasePadDrop.Value;
            bool hot = riskGrid != null && riskGrid.RiskAt(need.Position.X, need.Position.Z, RiskBands.Low) > TransportAlr(false);
            bool lost = HeloLosses.Blocked(FactionName(hq), need.AnchorKey, now);
            bool gaps = need.Kind == LogisticsNeedKind.AirbaseAd && info != null && now - info.GapSince < PlaneWaitSeconds;
            var result = new HeloChoice { Answer = HeloAnswer.Hangar };
            float bestSeconds = float.MaxValue;
            Airbase bestFrom = null;
            List<AircraftDefinition> types = Encyclopedia.i.aircraft;
            for (int t = 0; t < types.Count; t++)
            {
                AircraftDefinition def = types[t];
                // A type without a single airframe does not come back to stock soon; one held by the reserve may.
                if (def == null || !SortieFactory.IsTransportCapable(def)
                    || !hq.AircraftSupply.TryGetValue(def, out FactionHQ.RuntimeSupply sup) || sup.Count <= 0
                    || (respect && hq.restrictedAircraft.Contains(def.jsonKey))
                    || (need.RequiredCargo == CargoKind.Armor && LogisticsCatalog.IsLightTransport(def)))
                {
                    continue;
                }
                float home = float.MaxValue;
                float away = float.MaxValue;
                Airbase awayBase = null;
                for (int a = 0; a < sortedAirbases.Count; a++)
                {
                    Airbase ab = sortedAirbases[a].airbase;
                    if (!HangarBlocks.CanLaunch(ab, def) || (need.RequiredCargo == CargoKind.NavalSupply && ab.AttachedAirbase))
                    {
                        continue;
                    }
                    float d = (float)XZ.Distance(AirbasePos(ab), need.Position);
                    if (padDrop && baseKey != null && string.Equals(AirbaseKey(ab), baseKey, StringComparison.Ordinal))
                    {
                        home = Math.Min(home, d);
                    }
                    else if (d < away)
                    {
                        away = d;
                        awayBase = ab;
                    }
                }
                for (int i = 0; i < 2; i++)
                {
                    bool atHome = i == 0;
                    float d = atHome ? home : away;
                    if (d == float.MaxValue)
                    {
                        continue;
                    }
                    int flights = 0;
                    HeloAnswer answer;
                    if (!atHome && lost)
                    {
                        answer = HeloAnswer.Losses;
                    }
                    else if (gaps && AirbaseAssessment.LeaveToPlane(info.Barren, info.Missing.Total, d, planeAvailable: true))
                    {
                        answer = HeloAnswer.Gaps;
                    }
                    else if (!LogisticsCatalog.TryBuildLoadout(hq, def, in request, isPlane: false, parachuteOnly: false, mobileOnly: atHome,
                        out LogisticsCatalog.BuiltLoad load))
                    {
                        answer = HeloAnswer.Cargo;
                    }
                    else
                    {
                        answer = TransportChoice.Judge(planeMeters, planeValue, d, load.Value, out flights);
                    }
                    float seconds = TransportChoice.HeloSeconds(d, Math.Max(1, flights));
                    bool better = answer == HeloAnswer.Better;
                    if (better ? result.Answer == HeloAnswer.Better && seconds >= bestSeconds
                        : result.Answer == HeloAnswer.Better || answer <= result.Answer)
                    {
                        continue;
                    }
                    bestSeconds = seconds;
                    bestFrom = atHome ? null : awayBase;
                    result = new HeloChoice
                    {
                        Answer = answer,
                        Distance = d,
                        Flights = flights,
                        Block = helosFull ? "limit" : !SortieGates.HasStock(sup.Count, reserve) ? "stock" : !atHome && hot ? "hot" : "busy",
                    };
                }
            }
            if (result.Answer == HeloAnswer.Better && result.Block == "busy" && bestFrom != null && riskGrid != null
                && LaunchRouteHot(hq, riskGrid, in need, bestFrom, TransportAlr(false), now))
            {
                result.Block = "route";
            }
            return result;
        }

        private struct AirOption
        {
            public int NeedIndex;
            public AircraftDefinition Def;
            public Airbase Base;
            public float Distance;
            /// <summary>The airbase the need belongs to: the cargo goes out on the pad, without a flight.</summary>
            public bool AtHome;
            public float Score;
            public LogisticsCatalog.BuiltLoad Load;
            public string LandKey;
            public bool HasStrip;
            public StolSite Strip;
        }

        private const int MaxNeedsConsidered = 6;
        /// <summary>How long a far airbase with several gaps is kept for a transport plane before helicopters serve it too.</summary>
        private const double PlaneWaitSeconds = 300.0;
        private static readonly List<AirOption> AirOptions = new List<AirOption>(24);
        /// <summary>Transports that gave up a delivery (planes: with cargo that cannot be dropped): they only fly home.</summary>
        private static readonly HashSet<uint> HomeBound = new HashSet<uint>();
        private static readonly DeliveryFailures HeloLosses = new DeliveryFailures();

        private const double RouteHotTraceSeconds = 60.0;
        /// <summary>Route risks of the present launch decision: several types are considered for the same way.</summary>
        private static readonly Dictionary<(int need, Airbase from), float> LaunchRisks = new Dictionary<(int need, Airbase from), float>();
        private static readonly Dictionary<(string faction, int need), double> RouteHotTracedAt = new Dictionary<(string faction, int need), double>();

        /// <summary>
        /// No way within the detour limit stays under the risk limit of transports. Helicopters sent on such ways did not come back (tracker #136).
        /// </summary>
        private static bool LaunchRouteHot(FactionHQ hq, RiskGrid grid, in LogisticsNeed need, Airbase from, float alr, double now)
        {
            if (!LaunchRisks.TryGetValue((need.Id, from), out float risk))
            {
                risk = Director.FactionDirector.RouteMax(grid, AirbasePos(from), need.Position, RiskBands.Low, alr, null);
                LaunchRisks[(need.Id, from)] = risk;
            }
            if (risk <= alr)
            {
                return false;
            }
            var key = (FactionName(hq), need.Id);
            if (!RouteHotTracedAt.TryGetValue(key, out double last) || now - last >= RouteHotTraceSeconds)
            {
                RouteHotTracedAt[key] = now;
                TraceLogistics(hq, "helo_route_hot", need.Kind + ":" + risk.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), need.Id, 0,
                    need.Position, (float)XZ.Distance(AirbasePos(from), need.Position), need.Priority, 1);
            }
            return true;
        }

        private static void AddAirOption(FactionHQ hq, AircraftDefinition def, int needIndex, in CargoRequest request, AirOption option,
            bool mobileOnly, bool transportPlane, string landKey, float priority)
        {
            LogisticsCatalog.BuiltLoad load = default;
            if (option.Base == null || !(request.Kind == CargoKind.Troops
                ? LogisticsCatalog.TryBuildCapture(hq, def, request.MinCaptureStrength, out load)
                : LogisticsCatalog.TryBuildLoadout(hq, def, in request, transportPlane, parachuteOnly: transportPlane && landKey == null,
                    mobileOnly, out load)))
            {
                return;
            }
            Aircraft prefab = def.unitPrefab.GetComponent<Aircraft>();
            load.Loadout = EcmPods.Ensure(load.Loadout, def, prefab != null ? prefab.weaponManager : null, hq);
            option.NeedIndex = needIndex;
            option.Def = def;
            option.Load = load;
            option.LandKey = transportPlane && load.MustLand ? landKey : null;
            option.Score = LogisticsPlanner.ScoreDelivery(priority, load.Value, option.Distance, transportPlane);
            AirOptions.Add(option);
        }

        /// <summary>Needs a vehicle can reach from a strip nearby.</summary>
        private static bool TakesStrip(in LogisticsNeed need)
        {
            return !need.OverWater && need.Kind != LogisticsNeedKind.AirbaseCapture && need.Kind != LogisticsNeedKind.NavalSupply;
        }

        /// <summary>
        /// The same delivery over a strip: only for cargo without parachutes, with both rocket mounts and within the weight that stops there.
        /// </summary>
        private static void AddStripOption(FactionHQ hq, AircraftDefinition def, int needIndex, in CargoRequest request, AirOption option, XZ target,
            in StolSite strip, float priority, bool always)
        {
            // A container stays where it comes out.
            bool mobileOnly = XZ.Distance(FieldStrips.MiddleOf(in strip), target) > ContainerMeters;
            if (option.Base == null || !LogisticsCatalog.TryBuildStripLoadout(hq, def, in request, mobileOnly, in strip, out LogisticsCatalog.BuiltLoad load)
                || (!load.MustLand && !always))
            {
                return;
            }
            option.NeedIndex = needIndex;
            option.Def = def;
            option.Load = load;
            option.HasStrip = true;
            option.Strip = strip;
            option.Score = LogisticsPlanner.ScoreDelivery(priority, load.Value, option.Distance, isPlane: true) * StripScoreFactor;
            AirOptions.Add(option);
        }

        private const float ContainerMeters = 400f;
        /// <summary>A runway or a parachute that brings the same is safer.</summary>
        private const float StripScoreFactor = 0.8f;

        /// <summary>Another transport is on its way to a strip there or stands on it.</summary>
        internal static bool IsStripTaken(XZ middle, float radius, Aircraft self)
        {
            for (int i = 0; i < ActiveHelos.Count; i++)
            {
                HeloTask t = ActiveHelos[i];
                if (t.HasStrip && !(self != null && t.AircraftId == self.persistentID.Id) && XZ.Distance(FieldStrips.MiddleOf(in t.Strip), middle) < radius)
                {
                    return true;
                }
            }
            return false;
        }

        internal static void TraceStrip(FactionHQ hq, string action, in StolSite s, XZ target, int rays, int candidates, string blocked)
        {
            bool found = s.Length > 0f;
            XZ at = found ? FieldStrips.MiddleOf(in s) : target;
            TraceLogistics(hq, action, found ? (s.Hilltop ? "hilltop:" : "field:") + s.Heading.ToString("0") + ":rays_" + rays : "rays_" + rays + (blocked != null ? ":" + blocked : ""), 0, 0, at,
                (float)XZ.Distance(at, target), 0f, candidates);
        }

        /// <summary>One unit left the aircraft on a strip.</summary>
        public static void OnStripDrop(HeloTask task)
        {
            double now = Time.timeSinceLevelLoad;
            task.UnloadSince = task.UnloadSince > 0.0 ? task.UnloadSince : now;
            task.FirstDropAt = task.FirstDropAt > 0.0 ? task.FirstDropAt : now;
            task.LastDropAt = now;
            task.DroppedCount++;
        }

        /// <summary>Everything is out: the delivery is done, whatever happens on the take-off.</summary>
        public static void OnStripUnloaded(Aircraft aircraft, HeloTask task)
        {
            ReleaseDropZone(task);
            task.Delivered = true;
            XZ at = FieldStrips.MiddleOf(in task.Strip);
            TraceLogistics(task.Hq, "strip_unload", task.Kind + (task.Strip.Hilltop ? ":hilltop" : ":field"), task.NeedId, aircraft.persistentID.Id, at,
                (float)XZ.Distance(at, new XZ(task.TargetPos.x, task.TargetPos.z)), 0f, task.DroppedCount);
            OnOutpostUnloaded(task, at);
        }

        /// <summary>The landing was given up: the strip is closed for a while and the plane goes home.</summary>
        public static void OnStripFailed(Aircraft aircraft, HeloTask task, string reason)
        {
            FieldStrips.Close(in task.Strip);
            if (!task.Delivered)
            {
                AbortAirTask(aircraft, task, "strip_" + reason);
            }
        }

        private static bool LandingOn => LogisticsConfig.TransportLanding == null || LogisticsConfig.TransportLanding.Value;

        private const float LandNearNeedMeters = 3000f;

        /// <summary>
        /// The own airbase where a transport plane can land to serve <paramref name="need"/>: the one it is for, or one that vehicles can drive
        /// from. Null when no runway is long enough.
        /// </summary>
        private static string LandingBaseFor(FactionHQ hq, in LogisticsNeed need)
        {
            if (!LandingOn || need.OverWater)
            {
                return null;
            }
            string key = LogisticsPlanner.AirbaseKeyOf(need.Kind, need.AnchorKey);
            IReadOnlyCollection<AirbaseSurvey.BaseInfo> bases = AirbaseSurvey.BasesOf(hq);
            if (bases == null)
            {
                return null;
            }
            AirbaseSurvey.BaseInfo best = null;
            double bestDistance = LandNearNeedMeters;
            foreach (AirbaseSurvey.BaseInfo b in bases)
            {
                if (b.LongestLandingRunway < LogisticsConfig.MinRunway)
                {
                    continue;
                }
                double d = XZ.Distance(b.Center, need.Position);
                if (key != null ? string.Equals(b.Key, key, StringComparison.Ordinal) : d <= bestDistance)
                {
                    best = b;
                    bestDistance = d;
                }
            }
            return best?.Key;
        }

        /// <summary>The airbase a landing delivery goes to, while it is still ours.</summary>
        public static bool TryGetLandingBase(HeloTask task, out Airbase airbase)
        {
            airbase = null;
            return task.LandBaseKey != null && TryGetOwnAirbase(task.Hq, task.LandBaseKey, out airbase);
        }

        /// <summary>The highest risk at the landing zone a transport is sent to. The value of planes is not tuned yet.</summary>
        public static float TransportAlr(bool plane)
        {
            float configured = DirectorConfig.AlrTransport != null ? DirectorConfig.AlrTransport.Value : 0f;
            return plane ? Math.Max(configured, 0.25f) : TransportRisk.Alr(configured);
        }

        /// <summary>Sends a transport helicopter without a task home for good: vanilla would fly its cargo to the front again.</summary>
        public static void SendHome(Aircraft aircraft, string reason)
        {
            if (HomeBound.Add(aircraft.persistentID.Id))
            {
                GlobalPosition p = aircraft.GlobalPosition();
                TraceLogistics(aircraft.NetworkHQ, "air_abort", "vanilla:" + reason, 0, aircraft.persistentID.Id, new XZ(p.x, p.z), 0f, 0f, 0);
            }
        }

        /// <summary>A helicopter begins (<c>lz_hot</c>) or ends (<c>lz_clear</c>) its wait off a landing zone; count = seconds waited.</summary>
        public static void TraceZone(Aircraft aircraft, HeloTask task, string action, GlobalPosition zone, float distance, float adRisk, float risk,
            double held)
        {
            System.Globalization.CultureInfo c = System.Globalization.CultureInfo.InvariantCulture;
            TraceLogistics(aircraft.NetworkHQ, action, "ad=" + adRisk.ToString("0.00", c) + " all=" + risk.ToString("0.00", c),
                task != null ? task.NeedId : 0, aircraft.persistentID.Id, new XZ(zone.x, zone.z), distance, risk, (int)held);
        }

        public static bool IsHomeBound(Aircraft aircraft)
        {
            return HomeBound.Count > 0 && HomeBound.Contains(aircraft.persistentID.Id);
        }

        public static void OnLandingAborted(Aircraft aircraft, HeloTask task)
        {
            task.LandAborts++;
            TraceLogistics(task.Hq, "land_abort", task.Kind + ":" + task.LandBaseKey, task.NeedId, aircraft.persistentID.Id,
                new XZ(task.TargetPos.x, task.TargetPos.z), 0f, 0f, task.LandAborts);
            if (task.LandAborts >= RampDelivery.MaxLandingAborts)
            {
                AbortAirTask(aircraft, task, "landing");
            }
        }

        /// <summary>One physics step of a taxiing transport plane with cargo aboard, see <see cref="RampDelivery.Decide"/>.</summary>
        public static RampAction TickRampUnload(Aircraft aircraft, HeloTask task, bool hasLanded, GlobalPosition taxiStart, bool taxiEnds)
        {
            if (!TryGetLandingBase(task, out Airbase airbase))
            {
                return RampAction.Taxi;
            }
            GlobalPosition pos = aircraft.GlobalPosition();
            XZ center = AirbasePos(airbase);
            double now = Time.timeSinceLevelLoad;
            if (XZ.Distance(new XZ(pos.x, pos.z), center) > MaxAirfieldMeters)
            {
                return RampAction.Taxi; // still at the airbase it was spawned at
            }
            if (hasLanded)
            {
                RunwayControl.RestartResupplyGuard(aircraft);
                task.TaxiSince = task.TaxiSince > 0.0 ? task.TaxiSince : now;
                if (!task.Stranded && now - task.LegsCheckedAt >= 1.0)
                {
                    task.LegsCheckedAt = now;
                    BotState bot = BotRegistry.Get(aircraft);
                    task.Stranded = bot != null && RunwayControl.LegsOf(aircraft) < bot.LandingLegs;
                }
            }

            int left = 0;
            UnitCargo next = null;
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws == null || ws.WeaponInfo == null || !ws.WeaponInfo.cargo || ws.Ammo <= 0)
                {
                    continue;
                }
                left += ws.Ammo;
                for (int w = 0; next == null && w < ws.Weapons.Count; w++)
                {
                    next = ws.Weapons[w] is UnitCargo uc && uc.GetAmmoLoaded() > 0 ? uc : null;
                }
            }
            if (task.CargoSeen > left)
            {
                task.DroppedCount += task.CargoSeen - left;
                task.LastDropAt = now;
                task.LastUnloadedId = 0; // known once the vehicle has left the ramp
                task.LastUnloadAt = pos;
            }
            task.CargoSeen = left;

            Unit last = null;
            bool drives = task.LastUnloadedId != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = task.LastUnloadedId }, out last)
                && last != null && !last.disabled;
            var input = new RampInput
            {
                CargoLeft = left,
                Started = task.UnloadSince > 0.0,
                HasLanded = hasLanded,
                Stranded = task.Stranded,
                TaxiEnds = taxiEnds,
                Speed = aircraft.speed,
                RunwayClearance = RunwayClearance(airbase, aircraft.transform.position),
                Travelled = FastMath.Distance(taxiStart, pos),
                TaxiSeconds = task.TaxiSince > 0.0 ? now - task.TaxiSince : 0.0,
                SinceStart = now - task.UnloadSince,
                SinceDrop = task.LastDropAt > 0.0 ? now - task.LastDropAt : double.MaxValue,
                LastDrivesAway = drives || task.LastDropAt <= 0.0,
                LastDistance = drives ? FastMath.Distance(last.GlobalPosition(), pos) : float.MaxValue,
                Rolled = FastMath.Distance(task.LastUnloadAt, pos),
                RampClearMeters = RampDelivery.ClearMeters(task.LastExitMeters, task.LastLength,
                    next != null && next.shownDefinition != null ? next.shownDefinition.length : task.LastLength),
            };
            RampAction action = RampDelivery.Decide(in input);
            if (action == RampAction.Drop && next != null)
            {
                if (task.UnloadSince <= 0.0)
                {
                    task.UnloadSince = now;
                    task.FirstDropAt = now;
                }
                if (now - task.LastPadDropAttemptAt >= 1.0)
                {
                    task.LastPadDropAttemptAt = now;
                    next.ServerCargoDrop();
                }
            }
            else if (action == RampAction.Done)
            {
                ReleaseDropZone(task);
                task.Delivered = true;
                TraceLogistics(task.Hq, "ramp_unload", task.Kind + ":" + task.LandBaseKey + (left > 0 ? ":left_" + left : ""), task.NeedId,
                    aircraft.persistentID.Id, new XZ(pos.x, pos.z), (float)(now - task.UnloadSince), 0f, task.DroppedCount);
            }
            return action;
        }

        /// <summary>LR16: marks a plane that has stopped on its landing roll at the airbase its cargo is for; false = nothing to unload here.</summary>
        public static bool TryStrand(Aircraft aircraft)
        {
            HeloTask task = LogisticsConfig.On ? TaskOf(aircraft) : null;
            if (task == null || !task.Land || task.Delivered || !TryGetLandingBase(task, out Airbase airbase))
            {
                return false;
            }
            GlobalPosition pos = aircraft.GlobalPosition();
            if (XZ.Distance(new XZ(pos.x, pos.z), AirbasePos(airbase)) > MaxAirfieldMeters)
            {
                return false;
            }
            task.Stranded = true;
            return true;
        }

        private const float MaxAirfieldMeters = 4000f;

        private static float RunwayClearance(Airbase airbase, Vector3 position)
        {
            float best = float.MaxValue;
            for (int i = 0; airbase.runways != null && i < airbase.runways.Length; i++)
            {
                Airbase.Runway r = airbase.runways[i];
                if (r == null || r.Start == null || r.End == null)
                {
                    continue;
                }
                Vector3 d = r.GetNearestPoint(position, extend: false) - position;
                d.y = 0f;
                best = Math.Min(best, d.magnitude);
            }
            return best;
        }

        /// <summary>What a flight for <paramref name="need"/> should carry; <paramref name="info"/> = the own airbase it serves, if any.</summary>
        private static CargoRequest RequestFor(FactionHQ hq, in LogisticsNeed need, AirbaseSurvey.BaseInfo info, bool transportPlane)
        {
            bool mix = LogisticsConfig.MixedCargoPackages == null || LogisticsConfig.MixedCargoPackages.Value;
            var r = new CargoRequest { Kind = need.RequiredCargo, Role = need.Role, Count = need.Deficit, Upgrade = need.Upgrade,
                MinRange = need.MinRange, MinCaptureStrength = need.MinStrength };
            if (info != null)
            {
                r.RadarPresent = info.HasRadar;
                r.Extras = mix;
                r.Missing = info.Missing;
                r.AmmoMissing = !info.HasAmmo;
                r.RepairMissing = !info.HasRepair;
                r.SalvoFillers = AirbaseAssessment.SalvoFillers(info.Importance, info.Pressure);
                r.WantArtillery = WantsArtillery(hq, info);
                r.MinRange = info.NearestTarget;
                if (mix && need.Kind == LogisticsNeedKind.AirbaseAd)
                {
                    r.Count = 1; // one of each missing role before a second of the same
                }
            }
            else if (transportPlane && (need.Kind == LogisticsNeedKind.StratolanceRadar || need.Kind == LogisticsNeedKind.HoldAdReplace))
            {
                r.Extras = mix;
                r.SalvoFillers = 1;
            }
            r.FillBay = mix && transportPlane && !need.OverWater;
            if (need.Kind == LogisticsNeedKind.AdOutpost)
            {
                r.Extras = true;
                r.Missing = new AdCounts { Intercept = 1, Mid = 1, Long = 1 };
                r.AmmoMissing = true;
                r.FillBay = transportPlane;
                return r;
            }
            r.FillKeepsAirdrop = info == null; // a landing would leave the load at an airbase, not where it is needed
            return r;
        }

        /// <summary>
        /// A delivery to an airbase serves several of its needs at once: none is given out again before the next survey has seen the load.
        /// </summary>
        private static void AssignAirbaseNeeds(FactionState state, string airbaseKey, bool airDefence, bool artillery, uint assigned)
        {
            for (int i = 0; i < state.Needs.Count; i++)
            {
                LogisticsNeed n = state.Needs[i];
                if (((airDefence && n.Kind == LogisticsNeedKind.AirbaseAd) || (artillery && n.Kind == LogisticsNeedKind.AirbaseArtillery))
                    && !n.HasActiveAssignment
                    && string.Equals(LogisticsPlanner.AirbaseKeyOf(n.Kind, n.AnchorKey), airbaseKey, StringComparison.Ordinal))
                {
                    n.AssignedHeloId = assigned;
                    state.Needs[i] = n;
                }
            }
        }

        private static bool HasStockedPlane(FactionHQ hq, List<(Airbase airbase, float distance)> sortedAirbases, int reserve, bool respect)
        {
            if (DirectorConfig.AllowVanillaTransportPlanes == null || !DirectorConfig.AllowVanillaTransportPlanes.Value)
            {
                return false;
            }
            List<AircraftDefinition> types = Encyclopedia.i.aircraft;
            for (int t = 0; t < types.Count; t++)
            {
                AircraftDefinition def = types[t];
                if (def != null && SortieFactory.IsTransportPlane(def)
                    && hq.AircraftSupply.TryGetValue(def, out FactionHQ.RuntimeSupply sup) && SortieGates.HasStock(sup.Count, reserve)
                    && !(respect && hq.restrictedAircraft.Contains(def.jsonKey)) && HasSpawnableAirbase(def, sortedAirbases))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Spot of the next vehicle of a delivery: next to each other around the target, a launcher that came without its radar next to
        /// the one that stands at the airbase, and air defence that works alone on the perimeter of the own airbase it was brought to.
        /// </summary>
        private static GlobalPosition NextSlot(HeloTask task, UnitDefinition def) => OffTaxiways(task.Hq, task.Kind, SlotOf(task, def));

        /// <summary>
        /// TX11: a vehicle that will stand there for good does not stand on a taxiway: on that of Airbase2 one sent every plane back to its
        /// hangar for a whole match (tracker #158). Without a clear place nearby the point stays.
        /// </summary>
        private static GlobalPosition OffTaxiways(FactionHQ hq, LogisticsNeedKind kind, GlobalPosition p)
        {
            switch (kind)
            {
                case LogisticsNeedKind.StratolanceRadar:
                case LogisticsNeedKind.AirbaseAd:
                case LogisticsNeedKind.HoldAdReplace:
                case LogisticsNeedKind.ForwardAd:
                case LogisticsNeedKind.BaseGarrison:
                case LogisticsNeedKind.AirbaseArtillery:
                    break;
                default:
                    return p;
            }
            var from = new XZ(p.x, p.z);
            return Airfield.Taxiways.TryMoveOff(hq, p.x, p.z, (x, z) => IsFreeGround(hq, new XZ(x, z), from), out float sx, out float sz)
                ? ResolveDryPoint(new XZ(sx, sz), 0f) : p;
        }

        private static GlobalPosition SlotOf(HeloTask task, UnitDefinition def)
        {
            if (task.Kind == LogisticsNeedKind.AdOutpost)
            {
                return OutpostSlot(task);
            }
            var target = new XZ(task.TargetPos.x, task.TargetPos.z);
            if (LogisticsCatalog.NeedsExternalRadar(def) && !task.Kinds.Carries(CargoKind.Radar))
            {
                AirbaseSurvey.BaseInfo info = AirbaseSurvey.Get(task.Hq, LogisticsPlanner.AirbaseKeyOf(task.Kind, task.AnchorKey));
                if (info != null && info.HasRadar)
                {
                    return ResolveDryPoint(LogisticsPlanner.SpreadSlot(info.RadarPos, ++task.SlotsUsed, 90f), 40f);
                }
            }
            // The first vehicle of an AirbaseAd delivery already has a perimeter spot: the need's own position.
            if ((task.Kind != LogisticsNeedKind.AirbaseAd || task.SlotsUsed > 0) && TryPerimeterSlot(task, def, out GlobalPosition perimeter))
            {
                return perimeter;
            }
            int index = task.SlotsUsed++;
            return index == 0 ? task.TargetPos : ResolveDryPoint(LogisticsPlanner.SpreadSlot(target, index), 40f);
        }

        /// <summary>
        /// A dry spot off the runways on the perimeter of the own airbase <paramref name="task"/> serves, as far as possible from the air
        /// defence that stands there and from the spots other vehicles are driving or falling to.
        /// </summary>
        private static bool TryPerimeterSlot(HeloTask task, UnitDefinition def, out GlobalPosition slot)
        {
            slot = default;
            if (LogisticsCatalog.RoleOf(def) != GroundRole.AirDefence || LogisticsCatalog.NeedsExternalRadar(def))
            {
                return false;
            }
            FactionHQ hq = task.Hq;
            AirbaseSurvey.BaseInfo info = AirbaseSurvey.Get(hq, LogisticsPlanner.AirbaseKeyOf(task.Kind, task.AnchorKey));
            if (info == null)
            {
                return false;
            }
            TakenSpots.Clear();
            TakenSpots.AddRange(info.AdSpots);
            for (int i = 0; i < ActiveGround.Count; i++)
            {
                if (ActiveGround[i].Hq == hq)
                {
                    TakenSpots.Add(new XZ(ActiveGround[i].TargetPos.x, ActiveGround[i].TargetPos.z));
                }
            }
            foreach (var kv in PendingAirdrops)
            {
                if (kv.Value.Hq == hq && Time.timeSinceLevelLoad - kv.Value.DroppedAt < 180.0) // else it died in the air
                {
                    TakenSpots.Add(new XZ(kv.Value.TargetPos.x, kv.Value.TargetPos.z));
                }
            }
            if (!LogisticsPlanner.TryComputeViewSpot(info.Center, TakenSpots, LogisticsPlanner.AdRingMeters(LogisticsCatalog.AdRolesOf(def)),
                p => IsFreeGround(hq, p, info.Center), ViewFrom(hq, info.Center), out XZ spot))
            {
                return false;
            }
            slot = ResolveDryPoint(spot, 40f);
            return true;
        }

        private static bool IsFreeGround(FactionHQ hq, XZ p, XZ center)
        {
            return DropGround.IsReachable(CargoRun.GroundOrNull, p, center) && (TerrainMap.Grid == null || TerrainMap.Grid.SampleHeight((float)p.X, (float)p.Z) > 1f)
                && !IsNearAnyRunway(hq, new GlobalPosition((float)p.X, 0f, (float)p.Z), 40f)
                && Airfield.Taxiways.IsClear(hq, (float)p.X, (float)p.Z);
        }

        /// <summary>Binds a freshly spawned transport aircraft (helo or C-75 Mercator) to its pending <see cref="HeloTask"/>.</summary>
        public static void OnAircraftSpawned(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.NetworkHQ == null || aircraft.Player != null)
            {
                return;
            }
            bool isHelo = SortieFactory.IsTransportCapable(aircraft.definition);
            bool isPlane = SortieFactory.IsTransportPlane(aircraft.definition);
            if (!isHelo && !isPlane)
            {
                return;
            }
            CargoKind carried = LogisticsCatalog.CargoKindOfAircraft(aircraft);
            bool troops = LogisticsCatalog.CarriesTroops(aircraft);
            for (int i = ActiveHelos.Count - 1; i >= 0; i--)
            {
                HeloTask ht = ActiveHelos[i];
                if (ht.Hq == aircraft.NetworkHQ && ht.AircraftId == 0 && ht.IsPlane == isPlane
                    && (ht.Troops == troops || (!troops && carried == CargoKind.None))
                    && (carried == CargoKind.None || ht.Cargo == carried || ht.Kinds.Carries(carried) || isPlane))
                {
                    ht.AircraftId = aircraft.persistentID.Id;
                    return;
                }
            }
        }

        /// <summary>
        /// 0.35: resolves the live airdrop target position for <paramref name="task"/>; for a ship the point where it meets the supplies
        /// (<see cref="NavalDrop.Aim"/>, tracker #93), kept once the first unit is out.
        /// </summary>
        public static bool TryResolveAirdropTarget(Aircraft aircraft, HeloTask task, out GlobalPosition dropTarget, out bool overWater)
        {
            dropTarget = task != null ? task.TargetPos : default;
            overWater = task != null && task.OverWater;
            if (task == null)
            {
                return false;
            }
            if (task.TargetUnitId != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = task.TargetUnitId }, out Unit u)
                && u != null && !u.disabled)
            {
                GlobalPosition gp = u.GlobalPosition();
                if (task.OverWater)
                {
                    if (task.FirstDropAt > 0.0)
                    {
                        return true;
                    }
                    GlobalPosition self = aircraft.GlobalPosition();
                    Vector3 vel = u.rb != null ? u.rb.linearVelocity : Vector3.zero;
                    XZ aim = NavalDrop.Aim(new XZ(self.x, self.z), aircraft.speed, aircraft.radarAlt, new XZ(gp.x, gp.z), new XZ(vel.x, vel.z),
                        CargoRun.NavalReach(aircraft, task));
                    gp = new GlobalPosition((float)aim.X, 0f, (float)aim.Z);
                }
                task.TargetPos = gp;
                dropTarget = gp;
                return true;
            }
            return !task.OverWater;
        }

        /// <summary>True when the predicted ground-vehicle parachute landing zone along <paramref name="dirFlat"/> is dry land (not water).</summary>
        public static bool IsDropCorridorDry(GlobalPosition releasePos, Vector3 dirFlat, float leadMeters)
        {
            if (TerrainMap.Grid == null)
            {
                return true;
            }
            Vector3 d = dirFlat.sqrMagnitude > 0.01f ? dirFlat.normalized : Vector3.forward;
            float cx = releasePos.x + d.x * leadMeters;
            float cz = releasePos.z + d.z * leadMeters;
            if (TerrainMap.Grid.SampleHeight(cx, cz) <= 1.0f)
            {
                return false;
            }
            float bx = releasePos.x + d.x * Math.Max(0f, leadMeters - 80f);
            float bz = releasePos.z + d.z * Math.Max(0f, leadMeters - 80f);
            return TerrainMap.Grid.SampleHeight(bx, bz) > 0.5f;
        }

        /// <summary>
        /// 0.35: called by <c>GroundVehicleAirdropPatch</c> when a vehicle exits a transport aircraft on parachutes.
        /// Records its intended tactical slot and <c>HoldOnDrop</c> policy so <see cref="OnAirdropLanded"/> can
        /// lock or reposition it after <c>CargoDeploymentSystem.LandSequence</c> finishes.
        /// </summary>
        public static void RegisterAirdroppedUnit(Aircraft carrier, GroundVehicle dropped)
        {
            if (dropped == null || dropped.disabled || !dropped.IsServer)
            {
                return;
            }
            HeloTask task = carrier != null ? TaskOf(carrier) : null;
            GroundRole role = LogisticsCatalog.RoleOf(dropped.definition);
            if (task == null && role != GroundRole.Repair)
            {
                return;
            }
            bool hold = task != null ? (task.HoldOnDrop || role == GroundRole.Repair || role == GroundRole.Radar || role == GroundRole.AirDefence) : true;
            // Frontline assault armor rolls forward; any SHORAD/AD or repair unit dropped alongside still holds or protects.
            if (task != null && !task.HoldOnDrop && role == GroundRole.Armor)
            {
                hold = false;
            }
            if (task != null)
            {
                RegisterGarrison(task.Hq, task.Kind, task.AnchorKey, dropped);
            }
            PendingAirdrops[dropped.persistentID.Id] = new PendingAirdrop
            {
                Hq = task != null ? task.Hq : dropped.NetworkHQ,
                NeedId = task != null ? task.NeedId : 0,
                AnchorKey = task?.AnchorKey,
                Kind = task != null ? task.Kind : LogisticsNeedKind.AirbaseRepair,
                TargetPos = task != null ? NextSlot(task, dropped.definition) : dropped.GlobalPosition(),
                HoldOnDrop = hold,
                RallyPos = task != null ? task.RallyPos : default,
                HasRallyPos = task != null && task.HasRallyPos,
                DroppedAt = Time.timeSinceLevelLoad,
            };
        }

        /// <summary>
        /// 0.35: called by <c>CargoDeploymentHoldPatch</c> when <c>CargoDeploymentSystem</c> is destroyed 5 s after touchdown
        /// (right after vanilla resets <c>SetHoldPosition(false)</c>). Locks defensive units on position or drives them into
        /// their exact tactical slot when they came down more than 150 m from it (up to 5 km, over land).
        /// </summary>
        public static void OnAirdropLanded(GroundVehicle gv)
        {
            if (gv == null || gv.disabled || !gv.IsServer)
            {
                return;
            }
            uint id = gv.persistentID.Id;
            if (!PendingAirdrops.TryGetValue(id, out PendingAirdrop pa))
            {
                if (LogisticsCatalog.RoleOf(gv.definition) == GroundRole.Repair)
                {
                    gv.SetHoldPosition(true);
                }
                return;
            }
            PendingAirdrops.Remove(id);

            float drift = FastMath.Distance(gv.GlobalPosition(), pa.TargetPos);
            bool mobile = LogisticsCatalog.IsMobile(gv);
            if (pa.Kind == LogisticsNeedKind.BaseGarrison && LogisticsCatalog.RoleOf(gv.definition) == GroundRole.Armor
                && !Garrison.ContainsKey(id))
            {
                pa.HoldOnDrop = false; // the request stopped while it was under the parachute
            }
            GlobalPosition landed = gv.GlobalPosition();
            bool dryPath = HasDryPath(new XZ(landed.x, landed.z), new XZ(pa.TargetPos.x, pa.TargetPos.z));
            if (pa.HoldOnDrop && LogisticsPlanner.StoppedShort(drift) && !HasWay(landed, pa.TargetPos))
            {
                RoadReach.SetTarget(pa.TargetPos);
                if (!mobile || LogisticsPlanner.NoRoadAround(drift, RoadReach.MetersFrom(landed)))
                {
                    MarkCutOff(gv);
                    TraceLogistics(pa.Hq, "airdrop_cutoff", pa.Kind.ToString(), pa.NeedId, id, new XZ(pa.TargetPos.x, pa.TargetPos.z), drift, 0f, 1);
                    return;
                }
            }
            PostDropAction action = LogisticsPlanner.EvaluatePostDropAction(pa.HoldOnDrop, drift, mobile, dryPath);
            if (action == PostDropAction.HoldImmediately)
            {
                gv.SetHoldPosition(true);
                MarkStray(gv, drift);
                TraceLogistics(pa.Hq, "airdrop_hold", pa.Kind.ToString(), pa.NeedId, id, new XZ(pa.TargetPos.x, pa.TargetPos.z), drift, 0f, 1);
            }
            else if (action == PostDropAction.MoveToSlotAndHold)
            {
                float drive = OrderDelivery(gv, pa.TargetPos);
                ActiveGround.Add(new GroundTask
                {
                    Hq = pa.Hq,
                    NeedId = pa.NeedId,
                    AnchorKey = pa.AnchorKey,
                    Kind = pa.Kind,
                    VehicleId = id,
                    TargetPos = pa.TargetPos,
                    SlotId = 0,
                    AssignedAt = Time.timeSinceLevelLoad,
                    CommandSent = true,
                    StartDistance = drive,
                    LastProgressPos = gv.GlobalPosition(),
                    LastProgressAt = Time.timeSinceLevelLoad,
                });
                TraceLogistics(pa.Hq, "airdrop_relocate", pa.Kind.ToString(), pa.NeedId, id, new XZ(pa.TargetPos.x, pa.TargetPos.z), drift, 0f, 1);
            }
            else
            {
                gv.SetHoldPosition(false);
                if (pa.HasRallyPos)
                {
                    gv.UnitCommand?.SetDestination(pa.RallyPos, playerCommand: false);
                }
                TraceLogistics(pa.Hq, "airdrop_assault", pa.Kind.ToString(), pa.NeedId, id, new XZ(pa.TargetPos.x, pa.TargetPos.z), drift, 0f, 1);
            }
        }

        /// <summary>Returns the active Nucleus logistics task for <paramref name="aircraft"/>, or null if vanilla.</summary>
        public static HeloTask TaskOf(Aircraft aircraft)
        {
            if (aircraft == null || ActiveHelos.Count == 0)
            {
                return null;
            }
            uint id = aircraft.persistentID.Id;
            for (int i = 0; i < ActiveHelos.Count; i++)
            {
                if (ActiveHelos[i].AircraftId == id)
                {
                    return ActiveHelos[i];
                }
            }
            return null;
        }

        /// <summary>
        /// Computes or validates a safe, flat, dry, off-runway touchdown point for <paramref name="task"/>.
        /// Returns false if the LZ is no longer safe (e.g. overrun by enemy ground units) or there is no flat ground (<see cref="HeloTask.NoSite"/>).
        /// </summary>
        public static bool TryResolveHeloTouchdown(Aircraft aircraft, HeloTask task, out GlobalPosition touchdown)
        {
            touchdown = task.TouchdownPos;
            if (aircraft == null || task == null || task.Hq == null)
            {
                return false;
            }
            XZ targetXz = new XZ(task.TargetPos.x, task.TargetPos.z);
            if (task.Kind == LogisticsNeedKind.HoldAdReplace && IsEnemyGroundNear(task.Hq, targetXz, LogisticsConfig.Tuning.HoldAdEnemyClearMeters))
            {
                return false;
            }
            if (!FollowSupply(aircraft, task))
            {
                return false;
            }
            if (task.HasTouchdown)
            {
                touchdown = task.TouchdownPos;
                return true;
            }
            if (task.NoSite)
            {
                return false;
            }

            // Refresh LandSupply target from the live unit so the helo lands directly beside its current position.
            if (task.Kind == LogisticsNeedKind.LandSupply && task.TargetUnitId != 0
                && UnitRegistry.TryGetUnit(new PersistentID { Id = task.TargetUnitId }, out Unit liveUnit)
                && liveUnit != null && !liveUnit.disabled)
            {
                task.TargetPos = liveUnit.GlobalPosition();
            }

            float minR = task.Kind == LogisticsNeedKind.LandSupply ? 25f
                : task.Kind == LogisticsNeedKind.StratolanceRadar ? 45f
                : 120f;
            float maxR = task.Kind == LogisticsNeedKind.LandSupply ? 75f
                : task.Kind == LogisticsNeedKind.StratolanceRadar ? 160f
                : 380f;
            if (task.CaptureKey != null && TryGetCaptureBase(task, out Airbase captureBase))
            {
                maxR = Math.Min(maxR, captureBase.SavedAirbase.CaptureRange * 0.6f);
                minR = Math.Min(minR, maxR * 0.5f);
            }
            GlobalPosition best = task.TargetPos;
            float bestSlope = 90f;

            bool found = TryProbeFlatTouchdownRing(task, minR, maxR, ref best, ref bestSlope);
            if (!found && task.Kind == LogisticsNeedKind.LandSupply)
            {
                // Steep terrain right next to the depleted unit: fall back to a slightly wider ring (GroundRearmShuttle bridges the gap for mobile units).
                found = TryProbeFlatTouchdownRing(task, 80f, 220f, ref best, ref bestSlope);
            }
            else if (!found && task.CaptureKey == null)
            {
                found = TryProbeFlatTouchdownRing(task, maxR, 400f, ref best, ref bestSlope); // vehicles drive the rest
            }
            if (!found && task.CaptureKey == null)
            {
                task.NoSite = true; // on a steep slope the helicopter tips over
                for (int i = 0; i < DeliveryFailures.Limit && !task.NoSiteCounted; i++)
                {
                    HeloLosses.Lost(FactionName(task.Hq), task.AnchorKey, Time.timeSinceLevelLoad); // the next one would find none either
                }
                task.NoSiteCounted = true;
                return false;
            }

            task.TouchdownPos = best;
            task.HasTouchdown = true;
            if (!task.DropZoneRegistered && task.Hq != null)
            {
                task.Hq.RegisterDropZone(best);
                task.DropZoneRegistered = true;
            }
            touchdown = best;
            return true;
        }

        /// <summary>The ground straight below or above <paramref name="probe"/>, if a helicopter can stand there: flat, dry, clear of runways.</summary>
        /// <param name="noBuildings">Not on a roof either.</param>
        internal static bool TryFlatGround(FactionHQ hq, GlobalPosition probe, float maxSlope, out GlobalPosition ground, out float slope, bool noBuildings = false)
        {
            ground = default;
            slope = 90f;
            Vector3 local = probe.ToLocalPosition();
            if (!Physics.Linecast(local + Vector3.up * 2000f, local - Vector3.up * 2000f, out RaycastHit hit, PhysicsLayers.StaticsMask)
                || hit.point.y <= Datum.LocalSeaY + 1.5f)
            {
                return false;
            }
            slope = Vector3.Angle(hit.normal, Vector3.up);
            if (slope >= maxSlope || (noBuildings && hit.collider.GetComponentInParent<Unit>() != null))
            {
                return false;
            }
            ground = hit.point.ToGlobalPosition();
            return !IsNearAnyRunway(hq, ground, 90f);
        }

        private static bool TryProbeFlatTouchdownRing(HeloTask task, float minR, float maxR, ref GlobalPosition best, ref float bestSlope)
        {
            bool found = false;
            for (int ring = 0; ring < 3; ring++)
            {
                float r = Mathf.Lerp(minR, maxR, ring / 2f);
                for (int k = 0; k < 12; k++)
                {
                    float ang = (k / 12f) * Mathf.PI * 2f;
                    GlobalPosition probe = new GlobalPosition(
                        task.TargetPos.x + Mathf.Cos(ang) * r,
                        task.TargetPos.y,
                        task.TargetPos.z + Mathf.Sin(ang) * r);
                    if (!TryFlatGround(task.Hq, probe, Mathf.Min(15f, bestSlope), out GlobalPosition cand, out float slope))
                    {
                        continue;
                    }
                    bestSlope = slope;
                    best = cand;
                    found = true;
                    if (slope < 3f)
                    {
                        break;
                    }
                }
                if (bestSlope < 6f)
                {
                    break;
                }
            }
            return found;
        }

        /// <summary>
        /// Relocates a mobile vehicle unloaded on a spawn pad (e.g. AirbaseAd, BaseGarrison, StratolanceRadar)
        /// from the helipad to its assigned tactical slot via <see cref="UnitCommand"/> and tracks it in <see cref="ActiveGround"/>.
        /// </summary>
        public static void RegisterPadDroppedRelocation(HeloTask task, GroundVehicle gv)
        {
            if (task == null || gv == null || gv.disabled || !gv.IsServer || !LogisticsCatalog.IsMobile(gv))
            {
                return;
            }
            GlobalPosition slot = NextSlot(task, gv.definition);
            float dist = FastMath.Distance(gv.GlobalPosition(), slot);
            if (dist <= 120f)
            {
                return;
            }
            float drive = OrderDelivery(gv, slot);
            ActiveGround.Add(new GroundTask
            {
                Hq = task.Hq,
                NeedId = task.NeedId,
                AnchorKey = task.AnchorKey,
                Kind = task.Kind,
                VehicleId = gv.persistentID.Id,
                TargetPos = slot,
                SlotId = task.SlotId,
                AssignedAt = Time.timeSinceLevelLoad,
                CommandSent = true,
                StartDistance = drive,
                LastProgressPos = gv.GlobalPosition(),
                LastProgressAt = Time.timeSinceLevelLoad,
            });
            TraceLogistics(task.Hq, "pad_drop_relocate", task.Kind.ToString(), task.NeedId, gv.persistentID.Id,
                new XZ(slot.x, slot.z), dist, 0f, 1);
        }

        /// <summary>Traces a missed airdrop pass and what kept the cargo aboard.</summary>
        public static void TraceMissedPass(Aircraft aircraft, HeloTask task, float distance)
        {
            TraceLogistics(task.Hq, "airdrop_missed", task.Kind.ToString(), task.NeedId, aircraft.persistentID.Id,
                new XZ(task.TargetPos.x, task.TargetPos.z), distance, 0f, task.MissedPasses);
            var e = TraceEvent.Of(Subsystem.Logistics, TraceKind.AirdropMiss);
            e.A = task.RunBlock ?? "late";
            e.B = task.IsPlane ? "plane" : "helo";
            e.I0 = task.NeedId;
            e.I1 = task.MissedPasses;
            e.I2 = CargoRun.UnitsAboard(aircraft);
            e.F0 = distance;
            e.F1 = task.MissLate;
            e.F2 = task.RunLateMeters;
            e.F3 = task.MissRadarAlt;
            e.F4 = task.MissSink;
            e.F5 = task.MissSpeed;
            e.F6 = task.MissOffLine;
            TraceLog.Emit(ref e, BotRegistry.Get(aircraft));
        }

        /// <summary>True when the own airbase this need serves has another owner now, or none. An unknown airbase counts as held.</summary>
        private static bool IsBaseLost(FactionHQ hq, LogisticsNeedKind kind, string anchorKey)
        {
            string key = LogisticsPlanner.AirbaseKeyOf(kind, anchorKey);
            return key != null && FactionRegistry.airbaseLookup.TryGetValue(key, out Airbase ab) && ab != null && ab.CurrentHQ != hq;
        }

        /// <summary>
        /// True when the airbase <paramref name="task"/> flies to was lost on the way and nothing has been dropped yet: the caller
        /// must <see cref="TryRetask"/> or abort instead of delivering to the enemy.
        /// </summary>
        public static bool IsTargetBaseLost(HeloTask task)
        {
            if (task == null || task.Delivered || task.FirstDropAt > 0.0)
            {
                return false;
            }
            return IsBaseLost(task.Hq, task.Kind, task.AnchorKey) || (task.Land && !task.HasStrip && !TryGetLandingBase(task, out _));
        }

        public const string CapturePrefix = "capture_";
        private const double CaptureLossSeconds = 600.0;
        private const double CaptureNextSeconds = 120.0;

        /// <summary>The airbase a capture goes to; false when it is gone.</summary>
        public static bool TryGetCaptureBase(HeloTask task, out Airbase airbase)
        {
            airbase = null;
            return task.CaptureKey != null && FactionRegistry.airbaseLookup.TryGetValue(task.CaptureKey, out airbase) && airbase != null
                && !airbase.disabled && airbase.SavedAirbase != null;
        }

        public static void OnCaptureStarted(Aircraft aircraft, HeloTask task, Airbase airbase)
        {
            task.CaptureSince = Time.timeSinceLevelLoad;
            TraceLogistics(task.Hq, "capture_start", task.CaptureKey, task.NeedId, aircraft.persistentID.Id, AirbasePos(airbase),
                FastMath.Distance(aircraft.GlobalPosition(), airbase.center.GlobalPosition()), 0f, 1);
        }

        /// <summary>The infantry goes home, successful or not. The task stays until the helicopter is gone.</summary>
        public static void OnCaptureEnded(Aircraft aircraft, HeloTask task, string reason)
        {
            ReleaseDropZone(task);
            task.Delivered = true;
            DelayCapture(task.Hq, reason == "captured" ? CaptureNextSeconds : CaptureLossSeconds);
            double held = task.CaptureSince > 0.0 ? Time.timeSinceLevelLoad - task.CaptureSince : 0.0;
            TraceLogistics(task.Hq, "capture_end", task.CaptureKey + ":" + reason, task.NeedId, aircraft.persistentID.Id,
                new XZ(task.TargetPos.x, task.TargetPos.z), (float)held, 0f, reason == "captured" ? 1 : 0);
        }

        /// <summary>Gives a loaded transport another open need for the same cargo. False when there is none in reach or fuel is low.</summary>
        public static bool TryRetask(Aircraft aircraft, HeloTask task, string reason)
        {
            if (aircraft.GetFuelLevel() < RetaskMinFuel || !States.TryGetValue(task.Hq, out FactionState state))
            {
                return false;
            }
            FactionHQ hq = task.Hq;
            RiskGrid grid = RiskConfig.On ? RiskMap.GridOf(hq) : null;
            float alr = TransportAlr(task.IsPlane);
            GlobalPosition gp = aircraft.GlobalPosition();
            RiskMask mask = RiskRoutes.MaskOf(BotRegistry.Get(aircraft));
            int idx = LogisticsPlanner.PickRetaskNeed(state.Needs, task.Cargo, new XZ(gp.x, gp.z), task.IsPlane,
                n => n.Kind != LogisticsNeedKind.AdOutpost && !IsBaseLost(hq, n.Kind, n.AnchorKey) && !(task.IsPlane && IsBaseFalling(hq, in n)) && (n.Role == AdRole.None || task.Load.Of(n.Role) > 0)
                    && (!task.Land || LandingBaseFor(hq, in n) != null)
                    && (!task.IsPlane || task.Land || !NoDropGround.Blocked(FactionName(hq), n.AnchorKey, Time.timeSinceLevelLoad))
                    && (task.IsPlane || !HeloLosses.Blocked(FactionName(hq), n.AnchorKey, Time.timeSinceLevelLoad))
                    && (grid == null || grid.RiskAt(n.Position.X, n.Position.Z, RiskBands.Low) <= alr)
                    // Also the way there: #3437 took a safe place behind two SAMs (tracker #136). Last, because it plans a route.
                    && (task.IsPlane || grid == null
                        || Director.FactionDirector.RouteMax(grid, new XZ(gp.x, gp.z), n.Position, RiskBands.Low, alr, mask) <= alr));
            if (idx < 0)
            {
                return false;
            }
            LogisticsNeed need = state.Needs[idx];
            double now = Time.timeSinceLevelLoad;
            ReleaseDropZone(task);
            int lostNeed = task.NeedId;
            task.NeedId = need.Id;
            task.AnchorKey = need.AnchorKey;
            task.Kind = need.Kind;
            task.TargetPos = need.OverWater
                ? new GlobalPosition((float)need.Position.X, 0f, (float)need.Position.Z)
                : OffTaxiways(hq, need.Kind, ResolveDryPoint(need.Position, need.Kind == LogisticsNeedKind.StratolanceRadar ? 90f : 220f));
            task.TouchdownPos = task.TargetPos;
            task.HasTouchdown = false;
            task.NoSite = false;
            task.NoSiteCounted = false;
            task.UnloadHere = false;
            ResetRun(task);
            task.HoldOnDrop = need.HoldOnDrop;
            task.SlotId = need.Kind == LogisticsNeedKind.HoldAdReplace ? need.Id : 0;
            task.AssignedAt = now;
            task.DisplayName = DisplayNameOf(need.Kind);
            task.TargetUnitId = need.TargetUnitId;
            task.OverWater = need.OverWater;
            task.RallyPos = need.HasRallyPoint
                ? new GlobalPosition((float)need.RallyPoint.X, 0f, (float)need.RallyPoint.Z)
                : default;
            task.HasRallyPos = need.HasRallyPoint;
            task.DropOnSpawnPad = false;
            task.LandBaseKey = task.Land ? LandingBaseFor(hq, in need) : null;
            task.HasStrip = false;
            task.LandAborts = 0;
            task.TaxiSince = 0.0;
            task.Stranded = false;
            task.MissedPasses = 0;
            task.GoingAround = false;
            need.AssignedHeloId = aircraft.persistentID.Id;
            state.Needs[idx] = need;
            if (need.Kind == LogisticsNeedKind.HoldAdReplace)
            {
                HoldPositionTracker.MarkAttempt(hq, need.Id, now);
            }
            TraceLogistics(hq, "air_retask", need.Kind + ":" + reason + ":" + lostNeed, need.Id, aircraft.persistentID.Id, need.Position,
                (float)XZ.Distance(new XZ(gp.x, gp.z), need.Position), need.Priority, 1);
            return true;
        }

        private static void ReleaseDropZone(HeloTask task)
        {
            if (task.DropZoneRegistered && task.Hq != null)
            {
                task.Hq.DeregisterDropZone(task.TouchdownPos);
                task.DropZoneRegistered = false;
            }
        }

        /// <summary>Traces every land airbase that changed hands since the last tick.</summary>
        private static void TraceBaseOwners()
        {
            foreach (KeyValuePair<string, Airbase> kv in FactionRegistry.airbaseLookup)
            {
                Airbase ab = kv.Value;
                if (ab == null || ab.AttachedAirbase)
                {
                    continue;
                }
                FactionHQ owner = ab.CurrentHQ;
                bool known = BaseOwners.TryGetValue(kv.Key, out FactionHQ last);
                BaseOwners[kv.Key] = owner;
                if (known && !ReferenceEquals(last, owner))
                {
                    string from = last != null && last.faction != null ? last.faction.factionName : "none";
                    TraceLogistics(owner, "base_owner", kv.Key + ":from_" + from, 0, 0, AirbasePos(ab), 0f, 0f, 1);
                }
            }
        }

        /// <summary>Ends an air task that could not be delivered, which opens its need again.</summary>
        public static void AbortAirTask(Aircraft aircraft, HeloTask task, string reason)
        {
            ReleaseDropZone(task);
            if (task.Kind == LogisticsNeedKind.AirbaseCapture)
            {
                DelayCapture(task.Hq, CaptureLossSeconds);
            }
            ActiveHelos.Remove(task);
            if (task.Land || !task.IsPlane)
            {
                HomeBound.Add(aircraft.persistentID.Id);
            }
            TraceLogistics(task.Hq, "air_abort", task.Kind + ":" + reason, task.NeedId, aircraft.persistentID.Id,
                new XZ(task.TargetPos.x, task.TargetPos.z), 0f, 0f, task.MissedPasses);
        }

        private static string FactionName(FactionHQ hq) => hq != null && hq.faction != null ? hq.faction.factionName : "";

        /// <summary>Marks cargo delivered and emits a trace event.</summary>
        public static void OnHeloCargoDeployed(Aircraft aircraft, HeloTask task, int droppedCount = 1)
        {
            if (task == null || task.Delivered)
            {
                return;
            }
            ReleaseDropZone(task);
            task.Delivered = true;
            if (!task.IsPlane)
            {
                HeloLosses.Delivered(FactionName(task.Hq), task.AnchorKey);
            }
            if (task.Kind == LogisticsNeedKind.AirbaseCapture)
            {
                DelayCapture(task.Hq, CaptureNextSeconds);
            }
            TraceLogistics(task.Hq, "helo_drop", task.Kind.ToString(), task.NeedId, aircraft.persistentID.Id,
                new XZ(task.TouchdownPos.x, task.TouchdownPos.z), 0f, 0f, Math.Max(1, droppedCount));
        }

        /// <summary>
        /// Called by <c>DeployVehiclesPatch</c> when <c>FactionHQ.DeployVehicles</c> is about to spawn a vehicle.
        /// Picks the <see cref="VehicleDepot"/> closest to the most urgent ground need matching <paramref name="def"/> that has one
        /// within <c>MaxGroundDriveMeters</c> by road.
        /// </summary>
        public static bool TryGetPreferredDepot(FactionHQ hq, VehicleDefinition def, out VehicleDepot bestDepot)
        {
            bestDepot = null;
            if (!LogisticsConfig.On || !LogisticsConfig.DepotRouting.Value || hq == null || def == null || DepotSortedRef == null)
            {
                return false;
            }
            GroundRole role = LogisticsCatalog.RoleOf(def);
            if (role != GroundRole.AirDefence && role != GroundRole.Radar && role != GroundRole.Armor)
            {
                return false;
            }
            if (!States.TryGetValue(hq, out FactionState state) || state.Needs.Count == 0)
            {
                return false;
            }
            List<(VehicleDepot depot, float distance)> depots = DepotSortedRef(hq);
            if (depots == null || depots.Count == 0)
            {
                return false;
            }
            float maxDist = LogisticsConfig.Tuning.MaxGroundDriveMeters;
            VehicleDepot found = null;
            LogisticsPlanner.PickDepotNeed(state.Needs, role, LogisticsCatalog.AdRolesOf(def), n =>
            {
                VehicleDepot d = NearestDepot(depots, n.Position, maxDist);
                found = d != null ? d : found;
                return d != null;
            });
            bestDepot = found;
            return bestDepot != null;
        }

        /// <summary>The working depot with the shortest drive to <paramref name="target"/>; null when none is in reach.</summary>
        private static VehicleDepot NearestDepot(List<(VehicleDepot depot, float distance)> depots, XZ target, float maxDist)
        {
            VehicleDepot best = null;
            float bestRoad = maxDist;
            bool targetSet = false;
            for (int i = 0; i < depots.Count; i++)
            {
                VehicleDepot d = depots[i].depot;
                if (d == null || d.Disabled)
                {
                    continue;
                }
                GlobalPosition dp = d.transform.GlobalPosition();
                XZ dPos = new XZ(dp.x, dp.z);
                if (XZ.Distance(dPos, target) >= maxDist || !HasDryPath(dPos, target))
                {
                    continue;
                }
                if (!targetSet)
                {
                    RoadReach.SetTarget(OnGround(target)); // searches the road network: only when a depot is near
                    targetSet = true;
                }
                float road = LogisticsPlanner.FreeVehicleDrive((float)XZ.Distance(dPos, target), RoadReach.MetersFrom(dp), true);
                if (road < bestRoad)
                {
                    bestRoad = road;
                    best = d;
                }
            }
            return best;
        }

        private static bool HasAnyAmmo(Unit unit)
        {
            if (unit == null || unit.weaponStations == null || unit.weaponStations.Count == 0)
            {
                return true;
            }
            for (int i = 0; i < unit.weaponStations.Count; i++)
            {
                WeaponStation ws = unit.weaponStations[i];
                if (ws != null && ws.Ammo > 0)
                {
                    return true;
                }
            }
            return false;
        }

        internal static bool HasDryPath(XZ a, XZ b)
        {
            if (TerrainMap.Grid == null)
            {
                return true;
            }
            const int Samples = 8;
            for (int i = 1; i < Samples; i++)
            {
                float t = i / (float)Samples;
                float x = (float)(a.X + (b.X - a.X) * t);
                float z = (float)(a.Z + (b.Z - a.Z) * t);
                if (TerrainMap.Grid.SampleHeight(x, z) <= 0.5f)
                {
                    return false;
                }
            }
            return true;
        }

        private static GlobalPosition ResolveDryPoint(XZ xz, float searchRadius)
        {
            GlobalPosition center = new GlobalPosition((float)xz.X, 0f, (float)xz.Z);
            Vector3 local = center.ToLocalPosition();
            if (Physics.Linecast(local + Vector3.up * 2000f, local - Vector3.up * 2000f, out RaycastHit hit, PhysicsLayers.StaticsMask)
                && hit.point.y > Datum.LocalSeaY + 1f && Vector3.Angle(hit.normal, Vector3.up) < 20f)
            {
                return hit.point.ToGlobalPosition();
            }
            for (int k = 0; k < 8; k++)
            {
                float ang = (k / 8f) * Mathf.PI * 2f;
                GlobalPosition p = new GlobalPosition((float)xz.X + Mathf.Cos(ang) * searchRadius, 0f, (float)xz.Z + Mathf.Sin(ang) * searchRadius);
                Vector3 lp = p.ToLocalPosition();
                if (Physics.Linecast(lp + Vector3.up * 2000f, lp - Vector3.up * 2000f, out RaycastHit h2, PhysicsLayers.StaticsMask)
                    && h2.point.y > Datum.LocalSeaY + 1f && Vector3.Angle(h2.normal, Vector3.up) < 20f)
                {
                    return h2.point.ToGlobalPosition();
                }
            }
            return center;
        }

        internal static bool IsNearAnyRunway(FactionHQ hq, GlobalPosition pos, float clearance)
        {
            foreach (Airbase ab in hq.GetAirbases())
            {
                if (ab == null || ab.AttachedAirbase || ab.runways == null)
                {
                    continue;
                }
                for (int i = 0; i < ab.runways.Length; i++)
                {
                    Airbase.Runway rw = ab.runways[i];
                    if (rw == null || rw.Start == null || rw.End == null)
                    {
                        continue;
                    }
                    Vector3 p = pos.ToLocalPosition();
                    Vector3 closest = rw.GetNearestPoint(p, extend: false);
                    p.y = 0f;
                    closest.y = 0f;
                    float margin = clearance + 35f;
                    if ((p - closest).sqrMagnitude < margin * margin)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsInsideAnyDepot(FactionHQ hq, GlobalPosition pos, float radius)
        {
            if (DepotSortedRef == null)
            {
                return false;
            }
            List<(VehicleDepot depot, float distance)> depots = DepotSortedRef(hq);
            if (depots == null)
            {
                return false;
            }
            for (int i = 0; i < depots.Count; i++)
            {
                VehicleDepot d = depots[i].depot;
                if (d != null && !d.Disabled && FastMath.InRange(d.transform.GlobalPosition(), pos, radius))
                {
                    return true;
                }
            }
            return false;
        }

        internal static bool IsEnemyGroundNear(FactionHQ hq, XZ pos, float radius)
        {
            if (hq == null || hq.trackingDatabase == null)
            {
                return false;
            }
            foreach (var kv in hq.trackingDatabase)
            {
                TrackingInfo ti = kv.Value;
                if (ti == null || !ti.TryGetUnit(out Unit u) || u == null || u.disabled || u is Aircraft)
                {
                    continue;
                }
                GlobalPosition gp = ti.GetPosition();
                if (XZ.Distance(new XZ(gp.x, gp.z), pos) <= radius)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool AnyWithin(XZ pos, List<XZ> list, float radius)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (XZ.Distance(pos, list[i]) <= radius)
                {
                    return true;
                }
            }
            return false;
        }

        private static int CountWithin(XZ pos, List<XZ> list, float radius)
        {
            int n = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (XZ.Distance(pos, list[i]) <= radius)
                {
                    n++;
                }
            }
            return n;
        }

        private static XZ AirbasePos(Airbase ab)
        {
            GlobalPosition p = ab.center != null ? ab.center.GlobalPosition() : ab.transform.GlobalPosition();
            return new XZ(p.x, p.z);
        }

        internal static string AirbaseKey(Airbase ab)
        {
            return ab.SavedAirbase != null && !string.IsNullOrEmpty(ab.SavedAirbase.UniqueName) ? ab.SavedAirbase.UniqueName : ab.name;
        }

        private static string DisplayNameOf(LogisticsNeedKind kind)
        {
            switch (kind)
            {
                case LogisticsNeedKind.AirbaseRepair: return "Repairing Airbase (Jackknife)";
                case LogisticsNeedKind.StratolanceRadar: return "Replacing SAM Radar (HLT-R)";
                case LogisticsNeedKind.AirbaseAd: return "Deploying Airbase AD";
                case LogisticsNeedKind.HoldAdReplace: return "Replacing Hold-Pos AD";
                case LogisticsNeedKind.LandSupply: return "Resupplying Ground Ammo";
                case LogisticsNeedKind.NavalSupply: return "Resupplying Naval Ammo";
                case LogisticsNeedKind.ForwardAd: return "Deploying Forward AD";
                case LogisticsNeedKind.BaseGarrison: return "Reinforcing Airbase Garrison";
                case LogisticsNeedKind.AirbaseCapture: return "Capturing Airbase";
                case LogisticsNeedKind.AirbaseArtillery: return "Deploying Artillery";
                case LogisticsNeedKind.AdOutpost: return "Setting Up AD Outpost";
                default: return "Logistics Delivery";
            }
        }

        private static void TraceLogistics(FactionHQ hq, string action, string detail, int needId, uint unitId, XZ pos, float dist, float prio, int count,
            float straight = float.NaN, float grade = float.NaN)
        {
            var e = TraceEvent.Of(Subsystem.Logistics, TraceKind.Logistics);
            e.Faction = hq != null && hq.faction != null ? hq.faction.factionName : "none";
            e.A = action;
            e.B = detail;
            e.I0 = needId;
            e.I1 = unitId;
            e.F0 = (float)pos.X;
            e.F1 = (float)pos.Z;
            e.F2 = dist;
            e.F3 = prio;
            e.F4 = count;
            e.F5 = straight;
            e.F6 = grade;
            TraceLog.Emit(ref e, null);
        }
    }
}

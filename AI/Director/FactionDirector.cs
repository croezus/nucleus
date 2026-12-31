using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Collections;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// ROADMAP phase 5: the faction director (operational layer), server only. Every <c>TickSeconds</c> per faction (staggered):
    /// <list type="number">
    /// <item>requests from the faction's own objectives, worthy clusters of known enemy ground units and the defence of what enemy
    /// objectives target (CAP, intercepts);</item>
    /// <item>packages: members gone, target dead, timeout, request gone → release; anchors / targets refreshed;</item>
    /// <item>open requests by aged priority: risk check against the faction's risk map (route + attack ring, with and without the
    /// radar threats) → accept / need SEAD / reject; accepted ones are filled from free airborne bots by fit and distance.</item>
    /// </list>
    /// Bots get an <see cref="Assignment"/> (<see cref="BotState.Assignment"/>); target choice, idle steering, brain transit and routes
    /// read it. Knowledge = the faction's vanilla tracking database, as the risk map reads it: no cheating.
    /// </summary>
    internal static partial class FactionDirector
    {
        internal sealed class Member
        {
            public uint BotId;
            public string Label;
            public MissionType Role;
            public Assignment A;
            /// <summary>Reach of the member's role weapon (A-G / ARM / jammer), m.</summary>
            public float Range;
            public float Speed;

            /// <summary>Phase 6: the member's pair state as its element last reported it.</summary>
            public Pure.Element.PairState Pair;

            /// <summary>Anti-radar missiles on board when it got the task.</summary>
            public int StartArms;
            /// <summary>Own waiting and launch point of a heavy SEAD aircraft (<see cref="RiskRoutes.TrySeadPoint"/>).</summary>
            public XZ Hold;
            public bool HasHold;
        }

        internal sealed class Package
        {
            public int Id;
            public MissionRequest Request;
            public readonly List<Member> Members = new List<Member>(4);
            public double CreatedAt;
            public double PushTime;
            public string Roles;

            // 0.6.1: packages.
            public CheckVerdict Verdict;
            public XZ Rendezvous;
            public bool HasRendezvous;
            public float Standoff;
            public float RingRadius;
            public double SeadPush;
            public bool Pushed;
            public bool SeadPushed;
            public bool Suppressing;
            public bool WaitingForEscort;
            public uint LeadId;
            public int RecheckFailCount;

            // Slots (strike packages, FactionDirector.Slots).
            public readonly List<PackageSlot> Slots = new List<PackageSlot>(6);
            /// <summary>The push time of the members it started with; the wait for a slot counts from here.</summary>
            public double BasePush;
            /// <summary>A radar SAM covers the target: SEAD and jammer slots are open, the jammer is asked for.</summary>
            public bool Covered;
            /// <summary>One of the few packages that sorties are ordered for.</summary>
            public bool Main;
            public bool WaitingForSlots;
            /// <summary>No jammer slot: another aircraft reaches the radar from its station (<see cref="ClaimCover"/>).</summary>
            public bool JamLeftToOther;
            public readonly RiskMask Mask = new RiskMask();

            // Coordinated pair salvo state (SEAD / Strike).
            public Pure.Tactics.SalvoState SalvoState;
            public double SalvoStartedAt = double.NaN;
            public int SalvoId;
            public int SalvoInitialShooters;
            public double SalvoImpactAt = double.NaN;
            public double SalvoLatestLaunchAt = double.NaN;
            public readonly Pure.Tactics.SalvoPlanResult SalvoPlan = new Pure.Tactics.SalvoPlanResult();
            public readonly HashSet<uint> SalvoFiredBots = new HashSet<uint>();

            // Raid: where its first aircraft came from, the chance to get there as last estimated, and whether a weapon was released.
            public XZ RaidOrigin;
            public float RaidReach;
            public bool RaidReleased;
            /// <summary>Two aircraft on a surface target: how they go in, their entry points (as <see cref="Members"/> by id) and since when.</summary>
            public RaidPairPlan RaidPair;
            public uint RaidFirst;
            public XZ RaidEntryFirst;
            public XZ RaidEntrySecond;
            public double RaidBeganAt = double.NaN;
        }

        internal sealed class DirectorState
        {
            public FactionHQ Hq;
            public string Name;
            public readonly RequestQueue Queue = new RequestQueue();
            public readonly List<Package> Packages = new List<Package>(8);
            public int NextPackageId = 1;
            /// <summary>Active operations, and failed ones while their area is paused.</summary>
            public readonly List<Operation> Operations = new List<Operation>(4);
            public int NextOperationId = 1;
            public double NextTick;
            public int Ticks;
            /// <summary>What logistics weighs its needs by, as of the last tick; null before the first.</summary>
            public Pure.Logistics.LogisticsPicture Logistics;
            /// <summary>Airbase and time of the sorties launched lately, oldest first.</summary>
            public readonly List<KeyValuePair<string, double>> Launches = new List<KeyValuePair<string, double>>(32);
            public float LastMs;
            public int Objectives;
            public readonly Dictionary<string, long> ObjSig = new Dictionary<string, long>(StringComparer.Ordinal);
            /// <summary>Required slots no aircraft in the air could fill at the last finished plan, highest priority first (0.6.2 sorties).</summary>
            public List<SortieDemand> Demands = new List<SortieDemand>(8);
            /// <summary>The list the running plan fills; it takes the place of <see cref="Demands"/> when the plan is complete.</summary>
            public List<SortieDemand> NextDemands = new List<SortieDemand>(8);
            /// <summary>0.22.4: live ring buffer of human-readable director decisions for the Debug UI.</summary>
            public readonly RingBuffer<DirectorDecision> Decisions = new RingBuffer<DirectorDecision>(64);
            public int LastCandidateCount;
            public int LastKnownGround;
            public int LastEnemyAir;
            /// <summary>Enemy aircraft this faction knows, as of its last tick (N-23: <see cref="SortieFactory"/> reads them between ticks).</summary>
            public readonly List<InterceptCandidate> EnemyAir = new List<InterceptCandidate>(32);
            public readonly List<KeyValuePair<uint, XZ>> EnemyAwacs = new List<KeyValuePair<uint, XZ>>(4);
            /// <summary>Cooldown timestamps for stealth stratobombing rate/loss limits.</summary>
            public double LastStratobombAt = double.NegativeInfinity;
            public double LastStratobombLossAt = double.NegativeInfinity;
            /// <summary>0.22.9: cooldown timestamp for airframe-upgrade / low-impact RTB.</summary>
            public double LastUpgradeRtbAt = double.NegativeInfinity;
            /// <summary>Read-only summary of live friendly human players observed at the last tick.</summary>
            public PlayerPresenceSummary LastPlayers;
            /// <summary>Edge-trigger flag so player-AWACS suppression is logged once per transition.</summary>
            public bool LastAwacsSuppressedByPlayer;
            /// <summary>The two AWACS stations; where the second one stands: <see cref="AwacsStations"/>.</summary>
            public readonly AwacsPost[] AwacsPosts = { new AwacsPost(SupportAwacs, SupportAwacsRelief), new AwacsPost(SupportAwacsB, SupportAwacsReliefB) };
            /// <summary>Stations that have or need an AWACS now: this many may be bought.</summary>
            public int AwacsStationsWanted;
            /// <summary>When an enemy Piledriver was last tracked.</summary>
            public double LastPiledriverAt = double.NegativeInfinity;
            /// <summary>Priority of an enemy aircraft and weight of the intercepts in this tick (0 = no intercepts are asked for).</summary>
            public float InterceptBase;
            public float InterceptWeight;
            public double NextBmdTraceAt;
            /// <summary>Need of a strong laser, the station (0 / 1) that has or gets it (-1 = none), and whether one is still to be launched.</summary>
            public LaserNeed LaserNeed;
            public int LaserPost = -1;
            public bool LaserWanted;
            /// <summary>One can be launched: an airframe or the money for it, and an airbase.</summary>
            public bool LaserSupply;
            public double LaserSupplySince = double.NaN;
            /// <summary>Fighters guard <see cref="MissilePatrolPoint"/> because no strong laser can be had.</summary>
            public bool MissilePatrol;
            public XZ MissilePatrolPoint;
            /// <summary>The aircraft that gives up its slot for a strong laser.</summary>
            public readonly SlotReleaseState SlotRelease = new SlotReleaseState();
            /// <summary>The AWACS that defends against Piledrivers with its laser.</summary>
            public readonly LaserDutyState LaserDuty = new LaserDutyState();
            /// <summary>Radars left to a jammer that reaches them from its own station, by radar id.</summary>
            public readonly Dictionary<uint, StationCover> JamCovers = new Dictionary<uint, StationCover>(8);
            /// <summary>Incoming missiles by id: the defended point each flies at, as of the last tick.</summary>
            public readonly Dictionary<uint, XZ> MissileAims = new Dictionary<uint, XZ>(16);
            /// <summary>Recent route checks of enemy HVTs by unit id.</summary>
            public readonly Dictionary<uint, HvtRoute> HvtRoutes = new Dictionary<uint, HvtRoute>(8);
            /// <summary>Last evaluation of a raid by target, and the raids that failed.</summary>
            public readonly Dictionary<uint, RaidEval> RaidEvals = new Dictionary<uint, RaidEval>(8);
            public readonly RaidMemory RaidMemory = new RaidMemory();
            public readonly List<RaidShot> RaidShots = new List<RaidShot>(2);
        }

        private struct Known
        {
            public Unit Unit;
            public XZ Pos;
            public TargetClass Class;
            public float Priority;
        }

        private struct TbmContact
        {
            public uint Id;
            public XZ Pos;
            public Pure.Brain.Vec3 Vel;
            public bool IsStrategic;
            public bool IsPiledriver;
        }

        private const int MaxStrikeClusters = 8;
        private const int MaxChecksPerTick = 3;
        private const double RecheckSeconds = 30.0;
        private const double RecheckFlyingSeconds = 20.0;
        private const float DistanceScale = 50000f;
        private const float DefaultAgRange = 10000f;
        private const float DefaultSpeed = 150f;
        private const double PurgeSeconds = 120.0;
        private const float SuppressMargin = 5000f;
        private const float AtRendezvous = 10000f;

        private static readonly List<DirectorState> States = new List<DirectorState>(4);
        private static bool _wasOn;
        private static int _checksLeft;

        /// <summary>The faction tick in progress. One at a time: all ticks share the scratch lists below.</summary>
        private static readonly StagedWork Work = new StagedWork(Stopwatch.GetTimestamp);
        private static DirectorState _running;
        private static int _workFrame = -1;
        private static int _deployFrame = -1;
        private static readonly List<uint> GoneScratch = new List<uint>(16);

        // Scratch (main thread only).
        private static readonly List<ObjTarget> OwnTargets = new List<ObjTarget>(32);
        private static readonly List<ObjTarget> Threatened = new List<ObjTarget>(32);
        private static readonly Dictionary<uint, Known> KnownGround = new Dictionary<uint, Known>(128);
        private static readonly List<GroundContact> Contacts = new List<GroundContact>(128);
        private static readonly List<Cluster> Clusters = new List<Cluster>(16);
        private static readonly Clusterer Clusterer = new Clusterer();
        private static readonly HashSet<uint> ObjectiveUnits = new HashSet<uint>();
        private static readonly HashSet<uint> ClaimedDeparting = new HashSet<uint>();
        /// <summary>The lists of the faction whose tick runs (<see cref="ReadKnowledge"/> switches them). Outside <see cref="RunStages"/> use
        /// the overloads that take the HQ.</summary>
        private static List<InterceptCandidate> EnemyAir = new List<InterceptCandidate>();
        private static List<KeyValuePair<uint, XZ>> EnemyAwacs = new List<KeyValuePair<uint, XZ>>();
        private static readonly List<TbmContact> EnemyTbms = new List<TbmContact>(8);
        private static readonly List<Pure.Brain.TbmSalvoInput> TbmSalvoInputs = new List<Pure.Brain.TbmSalvoInput>(16);
        private static readonly List<Pure.Brain.TbmSalvo> TbmSalvos = new List<Pure.Brain.TbmSalvo>(4);
        private static readonly List<PlanCandidate> TbmCandidatesScratch = new List<PlanCandidate>(16);
        private static readonly List<XZ> DefendPoints = new List<XZ>(16);
        private static readonly List<DefendPointInfo> DefendPointInfos = new List<DefendPointInfo>(16);
        private static readonly List<InterceptSelection> InterceptSelections = new List<InterceptSelection>(16);
        private static readonly List<InterceptorOnTask> InterceptorsOnTask = new List<InterceptorOnTask>(8);
        private static readonly List<DefenceAsset> DefenceAssetsScratch = new List<DefenceAsset>(32);
        private static readonly List<DefenceZone> DefenceZonesScratch = new List<DefenceZone>(8);
        private static readonly List<XZ> FriendlyHvts = new List<XZ>(16);
        /// <summary><see cref="FriendlyHvts"/> with their weights, for the AWACS stations.</summary>
        private static readonly List<HvtPoint> FriendlyHvtPoints = new List<HvtPoint>(16);
        private static readonly List<XZ> FriendlyGround = new List<XZ>(64);
        private static readonly List<XZ> CaptureAirbases = new List<XZ>(16);
        private static readonly List<PlanCandidate> Candidates = new List<PlanCandidate>(32);
        private static readonly Dictionary<uint, BotState> CandidateBots = new Dictionary<uint, BotState>(32);
        private static readonly List<MissionRequest> Ordered = new List<MissionRequest>(32);
        private static readonly List<SlotNeed> Needs = new List<SlotNeed>(4);
        private static readonly List<SlotNeed> Unfilled = new List<SlotNeed>(4);
        private static readonly List<SlotPick> Picks = new List<SlotPick>(8);
        // One aircraft against one closer enemy (CanTake): the lists above hold the request being planned.
        private static readonly List<SlotNeed> TrialNeeds = new List<SlotNeed>(1);
        private static readonly List<SlotNeed> TrialUnfilled = new List<SlotNeed>(1);
        private static readonly List<SlotPick> TrialPicks = new List<SlotPick>(1);
        private static readonly List<PlanCandidate> TrialPool = new List<PlanCandidate>(1);
        private static readonly Dictionary<string, int> UnknownCount = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly Dictionary<string, XZ> UnknownSum = new Dictionary<string, XZ>(StringComparer.Ordinal);
        private static readonly RiskMask CheckMask = new RiskMask { IgnoreAir = true };
        /// <summary>A strike is judged on air defence only: enemy fighters are what its escort (and the CAPs) are for.</summary>
        private static readonly RiskMask AdOnly = new RiskMask { IgnoreAir = true };
        private static readonly Router Router = new Router();
        private static readonly RouteResult RouteScratch = new RouteResult();
        private static readonly List<float> Etas = new List<float>(8);
        private static readonly Dictionary<UnitDefinition, bool> AircraftSpawnCache = new Dictionary<UnitDefinition, bool>(32);
        private static readonly List<(uint Id, Known Known, float SamRange, float Score)> SeadScratch = new List<(uint, Known, float, float)>(16);
        private static readonly HashSet<uint> DeadQueuedScratch = new HashSet<uint>();
        private static readonly List<PlanCandidate> ReassignCandidates = new List<PlanCandidate>(32);
        private static readonly Dictionary<uint, Package> ReassignSourcePkg = new Dictionary<uint, Package>(16);

        public static IReadOnlyList<DirectorState> All => States;

        public static DirectorState StateOf(FactionHQ hq)
        {
            for (int i = 0; i < States.Count; i++)
            {
                if (States[i].Hq == hq)
                {
                    return States[i];
                }
            }
            return null;
        }

        /// <summary>A request younger than this asks for no sortie: a transient one (the recce CAP over an objective whose targets
        /// are learnt on the next tick) would take an airframe the real request needs (0.6.2 runs).</summary>
        private const double MinDemandAge = 15.0;

        private static void Demand(DirectorState s, MissionRequest r, MissionType role, int count, double now, bool forSlot = false)
        {
            bool isLaserBmd = r.LaserBmd && role == MissionType.Intercept;
            bool isTbm = r.TaskId != null && r.TaskId.StartsWith("tbm:", StringComparison.Ordinal);
            if (isLaserBmd)
            {
                // High-priority Mercator AWACS/Laser BMD scramble for Piledriver launches:
                // skip if a BMD-laser aircraft is already airborne or another LaserBmd demand is already queued.
                if (HasAirborneBmdLaser(s.Hq))
                {
                    return;
                }
                for (int i = 0; i < s.NextDemands.Count; i++)
                {
                    if (s.NextDemands[i].LaserBmd)
                    {
                        return;
                    }
                }
                count = Math.Min(count, 1);
            }
            else if (isTbm)
            {
                // Conventional cruise salvos (e.g. AGM-99) and short-TTI threats are airborne-diversion only:
                // scrambling a fresh runway fighter takes ~60-90s and cannot catch them, while hijacking Pool.Flex.
                // Strategic TBM / nuclear cruise salvos with sufficient TTI may scramble at most MaxNewInterceptors.
                if (!r.TaskId.StartsWith("tbm:strat:", StringComparison.Ordinal))
                {
                    return;
                }
                int left = Pure.Brain.MissileIntercept.MaxNewInterceptors;
                for (int i = 0; i < s.NextDemands.Count; i++)
                {
                    if (s.NextDemands[i].Role == MissionType.Intercept && !s.NextDemands[i].LaserBmd)
                    {
                        MissionRequest existing = s.Queue.Find(s.NextDemands[i].RequestId);
                        if (existing != null && existing.TaskId != null
                            && existing.TaskId.StartsWith("tbm:strat:", StringComparison.Ordinal))
                        {
                            left -= s.NextDemands[i].Count;
                        }
                    }
                }
                count = Math.Min(count, left);
            }
            bool immediate = r.TaskId != null && (r.TaskId.StartsWith("standing:", StringComparison.Ordinal)
                || r.TaskId.StartsWith("support:", StringComparison.Ordinal)
                || r.TaskId.StartsWith("awacs_hunt:", StringComparison.Ordinal)
                || r.TaskId.StartsWith("awacs_intercept:", StringComparison.Ordinal)
                || r.TaskId.StartsWith("intercept:rear:", StringComparison.Ordinal)
                || HvtPolicy.IsEscort(r.TaskId)
                || r.Raid
                || isTbm);
            if (count <= 0 || (!immediate && now - r.CreatedAt < MinDemandAge))
            {
                return;
            }
            float threatRange = role == MissionType.Strike || role == MissionType.Sead || role == MissionType.Soj ? r.ThreatRange : 0f;
            count -= ClaimDeparting(s, r, role, threatRange, count, isLaserBmd || r.LaserOnly);
            if (count <= 0)
            {
                return;
            }
            TargetProfile tp = role == MissionType.Strike ? BuildTargetProfile(s.Hq, r) : default;
            float[] volleyIncome = role == MissionType.Strike ? ReadVolleyTargets(s.Hq, r, ref tp) : null;
            XZ avoidOrigin = default;
            bool hasAvoidOrigin = r.AwacsHunt && role == MissionType.Intercept
                && TryGetAwacsHuntSiblingOrigin(s, r, out avoidOrigin);
            // The launch takes the first demand it can serve; free package slots are listed before the requests.
            s.NextDemands.Insert(r.EmptyStation ? 0 : s.NextDemands.Count, new SortieDemand
            {
                RequestId = r.Id,
                Role = role,
                HvtEscort = role == MissionType.Escort && HvtPolicy.IsEscort(r.TaskId),
                Count = count,
                ThreatRange = threatRange,
                Target = r.PlanPos,
                Priority = s.Queue.Effective(r, Time.timeSinceLevelLoad) * (forSlot ? PackageSlots.OrderPriorityFactor : 1f),
                AllowNuclear = role == MissionType.Strike && NuclearAllowed(s, r),
                Contested = Contested(r),
                Kind = role == MissionType.Strike ? EffectiveStrikeKind(r) : StrikeKind.General,
                TargetKind = r.Kind,
                MissileDefence = isTbm,
                TargetProfile = tp,
                Stratobomb = role == MissionType.Strike && r.Stratobomb,
                StratobombMaxRcs = DirectorConfig.StratobombMaxCleanRcs != null ? DirectorConfig.StratobombMaxCleanRcs.Value : Pure.Brain.StratobombLogic.DefaultMaxCleanRcs,
                TargetValue = EstimateTargetValue(r, role),
                TargetIncome = EstimateTargetIncome(s.Hq, r, role),
                HoldPurchase = (forSlot || (!immediate && now - r.CreatedAt < EconomyConfig.PurchaseMinRequestAge)) // a slot is worth no hull
                    && DirectorEconomy.GetCachedContext(s.Hq).Posture != BudgetPosture.Flush,
                VolleyIncome = volleyIncome,
                EstimatedLossProb = r.Raid ? r.RaidLoss : EstimateLossProb(r, in tp, role),
                Raid = r.Raid ? r.RaidKind : RaidKind.None,
                RaidMaxHull = r.Raid ? RaidHullLimit(s, r, bought: false) : 0f,
                RaidMaxHullBought = r.Raid ? RaidHullLimit(s, r, bought: true) : 0f,
                StandoffLossProb = role == MissionType.Strike
                    ? 0.08f + (EnemyAirNear(r.TargetPos, DirectorConfig.EscortThreatRadius.Value) > 0 ? 0.14f : 0f) : 0f,
                RequireLongAa = r.AwacsHunt && role == MissionType.Intercept,
                MinAaRange = role == MissionType.Intercept || role == MissionType.Cap ? r.MinAaRange : 0f,
                HasAvoidOrigin = hasAvoidOrigin,
                AvoidOriginPos = avoidOrigin,
                LaserBmd = isLaserBmd,
                PreferBmdLaser = role == MissionType.Awacs && PreferStrongLaser(s, now),
                NeedBmdLaser = role == MissionType.Awacs && r.NeedLaser,
                LaserOnly = role == MissionType.Awacs && r.LaserOnly,
            });
        }

        private static float EstimateTargetValue(MissionRequest r, MissionType role)
        {
            if (r.Type == MissionType.Escort)
            {
                return 55f; // the target is an own aircraft: nothing to earn by it
            }
            if (role == MissionType.Strike || role == MissionType.Sead || role == MissionType.Soj)
            {
                float clusterRadius = DirectorConfig.ClusterRadius != null ? DirectorConfig.ClusterRadius.Value : 3000f;
                float sum = 0f;
                foreach (KeyValuePair<uint, Known> pair in KnownGround)
                {
                    Known k = pair.Value;
                    if (k.Unit == null || k.Unit.disabled || k.Unit.definition == null)
                    {
                        continue;
                    }
                    if (XZ.Distance(k.Pos, r.TargetPos) <= clusterRadius)
                    {
                        sum += k.Unit.definition.value;
                    }
                }
                if (sum > 0f)
                {
                    return sum;
                }
            }
            if (r.TargetId != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = r.TargetId }, out Unit u) && u != null && u.definition != null)
            {
                return Math.Max(15f, u.definition.value);
            }
            return role == MissionType.Awacs || role == MissionType.Cap || role == MissionType.Intercept || role == MissionType.Escort
                ? 55f
                : 20f;
        }

        /// <summary>Targets one sortie can hope to destroy.</summary>
        private const int IncomeTargets = 3;

        /// <summary>What the best <see cref="IncomeTargets"/> targets at the request would pay ($M), from the faction's own picture.</summary>
        private static float EstimateTargetIncome(FactionHQ hq, MissionRequest r, MissionType role)
        {
            float a = 0f, b = 0f, c = 0f;
            if (role == MissionType.Strike || role == MissionType.Sead)
            {
                float radius = DirectorConfig.ClusterRadius != null ? DirectorConfig.ClusterRadius.Value : 3000f;
                foreach (KeyValuePair<uint, Known> pair in KnownGround)
                {
                    Known k = pair.Value;
                    if (k.Unit == null || k.Unit.disabled || k.Unit.definition == null || XZ.Distance(k.Pos, r.TargetPos) > radius)
                    {
                        continue;
                    }
                    float v = k.Unit.definition.value;
                    if (v > a) { c = b; b = a; a = v; }
                    else if (v > b) { c = b; b = v; }
                    else if (v > c) { c = v; }
                }
            }
            if (a <= 0f)
            {
                a = EstimateTargetValue(r, role);
            }
            return Reward(hq, a) + Reward(hq, b) + Reward(hq, c);
        }

        private static readonly List<float> VolleyValues = new List<float>(64);

        /// <summary>
        /// With money to spare: the known targets one volley of over-horizon missiles reaches from the request's target. Fills the target
        /// profile and returns the income of the best 1, 2, 3… of them; null otherwise, and the choice is made as before.
        /// </summary>
        private static float[] ReadVolleyTargets(FactionHQ hq, MissionRequest r, ref TargetProfile tp)
        {
            EconomyContext eco = DirectorEconomy.GetCachedContext(hq);
            if (r.Stratobomb || !EconomyEvaluator.PrefersTopAirframes(in eco))
            {
                return null;
            }
            VolleyValues.Clear();
            foreach (KeyValuePair<uint, Known> pair in KnownGround)
            {
                Known k = pair.Value;
                if (k.Unit != null && !k.Unit.disabled && k.Unit.definition != null && k.Unit.definition.value > 0f
                    && XZ.Distance(k.Pos, r.TargetPos) <= StrikeVolley.Radius)
                {
                    VolleyValues.Add(k.Unit.definition.value);
                }
            }
            tp.RewardVolley = true;
            int n = Math.Min(VolleyValues.Count, StrikeVolley.MaxTargets);
            tp.TargetsInReach = n;
            if (n == 0)
            {
                return null;
            }
            VolleyValues.Sort();
            var income = new float[n];
            float sum = 0f;
            for (int i = 0; i < n; i++)
            {
                sum += Reward(hq, VolleyValues[VolleyValues.Count - 1 - i]);
                income[i] = sum;
            }
            return income;
        }

        private static float Reward(FactionHQ hq, float value)
        {
            return EconomyEvaluator.ComputeKillReward(value, 0f, 0f, 1f, hq.killReward, hq.playerTaxRate);
        }

        private static float EstimateLossProb(MissionRequest r, in TargetProfile tp, MissionType role)
        {
            float p = 0.08f;
            if (Contested(r))
            {
                p += 0.14f;
            }
            if (role == MissionType.Strike || role == MissionType.Sead)
            {
                float samFactor = tp.SuppressedBySead ? 0.45f : 1f;
                p += Math.Min(3, tp.RadarSamCount) * 0.12f * samFactor;
                p += Math.Min(3, tp.IrSamCount) * 0.07f;
                p += Math.Min(4, tp.PointDefCount + tp.LaserAdCount) * 0.03f;
            }
            else if (role == MissionType.Awacs || role == MissionType.Soj)
            {
                p *= 0.5f;
            }
            return p > 0.75f ? 0.75f : p;
        }

        /// <summary>
        /// Builds a non-cheating <see cref="TargetProfile"/> strictly from <see cref="KnownGround"/> and <see cref="AirDefenceTypes"/>
        /// so SortieFactory can evaluate munition reach, AD penetration (Radar SAM / IR SAM / CIWS / Laser), and salvo saturation.
        /// </summary>
        private static TargetProfile BuildTargetProfile(FactionHQ hq, MissionRequest r)
        {
            var p = new TargetProfile
            {
                ClusterSize = 1,
                SuppressedBySead = r.LastVerdict == CheckVerdict.NeedSead,
            };
            if (r.ThreatRange > 0f)
            {
                p.MaxRadarSamRange = r.ThreatRange;
            }
            if (KnownGround.TryGetValue(r.TargetId, out Known seed))
            {
                p.TargetHardened = seed.Class == TargetClass.Ship || seed.Class == TargetClass.Strategic
                    || seed.Class == TargetClass.AircraftSpawn || seed.Class == TargetClass.Building;
                p.TargetArmored = seed.Class == TargetClass.Vehicle || seed.Class == TargetClass.AirDefence;
                p.TargetMobile = seed.Class == TargetClass.Vehicle || seed.Class == TargetClass.Ship;
                p.TargetIsAirDefence = seed.Class == TargetClass.AirDefence;
            }
            p.BallisticDefence = TargetGate.HasBallisticDefence(hq, r.TargetPos);
            float clusterRadius = DirectorConfig.ClusterRadius != null ? DirectorConfig.ClusterRadius.Value : 3000f;
            int cluster = 0;
            foreach (KeyValuePair<uint, Known> pair in KnownGround)
            {
                Known k = pair.Value;
                if (k.Unit == null || k.Unit.disabled)
                {
                    continue;
                }
                double d = XZ.Distance(k.Pos, r.TargetPos);
                if (d <= clusterRadius)
                {
                    cluster++;
                }
                if (d > 65000.0)
                {
                    continue;
                }
                AdStation[] stations = AirDefenceTypes.Of(k.Unit);
                bool hasRadar = false;
                bool hasIr = false;
                bool hasGun = false;
                for (int i = 0; i < stations.Length; i++)
                {
                    AdStation st = stations[i];
                    if (st.Class == ThreatClass.SamRadar && d <= st.Range + 2500f)
                    {
                        hasRadar = true;
                        p.MaxRadarSamRange = Mathf.Max(p.MaxRadarSamRange, st.Range);
                    }
                    else if (st.Class == ThreatClass.SamIr && d <= st.Range + 2000f)
                    {
                        hasIr = true;
                        p.MaxIrSamRange = Mathf.Max(p.MaxIrSamRange, st.Range);
                    }
                    else if (st.Class == ThreatClass.Gun && d <= Mathf.Max(st.Range + 1500f, 5000f))
                    {
                        hasGun = true;
                    }
                }
                if (hasRadar) p.RadarSamCount++;
                if (hasIr) p.IrSamCount++;
                if (hasGun) p.PointDefCount++;
                // High-energy laser CIWS (HLT-HEL, MSV LADS, Cursor LFD) are energy weapons not stamped as guns/SAMs.
                if (d <= 6500.0 && k.Unit.weaponStations != null)
                {
                    for (int i = 0; i < k.Unit.weaponStations.Count; i++)
                    {
                        WeaponInfo wi = k.Unit.weaponStations[i] != null ? k.Unit.weaponStations[i].WeaponInfo : null;
                        if (wi != null && wi.energy && !wi.jammer)
                        {
                            p.LaserAdCount++;
                            break;
                        }
                    }
                }
            }
            if (cluster > 0)
            {
                p.ClusterSize = cluster;
            }
            return p;
        }

        /// <summary>
        /// Counts unassigned friendly aircraft already taxiing to takeoff or taking off (e.g. mission-placed AWACS) that can
        /// fill <paramref name="role"/> and are not already tracked in <see cref="SortieFactory"/>'s pending list, so we do not
        /// spawn duplicate sorties while they are departing. A pending one counts too when the request it was launched for has ended
        /// or was filled by another aircraft (<c>Director.Economy.ReuseOrphanedSorties</c>): it will be free in the air.
        /// </summary>
        private static int ClaimDeparting(DirectorState s, MissionRequest r, MissionType role, float threatRange, int needed, bool laserBmd = false)
        {
            if (needed <= 0)
            {
                return 0;
            }
            int claimed = 0;
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count && claimed < needed; i++)
            {
                BotState bot = bots[i];
                Aircraft aircraft = bot.Aircraft;
                if (!bot.IsDirectorCombatant || bot.DeathReported || bot.Assignment != null || aircraft == null
                    || aircraft.NetworkHQ != s.Hq || ClaimedDeparting.Contains(bot.Id))
                {
                    continue;
                }
                if (SortieFactory.TryGetSpawnIntent(bot.Id, out int forRequest, out _)
                    && (!EconomyConfig.ReuseOrphanedSorties || forRequest == r.Id || s.Queue.TakesAircraft(forRequest)))
                {
                    continue;
                }
                if (!AI.Airfield.RunwayControl.IsDeparting(bot.Pilot))
                {
                    continue;
                }
                Capability depCap = CapabilityReader.Of(aircraft);
                bool matches = laserBmd ? depCap.HasBmdLaser
                    : depCap.Fit(role, threatRange) > 0f && ((role != MissionType.Intercept && role != MissionType.Cap) || depCap.AaRange >= r.MinAaRange);
                if (matches)
                {
                    ClaimedDeparting.Add(bot.Id);
                    claimed++;
                }
            }
            return claimed;
        }

        private static StrikeKind EffectiveStrikeKind(MissionRequest r)
        {
            if (r.Kind == StrikeKind.AntiShip)
            {
                return StrikeKind.AntiShip;
            }
            if (r.ThreatRange > 15000f)
            {
                return StrikeKind.Standoff;
            }
            return r.Kind;
        }

        /// <summary>What the target of a strike is without the SAMs over it, for <see cref="PackagePlanner.Fill"/>; null for other missions.</summary>
        private static StrikeKind? TargetKindOf(MissionRequest r) => r.Type == MissionType.Strike && !r.Stratobomb ? r.Kind : (StrikeKind?)null;

        /// <summary>The aircraft has stores left for the strike; an attack helicopter needs no stand-off weapon for a light target (CH1).</summary>
        private static bool CanFlyStrike(Aircraft aircraft, in Capability cap, MissionRequest r, bool suppressed = false)
        {
            float threat = r.ThreatRange;
            StrikeKind kind = EffectiveStrikeKind(r);
            HeloCasPolicy.StrikeTerms(SortieFactory.CloseCasRange > 0f && SortieFactory.IsAttackHelo(aircraft.definition), r.Kind, ref threat, ref kind);
            return cap.CanFlyStrike(threat, kind, suppressed);
        }

        private static StrikeKind StrikeKindOf(uint unitId)
        {
            if (!KnownGround.TryGetValue(unitId, out Known k))
            {
                return StrikeKind.General;
            }
            switch (k.Class)
            {
                case TargetClass.Ship: return StrikeKind.AntiShip;
                case TargetClass.Strategic:
                case TargetClass.AircraftSpawn:
                case TargetClass.Building: return StrikeKind.Fortified;
                case TargetClass.Vehicle:
                case TargetClass.AirDefence: return StrikeKind.AntiArmor;
                default: return StrikeKind.General;
            }
        }

        /// <summary>Phase 11: enemy aircraft known near the target, or radar SAMs over it (the risk check's threat reach).</summary>
        private static bool Contested(MissionRequest r)
        {
            return r.ThreatRange > 0f || EnemyAirNear(r.TargetPos, DirectorConfig.EscortThreatRadius.Value) > 0;
        }

        /// <summary>
        /// 0.22.0: allows nuclear munitions (GPO-N, ALND-4, Piledriver 20kt) for stealth RCS aircraft (SortieChoice enforces CleanRcs &lt; 0.20)
        /// on high-value / objective / fortified / naval strikes; mission escalation &amp; warhead stock are checked by vanilla AllowedByHQ.
        /// </summary>
        private static bool NuclearAllowed(DirectorState s, MissionRequest r)
        {
            if (DirectorConfig.AllowStealthNuclear == null || !DirectorConfig.AllowStealthNuclear.Value)
            {
                return false;
            }
            if (SortieFactory.LiveNuclear(s.Hq) >= 1)
            {
                return false;
            }
            return r.Kind == StrikeKind.Fortified || r.Kind == StrikeKind.AntiShip || r.Source == RequestSource.Editor
                || r.Value >= 1.5f * DirectorTable.Table.WorthyThreshold;
        }

        // ------------------------------------------------------------------ per FixedUpdate

        /// <summary>The whole AI Director: sorties and packages, then its logistics. Each has its own time budget, and an error in one leaves the other running.</summary>
        public static void Tick()
        {
            try
            {
                TickSorties();
            }
            catch (Exception e)
            {
                PatchGuard.Report("FactionDirector.Tick", e);
            }
            try
            {
                AI.Logistics.LogisticsDirector.Tick();
            }
            catch (Exception e)
            {
                PatchGuard.Report("LogisticsDirector.Tick", e);
            }
        }

        private static void TickSorties()
        {
            if (!DirectorConfig.On || !Session.Started || !Net.NetRole.IsServer)
            {
                if (_wasOn)
                {
                    _wasOn = false;
                    ReleaseAll("off");
                    Reset();
                    ModLog.Info(Subsystem.Director, "Director off: assignments released, target choice back to the bots.");
                }
                return;
            }
            _wasOn = true;
            double now = Time.timeSinceLevelLoad;
            JamCoordinator.PruneAll(now);
            Sync(now);
            if (_workFrame != Time.frameCount)
            {
                // One budget per rendered frame: a slow frame runs several physics steps.
                _workFrame = Time.frameCount;
                long budget = RiskMap.FrameBudgetTicks(DirectorConfig.MaxMsPerFrame.Value);
                Work.BeginFrame(budget);
                SortieFactory.BeginDeployFrame(budget);
                DropDeadTargets();
            }
            if (Work.Running && _running.Hq == null)
            {
                EndTick();
            }
            if (SortieFactory.StepDeploy())
            {
                _deployFrame = Time.frameCount;
            }
            if (_deployFrame == Time.frameCount)
            {
                return; // a launch is being decided: one budget for both, and the demands must not change under it
            }
            while (Work.Running || (Work.HasTime && StartDue(now)))
            {
                if (!Work.MayStep)
                {
                    return;
                }
                long perf = Perf.Begin(Subsystem.Director);
                bool finished = true;
                try
                {
                    using (Perf.Stage(Work.Next))
                    {
                        finished = Work.Step();
                    }
                }
                catch (Exception e)
                {
                    PatchGuard.Report("FactionDirector.Run", e);
                }
                finally
                {
                    Perf.End(Subsystem.Director, perf);
                }
                if (finished)
                {
                    _running.LastMs = (float)(Work.JobCost * 1000.0 / Stopwatch.Frequency);
                    EndTick();
                }
            }
        }

        /// <summary>Begins the tick of the faction that has been due longest; false when none is.</summary>
        private static bool StartDue(double now)
        {
            DirectorState due = null;
            for (int i = 0; i < States.Count; i++)
            {
                if (now >= States[i].NextTick && (due == null || States[i].NextTick < due.NextTick))
                {
                    due = States[i];
                }
            }
            if (due == null)
            {
                return false;
            }
            due.NextTick = now + DirectorConfig.TickSeconds.Value;
            _running = due;
            Work.Start(RunStages(due, now), PerfStage.DirectorKnowledge);
            return true;
        }

        /// <summary>The tick is over, finished or not: forget what it knew.</summary>
        private static void EndTick()
        {
            Work.Cancel();
            _running = null;
            KnownGround.Clear();
            FriendlyHvts.Clear();
            FriendlyHvtPoints.Clear();
            FriendlyGround.Clear();
            CaptureAirbases.Clear();
            CandidateBots.Clear();
        }

        /// <summary>A tick lasts several frames: units that died since it read them are taken out before it goes on.</summary>
        private static void DropDeadTargets()
        {
            if (!Work.Running)
            {
                return;
            }
            GoneScratch.Clear();
            foreach (KeyValuePair<uint, Known> pair in KnownGround)
            {
                if (pair.Value.Unit == null || pair.Value.Unit.disabled)
                {
                    GoneScratch.Add(pair.Key);
                }
            }
            for (int i = 0; i < GoneScratch.Count; i++)
            {
                KnownGround.Remove(GoneScratch[i]);
            }
        }

        public static void Reset()
        {
            Work.Cancel();
            _running = null;
            _workFrame = -1;
            _deployFrame = -1;
            GoneScratch.Clear();
            States.Clear();
            PlayerMissionObserver.Reset();
            SortieFactory.Reset();
            KnownGround.Clear();
            Contacts.Clear();
            Clusters.Clear();
            ObjectiveUnits.Clear();
            EnemyAir = new List<InterceptCandidate>();
            EnemyAwacs = new List<KeyValuePair<uint, XZ>>();
            EnemyTbms.Clear();
            TbmCandidatesScratch.Clear();
            DefendPoints.Clear();
            DefendPointInfos.Clear();
            InterceptSelections.Clear();
            InterceptorsOnTask.Clear();
            DefenceAssetsScratch.Clear();
            DefenceZonesScratch.Clear();
            FriendlyHvts.Clear();
            FriendlyHvtPoints.Clear();
            FriendlyGround.Clear();
            CaptureAirbases.Clear();
            Candidates.Clear();
            CandidateBots.Clear();
            Ordered.Clear();
            Needs.Clear();
            Unfilled.Clear();
            Picks.Clear();
            UnknownCount.Clear();
            UnknownSum.Clear();
            OwnTargets.Clear();
            Threatened.Clear();
            ClaimedDeparting.Clear();
            LastAwacsTrace.Clear();
            LastSojTrace.Clear();
            AircraftSpawnCache.Clear();
            HvtPicks.Clear();
            HvtTransports.Clear();
            HvtRouteScratch.Clear();
            SeadScratch.Clear();
            DeadQueuedScratch.Clear();
            ReassignCandidates.Clear();
            ReassignSourcePkg.Clear();
            SlotPool.Clear();
            SlotPackages.Clear();
        }

        /// <summary>
        /// Called by <see cref="RiskMap"/> when an enemy radar SAM becomes actively jammed: clears rejection cooldowns
        /// on blocked Strike requests in that SAM's coverage so the Jam Request → RiskMap Drop → Strike loop unlocks immediately.
        /// </summary>
        public static void OnThreatJammed(FactionHQ hq, uint threatId, double x, double z)
        {
            DirectorState s = StateOf(hq);
            if (s == null || threatId == 0)
            {
                return;
            }
            var jamPos = new XZ(x, z);
            IReadOnlyList<MissionRequest> all = s.Queue.Items;
            for (int i = 0; i < all.Count; i++)
            {
                MissionRequest r = all[i];
                if (r.Type != MissionType.Strike)
                {
                    continue;
                }
                if (r.State != RequestState.Rejected && r.State != RequestState.Waiting)
                {
                    continue;
                }
                bool matches = r.ThreatId == threatId || XZ.Distance(r.TargetPos, jamPos) <= Math.Max(r.ThreatRange, 35000f);
                if (!matches)
                {
                    continue;
                }
                r.CooldownUntil = 0.0;
                r.CheckedAt = double.NegativeInfinity;
                if (r.State == RequestState.Rejected)
                {
                    r.State = RequestState.Open;
                }
            }
        }

        /// <summary>
        /// Feedback: a bot is out (death, despawn, landing). Frees its slot; the package is reviewed at the next tick. A tick in
        /// progress no longer counts on it.
        /// </summary>
        public static void OnBotOut(BotState bot, string reason)
        {
            if (CandidateBots.Remove(bot.Id))
            {
                RemoveCandidate(bot.Id);
            }
            Assignment a = bot.Assignment;
            if (a == null)
            {
                return;
            }
            bot.Assignment = null;
            for (int i = 0; i < States.Count; i++)
            {
                Package pkg = FindPackage(States[i], a.PackageId);
                if (pkg == null)
                {
                    continue;
                }
                for (int k = pkg.Members.Count - 1; k >= 0; k--)
                {
                    if (pkg.Members[k].BotId == bot.Id)
                    {
                        pkg.Members.RemoveAt(k);
                    }
                }
                if (pkg.Request.Raid)
                {
                    OnRaidOut(States[i], pkg, bot, bot.DeathReported || string.Equals(reason, "death", StringComparison.OrdinalIgnoreCase), reason);
                }
                if (a.Stratobomb && (bot.DeathReported || string.Equals(reason, "death", StringComparison.OrdinalIgnoreCase)))
                {
                    States[i].LastStratobombLossAt = Time.timeSinceLevelLoad;
                }
                if (bot.DeathReported || string.Equals(reason, "death", StringComparison.OrdinalIgnoreCase))
                {
                    CountOperationLoss(States[i], pkg.Request);
                }
                TraceRelease(States[i], bot, a, reason);
                return;
            }
        }

        // ------------------------------------------------------------------ one faction tick

        /// <summary>
        /// The tick in stages, each named before it runs. Between two steps the game goes on: units die, sorties start, jammers report.
        /// So nothing may be held across a yield but ids and values, the lists <see cref="DropDeadTargets"/> and <see cref="OnBotOut"/>
        /// clean, and positions by index that are checked again.
        /// </summary>
        private static IEnumerator<PerfStage> RunStages(DirectorState s, double now)
        {
            s.Ticks++;
            _checksLeft = MaxChecksPerTick;
            RequestQueue q = s.Queue;
            q.AgeDoubleSeconds = DirectorConfig.AgeDoubleSeconds.Value;
            q.BeginRefresh();
            SortieFactory.Expire(now);

            ReadKnowledge(s, now);
            XZ homeRef = NearestAirbase(s.Hq, new XZ(0, 0));
            bool hasEnemyFront = NearestEnemyAirbase(s.Hq, homeRef, out XZ enemyFront);
            s.LastPlayers = PlayerMissionObserver.Observe(s.Hq, FriendlyHvts, enemyFront, hasEnemyFront, now);
            s.LastKnownGround = KnownGround.Count;
            s.LastEnemyAir = EnemyAir.Count;
            if (DirectorConfig.Objectives.Value)
            {
                yield return PerfStage.DirectorObjectives;
                ProduceObjectives(s, now);
            }
            if (DirectorConfig.WorthyTargets.Value)
            {
                yield return PerfStage.DirectorWorthy;
                ProduceWorthy(s, now);
            }
            if (DirectorConfig.SeadMissions.Value)
            {
                yield return PerfStage.DirectorSead;
                ProduceSead(s, now);
                if (DirectorConfig.DeadFollowUp == null || DirectorConfig.DeadFollowUp.Value)
                {
                    yield return PerfStage.DirectorDead;
                    ProduceDead(s, now);
                }
            }
            yield return PerfStage.DirectorAwacs;
            ProduceAwacsCounter(s, now);
            yield return PerfStage.DirectorSupport;
            ReadLaserNeed(s, now);
            ProduceSupport(s, now);
            ProduceMissilePatrol(s, DirectorTable.Table.MissionWeight(DirectorConfig.PrioritySet.Value, MissionType.Cap), now);
            if (DirectorConfig.Defence.Value)
            {
                yield return PerfStage.DirectorDefence;
                ProduceDefence(s, now);
            }
            UpdateLaserDuty(s, now); // after ProduceSupport (the normal orbits), before the packages take their anchors
            yield return PerfStage.DirectorDefence;
            ProduceHvtEscorts(s, now);
            ProduceHvtIntercepts(s, now);
            ProduceRaids(s, now); // last of the producers: it takes what the ordinary ones could not
            yield return PerfStage.DirectorStanding;
            KeepFlyingRequests(s); // before the standing tasks, which look at what is still being flown
            ProduceStanding(s, now);
            yield return PerfStage.DirectorDeployments;
            UpdateLogisticsPicture(s, now);
            ProduceLogisticsDeployments(s, now);
            yield return PerfStage.DirectorPackages;

            // A request whose reason is gone (target dead or unknown, objective done) is finished.
            IReadOnlyList<MissionRequest> items = q.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                if (!r.Seen && (r.State == RequestState.Open || r.State == RequestState.Waiting || r.State == RequestState.Flying))
                {
                    // A dead target leaves the producers' lists before its package looks at it.
                    SetState(s, r, RequestState.Done, r.TargetId != 0 && !TargetAlive(r.TargetId) ? RequestLife.TargetDead : "gone", now);
                }
            }

            for (IEnumerator<PerfStage> packages = RefreshPackages(s, now); packages.MoveNext();)
            {
                yield return packages.Current;
            }
            yield return PerfStage.DirectorCandidates;
            UpdateOperations(s, now);
            CollectCandidates(s, now);
            s.LastCandidateCount = Candidates.Count;
            yield return PerfStage.DirectorPlan;
            for (IEnumerator<PerfStage> plan = Plan(s, now); plan.MoveNext();)
            {
                yield return plan.Current;
            }
            yield return PerfStage.DirectorUpgrades;
            UpdateSlotRelease(s, now);
            for (IEnumerator<PerfStage> upgrades = EvaluateUpgrades(s, now); upgrades.MoveNext();)
            {
                yield return upgrades.Current;
            }
            q.Purge(now, PurgeSeconds);
        }

        /// <summary>
        /// N-19 / N-21: the producers name only their best few targets, so a flying request they left out is kept while its own
        /// reason stands (<see cref="RequestLife"/>) and its producer is switched on.
        /// </summary>
        private static void KeepFlyingRequests(DirectorState s)
        {
            IReadOnlyList<MissionRequest> items = s.Queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                if (!r.Seen && r.State == RequestState.Flying && r.TargetId != 0 && ProducerOn(r) && StillWanted(r))
                {
                    r.Seen = true;
                }
            }
        }

        private static bool StillWanted(MissionRequest r)
        {
            FlyingReason reason = RequestLife.ReasonOf(r.Type, r.TaskId);
            if (reason == FlyingReason.Producer)
            {
                return false;
            }
            if (reason == FlyingReason.GroundTarget)
            {
                return RequestLife.KeepFlying(reason, KnownGround.ContainsKey(r.TargetId), false);
            }
            for (int i = 0; i < EnemyAir.Count; i++)
            {
                InterceptCandidate e = EnemyAir[i];
                if (e.Id == r.TargetId)
                {
                    return RequestLife.KeepFlying(reason, true, InterceptPolicy.Threatens(in e, DefendPointInfos,
                        DirectorConfig.InterceptRadius.Value, RequestLife.InterceptKeepMargin));
                }
            }
            for (int i = 0; i < EnemyTbms.Count; i++)
            {
                if (EnemyTbms[i].Id == r.TargetId)
                {
                    return RequestLife.KeepFlying(reason, true, false);
                }
            }
            return false;
        }

        /// <summary>The producer of this request is enabled: switching one off live still calls its sorties back.</summary>
        private static bool ProducerOn(MissionRequest r)
        {
            if (r.Raid)
            {
                return DirectorConfig.RaidsOn;
            }
            switch (r.Type)
            {
                case MissionType.Sead:
                    return DirectorConfig.SeadMissions.Value;
                case MissionType.Strike:
                    if (r.TaskId != null && r.TaskId.StartsWith("dead:", StringComparison.Ordinal))
                    {
                        return DirectorConfig.SeadMissions.Value && (DirectorConfig.DeadFollowUp == null || DirectorConfig.DeadFollowUp.Value);
                    }
                    return r.Source == RequestSource.Editor ? DirectorConfig.Objectives.Value : DirectorConfig.WorthyTargets.Value;
                case MissionType.Intercept:
                    if (r.TaskId != null && r.TaskId.StartsWith("awacs_", StringComparison.Ordinal))
                    {
                        // Two producers: the AWACS counter, and the stratobomb check when the counter is off.
                        return DirectorConfig.AwacsCounterEnabled == null || DirectorConfig.AwacsCounterEnabled.Value
                            || (DirectorConfig.StratobombHuntEnemyAwacs != null && DirectorConfig.StratobombHuntEnemyAwacs.Value);
                    }
                    if (r.TaskId != null && r.TaskId.StartsWith("tbm:", StringComparison.Ordinal)
                        && DirectorConfig.InterceptTbms != null && !DirectorConfig.InterceptTbms.Value)
                    {
                        return false;
                    }
                    return DirectorConfig.Defence.Value;
                default:
                    return true;
            }
        }

        // ------------------------------------------------------------------ factions

        private static void Sync(double now)
        {
            for (int i = States.Count - 1; i >= 0; i--)
            {
                if (States[i].Hq == null)
                {
                    States.RemoveAt(i);
                }
            }
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null || Find(hq) != null || !DirectorConfig.Directs(hq.faction != null ? hq.faction.factionName : "none"))
                {
                    continue;
                }
                var s = new DirectorState
                {
                    Hq = hq,
                    Name = hq.faction != null ? hq.faction.factionName : "none",
                    NextTick = now + 2.0 + States.Count * DirectorConfig.TickSeconds.Value * 0.5,
                };
                States.Add(s);
                ModLog.Info(Subsystem.Director, "Director for " + s.Name + " started: tick " + F(DirectorConfig.TickSeconds.Value, "0") + " s, priorities '"
                    + DirectorConfig.PrioritySet.Value + "', packages " + (DirectorConfig.PackagesOn ? "on" : "off") + ".");
            }
        }

        private static DirectorState Find(FactionHQ hq)
        {
            for (int i = 0; i < States.Count; i++)
            {
                if (ReferenceEquals(States[i].Hq, hq))
                {
                    return States[i];
                }
            }
            return null;
        }

        // ------------------------------------------------------------------ trace / overlay

        internal static void SetState(DirectorState s, MissionRequest r, RequestState state, string reason, double now)
        {
            r.State = state;
            r.Reason = reason;
            r.LastChangeAt = now;
            TraceRequest(s, r, MissionTypes.Name(state), reason);
            if (state == RequestState.Rejected || state == RequestState.Waiting || state == RequestState.Done)
            {
                DecisionTone tone = state == RequestState.Rejected ? DecisionTone.Bad
                    : state == RequestState.Waiting ? DecisionTone.Warn : DecisionTone.Neutral;
                LogDecision(s, DecisionCategory.Request, tone, r.Id, r.PackageId, 0,
                    "Req #" + r.Id + " -> " + MissionTypes.Name(state).ToUpperInvariant(),
                    MissionTypes.Name(r.Type) + ": " + (reason ?? "-"));
            }
        }

        internal static void LogExternalDecision(DirectorState s, DecisionCategory cat, DecisionTone tone, int reqId, int pkgId, uint botId, string title, string detail)
        {
            LogDecision(s, cat, tone, reqId, pkgId, botId, title, detail);
        }

        private static void LogDecision(DirectorState s, DecisionCategory cat, DecisionTone tone, int reqId, int pkgId, uint botId, string title, string detail)
        {
            if (s == null)
            {
                return;
            }
            var d = new DirectorDecision
            {
                Time = Time.timeSinceLevelLoad,
                Category = cat,
                Tone = tone,
                RequestId = reqId,
                PackageId = pkgId,
                BotId = botId,
                Title = title,
                Detail = detail,
            };
            s.Decisions.Add(in d);
        }

        private static string FormatNeeds(List<SlotNeed> needs)
        {
            if (needs == null || needs.Count == 0)
            {
                return null;
            }
            var sb = new StringBuilder(32);
            for (int i = 0; i < needs.Count; i++)
            {
                if (i > 0) sb.Append(" + ");
                SlotNeed n = needs[i];
                sb.Append(n.Count).Append('x').Append(MissionTypes.Name(n.Role));
            }
            return sb.ToString();
        }

        private static string FormatUnfilled(List<SlotNeed> unfilled)
        {
            if (unfilled == null || unfilled.Count == 0)
            {
                return null;
            }
            var sb = new StringBuilder(32);
            sb.Append("missing ");
            int shown = 0;
            for (int i = 0; i < unfilled.Count; i++)
            {
                SlotNeed n = unfilled[i];
                if (n.MinCount <= 0)
                {
                    continue;
                }
                if (shown++ > 0) sb.Append(", ");
                sb.Append(n.MinCount).Append('x').Append(MissionTypes.Name(n.Role));
            }
            return shown > 0 ? sb.ToString() : null;
        }

        private static void TraceRequest(DirectorState s, MissionRequest r, string action, string reason)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirRequest);
            e.Faction = s.Name;
            e.UnitType = r.TargetType;
            e.A = action;
            e.B = MissionTypes.Name(r.Type) + ":" + (reason ?? "-") + (r.TaskId != null ? "@" + r.TaskId : "");
            e.I0 = r.Id;
            e.I1 = r.TargetId;
            e.F0 = r.Priority;
            e.F1 = (float)r.TargetPos.X;
            e.F2 = (float)r.TargetPos.Z;
            e.F3 = r.Value;
            e.F4 = r.Rejections;
            e.F5 = (float)r.Type;
            e.F6 = (float)r.Source;
            TraceLog.Emit(ref e, null);
        }

        private static void TraceRelease(DirectorState s, BotState bot, Assignment a, string reason)
        {
            Remember(bot, a, reason);
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirRelease);
            e.A = MissionTypes.Name(a.Role);
            e.B = reason;
            e.I0 = a.PackageId;
            e.I1 = a.TargetId;
            e.F0 = (float)(Time.timeSinceLevelLoad - a.IssuedAt);
            e.F1 = a.RequestId;
            TraceLog.Emit(ref e, bot);
            LogDecision(s, DecisionCategory.Release, DecisionTone.Neutral, a.RequestId, a.PackageId, bot != null ? bot.Id : 0,
                (bot != null ? bot.Label : "Bot") + " released (" + reason + ")",
                MissionTypes.Name(a.Role) + " Pkg #" + a.PackageId);
        }

        /// <summary>What a released bot takes with it to its next task.</summary>
        private static void Remember(BotState bot, Assignment a, string reason)
        {
            if (bot == null || bot.Aircraft == null || bot.DeathReported)
            {
                return;
            }
            if (a.Role == MissionType.Sead && RiskRoutes.AradsOf(bot) > 0)
            {
                bot.KeepForSeadUntil = Time.timeSinceLevelLoad + KeepForSeadSeconds;
            }
            if (RefusedRequests.Counts(reason))
            {
                bot.Refused.Add(a.RequestId, Time.timeSinceLevelLoad + RefusedRequests.DefaultSeconds);
            }
        }

        /// <summary>One <c>dir_obj</c> event when an objective's (targets, known) pair changes.</summary>
        private static void TraceObjective(DirectorState s, string objective, string kind, int targets, int known, GlobalPosition pos)
        {
            long sig = ((long)targets << 32) | (uint)known;
            string key = kind + ":" + objective;
            if (s.ObjSig.TryGetValue(key, out long old) && old == sig)
            {
                return;
            }
            s.ObjSig[key] = sig;
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirObjective);
            e.Faction = s.Name;
            e.A = objective;
            e.B = kind;
            e.I0 = targets;
            e.I1 = known;
            e.F0 = pos.x;
            e.F1 = pos.z;
            TraceLog.Emit(ref e, null);
        }

        /// <summary>Overlay lines: the faction's queue and packages, and the selected bot's assignment.</summary>
        public static void Describe(StringBuilder sb, BotState bot)
        {
            sb.Append("Director: ").Append(DirectorConfig.On ? "on" : "off");
            Aircraft aircraft = bot.Aircraft;
            DirectorState s = aircraft != null ? Find(aircraft.NetworkHQ) : null;
            if (!DirectorConfig.On || s == null)
            {
                sb.Append('\n');
                return;
            }
            int open = 0, waiting = 0, flying = 0, rejected = 0;
            IReadOnlyList<MissionRequest> items = s.Queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                switch (items[i].State)
                {
                    case RequestState.Open: open++; break;
                    case RequestState.Waiting: waiting++; break;
                    case RequestState.Flying: flying++; break;
                    case RequestState.Rejected: rejected++; break;
                }
            }
            sb.Append(", requests ").Append(open).Append(" open / ").Append(waiting).Append(" waiting / ").Append(flying).Append(" flying / ")
              .Append(rejected).Append(" rejected, packages ").Append(s.Packages.Count).Append(", ").Append(F(s.LastMs, "0.00")).Append(" ms");
            Assignment a = bot.Assignment;
            if (a == null)
            {
                sb.Append("\n  no assignment\n");
                return;
            }
            double now = Time.timeSinceLevelLoad;
            GlobalPosition p = aircraft.GlobalPosition();
            sb.Append("\n  ").Append(MissionTypes.Name(a.Role)).Append(" pkg ").Append(a.PackageId).Append(" req ").Append(a.RequestId)
              .Append(", ").Append(MissionTypes.Name(a.Phase)).Append(", target ").Append(a.TargetId)
              .Append(" at ").Append(F((float)(XZ.Distance(new XZ(p.x, p.z), a.TargetPos) / 1000.0), "0.0")).Append(" km, ALR ")
              .Append(F(a.Alr * 100f, "0")).Append(" %");
            if (a.PushTime > now)
            {
                sb.Append(", push in ").Append(F((float)(a.PushTime - now), "0")).Append(" s");
            }
            sb.Append('\n');
        }

        private static string F(float v, string format) => v.ToString(format, CultureInfo.InvariantCulture);
    }
}

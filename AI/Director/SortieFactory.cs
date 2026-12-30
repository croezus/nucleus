using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Collections;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Nucleus.AI.Director
{
    internal enum AirframeClass : byte
    {
        Other,
        Plane,
        CombatHelo,
        TransportHelo,
        /// <summary>0.22.9: Dual-role transport + combat gunship helo/tiltwing (VL-49 Tarantula, UH-90 Ibis).</summary>
        DualRoleHelo,
        /// <summary>0.35: Fixed-wing cargo/drone transport jet using AIPilotTransportState only.</summary>
        TransportPlane,
        /// <summary>0.35: Dual-role fixed-wing transport + AWACS/support jet (e.g. C-75 Mercator with roof radome &amp; 1.1 MW laser).</summary>
        DualRolePlane,
    }

    /// <summary>
    /// ROADMAP phase 5 item 6 (0.6.2): an AI sortie flies what the director needs. Replaces the body of vanilla
    /// <c>FactionHQ.DeployAIAircraft</c> (every 5 s, server) only when the faction has unfilled package slots
    /// (<see cref="FactionDirector.DirectorState.Demands"/>): the vanilla gates are applied as they are (AI limit, reserve airframes,
    /// <c>airbasesSorted</c> + <c>CanSpawnAircraft</c>), the type / loadout / airbase are chosen for the slot (a standard loadout, or
    /// one composed from the hardpoint options legal at the airbase, like vanilla <c>WeaponManager.SelectAIAircraftWeapons</c>
    /// but for the role), then <c>Airbase.TrySpawnAircraft</c> as vanilla. No demand, no fit, a refused spawn or any error → the
    /// vanilla random sortie. Combat helicopters are offered like planes. Transport / supply demands get no directed sortie in
    /// this build: no option is ever marked <c>SortieOption.Helicopter</c>, so the helicopter-role match always fails (open-issues).
    /// </summary>
    internal static partial class SortieFactory
    {
        private const double PendingSeconds = 300.0;
        private const double VanillaTraceSeconds = 60.0;
        private const float DistanceScale = 50000f;

        private sealed class Pending
        {
            public FactionHQ Hq;
            public int RequestId;
            public MissionType Role;
            public bool HvtEscort;
            public bool Stratobomb;
            /// <summary>Carries a strong laser against Piledrivers.</summary>
            public bool BmdLaser;
            public bool AttackHelo;
            public XZ AirbasePos;
            public Loadout Loadout;
            public uint AircraftId;
            public float SlotWeight = 1f;
            public bool UsesDirectorOwnedHull;
            public bool ChargedEconomy;
            public SortieCost Cost;
            public double At;
        }

        private static readonly List<Pending> PendingList = new List<Pending>(8);
        /// <summary>Phase 7: directed sorties launched with nuclear stores (live count for the nuclear policy).</summary>
        private static readonly List<Pending> NuclearList = new List<Pending>(2);
        private static readonly List<SortieDemand> Work = new List<SortieDemand>(8);
        private static readonly List<SortieOption> Options = new List<SortieOption>(64);
        private static readonly List<AircraftDefinition> OptionTypes = new List<AircraftDefinition>(16);
        private static readonly List<Loadout> OptionLoadouts = new List<Loadout>(64);
        private static readonly List<float> OptionFuel = new List<float>(64);
        private static readonly List<string> OptionNames = new List<string>(64);
        private static readonly List<Airbase> OptionAirbases = new List<Airbase>(8);
        private static readonly List<float> MountScores = new List<float>(16);
        private static readonly List<float> MountRawScores = new List<float>(16);
        private static readonly List<object> MountWeapons = new List<object>(16);
        private static readonly List<int> MountRounds = new List<int>(16);
        private static readonly List<WeaponFacts> MountFacts = new List<WeaponFacts>(16);
        private static readonly List<bool> MountHasFacts = new List<bool>(16);
        private static readonly List<bool> MountRadome = new List<bool>(16);
        private static readonly List<LoadoutArchetype> ArchetypeScratch = new List<LoadoutArchetype>(4);
        private static readonly List<Loadout> ComposedScratch = new List<Loadout>(4);
        private static readonly Dictionary<FactionHQ, List<string>> RecentWeapons = new Dictionary<FactionHQ, List<string>>();
        private const int RecentHistoryLimit = 4;
        private static readonly Dictionary<AircraftDefinition, AirframeClass> ClassCache = new Dictionary<AircraftDefinition, AirframeClass>();
        private static readonly Dictionary<AircraftDefinition, bool> MechanicalCache = new Dictionary<AircraftDefinition, bool>();
        private static readonly Dictionary<FactionHQ, double> LastVanillaTrace = new Dictionary<FactionHQ, double>();
        private static readonly Dictionary<FactionHQ, PoolCaps> LastCaps = new Dictionary<FactionHQ, PoolCaps>();
        private static readonly Dictionary<FactionHQ, double> LastFullTrace = new Dictionary<FactionHQ, double>();
        private static readonly HashSet<uint> PendingIds = new HashSet<uint>();
        /// <summary>Phase 11: aircraft the director launched (idle landing applies to these only, not to mission-placed AI).</summary>
        private static readonly HashSet<uint> DirectedIds = new HashSet<uint>();
        private static readonly Dictionary<FactionHQ, RingBuffer<SortieDecision>> DecisionsByHq = new Dictionary<FactionHQ, RingBuffer<SortieDecision>>();
        private static readonly Dictionary<FactionHQ, string> LastBlockByHq = new Dictionary<FactionHQ, string>();
        /// <summary>0.22.5: consecutive deploy ticks on which no stocked airframe / loadout fitted a (request, role) demand.</summary>
        private static readonly Dictionary<(FactionHQ, int, MissionType), int> NoFitTicks = new Dictionary<(FactionHQ, int, MissionType), int>();
        private const int UnfittableTicks = 3;

        internal struct PoolSnapshot
        {
            public bool Valid;
            public int Active;
            public float WeightedActive;
            public int UcavActive;
            public int MaxPhysical;
            public float Limit;
            public int FreeSlots;
            public int Reserve;
            public int StockTotal;
            public int StockSpawnable;
            public string Posture;
            public bool PoolsEnabled;
            public bool SmallLimitMode;
            public PoolCaps Caps;
            public int InDef;
            public int InOff;
            public int InFlex;
            public int PendingCount;
            public bool SeparateLogisticsPool;
            public int LogisticsLimit;
            public int LogisticsActive;
            public int LogisticsHelos;
            public int LogisticsPlanes;
            public int LogisticsPending;
            public int LogisticsFreeSlots;
            public string LastBlockReason;
        }

        internal struct PendingInfo
        {
            public int RequestId;
            public MissionType Role;
            public uint AircraftId;
            public float AgeSeconds;
        }

        public static bool Directed(uint id) => DirectedIds.Contains(id);

        private static readonly AccessTools.FieldRef<FactionHQ, List<Aircraft>> ActiveAi = Field<List<Aircraft>>("activeAIAircraft");
        private static readonly AccessTools.FieldRef<FactionHQ, List<(Airbase airbase, float distance)>> AirbasesSorted =
            Field<List<(Airbase airbase, float distance)>>("airbasesSorted");

        private static AccessTools.FieldRef<FactionHQ, T> Field<T>(string name)
        {
            try
            {
                return AccessTools.FieldRefAccess<FactionHQ, T>(name);
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Director, $"SortieFactory: FactionHQ.{name} not found ({e.GetType().Name}); directed sorties off.");
                return null;
            }
        }

        public static string Problems => ActiveAi == null || AirbasesSorted == null ? "FactionHQ.activeAIAircraft / airbasesSorted" : null;

        public static void Reset()
        {
            CancelDeploys();
            PendingList.Clear();
            NuclearList.Clear();
            ClassCache.Clear();
            MechanicalCache.Clear();
            LastVanillaTrace.Clear();
            LastCaps.Clear();
            LastFullTrace.Clear();
            LastHeloWait.Clear();
            DirectedIds.Clear();
            RecentWeapons.Clear();
            DecisionsByHq.Clear();
            LastBlockByHq.Clear();
            NoFitTicks.Clear();
            CapabilityReader.Reset();
            AirframeCatalog.Reset();
            DroneCarriers.Reset();
            StratobombRoutes.Reset();
            CarrierBases.Clear();
            DroneTypes.Clear();
        }

        /// <summary>Directed nuclear sorties of the faction that are still pending or alive.</summary>
        public static int LiveNuclear(FactionHQ hq)
        {
            double now = Time.timeSinceLevelLoad;
            int n = 0;
            for (int i = NuclearList.Count - 1; i >= 0; i--)
            {
                Pending p = NuclearList[i];
                bool live = p.AircraftId == 0 ? now - p.At < PendingSeconds : FactionDirector.TargetAlive(p.AircraftId);
                if (!live)
                {
                    NuclearList.RemoveAt(i);
                    continue;
                }
                if (p.Hq == hq)
                {
                    n++;
                }
            }
            return n;
        }

        private static bool IsNuclear(Loadout loadout)
        {
            if (loadout == null || loadout.mounts == null)
            {
                return false;
            }
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                WeaponMount m = loadout.mounts[i].WeaponMount;
                if (m != null && m.info != null && m.info.nuclear)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 0.22.5: the faction's stock has had no airframe / loadout for this demand for <see cref="UnfittableTicks"/> deploy ticks in a
        /// row (e.g. SEAD against a 50 km SAM no ARM outranges): the director rejects the request instead of waiting on it forever.
        /// </summary>
        public static bool Unfittable(FactionHQ hq, int requestId, MissionType role)
        {
            return hq != null && NoFitTicks.TryGetValue((hq, requestId, role), out int n) && n >= UnfittableTicks;
        }

        /// <summary>Why the faction's last launch attempt failed (null = it did not).</summary>
        internal static string LastBlockOf(FactionHQ hq)
            => hq != null && LastBlockByHq.TryGetValue(hq, out string reason) ? reason : null;

        /// <summary>Forgets the no-fit streaks of a request (after the director acted on them).</summary>
        public static void ClearUnfit(FactionHQ hq, int requestId)
        {
            if (NoFitTicks.Count == 0)
            {
                return;
            }
            Keys.Clear();
            foreach (var k in NoFitTicks.Keys)
            {
                if (k.Item1 == hq && k.Item2 == requestId)
                {
                    Keys.Add(k);
                }
            }
            for (int i = 0; i < Keys.Count; i++)
            {
                NoFitTicks.Remove(Keys[i]);
            }
        }

        private static readonly List<(FactionHQ, int, MissionType)> Keys = new List<(FactionHQ, int, MissionType)>(8);

        /// <summary>A sortie launched for this request has not yet reached the director's free pool.</summary>
        public static bool HasPending(FactionHQ hq, int requestId)
        {
            for (int i = 0; i < PendingList.Count; i++)
            {
                if (PendingList[i].Hq == hq && PendingList[i].RequestId == requestId)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>True when <paramref name="botId"/> is already tracked in <see cref="PendingList"/> (spawned by SortieFactory).</summary>
        public static bool IsPending(uint botId)
        {
            if (botId == 0)
            {
                return false;
            }
            for (int i = 0; i < PendingList.Count; i++)
            {
                if (PendingList[i].AircraftId == botId)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Looks up the original (RequestId, Role) a directed sortie was spawned for, while still pending.</summary>
        public static bool TryGetSpawnIntent(uint botId, out int requestId, out MissionType role)
        {
            if (botId != 0)
            {
                for (int i = 0; i < PendingList.Count; i++)
                {
                    if (PendingList[i].AircraftId == botId)
                    {
                        requestId = PendingList[i].RequestId;
                        role = PendingList[i].Role;
                        return true;
                    }
                }
                if (DroneCarriers.TryTakeIntent(botId, out requestId))
                {
                    role = MissionType.Strike;
                    return true;
                }
            }
            requestId = 0;
            role = MissionType.None;
            return false;
        }

        /// <summary>Number of pending stratobombing sorties currently spawning/departing for <paramref name="hq"/>.</summary>
        public static int PendingStratobombCount(FactionHQ hq)
        {
            int n = 0;
            for (int i = 0; i < PendingList.Count; i++)
            {
                if (PendingList[i].Hq == hq && PendingList[i].Stratobomb)
                {
                    n++;
                }
            }
            return n;
        }

        /// <summary>Looks up the spawn airbase position of a pending sortie for <paramref name="requestId"/>.</summary>
        public static bool TryGetPendingOrigin(FactionHQ hq, int requestId, out XZ originPos)
        {
            if (hq != null && requestId != 0)
            {
                for (int i = 0; i < PendingList.Count; i++)
                {
                    if (PendingList[i].Hq == hq && PendingList[i].RequestId == requestId)
                    {
                        originPos = PendingList[i].AirbasePos;
                        return true;
                    }
                }
            }
            originPos = default;
            return false;
        }

        /// <summary>
        /// True when <paramref name="hq"/> has a stocked ultra-low-RCS stealth aircraft above <c>reserve + MinStockMargin</c> and, with
        /// <see cref="StratobombRoutes.On"/>, an airbase from which its way to <paramref name="target"/> is hidden from radar.
        /// Else <paramref name="refused"/> is the way that is seen (no radar in it = no aircraft);
        /// <paramref name="undecided"/>: not every airbase has been searched yet.
        /// </summary>
        public static bool CanSupplyStratobomb(FactionHQ hq, XZ target, out string from, out StratobombPlan refused, out bool undecided)
        {
            from = null;
            refused = default;
            undecided = false;
            if (!DirectorConfig.DirectedSorties || AirbasesSorted == null || hq == null)
            {
                return false;
            }
            int reserve = SortieGates.Reserve(hq.reserveAirframes, hq.factionPlayers.Count, hq.extraReservesPerPlayer);
            int margin = DirectorConfig.StratobombMinStockMargin != null ? DirectorConfig.StratobombMinStockMargin.Value : 1;
            float maxRcs = DirectorConfig.StratobombMaxCleanRcs != null ? DirectorConfig.StratobombMaxCleanRcs.Value : Pure.Brain.StratobombLogic.DefaultMaxCleanRcs;
            List<(Airbase airbase, float distance)> sorted = AirbasesSorted(hq);
            List<AircraftDefinition> types = Encyclopedia.i.aircraft;
            EconomyContext eco = DirectorEconomy.GetContext(hq);
            for (int t = 0; t < types.Count; t++)
            {
                AircraftDefinition def = types[t];
                if (!CanAcquireCapability(hq, def, reserve + margin, in eco) || !AnyAirbase(sorted, def))
                {
                    continue;
                }
                float cleanRcs = AirframeCatalog.CleanRcsOf(def);
                float maxSpeed = def.aircraftParameters != null ? def.aircraftParameters.maxSpeed : 0f;
                float flameout = AI.Brain.EngineBook.Get(def).FlameoutAltitude;
                if (Pure.Brain.StratobombLogic.IsEligibleAirframe(cleanRcs, 0f, maxSpeed, flameout, maxRcs))
                {
                    if (!StratobombRoutes.On)
                    {
                        return true;
                    }
                    for (int a = 0; a < sorted.Count; a++)
                    {
                        Airbase ab = sorted[a].airbase;
                        if (!CanLaunchFrom(ab, def))
                        {
                            continue;
                        }
                        if (!StratobombRoutes.TryFromAirbase(hq, ab, AirbasePos(ab), def, target, out StratobombPlan plan))
                        {
                            undecided = true;
                            continue;
                        }
                        if (plan.Hidden)
                        {
                            return true;
                        }
                        if (from == null)
                        {
                            from = AirbaseName(ab);
                            refused = plan;
                        }
                    }
                }
            }
            return false;
        }

        /// <summary>A sortie of <paramref name="role"/> was ordered and its aircraft has not appeared yet (carriers queue them).</summary>
        public static bool AwaitsSpawn(FactionHQ hq, MissionType role)
        {
            for (int i = 0; i < PendingList.Count; i++)
            {
                if (PendingList[i].Hq == hq && PendingList[i].Role == role && PendingList[i].AircraftId == 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>A sortie with a strong laser was ordered and has not reported for a task yet.</summary>
        public static bool LaserPending(FactionHQ hq)
        {
            for (int i = 0; i < PendingList.Count; i++)
            {
                if (PendingList[i].Hq == hq && PendingList[i].BmdLaser)
                {
                    return true;
                }
            }
            return false;
        }

        private static int PendingCount(FactionHQ hq, int requestId, MissionType role)
        {
            int n = 0;
            for (int i = 0; i < PendingList.Count; i++)
            {
                Pending p = PendingList[i];
                if (p.Hq == hq && p.RequestId == requestId && p.Role == role)
                {
                    n++;
                }
            }
            return n;
        }

        /// <summary><c>Spawner.SpawnAircraft</c> postfix: binds a directed sortie's aircraft (same faction and loadout object) to its
        /// slot. Standard loadouts are shared assets, so the loadout alone can match the other faction's sortie (N-31).</summary>
        public static void OnSpawned(Aircraft aircraft, Loadout loadout)
        {
            if (aircraft == null || loadout == null)
            {
                return;
            }
            for (int i = 0; i < NuclearList.Count; i++)
            {
                if (NuclearList[i].AircraftId == 0 && NuclearList[i].Hq == aircraft.NetworkHQ
                    && ReferenceEquals(NuclearList[i].Loadout, loadout))
                {
                    NuclearList[i].AircraftId = aircraft.persistentID.Id;
                }
            }
            for (int i = 0; i < PendingList.Count; i++)
            {
                Pending p = PendingList[i];
                if (p.AircraftId == 0 && p.Hq == aircraft.NetworkHQ && ReferenceEquals(p.Loadout, loadout))
                {
                    p.AircraftId = aircraft.persistentID.Id;
                    DirectedIds.Add(p.AircraftId);
                    if (p.UsesDirectorOwnedHull)
                    {
                        DirectorEconomy.RegisterActiveOwnedAircraft(p.Hq, aircraft);
                    }
                    if (p.ChargedEconomy)
                    {
                        DirectorEconomy.RegisterChargedSortie(p.Hq, aircraft);
                        DirectorEconomy.RegisterSortieAircraft(p.Hq, aircraft, in p.Cost, p.UsesDirectorOwnedHull, p.Role, p.RequestId, p.At);
                    }
                    BotState boundBot = BotRegistry.Get(aircraft);
                    if (boundBot != null)
                    {
                        boundBot.SpawnRequestId = p.RequestId;
                        boundBot.SpawnRole = p.Role;
                        boundBot.OriginalRequestId = p.RequestId;
                        boundBot.OriginalRole = p.Role;
                        boundBot.SortieHullSource = p.UsesDirectorOwnedHull
                            ? (p.Cost.HullPurchaseCost > 0.001f ? SortieHullSource.Bought : SortieHullSource.OwnedReuse)
                            : SortieHullSource.Free;
                        boundBot.SortieHullPaid = p.Cost.HullPurchaseCost > 0f ? p.Cost.HullPurchaseCost : 0f;
                        boundBot.SortieWeaponsPaid = p.Cost.LoadoutCost > 0f ? p.Cost.LoadoutCost : 0f;
                    }
                    var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirSortie);
                    e.Faction = FactionName(p.Hq);
                    e.A = "bound";
                    e.B = aircraft.definition != null ? aircraft.definition.unitName : aircraft.name;
                    e.I0 = p.RequestId;
                    e.I1 = (int)p.Role;
                    e.UnitId = aircraft.persistentID.Id;
                    e.UnitType = e.B;
                    TraceLog.Emit(ref e, null);
                    return;
                }
            }
        }

        /// <summary>A bot entered the director's free pool: its sortie is no longer pending.</summary>
        public static void OnCandidate(uint botId)
        {
            for (int i = PendingList.Count - 1; i >= 0; i--)
            {
                if (PendingList[i].AircraftId == botId)
                {
                    PendingList.RemoveAt(i);
                }
            }
        }

        /// <summary>Needs a taxiway and a runway: neither a helicopter nor a tiltwing, nor a drone that rockets lift from its hangar (HY1).</summary>
        internal static bool NeedsRunway(AircraftDefinition def)
        {
            if (HydraCompat.RocketLaunched(def))
            {
                return false;
            }
            AirframeClass cls = Classify(def);
            return cls == AirframeClass.Plane || cls == AirframeClass.DualRolePlane || cls == AirframeClass.TransportPlane;
        }

        private const float MinDeckRunMeters = 150f;

        /// <summary>The airbase has the type ready, and a plane can take off there (TV5: not from a short deck without a ski jump).</summary>
        private static bool CanLaunchFrom(Airbase airbase, AircraftDefinition def)
        {
            if (!Airfield.HangarBlocks.CanLaunch(airbase, def))
            {
                return false;
            }
            if (DirectorConfig.ShortDeckTakeoff.Value || !airbase.TryGetAttachedUnit(out Unit ship) || !(ship is Ship))
            {
                return true;
            }
            bool needsRunway = NeedsRunway(def);
            float longest = 0f;
            bool skiJump = false;
            if (airbase.runways != null)
            {
                foreach (Airbase.Runway runway in airbase.runways)
                {
                    if (runway != null && runway.Takeoff)
                    {
                        longest = Mathf.Max(longest, runway.Length);
                        skiJump |= runway.SkiJump;
                    }
                }
            }
            return Pure.Airfield.TakeoffDirection.CanLeaveDeck(needsRunway, longest, skiJump, MinDeckRunMeters);
        }

        /// <summary>0.35: true when <paramref name="def"/> is an unmanned UCAV (<c>Pilot.Category.Mechanical</c>, e.g. Q-4D Hammerhead).</summary>
        internal static bool IsMechanicalDef(AircraftDefinition def)
        {
            if (def == null)
            {
                return false;
            }
            if (MechanicalCache.TryGetValue(def, out bool cached))
            {
                return cached;
            }
            bool mech = false;
            Aircraft prefab = def.unitPrefab != null ? def.unitPrefab.GetComponent<Aircraft>() : null;
            Pilot pilot = prefab != null && prefab.pilots != null && prefab.pilots.Length > 0 && prefab.pilots[0] != null
                ? prefab.pilots[0]
                : (def.unitPrefab != null ? def.unitPrefab.GetComponentInChildren<Pilot>(true) : null);
            if (pilot != null && pilot.category == Pilot.Category.Mechanical)
            {
                mech = true;
            }
            MechanicalCache[def] = mech;
            return mech;
        }

        internal static float SlotWeightOf(AircraftDefinition def)
        {
            if (!IsMechanicalDef(def))
            {
                return 1f;
            }
            return DirectorConfig.UcavSlotWeight != null ? DirectorConfig.UcavSlotWeight.Value : SortieGates.DefaultUcavSlotWeight;
        }

        internal static float SlotWeightOf(Aircraft a)
        {
            if (a == null)
            {
                return 0f;
            }
            BotState b = BotRegistry.Get(a);
            bool mech = b != null ? b.IsMechanical : IsMechanicalDef(a.definition);
            if (!mech)
            {
                return 1f;
            }
            return DirectorConfig.UcavSlotWeight != null ? DirectorConfig.UcavSlotWeight.Value : SortieGates.DefaultUcavSlotWeight;
        }

        private static float ComputeCombatLimit(FactionHQ hq)
        {
            if (hq == null)
            {
                return 0f;
            }
            int own = hq.factionPlayers.Count;
            int enemy = 0;
            foreach (FactionHQ other in FactionRegistry.GetAllHQs())
            {
                if (other != hq)
                {
                    enemy += other.GetPlayers(false).Count;
                }
            }
            return SortieGates.AiLimit(hq.AIAircraftLimit, enemy, hq.addAIPerEnemyPlayer, own, hq.reduceAIPerFriendlyPlayer);
        }

        private static bool UseSeparateLogistics(float combatLimit, out int logisticsLimit)
        {
            bool enabled = DirectorConfig.SeparateLogisticsPool != null && DirectorConfig.SeparateLogisticsPool.Value;
            int bonus = DirectorConfig.BonusLogisticsSlots != null ? DirectorConfig.BonusLogisticsSlots.Value : 5;
            logisticsLimit = SortieGates.LogisticsLimit(combatLimit, bonus, enabled);
            return logisticsLimit > 0;
        }

        /// <summary>
        /// Single source of truth for a faction's effective combat AI slots (clamped &gt;= 0) and dedicated logistics slots.
        /// Shared by <see cref="DirectorEconomy"/> so virtual AI slot accounting matches live sortie pools.
        /// </summary>
        internal static void ComputeSlotLimits(FactionHQ hq, out float combatLimit, out int logisticsLimit)
        {
            if (hq == null)
            {
                combatLimit = 0f;
                logisticsLimit = 0;
                return;
            }
            float raw = ComputeCombatLimit(hq);
            combatLimit = raw > 0f ? raw : 0f;
            UseSeparateLogistics(combatLimit, out logisticsLimit);
        }

        internal static bool HasAircraftCargoOrTroops(Aircraft a)
        {
            if (a == null || a.weaponStations == null)
            {
                return false;
            }
            for (int i = 0; i < a.weaponStations.Count; i++)
            {
                WeaponStation ws = a.weaponStations[i];
                if (ws != null && (ws.Cargo || (ws.WeaponInfo != null && (ws.WeaponInfo.cargo || ws.WeaponInfo.troops || ws.WeaponInfo.mountedUnit))))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsLogisticsAircraft(Aircraft a)
        {
            if (a == null)
            {
                return false;
            }
            BotState b = BotRegistry.Get(a);
            if (b != null)
            {
                return b.IsTransportHelo || b.IsTransportPlane;
            }
            if (a.definition == null)
            {
                return false;
            }
            AirframeClass cls = Classify(a.definition);
            if (cls == AirframeClass.TransportHelo || cls == AirframeClass.TransportPlane)
            {
                return true;
            }
            if (cls == AirframeClass.DualRoleHelo || cls == AirframeClass.DualRolePlane)
            {
                return HasAircraftCargoOrTroops(a);
            }
            return false;
        }

        private static int CountLogisticsActive(FactionHQ hq, out int activeHelos, out int activePlanes)
        {
            activeHelos = 0;
            activePlanes = 0;
            if (ActiveAi == null || hq == null)
            {
                return 0;
            }
            List<Aircraft> active = ActiveAi(hq);
            for (int i = 0; i < active.Count; i++)
            {
                Aircraft a = active[i];
                if (a == null || a.disabled || a.definition == null)
                {
                    continue;
                }
                BotState b = BotRegistry.Get(a);
                if (b != null && b.DeathReported)
                {
                    continue;
                }
                if (b != null)
                {
                    if (b.IsTransportHelo)
                    {
                        activeHelos++;
                    }
                    else if (b.IsTransportPlane)
                    {
                        activePlanes++;
                    }
                }
                else if (IsLogisticsAircraft(a))
                {
                    if (IsTransportPlane(a.definition))
                    {
                        activePlanes++;
                    }
                    else
                    {
                        activeHelos++;
                    }
                }
            }
            return activeHelos + activePlanes;
        }

        private static float WeightedActiveOf(FactionHQ hq, bool excludeLogistics, out int physicalCount, out int ucavCount)
        {
            physicalCount = 0;
            ucavCount = 0;
            if (ActiveAi == null || hq == null)
            {
                return 0f;
            }
            List<Aircraft> active = ActiveAi(hq);
            float sum = 0f;
            for (int i = 0; i < active.Count; i++)
            {
                Aircraft a = active[i];
                if (a == null || a.disabled)
                {
                    continue;
                }
                BotState b = BotRegistry.Get(a);
                if (b != null && b.DeathReported)
                {
                    continue;
                }
                if (excludeLogistics && IsLogisticsAircraft(a))
                {
                    continue;
                }
                physicalCount++;
                float w = SlotWeightOf(a);
                if (w < 0.999f)
                {
                    ucavCount++;
                }
                sum += w;
            }
            return sum;
        }

        /// <summary>Current AI aircraft limit and whole free slots (using 0.35 float-weighted UCAV slots and physical FPS cap).</summary>
        public static int FreeSlots(FactionHQ hq, out float limit)
        {
            float rem = FreeSlotsFloat(hq, out limit, out _, out int physical, out _, out int pendingPhysical, out int maxPhysical);
            if (physical + pendingPhysical >= maxPhysical)
            {
                return 0;
            }
            return Math.Max(0, (int)Math.Floor(rem + 0.001f));
        }

        private static float FreeSlotsFloat(FactionHQ hq, out float limit, out float weightedActive,
            out int physicalActive, out int ucavActive, out int pendingPhysical, out int maxPhysical)
        {
            limit = 0f;
            weightedActive = 0f;
            physicalActive = 0;
            ucavActive = 0;
            pendingPhysical = 0;
            maxPhysical = 0;
            if (ActiveAi == null || hq == null)
            {
                return 0f;
            }
            limit = ComputeCombatLimit(hq);
            bool separateLogi = UseSeparateLogistics(limit, out _);
            float mult = DirectorConfig.MaxPhysicalAiMultiplier != null ? DirectorConfig.MaxPhysicalAiMultiplier.Value : 2.0f;
            maxPhysical = SortieGates.MaxPhysical(limit, mult);
            weightedActive = WeightedActiveOf(hq, separateLogi, out physicalActive, out ucavActive);
            float weightedPending = 0f;
            for (int i = 0; i < PendingList.Count; i++)
            {
                if (PendingList[i].Hq == hq && PendingList[i].AircraftId == 0)
                {
                    pendingPhysical++;
                    weightedPending += PendingList[i].SlotWeight;
                }
            }
            return SortieGates.RemainingSlots(limit, weightedActive, weightedPending);
        }

        /// <summary>
        /// <c>FactionHQ.DeployAIAircraft</c> prefix body. True = skip vanilla. The launch is decided by <see cref="DeployStages"/> over the
        /// next frames (<see cref="StepDeploy"/>): composing loadouts for every type at every airbase took 50–100 ms in one frame. Without
        /// a running director nobody drives those steps, so everything happens at once.
        /// </summary>
        public static bool TryDeploy(FactionHQ hq)
        {
            if (_vanillaCall)
            {
                return false;
            }
            if (DirectorConfig.On && Session.Started && Net.NetRole.IsServer && hq != null)
            {
                if (!ReferenceEquals(_deploying, hq) && !DeployQueue.Contains(hq))
                {
                    DeployQueue.Add(hq);
                }
                return true;
            }
            CancelDeploys();
            IEnumerator<PerfStage> job = DeployStages(hq);
            while (job.MoveNext())
            {
            }
            return !_wantsVanilla;
        }

        private static readonly StagedWork Deploys = new StagedWork(Stopwatch.GetTimestamp);
        private static readonly List<FactionHQ> DeployQueue = new List<FactionHQ>(2);
        private static readonly Action<FactionHQ> VanillaDeploy = FindVanillaDeploy();
        private static FactionHQ _deploying;
        private static bool _wantsVanilla;
        private static bool _vanillaCall;

        private static Action<FactionHQ> FindVanillaDeploy()
        {
            try
            {
                return AccessTools.MethodDelegate<Action<FactionHQ>>(AccessTools.Method(typeof(FactionHQ), "DeployAIAircraft"));
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Director, $"SortieFactory: FactionHQ.DeployAIAircraft not callable ({e.GetType().Name}); no vanilla sorties beside the director's.");
                return null;
            }
        }

        private static void CancelDeploys()
        {
            Deploys.Cancel();
            DeployQueue.Clear();
            _deploying = null;
            DeployTypes.Clear();
            DeployBases.Clear();
            Options.Clear();
            OptionTypes.Clear();
            OptionLoadouts.Clear();
            OptionAirbases.Clear();
            LoadoutIndex.Clear();
        }

        public static void BeginDeployFrame(long limit) => Deploys.BeginFrame(limit);

        /// <summary>Goes on with the launch being decided, within the frame's budget. False = none is, the director may use the frame.</summary>
        public static bool StepDeploy()
        {
            while (!Deploys.Running)
            {
                if (DeployQueue.Count == 0)
                {
                    return false;
                }
                _deploying = DeployQueue[0];
                DeployQueue.RemoveAt(0);
                if (_deploying != null)
                {
                    Deploys.Start(DeployStages(_deploying), PerfStage.DirectorDeploy);
                }
            }
            if (_deploying == null)
            {
                Deploys.Cancel(); // the faction is gone with its scene
                return true;
            }
            while (Deploys.MayStep)
            {
                long perf = Perf.Begin(Subsystem.Director);
                try
                {
                    using (Perf.Stage(Deploys.Next))
                    {
                        if (!Deploys.Step())
                        {
                            continue;
                        }
                    }
                }
                catch (Exception e)
                {
                    _wantsVanilla = false;
                    PatchGuard.Report("SortieFactory.Deploy", e);
                }
                finally
                {
                    Perf.End(Subsystem.Director, perf);
                }
                FactionHQ hq = _deploying;
                _deploying = null;
                if (_wantsVanilla && VanillaDeploy != null)
                {
                    _vanillaCall = true;
                    try
                    {
                        using (Perf.Stage(PerfStage.DirectorGameSpawn))
                        {
                            VanillaDeploy(hq);
                        }
                    }
                    catch (Exception e)
                    {
                        PatchGuard.Report("FactionHQ.DeployAIAircraft", e);
                    }
                    finally
                    {
                        _vanillaCall = false;
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// One launch decision: directed transports, then a sortie for an open demand, then free transports. Leaves
        /// <see cref="_wantsVanilla"/> set when vanilla should send its own random sortie: nothing was launched, the open demands could be paid
        /// for, and the director is not the only one that spawns (phase 11, Exclusive). 0.21.0: transport / evac helicopters (Tarantula, Ibis)
        /// may still spawn with vanilla cargo loadouts in Exclusive mode. The director's tick rests meanwhile, so the demands stay as they are.
        /// </summary>
        private static IEnumerator<PerfStage> DeployStages(FactionHQ hq)
        {
            _wantsVanilla = false;
            bool launched = false;
            // Give directed air logistics (repair, AD, radar, garrison, supply) a fair dispatch slot before
            // standing/offence combat sorties when no critical survival demand (Intercept/AWACS/SOJ) is waiting,
            // or immediately when logistics has its own separate pool and combat slots are 0.
            // Works in both Exclusive and Directed sortie modes so ProduceStanding() cannot starve logistics to 0.
            bool allowDirectedLogi = hq != null && AI.Logistics.LogisticsDirector.HasOpenAirNeed(hq)
                && (!HasCriticalSurvivalDemand(hq)
                    || (UseSeparateLogistics(ComputeCombatLimit(hq), out _) && ComputeCombatLimit(hq) <= 0f));
            if (allowDirectedLogi)
            {
                launched = TryTransports(hq, true);
            }
            DeployResult result = DeployResult.None;
            if (!launched && Prepare(hq, out DeployPlan plan))
            {
                for (int t = 0; t < DeployTypes.Count; t++)
                {
                    yield return PerfStage.DirectorOptions;
                    AircraftDefinition def = DeployTypes[t];
                    if (!TrySource(hq, def, plan.Reserve, in plan.Eco, out HullSource source))
                    {
                        continue;
                    }
                    bool closeCasOnly = false;
                    if (!SortieGates.CanFitSlot(plan.RemainingSlots, SlotWeightOf(def), plan.PhysicalTotal, plan.MaxPhysical))
                    {
                        // A fractional slot (< 1.0) is for UCAVs that fit the remaining weight, and for an attack helicopter with a target nearby.
                        closeCasOnly = FitsHalfSlot(plan, def);
                        if (!closeCasOnly)
                        {
                            continue;
                        }
                    }
                    // Vanilla takes the first airbase (nearest the front) that can spawn the type; the choice here also weighs the
                    // distance to the target, so every airbase that can spawn it is an option.
                    int typeIndex = -1;
                    for (int a = 0; a < DeployBases.Count; a++)
                    {
                        Airbase ab = DeployBases[a];
                        if (!CanLaunchFrom(ab, def))
                        {
                            continue;
                        }
                        if (IsAttackHelo(def) && CanOfferCombatHelo(hq))
                        {
                            AddHeloRisks(hq, AirbasePos(ab));
                        }
                        if (closeCasOnly && !HasCloseCas(ab))
                        {
                            continue;
                        }
                        AddOptions(hq, def, ab, in source, in plan.Eco, closeCasOnly, ref typeIndex);
                        yield return PerfStage.DirectorOptions;
                    }
                }
                yield return PerfStage.DirectorChoose;
                result = Launch(plan);
                launched = result == DeployResult.Launched;
            }
            bool noFunds = result == DeployResult.NoFunds;
            // N-28: a combat demand the wallet cannot pay for blocks vanilla's free sorties, not the transports.
            if (!launched && (DirectorConfig.ExclusiveSorties || noFunds))
            {
                yield return PerfStage.DirectorDeploy;
                launched = TryTransports(hq, false);
            }
            _wantsVanilla = !(launched || noFunds || (DirectorConfig.ExclusiveSorties && ActiveAi != null && AirbasesSorted != null && hq != null
                && FactionDirector.StateOf(hq) != null));
        }

        private static bool TryTransports(FactionHQ hq, bool directedOnly)
        {
            return (DirectorConfig.AllowVanillaTransportHelos.Value && TrySpawnTransportHelo(hq, directedOnly))
                || (DirectorConfig.AllowVanillaTransportPlanes != null && DirectorConfig.AllowVanillaTransportPlanes.Value
                    && TrySpawnTransportPlane(hq, directedOnly));
        }

        private static bool HasCriticalSurvivalDemand(FactionHQ hq)
        {
            var s = FactionDirector.StateOf(hq);
            if (s == null || s.Demands == null)
            {
                return false;
            }
            for (int i = 0; i < s.Demands.Count; i++)
            {
                MissionType role = s.Demands[i].Role;
                if (role == MissionType.Intercept || role == MissionType.Awacs || role == MissionType.Soj)
                {
                    return true;
                }
            }
            return false;
        }

    }
}

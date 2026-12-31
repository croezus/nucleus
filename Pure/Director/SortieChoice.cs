using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>A package slot the director could not fill from the aircraft in the air: a sortie should fly it.</summary>
    public struct SortieDemand
    {
        public int RequestId;
        public MissionType Role;
        /// <summary>Guard of an own AWACS or transport (<see cref="HvtPolicy.IsEscort"/>), not the escort of a strike: a defence slot.</summary>
        public bool HvtEscort;
        public int Count;
        /// <summary>Reach of the threat to suppress (SEAD / SOJ fit), 0 otherwise.</summary>
        public float ThreatRange;
        public XZ Target;
        public float Priority;
        /// <summary>Phase 7 nuclear policy: a nuclear loadout may fly this demand.</summary>
        public bool AllowNuclear;
        /// <summary>Phase 11: enemy air or radar SAMs at the target (a strategic bomber stays back).</summary>
        public bool Contested;
        /// <summary>0.22.0: tactical Strike sub-kind (AntiShip, Fortified, AntiArmor, Standoff).</summary>
        public StrikeKind Kind;
        /// <summary>CH1: what the target itself is, whatever air defence reaches it (<see cref="Kind"/> turns into Standoff under a long-range SAM).</summary>
        public StrikeKind TargetKind;
        /// <summary>CH1: risk of a low helicopter sortie by airbase, from the risk map; null = not looked at.</summary>
        public List<HeloRisk> HeloRisks;
        /// <summary>CH1: only an attack helicopter for which the target is close may fly it (<see cref="HeloCasPolicy.HeloFirst"/>).</summary>
        public bool HeloOnly;
        /// <summary>A ballistic missile to stop: no other sortie goes before it.</summary>
        public bool MissileDefence;
        /// <summary>Known target air-defence &amp; cluster profile for loadout survivability and saturation evaluation.</summary>
        public TargetProfile TargetProfile;
        /// <summary>High-altitude stealth stratobombing sortie (internal bays only, undetected airbase, ultra-low RCS).</summary>
        public bool Stratobomb;
        /// <summary>Maximum clean RCS eligible for stratobombing (0 = default <c>StratobombLogic.DefaultMaxCleanRcs</c>).</summary>
        public float StratobombMaxRcs;
        /// <summary>
        /// Option index -> way to the target (m) for every option whose stratobomb route no known radar sees (<see cref="Brain.StratobombRoute"/>,
        /// tracker #106); the others never fly it. Null = routes are not checked, <see cref="SortieOption.AirbaseUndetected"/> decides.
        /// </summary>
        public Dictionary<int, float> HiddenRoutes;
        /// <summary>Estimated total economic value of the target cluster / objective (0 = unknown/default).</summary>
        public float TargetValue;
        /// <summary>Estimated sortie attrition probability in [0, 1] derived from RiskMap + TargetProfile.</summary>
        public float EstimatedLossProb;
        /// <summary>Kill income ($M) of the best few targets there, all of them destroyed (0 = unknown).</summary>
        public float TargetIncome;
        /// <summary>Kill income ($M) of the best 1, 2, 3… targets a volley reaches (<see cref="StrikeVolley.Radius"/>); null = not estimated.</summary>
        public float[] VolleyIncome;
        /// <summary>Attrition probability of a shooter that stays outside the air defence of the target (0 = not estimated).</summary>
        public float StandoffLossProb;
        /// <summary>The request is too young to buy a hull for: many end before an aircraft bought now would be in the air.</summary>
        public bool HoldPurchase;
        /// <summary>Require long-range BVR ramjet missiles (e.g. AAM-36 Scimitar, LongAaStores &gt; 0) for AWACS hunting.</summary>
        public bool RequireLongAa;
        /// <summary>The loadout needs an A-A missile with at least this range, m (0 = any).</summary>
        public float MinAaRange;
        /// <summary>True when a sibling flight already exists and this sortie should prefer a different airbase / bearing.</summary>
        public bool HasAvoidOrigin;
        /// <summary>Origin/position of the sibling flight to separate from around <see cref="Target"/>.</summary>
        public XZ AvoidOriginPos;
        /// <summary>High-priority laser BMD sortie against incoming Piledriver TBMs (requires <see cref="Capability.HasBmdLaser"/>).</summary>
        public bool LaserBmd;
        /// <summary>An AWACS demand when Piledrivers fly or may soon, or in FLUSH (<see cref="LaserDuty.PreferStrongLaser"/>): airframes with a BMD laser score <see cref="SortieChoice.BmdLaserPreference"/> times.</summary>
        public bool PreferBmdLaser;
        /// <summary>The station needs a strong laser (<see cref="LaserDuty.Need"/>): others fly only when no aircraft with one can.</summary>
        public bool NeedBmdLaser;
        /// <summary>With <see cref="NeedBmdLaser"/>: a weaker AWACS is there already, another one must not be launched.</summary>
        public bool LaserOnly;
        /// <summary>A raid (<see cref="RaidPolicy"/>): flown only with a loadout composed for it.</summary>
        public RaidKind Raid;
        /// <summary>The dearest aircraft the target of the raid pays for, $M: from the stock, and bought for it (0 = none may be bought).</summary>
        public float RaidMaxHull;
        public float RaidMaxHullBought;
    }

    /// <summary>One way to launch a sortie: aircraft type, loadout (standard or composed for a role), airbase.</summary>
    public struct SortieOption
    {
        public int Type;
        public int Loadout;
        public int Airbase;
        public XZ AirbasePos;
        public Capability Cap;
        public bool Composed;
        /// <summary>The role a composed loadout was built for (it is offered for that role only).</summary>
        public MissionType ComposedFor;
        /// <summary>The strike sub-kind a composed Strike loadout was built for (used for per-kind composition caching).</summary>
        public StrikeKind ComposedKind;
        /// <summary>A stealth jet with external stores that <see cref="StealthLoadoutPolicy"/> chose for <see cref="RequestId"/>: offered to that request only.</summary>
        public bool ExternalForRequest;
        public int RequestId;
        /// <summary>A helicopter (phase 5b): offered only for transport / supply demands. Reserved: <c>SortieFactory</c> never sets it in
        /// this build, so those demands find no option.</summary>
        public bool Helicopter;
        /// <summary>Fit for a capture lift (<c>CargoFacts.CaptureFit</c>), 0 = no vehicles.</summary>
        public float CargoFit;
        /// <summary>Fit for a ground resupply lift (rearm cargo items carried), 0 = none.</summary>
        public float SupplyFit;
        /// <summary>The loadout carries nuclear stores: offered only to demands with <see cref="SortieDemand.AllowNuclear"/> and stealth RCS aircraft.</summary>
        public bool Nuclear;
        /// <summary>0.22.0: clean prefab RCS (0 = unknown; &lt; 0.20 = stealth, eligible for stealth bonus and nuclear delivery).</summary>
        public float CleanRcs;
        /// <summary>Exact engine flameout altitude MSL (0 = unknown), used to verify stratobombing ceiling.</summary>
        public float FlameoutAlt;
        /// <summary>A pure combat helicopter (<see cref="HeloCasPolicy"/>), not a gunship.</summary>
        public bool AttackHelo;
        /// <summary>Less than a whole AI slot is free: offered to close targets only (<see cref="HeloCasPolicy.MinFreeSlots"/>).</summary>
        public bool CloseCasOnly;
        /// <summary>True when this airbase is currently undetected by known enemy surface radars and enemy AWACS.</summary>
        public bool AirbaseUndetected;
        /// <summary>Phase 11: the type's role weights (<see cref="HasRoles"/> false = unknown, suitability 1).</summary>
        public RoleWeights Roles;
        public bool HasRoles;
        /// <summary>Price against the median type for <see cref="AirRoleWorth"/> (0 = not weighed); applies in every posture.</summary>
        public float WorthCost;
        /// <summary>Phase 11: the type's fuel data (unknown = no range check).</summary>
        public FuelSpec Fuel;
        /// <summary>Number of currently active AI aircraft of this same type in the faction (fleet variety penalty).</summary>
        public int ActiveSameType;
        /// <summary>Carrier speed, turn, T/W, and stealth profile for kinematics-aware loadout scoring.</summary>
        public AirframeKinematics Kinematics;
        /// <summary>Loadout archetype tag (for composed variants and trace diagnostics).</summary>
        public LoadoutArchetype Archetype;
        /// <summary>Price of the aircraft, $M, whether it is bought or not; set for the options of a raid.</summary>
        public float Hull;
        /// <summary>Soft repeat-loadout multiplier in (0, 1] (0 = unset → 1.0).</summary>
        public float RecentFactor;
        /// <summary>Economic cost breakdown of this sortie option (hull purchase + replacement value + loadout cost).</summary>
        public SortieCost Cost;
        /// <summary>True when this option uses a Director-owned airframe (existing hangar hull or fresh purchase) instead of AircraftSupply.</summary>
        public bool UsesDirectorOwnedHull;
        /// <summary>The airframe is the last one of the player reserve: only <see cref="SortieGates.MayTakeLastReserve"/> demands may fly it.</summary>
        public bool LastReserve;
        /// <summary>Unit name of the type, the key of <see cref="LossStats"/> (null = unknown).</summary>
        public string TypeName;
    }

    /// <summary>Why the best other type did not fly.</summary>
    public enum PassedOver : byte
    {
        /// <summary>No other type could fly the demand.</summary>
        None,
        /// <summary>Its quality is lower.</summary>
        Quality,
        /// <summary>Too far below the best type while money is good (<see cref="LoadoutTuning.TopAirframeBand"/>).</summary>
        Tier,
        /// <summary>At least as good, but more of them are in the air.</summary>
        Variety,
        /// <summary>At least as good, but lost on price or a recently used weapon.</summary>
        Price,
        /// <summary>Had the higher score, the random draw took another.</summary>
        Roll,
        /// <summary>The target is close support for an attack helicopter (<see cref="HeloCasPolicy"/>).</summary>
        CloseCas,
    }

    /// <summary>The chosen type against the best other one, for the trace.</summary>
    public struct SortieRunnerUp
    {
        /// <summary>An option of the best other type, valid only when <see cref="Why"/> is not None.</summary>
        public int Option;
        public PassedOver Why;
        /// <summary>Best quality among the options of each type: the score without variety, recent weapons and price.</summary>
        public float ChosenQuality;
        public float Quality;
        /// <summary>Only the best types and their equals were allowed.</summary>
        public bool TopOnly;
    }

    /// <summary>Zero-allocation summary of how <see cref="EconomyEvaluator"/> filtered and scored options for one demand.</summary>
    public struct SortieEconomyAudit
    {
        public int AffordableOptions;
        public int BlockedCash;
        public int BlockedReserve;
        public int BlockedHullCap;
        public int BlockedSavings;
        /// <summary>Bit d: demand d (of the first 64) has an option that only the purchase rules hold back, not a lack of funds or fit.</summary>
        public ulong HeldDemands;

        public bool Held(int demand) => demand < 64 && (HeldDemands & (1UL << demand)) != 0;
        public float WinningRoiFactor;
        public SortieRunnerUp RunnerUp;

        public int TotalBlocked => BlockedCash + BlockedReserve + BlockedHullCap + BlockedSavings;
    }

    /// <summary>The vanilla gates of <c>FactionHQ.DeployAIAircraft</c> (IL 0.34.6), so a directed sortie never breaks them.</summary>
    public static class SortieGates
    {
        /// <summary>Default AI slot weight of an unmanned UCAV (Q-4D Hammerhead): two of them take one slot.</summary>
        public const float DefaultUcavSlotWeight = 0.5f;

        /// <summary><c>AIAircraftLimit + enemyPlayers · addAIPerEnemyPlayer − ownPlayers · reduceAIPerFriendlyPlayer</c>.</summary>
        public static float AiLimit(int aiLimit, int enemyPlayers, float addPerEnemy, int ownPlayers, float reducePerFriendly)
        {
            return aiLimit + enemyPlayers * addPerEnemy - ownPlayers * reducePerFriendly;
        }

        /// <summary>Vanilla spawns only while <c>active &lt; limit</c>.</summary>
        public static bool UnderLimit(int active, float limit) => active < limit;

        /// <summary>0.35: weighted remaining AI slots (<c>limit - weightedActive - weightedPending</c>, clamped ≥ 0).</summary>
        public static float RemainingSlots(float limit, float weightedActive, float weightedPending)
        {
            float rem = limit - weightedActive - weightedPending;
            return rem > 0f ? rem : 0f;
        }

        /// <summary>0.35: hard physical AI aircraft ceiling for FPS safety when UCAVs have fractional slot weight.</summary>
        public static int MaxPhysical(float limit, float multiplier)
        {
            int baseLim = (int)Math.Ceiling(Math.Max(0f, limit));
            float m = multiplier < 1f ? 1f : multiplier;
            int scaled = (int)Math.Ceiling(Math.Max(0f, limit) * m);
            return Math.Max(baseLim, scaled);
        }

        /// <summary>0.35: true when a unit of weight <paramref name="unitWeight"/> fits into remaining float slots and physical ceiling.</summary>
        public static bool CanFitSlot(float remaining, float unitWeight, int physicalTotal, int maxPhysical)
        {
            if (physicalTotal >= maxPhysical)
            {
                return false;
            }
            float w = unitWeight < 0f ? 0f : unitWeight;
            return remaining + 0.001f >= w;
        }

        /// <summary>True when the dedicated bonus logistics pool is active (applies at any combat AI limit, including 0).</summary>
        public static bool UseSeparateLogisticsPool(float combatLimit, int bonusSlots, bool separatePool)
        {
            return separatePool && bonusSlots > 0;
        }

        /// <summary>Dedicated non-burning bonus logistics slots above the combat limit (0 only when disabled or bonusSlots &lt;= 0).</summary>
        public static int LogisticsLimit(float combatLimit, int bonusSlots, bool separatePool)
        {
            return UseSeparateLogisticsPool(combatLimit, bonusSlots, separatePool) ? bonusSlots : 0;
        }

        /// <summary>Remaining free slots in the dedicated logistics pool.</summary>
        public static int LogisticsFreeSlots(int logisticsLimit, int activeLogistics, int pendingLogistics)
        {
            int rem = logisticsLimit - Math.Max(0, activeLogistics) - Math.Max(0, pendingLogistics);
            return rem > 0 ? rem : 0;
        }

        /// <summary><c>reserveAirframes + ownPlayers · extraReservesPerPlayer</c>.</summary>
        public static int Reserve(int reserveAirframes, int ownPlayers, int extraPerPlayer) => reserveAirframes + ownPlayers * extraPerPlayer;

        /// <summary>Vanilla spawns a type only while its stock is above the reserve.</summary>
        public static bool HasStock(int stock, int reserve) => stock > reserve;

        /// <summary>N-30: the roles that may fly the last airframe of the reserve: AWACS, stand-off jamming and laser missile defence.</summary>
        public static bool MayTakeLastReserve(MissionType role, bool laserBmd)
        {
            return laserBmd || role == MissionType.Awacs || role == MissionType.Soj;
        }

        /// <summary>
        /// N-29: a launched sortie stops being pending after <paramref name="timeout"/> s, or at once when its aircraft
        /// (<paramref name="bound"/>) is lost before the director took it over.
        /// </summary>
        public static bool PendingOver(double age, double timeout, bool bound, bool alive) => age > timeout || (bound && !alive);
    }

    /// <summary>
    /// ROADMAP phase 5 item 6 (SortieFactory): which open slot a sortie flies and with what. The highest-priority demand that some
    /// option fits wins; among the options, role fit over distance from the airbase to the target, a standard loadout slightly
    /// before a composed one. Transport / supply demands take helicopters only (fit = their cargo), every other demand planes only.
    /// </summary>
    public static class SortieChoice
    {
        public const float ComposedFactor = 0.98f;

        /// <summary>Phase 11: an option whose internal fuel cannot fly the mission out and back scores this much less.</summary>
        public const float ShortRangeFactor = 0.3f;

        /// <summary>
        /// Maximum RCS to qualify as a stealth aircraft (0.025 cleanly separates true stealth airframes:
        /// Vortex 0.001, Ifrit 0.0015, Alkyon 0.0025, Medusa 0.006, Darkreach 0.01, Chicane 0.02;
        /// from non-stealth airframes: Ibis 0.03, Revoker 0.08, Compass 0.12, Vagrant 0.12, Cricket 0.50, Brawler 0.60).
        /// </summary>
        public const float StealthRcsMax = 0.025f;

        /// <summary>Penalty per already-active AI aircraft of the same type so a single airframe does not monopolize all sorties.</summary>
        public const float FleetVarietyPenalty = 0.45f;

        /// <summary>Default score band (fraction of bestScore) eligible for weighted stochastic sortie diversity.</summary>
        public const float DefaultDiversityBand = 0.62f;

        /// <summary>Default share of the best type's quality a type needs to fly when money is no object (Revoker, Vortex and Ifrit are within it).</summary>
        public const float DefaultTopAirframeBand = 0.90f;

        public static bool IsStealthRcs(float rcs, float maxRcs = StealthRcsMax) => rcs > 0f && rcs < maxRcs;

        /// <summary>
        /// <paramref name="demands"/> in priority order (highest first). False when no option fits any demand (the caller lets the
        /// vanilla random sortie fly). When <paramref name="diversityRoll"/> is provided (in [0, 1)), Top-K options within
        /// <paramref name="diversityBand"/> of the best score are sampled instead of strict argmax.
        /// </summary>
        public static bool Choose(IReadOnlyList<SortieDemand> demands, IReadOnlyList<SortieOption> options, float distanceScale,
            out int demand, out int option, out float fit, RoleTuning? roles = null, FuelTuning? fuel = null,
            double? diversityRoll = null, float diversityBand = DefaultDiversityBand)
        {
            LoadoutTuning lt = LoadoutTuning.Default;
            lt.DiversityBand = diversityBand;
            return Choose(demands, options, distanceScale, out demand, out option, out fit, out _, roles, fuel, diversityRoll, lt);
        }

        public static bool Choose(IReadOnlyList<SortieDemand> demands, IReadOnlyList<SortieOption> options, float distanceScale,
            out int demand, out int option, out float fit, out int chosenRank, RoleTuning? roles = null, FuelTuning? fuel = null,
            double? diversityRoll = null, LoadoutTuning? loadoutTuning = null, float maxCombatHeloRange = 0f,
            float maxHeloInterceptRange = 15000f, EconomyContext? economy = null)
        {
            return Choose(demands, options, distanceScale, out demand, out option, out fit, out chosenRank, out _, out _,
                roles, fuel, diversityRoll, loadoutTuning, maxCombatHeloRange, maxHeloInterceptRange, economy);
        }

        public static bool Choose(IReadOnlyList<SortieDemand> demands, IReadOnlyList<SortieOption> options, float distanceScale,
            out int demand, out int option, out float fit, out int chosenRank, out bool blockedByFunds, out float cheapestUnfundedCost,
            RoleTuning? roles = null, FuelTuning? fuel = null, double? diversityRoll = null, LoadoutTuning? loadoutTuning = null,
            float maxCombatHeloRange = 0f, float maxHeloInterceptRange = 15000f, EconomyContext? economy = null)
        {
            return Choose(demands, options, distanceScale, out demand, out option, out fit, out chosenRank,
                out blockedByFunds, out cheapestUnfundedCost, out _, roles, fuel, diversityRoll, loadoutTuning,
                maxCombatHeloRange, maxHeloInterceptRange, economy);
        }

        public static bool Choose(IReadOnlyList<SortieDemand> demands, IReadOnlyList<SortieOption> options, float distanceScale,
            out int demand, out int option, out float fit, out int chosenRank, out bool blockedByFunds, out float cheapestUnfundedCost,
            out SortieEconomyAudit econAudit, RoleTuning? roles = null, FuelTuning? fuel = null, double? diversityRoll = null,
            LoadoutTuning? loadoutTuning = null, float maxCombatHeloRange = 0f, float maxHeloInterceptRange = 15000f,
            EconomyContext? economy = null, bool preferBetterAirframes = true, float closeCasRange = 0f)
        {
            demand = -1;
            option = -1;
            fit = 0f;
            chosenRank = 0;
            blockedByFunds = false;
            cheapestUnfundedCost = 0f;
            econAudit = default;
            EconomyContext eco = economy ?? EconomyContext.Disabled;
            LoadoutTuning lt = loadoutTuning ?? LoadoutTuning.Default;
            int n = options.Count;
            if (n == 0)
            {
                return false;
            }
            var scores = new float[n];
            var fits = new float[n];
            var rois = new float[n];
            var qualities = new float[n];
            var dists = new double[n];
            var minDistByType = new Dictionary<int, double>(16);
            ulong held = 0;
            for (int d = 0; d < demands.Count; d++)
            {
                SortieDemand sd = demands[d];
                if (sd.Count <= 0)
                {
                    continue;
                }
                bool any = false;
                bool anyUnfunded = false;
                float minUnfunded = float.MaxValue;
                var demandAudit = default(SortieEconomyAudit);
                minDistByType.Clear();
                var hasUndetectedByType = sd.Stratobomb ? new Dictionary<int, bool>(8) : null;
                var bestAirbaseByType = sd.HasAvoidOrigin ? new Dictionary<int, int>(8) : null;
                var bestAirbaseScoreByType = sd.HasAvoidOrigin ? new Dictionary<int, float>(8) : null;
                for (int o = 0; o < n; o++)
                {
                    SortieOption opt = options[o];
                    if (sd.Stratobomb && sd.HiddenRoutes != null)
                    {
                        if (!sd.HiddenRoutes.ContainsKey(o))
                        {
                            scores[o] = fits[o] = rois[o] = qualities[o] = 0f;
                            continue;
                        }
                        opt.AirbaseUndetected = true;
                    }
                    bool close = opt.AttackHelo && HeloCasPolicy.Judge(in sd, opt.AirbasePos, closeCasRange) == CloseCas.Close;
                    if ((opt.CloseCasOnly && !close) || (sd.HeloOnly && !(close && NeedsNoPurchase(in opt, in eco))))
                    {
                        scores[o] = fits[o] = rois[o] = qualities[o] = 0f;
                        continue;
                    }
                    float stealthMax = lt.StealthRcsMax > 0f ? lt.StealthRcsMax : StealthRcsMax;
                    SortieDemand seen = close ? HeloCasPolicy.AsSeenBy(in sd, opt.AirbasePos) : sd;
                    float score = ScoreOption(in opt, in seen, distanceScale, roles, fuel, lt.KinematicsPreference,
                        maxCombatHeloRange, maxHeloInterceptRange, in eco, preferBetterAirframes, stealthMax,
                        out float f, out AffordabilityBlockReason blockReason, out float roi, out float quality);
                    qualities[o] = score > 0f ? quality : 0f;
                    if (blockReason == AffordabilityBlockReason.PurchaseHeld)
                    {
                        held |= d < 64 ? 1UL << d : 0UL;
                    }
                    else if (blockReason != AffordabilityBlockReason.None)
                    {
                        anyUnfunded = true;
                        switch (blockReason)
                        {
                            case AffordabilityBlockReason.Cash: demandAudit.BlockedCash++; break;
                            case AffordabilityBlockReason.OperatingReserve: demandAudit.BlockedReserve++; break;
                            case AffordabilityBlockReason.PostureHullCap: demandAudit.BlockedHullCap++; break;
                            case AffordabilityBlockReason.Savings: demandAudit.BlockedSavings++; break;
                        }
                        float up = opt.Cost.UpfrontCost;
                        if (up < minUnfunded)
                        {
                            minUnfunded = up;
                        }
                    }
                    scores[o] = score;
                    fits[o] = f;
                    rois[o] = roi;
                    if (!(score > 0f))
                    {
                        continue;
                    }
                    demandAudit.AffordableOptions++;
                    double dist = XZ.Distance(opt.AirbasePos, sd.Target);
                    dists[o] = dist;
                    int type = opt.Type;
                    if (sd.Stratobomb)
                    {
                        bool undet = opt.AirbaseUndetected;
                        bool prevUndet = hasUndetectedByType.TryGetValue(type, out bool u) && u;
                        if (undet && !prevUndet)
                        {
                            hasUndetectedByType[type] = true;
                            minDistByType[type] = dist;
                        }
                        else if (undet == prevUndet && (!minDistByType.TryGetValue(type, out double bestDist) || dist < bestDist))
                        {
                            minDistByType[type] = dist;
                        }
                    }
                    else if (sd.HasAvoidOrigin)
                    {
                        if (!bestAirbaseScoreByType.TryGetValue(type, out float prevBest) || score > prevBest)
                        {
                            bestAirbaseScoreByType[type] = score;
                            bestAirbaseByType[type] = opt.Airbase;
                        }
                    }
                    else if (!minDistByType.TryGetValue(type, out double bestDist) || dist < bestDist)
                    {
                        minDistByType[type] = dist;
                    }
                    any = true;
                }
                if (any)
                {
                    if (sd.NeedBmdLaser)
                    {
                        KeepBmdLasers(options, scores);
                    }
                    KeepChosenStores(options, scores);
                    bool closeCas = KeepCloseHelos(options, scores, in sd, closeCasRange, in eco);
                    if (closeCas)
                    {
                        // The nearest airbase may be one the helicopter must not start from (under fire): measure from those left.
                        minDistByType.Clear();
                        for (int o = 0; o < n; o++)
                        {
                            if (scores[o] > 0f && (!minDistByType.TryGetValue(options[o].Type, out double nearest) || dists[o] < nearest))
                            {
                                minDistByType[options[o].Type] = dists[o];
                            }
                        }
                    }
                    // 0.22.4: for each aircraft type, keep only options from the nearest airbase to the target that can spawn it
                    // with a valid loadout, so Top-K diversity varies airframes/loadouts without spawning at a distant airbase.
                    // For stratobombing, keep only the nearest UNDETECTED airbase when one exists.
                    // For multi-axis AWACS hunts (HasAvoidOrigin), keep the best-scoring separated airbase per type.
                    for (int o = 0; o < n; o++)
                    {
                        if (!(scores[o] > 0f))
                        {
                            continue;
                        }
                        int type = options[o].Type;
                        if (sd.Stratobomb && sd.HiddenRoutes == null && hasUndetectedByType.TryGetValue(type, out bool wantUndet) && wantUndet && !options[o].AirbaseUndetected)
                        {
                            scores[o] = 0f;
                            continue;
                        }
                        if (sd.HasAvoidOrigin)
                        {
                            if (bestAirbaseByType.TryGetValue(type, out int bestAb) && options[o].Airbase != bestAb)
                            {
                                scores[o] = 0f;
                            }
                            continue;
                        }
                        if (dists[o] > minDistByType[type] + 100.0)
                        {
                            scores[o] = 0f;
                        }
                    }
                    bool topOnly = TopTypesOnly(in sd, in eco, lt.TopAirframeBand);
                    if (topOnly)
                    {
                        KeepTopTypes(options, scores, qualities, lt.TopAirframeBand);
                    }
                    int picked = LoadoutEvaluator.PickTopK(scores, lt.TopK, lt.DiversityBand, lt.DiversityExponent, diversityRoll, out chosenRank);
                    if (picked >= 0)
                    {
                        demand = d;
                        option = picked;
                        fit = fits[picked];
                        demandAudit.WinningRoiFactor = rois[picked];
                        demandAudit.RunnerUp = FindRunnerUp(options, scores, qualities, picked, topOnly, closeCas);
                        econAudit = demandAudit;
                        return true;
                    }
                }
                else if (anyUnfunded && !blockedByFunds)
                {
                    blockedByFunds = true;
                    cheapestUnfundedCost = minUnfunded < float.MaxValue ? minUnfunded : 0f;
                    econAudit = demandAudit;
                }
            }
            econAudit.HeldDemands = held;
            return false;
        }

        /// <summary>Where <see cref="StealthLoadoutPolicy"/> chose external stores (SX1), the other loadouts of that type and airbase step back.</summary>
        private static void KeepChosenStores(IReadOnlyList<SortieOption> options, float[] scores)
        {
            for (int o = 0; o < scores.Length; o++)
            {
                if (!(scores[o] > 0f) || !options[o].ExternalForRequest)
                {
                    continue;
                }
                for (int i = 0; i < scores.Length; i++)
                {
                    if (options[i].Type == options[o].Type && options[i].Airbase == options[o].Airbase && !options[i].ExternalForRequest)
                    {
                        scores[i] = 0f;
                    }
                }
            }
        }

        /// <summary>
        /// CH1: a light target near an airbase of an attack helicopter that can fly now is left to it (<see cref="HeloCasPolicy"/>). A helicopter
        /// that has to be bought first counts only when money is no object. True when the others were dropped.
        /// </summary>
        private static bool KeepCloseHelos(IReadOnlyList<SortieOption> options, float[] scores, in SortieDemand sd, float range, in EconomyContext eco)
        {
            bool found = false;
            var keep = new bool[scores.Length];
            for (int o = 0; o < scores.Length; o++)
            {
                SortieOption so = options[o];
                keep[o] = scores[o] > 0f && so.AttackHelo && NeedsNoPurchase(in so, in eco)
                    && HeloCasPolicy.Judge(in sd, so.AirbasePos, range) == CloseCas.Close;
                found |= keep[o];
            }
            for (int o = 0; found && o < scores.Length; o++)
            {
                if (!keep[o] && scores[o] > 0f)
                {
                    scores[o] = Dropped;
                }
            }
            return found;
        }

        private static bool NeedsNoPurchase(in SortieOption so, in EconomyContext eco)
            => so.Cost.HullPurchaseCost <= 0.001f || eco.Posture == BudgetPosture.Flush;

        /// <summary>
        /// Whether only the best types and their equals may fly <paramref name="sd"/> (UP1). Support roles, laser defence and stratobombing
        /// choose their few types by other rules.
        /// </summary>
        private static bool TopTypesOnly(in SortieDemand sd, in EconomyContext eco, float band)
        {
            if (!(band > 0f) || sd.Stratobomb || sd.LaserBmd || !EconomyEvaluator.PrefersTopAirframes(in eco))
            {
                return false;
            }
            return AirRoleWorth.IsAirRole(sd.Role) || sd.Role == MissionType.Strike || sd.Role == MissionType.Sead;
        }

        /// <summary>
        /// Drops the types whose best quality is below <paramref name="band"/> of the best type's. Only options that can fly now count, so an
        /// unavailable type never keeps the others down. Helicopters are left alone.
        /// </summary>
        private static void KeepTopTypes(IReadOnlyList<SortieOption> options, float[] scores, float[] qualities, float band)
        {
            float best = 0f;
            for (int o = 0; o < scores.Length; o++)
            {
                if (scores[o] > 0f && !IsHelo(options[o]))
                {
                    best = Math.Max(best, qualities[o]);
                }
            }
            var drop = new bool[scores.Length];
            for (int o = 0; o < scores.Length; o++)
            {
                drop[o] = scores[o] > 0f && !IsHelo(options[o]) && TypeQuality(options, scores, qualities, options[o].Type) < best * band;
            }
            for (int o = 0; o < scores.Length; o++)
            {
                if (drop[o])
                {
                    scores[o] = Dropped;
                }
            }
        }

        /// <summary>Score of an option <see cref="KeepTopTypes"/> or <see cref="KeepCloseHelos"/> took out: not positive, so it is never picked, but told apart from 0.</summary>
        private const float Dropped = -1f;

        private static bool IsHelo(in SortieOption so) => so.Helicopter || so.Kinematics.IsHelo;

        private static float TypeQuality(IReadOnlyList<SortieOption> options, float[] scores, float[] qualities, int type)
        {
            float best = 0f;
            for (int o = 0; o < scores.Length; o++)
            {
                if (scores[o] != 0f && options[o].Type == type)
                {
                    best = Math.Max(best, qualities[o]);
                }
            }
            return best;
        }

        private static SortieRunnerUp FindRunnerUp(IReadOnlyList<SortieOption> options, float[] scores, float[] qualities, int picked, bool topOnly, bool closeCas)
        {
            int type = options[picked].Type;
            var r = new SortieRunnerUp { Option = -1, TopOnly = topOnly, ChosenQuality = TypeQuality(options, scores, qualities, type) };
            for (int o = 0; o < scores.Length; o++)
            {
                if (scores[o] != 0f && options[o].Type != type && qualities[o] > r.Quality)
                {
                    r.Quality = qualities[o];
                    r.Option = o;
                }
            }
            if (r.Option < 0)
            {
                return r;
            }
            SortieOption other = options[r.Option];
            float score = 0f;
            for (int o = 0; o < scores.Length; o++)
            {
                if (options[o].Type == other.Type)
                {
                    score = Math.Max(score, scores[o]);
                }
            }
            r.Why = scores[r.Option] < 0f ? (closeCas ? PassedOver.CloseCas : PassedOver.Tier)
                : score > scores[picked] ? PassedOver.Roll
                : r.Quality < r.ChosenQuality ? PassedOver.Quality
                : other.ActiveSameType > options[picked].ActiveSameType ? PassedOver.Variety
                : PassedOver.Price;
            return r;
        }

        public const float BmdLaserPreference = 2f;

        /// <summary>Leaves only the options with a laser against Piledrivers, if one of them can fly.</summary>
        private static void KeepBmdLasers(IReadOnlyList<SortieOption> options, float[] scores)
        {
            bool found = false;
            for (int o = 0; o < scores.Length && !found; o++)
            {
                found = scores[o] > 0f && options[o].Cap.HasBmdLaser;
            }
            for (int o = 0; found && o < scores.Length; o++)
            {
                if (!options[o].Cap.HasBmdLaser)
                {
                    scores[o] = 0f;
                }
            }
        }

        private static AffordabilityBlockReason Affordability(in EconomyContext eco, in SortieOption so, in SortieDemand sd)
        {
            return sd.HoldPurchase && so.Cost.HullPurchaseCost > 0.001f
                ? AffordabilityBlockReason.PurchaseHeld
                : EconomyEvaluator.CheckAffordability(in eco, in so.Cost, sd.Role, sd.Priority, sd.LaserBmd, sd.NeedBmdLaser && so.Cap.HasBmdLaser);
        }

        private static float EconomyFactor(in EconomyContext eco, in SortieOption so, in SortieDemand sd)
        {
            float estimate = sd.EstimatedLossProb;
            float income = sd.TargetIncome;
            if (sd.Role == MissionType.Strike && sd.TargetProfile.RewardVolley)
            {
                if (sd.StandoffLossProb > 0f && StrikeVolley.OutrangesDefence(in so.Cap, in sd.TargetProfile, sd.ThreatRange))
                {
                    estimate = Math.Min(estimate, sd.StandoffLossProb);
                }
                int engaged = StrikeVolley.Engaged(in so.Cap, in sd.TargetProfile);
                if (engaged > 0 && sd.VolleyIncome != null && sd.VolleyIncome.Length > 0)
                {
                    income = Math.Max(income, sd.VolleyIncome[Math.Min(engaged, sd.VolleyIncome.Length) - 1]);
                }
            }
            float loss = eco.Losses != null ? eco.Losses.Blend(sd.Role, so.TypeName, estimate) : estimate;
            return EconomyEvaluator.CostEffectivenessFactor(in so.Cost, sd.TargetValue, loss, in eco, sd.Role, so.UsesDirectorOwnedHull)
                * EconomyEvaluator.ExpectedReturnFactor(in so.Cost, income, sd.Priority, loss, in eco, sd.Role);
        }

        /// <summary>
        /// Computes the transit-distance multiplier in (0, 1] for spawning <paramref name="so"/> at <paramref name="dist"/>
        /// metres from <paramref name="sd"/>'s target. Strictly monotonically decreasing with distance so the nearer airbase
        /// always wins for equal airframes. When <paramref name="preferBetterAirframes"/> is true, capable jets receive
        /// supersonic speed credit (up to 1.8x) and a role-aware floor so superior jets from rear main airbases beat weaker
        /// forward-strip airframes, while helicopters and slow attackers retain steep proximity penalties.
        /// </summary>
        public static float TransitDistanceFactor(double dist, float distanceScale, in SortieOption so, in SortieDemand sd,
            bool preferBetterAirframes = true)
        {
            double d = dist > 0.0 ? dist : 0.0;
            float baseScale = Math.Max(1f, distanceScale);
            if (so.Helicopter || so.Kinematics.IsHelo)
            {
                float heloScale = baseScale * 0.24f;
                float heloFactor = (float)(1.0 / (1.0 + d / heloScale));
                if (d > 15000.0)
                {
                    double over = (d - 15000.0) / 15000.0;
                    heloFactor /= (float)(1.0 + over * over);
                }
                return heloFactor;
            }
            if (so.Kinematics.IsSlowAttacker)
            {
                float slowScale = baseScale * 0.45f;
                return (float)(1.0 / (1.0 + d / slowScale));
            }
            if (!preferBetterAirframes)
            {
                if (sd.Stratobomb)
                {
                    return (float)(1.0 / (1.0 + d / Math.Max(1f, baseScale * 1.4f)));
                }
                float legacyScale = baseScale;
                if (so.Kinematics.Known && so.Kinematics.MaxSpeed > 0f)
                {
                    float speedScale = so.Kinematics.MaxSpeed / 360f;
                    if (speedScale < 0.45f) speedScale = 0.45f;
                    else if (speedScale > 1.20f) speedScale = 1.20f;
                    legacyScale *= speedScale;
                }
                return (float)(1.0 / (1.0 + d / legacyScale));
            }

            float jetSpeedScale = 1f;
            if (so.Kinematics.Known && so.Kinematics.MaxSpeed > 0f)
            {
                jetSpeedScale = so.Kinematics.MaxSpeed / 360f;
                if (jetSpeedScale < 0.45f) jetSpeedScale = 0.45f;
                else if (jetSpeedScale > 1.80f) jetSpeedScale = 1.80f;
            }
            float roleMult;
            float floor;
            if (sd.Stratobomb || sd.LaserBmd || sd.Role == MissionType.Awacs || sd.Role == MissionType.Soj)
            {
                roleMult = 3.0f;
                floor = 0.85f;
            }
            else if (sd.Role == MissionType.Intercept)
            {
                roleMult = 1.35f;
                floor = 0.50f;
            }
            else
            {
                roleMult = 2.50f;
                floor = 0.65f;
            }
            float effScale = baseScale * jetSpeedScale * roleMult;
            float raw = (float)(1.0 / (1.0 + d / effScale));
            return floor + (1f - floor) * raw;
        }

        private static float ScoreOption(in SortieOption so, in SortieDemand sd, float distanceScale, RoleTuning? roles, FuelTuning? fuel,
            bool kinematicsPreference, float maxCombatHeloRange, float maxHeloInterceptRange, in EconomyContext eco,
            bool preferBetterAirframes, float stealthRcsMax, out float f, out AffordabilityBlockReason blockReason, out float roiFactor,
            out float quality)
        {
            f = 0f;
            quality = 0f;
            blockReason = AffordabilityBlockReason.None;
            roiFactor = 1f;
            if (sd.LaserOnly && !so.Cap.HasBmdLaser)
            {
                return 0f;
            }
            if (so.LastReserve && !SortieGates.MayTakeLastReserve(sd.Role, sd.LaserBmd))
            {
                return 0f;
            }
            if (RaidLoadout.IsRaid(so.Archetype) ? so.Archetype != RaidLoadout.For(sd.Raid) || sd.Raid == RaidKind.None : sd.Raid != RaidKind.None)
            {
                return 0f;
            }
            float raidFactor = 1f;
            if (sd.Raid != RaidKind.None)
            {
                bool bought = so.Cost.HullPurchaseCost > 0.001f;
                raidFactor = RaidLoadout.AircraftFactor(so.Hull, bought ? sd.RaidMaxHullBought : sd.RaidMaxHull, in so.Kinematics);
                if (raidFactor <= 0f)
                {
                    return 0f;
                }
            }
            bool composedRoleMatch = !so.Composed || so.ComposedFor == sd.Role
                || (sd.LaserBmd && so.ComposedFor == MissionType.Awacs);
            if (!composedRoleMatch || (so.ExternalForRequest && so.RequestId != sd.RequestId)
                || (so.Nuclear && (!sd.AllowNuclear || (so.CleanRcs > 0f && !IsStealthRcs(so.CleanRcs, stealthRcsMax)))))
            {
                return 0f;
            }
            if (sd.Stratobomb)
            {
                float maxRcs = sd.StratobombMaxRcs > 0f ? sd.StratobombMaxRcs : Brain.StratobombLogic.DefaultMaxCleanRcs;
                if (!Brain.StratobombLogic.IsEligibleAirframe(so.CleanRcs, so.Cap.LoadoutRcs, so.Kinematics.MaxSpeed, so.FlameoutAlt, maxRcs)
                    || !so.Cap.HasInternalOnlyBombs)
                {
                    return 0f;
                }
                f = StratobombFit(in so.Cap, sd.Kind, in sd.TargetProfile, so.Nuclear);
                if (f <= 0f)
                {
                    return 0f;
                }
                if (eco.Enabled)
                {
                    blockReason = Affordability(in eco, in so, in sd);
                    if (blockReason != AffordabilityBlockReason.None)
                    {
                        return 0f;
                    }
                }
                double sdist = XZ.Distance(so.AirbasePos, sd.Target);
                float sscore = f * TransitDistanceFactor(sdist, distanceScale, in so, in sd, preferBetterAirframes) * (so.Composed ? ComposedFactor : 1f);
                if (!so.AirbaseUndetected)
                {
                    sscore *= 0.15f;
                }
                quality = sscore;
                if (so.ActiveSameType > 0)
                {
                    sscore /= 1f + FleetVarietyPenalty * so.ActiveSameType;
                }
                if (eco.Enabled)
                {
                    roiFactor = EconomyFactor(in eco, in so, in sd);
                    sscore *= roiFactor;
                }
                return sscore;
            }
            if (sd.LaserBmd)
            {
                if (!so.Cap.HasBmdLaser)
                {
                    return 0f;
                }
                f = so.Cap.Radome
                    ? so.Cap.Fit(MissionType.Awacs, 0f, StrikeKind.General, in sd.TargetProfile, in so.Kinematics, kinematicsPreference)
                    : 1.5f;
                if (f <= 0f)
                {
                    return 0f;
                }
                // Reward higher laser power and extra capacitor backing for sustained Piledriver lasing.
                f *= 1f + Math.Min(0.5f, so.Cap.LaserPowerKw / 2200f);
            }
            else
            {
                if ((sd.RequireLongAa && so.Cap.LongAaStores <= 0) || so.Cap.AaRange < sd.MinAaRange)
                {
                    return 0f;
                }
                f = so.Cap.Fit(sd.Role, sd.ThreatRange, sd.Kind, in sd.TargetProfile, in so.Kinematics, kinematicsPreference);
                if (f <= 0f)
                {
                    return 0f;
                }
                if (sd.Role == MissionType.Strike && sd.TargetProfile.RewardVolley && so.Cap.OverHorizonStores > 0
                    && so.Cap.SubmunitionAgStores == 0 && so.ActiveSameType >= StrikeVolley.FavouredPerType)
                {
                    f /= StrikeVolley.Factor(StrikeVolley.ExpectedKills(in so.Cap, in sd.TargetProfile));
                }
                if (sd.Role == MissionType.Cap && sd.MinAaRange > 0f)
                {
                    f *= 1f + 0.12f * Math.Min(so.Cap.MedAaStores + so.Cap.LongAaStores, 8); // patrol against missiles: one shot each
                }
                if (sd.RequireLongAa)
                {
                    f *= 1f + 0.12f * Math.Min(so.Cap.LongAaStores, 6);
                }
            }
            double dist = XZ.Distance(so.AirbasePos, sd.Target);
            // Dedicated support/EW/AWACS/strategic bomber airframes (Medusa, Mercator, Darkreach) never spawn for fighter roles,
            // except when explicitly demanded for high-priority Piledriver Laser BMD (e.g. Mercator AWACS/Laser).
            if (!sd.LaserBmd && so.Kinematics.IsSupportAirframe
                && (sd.Role == MissionType.Cap || sd.Role == MissionType.Escort || sd.Role == MissionType.Intercept))
            {
                return 0f;
            }
            // MS1: an expensive AWACS / jammer airframe with two missiles is no striker, whatever the budget.
            if (sd.Role == MissionType.Strike && so.HasRoles && AirframeRoles.NeverStrikes(in so.Roles, in so.Kinematics))
            {
                return 0f;
            }
            // 0.22.9: combat helicopters (e.g. SAH-46 Chicane) never fly CAP, Escort, or Intercept —
            // only close-in CAS/Strike (<= maxCombatHeloRange); close air threats are handled by self-defence.
            if (!so.Helicopter && so.Kinematics.IsHelo)
            {
                if (sd.Role == MissionType.Cap || sd.Role == MissionType.Escort || sd.Role == MissionType.Intercept)
                {
                    return 0f;
                }
                if (maxCombatHeloRange > 0f && dist > maxCombatHeloRange)
                {
                    return 0f;
                }
            }
            if (eco.Enabled)
            {
                blockReason = Affordability(in eco, in so, in sd);
                if (blockReason != AffordabilityBlockReason.None)
                {
                    return 0f;
                }
            }
            float score = f * TransitDistanceFactor(dist, distanceScale, in so, in sd, preferBetterAirframes) * (so.Composed ? ComposedFactor : 1f);
            if (sd.HasAvoidOrigin)
            {
                score *= AwacsCounterPolicy.AxisSeparationFactor(sd.Target, sd.AvoidOriginPos, so.AirbasePos);
            }
            RoleTuning? effectiveRoles = roles;
            if (eco.Enabled && eco.Posture == BudgetPosture.Flush && roles.HasValue && roles.Value.CostWeight > 0f)
            {
                // Avoid double-penalizing expensive heavy airframes (Darkreach, Alkyon) via RelativeCost when Flush.
                RoleTuning flushRoles = roles.Value;
                flushRoles.CostWeight = 0f;
                effectiveRoles = flushRoles;
            }
            float byType = Factor(in so, in sd, dist, effectiveRoles, fuel, stealthRcsMax);
            // Score without variety, recent weapons and price: how good the type is for this demand.
            quality = byType;
            if (so.ActiveSameType > 0 && !so.Helicopter)
            {
                quality *= 1f + FleetVarietyPenalty * so.ActiveSameType;
            }
            if (effectiveRoles.HasValue && so.HasRoles && !so.Helicopter)
            {
                quality *= AirframeRoles.CostDivisor(so.Roles.RelativeCost, effectiveRoles.Value.CostWeight);
            }
            quality *= score;
            score *= byType;
            if (!sd.LaserBmd && !sd.RequireLongAa)
            {
                float worth = AirRoleWorth.Factor(sd.Role, in so.Cap, in so.Kinematics, so.WorthCost);
                score *= worth;
                quality *= worth;
            }
            score *= raidFactor;
            quality *= raidFactor;
            if (sd.PreferBmdLaser && so.Cap.HasBmdLaser)
            {
                score *= BmdLaserPreference;
                quality *= BmdLaserPreference;
            }
            if (sd.Role == MissionType.Sead && eco.Enabled && eco.Losses != null)
            {
                // Part of the quality too: KeepTopTypes compares only that, and with money to spare it decides alone (BL3).
                float exchange = eco.Losses.ExchangeFactor(sd.Role, so.TypeName);
                score *= exchange;
                quality *= exchange;
            }
            if (sd.Role == MissionType.Strike && sd.Contested && so.Kinematics.IsSlowAttacker && !so.Kinematics.IsHelo && !so.Kinematics.IsStealthBelow(stealthRcsMax))
            {
                quality *= 0.55f;
                score *= 0.55f; // slow non-stealth turboprops (e.g. CI-22 Cricket) yield contested strikes to jets when available
            }
            if (so.RecentFactor > 0f && so.RecentFactor < 1f)
            {
                score *= so.RecentFactor;
            }
            if (eco.Enabled)
            {
                roiFactor = EconomyFactor(in eco, in so, in sd);
                score *= roiFactor;
            }
            return score;
        }

        private static float StratobombFit(in Capability cap, StrikeKind kind, in TargetProfile target, bool nuclear)
        {
            if (!cap.HasInternalOnlyBombs)
            {
                return 0f;
            }
            bool largeCluster = target.ClusterSize >= 3;
            bool heavyTarget = kind == StrikeKind.Fortified || kind == StrikeKind.AntiShip || target.TargetHardened;
            float s = 2.0f + Math.Min(cap.InternalBombStores, 12) * 0.25f;
            if (nuclear)
            {
                s += (largeCluster || heavyTarget) ? 3.5f : 1.5f;
            }
            if (heavyTarget && cap.HeavyGravityBombStores > 0)
            {
                s += 2.2f;
            }
            if (largeCluster && cap.InternalBombStores >= 4)
            {
                s += 1.6f;
            }
            return s;
        }

        /// <summary>
        /// Phase 11: the type's suitability for the demand's mission (role weights against the other types, cost) times the range
        /// penalty when its internal fuel cannot fly the mission out and back. 1 for helicopters and unknown types.
        /// </summary>
        public static float Factor(in SortieOption so, in SortieDemand sd, double dist, RoleTuning? roles, FuelTuning? fuel,
            float stealthRcsMax = StealthRcsMax)
        {
            if (so.Helicopter)
            {
                return 1f;
            }
            float k = 1f;
            if (roles.HasValue && so.HasRoles)
            {
                RoleTuning t = roles.Value;
                bool standoffLoadout = so.Cap.StandoffAgStores > 0 && (sd.ThreatRange <= 0f || so.Cap.AgRange >= sd.ThreatRange * 1.1f);
                k *= AirframeRoles.Suitability(in so.Roles, sd.Role, sd.Contested, in t, sd.Kind, standoffLoadout, so.Cap.VolleyStores > 0);
            }
            if (IsStealthRcs(so.CleanRcs, stealthRcsMax) && !so.Kinematics.IsHelo)
            {
                float totalRcs = so.CleanRcs + so.Cap.LoadoutRcs;
                float blowup = LoadoutEvaluator.RcsBlowupFactor(so.CleanRcs, so.Cap.LoadoutRcs);
                if (so.ExternalForRequest)
                {
                    // The policy weighed the larger cross-section already: as good as the clean loadout it replaces.
                    k *= sd.Contested ? 1.20f : 1f;
                }
                else if (IsStealthRcs(totalRcs, stealthRcsMax) && blowup <= 1.15f)
                {
                    if (sd.Contested)
                    {
                        // Clean internal-bay stealth loadouts shine in radar-contested airspace (synergizes with Stealth RiskMap).
                        k *= totalRcs <= 0.01f ? 1.28f : 1.20f;
                    }
                }
                else if ((!IsStealthRcs(totalRcs, stealthRcsMax) || blowup >= 1.45f) && sd.Role != MissionType.Soj && sd.Role != MissionType.Awacs)
                {
                    // Penalize external-pylon loadouts that blow up a stealth airframe's RCS (e.g. dirty standard presets on Alkyon)
                    // so clean internal-bay composed loadouts reliably win.
                    bool seadJammerOnly = sd.Role == MissionType.Sead && so.Cap.Jammer && so.Cap.ExternalMountCount <= 1;
                    if (!seadJammerOnly)
                    {
                        // Stealth fighters forced onto external wing pylons for SEAD (e.g. Vortex ARADs) yield to dedicated SEAD / non-stealth jets.
                        if (sd.Role == MissionType.Sead && !so.Kinematics.IsSupportAirframe)
                        {
                            k *= sd.Contested ? 0.40f : 0.65f;
                        }
                        else
                        {
                            k *= sd.Contested ? 0.65f : 0.80f;
                        }
                    }
                }
            }
            if (fuel.HasValue && so.Fuel.Known && !so.Kinematics.IsHelo)
            {
                FuelTuning t = fuel.Value;
                if (FuelPlan.NeedKg(in so.Fuel, sd.Role, dist, in t) > so.Fuel.Capacity)
                {
                    k *= ShortRangeFactor;
                }
            }
            if (so.ActiveSameType > 0)
            {
                k /= 1f + FleetVarietyPenalty * so.ActiveSameType;
            }
            return k;
        }

        public static float MountScore(in Capability mount, MissionType role) => MountScore(in mount, role, StrikeKind.General, default);

        public static float MountScore(in Capability mount, MissionType role, StrikeKind kind) => MountScore(in mount, role, kind, default);

        /// <summary>
        /// Score of one hardpoint option for a composed loadout (0 = leave the set empty): the role's own store first, then
        /// self-defence A-A, guns, point-defense laser, and (SEAD/AWACS) jammers. Uses <paramref name="current"/> to apply
        /// diminishing returns so composed loadouts carry realistic mixed munitions instead of cloning one weapon on every pylon.
        /// </summary>
        public static float MountScore(in Capability mount, MissionType role, StrikeKind kind, in Capability current)
        {
            switch (role)
            {
                case MissionType.Strike:
                    if (mount.AgStores > 0)
                    {
                        float s = 10f + Math.Min(mount.AgRange, 60000f) / 6000f + Math.Min(mount.AgStores, 8);
                        switch (kind)
                        {
                            case StrikeKind.AntiShip:
                                if (mount.OverHorizonStores > 0) s += 12f;
                                else if (mount.GlideBombStores > 0 || mount.HeavyAgStores > 0) s += 5f;
                                else s *= 0.5f;
                                break;
                            case StrikeKind.Fortified:
                                if (mount.HeavyAgStores > 0 || mount.OverHorizonStores > 0) s += 8f;
                                else if (mount.GlideBombStores > 0) s += 3f;
                                break;
                            case StrikeKind.AntiArmor:
                                if (mount.AntiArmorAgStores > 0 || mount.GlideBombStores > 0) s += 7f;
                                else if (mount.OverHorizonStores > 0) s *= 0.5f;
                                break;
                            case StrikeKind.Standoff:
                                if (mount.StandoffAgStores > 0) s += 10f;
                                break;
                        }
                        if (mount.OverHorizonStores > 0 && current.OverHorizonStores >= 4)
                        {
                            s *= 0.65f; // mix cruise missiles with glide bombs / tactical ordnance on remaining pylons
                        }
                        return s;
                    }
                    break;
                case MissionType.Sead:
                    // Always mount at least one offensive jamming pod on jammer-capable SEAD aircraft (e.g. EW-25 Medusa)
                    // before filling remaining pylons with ARADs, 1 self-defence A-A pylon, and DEAD follow-up AGMs.
                    if (mount.Jammer && !current.Jammer)
                    {
                        return 28f;
                    }
                    if (mount.ArmStores > 0)
                    {
                        return 14f + Math.Min(mount.ArmRange, 100000f) / 10000f + Math.Min(mount.ArmStores, 4) * 1.2f;
                    }
                    if (mount.Jammer)
                    {
                        return 10f;
                    }
                    if (current.AaStores == 0)
                    {
                        if (mount.IrAaStores > 0)
                        {
                            return 8.5f + Math.Min(mount.IrAaRange, 20000f) / 20000f;
                        }
                        if (mount.MedAaStores > 0)
                        {
                            return 7.8f + Math.Min(mount.MedAaRange, 55000f) / 100000f;
                        }
                    }
                    if (mount.PoweredCasAgStores > mount.LaserAgStores)
                    {
                        return 7.2f + Math.Min(mount.AgRange, 20000f) / 20000f;
                    }
                    if (mount.GlideBombStores > 0)
                    {
                        return 6.0f + Math.Min(mount.AgRange, 35000f) / 35000f;
                    }
                    break;
                case MissionType.Soj:
                    if (mount.Jammer)
                    {
                        return 10f + mount.JamRange / 10000f;
                    }
                    break;
                case MissionType.Awacs:
                    if (mount.Radome)
                    {
                        return 20f;
                    }
                    if (mount.Jammer)
                    {
                        return 5f;
                    }
                    break;
                case MissionType.Intercept:
                    // Mixed BVR + agile medium/WVR loadout: take long-range ramjets (Scimitar) first, then mix in Scythe + IR.
                    if (mount.LongAaStores > 0)
                    {
                        float s = 17f + Math.Min(mount.LongAaRange, 100000f) / 20000f + Math.Min(mount.LongAaStores, 6) * 0.4f;
                        if (current.LongAaStores >= 4)
                        {
                            s *= 0.55f;
                        }
                        return s;
                    }
                    if (mount.MedAaStores > 0)
                    {
                        float s = 15f + Math.Min(mount.MedAaRange, 55000f) / 10000f + Math.Min(mount.MedAaStores, 6) * 0.5f;
                        if (current.LongAaStores >= 4 && current.MedAaStores == 0)
                        {
                            s += 4f;
                        }
                        return s;
                    }
                    if (mount.IrAaStores > 0)
                    {
                        float s = 12f + Math.Min(mount.IrAaRange, 20000f) / 5000f + Math.Min(mount.IrAaStores, 4) * 0.4f;
                        if (current.MedAaStores + current.LongAaStores >= 6 && current.IrAaStores == 0)
                        {
                            s += 4f;
                        }
                        return s;
                    }
                    break;
                default:
                    // Frontline Cap / Escort: prefer agile medium-range ARH (Scythe) + IR mix over heavy long-range ramjets (Scimitar).
                    if (mount.MedAaStores > 0)
                    {
                        float s = 16f + Math.Min(mount.MedAaRange, 55000f) / 10000f + Math.Min(mount.MedAaStores, 6) * 0.5f;
                        if (current.MedAaStores >= 6 && current.IrAaStores == 0)
                        {
                            s *= 0.72f;
                        }
                        return s;
                    }
                    if (mount.IrAaStores > 0)
                    {
                        float s = 13f + Math.Min(mount.IrAaRange, 20000f) / 5000f + Math.Min(mount.IrAaStores, 4) * 0.4f;
                        if (current.MedAaStores >= 4 && current.IrAaStores == 0)
                        {
                            s += 4f;
                        }
                        return s;
                    }
                    if (mount.LongAaStores > 0)
                    {
                        return 11f + Math.Min(mount.LongAaRange, 100000f) / 25000f;
                    }
                    break;
            }
            // Point-defense energy weapons (e.g. EW-25 Medusa 120 kW Laser): always mount on its dedicated hardpoint.
            if (mount.PointDefense)
            {
                return 4f;
            }
            // Internal / dedicated gun mounts (e.g. FS-12 Revoker / FS-20 Vortex 20 mm cannon): never leave empty (zero penalty).
            if (mount.GunRange > 0f && role != MissionType.Awacs)
            {
                return 2.5f;
            }
            // Self-defence pylons on Strike / Sead / Soj / Awacs: light IR or agile medium ARH (Scythe) only — never heavy Scimitar.
            if (mount.IrAaStores > 0)
            {
                return 1.5f + Math.Min(mount.IrAaRange, 20000f) / 20000f;
            }
            if (mount.MedAaStores > 0)
            {
                return 1.2f + Math.Min(mount.MedAaRange, 55000f) / 100000f;
            }
            return 0f;
        }
    }
}

using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Collections;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// Server-authoritative AI Director Economy manager (one wallet + owned hangar per <see cref="FactionHQ"/>).
    /// Handles virtual-player <c>FactionHQ.DistributeFunds</c> shares, <c>(1 - playerTaxRate)</c> AI kill rewards,
    /// hybrid airframe ownership (free faction surplus above reserves + purchasable <c>OwnedAirframes</c> hangar),
    /// munitions charging/refunds, budget posture hysteresis, and savings goals.
    /// </summary>
    internal static class DirectorEconomy
    {
        internal enum EconomyEventKind : byte
        {
            Posture,
            HullBuy,
            Sortie,
            Block,
            Distribute,
            Refund,
            Kill,
        }

        internal struct EconomyEvent
        {
            public float Time;
            public EconomyEventKind Kind;
            public string Badge;
            public string Summary;
            public float Delta;
            public float BalanceAfter;
            public KillSalvoEntry KillSalvo;
        }

        internal struct AirframeEconRow
        {
            public string Name;
            public int FreeSorties;
            public int ReuseSorties;
            public int BoughtSorties;
            public float SpentHulls;
            public float SpentWeapons;
            public float Refunds;
            public float LostHullValue;
            public float KillRevenue;
            public int KillsTotal;
            public float AvgDurationSec;
            public int OwnedReady;
            public int OwnedAirborne;
            public int LostOwned;
        }

        internal struct SortieEconSnapshot
        {
            public uint UnitId;
            public string UnitName;
            /// <summary>The role flown last; the role it was launched for while it has flown none.</summary>
            public MissionType Role;
            public MissionType SpawnRole;
            /// <summary>Launched by the director and never given a task.</summary>
            public bool NeverAssigned;
            public bool IsPlayer => Source == SortieHullSource.Player;
            public int RequestId;
            public SortieHullSource Source;
            public bool UsesDirectorOwnedHull;
            public bool IsSupport;
            public SortieEconOutcome Outcome;
            public bool LostOwnedHull;
            public double SpawnTime;
            public float DurationSec;
            public float HullCost;
            public float HullReplacementValue;
            public float WeaponsCost;
            public float WeaponsRefund;
            public float NetWeaponsCost;
            /// <summary>Hull value written off (lost sorties only, free hulls included).</summary>
            public float HullLoss;
            /// <summary>Net weapons + <see cref="HullLoss"/>.</summary>
            public float OperatingCost;
            public float KillRevenue;
            public float OtherRevenue;
            public float TotalRevenue;
            public float DestroyedValue;
            public float NetProfit;
            public float RevPerMin;
            public float Roi;
            public bool IsWarmup;
            public int KillsAir;
            public int KillsGround;
            public int KillsShip;
            public int KillsMissile;
            public int TotalKills => KillsAir + KillsGround + KillsShip + KillsMissile;
        }

        /// <summary>Per-role accounts. Money covers completed sorties only; active ones are open and just counted.</summary>
        internal struct RoleEconRow
        {
            public MissionType Role;
            public bool NeverAssigned;
            /// <summary>All sorties of the faction's players: for comparison, not part of the director's accounts.</summary>
            public bool IsPlayer;
            public bool IsSupport;
            public int ActiveCount;
            public int CompletedCount;
            public int LostCount;
            public float AvgDurationSec;
            /// <summary>Hulls bought for these sorties (active ones included): an investment, not part of <see cref="NetProfit"/>.</summary>
            public float HullInvestment;
            public float HullLoss;
            public float OperatingCost;
            public float TotalRevenue;
            public float NetProfit;
            public float Roi;
            public float CostPerMin;
            public int TotalKills;
        }

        internal sealed class SortieEconRecord
        {
            public uint UnitId;
            public string UnitName;
            public MissionType SpawnRole;
            public MissionType FlownRole;
            public bool IsTransport;
            public int RequestId;
            public SortieHullSource Source;
            public bool UsesDirectorOwnedHull;
            public SortieEconOutcome Outcome;
            public bool LostOwnedHull;
            public double SpawnTime;
            public double EndTime = double.NaN;
            public MissionType Role => FlownRole != MissionType.None ? FlownRole : SpawnRole;
            public bool NeverAssigned => FlownRole == MissionType.None && !IsTransport && Source != SortieHullSource.Mission
                && Source != SortieHullSource.Player;
            public bool IsSupport => IsTransport || SortieEconMetrics.IsSupportRole(Role);
            public float HullCost;
            public float HullReplacementValue;
            public float WeaponsCost;
            public float WeaponsRefund;
            public float KillRevenue;
            public float DestroyedValue;
            public int KillsAir;
            public int KillsGround;
            public int KillsShip;
            public int KillsMissile;

            public void AddKill(KillCategory category, float reward, float destroyedValue)
            {
                KillRevenue += reward;
                DestroyedValue += destroyedValue;
                switch (category)
                {
                    case KillCategory.Air: KillsAir++; break;
                    case KillCategory.Ground: KillsGround++; break;
                    case KillCategory.Ship: KillsShip++; break;
                    case KillCategory.Missile: KillsMissile++; break;
                }
            }
        }

        internal struct LastDecisionSnapshot
        {
            public bool Valid;
            public float Time;
            public int RequestId;
            public MissionType Role;
            public float TargetValue;
            public float EstimatedLossProb;
            public bool Blocked;
            public string UnitName;
            public string SourceTag;
            public float HullCost;
            public float WeaponCost;
            public float CheapestBlockedCost;
            public SortieEconomyAudit Audit;
        }

        internal struct CashflowSample
        {
            public double Time;
            public float Delta;
        }

        internal sealed class AirframeEconStats
        {
            public int FreeSorties;
            public int ReuseSorties;
            public int BoughtSorties;
            public float SpentHulls;
            public float SpentWeapons;
            public float Refunds;
            public float LostHullValue;
            public float KillRevenue;
            public int KillsTotal;
            public float TotalDurationSec;
            public int CompletedSorties;
            public int LostOwned;
        }

        internal sealed class FactionWallet
        {
            public bool Initialized;
            public float StartingBalance;
            /// <summary>Treasury and AI slots (combat + logistics) when the wallet was made: they limit <see cref="StartingBalance"/>.</summary>
            public float StartingFunds;
            public float StartingSlots;
            public float Balance;
            /// <summary>Combat slots (at least 1): what the wallet pays for. Logistics slots bring income but their transports are free.</summary>
            public float LastAiSlots = 1f;
            public float LastCombatSlots;
            public int LastLogisticsSlots;
            public float LastTotalSlots;
            public BudgetPosture Posture = BudgetPosture.Balanced;
            public AirframeInventory LastInventory;
            public MissionEconomyProfile LastMission = MissionEconomyProfile.Neutral;
            public float LastHullScarcity;
            public float LastEffectiveRatio;
            public float LastEscalationShare;
            public float LastPhaseScale = 1f;
            /// <summary>The <c>eco_type</c> records of this match are written.</summary>
            public bool TypesTraced;
            public double LastRefreshAt = double.NegativeInfinity;
            public float SavingsTarget;
            public double SavingsExpiresAt;
            public float AvgSortieCost = EconomyEvaluator.DefaultReferenceSortieCost;

            public float TotalIncomeDistribute;
            public float TotalIncomeKills;
            public float IncomeKillsAir;
            public float IncomeKillsGround;
            public float IncomeKillsShip;
            public float IncomeKillsMissile;
            public float IncomeKillsFromSorties;
            public float IncomeKillsFromSurface;
            public int CountKillsAir;
            public int CountKillsGround;
            public int CountKillsShip;
            public int CountKillsMissile;
            public float TotalIncomeRefunds;
            public float TotalSpentHulls;
            public float TotalSpentWeapons;
            public int PurchasedHullsCount;
            public int LostOwnedHullsCount;
            public int UnfundedBlocks;
            public int FreeSurplusSorties;
            public int OwnedReuseSorties;
            public int DistributeTicks;
            public float LastDistributeShare;
            public int LastDistributeHumans;
            public float LastDistributeHumanPerPlayer;
            public int KillRewardCount;
            public int RefundCount;
            public int PostureTransitions;
            public LastDecisionSnapshot LastDecision;

            /// <summary>Airframes purchased by the Director and currently available in its hangar (not airborne).</summary>
            public readonly Dictionary<AircraftDefinition, int> OwnedAvailable = new Dictionary<AircraftDefinition, int>();
            /// <summary>Currently airborne AI aircraft IDs that belong to the Director's owned fleet.</summary>
            public readonly HashSet<uint> ActiveOwnedIds = new HashSet<uint>();
            /// <summary>Currently airborne AI aircraft IDs whose launch was debited by DirectorEconomy (eligible for RTB weapon refund).</summary>
            public readonly HashSet<uint> ChargedSortieIds = new HashSet<uint>();
            /// <summary>Snapshot of owned counts by type name for UI display.</summary>
            public readonly Dictionary<string, int> ActiveOwnedByName = new Dictionary<string, int>();
            /// <summary>Per-airframe cumulative economic telemetry for the Economy debug tab.</summary>
            public readonly Dictionary<string, AirframeEconStats> ByAirframe = new Dictionary<string, AirframeEconStats>();
            /// <summary>Tracked active and recent completed AI sorties keyed by aircraft PersistentID.</summary>
            public readonly Dictionary<uint, SortieEconRecord> SortiesById = new Dictionary<uint, SortieEconRecord>();
            /// <summary>Ordered list of tracked sorties (oldest at 0, newest at Count - 1; capped at MaxTrackedSorties).</summary>
            public readonly List<SortieEconRecord> SortieHistory = new List<SortieEconRecord>(64);
            /// <summary>Losses of this match per role and type, for the buying decisions.</summary>
            public readonly LossStats Losses = new LossStats();
            /// <summary>When the last AWACS / SOJ aircraft was lost.</summary>
            public double SojLostAt = double.NegativeInfinity;
            /// <summary>Recent economic ledger events (newest at Count - 1).</summary>
            public readonly RingBuffer<EconomyEvent> Events = new RingBuffer<EconomyEvent>(128);
            /// <summary>Rolling cashflow samples for 5-minute net $/min calculation.</summary>
            public readonly RingBuffer<CashflowSample> Cashflow = new RingBuffer<CashflowSample>(128);
        }

        internal struct WalletSnapshot
        {
            public bool Enabled;
            public float StartingBalance;
            public float Balance;
            public float AiSlots;
            public float CombatAiSlots;
            public int LogisticsAiSlots;
            public float TotalAiSlots;
            public float OperatingReserve;
            public float AvgSortieCost;
            public float FactionFunds;
            public float RegularIncome;
            public float HumanCount;
            public BudgetPosture Posture;
            public AirframeInventory Inventory;
            public MissionEconomyProfile Mission;
            public float HullScarcity;
            public float EffectivePostureRatio;
            /// <summary>Multiplier of the posture thresholds at this point of the match.</summary>
            public float PhaseScale;
            public float StrategicAlrMult;
            public float PoolDefenceShift;
            public float SavingsTarget;
            public float SavingsExpiresIn;
            public float TotalIncomeDistribute;
            public float TotalIncomeKills;
            public float IncomeKillsAir;
            public float IncomeKillsGround;
            public float IncomeKillsShip;
            public float IncomeKillsMissile;
            public float IncomeKillsFromSorties;
            public float IncomeKillsFromSurface;
            public int CountKillsAir;
            public int CountKillsGround;
            public int CountKillsShip;
            public int CountKillsMissile;
            public float TotalIncomeRefunds;
            public float TotalSpentHulls;
            public float TotalSpentWeapons;
            public int OwnedAvailableTotal;
            public int OwnedAirborneTotal;
            public int PurchasedHullsCount;
            public int LostOwnedHullsCount;
            public int UnfundedBlocks;
            public int FreeSurplusSorties;
            public int OwnedReuseSorties;
            public int DistributeTicks;
            public float LastDistributeShare;
            public int LastDistributeHumans;
            public float LastDistributeHumanPerPlayer;
            public int KillRewardCount;
            public int RefundCount;
            public int PostureTransitions;
            public float RollingNetPerMin;
            public LastDecisionSnapshot LastDecision;
        }

        private const int MaxTrackedSorties = 128;

        private struct KillHqAggregate
        {
            public float Share;
            public float Reward;
            public float TopDealerShare;
            public string TopDealerLabel;
        }

        private static readonly Dictionary<FactionHQ, FactionWallet> Wallets = new Dictionary<FactionHQ, FactionWallet>();
        private static readonly Dictionary<AircraftDefinition, HardpointSet[]> HardpointCache = new Dictionary<AircraftDefinition, HardpointSet[]>();
        private static readonly Dictionary<FactionHQ, KillHqAggregate> LastKillCreditByHq = new Dictionary<FactionHQ, KillHqAggregate>();
        private static readonly List<FactionHQ> KillCreditScratch = new List<FactionHQ>(4);

        /// <summary>
        /// Scoped guard set around <c>Airbase.TrySpawnAircraft</c> and <c>Aircraft.ReturnToInventory</c> for Director-owned hulls
        /// so <c>FactionHQ.AddSupplyUnit</c> neither decrements nor inflates <c>AircraftSupply</c> or triggers player reserves.
        /// </summary>
        internal static bool SuppressAircraftSupplyDelta;

        private static readonly AccessTools.FieldRef<FactionHQ, float> BonusIncomeField = BuildBonusIncomeRef();

        private static AccessTools.FieldRef<FactionHQ, float> BuildBonusIncomeRef()
        {
            try
            {
                return AccessTools.FieldRefAccess<FactionHQ, float>("bonusIncome");
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Director, $"DirectorEconomy: FactionHQ.bonusIncome not found ({e.GetType().Name}); bonus income will be 0.");
                return null;
            }
        }

        public static void Reset()
        {
            Wallets.Clear();
            PlayerSorties.Reset();
            HardpointCache.Clear();
            LastKillCreditByHq.Clear();
            KillCreditScratch.Clear();
            SuppressAircraftSupplyDelta = false;
        }

        private static FactionWallet GetOrCreate(FactionHQ hq)
        {
            if (hq == null)
            {
                return null;
            }
            if (!Wallets.TryGetValue(hq, out FactionWallet w))
            {
                w = new FactionWallet();
                Wallets[hq] = w;
            }
            if (!w.Initialized)
            {
                w.Initialized = true;
                float aiSlots = ComputeAiSlotBreakdown(hq, out float combatSlots, out int logiSlots);
                w.LastCombatSlots = combatSlots;
                w.LastLogisticsSlots = logiSlots;
                w.LastTotalSlots = aiSlots;
                w.LastAiSlots = combatSlots > 1f ? combatSlots : 1f;
                w.StartingFunds = hq.factionFunds;
                w.StartingSlots = aiSlots;
                w.Balance = EconomyEvaluator.StartingBalance(aiSlots, hq.playerJoinAllowance, EconomyConfig.StartingAllowanceMultiplier, w.StartingFunds);
                w.StartingBalance = w.Balance;
                RefreshInventoryAndMission(hq, w, force: true);
                RefreshPhase(w);
                w.Posture = EconomyEvaluator.ComputePosture(w.Balance, w.LastAiSlots, w.AvgSortieCost,
                    in w.LastInventory, EconomyConfig.AirframeCurrencyWeight, BudgetPosture.Balanced, out w.LastEffectiveRatio, w.LastPhaseScale);
                ModLog.Info(Subsystem.Director,
                    $"DirectorEconomy: initialized {hq.name} wallet: balance=${w.Balance:F1}M (${w.Balance / w.LastAiSlots:F1}M/slot, slots={aiSlots:F1} [{combatSlots:F1} combat + {logiSlots} logi], allowance=${hq.playerJoinAllowance:F1}M, treasury=${w.StartingFunds:F1}M, rsv=${EconomyEvaluator.ComputeOperatingReserve(w.LastAiSlots):F1}M, hulls={w.LastInventory.UsableHulls} [${w.LastInventory.UsableHullValue:F0}M], missionGen={w.LastMission.MissionGenerosity:F2}x, posture={EconomyEvaluator.PostureName(w.Posture)})");
            }
            return w;
        }

        private static AirframeEconStats StatsOf(FactionWallet w, string unitName)
        {
            string key = string.IsNullOrEmpty(unitName) ? "Unknown" : unitName;
            if (!w.ByAirframe.TryGetValue(key, out AirframeEconStats st))
            {
                st = new AirframeEconStats();
                w.ByAirframe[key] = st;
            }
            return st;
        }

        private static void RecordCashflow(FactionWallet w, float delta)
        {
            if (Math.Abs(delta) < 0.001f) return;
            var sample = new CashflowSample { Time = Time.timeSinceLevelLoad, Delta = delta };
            w.Cashflow.Add(in sample);
        }

        private static void PushEvent(FactionWallet w, EconomyEventKind kind, string badge, string summary, float delta)
        {
            var ev = new EconomyEvent
            {
                Time = Time.timeSinceLevelLoad,
                Kind = kind,
                Badge = badge,
                Summary = summary,
                Delta = delta,
                BalanceAfter = w.Balance,
            };
            w.Events.Add(in ev);
        }

        private const int KillSalvoScanLimit = 24;

        private static void PushKillEvent(FactionWallet w, KillCategory category, string dealerLabel, string victimName, float share, float reward)
        {
            float now = Time.timeSinceLevelLoad;
            int minIdx = Math.Max(0, w.Events.Count - KillSalvoScanLimit);
            for (int i = w.Events.Count - 1; i >= minIdx; i--)
            {
                EconomyEvent existing = w.Events[i];
                if (now - existing.Time > SortieEconMetrics.DefaultSalvoMaxSpanSeconds)
                {
                    break;
                }
                if (existing.Kind == EconomyEventKind.Kill
                    && existing.KillSalvo != null
                    && existing.KillSalvo.CanMerge(category, dealerLabel, now))
                {
                    existing.KillSalvo.AddKill(victimName, now);
                    existing.Delta += reward;
                    existing.BalanceAfter = w.Balance;
                    existing.Summary = existing.KillSalvo.FormatSummary();
                    w.Events.Set(i, in existing);
                    return;
                }
            }

            var salvo = new KillSalvoEntry(category, dealerLabel, victimName, share, now);
            var ev = new EconomyEvent
            {
                Time = now,
                Kind = EconomyEventKind.Kill,
                Badge = "KILL",
                Summary = salvo.FormatSummary(),
                Delta = reward,
                BalanceAfter = w.Balance,
                KillSalvo = salvo,
            };
            w.Events.Add(in ev);
        }

        private const double InventoryRefreshSeconds = 2.0;

        private static void RefreshInventoryAndMission(FactionHQ hq, FactionWallet w, bool force)
        {
            double now = Time.timeSinceLevelLoad;
            if (!force && now < w.LastRefreshAt + InventoryRefreshSeconds)
            {
                return;
            }
            w.LastRefreshAt = now;
            AirframeInventory inv = SortieFactory.ComputeCombatAirframeSurplus(hq);
            int ownedReady = 0;
            float ownedValue = 0f;
            foreach (var kv in w.OwnedAvailable)
            {
                if (kv.Key != null && kv.Value > 0)
                {
                    ownedReady += kv.Value;
                    ownedValue += kv.Value * Math.Max(0f, kv.Key.value);
                }
            }
            inv.OwnedReadyCount = ownedReady;
            inv.OwnedReadyValue = ownedValue;
            w.LastInventory = inv;
            w.LastHullScarcity = EconomyEvaluator.ComputeHullScarcity(in inv, w.LastAiSlots);
            w.LastMission = MissionEconomyProfile.FromFactionSettings(
                hq.killReward, hq.playerTaxRate, hq.regularIncome, hq.factionFunds);
        }

        private static void RefreshPhase(FactionWallet w)
        {
            FactionDirector.ReadEscalation(out float escalation, out float threshold);
            w.LastEscalationShare = EconomyEvaluator.EscalationShare(escalation, threshold);
            w.LastPhaseScale = EconomyEvaluator.PhaseScale(w.LastEscalationShare, EconomyConfig.LateGameThresholdScale);
        }

        private static void UpdatePosture(FactionHQ hq, FactionWallet w, bool forceInventoryRefresh = false)
        {
            float slots = ComputeAiSlotBreakdown(hq, out float combatSlots, out int logiSlots);
            w.LastCombatSlots = combatSlots;
            w.LastLogisticsSlots = logiSlots;
            w.LastTotalSlots = slots;
            w.LastAiSlots = combatSlots > 1f ? combatSlots : 1f;
            RefreshInventoryAndMission(hq, w, forceInventoryRefresh);
            RefreshPhase(w);
            BudgetPosture prev = w.Posture;
            BudgetPosture next = EconomyEvaluator.ComputePosture(w.Balance, w.LastAiSlots, w.AvgSortieCost,
                in w.LastInventory, EconomyConfig.AirframeCurrencyWeight, prev, out w.LastEffectiveRatio, w.LastPhaseScale);
            w.Posture = next;
            if (next != prev)
            {
                w.PostureTransitions++;
                float perSlot = w.Balance / w.LastAiSlots;
                PushEvent(w, EconomyEventKind.Posture, "POSTURE",
                    $"{EconomyEvaluator.PostureName(prev)} -> {EconomyEvaluator.PostureName(next)} (${perSlot:F1}M/slot, r={w.LastEffectiveRatio:F2}x, hulls={w.LastInventory.UsableHulls})",
                    0f);
            }
        }

        /// <summary>Computes the current total AI aircraft slots (combat + dedicated logistics) for <paramref name="hq"/>.</summary>
        public static float ComputeAiSlotLimit(FactionHQ hq)
        {
            return ComputeAiSlotBreakdown(hq, out _, out _);
        }

        /// <summary>Computes combat AI slots, dedicated logistics slots, and their sum for <paramref name="hq"/>.</summary>
        public static float ComputeAiSlotBreakdown(FactionHQ hq, out float combatSlots, out int logisticsSlots)
        {
            SortieFactory.ComputeSlotLimits(hq, out combatSlots, out logisticsSlots);
            return combatSlots + logisticsSlots;
        }

        private static EconomyContext BuildContext(FactionWallet w)
        {
            return new EconomyContext
            {
                Enabled = true,
                Balance = w.Balance,
                AiSlots = w.LastAiSlots,
                OperatingReserve = EconomyEvaluator.ComputeOperatingReserve(w.LastAiSlots),
                ReservedSavings = w.SavingsTarget > 0f ? Math.Min(w.Balance * 0.75f, w.SavingsTarget * 0.65f) : 0f,
                Posture = w.Posture,
                PostureRatio = w.LastEffectiveRatio,
                FrugalityStrength = EconomyConfig.FrugalityStrength,
                AttritionWeight = EconomyConfig.AttritionWeight,
                PreferPurchaseWhenFlush = EconomyConfig.PreferPurchaseWhenFlush,
                Inventory = w.LastInventory,
                HullScarcity = w.LastHullScarcity,
                AirframeCurrencyWeight = EconomyConfig.AirframeCurrencyWeight,
                Mission = w.LastMission,
                EconomyRiskScaling = EconomyConfig.EconomyRiskScaling,
                EconomyRiskStrength = EconomyConfig.EconomyRiskStrength,
                ExpectedIncomeScoring = EconomyConfig.ExpectedIncomeScoring,
                Losses = EconomyConfig.ObservedLosses ? w.Losses : null,
            };
        }

        /// <summary>
        /// One bought support aircraft per role at a time, one AWACS per station. An AWACS that is about to go home does not count: its relief
        /// must be in place in time.
        /// </summary>
        private static bool HoldSupportPurchase(FactionHQ hq, FactionWallet w, MissionType role)
        {
            if (!EconomyConfig.SupportPurchaseLimit)
            {
                return false;
            }
            if (SortieFactory.AwaitsSpawn(hq, role))
            {
                return true;
            }
            int left = role == MissionType.Awacs ? FactionDirector.AwacsStationsWanted(hq) : 1;
            for (int i = 0; i < w.SortieHistory.Count; i++)
            {
                SortieEconRecord rec = w.SortieHistory[i];
                if (rec.Outcome == SortieEconOutcome.Active && rec.UsesDirectorOwnedHull && rec.Role == role)
                {
                    BotState bot = role == MissionType.Awacs ? BotRegistry.FindById(rec.UnitId) : null;
                    if ((bot == null || bot.Aircraft == null || !FactionDirector.LeavesStation(bot)) && --left <= 0)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Builds a pure <see cref="EconomyContext"/> snapshot for <see cref="SortieChoice"/> and strategic checks.</summary>
        public static EconomyContext GetContext(FactionHQ hq)
        {
            if (!EconomyConfig.Enabled || hq == null)
            {
                return EconomyContext.Disabled;
            }
            FactionWallet w = GetOrCreate(hq);
            double now = Time.timeSinceLevelLoad;
            if (w.SavingsTarget > 0f && (now >= w.SavingsExpiresAt || w.Balance >= w.SavingsTarget))
            {
                w.SavingsTarget = 0f;
            }
            UpdatePosture(hq, w);
            EconomyContext ctx = BuildContext(w);
            ctx.HoldAwacsPurchase = HoldSupportPurchase(hq, w, MissionType.Awacs);
            ctx.AllowLaserPurchase = FactionDirector.LaserWanted(hq) && !SortieFactory.AwaitsSpawn(hq, MissionType.Awacs);
            ctx.HoldSojPurchase = Time.timeSinceLevelLoad - w.SojLostAt < EconomyConfig.SojPurchaseCooldown
                || HoldSupportPurchase(hq, w, MissionType.Soj);
            return ctx;
        }

        /// <summary>
        /// Zero-allocation cached <see cref="EconomyContext"/> lookup for hot-path callers (<c>RiskRoutes.AlrOf</c>, <c>BvrMode</c>).
        /// Refreshes inventory and mission settings at most once every 2 seconds.
        /// </summary>
        public static EconomyContext GetCachedContext(FactionHQ hq)
        {
            if (!EconomyConfig.Enabled || hq == null)
            {
                return EconomyContext.Disabled;
            }
            FactionWallet w = GetOrCreate(hq);
            if (Time.timeSinceLevelLoad >= w.LastRefreshAt + InventoryRefreshSeconds)
            {
                UpdatePosture(hq, w);
            }
            return BuildContext(w);
        }

        public static int OwnedAvailableCount(FactionHQ hq, AircraftDefinition def)
        {
            if (hq == null || def == null || !Wallets.TryGetValue(hq, out FactionWallet w))
            {
                return 0;
            }
            return w.OwnedAvailable.TryGetValue(def, out int c) ? c : 0;
        }

        /// <summary>
        /// Computes the exact weapons + cargo value of a candidate loadout from prefab hardpoint definitions,
        /// mirroring vanilla <c>WeaponManager.GetCurrentValue(includeCargo: true)</c>.
        /// </summary>
        public static float ComputeLoadoutCost(AircraftDefinition def, Loadout loadout)
        {
            return EconomyConfig.ChargeMunitions ? LoadoutValue(def, loadout) : 0f;
        }

        /// <summary>What a loadout is worth, whether or not the director is charged for it.</summary>
        internal static float LoadoutValue(AircraftDefinition def, Loadout loadout)
        {
            if (def == null || loadout == null || loadout.mounts == null)
            {
                return 0f;
            }
            HardpointSet[] sets = GetPrefabHardpointSets(def);
            if (sets == null)
            {
                return 0f;
            }
            float total = 0f;
            int count = Math.Min(sets.Length, loadout.mounts.Count);
            for (int i = 0; i < count; i++)
            {
                Loadout.Mount mount = loadout.mounts[i];
                if (mount.MountType == MountType.Empty)
                {
                    continue;
                }
                HardpointSet set = sets[i];
                int hpCount = set != null && set.hardpoints != null ? set.hardpoints.Count : 1;
                if (hpCount <= 0)
                {
                    hpCount = 1;
                }
                WeaponMount wm = mount.WeaponMount;
                if (wm != null)
                {
                    total += wm.emptyCost * hpCount;
                    if (wm.info != null)
                    {
                        total += wm.ammo * hpCount * wm.info.costPerRound;
                    }
                }
                if (mount.MountType == MountType.Cargo && mount.CargoLoad != null && mount.CargoLoad.CarriedUnits != null)
                {
                    var carried = mount.CargoLoad.CarriedUnits;
                    for (int c = 0; c < carried.Count; c++)
                    {
                        if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(carried[c], out UnitDefinition ud) && ud != null)
                        {
                            total += ud.value;
                        }
                    }
                }
            }
            return total > 0f ? total : 0f;
        }

        private static HardpointSet[] GetPrefabHardpointSets(AircraftDefinition def)
        {
            if (HardpointCache.TryGetValue(def, out HardpointSet[] cached))
            {
                return cached;
            }
            HardpointSet[] sets = null;
            if (def.unitPrefab != null)
            {
                Aircraft ac = def.unitPrefab.GetComponent<Aircraft>();
                if (ac != null && ac.weaponManager != null)
                {
                    sets = ac.weaponManager.hardpointSets;
                }
            }
            HardpointCache[def] = sets;
            return sets;
        }

        /// <summary>
        /// Replaces vanilla <c>FactionHQ.DistributeFunds</c> (every 30 s, server) when <see cref="EconomyConfig.Enabled"/> is true.
        /// Gives human players their share and the AI Director its virtual-slot share from <c>factionFunds</c>.
        /// </summary>
        public static bool TryDistributeFunds(FactionHQ hq)
        {
            if (!EconomyConfig.Enabled || hq == null || !hq.IsServer)
            {
                return false;
            }
            FactionWallet w = GetOrCreate(hq);
            EmitWallet(hq, w);
            float funds = hq.factionFunds;
            if (funds <= 0f)
            {
                return true;
            }

            int humanCount = hq.factionPlayers != null ? hq.factionPlayers.Count : 0;
            float aiLimit = ComputeAiSlotLimit(hq);
            float virtualSlots = aiLimit * Math.Max(0f, EconomyConfig.AiSlotShareWeight);
            float bonus = BonusIncomeField != null ? BonusIncomeField(hq) : 0f;

            DistributeResult res = EconomyEvaluator.DistributeShare(
                funds,
                hq.excessFundsThreshold,
                hq.excessFundsDistributePercent,
                hq.regularIncome,
                bonus,
                humanCount,
                virtualSlots,
                EconomyConfig.ProtectPlayerRegularIncome);

            if (res.TotalDeducted <= 0f)
            {
                return true;
            }

            if (humanCount > 0 && res.HumanPerPlayer > 0f)
            {
                foreach (Player player in hq.GetPlayers(sortByScore: false))
                {
                    if (player != null)
                    {
                        player.AddAllocation(res.HumanPerPlayer);
                    }
                }
            }

            w.DistributeTicks++;
            w.LastDistributeShare = res.DirectorShare;
            w.LastDistributeHumans = humanCount;
            w.LastDistributeHumanPerPlayer = res.HumanPerPlayer;
            if (res.DirectorShare > 0f)
            {
                w.Balance += res.DirectorShare;
                w.TotalIncomeDistribute += res.DirectorShare;
                RecordCashflow(w, res.DirectorShare);
                UpdatePosture(hq, w);
                PushEvent(w, EconomyEventKind.Distribute, "DIST",
                    $"FactionFunds -> ${(hq.factionFunds - res.TotalDeducted):F0}M (humans {humanCount} x ${res.HumanPerPlayer:F1}M)",
                    res.DirectorShare);
            }

            hq.AddFunds(-res.TotalDeducted);
            if (BonusIncomeField != null)
            {
                BonusIncomeField(hq) = 0f;
            }

            ModLog.Debug(Subsystem.Director,
                $"DirectorEconomy[{hq.name}] distribute: +${res.DirectorShare:F1}M (humans={humanCount} x ${res.HumanPerPlayer:F1}M, factionFunds=${hq.factionFunds:F1}M, bal=${w.Balance:F1}M [${w.Balance / w.LastAiSlots:F1}M/slot], {EconomyEvaluator.PostureName(w.Posture)})");
            return true;
        }

        private static KillCategory ClassifyVictim(Unit victim)
        {
            if (victim is Missile) return KillCategory.Missile;
            if (victim is Aircraft) return KillCategory.Air;
            if (victim is Ship) return KillCategory.Ship;
            return KillCategory.Ground;
        }

        private static SortieEconRecord GetOrCreateMissionSortie(FactionWallet w, uint unitId, PersistentUnit dealerPu)
        {
            if (w.SortiesById.TryGetValue(unitId, out SortieEconRecord existing))
            {
                return existing;
            }
            string unitName = dealerPu != null && dealerPu.definition != null ? dealerPu.definition.unitName : "Aircraft";
            float hullVal = dealerPu != null && dealerPu.definition != null ? dealerPu.definition.value : 0f;
            double spawnTime = Time.timeSinceLevelLoad;
            MissionType role = MissionType.None;
            int reqId = 0;
            bool isTransport = false;
            BotState bot = BotRegistry.FindById(unitId);
            if (bot != null)
            {
                if (bot.Scorecard != null && bot.Scorecard.SpawnTime > 0.0)
                {
                    spawnTime = bot.Scorecard.SpawnTime;
                }
                role = bot.Assignment != null ? bot.Assignment.Role : bot.SpawnRole;
                reqId = bot.Assignment != null ? bot.Assignment.RequestId : bot.SpawnRequestId;
                isTransport = bot.IsTransportPlane || bot.IsTransportHelo;
            }
            var rec = new SortieEconRecord
            {
                UnitId = unitId,
                UnitName = unitName,
                SpawnRole = role,
                FlownRole = role,
                IsTransport = isTransport,
                RequestId = reqId,
                Source = SortieHullSource.Mission,
                UsesDirectorOwnedHull = false,
                Outcome = SortieEconOutcome.Active,
                SpawnTime = spawnTime,
                HullCost = 0f,
                HullReplacementValue = hullVal,
                WeaponsCost = 0f,
            };
            TrackSortieRecord(w, rec);
            return rec;
        }

        private static void TrackSortieRecord(FactionWallet w, SortieEconRecord rec)
        {
            if (w.SortiesById.ContainsKey(rec.UnitId))
            {
                return;
            }
            w.SortiesById[rec.UnitId] = rec;
            w.SortieHistory.Add(rec);
            if (w.SortieHistory.Count > MaxTrackedSorties)
            {
                // Evict the oldest completed sortie first; if all are active, evict index 0.
                int evictIdx = -1;
                for (int i = 0; i < w.SortieHistory.Count; i++)
                {
                    if (w.SortieHistory[i].Outcome != SortieEconOutcome.Active)
                    {
                        evictIdx = i;
                        break;
                    }
                }
                if (evictIdx < 0)
                {
                    evictIdx = 0;
                }
                SortieEconRecord evicted = w.SortieHistory[evictIdx];
                w.SortieHistory.RemoveAt(evictIdx);
                w.SortiesById.Remove(evicted.UnitId);
            }
        }

        /// <summary>
        /// Credits the <c>(1 - playerTaxRate)</c> AI kill reward share that vanilla <c>Unit.ReportKilled</c> discards
        /// whenever an AI unit (<c>persistentUnit.player == null</c>) damages a destroyed enemy unit, and attributes
        /// aircraft-dealer shares to their individual <see cref="SortieEconRecord"/> (including delayed post-RTB/post-death hits).
        /// </summary>
        public static void OnUnitKilled(Unit victim, Dictionary<PersistentID, float> damageCredit)
        {
            if (victim == null || !victim.IsServer || damageCredit == null || damageCredit.Count == 0)
            {
                return;
            }
            // Mark combat hit on killed bot aircraft (including instant one-shots and vanilla helos) before death audit runs.
            if (victim is Aircraft victimAc)
            {
                BotState victimBot = BotRegistry.Get(victimAc);
                if (victimBot != null && victimAc.NetworkHQ != null)
                {
                    foreach (var kv in damageCredit)
                    {
                        if (kv.Value > 0f && UnitRegistry.TryGetPersistentUnit(kv.Key, out PersistentUnit dp)
                            && dp.GetHQ() != null && dp.GetHQ() != victimAc.NetworkHQ)
                        {
                            Anomalies.OnCombatHit(victimBot, TraceLog.MissionTime);
                            break;
                        }
                    }
                }
            }
            if (!EconomyConfig.Enabled)
            {
                return;
            }
            if (!UnitRegistry.TryGetPersistentUnit(victim.persistentID, out PersistentUnit victimPu))
            {
                return;
            }
            FactionHQ victimHq = victimPu.GetHQ();
            if (victimHq == null || victimPu.definition == null)
            {
                return;
            }

            float totalDamage = 0f;
            foreach (var kv in damageCredit)
            {
                totalDamage += kv.Value;
            }
            if (totalDamage <= 0f)
            {
                return;
            }

            KillCategory category = ClassifyVictim(victim);
            float victimUnitValue = victimPu.definition.value;
            float victimAmmoValue = victim.GetAmmoValue().Current;
            float victimRearmValue = 0f;
            Rearmer rearm = victim.GetComponentInChildren<Rearmer>();
            if (rearm != null)
            {
                victimRearmValue = rearm.Capacity / 1000f;
            }

            LastKillCreditByHq.Clear();
            KillCreditScratch.Clear();
            foreach (var kv in damageCredit)
            {
                if (!UnitRegistry.TryGetPersistentUnit(kv.Key, out PersistentUnit dealerPu))
                {
                    continue;
                }
                FactionHQ dealerHq = dealerPu.GetHQ();
                if (dealerHq == null || dealerHq == victimHq)
                {
                    continue;
                }
                float share = kv.Value / totalDamage;
                if (share < 0.01f)
                {
                    continue;
                }
                float dealerReward = EconomyEvaluator.ComputeKillReward(
                    victimUnitValue, victimAmmoValue, victimRearmValue, share, dealerHq.killReward, dealerHq.playerTaxRate);
                if (dealerReward <= 0f)
                {
                    continue;
                }
                if (dealerPu.player != null)
                {
                    // Paid by vanilla ReportKillAction already: only booked for comparison.
                    PlayerSorties.OnKill(kv.Key.Id, category, dealerReward, victimUnitValue * share);
                    continue;
                }

                FactionWallet w = GetOrCreate(dealerHq);
                bool isAircraftDealer = dealerPu.definition is AircraftDefinition;
                if (isAircraftDealer)
                {
                    w.IncomeKillsFromSorties += dealerReward;
                    SortieEconRecord rec = GetOrCreateMissionSortie(w, kv.Key.Id, dealerPu);
                    rec.AddKill(category, dealerReward, victimUnitValue * share);
                    w.Losses.OnKill(rec.FlownRole, rec.UnitName, victimUnitValue * share);
                    EmitSortie(dealerHq, w, rec, "kill", dealerReward);
                    AirframeEconStats st = StatsOf(w, dealerPu.definition.unitName);
                    st.KillRevenue += dealerReward;
                    st.KillsTotal++;
                }
                else
                {
                    w.IncomeKillsFromSurface += dealerReward;
                }

                string dealerLabel = dealerPu.definition != null
                    ? (isAircraftDealer ? dealerPu.definition.unitName + " #" + kv.Key.Id : dealerPu.definition.unitName)
                    : "AI";

                if (LastKillCreditByHq.TryGetValue(dealerHq, out KillHqAggregate agg))
                {
                    agg.Share += share;
                    agg.Reward += dealerReward;
                    if (share > agg.TopDealerShare)
                    {
                        agg.TopDealerShare = share;
                        agg.TopDealerLabel = dealerLabel;
                    }
                    LastKillCreditByHq[dealerHq] = agg;
                }
                else
                {
                    LastKillCreditByHq[dealerHq] = new KillHqAggregate
                    {
                        Share = share,
                        Reward = dealerReward,
                        TopDealerShare = share,
                        TopDealerLabel = dealerLabel,
                    };
                    KillCreditScratch.Add(dealerHq);
                }
            }

            for (int i = 0; i < KillCreditScratch.Count; i++)
            {
                FactionHQ dealerHq = KillCreditScratch[i];
                KillHqAggregate agg = LastKillCreditByHq[dealerHq];
                float reward = agg.Reward;
                if (reward <= 0f)
                {
                    continue;
                }
                FactionWallet w = GetOrCreate(dealerHq);
                w.Balance += reward;
                w.TotalIncomeKills += reward;
                w.KillRewardCount++;
                switch (category)
                {
                    case KillCategory.Air:
                        w.IncomeKillsAir += reward;
                        w.CountKillsAir++;
                        break;
                    case KillCategory.Ground:
                        w.IncomeKillsGround += reward;
                        w.CountKillsGround++;
                        break;
                    case KillCategory.Ship:
                        w.IncomeKillsShip += reward;
                        w.CountKillsShip++;
                        break;
                    case KillCategory.Missile:
                        w.IncomeKillsMissile += reward;
                        w.CountKillsMissile++;
                        break;
                }
                RecordCashflow(w, reward);
                UpdatePosture(dealerHq, w);
                if (SortieEconMetrics.ShouldLogKillEvent(category, reward))
                {
                    PushKillEvent(w, category, agg.TopDealerLabel, victimPu.definition.unitName, agg.Share, reward);
                }
                ModLog.Debug(Subsystem.Director,
                    $"DirectorEconomy[{dealerHq.name}] kill reward +${reward:F2}M (cat={SortieEconMetrics.CategoryTag(category)}, killer={agg.TopDealerLabel}, target={victimPu.definition.unitName}, share={agg.Share:P0}, bal=${w.Balance:F1}M)");
            }
        }

        /// <summary>
        /// Debits a launched directed sortie from the faction's Director wallet and updates <c>OwnedAvailable</c>
        /// when using or purchasing a Director-owned airframe.
        /// </summary>
        public static void OnSortieLaunched(FactionHQ hq, AircraftDefinition def, in SortieCost cost, bool usesDirectorOwnedHull,
            int requestId = 0, MissionType role = MissionType.None, float targetValue = 0f, float estimatedLossProb = 0f,
            in SortieEconomyAudit audit = default)
        {
            if (!EconomyConfig.Enabled || hq == null || def == null)
            {
                return;
            }
            FactionWallet w = GetOrCreate(hq);
            float hullPaid = cost.HullPurchaseCost > 0f ? cost.HullPurchaseCost : 0f;
            float weaponsPaid = cost.LoadoutCost > 0f ? cost.LoadoutCost : 0f;
            float total = hullPaid + weaponsPaid;

            w.Balance = Math.Max(0f, w.Balance - total);
            w.TotalSpentHulls += hullPaid;
            w.TotalSpentWeapons += weaponsPaid;
            RecordCashflow(w, -total);
            if (total > 1f)
            {
                float sample = total < EconomyEvaluator.MinReferenceSortieCost
                    ? EconomyEvaluator.MinReferenceSortieCost
                    : (total > EconomyEvaluator.MaxReferenceSortieCost ? EconomyEvaluator.MaxReferenceSortieCost : total);
                w.AvgSortieCost = w.AvgSortieCost * 0.92f + sample * 0.08f;
            }

            AirframeEconStats st = StatsOf(w, def.unitName);
            st.SpentHulls += hullPaid;
            st.SpentWeapons += weaponsPaid;

            string sourceTag;
            if (usesDirectorOwnedHull)
            {
                if (hullPaid > 0f)
                {
                    w.PurchasedHullsCount++;
                    st.BoughtSorties++;
                    sourceTag = "BUY";
                }
                else
                {
                    w.OwnedReuseSorties++;
                    st.ReuseSorties++;
                    sourceTag = "OWNED";
                    if (w.OwnedAvailable.TryGetValue(def, out int avail) && avail > 0)
                    {
                        if (avail == 1) w.OwnedAvailable.Remove(def);
                        else w.OwnedAvailable[def] = avail - 1;
                    }
                }
            }
            else
            {
                w.FreeSurplusSorties++;
                st.FreeSorties++;
                sourceTag = "FREE";
            }

            if (w.SavingsTarget > 0f && hullPaid > 0f && hullPaid >= w.SavingsTarget * 0.7f)
            {
                w.SavingsTarget = 0f;
            }

            w.LastDecision = new LastDecisionSnapshot
            {
                Valid = true,
                Time = Time.timeSinceLevelLoad,
                RequestId = requestId,
                Role = role,
                TargetValue = targetValue,
                EstimatedLossProb = estimatedLossProb,
                Blocked = false,
                UnitName = def.unitName,
                SourceTag = sourceTag,
                HullCost = hullPaid,
                WeaponCost = weaponsPaid,
                Audit = audit,
            };

            UpdatePosture(hq, w, forceInventoryRefresh: true);
            string roleTag = role != MissionType.None ? $" ({MissionTypes.Name(role)} #{requestId})" : "";
            string roiStr = audit.WinningRoiFactor > 0f ? $", roi {audit.WinningRoiFactor:F2}x" : "";
            if (hullPaid > 0f)
            {
                PushEvent(w, EconomyEventKind.HullBuy, "BUY",
                    $"{def.unitName}{roleTag} hull ${hullPaid:F1}M + wpn ${weaponsPaid:F1}M{roiStr}",
                    -total);
            }
            else
            {
                PushEvent(w, EconomyEventKind.Sortie, sourceTag == "OWNED" ? "REUSE" : "SORTIE",
                    $"{def.unitName}{roleTag} {sourceTag} + wpn ${weaponsPaid:F1}M{roiStr}",
                    -total);
            }

            ModLog.Debug(Subsystem.Director,
                $"DirectorEconomy[{hq.name}] sortie spend: {def.unitName} hull=${hullPaid:F1}M wpn=${weaponsPaid:F1}M owned={usesDirectorOwnedHull} bal=${w.Balance:F1}M [${w.Balance / w.LastAiSlots:F1}M/slot] ({EconomyEvaluator.PostureName(w.Posture)})");
        }

        /// <summary>
        /// Binds a newly spawned directed AI aircraft to its <see cref="SortieEconRecord"/> for per-sortie P&amp;L tracking.
        /// Works for both synchronous airstrip spawns and queued carrier spawns.
        /// </summary>
        public static void RegisterSortieAircraft(FactionHQ hq, Aircraft aircraft, in SortieCost cost, bool usesDirectorOwnedHull,
            MissionType role, int requestId, double launchTime)
        {
            if (!EconomyConfig.Enabled || hq == null || aircraft == null)
            {
                return;
            }
            FactionWallet w = GetOrCreate(hq);
            uint unitId = aircraft.persistentID.Id;
            if (w.SortiesById.ContainsKey(unitId))
            {
                return;
            }
            float hullPaid = cost.HullPurchaseCost > 0f ? cost.HullPurchaseCost : 0f;
            float hullVal = cost.HullReplacementValue > 0f
                ? cost.HullReplacementValue
                : (aircraft.definition != null ? aircraft.definition.value : 0f);
            float weaponsPaid = cost.LoadoutCost > 0f ? cost.LoadoutCost : 0f;
            SortieHullSource source = usesDirectorOwnedHull
                ? (hullPaid > 0.001f ? SortieHullSource.Bought : SortieHullSource.OwnedReuse)
                : SortieHullSource.Free;
            BotState bot = BotRegistry.Get(aircraft);
            var rec = new SortieEconRecord
            {
                UnitId = unitId,
                UnitName = aircraft.definition != null ? aircraft.definition.unitName : aircraft.name,
                SpawnRole = role,
                IsTransport = bot != null && (bot.IsTransportPlane || bot.IsTransportHelo),
                RequestId = requestId,
                Source = source,
                UsesDirectorOwnedHull = usesDirectorOwnedHull,
                Outcome = SortieEconOutcome.Active,
                SpawnTime = launchTime > 0.0 ? launchTime : Time.timeSinceLevelLoad,
                HullCost = hullPaid,
                HullReplacementValue = hullVal,
                WeaponsCost = weaponsPaid,
            };
            TrackSortieRecord(w, rec);
            EmitSortie(hq, w, rec, "launch", -(hullPaid + weaponsPaid));
        }

        /// <summary>The director gave an aircraft a task: its accounts follow the role it flies, not the one it was launched for.</summary>
        public static void OnRoleAssigned(FactionHQ hq, uint unitId, MissionType role)
        {
            if (hq == null || role == MissionType.None || !Wallets.TryGetValue(hq, out FactionWallet w)
                || !w.SortiesById.TryGetValue(unitId, out SortieEconRecord rec) || rec.FlownRole == role)
            {
                return;
            }
            w.Losses.OnRole(rec.FlownRole, role, rec.UnitName);
            rec.FlownRole = role;
            EmitSortie(hq, w, rec, "role", 0f);
        }

        /// <summary>One <c>eco_sortie</c> trace record; <paramref name="amount"/> is the change of the wallet, $M. No wallet = a player's sortie.</summary>
        internal static void EmitSortie(FactionHQ hq, FactionWallet w, SortieEconRecord rec, string action, float amount)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.EcoSortie);
            e.UnitId = rec.UnitId;
            e.UnitType = rec.UnitName;
            e.Faction = SortieFactory.FactionName(hq);
            e.A = action;
            e.B = rec.Source == SortieHullSource.Player ? "player" : rec.IsTransport ? "transport" : MissionTypes.Name(rec.FlownRole);
            e.C = SortieEconMetrics.SourceTag(rec.Source);
            e.I0 = rec.RequestId;
            e.I1 = (int)rec.SpawnRole;
            e.F0 = amount;
            e.F1 = rec.HullCost;
            e.F2 = rec.WeaponsCost;
            e.F3 = rec.HullReplacementValue;
            e.F4 = rec.KillRevenue;
            e.F5 = (float)Math.Max(0.0, (double.IsNaN(rec.EndTime) ? Time.timeSinceLevelLoad : rec.EndTime) - rec.SpawnTime);
            e.F6 = w != null ? w.Balance : float.NaN;
            TraceLog.Emit(ref e, null);
        }

        /// <summary>One <c>eco_wallet</c> trace record per distribution tick (30 s).</summary>
        private static void EmitWallet(FactionHQ hq, FactionWallet w)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.EcoWallet);
            e.Faction = SortieFactory.FactionName(hq);
            e.A = EconomyEvaluator.PostureName(w.Posture);
            e.I0 = w.PurchasedHullsCount;
            e.I1 = w.LostOwnedHullsCount;
            e.I2 = w.UnfundedBlocks;
            e.F0 = w.Balance;
            e.F1 = hq.factionFunds;
            e.F2 = w.TotalIncomeDistribute;
            e.F3 = w.TotalIncomeKills;
            e.F4 = w.TotalIncomeRefunds;
            e.F5 = w.TotalSpentHulls;
            e.F6 = w.TotalSpentWeapons;
            e.F7 = w.StartingBalance;
            e.F8 = w.LastEffectiveRatio;
            e.F9 = w.LastAiSlots;
            e.F10 = w.LastInventory.FreeSurplusCount;
            e.F11 = w.StartingFunds;
            e.F12 = w.StartingSlots;
            e.F13 = w.LastEscalationShare;
            e.F14 = w.LastPhaseScale;
            TraceLog.Emit(ref e, null);
            if (!w.TypesTraced)
            {
                w.TypesTraced = true;
                SortieFactory.TraceTypes(hq);
            }
        }

        /// <summary>Marks a newly spawned AI aircraft as having been debited by <see cref="DirectorEconomy"/> so only paid sorties receive RTB weapon refunds.</summary>
        public static void RegisterChargedSortie(FactionHQ hq, Aircraft aircraft)
        {
            if (hq == null || aircraft == null)
            {
                return;
            }
            FactionWallet w = GetOrCreate(hq);
            w.ChargedSortieIds.Add(aircraft.persistentID.Id);
        }

        /// <summary>Binds a newly spawned AI aircraft to <c>ActiveOwnedIds</c> when its sortie used a Director-owned hull.</summary>
        public static void RegisterActiveOwnedAircraft(FactionHQ hq, Aircraft aircraft)
        {
            if (hq == null || aircraft == null)
            {
                return;
            }
            FactionWallet w = GetOrCreate(hq);
            if (w.ActiveOwnedIds.Add(aircraft.persistentID.Id))
            {
                string key = aircraft.definition != null ? aircraft.definition.unitName : "Unknown";
                w.ActiveOwnedByName[key] = w.ActiveOwnedByName.TryGetValue(key, out int c) ? c + 1 : 1;
            }
        }

        /// <summary>Whether the wallet pays for ammunition taken on in the field. A sortie it did not pay for costs nothing and brings no refund.</summary>
        public static bool CanPayFieldRearm(Aircraft aircraft, float cost)
        {
            FactionWallet w = FieldRearmPayer(aircraft);
            return w == null || w.Balance >= cost;
        }

        /// <summary>
        /// Debits ammunition taken on in the field (tracker #99): <see cref="BeginReturnToInventory"/> refunds what is on board, so without this
        /// the wallet would earn money from rounds nobody bought.
        /// </summary>
        public static float ChargeFieldRearm(Aircraft aircraft, float cost)
        {
            FactionWallet w = FieldRearmPayer(aircraft);
            if (w == null || cost <= 0f)
            {
                return 0f;
            }
            FactionHQ hq = aircraft.NetworkHQ;
            w.Balance = Math.Max(0f, w.Balance - cost);
            w.TotalSpentWeapons += cost;
            RecordCashflow(w, -cost);
            UpdatePosture(hq, w);
            PushEvent(w, EconomyEventKind.Sortie, "REARM", $"{aircraft.definition?.unitName} rearmed in the field", -cost);
            if (w.SortiesById.TryGetValue(aircraft.persistentID.Id, out SortieEconRecord rec))
            {
                rec.WeaponsCost += cost;
                EmitSortie(hq, w, rec, "rearm", -cost);
            }
            return cost;
        }

        /// <summary>The wallet that bought this aircraft's weapons, null = nobody did.</summary>
        private static FactionWallet FieldRearmPayer(Aircraft aircraft)
        {
            if (!EconomyConfig.Enabled || !EconomyConfig.ChargeMunitions || aircraft == null || aircraft.NetworkHQ == null)
            {
                return null;
            }
            FactionWallet w = GetOrCreate(aircraft.NetworkHQ);
            return w.ChargedSortieIds.Contains(aircraft.persistentID.Id) ? w : null;
        }

        /// <summary>
        /// Called before vanilla <c>Aircraft.ReturnToInventory</c> for an AI aircraft:
        /// refunds unused weapons/cargo value and, if the hull is Director-owned, returns it to <c>OwnedAvailable</c>
        /// while suppressing vanilla's <c>AddSupplyUnit(+1)</c>.
        /// </summary>
        public static bool BeginReturnToInventory(Aircraft aircraft)
        {
            if (!EconomyConfig.Enabled || aircraft == null || !aircraft.IsServer || aircraft.Player != null)
            {
                return false;
            }
            FactionHQ hq = aircraft.NetworkHQ;
            if (hq == null)
            {
                return false;
            }
            FactionWallet w = GetOrCreate(hq);

            uint unitId = aircraft.persistentID.Id;
            float refundAmount = 0f;
            bool wasCharged = w.ChargedSortieIds.Remove(unitId);
            if (wasCharged && EconomyConfig.ChargeMunitions && aircraft.weaponManager != null)
            {
                float refund = aircraft.weaponManager.GetCurrentValue(includeCargo: true);
                if (refund > 0f)
                {
                    refundAmount = refund;
                    w.Balance += refund;
                    w.TotalIncomeRefunds += refund;
                    w.RefundCount++;
                    RecordCashflow(w, refund);
                    if (aircraft.definition != null)
                    {
                        StatsOf(w, aircraft.definition.unitName).Refunds += refund;
                    }
                    UpdatePosture(hq, w);
                    PushEvent(w, EconomyEventKind.Refund, "REFUND",
                        $"{aircraft.definition?.unitName} RTB unused stores",
                        refund);
                    ModLog.Debug(Subsystem.Director,
                        $"DirectorEconomy[{hq.name}] RTB weapon refund +${refund:F2}M ({aircraft.definition?.unitName}, bal=${w.Balance:F1}M)");
                }
            }

            if (w.SortiesById.TryGetValue(unitId, out SortieEconRecord rec) && rec.Outcome == SortieEconOutcome.Active)
            {
                rec.WeaponsRefund += refundAmount;
                rec.Outcome = SortieEconOutcome.Rtb;
                rec.EndTime = Time.timeSinceLevelLoad;
                EmitSortie(hq, w, rec, "return", refundAmount);
                float dur = (float)Math.Max(0.0, rec.EndTime - rec.SpawnTime);
                AirframeEconStats st = StatsOf(w, rec.UnitName);
                st.TotalDurationSec += dur;
                st.CompletedSorties++;
            }

            if (w.ActiveOwnedIds.Remove(unitId))
            {
                DecrementActiveName(w, aircraft.definition);
                if (aircraft.definition != null)
                {
                    w.OwnedAvailable[aircraft.definition] = w.OwnedAvailable.TryGetValue(aircraft.definition, out int c) ? c + 1 : 1;
                }
                UpdatePosture(hq, w, forceInventoryRefresh: true);
                SuppressAircraftSupplyDelta = true;
                return true;
            }
            UpdatePosture(hq, w, forceInventoryRefresh: true);
            return false;
        }

        /// <summary>Called on <c>Unit.OnDestroy</c> for any aircraft: marks a lost Director-owned hull if it did not return.</summary>
        public static void OnAircraftDestroyed(Aircraft aircraft)
        {
            if (aircraft == null || PlayerSorties.OnDestroyed(aircraft) || aircraft.Player != null)
            {
                return;
            }
            FactionHQ hq = aircraft.NetworkHQ;
            if (hq == null || !Wallets.TryGetValue(hq, out FactionWallet w))
            {
                return;
            }
            uint unitId = aircraft.persistentID.Id;
            w.ChargedSortieIds.Remove(unitId);
            bool lostOwned = w.ActiveOwnedIds.Remove(unitId);
            if (lostOwned)
            {
                DecrementActiveName(w, aircraft.definition);
                w.LostOwnedHullsCount++;
                if (aircraft.definition != null)
                {
                    StatsOf(w, aircraft.definition.unitName).LostOwned++;
                }
            }
            if (w.SortiesById.TryGetValue(unitId, out SortieEconRecord rec) && rec.Outcome == SortieEconOutcome.Active)
            {
                rec.Outcome = SortieEconOutcome.Lost;
                rec.LostOwnedHull = lostOwned;
                rec.EndTime = Time.timeSinceLevelLoad;
                // A scene change also destroys the aircraft that still fly: not a loss for the offline accounts.
                EmitSortie(hq, w, rec, aircraft.disabled ? "lost" : "removed", 0f);
                if (aircraft.disabled)
                {
                    w.Losses.OnLost(rec.FlownRole, rec.UnitName, rec.HullReplacementValue);
                    if (rec.Role == MissionType.Soj)
                    {
                        w.SojLostAt = rec.EndTime;
                    }
                }
                float dur = (float)Math.Max(0.0, rec.EndTime - rec.SpawnTime);
                AirframeEconStats st = StatsOf(w, rec.UnitName);
                st.LostHullValue += rec.HullReplacementValue;
                st.TotalDurationSec += dur;
                st.CompletedSorties++;
            }
        }

        /// <summary>Records an affordability block and optionally opens a short savings window for a needed high-priority sortie.</summary>
        public static void RecordUnfundedBlock(FactionHQ hq, float cheapestNeededCost, int requestId = 0,
            MissionType role = MissionType.None, float targetValue = 0f, float estimatedLossProb = 0f,
            in SortieEconomyAudit audit = default)
        {
            if (!EconomyConfig.Enabled || hq == null)
            {
                return;
            }
            FactionWallet w = GetOrCreate(hq);
            w.UnfundedBlocks++;
            w.LastDecision = new LastDecisionSnapshot
            {
                Valid = true,
                Time = Time.timeSinceLevelLoad,
                RequestId = requestId,
                Role = role,
                TargetValue = targetValue,
                EstimatedLossProb = estimatedLossProb,
                Blocked = true,
                CheapestBlockedCost = cheapestNeededCost,
                Audit = audit,
            };
            // Throttle identical consecutive block events in the ledger to avoid flooding every 5 s tick.
            bool repeat = w.Events.Count > 0 && w.Events[w.Events.Count - 1].Kind == EconomyEventKind.Block
                && (Time.timeSinceLevelLoad - w.Events[w.Events.Count - 1].Time) < 25f;
            if (!repeat)
            {
                string roleTag = role != MissionType.None ? $"{MissionTypes.Name(role)} #{requestId}" : "Sortie";
                PushEvent(w, EconomyEventKind.Block, "BLOCK",
                    $"{roleTag} blocked (cheapest ${cheapestNeededCost:F1}M; cash:{audit.BlockedCash} rsv:{audit.BlockedReserve} cap:{audit.BlockedHullCap} sav:{audit.BlockedSavings})",
                    0f);
            }
            if (w.Posture == BudgetPosture.Austerity)
            {
                return; // In Austerity, let the wallet recover naturally instead of locking routine free-surplus munitions behind a hull savings target.
            }
            double now = Time.timeSinceLevelLoad;
            float maxGap = Math.Max(60f, w.LastAiSlots * 10f);
            if (cheapestNeededCost > w.Balance && cheapestNeededCost <= w.Balance + maxGap && now >= w.SavingsExpiresAt)
            {
                w.SavingsTarget = cheapestNeededCost;
                w.SavingsExpiresAt = now + 90.0;
            }
        }

        private static void DecrementActiveName(FactionWallet w, AircraftDefinition def)
        {
            if (def == null) return;
            string key = def.unitName;
            if (w.ActiveOwnedByName.TryGetValue(key, out int c))
            {
                if (c <= 1) w.ActiveOwnedByName.Remove(key);
                else w.ActiveOwnedByName[key] = c - 1;
            }
        }

        public static WalletSnapshot Snapshot(FactionHQ hq)
        {
            var snap = new WalletSnapshot { Enabled = EconomyConfig.Enabled };
            if (hq == null)
            {
                return snap;
            }
            snap.FactionFunds = hq.factionFunds;
            if (!EconomyConfig.Enabled)
            {
                return snap;
            }
            FactionWallet w = GetOrCreate(hq);
            UpdatePosture(hq, w);
            double now = Time.timeSinceLevelLoad;
            snap.StartingBalance = w.StartingBalance;
            snap.Balance = w.Balance;
            snap.AiSlots = w.LastAiSlots;
            snap.CombatAiSlots = w.LastCombatSlots;
            snap.LogisticsAiSlots = w.LastLogisticsSlots;
            snap.TotalAiSlots = w.LastTotalSlots;
            snap.OperatingReserve = EconomyEvaluator.ComputeOperatingReserve(w.LastAiSlots);
            snap.AvgSortieCost = w.AvgSortieCost;
            snap.RegularIncome = hq.regularIncome;
            snap.HumanCount = hq.factionPlayers != null ? hq.factionPlayers.Count : 0;
            snap.Posture = w.Posture;
            snap.Inventory = w.LastInventory;
            snap.Mission = w.LastMission;
            snap.HullScarcity = w.LastHullScarcity;
            snap.EffectivePostureRatio = w.LastEffectiveRatio;
            snap.PhaseScale = w.LastPhaseScale;
            EconomyContext ctxSnap = BuildContext(w);
            snap.StrategicAlrMult = EconomyRiskPolicy.StrategicAlrMultiplier(in ctxSnap, MissionType.Strike);
            snap.PoolDefenceShift = EconomyRiskPolicy.PoolDefenceShift(in ctxSnap);
            snap.SavingsTarget = w.SavingsTarget;
            snap.SavingsExpiresIn = w.SavingsTarget > 0f && w.SavingsExpiresAt > now ? (float)(w.SavingsExpiresAt - now) : 0f;
            snap.TotalIncomeDistribute = w.TotalIncomeDistribute;
            snap.TotalIncomeKills = w.TotalIncomeKills;
            snap.IncomeKillsAir = w.IncomeKillsAir;
            snap.IncomeKillsGround = w.IncomeKillsGround;
            snap.IncomeKillsShip = w.IncomeKillsShip;
            snap.IncomeKillsMissile = w.IncomeKillsMissile;
            snap.IncomeKillsFromSorties = w.IncomeKillsFromSorties;
            snap.IncomeKillsFromSurface = w.IncomeKillsFromSurface;
            snap.CountKillsAir = w.CountKillsAir;
            snap.CountKillsGround = w.CountKillsGround;
            snap.CountKillsShip = w.CountKillsShip;
            snap.CountKillsMissile = w.CountKillsMissile;
            snap.TotalIncomeRefunds = w.TotalIncomeRefunds;
            snap.TotalSpentHulls = w.TotalSpentHulls;
            snap.TotalSpentWeapons = w.TotalSpentWeapons;
            snap.OwnedAirborneTotal = w.ActiveOwnedIds.Count;
            snap.PurchasedHullsCount = w.PurchasedHullsCount;
            snap.LostOwnedHullsCount = w.LostOwnedHullsCount;
            snap.UnfundedBlocks = w.UnfundedBlocks;
            snap.FreeSurplusSorties = w.FreeSurplusSorties;
            snap.OwnedReuseSorties = w.OwnedReuseSorties;
            snap.DistributeTicks = w.DistributeTicks;
            snap.LastDistributeShare = w.LastDistributeShare;
            snap.LastDistributeHumans = w.LastDistributeHumans;
            snap.LastDistributeHumanPerPlayer = w.LastDistributeHumanPerPlayer;
            snap.KillRewardCount = w.KillRewardCount;
            snap.RefundCount = w.RefundCount;
            snap.PostureTransitions = w.PostureTransitions;
            snap.LastDecision = w.LastDecision;
            int avail = 0;
            foreach (var kv in w.OwnedAvailable)
            {
                avail += kv.Value;
            }
            snap.OwnedAvailableTotal = avail;

            // Compute 5-minute rolling net cashflow ($/min).
            double windowSec = 300.0;
            double cutoff = now - windowSec;
            float net = 0f;
            double oldest = now;
            for (int i = 0; i < w.Cashflow.Count; i++)
            {
                ref readonly CashflowSample s = ref w.Cashflow[i];
                if (s.Time >= cutoff)
                {
                    net += s.Delta;
                    if (s.Time < oldest) oldest = s.Time;
                }
            }
            double spanMin = Math.Max(0.5, Math.Min(windowSec, now - oldest) / 60.0);
            snap.RollingNetPerMin = (float)(net / spanMin);
            return snap;
        }

        public static void CopyEvents(FactionHQ hq, List<EconomyEvent> dest)
        {
            dest.Clear();
            if (hq == null || !Wallets.TryGetValue(hq, out FactionWallet w))
            {
                return;
            }
            for (int i = w.Events.Count - 1; i >= 0; i--)
            {
                dest.Add(w.Events[i]);
            }
        }

        public static void CopyAirframeStats(FactionHQ hq, List<AirframeEconRow> dest)
        {
            dest.Clear();
            if (hq == null || !Wallets.TryGetValue(hq, out FactionWallet w))
            {
                return;
            }
            var readyByName = new Dictionary<string, int>(w.OwnedAvailable.Count);
            foreach (var kv in w.OwnedAvailable)
            {
                string key = kv.Key != null ? kv.Key.unitName : "Unknown";
                readyByName[key] = readyByName.TryGetValue(key, out int c) ? c + kv.Value : kv.Value;
            }
            foreach (var kv in w.ByAirframe)
            {
                string name = kv.Key;
                AirframeEconStats st = kv.Value;
                float avgDur = st.CompletedSorties > 0 ? st.TotalDurationSec / st.CompletedSorties : 0f;
                dest.Add(new AirframeEconRow
                {
                    Name = name,
                    FreeSorties = st.FreeSorties,
                    ReuseSorties = st.ReuseSorties,
                    BoughtSorties = st.BoughtSorties,
                    SpentHulls = st.SpentHulls,
                    SpentWeapons = st.SpentWeapons,
                    Refunds = st.Refunds,
                    LostHullValue = st.LostHullValue,
                    KillRevenue = st.KillRevenue,
                    KillsTotal = st.KillsTotal,
                    AvgDurationSec = avgDur,
                    OwnedReady = readyByName.TryGetValue(name, out int rdy) ? rdy : 0,
                    OwnedAirborne = w.ActiveOwnedByName.TryGetValue(name, out int air) ? air : 0,
                    LostOwned = st.LostOwned,
                });
            }
            dest.Sort((a, b) => (b.SpentHulls + b.SpentWeapons).CompareTo(a.SpentHulls + a.SpentWeapons));
        }

        private static SortieEconSnapshot BuildSortieSnapshot(SortieEconRecord rec, double now)
        {
            double endT = rec.Outcome == SortieEconOutcome.Active || double.IsNaN(rec.EndTime) ? now : rec.EndTime;
            float dur = (float)Math.Max(0.0, endT - rec.SpawnTime);
            float netWpn = SortieEconMetrics.NetWeaponsCost(rec.WeaponsCost, rec.WeaponsRefund);
            float cost = SortieEconMetrics.OperatingCost(rec.Outcome, rec.HullReplacementValue, rec.WeaponsCost, rec.WeaponsRefund);
            float totalRev = rec.KillRevenue;
            return new SortieEconSnapshot
            {
                UnitId = rec.UnitId,
                UnitName = rec.UnitName,
                Role = rec.Role,
                SpawnRole = rec.SpawnRole,
                NeverAssigned = rec.NeverAssigned,
                RequestId = rec.RequestId,
                Source = rec.Source,
                UsesDirectorOwnedHull = rec.UsesDirectorOwnedHull,
                IsSupport = rec.IsSupport,
                Outcome = rec.Outcome,
                LostOwnedHull = rec.LostOwnedHull,
                SpawnTime = rec.SpawnTime,
                DurationSec = dur,
                HullCost = rec.HullCost,
                HullReplacementValue = rec.HullReplacementValue,
                WeaponsCost = rec.WeaponsCost,
                WeaponsRefund = rec.WeaponsRefund,
                NetWeaponsCost = netWpn,
                HullLoss = SortieEconMetrics.HullLoss(rec.Outcome, rec.HullReplacementValue),
                OperatingCost = cost,
                KillRevenue = rec.KillRevenue,
                OtherRevenue = 0f,
                TotalRevenue = totalRev,
                DestroyedValue = rec.DestroyedValue,
                NetProfit = totalRev - cost,
                RevPerMin = SortieEconMetrics.RevenuePerMinute(totalRev, dur),
                Roi = SortieEconMetrics.RoiRatio(totalRev, cost),
                IsWarmup = SortieEconMetrics.IsWarmup(rec.Outcome, dur),
                KillsAir = rec.KillsAir,
                KillsGround = rec.KillsGround,
                KillsShip = rec.KillsShip,
                KillsMissile = rec.KillsMissile,
            };
        }

        /// <summary>Copies snapshots of all tracked active and recent completed sorties for <paramref name="hq"/> (newest first).</summary>
        public static void CopySorties(FactionHQ hq, List<SortieEconSnapshot> dest)
        {
            dest.Clear();
            double now = Time.timeSinceLevelLoad;
            if (hq != null && Wallets.TryGetValue(hq, out FactionWallet w))
            {
                for (int i = w.SortieHistory.Count - 1; i >= 0; i--)
                {
                    dest.Add(BuildSortieSnapshot(w.SortieHistory[i], now));
                }
            }
            List<SortieEconRecord> players = PlayerSorties.Of(hq);
            if (players != null && players.Count > 0)
            {
                for (int i = players.Count - 1; i >= 0; i--)
                {
                    dest.Add(BuildSortieSnapshot(players[i], now));
                }
                dest.Sort((a, b) => b.SpawnTime.CompareTo(a.SpawnTime));
            }
        }

        /// <summary>Looks up a single sortie's live economic snapshot by aircraft <paramref name="unitId"/>.</summary>
        public static bool TryGetSortie(FactionHQ hq, uint unitId, out SortieEconSnapshot snap)
        {
            snap = default;
            if (hq == null || unitId == 0 || !Wallets.TryGetValue(hq, out FactionWallet w))
            {
                return false;
            }
            if (!w.SortiesById.TryGetValue(unitId, out SortieEconRecord rec))
            {
                return false;
            }
            snap = BuildSortieSnapshot(rec, Time.timeSinceLevelLoad);
            return true;
        }

        /// <summary>Computes per-role sortie profitability rollups across all tracked sorties for <paramref name="hq"/>, the players' in one row on top.</summary>
        public static void CopyRoleRollups(FactionHQ hq, List<RoleEconRow> dest)
        {
            dest.Clear();
            List<SortieEconRecord> bots = hq != null && Wallets.TryGetValue(hq, out FactionWallet w) ? w.SortieHistory : null;
            List<SortieEconRecord> players = PlayerSorties.Of(hq);
            int botCount = bots != null ? bots.Count : 0;
            int total = botCount + (players != null ? players.Count : 0);
            if (total == 0)
            {
                return;
            }
            double now = Time.timeSinceLevelLoad;
            var byRole = new Dictionary<int, RoleEconRow>();
            for (int i = 0; i < total; i++)
            {
                SortieEconRecord rec = i < botCount ? bots[i] : players[i - botCount];
                SortieEconSnapshot s = BuildSortieSnapshot(rec, now);
                // Transports and sorties without a task have no role of their own: a row each.
                bool isPlayer = rec.Source == SortieHullSource.Player;
                int key = isPlayer ? -3 : rec.NeverAssigned ? -1 : rec.IsTransport ? -2 : (int)rec.Role;
                if (!byRole.TryGetValue(key, out RoleEconRow row))
                {
                    row.Role = key < 0 ? MissionType.None : rec.Role;
                    row.NeverAssigned = rec.NeverAssigned;
                    row.IsPlayer = isPlayer;
                    row.IsSupport = !rec.NeverAssigned && rec.IsSupport;
                }
                row.HullInvestment += s.HullCost;
                row.TotalKills += s.TotalKills;
                if (rec.Outcome == SortieEconOutcome.Active)
                {
                    row.ActiveCount++;
                }
                else
                {
                    row.CompletedCount++;
                    row.LostCount += rec.Outcome == SortieEconOutcome.Lost ? 1 : 0;
                    row.AvgDurationSec += s.DurationSec; // the sum until the loop below
                    row.HullLoss += s.HullLoss;
                    row.OperatingCost += s.OperatingCost;
                    row.TotalRevenue += s.TotalRevenue;
                }
                byRole[key] = row;
            }
            foreach (var kv in byRole)
            {
                RoleEconRow row = kv.Value;
                row.CostPerMin = SortieEconMetrics.CostPerMinute(row.OperatingCost, row.AvgDurationSec);
                row.AvgDurationSec = row.CompletedCount > 0 ? row.AvgDurationSec / row.CompletedCount : 0f;
                row.NetProfit = row.TotalRevenue - row.OperatingCost;
                row.Roi = SortieEconMetrics.RoiRatio(row.TotalRevenue, row.OperatingCost);
                dest.Add(row);
            }
            dest.Sort((a, b) => a.IsPlayer != b.IsPlayer ? (a.IsPlayer ? -1 : 1) : b.NetProfit.CompareTo(a.NetProfit));
        }

        public static void CopyOwnedSummary(FactionHQ hq, List<(string Name, int Available, int Airborne)> dest)
        {
            dest.Clear();
            if (hq == null || !Wallets.TryGetValue(hq, out FactionWallet w))
            {
                return;
            }
            var seen = new HashSet<string>();
            foreach (var kv in w.OwnedAvailable)
            {
                string name = kv.Key != null ? kv.Key.unitName : "Unknown";
                int air = w.ActiveOwnedByName.TryGetValue(name, out int a) ? a : 0;
                dest.Add((name, kv.Value, air));
                seen.Add(name);
            }
            foreach (var kv in w.ActiveOwnedByName)
            {
                if (!seen.Contains(kv.Key))
                {
                    dest.Add((kv.Key, 0, kv.Value));
                }
            }
        }
    }
}

using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class EconomyTests
    {
        [Theory]
        // Boscali Remnants (tracker #94): Primeva has no money, Boscali $4976M; the join allowance alone made both rich.
        [InlineData(13f, 406.4f, 1f, 0f, 260f)]
        [InlineData(13f, 494f, 1f, 4976f, 4976f)]
        // A treasury that covers the allowances changes nothing (Cold Front, 11 slots).
        [InlineData(11f, 55.9f, 1f, 1032.5f, 614.9f)]
        // Overdrawn by the allowances of joining players.
        [InlineData(13f, 406.4f, 1f, -812.8f, 260f)]
        // The minimum never pays more than the allowance and the multiplier ask for.
        [InlineData(13f, 5f, 1f, 0f, 65f)]
        [InlineData(13f, 406.4f, 0f, 4976f, 0f)]
        // No allowance in the mission: $20M per slot.
        [InlineData(13f, 0f, 1f, 1000f, 260f)]
        public void StartingBalance_IsLimitedByTheTreasury(float slots, float allowance, float multiplier, float funds, float expected)
        {
            Assert.Equal(expected, EconomyEvaluator.StartingBalance(slots, allowance, multiplier, funds), 1);
        }

        [Fact]
        public void DistributeShare_AiOnlyFaction_CapsExcessPoolAcrossSlots()
        {
            // AI-only faction (0 humans, 6 virtual AI slots): excess pool = (1000-500)*0.25 = 125 is split across 6 slots
            // rather than multiplied 6x by 0.5x. regPerSlot = 5, excessPerSlot = 125/6 -> total = 6*5 + 125 = 155.
            DistributeResult r = EconomyEvaluator.DistributeShare(
                factionFunds: 1000f,
                excessThreshold: 500f,
                excessPct: 0.25f,
                regularIncome: 10f,
                bonusIncome: 0f,
                humanPlayers: 0,
                virtualAiSlots: 6f,
                protectHumans: true);

            Assert.Equal(0f, r.HumanPerPlayer, 3);
            Assert.Equal(0f, r.HumanTotal, 3);
            Assert.Equal(155f, r.DirectorShare, 3);
            Assert.Equal(155f, r.TotalDeducted, 3);
        }

        [Fact]
        public void DistributeShare_MixedFaction_HealthyFunds_SplitsExcessPoolFairly()
        {
            DistributeResult r = EconomyEvaluator.DistributeShare(
                factionFunds: 1000f,
                excessThreshold: 500f,
                excessPct: 0.25f,
                regularIncome: 10f,
                bonusIncome: 0f,
                humanPlayers: 2,
                virtualAiSlots: 4f,
                protectHumans: true);

            // totalRecipients = 6 (> 2) -> excessPerSlot = 125/6 = 20.8333, perSlot = 25.8333
            // humans get 2*25.8333 = 51.6667, Director gets 4*25.8333 = 103.3333, total = 155
            Assert.Equal(25.8333f, r.HumanPerPlayer, 3);
            Assert.Equal(51.6667f, r.HumanTotal, 3);
            Assert.Equal(103.3333f, r.DirectorShare, 3);
            Assert.Equal(155f, r.TotalDeducted, 3);
        }

        [Fact]
        public void DistributeShare_MixedFaction_LowFunds_ProtectHumansKeepsTreasuryFloor()
        {
            // 2 humans with regularIncome=10 -> humanFloor = 2 * 10 * 5 = 100M.
            // With factionFunds=115M: humans get full 10M (5 each), leaving 105M -> 5M above 100M floor goes to Director.
            DistributeResult r = EconomyEvaluator.DistributeShare(
                factionFunds: 115f,
                excessThreshold: 500f,
                excessPct: 0.25f,
                regularIncome: 10f,
                bonusIncome: 0f,
                humanPlayers: 2,
                virtualAiSlots: 4f,
                protectHumans: true);

            Assert.Equal(5f, r.HumanPerPlayer, 3);
            Assert.Equal(10f, r.HumanTotal, 3);
            Assert.Equal(5f, r.DirectorShare, 3);
            Assert.Equal(15f, r.TotalDeducted, 3);

            // At factionFunds=55M (below humanFloor=100M): humans still get full 10M, Director gets 0M.
            DistributeResult tight = EconomyEvaluator.DistributeShare(
                factionFunds: 55f,
                excessThreshold: 500f,
                excessPct: 0.25f,
                regularIncome: 10f,
                bonusIncome: 0f,
                humanPlayers: 2,
                virtualAiSlots: 4f,
                protectHumans: true);

            Assert.Equal(5f, tight.HumanPerPlayer, 3);
            Assert.Equal(10f, tight.HumanTotal, 3);
            Assert.Equal(0f, tight.DirectorShare, 3);
            Assert.Equal(10f, tight.TotalDeducted, 3);
        }

        [Fact]
        public void DistributeShare_MixedFaction_LowFunds_ProportionalWhenUnprotected()
        {
            DistributeResult r = EconomyEvaluator.DistributeShare(
                factionFunds: 15f,
                excessThreshold: 500f,
                excessPct: 0.25f,
                regularIncome: 10f,
                bonusIncome: 0f,
                humanPlayers: 2,
                virtualAiSlots: 4f,
                protectHumans: false);

            Assert.Equal(2.5f, r.HumanPerPlayer, 3);
            Assert.Equal(5f, r.HumanTotal, 3);
            Assert.Equal(10f, r.DirectorShare, 3);
            Assert.Equal(15f, r.TotalDeducted, 3);
        }

        [Fact]
        public void ComputeKillReward_MatchesVanillaPilotShareAfterTax()
        {
            // Target total value = 100 (sqrt = 10), damage share = 1.0, killReward = 1.0, tax = 0.2 -> pilot share = 8.0
            float reward = EconomyEvaluator.ComputeKillReward(80f, 15f, 5f, 1.0f, 1.0f, 0.2f);
            Assert.Equal(8.0f, reward, 3);

            // Below 1% damage threshold -> 0
            Assert.Equal(0f, EconomyEvaluator.ComputeKillReward(100f, 0f, 0f, 0.005f, 1.0f, 0.2f), 3);
        }

        [Fact]
        public void ComputePosture_HysteresisPreventsFlipFlop()
        {
            const float refCost = 40f;
            // Enter Austerity below 0.40 * 40 = 16
            Assert.Equal(BudgetPosture.Austerity, EconomyEvaluator.ComputePosture(15f, 1f, refCost, BudgetPosture.Balanced));
            // Stay Austerity at 20 (ratio 0.50 < 0.60 exit threshold)
            Assert.Equal(BudgetPosture.Austerity, EconomyEvaluator.ComputePosture(20f, 1f, refCost, BudgetPosture.Austerity));
            // Exit Austerity above 0.60 * 40 = 24 -> Frugal
            Assert.Equal(BudgetPosture.Frugal, EconomyEvaluator.ComputePosture(26f, 1f, refCost, BudgetPosture.Austerity));
            // Enter Flush above 2.50 * 40 = 100
            Assert.Equal(BudgetPosture.Flush, EconomyEvaluator.ComputePosture(105f, 1f, refCost, BudgetPosture.Balanced));
            // Stay Flush at 90 (ratio 2.25 >= 2.15 exit threshold)
            Assert.Equal(BudgetPosture.Flush, EconomyEvaluator.ComputePosture(90f, 1f, refCost, BudgetPosture.Flush));
        }

        [Fact]
        public void ComputePosture_MultiSlot_IsScaleInvariantAndPreventsFalseFlush()
        {
            const float refCost = 40f;
            // Cold Front start: 16 slots, $895M ($55.9M/slot) -> Balanced, NOT Flush.
            Assert.Equal(BudgetPosture.Balanced, EconomyEvaluator.ComputePosture(895f, 16f, refCost, BudgetPosture.Balanced));
            // 16 slots with $400M ($25M/slot) -> Frugal, NOT Flush.
            Assert.Equal(BudgetPosture.Frugal, EconomyEvaluator.ComputePosture(400f, 16f, refCost, BudgetPosture.Balanced));
            // 16 slots with $171M ($10.7M/slot) -> Austerity, even if refCost tried to dip to $15M.
            Assert.Equal(BudgetPosture.Austerity, EconomyEvaluator.ComputePosture(171f, 16f, 15f, BudgetPosture.Balanced));
            // 16 slots with $1700M ($106.25M/slot) -> Flush.
            Assert.Equal(BudgetPosture.Flush, EconomyEvaluator.ComputePosture(1700f, 16f, refCost, BudgetPosture.Balanced));
        }

        [Fact]
        public void CanAfford_OperatingReserve_BlocksHullPurchaseButAllowsFreeSurplusWeapons()
        {
            var ctx = new EconomyContext
            {
                Enabled = true,
                Balance = 60f,
                AiSlots = 16f,
                OperatingReserve = EconomyEvaluator.ComputeOperatingReserve(16f), // 80M
                Posture = BudgetPosture.Frugal,
                FrugalityStrength = 1f,
            };
            var freeSurplusStrike = new SortieCost { HullPurchaseCost = 0f, HullReplacementValue = 60f, LoadoutCost = 8f };
            var hullPurchase = new SortieCost { HullPurchaseCost = 22f, HullReplacementValue = 22f, LoadoutCost = 3f };

            // Weapon-only sortie on free surplus is NEVER blocked by OperatingReserve.
            Assert.True(EconomyEvaluator.CanAfford(in ctx, in freeSurplusStrike, MissionType.Strike, 50f));
            // Fresh hull purchase is blocked because 60 - 25 = 35 < 80 OperatingReserve.
            Assert.False(EconomyEvaluator.CanAfford(in ctx, in hullPurchase, MissionType.Strike, 50f));
        }

        [Fact]
        public void CanAfford_PostureHullCaps_BlockLuxuryHullsInFrugalAndAusterity()
        {
            // 16 slots in Frugal ($400M = $25M/slot): maxHull = min(140, max(31.25, 35)) = 35M.
            var frugal16 = new EconomyContext
            {
                Enabled = true,
                Balance = 400f,
                AiSlots = 16f,
                OperatingReserve = 80f,
                Posture = BudgetPosture.Frugal,
                FrugalityStrength = 1f,
            };
            var compass = new SortieCost { HullPurchaseCost = 22f, HullReplacementValue = 22f, LoadoutCost = 4f };
            var ifrit = new SortieCost { HullPurchaseCost = 126f, HullReplacementValue = 126f, LoadoutCost = 8f };

            Assert.True(EconomyEvaluator.CanAfford(in frugal16, in compass, MissionType.Strike, 50f));
            Assert.False(EconomyEvaluator.CanAfford(in frugal16, in ifrit, MissionType.Strike, 50f));

            // 16 slots in Balanced ($895M = $55.9M/slot): maxHull = min(402.75, 111.8) = 111.8M -> Vortex ($90M) ok, Medusa ($145M) blocked.
            var balanced16 = new EconomyContext
            {
                Enabled = true,
                Balance = 895f,
                AiSlots = 16f,
                OperatingReserve = 80f,
                Posture = BudgetPosture.Balanced,
                FrugalityStrength = 1f,
            };
            var vortex = new SortieCost { HullPurchaseCost = 90f, HullReplacementValue = 90f, LoadoutCost = 6f };
            var medusa = new SortieCost { HullPurchaseCost = 145f, HullReplacementValue = 145f, LoadoutCost = 14f };
            var darkreach = new SortieCost { HullPurchaseCost = 225f, HullReplacementValue = 225f, LoadoutCost = 20f };

            Assert.True(EconomyEvaluator.CanAfford(in balanced16, in vortex, MissionType.Cap, 70f));
            // Singleton force-multiplier AWACS/SOJ (Medusa $145M) is allowed up to 35% of balance ($313M), while luxury bombers are capped.
            Assert.True(EconomyEvaluator.CanAfford(in balanced16, in medusa, MissionType.Awacs, 90f));
            Assert.False(EconomyEvaluator.CanAfford(in balanced16, in darkreach, MissionType.Strike, 90f));

            // Austerity: blocks routine hull purchase even if above reserve; allows cheap (<=25M) urgent defense only.
            var austerity = new EconomyContext
            {
                Enabled = true,
                Balance = 120f,
                AiSlots = 16f,
                OperatingReserve = 80f,
                Posture = BudgetPosture.Austerity,
                FrugalityStrength = 1f,
            };
            Assert.False(EconomyEvaluator.CanAfford(in austerity, in compass, MissionType.Strike, 50f));
            Assert.True(EconomyEvaluator.CanAfford(in austerity, in compass, MissionType.Intercept, 70f));
            Assert.False(EconomyEvaluator.CanAfford(in austerity, in vortex, MissionType.Intercept, 90f));
        }

        [Fact]
        public void CostEffectivenessFactor_LargeClusterCapped_FreeSurplusBeatsFreshPurchase()
        {
            var balanced = new EconomyContext
            {
                Enabled = true,
                Balance = 895f,
                AiSlots = 16f,
                OperatingReserve = 80f,
                Posture = BudgetPosture.Balanced,
                FrugalityStrength = 1f,
                AttritionWeight = 0.35f,
            };
            var freeSurplus = new SortieCost { HullPurchaseCost = 0f, HullReplacementValue = 65f, LoadoutCost = 6f };
            var boughtIfrit = new SortieCost { HullPurchaseCost = 126f, HullReplacementValue = 126f, LoadoutCost = 8f };

            // Even against a $400M base cluster, free surplus must strongly outscore buying a $126M hull.
            float freeFactor = EconomyEvaluator.CostEffectivenessFactor(in freeSurplus, targetValue: 400f, estimatedLossProb: 0.25f, in balanced, MissionType.Strike, usesDirectorOwnedHull: false);
            float buyFactor = EconomyEvaluator.CostEffectivenessFactor(in boughtIfrit, targetValue: 400f, estimatedLossProb: 0.25f, in balanced, MissionType.Strike, usesDirectorOwnedHull: true);

            Assert.True(freeFactor > buyFactor * 1.8f, $"Expected free surplus ({freeFactor:F2}) to clearly beat buying a $126M hull ({buyFactor:F2}) even on a $400M cluster.");
        }

        [Fact]
        public void CanAfford_SavingsProtectedForRoutineStrike_AllowedForIntercept()
        {
            var ctx = new EconomyContext
            {
                Enabled = true,
                Balance = 60f,
                ReservedSavings = 50f,
                Posture = BudgetPosture.Frugal,
                FrugalityStrength = 1f,
            };
            var cost = new SortieCost { HullPurchaseCost = 0f, HullReplacementValue = 60f, LoadoutCost = 15f };

            // Routine strike (priority 40) would drop balance from 60 to 45 (< 50 reserved) -> blocked
            Assert.False(EconomyEvaluator.CanAfford(in ctx, in cost, MissionType.Strike, 40f));
            // Urgent intercept may spend from savings -> allowed
            Assert.True(EconomyEvaluator.CanAfford(in ctx, in cost, MissionType.Intercept, 40f));
        }

        [Fact]
        public void CostEffectivenessFactor_PenalizesOverkillOnCheapTarget_AndRewardsOwnedReuse()
        {
            var frugal = new EconomyContext
            {
                Enabled = true,
                Balance = 60f,
                Posture = BudgetPosture.Frugal,
                FrugalityStrength = 1f,
                AttritionWeight = 0.35f,
            };

            var cheapCas = new SortieCost { HullPurchaseCost = 0f, HullReplacementValue = 20f, LoadoutCost = 2f };
            var heavyBomber = new SortieCost { HullPurchaseCost = 120f, HullReplacementValue = 120f, LoadoutCost = 25f };

            float cheapFactor = EconomyEvaluator.CostEffectivenessFactor(in cheapCas, targetValue: 10f, estimatedLossProb: 0.20f, in frugal, MissionType.Strike, usesDirectorOwnedHull: false);
            float heavyFactor = EconomyEvaluator.CostEffectivenessFactor(in heavyBomber, targetValue: 10f, estimatedLossProb: 0.20f, in frugal, MissionType.Strike, usesDirectorOwnedHull: true);
            float ownedReuseFactor = EconomyEvaluator.CostEffectivenessFactor(in cheapCas, targetValue: 10f, estimatedLossProb: 0.20f, in frugal, MissionType.Strike, usesDirectorOwnedHull: true);

            Assert.True(cheapFactor > heavyFactor * 2f, $"Expected cheap CAS ({cheapFactor:F2}) to strongly beat heavy bomber purchase ({heavyFactor:F2}) on a $10M target.");
            Assert.True(ownedReuseFactor > cheapFactor, "Expected reusing an already-owned Director hull to get a reuse bonus.");
        }

        [Fact]
        public void SortieChoice_FiltersUnaffordableAndReportsBlockedByFunds()
        {
            var demands = new List<SortieDemand>
            {
                new SortieDemand
                {
                    RequestId = 1,
                    Role = MissionType.Strike,
                    Count = 1,
                    Target = new XZ(20000, 0),
                    Priority = 50f,
                    TargetValue = 40f,
                    EstimatedLossProb = 0.15f,
                }
            };
            var cap = new Capability { AgStores = 4, AgRange = 15000f, PoweredCasAgStores = 4 };
            var options = new List<SortieOption>
            {
                new SortieOption
                {
                    Type = 0,
                    Loadout = 0,
                    Airbase = 0,
                    AirbasePos = new XZ(0, 0),
                    Cap = cap,
                    Cost = new SortieCost { HullPurchaseCost = 60f, HullReplacementValue = 60f, LoadoutCost = 10f },
                    UsesDirectorOwnedHull = true,
                }
            };

            var broke = new EconomyContext
            {
                Enabled = true,
                Balance = 25f,
                Posture = BudgetPosture.Austerity,
                FrugalityStrength = 1f,
            };

            bool ok = SortieChoice.Choose(demands, options, 50000f, out _, out _, out _, out _,
                out bool blockedByFunds, out float cheapestUnfunded, economy: broke);

            Assert.False(ok);
            Assert.True(blockedByFunds);
            Assert.Equal(70f, cheapestUnfunded, 3);
        }

        [Fact]
        public void SortieChoice_FrugalPosturePrefersCheapCostEffectiveOptionOverOverkill()
        {
            var demands = new List<SortieDemand>
            {
                new SortieDemand
                {
                    RequestId = 2,
                    Role = MissionType.Strike,
                    Count = 1,
                    Target = new XZ(15000, 0),
                    Priority = 50f,
                    TargetValue = 12f,
                    EstimatedLossProb = 0.20f,
                }
            };
            var cheapCap = new Capability { AgStores = 4, AgRange = 10000f, PoweredCasAgStores = 4 };
            var overkillCap = new Capability { AgStores = 6, AgRange = 12000f, PoweredCasAgStores = 6 };
            var options = new List<SortieOption>
            {
                new SortieOption
                {
                    Type = 0,
                    Loadout = 0,
                    Airbase = 0,
                    AirbasePos = new XZ(0, 0),
                    Cap = overkillCap,
                    Cost = new SortieCost { HullPurchaseCost = 90f, HullReplacementValue = 90f, LoadoutCost = 22f },
                    UsesDirectorOwnedHull = true,
                },
                new SortieOption
                {
                    Type = 1,
                    Loadout = 1,
                    Airbase = 0,
                    AirbasePos = new XZ(0, 0),
                    Cap = cheapCap,
                    Cost = new SortieCost { HullPurchaseCost = 0f, HullReplacementValue = 20f, LoadoutCost = 2f },
                    UsesDirectorOwnedHull = false,
                }
            };

            var frugal = new EconomyContext
            {
                Enabled = true,
                Balance = 150f,
                Posture = BudgetPosture.Frugal,
                FrugalityStrength = 1f,
                AttritionWeight = 0.35f,
            };
            var strictArgmax = LoadoutTuning.Default;
            strictArgmax.TopK = 1;

            bool ok = SortieChoice.Choose(demands, options, 50000f, out _, out int pickedOption, out _, out _,
                loadoutTuning: strictArgmax, economy: frugal);

            Assert.True(ok);
            Assert.Equal(1, pickedOption);
        }

        [Fact]
        public void MountCostFactor_BiasesAgainstExpensiveMountsWhenFrugal()
        {
            float flush = EconomyEvaluator.MountCostFactor(20f, BudgetPosture.Flush, 1f);
            float frugalCheap = EconomyEvaluator.MountCostFactor(1f, BudgetPosture.Frugal, 1f);
            float frugalExpensive = EconomyEvaluator.MountCostFactor(20f, BudgetPosture.Frugal, 1f);

            Assert.Equal(1f, flush, 3);
            Assert.True(frugalCheap > frugalExpensive);
            Assert.True(frugalExpensive >= 0.35f);
        }

        [Fact]
        public void CheckAffordability_ReturnsExactBlockReasonsAndSortieAuditCounts()
        {
            var frugal16 = new EconomyContext
            {
                Enabled = true,
                Balance = 110f,
                AiSlots = 16f,
                OperatingReserve = 80f,
                ReservedSavings = 105f,
                Posture = BudgetPosture.Frugal,
                FrugalityStrength = 1f,
            };

            var tooExpensiveCash = new SortieCost { HullPurchaseCost = 126f, HullReplacementValue = 126f, LoadoutCost = 8f };
            var breachesReserve = new SortieCost { HullPurchaseCost = 30f, HullReplacementValue = 30f, LoadoutCost = 5f };
            var exceedsHullCap = new SortieCost { HullPurchaseCost = 65f, HullReplacementValue = 65f, LoadoutCost = 5f };
            var breachesSavings = new SortieCost { HullPurchaseCost = 0f, HullReplacementValue = 40f, LoadoutCost = 10f };
            var affordableCheap = new SortieCost { HullPurchaseCost = 0f, HullReplacementValue = 20f, LoadoutCost = 1.5f };

            Assert.Equal(AffordabilityBlockReason.Cash, EconomyEvaluator.CheckAffordability(in frugal16, in tooExpensiveCash, MissionType.Strike, 50f));
            Assert.Equal(AffordabilityBlockReason.OperatingReserve, EconomyEvaluator.CheckAffordability(in frugal16, in breachesReserve, MissionType.Strike, 50f));
            Assert.Equal(AffordabilityBlockReason.Savings, EconomyEvaluator.CheckAffordability(in frugal16, in breachesSavings, MissionType.Strike, 50f));
            Assert.Equal(AffordabilityBlockReason.None, EconomyEvaluator.CheckAffordability(in frugal16, in affordableCheap, MissionType.Strike, 50f));

            // With plenty of cash above reserve, a $65M hull in Frugal hits PostureHullCap.
            var frugalRich = frugal16;
            frugalRich.Balance = 300f;
            frugalRich.ReservedSavings = 0f;
            Assert.Equal(AffordabilityBlockReason.PostureHullCap, EconomyEvaluator.CheckAffordability(in frugalRich, in exceedsHullCap, MissionType.Strike, 50f));

            // Verify SortieChoice.Choose populates SortieEconomyAudit accurately.
            var demands = new List<SortieDemand>
            {
                new SortieDemand { RequestId = 9, Role = MissionType.Strike, Count = 1, Target = new XZ(15000, 0), Priority = 50f, TargetValue = 40f, EstimatedLossProb = 0.15f }
            };
            var cap = new Capability { AgStores = 4, AgRange = 10000f, PoweredCasAgStores = 4 };
            var options = new List<SortieOption>
            {
                new SortieOption { Type = 0, Loadout = 0, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = cap, Cost = tooExpensiveCash, UsesDirectorOwnedHull = true },
                new SortieOption { Type = 1, Loadout = 1, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = cap, Cost = breachesReserve, UsesDirectorOwnedHull = true },
                new SortieOption { Type = 2, Loadout = 2, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = cap, Cost = breachesSavings, UsesDirectorOwnedHull = false },
                new SortieOption { Type = 3, Loadout = 3, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = cap, Cost = affordableCheap, UsesDirectorOwnedHull = false },
            };

            bool ok = SortieChoice.Choose(demands, options, 50000f, out _, out int picked, out _, out _,
                out bool blocked, out _, out SortieEconomyAudit audit, economy: frugal16);

            Assert.True(ok);
            Assert.False(blocked);
            Assert.Equal(3, picked);
            Assert.Equal(1, audit.AffordableOptions);
            Assert.Equal(1, audit.BlockedCash);
            Assert.Equal(1, audit.BlockedReserve);
            Assert.Equal(1, audit.BlockedSavings);
            Assert.True(audit.WinningRoiFactor > 0f);
        }

        [Fact]
        public void ShouldPreferPurchaseOverSurplus_TrueOnlyInFlushWithWeaponCushion()
        {
            var flushRich = new EconomyContext
            {
                Enabled = true,
                Balance = 1100f,
                AiSlots = 2f,
                OperatingReserve = 12f,
                Posture = BudgetPosture.Flush,
                FrugalityStrength = 1f,
                PreferPurchaseWhenFlush = true,
            };

            Assert.True(EconomyEvaluator.ShouldPreferPurchaseOverSurplus(in flushRich, 126f)); // Ifrit
            Assert.True(EconomyEvaluator.ShouldPreferPurchaseOverSurplus(in flushRich, 225f)); // Darkreach
            Assert.True(EconomyEvaluator.ShouldPreferPurchaseOverSurplus(in flushRich, 390f)); // Alkyon

            // Barely Flush ($150M, reserve $12M + $30M cushion = $42M): Ifrit ($126M) falls back to free surplus, cheap hull ($18M) buys.
            var flushTight = flushRich;
            flushTight.Balance = 150f;
            Assert.False(EconomyEvaluator.ShouldPreferPurchaseOverSurplus(in flushTight, 126f));
            Assert.True(EconomyEvaluator.ShouldPreferPurchaseOverSurplus(in flushTight, 18f));

            // Disabled via config flag or non-Flush posture -> false.
            var flushOptOut = flushRich;
            flushOptOut.PreferPurchaseWhenFlush = false;
            Assert.False(EconomyEvaluator.ShouldPreferPurchaseOverSurplus(in flushOptOut, 126f));

            var balanced = flushRich;
            balanced.Posture = BudgetPosture.Balanced;
            Assert.False(EconomyEvaluator.ShouldPreferPurchaseOverSurplus(in balanced, 126f));

            Assert.False(EconomyEvaluator.ShouldPreferPurchaseOverSurplus(EconomyContext.Disabled, 126f));
        }

        [Fact]
        public void FlushPosture_RemovesHeavyAirframeDoublePenalty_AllowsDarkreachAndAlkyon()
        {
            var flush = new EconomyContext
            {
                Enabled = true,
                Balance = 1100f,
                AiSlots = 2f,
                OperatingReserve = 12f,
                Posture = BudgetPosture.Flush,
                FrugalityStrength = 1f,
                AttritionWeight = 0.35f,
                PreferPurchaseWhenFlush = true,
            };

            var alkyonCost = new SortieCost { HullPurchaseCost = 390f, HullReplacementValue = 390f, LoadoutCost = 20f };
            var darkreachCost = new SortieCost { HullPurchaseCost = 225f, HullReplacementValue = 225f, LoadoutCost = 20f };
            var cheapFreeCost = new SortieCost { HullPurchaseCost = 0f, HullReplacementValue = 22f, LoadoutCost = 4f };

            float alkyonHvtRoi = EconomyEvaluator.CostEffectivenessFactor(in alkyonCost, targetValue: 120f, estimatedLossProb: 0.20f, in flush, MissionType.Strike, usesDirectorOwnedHull: true);
            float darkreachHvtRoi = EconomyEvaluator.CostEffectivenessFactor(in darkreachCost, targetValue: 120f, estimatedLossProb: 0.20f, in flush, MissionType.Strike, usesDirectorOwnedHull: true);
            float alkyonCheapTargetRoi = EconomyEvaluator.CostEffectivenessFactor(in alkyonCost, targetValue: 12f, estimatedLossProb: 0.20f, in flush, MissionType.Strike, usesDirectorOwnedHull: true);

            Assert.True(alkyonHvtRoi >= 0.90f, $"Expected Alkyon ROI on $120M target in Flush to be >= 0.90 (got {alkyonHvtRoi:F2}).");
            Assert.True(darkreachHvtRoi >= 0.95f, $"Expected Darkreach ROI on $120M target in Flush to be >= 0.95 (got {darkreachHvtRoi:F2}).");
            Assert.True(alkyonCheapTargetRoi < 0.65f, $"Expected Alkyon ROI on tiny $12M target to still be penalized (got {alkyonCheapTargetRoi:F2}).");

            // End-to-end SortieChoice with RoleTuning.Default (CostWeight = 0.30):
            // In Flush, CostWeight must not double-penalize Alkyon's RelativeCost = 5.5 on a fortified strike.
            var demands = new List<SortieDemand>
            {
                new SortieDemand
                {
                    RequestId = 42,
                    Role = MissionType.Strike,
                    Kind = StrikeKind.Fortified,
                    Count = 1,
                    Target = new XZ(35000, 0),
                    Priority = 75f,
                    TargetValue = 120f,
                    EstimatedLossProb = 0.20f,
                    Contested = true,
                }
            };
            var alkyonCap = new Capability { AgStores = 12, AgRange = 55000f, StandoffAgStores = 12, OverHorizonStores = 8, HeavyAgStores = 4 };
            var cheapCap = new Capability { AgStores = 4, AgRange = 12000f, PoweredCasAgStores = 4 };
            var options = new List<SortieOption>
            {
                new SortieOption
                {
                    Type = 0,
                    Loadout = 0,
                    Airbase = 0,
                    AirbasePos = new XZ(0, 0),
                    Cap = alkyonCap,
                    HasRoles = true,
                    Roles = new RoleWeights { DeepStrike = 0.95f, StrategicBomber = 0.90f, RelativeCost = 5.5f },
                    Cost = alkyonCost,
                    UsesDirectorOwnedHull = true,
                },
                new SortieOption
                {
                    Type = 1,
                    Loadout = 1,
                    Airbase = 0,
                    AirbasePos = new XZ(0, 0),
                    Cap = cheapCap,
                    HasRoles = true,
                    Roles = new RoleWeights { Attacker = 0.70f, StrikeFighter = 0.50f, RelativeCost = 0.4f },
                    Cost = cheapFreeCost,
                    UsesDirectorOwnedHull = false,
                }
            };

            var strictArgmax = LoadoutTuning.Default;
            strictArgmax.TopK = 1;
            bool ok = SortieChoice.Choose(demands, options, 50000f, out _, out int picked, out _, out _,
                roles: RoleTuning.Default, loadoutTuning: strictArgmax, economy: flush);

            Assert.True(ok);
            Assert.Equal(0, picked);
        }

        [Fact]
        public void FlushPosture_TuningValuesFavorFreshPurchase()
        {
            EconomyEvaluator.PostureTuning(BudgetPosture.Flush, out float roiK, out float freshBuyMult, out float mountK, out float reuseBonus);
            Assert.Equal(0.12f, roiK, 3);
            Assert.Equal(1.05f, freshBuyMult, 3);
            Assert.Equal(0f, mountK, 3);
            Assert.Equal(1.15f, reuseBonus, 3);
        }

        [Fact]
        public void SortieEconMetrics_AllPositiveKillRewardsPassLedgerFilter()
        {
            float pillboxReward = EconomyEvaluator.ComputeKillReward(1.3f, 0f, 0f, 1f, 1f, 0.25f);
            float mbtReward = EconomyEvaluator.ComputeKillReward(15.3f, 0f, 0f, 1f, 1f, 0.25f);
            Assert.True(SortieEconMetrics.ShouldLogKillEvent(KillCategory.Ground, pillboxReward));
            Assert.True(SortieEconMetrics.ShouldLogKillEvent(KillCategory.Ground, mbtReward));
            Assert.True(SortieEconMetrics.ShouldLogKillEvent(KillCategory.Ground, 0.10f));
            Assert.True(SortieEconMetrics.ShouldLogKillEvent(KillCategory.Missile, 0.48f));
            Assert.True(SortieEconMetrics.ShouldLogKillEvent(KillCategory.Missile, 1.50f));
            Assert.True(SortieEconMetrics.ShouldLogKillEvent(KillCategory.Air, 0.05f));
            Assert.True(SortieEconMetrics.ShouldLogKillEvent(KillCategory.Ship, 0.20f));
            Assert.False(SortieEconMetrics.ShouldLogKillEvent(KillCategory.Ground, 0f));
            Assert.False(SortieEconMetrics.ShouldLogKillEvent(KillCategory.Missile, -1f));
        }

        [Fact]
        public void KillSalvoEntry_CombinesSameKillerSameCategoryWithinWindowAndFormatsCompactly()
        {
            // Single kill preserves original format with share percentage.
            var single = new KillSalvoEntry(KillCategory.Air, "Ifrit #17", "Vortex", 1.0f, 100f);
            Assert.Equal("[AIR] Ifrit #17 -> Vortex (100%)", single.FormatSummary());

            // Same-type missile intercept salvo (e.g. Stratolance shooting down 6 AGM-48s).
            var msl = new KillSalvoEntry(KillCategory.Missile, "Stratolance", "AGM-48", 1.0f, 200f);
            for (int i = 1; i < 6; i++)
            {
                float t = 200f + i * 1.5f;
                Assert.True(msl.CanMerge(KillCategory.Missile, "Stratolance", t));
                msl.AddKill("AGM-48", t);
            }
            Assert.Equal(6, msl.KillCount);
            Assert.Equal("[MSL] Stratolance -> 6x AGM-48", msl.FormatSummary());

            // Mixed-type AGM salvo on ground convoy (2x T-9000, AeroSentry, +2).
            var gnd = new KillSalvoEntry(KillCategory.Ground, "Compass #42", "T-9000", 1.0f, 300f);
            Assert.True(gnd.CanMerge(KillCategory.Ground, "Compass #42", 302f));
            gnd.AddKill("T-9000", 302f);
            Assert.Equal("[GND] Compass #42 -> 2x T-9000", gnd.FormatSummary());

            gnd.AddKill("AeroSentry", 304f);
            Assert.Equal("[GND] Compass #42 -> 3x kills (2x T-9000, AeroSentry)", gnd.FormatSummary());

            gnd.AddKill("Spearhead", 306f);
            gnd.AddKill("Radar Truck", 308f);
            Assert.Equal("[GND] Compass #42 -> 5x kills (2x T-9000, AeroSentry, +2)", gnd.FormatSummary());
        }

        [Fact]
        public void KillSalvoEntry_RejectsDifferentKillerCategoryOrExpiredWindow()
        {
            var salvo = new KillSalvoEntry(KillCategory.Ground, "Compass #42", "T-9000", 1.0f, 100f);

            // Different killer or different category never merge.
            Assert.False(salvo.CanMerge(KillCategory.Ground, "Compass #55", 102f));
            Assert.False(salvo.CanMerge(KillCategory.Air, "Compass #42", 102f));

            // Beyond 12 s gap from LastTime does not merge.
            Assert.False(salvo.CanMerge(KillCategory.Ground, "Compass #42", 112.1f));

            // Chained kills within gap still stop at 30 s max total span from FirstTime.
            Assert.True(salvo.CanMerge(KillCategory.Ground, "Compass #42", 110f));
            salvo.AddKill("T-9000", 110f);
            Assert.True(salvo.CanMerge(KillCategory.Ground, "Compass #42", 120f));
            salvo.AddKill("T-9000", 120f);
            Assert.True(salvo.CanMerge(KillCategory.Ground, "Compass #42", 130f));
            salvo.AddKill("T-9000", 130f);
            Assert.False(salvo.CanMerge(KillCategory.Ground, "Compass #42", 130.5f));
        }

        [Fact]
        public void SortieEconMetrics_NetWeaponsAndNetProfit_HandlesRefundsAndHullPurchase()
        {
            // Bought hull ($65M) + $8M weapons, RTB refunds $3M unused weapons -> net weapons $5M, cash cost $70M.
            Assert.Equal(5f, SortieEconMetrics.NetWeaponsCost(8f, 3f), 3);
            // Over-refund never goes negative.
            Assert.Equal(0f, SortieEconMetrics.NetWeaponsCost(4f, 6f), 3);

            Assert.Equal(70f, SortieEconMetrics.CashCost(65f, 8f, 3f), 3);
            // $22M in kills: the hull costs the sortie nothing while it flies or when it returns, and everything when it is lost.
            Assert.Equal(17f, SortieEconMetrics.OperatingResult(22f, SortieEconOutcome.Rtb, 65f, 8f, 3f), 3);
            Assert.Equal(17f, SortieEconMetrics.OperatingResult(22f, SortieEconOutcome.Active, 65f, 8f, 3f), 3);
            Assert.Equal(-51f, SortieEconMetrics.OperatingResult(22f, SortieEconOutcome.Lost, 65f, 8f, 0f), 3);
            Assert.Equal(0f, SortieEconMetrics.HullLoss(SortieEconOutcome.Rtb, 65f), 3);

            // Support is judged by its price per minute in the air.
            Assert.Equal(4f, SortieEconMetrics.CostPerMinute(20f, 300f), 3);
            Assert.True(float.IsNaN(SortieEconMetrics.CostPerMinute(20f, 10f)));
            Assert.Equal(3f, SortieEconMetrics.RoiRatio(12f, 4f), 3);
            Assert.True(float.IsPositiveInfinity(SortieEconMetrics.RoiRatio(5f, 0f)));
            Assert.Equal(0f, SortieEconMetrics.RoiRatio(0f, 0f), 3);
        }

        [Fact]
        public void LossStats_BlendMovesTheEstimateTowardsWhatWasObserved()
        {
            var s = new LossStats();
            Assert.Equal(0.2f, s.Blend(MissionType.Strike, "A-19", 0.2f), 3); // nothing observed: the estimate stands
            for (int i = 0; i < 12; i++)
            {
                s.OnRole(MissionType.None, MissionType.Strike, i < 6 ? "A-19" : "FS-12");
            }
            for (int i = 0; i < 6; i++)
            {
                s.OnLost(MissionType.Strike, "A-19");
            }
            float role = s.Blend(MissionType.Strike, null, 0.2f);
            Assert.Equal((0.2f * 4f + 6f) / 16f, role, 3);
            Assert.True(s.Blend(MissionType.Strike, "A-19", 0.2f) > role && s.Blend(MissionType.Strike, "FS-12", 0.2f) < role);
            Assert.Equal(0.2f, s.Blend(MissionType.Intercept, "A-19", 0.2f), 3);

            // A reassigned aircraft leaves the record of its old role.
            s.OnRole(MissionType.Strike, MissionType.Intercept, "FS-12");
            Assert.Equal(11, s.Flown(MissionType.Strike));
            Assert.Equal(1, s.Flown(MissionType.Intercept));
        }

        [Fact]
        public void ExchangeFactor_JudgesATypeByWhatItDestroyedAndLost()
        {
            var s = new LossStats();
            for (int i = 0; i < 3; i++)
            {
                s.OnRole(MissionType.None, MissionType.Sead, "EW-25");
                s.OnLost(MissionType.Sead, "EW-25", 150f);
            }
            Assert.Equal(1f, s.ExchangeFactor(MissionType.Sead, "EW-25"), 3); // three sorties prove nothing
            s.OnRole(MissionType.None, MissionType.Sead, "EW-25");
            s.OnKill(MissionType.Sead, "EW-25", 80f);
            Assert.Equal(LossStats.MinExchangeFactor, s.ExchangeFactor(MissionType.Sead, "EW-25"), 3); // 180 / 550
            Assert.Equal(1f, s.ExchangeFactor(MissionType.Strike, "EW-25"), 3);
            Assert.Equal(1f, s.ExchangeFactor(MissionType.Sead, "FS-12"), 3);
            Assert.Equal(1f, s.ExchangeFactor(MissionType.Sead, null), 3);
            s.OnKill(MissionType.Sead, "EW-25", 315f);
            Assert.Equal(0.9f, s.ExchangeFactor(MissionType.Sead, "EW-25"), 3); // 495 / 550
            s.OnKill(MissionType.Sead, "EW-25", 900f);
            Assert.Equal(LossStats.MaxExchangeFactor, s.ExchangeFactor(MissionType.Sead, "EW-25"), 3);
        }

        private static EconomyContext ReturnContext(BudgetPosture posture) => new EconomyContext
        {
            Enabled = true,
            Balance = 900f,
            AiSlots = 16f,
            OperatingReserve = 80f,
            Posture = posture,
            FrugalityStrength = 1f,
            AttritionWeight = 0.35f,
            ExpectedIncomeScoring = true,
        };

        [Fact]
        public void ExpectedReturnFactor_PrefersTheCheapHullWhenLossesAreHigh_AndNeverBlocks()
        {
            EconomyContext ctx = ReturnContext(BudgetPosture.Balanced);
            var cheap = new SortieCost { HullPurchaseCost = 22f, HullReplacementValue = 22f, LoadoutCost = 4f };
            var dear = new SortieCost { HullPurchaseCost = 126f, HullReplacementValue = 126f, LoadoutCost = 8f };
            float cheapF = EconomyEvaluator.ExpectedReturnFactor(in cheap, 12f, 60f, 0.65f, in ctx, MissionType.Intercept);
            float dearF = EconomyEvaluator.ExpectedReturnFactor(in dear, 12f, 60f, 0.65f, in ctx, MissionType.Intercept);
            Assert.Equal(1f, cheapF, 3);
            Assert.InRange(dearF, 0.45f, 0.75f);
            // Few losses make the expensive hull acceptable again.
            Assert.True(EconomyEvaluator.ExpectedReturnFactor(in dear, 12f, 60f, 0.15f, in ctx, MissionType.Intercept) > 0.95f);
            EconomyContext flush = ReturnContext(BudgetPosture.Flush);
            // A rich wallet minds much less, and not at all for a hull it need not buy.
            Assert.InRange(EconomyEvaluator.ExpectedReturnFactor(in dear, 12f, 60f, 0.65f, in flush, MissionType.Intercept), dearF + 0.1f, 0.95f);
            var dearFree = new SortieCost { HullReplacementValue = 126f, LoadoutCost = 8f };
            Assert.Equal(1f, EconomyEvaluator.ExpectedReturnFactor(in dearFree, 12f, 60f, 0.65f, in flush, MissionType.Intercept), 3);
            EconomyContext broke = ReturnContext(BudgetPosture.Austerity);
            Assert.True(EconomyEvaluator.ExpectedReturnFactor(in dear, 0f, 0f, 1f, in broke, MissionType.Intercept) >= 0.45f);
            // Support earns no kills and is limited by the purchase rules instead.
            Assert.Equal(1f, EconomyEvaluator.ExpectedReturnFactor(in dear, 0f, 0f, 0.9f, in ctx, MissionType.Soj), 3);
        }

        [Fact]
        public void Flush_HeavyBomberSuffersFromProvenLosses_NotFromFewOnes()
        {
            EconomyContext flush = ReturnContext(BudgetPosture.Flush);
            var alkyon = new SortieCost { HullPurchaseCost = 390f, HullReplacementValue = 390f, LoadoutCost = 10f };
            var revoker = new SortieCost { HullPurchaseCost = 65f, HullReplacementValue = 65f, LoadoutCost = 6f };
            float Factor(in SortieCost c, float loss) => EconomyEvaluator.ExpectedReturnFactor(in c, 10f, 75f, loss, in flush, MissionType.Sead);
            Assert.True(Factor(in alkyon, 0.2f) > 0.8f);
            Assert.True(Factor(in alkyon, 0.9f) < 0.6f);
            Assert.True(Factor(in revoker, 0.9f) > Factor(in alkyon, 0.9f) + 0.25f);
        }

        [Fact]
        public void Flush_OneHullTakesAtMostHalfOfTheBalance()
        {
            EconomyContext flush = ReturnContext(BudgetPosture.Flush);
            flush.PreferPurchaseWhenFlush = true;
            var alkyon = new SortieCost { HullPurchaseCost = 390f, HullReplacementValue = 390f, LoadoutCost = 0f };
            var darkreach = new SortieCost { HullPurchaseCost = 225f, HullReplacementValue = 225f, LoadoutCost = 20f };
            flush.Balance = 476f;
            Assert.Equal(AffordabilityBlockReason.PostureHullCap, EconomyEvaluator.CheckAffordability(in flush, in alkyon, MissionType.Sead, 90f));
            Assert.False(EconomyEvaluator.ShouldPreferPurchaseOverSurplus(in flush, 390f)); // so a free one is offered instead
            flush.Balance = 500f;
            Assert.Equal(AffordabilityBlockReason.None, EconomyEvaluator.CheckAffordability(in flush, in darkreach, MissionType.Strike, 60f));
            Assert.True(EconomyEvaluator.ShouldPreferPurchaseOverSurplus(in flush, 225f));
            flush.Balance = 1100f;
            Assert.Equal(AffordabilityBlockReason.None, EconomyEvaluator.CheckAffordability(in flush, in alkyon, MissionType.Sead, 60f));
        }

        [Fact]
        public void PurchaseHold_ConcernsItsOwnRoleOnly()
        {
            EconomyContext flush = ReturnContext(BudgetPosture.Flush);
            flush.PreferPurchaseWhenFlush = true;
            flush.HoldAwacsPurchase = true;
            Assert.True(EconomyEvaluator.PurchaseHeldFor(in flush, MissionType.Awacs));
            Assert.False(EconomyEvaluator.PurchaseHeldFor(in flush, MissionType.Soj));
            Assert.False(EconomyEvaluator.PurchaseHeldFor(in flush, MissionType.Intercept));
            Assert.True(EconomyEvaluator.ShouldPreferPurchaseOverSurplus(in flush, 65f));
        }

        [Fact]
        public void AwacsMayCostMoreOfTheWalletThanAJammer()
        {
            EconomyContext ctx = ReturnContext(BudgetPosture.Balanced);
            ctx.Balance = 400f;
            var medusa = new SortieCost { HullPurchaseCost = 145f, HullReplacementValue = 145f, LoadoutCost = 5f };
            Assert.Equal(AffordabilityBlockReason.None, EconomyEvaluator.CheckAffordability(in ctx, in medusa, MissionType.Awacs, 80f));
            Assert.Equal(AffordabilityBlockReason.PostureHullCap, EconomyEvaluator.CheckAffordability(in ctx, in medusa, MissionType.Soj, 80f));
        }

        [Fact]
        public void HeldPurchase_StopsBuyingOnly_AndIsNoLackOfFunds()
        {
            EconomyContext ctx = ReturnContext(BudgetPosture.Balanced);
            ctx.HoldSojPurchase = true;
            var bought = new SortieCost { HullPurchaseCost = 145f, HullReplacementValue = 145f, LoadoutCost = 5f };
            var owned = new SortieCost { HullReplacementValue = 145f, LoadoutCost = 5f };
            Assert.Equal(AffordabilityBlockReason.PurchaseHeld, EconomyEvaluator.CheckAffordability(in ctx, in bought, MissionType.Soj, 80f));
            Assert.Equal(AffordabilityBlockReason.None, EconomyEvaluator.CheckAffordability(in ctx, in bought, MissionType.Awacs, 80f));
            Assert.Equal(AffordabilityBlockReason.None, EconomyEvaluator.CheckAffordability(in ctx, in owned, MissionType.Soj, 80f));

            var demands = new[] { new SortieDemand { RequestId = 1, Role = MissionType.Intercept, Count = 1, Priority = 60f, HoldPurchase = true } };
            var cap = new Capability { AaStores = 4, AaRange = 20000f };
            var options = new System.Collections.Generic.List<SortieOption>
            {
                new SortieOption { Cap = cap, Cost = new SortieCost { HullPurchaseCost = 40f, HullReplacementValue = 40f, LoadoutCost = 4f }, UsesDirectorOwnedHull = true },
            };
            Assert.False(SortieChoice.Choose(demands, options, 60000f, out _, out _, out _, out _, out bool noFunds, out _,
                out SortieEconomyAudit audit, economy: ctx));
            Assert.False(noFunds);
            Assert.True(audit.Held(0) && !audit.Held(1));

            options.Add(new SortieOption { Type = 1, Cap = cap, Cost = new SortieCost { HullReplacementValue = 40f, LoadoutCost = 4f } });
            Assert.True(SortieChoice.Choose(demands, options, 60000f, out _, out int pick, out _, out _, out _, out _, out _, economy: ctx));
            Assert.Equal(1, pick);
        }

        [Fact]
        public void SortieEconMetrics_DurationWarmupAndRateGuard_PreventNewSortieBias()
        {
            // Active sortie < 120s is warmup; >= 120s is mature; completed sortie is never warmup.
            Assert.True(SortieEconMetrics.IsWarmup(SortieEconOutcome.Active, 45f));
            Assert.False(SortieEconMetrics.IsWarmup(SortieEconOutcome.Active, 120f));
            Assert.False(SortieEconMetrics.IsWarmup(SortieEconOutcome.Lost, 30f));
            Assert.False(SortieEconMetrics.IsWarmup(SortieEconOutcome.Rtb, 50f));

            // Rate is NaN below 60s so tiny denominators don't explode.
            Assert.True(float.IsNaN(SortieEconMetrics.RevenuePerMinute(10f, 30f)));
            Assert.Equal(5f, SortieEconMetrics.RevenuePerMinute(15f, 180f), 3);

            Assert.Equal("00:00", SortieEconMetrics.FormatDuration(-5f));
            Assert.Equal("04:32", SortieEconMetrics.FormatDuration(272f));
            Assert.True(SortieEconMetrics.IsSupportRole(MissionType.Awacs));
            Assert.True(SortieEconMetrics.IsSupportRole(MissionType.Soj));
            Assert.False(SortieEconMetrics.IsSupportRole(MissionType.Strike));
        }

        [Fact]
        public void ComputePosture_WithAirframeInventory_TreatsHullsAsSecondaryCurrencyAndPenalizesZeroReserves()
        {
            // 4 AI slots, refCost=$40M, operatingReserve=$20M.
            // Case 1: Moderate cash ($36M/slot -> cash r=0.90 -> Frugal on cash alone),
            // but abundant free+owned airframes (8 hulls worth $320M = $80M/slot) -> credit lifts to Balanced.
            var abundant = new AirframeInventory { FreeSurplusCount = 6, FreeSurplusValue = 240f, OwnedReadyCount = 2, OwnedReadyValue = 80f };
            BudgetPosture cashOnly = EconomyEvaluator.ComputePosture(144f, 4f, 40f, BudgetPosture.Balanced);
            BudgetPosture withHulls = EconomyEvaluator.ComputePosture(144f, 4f, 40f, in abundant, 0.25f, BudgetPosture.Balanced, out float effAbundant);
            Assert.Equal(BudgetPosture.Frugal, cashOnly);
            Assert.Equal(BudgetPosture.Balanced, withHulls);
            Assert.True(effAbundant >= 1.15f, $"Expected abundant hulls to lift eff ratio >= 1.15, got {effAbundant:F2}");

            // Case 2: $0 cash + abundant free airframes must remain Austerity (cannot arm planes with $0 cash).
            BudgetPosture zeroCash = EconomyEvaluator.ComputePosture(0f, 4f, 40f, in abundant, 0.25f, BudgetPosture.Balanced, out float effZero);
            Assert.Equal(BudgetPosture.Austerity, zeroCash);
            Assert.Equal(0f, effZero, 3);

            // Case 3: Zero reserves (0 free, 0 owned) with $52M/slot cash (cash r=1.30 -> Balanced on cash alone)
            // gets 0.70x scarcity penalty -> eff r=0.91 -> Frugal!
            var empty = default(AirframeInventory);
            Assert.Equal(1f, EconomyEvaluator.ComputeHullScarcity(in empty, 4f), 3);
            BudgetPosture noReserves = EconomyEvaluator.ComputePosture(208f, 4f, 40f, in empty, 0.25f, BudgetPosture.Balanced, out float effEmpty);
            Assert.Equal(BudgetPosture.Frugal, noReserves);
            Assert.Equal(1.30f * 0.70f, effEmpty, 2);
        }

        [Fact]
        public void SourceTag_IsDifferentForEverySource()
        {
            Assert.Equal("PLR", SortieEconMetrics.SourceTag(SortieHullSource.Player));
            var tags = new HashSet<string>();
            foreach (SortieHullSource source in System.Enum.GetValues(typeof(SortieHullSource)))
            {
                Assert.True(tags.Add(SortieEconMetrics.SourceTag(source)), source.ToString());
            }
        }

        [Theory]
        [InlineData(0f, 100f, 0f)]
        [InlineData(50f, 100f, 0.5f)]
        [InlineData(100f, 100f, 1f)]
        [InlineData(900f, 100f, 1f)]
        // A mission without a usable threshold stays at its start.
        [InlineData(50f, 0f, 0f)]
        [InlineData(50f, -1f, 0f)]
        [InlineData(50f, float.PositiveInfinity, 0f)]
        [InlineData(50f, float.NaN, 0f)]
        public void EscalationShare_IsLimitedAndSafe(float escalation, float threshold, float expected)
        {
            Assert.Equal(expected, EconomyEvaluator.EscalationShare(escalation, threshold), 3);
        }

        [Theory]
        [InlineData(0f, 1.5f, 1f)]
        [InlineData(0.5f, 1.5f, 1.25f)]
        [InlineData(1f, 1.5f, 1.5f)]
        [InlineData(2f, 1.5f, 1.5f)]
        [InlineData(1f, 1f, 1f)]
        [InlineData(1f, 0.5f, 1f)]
        public void PhaseScale_GrowsWithEscalation(float share, float late, float expected)
        {
            Assert.Equal(expected, EconomyEvaluator.PhaseScale(share, late), 3);
        }

        [Fact]
        public void ComputePosture_SameWallet_IsNormalEarlyAndTightLate()
        {
            // $50M per slot, one ready hull per slot, no credit for airframes.
            var hulls = new AirframeInventory { FreeSurplusCount = 16 };
            Assert.Equal(BudgetPosture.Balanced,
                EconomyEvaluator.ComputePosture(800f, 16f, 35f, in hulls, 0f, BudgetPosture.Balanced, out float early));
            Assert.Equal(BudgetPosture.Frugal,
                EconomyEvaluator.ComputePosture(800f, 16f, 35f, in hulls, 0f, BudgetPosture.Balanced, out float late, 1.5f));
            Assert.Equal(early / 1.5f, late, 3);
        }

        [Theory]
        [InlineData(1f)]
        [InlineData(1.25f)]
        [InlineData(1.5f)]
        public void PostureThresholds_MatchComputePosture(float phase)
        {
            var hulls = new AirframeInventory { FreeSurplusCount = 1 };
            EconomyEvaluator.PostureThresholds(35f, out _, out float austIn, out float austOut, out float frugalIn, out float frugalOut,
                out float flushOut, out float flushIn, phase);
            BudgetPosture At(float cash, BudgetPosture from) => EconomyEvaluator.ComputePosture(cash, 1f, 35f, in hulls, 0f, from, out _, phase);
            Assert.Equal(BudgetPosture.Austerity, At(austIn - 0.1f, BudgetPosture.Frugal));
            Assert.Equal(BudgetPosture.Frugal, At(austIn + 0.1f, BudgetPosture.Frugal));
            Assert.Equal(BudgetPosture.Austerity, At(austOut - 0.1f, BudgetPosture.Austerity));
            Assert.Equal(BudgetPosture.Frugal, At(frugalIn - 0.1f, BudgetPosture.Balanced));
            Assert.Equal(BudgetPosture.Balanced, At(frugalOut + 0.1f, BudgetPosture.Frugal));
            Assert.Equal(BudgetPosture.Flush, At(flushIn + 0.1f, BudgetPosture.Balanced));
            Assert.Equal(BudgetPosture.Balanced, At(flushOut - 0.1f, BudgetPosture.Flush));
        }

        [Fact]
        public void MissionEconomyProfile_AndCostEffectiveness_ReactToKillRewardsAndScarcity()
        {
            MissionEconomyProfile escalation = MissionEconomyProfile.FromFactionSettings(3.0f, 0.20f, 3.0f, 500f);
            MissionEconomyProfile domination = MissionEconomyProfile.FromFactionSettings(4.0f, 0.20f, 10.0f, 800f);
            MissionEconomyProfile harsh = MissionEconomyProfile.FromFactionSettings(1.0f, 0.30f, 1.0f, 200f);
            MissionEconomyProfile dryTreasury = MissionEconomyProfile.FromFactionSettings(3.0f, 0.20f, 3.0f, 0f);

            Assert.Equal(1.0f, escalation.KillRewardIndex, 2);
            Assert.Equal(1.0f, escalation.MissionGenerosity, 2);
            Assert.True(domination.MissionGenerosity > 1.30f);
            Assert.True(harsh.KillRewardIndex < 0.35f);
            Assert.True(harsh.MissionGenerosity < 0.45f);
            Assert.True(dryTreasury.PassiveIncomeIndex < escalation.PassiveIncomeIndex);

            var cost = new SortieCost { HullPurchaseCost = 0f, HullReplacementValue = 65f, LoadoutCost = 14f };
            var stdCtx = new EconomyContext
            {
                Enabled = true,
                Balance = 200f,
                AiSlots = 4f,
                Posture = BudgetPosture.Balanced,
                FrugalityStrength = 1f,
                AttritionWeight = 0.35f,
                HullScarcity = 0f,
                Mission = escalation,
            };
            var harshCtx = stdCtx;
            harshCtx.Mission = harsh;
            harshCtx.HullScarcity = 1f;

            float stdStrikeRoi = EconomyEvaluator.CostEffectivenessFactor(in cost, 50f, 0.25f, in stdCtx, MissionType.Strike, false);
            float harshStrikeRoi = EconomyEvaluator.CostEffectivenessFactor(in cost, 50f, 0.25f, in harshCtx, MissionType.Strike, false);
            float harshInterceptRoi = EconomyEvaluator.CostEffectivenessFactor(in cost, 50f, 0.25f, in harshCtx, MissionType.Intercept, false);

            Assert.True(harshStrikeRoi < stdStrikeRoi * 0.70f,
                $"Expected harsh mission + empty reserves to cut Strike ROI significantly (std={stdStrikeRoi:F2}, harsh={harshStrikeRoi:F2})");
            Assert.True(harshInterceptRoi > harshStrikeRoi,
                "Defensive Intercept should be penalized less than Strike in a low-kill-reward mission.");
        }

        [Fact]
        public void EconomyRiskPolicy_ScalesStrategicAndSortieAlr_BvrCaution_AndPoolDefenceShift()
        {
            MissionEconomyProfile escalation = MissionEconomyProfile.FromFactionSettings(3.0f, 0.20f, 3.0f, 500f);
            MissionEconomyProfile harsh = MissionEconomyProfile.FromFactionSettings(1.0f, 0.30f, 1.0f, 100f);

            var balancedHarsh = new EconomyContext
            {
                Enabled = true,
                Balance = 200f,
                AiSlots = 4f,
                Posture = BudgetPosture.Balanced,
                HullScarcity = 1.0f,
                Mission = harsh,
                EconomyRiskScaling = true,
                EconomyRiskStrength = 1.0f,
            };
            var flushStd = new EconomyContext
            {
                Enabled = true,
                Balance = 600f,
                AiSlots = 4f,
                Posture = BudgetPosture.Flush,
                HullScarcity = 0f,
                Mission = escalation,
                EconomyRiskScaling = true,
                EconomyRiskStrength = 1.0f,
            };

            // Strategic ALR: Strike is tightened in harsh + empty reserves; Intercept/Awacs/Soj stay 1.0.
            float stratStrike = EconomyRiskPolicy.StrategicAlrMultiplier(in balancedHarsh, MissionType.Strike);
            Assert.True(stratStrike < 0.80f && stratStrike >= EconomyRiskPolicy.MinAlrMultiplier, $"Got {stratStrike:F2}");
            Assert.Equal(1.0f, EconomyRiskPolicy.StrategicAlrMultiplier(in balancedHarsh, MissionType.Intercept), 3);
            Assert.Equal(1.0f, EconomyRiskPolicy.StrategicAlrMultiplier(in balancedHarsh, MissionType.Awacs), 3);
            Assert.Equal(1.0f, EconomyRiskPolicy.StrategicAlrMultiplier(in balancedHarsh, MissionType.Soj), 3);

            // Sortie ALR: forced cash purchase (Balanced) < voluntary Flush purchase <= Free surplus; support exempt.
            var balancedStd = flushStd;
            balancedStd.Posture = BudgetPosture.Balanced;
            float boughtForcedAlr = EconomyRiskPolicy.SortieAlrMultiplier(SortieHullSource.Bought, 60f, 8f, in balancedStd, MissionType.Strike, false);
            float boughtFlushAlr = EconomyRiskPolicy.SortieAlrMultiplier(SortieHullSource.Bought, 60f, 8f, in flushStd, MissionType.Strike, false);
            float ownedReuseAlr = EconomyRiskPolicy.SortieAlrMultiplier(SortieHullSource.OwnedReuse, 0f, 8f, in balancedStd, MissionType.Strike, false);
            float freeAlr = EconomyRiskPolicy.SortieAlrMultiplier(SortieHullSource.Free, 0f, 8f, in balancedStd, MissionType.Strike, false);
            float supportAlr = EconomyRiskPolicy.SortieAlrMultiplier(SortieHullSource.Bought, 60f, 8f, in balancedHarsh, MissionType.Awacs, true);

            Assert.True(boughtForcedAlr < boughtFlushAlr, $"Forced buy ({boughtForcedAlr:F2}) should be more cautious than Flush buy ({boughtFlushAlr:F2}).");
            Assert.True(ownedReuseAlr < freeAlr, $"OwnedReuse ({ownedReuseAlr:F2}) should be more cautious than Free ({freeAlr:F2}).");
            Assert.Equal(1.0f, freeAlr, 3);
            Assert.Equal(1.0f, supportAlr, 3);

            // BVR caution: forced Bought has lower bravery and higher defensive score bonus than Flush Bought or Free.
            Assert.True(EconomyRiskPolicy.BvrBraveryScale(SortieHullSource.Bought, in balancedStd) < EconomyRiskPolicy.BvrBraveryScale(SortieHullSource.Bought, in flushStd));
            Assert.Equal(12, EconomyRiskPolicy.BvrDefensiveScoreBonus(SortieHullSource.Bought, in balancedStd));
            Assert.Equal(8, EconomyRiskPolicy.BvrDefensiveScoreBonus(SortieHullSource.Bought, in flushStd));
            Assert.Equal(0, EconomyRiskPolicy.BvrDefensiveScoreBonus(SortieHullSource.Free, in flushStd));

            // RolePools defence shift: 0 when Flush + abundant; positive when Frugal/Austerity or empty reserves/harsh mission.
            Assert.Equal(0f, EconomyRiskPolicy.PoolDefenceShift(in flushStd), 3);
            var austerityHarsh = balancedHarsh;
            austerityHarsh.Posture = BudgetPosture.Austerity;
            Assert.Equal(EconomyRiskPolicy.MaxPoolDefenceShift, EconomyRiskPolicy.PoolDefenceShift(in austerityHarsh), 3);

            // Strength = 0 disables all risk modifiers cleanly.
            var zeroStrength = austerityHarsh;
            zeroStrength.EconomyRiskStrength = 0f;
            Assert.Equal(1f, EconomyRiskPolicy.StrategicAlrMultiplier(in zeroStrength, MissionType.Strike), 3);
            Assert.Equal(1f, EconomyRiskPolicy.SortieAlrMultiplier(SortieHullSource.Bought, 60f, 25f, in zeroStrength, MissionType.Strike, false), 3);
            Assert.Equal(1f, EconomyRiskPolicy.BvrBraveryScale(SortieHullSource.Bought, in zeroStrength), 3);
            Assert.Equal(0, EconomyRiskPolicy.BvrDefensiveScoreBonus(SortieHullSource.Bought, in zeroStrength));
            Assert.Equal(0f, EconomyRiskPolicy.PoolDefenceShift(in zeroStrength), 3);
        }
    }
}

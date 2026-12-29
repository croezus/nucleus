using System;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// Economic posture of a faction's AI Director wallet, with hysteresis transitions.
    /// Drives loadout frugality, hull purchase restraint, and ROI weighting.
    /// </summary>
    public enum BudgetPosture : byte
    {
        /// <summary>Abundant funds: full mission-optimal airframes and standoff munitions.</summary>
        Flush,
        /// <summary>Healthy operating funds: balanced mission fit and cost-effectiveness.</summary>
        Balanced,
        /// <summary>Tight funds: favors owned/surplus hulls, lighter/cheaper ordnance, and high-ROI targets.</summary>
        Frugal,
        /// <summary>Near-bankrupt: halts expensive purchases and relies on minimal-cost or free sorties.</summary>
        Austerity,
    }

    /// <summary>Upfront and risk-adjusted cost breakdown of one candidate sortie.</summary>
    public struct SortieCost
    {
        /// <summary>Immediate cash required to acquire the airframe (0 for free faction surplus or already-owned Director hull).</summary>
        public float HullPurchaseCost;
        /// <summary>Full replacement value of the airframe (<c>AircraftDefinition.value</c>), used for expected attrition risk.</summary>
        public float HullReplacementValue;
        /// <summary>Immediate cash required for weapons and cargo (<c>emptyCost + ammo * costPerRound</c>).</summary>
        public float LoadoutCost;

        public float UpfrontCost => HullPurchaseCost + LoadoutCost;
    }

    /// <summary>Snapshot of ready combat airframes available to the Director without buying a new hull.</summary>
    public struct AirframeInventory
    {
        /// <summary>Total spawnable combatant airframes above faction player reserves (<c>AircraftSupply - reserve</c>).</summary>
        public int FreeSurplusCount;
        /// <summary>Total replacement value ($M) of <see cref="FreeSurplusCount"/>.</summary>
        public float FreeSurplusValue;
        /// <summary>Total Director-owned hangar airframes currently ready (not airborne).</summary>
        public int OwnedReadyCount;
        /// <summary>Total replacement value ($M) of <see cref="OwnedReadyCount"/>.</summary>
        public float OwnedReadyValue;

        public int UsableHulls => (FreeSurplusCount > 0 ? FreeSurplusCount : 0) + (OwnedReadyCount > 0 ? OwnedReadyCount : 0);
        public float UsableHullValue => (FreeSurplusValue > 0f ? FreeSurplusValue : 0f) + (OwnedReadyValue > 0f ? OwnedReadyValue : 0f);
    }

    /// <summary>Normalized mission economy parameters read from <c>FactionHQ</c> (server-authoritative).</summary>
    public struct MissionEconomyProfile
    {
        /// <summary>Reference effective kill rate: Escalation/TC/Confrontation baseline (<c>killReward=3.0, tax=0.20 => 2.40</c>).</summary>
        public const float RefEffectiveKillRate = 2.4f;
        /// <summary>Reference passive regular income per slot per 30 s tick (<c>regularIncome=3.0 => 1.50</c>).</summary>
        public const float RefPassivePerTick = 1.5f;

        public bool Valid;
        public float KillReward;
        public float PlayerTaxRate;
        public float RegularIncome;
        public float FactionFunds;

        /// <summary>Effective pilot/AI kill-reward multiplier: <c>killReward * (1 - playerTaxRate)</c>.</summary>
        public float EffectiveKillRate;
        /// <summary>Normalized kill-reward generosity in [0.20, 2.00] (1.0 = standard Escalation baseline).</summary>
        public float KillRewardIndex;
        /// <summary>Normalized passive-income generosity in [0.25, 2.00] (1.0 = standard baseline).</summary>
        public float PassiveIncomeIndex;
        /// <summary>Combined mission generosity index in [0.25, 1.75] (70% kill rewards, 30% passive income).</summary>
        public float MissionGenerosity;

        public static MissionEconomyProfile Neutral => new MissionEconomyProfile
        {
            Valid = false,
            KillReward = 3.0f,
            PlayerTaxRate = 0.20f,
            RegularIncome = 3.0f,
            FactionFunds = 500f,
            EffectiveKillRate = RefEffectiveKillRate,
            KillRewardIndex = 1.0f,
            PassiveIncomeIndex = 1.0f,
            MissionGenerosity = 1.0f,
        };

        /// <summary>Builds a normalized <see cref="MissionEconomyProfile"/> from live <c>FactionHQ</c> settings.</summary>
        public static MissionEconomyProfile FromFactionSettings(float killReward, float playerTaxRate, float regularIncome, float factionFunds)
        {
            float kr = killReward > 0f ? killReward : 0f;
            float tax = playerTaxRate < 0f ? 0f : (playerTaxRate > 1f ? 1f : playerTaxRate);
            float reg = regularIncome > 0f ? regularIncome : 0f;
            float funds = factionFunds > 0f ? factionFunds : 0f;

            float effKill = kr * (1f - tax);
            float krIdx = effKill / RefEffectiveKillRate;
            if (krIdx < 0.20f) krIdx = 0.20f;
            else if (krIdx > 2.00f) krIdx = 2.00f;

            float passivePerTick = reg * 0.5f;
            float passIdx = passivePerTick / RefPassivePerTick;
            if (funds <= 0.01f)
            {
                passIdx *= 0.50f;
            }
            if (passIdx < 0.25f) passIdx = 0.25f;
            else if (passIdx > 2.00f) passIdx = 2.00f;

            float gen = 0.70f * krIdx + 0.30f * passIdx;
            if (gen < 0.25f) gen = 0.25f;
            else if (gen > 1.75f) gen = 1.75f;

            return new MissionEconomyProfile
            {
                Valid = true,
                KillReward = kr,
                PlayerTaxRate = tax,
                RegularIncome = reg,
                FactionFunds = funds,
                EffectiveKillRate = effKill,
                KillRewardIndex = krIdx,
                PassiveIncomeIndex = passIdx,
                MissionGenerosity = gen,
            };
        }
    }

    /// <summary>Snapshot of the Director's economic state passed into pure sortie selection.</summary>
    public struct EconomyContext
    {
        public bool Enabled;
        public float Balance;
        /// <summary>Effective AI aircraft slots managed by this faction's Director (at least 1 when enabled).</summary>
        public float AiSlots;
        /// <summary>Cash cushion reserved for arming free-surplus / owned sorties so hull purchases never bankrupt munitions.</summary>
        public float OperatingReserve;
        /// <summary>Funds temporarily reserved for a high-priority hull purchase (routine strikes avoid spending below this).</summary>
        public float ReservedSavings;
        public BudgetPosture Posture;
        /// <summary>The ratio the posture was judged by (<see cref="EconomyEvaluator.ComputePosture(float, float, float, in AirframeInventory, float, BudgetPosture, out float)"/>), 0 = unknown.</summary>
        public float PostureRatio;
        /// <summary>Multiplier for cost-effectiveness penalty (0 = affordability gate only, 1 = default).</summary>
        public float FrugalityStrength;
        /// <summary>Weight of expected hull attrition (<c>HullReplacementValue * LossProb</c>) in ROI scoring.</summary>
        public float AttritionWeight;
        /// <summary>When true and posture is Flush, prioritize purchasing fresh Director-owned hulls over consuming faction free surplus.</summary>
        public bool PreferPurchaseWhenFlush;
        /// <summary>Ready combat airframe inventory (free faction surplus + Director-owned hangar hulls).</summary>
        public AirframeInventory Inventory;
        /// <summary>Airframe reserve scarcity in [0, 1]: 0 when &gt;= 1 usable hull per AI slot, 1 when 0 free/owned hulls remain.</summary>
        public float HullScarcity;
        /// <summary>Weight applied to ready airframe value when computing effective posture wealth.</summary>
        public float AirframeCurrencyWeight;
        /// <summary>Mission economy generosity profile read from <c>FactionHQ</c>.</summary>
        public MissionEconomyProfile Mission;
        /// <summary>When true, economy posture, reserve scarcity, paid hulls, and mission generosity scale ALR, BVR caution, and RolePools.</summary>
        public bool EconomyRiskScaling;
        /// <summary>Scalar multiplier in [0, 2] controlling the strength of economy-driven risk &amp; defensiveness adjustments.</summary>
        public float EconomyRiskStrength;
        /// <summary>Also weigh the expected kill income and mission value against the expected loss (<see cref="EconomyEvaluator.ExpectedReturnFactor"/>).</summary>
        public bool ExpectedIncomeScoring;
        /// <summary>Losses of this match, or null = the estimate of the demand stands.</summary>
        public LossStats Losses;
        /// <summary>No AWACS / SOJ hull may be bought now: one already flies or was lost a short while ago. Owned and free ones may fly.</summary>
        public bool HoldAwacsPurchase;
        public bool HoldSojPurchase;
        /// <summary>A station needs a strong laser and none is on its way: such an AWACS may be bought in spite of <see cref="HoldAwacsPurchase"/>.</summary>
        public bool AllowLaserPurchase;

        public float EffectiveSlots => AiSlots > 1f ? AiSlots : 1f;
        public float BalancePerSlot => Balance / EffectiveSlots;
        public float EffectiveKillRewardIndex => Mission.Valid && Mission.KillRewardIndex > 0f ? Mission.KillRewardIndex : 1f;
        public float EffectiveMissionGenerosity => Mission.Valid && Mission.MissionGenerosity > 0f ? Mission.MissionGenerosity : 1f;

        public static EconomyContext Disabled => new EconomyContext { Enabled = false };
    }

    /// <summary>Exact reason a sortie option failed <see cref="EconomyEvaluator.CheckAffordability"/>.</summary>
    public enum AffordabilityBlockReason : byte
    {
        None,
        Cash,
        OperatingReserve,
        PostureHullCap,
        Savings,
        /// <summary>Not a matter of money: this hull must not be bought now (support limit, request too young). Never opens a savings goal.</summary>
        PurchaseHeld,
    }

    /// <summary>Output of one 30 s <c>FactionHQ.DistributeFunds</c> tick with virtual AI slots.</summary>
    public struct DistributeResult
    {
        public float HumanPerPlayer;
        public float HumanTotal;
        public float DirectorShare;
        public float TotalDeducted;
    }

    /// <summary>
    /// Pure, deterministic economic rules for the AI Director: fund distribution parity with players,
    /// AI kill reward parity (<c>1 - playerTaxRate</c>), hysteresis budget postures, affordability gating,
    /// and cost-effectiveness (ROI) scoring.
    /// </summary>
    public static class EconomyEvaluator
    {
        public const float DefaultAttritionWeight = 0.35f;
        /// <summary>Middle of the Balanced range (1.15 to 2.50): from here on the money is good enough for the best types only.</summary>
        public const float TopAirframeRatio = 1.825f;
        public const float DefaultAirframeCurrencyWeight = 0.25f;
        public const float MaxAirframeCreditRefFraction = 0.60f;
        public const float MaxHullScarcityPosturePenalty = 0.30f;
        public const float DefaultReferenceSortieCost = 40f;
        /// <summary>How much higher the posture thresholds are at the end of a match than at its start.</summary>
        public const float DefaultLateGameThresholdScale = 1.5f;
        public const float MinReferenceSortieCost = 30f;
        public const float MaxReferenceSortieCost = 60f;
        public const float OperatingReservePerSlot = 5f;
        public const float MaxOperatingReserve = 80f;
        /// <summary>Extra cash cushion above OperatingReserve required before preferring a fresh hull purchase over free surplus in Flush.</summary>
        public const float FlushPurchaseWeaponCushion = 30f;
        /// <summary>Share of the balance one bought AWACS / SOJ hull may cost, whatever the per-slot cap says.</summary>
        public const float SupportHullBalanceShare = 0.20f;
        /// <summary>The AWACS station is to be manned all the time, one aircraft at a time.</summary>
        public const float AwacsHullBalanceShare = 0.50f;
        /// <summary>Share of the balance one bought hull may cost when Flush: one heavy bomber must not empty the wallet.</summary>
        public const float FlushHullBalanceShare = 0.50f;
        /// <summary>Slope of <see cref="ExpectedReturnFactor"/> for hulls bought when Flush.</summary>
        public const float FlushReturnSlope = 0.10f;
        /// <summary>Kills a sortie is expected to bring home, as a share of its best targets, if it is not lost.</summary>
        public const float ExpectedKillShare = 0.6f;

        /// <summary>Starting money per AI slot, $M: used when the mission sets no join allowance, and the least a side with an empty treasury gets.</summary>
        public const float MinStartPerSlot = 20f;

        /// <summary>
        /// First balance of the wallet: every AI slot starts like a joining player, but all of them together get no more than the faction
        /// owns, or <see cref="MinStartPerSlot"/> per slot where it owns less.
        /// </summary>
        public static float StartingBalance(float aiSlots, float joinAllowance, float multiplier, float factionFunds)
        {
            float slots = Math.Max(0f, aiSlots);
            float wanted = slots * (joinAllowance > 0f ? joinAllowance : MinStartPerSlot) * Math.Max(0f, multiplier);
            return Math.Min(wanted, Math.Max(factionFunds, slots * MinStartPerSlot));
        }

        /// <summary>No hull may be bought for <paramref name="role"/> now (support purchase limit); free and owned ones may fly.</summary>
        public static bool PurchaseHeldFor(in EconomyContext ctx, MissionType role)
        {
            return (role == MissionType.Awacs && ctx.HoldAwacsPurchase) || (role == MissionType.Soj && ctx.HoldSojPurchase);
        }

        /// <summary>
        /// True when the Director is <see cref="BudgetPosture.Flush"/> and can comfortably purchase
        /// <paramref name="hullValue"/> into its own reusable hangar (preserving OperatingReserve + weapon cushion, within <see cref="MaxHullPurchaseCap"/>)
        /// instead of drawing from faction free surplus.
        /// </summary>
        public static bool ShouldPreferPurchaseOverSurplus(in EconomyContext ctx, float hullValue)
        {
            if (!ctx.Enabled || !ctx.PreferPurchaseWhenFlush || ctx.Posture != BudgetPosture.Flush || hullValue <= 0.001f)
            {
                return false;
            }
            if (hullValue > MaxHullPurchaseCap(in ctx) + 0.001f)
            {
                return false; // too large a share of the wallet: a free airframe of the type stays on offer
            }
            float reserve = ctx.OperatingReserve > 0f ? ctx.OperatingReserve : 0f;
            return ctx.Balance - hullValue >= reserve + FlushPurchaseWeaponCushion;
        }

        /// <summary>
        /// Computes the cash cushion kept in reserve for arming free-surplus and owned-hangar sorties
        /// so fresh hull purchases cannot drain the wallet to $0 and cause unfunded weapon blocks.
        /// </summary>
        public static float ComputeOperatingReserve(float aiSlots)
        {
            float slots = aiSlots > 1f ? aiSlots : 1f;
            float reserve = slots * OperatingReservePerSlot;
            return reserve > MaxOperatingReserve ? MaxOperatingReserve : reserve;
        }

        /// <summary>
        /// Mirrors vanilla <c>FactionHQ.DistributeFunds</c> (0.35 IL) while treating AI slots as virtual players.
        /// Caps total excess-pool payout across all recipients at <c>excess</c> so large AI slot counts cannot
        /// drain multiples of the excess pool in a single tick. When <paramref name="protectHumans"/> is true
        /// and human players are present, preserves a treasury floor for human regular income.
        /// </summary>
        public static DistributeResult DistributeShare(float factionFunds, float excessThreshold, float excessPct,
            float regularIncome, float bonusIncome, int humanPlayers, float virtualAiSlots, bool protectHumans)
        {
            var res = new DistributeResult();
            if (factionFunds <= 0f)
            {
                return res;
            }
            int humans = humanPlayers > 0 ? humanPlayers : 0;
            float aiSlots = virtualAiSlots > 0f ? virtualAiSlots : 0f;
            float totalRecipients = humans + aiSlots;
            if (totalRecipients <= 0f)
            {
                return res;
            }

            float clampedPct = excessPct < 0f ? 0f : (excessPct > 1f ? 1f : excessPct);
            float excess = Math.Max((factionFunds - excessThreshold) * clampedPct, 0f);
            float regPerSlot = regularIncome > 0f ? regularIncome * 0.5f : 0f;
            // Preserve vanilla 0.5x per-player excess for 1-2 recipients; for >2 recipients split the excess pool
            // so total excess distributed in one 30 s tick never exceeds `excess`.
            float excessPerSlot = totalRecipients > 2f ? excess / totalRecipients : excess * 0.5f;
            float perSlot = regPerSlot + excessPerSlot;
            float bonus = bonusIncome > 0f ? bonusIncome : 0f;

            float humanFrac = humans / totalRecipients;
            float aiFrac = aiSlots / totalRecipients;
            float humanDesired = humans * perSlot + bonus * humanFrac;
            float aiDesired = aiSlots * perSlot + bonus * aiFrac;
            float totalDesired = humanDesired + aiDesired;
            if (totalDesired <= 0f)
            {
                return res;
            }

            if (protectHumans && humans > 0)
            {
                // Always pay humans first up to available factionFunds.
                res.HumanTotal = Math.Min(factionFunds, humanDesired);
                float remainingAfterHumans = factionFunds - res.HumanTotal;
                // Keep a modest treasury floor (10 ticks = 5 min of human regular income) so allied AI never
                // empties the faction pool and cuts off human players' regular payouts.
                float humanFloor = humans * Math.Max(0f, regularIncome) * 5f;
                float aiAvailable = Math.Max(0f, remainingAfterHumans - humanFloor);
                res.DirectorShare = Math.Min(aiAvailable, aiDesired);
                res.TotalDeducted = res.HumanTotal + res.DirectorShare;
            }
            else if (totalDesired <= factionFunds)
            {
                res.HumanTotal = humanDesired;
                res.DirectorShare = aiDesired;
                res.TotalDeducted = totalDesired;
            }
            else
            {
                float scale = factionFunds / totalDesired;
                res.HumanTotal = humanDesired * scale;
                res.DirectorShare = aiDesired * scale;
                res.TotalDeducted = factionFunds;
            }

            res.HumanPerPlayer = humans > 0 ? res.HumanTotal / humans : 0f;
            return res;
        }

        /// <summary>
        /// Exact parity with vanilla <c>FactionHQ.ReportKillAction</c> + <c>RewardPlayer</c> (0.35 IL):
        /// returns the <c>(1 - playerTaxRate)</c> pilot share that vanilla discards when an AI unit scores a kill.
        /// </summary>
        public static float ComputeKillReward(float targetUnitValue, float targetAmmoValue, float targetRearmValue,
            float damageShare, float killReward, float playerTaxRate)
        {
            if (damageShare < 0.01f || killReward <= 0f)
            {
                return 0f;
            }
            float share = damageShare > 1f ? 1f : damageShare;
            float totalValue = Math.Max(0f, targetUnitValue) + Math.Max(0f, targetAmmoValue) + Math.Max(0f, targetRearmValue);
            if (totalValue <= 0f)
            {
                return 0f;
            }
            float tax = playerTaxRate < 0f ? 0f : (playerTaxRate > 1f ? 1f : playerTaxRate);
            float raw = killReward * share * (float)Math.Sqrt(totalValue);
            return raw * (1f - tax);
        }

        /// <summary>Single-slot convenience overload of <see cref="ComputePosture(float, float, float, BudgetPosture)"/>.</summary>
        public static BudgetPosture ComputePosture(float balance, float referenceSortieCost, BudgetPosture previous)
        {
            return ComputePosture(balance, 1f, referenceSortieCost, previous);
        }

        /// <summary>Computes airframe reserve scarcity in [0, 1]: 0 when &gt;= 1 usable hull per AI slot, 1 when 0 free/owned hulls remain.</summary>
        public static float ComputeHullScarcity(in AirframeInventory inventory, float aiSlots)
        {
            float slots = aiSlots > 1f ? aiSlots : 1f;
            float hullsPerSlot = inventory.UsableHulls / slots;
            float scarcity = 1f - hullsPerSlot;
            if (scarcity < 0f) return 0f;
            if (scarcity > 1f) return 1f;
            return scarcity;
        }

        /// <summary>
        /// Updates the wallet posture using slot-aware hysteresis thresholds:
        /// <c>r = (balance / max(1, aiSlots)) / clamp(referenceSortieCost, 30, 60)</c>.
        /// Scale-invariant from 1 to 16+ AI slots so a large pooled wallet is evaluated per pilot slot.
        /// </summary>
        public static BudgetPosture ComputePosture(float balance, float aiSlots, float referenceSortieCost, BudgetPosture previous)
        {
            float slots = aiSlots > 1f ? aiSlots : 1f;
            float refCost = referenceSortieCost > 0f ? referenceSortieCost : DefaultReferenceSortieCost;
            if (refCost < MinReferenceSortieCost) refCost = MinReferenceSortieCost;
            else if (refCost > MaxReferenceSortieCost) refCost = MaxReferenceSortieCost;

            float balancePerSlot = balance / slots;
            float r = balancePerSlot / refCost;
            return EvaluatePostureRatio(r, previous);
        }

        /// <summary>How far the match has escalated, 0 to 1 = strategic weapons are cleared. 0 for a mission without a usable threshold.</summary>
        public static float EscalationShare(float escalation, float strategicThreshold)
        {
            if (!(strategicThreshold > 0f) || float.IsInfinity(strategicThreshold) || !(escalation > 0f))
            {
                return 0f;
            }
            return Math.Min(1f, escalation / strategicThreshold);
        }

        /// <summary>
        /// Multiplier of all posture thresholds: 1 at the start, <paramref name="lateScale"/> from <paramref name="escalationShare"/> 1 on.
        /// $40-50M per slot is a normal wallet early on, but little in the endgame. Escalation never falls, so the thresholds never do either.
        /// </summary>
        public static float PhaseScale(float escalationShare, float lateScale)
        {
            float share = !(escalationShare > 0f) ? 0f : Math.Min(1f, escalationShare);
            float late = lateScale > 1f ? lateScale : 1f;
            return 1f + (late - 1f) * share;
        }

        /// <summary>
        /// Airframe-currency-aware posture update: treats ready free-surplus and Director-owned hangar airframes
        /// as secondary wealth (gated by cash readiness so $0 cash cannot leave Austerity) and penalizes the effective
        /// posture ratio when usable reserves drop below 1 hull per AI slot (forcing cash hull purchases).
        /// <paramref name="phaseScale"/> (<see cref="PhaseScale"/>) raises every threshold as the match escalates.
        /// </summary>
        public static BudgetPosture ComputePosture(float balance, float aiSlots, float referenceSortieCost,
            in AirframeInventory inventory, float airframeCurrencyWeight, BudgetPosture previous, out float effectiveRatio, float phaseScale = 1f)
        {
            float slots = aiSlots > 1f ? aiSlots : 1f;
            float refCost = referenceSortieCost > 0f ? referenceSortieCost : DefaultReferenceSortieCost;
            if (refCost < MinReferenceSortieCost) refCost = MinReferenceSortieCost;
            else if (refCost > MaxReferenceSortieCost) refCost = MaxReferenceSortieCost;

            float w = airframeCurrencyWeight < 0f ? 0f : (airframeCurrencyWeight > 1f ? 1f : airframeCurrencyWeight);
            float opReserve = ComputeOperatingReserve(slots);
            float cashReadiness = opReserve > 0.01f ? balance / opReserve : 1f;
            if (cashReadiness < 0f) cashReadiness = 0f;
            else if (cashReadiness > 1f) cashReadiness = 1f;

            float hullValuePerSlot = inventory.UsableHullValue / slots;
            float rawCredit = hullValuePerSlot * w;
            float maxCredit = refCost * MaxAirframeCreditRefFraction;
            float hullCreditPerSlot = (rawCredit > maxCredit ? maxCredit : rawCredit) * cashReadiness;

            float scarcity = ComputeHullScarcity(in inventory, slots);
            float scarcityMult = 1f - MaxHullScarcityPosturePenalty * scarcity;

            float balancePerSlot = balance / slots;
            effectiveRatio = ((balancePerSlot + hullCreditPerSlot) / refCost) * scarcityMult / (phaseScale > 1f ? phaseScale : 1f);
            return EvaluatePostureRatio(effectiveRatio, previous);
        }

        private static BudgetPosture EvaluatePostureRatio(float r, BudgetPosture previous)
        {
            switch (previous)
            {
                case BudgetPosture.Austerity:
                    if (r < 0.60f) return BudgetPosture.Austerity;
                    if (r < 1.15f) return BudgetPosture.Frugal;
                    if (r > 2.50f) return BudgetPosture.Flush;
                    return BudgetPosture.Balanced;

                case BudgetPosture.Frugal:
                    if (r < 0.40f) return BudgetPosture.Austerity;
                    if (r < 1.45f) return BudgetPosture.Frugal;
                    if (r > 2.50f) return BudgetPosture.Flush;
                    return BudgetPosture.Balanced;

                case BudgetPosture.Flush:
                    if (r < 0.40f) return BudgetPosture.Austerity;
                    if (r < 1.15f) return BudgetPosture.Frugal;
                    if (r >= 2.15f) return BudgetPosture.Flush;
                    return BudgetPosture.Balanced;

                default: // Balanced
                    if (r < 0.40f) return BudgetPosture.Austerity;
                    if (r < 1.15f) return BudgetPosture.Frugal;
                    if (r > 2.50f) return BudgetPosture.Flush;
                    return BudgetPosture.Balanced;
            }
        }

        /// <summary>
        /// Exposes the clamped per-slot reference cost and per-slot dollar thresholds for posture transitions
        /// so Debug UI and diagnostics always mirror <see cref="ComputePosture(float, float, float, BudgetPosture)"/>.
        /// </summary>
        public static void PostureThresholds(float referenceSortieCost, out float refCost,
            out float austerityEnter, out float austerityExit,
            out float frugalEnter, out float frugalExit,
            out float flushExit, out float flushEnter, float phaseScale = 1f)
        {
            refCost = referenceSortieCost > 0f ? referenceSortieCost : DefaultReferenceSortieCost;
            if (refCost < MinReferenceSortieCost) refCost = MinReferenceSortieCost;
            else if (refCost > MaxReferenceSortieCost) refCost = MaxReferenceSortieCost;

            float unit = refCost * (phaseScale > 1f ? phaseScale : 1f);
            austerityEnter = unit * 0.40f;
            austerityExit = unit * 0.60f;
            frugalEnter = unit * 1.15f;
            frugalExit = unit * 1.45f;
            flushExit = unit * 2.15f;
            flushEnter = unit * 2.50f;
        }

        /// <summary>Rich enough to fly only the best types and their equals: Flush, or the upper half of Balanced.</summary>
        public static bool PrefersTopAirframes(in EconomyContext ctx)
        {
            return ctx.Enabled && (ctx.Posture == BudgetPosture.Flush
                || (ctx.Posture == BudgetPosture.Balanced && ctx.PostureRatio >= TopAirframeRatio));
        }

        /// <summary>Exposes the active ROI slope, fresh-hull penalty, mount cost slope, and reuse bonus for a posture.</summary>
        public static void PostureTuning(BudgetPosture posture, out float roiK, out float freshBuyMult,
            out float mountK, out float reuseBonus)
        {
            switch (posture)
            {
                case BudgetPosture.Flush:
                    roiK = 0.12f;
                    freshBuyMult = 1.05f;
                    mountK = 0f;
                    reuseBonus = 1.15f;
                    break;
                case BudgetPosture.Frugal:
                    roiK = 1.25f;
                    freshBuyMult = 0.60f;
                    mountK = 0.055f;
                    reuseBonus = 1.30f;
                    break;
                case BudgetPosture.Austerity:
                    roiK = 2.00f;
                    freshBuyMult = 0.40f;
                    mountK = 0.12f;
                    reuseBonus = 1.30f;
                    break;
                default: // Balanced
                    roiK = 0.65f;
                    freshBuyMult = 0.80f;
                    mountK = 0.015f;
                    reuseBonus = 1.15f;
                    break;
            }
        }

        /// <summary>
        /// Active single-hull purchase cap for <paramref name="ctx"/> (in $M; <see cref="FlushHullBalanceShare"/> of the balance in Flush).
        /// In Austerity, returns <c>25f</c> (applicable to urgent defensive sorties only).
        /// </summary>
        public static float MaxHullPurchaseCap(in EconomyContext ctx)
        {
            float perSlot = ctx.BalancePerSlot;
            switch (ctx.Posture)
            {
                case BudgetPosture.Austerity:
                    return 25f;
                case BudgetPosture.Frugal:
                    return Math.Min(ctx.Balance * 0.35f, Math.Max(perSlot * 1.25f, 35f));
                case BudgetPosture.Balanced:
                    return Math.Min(ctx.Balance * 0.45f, Math.Max(perSlot * 2.0f, 75f));
                default: // Flush
                    return ctx.Balance * FlushHullBalanceShare;
            }
        }

        /// <summary>
        /// Evaluates affordability and returns the exact <see cref="AffordabilityBlockReason"/> when blocked. <paramref name="laserBmd"/>:
        /// a laser sortie against Piledrivers, flown by an AWACS airframe as an intercept, has the hull cap of an AWACS.
        /// </summary>
        public static AffordabilityBlockReason CheckAffordability(in EconomyContext ctx, in SortieCost cost, MissionType role, float priority,
            bool laserBmd = false, bool neededLaser = false)
        {
            if (!ctx.Enabled)
            {
                return AffordabilityBlockReason.None;
            }
            float upfront = cost.UpfrontCost;
            if (upfront <= 0.001f)
            {
                return AffordabilityBlockReason.None;
            }
            if (cost.HullPurchaseCost > 0.001f && PurchaseHeldFor(in ctx, role) && !(neededLaser && ctx.AllowLaserPurchase))
            {
                return AffordabilityBlockReason.PurchaseHeld;
            }
            if (upfront > ctx.Balance + 0.001f)
            {
                return AffordabilityBlockReason.Cash;
            }

            bool urgent = role == MissionType.Intercept || role == MissionType.Cap || role == MissionType.Escort
                || role == MissionType.Awacs || role == MissionType.Soj || priority >= 80f;

            if (cost.HullPurchaseCost > 0.001f)
            {
                float reserve = ctx.OperatingReserve > 0f ? ctx.OperatingReserve : 0f;
                float reserveFloor = urgent ? reserve * 0.35f : reserve;
                if (ctx.Balance - upfront < reserveFloor - 0.001f)
                {
                    return AffordabilityBlockReason.OperatingReserve;
                }

                if (ctx.Posture == BudgetPosture.Austerity)
                {
                    if (!urgent || cost.HullPurchaseCost > 25.001f)
                    {
                        return AffordabilityBlockReason.PostureHullCap;
                    }
                }
                else
                {
                    float maxHull = MaxHullPurchaseCap(in ctx);
                    bool awacsHull = role == MissionType.Awacs || laserBmd;
                    if (awacsHull || role == MissionType.Soj)
                    {
                        // Singleton force-multiplier EW/AWACS airframes (Medusa $145M, Mercator $280M) are not capped by per-slot fighter budgets.
                        maxHull = Math.Max(maxHull, ctx.Balance * (awacsHull ? AwacsHullBalanceShare : SupportHullBalanceShare));
                    }
                    if (cost.HullPurchaseCost > maxHull + 0.001f)
                    {
                        return AffordabilityBlockReason.PostureHullCap;
                    }
                }
            }

            if (ctx.ReservedSavings <= 0f || urgent || upfront <= 2f)
            {
                return AffordabilityBlockReason.None;
            }
            return ctx.Balance - upfront >= ctx.ReservedSavings - 0.001f
                ? AffordabilityBlockReason.None
                : AffordabilityBlockReason.Savings;
        }

        /// <summary>
        /// Hard affordability check. Weapon-only sorties (free faction surplus or owned hangar hulls) are only gated
        /// by cash balance and routine savings. Fresh hull purchases must preserve <see cref="EconomyContext.OperatingReserve"/>
        /// and respect posture-based single-hull spend caps so the Director cannot bankrupt its fleet on luxury hulls.
        /// </summary>
        public static bool CanAfford(in EconomyContext ctx, in SortieCost cost, MissionType role, float priority)
        {
            return CheckAffordability(in ctx, in cost, role, priority) == AffordabilityBlockReason.None;
        }

        /// <summary>
        /// Cost-effectiveness multiplier in [0.12, 1.30] applied to sortie option score.
        /// Penalizes overkill loadouts, fresh hull purchases when free surplus exists, and high-attrition hulls
        /// on low-value targets, scaling smoothly with <see cref="BudgetPosture"/>.
        /// </summary>
        public static float CostEffectivenessFactor(in SortieCost cost, float targetValue, float estimatedLossProb,
            in EconomyContext ctx, MissionType role, bool usesDirectorOwnedHull)
        {
            if (!ctx.Enabled)
            {
                return 1f;
            }
            float strength = ctx.FrugalityStrength < 0f ? 0f : ctx.FrugalityStrength;
            if (strength <= 0.001f)
            {
                return 1f;
            }

            float lossProb = estimatedLossProb < 0.03f ? 0.03f : (estimatedLossProb > 0.90f ? 0.90f : estimatedLossProb);
            float baseAttritionW = ctx.AttritionWeight > 0f ? ctx.AttritionWeight : DefaultAttritionWeight;
            float missionGen = ctx.EffectiveMissionGenerosity;
            float scarcity = ctx.HullScarcity < 0f ? 0f : (ctx.HullScarcity > 1f ? 1f : ctx.HullScarcity);
            // Harsh mission economies (poor kill rewards / low passive income) and empty airframe reserves make hull losses harder to recover from.
            float attritionW = baseAttritionW
                * (1f + Math.Max(0f, 1f - missionGen) * 0.60f)
                * (1f + scarcity * 0.35f);
            float hullCashWeight = ctx.Posture == BudgetPosture.Flush ? 0.15f : 0.90f;
            float expectedCost = cost.LoadoutCost
                + cost.HullPurchaseCost * hullCashWeight
                + cost.HullReplacementValue * lossProb * attritionW;

            bool defensiveOrSupport = role == MissionType.Cap || role == MissionType.Intercept
                || role == MissionType.Escort || role == MissionType.Awacs;
            // Cap single-sortie target value so large multi-unit ground clusters ($300M+) don't erase cost discipline.
            float clampedTarget = defensiveOrSupport
                ? Math.Min(Math.Max(targetValue, 45f), 95f)
                : Math.Min(Math.Max(targetValue, 12f), 120f);

            // Scale effective target payoff by mission kill-reward generosity (dampened for defensive/support roles so home defence isn't paralyzed).
            float krIdx = ctx.EffectiveKillRewardIndex;
            float clampedKr = krIdx < 0.35f ? 0.35f : (krIdx > 1.50f ? 1.50f : krIdx);
            float rewardScale = defensiveOrSupport ? (1f + (clampedKr - 1f) * 0.50f) : clampedKr;
            float effectiveTarget = Math.Max(8f, clampedTarget * rewardScale);

            float costRatio = expectedCost / effectiveTarget;
            float postureK;
            switch (ctx.Posture)
            {
                case BudgetPosture.Flush: postureK = 0.12f; break;
                case BudgetPosture.Frugal: postureK = 1.25f; break;
                case BudgetPosture.Austerity: postureK = 2.00f; break;
                default: postureK = 0.65f; break;
            }

            float excess = Math.Max(0f, costRatio - 0.30f);
            float factor = 1f / (1f + postureK * strength * excess);

            // Discourage impulse-buying a brand-new hull when funds are not Flush; in Flush, slightly prefer buying
            // into the Director's hangar to preserve faction reserves for teammates and enable heavy airframes.
            if (cost.HullPurchaseCost > 0.001f)
            {
                float buyMult;
                switch (ctx.Posture)
                {
                    case BudgetPosture.Flush: buyMult = ctx.PreferPurchaseWhenFlush ? 1.05f : 1.00f; break;
                    case BudgetPosture.Frugal: buyMult = 0.60f; break;
                    case BudgetPosture.Austerity: buyMult = 0.40f; break;
                    default: buyMult = 0.80f; break;
                }
                if (buyMult < 1f)
                {
                    // Scale surcharge by frugalityStrength (clamped to [0, 1.5] interpolation around 1.0).
                    float s = strength > 1.5f ? 1.5f : strength;
                    float adjusted = 1f - (1f - buyMult) * s;
                    if (adjusted < 0.25f) adjusted = 0.25f;
                    factor *= adjusted;
                }
                else
                {
                    factor *= buyMult;
                }
            }

            if (factor < 0.12f)
            {
                factor = 0.12f;
            }

            // Encourage reusing airframes already purchased into the Director's hangar.
            if (usesDirectorOwnedHull && cost.HullPurchaseCost <= 0.001f)
            {
                float reuseBonus = ctx.Posture == BudgetPosture.Frugal || ctx.Posture == BudgetPosture.Austerity ? 1.30f : 1.15f;
                factor *= reuseBonus;
            }

            return factor;
        }

        /// <summary>
        /// Multiplier in [0.30, 1] (defensive roles [0.45, 1]) for what a sortie is expected to bring in against what it is expected to
        /// use up. A kill pays about the square root of the target's value, so an expensive hull that is likely to be lost never earns
        /// its price back; the mission itself is worth something too (more with priority), or nobody would fly at all. A score
        /// penalty only: it chooses the cheaper way to do the job and blocks nothing. When Flush it is weak and concerns bought
        /// hulls only. No effect for AWACS / SOJ, which have purchase limits instead.
        /// </summary>
        public static float ExpectedReturnFactor(in SortieCost cost, float targetIncome, float priority, float lossProb,
            in EconomyContext ctx, MissionType role)
        {
            if (!ctx.Enabled || !ctx.ExpectedIncomeScoring || (ctx.Posture == BudgetPosture.Flush && cost.HullPurchaseCost <= 0.001f)
                || role == MissionType.Awacs || role == MissionType.Soj || ctx.FrugalityStrength <= 0.001f)
            {
                return 1f;
            }
            bool defensive = role == MissionType.Cap || role == MissionType.Intercept || role == MissionType.Escort;
            float loss = lossProb < 0f ? 0f : (lossProb > 1f ? 1f : lossProb);
            float urgency = priority < 0f ? 0f : (priority > 100f ? 100f : priority);
            float missionValue = (defensive ? 20f : 10f) + 0.2f * urgency;
            float income = Math.Max(0f, targetIncome) * ExpectedKillShare * (1f - 0.5f * loss);
            float ratio = (cost.LoadoutCost + cost.HullReplacementValue * loss) / (missionValue + income);
            float k = ctx.Posture == BudgetPosture.Austerity ? 0.9f : ctx.Posture == BudgetPosture.Frugal ? 0.6f
                : ctx.Posture == BudgetPosture.Flush ? FlushReturnSlope : 0.35f;
            float factor = 1f / (1f + k * ctx.FrugalityStrength * Math.Max(0f, ratio - 1f));
            return Math.Max(factor, defensive ? 0.45f : 0.30f);
        }

        /// <summary>
        /// Soft per-mount cost multiplier used during composed loadout generation when funds are tight.
        /// Keeps expensive standoff/cruise mounts competitive when needed for AD penetration, while favoring
        /// cheaper rockets/bombs when the target is soft or funds are low.
        /// </summary>
        public static float MountCostFactor(float mountCost, BudgetPosture posture, float frugalityStrength)
        {
            if (mountCost <= 0.5f || frugalityStrength <= 0.001f || posture == BudgetPosture.Flush)
            {
                return 1f;
            }
            float k;
            switch (posture)
            {
                case BudgetPosture.Balanced: k = 0.015f; break;
                case BudgetPosture.Frugal: k = 0.055f; break;
                case BudgetPosture.Austerity: k = 0.12f; break;
                default: k = 0f; break;
            }
            float f = 1f / (1f + k * frugalityStrength * mountCost);
            return f < 0.35f ? 0.35f : f;
        }

        /// <summary>Short human-readable label for Debug UI and traces.</summary>
        public static string PostureName(BudgetPosture posture)
        {
            switch (posture)
            {
                case BudgetPosture.Flush: return "FLUSH";
                case BudgetPosture.Frugal: return "FRUGAL";
                case BudgetPosture.Austerity: return "AUSTERITY";
                default: return "BALANCED";
            }
        }
    }
}

using BepInEx.Configuration;

namespace Nucleus.Core
{
    /// <summary>
    /// Config for the AI Director Economy &amp; Cost-Effectiveness system (<c>[Director.Economy]</c>).
    /// Server-authoritative (100% compatible with vanilla MP clients). All values apply live.
    /// </summary>
    internal static class EconomyConfig
    {
        public static ConfigEntry<bool> EnabledEntry;
        public static ConfigEntry<float> AiSlotShareWeightEntry;
        public static ConfigEntry<bool> ProtectPlayerRegularIncomeEntry;
        public static ConfigEntry<float> StartingAllowanceMultiplierEntry;
        public static ConfigEntry<bool> AllowAirframePurchaseEntry;
        public static ConfigEntry<bool> PreferPurchaseWhenFlushEntry;
        public static ConfigEntry<bool> ChargeMunitionsEntry;
        public static ConfigEntry<float> FrugalityStrengthEntry;
        public static ConfigEntry<float> AttritionWeightEntry;
        public static ConfigEntry<float> AirframeCurrencyWeightEntry;
        public static ConfigEntry<float> LateGameThresholdScaleEntry;
        public static ConfigEntry<bool> EconomyRiskScalingEntry;
        public static ConfigEntry<float> EconomyRiskStrengthEntry;

        public static ConfigEntry<bool> ExpectedIncomeScoringEntry;
        public static ConfigEntry<bool> ObservedLossesEntry;
        public static ConfigEntry<float> SojPurchaseCooldownEntry;
        public static ConfigEntry<bool> SupportPurchaseLimitEntry;
        public static ConfigEntry<bool> ReuseOrphanedSortiesEntry;
        public static ConfigEntry<float> PurchaseMinRequestAgeEntry;

        public static bool ExpectedIncomeScoring => ExpectedIncomeScoringEntry == null || ExpectedIncomeScoringEntry.Value;
        public static bool ObservedLosses => ObservedLossesEntry == null || ObservedLossesEntry.Value;
        public static float SojPurchaseCooldown => SojPurchaseCooldownEntry != null ? SojPurchaseCooldownEntry.Value : 60f;
        public static bool SupportPurchaseLimit => SupportPurchaseLimitEntry == null || SupportPurchaseLimitEntry.Value;
        public static bool ReuseOrphanedSorties => ReuseOrphanedSortiesEntry == null || ReuseOrphanedSortiesEntry.Value;
        public static float PurchaseMinRequestAge => PurchaseMinRequestAgeEntry != null ? PurchaseMinRequestAgeEntry.Value : 30f;
        public static bool Enabled => EnabledEntry == null || EnabledEntry.Value;
        public static float AiSlotShareWeight => AiSlotShareWeightEntry != null ? AiSlotShareWeightEntry.Value : 1.0f;
        public static bool ProtectPlayerRegularIncome => ProtectPlayerRegularIncomeEntry == null || ProtectPlayerRegularIncomeEntry.Value;
        public static float StartingAllowanceMultiplier => StartingAllowanceMultiplierEntry != null ? StartingAllowanceMultiplierEntry.Value : 1.0f;
        public static bool AllowAirframePurchase => AllowAirframePurchaseEntry == null || AllowAirframePurchaseEntry.Value;
        public static bool PreferPurchaseWhenFlush => PreferPurchaseWhenFlushEntry == null || PreferPurchaseWhenFlushEntry.Value;
        public static bool ChargeMunitions => ChargeMunitionsEntry == null || ChargeMunitionsEntry.Value;
        public static float FrugalityStrength => FrugalityStrengthEntry != null ? FrugalityStrengthEntry.Value : 1.0f;
        public static float AttritionWeight => AttritionWeightEntry != null ? AttritionWeightEntry.Value : 0.35f;
        public static float AirframeCurrencyWeight => AirframeCurrencyWeightEntry != null ? AirframeCurrencyWeightEntry.Value : 0.25f;
        public static float LateGameThresholdScale => LateGameThresholdScaleEntry != null ? LateGameThresholdScaleEntry.Value
            : Pure.Director.EconomyEvaluator.DefaultLateGameThresholdScale;
        public static bool EconomyRiskScaling => EconomyRiskScalingEntry == null || EconomyRiskScalingEntry.Value;
        public static float EconomyRiskStrength => EconomyRiskStrengthEntry != null ? EconomyRiskStrengthEntry.Value : 1.0f;

        public static void Bind(ConfigFile cfg)
        {
            const string section = "Director.Economy";

            EnabledEntry = cfg.Bind(section, "Enabled", true,
                "Enable the AI Director economy & cost-effectiveness system (server only, vanilla-client safe). "
                + "Gives each faction's AI Director its own wallet funded by FactionHQ.DistributeFunds (AI slots as virtual players) "
                + "and AI kill rewards (1 - playerTaxRate), charges munitions and purchased airframes, refunds unused stores on landing, "
                + "and applies ROI / frugality / risk scoring in sortie and loadout selection.");

            AiSlotShareWeightEntry = cfg.Bind(section, "AiSlotShareWeight", 1.0f,
                new ConfigDescription("Virtual player weight per active AI slot (combat + dedicated logistics) when FactionHQ.DistributeFunds calculates the Director's share (1.0 = 1 AI slot equals 1 player).",
                    new AcceptableValueRange<float>(0f, 3f)));

            ProtectPlayerRegularIncomeEntry = cfg.Bind(section, "ProtectPlayerRegularIncome", true,
                "On mixed factions (human players + allied AI), satisfy human players' DistributeFunds share first when factionFunds is tight so allied bots never starve players.");

            StartingAllowanceMultiplierEntry = cfg.Bind(section, "StartingAllowanceMultiplier", 1.0f,
                new ConfigDescription("Initial Director balance multiplier: AI slots * playerJoinAllowance * multiplier (1.0 = same starting allowance per AI slot as a joining player), but no more than the faction's funds, or $20M per slot where it has less.",
                    new AcceptableValueRange<float>(0f, 5f)));

            AllowAirframePurchaseEntry = cfg.Bind(section, "AllowAirframePurchase", true,
                "Hybrid airframe ownership: free faction surplus above reserve costs $0 hull; when surplus is exhausted or at reserve, "
                + "the Director may purchase airframes (AircraftDefinition.value) into its own reusable DirectorOwnedAirframes hangar without touching player reserves.");

            PreferPurchaseWhenFlushEntry = cfg.Bind(section, "PreferPurchaseWhenFlush", true,
                "When wallet posture is FLUSH (and AllowAirframePurchase is true), prioritize purchasing fresh Director-owned airframes "
                + "over taking free faction surplus airframes, preserving team reserves for human players and unlocking heavy airframes (e.g. Darkreach, Alkyon). One airframe may cost at most half of the balance.");

            ChargeMunitionsEntry = cfg.Bind(section, "ChargeMunitions", true,
                "Charge the Director wallet for sortie weapons & cargo (WeaponManager.GetCurrentValue) on launch and refund unused stores on safe landing.");

            FrugalityStrengthEntry = cfg.Bind(section, "FrugalityStrength", 1.0f,
                new ConfigDescription("Strength of cost-effectiveness (ROI) and frugality weighting in SortieChoice and composed loadouts (0 = hard affordability gate only, 1 = default, 2 = aggressive frugality).",
                    new AcceptableValueRange<float>(0f, 3f)));

            AttritionWeightEntry = cfg.Bind(section, "AttritionWeight", 0.35f,
                new ConfigDescription("Weight of expected airframe loss cost (HullValue * EstimatedLossProb) in ROI scoring, discouraging suiciding expensive bombers on low-value targets.",
                    new AcceptableValueRange<float>(0f, 2f)));

            AirframeCurrencyWeightEntry = cfg.Bind(section, "AirframeCurrencyWeight", 0.25f,
                new ConfigDescription("Weight of ready free-surplus and Director-owned hangar airframe value when evaluating BudgetPosture (0 = cash only, 0.25 = default, 1.0 = full airframe value credit).",
                    new AcceptableValueRange<float>(0f, 1f)));

            LateGameThresholdScaleEntry = cfg.Bind(section, "LateGameThresholdScale", Pure.Director.EconomyEvaluator.DefaultLateGameThresholdScale,
                new ConfigDescription("How much more money per AI slot every budget posture needs once the mission's strategic escalation threshold is reached; grows evenly from 1 at the start (1 = the same all match).",
                    new AcceptableValueRange<float>(1f, 3f)));

            ExpectedIncomeScoringEntry = cfg.Bind(section, "ExpectedIncomeScoring", true,
                "Weigh the kill income a sortie can expect (about the square root of the target's value) and the worth of its mission against the hull it is likely to lose. "
                + "Prefers the cheaper airframe that does the job; never forbids a sortie. In the FLUSH posture it is weak and concerns bought airframes only.");

            ObservedLossesEntry = cfg.Bind(section, "ObservedLosses", true,
                "Correct the loss estimate of a sortie by the losses this match has shown for its role and aircraft type.");

            SupportPurchaseLimitEntry = cfg.Bind(section, "SupportPurchaseLimit", true,
                "Buy no second AWACS / jammer aircraft while a bought or owned one flies the role. The relief of an AWACS that is about to go home is exempt, "
                + "and a lost AWACS is replaced at once. Free and already owned airframes may always fly.");

            SojPurchaseCooldownEntry = cfg.Bind(section, "SojPurchaseCooldown", 60f,
                new ConfigDescription("Seconds after the loss of a jammer aircraft in which no new one is bought (the risk map learns what killed it first). Not for AWACS.",
                    new AcceptableValueRange<float>(0f, 1800f)));

            ReuseOrphanedSortiesEntry = cfg.Bind(section, "ReuseOrphanedSorties", true,
                "Give a request the fitting aircraft that is still taxiing or taking off for a request that ended meanwhile, instead of launching another one.");

            PurchaseMinRequestAgeEntry = cfg.Bind(section, "PurchaseMinRequestAge", 30f,
                new ConfigDescription("A hull is bought only for a request at least this old, s (standing, support, AWACS and missile-defence tasks and the FLUSH posture are exempt). "
                    + "Free and owned airframes do not wait.",
                    new AcceptableValueRange<float>(0f, 300f)));

            EconomyRiskScalingEntry = cfg.Bind(section, "EconomyRiskScaling", true,
                "Scale strategic mission ALR, live sortie ALR (especially cash-purchased hulls), BVR defensiveness, and RolePools defence shift from budget posture, airframe reserve scarcity, and mission kill-reward generosity.");

            EconomyRiskStrengthEntry = cfg.Bind(section, "EconomyRiskStrength", 1.0f,
                new ConfigDescription("Overall strength of economy-driven risk tolerance and defensive posture adjustments (0 = off, 1 = default, 2 = maximally cautious).",
                    new AcceptableValueRange<float>(0f, 2f)));
        }
    }
}

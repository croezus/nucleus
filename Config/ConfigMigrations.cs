using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;

namespace Nucleus.Core
{
    /// <summary>
    /// One-time changes to a saved config when a default changes on purpose. BepInEx keeps a saved value over a new default
    /// (the 0.2.1 lesson: a run silently kept the old radar delays), so a changed default must be forced once.
    /// <c>General.ConfigVersion</c> records the last migration applied; a fresh config file (created by this start) jumps straight to <see cref="Current"/>; an old one at 0 gets every step, which
    /// only writes the defaults it already has.
    /// </summary>
    internal static class ConfigMigrations
    {
        /// <summary>The config version of this build: bumped whenever a default changes on purpose.</summary>
        public const int Current = 49;

        public static ConfigEntry<int> Version;

        /// <summary>What the last <see cref="Apply"/> changed, for the startup log.</summary>
        public static readonly List<string> Applied = new List<string>();

        public static void Apply(ConfigFile cfg, bool freshFile = false)
        {
            Applied.Clear();
            Version = cfg.Bind("General", "ConfigVersion", 0,
                "Last config migration applied (set by the mod, do not edit). A migration forces a deliberately changed default once.");
            int v = Version.Value;
            if (v >= Current)
            {
                return;
            }
            if (freshFile)
            {
                // 0.22.9+: a brand-new file already has every current default; replaying the steps only logged a
                // back-and-forth of old values (3 -> 4.5 -> 7.5 -> 3 ...) on a first start.
                Version.Value = Current;
                cfg.Save();
                return;
            }
            // 0.16.0 (the reset): the steps of 0.12.0 and 0.15.0 touched only modules now in Shelved/; their sections stay in an
            // existing .cfg as orphans, which BepInEx ignores. No step of its own.
            if (v < 17)
            {
                // 0.16.2: open flight-assist-off envelope for high-AoA breaks/turns (FBW blends over ~1 s).
                Force(BrainConfig.AssistMaxOff, 4.5f, "Brain.FlightAssist.MaxOffSeconds");
                Force(BrainConfig.AssistMinDwell, 1.5f, "Brain.FlightAssist.MinDwellSeconds");
            }
            if (v < 18)
            {
                // 0.16.2: allow full 1-circle / kill-pull high-AoA turns without premature MaxOff cutoff.
                Force(BrainConfig.AssistMaxOff, 7.5f, "Brain.FlightAssist.MaxOffSeconds");
            }
            if (v < 19)
            {
                // 0.16.2: honest memory (own eyes, per-sensor memory); the true-kinematics cheat is off by default.
                Force(AssistConfig.TrueKinematics, false, "Assist.TrueKinematics");
            }
            if (v < 20)
            {
                // 0.17.1: tighten pre-emptive flare envelope (fewer wasted flares at 3.7 km).
                Force(TacticsConfig.PreemptiveRange, 2400f, "Tactics.PreemptiveFlares.RangeMeters");
                Force(TacticsConfig.PreemptiveNoseAngle, 30f, "Tactics.PreemptiveFlares.NoseAngle");
            }
            if (v < 21)
            {
                // 0.20.2: disable FormationLanding by default (vanilla glideslope PID fights lateral offsets) and shorten IdleGraceSeconds.
                Force(AirfieldConfig.FormationLanding, false, "Airfield.FormationLanding");
                Force(DirectorConfig.IdleGraceSeconds, 45f, "Director.Idle.GraceSeconds");
            }
            if (v < 22)
            {
                // 0.20.8: bolder ALR defaults so strikers and fighters commit to the front instead of sitting back behind IR SAMs.
                Force(RiskConfig.PkSamIr, 0.28f, "RiskMap.Threats.PkIrSam");
                Force(RiskConfig.AlrStrike, 0.42f, "RiskMap.Routes.AlrStrike");
                Force(RiskConfig.AlrFighter, 0.65f, "RiskMap.Routes.AlrFighter");
                Force(DirectorConfig.AlrStrike, 0.42f, "Director.Alr.Strike");
                Force(DirectorConfig.AlrEscort, 0.65f, "Director.Alr.Escort");
                Force(DirectorConfig.AlrCap, 0.65f, "Director.Alr.Cap");
            }
            if (v < 23)
            {
                // 0.21.1: widen Flight Assist OFF envelope for WVR max turn-rate/radius pulls (still bounded by GlocModel & EnergyFloor).
                Force(BrainConfig.AssistMinEffort, 1.2f, "Brain.FlightAssist.MinEffort");
                Force(BrainConfig.AssistSnapAta, 180f, "Brain.FlightAssist.SnapAtaDeg");
                Force(BrainConfig.AssistSnapRange, 5500f, "Brain.FlightAssist.SnapRangeMeters");
                Force(BrainConfig.AssistAlphaMargin, 11f, "Brain.FlightAssist.AlphaMarginDeg");
            }
            if (v < 24)
            {
                // 0.22.3: disciplined human-like Flight Assist OFF bursts (prevent 7.5 s post-stall energy bleed in WVR).
                Force(BrainConfig.AssistEnergyFloor, 0.68f, "Brain.FlightAssist.EnergyFloor");
                Force(BrainConfig.AssistEnterSpeed, 0.78f, "Brain.FlightAssist.EnterSpeed");
                Force(BrainConfig.AssistMaxOff, 3.0f, "Brain.FlightAssist.MaxOffSeconds");
                Force(BrainConfig.AssistMinDwell, 2.0f, "Brain.FlightAssist.MinDwellSeconds");
                Force(BrainConfig.AssistSnapRange, 2200f, "Brain.FlightAssist.SnapRangeMeters");
            }
            if (v < 25)
            {
                // 0.22.5: Engagement + Detection split with range-decaying lethality and very red close-range SPAAG.
                Force(RiskConfig.PkGun, 0.78f, "RiskMap.Threats.PkGun");
                Force(RiskConfig.PkSamRadar, 0.65f, "RiskMap.Threats.PkRadarSam");
                Force(RiskConfig.PkSamIr, 0.48f, "RiskMap.Threats.PkIrSam");
                Force(RiskConfig.PkSamOther, 0.45f, "RiskMap.Threats.PkOtherSam");
                Force(RiskConfig.FullFraction, 0.35f, "RiskMap.Threats.FullPkFraction");
            }
            if (v < 26)
            {
                // 0.22.6: tighten vanilla afterburner range and add realistic combat fuel margin.
                Force(BrainConfig.PowerVanillaFightRange, 15f, "Brain.Power.VanillaFightRangeKm");
                Force(DirectorConfig.FuelMinFraction, 0.40f, "Director.Fuel.MinFraction");
                Force(DirectorConfig.FuelCombatSeconds, 150f, "Director.Fuel.CombatSeconds");
            }
            if (v < 27)
            {
                // 0.22.9: 1 AI slot = 1 full player share in DistributeFunds (includes dedicated logistics slots).
                Force(EconomyConfig.AiSlotShareWeightEntry, 1.0f, "Director.Economy.AiSlotShareWeight");
            }
            if (v < 28)
            {
                // 0.22.9+: tune datalink pre-warning horizon to 12.5 s so AI reacts in the 10–12 s window (vs vanilla ~5 s) without premature 30 s BVR aborts.
                Force(BrainConfig.DatalinkHorizonSeconds, 12.5f, "Brain.MissileDefeat.DatalinkHorizonSeconds");
            }
            if (v < 29)
            {
                // 0.22.9+: raise default MaxInterceptRequests from 2 to 3 (with 1 rear-intruder reservation) so frontline dogfights never starve deep-strike defence.
                Force(DirectorConfig.MaxInterceptRequests, 3, "Director.Sources.MaxInterceptRequests");
            }
            if (v < 30)
            {
                // 0.22.9+: lower MechanicalAlrMultiplier from 1.2 -> 1.0 so small-bay UCAVs (Q-4D Hammerhead) stay cautious by default and improve hangar reuse.
                Force(RiskConfig.MechanicalAlrMultiplier, 1.0f, "RiskMap.Routes.MechanicalAlrMultiplier");
            }
            if (v < 31)
            {
                // 0.22.9+: lower StealthMinFactor from 0.30 -> 0.18 so ultra-stealth aircraft (Alkyon 0.0025^0.25 = 0.224, Vortex 0.001^0.25 = 0.178) are not artificially clamped.
                Force(RiskConfig.StealthMinFactor, 0.18f, "RiskMap.Threats.StealthMinFactor");
            }
            if (v < 32)
            {
                // 0.22.9+: enable AI Director Economy by default (with airframe-currency posture, mission-economy awareness, and paid-sortie risk scaling).
                Force(EconomyConfig.EnabledEntry, true, "Director.Economy.Enabled");
            }
            if (v < 33)
            {
                // 0.22.9+: relax Stratobomb AWACS avoid radius (50 -> 32 km, matching stealth RCS detection reach) and concurrency/cooldown defaults.
                Force(DirectorConfig.StratobombAwacsAvoidRadius, 32000f, "Director.Stratobomb.AwacsAvoidRadiusMeters");
                Force(DirectorConfig.StratobombMaxActive, 2, "Director.Stratobomb.MaxActive");
                Force(DirectorConfig.StratobombCooldownSeconds, 90f, "Director.Stratobomb.CooldownSeconds");
            }
            if (v < 34)
            {
                // 0.22.9+: disable LastDitch by default so bots commit to radar notches, clutter dives, and terrain masking (reworked orthogonal snap remains opt-in).
                Force(TacticsConfig.LastDitch, false, "Tactics.MissileDefence.LastDitch");
            }
            if (v < 35)
            {
                // 0.22.9 ace pass (V5): every bot is an ace now, and an ace turns with the lift vector instead of the predictable level turn.
                Force(BrainConfig.FlatTurnMaxSkill, 1.5f, "Brain.Control.FlatTurnMaxSkill");
            }
            if (v < 36)
            {
                // Bots flew out with 40 % fuel, burnt more than planned and ran dry.
                Force(DirectorConfig.FuelMinFraction, 0.70f, "Director.Fuel.MinFraction");
            }
            if (v < 37)
            {
                // Stratobombers climbed at 10-28 deg with speed to spare.
                Force(BrainConfig.StratobombClimbAngle, 50f, "Brain.Stratobomb.ClimbAngleDeg");
            }
            if (v < 38)
            {
                // Five altitude bands instead of four: the low band ends at 304 m, not at 1000 m.
                Force(RiskConfig.LowTop, RiskBands.DefaultLowTop, "RiskMap.Bands.LowTopMeters");
            }
            if (v < 39)
            {
                // The autopilot stops at 51.6 deg: a dive planned at 60 deg started 2.5 km late and passed the target.
                Force(BrainConfig.StratobombDiveAngle, StratobombTuning.Default.DiveAngleDeg, "Brain.Stratobomb.DiveAngleDeg");
            }
            if (v < 40)
            {
                // Tracker #59: a nuclear bomb needs at least 1 s above its arming delay, so the window opens earlier.
                Force(BrainConfig.StratobombNukeArmMargin, StratobombTuning.Default.NukeArmMarginSeconds, "Brain.Stratobomb.NukeArmMarginSeconds");
            }
            if (v < 41)
            {
                // Tracker #64: logistics is a part of the AI Director.
                MoveSection(cfg, LogisticsConfig.OldSection, LogisticsConfig.Section);
            }
            if (v < 42)
            {
                // Tracker #73: a second AWACS also in middle-sized matches.
                Force(DirectorConfig.AwacsSecondStationMinLimit, 8, "Director.Support.AwacsSecondStationMinLimit");
            }
            if (v < 43)
            {
                // A Hammerhead took a quarter of a slot: up to 8 per side at an AI limit of 16, over 50 bots in a match.
                Force(DirectorConfig.UcavSlotWeight, Pure.Director.SortieGates.DefaultUcavSlotWeight, "Director.Sortie.UcavSlotWeight");
            }
            if (v < 44)
            {
                // Tracker #96: now for IR missiles only, which flares mostly defeat; radar missiles have RadarReleaseTti.
                Force(BrainConfig.StratobombEmergencyTti, StratobombTuning.Default.EmergencyReleaseTti, "Brain.Stratobomb.EmergencyReleaseTti");
            }
            if (v < 46)
            {
                // Tracker #98: a drive of up to 15 km took 8-16 min, two of three vehicles never arrived, and nothing was flown in meanwhile.
                // Since 46 the limit is the length of the road, not the straight line.
                Force(LogisticsConfig.MaxGroundDriveMeters, LogisticsTuning.DefaultMaxGroundDriveMeters, "Director.Logistics.MaxGroundDriveMeters");
            }
            if (v < 47)
            {
                // V9: with 2200 m / 180° every hard turn near a player was flown with assist off, at 24–33° AoA, and lost 80 m/s in 7 s.
                Force(BrainConfig.AssistSnapRange, 1200f, "Brain.FlightAssist.SnapRangeMeters");
                Force(BrainConfig.AssistSnapAta, 55f, "Brain.FlightAssist.SnapAtaDeg");
            }
            if (v < 48)
            {
                // Tracker #130: the dive is flown with the direct stick, which has no 51.6 deg limit.
                Force(BrainConfig.StratobombDiveAngle, StratobombTuning.Default.DiveAngleDeg, "Brain.Stratobomb.DiveAngleDeg");
            }
            if (v < 49)
            {
                // Tracker #133 (QT1): with 15 s most quick takeoffs were refused.
                Force(AirfieldConfig.QuickTakeoffMinSaving, 5f, "Airfield.QuickTakeoffMinSaving");
            }
            Version.Value = Current;
            cfg.Save();
        }

        /// <summary>Gives the saved values of a renamed section to the entries now bound under <paramref name="to"/> with the same keys.</summary>
        private static void MoveSection(ConfigFile cfg, string from, string to)
        {
            // BepInEx keeps saved values nobody has bound in a private property.
            if (!(AccessTools.Property(typeof(ConfigFile), "OrphanedEntries")?.GetValue(cfg, null) is Dictionary<ConfigDefinition, string> orphans))
            {
                Applied.Add("[" + from + "] -> [" + to + "]: saved values not readable, defaults used");
                return;
            }
            var old = new List<KeyValuePair<ConfigDefinition, string>>();
            foreach (KeyValuePair<ConfigDefinition, string> pair in orphans)
            {
                if (pair.Key.Section == from)
                {
                    old.Add(pair);
                }
            }
            foreach (KeyValuePair<ConfigDefinition, string> pair in old)
            {
                var target = new ConfigDefinition(to, pair.Key.Key);
                if (cfg.ContainsKey(target))
                {
                    ConfigEntryBase entry = cfg[target];
                    string before = entry.GetSerializedValue();
                    entry.SetSerializedValue(pair.Value);
                    if (entry.GetSerializedValue() != before)
                    {
                        Applied.Add(to + "." + pair.Key.Key + ": " + before + " -> " + entry.GetSerializedValue() + " (from [" + from + "])");
                    }
                }
                orphans.Remove(pair.Key);
            }
        }

        private static void Force<T>(ConfigEntry<T> entry, T value, string key)
        {
            if (entry == null || EqualityComparer<T>.Default.Equals(entry.Value, value))
            {
                return;
            }
            Applied.Add(key + ": " + entry.Value + " -> " + value);
            entry.Value = value;
        }
    }
}

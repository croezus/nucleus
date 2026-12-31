using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Collections;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Nucleus.AI.Director
{
    internal static partial class SortieFactory
    {
        /// <summary>Where the airframe of a sortie comes from.</summary>
        private struct HullSource
        {
            public float HullPurchaseCost;
            public bool UsesOwned;
            public bool LastReserve;
        }

        /// <summary>The faction can put this type into the air now: from its stock, the director's own hangar, or by buying one.</summary>
        private static bool TrySource(FactionHQ hq, AircraftDefinition def, int reserve, in EconomyContext eco, out HullSource source)
        {
            source = default;
            bool freeSurplus = Eligible(hq, def, reserve, false);
            bool allowedCombatant = def != null && IsCombatant(def)
                && (!DirectorConfig.RespectRestrictions.Value || !hq.restrictedAircraft.Contains(def.jsonKey));

            if (eco.Enabled && allowedCombatant && DirectorEconomy.OwnedAvailableCount(hq, def) > 0)
            {
                // Always reuse Director's own hangar hull first ($0 hull, preserves faction AircraftSupply).
                source.UsesOwned = true;
                return true;
            }
            if (eco.Enabled && allowedCombatant && EconomyConfig.AllowAirframePurchase
                && EconomyEvaluator.ShouldPreferPurchaseOverSurplus(in eco, def.value)
                && !(freeSurplus && HeldPurchaseWanted(hq, def, in eco))) // a held purchase must not hide a free airframe
            {
                // When FLUSH, purchase a fresh Director-owned hull instead of draining faction free surplus.
                source.UsesOwned = true;
                source.HullPurchaseCost = def.value;
                return true;
            }
            if (freeSurplus)
            {
                return true;
            }
            if (Eligible(hq, def, reserve, false, true) && LastReserveWanted(hq, def))
            {
                source.LastReserve = true; // N-30: offered to the support demand only (SortieOption.LastReserve)
                return true;
            }
            if (eco.Enabled && allowedCombatant && EconomyConfig.AllowAirframePurchase && def.value > 0f)
            {
                source.UsesOwned = true;
                source.HullPurchaseCost = def.value;
                return true;
            }
            return false;
        }

        /// <summary>Adds the loadouts of one type at one airbase to the options.</summary>
        private static void AddOptions(FactionHQ hq, AircraftDefinition def, Airbase ab, in HullSource source, in EconomyContext eco, bool closeCasOnly, ref int typeIndex)
        {
            if (typeIndex < 0)
            {
                typeIndex = OptionTypes.Count;
                OptionTypes.Add(def);
            }
            int abIndex = OptionAirbases.IndexOf(ab);
            if (abIndex < 0)
            {
                abIndex = OptionAirbases.Count;
                OptionAirbases.Add(ab);
            }
            _pairStart = Options.Count;
            ForgetLegal();
            AddLoadouts(hq, def, typeIndex, ab, abIndex, source.HullPurchaseCost, source.UsesOwned, source.LastReserve, in eco);
            ForgetLegal();
            if (Classify(def) == AirframeClass.CombatHelo)
            {
                for (int o = _pairStart; o < Options.Count; o++)
                {
                    SortieOption so = Options[o];
                    so.AttackHelo = true;
                    so.CloseCasOnly = closeCasOnly;
                    Options[o] = so;
                }
            }
        }

        /// <summary>The first option of the type and airbase being added: its options are the last ones of the list.</summary>
        private static int _pairStart;

        private static readonly Dictionary<HardpointSet, List<WeaponMount>> LegalBySet = new Dictionary<HardpointSet, List<WeaponMount>>();
        private static readonly List<List<WeaponMount>> LegalPool = new List<List<WeaponMount>>();

        private static void ForgetLegal()
        {
            foreach (List<WeaponMount> l in LegalBySet.Values)
            {
                l.Clear();
                LegalPool.Add(l);
            }
            LegalBySet.Clear();
        }

        /// <summary>The mounts the airbase may hang on the set. Asked several times per composed loadout, so kept while one type and airbase is added.</summary>
        private static List<WeaponMount> LegalAt(HardpointSet set, Airbase ab, FactionHQ hq)
        {
            if (!LegalBySet.TryGetValue(set, out List<WeaponMount> legal))
            {
                int last = LegalPool.Count - 1;
                if (last >= 0)
                {
                    legal = LegalPool[last];
                    LegalPool.RemoveAt(last);
                }
                else
                {
                    legal = new List<WeaponMount>(16);
                }
                WeaponChecker.GetAvailableWeaponsNonAlloc(null, set, ab, hq, false, legal);
                LegalBySet[set] = legal;
            }
            return legal;
        }

        /// <summary>An open demand may take the last reserve airframe and this type can fly it.</summary>
        private static bool LastReserveWanted(FactionHQ hq, AircraftDefinition def)
        {
            for (int d = 0; d < Work.Count; d++)
            {
                SortieDemand wd = Work[d];
                if (SortieGates.MayTakeLastReserve(wd.Role, wd.LaserBmd)
                    && TypeCanFly(hq, def, wd.Role, wd.ThreatRange, laserBmd: wd.LaserBmd))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>An open demand must not buy its hull now (support purchase limit) and this type can fly it: it needs the free one.</summary>
        private static bool HeldPurchaseWanted(FactionHQ hq, AircraftDefinition def, in EconomyContext eco)
        {
            if (!eco.HoldAwacsPurchase && !eco.HoldSojPurchase)
            {
                return false;
            }
            for (int d = 0; d < Work.Count; d++)
            {
                SortieDemand wd = Work[d];
                if (EconomyEvaluator.PurchaseHeldFor(in eco, wd.Role)
                    && TypeCanFly(hq, def, wd.Role, wd.ThreatRange, laserBmd: wd.LaserBmd))
                {
                    return true;
                }
            }
            return false;
        }

        private static void AddLoadouts(FactionHQ hq, AircraftDefinition def, int typeIndex, Airbase ab, int abIndex,
            float hullPurchaseCost, bool usesOwned, bool lastReserve, in EconomyContext eco)
        {
            AircraftParameters ap = def.aircraftParameters;
            Aircraft prefab = def.unitPrefab != null ? def.unitPrefab.GetComponent<Aircraft>() : null;
            WeaponManager wm = prefab != null ? prefab.weaponManager : null;
            if (ap == null || wm == null)
            {
                return;
            }
            XZ pos = AirbasePos(ab);
            if (!IsCombatant(def))
            {
                return; // transport / logistics helicopters left to vanilla
            }
            AirframeClass cls = Classify(def);
            bool isDualRole = cls == AirframeClass.DualRoleHelo;
            bool isDualRolePlane = cls == AirframeClass.DualRolePlane;
            if (isDualRole && !CanOfferDualRoleCas(hq))
            {
                return;
            }
            if (cls == AirframeClass.CombatHelo && !CanOfferCombatHelo(hq))
            {
                return;
            }
            bool hasRoles = AirframeCatalog.TryGet(def, out RoleWeights roles);
            FuelSpec fuelSpec = AirframeCatalog.FuelOf(def);
            float cleanRcs = AirframeCatalog.CleanRcsOf(def);
            float flameoutAlt = AI.Brain.EngineBook.Get(def).FlameoutAltitude;
            bool airbaseUndetected = IsAirbaseUndetected(hq, ab, cleanRcs);
            AirframeKinematics kinematics = AirframeCatalog.KinematicsOf(def);
            float worthCost = AirframeCatalog.WorthCostOf(def);
            int activeSame = CountActiveOfType(hq, def);
            LoadoutTuning lt = DirectorConfig.LoadoutTuning;
            StandardLoadout first = null;
            if (ap.StandardLoadouts != null)
            {
                for (int i = 0; i < ap.StandardLoadouts.Length; i++)
                {
                    StandardLoadout sl = ap.StandardLoadouts[i];
                    if (sl == null || sl.disabled || sl.loadout == null || !sl.AllowedByHQ(wm, hq))
                    {
                        continue;
                    }
                    if ((isDualRole || isDualRolePlane) && (HasCargoOrTroops(sl.loadout) || HasMountedUnit(sl.loadout)))
                    {
                        continue;
                    }
                    first = first ?? sl;
                    Loadout equipped = EcmPods.Ensure(sl.loadout, def, wm, hq);
                    Capability cap = CapabilityReader.Of(equipped, wm);
                    AircraftSubClass stdSub = AircraftSubClassifier.Classify(kinematics.IsHelo, false, in cap, in kinematics);
                    Options.Add(new SortieOption
                    {
                        Type = typeIndex,
                        Loadout = AddLoadout(equipped, sl.FuelRatio, sl.Name),
                        Airbase = abIndex,
                        AirbasePos = pos,
                        Cap = cap,
                        Nuclear = IsNuclear(equipped),
                        CleanRcs = cleanRcs,
                        FlameoutAlt = flameoutAlt,
                        AirbaseUndetected = airbaseUndetected,
                        HasRoles = hasRoles,
                        WorthCost = worthCost,
                        Roles = roles,
                        Fuel = fuelSpec,
                        ActiveSameType = CountActiveOfSubClass(hq, def, stdSub),
                        Kinematics = kinematics,
                        RecentFactor = RecentFactorOf(hq, PrimaryWeaponKey(equipped), lt.RecentPenalty),
                        Cost = eco.Enabled ? new SortieCost
                        {
                            HullPurchaseCost = hullPurchaseCost,
                            HullReplacementValue = def.value,
                            LoadoutCost = DirectorEconomy.ComputeLoadoutCost(def, equipped),
                        } : default,
                        UsesDirectorOwnedHull = usesOwned,
                        LastReserve = lastReserve, TypeName = def.unitName,
                    });
                }
            }
            if (!DirectorConfig.ComposeLoadouts.Value)
            {
                return;
            }
            for (int d = 0; d < Work.Count; d++)
            {
                SortieDemand wd = Work[d];
                if (cls == AirframeClass.CombatHelo && HeloCasPolicy.Judge(in wd, pos, CloseCasRange) == CloseCas.Close)
                {
                    wd = HeloCasPolicy.AsSeenBy(in wd, pos); // armed for the target, not for a SAM that does not see it
                }
                MissionType role = wd.LaserBmd ? MissionType.Awacs : wd.Role;
                StrikeKind kind = wd.Kind;
                bool isStratobomb = role == MissionType.Strike && wd.Stratobomb;
                bool raid = wd.Raid != RaidKind.None;
                if ((!isStratobomb && !raid && !lt.SmartCompose && HasStandardFit(typeIndex, abIndex, role, wd.ThreatRange, kind))
                    || HasComposed(typeIndex, abIndex, role, isStratobomb, kind, raid))
                {
                    continue;
                }
                Loadout fallback = first != null ? first.loadout : null;
                ComposedScratch.Clear();
                if (raid)
                {
                    // BZ3: no fallback, a pylon without a use in one pass stays empty.
                    LoadoutArchetype raidArch = RaidLoadout.For(wd.Raid);
                    Loadout composed = RaidLoadout.AircraftFactor(def.value, wd.RaidMaxHull, in kinematics) <= 0f ? null
                        : EcmPods.Ensure(Compose(wm, ab, hq, role, kind, in wd.TargetProfile, in kinematics, raidArch, null, lt, null, false, false, in eco), def, wm, hq);
                    Capability cap = composed != null ? CapabilityReader.Of(composed, wm) : default;
                    if (composed == null || cap.Fit(role, wd.ThreatRange, kind, in wd.TargetProfile, in kinematics, lt.KinematicsPreference) <= 0f)
                    {
                        continue;
                    }
                    Options.Add(new SortieOption
                    {
                        Type = typeIndex,
                        Loadout = AddLoadout(composed, ap.DefaultFuelLevel, "composed:" + LoadoutEvaluator.ArchetypeName(raidArch)),
                        Airbase = abIndex,
                        AirbasePos = pos,
                        Cap = cap,
                        Composed = true,
                        ComposedFor = role,
                        ComposedKind = kind,
                        CleanRcs = cleanRcs,
                        FlameoutAlt = flameoutAlt,
                        AirbaseUndetected = airbaseUndetected,
                        HasRoles = hasRoles,
                        WorthCost = worthCost,
                        Roles = roles,
                        Fuel = fuelSpec,
                        ActiveSameType = activeSame,
                        Kinematics = kinematics,
                        Archetype = raidArch,
                        Hull = def.value,
                        RecentFactor = 1f,
                        Cost = eco.Enabled ? new SortieCost
                        {
                            HullPurchaseCost = hullPurchaseCost,
                            HullReplacementValue = def.value,
                            LoadoutCost = DirectorEconomy.ComputeLoadoutCost(def, composed),
                        } : default,
                        UsesDirectorOwnedHull = usesOwned,
                        LastReserve = lastReserve, TypeName = def.unitName,
                    });
                    continue;
                }
                if (isStratobomb)
                {
                    if (StratobombRoutes.On && !StratobombRoutes.FromAirbase(hq, ab, pos, def, wd.Target).Hidden)
                    {
                        continue; // tracker #106: seen from here; also spreads the searches over the frames of the launch decision
                    }
                    float maxRcs = wd.StratobombMaxRcs > 0f ? wd.StratobombMaxRcs : Pure.Brain.StratobombLogic.DefaultMaxCleanRcs;
                    int reserve = SortieGates.Reserve(hq.reserveAirframes, hq.factionPlayers.Count, hq.extraReservesPerPlayer);
                    int margin = DirectorConfig.StratobombMinStockMargin != null ? DirectorConfig.StratobombMinStockMargin.Value : 1;
                    if (CanAcquireCapability(hq, def, reserve + margin, in eco)
                        && Pure.Brain.StratobombLogic.IsEligibleAirframe(cleanRcs, 0f, kinematics.MaxSpeed, flameoutAlt, maxRcs))
                    {
                        Loadout composed = Compose(wm, ab, hq, role, kind, in wd.TargetProfile, in kinematics, LoadoutArchetype.Stratobomb, null, lt, null, false, wd.AllowNuclear, in eco);
                        if (composed != null)
                        {
                            Capability cap = CapabilityReader.Of(composed, wm);
                            if (cap.HasInternalOnlyBombs)
                            {
                                Options.Add(new SortieOption
                                {
                                    Type = typeIndex,
                                    Loadout = AddLoadout(composed, ap.DefaultFuelLevel, "composed:stratobomb"),
                                    Airbase = abIndex,
                                    AirbasePos = pos,
                                    Cap = cap,
                                    Composed = true,
                                    ComposedFor = role,
                                    Nuclear = IsNuclear(composed),
                                    CleanRcs = cleanRcs,
                                    FlameoutAlt = flameoutAlt,
                                    AirbaseUndetected = airbaseUndetected,
                                    HasRoles = hasRoles,
                                    WorthCost = worthCost,
                                    Roles = roles,
                                    Fuel = fuelSpec,
                                    ActiveSameType = activeSame,
                                    Kinematics = kinematics,
                                    Archetype = LoadoutArchetype.Stratobomb,
                                    RecentFactor = 1f,
                                    Cost = eco.Enabled ? new SortieCost
                                    {
                                        HullPurchaseCost = hullPurchaseCost,
                                        HullReplacementValue = def.value,
                                        LoadoutCost = DirectorEconomy.ComputeLoadoutCost(def, composed),
                                    } : default,
                                    UsesDirectorOwnedHull = usesOwned,
                                    LastReserve = lastReserve, TypeName = def.unitName,
                                });
                            }
                        }
                    }
                    continue;
                }
                if (role == MissionType.Strike && lt.SmartCompose)
                {
                    LoadoutEvaluator.SelectArchetypes(in wd.TargetProfile, in kinematics, kind, ArchetypeScratch);
                    int variants = Math.Min(ArchetypeScratch.Count, Math.Max(1, Math.Min(lt.TopK, 3)));
                    string penalizedWeapon = null;
                    for (int v = 0; v < variants; v++)
                    {
                        LoadoutArchetype arch = ArchetypeScratch[v];
                        Loadout composed = EcmPods.Ensure(Compose(wm, ab, hq, role, kind, in wd.TargetProfile, in kinematics, arch, fallback, lt, penalizedWeapon, v > 0, false, in eco), def, wm, hq);
                        if (composed == null || ContainsSameLoadout(ComposedScratch, composed))
                        {
                            continue;
                        }
                        Capability cap = CapabilityReader.Of(composed, wm);
                        if (cap.Fit(role, wd.ThreatRange, kind, in wd.TargetProfile, in kinematics, lt.KinematicsPreference) <= 0f)
                        {
                            continue;
                        }
                        ComposedScratch.Add(composed);
                        string primaryKey = PrimaryWeaponKey(composed);
                        if (v == 0 && !string.IsNullOrEmpty(primaryKey))
                        {
                            penalizedWeapon = primaryKey;
                        }
                        AircraftSubClass strikeSub = AircraftSubClassifier.Classify(kinematics.IsHelo, false, in cap, in kinematics, role);
                        Options.Add(new SortieOption
                        {
                            Type = typeIndex,
                            Loadout = AddLoadout(composed, ap.DefaultFuelLevel, "composed:" + LoadoutEvaluator.ArchetypeName(arch)),
                            Airbase = abIndex,
                            AirbasePos = pos,
                            Cap = cap,
                            Composed = true,
                            ComposedFor = role,
                            ComposedKind = kind,
                            CleanRcs = cleanRcs,
                            FlameoutAlt = flameoutAlt,
                            AirbaseUndetected = airbaseUndetected,
                            HasRoles = hasRoles,
                            WorthCost = worthCost,
                            Roles = roles,
                            Fuel = fuelSpec,
                            ActiveSameType = CountActiveOfSubClass(hq, def, strikeSub),
                            Kinematics = kinematics,
                            Archetype = arch,
                            RecentFactor = RecentFactorOf(hq, primaryKey, lt.RecentPenalty),
                            Cost = eco.Enabled ? new SortieCost
                            {
                                HullPurchaseCost = hullPurchaseCost,
                                HullReplacementValue = def.value,
                                LoadoutCost = DirectorEconomy.ComputeLoadoutCost(def, composed),
                            } : default,
                            UsesDirectorOwnedHull = usesOwned,
                            LastReserve = lastReserve, TypeName = def.unitName,
                        });
                    }
                }
                else
                {
                    int variants = lt.SmartCompose && MissionTypes.IsAir(role) ? Math.Min(2, Math.Max(1, lt.TopK)) : 1;
                    string penalizedWeapon = null;
                    for (int v = 0; v < variants; v++)
                    {
                        Loadout composed = EcmPods.Ensure(Compose(wm, ab, hq, role, kind, in wd.TargetProfile, in kinematics, LoadoutArchetype.Balanced, fallback, lt, penalizedWeapon, v > 0, false, in eco), def, wm, hq);
                        if (composed == null || ContainsSameLoadout(ComposedScratch, composed))
                        {
                            continue;
                        }
                        Capability cap = CapabilityReader.Of(composed, wm);
                        if (cap.Fit(role, wd.ThreatRange, kind, in wd.TargetProfile, in kinematics, lt.KinematicsPreference) <= 0f)
                        {
                            continue;
                        }
                        ComposedScratch.Add(composed);
                        string primaryKey = PrimaryWeaponKey(composed);
                        if (v == 0 && !string.IsNullOrEmpty(primaryKey))
                        {
                            penalizedWeapon = primaryKey;
                        }
                        string label = v == 0 ? "composed:" + MissionTypes.Name(role) : "composed:" + MissionTypes.Name(role) + "_alt";
                        AircraftSubClass compSub = AircraftSubClassifier.Classify(kinematics.IsHelo, false, in cap, in kinematics, role);
                        Options.Add(new SortieOption
                        {
                            Type = typeIndex,
                            Loadout = AddLoadout(composed, ap.DefaultFuelLevel, label),
                            Airbase = abIndex,
                            AirbasePos = pos,
                            Cap = cap,
                            Composed = true,
                            ComposedFor = role,
                            ComposedKind = kind,
                            CleanRcs = cleanRcs,
                            FlameoutAlt = flameoutAlt,
                            AirbaseUndetected = airbaseUndetected,
                            HasRoles = hasRoles,
                            WorthCost = worthCost,
                            Roles = roles,
                            Fuel = fuelSpec,
                            ActiveSameType = CountActiveOfSubClass(hq, def, compSub),
                            Kinematics = kinematics,
                            RecentFactor = RecentFactorOf(hq, primaryKey, lt.RecentPenalty),
                            Cost = eco.Enabled ? new SortieCost
                            {
                                HullPurchaseCost = hullPurchaseCost,
                                HullReplacementValue = def.value,
                                LoadoutCost = DirectorEconomy.ComputeLoadoutCost(def, composed),
                            } : default,
                            UsesDirectorOwnedHull = usesOwned,
                            LastReserve = lastReserve, TypeName = def.unitName,
                        });
                    }
                }
            }
            AddExternalStores(hq, def, prefab, wm, ab, typeIndex, abIndex, first != null ? first.loadout : null, lt, in eco);
        }

        private static int CountActiveOfType(FactionHQ hq, AircraftDefinition def)
        {
            if (ActiveAi == null || hq == null || def == null)
            {
                return 0;
            }
            List<Aircraft> active = ActiveAi(hq);
            int n = 0;
            for (int i = 0; i < active.Count; i++)
            {
                Aircraft a = active[i];
                if (a != null && !a.disabled && a.definition == def)
                {
                    n++;
                }
            }
            return n;
        }

        /// <summary>
        /// Counts active AI aircraft matching both <paramref name="def"/> and <paramref name="subClass"/> so dual-role
        /// airframes (e.g. Mercator Logi vs. AWACS+Laser, Medusa AWACS vs. SOJ vs. SEAD, Tarantula Logi vs. Gunship)
        /// do not penalize each other's fleet-variety score.
        /// </summary>
        private static int CountActiveOfSubClass(FactionHQ hq, AircraftDefinition def, AircraftSubClass subClass)
        {
            if (ActiveAi == null || hq == null || def == null)
            {
                return 0;
            }
            if (subClass == AircraftSubClass.Unknown)
            {
                return CountActiveOfType(hq, def);
            }
            List<Aircraft> active = ActiveAi(hq);
            int n = 0;
            for (int i = 0; i < active.Count; i++)
            {
                Aircraft a = active[i];
                if (a == null || a.disabled || a.definition != def)
                {
                    continue;
                }
                BotState bot = BotRegistry.Get(a);
                if (bot == null || bot.SubClass == AircraftSubClass.Unknown || bot.SubClass == subClass)
                {
                    n++;
                }
            }
            return n;
        }

        private static bool HasStandardFit(int typeIndex, int abIndex, MissionType role, float threatRange, StrikeKind kind)
        {
            for (int i = _pairStart; i < Options.Count; i++)
            {
                SortieOption o = Options[i];
                if (o.Type == typeIndex && o.Airbase == abIndex && !o.Composed && o.Cap.Fit(role, threatRange, kind) > 0f)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool HasComposed(int typeIndex, int abIndex, MissionType role, bool stratobomb = false, StrikeKind kind = StrikeKind.General,
            bool raid = false)
        {
            for (int i = _pairStart; i < Options.Count; i++)
            {
                SortieOption o = Options[i];
                if (o.Type == typeIndex && o.Airbase == abIndex && o.Composed && !o.ExternalForRequest && o.ComposedFor == role
                    && (o.Archetype == LoadoutArchetype.Stratobomb) == stratobomb && RaidLoadout.IsRaid(o.Archetype) == raid
                    && (role != MissionType.Strike || stratobomb || o.ComposedKind == kind))
                {
                    return true;
                }
            }
            return false;
        }

        private static readonly Dictionary<Loadout, int> LoadoutIndex = new Dictionary<Loadout, int>();

        private static int AddLoadout(Loadout loadout, float fuel, string name)
        {
            if (LoadoutIndex.TryGetValue(loadout, out int index))
            {
                return index;
            }
            LoadoutIndex[loadout] = OptionLoadouts.Count;
            OptionLoadouts.Add(loadout);
            OptionFuel.Add(fuel);
            OptionNames.Add(name);
            return OptionLoadouts.Count - 1;
        }

        /// <summary>
        /// Composes a coherent, target- and kinematics-aware loadout using <see cref="LoadoutEvaluator.ScoreMount"/> and
        /// per-pylon Top-K sampling so runner-up #2 / #3 munitions appear organically without mixing incompatible ordnance.
        /// </summary>
        private static Loadout Compose(WeaponManager wm, Airbase ab, FactionHQ hq, MissionType role, StrikeKind kind,
            in TargetProfile target, in AirframeKinematics carrier, LoadoutArchetype archetype, Loadout fallback,
            in LoadoutTuning lt, string penalizedWeapon, bool exploreRunnerUp, bool allowNuclear, in EconomyContext eco)
        {
            HardpointSet[] sets = wm.hardpointSets;
            var loadout = new Loadout();
            var current = default(Capability);
            bool vary = DirectorConfig.SortieDiversity != null && DirectorConfig.SortieDiversity.Value;
            // 0.35: pre-scan hardpoint sets so capacitor/ECM pods, radomes, lasers, and stealth internal bays coordinate
            // regardless of pylon order, and so AWACS keeps Cargo Bay empty when Forward/Rear Drop Bays offer Power Modules.
            bool hasLaserOption = false;
            bool hasCapacitorOption = false;
            float capacitorOptionKj = 0f;
            bool hasInternalRoleWeapon = false;
            float maxRadomePowerDrawKw = 0f;
            int setCount = sets.Length;
            bool[] setIsCargoBay = role == MissionType.Awacs ? new bool[setCount] : null;
            bool[] setHasPowerModule = role == MissionType.Awacs ? new bool[setCount] : null;
            bool[] setHasAwacsCore = role == MissionType.Awacs ? new bool[setCount] : null;
            for (int sIdx = 0; sIdx < setCount; sIdx++)
            {
                HardpointSet scanSet = sets[sIdx];
                if (role == MissionType.Awacs && scanSet != null)
                {
                    if (!string.IsNullOrEmpty(scanSet.name)
                        && scanSet.name.IndexOf("cargo", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        setIsCargoBay[sIdx] = true;
                    }
                    if (!setIsCargoBay[sIdx] && scanSet.weaponOptions != null)
                    {
                        for (int wOpt = 0; wOpt < scanSet.weaponOptions.Count; wOpt++)
                        {
                            WeaponMount opt = scanSet.weaponOptions[wOpt];
                            if (opt != null && (opt.Cargo || opt.Troops))
                            {
                                setIsCargoBay[sIdx] = true;
                                break;
                            }
                        }
                    }
                }
                List<WeaponMount> legal = LegalAt(scanSet, ab, hq);
                int scanHpCount = Math.Max(1, scanSet != null && scanSet.hardpoints != null ? scanSet.hardpoints.Count : 1);
                for (int k = 0; k < legal.Count; k++)
                {
                    WeaponMount lm = legal[k];
                    if (lm == null || lm.Cargo || lm.Troops || lm.slingloadHook) continue;
                    if (lm.countermeasure)
                    {
                        hasCapacitorOption = true;
                        CapabilityReader.ReadCapacitor(lm, out float optionKj, out _);
                        capacitorOptionKj = Math.Max(capacitorOptionKj, optionKj * scanHpCount);
                        if (role == MissionType.Awacs)
                        {
                            setHasPowerModule[sIdx] = true;
                        }
                    }
                    if (lm.radar)
                    {
                        float rpd = CapabilityReader.ReadRadarPowerDraw(lm);
                        if (rpd > maxRadomePowerDrawKw) maxRadomePowerDrawKw = rpd;
                        if (role == MissionType.Awacs)
                        {
                            setHasAwacsCore[sIdx] = true;
                        }
                    }
                    if (lm.info != null && lm.info.energy && !lm.info.jammer)
                    {
                        hasLaserOption = true;
                        if (role == MissionType.Awacs)
                        {
                            setHasAwacsCore[sIdx] = true;
                        }
                    }
                    if (!hasInternalRoleWeapon && lm.missileBay && lm.info != null && !lm.info.mountedUnit
                        && !lm.info.nuclear && !CapabilityReader.IsReconUtility(lm.info))
                    {
                        WeaponFacts wf = CapabilityReader.Facts(lm.info, lm.ammo * scanHpCount, 0f, true);
                        var bayCap = default(Capability);
                        bayCap.Add(in wf);
                        if ((role == MissionType.Strike && bayCap.AgStores > 0)
                            || (role == MissionType.Sead && bayCap.ArmStores > 0)
                            || (MissionTypes.IsAir(role) && bayCap.AaStores > 0))
                        {
                            hasInternalRoleWeapon = true;
                        }
                    }
                }
            }
            float stealthMax = lt.StealthRcsMax > 0f ? lt.StealthRcsMax : SortieChoice.StealthRcsMax;
            bool preserveStealth = lt.PreserveStealthBays && !carrier.IsHelo && carrier.IsStealthBelow(stealthMax) && hasInternalRoleWeapon
                && role != MissionType.Soj && role != MissionType.Awacs;
            bool seadExternalArmOnly = lt.PreserveStealthBays && !carrier.IsHelo && !carrier.IsSupportAirframe
                && carrier.IsStealthBelow(stealthMax) && role == MissionType.Sead && !hasInternalRoleWeapon;
            bool allowExternalSeadJammer = preserveStealth && role == MissionType.Sead
                && (carrier.IsSupportAirframe || !HasFriendlyEwAirborne(hq));
            // 0.22.9: on multi-pylon Strike loadouts, designate one A-A-capable pylon (preferring internal A-A-only or outer/last set)
            // for self-defence A-A missiles so strikers bring at least some A-A without giving up their primary A-G bays or stealth.
            int aaReserveSet = role == MissionType.Strike && archetype != LoadoutArchetype.Stratobomb
                ? FindStrikeSelfDefAaSet(sets, ab, hq, preserveStealth)
                : -1;
            var rules = new MountRules
            {
                Role = role, Kind = kind, Archetype = archetype, AllowNuclear = allowNuclear, Kinematics = lt.KinematicsPreference,
                LaserOption = hasLaserOption, CapacitorOption = hasCapacitorOption, RadomePowerDrawKw = maxRadomePowerDrawKw,
                PreserveStealth = preserveStealth, SeadExternalArmOnly = seadExternalArmOnly, ExternalSeadJammer = allowExternalSeadJammer,
                StealthMax = stealthMax, CapacitorKj = capacitorOptionKj,
            };
            // Helicopters keep the order of the sets: the cannon of the Tarantula has the first claim on its bay.
            bool[] leaveEmpty = role == MissionType.Strike && archetype != LoadoutArchetype.Stratobomb && !carrier.IsHelo
                ? BlockedByBetterBays(sets, ab, hq, in rules, in target, in carrier, in eco) : null;
            for (int i = 0; i < setCount; i++)
            {
                HardpointSet set = sets[i];
                WeaponMount chosen = null;
                WeaponFacts chosenFacts = default;
                bool chosenHasFacts = false;
                bool chosenRadome = false;
                bool chosenEcmPod = false;
                bool leaveEmptyForAwacs = false;
                if (role == MissionType.Awacs)
                {
                    bool precludesCoreOrPower = false;
                    int precludedPowerCount = 0;
                    for (int j = 0; j < setCount; j++)
                    {
                        if (j == i) continue;
                        if (!SetsMutuallyPreclude(sets, i, j)) continue;
                        if (setHasPowerModule[j])
                        {
                            precludesCoreOrPower = true;
                            precludedPowerCount++;
                        }
                        else if (setHasAwacsCore[j])
                        {
                            precludesCoreOrPower = true;
                        }
                    }
                    leaveEmptyForAwacs = LoadoutEvaluator.ShouldLeaveBayEmptyForAwacs(
                        setIsCargoBay[i], setHasAwacsCore[i], setHasPowerModule[i],
                        precludesCoreOrPower, precludedPowerCount);
                }
                if (!leaveEmptyForAwacs && !(leaveEmpty != null && leaveEmpty[i]) && !Precluded(sets, loadout, i))
                {
                    List<WeaponMount> legal = LegalAt(set, ab, hq);
                    MountScores.Clear();
                    MountRawScores.Clear();
                    MountWeapons.Clear();
                    MountRounds.Clear();
                    MountFacts.Clear();
                    MountHasFacts.Clear();
                    MountRadome.Clear();
                    for (int k = 0; k < legal.Count; k++)
                    {
                        WeaponMount m = legal[k];
                        MountRating r = Rate(m, set, in rules, in target, in carrier, in current, in eco, i == aaReserveSet && current.AaStores == 0);
                        float score = r.Score;
                        if (score > 0f && !r.IsEcmPod && !string.IsNullOrEmpty(penalizedWeapon) && m.info != null
                            && string.Equals(WeaponKey(m), penalizedWeapon, StringComparison.Ordinal))
                        {
                            // Encourage runner-up variants to pick #2 / #3 munitions instead of cloning Variant 0.
                            score *= 0.62f;
                        }
                        MountScores.Add(score);
                        MountRawScores.Add(r.RawScore);
                        MountWeapons.Add(r.HasFacts && !r.IsRadome && !r.IsEcmPod ? m.info : null);
                        MountRounds.Add(r.Facts.Rounds);
                        MountFacts.Add(r.Facts);
                        MountHasFacts.Add(r.HasFacts);
                        MountRadome.Add(r.IsRadome);
                    }
                    // Variety and thrift choose between weapons, never between a full and a half-empty rack of the same one.
                    LoadoutEvaluator.KeepBestRacks(MountScores, MountRawScores, MountWeapons, MountRounds);
                    MountWeapons.Clear();
                    int topK = vary ? (exploreRunnerUp ? Math.Max(2, lt.TopK) : Math.Min(2, lt.TopK)) : 1;
                    double? roll = vary && topK > 1 ? Rng.Main.NextDouble() : (double?)null;
                    int idx = LoadoutEvaluator.PickTopK(MountScores, topK, lt.DiversityBand, lt.DiversityExponent, roll, out _);
                    if (idx >= 0)
                    {
                        chosen = legal[idx];
                        chosenFacts = MountFacts[idx];
                        chosenHasFacts = MountHasFacts[idx];
                        chosenRadome = MountRadome[idx];
                        chosenEcmPod = chosen != null && chosen.countermeasure && !chosen.Cargo && !chosen.Troops && !chosen.slingloadHook;
                    }
                    if (chosen == null && role != MissionType.Awacs && fallback != null && fallback.mounts != null && i < fallback.mounts.Count)
                    {
                        WeaponMount fb = fallback.mounts[i].WeaponMount;
                        if (fb != null && !fb.Cargo && legal.Contains(fb))
                        {
                            // Do not re-introduce an external gunpod, heavy gravity bomb, or stealth-breaking external wing mount via fallback.
                            bool fbGunpod = CapabilityReader.IsExternalGunpod(fb, set);
                            bool fbBomb = fb.info != null && fb.info.bomb && !fb.info.glideBomb;
                            bool fbInternalGun = fb.info != null && fb.info.gun && !fbGunpod;
                            bool fbBreaksStealth = (preserveStealth || seadExternalArmOnly) && !fb.missileBay && !fbInternalGun
                                && !(allowExternalSeadJammer && fb.info != null && fb.info.jammer && !current.Jammer);
                            bool fbUnguided = CapabilityReader.IsLaserStore(fb.info) && carrier.Known && carrier.LaserDesignators == 0;
                            if (!fbBreaksStealth && !fbUnguided && !(lt.KinematicsPreference && ((fbGunpod && current.HeavyGravityBombStores > 0) || (fbBomb && current.ExternalGunpods > 0))))
                            {
                                chosen = fb;
                                chosenEcmPod = fb.countermeasure && !fb.Cargo && !fb.Troops && !fb.slingloadHook;
                            }
                        }
                    }
                }
                loadout.mounts.Add(Loadout.Mount.FromWeaponMountSafe(chosen));
                if (chosen != null)
                {
                    if (chosenRadome)
                    {
                        current.Radome = true;
                        float rpd = CapabilityReader.ReadRadarPowerDraw(chosen);
                        if (rpd > current.RadarPowerDrawKw)
                        {
                            current.RadarPowerDrawKw = rpd;
                        }
                    }
                    if (chosenEcmPod)
                    {
                        int mult = set.hardpoints != null && set.hardpoints.Count > 0 ? set.hardpoints.Count : 1;
                        current.DefensiveEcm = true;
                        current.DefensiveEcmCount++;
                        CapabilityReader.ReadCapacitor(chosen, out float capKj, out float genPwr);
                        current.ExtraCapacitanceKj += capKj * mult;
                        current.ExtraGenPower += genPwr * mult;
                    }
                    if (chosenHasFacts)
                    {
                        current.Add(in chosenFacts);
                    }
                }
            }
            return loadout.AllowedByHQ(wm, hq) ? loadout : null;
        }

        /// <summary>What <see cref="Rate"/> needs to know about the loadout being composed, the same for every mount.</summary>
        private struct MountRules
        {
            public MissionType Role;
            public StrikeKind Kind;
            public LoadoutArchetype Archetype;
            public bool AllowNuclear;
            public bool Kinematics;
            public bool LaserOption;
            public bool CapacitorOption;
            public float RadomePowerDrawKw;
            public bool PreserveStealth;
            public bool SeadExternalArmOnly;
            public bool ExternalSeadJammer;
            public float StealthMax;
            public float CapacitorKj;
        }

        private struct MountRating
        {
            /// <summary>With the price of the mount, and without it.</summary>
            public float Score;
            public float RawScore;
            public WeaponFacts Facts;
            public bool HasFacts;
            public bool IsRadome;
            public bool IsEcmPod;
        }

        /// <summary>Scores one mount of <paramref name="set"/> next to what the loadout carries already (<paramref name="current"/>).</summary>
        private static MountRating Rate(WeaponMount m, HardpointSet set, in MountRules rules, in TargetProfile target,
            in AirframeKinematics carrier, in Capability current, in EconomyContext eco, bool reserveAa)
        {
            var r = default(MountRating);
            if (m == null || m.Cargo || m.Troops || m.slingloadHook || (m.info != null && m.info.mountedUnit))
            {
                return r;
            }
            int mult = set.hardpoints != null && set.hardpoints.Count > 0 ? set.hardpoints.Count : 1;
            var cap = default(Capability);
            if (m.radar)
            {
                cap.Radome = true;
                cap.RadarPowerDrawKw = CapabilityReader.ReadRadarPowerDraw(m);
                r.IsRadome = true;
            }
            if (m.countermeasure)
            {
                cap.DefensiveEcm = true;
                cap.DefensiveEcmCount = 1;
                CapabilityReader.ReadCapacitor(m, out float capKj, out float genPwr);
                cap.ExtraCapacitanceKj = capKj * mult;
                cap.ExtraGenPower = genPwr * mult;
                r.IsEcmPod = true;
            }
            if (m.info != null)
            {
                bool nuclearOk = rules.AllowNuclear && rules.Archetype == LoadoutArchetype.Stratobomb && m.missileBay;
                if ((!m.info.nuclear || nuclearOk) && !CapabilityReader.IsReconUtility(m.info))
                {
                    float extRcs = CapabilityReader.ExternalMountRcs(m, set);
                    bool extGun = CapabilityReader.IsExternalGunpod(m, set);
                    r.Facts = CapabilityReader.Facts(m.info, m.ammo * mult, extRcs, m.missileBay, extGun);
                    cap.Add(in r.Facts);
                    // Piledrivers only with money to spare.
                    r.HasFacts = !r.Facts.Ballistic || !eco.Enabled || eco.Posture == BudgetPosture.Flush;
                }
            }
            if (!r.HasFacts && !r.IsRadome && !r.IsEcmPod)
            {
                return r;
            }
            bool keepStealthSlot = rules.PreserveStealth || (rules.SeadExternalArmOnly && cap.ArmStores == 0);
            r.RawScore = LoadoutEvaluator.ScoreMount(in r.Facts, in cap, rules.Role, rules.Kind, in target, in carrier, in current, rules.Archetype,
                rules.Kinematics, reserveAa, rules.LaserOption, rules.CapacitorOption, rules.RadomePowerDrawKw,
                keepStealthSlot, rules.ExternalSeadJammer, rules.StealthMax, rules.CapacitorKj);
            r.Score = r.RawScore;
            if (eco.Enabled && r.Score > 0f)
            {
                float mCost = (m.emptyCost + (m.info != null ? m.ammo * m.info.costPerRound : 0f)) * mult;
                r.Score *= EconomyEvaluator.MountCostFactor(mCost, eco.Posture, eco.FrugalityStrength);
            }
            return r;
        }

        /// <summary>
        /// Sets a strike loadout leaves empty because the sets they block carry more together (<see cref="BayConflicts"/>), judged by the best
        /// mount of each set on an empty aircraft; null when no sets of the type block each other.
        /// </summary>
        private static bool[] BlockedByBetterBays(HardpointSet[] sets, Airbase ab, FactionHQ hq, in MountRules rules,
            in TargetProfile target, in AirframeKinematics carrier, in EconomyContext eco)
        {
            bool[,] conflicts = SetConflicts(sets);
            bool any = false;
            foreach (bool c in conflicts)
            {
                any |= c;
            }
            if (!any)
            {
                return null;
            }
            var none = default(Capability);
            var value = new float[sets.Length];
            for (int i = 0; i < sets.Length; i++)
            {
                List<WeaponMount> legal = LegalAt(sets[i], ab, hq);
                for (int k = 0; k < legal.Count; k++)
                {
                    value[i] = Math.Max(value[i], Rate(legal[k], sets[i], in rules, in target, in carrier, in none, in eco, false).Score);
                }
            }
            return BayConflicts.LeaveEmpty(value, conflicts);
        }

        private static bool ContainsSameLoadout(List<Loadout> list, Loadout candidate)
        {
            for (int i = 0; i < list.Count; i++)
            {
                Loadout existing = list[i];
                if (existing.mounts.Count != candidate.mounts.Count)
                {
                    continue;
                }
                bool same = true;
                for (int k = 0; k < existing.mounts.Count; k++)
                {
                    if (!ReferenceEquals(existing.mounts[k].WeaponMount, candidate.mounts[k].WeaponMount))
                    {
                        same = false;
                        break;
                    }
                }
                if (same)
                {
                    return true;
                }
            }
            return false;
        }

        private static string WeaponKey(WeaponMount m)
        {
            if (m == null) return "";
            if (m.info != null && !string.IsNullOrEmpty(m.info.name)) return m.info.name;
            return m.name ?? "";
        }

        private static string PrimaryWeaponKey(Loadout loadout)
        {
            if (loadout == null || loadout.mounts == null)
            {
                return "";
            }
            string best = "";
            float bestWeight = 0f;
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                WeaponMount m = loadout.mounts[i].WeaponMount;
                if (m == null || m.info == null || m.info.gun || m.info.cargo || m.info.troops || m.info.sling || m.info.jammer || m.info.energy)
                {
                    continue;
                }
                float w = m.ammo * (1f + m.info.targetRequirements.maxRange / 20000f);
                if (w > bestWeight)
                {
                    bestWeight = w;
                    best = WeaponKey(m);
                }
            }
            return best;
        }

        private static float RecentFactorOf(FactionHQ hq, string key, float penalty)
        {
            if (hq == null || string.IsNullOrEmpty(key) || !(penalty > 0f))
            {
                return 1f;
            }
            if (!RecentWeapons.TryGetValue(hq, out List<string> hist) || hist.Count == 0)
            {
                return 1f;
            }
            int repeats = 0;
            for (int i = 0; i < hist.Count; i++)
            {
                if (string.Equals(hist[i], key, StringComparison.Ordinal))
                {
                    repeats++;
                }
            }
            return repeats > 0 ? 1f / (1f + penalty * repeats) : 1f;
        }

        private static void RecordRecentWeapon(FactionHQ hq, string key)
        {
            if (hq == null || string.IsNullOrEmpty(key))
            {
                return;
            }
            if (!RecentWeapons.TryGetValue(hq, out List<string> hist))
            {
                hist = new List<string>(RecentHistoryLimit + 1);
                RecentWeapons[hq] = hist;
            }
            hist.Add(key);
            if (hist.Count > RecentHistoryLimit)
            {
                hist.RemoveAt(0);
            }
        }

        /// <summary>Which hardpoint sets block each other (symmetric).</summary>
        internal static bool[,] SetConflicts(HardpointSet[] sets)
        {
            var conflicts = new bool[sets.Length, sets.Length];
            for (int a = 0; a < sets.Length; a++)
            {
                for (int b = a + 1; b < sets.Length; b++)
                {
                    conflicts[a, b] = conflicts[b, a] = SetsMutuallyPreclude(sets, a, b);
                }
            }
            return conflicts;
        }

        /// <summary>True when hardpoint sets <paramref name="a"/> and <paramref name="b"/> preclude each other in either direction.</summary>
        private static bool SetsMutuallyPreclude(HardpointSet[] sets, int a, int b)
        {
            List<byte> pa = sets[a].precludingHardpointSets;
            List<byte> pb = sets[b].precludingHardpointSets;
            return (pa != null && pa.Contains((byte)b)) || (pb != null && pb.Contains((byte)a));
        }

        /// <summary>Set <paramref name="index"/> conflicts with a set already filled (either side's <c>precludingHardpointSets</c>).</summary>
        private static bool Precluded(HardpointSet[] sets, Loadout loadout, int index)
        {
            for (int j = 0; j < loadout.mounts.Count; j++)
            {
                if (loadout.mounts[j].MountType == MountType.Empty)
                {
                    continue;
                }
                List<byte> mine = sets[index].precludingHardpointSets;
                List<byte> theirs = sets[j].precludingHardpointSets;
                if ((mine != null && mine.Contains((byte)j)) || (theirs != null && theirs.Contains((byte)index)))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>True when at least one live friendly aircraft (AI SOJ/EW or player) already carries an offensive jamming pod.</summary>
        private static bool HasFriendlyEwAirborne(FactionHQ hq)
        {
            if (hq == null)
            {
                return false;
            }
            List<Aircraft> all = UnitRegistry.allAircraft;
            if (all == null)
            {
                return false;
            }
            for (int i = 0; i < all.Count; i++)
            {
                Aircraft ac = all[i];
                if (ac == null || ac.disabled || ac.NetworkHQ != hq || ac.weaponStations == null)
                {
                    continue;
                }
                for (int s = 0; s < ac.weaponStations.Count; s++)
                {
                    WeaponStation ws = ac.weaponStations[s];
                    if (ws != null && ws.WeaponInfo != null && ws.WeaponInfo.jammer)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// 0.22.9: picks one hardpoint set on a multi-pylon Strike aircraft to reserve for self-defence A-A missiles
        /// (IR or agile Med ARH): prefers an internal A-A-only bay, else an A-A-only set, else the last A-A-capable set
        /// when >= 2 sets can carry A-G. When <paramref name="preserveStealth"/> is true, skips external pylons.
        /// </summary>
        private static int FindStrikeSelfDefAaSet(HardpointSet[] sets, Airbase ab, FactionHQ hq, bool preserveStealth = false)
        {
            if (sets == null || sets.Length < 2)
            {
                return -1;
            }
            int agSets = 0;
            int internalAaOnlySet = -1;
            int aaOnlySet = -1;
            int lastCombinedAaSet = -1;
            for (int i = 0; i < sets.Length; i++)
            {
                HardpointSet set = sets[i];
                if (set == null) continue;
                List<WeaponMount> legal = LegalAt(set, ab, hq);
                bool hasAg = false;
                bool hasSelfDefAa = false;
                bool hasInternalSelfDefAa = false;
                int count = Math.Max(1, set.hardpoints != null ? set.hardpoints.Count : 1);
                for (int k = 0; k < legal.Count; k++)
                {
                    WeaponMount m = legal[k];
                    if (m == null || m.info == null || m.Cargo || m.Troops || m.slingloadHook || m.info.nuclear)
                    {
                        continue;
                    }
                    if (preserveStealth && !m.missileBay && m.RCS > 0.0005f)
                    {
                        continue;
                    }
                    WeaponFacts wf = CapabilityReader.Facts(m.info, m.ammo * count);
                    var cap = default(Capability);
                    cap.Add(in wf);
                    if (cap.AgStores > 0) hasAg = true;
                    if (cap.IrAaStores > 0 || cap.MedAaStores > 0)
                    {
                        hasSelfDefAa = true;
                        if (m.missileBay)
                        {
                            hasInternalSelfDefAa = true;
                        }
                    }
                }
                if (hasAg) agSets++;
                if (hasInternalSelfDefAa && !hasAg && internalAaOnlySet < 0)
                {
                    internalAaOnlySet = i;
                }
                if (hasSelfDefAa && !hasAg && aaOnlySet < 0)
                {
                    aaOnlySet = i;
                }
                else if (hasSelfDefAa && hasAg)
                {
                    lastCombinedAaSet = i;
                }
            }
            if (internalAaOnlySet >= 0)
            {
                return internalAaOnlySet;
            }
            if (aaOnlySet >= 0)
            {
                return aaOnlySet;
            }
            return agSets >= 2 ? lastCombinedAaSet : -1;
        }
    }
}

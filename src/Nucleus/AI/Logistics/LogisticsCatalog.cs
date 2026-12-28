using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Nucleus.AI.Director;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Net;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Nucleus.AI.Logistics
{
    /// <summary>
    /// Cached prefab-driven inspector for ground vehicle roles, Stratolance-style radar-dependent launchers,
    /// transport helicopter cargo mounts, and legal cargo loadout composition.
    /// </summary>
    internal static class LogisticsCatalog
    {
        private const int TurretSearchForRadarMode = 2; // Turret.TargetAcquisitionMode.searchForRadar (IL 0.34.6)

        private static readonly Dictionary<UnitDefinition, GroundRole> RoleCache = new Dictionary<UnitDefinition, GroundRole>();
        private static readonly Dictionary<UnitDefinition, bool> NeedsExternalRadarCache = new Dictionary<UnitDefinition, bool>();
        private static readonly Dictionary<UnitDefinition, bool> MobileCache = new Dictionary<UnitDefinition, bool>();
        private static readonly Dictionary<UnitDefinition, VehicleFacts> FactsCache = new Dictionary<UnitDefinition, VehicleFacts>();
        private static readonly Dictionary<VehicleDefinition, int> SupplyScratch = new Dictionary<VehicleDefinition, int>();

        private static readonly FieldInfo TurretModeField = AccessTools.Field(typeof(Turret), "targetAcquisitionMode");
        private static readonly AccessTools.FieldRef<GroundVehicle, bool> VehicleMobileRef = SafeField<GroundVehicle, bool>("mobile");
        private static readonly AccessTools.FieldRef<FireControl, List<Turret>> FireControlTurretsRef = SafeField<FireControl, List<Turret>>("turrets");

        private static readonly AccessTools.FieldRef<UnitCargo, List<CarriedUnit>> CarriedUnitsRef = SafeField<UnitCargo, List<CarriedUnit>>("carriedUnits");
        private static readonly List<UnitDefinition> AboardScratch = new List<UnitDefinition>(8);

        private static AccessTools.FieldRef<T, V> SafeField<T, V>(string name)
        {
            try
            {
                return AccessTools.FieldRefAccess<T, V>(name);
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Logistics, $"LogisticsCatalog: {typeof(T).Name}.{name} not found ({e.GetType().Name}).");
                return null;
            }
        }

        public static void Reset()
        {
            RoleCache.Clear();
            FactsCache.Clear();
            Options.Clear();
            OptionDefs.Clear();
            PlanScratch.Clear();
            NeedsExternalRadarCache.Clear();
            MobileCache.Clear();
            SupplyScratch.Clear();
        }

        /// <summary>Classifies a ground unit definition into Repair (M12 Jackknife), Radar (HLT-R), AirDefence, or Other.</summary>
        public static GroundRole RoleOf(UnitDefinition def)
        {
            if (def == null)
            {
                return GroundRole.Other;
            }
            if (RoleCache.TryGetValue(def, out GroundRole cached))
            {
                return cached;
            }
            GroundRole role = ComputeRole(def);
            RoleCache[def] = role;
            return role;
        }

        private static GroundRole ComputeRole(UnitDefinition def)
        {
            GameObject prefab = def.unitPrefab;
            if (prefab != null)
            {
                if (prefab.GetComponentInChildren<Repairer>(true) != null)
                {
                    return GroundRole.Repair;
                }
                Rearmer rearm = prefab.GetComponentInChildren<Rearmer>(true);
                if (rearm != null)
                {
                    return rearm.Naval ? GroundRole.NavalRearm : GroundRole.LandRearm;
                }
            }
            if (def is VehicleDefinition)
            {
                VehicleFacts facts = FactsOf(def);
                GroundRole byFacts = VehicleRoles.GroundRoleOf(in facts);
                if (byFacts != GroundRole.Other)
                {
                    return byFacts;
                }
            }
            // Fallback for any radar truck or AD vehicle whose VehicleType differs.
            if (prefab != null)
            {
                bool hasRadar = prefab.GetComponentInChildren<Radar>(true) != null;
                bool hasFc = prefab.GetComponentInChildren<FireControl>(true) != null;
                Unit u = prefab.GetComponent<Unit>();
                bool hasWeapons = u != null && u.weaponStations != null && u.weaponStations.Count > 0;
                if (hasRadar && hasFc && !hasWeapons)
                {
                    return GroundRole.Radar;
                }
            }
            return GroundRole.Other;
        }

        /// <summary>Role facts of a ground unit read from its definition and prefab weapons.</summary>
        public static VehicleFacts FactsOf(UnitDefinition def)
        {
            if (def == null)
            {
                return default;
            }
            if (FactsCache.TryGetValue(def, out VehicleFacts cached))
            {
                return cached;
            }
            var f = new VehicleFacts
            {
                Class = def is VehicleDefinition vd ? ClassOf(vd.vehicleType) : VehicleClass.Other,
                AntiAir = def.roleIdentity.antiAir,
                AntiMissile = def.roleIdentity.antiMissile,
                NeedsRadar = NeedsExternalRadar(def),
            };
            if (def.unitPrefab != null)
            {
                // The stations of a prefab get their WeaponInfo only when the unit wakes up: ask the weapons themselves.
                Weapon[] weapons = def.unitPrefab.GetComponentsInChildren<Weapon>(true);
                float bestAntiAir = -1f;
                for (int i = 0; i < weapons.Length; i++)
                {
                    WeaponInfo info = weapons[i] != null ? weapons[i].info : null;
                    if (info == null)
                    {
                        continue;
                    }
                    f.Laser |= info.energy && !info.jammer;
                    f.Nuclear |= info.nuclear;
                    bestAntiAir = Math.Max(bestAntiAir, info.effectiveness.antiAir);
                }
                f.AntiAir = VehicleRoles.UsableAntiAir(f.AntiAir, bestAntiAir);
            }
            FactsCache[def] = f;
            return f;
        }

        public static AdRole AdRolesOf(UnitDefinition def)
        {
            if (RoleOf(def) == GroundRole.Radar)
            {
                return AdRole.Radar;
            }
            VehicleFacts f = FactsOf(def);
            return VehicleRoles.AdRolesOf(in f);
        }

        private static VehicleClass ClassOf(VehicleType type)
        {
            switch (type)
            {
                case VehicleType.TRUCK: return VehicleClass.Truck;
                case VehicleType.UGV: return VehicleClass.Ugv;
                case VehicleType.LCV: return VehicleClass.LightArmor;
                case VehicleType.AFV: return VehicleClass.Armor;
                case VehicleType.MBT: return VehicleClass.Tank;
                case VehicleType.ART: return VehicleClass.Artillery;
                case VehicleType.AAA: return VehicleClass.Aaa;
                case VehicleType.IR_SAM: return VehicleClass.IrSam;
                case VehicleType.R_SAM: return VehicleClass.RadarSam;
                case VehicleType.RDR: return VehicleClass.RadarTruck;
                default: return VehicleClass.Other;
            }
        }

        /// <summary>True for short-range point-defense vehicles (IR_SAM / AAA SPAAG) suitable as close-in SHORAD escorts in mixed C-75 packages.</summary>
        public static bool IsShorad(UnitDefinition def)
        {
            return def is VehicleDefinition vd && (vd.vehicleType == VehicleType.IR_SAM || vd.vehicleType == VehicleType.AAA);
        }

        /// <summary>True if the unit prefab has a Turret with TargetAcquisitionMode.searchForRadar (e.g. StratoLance R9 Launcher).</summary>
        public static bool NeedsExternalRadar(UnitDefinition def)
        {
            if (def == null)
            {
                return false;
            }
            if (NeedsExternalRadarCache.TryGetValue(def, out bool cached))
            {
                return cached;
            }
            bool needs = false;
            if (def.unitPrefab != null && TurretModeField != null)
            {
                Turret[] turrets = def.unitPrefab.GetComponentsInChildren<Turret>(true);
                for (int i = 0; i < turrets.Length; i++)
                {
                    if (turrets[i] == null)
                    {
                        continue;
                    }
                    object val = TurretModeField.GetValue(turrets[i]);
                    if (val != null && Convert.ToInt32(val) == TurretSearchForRadarMode)
                    {
                        needs = true;
                        break;
                    }
                }
            }
            NeedsExternalRadarCache[def] = needs;
            return needs;
        }

        /// <summary>True when a GroundVehicle prefab is self-propelled (excludes towed trailers such as StratoLance R9 Launcher).</summary>
        public static bool IsMobile(GroundVehicle vehicle)
        {
            if (vehicle == null)
            {
                return false;
            }
            if (VehicleMobileRef != null)
            {
                return VehicleMobileRef(vehicle);
            }
            if (vehicle.definition != null && MobileCache.TryGetValue(vehicle.definition, out bool cached))
            {
                return cached;
            }
            return true;
        }

        /// <summary>
        /// True when every cargo unit inside <paramref name="loadout"/> is a self-propelled ground vehicle
        /// (returns false for stationary munition containers/pallets or towed trailers).
        /// </summary>
        public static bool IsLoadoutMobile(Loadout loadout)
        {
            if (loadout == null || loadout.mounts == null || Encyclopedia.Lookup == null)
            {
                return false;
            }
            bool any = false;
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                Loadout.Mount mount = loadout.mounts[i];
                if (mount.MountType != MountType.Cargo || mount.CargoLoad == null || mount.CargoLoad.CarriedUnits == null)
                {
                    continue;
                }
                List<string> units = mount.CargoLoad.CarriedUnits;
                for (int u = 0; u < units.Count; u++)
                {
                    if (!Encyclopedia.Lookup.TryGetValue(units[u], out UnitDefinition ud) || ud == null)
                    {
                        continue;
                    }
                    any = true;
                    if (!CanDrive(ud))
                    {
                        return false;
                    }
                }
            }
            return any;
        }

        /// <summary>True when a live radar truck's FireControl currently has any registered turrets (serving a Stratolance battery).</summary>
        public static bool HasRegisteredTurrets(GroundVehicle vehicle)
        {
            if (vehicle == null || FireControlTurretsRef == null)
            {
                return false;
            }
            FireControl fc = vehicle.GetComponentInChildren<FireControl>(false);
            if (fc == null)
            {
                return false;
            }
            List<Turret> turrets = FireControlTurretsRef(fc);
            if (turrets == null || turrets.Count == 0)
            {
                return false;
            }
            for (int i = 0; i < turrets.Count; i++)
            {
                Turret t = turrets[i];
                if (t != null)
                {
                    Unit u = t.GetAttachedUnit();
                    if (u != null && !u.disabled)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Maps a ground unit's <see cref="GroundRole"/> to its <see cref="CargoKind"/>.</summary>
        public static CargoKind CargoKindOf(UnitDefinition def)
        {
            switch (RoleOf(def))
            {
                case GroundRole.Repair: return CargoKind.Repair;
                case GroundRole.Radar: return CargoKind.Radar;
                case GroundRole.AirDefence: return CargoKind.AirDefence;
                case GroundRole.LandRearm: return CargoKind.LandSupply;
                case GroundRole.NavalRearm: return CargoKind.NavalSupply;
                case GroundRole.Armor: return CargoKind.Armor;
                case GroundRole.Artillery: return CargoKind.Artillery;
                default: return CargoKind.None;
            }
        }

        /// <summary>True when <paramref name="def"/> is a light transport helicopter (max cargo bay &lt; 10 t, e.g. UH-90 Ibis).</summary>
        public static bool IsLightTransport(AircraftDefinition def)
        {
            if (def == null || def.unitPrefab == null)
            {
                return false;
            }
            Aircraft prefab = def.unitPrefab.GetComponent<Aircraft>();
            WeaponManager wm = prefab != null ? prefab.weaponManager : null;
            if (wm == null || wm.hardpointSets == null)
            {
                return false;
            }
            float maxMass = 0f;
            for (int i = 0; i < wm.hardpointSets.Length; i++)
            {
                HardpointSet set = wm.hardpointSets[i];
                if (set != null && set.massLimit > maxMass)
                {
                    maxMass = set.massLimit;
                }
            }
            return maxMass > 0f && maxMass < 10000f;
        }

        /// <summary>Returns the CargoKind carried by a live aircraft's active cargo stations (with remaining ammo).</summary>
        public static CargoKind CargoKindOfAircraft(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.weaponStations == null)
            {
                return CargoKind.None;
            }
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws == null || ws.Ammo <= 0 || ws.WeaponInfo == null || !ws.WeaponInfo.cargo)
                {
                    continue;
                }
                if (ws.Weapons != null)
                {
                    for (int w = 0; w < ws.Weapons.Count; w++)
                    {
                        if (ws.Weapons[w] is UnitCargo uc)
                        {
                            CargoKind shown = CargoKindOf(uc.shownDefinition);
                            if (shown != CargoKind.None)
                            {
                                return shown;
                            }
                            List<UnitDefinition> defs = uc.GetCargoDefinitions();
                            if (defs != null)
                            {
                                for (int d = 0; d < defs.Count; d++)
                                {
                                    CargoKind ck = CargoKindOf(defs[d]);
                                    if (ck != CargoKind.None)
                                    {
                                        return ck;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            return CargoKind.None;
        }

        /// <summary>
        /// What is in every cargo bay now, for the debug window. <c>GetCargoDefinitions</c> keeps units that were already unloaded, so the
        /// list of carried units is read instead.
        /// </summary>
        public static void FillCargo(Aircraft aircraft, List<DebugCargoBay> output)
        {
            output.Clear();
            for (int i = 0; aircraft != null && aircraft.weaponStations != null && i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws == null || ws.WeaponInfo == null || !(ws.WeaponInfo.cargo || ws.WeaponInfo.troops))
                {
                    continue;
                }
                bool bays = false;
                for (int w = 0; ws.Weapons != null && w < ws.Weapons.Count; w++)
                {
                    if (!(ws.Weapons[w] is UnitCargo uc) || uc == null)
                    {
                        continue;
                    }
                    bays = true;
                    var bay = new DebugCargoBay
                    {
                        Left = uc.GetAmmoLoaded(),
                        Full = uc.GetFullAmmo(),
                        Mass = uc.currentMass,
                        MassLimit = uc.CargoLimits.massLimit,
                    };
                    AboardScratch.Clear();
                    List<CarriedUnit> carried = CarriedUnitsRef != null ? CarriedUnitsRef(uc) : null;
                    if (carried != null)
                    {
                        for (int c = 0; c < carried.Count; c++)
                        {
                            if (carried[c] != null)
                            {
                                AboardScratch.Add(carried[c].GetDefinition());
                            }
                        }
                    }
                    else if (uc.GetCargoDefinitions() != null)
                    {
                        AboardScratch.AddRange(uc.GetCargoDefinitions());
                    }
                    for (int d = 0; d < AboardScratch.Count; d++)
                    {
                        if (AboardScratch[d] != null)
                        {
                            bay.Add(AboardScratch[d].unitName, !AboardScratch[d].IsAirdroppable);
                        }
                    }
                    output.Add(bay);
                }
                if (!bays)
                {
                    var bay = new DebugCargoBay { Left = ws.Ammo, Full = ws.FullAmmo, Troops = ws.WeaponInfo.troops };
                    bay.Add(ws.WeaponInfo.shortName ?? "", false);
                    output.Add(bay);
                }
            }
            AboardScratch.Clear();
        }

        public static bool CarriesTroops(Aircraft aircraft)
        {
            for (int i = 0; aircraft.weaponStations != null && i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws != null && ws.WeaponInfo != null && ws.WeaponInfo.troops)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>False for containers and for vehicles without an engine: they stay where they come down.</summary>
        public static bool CanDrive(UnitDefinition def)
        {
            GroundVehicle gv = def is VehicleDefinition && def.unitPrefab != null ? def.unitPrefab.GetComponent<GroundVehicle>() : null;
            return gv != null && IsMobile(gv);
        }

        /// <summary>True when a munitions container or another non-vehicle is still aboard.</summary>
        public static bool HasContainer(Aircraft aircraft)
        {
            for (int i = 0; aircraft.weaponStations != null && i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws == null || ws.Ammo <= 0 || ws.WeaponInfo == null || !ws.WeaponInfo.cargo || ws.Weapons == null)
                {
                    continue;
                }
                for (int w = 0; w < ws.Weapons.Count; w++)
                {
                    List<UnitDefinition> defs = ws.Weapons[w] is UnitCargo uc ? uc.GetCargoDefinitions() : null;
                    for (int d = 0; defs != null && d < defs.Count; d++)
                    {
                        if (defs[d] != null && !(defs[d] is VehicleDefinition))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        /// <summary>True when every remaining cargo unit loaded on <paramref name="aircraft"/> supports parachute airdrop (0.35 <c>UnitDefinition.IsAirdroppable</c>).</summary>
        public static bool CanAirdropAllCargo(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.weaponStations == null)
            {
                return false;
            }
            bool any = false;
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws == null || ws.Ammo <= 0 || ws.WeaponInfo == null || !ws.WeaponInfo.cargo || ws.Weapons == null)
                {
                    continue;
                }
                for (int w = 0; w < ws.Weapons.Count; w++)
                {
                    if (ws.Weapons[w] is UnitCargo uc)
                    {
                        List<UnitDefinition> defs = uc.GetCargoDefinitions();
                        if (defs != null && defs.Count > 0)
                        {
                            for (int d = 0; d < defs.Count; d++)
                            {
                                UnitDefinition ud = defs[d];
                                if (ud == null) continue;
                                any = true;
                                if (!ud.IsAirdroppable)
                                {
                                    return false;
                                }
                            }
                        }
                        else if (uc.shownDefinition != null)
                        {
                            any = true;
                            if (!uc.shownDefinition.IsAirdroppable)
                            {
                                return false;
                            }
                        }
                    }
                }
            }
            return any;
        }

        /// <summary>The cargo kinds this transport aircraft can legally carry for <paramref name="hq"/> (vehicles + containers).</summary>
        public static CargoMask GetCapabilities(FactionHQ hq, AircraftDefinition def, bool requireAirdroppable = false)
        {
            CargoMask mask = CargoMask.None;
            if (hq == null || def == null || def.unitPrefab == null || Encyclopedia.i == null)
            {
                return mask;
            }
            Aircraft prefab = def.unitPrefab.GetComponent<Aircraft>();
            WeaponManager wm = prefab != null ? prefab.weaponManager : null;
            if (wm == null || wm.hardpointSets == null)
            {
                return mask;
            }
            SupplyScratch.Clear();
            bool respect = DirectorConfig.RespectRestrictions == null || DirectorConfig.RespectRestrictions.Value;
            List<VehicleDefinition> vehicles = Encyclopedia.i.vehicles;
            List<UnitDefinition> others = Encyclopedia.i.otherUnits;
            for (int i = 0; i < wm.hardpointSets.Length; i++)
            {
                HardpointSet set = wm.hardpointSets[i];
                if (FindTroopMount(set, hq, respect, out _) != null)
                {
                    mask |= CargoMask.Troops;
                }
                if (set == null || set.weaponOptions == null || FindCargoMount(set, hq, respect) == null)
                {
                    continue;
                }
                var limits = new CargoLimits(set.dimensions, set.massLimit);
                if (vehicles != null)
                {
                    for (int v = 0; v < vehicles.Count; v++)
                    {
                        VehicleDefinition vd = vehicles[v];
                        if (!IsEligibleCargoUnit(hq, limits, 0f, vd, requireAirdroppable, out CargoKind ck))
                        {
                            continue;
                        }
                        mask |= VehicleRoles.MaskOf(ck);
                    }
                }
                if (others != null)
                {
                    for (int o = 0; o < others.Count; o++)
                    {
                        UnitDefinition ud = others[o];
                        if (!IsEligibleCargoUnit(hq, limits, 0f, ud, requireAirdroppable, out CargoKind ck))
                        {
                            continue;
                        }
                        mask |= VehicleRoles.MaskOf(ck);
                    }
                }
            }
            return mask;
        }

        private static bool IsEligibleCargoUnit(FactionHQ hq, CargoLimits limits, float usedMass, UnitDefinition ud,
            bool requireAirdroppable, out CargoKind ck)
        {
            ck = CargoKind.None;
            if (ud == null || string.IsNullOrEmpty(ud.jsonKey))
            {
                return false;
            }
            ck = CargoKindOf(ud);
            if (ck == CargoKind.None)
            {
                return false;
            }
            if (requireAirdroppable && !ud.IsAirdroppable)
            {
                return false;
            }
            if (ud is VehicleDefinition vd && !hq.ignoreCargoSupply)
            {
                SupplyScratch.TryGetValue(vd, out int alreadyPicked);
                if (!hq.CanWithdrawVehicles(vd, alreadyPicked + 1))
                {
                    return false;
                }
            }
            return CargoManagerUI.AllowedAndFits(limits, usedMass, ud);
        }

        /// <summary>A transport loadout ready to fly.</summary>
        internal struct BuiltLoad
        {
            public Loadout Loadout;
            public float Fuel;
            public string Label;
            /// <summary>Units aboard that serve the need itself.</summary>
            public int Primary;
            /// <summary>Usefulness of the whole load, see <see cref="CargoPlan.Value"/>.</summary>
            public float Value;
            public AdCounts Counts;
            public CargoMask Kinds;
            /// <summary>Launchers that need a radar are aboard.</summary>
            public bool Battery;
            /// <summary>Something aboard has no parachute.</summary>
            public bool MustLand;
            /// <summary>Infantry that captures from inside the landed helicopter.</summary>
            public bool Troops;
        }

        /// <summary>
        /// Builds a legal transport loadout for <paramref name="request"/>: a matching StandardLoadout for ammunition on helicopters,
        /// otherwise a 0.35 <see cref="CargoLoad"/> planned by <see cref="CargoManifest"/> within the bays' <c>CargoLimits</c>,
        /// <c>precludingHardpointSets</c>, faction restrictions and vehicle supply.
        /// </summary>
        public static bool TryBuildLoadout(FactionHQ hq, AircraftDefinition def, in CargoRequest request, bool isPlane, bool parachuteOnly,
            bool mobileOnly, out BuiltLoad built, float maxCargoKg = float.MaxValue)
        {
            built = new BuiltLoad { Fuel = 0.8f };
            if (hq == null || def == null || request.Kind == CargoKind.None || def.unitPrefab == null || def.aircraftParameters == null
                || Encyclopedia.i == null)
            {
                return false;
            }
            Aircraft prefab = def.unitPrefab.GetComponent<Aircraft>();
            WeaponManager wm = prefab != null ? prefab.weaponManager : null;
            if (wm == null || wm.hardpointSets == null || wm.hardpointSets.Length == 0)
            {
                return false;
            }
            built.Fuel = def.aircraftParameters.DefaultFuelLevel;
            if (!isPlane && !mobileOnly && (request.Kind == CargoKind.LandSupply || request.Kind == CargoKind.NavalSupply)
                && TryPickStandard(hq, def, wm, in request, parachuteOnly, ref built))
            {
                return true;
            }

            bool respect = DirectorConfig.RespectRestrictions == null || DirectorConfig.RespectRestrictions.Value;
            HardpointSet[] sets = wm.hardpointSets;
            RefreshOptions(hq);
            bool capture = request.MinCaptureStrength > 0f;
            var bays = new CargoBays(sets, hq, respect, keepMissileBay: capture) { MaxKg = maxCargoKg };
            Func<CargoOption, bool> allowed = null;
            if (parachuteOnly || mobileOnly)
            {
                allowed = o => (!parachuteOnly || o.Airdroppable) && (!mobileOnly || o.Mobile);
            }
            if (!CargoManifest.Build(in request, Options, bays, allowed, PlanScratch))
            {
                return false;
            }
            Loadout.Mount[] picked = bays.ToMounts();
            var names = new System.Text.StringBuilder(capture ? "Capture:" : "Logistics:");
            for (int i = 0; i < PlanScratch.Items.Count; i++)
            {
                CargoOption o = Options[PlanScratch.Items[i]];
                names.Append(i > 0 ? "+" : "").Append(o.Name);
                built.Counts.Add(o.Roles);
                built.Kinds |= VehicleRoles.MaskOf(o.Kind);
                built.Battery |= o.NeedsRadar;
                built.MustLand |= !o.Airdroppable;
            }
            built.Primary = PlanScratch.Primary;
            built.Value = PlanScratch.Value;

            if (capture && FillGroundAttack(sets, picked, hq, respect))
            {
                names.Append("+missiles");
            }
            built.Label = names.ToString();
            FillSelfDefence(sets, picked, hq, respect);
            built.Loadout = Compose(picked);
            return true;
        }

        /// <summary>Fuel for a landing on a strip: hours of flight, and light enough to stop.</summary>
        private const float StripFuel = 0.3f;

        /// <summary>A load for a landing with rockets: both rocket mounts, and no more cargo than stops on <paramref name="strip"/>.</summary>
        public static bool TryBuildStripLoadout(FactionHQ hq, AircraftDefinition def, in CargoRequest request, bool mobileOnly, in StolSite strip,
            out BuiltLoad built)
        {
            built = default;
            Aircraft prefab = def != null && def.unitPrefab != null ? def.unitPrefab.GetComponent<Aircraft>() : null;
            HardpointSet[] sets = prefab != null && prefab.weaponManager != null ? prefab.weaponManager.hardpointSets : null;
            Brain.EngineData engines = Brain.EngineBook.Get(def);
            if (sets == null || engines == null || engines.FuelCapacity <= 0f || def.aircraftInfo == null || def.aircraftParameters == null)
            {
                return false;
            }
            bool respect = DirectorConfig.RespectRestrictions == null || DirectorConfig.RespectRestrictions.Value;
            float mass = def.mass + engines.FuelCapacity * StripFuel;
            int mounts = 0;
            for (int i = 0; i < sets.Length; i++)
            {
                WeaponMount rockets = FindRockets(sets[i], hq, respect);
                mass += rockets != null ? rockets.mass : 0f;
                mounts += rockets != null ? 1 : 0;
            }
            float most = StolProfile.MaxMass(strip.Length, def.aircraftInfo.maxWeight, def.aircraftParameters.landingSpeed, strip.Hilltop,
                Hosting.FieldStolState.ThinAir(strip.Y));
            if (mounts < 2 || most <= mass
                || !TryBuildLoadout(hq, def, in request, isPlane: true, parachuteOnly: false, mobileOnly, out built, most - mass))
            {
                return false;
            }
            for (int i = 0; i < sets.Length; i++)
            {
                WeaponMount rockets = FindRockets(sets[i], hq, respect);
                if (rockets != null)
                {
                    built.Loadout.mounts[i] = Loadout.Mount.FromWeaponMountSafe(rockets);
                }
            }
            built.Fuel = StripFuel;
            built.Label += "+rockets";
            return true;
        }

        private static WeaponMount FindRockets(HardpointSet set, FactionHQ hq, bool respect)
        {
            for (int k = 0; set != null && set.weaponOptions != null && k < set.weaponOptions.Count; k++)
            {
                WeaponMount m = set.weaponOptions[k];
                if (m != null && m.info != null && m.info.jato && !(respect && hq.restrictedWeapons.Contains(m.name)))
                {
                    return m;
                }
            }
            return null;
        }

        private static Loadout Compose(Loadout.Mount[] picked)
        {
            var composed = new Loadout();
            for (int i = 0; i < picked.Length; i++)
            {
                composed.mounts.Add(picked[i]);
            }
            return composed;
        }

        private static void FillSelfDefence(HardpointSet[] sets, Loadout.Mount[] picked, FactionHQ hq, bool respect)
        {
            // Lightweight A-A self-defence (e.g. IRM-S1 on transport helos) on the remaining non-precluded non-cargo pylons.
            // Never mount radomes, lasers, power pods, or jammer pods on cargo sorties; the ECM pod of a helicopter comes later (EcmPods).
            for (int i = 0; i < sets.Length; i++)
            {
                if (picked[i].MountType != MountType.Empty || IsPrecluded(sets, picked, i))
                {
                    continue;
                }
                HardpointSet set = sets[i];
                if (set == null || set.weaponOptions == null)
                {
                    continue;
                }
                WeaponMount bestSelfDef = null;
                for (int k = 0; k < set.weaponOptions.Count; k++)
                {
                    WeaponMount m = set.weaponOptions[k];
                    if (m == null || (respect && hq.restrictedWeapons.Contains(m.name)))
                    {
                        continue;
                    }
                    if (m.Cargo || m.Troops || m.slingloadHook || IsDisallowedCargoAuxMount(m))
                    {
                        continue;
                    }
                    if (m.info != null && m.info.effectiveness.antiAir > 0.3f && !m.info.gun && !m.info.bomb && m.mass <= 400f)
                    {
                        bestSelfDef = m;
                        break;
                    }
                }
                if (bestSelfDef != null)
                {
                    picked[i] = Loadout.Mount.FromWeaponMountSafe(bestSelfDef);
                }
            }
        }

        /// <summary>
        /// A helicopter that can take an airbase: infantry in as many cabins as the defence asks for and guided missiles against ground targets in
        /// the bay that is left; a heavy transport takes the lightest vehicles that are strong enough, and missiles if a bay is left.
        /// </summary>
        public static bool TryBuildCapture(FactionHQ hq, AircraftDefinition def, float minStrength, out BuiltLoad built)
        {
            built = default;
            Aircraft prefab = def != null && def.unitPrefab != null ? def.unitPrefab.GetComponent<Aircraft>() : null;
            HardpointSet[] sets = prefab != null && prefab.weaponManager != null ? prefab.weaponManager.hardpointSets : null;
            if (hq == null || sets == null || def.aircraftParameters == null)
            {
                return false;
            }
            bool respect = DirectorConfig.RespectRestrictions == null || DirectorConfig.RespectRestrictions.Value;
            var picked = new Loadout.Mount[sets.Length];
            float strength = 0f;
            // The rear cabin first: the front one can carry missiles instead.
            for (int i = sets.Length - 1; i >= 0 && (strength <= 0f || strength < minStrength); i--)
            {
                WeaponMount troops = FindTroopMount(sets[i], hq, respect, out float cabin);
                if (troops != null && !IsPrecluded(sets, picked, i))
                {
                    picked[i] = Loadout.Mount.FromWeaponMountSafe(troops);
                    strength += cabin;
                }
            }
            if (strength > 0f && strength >= minStrength)
            {
                FillGroundAttack(sets, picked, hq, respect);
                FillSelfDefence(sets, picked, hq, respect);
                built.Loadout = Compose(picked);
                built.Fuel = def.aircraftParameters.DefaultFuelLevel;
                built.Label = "Capture:infantry " + strength.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
                built.Primary = 1;
                built.Value = 1f;
                built.Kinds = CargoMask.Troops;
                built.Troops = true;
                return true;
            }
            if (IsLightTransport(def))
            {
                return false;
            }
            var request = new CargoRequest { Kind = CargoKind.Armor, Count = 3, MinCaptureStrength = Math.Max(1f, minStrength) };
            if (!TryBuildLoadout(hq, def, in request, isPlane: false, parachuteOnly: false, mobileOnly: true, out built))
            {
                return false;
            }
            built.Value = 1f; // on equal terms with infantry, distance and stock decide (tracker #129)
            return true;
        }

        /// <summary>Guided missiles against ground targets in the bays that are left. False = none fit.</summary>
        private static bool FillGroundAttack(HardpointSet[] sets, Loadout.Mount[] picked, FactionHQ hq, bool respect)
        {
            bool any = false;
            for (int i = 0; i < sets.Length; i++)
            {
                WeaponMount missiles = picked[i].MountType != MountType.Empty || IsPrecluded(sets, picked, i)
                    ? null : FindGroundAttackMount(sets[i], hq, respect);
                if (missiles != null)
                {
                    picked[i] = Loadout.Mount.FromWeaponMountSafe(missiles);
                    any = true;
                }
            }
            return any;
        }

        private static WeaponMount FindTroopMount(HardpointSet set, FactionHQ hq, bool respectRestrictions, out float strength)
        {
            strength = 0f;
            WeaponMount best = null;
            for (int k = 0; set != null && set.weaponOptions != null && k < set.weaponOptions.Count; k++)
            {
                WeaponMount m = set.weaponOptions[k];
                if (m == null || !m.Troops || m.prefab == null || (respectRestrictions && hq.restrictedWeapons.Contains(m.name)))
                {
                    continue;
                }
                float total = 0f;
                foreach (MountedTroops t in m.prefab.GetComponentsInChildren<MountedTroops>(true))
                {
                    total += t.GetAmmoTotal();
                }
                if (total > strength)
                {
                    strength = total;
                    best = m;
                }
            }
            return best;
        }

        private static WeaponMount FindGroundAttackMount(HardpointSet set, FactionHQ hq, bool respectRestrictions)
        {
            WeaponMount best = null;
            float bestScore = 0.3f;
            for (int k = 0; set != null && set.weaponOptions != null && k < set.weaponOptions.Count; k++)
            {
                WeaponMount m = set.weaponOptions[k];
                WeaponInfo info = m != null ? m.info : null;
                if (info == null || !info.missile || info.nuclear || info.cargo || info.sling || m.Cargo || m.Troops || IsDisallowedCargoAuxMount(m)
                    || (respectRestrictions && hq.restrictedWeapons.Contains(m.name)))
                {
                    continue;
                }
                if (info.effectiveness.antiSurface > bestScore)
                {
                    bestScore = info.effectiveness.antiSurface;
                    best = m;
                }
            }
            return best;
        }

        /// <summary>Longest range of the artillery the faction has in stock, m; 0 = none.</summary>
        public static float ArtilleryRange(FactionHQ hq)
        {
            float best = 0f;
            if (hq != null && Encyclopedia.i != null)
            {
                RefreshOptions(hq);
                for (int i = 0; i < Options.Count; i++)
                {
                    if (Options[i].Kind == CargoKind.Artillery && Options[i].Stock > 0)
                    {
                        best = Math.Max(best, Options[i].Range);
                    }
                }
            }
            return best;
        }

        private static bool TryPickStandard(FactionHQ hq, AircraftDefinition def, WeaponManager wm, in CargoRequest request, bool parachuteOnly,
            ref BuiltLoad built)
        {
            StandardLoadout[] standards = def.aircraftParameters.StandardLoadouts;
            if (standards == null)
            {
                return false;
            }
            int bestCount = 0;
            StandardLoadout best = null;
            for (int i = 0; i < standards.Length; i++)
            {
                StandardLoadout sl = standards[i];
                if (sl == null || sl.disabled || sl.loadout == null || !sl.AllowedByHQ(wm, hq)
                    || !CargoInSupply(hq, sl.loadout) || HasDisallowedCargoAux(sl.loadout, needsEcmPod: !CapabilityReader.HasIntegratedEcm(def)))
                {
                    continue;
                }
                int matching = CountCargo(sl.loadout, request.Kind, parachuteOnly, out bool hasOtherCargo);
                if (matching > bestCount && !hasOtherCargo)
                {
                    bestCount = matching;
                    best = sl;
                }
            }
            int want = Math.Max(1, request.Count);
            if (best == null || bestCount < Math.Min(want, 2))
            {
                return false;
            }
            built.Loadout = best.loadout;
            built.Fuel = best.FuelRatio;
            built.Label = best.Name;
            built.Primary = bestCount;
            built.Value = Math.Min(bestCount, want);
            built.Kinds = VehicleRoles.MaskOf(request.Kind);
            return true;
        }

        private static readonly List<CargoOption> Options = new List<CargoOption>(64);
        private static readonly List<UnitDefinition> OptionDefs = new List<UnitDefinition>(64);
        private static readonly CargoPlan PlanScratch = new CargoPlan();
        private const int MaxStock = 6;

        /// <summary>Everything a transport could carry; the facts are read once per scene, the stock every time.</summary>
        private static void RefreshOptions(FactionHQ hq)
        {
            if (Options.Count == 0)
            {
                AddOptions(Encyclopedia.i.vehicles);
                AddOptions(Encyclopedia.i.otherUnits);
            }
            for (int i = 0; i < Options.Count; i++)
            {
                CargoOption o = Options[i];
                o.Stock = MaxStock;
                if (OptionDefs[i] is VehicleDefinition vd && !hq.ignoreCargoSupply)
                {
                    o.Stock = 0;
                    while (o.Stock < MaxStock && hq.CanWithdrawVehicles(vd, o.Stock + 1))
                    {
                        o.Stock++;
                    }
                }
                Options[i] = o;
            }
        }

        private static void AddOptions<T>(List<T> defs) where T : UnitDefinition
        {
            if (defs == null)
            {
                return;
            }
            for (int i = 0; i < defs.Count; i++)
            {
                UnitDefinition ud = defs[i];
                CargoKind kind = ud != null && !string.IsNullOrEmpty(ud.jsonKey) ? CargoKindOf(ud) : CargoKind.None;
                if (kind == CargoKind.None)
                {
                    continue;
                }
                VehicleFacts facts = FactsOf(ud);
                GroundVehicle prefab = ud.unitPrefab != null ? ud.unitPrefab.GetComponent<GroundVehicle>() : null;
                Options.Add(new CargoOption
                {
                    Name = ud.unitName,
                    Kind = kind,
                    Roles = AdRolesOf(ud),
                    NeedsRadar = facts.NeedsRadar,
                    SalvoFiller = VehicleRoles.IsSalvoFiller(in facts, ud.mass),
                    Mobile = prefab != null && IsMobile(prefab),
                    Airdroppable = ud.IsAirdroppable,
                    Mass = ud.mass,
                    Width = ud.width,
                    Length = ud.length,
                    Height = ud.height,
                    AntiAir = facts.AntiAir,
                    AntiMissile = facts.AntiMissile,
                    Value = ud.value,
                    Range = MaxWeaponRange(ud),
                    CaptureStrength = ud.captureStrength,
                });
                OptionDefs.Add(ud);
            }
        }

        private static float MaxWeaponRange(UnitDefinition def)
        {
            float best = 0f;
            Weapon[] weapons = def.unitPrefab != null ? def.unitPrefab.GetComponentsInChildren<Weapon>(true) : null;
            for (int i = 0; weapons != null && i < weapons.Length; i++)
            {
                WeaponInfo info = weapons[i] != null ? weapons[i].info : null;
                if (info != null)
                {
                    best = Math.Max(best, info.targetRequirements.maxRange);
                }
            }
            return best;
        }

        /// <summary>The cargo bays of one aircraft, packed the way the game packs them (loading order, no rotation).</summary>
        private sealed class CargoBays : ICargoSpace
        {
            private const float LightBayKg = 10000f;

            private sealed class Bay
            {
                public int Set;
                public WeaponMount Mount;
                public CargoLimits Limits;
                public RectPacker Packer;
                public float UsedMass;
                public int Armor;
                public readonly List<int> Units = new List<int>(4);
            }

            private readonly HardpointSet[] _sets;
            private readonly WeaponMount[] _mounts;
            private readonly List<Bay> _bays = new List<Bay>(2);
            private readonly List<(int option, int set)> _log = new List<(int, int)>(8);

            /// <summary>Order in which bays are opened.</summary>
            private readonly int[] _order;

            /// <param name="keepMissileBay">Small bays first, those that can carry missiles after the others of their size.</param>
            public CargoBays(HardpointSet[] sets, FactionHQ hq, bool respectRestrictions, bool keepMissileBay = false)
            {
                _sets = sets;
                _mounts = new WeaponMount[sets.Length];
                for (int i = 0; i < sets.Length; i++)
                {
                    _mounts[i] = FindCargoMount(sets[i], hq, respectRestrictions);
                    if (_mounts[i] != null)
                    {
                        Capacity = Math.Max(Capacity, sets[i].massLimit);
                    }
                }
                _order = new int[sets.Length];
                var rank = new float[sets.Length];
                for (int i = 0; i < sets.Length; i++)
                {
                    _order[i] = i;
                    rank[i] = !keepMissileBay || _mounts[i] == null ? i
                        : sets[i].massLimit * 1000f + (FindGroundAttackMount(sets[i], hq, respectRestrictions) != null ? sets.Length : 0) + i;
                }
                Array.Sort(rank, _order);
            }

            public float Capacity { get; }

            /// <summary>Weight all bays together may take, kg.</summary>
            public float MaxKg { get; set; } = float.MaxValue;

            public bool TryAdd(in CargoOption option, int index)
            {
                for (int i = 0; i < _bays.Count; i++)
                {
                    if (TryPack(_bays[i], in option, index))
                    {
                        return true;
                    }
                }
                Loadout.Mount[] picked = ToMounts();
                for (int k = 0; k < _order.Length; k++)
                {
                    int i = _order[k];
                    if (_mounts[i] == null || picked[i].MountType != MountType.Empty || IsPrecluded(_sets, picked, i))
                    {
                        continue;
                    }
                    Bay bay = Open(i);
                    if (TryPack(bay, in option, index))
                    {
                        _bays.Add(bay);
                        return true;
                    }
                }
                return false;
            }

            private Bay Open(int set)
            {
                var limits = new CargoLimits(_sets[set].dimensions, _sets[set].massLimit);
                return new Bay
                {
                    Set = set,
                    Mount = _mounts[set],
                    Limits = limits,
                    Packer = new RectPacker(limits.dimensions.x, limits.dimensions.z),
                };
            }

            private bool TryPack(Bay bay, in CargoOption option, int index)
            {
                // Light helicopters (UH-90 Ibis) keep a quarter of the bay's mass free for hot and high landings: full mass only for one
                // repair or air-defence vehicle, and never two armoured ones.
                bool light = bay.Limits.massLimit > 0f && bay.Limits.massLimit < LightBayKg;
                bool armor = option.Kind == CargoKind.Armor;
                if (light && ((armor && bay.Armor > 0)
                    || ((armor || bay.Units.Count > 0) && bay.UsedMass + option.Mass > bay.Limits.massLimit * 0.75f)))
                {
                    return false;
                }
                float aboard = 0f;
                for (int i = 0; i < _bays.Count; i++)
                {
                    aboard += _bays[i].UsedMass;
                }
                if (aboard + option.Mass > MaxKg)
                {
                    return false;
                }
                if (!CargoManagerUI.AllowedAndFits(bay.Limits, bay.UsedMass, OptionDefs[index])
                    || !bay.Packer.Insert(option.Width, option.Length).HasValue)
                {
                    return false;
                }
                bay.Units.Add(index);
                bay.UsedMass += option.Mass;
                bay.Armor += armor ? 1 : 0;
                _log.Add((index, bay.Set));
                return true;
            }

            public object Save()
            {
                return _log.ToArray();
            }

            public void Restore(object saved)
            {
                var log = ((int option, int set)[])saved;
                _bays.Clear();
                _log.Clear();
                for (int i = 0; i < log.Length; i++)
                {
                    Bay bay = null;
                    for (int b = 0; b < _bays.Count; b++)
                    {
                        bay = _bays[b].Set == log[i].set ? _bays[b] : bay;
                    }
                    if (bay == null)
                    {
                        bay = Open(log[i].set);
                        _bays.Add(bay);
                    }
                    CargoOption o = Options[log[i].option];
                    TryPack(bay, in o, log[i].option);
                }
            }

            public Loadout.Mount[] ToMounts()
            {
                var mounts = new Loadout.Mount[_sets.Length];
                for (int i = 0; i < _bays.Count; i++)
                {
                    var units = new List<UnitDefinition>(_bays[i].Units.Count);
                    for (int u = 0; u < _bays[i].Units.Count; u++)
                    {
                        units.Add(OptionDefs[_bays[i].Units[u]]);
                    }
                    mounts[_bays[i].Set] = new Loadout.Mount(_bays[i].Mount, new CargoLoad(units));
                }
                return mounts;
            }
        }

        /// <summary><paramref name="needsEcmPod"/>: the airframe has no jammer of its own, so its pod is defence and not a power module.</summary>
        internal static bool IsDisallowedCargoAuxMount(WeaponMount m, bool needsEcmPod = false)
        {
            if (m == null)
            {
                return false;
            }
            bool isLaser = m.info != null && m.info.energy && !m.info.jammer;
            bool isJammer = m.info != null && m.info.jammer;
            return LogisticsPlanner.ShouldSkipAuxMountForCargo(m.radar, isLaser, m.countermeasure, isJammer, needsEcmPod);
        }

        internal static bool HasDisallowedCargoAux(Loadout loadout, bool needsEcmPod = false)
        {
            if (loadout == null || loadout.mounts == null)
            {
                return false;
            }
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                if (IsDisallowedCargoAuxMount(loadout.mounts[i].WeaponMount, needsEcmPod))
                {
                    return true;
                }
            }
            return false;
        }

        private static WeaponMount FindCargoMount(HardpointSet set, FactionHQ hq, bool respectRestrictions)
        {
            if (set == null || set.weaponOptions == null)
            {
                return null;
            }
            for (int k = 0; k < set.weaponOptions.Count; k++)
            {
                WeaponMount m = set.weaponOptions[k];
                if (m == null || (respectRestrictions && hq.restrictedWeapons.Contains(m.name)))
                {
                    continue;
                }
                if (m.Cargo)
                {
                    return m;
                }
            }
            return null;
        }

        private static bool CargoInSupply(FactionHQ hq, Loadout loadout)
        {
            if (hq.ignoreCargoSupply || loadout == null || loadout.mounts == null)
            {
                return true;
            }
            SupplyScratch.Clear();
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                Loadout.Mount mount = loadout.mounts[i];
                if (mount.MountType == MountType.Cargo && mount.CargoLoad != null && !mount.CargoLoad.AvailableFromHQ(hq, SupplyScratch))
                {
                    return false;
                }
            }
            return true;
        }

        private static int CountCargo(Loadout loadout, CargoKind kind, bool requireAirdroppable, out bool hasOtherCargo)
        {
            hasOtherCargo = false;
            int count = 0;
            if (loadout == null || loadout.mounts == null)
            {
                return 0;
            }
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                Loadout.Mount mount = loadout.mounts[i];
                if (mount.MountType == MountType.Cargo && mount.CargoLoad != null && mount.CargoLoad.CarriedUnits != null)
                {
                    List<string> units = mount.CargoLoad.CarriedUnits;
                    for (int u = 0; u < units.Count; u++)
                    {
                        if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(units[u], out UnitDefinition ud))
                        {
                            if (requireAirdroppable && !ud.IsAirdroppable)
                            {
                                hasOtherCargo = true;
                                continue;
                            }
                            CargoKind ck = CargoKindOf(ud);
                            if (ck == kind)
                            {
                                count++;
                            }
                            else
                            {
                                hasOtherCargo = true;
                            }
                        }
                    }
                }
                else if (mount.WeaponMount != null && (mount.WeaponMount.Troops || (mount.WeaponMount.info != null && mount.WeaponMount.info.mountedUnit)))
                {
                    hasOtherCargo = true;
                }
            }
            return count;
        }

        private static bool IsPrecluded(HardpointSet[] sets, Loadout.Mount[] picked, int index)
        {
            for (int j = 0; j < sets.Length; j++)
            {
                if (j == index || picked[j].MountType == MountType.Empty)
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
    }
}

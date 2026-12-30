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
        /// <summary>
        /// 0.21.0: spawns a stocked transport/evac helicopter (e.g. VL-49 Tarantula, UH-90 Ibis) with a directed
        /// <see cref="AI.Logistics.LogisticsDirector"/> loadout or (when <paramref name="directedOnly"/> is false)
        /// a vanilla cargo/troop standard loadout so <c>AIHeloTransportState</c> handles logistics, capture, and resupply.
        /// </summary>
        private static bool TrySpawnTransportHelo(FactionHQ hq, bool directedOnly = false)
        {
            if (ActiveAi == null || AirbasesSorted == null || hq == null || FactionDirector.StateOf(hq) == null)
            {
                return false;
            }
            float limit = ComputeCombatLimit(hq);
            bool separateLogi = UseSeparateLogistics(limit, out int logiLimit);
            int activeLogi = CountLogisticsActive(hq, out int activeTransport, out _);
            AI.Logistics.LogisticsDirector.PendingAirCount(hq, out int pendingHelos, out int pendingPlanes);
            int maxHelos = DirectorConfig.MaxTransportHelos.Value;
            if (separateLogi)
            {
                if (SortieGates.LogisticsFreeSlots(logiLimit, activeLogi, pendingHelos + pendingPlanes) <= 0)
                {
                    return false;
                }
            }
            else
            {
                int free = FreeSlots(hq, out _);
                if (free <= 0)
                {
                    return false;
                }
                if (limit <= 4f)
                {
                    maxHelos = Math.Min(maxHelos, 1);
                }
            }
            if (maxHelos <= 0 || activeTransport + pendingHelos >= maxHelos)
            {
                return false;
            }
            int reserve = SortieGates.Reserve(hq.reserveAirframes, hq.factionPlayers.Count, hq.extraReservesPerPlayer);
            List<(Airbase airbase, float distance)> sorted = AirbasesSorted(hq);
            int reportedActive = separateLogi ? activeLogi : ActiveAi(hq).Count;
            float reportedLimit = separateLogi ? logiLimit : limit;
            if (AI.Logistics.LogisticsDirector.TrySpawnLogisticsHelo(hq, sorted, reserve, reportedActive, reportedLimit))
            {
                return true;
            }
            if (directedOnly)
            {
                return false;
            }
            List<AircraftDefinition> types = Encyclopedia.i.aircraft;
            if (types == null || types.Count == 0)
            {
                return false;
            }
            bool enemyAirbaseToCapture = hq.TryGetNearestEnemyAirbase(default, 0.5f, out _);
            int startIdx = (int)(Rng.Main.NextDouble() * types.Count);
            for (int step = 0; step < types.Count; step++)
            {
                AircraftDefinition def = types[(startIdx + step) % types.Count];
                if (def == null || !IsTransportCapable(def))
                {
                    continue;
                }
                if (!hq.AircraftSupply.TryGetValue(def, out FactionHQ.RuntimeSupply supply) || !SortieGates.HasStock(supply.Count, reserve))
                {
                    continue;
                }
                if (DirectorConfig.RespectRestrictions.Value && hq.restrictedAircraft.Contains(def.jsonKey))
                {
                    continue;
                }
                AircraftParameters ap = def.aircraftParameters;
                Aircraft prefab = def.unitPrefab != null ? def.unitPrefab.GetComponent<Aircraft>() : null;
                WeaponManager wm = prefab != null ? prefab.weaponManager : null;
                if (ap == null || wm == null)
                {
                    continue;
                }
                // 0.35: filter out idle Repairer/Rearmer loadouts and rotate between troop-capture (airbase capture)
                // and combat-vehicle/supply cargo loadouts instead of always picking StandardLoadouts[0].
                StandardLoadout chosen = PickTransportHeloStandardLoadout(hq, ap, wm, enemyAirbaseToCapture);
                if (chosen == null)
                {
                    continue;
                }
                Loadout loadout = EcmPods.Ensure(chosen.loadout, def, wm, hq);
                float fuel = chosen.FuelRatio;
                int livery = ap.GetRandomLiveryForFaction(hq.faction);
                for (int a = 0; a < sorted.Count; a++)
                {
                    Airbase ab = sorted[a].airbase;
                    if (CanLaunchFrom(ab, def) && CargoAllowedFrom(ab, loadout))
                    {
                        Airbase.TrySpawnResult res;
                        using (Perf.Stage(PerfStage.DirectorGameSpawn))
                        {
                            res = ab.TrySpawnAircraft(null, def, new LiveryKey(livery), loadout, null, fuel);
                        }
                        if (res.Allowed)
                        {
                            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirSortie);
                            e.Faction = FactionName(hq);
                            e.A = "vanilla_helo";
                            e.B = def.unitName + " / " + chosen.Name + " @ " + AirbaseName(ab);
                            e.F0 = supply.Count;
                            e.F1 = reserve;
                            e.F2 = reportedActive;
                            e.F3 = reportedLimit;
                            TraceLog.Emit(ref e, null);
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        private static StandardLoadout PickTransportHeloStandardLoadout(FactionHQ hq, AircraftParameters ap, WeaponManager wm,
            bool enemyAirbaseToCapture)
        {
            if (ap.StandardLoadouts == null || ap.StandardLoadouts.Length == 0)
            {
                return null;
            }
            StandardLoadout troopChoice = null;
            int troopCount = 0;
            StandardLoadout cargoChoice = null;
            int cargoCount = 0;
            for (int i = 0; i < ap.StandardLoadouts.Length; i++)
            {
                StandardLoadout sl = ap.StandardLoadouts[i];
                if (sl == null || sl.disabled || sl.loadout == null || !sl.AllowedByHQ(wm, hq))
                {
                    continue;
                }
                if (!HasCargoOrTroops(sl.loadout) || !MissionsAvailableForTransportLoadout(hq, sl.loadout))
                {
                    continue;
                }
                if (LogisticsConfig.On && !IsSupplyLoadout(sl.loadout))
                {
                    continue; // vanilla flies infantry to enemy airbases and vehicles to the nearest enemy; LogisticsDirector sends both where it is safe
                }
                if (HasTroops(sl.loadout))
                {
                    troopCount++;
                    if (Rng.Main.NextDouble() * troopCount < 1.0)
                    {
                        troopChoice = sl;
                    }
                }
                else
                {
                    cargoCount++;
                    if (Rng.Main.NextDouble() * cargoCount < 1.0)
                    {
                        cargoChoice = sl;
                    }
                }
            }
            if (troopChoice != null && cargoChoice != null)
            {
                // When an enemy airbase is available for 0.35 helo capture, give troop loadouts a 60 % chance.
                double troopProb = enemyAirbaseToCapture ? 0.60 : 0.35;
                return Rng.Main.NextDouble() < troopProb ? troopChoice : cargoChoice;
            }
            return troopChoice ?? cargoChoice;
        }

        private static bool HasTroops(Loadout loadout)
        {
            if (loadout == null || loadout.mounts == null)
            {
                return false;
            }
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                WeaponMount m = loadout.mounts[i].WeaponMount;
                if (m != null && (m.Troops || (m.info != null && m.info.troops)))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 0.35: spawns a stocked fixed-wing cargo/drone transport plane (e.g. C-75 Mercator) in Exclusive mode:
        /// first tries a directed <see cref="AI.Logistics.LogisticsDirector"/> airlift (repair / AD / radar airdrop),
        /// then a drone carrier for an open strike (<see cref="DroneCarriers"/>, tracker #103). Only where the mission allows no drone
        /// loadout (or <c>DroneCarriers</c> is off) it falls back to a vanilla StandardLoadout gated by <c>MissionsAvailableForLoadout</c> semantics.
        /// </summary>
        private static bool TrySpawnTransportPlane(FactionHQ hq, bool directedOnly = false)
        {
            if (ActiveAi == null || AirbasesSorted == null || hq == null || FactionDirector.StateOf(hq) == null)
            {
                return false;
            }
            float limit = ComputeCombatLimit(hq);
            bool separateLogi = UseSeparateLogistics(limit, out int logiLimit);
            int activeLogi = CountLogisticsActive(hq, out int activeHelos, out int activePlanes);
            AI.Logistics.LogisticsDirector.PendingAirCount(hq, out int pendingHelos, out int pendingPlanes);
            int maxHelos = DirectorConfig.MaxTransportHelos.Value;
            int maxPlanes = DirectorConfig.MaxTransportPlanes != null ? DirectorConfig.MaxTransportPlanes.Value : 2;
            if (separateLogi)
            {
                if (SortieGates.LogisticsFreeSlots(logiLimit, activeLogi, pendingHelos + pendingPlanes) <= 0)
                {
                    return false;
                }
            }
            else
            {
                int free = FreeSlots(hq, out _);
                if (free <= 0)
                {
                    return false;
                }
                if (limit <= 4f)
                {
                    maxPlanes = Math.Min(maxPlanes, 1);
                    maxHelos = Math.Min(maxHelos, 1);
                }
            }
            if (maxPlanes <= 0 || activePlanes + pendingPlanes >= maxPlanes)
            {
                return false;
            }
            int reserve = SortieGates.Reserve(hq.reserveAirframes, hq.factionPlayers.Count, hq.extraReservesPerPlayer);
            List<(Airbase airbase, float distance)> sorted = AirbasesSorted(hq);
            int reportedActive = separateLogi ? activeLogi : ActiveAi(hq).Count;
            float reportedLimit = separateLogi ? logiLimit : limit;
            if (AI.Logistics.LogisticsDirector.TrySpawnLogisticsPlane(hq, sorted, reserve, reportedActive, reportedLimit,
                helosAllowed: DirectorConfig.AllowVanillaTransportHelos.Value && maxHelos > 0, helosFull: activeHelos + pendingHelos >= maxHelos))
            {
                return true;
            }
            if (directedOnly)
            {
                return false;
            }
            List<AircraftDefinition> types = Encyclopedia.i.aircraft;
            for (int t = 0; t < types.Count; t++)
            {
                AircraftDefinition def = types[t];
                if (def == null || !IsTransportPlane(def))
                {
                    continue;
                }
                if (!hq.AircraftSupply.TryGetValue(def, out FactionHQ.RuntimeSupply supply) || !SortieGates.HasStock(supply.Count, reserve))
                {
                    continue;
                }
                if (DirectorConfig.RespectRestrictions.Value && hq.restrictedAircraft.Contains(def.jsonKey))
                {
                    continue;
                }
                AircraftParameters ap = def.aircraftParameters;
                Aircraft prefab = def.unitPrefab != null ? def.unitPrefab.GetComponent<Aircraft>() : null;
                WeaponManager wm = prefab != null ? prefab.weaponManager : null;
                if (ap == null || wm == null)
                {
                    continue;
                }
                if (!PickTransportPlaneStandardLoadout(hq, ap, wm, out Loadout loadout, out float fuel, out string loadoutName))
                {
                    continue;
                }
                if (DroneCarriers.On && HasMountedUnit(loadout))
                {
                    if (TrySpawnDroneCarrier(hq, def, loadout, loadoutName, fuel, sorted, supply.Count, reserve, reportedActive, reportedLimit))
                    {
                        return true;
                    }
                    continue;
                }
                int livery = ap.GetRandomLiveryForFaction(hq.faction);
                for (int a = 0; a < sorted.Count; a++)
                {
                    Airbase ab = sorted[a].airbase;
                    if (CanLaunchFrom(ab, def) && CargoAllowedFrom(ab, loadout))
                    {
                        Airbase.TrySpawnResult res;
                        using (Perf.Stage(PerfStage.DirectorGameSpawn))
                        {
                            res = ab.TrySpawnAircraft(null, def, new LiveryKey(livery), loadout, null, fuel);
                        }
                        if (res.Allowed)
                        {
                            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirSortie);
                            e.Faction = FactionName(hq);
                            e.A = "vanilla_plane";
                            e.B = def.unitName + " / " + loadoutName + " @ " + AirbaseName(ab);
                            e.F0 = supply.Count;
                            e.F1 = reserve;
                            e.F2 = reportedActive;
                            e.F3 = reportedLimit;
                            TraceLog.Emit(ref e, null);
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        private static readonly List<Airbase> CarrierBases = new List<Airbase>(8);
        private static readonly List<XZ> CarrierBasePos = new List<XZ>(8);
        private static readonly List<XZ> DroneBasePos = new List<XZ>(8);
        private static readonly List<AircraftDefinition> DroneTypes = new List<AircraftDefinition>(2);

        /// <summary>A Mercator that brings drones to a strike far from every own airbase that launches them (tracker #103).</summary>
        private static bool TrySpawnDroneCarrier(FactionHQ hq, AircraftDefinition def, Loadout loadout, string loadoutName, float fuel,
            List<(Airbase airbase, float distance)> sorted, int stock, int reserve, int active, float limit)
        {
            double now = Time.timeSinceLevelLoad;
            if (!DroneCarriers.MayPlan(hq, now))
            {
                return false;
            }
            ReadDroneTypes(loadout);
            for (int i = 0; i < DroneTypes.Count; i++)
            {
                if (DirectorConfig.RespectRestrictions.Value && hq.restrictedAircraft.Contains(DroneTypes[i].jsonKey))
                {
                    DroneCarriers.TraceSkip(hq, "drone_restricted", 0, double.NaN, now);
                    return false;
                }
            }
            // The drones need no free combat slot (this is reached when there is none), but they count against the limit of aircraft in the world.
            FreeSlotsFloat(hq, out _, out _, out int physical, out _, out int pending, out int maxPhysical);
            if (physical + pending + DroneCarrier.Drones > maxPhysical)
            {
                DroneCarriers.TraceSkip(hq, "aircraft_limit", 0, double.NaN, now);
                return false;
            }
            CarrierBases.Clear();
            CarrierBasePos.Clear();
            DroneBasePos.Clear();
            for (int a = 0; a < sorted.Count; a++)
            {
                Airbase ab = sorted[a].airbase;
                if (ab == null || ab.center == null)
                {
                    continue;
                }
                GlobalPosition p = ab.center.GlobalPosition();
                var pos = new XZ(p.x, p.z);
                if (CanLaunchFrom(ab, def) && CargoAllowedFrom(ab, loadout))
                {
                    CarrierBases.Add(ab);
                    CarrierBasePos.Add(pos);
                }
                if (HasDroneHangar(ab))
                {
                    DroneBasePos.Add(pos);
                }
            }
            if (!DroneCarriers.TryPlan(hq, CarrierBasePos, DroneBasePos, now, out DroneCarriers.Task task, out int from))
            {
                return false;
            }
            Airbase.TrySpawnResult res;
            DroneCarriers.Add(task);
            using (Perf.Stage(PerfStage.DirectorGameSpawn))
            {
                res = CarrierBases[from].TrySpawnAircraft(null, def, new LiveryKey(def.aircraftParameters.GetRandomLiveryForFaction(hq.faction)), loadout, null, fuel);
            }
            if (!res.Allowed)
            {
                DroneCarriers.Cancel(task);
                return false;
            }
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirSortie);
            e.Faction = FactionName(hq);
            e.A = "drone_carrier";
            e.B = def.unitName + " / " + loadoutName + " @ " + AirbaseName(CarrierBases[from]);
            e.I0 = task.RequestId;
            e.I1 = (int)MissionType.Strike;
            e.F0 = stock;
            e.F1 = reserve;
            e.F2 = active;
            e.F3 = limit;
            TraceLog.Emit(ref e, null);
            DroneCarriers.TraceLaunch(task, DroneBasePos);
            return true;
        }

        private static void ReadDroneTypes(Loadout loadout)
        {
            DroneTypes.Clear();
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                WeaponMount m = loadout.mounts[i].WeaponMount;
                if (m == null || m.info == null || !m.info.mountedUnit || m.prefab == null)
                {
                    continue;
                }
                foreach (MountedUnit u in m.prefab.GetComponentsInChildren<MountedUnit>(true))
                {
                    if (u.definition is AircraftDefinition drone && !DroneTypes.Contains(drone))
                    {
                        DroneTypes.Add(drone);
                    }
                }
            }
        }

        /// <summary>A hangar for one of the drones, also when it is busy right now.</summary>
        private static bool HasDroneHangar(Airbase airbase)
        {
            if (airbase.hangars == null)
            {
                return false;
            }
            for (int h = 0; h < airbase.hangars.Count; h++)
            {
                Hangar hangar = airbase.hangars[h];
                if (hangar == null || hangar.Disabled)
                {
                    continue;
                }
                AircraftDefinition[] types = hangar.GetAvailableAircraft();
                for (int i = 0; i < types.Length; i++)
                {
                    if (DroneTypes.Contains(types[i]))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool PickTransportPlaneStandardLoadout(FactionHQ hq, AircraftParameters ap, WeaponManager wm,
            out Loadout loadout, out float fuel, out string name)
        {
            loadout = null;
            fuel = 0.8f;
            name = null;
            if (ap.StandardLoadouts == null || ap.StandardLoadouts.Length == 0)
            {
                return false;
            }
            StandardLoadout droneChoice = null;
            int droneCount = 0;
            StandardLoadout cleanCargoChoice = null;
            int cleanCargoCount = 0;
            StandardLoadout fallbackCargoChoice = null;
            int fallbackCargoCount = 0;
            for (int i = 0; i < ap.StandardLoadouts.Length; i++)
            {
                StandardLoadout sl = ap.StandardLoadouts[i];
                if (sl == null || sl.disabled || sl.loadout == null || !sl.AllowedByHQ(wm, hq))
                {
                    continue;
                }
                if (!MissionsAvailableForTransportLoadout(hq, sl.loadout))
                {
                    continue;
                }
                if (HasMountedUnit(sl.loadout))
                {
                    droneCount++;
                    if (Rng.Main.NextDouble() * droneCount < 1.0)
                    {
                        droneChoice = sl;
                    }
                }
                else if (HasCargoOrTroops(sl.loadout))
                {
                    if (!AI.Logistics.LogisticsCatalog.HasDisallowedCargoAux(sl.loadout))
                    {
                        cleanCargoCount++;
                        if (Rng.Main.NextDouble() * cleanCargoCount < 1.0)
                        {
                            cleanCargoChoice = sl;
                        }
                    }
                    else
                    {
                        fallbackCargoCount++;
                        if (Rng.Main.NextDouble() * fallbackCargoCount < 1.0)
                        {
                            fallbackCargoChoice = sl;
                        }
                    }
                }
            }
            // Prefer drone-carrier loadouts when available; for cargo loadouts, never carry radomes, lasers, or power modules.
            StandardLoadout picked = droneChoice ?? cleanCargoChoice ?? fallbackCargoChoice;
            if (picked == null)
            {
                return false;
            }
            fuel = picked.FuelRatio;
            name = picked.Name;
            if (droneChoice == null && cleanCargoChoice == null && fallbackCargoChoice != null)
            {
                loadout = StripDisallowedCargoAux(picked.loadout);
            }
            else
            {
                loadout = picked.loadout;
            }
            return loadout != null;
        }

        private static Loadout StripDisallowedCargoAux(Loadout source)
        {
            if (source == null || source.mounts == null)
            {
                return source;
            }
            var stripped = new Loadout();
            for (int i = 0; i < source.mounts.Count; i++)
            {
                Loadout.Mount mount = source.mounts[i];
                if (AI.Logistics.LogisticsCatalog.IsDisallowedCargoAuxMount(mount.WeaponMount))
                {
                    stripped.mounts.Add(Loadout.Mount.FromWeaponMountSafe(null));
                    continue;
                }
                stripped.mounts.Add(mount);
            }
            return stripped;
        }

        internal static bool HasMountedUnit(Loadout loadout)
        {
            if (loadout == null || loadout.mounts == null)
            {
                return false;
            }
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                WeaponMount m = loadout.mounts[i].WeaponMount;
                if (m != null && m.info != null && m.info.mountedUnit)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Repair vehicles without a logistics task: only while the logistics director does not plan the repairs (LR17).</summary>
        private static bool FallbackRepair => Pure.Logistics.LogisticsPlanner.FallbackMayCarryRepair(
            LogisticsConfig.On, LogisticsConfig.AirbaseRepair.Value, LogisticsConfig.AirTransport.Value);

        /// <summary>
        /// Matches vanilla <c>FactionHQ.MissionsAvailableForLoadout</c>: skips Repairer/Rearmer cargo when no mission needs them, and
        /// repair vehicles also while the logistics director sends them (<see cref="FallbackRepair"/>).
        /// </summary>
        private static bool MissionsAvailableForTransportLoadout(FactionHQ hq, Loadout loadout)
        {
            if (loadout == null || loadout.mounts == null)
            {
                return false;
            }
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                Loadout.Mount mount = loadout.mounts[i];
                if (mount.MountType != MountType.Cargo || mount.CargoLoad == null)
                {
                    continue;
                }
                if (!mount.CargoLoad.TryGetLastCarriedUnit(out UnitDefinition carried) || carried == null || carried.unitPrefab == null)
                {
                    continue;
                }
                if (carried.unitPrefab.TryGetComponent(out Repairer _)
                    && (!FallbackRepair || !hq.TryGetAirbaseNeedingRepair(default, out _)))
                {
                    return false;
                }
                if (carried.unitPrefab.TryGetComponent(out Rearmer rearm)
                    && (hq.RearmMissionController == null || !hq.RearmMissionController.TryGetUnitNeedingRearm(rearm.Naval, !rearm.Naval, out _)))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Naval supplies are not loaded on ships, as in vanilla <c>WeaponChecker.MountAllowedAirbase</c> (NS2, tracker #93).</summary>
        private static bool CargoAllowedFrom(Airbase airbase, Loadout loadout)
        {
            if (!airbase.AttachedAirbase || loadout == null || loadout.mounts == null)
            {
                return true;
            }
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                Loadout.Mount mount = loadout.mounts[i];
                if (mount.MountType == MountType.Cargo && mount.CargoLoad != null && mount.CargoLoad.TryGetLastCarriedUnit(out UnitDefinition carried)
                    && carried != null && carried.unitPrefab != null && carried.unitPrefab.TryGetComponent(out Rearmer rearm) && rearm.Naval)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Only repair vehicles and supplies: cargo that vanilla takes to own units and airbases.</summary>
        private static bool IsSupplyLoadout(Loadout loadout)
        {
            if (HasTroops(loadout))
            {
                return false;
            }
            bool any = false;
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                Loadout.Mount mount = loadout.mounts[i];
                if (mount.MountType != MountType.Cargo || mount.CargoLoad == null)
                {
                    continue;
                }
                if (!mount.CargoLoad.TryGetLastCarriedUnit(out UnitDefinition carried) || carried == null || carried.unitPrefab == null
                    || !(carried.unitPrefab.TryGetComponent(out Repairer _) || carried.unitPrefab.TryGetComponent(out Rearmer _)))
                {
                    return false;
                }
                any = true;
            }
            return any;
        }

        private static bool HasCargoOrTroops(Loadout loadout)
        {
            if (loadout == null || loadout.mounts == null)
            {
                return false;
            }
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                Loadout.Mount mount = loadout.mounts[i];
                if (mount.MountType == MountType.Cargo)
                {
                    return true;
                }
                WeaponMount m = mount.WeaponMount;
                if (m != null && (m.Cargo || m.Troops || m.slingloadHook
                    || (m.info != null && (m.info.cargo || m.info.troops || m.info.sling || m.info.mountedUnit))))
                {
                    return true;
                }
            }
            return false;
        }
    }
}

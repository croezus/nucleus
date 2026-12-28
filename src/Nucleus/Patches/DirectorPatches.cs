using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.AI.Director;
using Nucleus.AI.Vanilla;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Nucleus.Patches
{
    // Stage 5 (0.20.0) SortieFactory + DirectorSteer + IdleLanding. Signatures: IL 0.34.6.

    /// <summary>
    /// Filters <c>CombatAI.ChooseHQTarget</c> inline for registered AI director combatants against <c>RiskMap</c>,
    /// <c>SamCover</c>, <c>ShouldRtb</c>, and <c>BotState.Assignment</c> so disallowed #1 candidates do not starve valid
    /// secondary or assigned targets.
    /// </summary>
    [HarmonyPatch(typeof(CombatAI), nameof(CombatAI.ChooseHQTarget))]
    internal static class TargetGatePatch
    {
        private static bool Prefix(Unit searcher, float bravery, List<WeaponStation> stationList,
            ref CombatAI.TargetSearchResults __result)
        {
            if (!(searcher is Aircraft aircraft))
            {
                return true;
            }
            try
            {
                return !TargetGate.TryChoose(aircraft, bravery, stationList, out __result);
            }
            catch (Exception e)
            {
                PatchGuard.Report("CombatAI.ChooseHQTarget.TargetGate.Prefix", e, aircraft);
                return true;
            }
        }
    }

    /// <summary>Directed AI sorties: the faction's open package slots choose type, loadout and airbase (vanilla gates kept), over the next frames.</summary>
    [HarmonyPatch(typeof(FactionHQ), "DeployAIAircraft")]
    internal static class DeployAIAircraftPatch
    {
        private static bool Prefix(FactionHQ __instance)
        {
            try
            {
                return !SortieFactory.TryDeploy(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("FactionHQ.DeployAIAircraft.Prefix", e);
                return true;
            }
        }
    }

    /// <summary>An AI launch skips a hangar whose taxiway the type cannot pass (TX1); the airbase then tries its next hangar.</summary>
    [HarmonyPatch(typeof(Hangar), nameof(Hangar.TrySpawnAircraft))]
    internal static class BlockedHangarPatch
    {
        private static bool Prefix(Hangar __instance, Player player, AircraftDefinition definition, ref Airbase.TrySpawnResult __result)
        {
            try
            {
                if (player == null && AI.Airfield.HangarBlocks.Blocked(__instance, definition))
                {
                    __result = default;
                    return false;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("Hangar.TrySpawnAircraft.Prefix", e);
            }
            return true;
        }
    }

    /// <summary>Binds a directed sortie's aircraft to its slot (the hangar may queue the spawn: carrier doors).</summary>
    [HarmonyPatch(typeof(Spawner), nameof(Spawner.SpawnAircraft))]
    internal static class SpawnAircraftSortiePatch
    {
        private static void Postfix(Aircraft __result, Player player, Loadout loadout, Hangar spawningHangar)
        {
            if (__result == null)
            {
                return;
            }
            try
            {
                if (player != null)
                {
                    PlayerSorties.OnSpawned(__result, loadout);
                    return;
                }
                if (spawningHangar == null)
                {
                    DroneCarriers.OnAirSpawn(__result, loadout);
                    return;
                }
                using var perf = Perf.Stage(PerfStage.PatchesBotSpawn);
                AI.Airfield.HangarBlocks.OnSpawned(__result, spawningHangar);
                SortieFactory.OnSpawned(__result, loadout);
                DroneCarriers.OnSpawned(__result, loadout);
                AI.Logistics.LogisticsDirector.OnAircraftSpawned(__result);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Spawner.SpawnAircraft.Postfix", e, __result);
            }
        }
    }

    /// <summary>
    /// Steers assigned bots to their director anchor (rendezvous, CAP, escort) via RiskRoutes, sends idle directed sorties
    /// home to land (<see cref="IdleLanding"/>), and keeps unassigned idle bots outside known SAM cover (<c>SafeHold</c>).
    /// </summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), "NoTarget")]
    internal static class DirectorNoTargetPatch
    {
        private const float TimerHold = 5f;

        private static void Prefix(bool enterMode, bool checkMode, Aircraft ___aircraft, Airbase ___nearestAirbase, ref float ___timeWithoutTarget)
        {
            if (enterMode || !checkMode)
            {
                return;
            }
            try
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot == null)
                {
                    return;
                }
                if (bot.Brain.ShouldRtb)
                {
                    // 0.20.3 / 0.22.4: Bingo fuel or battle damage takes priority over DirectorSteer so vanilla initiates landing immediately.
                    ___timeWithoutTarget = Mathf.Max(___timeWithoutTarget, 15f);
                    return;
                }
                if (DirectorSteer.Active(bot))
                {
                    if (___timeWithoutTarget > TimerHold)
                    {
                        ___timeWithoutTarget = TimerHold;
                    }
                    return;
                }
                if (IdleLanding.Due(bot, Time.timeSinceLevelLoad))
                {
                    ___timeWithoutTarget = Mathf.Max(___timeWithoutTarget, 15f);
                    IdleLanding.Trace(bot, Time.timeSinceLevelLoad, ___nearestAirbase);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("NoTarget.Director.Prefix", e, ___aircraft);
            }
        }

        private static void Postfix(AIPilotCombatModes __instance, bool enterMode, bool checkMode, Aircraft ___aircraft, Pilot ___pilot,
            ref GlobalPosition ___destination)
        {
            if (enterMode || !checkMode)
            {
                return;
            }
            try
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot == null)
                {
                    return;
                }
                bool inCombat = ___pilot != null && ReferenceEquals(___pilot.currentState, __instance);
                bool noTarget = CombatModesAccess.GetAttackMode(__instance) == CombatModesAccess.NoTargetMode;
                if (!inCombat || !noTarget)
                {
                    return;
                }
                if (bot.Brain.ShouldRtb)
                {
                    // M6: damaged/bingo AWACS still route around threats on the way home instead of flying straight into a SAM/fighter belt.
                    if (AI.Tactics.PilotProfile.Loadout(bot).IsAwacs && AI.Risk.RiskRoutes.Follow(bot, ___aircraft, ___destination, Pure.Risk.CheckpointKind.Home, 6000f, "awacs_rtb", out GlobalPosition rtbWp))
                    {
                        ___destination = rtbWp;
                    }
                    return; // let vanilla RTB / land without DirectorSteer pulling back to CAP/rendezvous
                }
                if (DirectorSteer.Active(bot))
                {
                    DirectorSteer.Steer(bot, ref ___destination);
                    return;
                }
                if (AI.Risk.RiskRoutes.SafeAnchor(bot, ___aircraft, ___destination, "notarget", out GlobalPosition safe))
                {
                    ___destination = safe;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("NoTarget.Director.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>
    /// 0.21.0: Director steering and IdleLanding for pure combat helicopters (<c>AIHeloCombatState.NoTarget</c>).
    /// Transport/evac helicopters (<c>IsTransportHelo</c>) are untouched so vanilla <c>AIHeloTransportState</c> runs normally.
    /// </summary>
    [HarmonyPatch(typeof(AIHeloCombatState), "NoTarget")]
    internal static class HeloDirectorNoTargetPatch
    {
        private static void Postfix(Aircraft ___aircraft, Pilot ___pilot, Airbase ___nearestAirbase,
            ref float ___timeWithoutTarget, ref GlobalPosition ___destination)
        {
            try
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot == null || !bot.IsCombatHelo || !bot.IsDirectorCombatant)
                {
                    return;
                }
                bot.GunshipInverted = false;
                AI.Brain.DamageCheck.Tick(bot, Time.timeSinceLevelLoad);
                if (bot.Brain.ShouldRtb)
                {
                    if (___nearestAirbase != null && ___nearestAirbase.center != null)
                    {
                        ___destination = ___nearestAirbase.center.position.ToGlobalPosition();
                        ___timeWithoutTarget = Mathf.Max(___timeWithoutTarget, 16f);
                        if (___pilot != null && FastMath.InRange(___destination, ___aircraft.GlobalPosition(), 3000f))
                        {
                            ___pilot.SwitchState(___pilot.AIHeloLandingState);
                        }
                    }
                    return;
                }
                if (DirectorSteer.Active(bot))
                {
                    if (___timeWithoutTarget > 5f)
                    {
                        ___timeWithoutTarget = 5f;
                    }
                    DirectorSteer.Steer(bot, ref ___destination);
                    return;
                }
                if (IdleLanding.Due(bot, Time.timeSinceLevelLoad))
                {
                    if (___nearestAirbase != null && ___nearestAirbase.center != null)
                    {
                        ___destination = ___nearestAirbase.center.position.ToGlobalPosition();
                        ___timeWithoutTarget = Mathf.Max(___timeWithoutTarget, 16f);
                        IdleLanding.Trace(bot, Time.timeSinceLevelLoad, ___nearestAirbase);
                        if (___pilot != null && FastMath.InRange(___destination, ___aircraft.GlobalPosition(), 3000f))
                        {
                            ___pilot.SwitchState(___pilot.AIHeloLandingState);
                        }
                    }
                    return;
                }
                if (AI.Risk.RiskRoutes.SafeAnchor(bot, ___aircraft, ___destination, "helo_notarget", out GlobalPosition safe))
                {
                    ___destination = safe;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIHeloCombatState.NoTarget.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>0.21.0: Risk-aware A* routing around SAMs for combat helicopters (<c>AIHeloCombatState.FlyToTarget</c>).</summary>
    [HarmonyPatch(typeof(AIHeloCombatState), "FlyToTarget")]
    internal static class HeloRiskFlyToTargetPatch
    {
        private static void Postfix(Aircraft ___aircraft, Unit ___currentTarget, WeaponInfo ___currentWeaponInfo, ref GlobalPosition ___destination)
        {
            if (!RiskConfig.RoutingOn || ___currentTarget == null || ___currentTarget is Aircraft)
            {
                return;
            }
            try
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot == null || !bot.IsCombatHelo || !bot.IsDirectorCombatant)
                {
                    return;
                }
                bot.GunshipInverted = false;
                float range = ___currentWeaponInfo != null ? ___currentWeaponInfo.targetRequirements.maxRange : 4000f;
                if (AI.Risk.RiskRoutes.Steer(bot, ___aircraft, ___destination, Mathf.Max(2000f, range), "helo_fly", out GlobalPosition wp))
                {
                    ___destination = wp;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIHeloCombatState.FlyToTarget.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>0.22.9: Friendly-territory racetrack loiter for VL-49 Tarantula 76 mm gunship (<c>AIHeloCombatState.GunshipMode</c>).</summary>
    [HarmonyPatch(typeof(AIHeloCombatState), "GunshipMode")]
    internal static class HeloGunshipModePatch
    {
        private static bool Prefix(Aircraft ___aircraft, Unit ___currentTarget, GlobalPosition ___targetKnownPosition,
            WeaponInfo ___currentWeaponInfo, Airbase ___nearestAirbase, ref GlobalPosition ___destination, ref float ___desiredHeight)
        {
            try
            {
                return !TarantulaGunship.UpdateGunshipMode(___aircraft, ___currentTarget, ___targetKnownPosition,
                    ___currentWeaponInfo, ___nearestAirbase, ref ___destination, ref ___desiredHeight);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIHeloCombatState.GunshipMode.Prefix", e, ___aircraft);
                return true;
            }
        }
    }

    /// <summary>
    /// 0.22.9 / 0.35: Clears inverted gunship flag whenever a tiltwing enters missile evasion, and proactively cues
    /// flak-equipped combat helicopter chin turrets (e.g. SAH-46 Chicane proximity-fuze chaingun) onto incoming missiles.
    /// </summary>
    [HarmonyPatch(typeof(AIHeloCombatState), "EvadeMissiles")]
    internal static class HeloEvadeInvertedResetPatch
    {
        private static void Prefix(Aircraft ___aircraft)
        {
            BotState bot = BotRegistry.Get(___aircraft);
            if (bot != null && bot.GunshipInverted)
            {
                bot.GunshipInverted = false;
                ___aircraft.SetFlightAssist(true);
            }
        }

        private static void Postfix(Aircraft ___aircraft, Missile ___reactingToMissiles)
        {
            if (___aircraft == null || ___aircraft.disabled || ___aircraft.weaponStations == null)
            {
                return;
            }
            try
            {
                CueFlakTurret(___aircraft, ___reactingToMissiles);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIHeloCombatState.EvadeMissiles.Postfix", e, ___aircraft);
            }
        }

        private static void CueFlakTurret(Aircraft aircraft, Missile reacting)
        {
            // Find any turret-mounted proximity-fuze / flak gun station with ammo (e.g. SAH-46 Chicane flak chaingun).
            WeaponStation flakStation = null;
            Turret turret = null;
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws == null || ws.Ammo <= 0 || ws.WeaponInfo == null || !ws.WeaponInfo.gun || !ws.HasTurret())
                {
                    continue;
                }
                if (CapabilityReader.Facts(ws.WeaponInfo, ws.Ammo).Flak)
                {
                    Turret t = ws.GetTurret();
                    if (t != null && t.isActiveAndEnabled)
                    {
                        flakStation = ws;
                        turret = t;
                        break;
                    }
                }
            }
            if (flakStation == null || turret == null)
            {
                return;
            }

            float minR = Math.Max(30f, flakStation.WeaponInfo.targetRequirements.minRange);
            float maxR = flakStation.WeaponInfo.targetRequirements.maxRange > 0f
                ? flakStation.WeaponInfo.targetRequirements.maxRange
                : 3500f;
            Vector3 selfPos = aircraft.transform.position;
            Missile best = null;
            float bestDist = float.MaxValue;

            if (reacting != null && !reacting.disabled)
            {
                float d = Vector3.Distance(selfPos, reacting.transform.position);
                if (d >= minR && d <= maxR && !Physics.Linecast(selfPos, reacting.transform.position, PhysicsLayers.StaticsMask))
                {
                    best = reacting;
                    bestDist = d;
                }
            }

            MissileWarning mw = aircraft.GetMissileWarningSystem();
            if (mw != null && mw.knownMissiles != null)
            {
                PersistentID me = aircraft.persistentID;
                for (int i = 0; i < mw.knownMissiles.Count; i++)
                {
                    Missile m = mw.knownMissiles[i];
                    if (m == null || m.disabled || m.targetID != me || ReferenceEquals(m, best))
                    {
                        continue;
                    }
                    float d = Vector3.Distance(selfPos, m.transform.position);
                    if (d >= minR && d <= maxR && d < bestDist
                        && !Physics.Linecast(selfPos, m.transform.position, PhysicsLayers.StaticsMask))
                    {
                        best = m;
                        bestDist = d;
                    }
                }
            }

            if (best != null)
            {
                turret.SetTargetFromController(best);
            }
        }
    }

    /// <summary>0.22.9: Banked forward-flight turns and inverted 76 mm return-leg autopilot pass for VL-49 Tarantula.</summary>
    [HarmonyPatch(typeof(AutopilotTiltwing), nameof(AutopilotTiltwing.AutoAim))]
    internal static class TiltwingInvertedAutopilotPatch
    {
        private static bool Prefix(AutopilotTiltwing __instance, Aircraft ___aircraft, GlobalPosition toDestination, float altitudeHold, bool followTerrain)
        {
            try
            {
                return !TarantulaGunship.TryFlyTiltwing(__instance, ___aircraft, toDestination, altitudeHold, followTerrain);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AutopilotTiltwing.AutoAim.Prefix", e, ___aircraft);
                return true;
            }
        }
    }

    /// <summary>
    /// Optional pre-mission UI slider unlock: raises the Customize Mission / Mission Editor
    /// <c>AI aircraft base limit</c> slider ceiling from vanilla 16 to <c>DirectorConfig.MaxUiAiLimit</c>.
    /// </summary>
    [HarmonyPatch(typeof(NuclearOption.MissionEditorScripts.FactionSettingsTab), nameof(NuclearOption.MissionEditorScripts.FactionSettingsTab.SetMission))]
    internal static class FactionAiLimitSliderPatch
    {
        private static void Prefix(UnityEngine.UI.Slider ___AIAircraftLimitSlider)
        {
            if (Application.isBatchMode || ___AIAircraftLimitSlider == null || DirectorConfig.MaxUiAiLimit == null)
            {
                return;
            }
            try
            {
                int targetMax = Math.Max(16, DirectorConfig.MaxUiAiLimit.Value);
                if (___AIAircraftLimitSlider.maxValue < targetMax || (targetMax == 16 && ___AIAircraftLimitSlider.maxValue > 16f))
                {
                    ___AIAircraftLimitSlider.maxValue = targetMax;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("FactionSettingsTab.SetMission.Prefix", e);
            }
        }
    }
}

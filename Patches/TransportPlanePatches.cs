using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Nucleus.AI.Brain;
using Nucleus.AI.Director;
using Nucleus.AI.Logistics;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Logistics;
using UnityEngine;

namespace Nucleus.Patches
{
    /// <summary>
    /// 0.35 adaptation for fixed-wing cargo/drone transport planes (<see cref="AIPilotTransportState"/>, e.g. C-75 Mercator):
    /// <list type="bullet">
    /// <item>Fixes vanilla IR flare bug: <c>missileReactTime</c> was never incremented in <c>AIPilotTransportState</c>, so IR flares never fired.</item>
    /// <item>Steers Nucleus <see cref="LogisticsDirector"/> C-75 sorties to their assigned airbase/AD/radar drop zone with 200 m AGL parachute airdrop and <see cref="RiskRoutes"/> SAM avoidance.</item>
    /// <item>Routes vanilla <c>AirdropCargo</c> and <c>AirdropDrones</c> sorties around known SAMs via <see cref="RiskRoutes"/> and fixes the discarded <c>GetNearestAirbase</c> return value on drone-drop egress.</item>
    /// <item>Plugs the vanilla <c>onMissileWarning</c> event subscription leak in <c>LeaveState</c> (re-subscribing cleanly in <c>EnterState</c>).</item>
    /// </list>
    /// </summary>
    [HarmonyPatch(typeof(AIPilotTransportState), nameof(AIPilotTransportState.FixedUpdateState))]
    internal static class TransportPlaneFixedUpdatePatch
    {
        private static void Prefix(Aircraft ___aircraft, Pilot ___pilot, bool ___reactingToIncomingMissile, List<Missile> ___missileAlerts, ref float ___missileReactTime)
        {
            try
            {
                if (___reactingToIncomingMissile || (___missileAlerts != null && ___missileAlerts.Count > 0))
                {
                    // Vanilla AIPilotTransportState initializes missileReactTime < 0 in HeloTransport_OnMissileAlert
                    // and checks (missileReactTime > 0 && missileReactTime < 2) for IR flares, but never increments it.
                    if (___missileReactTime < 10f)
                    {
                        ___missileReactTime += Time.fixedDeltaTime;
                    }
                }
                if (___aircraft != null && !___aircraft.disabled)
                {
                    LogisticsDirector.HeloTask task = LogisticsConfig.On ? LogisticsDirector.TaskOf(___aircraft) : null;
                    if (task != null && ___pilot != null)
                    {
                        CargoRun.StepEmergency(BotRegistry.Get(___aircraft), ___aircraft, ___pilot, task, Time.timeSinceLevelLoad); // CD9
                    }
                    if (task != null && task.RunActive && ___pilot != null)
                    {
                        CargoRun.Step(___aircraft, ___pilot, task, Time.timeSinceLevelLoad);
                    }
                    BotState bot = BotRegistry.Get(___aircraft);
                    if (bot != null)
                    {
                        float now = Time.timeSinceLevelLoad;
                        AI.Sensors.PreWarning.ScanDatalinkForBot(bot, now);
                        TransportDefence.TickCountermeasures(bot, ___aircraft, now);
                        AuxSystems.TickLaserOnly(bot, ___aircraft, now);
                    }
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotTransportState.FixedUpdateState.Prefix", e);
            }
        }
    }

    /// <summary>
    /// Guides Nucleus-directed C-75 Mercator logistics tasks and adds <see cref="RiskRoutes"/> SAM avoidance +
    /// egress <c>nearestAirbase</c> refresh for vanilla <c>AIPilotTransportState</c> sorties.
    /// </summary>
    [HarmonyPatch(typeof(AIPilotTransportState), "ChooseTransportMode")]
    internal static class TransportPlaneChooseModePatch
    {
        private const float AirdropAlt = AirdropRun.DropAltMeters;
        private const float DropSpeedFactor = 1.45f;
        private const float RiskTerminalRange = 2600f;
        private const double MaxDropWaitSeconds = 30.0;

        private static bool Prefix(AIPilotTransportState __instance, Aircraft ___aircraft, Pilot ___pilot,
            AircraftParameters ___aircraftParameters, ControlInputs ___controlInputs, ControlsFilter ___controlsFilter,
            ref GlobalPosition ___destination, ref GlobalPosition ___transportPosition, ref float ___targetAlt,
            ref bool ___airdropInProgress, ref Vector3 ___airdropVector, ref string ___stateDisplayName,
            ref WeaponStation ___cargoWeaponStation)
        {
            if (___aircraft == null || ___pilot == null || ___aircraft.disabled)
            {
                return true;
            }
            try
            {
                DroneCarriers.Task drones = DroneCarriers.TaskOf(___aircraft);
                if (drones != null)
                {
                    FlyDroneCarrier(___aircraft, ___pilot, ___controlInputs, drones, ref ___destination, ref ___transportPosition,
                        ref ___targetAlt, ref ___airdropInProgress, ref ___stateDisplayName, ref ___cargoWeaponStation);
                    return false;
                }
                if (!LogisticsConfig.On)
                {
                    return true;
                }
                LogisticsDirector.HeloTask task = LogisticsDirector.TaskOf(___aircraft);
                if (task == null && LogisticsDirector.IsHomeBound(___aircraft))
                {
                    ___pilot.SwitchState(___pilot.AILandingState); // never drops vehicles that have no parachute
                    return false;
                }
                if (task == null || task.Delivered)
                {
                    return true;
                }

                task.LevelRun = false; // set again below while it is on its run
                double now = Time.timeSinceLevelLoad;
                int remainingCargo = 0;
                WeaponStation activeStation = null;
                if (___aircraft.weaponStations != null)
                {
                    for (int i = 0; i < ___aircraft.weaponStations.Count; i++)
                    {
                        WeaponStation ws = ___aircraft.weaponStations[i];
                        if (ws == null || ws.WeaponInfo == null || !ws.WeaponInfo.cargo || ws.Ammo <= 0)
                        {
                            continue;
                        }
                        remainingCargo += ws.Ammo;
                        if (activeStation == null)
                        {
                            activeStation = ws;
                        }
                    }
                }

                if (CargoRun.EndEmergency(___aircraft, ___pilot, task, remainingCargo, now))
                {
                    return false;
                }
                bool timedOut = task.FirstDropAt > 0.0 && now - task.FirstDropAt >= MaxDropWaitSeconds;
                if (timedOut && remainingCargo > 0 && task.RunActive && !task.OverWater && task.MissedPasses < LogisticsPlanner.MaxAirdropPasses - 1)
                {
                    // Before, the rest of the load went home and the delivery counted as complete (tracker #82).
                    CargoRun.NoteMiss(___aircraft, task);
                    CargoRun.EndMissedRun(task);
                    LogisticsDirector.TraceMissedPass(___aircraft, task, FastMath.Distance(CargoRun.AimPoint(task), ___aircraft.GlobalPosition()));
                    task.GoingAround = true;
                    task.GoAroundDir = task.RunDir;
                    timedOut = false;
                }
                if (remainingCargo == 0 || timedOut)
                {
                    LogisticsDirector.OnHeloCargoDeployed(___aircraft, task, Math.Max(1, task.DroppedCount));
                    ___pilot.SwitchState(___pilot.AILandingState);
                    return false;
                }

                // The airbase was captured on the way: take the cargo to another need, or home.
                if (LogisticsDirector.IsTargetBaseLost(task))
                {
                    ___airdropInProgress = task.RunActive = false;
                    if (!LogisticsDirector.TryRetask(___aircraft, task, "base_lost"))
                    {
                        LogisticsDirector.AbortAirTask(___aircraft, task, "base_lost");
                        ___stateDisplayName = "Logistics Aborted (Base Lost)";
                        ___pilot.SwitchState(___pilot.AILandingState);
                        return false;
                    }
                }

                ___cargoWeaponStation = activeStation;
                if (___aircraft.weaponManager != null)
                {
                    ___aircraft.weaponManager.currentWeaponStation = activeStation;
                }
                if (___pilot.flightInfo != null)
                {
                    ___pilot.flightInfo.EnemyContact = true;
                }

                if (task.Land)
                {
                    return SteerToLanding(___aircraft, ___pilot, ___aircraftParameters, ___controlInputs, ___controlsFilter, task,
                        ref ___destination, ref ___transportPosition, ref ___targetAlt, ref ___stateDisplayName);
                }

                if (!LogisticsDirector.TryResolveAirdropTarget(___aircraft, task, out GlobalPosition dropTarget, out bool overWater))
                {
                    LogisticsDirector.OnHeloCargoDeployed(___aircraft, task, Math.Max(0, task.DroppedCount));
                    ___stateDisplayName = "Logistics Aborted (Target Lost)";
                    ___pilot.SwitchState(___pilot.AILandingState);
                    return false;
                }

                float dropSpeed = ___aircraftParameters != null ? ___aircraftParameters.takeoffSpeed * DropSpeedFactor : ___aircraft.speed;
                if (task.GoingAround && !LogisticsPlanner.KeepsGoingAround(FastMath.Distance(dropTarget, ___aircraft.GlobalPosition())))
                {
                    task.GoingAround = false;
                }
                if (!task.GoingAround && !CargoRun.PlanDrop(___aircraft, task, dropSpeed))
                {
                    // No ground near the target that vehicles could leave (tracker #128).
                    LogisticsDirector.CloseDropGround(task);
                    if (task.DroppedCount == 0 && LogisticsDirector.TryRetask(___aircraft, task, "no_drop_ground"))
                    {
                        return false; // the next check, 1 s later, flies to the new need
                    }
                    EndDelivery(___aircraft, ___pilot, task, "no_drop_ground", ref ___stateDisplayName);
                    return false;
                }
                dropTarget = CargoRun.AimPoint(task);

                ___transportPosition = dropTarget;
                ___targetAlt = AirdropAlt;
                ___stateDisplayName = task.DisplayName + " (Airdrop)";

                Vector3 toTarget = dropTarget - ___aircraft.GlobalPosition();
                toTarget.y = 0f;
                float horizDist = toTarget.magnitude;

                // Slow at the release point: the string gets shorter and there is time to level off (tracker #82). Kept once begun, since the
                // braking distance shrinks with the speed.
                float brakeFrom = AirdropRun.BrakeMeters(___aircraft.speed, dropSpeed, CargoRun.AimIndex(___aircraft, out _));
                task.Braking = task.Braking ? horizDist < AirdropRun.MaxBrakeMeters + 1000f : horizDist < brakeFrom;
                HoldSpeed(___aircraft, ___aircraftParameters, ___controlInputs, ___controlsFilter, fast: !task.Braking);

                // A straight line over the drop zone; CargoRun.Step opens the doors and releases on it, every physics step.
                ___airdropInProgress = !task.GoingAround && CargoRun.Begin(___aircraft, task, dropTarget);
                if (___airdropInProgress)
                {
                    ___airdropVector = task.RunDir;
                    ___destination = CargoRun.FlyThrough(___aircraft, task, dropTarget);
                    if (task.RunMissed)
                    {
                        // Release was blocked over the whole zone (too low, off the line or water ahead): fly out and try again.
                        ___airdropInProgress = false;
                        CargoRun.EndMissedRun(task);
                        LogisticsDirector.TraceMissedPass(___aircraft, task, horizDist);
                        if (task.MissedPasses >= LogisticsPlanner.MaxAirdropPasses)
                        {
                            EndDelivery(___aircraft, ___pilot, task, "missed", ref ___stateDisplayName);
                            return false;
                        }
                        task.GoingAround = true;
                        task.GoAroundDir = ___airdropVector;
                        return false;
                    }
                    task.LevelRun = CargoRun.PlanLevel(___aircraft, task, 0f);
                    return false;
                }

                GlobalPosition goal = dropTarget;
                float runIn = AirdropRun.RunInMeters(___aircraft.speed, CargoRun.AimIndex(___aircraft, out _));
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot != null && TransportDefence.TrySteerEvade(bot, ___aircraft, isHelo: false, out GlobalPosition evadeDest, out float evadeAlt))
                {
                    ___destination = evadeDest;
                    ___targetAlt = evadeAlt;
                    ___stateDisplayName = task.DisplayName + " (Evading)";
                    return false;
                }
                if (task.GoingAround)
                {
                    ___destination = ___aircraft.GlobalPosition() + task.GoAroundDir * 5000f;
                    ___stateDisplayName = task.DisplayName + " (Going Around)";
                    return false;
                }
                bool lining = CargoRun.LineUp(___aircraft, task, runIn, out GlobalPosition line, out bool toStart);
                task.LevelRun = !toStart && CargoRun.PlanLevel(___aircraft, task, runIn);
                if (lining)
                {
                    goal = line;
                    if (!toStart)
                    {
                        ___destination = goal;
                        return false;
                    }
                }
                if (bot != null && RiskConfig.RoutingOn
                    && RiskRoutes.Steer(bot, ___aircraft, goal, Math.Max(RiskTerminalRange, runIn + 400f), "transport_plane", out GlobalPosition wp))
                {
                    ___destination = wp;
                }
                else
                {
                    ___destination = goal;
                }
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotTransportState.ChooseTransportMode.Prefix", e, ___aircraft);
                return true;
            }
        }

        /// <summary>Home without a drop, or with what could not be dropped: then the delivery counts for the part that is on the ground.</summary>
        private static void EndDelivery(Aircraft aircraft, Pilot pilot, LogisticsDirector.HeloTask task, string reason, ref string stateDisplayName)
        {
            if (task.DroppedCount > 0)
            {
                LogisticsDirector.OnHeloCargoDeployed(aircraft, task, task.DroppedCount);
            }
            else
            {
                LogisticsDirector.AbortAirTask(aircraft, task, reason);
                stateDisplayName = "Logistics Aborted (No Drop)";
            }
            pilot.SwitchState(pilot.AILandingState);
        }

        /// <summary>A Mercator with drones for a strike: to its launch point, launch, home (<see cref="DroneCarriers"/>, tracker #103).</summary>
        private static void FlyDroneCarrier(Aircraft aircraft, Pilot pilot, ControlInputs inputs, DroneCarriers.Task task, ref GlobalPosition destination,
            ref GlobalPosition transportPosition, ref float targetAlt, ref bool airdropInProgress, ref string stateDisplayName, ref WeaponStation cargoStation)
        {
            BotState bot = BotRegistry.Get(aircraft);
            GlobalPosition evadeDest = default;
            float evadeAlt = 0f;
            bool attacked = bot != null && TransportDefence.TrySteerEvade(bot, aircraft, isHelo: false, out evadeDest, out evadeAlt);
            DroneCarriers.Step step = DroneCarriers.Decide(aircraft, task, attacked, Time.timeSinceLevelLoad, out WeaponStation station);
            airdropInProgress = step == DroneCarriers.Step.Release;
            if (step == DroneCarriers.Step.Home)
            {
                pilot.SwitchState(pilot.AILandingState);
                return;
            }
            cargoStation = station;
            if (inputs != null)
            {
                inputs.throttle = 1f;
            }
            targetAlt = DroneCarriers.FlightAltitude;
            var point = new GlobalPosition((float)task.Point.X, 0f, (float)task.Point.Z);
            transportPosition = point;
            stateDisplayName = "Drone Strike";
            if (step == DroneCarriers.Step.Release)
            {
                stateDisplayName = "Drone Strike (Launching)";
                if (aircraft.weaponManager != null)
                {
                    aircraft.weaponManager.currentWeaponStation = station;
                }
                pilot.Fire();
                Airbase home = aircraft.NetworkHQ != null ? aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position) : null;
                if (home != null && home.center != null)
                {
                    point = home.center.GlobalPosition();
                }
            }
            if (attacked)
            {
                destination = evadeDest;
                targetAlt = Mathf.Max(evadeAlt, step == DroneCarriers.Step.Release ? DroneCarriers.FlightAltitude : 0f);
                return;
            }
            destination = step == DroneCarriers.Step.ToPoint && bot != null && RiskConfig.RoutingOn
                && RiskRoutes.Steer(bot, aircraft, point, RiskTerminalRange, "transport_plane", out GlobalPosition wp) ? wp : point;
        }

        /// <summary>Flies along the safe route to the airbase and hands over to the landing state in its neighbourhood.</summary>
        private static bool SteerToLanding(Aircraft aircraft, Pilot pilot, AircraftParameters parameters, ControlInputs inputs,
            ControlsFilter filter, LogisticsDirector.HeloTask task, ref GlobalPosition destination, ref GlobalPosition transportPosition,
            ref float targetAlt, ref string stateDisplayName)
        {
            GlobalPosition goal;
            float join = RampDelivery.JoinPatternMeters;
            if (task.HasStrip)
            {
                goal = new GlobalPosition((float)task.Strip.X, task.Strip.Y, (float)task.Strip.Z);
                join = StripJoinMeters;
            }
            else if (LogisticsDirector.TryGetLandingBase(task, out Airbase airbase))
            {
                goal = airbase.center.GlobalPosition();
            }
            else
            {
                return false; // the next check finds the airbase lost
            }
            Vector3 to = goal - aircraft.GlobalPosition();
            to.y = 0f;
            if (to.magnitude <= join && task.HasStrip)
            {
                if (!FieldStrips.IsFree(aircraft.NetworkHQ, task.Strip, aircraft)
                    || !AI.Hosting.FieldStolState.Start(BotRegistry.Get(aircraft), pilot, AI.Hosting.FieldStolState.OrderFor(task), task))
                {
                    LogisticsDirector.OnStripFailed(aircraft, task, "blocked");
                    pilot.SwitchState(pilot.AILandingState);
                }
                return false;
            }
            if (to.magnitude <= join)
            {
                pilot.SwitchState(pilot.AILandingState);
                return false;
            }
            transportPosition = goal;
            targetAlt = AirdropAlt;
            stateDisplayName = task.DisplayName + " (To Landing)";
            HoldSpeed(aircraft, parameters, inputs, filter, fast: true);
            BotState bot = BotRegistry.Get(aircraft);
            if (bot != null && TransportDefence.TrySteerEvade(bot, aircraft, isHelo: false, out GlobalPosition evadeDest, out float evadeAlt))
            {
                destination = evadeDest;
                targetAlt = evadeAlt;
                stateDisplayName = task.DisplayName + " (Evading)";
                return false;
            }
            destination = bot != null && RiskConfig.RoutingOn
                && RiskRoutes.Steer(bot, aircraft, goal, join, "transport_plane", out GlobalPosition wp) ? wp : goal;
            return false;
        }

        /// <summary>Room for the turn onto the final of 6 km.</summary>
        private const float StripJoinMeters = 10000f;

        private static void HoldSpeed(Aircraft aircraft, AircraftParameters parameters, ControlInputs inputs, ControlsFilter filter, bool fast)
        {
            if (parameters == null || inputs == null)
            {
                return;
            }
            float targetSpeed = fast ? parameters.maxSpeed : parameters.takeoffSpeed * DropSpeedFactor;
            if (aircraft.speed > targetSpeed + 10f && filter != null && filter.ReverseThrust && !parameters.verticalLanding)
            {
                inputs.throttle = 1f;
                inputs.customAxis1 = 0f;
                return;
            }
            inputs.throttle = Mathf.Clamp01((targetSpeed - aircraft.speed) * 0.05f + 0.5f);
            if (filter != null && filter.ReverseThrust)
            {
                inputs.customAxis1 = 1f;
            }
        }

        private static void Postfix(bool __runOriginal, Aircraft ___aircraft, AIPilotTransportState.TransportMode ___transportMode,
            bool ___airdropInProgress, ref GlobalPosition ___destination, ref Airbase ___nearestAirbase)
        {
            if (!__runOriginal || ___aircraft == null || ___aircraft.disabled)
            {
                return;
            }
            try
            {
                if (LogisticsDirector.TaskOf(___aircraft) != null)
                {
                    return; // already handled by Prefix
                }
                // Fix vanilla AirdropDrones bug: line 255 called GetNearestAirbase() and discarded its return value.
                if (___airdropInProgress && ___transportMode == AIPilotTransportState.TransportMode.AirdropDrones
                    && ___aircraft.NetworkHQ != null)
                {
                    Airbase fresh = ___aircraft.NetworkHQ.GetNearestAirbase(___aircraft.transform.position);
                    if (fresh != null)
                    {
                        ___nearestAirbase = fresh;
                        ___destination = fresh.center.GlobalPosition();
                    }
                }

                if (!___airdropInProgress && RiskConfig.RoutingOn)
                {
                    BotState bot = BotRegistry.Get(___aircraft);
                    if (bot != null && RiskRoutes.Steer(bot, ___aircraft, ___destination, RiskTerminalRange, "transport_plane", out GlobalPosition wp))
                    {
                        ___destination = wp;
                    }
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotTransportState.ChooseTransportMode.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>
    /// Plugs the vanilla 0.35 <c>onMissileWarning</c> delegate leak in <see cref="AIPilotTransportState"/>:
    /// unsubscribes on <c>LeaveState</c> and ensures clean single subscription on <c>EnterState</c>.
    /// </summary>
    [HarmonyPatch(typeof(AIPilotTransportState))]
    internal static class TransportPlaneEventLeakPatch
    {
        private static readonly MethodInfo AlertHandler = AccessTools.Method(typeof(AIPilotTransportState), "HeloTransport_OnMissileAlert");

        [HarmonyPatch(nameof(AIPilotTransportState.EnterState))]
        [HarmonyPostfix]
        private static void EnterPostfix(AIPilotTransportState __instance, Aircraft ___aircraft)
        {
            Sync(__instance, ___aircraft, subscribe: true);
        }

        [HarmonyPatch(nameof(AIPilotTransportState.LeaveState))]
        [HarmonyPostfix]
        private static void LeavePostfix(AIPilotTransportState __instance, Aircraft ___aircraft)
        {
            Sync(__instance, ___aircraft, subscribe: false);
            if (___aircraft != null)
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot != null)
                {
                    AI.Brain.AuxSystems.ReleaseLaser(bot, ___aircraft);
                    TransportDefence.Release(bot, ___aircraft);
                }
            }
        }

        private static void Sync(AIPilotTransportState state, Aircraft aircraft, bool subscribe)
        {
            if (AlertHandler == null || state == null || aircraft == null)
            {
                return;
            }
            try
            {
                MissileWarning mw = aircraft.GetMissileWarningSystem();
                if (mw == null)
                {
                    return;
                }
                var del = (Action<MissileWarning.OnMissileWarning>)Delegate.CreateDelegate(
                    typeof(Action<MissileWarning.OnMissileWarning>), state, AlertHandler, false);
                if (del == null)
                {
                    return;
                }
                mw.onMissileWarning -= del;
                if (subscribe)
                {
                    mw.onMissileWarning += del;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotTransportState.EventLeakPatch", e, aircraft);
            }
        }
    }

    /// <summary>
    /// Plugs the same vanilla 0.35 <c>onMissileWarning</c> delegate leak in <see cref="AIHeloTransportState"/>.
    /// </summary>
    [HarmonyPatch(typeof(AIHeloTransportState))]
    internal static class HeloTransportEventLeakPatch
    {
        private static readonly MethodInfo AlertHandler = AccessTools.Method(typeof(AIHeloTransportState), "HeloTransport_OnMissileAlert");

        [HarmonyPatch(nameof(AIHeloTransportState.EnterState))]
        [HarmonyPostfix]
        private static void EnterPostfix(AIHeloTransportState __instance, Aircraft ___aircraft)
        {
            Sync(__instance, ___aircraft, subscribe: true);
        }

        [HarmonyPatch(nameof(AIHeloTransportState.LeaveState))]
        [HarmonyPostfix]
        private static void LeavePostfix(AIHeloTransportState __instance, Aircraft ___aircraft)
        {
            Sync(__instance, ___aircraft, subscribe: false);
            if (___aircraft != null)
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot != null)
                {
                    TransportDefence.Release(bot, ___aircraft);
                }
            }
        }

        private static void Sync(AIHeloTransportState state, Aircraft aircraft, bool subscribe)
        {
            if (AlertHandler == null || state == null || aircraft == null)
            {
                return;
            }
            try
            {
                MissileWarning mw = aircraft.GetMissileWarningSystem();
                if (mw == null)
                {
                    return;
                }
                var del = (Action<MissileWarning.OnMissileWarning>)Delegate.CreateDelegate(
                    typeof(Action<MissileWarning.OnMissileWarning>), state, AlertHandler, false);
                if (del == null)
                {
                    return;
                }
                mw.onMissileWarning -= del;
                if (subscribe)
                {
                    mw.onMissileWarning += del;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIHeloTransportState.EventLeakPatch", e, aircraft);
            }
        }
    }
}

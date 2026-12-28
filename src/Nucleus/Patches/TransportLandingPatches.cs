using System;
using HarmonyLib;
using Nucleus.AI.Airfield;
using Nucleus.AI.Logistics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Logistics;
using UnityEngine;

namespace Nucleus.Patches
{
    // Transport planes (C-75 Mercator) that land with cargo that has no parachute. Signatures: IL 0.35.

    /// <summary>
    /// Vanilla picks the nearest airbase; a delivery lands at the airbase it is for, also on runways shorter than the take-off distance
    /// (<c>Director.Logistics.MinTransportRunwayMeters</c>).
    /// </summary>
    [HarmonyPatch(typeof(AIPilotLandingState), "LandingState_SearchAirbase")]
    internal static class TransportLandingSearchPatch
    {
        private static bool Prefix(AIPilotLandingState __instance, Aircraft ___aircraft, AircraftParameters ___aircraftParameters,
            ref Airbase ___airbase, ref Airbase.Runway.RunwayUsage ___runwayUsage, ref float ___adjustedLandingSpeed)
        {
            if (!LogisticsConfig.On || ___aircraft == null || ___aircraft.disabled || ___aircraftParameters == null)
            {
                return true;
            }
            try
            {
                LogisticsDirector.HeloTask task = LogisticsDirector.TaskOf(___aircraft);
                if (task == null || !task.Land || task.Delivered || !RunwayControl.IsJoiningPattern(__instance))
                {
                    return true;
                }
                if (!LogisticsDirector.TryGetLandingBase(task, out Airbase target))
                {
                    return true; // lost: the nearest own airbase, the transport state finds another need after that
                }
                float speed = Mathf.Sqrt(___aircraft.GetMass() / ___aircraft.definition.aircraftInfo.maxWeight) * ___aircraftParameters.landingSpeed;
                var query = new RunwayQuery
                {
                    RunwayType = RunwayQueryType.Landing,
                    MinSize = ___aircraftParameters.takeoffDistance,
                    LandingSpeed = speed,
                    TailHook = ___aircraft.weaponManager.HasTailHook(),
                };
                Airbase.Runway.RunwayUsage? usage = target.RequestLanding(___aircraft, query);
                if (!usage.HasValue)
                {
                    query.MinSize = RampDelivery.RequiredRunway(___aircraftParameters.takeoffDistance, LogisticsConfig.MinRunway);
                    usage = target.RequestLanding(___aircraft, query);
                }
                if (!usage.HasValue)
                {
                    LogisticsDirector.AbortAirTask(___aircraft, task, "no_runway");
                    return true;
                }
                ___adjustedLandingSpeed = speed;
                ___airbase = target;
                ___runwayUsage = usage.Value;
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotLandingState.SearchAirbase.Prefix", e, ___aircraft);
                return true;
            }
        }
    }

    /// <summary>
    /// The final approach asks again whether the runway is longer than <c>takeoffDistance</c>. The value belongs to the aircraft type, so it is
    /// lowered for this one call and always put back.
    /// </summary>
    [HarmonyPatch(typeof(AIPilotLandingState), "LandingState_CheckMode")]
    internal static class TransportLandingRunwayLengthPatch
    {
        private static void Prefix(Aircraft ___aircraft, AircraftParameters ___aircraftParameters, out float __state)
        {
            __state = -1f;
            if (!LogisticsConfig.On || ___aircraft == null || ___aircraftParameters == null)
            {
                return;
            }
            try
            {
                LogisticsDirector.HeloTask task = LogisticsDirector.TaskOf(___aircraft);
                if (task != null && task.Land && !task.Delivered)
                {
                    float normal = ___aircraftParameters.takeoffDistance;
                    float lowered = RampDelivery.RequiredRunway(normal, LogisticsConfig.MinRunway);
                    __state = normal;
                    ___aircraftParameters.takeoffDistance = lowered;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotLandingState.CheckMode.Prefix", e, ___aircraft);
            }
        }

        private static void Finalizer(AircraftParameters ___aircraftParameters, float __state)
        {
            if (__state >= 0f && ___aircraftParameters != null)
            {
                ___aircraftParameters.takeoffDistance = __state;
            }
        }
    }

    /// <summary>Counts aborted approaches of a delivery; after three it is given up.</summary>
    [HarmonyPatch(typeof(AIPilotLandingState), "SwitchMode")]
    internal static class TransportLandingAbortPatch
    {
        private static void Postfix(bool __runOriginal, object __0, Aircraft ___aircraft)
        {
            if (!__runOriginal || !LogisticsConfig.On || ___aircraft == null)
            {
                return;
            }
            try
            {
                LogisticsDirector.HeloTask task = LogisticsDirector.TaskOf(___aircraft);
                if (task != null && task.Land && !task.Delivered && RunwayControl.IsAbortMode(__0))
                {
                    LogisticsDirector.OnLandingAborted(___aircraft, task);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotLandingState.SwitchMode.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>
    /// Unloads a landed transport plane over its ramp: vanilla taxiing until it is clear of the runway, then brakes on and one vehicle after the
    /// other. A plane spawned at the airbase it serves does the same on its way to the runway, without flying.
    /// </summary>
    [HarmonyPatch(typeof(AIPilotTaxiState), nameof(AIPilotTaxiState.FixedUpdateState))]
    [HarmonyPriority(Priority.High)]
    internal static class TransportRampUnloadPatch
    {
        private static bool Prefix(Pilot pilot, ControlInputs ___controlInputs, GlobalPosition ___taxiStartPosition, ref bool ___disembarking,
            ref string ___stateDisplayName)
        {
            Aircraft aircraft = pilot != null ? pilot.aircraft : null;
            if (!LogisticsConfig.On || aircraft == null || aircraft.disabled || aircraft.rb == null || ___controlInputs == null
                || aircraft.Player != null)
            {
                return true;
            }
            try
            {
                LogisticsDirector.HeloTask task = LogisticsDirector.TaskOf(aircraft);
                if (task == null || !task.Land || task.Delivered)
                {
                    return true;
                }
                RampAction action = LogisticsDirector.TickRampUnload(aircraft, task, pilot.flightInfo.HasTakenOff, ___taxiStartPosition, ___disembarking);
                if (action == RampAction.Taxi)
                {
                    return true;
                }
                if (action == RampAction.Done)
                {
                    ___disembarking = true; // vanilla parks the empty aircraft and returns it to the stock
                    return true;
                }
                ___controlInputs.brake = 1f;
                ___controlInputs.throttle = 0f;
                ___controlInputs.yaw = 0f;
                ___stateDisplayName = task.DisplayName + " (Unloading)";
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotTaxiState.RampUnload.Prefix", e, aircraft);
                return true;
            }
        }
    }
}

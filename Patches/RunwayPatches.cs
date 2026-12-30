using System;
using HarmonyLib;
using Nucleus.AI.Airfield;
using Nucleus.Core.Diagnostics;
using UnityEngine;

namespace Nucleus.Patches
{
    // Stage 5b (0.20.1): Runway deadlock sanitization + multi-ship formation takeoffs & landings. Signatures: IL 0.34.6.

    /// <summary>Sanitizes <c>takeoffQueue</c> and <c>landingList</c> allows same-faction formation takeoff clearance, none against a takeoff from the other end (TX7), the place in the queue to the first in line (TX9).</summary>
    [HarmonyPatch(typeof(Airbase.Runway), nameof(Airbase.Runway.IsAvailableForTakeoff))]
    internal static class RunwayAvailableForTakeoffPatch
    {
        private static bool Prefix(Airbase.Runway __instance, Aircraft querier, ref bool __result)
        {
            try
            {
                if (QuickTakeoff.Answers(__instance, querier, out bool available))
                {
                    __result = available;
                    return false;
                }
                RunwayControl.Sanitize(__instance);
                if (!RunwayControl.TakeTurn(__instance, querier))
                {
                    __result = false;
                    return false;
                }
                if (RunwayControl.OpposingTakeoff(__instance, querier) || QuickTakeoff.Occupies(__instance, querier))
                {
                    __result = false;
                    return false;
                }
                if (RunwayControl.CanJoinFormationTakeoff(__instance, querier))
                {
                    __result = true;
                    return false;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("Runway.IsAvailableForTakeoff.Prefix", e, querier);
            }
            return true;
        }
    }

    /// <summary>Sanitizes runway queues before cross-runway / occupancy checks.</summary>
    [HarmonyPatch(typeof(Airbase.Runway), nameof(Airbase.Runway.OtherAircraftUsingRunway))]
    internal static class RunwayOtherUsingPatch
    {
        private static void Prefix(Airbase.Runway __instance)
        {
            try
            {
                RunwayControl.Sanitize(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Runway.OtherAircraftUsingRunway.Prefix", e);
            }
        }

        /// <summary>QT1: a quick takeoff on or across this runway is not in its queue.</summary>
        private static void Postfix(Airbase.Runway __instance, Aircraft checker, ref bool __result)
        {
            try
            {
                __result = __result || QuickTakeoff.Occupies(__instance, checker);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Runway.OtherAircraftUsingRunway.Postfix", e, checker);
            }
        }
    }

    /// <summary>Prevents duplicate entries in <c>takeoffQueue</c>.</summary>
    [HarmonyPatch(typeof(Airbase.Runway), nameof(Airbase.Runway.QueueTakeoff))]
    internal static class RunwayQueueTakeoffPatch
    {
        private static bool Prefix(Airbase.Runway __instance, Aircraft plane)
        {
            try
            {
                return RunwayControl.ShouldQueueTakeoff(__instance, plane);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Runway.QueueTakeoff.Prefix", e, plane);
                return true;
            }
        }
    }

    /// <summary>Applies the active formation lateral offset to <c>Runway.GetNearestPoint</c> during takeoff ticks only.</summary>
    [HarmonyPatch(typeof(Airbase.Runway), nameof(Airbase.Runway.GetNearestPoint), new[] { typeof(Vector3), typeof(bool) })]
    internal static class RunwayNearestPointOffsetPatch
    {
        private static void Postfix(ref Vector3 __result)
        {
            Vector3 off = RunwayControl.ActiveTakeoffOffset;
            if (off.sqrMagnitude > 0.01f)
            {
                __result += off;
            }
        }
    }

    /// <summary>
    /// Applies the active formation lateral offset during paired landings on <c>AutopilotPlane.AutoAim</c> (the base
    /// <c>Autopilot.AutoAim</c> is an empty virtual that no override calls; a reference class —
    /// never Harmony-patch methods on <c>readonly struct Airbase.Runway.RunwayUsage</c>, which crashes Mono JIT).
    /// Also the higher nose of a quick takeoff (QT1) and the height of the aim point on the landing roll (LA4).
    /// </summary>
    [HarmonyPatch(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim), new[]
    {
        typeof(GlobalPosition), typeof(bool), typeof(bool), typeof(bool),
        typeof(float), typeof(float), typeof(bool), typeof(float), typeof(Vector3),
    })]
    internal static class LandingAutoAimOffsetPatch
    {
        private static void Prefix(ref GlobalPosition toDestination, Aircraft ___aircraft)
        {
            Vector3 off = RunwayControl.ActiveLandingOffset + QuickTakeoff.ActivePull;
            if (off.sqrMagnitude > 0.01f)
            {
                toDestination += off;
            }
            if (!float.IsNaN(RunwayControl.ActiveRolloutRise) && ___aircraft != null)
            {
                toDestination.y = ___aircraft.GlobalPosition().y + RunwayControl.ActiveRolloutRise; // LA4
            }
        }
    }

    /// <summary>Corrects a wrong takeoff runway (TX7) or direction (TV5), then registers the formation slot on <c>AIPilotTakeoffState.EnterState</c>.</summary>
    [HarmonyPatch(typeof(AIPilotTakeoffState), nameof(AIPilotTakeoffState.EnterState))]
    internal static class TakeoffEnterFormationPatch
    {
        private static void Postfix(Aircraft ___aircraft, ref Airbase.Runway.RunwayUsage? ___runwayUsage, ref Vector3 ___runwayVector,
            ref Airbase ___airbase, ref float ___runwayLength)
        {
            try
            {
                if (QuickTakeoff.OnEnterTakeoff(___aircraft, ref ___airbase, ref ___runwayUsage, ref ___runwayVector, ref ___runwayLength))
                {
                    return;
                }
                RunwayControl.FixTakeoffDirection(___aircraft, ref ___runwayUsage, ref ___runwayVector);
                RunwayControl.RegisterRoll(___aircraft, ___runwayUsage);
                RunwayControl.OnEnterTakeoff(___aircraft, ___runwayUsage);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotTakeoffState.EnterState.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>Applies formation lane offset and echelon throttle stagger during <c>AIPilotTakeoffState.FixedUpdateState</c>.</summary>
    [HarmonyPatch(typeof(AIPilotTakeoffState), nameof(AIPilotTakeoffState.FixedUpdateState))]
    internal static class TakeoffFixedFormationPatch
    {
        private static void Prefix(Aircraft ___aircraft, AircraftParameters ___aircraftParameters)
        {
            try
            {
                QuickTakeoff.BeginTick(___aircraft, ___aircraftParameters);
                RunwayControl.BeginTakeoffTick(___aircraft);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotTakeoffState.FixedUpdateState.Prefix", e, ___aircraft);
            }
        }

        private static void Postfix(AIPilotTakeoffState __instance, Aircraft ___aircraft, ControlInputs ___controlInputs,
            Airbase.Runway.RunwayUsage? ___runwayUsage, Airbase ___airbase, Pilot ___pilot)
        {
            try
            {
                QuickTakeoff.EndTick();
                QuickTakeoff.AfterTakeoffTick(___pilot, ___aircraft, ___controlInputs);
                RunwayControl.TickTakeoffAbort(__instance, ___aircraft, ___controlInputs, ___runwayUsage, ___airbase);
                RunwayControl.PostTakeoffTick(___aircraft, ___controlInputs);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotTakeoffState.FixedUpdateState.Postfix", e, ___aircraft);
            }
        }

        private static void Finalizer()
        {
            QuickTakeoff.EndTick();
            RunwayControl.ActiveTakeoffOffset = Vector3.zero;
        }
    }

    /// <summary>Releases formation slot on <c>AIPilotTakeoffState.LeaveState</c>.</summary>
    [HarmonyPatch(typeof(AIPilotTakeoffState), nameof(AIPilotTakeoffState.LeaveState))]
    internal static class TakeoffLeaveFormationPatch
    {
        private static void Postfix(Aircraft ___aircraft)
        {
            try
            {
                QuickTakeoff.OnLeaveTakeoff(___aircraft);
                RunwayControl.OnLeaveTakeoff(___aircraft);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotTakeoffState.LeaveState.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary><c>AIPilotLandingState.FixedUpdateState</c>: formation lane offset for paired landings, the flare (LA2), the approach check (LA1), the landing roll (LA4) and the change to unloading where it stopped (LR16).</summary>
    [HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.FixedUpdateState))]
    internal static class LandingFixedFormationPatch
    {
        private static bool Prefix(AIPilotLandingState __instance, Aircraft ___aircraft, Airbase.Runway.RunwayUsage ___runwayUsage,
            float ___touchdownTime, Vector3 ___glideslopeCorrection, ref float ___flareTweak, Airbase ___airbase, bool ___hasTailHook,
            ControlInputs ___controlInputs, Pilot ___pilot)
        {
            try
            {
                if (QuickLanding.Tick(___aircraft, ___airbase, ___runwayUsage, RunwayControl.HasTouchedDown(__instance), ___hasTailHook,
                    ___controlInputs))
                {
                    return false; // QL1: on its way to the grass
                }
                if (EjectRule.Tick(Core.BotRegistry.Get(___aircraft)))
                {
                    return false; // V60: the pilot has left
                }
                if (RunwayControl.TickStranded(__instance, ___pilot, ___aircraft))
                {
                    return false; // LR16: the taxi state unloads
                }
                RunwayControl.TickRollout(__instance, ___aircraft, ___runwayUsage);
                RunwayControl.JoiningAircraft = RunwayControl.IsJoiningPattern(__instance) ? ___aircraft : null;
                RunwayControl.BeginLandingTick(___aircraft, ___runwayUsage);
                RunwayControl.TickFlare(__instance, ___aircraft, ___runwayUsage, ___touchdownTime, ___glideslopeCorrection, ref ___flareTweak);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotLandingState.FixedUpdateState.Prefix", e, ___aircraft);
            }
            return true;
        }

        /// <summary>Tracker #61: a stratobomber goes home in afterburner (<see cref="AI.Brain.PowerControl.PushHome"/>). LA1: unstable approaches go around.</summary>
        private static void Postfix(AIPilotLandingState __instance, Aircraft ___aircraft, Airbase.Runway.RunwayUsage ___runwayUsage,
            ControlInputs ___controlInputs, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return;
            }
            try
            {
                Core.BotState bot = Core.BotRegistry.Get(___aircraft);
                if (bot != null)
                {
                    AI.Brain.PowerControl.PushHome(bot, ___aircraft, __instance);
                    RunwayControl.LimitRolloutBrake(bot, ___controlInputs);
                    AI.Brain.LowFlight.PushOverride(bot, ___aircraft);
                    if (!RunwayControl.IsJoiningPattern(__instance))
                    {
                        AI.Brain.LowFlight.EndHome(bot);
                    }
                    RunwayControl.TickApproachGate(__instance, bot, ___aircraft, ___runwayUsage);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotLandingState.FixedUpdateState.Postfix", e, ___aircraft);
            }
        }

        private static void Finalizer()
        {
            RunwayControl.ActiveLandingOffset = Vector3.zero;
            RunwayControl.ActiveRolloutRise = float.NaN;
            RunwayControl.JoiningAircraft = null;
        }
    }

    /// <summary>Suppresses landing aborts caused by a small touchdown bounce (e.g. FS-20 Vortex) or by a plane that leaves the runway in time (QL1).</summary>
    [HarmonyPatch(typeof(AIPilotLandingState), "SwitchMode")]
    internal static class LandingBounceGuardPatch
    {
        private static bool Prefix(AIPilotLandingState __instance, object __0, Aircraft ___aircraft,
            Airbase.Runway.RunwayUsage ___runwayUsage, float ___adjustedLandingSpeed)
        {
            try
            {
                return !RunwayControl.SuppressLandingBounceAbort(__instance, __0, ___aircraft, ___runwayUsage, ___adjustedLandingSpeed)
                    && !RunwayControl.KeepsApproach(__instance, __0, ___aircraft, ___runwayUsage, ___adjustedLandingSpeed);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotLandingState.SwitchMode.Prefix", e, ___aircraft);
                return true;
            }
        }
    }

    /// <summary>
    /// LA5 (tracker #164): the search for an airbase asks for the length a landing needs. The value belongs to the aircraft type, so it is
    /// lowered for this one call and always put back.
    /// </summary>
    [HarmonyPatch(typeof(AIPilotLandingState), "LandingState_SearchAirbase")]
    internal static class LandingSearchLengthPatch
    {
        private static void Prefix(Aircraft ___aircraft, AircraftParameters ___aircraftParameters, out float __state)
        {
            __state = LandingLength.Lower(___aircraft, ___aircraftParameters, null);
        }

        private static void Postfix(Aircraft ___aircraft, AircraftParameters ___aircraftParameters, Airbase ___airbase,
            Airbase.Runway.RunwayUsage ___runwayUsage, float __state)
        {
            if (float.IsNaN(__state))
            {
                return;
            }
            try
            {
                RunwayControl.TraceShortRunway(___aircraft, ___airbase, ___runwayUsage.Runway, __state, ___aircraftParameters.takeoffDistance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotLandingState.SearchAirbase.Postfix", e, ___aircraft);
            }
        }

        private static void Finalizer(AircraftParameters ___aircraftParameters, float __state) => LandingLength.Restore(___aircraftParameters, __state);
    }

    /// <summary>LA5: the final approach asks for the length again and would go around.</summary>
    [HarmonyPatch(typeof(AIPilotLandingState), "LandingState_CheckMode")]
    internal static class LandingFinalLengthPatch
    {
        private static void Prefix(Aircraft ___aircraft, AircraftParameters ___aircraftParameters, Airbase.Runway.RunwayUsage ___runwayUsage,
            out float __state)
        {
            __state = LandingLength.Lower(___aircraft, ___aircraftParameters, ___runwayUsage.Runway);
        }

        private static void Finalizer(AircraftParameters ___aircraftParameters, float __state) => LandingLength.Restore(___aircraftParameters, __state);
    }

    /// <summary>LA5: lowers <c>takeoffDistance</c> of the type for one vanilla call.</summary>
    internal static class LandingLength
    {
        /// <summary>The value to put back, NaN = nothing was changed.</summary>
        public static float Lower(Aircraft aircraft, AircraftParameters parameters, Airbase.Runway chosen)
        {
            try
            {
                float need = RunwayControl.LandingLength(aircraft, parameters, chosen);
                if (float.IsNaN(need))
                {
                    return float.NaN;
                }
                float normal = parameters.takeoffDistance;
                parameters.takeoffDistance = need;
                return normal;
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotLandingState.LandingLength", e, aircraft);
                return float.NaN;
            }
        }

        public static void Restore(AircraftParameters parameters, float normal)
        {
            if (!float.IsNaN(normal) && parameters != null)
            {
                parameters.takeoffDistance = normal;
            }
        }
    }

    /// <summary>GA1 (tracker #74): an aborted landing ends after a while also below the corner speed.</summary>
    [HarmonyPatch(typeof(AIPilotLandingState), "LandingState_CheckMode")]
    internal static class LandingGoAroundPatch
    {
        /// <summary>QL1: vanilla would send the slow aircraft taxiing.</summary>
        private static bool Prefix(Aircraft ___aircraft) => !QuickLanding.Owns(___aircraft);

        private static void Postfix(AIPilotLandingState __instance, Pilot ___pilot, Aircraft ___aircraft)
        {
            try
            {
                RunwayControl.TickGoAround(__instance, ___pilot, ___aircraft);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotLandingState.CheckMode.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>Traces the changes of the landing mode (<c>landing_mode</c>). Runs first: <see cref="LandingBounceGuardPatch"/> may skip the original.</summary>
    [HarmonyPatch(typeof(AIPilotLandingState), "SwitchMode")]
    [HarmonyPriority(Priority.First)]
    internal static class LandingModeTracePatch
    {
        private static void Prefix(AIPilotLandingState __instance, out int __state)
        {
            __state = -1;
            try
            {
                __state = RunwayControl.LandingModeOf(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotLandingState.SwitchMode.TracePrefix", e);
            }
        }

        private static void Postfix(AIPilotLandingState __instance, Aircraft ___aircraft, Airbase.Runway.RunwayUsage ___runwayUsage, int __state)
        {
            try
            {
                RunwayControl.TraceLandingMode(__instance, ___aircraft, ___runwayUsage, __state);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotLandingState.SwitchMode.TracePostfix", e, ___aircraft);
            }
        }
    }

    /// <summary>Releases landing lane slot on <c>AIPilotLandingState.LeaveState</c>.</summary>
    [HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.LeaveState))]
    internal static class LandingLeaveFormationPatch
    {
        private static void Postfix(Aircraft ___aircraft)
        {
            try
            {
                RunwayControl.OnLeaveLanding(___aircraft);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotLandingState.LeaveState.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>Prevents landed AI planes from circling forever in 'taxiing to resupply' clamps cornering speed during taxi, and lets a line behind a waiting aircraft wait (TX9).</summary>
    [HarmonyPatch(typeof(AIPilotTaxiState), nameof(AIPilotTaxiState.FixedUpdateState))]
    internal static class TaxiResupplyGuardPatch
    {
        private static void Prefix(AIPilotTaxiState __instance, Pilot pilot)
        {
            try
            {
                RunwayControl.TickResupplyTaxi(__instance, pilot);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotTaxiState.FixedUpdateState.Prefix", e, pilot != null ? pilot.aircraft : null);
            }
        }

        private static void Postfix(Pilot pilot, Aircraft ___aircraft, Airbase ___airbase, ControlInputs ___controlInputs, bool ___takeoffQueued,
            bool ___toRunway, bool ___waitingForTakeoffClearance, bool ___waitingAtRunwayCrossing, Transform ___destinationPoint,
            ref float ___stuckTimerSpeed, ref float ___stuckTimerYaw)
        {
            try
            {
                RunwayControl.KeepInLine(pilot, ___airbase, ___toRunway, ___waitingForTakeoffClearance || ___waitingAtRunwayCrossing,
                    ___destinationPoint, ___controlInputs, ref ___stuckTimerSpeed, ref ___stuckTimerYaw);
                RunwayControl.ClampTaxiCornerSpeed(___aircraft, ___controlInputs, ___takeoffQueued);
                QuickTakeoff.AfterTaxiTick(pilot, ___aircraft, ___controlInputs);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotTaxiState.FixedUpdateState.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>Centerline-hugging taxiway steerpoint for AI aircraft only (prevents cutting across dirt exiting revetments).</summary>
    [HarmonyPatch(typeof(PathfindingAgent), nameof(PathfindingAgent.GetSteerpoint))]
    internal static class TaxiSteerpointPatch
    {
        private static bool Prefix(PathfindingAgent __instance, Unit ___unit, Transform ___movingTarget,
            System.Collections.Generic.List<GlobalPosition> ___waypoints,
            System.Collections.Generic.List<RoadPathfinding.Node> ___nodes,
            GlobalPosition position, Vector3 forward, ref SteeringInfo? __result)
        {
            try
            {
                if (RunwayControl.TryGetAircraftTaxiSteerpoint(__instance, ___unit, ___movingTarget, ___waypoints, ___nodes,
                    position, forward, out SteeringInfo? custom))
                {
                    __result = custom;
                    return false;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("PathfindingAgent.GetSteerpoint.Prefix", e, ___unit as Aircraft);
            }
            return true;
        }
    }

    /// <summary>QT1 (tracker #133): a nearer straight to take off from instead of the runway vanilla has just chosen (<see cref="QuickTakeoff"/>).</summary>
    [HarmonyPatch(typeof(AIPilotTaxiState), "SearchForAirbase")]
    internal static class TaxiQuickTakeoffPatch
    {
        private static void Postfix(Pilot ___pilot, Aircraft ___aircraft, Airbase ___airbase, PathfindingAgent ___pathfinder, bool ___toRunway,
            ref Transform ___destinationPoint, ref Airbase.Runway.RunwayUsage? ___takeoffRunwayUsage, ref Airbase.Runway ___takeoffRunway)
        {
            if (!___toRunway)
            {
                return;
            }
            try
            {
                QuickTakeoff.Choose(___pilot, ___aircraft, ___airbase, ___pathfinder, ref ___destinationPoint, ref ___takeoffRunwayUsage,
                    ref ___takeoffRunway);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotTaxiState.SearchForAirbase.Postfix", e, ___aircraft);
            }
        }
    }

    [HarmonyPatch(typeof(AIPilotTaxiState), nameof(AIPilotTaxiState.LeaveState))]
    internal static class TaxiLeaveGuardPatch
    {
        private static void Postfix(Aircraft ___aircraft)
        {
            try
            {
                RunwayControl.OnLeaveTaxi(___aircraft);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotTaxiState.LeaveState.Postfix", e, ___aircraft);
            }
        }
    }
}

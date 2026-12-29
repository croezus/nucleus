using System;
using HarmonyLib;
using Nucleus.Core.Diagnostics;

namespace Nucleus.Patches
{
    /// <summary>
    /// Hooks <see cref="PilotPlayerState"/> entry/exit so <see cref="PlayerTracker"/> records local human player
    /// actions and dogfight telemetry without touching <c>BotRegistry</c> or any AI subsystem.
    /// </summary>
    [HarmonyPatch(typeof(PilotPlayerState), nameof(PilotPlayerState.EnterState))]
    internal static class PilotPlayerEnterStatePatch
    {
        private static void Postfix(PilotPlayerState __instance, Pilot pilot)
        {
            try
            {
                PlayerTracker.OnEnter(pilot, __instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("PilotPlayerState.EnterState.Postfix", e, pilot != null ? pilot.aircraft : null);
            }
        }
    }

    [HarmonyPatch(typeof(PilotPlayerState), nameof(PilotPlayerState.LeaveState))]
    internal static class PilotPlayerLeaveStatePatch
    {
        private static void Prefix(PilotPlayerState __instance)
        {
            try
            {
                PlayerTracker.OnLeave(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("PilotPlayerState.LeaveState.Prefix", e);
            }
        }
    }
}

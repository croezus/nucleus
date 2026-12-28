using System;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;

namespace Nucleus.Patches
{
    /// <summary>A bot appears: vanilla has just created its AI states (server only, never for a player; IL 0.34.6).</summary>
    [HarmonyPatch(typeof(Pilot), "SetStartingAiState")]
    internal static class PilotSetStartingAiStatePatch
    {
        private static void Postfix(Pilot __instance)
        {
            try
            {
                using var perf = Perf.Stage(PerfStage.PatchesBotSpawn);
                BotLifecycle.OnAiStatesCreated(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Pilot.SetStartingAiState.Postfix", e, __instance != null ? __instance.aircraft : null);
            }
        }
    }

    /// <summary>A unit is destroyed: drop its mod state.</summary>
    [HarmonyPatch(typeof(Unit), "OnDestroy")]
    internal static class UnitOnDestroyPatch
    {
        private static void Prefix(Unit __instance)
        {
            try
            {
                if (__instance is Aircraft aircraft)
                {
                    BotLifecycle.OnAircraftDestroyed(aircraft);
                    PlayerTracker.OnAircraftDestroyed(aircraft);
                    AI.Tactics.BdaGuard.Forget(aircraft.persistentID.Id);
                    AI.Director.DirectorEconomy.OnAircraftDestroyed(aircraft);
                    AI.Director.DroneCarriers.Forget(aircraft.persistentID.Id);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("Unit.OnDestroy.Prefix", e);
            }
        }
    }
}

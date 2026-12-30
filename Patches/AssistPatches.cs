using System;
using HarmonyLib;
using Nucleus.AI.Brain;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.Patches
{
    /// <summary>
    /// 0.14.0, bots only (IL 0.34.6 <c>Aircraft.FilterInputs</c>, called by the autopilot every FixedUpdate, before the engines read the
    /// throttle): a brain bot with flight assist off gets its own stick limiter; a 12 G airframe with it on gets the pitch guard, a transport helicopter its own; a departed fighter is recovered (V14); an Alkyon with its rudders folded gets the yaw guard (YW1); a pilot about to black out eases the pull, one who is out has no stick (GL1); a bot the brain does not fly gets the MIL cap. Players
    /// pass straight through (not in the bot registry).
    /// </summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
    internal static class AssistLimiterPatch
    {
        private static bool Prefix(Aircraft __instance)
        {
            try
            {
                BotState bot = BotRegistry.Get(__instance);
                if (bot == null)
                {
                    return true;
                }
                using var perf = Perf.Stage(PerfStage.PatchesFilterInputs);
                if (GlocControl.Out(bot))
                {
                    GlocControl.Release(__instance.GetInputs()); // GL1: nothing below may take the stick
                    return true;
                }
                PowerControl.CapVanilla(bot, __instance);
                AwacsLoiterControl.Apply(bot, __instance);
                FlightAssistControl.GuardHeloPitch(__instance, bot);
                if (!__instance.flightAssist && bot.Brain.AssistOff)
                {
                    FlightAssistControl.LimitStick(__instance, bot.Brain);
                }
                else if (__instance.flightAssist)
                {
                    FlightAssistControl.GuardPitch(__instance, bot.Brain);
                }
                FlightAssistControl.RecoverDeparture(__instance, bot);
                FlightAssistControl.GuardYaw(__instance, bot);
                GlocControl.Ease(__instance, bot);
                if (__instance.rb != null)
                {
                    float now = Time.timeSinceLevelLoad;
                    Vector3 turn = Quaternion.Inverse(__instance.transform.rotation) * __instance.rb.angularVelocity;
                    bot.Brain.Eject.Step(now, FlightAssistControl.AngleOfAttack(__instance), turn.x, turn.y, turn.z, __instance.speed,
                        __instance.gearDeployed || bot.Brain.Flip.Flying(now));
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("Aircraft.FilterInputs.Prefix", e, __instance);
            }
            return true;
        }
    }
}

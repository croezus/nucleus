using System;
using HarmonyLib;
using Nucleus.AI.Brain;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using UnityEngine;

namespace Nucleus.Patches
{
    /// <summary>
    /// YW1, bots only (IL 0.35 <c>SwingWingController.AutoSwing</c>, every FixedUpdate where the aircraft is simulated): the game sets the
    /// wing sweep from the Mach number; a second controller with <c>lockingControlSurfaces</c> folds the rudders over the last 5 % of it.
    /// Notes the sweep for <see cref="FlightAssistControl.GuardYaw"/> and holds it just below the fold while the rudders are wanted.
    /// </summary>
    [HarmonyPatch(typeof(SwingWingController), "AutoSwing")]
    internal static class SwingWingPatch
    {
        private static void Postfix(Aircraft ___aircraft, ControlInputs ___inputs, ControlSurface[] ___lockingControlSurfaces)
        {
            try
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot == null || ___inputs == null)
                {
                    return;
                }
                PilotBrain b = bot.Brain;
                if (___lockingControlSurfaces != null && ___lockingControlSurfaces.Length > 0)
                {
                    b.SweepAxis = ___inputs.customAxis1;
                    b.SweepAt = Time.timeSinceLevelLoad;
                }
                ___inputs.customAxis1 = YawGuard.Axis(___inputs.customAxis1, b.Rudders.Out); // both controllers, wings and rudders
            }
            catch (Exception e)
            {
                PatchGuard.Report("SwingWingController.AutoSwing.Postfix", e, ___aircraft);
            }
        }
    }
}

using System;
using HarmonyLib;
using Nucleus.AI.Brain;
using Nucleus.AI.Hosting;
using Nucleus.AI.Logistics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Logistics;
using UnityEngine;

namespace Nucleus.Patches
{
    /// <summary>
    /// V60: vanilla's check every 5 s ejects an AI pilot above 40 m who flies tail first or has lost 12 % of the parts (IL 0.35.4
    /// <c>EjectionCheck</c>, in the combat and in the landing state). Bots stay in until the aircraft is lost and the ground is near
    /// (<see cref="Pure.Brain.EjectWatch"/>). Below 40 m vanilla decides as well: under water, or standing on the ground.
    /// </summary>
    internal static class EjectRule
    {
        private const float VanillaHeight = 40f;
        private const float AnyPartLost = 0.001f;

        /// <summary>True = vanilla's check runs. Not for a Hydra that waits on its launch sled: it is no stranded aircraft (HY2).</summary>
        public static bool Vanilla(Aircraft a)
            => a.disabled || BotRegistry.Get(a) == null || (a.radarAlt <= VanillaHeight && !HydraCompat.OnSled(a));

        /// <summary>
        /// Every FixedUpdate of the combat and the landing state, before anything else flies; the ground is too close for a check every 5 s.
        /// True = the pilot leaves now. Not called while the pilot is unconscious (GL1).
        /// </summary>
        public static bool Tick(BotState bot)
        {
            Aircraft a = bot?.Aircraft;
            try
            {
                if (a == null || a.disabled || a.rb == null || a.HasEjected())
                {
                    return false;
                }
                float sink = -a.rb.linearVelocity.y;
                if (!EjectWatch.GroundNear(a.radarAlt, sink))
                {
                    return false;
                }
                bool engines = DamageCheck.EnginesDead(a);
                float detached = a.partDamageTracker != null ? a.partDamageTracker.GetDetachedRatio() : 0f;
                bool damaged = detached > AnyPartLost || bot.Brain.Damage.Rtb;
                if (!bot.Brain.Eject.Leave(Time.timeSinceLevelLoad, engines, damaged, a.radarAlt, sink, StratobombMode.IsInDive(bot.Brain)))
                {
                    return false;
                }
                var e = TraceEvent.Of(Subsystem.Core, TraceKind.Eject);
                e.A = engines ? "engines" : "control";
                e.B = BrainModes.Name(bot.Brain.Mode);
                e.F0 = a.radarAlt;
                e.F1 = sink;
                e.F2 = FlightAssistControl.AngleOfAttack(a);
                e.F3 = detached;
                e.F4 = a.speed;
                TraceLog.Emit(ref e, bot);
                a.StartEjectionSequence();
                return true;
            }
            catch (Exception e)
            {
                PatchGuard.Report("EjectRule.Tick", e, a);
                return false;
            }
        }
    }

    [HarmonyPatch(typeof(AIPilotCombatModes), "EjectionCheck")]
    internal static class CombatEjectPatch
    {
        private static bool Prefix(AIPilotCombatModes __instance, Aircraft ___aircraft)
        {
            try
            {
                return !(__instance is NucleusCombatState) || EjectRule.Vanilla(___aircraft);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotCombatModes.EjectionCheck.Prefix", e, ___aircraft);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(AIPilotLandingState), "EjectionCheck")]
    internal static class LandingEjectPatch
    {
        private static bool Prefix(Aircraft ___aircraft)
        {
            try
            {
                return EjectRule.Vanilla(___aircraft);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotLandingState.EjectionCheck.Prefix", e, ___aircraft);
                return true;
            }
        }
    }

    /// <summary>CD9: vanilla ejects the crew of a damaged transport with its whole load aboard; it stays while units still come out.</summary>
    internal static class CargoCrew
    {
        public static bool Stays(Aircraft a)
        {
            if (!LogisticsConfig.On || a == null || a.disabled || a.rb == null || a.partDamageTracker == null
                || a.partDamageTracker.GetDetachedRatio() <= EmergencyDrop.LostParts)
            {
                return false;
            }
            LogisticsDirector.HeloTask task = LogisticsDirector.TaskOf(a);
            BotState bot = task != null ? BotRegistry.Get(a) : null;
            return bot != null && CargoRun.HoldCrew(bot, a, task, Time.timeSinceLevelLoad);
        }
    }

    [HarmonyPatch(typeof(AIPilotTransportState), "EjectionCheck")]
    internal static class PlaneCargoEjectPatch
    {
        private static bool Prefix(Aircraft ___aircraft)
        {
            try
            {
                return !CargoCrew.Stays(___aircraft);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIPilotTransportState.EjectionCheck.Prefix", e, ___aircraft);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(AIHeloTransportState), "EjectionCheck")]
    internal static class HeloCargoEjectPatch
    {
        private static bool Prefix(Aircraft ___aircraft)
        {
            try
            {
                return !CargoCrew.Stays(___aircraft);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIHeloTransportState.EjectionCheck.Prefix", e, ___aircraft);
                return true;
            }
        }
    }
}

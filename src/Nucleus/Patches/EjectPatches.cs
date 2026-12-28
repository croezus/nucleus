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
    /// V60: vanilla's check every 5 s ejects an AI pilot above 40 m who flies tail first or has lost 12 % of the parts (IL 0.35.4
    /// <c>EjectionCheck</c>, in the combat and in the landing state). Bots stay in while an engine works and the aircraft obeys
    /// (<see cref="Pure.Brain.EjectWatch"/>). Below 40 m vanilla decides: under water, or standing on the ground.
    /// </summary>
    internal static class EjectRule
    {
        private const float VanillaHeight = 40f;
        private const float AnyPartLost = 0.001f;

        /// <summary>True = vanilla's check runs.</summary>
        public static bool Vanilla(Aircraft a)
        {
            try
            {
                BotState bot = BotRegistry.Get(a);
                if (bot == null || a.disabled || a.radarAlt <= VanillaHeight)
                {
                    return true;
                }
                bool engines = DamageCheck.EnginesDead(a);
                bool damaged = a.partDamageTracker.GetDetachedRatio() > AnyPartLost || bot.Brain.Damage.Rtb;
                float sink = a.rb != null ? -a.rb.linearVelocity.y : 0f;
                if (engines || bot.Brain.Eject.Lost(Time.timeSinceLevelLoad, damaged, a.radarAlt, sink))
                {
                    var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
                    e.A = "eject";
                    e.B = engines ? "engines" : "tumbling";
                    TraceLog.Emit(ref e, bot);
                    a.StartEjectionSequence();
                }
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("EjectionCheck.Prefix", e, a);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(AIPilotCombatModes), "EjectionCheck")]
    internal static class CombatEjectPatch
    {
        private static bool Prefix(Aircraft ___aircraft) => EjectRule.Vanilla(___aircraft);
    }

    [HarmonyPatch(typeof(AIPilotLandingState), "EjectionCheck")]
    internal static class LandingEjectPatch
    {
        private static bool Prefix(Aircraft ___aircraft) => EjectRule.Vanilla(___aircraft);
    }
}

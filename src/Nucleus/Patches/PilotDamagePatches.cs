using System;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;

namespace Nucleus.Patches
{
    /// <summary>
    /// TV6: what hurt a bot's pilot last (bullet, blast, fire, or impact: over 20 G, water, a crash), for the <c>death</c> event. A pilot
    /// can die in an intact aircraft, and nothing else says why. IL 0.35 <c>Pilot.ApplyDamage</c>; runs only when a pilot takes damage.
    /// </summary>
    [HarmonyPatch(typeof(Pilot), nameof(Pilot.ApplyDamage))]
    internal static class PilotDamagePatch
    {
        private static void Prefix(Pilot __instance, float pierceDamage, float blastDamage, float fireDamage, float impactDamage)
        {
            try
            {
                if (__instance.dead || __instance.ejected)
                {
                    return;
                }
                BotState bot = BotRegistry.Get(__instance.aircraft);
                if (bot == null || !ReferenceEquals(bot.Pilot, __instance))
                {
                    return;
                }
                bot.PilotDamage = new PilotDamage
                {
                    Any = true,
                    At = TraceLog.MissionTime,
                    Pierce = pierceDamage,
                    Blast = blastDamage,
                    Fire = fireDamage,
                    Impact = impactDamage,
                    G = __instance.gForce,
                };
            }
            catch (Exception e)
            {
                PatchGuard.Report("Pilot.ApplyDamage.Prefix", e, __instance != null ? __instance.aircraft : null);
            }
        }
    }
}

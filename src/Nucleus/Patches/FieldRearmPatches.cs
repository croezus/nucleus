using System;
using HarmonyLib;
using Nucleus.AI.Logistics;
using Nucleus.Core.Diagnostics;

namespace Nucleus.Patches
{
    /// <summary>Vanilla keeps no list of its fuel points; the bots need one to find them (tracker #99).</summary>
    [HarmonyPatch(typeof(Refueler), "Start")]
    internal static class RefuelerStartPatch
    {
        private static void Postfix(Refueler __instance)
        {
            try
            {
                FieldRearmPoints.Register(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Refueler.Start.Postfix", e);
            }
        }
    }
}

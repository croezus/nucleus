using HarmonyLib;
using Nucleus.Core;

namespace Nucleus.Patches
{
    /// <summary>
    /// Test runs only (<c>-nucleusDamage</c>): the pilot of an aircraft damaged on purpose stays in, as a player would; vanilla's AI ejects
    /// once 12 % of the parts are gone. Not patched at all without the argument.
    /// </summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence))]
    internal static class DevNoEjectPatch
    {
        private static bool Prepare() => DevMode.WantsDamage;

        private static bool Prefix(Aircraft __instance) => !DevMode.NoEject.Contains(__instance);
    }
}

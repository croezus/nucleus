using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using Nucleus.AI.Brain;
using Nucleus.AI.Director;
using Nucleus.AI.Logistics;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;

namespace Nucleus.Core
{
    /// <summary>
    /// Work that otherwise falls into the first ticks of a match: compiling the mod's methods (once per game start, while the menu loads)
    /// and reading the unit and weapon prefabs (per mission, when its first aircraft appears, before anyone flies). Nothing here is needed
    /// for correctness: whatever fails is done at first use, as before.
    /// </summary>
    internal static class WarmUp
    {
        private static readonly string[] Hot = { "Nucleus.AI", "Nucleus.Pure", "Nucleus.Patches", "Nucleus.Core", "Nucleus.Components" };

        private static bool _compiled;

        /// <summary>Compiles the methods that run in a match. Called when a scene loads; only the first call does anything.</summary>
        public static void Compile()
        {
            if (_compiled)
            {
                return;
            }
            _compiled = true;
            long start = Stopwatch.GetTimestamp();
            int done = 0;
            int failed = 0;
            const BindingFlags Own = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (Type type in AccessTools.GetTypesFromAssembly(Assembly.GetExecutingAssembly()))
            {
                if (type.ContainsGenericParameters || !IsHot(type.Namespace))
                {
                    continue;
                }
                foreach (MethodInfo m in type.GetMethods(Own))
                {
                    if (m.IsAbstract || m.ContainsGenericParameters || m.GetMethodBody() == null)
                    {
                        continue;
                    }
                    try
                    {
                        m.MethodHandle.GetFunctionPointer(); // Mono compiles the method to get its address
                        done++;
                    }
                    catch (Exception)
                    {
                        failed++; // compiled at its first call instead
                    }
                }
            }
            ModLog.Info(Subsystem.Core, "Warm-up: " + done + " methods compiled" + (failed > 0 ? ", " + failed + " left for later" : "") + " in " + Ms(start) + " ms.");
        }

        /// <summary>Reads what the director, logistics and brains look up per unit and weapon type. Called once per mission.</summary>
        public static void Catalogs()
        {
            Encyclopedia enc = Encyclopedia.i;
            if (enc == null || !Net.NetRole.IsServer)
            {
                return;
            }
            long start = Stopwatch.GetTimestamp();
            try
            {
                AirframeCatalog.TryGet(null, out _);
                JammerBook.EffectiveRange(null);
                Roles(enc.vehicles);
                Roles(enc.otherUnits);
                if (enc.weaponMounts != null)
                {
                    foreach (WeaponMount mount in enc.weaponMounts)
                    {
                        if (mount != null && mount.info != null)
                        {
                            AirLoadouts.Seeker(mount.info);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("WarmUp.Catalogs", e);
            }
            ModLog.Info(Subsystem.Core, "Warm-up: unit and weapon catalogs read in " + Ms(start) + " ms.");
        }

        private static void Roles<T>(List<T> definitions) where T : UnitDefinition
        {
            for (int i = 0; definitions != null && i < definitions.Count; i++)
            {
                LogisticsCatalog.RoleOf(definitions[i]);
                LogisticsCatalog.NeedsExternalRadar(definitions[i]);
            }
        }

        private static bool IsHot(string ns)
        {
            for (int i = 0; ns != null && i < Hot.Length; i++)
            {
                if (ns.StartsWith(Hot[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static long Ms(long start) => (Stopwatch.GetTimestamp() - start) * 1000L / Stopwatch.Frequency;
    }
}

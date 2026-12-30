using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.Core
{
    /// <summary>
    /// HY1-HY3: the mod Hydra (<c>com.minec.Hydra</c>) adds the drone FQ-102, which rockets lift from a hangar, a helipad or a destroyer. It
    /// never taxis: its pilot starts in the combat state while the drone still stands on its sled, and stays there for up to 24 s.
    /// Found by its component, not by the name of the aircraft. The lookup runs in a mission, when every plugin has loaded.
    /// </summary>
    internal static class HydraCompat
    {
        private const string BoosterType = "Hydra.AircraftLaunchBooster";

        private static readonly Dictionary<AircraftDefinition, bool> Launched = new Dictionary<AircraftDefinition, bool>();

        private static bool _resolved;
        private static bool _announced;
        private static Type _booster;
        private static Func<Aircraft, bool> _onSled;

        public static void ResetScene()
        {
            Launched.Clear();
            _announced = false;
        }

        /// <summary>The type takes off with rockets from where it appears: no taxiway, no runway.</summary>
        public static bool RocketLaunched(AircraftDefinition def)
        {
            if (def == null || !Installed())
            {
                return false;
            }
            if (!Launched.TryGetValue(def, out bool rockets))
            {
                rockets = def.unitPrefab != null && def.unitPrefab.GetComponentInChildren(_booster, true) != null;
                Launched[def] = rockets;
            }
            return rockets;
        }

        /// <summary>The launch rockets are still attached: the drone waits for them or is lifted by them.</summary>
        public static bool OnSled(Aircraft aircraft)
        {
            return aircraft != null && Installed() && _onSled != null && _onSled(aircraft);
        }

        private static bool Installed()
        {
            if (!_resolved)
            {
                _resolved = true;
                Resolve();
            }
            if (_booster != null && !_announced)
            {
                _announced = true;
                ModLog.Always("The mod Hydra runs: its drones need no runway" + (_onSled != null ? "." : "; its launch sled cannot be read."));
                var e = TraceEvent.Of(Subsystem.Core, TraceKind.Config);
                e.A = "Hydra";
                e.B = _onSled != null ? "sled" : "no_sled";
                TraceLog.Emit(ref e, null);
            }
            return _booster != null;
        }

        private static void Resolve()
        {
            try
            {
                foreach (BepInEx.PluginInfo info in BepInEx.Bootstrap.Chainloader.PluginInfos.Values)
                {
                    Type type = info != null && info.Instance != null ? info.Instance.GetType().Assembly.GetType(BoosterType) : null;
                    if (type == null || !typeof(Component).IsAssignableFrom(type))
                    {
                        continue;
                    }
                    _booster = type;
                    var method = AccessTools.Method(type, "IsSledAttached", new[] { typeof(Aircraft) });
                    if (method != null && method.IsStatic && method.ReturnType == typeof(bool))
                    {
                        _onSled = AccessTools.MethodDelegate<Func<Aircraft, bool>>(method);
                    }
                    return;
                }
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Core, "HydraCompat: " + e.GetType().Name + ": " + e.Message);
            }
        }
    }
}

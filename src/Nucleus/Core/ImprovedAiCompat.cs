using System;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;

namespace Nucleus.Core
{
    /// <summary>
    /// IA4, IA5: the mod Improved AI drives ground vehicles to ammunition, so this mod leaves that to it while it runs. In the air it is the
    /// other way round: Improved AI finds this mod and steps back (its <c>Features/NucleusCompat.cs</c>).
    /// No BepInDependency: the lookup runs in a mission, when every plugin has loaded, and two mods naming each other would be a cycle.
    /// </summary>
    internal static class ImprovedAiCompat
    {
        public const string Guid = "com.leech.improvedai";

        private static readonly AccessTools.FieldRef<GroundVehicle, bool> NavigateRef = BuildNavigateRef();

        private static bool _resolved;
        private static bool _installed;
        private static bool _announced;
        private static string _version = "";

        /// <summary>Its master switch, read live; null (a version without it) counts as on.</summary>
        private static ConfigEntry<bool> _enabled;

        /// <summary>Improved AI runs and sends vehicles to ammunition.</summary>
        public static bool OwnsGroundRearm
        {
            get
            {
                if (!_resolved)
                {
                    Resolve();
                }
                bool owns = _installed && (_enabled == null || _enabled.Value);
                if (owns && !_announced)
                {
                    _announced = true;
                    ModLog.Always("Improved AI " + _version + " runs: it sends ground vehicles to ammunition, this mod does not.");
                    var e = TraceEvent.Of(Subsystem.Core, TraceKind.Config);
                    e.A = "ImprovedAi";
                    e.B = "ground_rearm";
                    TraceLog.Emit(ref e, null);
                }
                return owns;
            }
        }

        public static void ResetScene() => _announced = false;

        /// <summary>
        /// Improved AI drives this vehicle to ammunition: it asked for some, and the game's own way to the objectives is switched off
        /// (Improved AI does that for a trip and gives it back at the end).
        /// </summary>
        public static bool IsOnRearmTrip(GroundVehicle vehicle)
        {
            return OwnsGroundRearm && NavigateRef != null && vehicle.HasRequestedRearm && !NavigateRef(vehicle);
        }

        private static void Resolve()
        {
            if (!Chainloader.PluginInfos.TryGetValue(Guid, out BepInEx.PluginInfo info) || info == null)
            {
                _resolved = true;
                return;
            }
            if (info.Instance == null)
            {
                return; // not started yet
            }
            _resolved = true;
            _installed = true;
            _version = info.Metadata.Version.ToString();
            info.Instance.Config.TryGetEntry("1. General", "Enabled", out _enabled);
        }

        private static AccessTools.FieldRef<GroundVehicle, bool> BuildNavigateRef()
        {
            try
            {
                return AccessTools.Field(typeof(GroundVehicle), "navigateToObjectives") != null
                    ? AccessTools.FieldRefAccess<GroundVehicle, bool>("navigateToObjectives")
                    : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}

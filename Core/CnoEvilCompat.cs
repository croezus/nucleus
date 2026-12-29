using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Compat;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.Core
{
    internal enum CnoEvilMode
    {
        /// <summary>The CNO-EVIL profile while that mod runs.</summary>
        Auto,
        /// <summary>The vanilla numbers and rules, whatever is installed.</summary>
        Off,
    }

    /// <summary>
    /// CE1–CE4: finds the mod CNO-EVIL (radar, seeker and countermeasure physics), follows its live switch (F10, or the host's setting) and puts
    /// <see cref="BalanceProfile.CnoEvil"/> in force while it runs. Its members are looked up one by one: a missing one switches off only the
    /// part that needs it. Without the mod nothing here changes the behaviour.
    /// </summary>
    internal static class CnoEvilCompat
    {
        public const string Guid = "com.cnoevil.nuclearoption.overhaul";
        private const float CheckSeconds = 0.5f;

        /// <summary>Into a mission by then the trace is open: the profile is written there once per mission.</summary>
        private const float AnnounceAfterSeconds = 5f;

        public static ConfigEntry<CnoEvilMode> Mode;

        private static bool _resolved;
        private static float _nextCheckAt;
        private static bool _announced;
        private static string _version = "";

        private static Func<bool> _isModActive;
        private static Func<Unit, bool> _appliesTo;
        private static Func<FactionHQ, Unit, Unit, WeaponInfo, bool> _meetsDoctrine;
        private static Func<Countermeasure, bool> _isDecoy;
        private static Func<bool> _chaffUsable;
        private static Func<bool> _decoyUsable;
        private static Func<Aircraft, bool> _holdsRadarOff;
        private static ConfigEntry<bool> _homeOnJam;
        private static ConfigEntry<bool> _radarShutdown;

        /// <summary>The plugin is loaded, also while it is switched off: its chaff stations are on the aircraft then too.</summary>
        public static bool Installed { get; private set; }

        /// <summary>The CNO-EVIL profile is in force.</summary>
        public static bool Active { get; private set; }

        /// <summary>CNO-EVIL switches the radars of AI aircraft off against anti-radiation missiles itself.</summary>
        public static bool OwnsArmSilence => Active && _radarShutdown != null && _radarShutdown.Value;

        /// <summary>
        /// CE3: CNO-EVIL holds this radar off against an anti-radiation missile and switches it on again itself. False with a version
        /// that cannot tell (before <c>RadarEmcon.IsHeldOff</c>).
        /// </summary>
        public static bool HoldsRadarOff(Aircraft a)
        {
            if (!Active || _holdsRadarOff == null)
            {
                return false;
            }
            try
            {
                return _holdsRadarOff(a);
            }
            catch (Exception e)
            {
                PatchGuard.Report("CnoEvilCompat.HoldsRadarOff", e, a);
                return false;
            }
        }

        /// <summary>Every radar missile homes on jamming (its default).</summary>
        public static bool HomesOnJam => _homeOnJam == null || _homeOnJam.Value;

        public static bool ChaffUsable => Active && (_chaffUsable == null || _chaffUsable());

        public static bool DecoyUsable => Active && _isDecoy != null && _decoyUsable != null && _decoyUsable();

        public static void Bind(ConfigFile cfg)
        {
            Mode = cfg.Bind("Compat.CnoEvil", "Mode", CnoEvilMode.Auto,
                "Auto: while the mod CNO-EVIL runs, bots use launch ranges, ECM / chaff rules and radar horizons tuned for its physics. Off: always the vanilla numbers.");
        }

        public static void ResetScene()
        {
            _nextCheckAt = 0f;
            _announced = false;
        }

        public static void Tick()
        {
            if (Time.unscaledTime < _nextCheckAt)
            {
                return;
            }
            _nextCheckAt = Time.unscaledTime + CheckSeconds;
            if (!_resolved)
            {
                _resolved = true;
                Resolve();
            }
            if (!Installed)
            {
                return;
            }
            bool active = Mode.Value == CnoEvilMode.Auto && _isModActive != null && _isModActive();
            if (active != Active)
            {
                Active = active;
                BalanceProfile.Current = active ? BalanceProfile.CnoEvil : BalanceProfile.Vanilla;
                ModLog.Always("Balance profile: " + BalanceProfile.Current.Name + " (CNO-EVIL " + _version + (active ? " runs)" : " is off)"));
                AI.Risk.RiskMap.OnProfileChanged();
                _announced = false;
            }
            if (!_announced && Time.timeSinceLevelLoad > AnnounceAfterSeconds)
            {
                _announced = true;
                var e = TraceEvent.Of(Subsystem.Core, TraceKind.Config);
                e.A = "BalanceProfile";
                e.B = BalanceProfile.Current.Name;
                TraceLog.Emit(ref e, null);
            }
        }

        /// <summary>False when the launch doctrine of CNO-EVIL refuses this shot: no or poor faction track, or no illumination.</summary>
        public static bool MayLaunch(Aircraft shooter, Unit target, WeaponInfo weapon)
        {
            if (!Active || _meetsDoctrine == null || _appliesTo == null)
            {
                return true;
            }
            try
            {
                return !_appliesTo(shooter) || _meetsDoctrine(shooter.NetworkHQ, shooter, target, weapon);
            }
            catch (Exception e)
            {
                PatchGuard.Report("CnoEvilCompat.MayLaunch", e, shooter);
                return true;
            }
        }

        public static bool IsDecoy(Countermeasure countermeasure) => _isDecoy != null && _isDecoy(countermeasure);

        private static void Resolve()
        {
            if (!Chainloader.PluginInfos.TryGetValue(Guid, out BepInEx.PluginInfo info) || info == null || info.Instance == null)
            {
                return;
            }
            Installed = true;
            _version = info.Metadata.Version.ToString();
            Assembly mod = info.Instance.GetType().Assembly;
            var missing = new List<string>();
            Type config = mod.GetType("CnoEvil.Config.CnoEvilConfig");
            Type doctrine = mod.GetType("CnoEvil.Patches.AIDoctrine");
            Type chaff = mod.GetType("CnoEvil.Core.ChaffDispenserSetup");
            Type decoy = mod.GetType("CnoEvil.Core.DecoyDispenserSetup");
            _isModActive = Getter(config, "IsModActive", missing);
            _appliesTo = Method<Func<Unit, bool>>(doctrine, "AppliesTo", missing);
            _meetsDoctrine = Method<Func<FactionHQ, Unit, Unit, WeaponInfo, bool>>(doctrine, "MeetsLaunchDoctrine", missing);
            _isDecoy = Method<Func<Countermeasure, bool>>(decoy, "IsDecoyEjector", missing);
            _holdsRadarOff = Method<Func<Aircraft, bool>>(mod.GetType("CnoEvil.Core.RadarEmcon"), "IsHeldOff", missing);
            _chaffUsable = Getter(chaff, "Usable", missing);
            _decoyUsable = Getter(decoy, "Usable", missing);
            _homeOnJam = Switch(config, "HOJEnabled", missing);
            _radarShutdown = Switch(config, "AIRadarShutdownEnabled", missing);
            ModLog.Always("CNO-EVIL " + _version + " found, Compat.CnoEvil.Mode = " + Mode.Value);
            if (missing.Count > 0)
            {
                ModLog.Warn(Subsystem.Core, "CNO-EVIL " + _version + " has no " + string.Join(", ", missing.ToArray())
                    + (_isModActive == null ? ": the vanilla profile stays." : ": those parts of its profile stay vanilla."));
            }
        }

        private static T Method<T>(Type type, string name, List<string> missing) where T : Delegate
        {
            MethodInfo wanted = typeof(T).GetMethod("Invoke");
            MethodInfo m = type != null
                ? AccessTools.Method(type, name, Array.ConvertAll(wanted.GetParameters(), p => p.ParameterType))
                : null;
            var d = m != null && m.IsStatic ? Delegate.CreateDelegate(typeof(T), m, false) as T : null;
            if (d == null)
            {
                missing.Add(name);
            }
            return d;
        }

        private static Func<bool> Getter(Type type, string name, List<string> missing)
        {
            MethodInfo m = type != null ? AccessTools.PropertyGetter(type, name) : null;
            var d = m != null && m.IsStatic ? Delegate.CreateDelegate(typeof(Func<bool>), m, false) as Func<bool> : null;
            if (d == null)
            {
                missing.Add((type != null ? type.Name + "." : "") + name);
            }
            return d;
        }

        private static ConfigEntry<bool> Switch(Type type, string name, List<string> missing)
        {
            FieldInfo f = type != null ? AccessTools.Field(type, name) : null;
            var entry = f != null && f.IsStatic ? f.GetValue(null) as ConfigEntry<bool> : null;
            if (entry == null)
            {
                missing.Add(name);
            }
            return entry;
        }
    }
}

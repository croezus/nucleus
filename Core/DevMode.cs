using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Dev;
using Nucleus.Pure.Diagnostics;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Nucleus.Core
{
    /// <summary>
    /// Applies the developer command-line arguments (<see cref="DevArgs"/>) for unattended test runs. Does nothing without them.
    /// Config overrides live in memory only: the cfg file is not saved while they are in force.
    /// </summary>
    internal static class DevMode
    {
        private static DevArgs _args = new DevArgs();
        private static QuitRule _quit;
        private static bool _quitting;
        private static bool _scaleLogged;
        private static bool _limitSet;
        private static string _fileTag;
        private static float _realStart = -1f;
        private static float _missionStart;
        private static int _frames;

        public static bool Active => _args.Any;

        /// <summary>
        /// "-p&lt;process id&gt;" when the game was started with any <c>-nucleus*</c> argument, else "". Parallel unattended runs
        /// start in the same second, so their log and trace file names need it; the runner finds a run's trace by it.
        /// </summary>
        public static string FileTag
        {
            get
            {
                if (_fileTag == null)
                {
                    try
                    {
                        _fileTag = DevArgs.Present(Environment.GetCommandLineArgs())
                            ? "-p" + System.Diagnostics.Process.GetCurrentProcess().Id
                            : "";
                    }
                    catch (Exception)
                    {
                        _fileTag = "";
                    }
                }
                return _fileTag;
            }
        }

        /// <summary>After all config entries are bound, before the plugin reads them.</summary>
        public static void Init(ConfigFile cfg)
        {
            try
            {
                _args = DevArgs.Parse(Environment.GetCommandLineArgs());
            }
            catch (Exception e)
            {
                ModLog.Error(Subsystem.Core, "Dev arguments unreadable: " + e.Message);
                _args = new DevArgs();
                return;
            }
            foreach (string error in _args.Errors)
            {
                ModLog.Warn(Subsystem.Core, "Dev argument ignored: " + error);
            }
            if (!_args.Any)
            {
                return;
            }
            if (_args.Sets.Count > 0)
            {
                // Overrides are for this process only; never write them into the user's cfg.
                cfg.SaveOnConfigSet = false;
            }
            foreach (ConfigOverride o in _args.Sets)
            {
                var def = new ConfigDefinition(o.Section, o.Key);
                if (!cfg.ContainsKey(def))
                {
                    ModLog.Warn(Subsystem.Core, "Dev override for an unknown config key ignored: " + o);
                    continue;
                }
                try
                {
                    cfg[def].SetSerializedValue(o.Value);
                    ModLog.Always("Dev override: " + o.Section + "." + o.Key + " = " + cfg[def].GetSerializedValue() + " (not saved)");
                }
                catch (Exception e)
                {
                    ModLog.Warn(Subsystem.Core, "Dev override " + o + " failed: " + e.Message);
                }
            }
            ResetScene();
            ModLog.Always("Dev mode: time scale " + (_args.TimeScale > 0f ? _args.TimeScale.ToString("0.##") : "unchanged")
                + ", quit after " + (_args.QuitAfter > 0f ? _args.QuitAfter + " s" : "-")
                + ", quit when decided " + (_args.QuitWhenDecided > 0f ? _args.QuitWhenDecided + " s" : "-")
                + ", quit when done " + (_args.QuitWhenDone > 0f ? _args.QuitWhenDone + " s" : "-"));
        }

        public static void ResetScene()
        {
            _quit = _args.QuitAfter > 0f || _args.QuitWhenDecided > 0f || _args.QuitWhenDone > 0f
                ? new QuitRule(_args.QuitAfter, _args.QuitWhenDecided, _args.QuitWhenDone) : null;
            _scaleLogged = false;
            _limitSet = false;
            _ejected.Clear();
            _damaged.Clear();
            _stols.Clear();
            _orders = NoOrders;
            _stolsLeft = 0;
            NoEject.Clear();
            _realStart = -1f;
            _frames = 0;
        }

        /// <summary>A subsystem reports the test scenario decided (<c>-nucleusQuitWhenDone</c>); a no-op in normal play.</summary>
        public static void Done(string why)
        {
            if (_quit != null && !_quitting)
            {
                if (_args.QuitWhenDone > 0f)
                {
                    ModLog.Always("Dev mode: scenario done (" + why + ") at mission time " + Time.timeSinceLevelLoad.ToString("0.0") + " s");
                }
                _quit.Done(Time.timeSinceLevelLoad, why);
            }
        }

        /// <summary>Once per frame (LateUpdate), only while a session (mission with bots) runs.</summary>
        public static void Tick()
        {
            if (_quitting || !Session.Started || (!_args.Any && _orders.Count == 0))
            {
                return;
            }
            bool first = _realStart < 0f;
            if (first)
            {
                _realStart = Time.realtimeSinceStartup;
                _missionStart = Time.timeSinceLevelLoad;
            }
            Stols();
            if (!_args.Any)
            {
                return; // a practice mission from the menu: only its landing orders
            }
            if (first)
            {
                ModLog.Always("Dev mode: target frame rate " + Application.targetFrameRate + ", fixed step " + Time.fixedDeltaTime.ToString("0.###")
                    + " s, max step " + Time.maximumDeltaTime.ToString("0.###") + " s");
            }
            _frames++;
            SetAiLimit();
            Ejects();
            Damages();
            float scale = _args.TimeScale;
            // timeScale 0 is the game's pause; leave it alone.
            if (scale > 0f && Time.timeScale > 0f && Mathf.Abs(Time.timeScale - scale) > 0.001f)
            {
                Time.timeScale = scale;
                if (!_scaleLogged)
                {
                    _scaleLogged = true;
                    ModLog.Always("Dev mode: Time.timeScale = " + scale.ToString("0.##"));
                }
            }
            if (_quit != null && _quit.Update(Time.timeSinceLevelLoad, SidesWithBots()))
            {
                _quitting = true;
                float real = Time.realtimeSinceStartup - _realStart;
                float mission = Time.timeSinceLevelLoad - _missionStart;
                ModLog.Always("Dev mode: quitting (" + _quit.Reason + ") at mission time " + Time.timeSinceLevelLoad.ToString("0.0") + " s; "
                    + mission.ToString("0") + " s of mission in " + real.ToString("0") + " s real = x" + (real > 0f ? mission / real : 0f).ToString("0.00")
                    + " (asked x" + (scale > 0f ? scale : 1f).ToString("0.##") + "), " + (real > 0f ? _frames / real : 0f).ToString("0") + " fps, "
                    + (_frames > 0 ? mission / _frames : 0f).ToString("0.000") + " s of game time per frame");
                Session.End(); // flush the trace before the process goes
                Application.Quit();
            }
        }

        /// <summary><c>-nucleusAiLimit N</c>: the built-in missions allow 4–6 AI aircraft per side, the players' matches 16.</summary>
        private static void SetAiLimit()
        {
            if (_limitSet || _args.AiLimit <= 0)
            {
                return;
            }
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq != null)
                {
                    ModLog.Always("Dev mode: AI aircraft limit of " + hq.name + " " + hq.AIAircraftLimit + " -> " + _args.AiLimit);
                    hq.AIAircraftLimit = _args.AiLimit;
                    _limitSet = true;
                }
            }
        }

        private static readonly HashSet<string> _ejected = new HashSet<string>();

        /// <summary><c>-nucleusEject Name@S</c>: the named AI aircraft starts vanilla's ejection sequence (server).</summary>
        private static void Ejects()
        {
            if (_args.Ejects.Count == 0)
            {
                return;
            }
            float t = Time.timeSinceLevelLoad - _missionStart;
            foreach (KeyValuePair<string, float> e in _args.Ejects)
            {
                if (t < e.Value || _ejected.Contains(e.Key))
                {
                    continue;
                }
                _ejected.Add(e.Key);
                Aircraft target = FindBot(e.Key);
                if (target == null)
                {
                    ModLog.Warn(Subsystem.Core, "Dev eject: no live AI aircraft named '" + e.Key + "'.");
                    continue;
                }
                try
                {
                    target.StartEjectionSequence();
                    ModLog.Always("Dev mode: " + e.Key + " ejects at mission time " + Time.timeSinceLevelLoad.ToString("0.0") + " s.");
                }
                catch (Exception ex)
                {
                    ModLog.Warn(Subsystem.Core, "Dev eject of " + e.Key + " failed: " + ex.GetType().Name + " " + ex.Message);
                }
            }
        }

        private static readonly HashSet<string> _stols = new HashSet<string>();
        private static int _stolsLeft;
        private static readonly List<StolOrder> NoOrders = new List<StolOrder>();
        private static List<StolOrder> _orders = NoOrders;

        /// <summary>Only missions of <c>make_missions.py</c> may give orders; its MARKER.</summary>
        private const string TestMissionMarker = "[Nucleus test]";
        private const string FlipMission = "NUC_OverShoulder";

        /// <summary>V59: the mission to practise against the shot over the shoulder is running: the bot takes every chance.</summary>
        public static bool FlipPractice { get; private set; }

        /// <summary>
        /// Session start: the landing orders of the command line, or else those of <c>stol.txt</c> next to the mission, so that a practice
        /// mission started from the menu flies the same as an unattended run (server).
        /// </summary>
        public static void LoadMissionOrders(string mission)
        {
            _orders = _args.Stols;
            FlipPractice = false;
            try
            {
                FlipPractice = mission == FlipMission
                    && (MissionManager.CurrentMission?.missionSettings?.description ?? "").StartsWith(TestMissionMarker, StringComparison.Ordinal);
                if (_orders.Count == 0 && !Net.NetRole.IsPureClient && !string.IsNullOrEmpty(mission)
                    && (MissionManager.CurrentMission?.missionSettings?.description ?? "").StartsWith(TestMissionMarker, StringComparison.Ordinal))
                {
                    string path = Path.Combine(MissionGroup.UserGroup.GetFolder(mission), "stol.txt");
                    if (File.Exists(path))
                    {
                        var errors = new List<string>();
                        _orders = StolOrder.ParseLines(File.ReadAllText(path), errors);
                        ModLog.Always("Mission orders: " + _orders.Count + " landings from stol.txt");
                        if (errors.Count > 0)
                        {
                            ModLog.Warn(Subsystem.Core, "Mission orders: " + errors.Count + " unreadable lines, first '" + errors[0] + "'");
                        }
                    }
                }
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Core, "Mission orders unreadable: " + e.GetType().Name + " " + e.Message);
            }
            _stolsLeft = _orders.Count;
        }

        /// <summary><c>-nucleusStol</c> or <c>stol.txt</c>: the named transport lands on its strip, whatever it was doing (server).</summary>
        private static void Stols()
        {
            if (_stols.Count >= _orders.Count || Time.timeSinceLevelLoad - _missionStart < 1f)
            {
                return;
            }
            foreach (StolOrder o in _orders)
            {
                if (!_stols.Add(o.Name))
                {
                    continue;
                }
                Aircraft target = FindBot(o.Name);
                StolOrder order = o;
                if (target != null && o.Get("find", 0f) > 0f)
                {
                    // The game looks for the strip itself: 1 = for a delivery, 2 = a hilltop first.
                    if (AI.Logistics.FieldStrips.TryGet(target.NetworkHQ, new Pure.Risk.XZ(o.X, o.Z), o.Get("find", 0f) > 1f, out Pure.Logistics.StolSite site, out bool pending))
                    {
                        order = AI.Hosting.FieldStolState.OrderFor(in site, o.Name);
                    }
                    else if (pending || !AI.Terrain.TerrainMap.IsReady)
                    {
                        _stols.Remove(o.Name); // asked again next frame
                        continue;
                    }
                    else
                    {
                        target = null;
                    }
                }
                if (target == null || !AI.Hosting.FieldStolState.Start(BotRegistry.Get(target), target.pilots[0], order))
                {
                    ModLog.Warn(Subsystem.Core, "Dev landing: no live AI aircraft named '" + o.Name + "', or no ground there.");
                    StolDone();
                }
            }
        }

        /// <summary>Ordered landings: detailed trace and log.</summary>
        public static bool StolRun => _orders.Count > 0;

        /// <summary>One of the ordered landings is over; the run ends with the last.</summary>
        public static void StolDone()
        {
            if (_orders.Count > 0 && --_stolsLeft == 0)
            {
                Done("field landings");
            }
        }

        private static Aircraft FindBot(string name)
        {
            IReadOnlyList<BotState> all = BotRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                Aircraft a = all[i].Aircraft;
                if (a != null && !a.disabled && a.SavedUnit != null && a.SavedUnit.UniqueName == name)
                {
                    return a;
                }
            }
            return null;
        }

        /// <summary>Share of parts <c>-nucleusDamage</c> breaks off: over vanilla's ejection limit (12 %), far below a wreck (50 %).</summary>
        private const float DamageShare = 0.15f;

        private static readonly HashSet<string> _damaged = new HashSet<string>();

        /// <summary>Aircraft damaged by <c>-nucleusDamage</c>: their pilots stay in (<c>DevNoEjectPatch</c>).</summary>
        internal static readonly HashSet<Aircraft> NoEject = new HashSet<Aircraft>();

        internal static bool WantsDamage => _args.Damages.Count > 0;

        /// <summary><c>-nucleusDamage Name@S</c>: breaks the lightest outer parts of the named AI aircraft off (server).</summary>
        private static void Damages()
        {
            float t = Time.timeSinceLevelLoad - _missionStart;
            foreach (KeyValuePair<string, float> e in _args.Damages)
            {
                if (t < e.Value || !_damaged.Add(e.Key))
                {
                    continue;
                }
                Aircraft target = FindBot(e.Key);
                if (target == null)
                {
                    ModLog.Warn(Subsystem.Core, "Dev damage: no live AI aircraft named '" + e.Key + "'.");
                    continue;
                }
                try
                {
                    NoEject.Add(target);
                    ModLog.Always("Dev mode: " + e.Key + " loses " + BreakOuterParts(target) + " at mission time " + Time.timeSinceLevelLoad.ToString("0.0") + " s.");
                }
                catch (Exception ex)
                {
                    ModLog.Warn(Subsystem.Core, "Dev damage of " + e.Key + " failed: " + ex.GetType().Name + " " + ex.Message);
                }
            }
        }

        private static string BreakOuterParts(Aircraft aircraft)
        {
            int total = 0;
            var outer = new List<UnitPart>();
            foreach (UnitPart part in aircraft.GetAllParts())
            {
                total++;
                if (part != null && part.GetComponentsInChildren<UnitPart>().Length == 1) // no part hangs on it
                {
                    outer.Add(part);
                }
            }
            outer.Sort((a, b) => a.GetMass().CompareTo(b.GetMass()));
            int wanted = Mathf.CeilToInt(total * DamageShare);
            var names = new List<string>();
            for (int i = 0; i < outer.Count && names.Count < wanted; i++)
            {
                Vector3 at = outer[i].transform.position;
                outer[i].Break(aircraft.rb.GetPointVelocity(at), at - aircraft.transform.position);
                names.Add(outer[i].name);
            }
            return names.Count + " of " + total + " parts (" + string.Join(", ", names) + ")";
        }

        private static readonly HashSet<string> Sides = new HashSet<string>();

        private static int SidesWithBots()
        {
            Sides.Clear();
            IReadOnlyList<BotState> all = BotRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                Sides.Add(all[i].Faction ?? "none");
            }
            return Sides.Count;
        }
    }
}

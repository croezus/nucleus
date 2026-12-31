using System;
using System.Collections.Generic;
using System.IO;
using Nucleus.Components;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.Core.Diagnostics
{
    /// <summary>
    /// Decision trace facade (ROADMAP phase 1 "Diagnostics" §3). <see cref="Emit"/> is allocation-free:
    /// it stamps time and unit, applies the config filters and queues the struct for the writer thread.
    /// </summary>
    internal static class TraceLog
    {
        private static readonly bool[] SubsystemAllowed = new bool[Subsystems.Count];
        private static readonly HashSet<uint> BotIds = new HashSet<uint>();
        private static TraceWriter _writer;
        private static bool _sessionOpen;
        private static bool _selectedOnly;
        private static string _faction;
        private static double _lastTime;

        public static TraceWriter Writer => _writer;

        public static string Directory { get; private set; }

        /// <summary>Folder of one match (<see cref="Session.FileStem"/>): trace, text log, audit report, risk dumps. Not created here.</summary>
        public static string MatchDirectory(string fileStem) => Path.Combine(Directory, fileStem);

        public static bool SessionOpen => _sessionOpen;

        /// <summary>
        /// Mission time for stamps: <c>Time.timeSinceLevelLoad</c>, but never earlier than the last stamp of the open session.
        /// The session is closed from <c>sceneLoaded</c>, when the clock has already restarted for the next scene.
        /// </summary>
        public static double MissionTime => _sessionOpen ? Math.Max(Time.timeSinceLevelLoad, _lastTime) : Time.timeSinceLevelLoad;

        public static void Init()
        {
            Directory = ModFolder.Sub("logs");
            _writer = new TraceWriter(Directory, 16384,
                NucleusConfig.TraceMaxFileMb.Value * 1024L * 1024L, NucleusConfig.TraceMaxFiles.Value);
            ReloadFilters();
            NucleusConfig.TraceSubsystems.SettingChanged += OnFilterChanged;
            NucleusConfig.TraceFaction.SettingChanged += OnFilterChanged;
            NucleusConfig.TraceBots.SettingChanged += OnFilterChanged;
            NucleusConfig.TraceMaxFileMb.SettingChanged += OnFilterChanged;
            NucleusConfig.TraceMaxFiles.SettingChanged += OnFilterChanged;
        }

        public static void Shutdown()
        {
            EndSession();
            NucleusConfig.TraceSubsystems.SettingChanged -= OnFilterChanged;
            NucleusConfig.TraceFaction.SettingChanged -= OnFilterChanged;
            NucleusConfig.TraceBots.SettingChanged -= OnFilterChanged;
            NucleusConfig.TraceMaxFileMb.SettingChanged -= OnFilterChanged;
            NucleusConfig.TraceMaxFiles.SettingChanged -= OnFilterChanged;
            _writer?.Dispose();
            _writer = null;
        }

        public static void BeginSession(string fileStem, string headerJson)
        {
            if (_writer == null)
            {
                return;
            }
            EndSession();
            _lastTime = 0;
            var e = new TraceEvent { Kind = TraceKind.SessionStart, A = fileStem, Raw = headerJson };
            _writer.Enqueue(in e);
            _writer.Kick();
            _sessionOpen = true;
        }

        public static void EndSession()
        {
            if (_writer == null || !_sessionOpen)
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.SessionEnd);
            Stamp(ref e);
            _writer.Enqueue(in e);
            _writer.Kick();
            _sessionOpen = false;
        }

        /// <summary>Stamps time / frame / unit, remembers the event for the overlay and queues it if the filters pass.</summary>
        public static void Emit(ref TraceEvent e, BotState bot, bool keepTime = false)
        {
            if (!keepTime)
            {
                Stamp(ref e);
            }
            else
            {
                e.Frame = Time.frameCount;
            }
            if (bot != null)
            {
                e.UnitId = bot.Id;
                e.UnitType = bot.Type;
                e.Faction = bot.Faction;
                if (e.Kind == TraceKind.GroundAvoid)
                {
                    bot.Scorecard.GroundAvoidCount++;
                }
                if (IsRecentWorthy(in e))
                {
                    bot.Recent.Add(in e);
                }
                AuditSession.OnBotEvent(bot, in e);
            }
            if (e.Kind > TraceKind.SessionEnd && e.Kind != TraceKind.Sample && e.Kind != TraceKind.Log && e.Kind != TraceKind.Config
                && NucleusConfig.LogMirrorTraceToText != null && NucleusConfig.LogMirrorTraceToText.Value
                && ModLog.IsEnabled(e.Sub, LogThreshold.Debug))
            {
                // Opt-in mirror into *_nucleus.log (off by default to keep text logs small).
                ModLog.Event(in e);
            }
            if (_writer == null || !_sessionOpen || !NucleusConfig.TraceEnabled.Value || !Passes(in e, bot))
            {
                return;
            }
            if (NucleusConfig.TraceProfile != null && !TraceEventFilter.Allows(NucleusConfig.TraceProfile.Value, e.Kind))
            {
                return;
            }
            _writer.Enqueue(in e);
        }

        private static bool IsRecentWorthy(in TraceEvent e)
        {
            switch (e.Kind)
            {
                case TraceKind.Sample:
                case TraceKind.See:
                case TraceKind.Lost:
                case TraceKind.Memory:
                case TraceKind.Visual:
                case TraceKind.Gaze:
                case TraceKind.BrainFight:
                case TraceKind.BrainAim:
                case TraceKind.BrainRoll:
                case TraceKind.Power:
                    return false;
                case TraceKind.GroundAvoid:
                    return string.Equals(e.A, "on", StringComparison.Ordinal);
                default:
                    return true;
            }
        }

        private static void Stamp(ref TraceEvent e)
        {
            e.Time = MissionTime;
            e.Frame = Time.frameCount;
            _lastTime = e.Time;
        }

        private static bool Passes(in TraceEvent e, BotState bot)
        {
            int sub = (int)e.Sub;
            if (sub < SubsystemAllowed.Length && !SubsystemAllowed[sub])
            {
                return false;
            }
            if (bot == null)
            {
                if (_faction != null && e.Faction != null && !string.Equals(_faction, e.Faction, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                return true;
            }
            if (_faction != null && !string.Equals(_faction, bot.Faction, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (_selectedOnly && bot.Id != DebugOverlay.SelectedId)
            {
                return false;
            }
            return BotIds.Count == 0 || BotIds.Contains(bot.Id);
        }

        private static void OnFilterChanged(object sender, EventArgs args) => ReloadFilters();

        private static void ReloadFilters()
        {
            string subs = NucleusConfig.TraceSubsystems.Value?.Trim() ?? "";
            for (int i = 0; i < SubsystemAllowed.Length; i++)
            {
                SubsystemAllowed[i] = subs.Length == 0;
            }
            foreach (string part in subs.Split(','))
            {
                string name = part.Trim();
                for (int i = 0; name.Length > 0 && i < Subsystems.Names.Length; i++)
                {
                    if (string.Equals(Subsystems.Names[i], name, StringComparison.OrdinalIgnoreCase))
                    {
                        SubsystemAllowed[i] = true;
                    }
                }
            }

            string faction = NucleusConfig.TraceFaction.Value?.Trim();
            _faction = string.IsNullOrEmpty(faction) ? null : faction;

            BotIds.Clear();
            string bots = NucleusConfig.TraceBots.Value?.Trim() ?? "";
            _selectedOnly = string.Equals(bots, "selected", StringComparison.OrdinalIgnoreCase);
            if (!_selectedOnly)
            {
                foreach (string part in bots.Split(','))
                {
                    if (uint.TryParse(part.Trim(), out uint id))
                    {
                        BotIds.Add(id);
                    }
                }
            }

            if (_writer != null)
            {
                _writer.MaxFileBytes = NucleusConfig.TraceMaxFileMb.Value * 1024L * 1024L;
                _writer.MaxFiles = NucleusConfig.TraceMaxFiles.Value;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx.Logging;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.Core.Diagnostics
{
    /// <summary>
    /// The mod's text log. Every line passes the per-subsystem level (<c>[Log] &lt;Subsystem&gt;</c>) and the repeat collapsing, then goes to:
    /// <list type="bullet">
    /// <item>the Nucleus log file <c>BepInEx\Nucleus logs\logs\&lt;date&gt;_nucleus.log</c> (all levels, independent of BepInEx's filters);</item>
    /// <item>the open mission trace as a <c>log</c> event, so <c>trace.py timeline</c> shows it next to the decisions;</item>
    /// <item>the BepInEx log only at or above <c>Log.BepInExLevel</c> (default Warning), plus the startup lines.</item>
    /// </list>
    /// Main thread only. For events, not for per-frame values: those go to the trace (<see cref="TraceLog"/>).
    /// </summary>
    internal static class ModLog
    {
        public const string FileSuffix = "_nucleus";

        private static readonly LogDeduper Dedup = new LogDeduper(5);
        private static readonly List<LogDeduper.Repeat> Repeats = new List<LogDeduper.Repeat>();
        private static readonly string[] LevelNames = { "off", "error", "warning", "info", "debug" };
        private static readonly string[] LevelTags = { "OFF  ", "ERROR", "WARN ", "INFO ", "DEBUG" };
        private static readonly StringBuilder Sb = new StringBuilder(256);
        private static ManualLogSource _log;
        private static TextLogWriter _file;
        private static float _nextFlush;

        /// <summary>True while a line is being handed to BepInEx, so the Unity log capture ignores our own echo.</summary>
        [ThreadStatic] private static bool _emitting;

        public static bool Emitting => _emitting;

        /// <summary>Path of the Nucleus log file, or null if it is off.</summary>
        public static string FilePath { get; private set; }

        public static string FileError => _file?.LastError;

        public static void Init(ManualLogSource log)
        {
            _log = log;
        }

        /// <summary>Opens the log file. Call after the config is bound.</summary>
        public static void OpenFile()
        {
            if (_file != null || NucleusConfig.LogToFile == null || !NucleusConfig.LogToFile.Value)
            {
                return;
            }
            try
            {
                string directory = ModFolder.Sub("logs");
                string stem = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + DevMode.FileTag + FileSuffix;
                _file = new TextLogWriter(directory, stem, FileSuffix,
                    NucleusConfig.LogMaxFileMb.Value * 1024L * 1024L, NucleusConfig.LogMaxFiles.Value);
                FilePath = Path.Combine(directory, stem + ".log");
            }
            catch (Exception e)
            {
                _file = null;
                FilePath = null;
                _log?.LogError("Nucleus log file unavailable, BepInEx log only: " + e.Message);
            }
        }

        /// <summary>Writes everything queued and closes the file (plugin unload).</summary>
        public static void CloseFile()
        {
            TextLogWriter file = _file;
            _file = null;
            if (file == null)
            {
                return;
            }
            file.Dispose();
            if (file.LastError != null)
            {
                _log?.LogWarning("Nucleus log file: " + file.LastError);
            }
        }

        public static bool IsEnabled(Subsystem s, LogThreshold level)
        {
            return level != LogThreshold.Off && level <= NucleusConfig.LogLevel(s);
        }

        /// <summary>Always printed, to the BepInEx log too (startup, versions, patch counts).</summary>
        public static void Always(string message) => Emit(LogThreshold.Info, Subsystem.Core, message, toBepInEx: true, always: true);

        public static void Error(Subsystem s, string message) => Write(s, LogThreshold.Error, message, true);

        public static void Warn(Subsystem s, string message) => Write(s, LogThreshold.Warning, message, true);

        public static void Info(Subsystem s, string message) => Write(s, LogThreshold.Info, message, true);

        public static void Debug(Subsystem s, string message) => Write(s, LogThreshold.Debug, message, true);

        /// <summary>A Unity error copied by <see cref="UnityLogCapture"/>: file and trace only (BepInEx records Unity errors itself).</summary>
        public static void Unity(string message) => Write(Subsystem.Patches, LogThreshold.Error, message, false);

        /// <summary>
        /// A trace event as a Debug line (<see cref="TraceLog.Emit"/> calls this when the event's subsystem is at Debug).
        /// File and BepInEx only: the event itself is already in the trace. No repeat collapsing (events carry changing values).
        /// </summary>
        public static void Event(in TraceEvent e)
        {
            var sb = new StringBuilder(160);
            TraceText.AppendEvent(sb, in e);
            Emit(LogThreshold.Debug, e.Sub, sb.ToString(), toBepInEx: true, always: false, toTrace: false);
        }

        /// <summary>Prints the "repeated N times" summaries. Called once per frame.</summary>
        public static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _nextFlush)
            {
                return;
            }
            _nextFlush = now + 1f;
            Dedup.WindowSeconds = NucleusConfig.LogDedupSeconds?.Value ?? 5f;
            Repeats.Clear();
            Dedup.Flush(now, Repeats);
            foreach (LogDeduper.Repeat r in Repeats)
            {
                var level = (LogThreshold)(r.Tag & 0xFF);
                bool toBepInEx = (r.Tag & 0x100) != 0;
                var sub = (Subsystem)(r.Tag >> 16);
                // The dedup key carries the "[Subsystem] " prefix; Emit adds it again.
                string prefix = "[" + Subsystems.Name(sub) + "] ";
                string message = r.Message.StartsWith(prefix, StringComparison.Ordinal) ? r.Message.Substring(prefix.Length) : r.Message;
                Emit(level, sub, message + "  (repeated " + r.Count + " more times)", toBepInEx, always: false);
            }
        }

        public static void ResetScene() => Dedup.Clear();

        private static void Write(Subsystem s, LogThreshold level, string message, bool toBepInEx)
        {
            if (!IsEnabled(s, level))
            {
                return;
            }
            // Tag packs the level, the BepInEx flag and the subsystem, so a "repeated" summary goes where the line went.
            int tag = (int)level | (toBepInEx ? 0x100 : 0) | ((int)s << 16);
            if (!Dedup.ShouldLog("[" + Subsystems.Name(s) + "] " + message, tag, Time.realtimeSinceStartup))
            {
                return;
            }
            Emit(level, s, message, toBepInEx, always: false);
        }

        private static void Emit(LogThreshold level, Subsystem s, string message, bool toBepInEx, bool always, bool toTrace = true)
        {
            string tagged = "[" + Subsystems.Name(s) + "] " + message;
            WriteFile(level, tagged, always);
            if (toTrace)
            {
                WriteTrace(level, s, message);
            }
            if (!toBepInEx || _log == null)
            {
                return;
            }
            LogThreshold bepInEx = NucleusConfig.LogBepInExLevel?.Value ?? LogThreshold.Warning;
            if (!always && (bepInEx == LogThreshold.Off || level > bepInEx))
            {
                return;
            }
            _emitting = true;
            try
            {
                if (always)
                {
                    _log.LogMessage(message);
                    return;
                }
                switch (level)
                {
                    case LogThreshold.Error: _log.LogError(tagged); break;
                    case LogThreshold.Warning: _log.LogWarning(tagged); break;
                    case LogThreshold.Info: _log.LogInfo(tagged); break;
                    default: _log.LogDebug(tagged); break;
                }
            }
            finally
            {
                _emitting = false;
            }
        }

        /// <summary><c>20:30:01.123 t=45.20 INFO  [Tactics] message</c>; continuation lines are indented.</summary>
        private static void WriteFile(LogThreshold level, string tagged, bool always)
        {
            TextLogWriter file = _file;
            if (file == null)
            {
                return;
            }
            Sb.Clear();
            Sb.Append(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture));
            if (TraceLog.SessionOpen)
            {
                Sb.Append(" t=").Append(TraceLog.MissionTime.ToString("0.00", CultureInfo.InvariantCulture));
            }
            Sb.Append(' ').Append(always ? "MSG  " : LevelTags[(int)level]).Append(' ');
            int start = Sb.Length;
            Sb.Append(tagged);
            Sb.Replace("\r\n", "\n", start, Sb.Length - start);
            Sb.Replace("\n", "\n        ", start, Sb.Length - start);
            file.Enqueue(Sb.ToString());
            if (level <= LogThreshold.Warning || always)
            {
                file.Kick();
            }
        }

        private static void WriteTrace(LogThreshold level, Subsystem s, string message)
        {
            if (!TraceLog.SessionOpen)
            {
                return;
            }
            var e = TraceEvent.Of(s, TraceKind.Log);
            e.A = LevelNames[(int)level];
            e.B = message;
            TraceLog.Emit(ref e, null);
        }
    }
}

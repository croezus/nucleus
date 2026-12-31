using System;
using BepInEx.Configuration;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.Core
{
    /// <summary>
    /// BepInEx config (TECHSPEC §9). Values are read where they are used, so ConfigurationManager edits apply live
    /// unless the description says "restart".
    /// </summary>
    /// <summary>Which Unity errors <c>UnityLogCapture</c> copies into the Nucleus log.</summary>
    internal enum UnityErrorCapture
    {
        Off,
        Mod,
        All,
    }

    internal static class NucleusConfig
    {
        /// <summary>
        /// Default of the debug log levels, the trace and the flight recorder. On in public builds too while the first releases collect
        /// feedback. Players' saved values survive a change here: turning it off later needs a step in <see cref="ConfigMigrations"/>.
        /// </summary>
        private static readonly bool Diagnostics = true;

        public static ConfigFile File;

        // General
        public static ConfigEntry<bool> Enabled;
        public static ConfigEntry<int> RandomSeed;

        // Hosting
        public static ConfigEntry<bool> HostCombatState;

        // Log
        public static ConfigEntry<LogThreshold>[] LogLevels;
        public static ConfigEntry<float> LogDedupSeconds;
        public static ConfigEntry<LogThreshold> LogBepInExLevel;
        public static ConfigEntry<bool> LogToFile;
        public static ConfigEntry<int> LogMaxFileMb;
        public static ConfigEntry<int> LogMaxFiles;
        public static ConfigEntry<UnityErrorCapture> LogUnityErrors;
        public static ConfigEntry<bool> LogMirrorTraceToText;

        // Trace
        public static ConfigEntry<bool> TraceEnabled;
        public static ConfigEntry<TraceProfile> TraceProfile;
        public static ConfigEntry<bool> TracePlayers;
        public static ConfigEntry<float> PlayerFightHz;
        public static ConfigEntry<string> TraceSubsystems;
        public static ConfigEntry<string> TraceFaction;
        public static ConfigEntry<string> TraceBots;
        public static ConfigEntry<int> TraceMaxFileMb;
        public static ConfigEntry<int> TraceMaxFiles;

        /// <summary>ST1: combat statistics of each match.</summary>
        public static ConfigEntry<bool> StatisticsEnabled;

        // Recorder
        public static ConfigEntry<bool> RecorderEnabled;
        public static ConfigEntry<float> RecorderSeconds;
        public static ConfigEntry<float> RecorderHz;
        public static ConfigEntry<float> RecorderMinDumpGap;
        public static ConfigEntry<bool> RecorderDumpOnNormalDeath;
        public static ConfigEntry<float> RecorderDumpMaxSeconds;

        // Anomalies
        public static ConfigEntry<bool> AnomaliesEnabled;
        public static ConfigEntry<bool> WriteAuditReport;
        public static ConfigEntry<int> FlipFlopSwitches;
        public static ConfigEntry<float> FlipFlopWindow;
        public static ConfigEntry<float> StuckSeconds;
        public static ConfigEntry<float> StuckDistance;
        public static ConfigEntry<float> BudgetMsPerFrame;

        // Perf
        public static ConfigEntry<float> PerfReportSeconds;

        // Overlay
        public static ConfigEntry<bool> OverlayEnabled;
        public static ConfigEntry<KeyboardShortcut> KeyToggleOverlay;
        public static ConfigEntry<KeyboardShortcut> KeyNextBot;
        public static ConfigEntry<KeyboardShortcut> KeyBookmark;
        public static ConfigEntry<KeyboardShortcut> KeyDumpRecorder;
        public static ConfigEntry<int> OverlayRecentEvents;
        public static ConfigEntry<bool> DirectorMapOverlay;
        public static ConfigEntry<bool> DirectorMapPackages;
        public static ConfigEntry<bool> DirectorMapRequests;
        public static ConfigEntry<bool> DirectorMapRoutes;
        public static ConfigEntry<bool> DirectorMapLogistics;
        public static ConfigEntry<bool> DirectorMapAllRoutes;
        public static ConfigEntry<bool> OverlaySyncMapSelection;

        // Debug
        public static ConfigEntry<bool> SelfTestThrow;

        public static void Bind(ConfigFile cfg)
        {
            File = cfg;
            // 0.22.9+: a config file that did not exist before the first Bind holds only current defaults: no migration replay.
            bool fresh = cfg.ConfigFilePath != null && !System.IO.File.Exists(cfg.ConfigFilePath);

            Enabled = cfg.Bind("General", "Enabled", true,
                "Master switch. Off = no patches are applied and the AI is vanilla. Restart required.");
            RandomSeed = cfg.Bind("General", "RandomSeed", 0,
                "Seed of the mod's random generator per mission. 0 = a new seed every mission (written to the trace session header, so a run can be repeated).");

            HostCombatState = cfg.Bind("Hosting", "HostCombatState", true,
                "Run each AI aircraft's combat state through Nucleus's subclass of the vanilla state. Needed by the pilot brain (Brain.Enabled); with the brain off the subclass only passes calls to vanilla. Applies live.");

            LogLevels = new ConfigEntry<LogThreshold>[Subsystems.Count];
            for (int i = 0; i < Subsystems.Count; i++)
            {
                // Own section (not [Log]) since 0.2.2: the dev default changed from Info to Debug, and BepInEx keeps saved values.
                LogLevels[i] = cfg.Bind("Log.Levels", Subsystems.Names[i], Diagnostics ? LogThreshold.Debug : LogThreshold.Warning,
                    "Threshold for the " + Subsystems.Names[i] + " subsystem: this level and everything more severe is recorded "
                    + "(Error < Warning < Info < Debug; Debug = all four, Off = nothing). Recorded lines go to the Nucleus log "
                    + "(BepInEx\\Nucleus logs\\logs\\<date>_<mission>\\*_nucleus.log, outside a match logs\\<date>_nucleus.log) and, during a mission, to the trace as 'log' events. "
                    + "At Debug the subsystem's decision events are also written to the Nucleus log as readable lines. "
                    + "Lines at or above Log.BepInExLevel also go to the BepInEx log.");
            }
            LogDedupSeconds = cfg.Bind("Log", "RepeatWindowSeconds", 5f,
                new ConfigDescription("Identical log lines within this window are printed once, then summarised as 'repeated N times'. 0 = off.",
                    new AcceptableValueRange<float>(0f, 120f)));
            LogBepInExLevel = cfg.Bind("Log", "BepInExLevel", LogThreshold.Warning,
                "Lines of the Nucleus log at or above this level are also printed to the BepInEx log (LogOutput.log). The startup lines "
                + "(versions, patch count, log file path) are always printed. Note: BepInEx itself drops Debug lines unless [Logging.Disk] LogLevels in BepInEx.cfg includes Debug.");
            LogToFile = cfg.Bind("Log", "WriteFile", true,
                "Write the Nucleus log files: one per match in the folder of the match, and one per game start (or ScriptEngine reload) for the lines outside a match. Restart required.");
            LogMaxFileMb = cfg.Bind("Log", "MaxFileMB", 20,
                new ConfigDescription("A log file above this size continues in <name>_partN.log. Restart required.", new AcceptableValueRange<int>(1, 500)));
            LogMaxFiles = cfg.Bind("Log", "MaxFiles", 30,
                new ConfigDescription("Oldest logs of game starts beyond this count are deleted at startup. Logs of matches: Trace.MaxFiles. Restart required.", new AcceptableValueRange<int>(1, 1000)));
            LogUnityErrors = cfg.Bind("Log", "UnityErrors", UnityErrorCapture.Mod,
                "Copy Unity errors and exceptions into the Nucleus log: Off; Mod = only those whose stack trace runs through Nucleus code or a game method "
                + "Nucleus patches; All = every Unity error. They are not repeated in the BepInEx log (BepInEx records Unity errors itself).");
            LogMirrorTraceToText = cfg.Bind("Log", "MirrorTraceToText", false,
                "Mirror Debug-level trace events as text lines into *_nucleus.log. Off by default to avoid multi-MB duplicate text logs.");

            TraceEnabled = cfg.Bind("Trace", "Enabled", Diagnostics,
                "Write the decision trace (BepInEx\\Nucleus logs\\logs\\<date>_<mission>\\*.jsonl): one JSON line per AI state change.");
            TraceProfile = cfg.Bind("Trace", "Profile", Pure.Diagnostics.TraceProfile.Audit,
                "Trace verbosity profile: Audit (compact, skips micro-perception/1Hz chatter), Dogfight (full BFM/perception for 1v1 runs), Full (everything).");
            TracePlayers = cfg.Bind("Trace", "Players", true,
                "Record local human player actions and dogfight telemetry (launches, guns, flares/ECM, Flight Assist, stick/energy samples, recorder dump on death) in the trace.");
            PlayerFightHz = cfg.Bind("Trace", "PlayerFightHz", 2f,
                new ConfigDescription("Sampling rate (Hz) for player_fight / player_ctrl during WVR or missile defence (<= 12 km). BVR (> 12 km) samples at 0.5 Hz.",
                    new AcceptableValueRange<float>(0.5f, 10f)));
            TraceSubsystems = cfg.Bind("Trace", "Subsystems", "",
                "Comma-separated subsystems to trace (e.g. 'Vanilla,Hosting'). Empty = all.");
            TraceFaction = cfg.Bind("Trace", "Faction", "",
                "Trace only units of this faction (faction name as in the game). Empty = all.");
            TraceBots = cfg.Bind("Trace", "Bots", "",
                "Empty = all bots; 'selected' = only the bot selected in the overlay; or comma-separated unit ids.");
            TraceMaxFileMb = cfg.Bind("Trace", "MaxFileMB", 50,
                new ConfigDescription("A trace file above this size continues in <name>_partN.jsonl.", new AcceptableValueRange<int>(1, 2000)));
            TraceMaxFiles = cfg.Bind("Trace", "MaxFiles", 40,
                new ConfigDescription("Matches kept: the oldest match folders beyond this count (trace, text log, audit report, risk dumps) are deleted when a new match starts.", new AcceptableValueRange<int>(1, 1000)));

            StatisticsEnabled = cfg.Bind("Statistics", "Enabled", Diagnostics,
                "Write combat statistics of each match to BepInEx\\Nucleus logs\\statistics\\<match>: every missile and bomb, gun, kill and sortie as CSV tables "
                + "and a summary.txt. Host or server only. Nothing in that folder is ever deleted by the mod. Applies from the next match.");

            RecorderEnabled = cfg.Bind("Recorder", "Enabled", Diagnostics,
                "Flight recorder: keep the last seconds of each bot's flight and dump them into the trace on death, exception, anomaly or hotkey.");
            RecorderSeconds = cfg.Bind("Recorder", "Seconds", 45f,
                new ConfigDescription("How many seconds the recorder keeps per bot.", new AcceptableValueRange<float>(5f, 300f)));
            RecorderHz = cfg.Bind("Recorder", "SamplesPerSecond", 4f,
                new ConfigDescription("Recorder sample rate.", new AcceptableValueRange<float>(1f, 20f)));
            RecorderMinDumpGap = cfg.Bind("Recorder", "MinSecondsBetweenDumps", 10f,
                new ConfigDescription("Per bot; anomaly and exception dumps closer than this are skipped (death and hotkey dumps always run).",
                    new AcceptableValueRange<float>(0f, 600f)));
            RecorderDumpOnNormalDeath = cfg.Bind("Recorder", "DumpOnNormalDeath", false,
                "Dump the flight recorder on ordinary combat deaths. Off by default: dumps still fire on anomalies, non-combat/CFIT deaths, and manual bookmarks.");
            RecorderDumpMaxSeconds = cfg.Bind("Recorder", "DumpMaxSeconds", 20f,
                new ConfigDescription("Seconds of recorder history written per dump (downsampled to ~2 Hz for compact traces).",
                    new AcceptableValueRange<float>(5f, 120f)));

            AnomaliesEnabled = cfg.Bind("Anomalies", "Enabled", true,
                "Cheap behavioral and technical invariant checks that log warnings and feed *_audit.md.");
            WriteAuditReport = cfg.Bind("Anomalies", "WriteAuditReport", true,
                "Write a compact LLM-ready *_audit.md match report next to the trace at mission end.");
            FlipFlopSwitches = cfg.Bind("Anomalies", "FlipFlopSwitches", 6,
                new ConfigDescription("Mode flip-flop: more than this many mode switches ...", new AcceptableValueRange<int>(2, 100)));
            FlipFlopWindow = cfg.Bind("Anomalies", "FlipFlopWindowSeconds", 10f,
                new ConfigDescription("... within this many seconds.", new AcceptableValueRange<float>(1f, 300f)));
            StuckSeconds = cfg.Bind("Anomalies", "StuckSeconds", 30f,
                new ConfigDescription("An airborne aircraft in the combat state that stays within StuckDistance for this long is reported.", new AcceptableValueRange<float>(5f, 600f)));
            StuckDistance = cfg.Bind("Anomalies", "StuckDistance", 200f,
                new ConfigDescription("Metres; see StuckSeconds.", new AcceptableValueRange<float>(10f, 5000f)));
            BudgetMsPerFrame = cfg.Bind("Anomalies", "BudgetMsPerFrame", 1.0f,
                new ConfigDescription("A subsystem whose average cost per frame exceeds this (ms) is reported.", new AcceptableValueRange<float>(0.05f, 100f)));

            PerfReportSeconds = cfg.Bind("Perf", "ReportIntervalSeconds", 30f,
                new ConfigDescription("How often the per-subsystem cost is written to the trace and checked against the budget.", new AcceptableValueRange<float>(1f, 600f)));

            OverlayEnabled = cfg.Bind("Overlay", "Enabled", true,
                "Allow the debug overlay (never created on a dedicated server). Restart required.");
            KeyToggleOverlay = cfg.Bind("Overlay", "ToggleKey", new KeyboardShortcut(KeyCode.O, KeyCode.LeftControl, KeyCode.LeftShift),
                "Show / hide the overlay.");
            KeyNextBot = cfg.Bind("Overlay", "NextBotKey", new KeyboardShortcut(KeyCode.N, KeyCode.LeftControl, KeyCode.LeftShift),
                "Select the next bot.");
            KeyBookmark = cfg.Bind("Overlay", "BookmarkKey", new KeyboardShortcut(KeyCode.B, KeyCode.LeftControl, KeyCode.LeftShift),
                "Write a bookmark into the trace, to find 'that moment' later.");
            KeyDumpRecorder = cfg.Bind("Overlay", "DumpRecorderKey", new KeyboardShortcut(KeyCode.D, KeyCode.LeftControl, KeyCode.LeftShift),
                "Dump the selected bot's flight recorder into the trace.");
            OverlayRecentEvents = cfg.Bind("Overlay", "RecentEvents", 10,
                new ConfigDescription("How many recent trace events of the selected bot the overlay shows.", new AcceptableValueRange<int>(0, 40)));
            DirectorMapOverlay = cfg.Bind("Overlay", "DirectorMapOverlay", true,
                "Draw AI Director packages, mission requests, rendezvous/attack rings, and A* routes on the M-key tactical map.");
            DirectorMapPackages = cfg.Bind("Overlay", "DirectorMapPackages", true,
                "Show active package order lines, rendezvous points, and attack/CAP rings on the M-key tactical map.");
            DirectorMapRequests = cfg.Bind("Overlay", "DirectorMapRequests", true,
                "Show Open / Waiting / Rejected mission request markers and reasons on the M-key tactical map.");
            DirectorMapRoutes = cfg.Bind("Overlay", "DirectorMapRoutes", true,
                "Show active risk-aware A* routes on the M-key tactical map.");
            DirectorMapLogistics = cfg.Bind("Overlay", "DirectorMapLogistics", true,
                "Show the state of the faction's airbases, their logistics needs and the deliveries by air and road on the M-key tactical map.");
            DirectorMapAllRoutes = cfg.Bind("Overlay", "DirectorMapAllRoutes", false,
                "Show A* routes for all bots of the active faction (off = selected bot only).");
            OverlaySyncMapSelection = cfg.Bind("Overlay", "SyncMapSelection", true,
                "Automatically select an AI bot in the Debug UI (and switch to the Bot tab when open) when clicked on the M-key tactical map or spectated.");

            SelfTestThrow = cfg.Bind("Debug", "SelfTestThrow", false,
                "Throw a test exception in the per-frame bot loop, to check error handling: one log entry per scene and one recorder dump. Turn off afterwards.");

            TacticsConfig.Bind(cfg);
            BrainConfig.Bind(cfg);
            ElementConfig.Bind(cfg);
            RiskConfig.Bind(cfg);
            DirectorConfig.Bind(cfg);
            EconomyConfig.Bind(cfg);
            AirfieldConfig.Bind(cfg);
            NetConfig.Bind(cfg);
            AssistConfig.Bind(cfg);
            TerrainConfig.Bind(cfg);
            CnoEvilCompat.Bind(cfg);
            LogisticsConfig.Bind(cfg);
            ConfigMigrations.Apply(cfg, fresh);
        }

        public static LogThreshold LogLevel(Subsystem s)
        {
            ConfigEntry<LogThreshold>[] levels = LogLevels;
            int i = (int)s;
            return levels != null && i < levels.Length ? levels[i].Value : LogThreshold.Warning;
        }

        /// <summary>"Section.Key=value" for every entry that differs from its default (for the session header).</summary>
        public static void ForEachNonDefault(Action<string, string> visit)
        {
            if (File == null)
            {
                return;
            }
            foreach (var pair in File)
            {
                ConfigEntryBase entry = pair.Value;
                if (!Equals(entry.BoxedValue, entry.DefaultValue))
                {
                    visit(pair.Key.Section + "." + pair.Key.Key, entry.GetSerializedValue());
                }
            }
        }
    }
}

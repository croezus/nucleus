using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Nucleus.Core
{
    /// <summary>
    /// One mission run. Starts when the first bot appears, ends on scene change.
    /// The header (ROADMAP phase 1 "Diagnostics" §2) has everything needed to reproduce the run.
    /// </summary>
    internal static class Session
    {
        private static string _gameAssemblyMd5;

        public static bool Started { get; private set; }

        public static string Mission { get; private set; } = "";

        public static int Seed { get; private set; }

        /// <summary>Name of this session's folder and stem of the files in it (date, process tag, mission).</summary>
        public static string FileStem { get; private set; } = "";

        public static void EnsureStarted()
        {
            if (Started)
            {
                return;
            }
            Started = true;

            MapInfo.Refresh();
            int configured = NucleusConfig.RandomSeed.Value;
            Seed = configured != 0 ? configured : Environment.TickCount & int.MaxValue;
            Rng.Reseed(Seed);

            Mission = MissionName();
            string stem = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + DevMode.FileTag + "_" + SafeFileName(Mission);
            FileStem = stem;
            ModLog.BeginMatch(stem);
            AuditSession.Begin(Mission, stem, Seed);
            TraceLog.BeginSession(stem, BuildHeader());
            StatisticsLog.Begin(stem);
            ModLog.Info(Subsystem.Core, "Session started (" + Net.NetRole.Describe() + "): mission '" + Mission + "', map " + MapInfo.Describe() + ", seed " + Seed
                + (TraceLog.Directory != null ? ", trace in " + TraceLog.MatchDirectory(stem) : ""));
            DevMode.LoadMissionOrders(Mission);
            WarmUp.Catalogs();
        }

        /// <summary>Starts a local diagnostic session for pure MP clients (including spectators) once a mission is live.</summary>
        public static void TickClientSession()
        {
            if (Started || !Net.NetRole.IsPureClient)
            {
                return;
            }
            if (GameManager.gameState != GameState.Multiplayer)
            {
                return;
            }
            try
            {
                if (MissionManager.CurrentMission != null)
                {
                    EnsureStarted();
                }
            }
            catch (Exception)
            {
                // mission not loaded yet
            }
        }

        public static void End()
        {
            if (!Started)
            {
                return;
            }
            ModLog.Info(Subsystem.Core, "Session ended: mission '" + Mission + "', " + BotRegistry.Count + " bots still registered.");
            AuditSession.WriteReport(TraceLog.MissionTime);
            StatisticsLog.End(TraceLog.MissionTime);
            TraceLog.EndSession();
            ModLog.EndMatch();
            Started = false;
            Mission = "";
        }

        private static string MissionName()
        {
            try
            {
                Mission mission = MissionManager.CurrentMission;
                if (mission != null && !string.IsNullOrEmpty(mission.Name))
                {
                    return mission.Name;
                }
            }
            catch (Exception e)
            {
                ModLog.Debug(Subsystem.Core, "Mission name unavailable: " + e.Message);
            }
            return SceneManager.GetActiveScene().name;
        }

        private static string BuildHeader()
        {
            var sb = new StringBuilder(1024);
            sb.Append("{\"ev\":\"session\"");
            TraceJson.AppendProp(sb, "utc", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            TraceJson.AppendProp(sb, "mod", ModInfo.Version);
            TraceJson.AppendProp(sb, "build", ModInfo.Build);
            TraceJson.AppendProp(sb, "game", Application.version);
            TraceJson.AppendProp(sb, "gameMd5", GameAssemblyMd5());
            TraceJson.AppendProp(sb, "unity", Application.unityVersion);
            TraceJson.AppendProp(sb, "mission", Mission);
            TraceJson.AppendProp(sb, "scene", SceneManager.GetActiveScene().name);
            TraceJson.AppendProp(sb, "host", GameManager.IsHeadless || Application.isBatchMode ? "dedicated" : Net.NetRole.Describe());
            sb.Append(",\"mapX\":");
            TraceJson.AppendNumber(sb, MapInfo.SizeX);
            sb.Append(",\"mapZ\":");
            TraceJson.AppendNumber(sb, MapInfo.SizeZ);
            TraceJson.AppendProp(sb, "mapSource", MapInfo.Source);
            sb.Append(",\"seed\":").Append(Seed.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"config\":{");
            bool first = true;
            NucleusConfig.ForEachNonDefault((key, value) =>
            {
                if (!first)
                {
                    sb.Append(',');
                }
                first = false;
                TraceJson.AppendString(sb, key);
                sb.Append(':');
                TraceJson.AppendString(sb, value);
            });
            sb.Append("}}");
            return sb.ToString();
        }

        /// <summary>MD5 of Assembly-CSharp.dll, to tell game builds apart (vanilla-ai-map records it per game version).</summary>
        private static string GameAssemblyMd5()
        {
            if (_gameAssemblyMd5 != null)
            {
                return _gameAssemblyMd5;
            }
            try
            {
                string path = Path.Combine(Paths.ManagedPath, "Assembly-CSharp.dll");
                using (var md5 = MD5.Create())
                using (FileStream stream = File.OpenRead(path))
                {
                    byte[] hash = md5.ComputeHash(stream);
                    var sb = new StringBuilder(32);
                    foreach (byte b in hash)
                    {
                        sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                    }
                    _gameAssemblyMd5 = sb.ToString();
                }
            }
            catch (Exception e)
            {
                _gameAssemblyMd5 = "unknown (" + e.GetType().Name + ")";
            }
            return _gameAssemblyMd5;
        }

        private static string SafeFileName(string name)
        {
            var sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            }
            string result = sb.ToString().Trim('_');
            if (result.Length > 60)
            {
                result = result.Substring(0, 60);
            }
            return result.Length > 0 ? result : "mission";
        }
    }
}

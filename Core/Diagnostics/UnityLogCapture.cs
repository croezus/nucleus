using System;
using System.Collections.Generic;
using System.Reflection;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.Core.Diagnostics
{
    /// <summary>
    /// Copies Unity errors, asserts and exceptions into the Nucleus log (<c>Log.UnityErrors</c>). In <c>Mod</c> mode only those
    /// whose stack trace runs through Nucleus code or through a game method Nucleus patches (Harmony's replacement frame
    /// <c>DMD&lt;Type::Method&gt;</c>), i.e. vanilla errors our patches may have caused, which otherwise only appear in Player.log.
    /// The patched-method match is by type and method name, so another mod's patch on the same method also matches.
    /// Uses <see cref="Application.logMessageReceived"/> (main thread only). At most <see cref="MaxPerScene"/> entries per scene.
    /// </summary>
    internal static class UnityLogCapture
    {
        private const int MaxPerScene = 200;

        private static readonly List<string> Markers = new List<string>();
        private static bool _subscribed;
        private static int _count;
        private static bool _capNoted;

        public static void Init(IEnumerable<MethodBase> patchedMethods)
        {
            Markers.Clear();
            Markers.Add("Nucleus.");
            if (patchedMethods != null)
            {
                foreach (MethodBase method in patchedMethods)
                {
                    if (method?.DeclaringType != null)
                    {
                        Markers.Add(method.DeclaringType.Name + "::" + method.Name);
                    }
                }
            }
            if (!_subscribed)
            {
                Application.logMessageReceived += OnLog;
                _subscribed = true;
            }
        }

        public static void Shutdown()
        {
            if (_subscribed)
            {
                Application.logMessageReceived -= OnLog;
                _subscribed = false;
            }
            Markers.Clear();
        }

        public static void ResetScene()
        {
            _count = 0;
            _capNoted = false;
        }

        private static void OnLog(string condition, string stackTrace, LogType type)
        {
            try
            {
                if (ModLog.Emitting || type == LogType.Log || type == LogType.Warning)
                {
                    return;
                }
                UnityErrorCapture mode = NucleusConfig.LogUnityErrors?.Value ?? UnityErrorCapture.Off;
                if (mode == UnityErrorCapture.Off)
                {
                    return;
                }
                string marker = FindMarker(stackTrace);
                if (mode == UnityErrorCapture.Mod && marker == null)
                {
                    return;
                }
                if (_count >= MaxPerScene)
                {
                    if (!_capNoted)
                    {
                        _capNoted = true;
                        ModLog.Warn(Subsystem.Patches, "More than " + MaxPerScene + " Unity errors this scene; the rest are not copied (see Player.log).");
                    }
                    return;
                }
                _count++;
                string where = marker == null ? "" : marker == "Nucleus." ? " in Nucleus code" : " in a game method Nucleus patches (" + marker + ")";
                ModLog.Unity("Unity " + type + where + ": " + condition + (string.IsNullOrEmpty(stackTrace) ? "" : "\n" + stackTrace.TrimEnd()));
            }
            catch
            {
                // Never throw from a log callback.
            }
        }

        private static string FindMarker(string stackTrace)
        {
            if (string.IsNullOrEmpty(stackTrace))
            {
                return null;
            }
            foreach (string marker in Markers)
            {
                if (stackTrace.IndexOf(marker, StringComparison.Ordinal) >= 0)
                {
                    return marker;
                }
            }
            return null;
        }
    }
}

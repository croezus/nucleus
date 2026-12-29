using System;
using System.Collections.Generic;
using Nucleus.Pure.Diagnostics;

namespace Nucleus.Core.Diagnostics
{
    /// <summary>
    /// Error sink for patches and per-frame code: one log entry per <c>where</c> per scene,
    /// with the bot and its vanilla state, a trace event and a recorder dump. Never throws.
    /// </summary>
    internal static class PatchGuard
    {
        private static readonly HashSet<string> Reported = new HashSet<string>();

        public static int ErrorCount { get; private set; }

        public static void Report(string where, Exception error, Aircraft aircraft = null)
        {
            try
            {
                ErrorCount++;
                if (!Reported.Add(where))
                {
                    return;
                }
                BotState bot = BotRegistry.Get(aircraft);
                string who = bot != null ? " for " + bot.Label : "";
                ModLog.Error(Subsystem.Patches, where + " failed" + who + " (logged once per scene; vanilla continues). Vanilla state: "
                    + DescribeVanillaState(aircraft) + "\n" + error);

                var e = TraceEvent.Of(Subsystem.Patches, TraceKind.Exception);
                e.A = where;
                e.B = error.GetType().Name + ": " + error.Message;
                TraceLog.Emit(ref e, bot);
                if (bot != null)
                {
                    Recorder.Dump(bot, "exception", force: false);
                }
            }
            catch
            {
                // The guard must never throw into vanilla code.
            }
        }

        public static void Reset() => Reported.Clear();

        private static string DescribeVanillaState(Aircraft aircraft)
        {
            if ((object)aircraft == null || aircraft == null)
            {
                return "n/a";
            }
            Pilot pilot = aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
            if (pilot == null || pilot.currentState == null)
            {
                return "no pilot state";
            }
            return pilot.currentState.GetType().Name + " '" + pilot.GetCurrentState() + "'";
        }
    }
}

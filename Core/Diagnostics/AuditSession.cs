using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using UnityEngine;

namespace Nucleus.Core.Diagnostics
{
    /// <summary>
    /// Collects per-sortie scorecards, behavioral anomaly incidents, and manual bookmark dossiers for the active
    /// mission, and writes <c>&lt;stem&gt;_audit.md</c> at <see cref="Session.End"/>.
    /// </summary>
    internal static class AuditSession
    {
        private static readonly List<SortieScorecard> Sorties = new List<SortieScorecard>(128);
        private static readonly List<AuditIncident> Incidents = new List<AuditIncident>(128);
        private static readonly List<BookmarkDossier> Bookmarks = new List<BookmarkDossier>(16);
        /// <summary>The bookmarks of this match for the debug window: the host's and the remote clients' in one numbering.</summary>
        public static readonly BookmarkBook BookmarkList = new BookmarkBook();
        private static string _mission = "";
        private static string _fileStem = "";
        private static int _seed;

        public static void Begin(string mission, string fileStem, int seed)
        {
            Reset();
            _mission = mission ?? "";
            _fileStem = fileStem ?? "";
            _seed = seed;
        }

        public static void RegisterSortie(BotState bot)
        {
            if (bot == null)
            {
                return;
            }
            SortieScorecard card = bot.Scorecard;
            card.UnitId = bot.Id;
            card.UnitType = bot.Type ?? "";
            card.Faction = bot.Faction ?? "";
            card.IsPlane = bot.IsPlane;
            card.SpawnTime = TraceLog.MissionTime;
            card.IsSupportAirframe = IsSupportType(bot.Type);
            Sorties.Add(card);
        }

        public static bool IsSupportType(string unitType)
        {
            if (string.IsNullOrEmpty(unitType))
            {
                return false;
            }
            return unitType.IndexOf("Medusa", StringComparison.OrdinalIgnoreCase) >= 0
                || unitType.IndexOf("Mercator", StringComparison.OrdinalIgnoreCase) >= 0
                || unitType.IndexOf("Darkreach", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static void RecordIncident(BotState bot, in AuditAlert alert, double now)
        {
            var inc = new AuditIncident
            {
                Time = now,
                UnitId = bot != null ? bot.Id : 0u,
                UnitType = bot != null ? (bot.Type ?? "") : "-",
                Faction = bot != null ? (bot.Faction ?? "") : "-",
                Check = alert.Check ?? "",
                Detail = alert.Detail ?? "",
                Severity = alert.Severity,
                Weapons = bot != null ? (bot.Scorecard.WeaponsManifest ?? "") : "",
                Roles = bot != null ? (bot.Scorecard.LastRoles ?? "") : "",
            };
            if (bot != null)
            {
                bot.Scorecard.AnomalyCount++;
                bot.Scorecard.AnomalyMask |= alert.Bit;
                CopyRecent(bot, inc.RecentEvents, 12);
            }
            if (Incidents.Count < 500)
            {
                Incidents.Add(inc);
            }
        }

        /// <summary>Puts a bookmark on the match's list and returns its number. <paramref name="label"/> names a unit that is no bot here (pure client).</summary>
        public static int AddBookmark(BotState bot, double now, string by, uint unitId = 0, string label = null)
        {
            var row = new BookmarkRow { Time = now, By = by ?? "", UnitId = unitId, Label = label ?? "" };
            if (bot != null)
            {
                row.UnitId = bot.Id;
                row.Label = bot.Label ?? ("#" + bot.Id);
                row.Faction = bot.Faction ?? "";
                row.Order = bot.Assignment != null
                    ? MissionTypes.Name(bot.Assignment.Role).ToUpperInvariant() + " P#" + bot.Assignment.PackageId
                    : bot.Brain.ShouldRtb ? "RTB" : "-";
                row.Mode = bot.ModeLabel;
            }
            return BookmarkList.Add(row);
        }

        public static void RecordBookmark(int number, BotState bot, double now)
        {
            var bm = new BookmarkDossier
            {
                Number = number,
                Time = now,
                UnitId = bot != null ? bot.Id : 0u,
                UnitType = bot != null ? (bot.Type ?? "") : "(none)",
                Faction = bot != null ? (bot.Faction ?? "") : "-",
                LoadoutRole = bot != null ? (bot.Scorecard.LoadoutRole ?? "") : "",
                Weapons = bot != null ? (bot.Scorecard.WeaponsManifest ?? "") : "",
            };
            if (bot != null)
            {
                if (bot.Assignment != null)
                {
                    bm.Assignment = bot.Assignment.Role + " (pkg #" + bot.Assignment.PackageId
                        + ", tgt #" + bot.Assignment.TargetId + ", alr=" + bot.Assignment.Alr.ToString("0.00") + ")";
                }
                else if (bot.Aircraft != null)
                {
                    AI.Logistics.LogisticsDirector.HeloTask lTask = AI.Logistics.LogisticsDirector.TaskOf(bot.Aircraft);
                    if (lTask != null)
                    {
                        Vector3 d = lTask.TargetPos - bot.Aircraft.GlobalPosition();
                        d.y = 0f;
                        bm.Assignment = "Logistics: " + lTask.Kind + " (need #" + lTask.NeedId
                            + ", dist=" + d.magnitude.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                            + " m, dropped=" + lTask.DroppedCount
                            + (lTask.Delivered ? ", delivered" : "")
                            + (lTask.GroundRecoveryCount > 0 ? ", recov=" + lTask.GroundRecoveryCount : "") + ")";
                    }
                }
                bm.LiveState = FormatLiveState(bot);
                CopyRecent(bot, bm.RecentEvents, 16);
                for (int i = 0; i < bot.Recorder.Count; i++)
                {
                    bm.Samples.Add(bot.Recorder[i]);
                }
            }
            Bookmarks.Add(bm);
        }

        /// <summary>
        /// Captures up to 8 key events occurring within 15 s after a manual bookmark so <c>*_audit.md</c>
        /// shows both the lead-up and immediate outcome of the bookmarked behavior.
        /// </summary>
        public static void OnBotEvent(BotState bot, in TraceEvent ev)
        {
            if (bot == null || Bookmarks.Count == 0)
            {
                return;
            }
            if (ev.Kind == TraceKind.Sample || ev.Kind == TraceKind.See || ev.Kind == TraceKind.Lost
                || ev.Kind == TraceKind.Memory || ev.Kind == TraceKind.Visual || ev.Kind == TraceKind.Gaze
                || ev.Kind == TraceKind.BrainFight || ev.Kind == TraceKind.BrainAim || ev.Kind == TraceKind.BrainRoll
                || ev.Kind == TraceKind.Power || ev.Kind == TraceKind.Bookmark || ev.Kind == TraceKind.RecorderDump)
            {
                return;
            }
            if (ev.Kind == TraceKind.GroundAvoid && !string.Equals(ev.A, "on", StringComparison.Ordinal))
            {
                return;
            }
            for (int i = Bookmarks.Count - 1; i >= 0; i--)
            {
                BookmarkDossier bm = Bookmarks[i];
                if (bm.UnitId != bot.Id || bm.PostEvents.Count >= 8)
                {
                    continue;
                }
                double dt = ev.Time - bm.Time;
                if (dt <= 0.0 || dt > 15.0)
                {
                    continue;
                }
                var sb = new StringBuilder(160);
                sb.Append("`t=").Append(ev.Time.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append("` ");
                TraceText.AppendEvent(sb, in ev);
                bm.PostEvents.Add(sb.ToString());
            }
        }

        private static string FormatLiveState(BotState bot)
        {
            if (bot == null)
            {
                return "";
            }
            string st = bot.LastPilotState != null
                ? bot.LastPilotState.GetType().Name
                : (bot.LastNonNullPilotState != null ? "none (was " + bot.LastNonNullPilotState.GetType().Name + ")" : "none");
            var sb = new StringBuilder(128);
            sb.Append("state=`").Append(st).Append('`');
            if (bot.Aircraft != null)
            {
                float fuel = bot.Aircraft.GetFuelLevel();
                sb.Append(", fuel=").Append((fuel * 100f).ToString("0", System.Globalization.CultureInfo.InvariantCulture)).Append('%');
                if (bot.Aircraft.partDamageTracker != null)
                {
                    float det = bot.Aircraft.partDamageTracker.GetDetachedRatio();
                    if (det > 0.001f)
                    {
                        sb.Append(", detached=").Append((det * 100f).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)).Append('%');
                    }
                }
            }
            if (bot.Brain.GroundAvoidOn)
            {
                sb.Append(", GroundAvoid=ON");
            }
            if (bot.Brain.AssistOff)
            {
                sb.Append(", Assist=OFF");
            }
            return sb.ToString();
        }

        public static void FinalizeSortie(BotState bot, string outcome, double now)
        {
            if (bot == null || bot.Scorecard.Finalized)
            {
                return;
            }
            SortieScorecard card = bot.Scorecard;
            card.Finalized = true;
            card.Outcome = outcome ?? "ended";
            card.EndTime = now;

            var e = TraceEvent.Of(Subsystem.Diagnostics, TraceKind.SortieSummary);
            e.A = string.IsNullOrEmpty(card.DeathCause) ? card.Outcome : card.Outcome + ":" + card.DeathCause;
            e.B = card.WeaponsManifest;
            e.C = string.IsNullOrEmpty(card.LastRoles) ? card.SpawnRole.ToString().ToLowerInvariant() : card.LastRoles;
            e.I0 = card.AnomalyCount;
            e.I1 = card.AgInit;
            e.I2 = card.AgLast;
            e.F0 = card.AirborneSeconds;
            e.F1 = card.OffMissionSeconds;
            e.F2 = card.RedZoneSeconds;
            e.F3 = float.IsInfinity(card.MinAirborneSpeed) ? float.NaN : card.MinAirborneSpeed;
            e.F4 = float.IsInfinity(card.MaxPitch) ? float.NaN : card.MaxPitch;
            e.F5 = card.MaxLocalRisk;
            e.F6 = card.AaInit;
            e.F7 = card.AaLast;
            e.F8 = card.ModeSwitches;
            e.F9 = card.GroundAvoidCount;
            TraceLog.Emit(ref e, bot);
            if (card.LowSamples > 0 || card.GroundAvoidCount > 0)
            {
                var low = TraceEvent.Of(Subsystem.Diagnostics, TraceKind.LowFlight);
                low.I0 = card.GroundAvoidBy[(int)Pure.Brain.GroundAvoidTrigger.Altitude];
                low.I1 = card.GroundAvoidBy[(int)Pure.Brain.GroundAvoidTrigger.Terrain];
                low.I2 = card.GroundAvoidBy[(int)Pure.Brain.GroundAvoidTrigger.Emergency];
                low.F0 = card.LowSamples * 0.5f;
                low.F1 = card.LowSamples > 0 ? (float)(card.LowHoldSum / card.LowSamples) : float.NaN;
                low.F2 = card.LowSamples > 0 ? (float)(card.LowAglSum / card.LowSamples) : float.NaN;
                low.F3 = card.LowSamples > 0 ? (float)card.LowNapSamples / card.LowSamples : float.NaN;
                low.F4 = card.LowSamples > 0 ? (float)card.LowBandSamples / card.LowSamples : float.NaN;
                low.F5 = card.LowSamples > 0 ? (float)(card.LowGradeSum / card.LowSamples) : float.NaN;
                low.F6 = card.AirTargetLowSeconds;
                low.F7 = card.HomeSeconds;
                TraceLog.Emit(ref low, bot);
            }
            for (int k = 0; k < card.LowLeg.Length; k++)
            {
                LowLegStats part = card.LowLeg[k];
                if (part.Samples == 0)
                {
                    continue;
                }
                var leg = TraceEvent.Of(Subsystem.Diagnostics, TraceKind.LowLeg);
                leg.A = LowLegs.Name((LowLegKind)k);
                leg.F0 = part.Samples * 0.5f;
                leg.F1 = part.Hold;
                leg.F2 = part.Agl;
                leg.F3 = part.Grade;
                TraceLog.Emit(ref leg, bot);
            }
        }

        public static void WriteReport(double durationSec)
        {
            if (NucleusConfig.WriteAuditReport == null || !NucleusConfig.WriteAuditReport.Value)
            {
                return;
            }
            if (string.IsNullOrEmpty(TraceLog.Directory) || string.IsNullOrEmpty(_fileStem))
            {
                return;
            }
            if (Sorties.Count == 0 && Incidents.Count == 0 && Bookmarks.Count == 0)
            {
                return;
            }
            try
            {
                // Finalize any still-active sorties so they appear with accurate status.
                IReadOnlyList<BotState> active = BotRegistry.All;
                for (int i = 0; i < active.Count; i++)
                {
                    FinalizeSortie(active[i], "survived", durationSec);
                }

                string report = AuditReportFormatter.Format(
                    _mission, ModInfo.Build, Application.version, _seed, durationSec,
                    Sorties, Incidents, Bookmarks);
                string directory = TraceLog.MatchDirectory(_fileStem);
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, _fileStem + "_audit.md");
                File.WriteAllText(path, report, new UTF8Encoding(false));
                ModLog.Info(Subsystem.Diagnostics, "Match audit report written: " + path + " (" + Incidents.Count + " anomalies, " + Bookmarks.Count + " bookmarks).");
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Diagnostics, "Failed to write match audit report: " + e.Message);
            }
        }

        public static void Reset()
        {
            Sorties.Clear();
            Incidents.Clear();
            Bookmarks.Clear();
            BookmarkList.Clear();
            _mission = "";
            _fileStem = "";
            _seed = 0;
        }

        private static void CopyRecent(BotState bot, List<string> dest, int max)
        {
            int count = bot.Recent.Count;
            int start = Math.Max(0, count - max);
            var sb = new StringBuilder(160);
            for (int i = start; i < count; i++)
            {
                ref readonly TraceEvent ev = ref bot.Recent[i];
                sb.Length = 0;
                sb.Append("`t=").Append(ev.Time.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append("` ");
                TraceText.AppendEvent(sb, in ev);
                dest.Add(sb.ToString());
            }
        }
    }
}

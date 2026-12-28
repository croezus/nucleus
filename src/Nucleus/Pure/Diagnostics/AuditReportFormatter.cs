using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>Snapshot of one triggered behavioral anomaly with its causal mini-timeline.</summary>
    public sealed class AuditIncident
    {
        public double Time;
        public uint UnitId;
        public string UnitType = "";
        public string Faction = "";
        public string Check = "";
        public string Detail = "";
        public AuditSeverity Severity;
        public string Weapons = "";
        public string Roles = "";
        public List<string> RecentEvents = new List<string>();
    }

    /// <summary>Snapshot of one manual bookmark (<c>Ctrl+Shift+B</c>) with full bot dossier.</summary>
    public sealed class BookmarkDossier
    {
        public int Number;
        public double Time;
        public uint UnitId;
        public string UnitType = "";
        public string Faction = "";
        public string LoadoutRole = "";
        public string Weapons = "";
        public string Assignment = "";
        public string LiveState = "";
        public List<string> RecentEvents = new List<string>();
        public List<string> PostEvents = new List<string>();
        public List<RecorderSample> Samples = new List<RecorderSample>();
    }

    /// <summary>
    /// Formats a compact, LLM-ready Markdown Match Audit Report (<c>*_audit.md</c>) summarizing match health,
    /// bookmarked unit dossiers, auto-detected dumb-behavior incidents, and anomalous sortie scorecards.
    /// </summary>
    public static class AuditReportFormatter
    {
        public static string Format(string mission, string modVersion, string gameVersion, int seed, double durationSec,
            IReadOnlyList<SortieScorecard> sorties, IReadOnlyList<AuditIncident> incidents, IReadOnlyList<BookmarkDossier> bookmarks)
        {
            var sb = new StringBuilder(16384);
            sb.Append("# Nucleus Match Audit: ").Append(string.IsNullOrEmpty(mission) ? "Unknown" : mission).AppendLine();
            sb.AppendLine();
            sb.Append("- **Mod / Game**: ").Append(modVersion).Append(" / ").Append(gameVersion)
              .Append(" | **Seed**: ").Append(seed)
              .Append(" | **Duration**: ").Append(F(durationSec)).Append(" s").AppendLine();

            int totalBots = sorties.Count;
            int diedCombat = 0, diedCfit = 0, diedStallOrEject = 0, diedOther = 0, survived = 0;
            for (int i = 0; i < sorties.Count; i++)
            {
                SortieScorecard s = sorties[i];
                if (s.Outcome == "survived" || s.Outcome == "despawned" || s.Outcome == "active")
                {
                    survived++;
                }
                else if (s.DeathCause == "ground_impact")
                {
                    diedCfit++;
                }
                else if (s.DeathCause == "stall_eject" || s.DeathCause == "non_combat_eject" || s.DeathCause == "takeoff_fail")
                {
                    diedStallOrEject++;
                }
                else if (s.DeathCause == "combat")
                {
                    diedCombat++;
                }
                else
                {
                    diedOther++;
                }
            }

            sb.Append("- **Sorties**: ").Append(totalBots)
              .Append(" (survived: ").Append(survived)
              .Append(", combat deaths: ").Append(diedCombat)
              .Append(", CFIT ground impacts: ").Append(diedCfit)
              .Append(", non-combat/stall ejects: ").Append(diedStallOrEject)
              .Append(", other deaths: ").Append(diedOther).Append(')').AppendLine();
            sb.Append("- **Auto-Detected Anomalies**: ").Append(incidents.Count)
              .Append(" | **Manual Bookmarks**: ").Append(bookmarks.Count).AppendLine();
            sb.AppendLine();

            // 1. Anomaly Breakdown by Check (with top airframe clusters)
            if (incidents.Count > 0)
            {
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                var sevMap = new Dictionary<string, AuditSeverity>(StringComparer.Ordinal);
                var byType = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
                for (int i = 0; i < incidents.Count; i++)
                {
                    AuditIncident inc = incidents[i];
                    counts.TryGetValue(inc.Check, out int c);
                    counts[inc.Check] = c + 1;
                    if (!sevMap.TryGetValue(inc.Check, out AuditSeverity prev) || inc.Severity > prev)
                    {
                        sevMap[inc.Check] = inc.Severity;
                    }
                    if (!byType.TryGetValue(inc.Check, out Dictionary<string, int> tc))
                    {
                        tc = new Dictionary<string, int>(StringComparer.Ordinal);
                        byType[inc.Check] = tc;
                    }
                    string ut = string.IsNullOrEmpty(inc.UnitType) ? "-" : inc.UnitType;
                    tc.TryGetValue(ut, out int uCount);
                    tc[ut] = uCount + 1;
                }
                sb.AppendLine("## 1. Anomaly Summary");
                sb.AppendLine("| Severity | Check | Count | Top Airframes |");
                sb.AppendLine("|---|---|---:|---|");
                var keys = new List<string>(counts.Keys);
                keys.Sort((a, b) =>
                {
                    int sCmp = sevMap[b].CompareTo(sevMap[a]);
                    return sCmp != 0 ? sCmp : counts[b].CompareTo(counts[a]);
                });
                for (int i = 0; i < keys.Count; i++)
                {
                    string k = keys[i];
                    sb.Append("| ").Append(AuditAlert.SeverityName(sevMap[k]))
                      .Append(" | `").Append(k).Append("` | ").Append(counts[k])
                      .Append(" | ").Append(FormatTopTypes(byType[k])).AppendLine(" |");
                }
                sb.AppendLine();
            }

            // 2. Bookmarked Units (Full Dossiers)
            if (bookmarks.Count > 0)
            {
                sb.AppendLine("## 2. Bookmarked Units");
                for (int i = 0; i < bookmarks.Count; i++)
                {
                    BookmarkDossier bm = bookmarks[i];
                    sb.Append("### Bookmark #").Append(bm.Number).Append(" @ ").Append(F(bm.Time)).Append(" s — ")
                      .Append(bm.UnitType).Append(" #").Append(bm.UnitId).Append(" [").Append(bm.Faction).AppendLine("]");
                    sb.Append("- **Loadout**: `").Append(bm.LoadoutRole).Append("` — ").AppendLine(string.IsNullOrEmpty(bm.Weapons) ? "(none)" : bm.Weapons);
                    sb.Append("- **Assignment**: ").AppendLine(string.IsNullOrEmpty(bm.Assignment) ? "(none)" : bm.Assignment);
                    if (!string.IsNullOrEmpty(bm.LiveState))
                    {
                        sb.Append("- **Live State**: ").AppendLine(bm.LiveState);
                    }
                    if (bm.RecentEvents.Count > 0)
                    {
                        sb.AppendLine("- **Recent Decisions**:");
                        for (int j = 0; j < bm.RecentEvents.Count; j++)
                        {
                            sb.Append("  - ").AppendLine(bm.RecentEvents[j]);
                        }
                    }
                    if (bm.PostEvents.Count > 0)
                    {
                        sb.AppendLine("- **Post-Bookmark (+15 s)**:");
                        for (int j = 0; j < bm.PostEvents.Count; j++)
                        {
                            sb.Append("  - ").AppendLine(bm.PostEvents[j]);
                        }
                    }
                    if (bm.Samples.Count > 0)
                    {
                        sb.AppendLine("- **Last Kinematics**:");
                        sb.AppendLine("  | t | alt | rAlt | spd | pitch | roll | aoa | vy | pCmd | flg | risk/alr | mode | tgt | dirTgt | ag |");
                        sb.AppendLine("  |---:|---:|---:|---:|---:|---:|---:|---:|---:|---|---|---|---|---:|---:|");
                        int step = Math.Max(1, bm.Samples.Count / 15);
                        for (int j = 0; j < bm.Samples.Count; j += step)
                        {
                            AppendSampleRow(sb, bm.Samples[j]);
                        }
                        if ((bm.Samples.Count - 1) % step != 0)
                        {
                            AppendSampleRow(sb, bm.Samples[bm.Samples.Count - 1]);
                        }
                    }
                    sb.AppendLine();
                }
            }

            // 3. Top Auto-Detected Incidents (diversified: max 3 per (Check, UnitType) so one flood never hides other bugs)
            if (incidents.Count > 0)
            {
                sb.AppendLine("## 3. Top Behavioral Incidents");
                var sorted = new List<AuditIncident>(incidents);
                sorted.Sort((a, b) =>
                {
                    int sCmp = b.Severity.CompareTo(a.Severity);
                    return sCmp != 0 ? sCmp : a.Time.CompareTo(b.Time);
                });
                var clusterTotal = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i < sorted.Count; i++)
                {
                    string ck = sorted[i].Check + "|" + sorted[i].UnitType;
                    clusterTotal.TryGetValue(ck, out int ct);
                    clusterTotal[ck] = ct + 1;
                }
                var clusterShown = new Dictionary<string, int>(StringComparer.Ordinal);
                int shown = 0;
                const int maxExpanded = 30;
                const int maxPerCluster = 3;
                for (int i = 0; i < sorted.Count && shown < maxExpanded; i++)
                {
                    AuditIncident inc = sorted[i];
                    string ck = inc.Check + "|" + inc.UnitType;
                    clusterShown.TryGetValue(ck, out int cs);
                    if (cs >= maxPerCluster)
                    {
                        continue;
                    }
                    clusterShown[ck] = cs + 1;
                    shown++;
                    int totalInCluster = clusterTotal[ck];
                    sb.Append("### [").Append(AuditAlert.SeverityName(inc.Severity)).Append("] `").Append(inc.Check)
                      .Append("` @ ").Append(F(inc.Time)).Append(" s — ").Append(inc.UnitType)
                      .Append(" #").Append(inc.UnitId).Append(" [").Append(inc.Faction).Append(']');
                    if (cs == 0 && totalInCluster > maxPerCluster)
                    {
                        sb.Append(" _(showing ").Append(maxPerCluster).Append(" of ").Append(totalInCluster).Append(")_");
                    }
                    sb.AppendLine();
                    sb.Append("- **Detail**: ").AppendLine(inc.Detail);
                    if (!string.IsNullOrEmpty(inc.Weapons) || !string.IsNullOrEmpty(inc.Roles))
                    {
                        sb.Append("- **Context**: roles=`").Append(inc.Roles).Append("`, weapons=`").Append(inc.Weapons).AppendLine("`");
                    }
                    if (inc.RecentEvents.Count > 0)
                    {
                        sb.AppendLine("- **Causal Trail**:");
                        for (int j = 0; j < inc.RecentEvents.Count; j++)
                        {
                            sb.Append("  - ").AppendLine(inc.RecentEvents[j]);
                        }
                    }
                    sb.AppendLine();
                }
                if (sorted.Count > shown)
                {
                    sb.Append("_... ").Append(sorted.Count - shown).AppendLine(" additional incidents omitted (see `.jsonl` or `Tools/trace.py anomalies`)._");
                    sb.AppendLine();
                }
            }

            // 4. Anomalous & Notable Sorties Table
            var notable = new List<SortieScorecard>();
            for (int i = 0; i < sorties.Count; i++)
            {
                SortieScorecard s = sorties[i];
                if (s.AnomalyCount > 0 || s.OffMissionSeconds >= 15f || s.DeathCause == "ground_impact" || s.DeathCause == "stall_eject" || s.DeathCause == "takeoff_fail")
                {
                    notable.Add(s);
                }
            }
            if (notable.Count > 0)
            {
                notable.Sort((a, b) => b.AnomalyCount.CompareTo(a.AnomalyCount));
                sb.AppendLine("## 4. Anomalous Sortie Scorecards");
                sb.AppendLine("| Unit | Fac | Roles | Weapons | Air s | OffMsn s | RedZ s | MinSpd | MaxPitch | AG left/init | Outcome | Anom |");
                sb.AppendLine("|---|---|---|---|---:|---:|---:|---:|---:|---|---|---:|");
                for (int i = 0; i < notable.Count && i < 60; i++)
                {
                    SortieScorecard s = notable[i];
                    sb.Append("| ").Append(s.UnitType).Append(" #").Append(s.UnitId)
                      .Append(" | ").Append(s.Faction)
                      .Append(" | ").Append(string.IsNullOrEmpty(s.LastRoles) ? s.SpawnRole.ToString() : s.LastRoles)
                      .Append(" | ").Append(string.IsNullOrEmpty(s.WeaponsManifest) ? "-" : s.WeaponsManifest)
                      .Append(" | ").Append(F(s.AirborneSeconds))
                      .Append(" | ").Append(F(s.OffMissionSeconds))
                      .Append(" | ").Append(F(s.RedZoneSeconds))
                      .Append(" | ").Append(float.IsInfinity(s.MinAirborneSpeed) ? "-" : F(s.MinAirborneSpeed))
                      .Append(" | ").Append(float.IsInfinity(s.MaxPitch) ? "-" : F(s.MaxPitch))
                      .Append(" | ").Append(s.AgLast).Append('/').Append(s.AgInit)
                      .Append(" | ").Append(string.IsNullOrEmpty(s.DeathCause) ? s.Outcome : s.Outcome + ":" + s.DeathCause)
                      .Append(" | ").Append(s.AnomalyCount).AppendLine(" |");
                }
            }

            return sb.ToString();
        }

        private static void AppendSampleRow(StringBuilder sb, in RecorderSample s)
        {
            string mode = s.BrainMode >= 0 ? BrainModes.Name(s.BrainMode) : "vanilla";
            string riskStr = float.IsNaN(s.LocalRisk) ? "-" : F(s.LocalRisk) + "/" + (float.IsNaN(s.Alr) ? "?" : F(s.Alr));
            string flg = s.ControlFlags == 0 ? "-" : ((s.ControlFlags & 1) != 0 ? "GA" : "") + ((s.ControlFlags & 2) != 0 ? ((s.ControlFlags & 1) != 0 ? "+AO" : "AO") : "");
            sb.Append("  | ").Append(F(s.Time))
              .Append(" | ").Append(F(s.Y))
              .Append(" | ").Append(F(s.RadarAlt))
              .Append(" | ").Append(F(s.Speed))
              .Append(" | ").Append(F(s.Pitch))
              .Append(" | ").Append(F(s.Roll))
              .Append(" | ").Append(F(s.AoA))
              .Append(" | ").Append(F(s.ClimbRate))
              .Append(" | ").Append(float.IsNaN(s.PitchCmd) ? "-" : s.PitchCmd.ToString("0.00", CultureInfo.InvariantCulture))
              .Append(" | ").Append(flg)
              .Append(" | ").Append(riskStr)
              .Append(" | ").Append(mode)
              .Append(" | ").Append(s.TargetId)
              .Append(" | ").Append(s.DirTargetId)
              .Append(" | ").Append(s.AgAmmo).AppendLine(" |");
        }

        private static string FormatTopTypes(Dictionary<string, int> byType)
        {
            var list = new List<KeyValuePair<string, int>>(byType);
            list.Sort((a, b) => b.Value.CompareTo(a.Value));
            var sb = new StringBuilder(64);
            int limit = Math.Min(3, list.Count);
            for (int i = 0; i < limit; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(list[i].Key).Append(" (").Append(list[i].Value).Append(')');
            }
            if (list.Count > limit)
            {
                sb.Append(", +").Append(list.Count - limit).Append(" more");
            }
            return sb.ToString();
        }

        private static string F(double v) => double.IsNaN(v) || double.IsInfinity(v) ? "-" : v.ToString("0.#", CultureInfo.InvariantCulture);
    }
}

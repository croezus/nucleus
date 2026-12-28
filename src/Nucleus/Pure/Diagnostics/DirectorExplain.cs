using System;
using System.Globalization;
using System.Text;
using Nucleus.Pure.Director;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>
    /// Pure, human-readable explanations of AI Director state, risk checks, wait/reject reasons, target profiles,
    /// and role pool budgets for the in-game Debug UI.
    /// </summary>
    public static class DirectorExplain
    {
        /// <summary>
        /// Unambiguous UI/map badge for a mission request so Combat Air Patrol (<c>PATROL</c> / <c>SWEEP</c> / <c>DEF-PATROL</c>)
        /// is never visually confused with airbase <c>CAPTURE</c>.
        /// </summary>
        public static string MissionTag(MissionType type, string taskId)
        {
            if (taskId != null && taskId.StartsWith("capture:", StringComparison.Ordinal))
            {
                return "CAPTURE";
            }
            if (HvtPolicy.IsHvtTask(taskId))
            {
                return type == MissionType.Escort ? "HVT-ESCORT" : "HVT-INTERCEPT";
            }
            if (type == MissionType.Cap)
            {
                if (taskId != null)
                {
                    if (taskId.StartsWith("standing:sweep", StringComparison.Ordinal)) return "SWEEP";
                    if (taskId.StartsWith("defend:", StringComparison.Ordinal)) return "DEF-PATROL";
                    if (taskId.StartsWith("recce:", StringComparison.Ordinal)) return "RECCE-PATROL";
                }
                return "PATROL";
            }
            return MissionTypes.Name(type).ToUpperInvariant();
        }

        public static string OriginOf(RequestSource source, MissionType type, string taskId)
        {
            if (source == RequestSource.Editor)
            {
                return taskId != null && taskId.StartsWith("capture:", StringComparison.Ordinal) ? "CAPTURE"
                    : taskId != null && taskId.StartsWith("recce:", StringComparison.Ordinal) ? "RECCE"
                    : "OBJ";
            }
            if (source == RequestSource.Generator)
            {
                return "GEN";
            }
            if (taskId != null)
            {
                if (HvtPolicy.IsHvtTask(taskId)) return "HVT";
                if (taskId.StartsWith("report:", StringComparison.Ordinal)) return "REPORT";
                if (taskId.StartsWith("standing:", StringComparison.Ordinal)) return "STAND";
                if (taskId.StartsWith("support:", StringComparison.Ordinal)) return "SUPP";
                if (taskId.StartsWith("sead:", StringComparison.Ordinal)) return "SEAD";
                if (taskId.StartsWith("defend:", StringComparison.Ordinal)) return "DEF";
            }
            if (type == MissionType.Intercept) return "INT";
            if (type == MissionType.Strike) return "WORTHY";
            return "DIR";
        }

        /// <summary>
        /// Produces a concise headline and secondary detail line explaining why <paramref name="r"/> is in its current state.
        /// </summary>
        public static void ExplainRequest(MissionRequest r, double now, int maxWaitCycles, out string headline, out string detail, out DecisionTone tone)
        {
            if (r == null)
            {
                headline = "-";
                detail = "";
                tone = DecisionTone.Neutral;
                return;
            }

            string reason = r.Reason ?? "";
            bool hasCheck = r.CheckedAt > double.NegativeInfinity && r.LastAlr > 0f;
            string riskStr = hasCheck
                ? "Route " + Pct(r.LastRouteMax) + " / Ring " + Pct(r.LastRingRisk) + " vs ALR " + Pct(r.LastAlr)
                : null;

            switch (r.State)
            {
                case RequestState.Flying:
                    tone = DecisionTone.Good;
                    if (r.LastVerdict == CheckVerdict.NeedSead)
                    {
                        headline = "Flying with SEAD suppression (Pkg #" + r.PackageId + ")";
                        detail = hasCheck
                            ? riskStr + " -> " + Pct(r.LastResidual) + " suppressed"
                            : "SEAD/SOJ suppressing radar threats";
                    }
                    else
                    {
                        headline = "Flying (Pkg #" + r.PackageId + ")";
                        detail = hasCheck
                            ? "Safe: " + riskStr
                            : (string.IsNullOrEmpty(r.LastNeedsSummary) ? "Active mission package" : "Assigned: " + r.LastNeedsSummary);
                    }
                    return;

                case RequestState.Waiting:
                    tone = DecisionTone.Warn;
                    if (reason == "waiting_sead" || reason == "need_sead")
                    {
                        string cycles = maxWaitCycles > 0 ? " (cycle " + r.WaitCycles + "/" + maxWaitCycles + ")" : "";
                        headline = "Waiting for SEAD/SOJ" + cycles;
                        detail = hasCheck
                            ? "Ring " + Pct(r.LastRingRisk) + " > ALR " + Pct(r.LastAlr) + " -> " + Pct(r.LastResidual) + " if suppressed"
                              + (r.ThreatRange > 0f ? " (" + Km(r.ThreatRange) + " SAM)" : "")
                            : (!string.IsNullOrEmpty(r.LastUnfilledSummary) ? r.LastUnfilledSummary : "Needs radar suppression before strike");
                        if (!string.IsNullOrEmpty(r.SpawnBlock))
                        {
                            detail += " | SEAD/SOJ sortie blocked: " + r.SpawnBlock;
                        }
                    }
                    else
                    {
                        headline = "Waiting for aircraft (cycle " + r.WaitCycles + ")";
                        detail = !string.IsNullOrEmpty(r.LastUnfilledSummary)
                            ? r.LastUnfilledSummary + " -> SortieFactory demand"
                            : "No free capable aircraft -> SortieFactory demand";
                        if (now - r.CreatedAt < 15.0)
                        {
                            detail += " | sortie demand opens at 15 s"; // FactionDirector.MinDemandAge (support / standing CAP: at once)
                        }
                        else if (!string.IsNullOrEmpty(r.SpawnBlock))
                        {
                            detail += " | blocked: " + r.SpawnBlock;
                        }
                    }
                    return;

                case RequestState.Rejected:
                    tone = DecisionTone.Bad;
                    string cd = r.CooldownUntil > now
                        ? " (retry in " + F((float)(r.CooldownUntil - now), "0") + "s)"
                        : " (ready to retry)";
                    if (reason == RequestCheck.ReasonUnsuppressible || reason == "too_hot")
                    {
                        headline = "Too hot even with SEAD" + cd;
                        detail = hasCheck
                            ? riskStr + " -> " + Pct(r.LastResidual) + " residual > ALR"
                            : "Residual air-defence risk exceeds ALR";
                    }
                    else if (reason == RequestCheck.ReasonNoSuppression)
                    {
                        headline = "Needs SEAD but none available" + cd;
                        detail = hasCheck
                            ? riskStr + " -> " + Pct(r.LastResidual) + " if suppressed"
                              + (r.ThreatRange > 0f ? ", SAM " + Km(r.ThreatRange) : "")
                            : "No stocked or airborne SEAD/SOJ can cover threat";
                    }
                    else if (reason == "station_hot")
                    {
                        headline = "CAP station inside enemy AD" + cd;
                        detail = hasCheck
                            ? "Station risk " + Pct(r.LastRingRisk) + " > ALR " + Pct(r.LastAlr)
                            : "Station risk exceeds CAP ALR";
                    }
                    else
                    {
                        headline = "Rejected: " + (string.IsNullOrEmpty(reason) ? "risk" : reason) + cd;
                        detail = riskStr ?? "";
                    }
                    return;

                case RequestState.Done:
                    tone = DecisionTone.Neutral;
                    headline = "Completed (" + (string.IsNullOrEmpty(reason) ? "done" : reason) + ")";
                    detail = "";
                    return;

                default: // Open
                    tone = DecisionTone.Neutral;
                    headline = reason == "retry" ? "Re-opened after cooldown (pending check)" : "Open (pending next director check)";
                    detail = r.LastNeedsSummary ?? "";
                    return;
            }
        }

        public static string ExplainTargetProfile(in TargetProfile p)
        {
            var sb = new StringBuilder(64);
            if (p.RadarSamCount > 0 || p.MaxRadarSamRange > 0f)
            {
                sb.Append(Math.Max(1, p.RadarSamCount)).Append("x Radar SAM");
                if (p.MaxRadarSamRange > 0f)
                {
                    sb.Append(" (").Append(Km(p.MaxRadarSamRange)).Append(')');
                }
            }
            if (p.IrSamCount > 0)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(p.IrSamCount).Append("x IR SAM");
            }
            if (p.PointDefCount > 0)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(p.PointDefCount).Append("x AAA/CIWS");
            }
            if (p.LaserAdCount > 0)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(p.LaserAdCount).Append("x Laser");
            }
            if (p.ClusterSize > 1)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append("cluster ").Append(p.ClusterSize);
            }
            if (p.SuppressedBySead)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append("SEAD-suppressed");
            }
            return sb.Length > 0 ? sb.ToString() : "Uncontested / light target";
        }

        public static string ExplainPoolFlex(in PoolCaps caps, bool smallLimitMode)
        {
            if (smallLimitMode)
            {
                return "Small-limit mode (<=6 AI): Defence capped to preserve Strike/SEAD/AWACS slots";
            }
            return caps.Flex > 0
                ? "Flex (" + caps.Flex + ") currently backing " + (caps.FlexTo == Pool.Defence ? "Defence" : "Offence")
                : "No flex slots at current AI limit";
        }

        public static string CategoryTag(DecisionCategory cat)
        {
            switch (cat)
            {
                case DecisionCategory.Request: return "REQ";
                case DecisionCategory.RiskCheck: return "RISK";
                case DecisionCategory.Package: return "PKG";
                case DecisionCategory.Push: return "PUSH";
                case DecisionCategory.Assign: return "ASGN";
                case DecisionCategory.Release: return "REL";
                case DecisionCategory.Sortie: return "SPWN";
                default: return "DIR";
            }
        }

        public static string Pct(float v) => (v * 100f).ToString("0", CultureInfo.InvariantCulture) + "%";

        public static string Km(float meters) => (meters / 1000f).ToString("0.#", CultureInfo.InvariantCulture) + "km";

        private static string F(float v, string fmt) => v.ToString(fmt, CultureInfo.InvariantCulture);
    }
}

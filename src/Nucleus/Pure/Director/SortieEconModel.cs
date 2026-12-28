using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nucleus.Pure.Director
{
    /// <summary>Target category for kill-reward attribution and Debug UI breakdown.</summary>
    public enum KillCategory : byte
    {
        Air,
        Ground,
        Ship,
        Missile,
    }

    /// <summary>Lifecycle outcome of a tracked AI sortie's economic record.</summary>
    public enum SortieEconOutcome : byte
    {
        Active,
        Rtb,
        Lost,
    }

    /// <summary>How the sortie's airframe was sourced by the AI Director.</summary>
    public enum SortieHullSource : byte
    {
        Free,
        OwnedReuse,
        Bought,
        Mission,
        /// <summary>Flown by a player: for comparison with the bots only.</summary>
        Player,
    }

    /// <summary>
    /// Pure, deterministic sortie profitability and cost-effectiveness formulas used by
    /// <c>DirectorEconomy</c> and Debug UI (zero Unity/game references).
    /// </summary>
    public static class SortieEconMetrics
    {
        /// <summary>Active sorties younger than this threshold (s) are marked as NEW/warmup so they are not judged prematurely.</summary>
        public const float DefaultWarmupSeconds = 120f;

        /// <summary>Minimum sortie duration (s) before computing $/min revenue rate (prevents tiny-denominator spikes).</summary>
        public const float MinRateDurationSeconds = 60f;

        /// <summary>Maximum time gap (s) after the previous kill in a salvo for another kill by the same killer &amp; category to merge.</summary>
        public const float DefaultSalvoGapSeconds = 12f;

        /// <summary>Hard cap (s) on total salvo duration from its first kill so subsequent engagements open a fresh ledger entry.</summary>
        public const float DefaultSalvoMaxSpanSeconds = 30f;

        /// <summary>True when a kill reward should be pushed into the Economic Ledger ring buffer (all positive rewards).</summary>
        public static bool ShouldLogKillEvent(KillCategory category, float reward)
        {
            return reward > 0f;
        }

        /// <summary>Net munitions + cargo cash spent by a sortie after any RTB refund (never negative).</summary>
        public static float NetWeaponsCost(float weaponsPaid, float weaponsRefund)
        {
            float paid = weaponsPaid > 0f ? weaponsPaid : 0f;
            float refund = weaponsRefund > 0f ? weaponsRefund : 0f;
            float net = paid - refund;
            return net > 0f ? net : 0f;
        }

        /// <summary>Total cash outflow attributable to a sortie: purchased hull cost + net expended munitions.</summary>
        public static float CashCost(float hullPaid, float weaponsPaid, float weaponsRefund)
        {
            float hull = hullPaid > 0f ? hullPaid : 0f;
            return hull + NetWeaponsCost(weaponsPaid, weaponsRefund);
        }

        /// <summary>Hull value written off by a sortie: the whole hull (bought, owned or free) when it is lost, nothing while it flies or returns.</summary>
        public static float HullLoss(SortieEconOutcome outcome, float hullValue)
        {
            return outcome == SortieEconOutcome.Lost && hullValue > 0f ? hullValue : 0f;
        }

        /// <summary>
        /// What a sortie used up: net weapons plus the hull if it was lost. A hull that comes back is still an asset, so its purchase
        /// is an investment (<see cref="CashCost"/>), not a cost of the sortie that happened to be first.
        /// </summary>
        public static float OperatingCost(SortieEconOutcome outcome, float hullValue, float weaponsPaid, float weaponsRefund)
        {
            return HullLoss(outcome, hullValue) + NetWeaponsCost(weaponsPaid, weaponsRefund);
        }

        /// <summary>Operating result: kill income minus <see cref="OperatingCost"/>.</summary>
        public static float OperatingResult(float revenue, SortieEconOutcome outcome, float hullValue, float weaponsPaid, float weaponsRefund)
        {
            float rev = revenue > 0f ? revenue : 0f;
            return rev - OperatingCost(outcome, hullValue, weaponsPaid, weaponsRefund);
        }

        /// <summary>Operating cost per minute in the air ($M/min; NaN for very short flights): how support roles are judged, as they earn no kills.</summary>
        public static float CostPerMinute(float operatingCost, float durationSeconds, float minSeconds = MinRateDurationSeconds)
        {
            return RevenuePerMinute(operatingCost, durationSeconds, minSeconds);
        }

        /// <summary>
        /// Revenue per minute ($M/min), or <c>float.NaN</c> when <paramref name="durationSeconds"/> is below
        /// <paramref name="minSeconds"/> so brand-new sorties do not display misleading rates.
        /// </summary>
        public static float RevenuePerMinute(float revenue, float durationSeconds, float minSeconds = MinRateDurationSeconds)
        {
            float guard = minSeconds > 1f ? minSeconds : 1f;
            if (float.IsNaN(durationSeconds) || durationSeconds < guard)
            {
                return float.NaN;
            }
            float rev = revenue > 0f ? revenue : 0f;
            return rev / (durationSeconds / 60f);
        }

        /// <summary>
        /// Return-on-investment ratio (<c>revenue / cashCost</c>).
        /// Returns <c>float.PositiveInfinity</c> when revenue &gt; 0 with zero cash cost, or <c>0</c> when both are 0.
        /// </summary>
        public static float RoiRatio(float revenue, float cashCost)
        {
            float rev = revenue > 0f ? revenue : 0f;
            float cost = cashCost > 0f ? cashCost : 0f;
            if (cost <= 0.01f)
            {
                return rev > 0.01f ? float.PositiveInfinity : 0f;
            }
            return rev / cost;
        }

        /// <summary>True for newly launched active sorties still inside the warmup window.</summary>
        public static bool IsWarmup(SortieEconOutcome outcome, float durationSeconds, float warmupSeconds = DefaultWarmupSeconds)
        {
            return outcome == SortieEconOutcome.Active && !float.IsNaN(durationSeconds) && durationSeconds < warmupSeconds;
        }

        /// <summary>True for non-combat support roles (AWACS, EW/SOJ) whose value is force-multiplication rather than direct kills.</summary>
        public static bool IsSupportRole(MissionType role)
        {
            return role == MissionType.Awacs || role == MissionType.Soj;
        }

        /// <summary>Formats sortie duration in compact <c>mm:ss</c> form.</summary>
        public static string FormatDuration(float seconds)
        {
            if (float.IsNaN(seconds) || seconds < 0f)
            {
                return "00:00";
            }
            int total = (int)seconds;
            int mins = total / 60;
            int secs = total % 60;
            return mins.ToString("00") + ":" + secs.ToString("00");
        }

        /// <summary>Short badge tag for a kill category.</summary>
        public static string CategoryTag(KillCategory cat)
        {
            switch (cat)
            {
                case KillCategory.Air: return "AIR";
                case KillCategory.Ground: return "GND";
                case KillCategory.Ship: return "SHP";
                case KillCategory.Missile: return "MSL";
                default: return "UNK";
            }
        }

        /// <summary>Short badge tag for airframe hull source.</summary>
        public static string SourceTag(SortieHullSource src)
        {
            switch (src)
            {
                case SortieHullSource.Bought: return "BUY";
                case SortieHullSource.OwnedReuse: return "OWN";
                case SortieHullSource.Mission: return "MSN";
                case SortieHullSource.Player: return "PLR";
                default: return "FREE";
            }
        }
    }

    /// <summary>
    /// Tracks a single kill or combined salvo of kills by the same killer within the same <see cref="KillCategory"/>
    /// inside a bounded time window, formatting a compact summary for the Economic Ledger.
    /// </summary>
    public sealed class KillSalvoEntry
    {
        private readonly List<(string Name, int Count)> _targets = new List<(string Name, int Count)>(4);

        public KillCategory Category { get; }
        public string DealerLabel { get; }
        public float FirstTime { get; }
        public float LastTime { get; private set; }
        public int KillCount { get; private set; }
        public float FirstShare { get; }

        public KillSalvoEntry(KillCategory category, string dealerLabel, string targetName, float share, float time)
        {
            Category = category;
            DealerLabel = dealerLabel ?? "";
            FirstTime = time;
            LastTime = time;
            FirstShare = share;
            AddTarget(targetName);
            KillCount = 1;
        }

        /// <summary>
        /// True when a new kill at <paramref name="time"/> by <paramref name="dealerLabel"/> in <paramref name="category"/>
        /// belongs to this salvo window.
        /// </summary>
        public bool CanMerge(
            KillCategory category,
            string dealerLabel,
            float time,
            float maxGapSeconds = SortieEconMetrics.DefaultSalvoGapSeconds,
            float maxSpanSeconds = SortieEconMetrics.DefaultSalvoMaxSpanSeconds)
        {
            if (category != Category)
            {
                return false;
            }
            if (!string.Equals(DealerLabel, dealerLabel ?? "", StringComparison.Ordinal))
            {
                return false;
            }
            float gap = time - LastTime;
            float span = time - FirstTime;
            return gap >= 0f && gap <= maxGapSeconds && span >= 0f && span <= maxSpanSeconds;
        }

        /// <summary>Appends another kill into this salvo entry.</summary>
        public void AddKill(string targetName, float time)
        {
            if (time > LastTime)
            {
                LastTime = time;
            }
            KillCount++;
            AddTarget(targetName);
        }

        private void AddTarget(string targetName)
        {
            string name = string.IsNullOrEmpty(targetName) ? "Unknown" : targetName;
            for (int i = 0; i < _targets.Count; i++)
            {
                if (string.Equals(_targets[i].Name, name, StringComparison.Ordinal))
                {
                    _targets[i] = (name, _targets[i].Count + 1);
                    return;
                }
            }
            _targets.Add((name, 1));
        }

        /// <summary>Formats a concise ledger summary for either a single kill or a combined salvo.</summary>
        public string FormatSummary()
        {
            string catTag = SortieEconMetrics.CategoryTag(Category);
            string dealerPart = !string.IsNullOrEmpty(DealerLabel) ? DealerLabel + " -> " : "";

            if (KillCount <= 1)
            {
                string singleTarget = _targets.Count > 0 ? _targets[0].Name : "Unknown";
                int pct = (int)Math.Round(FirstShare * 100f);
                return $"[{catTag}] {dealerPart}{singleTarget} ({pct.ToString(CultureInfo.InvariantCulture)}%)";
            }

            if (_targets.Count == 1)
            {
                return $"[{catTag}] {dealerPart}{KillCount.ToString(CultureInfo.InvariantCulture)}x {_targets[0].Name}";
            }

            string t0 = FormatTargetCount(_targets[0]);
            string t1 = FormatTargetCount(_targets[1]);
            int remaining = KillCount - _targets[0].Count - _targets[1].Count;
            if (remaining > 0)
            {
                return $"[{catTag}] {dealerPart}{KillCount.ToString(CultureInfo.InvariantCulture)}x kills ({t0}, {t1}, +{remaining.ToString(CultureInfo.InvariantCulture)})";
            }
            return $"[{catTag}] {dealerPart}{KillCount.ToString(CultureInfo.InvariantCulture)}x kills ({t0}, {t1})";
        }

        private static string FormatTargetCount((string Name, int Count) entry)
        {
            return entry.Count > 1
                ? entry.Count.ToString(CultureInfo.InvariantCulture) + "x " + entry.Name
                : entry.Name;
        }
    }
}

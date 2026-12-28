using System;
using System.Collections.Generic;
using System.Globalization;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Logistics
{
    /// <summary>What the director knows about one own airbase.</summary>
    public struct BaseSituation
    {
        public string Key;
        public XZ Position;
        /// <summary>Enemy ground vehicles near it outnumber its own armour.</summary>
        public bool Falling;
    }

    /// <summary>The place of an active operation of the director.</summary>
    public struct OperationArea
    {
        public int Id;
        public XZ Position;
    }

    /// <summary>
    /// The director's view of the war, for logistics. Built anew each director tick and replaced as a whole, so a reader never sees half of it.
    /// </summary>
    public sealed class LogisticsPicture
    {
        public readonly List<BaseSituation> Bases = new List<BaseSituation>(16);
        public readonly List<XZ> EnemyBases = new List<XZ>(16);
        public readonly List<OperationArea> Operations = new List<OperationArea>(4);
        /// <summary>The airbase the director launches most sorties from; null when none stands out.</summary>
        public string MainBase;

        public bool TryGetBase(string key, out BaseSituation found)
        {
            for (int i = 0; key != null && i < Bases.Count; i++)
            {
                if (string.Equals(Bases[i].Key, key, StringComparison.Ordinal))
                {
                    found = Bases[i];
                    return true;
                }
            }
            found = default;
            return false;
        }
    }

    [Flags]
    public enum WeightReason : byte
    {
        None = 0,
        MainBase = 1,
        Operation = 2,
        CalmRear = 4,
        Falling = 8,
    }

    /// <summary>How the situation changes the priority of one need.</summary>
    public struct NeedWeight
    {
        public float Factor;
        public WeightReason Reasons;
        public int OperationId;

        /// <summary>Text for the trace and the debug window: "x1.25 operation#3"; empty when nothing changes.</summary>
        public string Describe()
        {
            if (Reasons == WeightReason.None)
            {
                return "";
            }
            string text = "x" + Factor.ToString("0.##", CultureInfo.InvariantCulture);
            text += (Reasons & WeightReason.MainBase) != 0 ? " main_base" : "";
            text += (Reasons & WeightReason.Operation) != 0 ? " operation#" + OperationId.ToString(CultureInfo.InvariantCulture) : "";
            text += (Reasons & WeightReason.CalmRear) != 0 ? " calm_rear" : "";
            text += (Reasons & WeightReason.Falling) != 0 ? " falling" : "";
            return text;
        }
    }

    /// <summary>
    /// Logistics sees what is missing, the director's situation says how much it matters. Pure.
    /// </summary>
    public static class LogisticsPriorities
    {
        public const float MainBaseFactor = 1.2f;
        public const float OperationFactor = 1.25f;
        public const float CalmRearFactor = 0.8f;
        public const float FallingFactor = 0.5f;
        public const float MinFactor = 0.5f;
        public const float MaxFactor = 1.5f;

        public const float OperationMeters = 30000f;
        public const float RearMeters = 60000f;
        public const float CalmPressure = 0.3f;
        public const float FallingMeters = 3000f;
        private const int FallingMinEnemies = 2;
        private const float AtBaseMeters = 3000f;
        private const int MainBaseMinLaunches = 3;

        /// <summary>Weight of a need. <paramref name="pressure"/>: of the airbase it serves, 0 when it serves none.</summary>
        public static NeedWeight Weigh(in LogisticsNeed need, LogisticsPicture picture, float pressure)
        {
            var w = new NeedWeight { Factor = 1f };
            if (picture == null)
            {
                return w;
            }
            BaseSituation home = default;
            bool atBase = picture.TryGetBase(LogisticsPlanner.AirbaseKeyOf(need.Kind, need.AnchorKey), out home)
                || (need.Kind == LogisticsNeedKind.StratolanceRadar && TryNearestBase(picture, need.Position, out home));
            if (atBase && picture.MainBase != null && ServesMainBase(in need) && string.Equals(home.Key, picture.MainBase, StringComparison.Ordinal))
            {
                w.Factor *= MainBaseFactor;
                w.Reasons |= WeightReason.MainBase;
            }
            if (ServesOperation(need.Kind))
            {
                double best = OperationMeters;
                for (int i = 0; i < picture.Operations.Count; i++)
                {
                    double d = XZ.Distance(picture.Operations[i].Position, need.Position);
                    if (d <= best)
                    {
                        best = d;
                        w.OperationId = picture.Operations[i].Id;
                    }
                }
                if (w.OperationId != 0)
                {
                    w.Factor *= OperationFactor;
                    w.Reasons |= WeightReason.Operation;
                }
            }
            if (w.OperationId == 0 && pressure < CalmPressure && !IsBarrenNeed(in need) && need.Kind != LogisticsNeedKind.NavalSupply
                && picture.EnemyBases.Count > 0 && FrontMeters(picture, need.Position) > RearMeters)
            {
                w.Factor *= CalmRearFactor;
                w.Reasons |= WeightReason.CalmRear;
            }
            if (atBase && home.Falling && WastedOnFallingBase(in need))
            {
                w.Factor *= FallingFactor;
                w.Reasons |= WeightReason.Falling;
            }
            w.Factor = Math.Max(MinFactor, Math.Min(MaxFactor, w.Factor));
            return w;
        }

        /// <summary>The weighted priority. A raised one never passes an airbase that has no air defence at all.</summary>
        public static float Apply(float priority, float factor)
        {
            float p = priority * factor;
            return factor > 1f ? Math.Min(p, Math.Max(priority, AirbaseAssessment.PriorityBarren - 1f)) : p;
        }

        public static bool IsFalling(int enemyVehicles, int ownArmor)
        {
            return enemyVehicles >= FallingMinEnemies && enemyVehicles > ownArmor;
        }

        /// <summary>The airbase with the most launches. The current one stays until another is ahead by more than one launch.</summary>
        public static string MainBaseOf(IReadOnlyDictionary<string, int> launches, string current)
        {
            string best = null;
            int most = MainBaseMinLaunches - 1;
            foreach (KeyValuePair<string, int> kv in launches)
            {
                if (kv.Value > most || (kv.Value == most && best != null && string.CompareOrdinal(kv.Key, best) < 0))
                {
                    best = kv.Key;
                    most = kv.Value;
                }
            }
            return best != null && current != null && launches.TryGetValue(current, out int n) && n >= MainBaseMinLaunches && n >= most - 1
                ? current : best;
        }

        /// <summary>An airbase without any air defence asks for whatever there is.</summary>
        private static bool IsBarrenNeed(in LogisticsNeed need)
        {
            return need.Kind == LogisticsNeedKind.AirbaseAd && need.Role == AdRole.None && !need.Upgrade;
        }

        private static bool ServesMainBase(in LogisticsNeed need)
        {
            return need.Kind == LogisticsNeedKind.AirbaseRepair || need.Kind == LogisticsNeedKind.StratolanceRadar
                || (need.Kind == LogisticsNeedKind.AirbaseAd && !need.Upgrade);
        }

        private static bool ServesOperation(LogisticsNeedKind kind)
        {
            return kind == LogisticsNeedKind.LandSupply || kind == LogisticsNeedKind.NavalSupply || kind == LogisticsNeedKind.ForwardAd
                || kind == LogisticsNeedKind.HoldAdReplace || kind == LogisticsNeedKind.AirbaseArtillery || kind == LogisticsNeedKind.AirbaseCapture;
        }

        private static bool WastedOnFallingBase(in LogisticsNeed need)
        {
            return need.Kind == LogisticsNeedKind.AirbaseRepair || need.Kind == LogisticsNeedKind.AirbaseArtillery
                || (need.Kind == LogisticsNeedKind.AirbaseAd && (need.Upgrade || need.Role == AdRole.Long));
        }

        private static double FrontMeters(LogisticsPicture picture, XZ pos)
        {
            double best = double.MaxValue;
            for (int i = 0; i < picture.EnemyBases.Count; i++)
            {
                best = Math.Min(best, XZ.Distance(picture.EnemyBases[i], pos));
            }
            return best;
        }

        private static bool TryNearestBase(LogisticsPicture picture, XZ pos, out BaseSituation found)
        {
            found = default;
            double best = AtBaseMeters;
            bool any = false;
            for (int i = 0; i < picture.Bases.Count; i++)
            {
                double d = XZ.Distance(picture.Bases[i].Position, pos);
                if (d <= best)
                {
                    best = d;
                    found = picture.Bases[i];
                    any = true;
                }
            }
            return any;
        }
    }
}

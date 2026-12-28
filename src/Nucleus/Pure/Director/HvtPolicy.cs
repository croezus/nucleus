using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>Why an aircraft is a high-value target.</summary>
    public enum HvtKind : byte
    {
        None,
        /// <summary>Carries cargo or troops (an enemy: a transport airframe).</summary>
        Logistics,
        /// <summary>Own transport on a frontline assault.</summary>
        Capture,
        Awacs,
        /// <summary>Costly and without a missile to fight aircraft with.</summary>
        Expensive,
    }

    /// <summary>The enemy fighter an HVT needs protection from.</summary>
    public struct HvtThreat
    {
        public bool Found;
        public uint Id;
        public XZ Pos;
        /// <summary>Distance to the HVT or its destination, whichever is nearer, m.</summary>
        public double Distance;
    }

    /// <summary>One HVT that may get an escort or an intercept this tick.</summary>
    public struct HvtPick
    {
        public uint Id;
        public XZ Pos;
        public HvtKind Kind;
        public float Priority;
        /// <summary>A package flies for it already: it keeps its place.</summary>
        public bool Flying;
        /// <summary>Its request is in the reject cooldown: it takes a place only when nobody else wants it.</summary>
        public bool CoolingDown;
        public HvtThreat Threat;
        public string TypeName;
    }

    /// <summary>
    /// High-value aircraft: which ones count, when an own one needs an escort, which enemy ones are worth an intercept.
    /// </summary>
    public static class HvtPolicy
    {
        public const string EscortPrefix = "hvt_escort:";
        public const string InterceptPrefix = "hvt_intercept:";

        public const float DefaultMinValue = 100f;
        public const float DefaultThreatRadius = 60000f;
        public const float DefaultInterceptReach = 150000f;
        public const float DefaultInterceptAlr = 0.35f;

        /// <summary>An AWACS is shot at from further away (Scimitar).</summary>
        public const float AwacsThreatFactor = 1.5f;
        /// <summary>A fighter flying away is no threat beyond this distance.</summary>
        public const double ColdDistance = 30000.0;
        /// <summary>A threat this close to the HVT takes a CAP fighter off its station quickly.</summary>
        public const double UrgentDistance = 30000.0;
        /// <summary>An escort stays this long after the last threat (or after its HVT landed), s.</summary>
        public const double HoldSeconds = 60.0;
        /// <summary>Limits of an intercept under way are this much wider.</summary>
        public const float KeepMargin = 1.25f;
        public const double CoverRadius = 40000.0;
        public const int MaxCover = 2;

        public static bool IsEscort(string taskId) => Starts(taskId, EscortPrefix);

        public static bool IsIntercept(string taskId) => Starts(taskId, InterceptPrefix);

        public static bool IsHvtTask(string taskId) => IsEscort(taskId) || IsIntercept(taskId);

        /// <summary>
        /// An own aircraft, by what it carries now. A fighter type that has spent its missiles is no HVT (<paramref name="interceptorWeight"/>
        /// above 0 and nothing else on board): it only goes home.
        /// </summary>
        public static HvtKind ClassifyOwn(in Capability cap, bool carriesCargo, bool assault, float value, float interceptorWeight, float minValue)
        {
            if (cap.Radome && cap.AgStores == 0 && cap.ArmStores == 0)
            {
                return HvtKind.Awacs;
            }
            if (carriesCargo)
            {
                return assault ? HvtKind.Capture : HvtKind.Logistics;
            }
            if (value < minValue || cap.MedAaStores > 0 || cap.LongAaStores > 0)
            {
                return HvtKind.None;
            }
            bool otherJob = cap.AgStores > 0 || cap.ArmStores > 0 || cap.Jammer;
            return otherJob || interceptorWeight <= 0f ? HvtKind.Expensive : HvtKind.None;
        }

        /// <summary>An enemy aircraft, by its type alone. <paramref name="interceptorWeight"/> is 0 for types without a radar missile.</summary>
        public static HvtKind ClassifyEnemy(bool isAwacs, bool isTransport, float value, bool rolesKnown, float interceptorWeight, float minValue)
        {
            if (isAwacs)
            {
                return HvtKind.Awacs;
            }
            if (isTransport)
            {
                return HvtKind.Logistics;
            }
            return value >= minValue && rolesKnown && interceptorWeight <= 0f ? HvtKind.Expensive : HvtKind.None;
        }

        /// <summary>The nearest known enemy aircraft that endangers an HVT at <paramref name="pos"/> or at its destination.</summary>
        public static HvtThreat FindThreat(XZ pos, XZ destination, HvtKind kind, IReadOnlyList<InterceptCandidate> enemies, float radius)
        {
            var best = new HvtThreat { Distance = double.MaxValue };
            double limit = kind == HvtKind.Awacs ? radius * AwacsThreatFactor : radius;
            for (int i = 0; i < enemies.Count; i++)
            {
                InterceptCandidate e = enemies[i];
                if (e.Hvt != HvtKind.None)
                {
                    continue;
                }
                double here = XZ.Distance(pos, e.Pos);
                double there = XZ.Distance(destination, e.Pos);
                double d = Math.Min(here, there);
                if (d > limit || d >= best.Distance)
                {
                    continue;
                }
                if (d > ColdDistance && Closing(in e, pos) < -0.35 && Closing(in e, destination) < -0.35)
                {
                    continue;
                }
                best = new HvtThreat { Found = true, Id = e.Id, Pos = e.Pos, Distance = d };
            }
            return best;
        }

        public static float EscortPriority(HvtKind kind, float value, double threatDistance, float radius)
        {
            float p = kind == HvtKind.Awacs ? 110f : kind == HvtKind.Capture ? 95f : 80f;
            p += Math.Min(25f, Math.Max(0f, value) * 0.1f);
            double near = 1.0 - threatDistance / Math.Max(1f, radius);
            return p + 40f * (float)Math.Max(0.0, Math.Min(1.0, near));
        }

        /// <summary>
        /// Priority of an intercept of <paramref name="e"/>, 0 = not worth it or out of reach. <paramref name="reach"/>: distance from the
        /// nearest own airbase or free fighter; <paramref name="risk"/>: known air defence at the target.
        /// </summary>
        public static float InterceptPriority(in InterceptCandidate e, double reach, XZ home, float risk, int cover, bool flying,
            float maxReach, float maxRisk)
        {
            float margin = flying ? KeepMargin : 1f;
            if (e.Hvt == HvtKind.None || maxReach <= 0f || reach > maxReach * margin || risk > maxRisk * margin
                || cover > MaxCover + (flying ? 1 : 0))
            {
                return 0f;
            }
            float p = e.Hvt == HvtKind.Awacs ? 110f : e.Hvt == HvtKind.Expensive ? 95f : 85f;
            p += Math.Min(40f, Math.Max(0f, e.Value) * 0.15f);
            if (Closing(in e, home) > 0.25)
            {
                p += 15f;
            }
            p -= 40f * (float)Math.Min(1.0, reach / maxReach);
            return Math.Max(1f, p - 10f * cover);
        }

        /// <summary>Fighters near an enemy HVT.</summary>
        public static int CountCover(uint id, XZ pos, IReadOnlyList<InterceptCandidate> enemies)
        {
            int n = 0;
            for (int i = 0; i < enemies.Count; i++)
            {
                if (enemies[i].Id != id && enemies[i].Hvt == HvtKind.None && XZ.Distance(enemies[i].Pos, pos) <= CoverRadius)
                {
                    n++;
                }
            }
            return n;
        }

        /// <summary>Best first: those being flown for, then by priority, those in a cooldown last.</summary>
        public static void Rank(List<HvtPick> picks)
        {
            picks.Sort((a, b) =>
            {
                int c = Order(in b).CompareTo(Order(in a));
                if (c == 0)
                {
                    c = b.Priority.CompareTo(a.Priority);
                }
                return c != 0 ? c : a.Id.CompareTo(b.Id);
            });
        }

        private static int Order(in HvtPick p) => p.Flying ? 2 : p.CoolingDown ? 0 : 1;

        /// <summary>Cosine between the aircraft's course and the direction to <paramref name="to"/>; 0 when it hardly moves.</summary>
        private static double Closing(in InterceptCandidate e, XZ to)
        {
            double dx = to.X - e.Pos.X, dz = to.Z - e.Pos.Z;
            double d = Math.Sqrt(dx * dx + dz * dz);
            double v = Math.Sqrt((double)e.VelX * e.VelX + (double)e.VelZ * e.VelZ);
            return d < 1.0 || v < 10.0 ? 0.0 : (e.VelX * dx + e.VelZ * dz) / (d * v);
        }

        private static bool Starts(string s, string prefix) => s != null && s.StartsWith(prefix, StringComparison.Ordinal);
    }
}

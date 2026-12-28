using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Logistics
{
    public enum BaseImportance : byte
    {
        Helibase,
        Minor,
        Major,
    }

    public enum LogisticsStance : byte
    {
        Balanced,
        Offensive,
        Defensive,
    }

    /// <summary>Air-defence vehicles per role. A vehicle with two roles counts in both, and once in <see cref="Vehicles"/>.</summary>
    public struct AdCounts
    {
        public int Intercept;
        public int Mid;
        public int Long;
        public int Vehicles;

        public int Total => Intercept + Mid + Long;

        public int Of(AdRole role)
        {
            switch (role)
            {
                case AdRole.Intercept: return Intercept;
                case AdRole.Mid: return Mid;
                case AdRole.Long: return Long;
                default: return 0;
            }
        }

        public void Add(AdRole roles, int n = 1)
        {
            if ((roles & (AdRole.Intercept | AdRole.Mid | AdRole.Long)) == 0)
            {
                return;
            }
            Intercept += (roles & AdRole.Intercept) != 0 ? n : 0;
            Mid += (roles & AdRole.Mid) != 0 ? n : 0;
            Long += (roles & AdRole.Long) != 0 ? n : 0;
            Vehicles += n;
        }

        public static AdCounts operator +(AdCounts a, AdCounts b)
        {
            return new AdCounts
            {
                Intercept = a.Intercept + b.Intercept,
                Mid = a.Mid + b.Mid,
                Long = a.Long + b.Long,
                Vehicles = a.Vehicles + b.Vehicles,
            };
        }
    }

    /// <summary>A live friendly air-defence or radar vehicle.</summary>
    public struct AdUnit
    {
        public uint Id;
        public XZ Position;
        public AdRole Roles;
        public bool NeedsRadar;
    }

    /// <summary>What is happening around an own airbase right now.</summary>
    public struct PressureInput
    {
        public int EnemyGround;
        public int EnemyAircraft;
        public int EnemyMissiles;
        public int DamagedBuildings;
        public int LostAd;
    }

    /// <summary>What the faction's stance depends on.</summary>
    public struct StanceInput
    {
        public float MaxPressure;
        public float AveragePressure;
        /// <summary>Share of the own airbases without any air defence, 0…1.</summary>
        public float BarrenShare;
        public bool CaptureTarget;
        /// <summary>−1 (no money) … 1 (plenty).</summary>
        public float Budget;
    }

    /// <summary>Holds the stance until another one has been wanted for <see cref="HoldSeconds"/>.</summary>
    public sealed class StanceTracker
    {
        public const double HoldSeconds = 60.0;
        private LogisticsStance _candidate;
        private double _since;

        public LogisticsStance Current { get; private set; }

        public LogisticsStance Update(float score, double now)
        {
            LogisticsStance want = AirbaseAssessment.StanceFor(score);
            if (want == Current)
            {
                _candidate = want;
                return Current;
            }
            if (want != _candidate)
            {
                _candidate = want;
                _since = now;
            }
            else if (now - _since >= HoldSeconds)
            {
                Current = want;
            }
            return Current;
        }
    }

    /// <summary>What an airbase has, what it should have and how urgent the difference is.</summary>
    public static class AirbaseAssessment
    {
        public const float PressureDecaySeconds = 120f;
        public const float HighPressure = 0.6f;
        private const float RunwayMinMeters = 800f;
        private const float MajorRunwayMeters = 2000f;
        private const int MajorHangars = 8;

        public const float PriorityBarren = 125f;
        public const float PriorityIntercept = 110f;
        public const float PriorityMid = 98f;
        public const float PriorityLong = 85f;
        public const float PriorityUpgrade = 55f;

        public static BaseImportance ImportanceOf(float longestRunwayMeters, int hangars)
        {
            if (longestRunwayMeters < RunwayMinMeters)
            {
                return BaseImportance.Helibase;
            }
            return longestRunwayMeters >= MajorRunwayMeters || hangars >= MajorHangars ? BaseImportance.Major : BaseImportance.Minor;
        }

        /// <summary>Pressure on an airbase from what is seen now, 0…1.</summary>
        public static float RawPressure(in PressureInput p)
        {
            float sum = Math.Min(0.6f, p.EnemyGround * 0.15f)
                + Math.Min(0.45f, p.EnemyAircraft * 0.15f)
                + Math.Min(0.6f, p.EnemyMissiles * 0.2f)
                + Math.Min(0.3f, p.DamagedBuildings * 0.1f)
                + Math.Min(0.5f, p.LostAd * 0.25f);
            return Math.Min(1f, sum);
        }

        /// <summary>Pressure rises at once and decays over <see cref="PressureDecaySeconds"/>.</summary>
        public static float UpdatePressure(float previous, float raw, double elapsedSeconds)
        {
            double kept = previous * Math.Exp(-Math.Max(0.0, elapsedSeconds) / PressureDecaySeconds);
            return (float)Math.Max(raw, kept);
        }

        /// <summary>Air defence an airbase should have. <paramref name="minVehicles"/> ≤ 0 switches airbase air defence off.</summary>
        public static AdCounts Wanted(BaseImportance importance, float pressure, int minVehicles)
        {
            if (minVehicles <= 0)
            {
                return default;
            }
            var w = new AdCounts { Intercept = 1, Mid = 1, Vehicles = minVehicles };
            if (importance == BaseImportance.Major)
            {
                w.Intercept = 2;
                w.Long = 1;
            }
            if (pressure >= HighPressure)
            {
                w.Intercept++;
                w.Mid++;
            }
            return w;
        }

        /// <summary>True when a launcher works: it guides its own missiles or a radar stands within <paramref name="radarLinkMeters"/>.</summary>
        public static bool IsOperational(in AdUnit unit, IReadOnlyList<AdUnit> all, float radarLinkMeters)
        {
            if (!unit.NeedsRadar)
            {
                return true;
            }
            for (int i = 0; i < all.Count; i++)
            {
                if ((all[i].Roles & AdRole.Radar) != 0 && XZ.Distance(all[i].Position, unit.Position) <= radarLinkMeters)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Missing vehicles per role. When every role is covered but fewer vehicles than the configured minimum stand there,
        /// the rest is asked as mid range.
        /// </summary>
        public static AdCounts Missing(in AdCounts wanted, in AdCounts have)
        {
            var m = new AdCounts
            {
                Intercept = Math.Max(0, wanted.Intercept - have.Intercept),
                Mid = Math.Max(0, wanted.Mid - have.Mid),
                Long = Math.Max(0, wanted.Long - have.Long),
            };
            if (m.Total == 0)
            {
                m.Mid = Math.Max(0, wanted.Vehicles - have.Vehicles);
            }
            m.Vehicles = m.Total;
            return m;
        }

        /// <summary>Priority of an airbase air-defence need. An attacked base comes before the same gap at a calm one.</summary>
        public static float AdPriority(AdRole role, bool barren, bool upgrade, BaseImportance importance, float pressure, LogisticsStance stance)
        {
            float bonus = (int)importance * 2f + Math.Max(0f, Math.Min(1f, pressure)) * 10f;
            if (barren)
            {
                return PriorityBarren + bonus;
            }
            if (upgrade)
            {
                return PriorityUpgrade + bonus;
            }
            float p = role == AdRole.Intercept ? PriorityIntercept : role == AdRole.Long ? PriorityLong : PriorityMid;
            float factor = stance == LogisticsStance.Defensive ? 1.1f : stance == LogisticsStance.Offensive ? 0.95f : 1f;
            return Math.Min(PriorityBarren - 1f, (p + bonus) * factor);
        }

        /// <summary>Cheap launchers worth stacking on top of better ones against large salvos.</summary>
        public static int SalvoFillers(BaseImportance importance, float pressure)
        {
            return (importance == BaseImportance.Major ? 1 : 0) + (pressure >= 0.3f ? 1 : 0);
        }

        public static float StanceScore(in StanceInput s)
        {
            return (s.CaptureTarget ? 0.35f : 0f) + s.Budget * 0.25f - s.MaxPressure * 0.5f - s.AveragePressure * 0.4f - s.BarrenShare * 0.5f;
        }

        public static LogisticsStance StanceFor(float score)
        {
            return score >= 0.2f ? LogisticsStance.Offensive : score <= -0.25f ? LogisticsStance.Defensive : LogisticsStance.Balanced;
        }

        /// <summary>
        /// A helicopter leaves a far base with several gaps to a stocked transport plane, which fills them in one flight.
        /// A base without any air defence never waits.
        /// </summary>
        public static bool LeaveToPlane(bool barren, int missing, float distanceMeters, bool planeAvailable)
        {
            return planeAvailable && !barren && missing >= 3 && distanceMeters > 30000f;
        }
    }
}

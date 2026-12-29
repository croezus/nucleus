using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>One friendly asset threatened by enemy objectives, classified for defensive CAP zone planning.</summary>
    public struct DefenceAsset
    {
        public uint Id;
        public XZ Pos;
        /// <summary>Asset weight (Airbase = 3.0, Strategic/Ship/Spawn = 2.0, AD/Radar = 1.0, Building/Depot = 0.5).</summary>
        public float Importance;
        public bool IsAirbase;
        /// <summary>True when behind <see cref="DefenceZoneTuning.RearDepthMeters"/> from the nearest enemy airbase.</summary>
        public bool IsRear;
        /// <summary>Stable identifier used to derive a churn-free CAP TaskId (airbase name or quantized sector key).</summary>
        public string AnchorKey;
    }

    /// <summary>Consolidated defensive CAP zone emitted by <see cref="DefenceZonePlanner"/>.</summary>
    public struct DefenceZone
    {
        public XZ Center;
        public float Importance;
        public int Count;
        public bool IsRear;
        public float CapRadius;
        /// <summary>Stable TaskId suffix (e.g. airbase name or sector grid key).</summary>
        public string ZoneKey;
        public bool EnemyAirNear;
    }

    /// <summary>Tuning parameters for <see cref="DefenceZonePlanner"/>.</summary>
    public struct DefenceZoneTuning
    {
        public float FrontClusterRadius;
        public float RearClusterRadius;
        public float FrontCapRadius;
        public float RearCapRadius;
        public float MinZoneImportance;
        public int MaxZones;

        public static DefenceZoneTuning Default => new DefenceZoneTuning
        {
            FrontClusterRadius = 25000f,
            RearClusterRadius = 55000f,
            FrontCapRadius = 40000f,
            RearCapRadius = 65000f,
            MinZoneImportance = 2.0f,
            MaxZones = 2,
        };
    }

    /// <summary>
    /// Consolidates threatened friendly objective assets into a small number of frontline/rear CAP defense zones.
    /// Eliminates per-depot / per-building patrol spam by absorbing minor assets into nearby airbase/strategic zones,
    /// using wider merge &amp; patrol radii in the rear, and capping simultaneous defensive CAP requests.
    /// Pure C#, zero Unity dependencies.
    /// </summary>
    public static class DefenceZonePlanner
    {
        public const float DefaultRearDepthMeters = 50000f;

        /// <summary>Asset importance weight for defensive CAP zone seeding and filtering.</summary>
        public static float AssetImportance(bool isAirbase, TargetClass cls)
        {
            if (isAirbase)
            {
                return 3.0f;
            }
            switch (cls)
            {
                case TargetClass.Strategic:
                case TargetClass.Ship:
                case TargetClass.AircraftSpawn:
                    return 2.0f;
                case TargetClass.AirDefence:
                case TargetClass.Radar:
                    return 1.0f;
                default:
                    // Individual buildings, depots without strategic tag, vehicles, etc.
                    return 0.5f;
            }
        }

        /// <summary>
        /// Plans at most <see cref="DefenceZoneTuning.MaxZones"/> defensive CAP zones from <paramref name="assets"/>.
        /// <paramref name="enemyAirCheck"/> (optional) receives (center, isRear, capRadius) and returns true when enemy air
        /// is currently detected near that zone (for ground-alert gating and priority ranking).
        /// </summary>
        public static void Plan(
            IReadOnlyList<DefenceAsset> assets,
            in DefenceZoneTuning tuning,
            bool groundAlertOnly,
            Func<XZ, bool, float, bool> enemyAirCheck,
            List<DefenceZone> output)
        {
            output.Clear();
            if (assets == null || assets.Count == 0 || tuning.MaxZones <= 0)
            {
                return;
            }

            int n = assets.Count;
            int[] order = new int[n];
            for (int i = 0; i < n; i++)
            {
                order[i] = i;
            }
            // Seed with airbases first, then highest importance, then frontline before rear, then deterministic Id.
            Array.Sort(order, (a, b) =>
            {
                DefenceAsset da = assets[a];
                DefenceAsset db = assets[b];
                int c = db.IsAirbase.CompareTo(da.IsAirbase);
                if (c != 0) return c;
                c = db.Importance.CompareTo(da.Importance);
                if (c != 0) return c;
                c = da.IsRear.CompareTo(db.IsRear);
                if (c != 0) return c;
                return da.Id.CompareTo(db.Id);
            });

            float frontCluster = Math.Max(5000f, tuning.FrontClusterRadius);
            float rearCluster = Math.Max(frontCluster, tuning.RearClusterRadius);
            float frontCap = Math.Max(12000f, tuning.FrontCapRadius);
            float rearCap = Math.Max(frontCap, tuning.RearCapRadius);
            float minImp = Math.Max(0f, tuning.MinZoneImportance);

            bool[] used = new bool[n];
            var candidates = new List<DefenceZone>(8);

            for (int oi = 0; oi < n; oi++)
            {
                int seedIdx = order[oi];
                if (used[seedIdx])
                {
                    continue;
                }
                DefenceAsset seed = assets[seedIdx];
                float mergeRadius = seed.IsRear ? rearCluster : frontCluster;
                double mergeSq = (double)mergeRadius * mergeRadius;

                used[seedIdx] = true;
                double wSum = Math.Max(0.1f, seed.Importance);
                double sx = seed.Pos.X * wSum;
                double sz = seed.Pos.Z * wSum;
                float totalImp = seed.Importance;
                int count = 1;
                bool anyFront = !seed.IsRear;

                for (int oj = oi + 1; oj < n; oj++)
                {
                    int idx = order[oj];
                    if (used[idx])
                    {
                        continue;
                    }
                    DefenceAsset other = assets[idx];
                    double dx = other.Pos.X - seed.Pos.X;
                    double dz = other.Pos.Z - seed.Pos.Z;
                    if (dx * dx + dz * dz > mergeSq)
                    {
                        continue;
                    }
                    used[idx] = true;
                    float w = Math.Max(0.1f, other.Importance);
                    wSum += w;
                    sx += other.Pos.X * w;
                    sz += other.Pos.Z * w;
                    totalImp += other.Importance;
                    count++;
                    if (!other.IsRear)
                    {
                        anyFront = true;
                    }
                }

                // Filter out isolated minor buildings / depots that do not meet the zone importance threshold.
                if (totalImp < minImp)
                {
                    continue;
                }

                bool isRearZone = !anyFront;
                XZ center = seed.IsAirbase ? seed.Pos : new XZ(sx / wSum, sz / wSum);
                float capRadius = isRearZone ? rearCap : frontCap;
                bool enemyNear = enemyAirCheck != null && enemyAirCheck(center, isRearZone, capRadius);
                if (groundAlertOnly && !enemyNear)
                {
                    continue;
                }

                string key = !string.IsNullOrEmpty(seed.AnchorKey)
                    ? seed.AnchorKey
                    : BuildSectorKey(center, isRearZone);

                candidates.Add(new DefenceZone
                {
                    Center = center,
                    Importance = totalImp,
                    Count = count,
                    IsRear = isRearZone,
                    CapRadius = capRadius,
                    ZoneKey = key,
                    EnemyAirNear = enemyNear,
                });
            }

            // Rank candidate zones: active enemy air near first, then frontline before rear, then higher importance.
            candidates.Sort((a, b) =>
            {
                int c = b.EnemyAirNear.CompareTo(a.EnemyAirNear);
                if (c != 0) return c;
                c = a.IsRear.CompareTo(b.IsRear);
                if (c != 0) return c;
                c = b.Importance.CompareTo(a.Importance);
                if (c != 0) return c;
                return string.CompareOrdinal(a.ZoneKey, b.ZoneKey);
            });

            int limit = Math.Min(tuning.MaxZones, candidates.Count);
            for (int i = 0; i < limit; i++)
            {
                output.Add(candidates[i]);
            }
        }

        /// <summary>Stable quantized sector key (20 km grid) so CAP requests do not churn when minor buildings die.</summary>
        public static string BuildSectorKey(XZ pos, bool isRear)
        {
            int gx = (int)Math.Floor(pos.X / 20000.0);
            int gz = (int)Math.Floor(pos.Z / 20000.0);
            return (isRear ? "rear_" : "front_") + gx + "_" + gz;
        }
    }
}

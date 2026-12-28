using System.Collections.Generic;

namespace Nucleus.AI.Sensors
{
    /// <summary>
    /// Lightweight per-faction tracker recording which friendly sensor units recently detected each enemy missile
    /// (via <c>TargetDetector.DetectTarget</c> in <c>PerceptionPatches</c>).
    /// Used by <see cref="Brain.AuxSystems"/> so a power-hungry AWACS/laser aircraft (e.g. C-75 Mercator) can safely
    /// deactivate its radar to charge capacitors or fire its laser whenever another friendly radar is illuminating
    /// tracked Piledrivers, while keeping radar ON whenever it is the sole illuminator.
    /// </summary>
    internal static class MissileIlluminatorTracker
    {
        /// <summary>Longer than the 4 s between two scans of a radar, else another sensor drops out in every scan.</summary>
        public const float DefaultFreshnessSeconds = Pure.Brain.StealthEmconPlanner.CoverFreshSeconds;
        private const float OwnSeenWindowSeconds = 4.5f;
        private const float PruneIntervalSeconds = 10f;
        private const float StaleEntrySeconds = 15f;

        private struct Entry
        {
            public uint DetectorA;
            public float TimeA;
            public uint DetectorB;
            public float TimeB;
        }

        private static readonly Dictionary<FactionHQ, Dictionary<uint, Entry>> ByHq =
            new Dictionary<FactionHQ, Dictionary<uint, Entry>>(4);

        private static readonly List<uint> PruneBuf = new List<uint>(32);
        private static float _nextPruneAt;

        public static void Reset()
        {
            ByHq.Clear();
            PruneBuf.Clear();
            _nextPruneAt = 0f;
        }

        public static void Record(FactionHQ hq, uint missileId, uint detectorUnitId, float now)
        {
            if (hq == null || missileId == 0 || detectorUnitId == 0)
            {
                return;
            }
            if (!ByHq.TryGetValue(hq, out Dictionary<uint, Entry> map))
            {
                map = new Dictionary<uint, Entry>(32);
                ByHq[hq] = map;
            }
            if (map.TryGetValue(missileId, out Entry e))
            {
                if (e.DetectorA == detectorUnitId)
                {
                    e.TimeA = now;
                }
                else if (e.DetectorB == detectorUnitId)
                {
                    // Promote B to A so A is always the most recent detector.
                    e.DetectorB = e.DetectorA;
                    e.TimeB = e.TimeA;
                    e.DetectorA = detectorUnitId;
                    e.TimeA = now;
                }
                else
                {
                    e.DetectorB = e.DetectorA;
                    e.TimeB = e.TimeA;
                    e.DetectorA = detectorUnitId;
                    e.TimeA = now;
                }
                map[missileId] = e;
            }
            else
            {
                map[missileId] = new Entry
                {
                    DetectorA = detectorUnitId,
                    TimeA = now,
                    DetectorB = 0,
                    TimeB = 0f,
                };
            }

            if (now >= _nextPruneAt)
            {
                _nextPruneAt = now + PruneIntervalSeconds;
                PruneStale(now);
            }
        }

        /// <summary>
        /// Returns true when NO friendly detector other than <paramref name="selfUnitId"/> has detected
        /// <paramref name="missileId"/> within <paramref name="freshnessSeconds"/>.
        /// </summary>
        public static bool IsSoleIlluminator(
            FactionHQ hq,
            uint missileId,
            uint selfUnitId,
            float now,
            float freshnessSeconds = DefaultFreshnessSeconds)
        {
            if (hq == null || missileId == 0 || !ByHq.TryGetValue(hq, out Dictionary<uint, Entry> map)
                || !map.TryGetValue(missileId, out Entry e))
            {
                return true;
            }
            if (e.DetectorA != 0 && e.DetectorA != selfUnitId && (now - e.TimeA) <= freshnessSeconds)
            {
                return false;
            }
            if (e.DetectorB != 0 && e.DetectorB != selfUnitId && (now - e.TimeB) <= freshnessSeconds)
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Returns true when <paramref name="selfUnitId"/> is currently tracking at least one missile in
        /// <paramref name="missileIds"/> AND no other friendly sensor has detected that missile recently.
        /// </summary>
        public static bool IsSoleIlluminatorForAny(
            FactionHQ hq,
            IReadOnlyList<uint> missileIds,
            uint selfUnitId,
            float now,
            float freshnessSeconds = DefaultFreshnessSeconds)
        {
            if (hq == null || missileIds == null || missileIds.Count == 0 || selfUnitId == 0)
            {
                return false;
            }
            if (!ByHq.TryGetValue(hq, out Dictionary<uint, Entry> map))
            {
                return false;
            }
            for (int i = 0; i < missileIds.Count; i++)
            {
                uint mid = missileIds[i];
                if (mid == 0 || !map.TryGetValue(mid, out Entry e))
                {
                    continue;
                }
                bool selfFresh = (e.DetectorA == selfUnitId && (now - e.TimeA) <= OwnSeenWindowSeconds)
                    || (e.DetectorB == selfUnitId && (now - e.TimeB) <= OwnSeenWindowSeconds);
                if (!selfFresh)
                {
                    continue;
                }
                bool otherFresh = (e.DetectorA != 0 && e.DetectorA != selfUnitId && (now - e.TimeA) <= freshnessSeconds)
                    || (e.DetectorB != 0 && e.DetectorB != selfUnitId && (now - e.TimeB) <= freshnessSeconds);
                if (!otherFresh)
                {
                    return true;
                }
            }
            return false;
        }

        private static void PruneStale(float now)
        {
            foreach (KeyValuePair<FactionHQ, Dictionary<uint, Entry>> kv in ByHq)
            {
                Dictionary<uint, Entry> map = kv.Value;
                PruneBuf.Clear();
                foreach (KeyValuePair<uint, Entry> item in map)
                {
                    if ((now - item.Value.TimeA) > StaleEntrySeconds && (now - item.Value.TimeB) > StaleEntrySeconds)
                    {
                        PruneBuf.Add(item.Key);
                    }
                }
                for (int i = 0; i < PruneBuf.Count; i++)
                {
                    map.Remove(PruneBuf[i]);
                }
            }
        }
    }
}

using System.Collections.Generic;
using Nucleus.Pure.Brain;

namespace Nucleus.AI.Sensors
{
    /// <summary>
    /// Which friendly units detected each enemy aircraft / missile in the last seconds (fed by <c>OwnSensors.OnDetect</c>), so a stealth bot
    /// knows that a contact stays on the datalink without its own radar. Keeps ids only.
    /// </summary>
    internal static class DatalinkCoverage
    {
        private const float PruneInterval = 10f;
        private const float StaleSeconds = 15f;

        private static readonly Dictionary<FactionHQ, Dictionary<uint, TrackSources>> ByHq =
            new Dictionary<FactionHQ, Dictionary<uint, TrackSources>>(4);

        private static readonly List<uint> PruneBuf = new List<uint>(32);
        private static float _nextPruneAt;

        public static void Reset()
        {
            ByHq.Clear();
            PruneBuf.Clear();
            _nextPruneAt = 0f;
        }

        public static void Record(FactionHQ hq, uint targetId, uint detectorId, bool byRadar, float now)
        {
            if (hq == null || targetId == 0 || detectorId == 0)
            {
                return;
            }
            if (!ByHq.TryGetValue(hq, out Dictionary<uint, TrackSources> map))
            {
                map = new Dictionary<uint, TrackSources>(64);
                ByHq[hq] = map;
            }
            if (!map.TryGetValue(targetId, out TrackSources sources))
            {
                sources = new TrackSources();
                map[targetId] = sources;
            }
            sources.Record(detectorId, byRadar, now);
            if (now >= _nextPruneAt)
            {
                _nextPruneAt = now + PruneInterval;
                Prune(now);
            }
        }

        /// <summary>
        /// True when a friendly unit other than <paramref name="selfId"/> sees the contact now. A radar detection counts only while that
        /// radar is still on, so two stealth bots cannot both go silent on the strength of each other's last scan.
        /// </summary>
        public static bool CoveredByOther(FactionHQ hq, uint targetId, uint selfId, float now)
        {
            if (hq == null || targetId == 0 || !ByHq.TryGetValue(hq, out Dictionary<uint, TrackSources> map)
                || !map.TryGetValue(targetId, out TrackSources sources))
            {
                return false;
            }
            for (int i = 0; sources.NextOther(ref i, selfId, now, StealthEmconPlanner.CoverFreshSeconds, out uint id, out bool byRadar); i++)
            {
                if (UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit u) && u != null && !u.disabled && u.NetworkHQ == hq
                    && (!byRadar || (u.radar != null && u.radar.activated)))
                {
                    return true;
                }
            }
            return false;
        }

        private static void Prune(float now)
        {
            foreach (KeyValuePair<FactionHQ, Dictionary<uint, TrackSources>> kv in ByHq)
            {
                PruneBuf.Clear();
                foreach (KeyValuePair<uint, TrackSources> item in kv.Value)
                {
                    if (now - item.Value.LastAt > StaleSeconds)
                    {
                        PruneBuf.Add(item.Key);
                    }
                }
                for (int i = 0; i < PruneBuf.Count; i++)
                {
                    kv.Value.Remove(PruneBuf[i]);
                }
            }
        }
    }
}

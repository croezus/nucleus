using System;
using System.Collections.Generic;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// Tracks situational baseline hazards (e.g. <c>EnemyAirbase</c>, <c>EnemyCluster</c>) that friendly units have
    /// visually/RWR-scouted and confirmed free of enemy air defences. By default (<c>ttl &lt;= 0</c>), a cleared area
    /// stays cleared until an enemy air-defence unit is actually detected there (persistent negative knowledge).
    /// </summary>
    public sealed class ScoutedClearTracker
    {
        private readonly Dictionary<uint, double> _clearedUntil = new Dictionary<uint, double>(16);
        private readonly List<uint> _expired = new List<uint>(8);

        public int Count => _clearedUntil.Count;

        public void Clear()
        {
            _clearedUntil.Clear();
            _expired.Clear();
        }

        /// <summary>
        /// Marks hazard <paramref name="id"/> as scouted clear. When <paramref name="ttlSeconds"/> &lt;= 0,
        /// the clearance persists until explicitly invalidated by enemy AD detection.
        /// </summary>
        public void MarkClear(uint id, double now, double ttlSeconds = 0.0)
        {
            _clearedUntil[id] = ttlSeconds > 0.0 ? now + ttlSeconds : double.PositiveInfinity;
        }

        /// <summary>Invalidates clearance for <paramref name="id"/> (e.g. enemy AD unit detected near the area).</summary>
        public bool Invalidate(uint id)
        {
            return _clearedUntil.Remove(id);
        }

        /// <summary>True when hazard <paramref name="id"/> is currently scouted clear.</summary>
        public bool IsCleared(uint id, double now)
        {
            return _clearedUntil.TryGetValue(id, out double until) && now < until;
        }

        /// <summary>Removes any finite-TTL entries that have expired.</summary>
        public void Prune(double now)
        {
            if (_clearedUntil.Count == 0)
            {
                return;
            }
            _expired.Clear();
            foreach (KeyValuePair<uint, double> kv in _clearedUntil)
            {
                if (now >= kv.Value)
                {
                    _expired.Add(kv.Key);
                }
            }
            for (int i = 0; i < _expired.Count; i++)
            {
                _clearedUntil.Remove(_expired[i]);
            }
        }

        /// <summary>
        /// Pure visibility check: true when a friendly observer at (<paramref name="obsX"/>, <paramref name="obsY"/>,
        /// <paramref name="obsZ"/>) is within <paramref name="maxRange"/> horizontally of (<paramref name="areaX"/>,
        /// <paramref name="areaY"/>, <paramref name="areaZ"/>) and has unobstructed DEM line-of-sight (when DEM is ready).
        /// </summary>
        public static bool CanObserveArea(
            double obsX, float obsY, double obsZ,
            double areaX, float areaY, double areaZ,
            float maxRange, TerrainGrid terrain, bool earthCurvature = true)
        {
            if (!(maxRange > 0f))
            {
                return false;
            }
            double dx = areaX - obsX;
            double dz = areaZ - obsZ;
            if (dx * dx + dz * dz > (double)maxRange * maxRange)
            {
                return false;
            }
            if (terrain == null)
            {
                return true;
            }
            float effAreaY = Math.Max(areaY, terrain.SampleHeight(areaX, areaZ) + 15f);
            float effObsY = Math.Max(obsY, terrain.SampleHeight(obsX, obsZ) + 15f);
            return terrain.HasLineOfSight(obsX, effObsY, obsZ, areaX, effAreaY, areaZ, earthCurvature, 10f);
        }
    }
}

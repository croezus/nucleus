using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// Stable, unique ids of the situational baseline hazards on a faction's risk map. They share the threat table with unit ids,
    /// so they live in the top id range (<see cref="IsHazard"/>): ground clusters 0xE0000000-0xEFFFFFFF by their bucket, airbases
    /// from 0xF1000000 by name. 0xF0000000 and up is left to the synthetic dev threats.
    /// </summary>
    public sealed class HazardIds
    {
        private const uint ClusterBase = 0xE0000000u;
        private const uint AirbaseBase = 0xF1000000u;
        private const uint CoordMask = 0x3FFFu;

        private readonly Dictionary<string, uint> _airbases = new Dictionary<string, uint>(16, StringComparer.Ordinal);

        /// <summary>The id of an airbase by its unique registry name: given on first sight, kept when other bases disappear.</summary>
        public uint Airbase(string key)
        {
            if (!_airbases.TryGetValue(key, out uint id))
            {
                id = AirbaseBase + (uint)_airbases.Count;
                _airbases.Add(key, id);
            }
            return id;
        }

        /// <summary>The id of the ground cluster bucket (<paramref name="cx"/>, <paramref name="cz"/>): unique within +-8192 buckets.</summary>
        public static uint Cluster(int cx, int cz)
        {
            return ClusterBase | (((uint)cx & CoordMask) << 14) | ((uint)cz & CoordMask);
        }

        public static bool IsHazard(uint id) => (id & 0xE0000000u) != 0u;
    }
}

using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Airfield
{
    /// <summary>
    /// Hangars an aircraft type cannot leave at the moment (TX1): something stands on the taxiway, or the type is too large for it.
    /// After <see cref="Limit"/> returns in a row the type is not launched from that hangar for a while, then one launch tries again.
    /// </summary>
    public sealed class TaxiFailures
    {
        public const int Limit = 2;
        /// <summary>A return within this time after the spawn counts; later ones are queues and battle damage, unless the aircraft got stuck.</summary>
        public const double QuickReturnSeconds = 75.0;
        /// <summary>Pause after the second return in a row; each further one adds as much again.</summary>
        public const double PauseSeconds = 300.0;
        public const double LongestPauseSeconds = 900.0;
        /// <summary>Returns are forgotten after this time without another one.</summary>
        public const double MemorySeconds = 1200.0;

        private readonly Dictionary<(int hangar, string type), (int count, double last)> _returns
            = new Dictionary<(int hangar, string type), (int count, double last)>();

        /// <summary>
        /// The aircraft went back without a takeoff. Returns the returns in a row, 0 when this one does not count. An aircraft that got
        /// <paramref name="stuck"/> on the way counts however long it taxied (tracker #89: back after 157 s, sent out again at once).
        /// </summary>
        public int Returned(int hangar, string type, double spawnedAt, double now, bool stuck = false)
        {
            if (!stuck && now - spawnedAt > QuickReturnSeconds)
            {
                return 0;
            }
            var key = (hangar, type);
            int count = _returns.TryGetValue(key, out var r) && now - r.last < MemorySeconds ? r.count + 1 : 1;
            _returns[key] = (count, now);
            return count;
        }

        /// <summary>The aircraft reached the runway: the way is free.</summary>
        public void Departed(int hangar, string type)
        {
            _returns.Remove((hangar, type));
        }

        public bool Blocked(int hangar, string type, double now)
        {
            return _returns.TryGetValue((hangar, type), out var r) && r.count >= Limit
                && now - r.last < Math.Min(LongestPauseSeconds, PauseSeconds * (r.count - Limit + 1));
        }

        public void Clear()
        {
            _returns.Clear();
        }
    }
}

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

        /// <summary>
        /// Returns in a row, from two or more hangars, after which no plane is launched from the airbase (TX8). Each hangar and type for itself
        /// takes two: three hangars and nine types sent 77 aircraft to the same blocked spot (tracker #148).
        /// </summary>
        public const int AirbaseLimit = 4;

        private readonly Dictionary<int, (int count, double last, int hangar, bool several)> _airbases
            = new Dictionary<int, (int count, double last, int hangar, bool several)>();
        private readonly Dictionary<(int hangar, string type), (int count, double last)> _returns
            = new Dictionary<(int hangar, string type), (int count, double last)>();

        /// <summary>
        /// The aircraft went back without a takeoff. Returns the returns in a row, 0 when this one does not count. An aircraft that got
        /// <paramref name="stuck"/> on the way counts however long it taxied (tracker #89: back after 157 s, sent out again at once).
        /// </summary>
        public int Returned(int hangar, string type, double spawnedAt, double now, bool stuck = false, int airbase = 0)
        {
            if (!stuck && now - spawnedAt > QuickReturnSeconds)
            {
                return 0;
            }
            var key = (hangar, type);
            int count = _returns.TryGetValue(key, out var r) && now - r.last < MemorySeconds ? r.count + 1 : 1;
            _returns[key] = (count, now);
            if (airbase != 0)
            {
                bool again = _airbases.TryGetValue(airbase, out var b) && now - b.last < MemorySeconds;
                _airbases[airbase] = (again ? b.count + 1 : 1, now, hangar, again && (b.several || b.hangar != hangar));
            }
            return count;
        }

        /// <summary>The aircraft reached the runway: the way is free.</summary>
        public void Departed(int hangar, string type, int airbase = 0)
        {
            _returns.Remove((hangar, type));
            _airbases.Remove(airbase);
        }

        public bool Blocked(int hangar, string type, double now)
        {
            return _returns.TryGetValue((hangar, type), out var r) && r.count >= Limit
                && now - r.last < Pause(r.count - Limit);
        }

        private static double Pause(int furtherReturns) => Math.Min(LongestPauseSeconds, PauseSeconds * (furtherReturns + 1));

        /// <summary>
        /// No aircraft gets from the hangars of the <paramref name="airbase"/> to its runway, whatever the type: planes are not launched there.
        /// </summary>
        public bool AirbaseBlocked(int airbase, double now)
        {
            return _airbases.TryGetValue(airbase, out var b) && b.several && b.count >= AirbaseLimit && now - b.last < Pause(b.count - AirbaseLimit);
        }

        public void Clear()
        {
            _airbases.Clear();
            _returns.Clear();
        }
    }
}

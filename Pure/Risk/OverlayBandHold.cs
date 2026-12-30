namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// The altitude band the risk map picture shows when it follows an aircraft: a new band is taken after it has lasted
    /// <see cref="HoldSeconds"/>, so an aircraft at the edge of two bands does not make the picture flicker. Another aircraft, or a
    /// picture nobody looked at for a while, gets its band at once.
    /// </summary>
    public sealed class OverlayBandHold
    {
        public const double HoldSeconds = 2.0;
        /// <summary>Not asked for this long (map closed): the band held is out of date.</summary>
        public const double StaleSeconds = 5.0;

        private uint _key;
        private int _shown = -1;
        private int _pending = -1;
        private double _pendingSince;
        private double _askedAt;

        /// <summary>The band to show for aircraft <paramref name="key"/>, which is in <paramref name="band"/> now.</summary>
        public int Of(uint key, int band, double now)
        {
            bool fresh = _shown < 0 || key != _key || now < _askedAt || now - _askedAt > StaleSeconds;
            _key = key;
            _askedAt = now;
            if (fresh || band == _shown)
            {
                _shown = band;
                _pending = -1;
                return _shown;
            }
            if (band != _pending)
            {
                _pending = band;
                _pendingSince = now;
            }
            else if (now - _pendingSince >= HoldSeconds)
            {
                _shown = band;
                _pending = -1;
            }
            return _shown;
        }

        public void Reset()
        {
            _shown = -1;
            _pending = -1;
        }

        /// <summary>The next step of the band key: auto, then each band from the lowest up, then auto again.</summary>
        public static void Cycle(ref bool auto, ref int band)
        {
            if (auto)
            {
                auto = false;
                band = 0;
            }
            else if (band >= RiskBands.Count - 1)
            {
                auto = true;
            }
            else
            {
                band++;
            }
        }
    }
}

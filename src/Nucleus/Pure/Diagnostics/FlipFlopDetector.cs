using Nucleus.Pure.Collections;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>Detects too many switches in a time window (mode flip-flop). Reports at most once per window.</summary>
    public sealed class FlipFlopDetector
    {
        private readonly RingBuffer<double> _times = new RingBuffer<double>(8);
        private double _lastReport = double.NegativeInfinity;

        /// <summary>Records a switch at <paramref name="now"/>; true when more than <paramref name="maxSwitches"/> happened within <paramref name="windowSeconds"/>.</summary>
        public bool Record(double now, int maxSwitches, double windowSeconds)
        {
            if (maxSwitches < 1)
            {
                maxSwitches = 1;
            }
            _times.Resize(maxSwitches + 1);
            _times.Add(now);
            if (_times.Count < _times.Capacity)
            {
                return false;
            }
            if (now - _times[0] > windowSeconds || now - _lastReport < windowSeconds)
            {
                return false;
            }
            _lastReport = now;
            return true;
        }

        public void Reset()
        {
            _times.Clear();
            _lastReport = double.NegativeInfinity;
        }
    }
}

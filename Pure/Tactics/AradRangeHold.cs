using System.Collections.Generic;

namespace Nucleus.Pure.Tactics
{
    /// <summary>
    /// SP3: how long a bot has held its anti-radar missiles to close in on each radar (<see cref="AgLaunchRange.ShouldCloseInWithArad"/>).
    /// Asked in the frames in which the missile could be fired, so time without sight or range does not count.
    /// </summary>
    public sealed class AradRangeHold
    {
        public const float MaxSeconds = 20f;
        /// <summary>A longer break between two questions: the radar was out of sight or out of range.</summary>
        private const float GapSeconds = 1f;

        private struct Entry
        {
            public float Held;
            public float LastAt;
        }

        private readonly Dictionary<uint, Entry> _held = new Dictionary<uint, Entry>();

        /// <summary>Counts the time since the last question; false = held long enough, fire.</summary>
        public bool Holds(uint target, float now)
        {
            if (_held.TryGetValue(target, out Entry e))
            {
                float dt = now - e.LastAt;
                if (dt > 0f && dt <= GapSeconds)
                {
                    e.Held += dt;
                }
            }
            e.LastAt = now;
            _held[target] = e;
            return e.Held < MaxSeconds;
        }

        public void Clear() => _held.Clear();
    }
}

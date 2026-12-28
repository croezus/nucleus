using System.Collections.Generic;

namespace Nucleus.Pure.Assist
{
    /// <summary>
    /// The F4 "spoofed missile" rule (FreeFalcon <c>mdefeat.cpp:118-156</c>): once a missile's range to its target has been
    /// opening for a skill-dependent time (<c>PilotSkill.SpoofSeconds</c>) without a break, the missile counts as defeated. Pure state per missile id; the caller
    /// feeds one range sample per missile per tick and forgets the ids that are gone.
    /// </summary>
    public sealed class SpoofTracker
    {
        private struct Entry
        {
            public float LastRange;
            public double OpenSince; // NaN while closing
            public int Seen;         // tick stamp of the last sample
        }

        private readonly Dictionary<uint, Entry> _entries = new Dictionary<uint, Entry>();
        private readonly List<uint> _gone = new List<uint>();
        private int _tick;

        /// <summary>Range must grow by more than this between samples to count as opening, m (noise of a missile flying abeam).</summary>
        public float OpeningEpsilon = 1f;

        public int Count => _entries.Count;

        /// <summary>Opening time a pilot of <paramref name="skill"/> (0..2) needs before the missile counts as defeated, s.</summary>
        public static float Needed(float skill, float minSeconds)
        {
            float t = Brain.PilotSkill.SpoofSeconds.At(skill);
            return t < minSeconds ? minSeconds : t;
        }

        /// <summary>Starts a sampling pass. Missiles not sampled before the next <see cref="EndTick"/> are forgotten.</summary>
        public void BeginTick()
        {
            _tick++;
        }

        /// <summary>
        /// One sample. Returns the time the range has been opening, s (0 while closing or on the first sample).
        /// </summary>
        public double Sample(uint missileId, float range, double now)
        {
            if (!_entries.TryGetValue(missileId, out Entry e))
            {
                _entries[missileId] = new Entry { LastRange = range, OpenSince = double.NaN, Seen = _tick };
                return 0d;
            }
            if (range > e.LastRange + OpeningEpsilon)
            {
                if (double.IsNaN(e.OpenSince))
                {
                    e.OpenSince = now;
                }
            }
            else if (range < e.LastRange - OpeningEpsilon)
            {
                e.OpenSince = double.NaN;
            }
            e.LastRange = range;
            e.Seen = _tick;
            _entries[missileId] = e;
            return double.IsNaN(e.OpenSince) ? 0d : now - e.OpenSince;
        }

        /// <summary>Forgets one missile (destroyed by the rule).</summary>
        public void Forget(uint missileId)
        {
            _entries.Remove(missileId);
        }

        /// <summary>Drops the missiles that were not sampled in this pass.</summary>
        public void EndTick()
        {
            _gone.Clear();
            foreach (KeyValuePair<uint, Entry> kv in _entries)
            {
                if (kv.Value.Seen != _tick)
                {
                    _gone.Add(kv.Key);
                }
            }
            for (int i = 0; i < _gone.Count; i++)
            {
                _entries.Remove(_gone[i]);
            }
        }

        public void Clear()
        {
            _entries.Clear();
            _tick = 0;
        }
    }
}

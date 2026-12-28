using System.Collections.Generic;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>
    /// Collapses repeated log lines: the first one is printed, repeats inside the window are counted,
    /// and <see cref="Flush"/> reports the count once the window has passed. Not thread-safe.
    /// </summary>
    public sealed class LogDeduper
    {
        public struct Repeat
        {
            public string Message;
            public int Tag;
            public int Count;
        }

        private struct Entry
        {
            public double LastShown;
            public int Suppressed;
            public int Tag;
        }

        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>();
        private readonly List<string> _expired = new List<string>();

        public LogDeduper(double windowSeconds)
        {
            WindowSeconds = windowSeconds;
        }

        public double WindowSeconds { get; set; }

        public int TrackedCount => _entries.Count;

        /// <summary>True if <paramref name="message"/> should be printed now. <paramref name="tag"/> is returned by <see cref="Flush"/> (e.g. the level).</summary>
        public bool ShouldLog(string message, int tag, double now)
        {
            if (WindowSeconds <= 0)
            {
                return true;
            }
            if (_entries.TryGetValue(message, out Entry entry) && now - entry.LastShown < WindowSeconds)
            {
                entry.Suppressed++;
                _entries[message] = entry;
                return false;
            }
            _entries[message] = new Entry { LastShown = now, Tag = tag };
            return true;
        }

        /// <summary>Adds lines whose window ended with hidden repeats to <paramref name="output"/> and forgets all expired lines.</summary>
        public void Flush(double now, List<Repeat> output)
        {
            _expired.Clear();
            foreach (KeyValuePair<string, Entry> pair in _entries)
            {
                if (now - pair.Value.LastShown >= WindowSeconds)
                {
                    _expired.Add(pair.Key);
                    if (pair.Value.Suppressed > 0)
                    {
                        output.Add(new Repeat { Message = pair.Key, Tag = pair.Value.Tag, Count = pair.Value.Suppressed });
                    }
                }
            }
            foreach (string key in _expired)
            {
                _entries.Remove(key);
            }
        }

        public void Clear() => _entries.Clear();
    }
}

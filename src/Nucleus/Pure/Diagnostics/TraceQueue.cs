using System;
using System.Threading;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>
    /// Bounded double buffer between the game thread (many producers calls, no allocation) and the writer thread (one consumer).
    /// When full, new events are dropped and counted rather than blocking the game.
    /// </summary>
    public sealed class TraceQueue
    {
        private readonly object _lock = new object();
        private TraceEvent[] _front;
        private TraceEvent[] _back;
        private int _count;
        private long _dropped;

        public TraceQueue(int capacity)
        {
            capacity = Math.Max(16, capacity);
            _front = new TraceEvent[capacity];
            _back = new TraceEvent[capacity];
        }

        public long Dropped => Interlocked.Read(ref _dropped);

        public bool Enqueue(in TraceEvent e)
        {
            lock (_lock)
            {
                if (_count == _front.Length)
                {
                    _dropped++;
                    return false;
                }
                _front[_count++] = e;
                return true;
            }
        }

        /// <summary>
        /// Consumer only. Returns the queued events in <paramref name="batch"/>[0..count).
        /// The batch stays valid until the next call; clear it after use so strings can be collected.
        /// </summary>
        public int Swap(out TraceEvent[] batch)
        {
            lock (_lock)
            {
                batch = _front;
                int count = _count;
                _front = _back;
                _back = batch;
                _count = 0;
                return count;
            }
        }
    }
}

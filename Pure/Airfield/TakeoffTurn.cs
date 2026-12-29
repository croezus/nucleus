using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Airfield
{
    /// <summary>
    /// Who may use the runway next (TX9). The game gives the only place in <c>Runway.takeoffQueue</c> to whoever asks first within 100 m of the
    /// start, also to one that stands behind the first in line; then both wait for each other.
    /// </summary>
    public static class TakeoffTurn
    {
        /// <summary>How much farther from the start the holder must be to lose its place, m. Keeps two side by side from swapping.</summary>
        public const float YieldMeters = 8f;
        /// <summary>An evicted aircraft does not get the place again for this long, s.</summary>
        public const float BanSeconds = 30f;
        /// <summary>Longest gap between two aircraft of one line, beyond both radii, m.</summary>
        public const float LineGap = 20f;
        /// <summary>Gap to the one ahead at which an aircraft in line stops, beyond both radii, m. The game never quite stops it.</summary>
        public const float StopGap = 5f;

        /// <summary>The holder gives its place to the one that asks. Fixed: a player, or already on its takeoff roll.</summary>
        public static bool Yields(float holderToStart, float querierToStart, bool holderFixed)
        {
            return !holderFixed && holderToStart >= querierToStart + YieldMeters;
        }

        /// <summary>The other aircraft, seen along the nose and to the side, is the next one in the same line.</summary>
        public static bool IsAhead(float along, float side, float radii)
        {
            float distance = (float)Math.Sqrt(along * along + side * side);
            return along > 0f && along >= 0.5f * distance && distance < radii + LineGap;
        }

        public static bool MustBrake(float distance, float radii)
        {
            return distance < radii + StopGap;
        }
    }

    /// <summary>
    /// How long the head of a takeoff queue has left a free runway unused. A landing or a takeoff roll stops the clock: evicting an aircraft that
    /// only waited for one gave its place to the aircraft behind it (TX9).
    /// </summary>
    public sealed class HeadWait
    {
        private uint _head;
        private double _since;

        /// <summary>True once the head must go.</summary>
        public bool Evict(uint head, bool moving, bool busy, double now, float limit)
        {
            if (head != _head || busy)
            {
                _head = head;
                _since = now;
                return false;
            }
            return !moving && now - _since > limit;
        }

        public void Clear()
        {
            _head = 0;
        }
    }

    /// <summary>
    /// Aircraft that stand behind one that waits for its takeoff clearance, however long the line is. The game resets the stuck timer of the
    /// waiting one only and sends the others back to the hangar (TX9).
    /// </summary>
    public sealed class TakeoffLine
    {
        /// <summary>Longest wait behind another one, s: a line that does not move at all must dissolve.</summary>
        public const double MaxSeconds = 300.0;
        private const double Fresh = 2.0;

        private readonly Dictionary<uint, double> _waiting = new Dictionary<uint, double>();
        private readonly Dictionary<uint, (double from, double last)> _inLine = new Dictionary<uint, (double from, double last)>();

        /// <summary>The aircraft waits for its clearance now.</summary>
        public void Waits(uint id, double now)
        {
            _waiting[id] = now;
        }

        /// <summary>True when the leader waits, itself or behind another one; the follower then waits too.</summary>
        public bool Follows(uint id, uint leader, double now)
        {
            if (!_waiting.TryGetValue(leader, out double seen) || now - seen > Fresh)
            {
                return false;
            }
            double from = _inLine.TryGetValue(id, out (double from, double last) mine) && now - mine.last < 10.0 ? mine.from : now;
            _inLine[id] = (from, now);
            if (now - from > MaxSeconds)
            {
                return false;
            }
            _waiting[id] = now;
            return true;
        }

        public void Forget(uint id)
        {
            _waiting.Remove(id);
            _inLine.Remove(id);
        }

        public void Clear()
        {
            _waiting.Clear();
            _inLine.Clear();
        }
    }
}

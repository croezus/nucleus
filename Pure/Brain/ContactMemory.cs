using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>The sensor that produced a sighting.</summary>
    public enum SenseLane : byte
    {
        /// <summary>The pilot's own eyes (<see cref="Vision"/>).</summary>
        Visual,
        /// <summary>The bot's own radar (a vanilla radar detection).</summary>
        Radar,
        /// <summary>The RWR: bearing only, never "seen".</summary>
        Rwr,
    }

    /// <summary>
    /// One pilot's memory of own sightings per sensor (0.16.2, R4; FreeFalcon <c>sensorState</c> / last-seen time per sensor).
    /// Fixed slots, the oldest overwritten; a slot keeps an opaque tag (the unit) so a contact the faction does not track can still be
    /// listed. "Seen" means the eyes or the radar within the memory window; the RWR only records a bearing time.
    /// </summary>
    public sealed class ContactMemory
    {
        public const int Slots = 16;
        private const int Lanes = 3;

        private readonly uint[] _ids = new uint[Slots];
        private readonly float[] _last = new float[Slots * Lanes];
        private readonly float[] _since = new float[Slots];
        private readonly byte[] _lastLane = new byte[Slots];
        private readonly object[] _tags = new object[Slots];

        public ContactMemory()
        {
            Clear();
        }

        public void Clear()
        {
            for (int i = 0; i < Slots; i++)
            {
                _ids[i] = 0;
                _since[i] = float.NaN;
                _lastLane[i] = 0;
                _tags[i] = null;
                for (int l = 0; l < Lanes; l++)
                {
                    _last[i * Lanes + l] = float.NegativeInfinity;
                }
            }
        }

        /// <summary>
        /// Records a sighting of <paramref name="id"/> by <paramref name="lane"/>. Returns true when it is a fresh own sighting (eyes or
        /// radar): the first, or the first after more than <paramref name="memory"/> s with neither; <paramref name="gap"/> = seconds since
        /// the last own sighting (+∞ for the first). An RWR mark never returns true.
        /// </summary>
        public bool Mark(uint id, SenseLane lane, float now, float memory, object tag, out float gap)
        {
            gap = float.PositiveInfinity;
            if (id == 0)
            {
                return false;
            }
            int slot = Find(id);
            if (slot < 0)
            {
                slot = Oldest();
                _ids[slot] = id;
                _since[slot] = float.NaN;
                _tags[slot] = null;
                for (int l = 0; l < Lanes; l++)
                {
                    _last[slot * Lanes + l] = float.NegativeInfinity;
                }
            }
            if (tag != null)
            {
                _tags[slot] = tag;
            }
            int li = slot * Lanes + (int)lane;
            if (lane == SenseLane.Rwr)
            {
                _last[li] = now;
                return false;
            }
            float lastOwn = LastOwnAt(slot);
            gap = float.IsNegativeInfinity(lastOwn) ? float.PositiveInfinity : now - lastOwn;
            bool fresh = gap > memory;
            if (fresh)
            {
                _since[slot] = now;
            }
            _last[li] = now;
            _lastLane[slot] = (byte)lane;
            return fresh;
        }

        /// <summary>Last own (eyes or radar) sighting, −∞ when never.</summary>
        public float LastOwn(uint id)
        {
            int slot = Find(id);
            return slot < 0 ? float.NegativeInfinity : LastOwnAt(slot);
        }

        /// <summary>Last sighting by <paramref name="lane"/>, −∞ when never.</summary>
        public float Last(uint id, SenseLane lane)
        {
            int slot = Find(id);
            return slot < 0 ? float.NegativeInfinity : _last[slot * Lanes + (int)lane];
        }

        /// <summary>Start of the current run of own sightings, NaN when never seen.</summary>
        public float Since(uint id)
        {
            int slot = Find(id);
            return slot < 0 ? float.NaN : _since[slot];
        }

        /// <summary>The lane of the last own sighting (eyes when never seen).</summary>
        public SenseLane LastLane(uint id)
        {
            int slot = Find(id);
            return slot < 0 ? SenseLane.Visual : (SenseLane)_lastLane[slot];
        }

        /// <summary>True when an own sighting is at most <paramref name="memory"/> s old.</summary>
        public bool Seen(uint id, float now, float memory) => now - LastOwn(id) <= memory;

        /// <summary>Vanilla <c>TrackingInfo.GetPosition</c> follows the live unit for this long after the last spot, s.</summary>
        public const float DatalinkLiveSeconds = 4f;

        /// <summary>
        /// The time a faction-database position belongs to: now while vanilla still returns the live position, afterwards the end of that
        /// window (<c>GetPosition</c> stores the live position it returns, so the frozen one is about that old, not as old as the spot).
        /// </summary>
        public static float DatalinkStateAt(float now, float spottedAt) => Math.Min(now, spottedAt + DatalinkLiveSeconds);

        /// <summary>Two datalink positions must be this far apart in time to give a velocity, s.</summary>
        public const float TrackSeconds = 0.5f;

        /// <summary>
        /// V34: the velocity a pilot reads from two datalink positions; false while they are too close in time (or the picture is frozen), or
        /// when no aircraft flies like that.
        /// </summary>
        public static bool TrackVelocity(Vec3 from, float fromAt, Vec3 to, float toAt, out Vec3 velocity)
        {
            velocity = Vec3.Zero;
            float dt = toAt - fromAt;
            if (dt < TrackSeconds)
            {
                return false;
            }
            Vec3 v = (to - from) * (1f / dt);
            if (v.Length > MaxTrackSpeed)
            {
                return false;
            }
            velocity = v;
            return true;
        }

        /// <summary>Faster than this between two positions is a jump of the picture, not a flight, m/s.</summary>
        private const float MaxTrackSpeed = 1500f;

        public uint IdAt(int slot) => _ids[slot];

        public object TagAt(int slot) => _tags[slot];

        public float LastOwnAtSlot(int slot) => LastOwnAt(slot);

        private float LastOwnAt(int slot) => Math.Max(_last[slot * Lanes + (int)SenseLane.Visual], _last[slot * Lanes + (int)SenseLane.Radar]);

        private int Find(uint id)
        {
            if (id == 0)
            {
                return -1;
            }
            for (int i = 0; i < Slots; i++)
            {
                if (_ids[i] == id)
                {
                    return i;
                }
            }
            return -1;
        }

        private int Oldest()
        {
            int oldest = 0;
            float best = float.PositiveInfinity;
            for (int i = 0; i < Slots; i++)
            {
                if (_ids[i] == 0)
                {
                    return i;
                }
                float t = Math.Max(LastOwnAt(i), _last[i * Lanes + (int)SenseLane.Rwr]);
                if (t < best)
                {
                    best = t;
                    oldest = i;
                }
            }
            return oldest;
        }
    }
}

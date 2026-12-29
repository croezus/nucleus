namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// The last few detections of one contact: which unit saw it, with radar or by eye, and when. A unit's radar and visual detections are
    /// separate records, because a radar detection stops counting when that radar goes off.
    /// </summary>
    public sealed class TrackSources
    {
        public const int Capacity = 4;

        private readonly uint[] _ids = new uint[Capacity];
        private readonly bool[] _byRadar = new bool[Capacity];
        private readonly float[] _times = new float[Capacity];

        /// <summary>Time of the newest record.</summary>
        public float LastAt { get; private set; } = float.NegativeInfinity;

        /// <summary>Stores a detection; when all slots are used it replaces the oldest one.</summary>
        public void Record(uint detectorId, bool byRadar, float now)
        {
            if (detectorId == 0)
            {
                return;
            }
            LastAt = now;
            int slot = 0;
            for (int i = 0; i < Capacity; i++)
            {
                if (_ids[i] == detectorId && _byRadar[i] == byRadar)
                {
                    slot = i;
                    break;
                }
                if (_ids[slot] != 0 && (_ids[i] == 0 || _times[i] < _times[slot]))
                {
                    slot = i;
                }
            }
            _ids[slot] = detectorId;
            _byRadar[slot] = byRadar;
            _times[slot] = now;
        }

        /// <summary>
        /// The next record at or after <paramref name="index"/> that is fresh and not from <paramref name="selfId"/>; false when there is none.
        /// The caller checks that the detector still works, then goes on from <paramref name="index"/> + 1.
        /// </summary>
        public bool NextOther(ref int index, uint selfId, float now, float freshSeconds, out uint detectorId, out bool byRadar)
        {
            for (; index < Capacity; index++)
            {
                uint id = _ids[index];
                if (id != 0 && id != selfId && now - _times[index] <= freshSeconds)
                {
                    detectorId = id;
                    byRadar = _byRadar[index];
                    return true;
                }
            }
            detectorId = 0;
            byRadar = false;
            return false;
        }
    }
}

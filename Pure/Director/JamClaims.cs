using System.Collections.Generic;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// Which aircraft of one side jams which emitter. One powered pod blinds a radar out to its listed range, so a second jammer on it adds
    /// nothing: it takes another radar or saves its charge. A claim that is not renewed ends by itself.
    /// </summary>
    public sealed class JamClaims
    {
        /// <summary>Pods choose their targets every 0.25 s; a claim not renewed for this long is free, s.</summary>
        public const double FreshSeconds = 1.0;

        private struct Entry
        {
            public uint BotId;
            public bool Assigned;
            public double At;
        }

        private readonly Dictionary<uint, Entry> _byTarget = new Dictionary<uint, Entry>(16);
        private readonly List<uint> _scratch = new List<uint>(16);

        public int Count => _byTarget.Count;

        /// <param name="assigned">The Director sent this aircraft to jam this very radar: it goes before one that only found it in range.</param>
        public bool TakenByOther(uint targetId, uint botId, bool assigned, double now)
            => _byTarget.TryGetValue(targetId, out Entry e) && e.BotId != botId && Fresh(e, now) && (!assigned || e.Assigned);

        /// <summary>Takes or renews the claim. False = another aircraft keeps it (both may still jam, e.g. against a missile at oneself).</summary>
        public bool Claim(uint targetId, uint botId, bool assigned, double now)
        {
            if (targetId == 0 || botId == 0 || TakenByOther(targetId, botId, assigned, now))
            {
                return false;
            }
            _byTarget[targetId] = new Entry { BotId = botId, Assigned = assigned, At = now };
            return true;
        }

        public void Prune(double now)
        {
            _scratch.Clear();
            foreach (KeyValuePair<uint, Entry> pair in _byTarget)
            {
                if (!Fresh(pair.Value, now))
                {
                    _scratch.Add(pair.Key);
                }
            }
            for (int i = 0; i < _scratch.Count; i++)
            {
                _byTarget.Remove(_scratch[i]);
            }
        }

        private static bool Fresh(in Entry e, double now) => now - e.At <= FreshSeconds;
    }
}

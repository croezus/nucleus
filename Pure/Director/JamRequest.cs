using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>Why a faction unit or the Director requested offensive radar jamming on an enemy emitter.</summary>
    public enum JamRequestReason : byte
    {
        /// <summary>An AI pilot was locked/painted by a surface radar SAM.</summary>
        LockedBySam = 0,
        /// <summary>A striker's target or approach corridor is blocked by an active radar SAM.</summary>
        StrikeBlocked = 1,
        /// <summary>The FactionDirector's risk check flagged a radar SAM blocking a Strike request (NeedSead / Reject).</summary>
        DirectorStrike = 2,
        /// <summary>Autonomous EW self-designation.</summary>
        Autonomous = 3,
        /// <summary>Enemy AWACS (radome) tracked by the faction — jam in the meantime while Scimitar hunters engage.</summary>
        EnemyAwacs = 4,
        /// <summary>A friendly human player on a Strike/SEAD run is approaching an active enemy radar SAM.</summary>
        PlayerStrike = 5,
    }

    /// <summary>One active faction jam request targeting an enemy radar/SAM emitter.</summary>
    public struct JamRequest
    {
        public uint TargetId;
        public XZ Pos;
        public float Priority;
        public JamRequestReason Reason;
        public uint RequesterId;
        public double CreatedAt;
        public double ExpiresAt;
        public uint ServicingBotId;
        public double LastJammedAt;

        public bool IsServiced(double now, double graceSeconds = 2.0) =>
            ServicingBotId != 0 && now - LastJammedAt <= graceSeconds;
    }

    /// <summary>
    /// Pure per-faction board of active offensive jamming requests (AI pilot self-requests + Director requests).
    /// Bounded in size with deduplication by <see cref="JamRequest.TargetId"/> and automatic expiry pruning.
    /// </summary>
    public sealed class JamRequestBoard
    {
        public const int MaxRequests = 16;

        private readonly List<JamRequest> _items = new List<JamRequest>(MaxRequests);

        public IReadOnlyList<JamRequest> Items => _items;

        public int Count => _items.Count;

        public void Clear() => _items.Clear();

        /// <summary>
        /// Posts or refreshes a jam request for <paramref name="targetId"/>. Returns <c>true</c> when a new entry was created
        /// (as opposed to refreshing an existing one).
        /// </summary>
        public bool Post(uint targetId, XZ pos, float priority, JamRequestReason reason, uint requesterId, double now, double ttlSeconds)
        {
            if (targetId == 0 || ttlSeconds <= 0.0)
            {
                return false;
            }
            double expires = now + ttlSeconds;
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].TargetId == targetId)
                {
                    JamRequest existing = _items[i];
                    existing.Pos = pos;
                    if (priority >= existing.Priority)
                    {
                        existing.Priority = priority;
                        existing.Reason = reason;
                        existing.RequesterId = requesterId;
                    }
                    if (expires > existing.ExpiresAt)
                    {
                        existing.ExpiresAt = expires;
                    }
                    _items[i] = existing;
                    return false;
                }
            }

            if (_items.Count >= MaxRequests)
            {
                int worst = 0;
                for (int i = 1; i < _items.Count; i++)
                {
                    if (_items[i].Priority < _items[worst].Priority)
                    {
                        worst = i;
                    }
                }
                if (priority <= _items[worst].Priority)
                {
                    return false;
                }
                _items.RemoveAt(worst);
            }

            _items.Add(new JamRequest
            {
                TargetId = targetId,
                Pos = pos,
                Priority = priority,
                Reason = reason,
                RequesterId = requesterId,
                CreatedAt = now,
                ExpiresAt = expires,
                ServicingBotId = 0,
                LastJammedAt = double.NegativeInfinity,
            });
            return true;
        }

        /// <summary>Records that <paramref name="jammerBotId"/> is actively jamming <paramref name="targetId"/>.</summary>
        public void MarkServiced(uint targetId, uint jammerBotId, double now)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].TargetId == targetId)
                {
                    JamRequest r = _items[i];
                    r.ServicingBotId = jammerBotId;
                    r.LastJammedAt = now;
                    _items[i] = r;
                    return;
                }
            }
        }

        /// <summary>Removes expired requests (and optionally a dead unit via <see cref="Remove"/>).</summary>
        public void Prune(double now)
        {
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                if (now >= _items[i].ExpiresAt)
                {
                    _items.RemoveAt(i);
                }
            }
        }

        public void Remove(uint targetId)
        {
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                if (_items[i].TargetId == targetId)
                {
                    _items.RemoveAt(i);
                }
            }
        }

        public bool TryGet(uint targetId, out JamRequest req)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].TargetId == targetId)
                {
                    req = _items[i];
                    return true;
                }
            }
            req = default;
            return false;
        }

        /// <summary>
        /// Returns the highest-priority active request that is not currently being jammed by an airborne EW aircraft
        /// (or any highest-priority request if <paramref name="unservicedOnly"/> is false).
        /// </summary>
        public bool TryGetHighest(double now, bool unservicedOnly, out JamRequest best, double serviceGrace = 2.0)
        {
            best = default;
            int bestIdx = -1;
            float bestPrio = float.NegativeInfinity;
            for (int i = 0; i < _items.Count; i++)
            {
                JamRequest r = _items[i];
                if (now >= r.ExpiresAt)
                {
                    continue;
                }
                if (unservicedOnly && r.IsServiced(now, serviceGrace))
                {
                    continue;
                }
                if (r.Priority > bestPrio)
                {
                    bestPrio = r.Priority;
                    bestIdx = i;
                }
            }
            if (bestIdx < 0)
            {
                return false;
            }
            best = _items[bestIdx];
            return true;
        }
    }
}

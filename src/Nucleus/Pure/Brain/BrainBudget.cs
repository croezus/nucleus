using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Brain
{
    /// <summary>What a bot may be asked to postpone.</summary>
    public enum ThinkKind
    {
        Decide = 0,
        Perceive = 1,
        Vision = 2,
    }

    /// <summary>
    /// Shares the thinking time of one rendered frame between the bots (<c>Brain.MaxThinkMsPerFrame</c>). Work that does not fit waits for
    /// the next step; whoever waits longest goes first, and work late by <see cref="MaxLateSeconds"/> runs whatever it costs, so nobody
    /// starves. Flying, missile defence and ground avoidance never ask. Main thread only; times in the unit of the caller's clock.
    /// </summary>
    public sealed class BrainBudget
    {
        public const double MaxLateSeconds = 0.15;

        private struct Waiting
        {
            public ulong Key;
            public double DueAt;
        }

        private readonly List<Waiting> _waiting = new List<Waiting>(64);
        private long _limit;
        private long _spent;
        private double _typical;

        /// <summary>Spent in this frame, by everyone who reported a cost.</summary>
        public long Spent => _spent;

        public int WaitingCount => _waiting.Count;

        /// <summary>A new rendered frame: the budget is full again. Forgets waiters that never came back (dead, landed).</summary>
        public void BeginFrame(double now, long limit)
        {
            _limit = limit;
            _spent = 0;
            for (int i = _waiting.Count - 1; i >= 0; i--)
            {
                double late = now - _waiting[i].DueAt;
                if (late > MaxLateSeconds * 2 || late < 0)
                {
                    RemoveAt(i);
                }
            }
        }

        /// <summary>Whether the work due at <paramref name="dueAt"/> may run now. Report its cost with <see cref="Charge"/>.</summary>
        public bool TryRun(uint bot, ThinkKind kind, double now, double dueAt)
        {
            ulong key = ((ulong)bot << 2) | (uint)kind;
            int own = -1;
            int older = 0;
            for (int i = 0; i < _waiting.Count; i++)
            {
                if (_waiting[i].Key == key)
                {
                    own = i;
                }
                else if (_waiting[i].DueAt < dueAt)
                {
                    older++;
                }
            }
            // Room is kept for those who wait longer and have not had their turn in this step yet.
            if (now - dueAt >= MaxLateSeconds || _spent + older * _typical < _limit)
            {
                if (own >= 0)
                {
                    RemoveAt(own);
                }
                return true;
            }
            if (own < 0)
            {
                _waiting.Add(new Waiting { Key = key, DueAt = dueAt });
            }
            return false;
        }

        /// <summary>Adds what a piece of thinking took, budgeted or not.</summary>
        public void Charge(long cost)
        {
            cost = Math.Max(0L, cost);
            _spent += cost;
            _typical += (cost - _typical) * 0.05;
        }

        public void Reset()
        {
            _waiting.Clear();
            _limit = 0;
            _spent = 0;
            _typical = 0;
        }

        private void RemoveAt(int i)
        {
            int last = _waiting.Count - 1;
            _waiting[i] = _waiting[last];
            _waiting.RemoveAt(last);
        }
    }
}

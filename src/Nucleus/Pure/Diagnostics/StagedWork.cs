using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>
    /// One long job (a director or logistics tick) cut into steps that run until the frame's time is used up and go on in the next frame.
    /// The job is an iterator that yields the stage its next step belongs to. A step cannot be interrupted, so one that usually does not
    /// fit into what is left of the frame waits for a fresh one; a frame always gets at least one step done. Main thread only.
    /// </summary>
    public sealed class StagedWork
    {
        private readonly double[] _typical = new double[PerfStages.Count];
        private readonly Func<long> _clock;
        private IEnumerator<PerfStage> _job;
        private long _limit;
        private long _spent;

        public StagedWork(Func<long> clock)
        {
            _clock = clock;
        }

        public bool Running => _job != null;

        /// <summary>The stage of the next step.</summary>
        public PerfStage Next { get; private set; }

        /// <summary>Clock units the current (or last) job took so far.</summary>
        public long JobCost { get; private set; }

        /// <summary>A new rendered frame with a fresh budget, for this and any further job.</summary>
        public void BeginFrame(long limit)
        {
            _limit = limit;
            _spent = 0;
        }

        public void Start(IEnumerator<PerfStage> job, PerfStage first)
        {
            _job = job;
            Next = first;
            JobCost = 0;
        }

        /// <summary>Whether something is left to do and there is time for it in this frame.</summary>
        public bool MayStep => _job != null && (_spent == 0 || _spent + _typical[(int)Next] <= _limit);

        /// <summary>Whether a new job may begin in this frame.</summary>
        public bool HasTime => _spent < _limit;

        /// <summary>Runs one step; true when the job is finished. An exception ends the job and goes to the caller.</summary>
        public bool Step()
        {
            IEnumerator<PerfStage> job = _job;
            int stage = (int)Next;
            long start = _clock();
            bool more = false;
            try
            {
                more = job.MoveNext();
            }
            finally
            {
                long cost = Math.Max(1L, _clock() - start);
                _spent += cost;
                JobCost += cost;
                // Quick to learn that a stage is expensive, slow to forget it.
                _typical[stage] = cost > _typical[stage] ? cost : _typical[stage] * 0.9 + cost * 0.1;
                if (!more && ReferenceEquals(_job, job))
                {
                    _job = null;
                }
            }
            if (more && ReferenceEquals(_job, job))
            {
                Next = job.Current;
            }
            return !more;
        }

        /// <summary>Drops the unfinished job.</summary>
        public void Cancel() => _job = null;
    }
}

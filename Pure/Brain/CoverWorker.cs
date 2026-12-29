using System;
using System.Collections.Generic;
using System.Threading;

namespace Nucleus.Pure.Brain
{
    /// <summary>One bot's cover search. The main thread owns it, except between <see cref="CoverWorker.Submit"/> and the end of <see cref="Pending"/>.</summary>
    public sealed class CoverJob
    {
        internal const int Idle = 0;
        internal const int Waiting = 1;
        internal const int Finished = 2;

        internal int State;
        internal TerrainCoverResult Output;

        public CoverQuery Query;

        /// <summary>The missile or radar the search is about, and whether it is a radar (no missile in the air yet).</summary>
        public uint ThreatId;
        public bool AgainstRadar;

        /// <summary>When it was asked for, mission time, s: an answer nobody collected in time is about another place.</summary>
        public float AskedAt;

        public bool Pending => Volatile.Read(ref State) == Waiting;

        /// <summary>Takes a finished result, once.</summary>
        public bool TryTake(out TerrainCoverResult result)
        {
            if (Volatile.Read(ref State) != Finished)
            {
                result = default;
                return false;
            }
            result = Output;
            State = Idle;
            return true;
        }
    }

    /// <summary>
    /// One background thread for <see cref="TerrainEvasion.FindBestCover"/> (up to 96 rays over the DEM, which never changes once loaded).
    /// Public members are for the main thread. A search that fails counts as "no cover".
    /// </summary>
    public sealed class CoverWorker
    {
        // A list: Queue lives in another assembly in the game's BCL than in the one referenced here.
        private readonly List<CoverJob> _queue = new List<CoverJob>(32);
        private int _head;
        private Thread _thread;
        private bool _stop;
        private int _failed;

        public int Failed => Volatile.Read(ref _failed);

        /// <summary>Queues <paramref name="job"/> with its <see cref="CoverJob.Query"/>; false while the previous search still runs.</summary>
        public bool Submit(CoverJob job)
        {
            if (job.Pending)
            {
                return false;
            }
            Volatile.Write(ref job.State, CoverJob.Waiting);
            lock (_queue)
            {
                if (_thread == null)
                {
                    _stop = false;
                    _thread = new Thread(Run) { IsBackground = true, Name = "Nucleus.Cover" };
                    _thread.Start();
                }
                _queue.Add(job);
                Monitor.Pulse(_queue);
            }
            return true;
        }

        /// <summary>Drops what is queued and ends the thread; the next search starts a new one.</summary>
        public void Stop()
        {
            Thread t;
            lock (_queue)
            {
                for (int i = _head; i < _queue.Count; i++)
                {
                    Volatile.Write(ref _queue[i].State, CoverJob.Idle);
                }
                _queue.Clear();
                _head = 0;
                t = _thread;
                _thread = null;
                _stop = true;
                Monitor.PulseAll(_queue);
            }
            t?.Join(500);
        }

        private void Run()
        {
            while (true)
            {
                CoverJob job;
                lock (_queue)
                {
                    while (_head >= _queue.Count)
                    {
                        if (_stop || !ReferenceEquals(_thread, Thread.CurrentThread))
                        {
                            return;
                        }
                        Monitor.Wait(_queue);
                    }
                    job = _queue[_head];
                    _queue[_head++] = null;
                    if (_head == _queue.Count)
                    {
                        _queue.Clear();
                        _head = 0;
                    }
                }
                try
                {
                    job.Output = TerrainEvasion.FindBestCover(in job.Query);
                }
                catch (Exception)
                {
                    job.Output = default;
                    Interlocked.Increment(ref _failed);
                }
                job.Query.Dem = null;
                Volatile.Write(ref job.State, CoverJob.Finished);
            }
        }
    }
}

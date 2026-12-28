using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Nucleus.Pure.Compat;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// What one emitter or launcher sees over the DEM: for every <see cref="RiskGrid"/> cell in its reach the lowest altitude (m ASL)
    /// visible at the cell centre (<see cref="TerrainGrid.MinVisibleHeight"/>). One ray per cell answers every altitude band and every
    /// later query (stamp, unstamp, jamming, stealth masks), so line of sight is traced once per site and cell, not once per question.
    /// Computed by <see cref="ViewshedWorker"/>; until <see cref="Ready"/> (and for points it does not hold) callers trace the ray.
    /// </summary>
    public sealed class SiteViewshed
    {
        public const float Margin = 5f;

        private const int StatePending = 0;
        private const int StateRunning = 1;
        private const int StateReady = 2;
        private const int StateFailed = 3;

        private int _state;
        private float[] _minVisible = new float[0]; // NaN = outside the reach
        private double _x;
        private double _z;
        private float _eyeY;
        private float _range;
        private float _cell;
        private double _originX;
        private double _originZ;
        private int _cx0;
        private int _cz0;
        private int _w;
        private int _h;
        private bool _curvature;
        private double _earthRadius;
        private TerrainGrid _terrain;

        public SiteViewshed(TerrainGrid terrain, RiskGrid grid, double x, float eyeY, double z, float range, bool earthCurvature)
        {
            Init(terrain, grid, x, eyeY, z, range, earthCurvature);
        }

        /// <summary>Not computed yet: the stamper waits for it.</summary>
        public bool Pending => Volatile.Read(ref _state) < StateReady;

        public bool Ready => Volatile.Read(ref _state) == StateReady;

        /// <summary>Points the object at another site; its buffer is reused. Only for one nobody computes or stamps from any more.</summary>
        internal void Init(TerrainGrid terrain, RiskGrid grid, double x, float eyeY, double z, float range, bool earthCurvature)
        {
            _terrain = terrain;
            _x = x;
            _z = z;
            _eyeY = eyeY;
            _range = range;
            _curvature = earthCurvature;
            _earthRadius = BalanceProfile.Current.RadarEarthRadius;
            _cell = grid.CellSize;
            _originX = grid.OriginX;
            _originZ = grid.OriginZ;
            _cx0 = grid.CellX(x - range);
            _cz0 = grid.CellZ(z - range);
            _w = grid.CellX(x + range) - _cx0 + 1;
            _h = grid.CellZ(z + range) - _cz0 + 1;
            Volatile.Write(ref _state, StatePending);
        }

        /// <summary>Computes the cells unless another thread has taken the job. False = it failed (callers trace the rays).</summary>
        public bool Compute()
        {
            if (Interlocked.CompareExchange(ref _state, StateRunning, StatePending) != StatePending)
            {
                return true;
            }
            try
            {
                int n = _w * _h;
                if (_minVisible.Length < n)
                {
                    _minVisible = new float[n];
                }
                double rangeSq = (double)_range * _range;
                for (int iz = 0; iz < _h; iz++)
                {
                    double cz = _originZ + (_cz0 + iz + 0.5) * _cell;
                    double dz = cz - _z;
                    for (int ix = 0; ix < _w; ix++)
                    {
                        double cx = _originX + (_cx0 + ix + 0.5) * _cell;
                        double dx = cx - _x;
                        _minVisible[iz * _w + ix] = dx * dx + dz * dz >= rangeSq
                            ? float.NaN
                            : _terrain.MinVisibleHeight(_x, _eyeY, _z, cx, cz, _curvature, Margin, _earthRadius);
                    }
                }
                Volatile.Write(ref _state, StateReady);
                return true;
            }
            catch (Exception)
            {
                Volatile.Write(ref _state, StateFailed);
                return false;
            }
        }

        /// <summary>
        /// The lowest visible altitude at (<paramref name="tx"/>, <paramref name="tz"/>). False when it is not known: not computed, another
        /// eye point or terrain (a recycled object), not a cell centre, or out of reach.
        /// </summary>
        public bool TryMinVisible(TerrainGrid terrain, double ax, float ay, double az, double tx, double tz, bool earthCurvature, out float minVisible)
        {
            minVisible = 0f;
            if (!Ready || _earthRadius != BalanceProfile.Current.RadarEarthRadius || ax != _x || az != _z || ay != _eyeY || earthCurvature != _curvature || !ReferenceEquals(terrain, _terrain))
            {
                return false;
            }
            double fx = (tx - _originX) / _cell;
            double fz = (tz - _originZ) / _cell;
            int cx = (int)Math.Floor(fx);
            int cz = (int)Math.Floor(fz);
            if (Math.Abs(fx - cx - 0.5) > 1e-4 || Math.Abs(fz - cz - 0.5) > 1e-4)
            {
                return false;
            }
            int ix = cx - _cx0;
            int iz = cz - _cz0;
            if ((uint)ix >= (uint)_w || (uint)iz >= (uint)_h)
            {
                return false;
            }
            minVisible = _minVisible[iz * _w + ix];
            return !float.IsNaN(minVisible);
        }

        /// <summary>Line of sight from the eye point to the target: the viewshed when it knows the cell, else a ray over the DEM.</summary>
        public static bool CanSee(SiteViewshed shed, TerrainGrid terrain, double ax, float ay, double az, double tx, float ty, double tz, bool earthCurvature)
        {
            if (shed != null && shed.TryMinVisible(terrain, ax, ay, az, tx, tz, earthCurvature, out float min))
            {
                return ty >= min;
            }
            return terrain.HasLineOfSight(ax, ay, az, tx, ty, tz, earthCurvature, Margin, BalanceProfile.Current.RadarEarthRadius);
        }
    }

    /// <summary>
    /// One background thread that computes <see cref="SiteViewshed"/>s in order (the DEM never changes once loaded, no Unity calls), and
    /// a pool for the ones of aircraft, which are new every cycle. Public members are for the main thread.
    /// </summary>
    public sealed class ViewshedWorker
    {
        private const int MaxPooled = 64;

        // Lists: Queue and Stack live in another assembly in the game's BCL than in the one referenced here.
        private readonly List<SiteViewshed> _queue = new List<SiteViewshed>(64);
        private int _head;
        private readonly List<SiteViewshed> _pool = new List<SiteViewshed>(MaxPooled);
        private Thread _thread;
        private bool _stop;
        private long _busyTicks;
        private int _failed;

        /// <summary>Total time spent computing, ms.</summary>
        public double BusyMs => Interlocked.Read(ref _busyTicks) * 1000.0 / Stopwatch.Frequency;

        /// <summary>Viewsheds that failed so far (their sites are traced ray by ray).</summary>
        public int Failed => Volatile.Read(ref _failed);

        /// <summary>A viewshed for the site, queued for computing.</summary>
        public SiteViewshed Request(TerrainGrid terrain, RiskGrid grid, double x, float eyeY, double z, float range, bool earthCurvature)
        {
            SiteViewshed s;
            if (_pool.Count > 0)
            {
                s = _pool[_pool.Count - 1];
                _pool.RemoveAt(_pool.Count - 1);
                s.Init(terrain, grid, x, eyeY, z, range, earthCurvature);
            }
            else
            {
                s = new SiteViewshed(terrain, grid, x, eyeY, z, range, earthCurvature);
            }
            lock (_queue)
            {
                if (_thread == null)
                {
                    _stop = false;
                    _thread = new Thread(Run) { IsBackground = true, Name = "Nucleus.Viewshed", Priority = ThreadPriority.BelowNormal };
                    _thread.Start();
                }
                _queue.Add(s);
                Monitor.Pulse(_queue);
            }
            return s;
        }

        /// <summary>Gives back a viewshed no stamp or radar list uses any more.</summary>
        public void Recycle(SiteViewshed s)
        {
            if (s != null && !s.Pending && _pool.Count < MaxPooled)
            {
                _pool.Add(s);
            }
        }

        /// <summary>Drops everything not computed yet (scene change).</summary>
        public void Clear()
        {
            lock (_queue)
            {
                _queue.Clear();
                _head = 0;
            }
            _pool.Clear();
        }

        /// <summary>Clears the queue and ends the thread; the next request starts a new one.</summary>
        public void Stop()
        {
            Clear();
            Thread t;
            lock (_queue)
            {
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
                SiteViewshed s;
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
                    s = _queue[_head];
                    _queue[_head++] = null;
                    if (_head == _queue.Count)
                    {
                        _queue.Clear();
                        _head = 0;
                    }
                }
                long start = Stopwatch.GetTimestamp();
                if (!s.Compute())
                {
                    Interlocked.Increment(ref _failed);
                }
                Interlocked.Add(ref _busyTicks, Stopwatch.GetTimestamp() - start);
            }
        }
    }
}

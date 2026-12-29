using System;
using System.Collections.Generic;
using System.Diagnostics;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Risk
{
    /// <summary>Parameters of one <see cref="Router.Plan"/> call (ROADMAP phase 4 <c>SafestRoute(a, b, band, alr)</c>).</summary>
    public struct RouteParams
    {
        public int Band;

        /// <summary>Acceptable level of risk: cells above it cost <see cref="AlrPenalty"/> extra per metre (soft: a path always exists).</summary>
        public float Alr;

        /// <summary>Cells within this distance of the goal never pay the ALR penalty (the target area is entered anyway).</summary>
        public float TerminalRadius;

        /// <summary>Node spacing of the coarse A* grid, m.</summary>
        public float NodeSize;

        /// <summary>Cost per metre = 1 + Weight · risk.</summary>
        public float Weight;

        public float AlrPenalty;

        /// <summary>The search box is the start / goal box grown by max(MarginMin, distance · MarginFraction).</summary>
        public float MarginFraction;

        public float MarginMin;

        /// <summary>Node cap: a larger box gets coarser nodes.</summary>
        public int MaxNodes;

        /// <summary>Sampling step of the path risk, m.</summary>
        public float SampleStep;

        /// <summary>Threats left out (phase 5 suppression), or null.</summary>
        public RiskMask Mask;

        /// <summary>Optional DEM heightmap for low-altitude valley preference.</summary>
        public TerrainGrid Terrain;

        /// <summary>Extra cost per metre per km of terrain elevation on routes below 609 m (0 = off).</summary>
        public float TerrainWeight;

        public static RouteParams Default => new RouteParams
        {
            Band = RiskBands.Low,
            Alr = 0.2f,
            TerminalRadius = 8000f,
            NodeSize = 4000f,
            Weight = 20f,
            AlrPenalty = 50f,
            MarginFraction = 0.5f,
            MarginMin = 20000f,
            MaxNodes = 2500,
            SampleStep = 1000f,
        };
    }

    /// <summary>The route and its comparison with flying straight.</summary>
    public sealed class RouteResult
    {
        public readonly List<XZ> Points = new List<XZ>(16);
        public PathRiskResult Route;
        public PathRiskResult Direct;
        public float LengthRatio = 1f;
        public int Expanded;
        public int Nodes;
        public float NodeSize;
        public bool Found;

        public void Clear()
        {
            Points.Clear();
            Route = default;
            Direct = default;
            LengthRatio = 1f;
            Expanded = 0;
            Nodes = 0;
            NodeSize = 0f;
            Found = false;
        }
    }

    /// <summary>
    /// A* over a coarse grid laid on the risk map (ROADMAP phase 4 <c>SafestRoute</c>; §1.5: rare, on a coarse grid). 8-connected
    /// nodes inside the start / goal box plus a margin; edge cost <c>len · (1 + Weight · risk)</c> plus a penalty above the ALR;
    /// the node path is then pulled straight where a straight leg is no riskier. Buffers are reused between calls.
    /// <see cref="Plan"/> runs at once; <see cref="Begin"/> and <see cref="Step"/> spread the same search over frames.
    /// </summary>
    public sealed class Router
    {
        private static readonly int[] Dx = { 1, -1, 0, 0, 1, 1, -1, -1 };
        private static readonly int[] Dz = { 0, 0, 1, -1, 1, -1, 1, -1 };
        private const float Sqrt2 = 1.41421356f;

        private float[] _g = new float[0];
        private int[] _parent = new int[0];
        private byte[] _state = new byte[0]; // 0 new, 1 open, 2 closed
        private float[] _risk = new float[0];
        private struct HeapItem
        {
            public float F;
            public int Idx;
        }

        private readonly List<HeapItem> _heap = new List<HeapItem>(256);
        private float[] _f = new float[0];
        private readonly List<XZ> _nodePath = new List<XZ>(64);
        private readonly Dictionary<long, float> _cellCache = new Dictionary<long, float>(1024);

        private enum Phase
        {
            Idle,
            Search,
            Smooth,
        }

        // The plan in progress.
        private Phase _phase;
        private RiskGrid _grid;
        private RouteParams _p;
        private XZ _start;
        private XZ _goal;
        private RouteResult _result;
        private double _x0;
        private double _z0;
        private int _nx;
        private int _nz;
        private float _node;
        private int _sIdx;
        private int _gIdx;
        private int _expanded;
        private int _smoothFrom;
        private int _smoothTo;
        private PathRiskResult _smoothAlong;

        /// <summary>Plans start → goal. Always fills <paramref name="result"/> (a straight line when the search finds nothing).</summary>
        public void Plan(RiskGrid grid, in RouteParams p, XZ start, XZ goal, RouteResult result)
        {
            Begin(grid, in p, start, goal, result);
            Step(0);
        }

        /// <summary>Drops the plan in progress; its result stays incomplete.</summary>
        public void Cancel()
        {
            _phase = Phase.Idle;
            _grid = null;
            _result = null;
        }

        /// <summary>
        /// Continues the plan until <paramref name="deadlineTicks"/> (<see cref="Stopwatch"/> time, 0 = to the end). True = the result is
        /// complete. The grid must not be reset between the steps.
        /// </summary>
        public bool Step(long deadlineTicks)
        {
            if (_phase == Phase.Search && !Search(deadlineTicks))
            {
                return false;
            }
            if (_phase == Phase.Smooth)
            {
                if (!Smooth(deadlineTicks))
                {
                    return false;
                }
                _result.Route = AlongPolylineCached(_grid, _result.Points, _p.Band, _p.SampleStep, _p.Mask);
                double dist = XZ.Distance(_start, _goal);
                _result.LengthRatio = dist > 1.0 ? (float)(PathRisk.Length(_result.Points) / dist) : 1f;
                Cancel();
            }
            return true;
        }

        private static bool Late(long deadlineTicks) => deadlineTicks > 0 && Stopwatch.GetTimestamp() >= deadlineTicks;

        /// <summary>Starts a plan; <see cref="Step"/> carries it out. A plan already in progress is dropped.</summary>
        public void Begin(RiskGrid grid, in RouteParams p, XZ start, XZ goal, RouteResult result)
        {
            result.Clear();
            _cellCache.Clear();
            result.Direct = AlongCached(grid, start, goal, p.Band, p.SampleStep, p.Mask);
            double dist = XZ.Distance(start, goal);
            float node = Math.Max(p.NodeSize, grid.CellSize);
            double margin = Math.Max(p.MarginMin, dist * p.MarginFraction);
            double x0 = Math.Min(start.X, goal.X) - margin;
            double z0 = Math.Min(start.Z, goal.Z) - margin;
            double x1 = Math.Max(start.X, goal.X) + margin;
            double z1 = Math.Max(start.Z, goal.Z) + margin;
            int nx = (int)Math.Ceiling((x1 - x0) / node) + 1;
            int nz = (int)Math.Ceiling((z1 - z0) / node) + 1;
            int cap = Math.Max(64, p.MaxNodes);
            if ((long)nx * nz > cap)
            {
                node = (float)(node * Math.Sqrt((double)nx * nz / cap));
                nx = (int)Math.Ceiling((x1 - x0) / node) + 1;
                nz = (int)Math.Ceiling((z1 - z0) / node) + 1;
            }
            int n = nx * nz;
            result.Nodes = n;
            result.NodeSize = node;
            Ensure(n);

            int si = Clamp((int)Math.Round((start.X - x0) / node), nx);
            int sk = Clamp((int)Math.Round((start.Z - z0) / node), nz);
            int gi = Clamp((int)Math.Round((goal.X - x0) / node), nx);
            int gk = Clamp((int)Math.Round((goal.Z - z0) / node), nz);
            int sIdx = sk * nx + si;
            int gIdx = gk * nx + gi;

            _heap.Clear();
            _g[sIdx] = 0f;
            _f[sIdx] = H(si, sk, gi, gk, node);
            _parent[sIdx] = -1;
            _state[sIdx] = 1;
            Push(sIdx, _f[sIdx]);
            _grid = grid;
            _p = p;
            _start = start;
            _goal = goal;
            _result = result;
            _x0 = x0;
            _z0 = z0;
            _nx = nx;
            _nz = nz;
            _node = node;
            _sIdx = sIdx;
            _gIdx = gIdx;
            _expanded = 0;
            _phase = Phase.Search;
        }

        private bool Search(long deadlineTicks)
        {
            RiskGrid grid = _grid;
            RouteParams p = _p;
            XZ goal = _goal;
            double x0 = _x0;
            double z0 = _z0;
            int nx = _nx;
            int nz = _nz;
            float node = _node;
            int sIdx = _sIdx;
            int gIdx = _gIdx;
            int gi = gIdx % nx;
            int gk = gIdx / nx;
            double termSq = (double)p.TerminalRadius * p.TerminalRadius;
            const int MaxExpanded = 3000;
            int expanded = _expanded;
            bool found = false;
            while (_heap.Count > 0 && expanded < MaxExpanded)
            {
                if (Late(deadlineTicks))
                {
                    _expanded = expanded;
                    return false;
                }
                int u = Pop();
                if (_state[u] == 2)
                {
                    continue;
                }
                _state[u] = 2;
                expanded++;
                if (u == gIdx)
                {
                    found = true;
                    break;
                }
                int ui = u % nx;
                int uk = u / nx;
                float ru = NodeRisk(grid, u, x0, z0, nx, node, p.Band, p.Mask);
                for (int d = 0; d < 8; d++)
                {
                    int vi = ui + Dx[d];
                    int vk = uk + Dz[d];
                    if (vi < 0 || vk < 0 || vi >= nx || vk >= nz)
                    {
                        continue;
                    }
                    int v = vk * nx + vi;
                    if (_state[v] == 2)
                    {
                        continue;
                    }
                    float rv = NodeRisk(grid, v, x0, z0, nx, node, p.Band, p.Mask);
                    float len = d < 4 ? node : node * Sqrt2;
                    float cost = len * (1f + p.Weight * 0.5f * (ru + rv));
                    if (p.Band <= RiskBands.Mask && p.Terrain != null && p.TerrainWeight > 0f)
                    {
                        float elev = p.Terrain.SampleHeight(x0 + vi * node, z0 + vk * node);
                        if (elev > 0f)
                        {
                            cost += len * p.TerrainWeight * (elev * 0.001f);
                        }
                    }
                    if (Math.Max(ru, rv) > p.Alr)
                    {
                        double vx = x0 + vi * node - goal.X;
                        double vz = z0 + vk * node - goal.Z;
                        if (vx * vx + vz * vz > termSq && u != sIdx)
                        {
                            cost += len * p.AlrPenalty;
                        }
                    }
                    float g = _g[u] + cost;
                    if (_state[v] == 1 && g >= _g[v])
                    {
                        continue;
                    }
                    _g[v] = g;
                    _f[v] = g + H(vi, vk, gi, gk, node);
                    _parent[v] = u;
                    _state[v] = 1;
                    Push(v, _f[v]);
                }
            }
            _result.Expanded = expanded;
            _result.Found = found;

            _nodePath.Clear();
            if (found)
            {
                for (int k = _parent[gIdx]; k >= 0 && k != sIdx; k = _parent[k])
                {
                    _nodePath.Add(new XZ(x0 + (k % nx) * node, z0 + (k / nx) * node));
                }
                _nodePath.Add(_start);
                _nodePath.Reverse();
            }
            else
            {
                _nodePath.Add(_start);
            }
            _nodePath.Add(goal);
            _result.Points.Clear();
            _result.Points.Add(_nodePath[0]);
            _smoothFrom = 0;
            _smoothTo = 0;
            _phase = Phase.Smooth;
            return true;
        }

        /// <summary>Greedy string pulling: from each kept point, the farthest later point (within span cap) whose straight leg is no riskier.</summary>
        private bool Smooth(long deadlineTicks)
        {
            const int MaxSmoothSpan = 20;
            List<XZ> path = _nodePath;
            int last = path.Count - 1;
            while (_smoothFrom < last)
            {
                int i = _smoothFrom;
                if (_smoothTo <= i)
                {
                    _smoothTo = i + 1;
                    _smoothAlong = AlongCached(_grid, path[i], path[_smoothTo], _p.Band, _p.SampleStep, _p.Mask);
                }
                int limit = Math.Min(last, i + MaxSmoothSpan);
                while (_smoothTo < limit)
                {
                    if (Late(deadlineTicks))
                    {
                        return false;
                    }
                    int j = _smoothTo;
                    PathRiskResult next = AlongCached(_grid, path[j], path[j + 1], _p.Band, _p.SampleStep, _p.Mask);
                    PathRiskResult poly = _smoothAlong;
                    poly.Add(in next);
                    PathRiskResult straight = AlongCached(_grid, path[i], path[j + 1], _p.Band, _p.SampleStep, _p.Mask);
                    if (straight.Max > poly.Max + 0.02f || straight.Exposure > poly.Exposure + 0.01f)
                    {
                        break;
                    }
                    _smoothAlong = poly;
                    _smoothTo++;
                }
                _result.Points.Add(path[_smoothTo]);
                _smoothFrom = _smoothTo;
            }
            return true;
        }

        private float RiskAtCached(RiskGrid grid, double x, double z, int band, RiskMask mask)
        {
            int cx = grid.CellX(x);
            int cz = grid.CellZ(z);
            long key = ((long)cx << 32) | (uint)cz;
            if (_cellCache.TryGetValue(key, out float cached))
            {
                return cached;
            }
            float r = grid.Risk(cx, cz, band, mask);
            _cellCache[key] = r;
            return r;
        }

        private PathRiskResult AlongCached(RiskGrid grid, XZ a, XZ b, int band, float step, RiskMask mask)
        {
            var r = new PathRiskResult();
            double len = XZ.Distance(a, b);
            r.Length = (float)len;
            if (len <= 0.0)
            {
                r.Max = RiskAtCached(grid, a.X, a.Z, band, mask);
                return r;
            }
            double s = step > 1f ? step : grid.CellSize * 0.5f;
            int n = Math.Max(1, (int)Math.Ceiling(len / s));
            double ds = len / n;
            for (int i = 0; i < n; i++)
            {
                double t = (i + 0.5) / n;
                float p = RiskAtCached(grid, a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t, band, mask);
                if (p > r.Max)
                {
                    r.Max = p;
                }
                r.Exposure += (float)(p * ds / 1000.0);
            }
            return r;
        }

        private PathRiskResult AlongPolylineCached(RiskGrid grid, IReadOnlyList<XZ> points, int band, float step, RiskMask mask)
        {
            var r = new PathRiskResult();
            for (int i = 1; i < points.Count; i++)
            {
                PathRiskResult seg = AlongCached(grid, points[i - 1], points[i], band, step, mask);
                r.Add(in seg);
            }
            return r;
        }

        private float NodeRisk(RiskGrid grid, int idx, double x0, double z0, int nx, float node, int band, RiskMask mask)
        {
            float r = _risk[idx];
            if (r >= 0f)
            {
                return r;
            }
            r = RiskAtCached(grid, x0 + (idx % nx) * node, z0 + (idx / nx) * node, band, mask);
            _risk[idx] = r;
            return r;
        }

        private static float H(int i, int k, int gi, int gk, float node)
        {
            int dx = i - gi;
            int dz = k - gk;
            return (float)Math.Sqrt(dx * dx + dz * dz) * node;
        }

        private static int Clamp(int v, int n) => v < 0 ? 0 : v >= n ? n - 1 : v;

        private void Ensure(int n)
        {
            if (_g.Length < n)
            {
                int size = Math.Max(n, _g.Length * 2);
                _g = new float[size];
                _f = new float[size];
                _parent = new int[size];
                _state = new byte[size];
                _risk = new float[size];
            }
            Array.Clear(_state, 0, n);
            for (int i = 0; i < n; i++)
            {
                _risk[i] = -1f;
            }
        }

        // Binary min-heap of (f, node); a node may be pushed again with a better f, the stale entry is skipped when popped (closed).
        private void Push(int idx, float f)
        {
            _heap.Add(new HeapItem { F = f, Idx = idx });
            int c = _heap.Count - 1;
            while (c > 0)
            {
                int parent = (c - 1) >> 1;
                if (_heap[parent].F <= _heap[c].F)
                {
                    break;
                }
                (_heap[parent], _heap[c]) = (_heap[c], _heap[parent]);
                c = parent;
            }
        }

        private int Pop()
        {
            int top = _heap[0].Idx;
            int last = _heap.Count - 1;
            _heap[0] = _heap[last];
            _heap.RemoveAt(last);
            int c = 0;
            while (true)
            {
                int l = 2 * c + 1;
                if (l >= _heap.Count)
                {
                    break;
                }
                int r = l + 1;
                int m = r < _heap.Count && _heap[r].F < _heap[l].F ? r : l;
                if (_heap[c].F <= _heap[m].F)
                {
                    break;
                }
                (_heap[c], _heap[m]) = (_heap[m], _heap[c]);
                c = m;
            }
            return top;
        }
    }
}

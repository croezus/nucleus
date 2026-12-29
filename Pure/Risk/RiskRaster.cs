using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Nucleus.Pure.Risk
{
    /// <summary>What a <see cref="RiskRaster"/> reads from the grid.</summary>
    public enum RasterLayer
    {
        Risk,
        Engagement,
        Detection,
    }

    /// <summary>
    /// A picture of one band of a <see cref="RiskGrid"/> for the map overlay and the debug snapshots: every cell inside the grid's bounds
    /// evaluated once, a few at a time against a deadline. Works on its own copy of the mask, so the parts of one picture agree.
    /// </summary>
    public sealed class RiskRaster
    {
        private const int CellsPerCheck = 16;

        private readonly RiskMask _maskCopy = new RiskMask();
        private RiskGrid _grid;
        private RiskMask _mask;
        private int _generation;
        private int _cx0;
        private int _cz0;
        private int _next;
        private int _count;

        /// <summary>Values by row (z), then x; <see cref="Width"/> x <see cref="Height"/> of them are in use.</summary>
        public float[] Values { get; private set; } = new float[0];

        public int Width { get; private set; }

        public int Height { get; private set; }

        public double MinX { get; private set; }

        public double MaxX { get; private set; }

        public double MinZ { get; private set; }

        public double MaxZ { get; private set; }

        public int Band { get; private set; }

        public RasterLayer Layer { get; private set; }

        /// <summary><see cref="RiskGrid.Version"/> when the picture was started.</summary>
        public int Version { get; private set; }

        public bool Running => _grid != null;

        /// <summary>Starts a picture (dropping one in progress). False = the grid is empty.</summary>
        public bool Begin(RiskGrid grid, int band, RasterLayer layer, RiskMask mask)
        {
            _grid = null;
            IReadOnlyList<RiskGrid.Chunk> chunks = grid.Chunks;
            if (chunks.Count == 0)
            {
                return false;
            }
            int minCx = int.MaxValue;
            int maxCx = int.MinValue;
            int minCz = int.MaxValue;
            int maxCz = int.MinValue;
            for (int i = 0; i < chunks.Count; i++)
            {
                RiskGrid.Chunk c = chunks[i];
                minCx = Math.Min(minCx, c.Cx);
                maxCx = Math.Max(maxCx, c.Cx);
                minCz = Math.Min(minCz, c.Cz);
                maxCz = Math.Max(maxCz, c.Cz);
            }
            // One empty cell all round: the picture fades out inside its own edge.
            _cx0 = minCx * RiskGrid.ChunkSize - 1;
            _cz0 = minCz * RiskGrid.ChunkSize - 1;
            Width = (maxCx - minCx + 1) * RiskGrid.ChunkSize + 2;
            Height = (maxCz - minCz + 1) * RiskGrid.ChunkSize + 2;
            MinX = grid.OriginX + _cx0 * (double)grid.CellSize;
            MinZ = grid.OriginZ + _cz0 * (double)grid.CellSize;
            MaxX = MinX + Width * (double)grid.CellSize;
            MaxZ = MinZ + Height * (double)grid.CellSize;
            _count = Width * Height;
            if (Values.Length < _count)
            {
                Values = new float[_count];
            }
            _next = 0;
            Band = band;
            Layer = layer;
            Version = grid.Version;
            _generation = grid.Generation;
            _mask = null;
            if (mask != null)
            {
                _maskCopy.CopyFrom(mask);
                _mask = _maskCopy;
            }
            _grid = grid;
            return true;
        }

        /// <summary>Drops the picture in progress.</summary>
        public void Cancel()
        {
            _grid = null;
        }

        /// <summary>
        /// Evaluates cells until <paramref name="deadlineTicks"/> (<see cref="Stopwatch"/> time, 0 = to the end). True = the picture has just
        /// been finished. A grid reset under it cancels it (<see cref="Running"/> turns false).
        /// </summary>
        public bool Step(long deadlineTicks)
        {
            if (_grid == null)
            {
                return false;
            }
            if (_grid.Generation != _generation)
            {
                _grid = null;
                return false;
            }
            while (_next < _count)
            {
                int end = Math.Min(_count, _next + CellsPerCheck);
                for (; _next < end; _next++)
                {
                    double x = _grid.CenterX(_cx0 + _next % Width);
                    double z = _grid.CenterZ(_cz0 + _next / Width);
                    Values[_next] = Layer == RasterLayer.Detection ? _grid.DetectionAt(x, z, Band, _mask)
                        : Layer == RasterLayer.Engagement ? _grid.EngagementAt(x, z, Band, _mask)
                        : _grid.RiskAt(x, z, Band, _mask);
                }
                if (deadlineTicks > 0 && _next < _count && Stopwatch.GetTimestamp() >= deadlineTicks)
                {
                    return false;
                }
            }
            _grid = null;
            return true;
        }

        /// <summary>The value of the cell at a fraction (0..1) of the picture's width and height.</summary>
        public float Nearest(double u, double v)
        {
            int x = Math.Max(0, Math.Min(Width - 1, (int)(u * Width)));
            int y = Math.Max(0, Math.Min(Height - 1, (int)(v * Height)));
            return Values[y * Width + x];
        }

        /// <summary>
        /// One row of an image <paramref name="size"/> pixels high and wide stretched over a <paramref name="w"/> x <paramref name="h"/>
        /// picture, bilinear between the cell centres.
        /// </summary>
        public static void ScaleRow(float[] values, int w, int h, int size, int row, float[] output)
        {
            float fy = (row + 0.5f) * h / size - 0.5f;
            int y0 = fy > 0f ? (int)fy : 0;
            int y1 = Math.Min(h - 1, y0 + 1);
            float ty = fy > 0f ? fy - y0 : 0f;
            int a = y0 * w;
            int b = y1 * w;
            float step = (float)w / size;
            for (int i = 0; i < size; i++)
            {
                float fx = (i + 0.5f) * step - 0.5f;
                int x0 = fx > 0f ? (int)fx : 0;
                int x1 = x0 + 1 < w ? x0 + 1 : w - 1;
                float tx = fx > 0f ? fx - x0 : 0f;
                float lo = values[a + x0] + (values[a + x1] - values[a + x0]) * tx;
                float hi = values[b + x0] + (values[b + x1] - values[b + x0]) * tx;
                output[i] = lo + (hi - lo) * ty;
            }
        }
    }
}

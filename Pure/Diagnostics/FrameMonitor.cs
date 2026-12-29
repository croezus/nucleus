using System;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>
    /// Frame times: the running median, which frames stand out from it (<c>slow_frame</c>), and median / p99 / max of the report window.
    /// </summary>
    public sealed class FrameMonitor
    {
        private const int Ring = 128;
        private const int WarmUp = 32;
        private const int MedianEvery = 8;
        private const double BinMs = 0.1;

        /// <summary>A frame is slow above this many medians…</summary>
        public const double SlowRatio = 1.5;

        /// <summary>…and this many ms above the median.</summary>
        public const double SlowExtraMs = 8.0;

        /// <summary>A frame in which the mod alone took longer is reported too, however fast the frame was.</summary>
        public const double SlowModMs = 4.0;

        /// <summary>At most one report per this many seconds; the ones in between are counted in <see cref="Skipped"/>.</summary>
        public const double ReportGapSeconds = 0.5;

        private readonly double[] _ring = new double[Ring];
        private readonly double[] _sorted = new double[Ring];
        private readonly int[] _bins = new int[2000];
        private int _seen;
        private double _nextReport = double.NegativeInfinity;

        /// <summary>Median of the last frames, ms (NaN until enough of them were seen).</summary>
        public double Median { get; private set; } = double.NaN;

        /// <summary>Slow frames not reported since the last reported one.</summary>
        public int Skipped { get; private set; }

        public int WindowFrames { get; private set; }

        public double WindowMax { get; private set; }

        /// <summary>Adds a frame. True when it is slow and may be reported now; <paramref name="skipped"/> = slow ones left out before it.</summary>
        public bool Add(double frameMs, double modMs, double now, out int skipped)
        {
            skipped = 0;
            bool slow = modMs > SlowModMs || (frameMs > SlowRatio * Median && frameMs >= Median + SlowExtraMs);
            _ring[_seen % Ring] = frameMs;
            _seen++;
            if (_seen >= WarmUp && (_seen == WarmUp || _seen % MedianEvery == 0))
            {
                int n = Math.Min(_seen, Ring);
                Array.Copy(_ring, _sorted, n);
                Array.Sort(_sorted, 0, n);
                Median = _sorted[n / 2];
            }
            int bin = (int)(frameMs / BinMs);
            _bins[bin < 0 ? 0 : bin >= _bins.Length ? _bins.Length - 1 : bin]++;
            WindowFrames++;
            WindowMax = Math.Max(WindowMax, frameMs);
            if (!slow)
            {
                return false;
            }
            if (now < _nextReport)
            {
                Skipped++;
                return false;
            }
            _nextReport = now + ReportGapSeconds;
            skipped = Skipped;
            Skipped = 0;
            return true;
        }

        /// <summary>The frame time (ms, to 0.1) that a share <paramref name="q"/> of the window's frames did not exceed.</summary>
        public double WindowPercentile(double q)
        {
            if (WindowFrames == 0)
            {
                return double.NaN;
            }
            int need = Math.Max(1, (int)Math.Ceiling(q * WindowFrames));
            int sum = 0;
            for (int i = 0; i < _bins.Length - 1; i++)
            {
                sum += _bins[i];
                if (sum >= need)
                {
                    return Math.Min((i + 1) * BinMs, WindowMax);
                }
            }
            return WindowMax;
        }

        public void ResetWindow()
        {
            Array.Clear(_bins, 0, _bins.Length);
            WindowFrames = 0;
            WindowMax = 0.0;
        }

        public void Reset()
        {
            ResetWindow();
            _seen = 0;
            _nextReport = double.NegativeInfinity;
            Median = double.NaN;
            Skipped = 0;
        }
    }
}

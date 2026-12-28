using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Risk
{
    /// <summary>A global x / z point (the risk map is 2D per band).</summary>
    public struct XZ
    {
        public double X;
        public double Z;

        public XZ(double x, double z)
        {
            X = x;
            Z = z;
        }

        public static double Distance(XZ a, XZ b)
        {
            double dx = a.X - b.X;
            double dz = a.Z - b.Z;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        public override string ToString() => "(" + X.ToString("0") + ", " + Z.ToString("0") + ")";
    }

    /// <summary>Risk along a path: the worst cell crossed and the exposure Σ p · ds in km (BMS <c>CheckSafePath</c> sums samples).</summary>
    public struct PathRiskResult
    {
        public float Max;
        public float Exposure;
        public float Length;

        public void Add(in PathRiskResult other)
        {
            Max = Math.Max(Max, other.Max);
            Exposure += other.Exposure;
            Length += other.Length;
        }
    }

    /// <summary>ROADMAP phase 4 queries: <c>RiskAt</c> is <see cref="RiskGrid.RiskAt"/>; <c>RiskAlongPath</c> samples a segment.</summary>
    public static class PathRisk
    {
        /// <summary>Samples the segment a → b every <paramref name="step"/> metres (at the middle of each piece).</summary>
        public static PathRiskResult Along(RiskGrid grid, XZ a, XZ b, int band, float step, RiskMask mask = null)
        {
            var r = new PathRiskResult();
            double len = XZ.Distance(a, b);
            r.Length = (float)len;
            if (len <= 0.0)
            {
                r.Max = grid.RiskAt(a.X, a.Z, band, mask);
                return r;
            }
            double s = step > 1f ? step : grid.CellSize * 0.5f;
            int n = Math.Max(1, (int)Math.Ceiling(len / s));
            double ds = len / n;
            for (int i = 0; i < n; i++)
            {
                double t = (i + 0.5) / n;
                float p = grid.RiskAt(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t, band, mask);
                if (p > r.Max)
                {
                    r.Max = p;
                }
                r.Exposure += (float)(p * ds / 1000.0);
            }
            return r;
        }

        public static PathRiskResult AlongPolyline(RiskGrid grid, IReadOnlyList<XZ> points, int band, float step, RiskMask mask = null)
        {
            var r = new PathRiskResult();
            for (int i = 1; i < points.Count; i++)
            {
                PathRiskResult seg = Along(grid, points[i - 1], points[i], band, step, mask);
                r.Add(in seg);
            }
            return r;
        }

        public static double Length(IReadOnlyList<XZ> points)
        {
            double len = 0.0;
            for (int i = 1; i < points.Count; i++)
            {
                len += XZ.Distance(points[i - 1], points[i]);
            }
            return len;
        }
    }
}

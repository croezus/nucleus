using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Risk
{
    /// <summary>Chances of an aircraft on a one-way attack: the danger before its weapon release counts apart from the danger after it.</summary>
    public struct SurvivalResult
    {
        /// <summary>Probability to get to the release point.</summary>
        public float Reach;
        /// <summary>Probability to be lost at all, the way out included.</summary>
        public float Loss;
        /// <summary>Metres flown to the release point.</summary>
        public float ReleaseAt;
        /// <summary>Metres flown where the risk rises most before the release; negative = no danger on the way.</summary>
        public float WorstAt;
        /// <summary>Highest risk of a cell before the release.</summary>
        public float Max;
    }

    /// <summary>
    /// The risk map gives the kill probability of a whole engagement in each cell, so cells of one zone must not be multiplied. Along the
    /// path only a rise of the risk counts: entering a zone, or a second one on top of it. The level already paid for fades slowly, so a
    /// ridge that hides the aircraft for a moment does not make the same battery count twice.
    /// </summary>
    public static class PathSurvival
    {
        /// <summary>The paid level falls to 37 % over this distance outside the danger, m.</summary>
        public const float ForgetMeters = 20000f;
        /// <summary>Share of the danger at the release point met again while turning away from it.</summary>
        public const float EgressShare = 0.5f;

        /// <param name="points">The way to the target; its last point is the target.</param>
        /// <param name="releaseDistance">Weapon release this far from the target, m (straight line).</param>
        /// <param name="finalBand">Altitude band flown within <paramref name="climbDistance"/> of the target; negative = the same one.</param>
        public static SurvivalResult Along(RiskGrid grid, IReadOnlyList<XZ> points, int band, float releaseDistance, float step, RiskMask mask = null,
            int finalBand = -1, float climbDistance = 0f)
        {
            var r = new SurvivalResult { Reach = 1f, WorstAt = -1f };
            if (grid == null || points == null || points.Count == 0)
            {
                return r;
            }
            XZ target = points[points.Count - 1];
            int BandAt(XZ p) => finalBand >= 0 && XZ.Distance(p, target) <= climbDistance ? finalBand : band;
            double ds = step > 1f ? step : grid.CellSize * 0.5f;
            double paid = 0.0, hazard = 0.0, worst = 0.0, flown = 0.0;
            double last = 0.0;
            bool released = Visit(grid, points[0], target, BandAt(points[0]), releaseDistance, mask, 0.0, flown, ref paid, ref hazard, ref worst, ref last, ref r);
            for (int i = 1; i < points.Count && !released; i++)
            {
                XZ a = points[i - 1], b = points[i];
                double len = XZ.Distance(a, b);
                int n = Math.Max(1, (int)Math.Ceiling(len / ds));
                for (int k = 1; k <= n && !released; k++)
                {
                    double t = (double)k / n;
                    flown += len / n;
                    var p = new XZ(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t);
                    released = Visit(grid, p, target, BandAt(p), releaseDistance, mask,
                        len / n, flown, ref paid, ref hazard, ref worst, ref last, ref r);
                }
            }
            r.ReleaseAt = (float)flown;
            r.Reach = (float)Math.Exp(-hazard);
            r.Loss = 1f - (float)Math.Exp(-(hazard + EgressShare * last));
            return r;
        }

        /// <summary>One sample. True at the release point.</summary>
        private static bool Visit(RiskGrid grid, XZ p, XZ target, int band, float releaseDistance, RiskMask mask, double ds, double flown,
            ref double paid, ref double hazard, ref double worst, ref double last, ref SurvivalResult r)
        {
            float risk = grid.RiskAt(p.X, p.Z, band, mask);
            double level = Hazard(risk);
            double rise = level - paid;
            if (rise > 0.0)
            {
                hazard += rise;
                paid = level;
                if (rise > worst)
                {
                    worst = rise;
                    r.WorstAt = (float)flown;
                }
            }
            else
            {
                paid = Math.Max(level, paid * Math.Exp(-ds / ForgetMeters));
            }
            r.Max = Math.Max(r.Max, risk);
            last = level;
            return XZ.Distance(p, target) <= releaseDistance;
        }

        private static double Hazard(float risk) => -Math.Log(1.0 - Math.Min(0.99, Math.Max(0.0, risk)));
    }
}

using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>What one AWACS station remembers of the fighters it gave way to.</summary>
    public sealed class AwacsStandoffState
    {
        public bool Moved;
        /// <summary>The orbit in use while <see cref="Moved"/>.</summary>
        public XZ Point;
        public double ThreatAt = double.NegativeInfinity;
        public uint ThreatId;
        /// <summary>Distance of the nearest threat to the normal orbit, m; NaN = none now.</summary>
        public double Distance = double.NaN;

        public void Clear()
        {
            Moved = false;
            ThreatAt = double.NegativeInfinity;
            ThreatId = 0;
            Distance = double.NaN;
        }
    }

    /// <summary>
    /// An AWACS station gives way to enemy fighters that fly at it (BL4, tracker #171): all 8 AWACS lost in two matches fell to AAM-36, most
    /// fired from 39-74 km, and evading once a fighter was near came too late. Only what the faction tracks of a fighter counts, its place and
    /// its course, not what it carries.
    /// </summary>
    public static class AwacsStandoff
    {
        public const float DefaultStandoff = 90000f;
        /// <summary>The station is moved at most this far, m: further back its radar no longer sees the front.</summary>
        public const double MaxShift = 40000.0;
        /// <summary>A fighter below this altitude (m) has far less reach and is not meant.</summary>
        public const float MinThreatAltitude = 4000f;
        /// <summary>An older track (s) says nothing about where the fighter is.</summary>
        public const float MaxTrackAge = 30f;
        /// <summary>Back on the normal orbit after this long without a threat, s.</summary>
        public const double QuietSeconds = 120.0;
        /// <summary>A moved orbit is moved on only when it gains at least this much distance, m.</summary>
        public const double MinGain = 5000.0;
        private const double StepMeters = 2500.0;
        /// <summary>Cosine of 40°, the largest angle between its course and the way to the AWACS.</summary>
        private const double MinCourse = 0.766;

        /// <summary>A fresh contact of a fighter type, high, close enough and on its way to <paramref name="pos"/>.</summary>
        public static bool IsThreat(in InterceptCandidate e, XZ pos, double standoff)
        {
            if (e.Hvt != HvtKind.None || e.IsAwacs || e.IsHeavyOrBomber || e.Altitude < MinThreatAltitude || e.TrackAge > MaxTrackAge)
            {
                return false;
            }
            double dx = pos.X - e.Pos.X, dz = pos.Z - e.Pos.Z;
            double d = Math.Sqrt(dx * dx + dz * dz);
            double v = Math.Sqrt((double)e.VelX * e.VelX + (double)e.VelZ * e.VelZ);
            return d <= standoff && v > 10.0 && (d < 1.0 || (e.VelX * dx + e.VelZ * dz) / (d * v) >= MinCourse);
        }

        /// <summary>
        /// Where the orbit is now: the normal one, or moved toward <paramref name="rear"/> until every threat is <paramref name="standoff"/>
        /// away, as far as <see cref="MaxShift"/>, the rear, the map and the risk (<paramref name="alr"/>) allow.
        /// </summary>
        public static XZ Orbit(XZ orbit, XZ rear, IReadOnlyList<InterceptCandidate> enemies, float standoff, float alr, Func<XZ, float> risk,
            double mapX, double mapZ, double now, AwacsStandoffState state)
        {
            if (standoff <= 0f)
            {
                state.Clear();
                return orbit;
            }
            bool keeps = state.Moved && XZ.Distance(state.Point, orbit) <= MaxShift + StepMeters; // else the station itself went elsewhere
            XZ current = keeps ? state.Point : orbit;
            state.Distance = double.NaN;
            for (int i = 0; i < enemies.Count; i++)
            {
                InterceptCandidate e = enemies[i];
                if (!Counts(in e, orbit, current, standoff))
                {
                    continue;
                }
                double d = XZ.Distance(e.Pos, orbit);
                state.ThreatAt = now;
                if (!(d >= state.Distance))
                {
                    state.Distance = d;
                    state.ThreatId = e.Id;
                }
            }
            if (double.IsNaN(state.Distance))
            {
                if (keeps && now - state.ThreatAt <= QuietSeconds)
                {
                    return current;
                }
                state.Clear();
                return orbit;
            }
            double length = XZ.Distance(orbit, rear);
            double limit = Math.Min(MaxShift, length);
            double currentGap = Gap(current, orbit, current, enemies, standoff);
            double bestGap = 0.0;
            XZ best = current;
            for (double shift = StepMeters; shift <= limit && currentGap < standoff && bestGap < standoff; shift += StepMeters)
            {
                var p = new XZ(orbit.X + (rear.X - orbit.X) * shift / length, orbit.Z + (rear.Z - orbit.Z) * shift / length);
                if (!MapBounds.Contains(p, mapX, mapZ, MapBounds.DefaultMarginMeters) || risk(p) > alr)
                {
                    continue;
                }
                double gap = Gap(p, orbit, current, enemies, standoff);
                if (gap > bestGap)
                {
                    bestGap = gap;
                    best = p;
                }
            }
            bool goes = bestGap > currentGap + (keeps ? MinGain : 0.0);
            state.Moved = keeps || goes;
            state.Point = goes ? best : current;
            return state.Point;
        }

        private static bool Counts(in InterceptCandidate e, XZ orbit, XZ current, double standoff)
            => IsThreat(in e, orbit, standoff) || IsThreat(in e, current, standoff);

        /// <summary>Distance from <paramref name="p"/> to the nearest threat.</summary>
        private static double Gap(XZ p, XZ orbit, XZ current, IReadOnlyList<InterceptCandidate> enemies, double standoff)
        {
            double gap = double.MaxValue;
            for (int i = 0; i < enemies.Count; i++)
            {
                InterceptCandidate e = enemies[i];
                if (Counts(in e, orbit, current, standoff))
                {
                    gap = Math.Min(gap, XZ.Distance(p, e.Pos));
                }
            }
            return gap;
        }
    }
}

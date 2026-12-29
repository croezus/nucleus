using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Logistics
{
    /// <summary>
    /// Looks for a strip around a place in small steps, a few per frame: first all places and directions on the coarse terrain grid, then the best
    /// of them exactly, with small shifts, because a kink or a tree shows only there.
    /// </summary>
    public sealed class StolSearch
    {
        private const float FieldGrid = 200f;
        private const float HilltopGrid = 60f;
        private const float Turn = 15f;
        /// <summary>Of each kind: rough hilltops must not push every field out of the list, or the other way round.</summary>
        private const int Kept = 60;
        private const int PerPlace = 3;
        private const float PlaceMeters = 300f;

        private readonly double _x;
        private readonly double _z;
        private readonly float _fieldRadius;
        private readonly float _hillRadius;
        private readonly bool _wantHeight;
        private readonly GroundHeight _coarse;
        private readonly GroundHeight _exact;
        private readonly Func<StolSite, bool> _allowed;
        private readonly List<(StolSite site, float score)> _best = new List<(StolSite, float)>(2 * Kept);
        private bool _hill;
        private int _ix;
        private int _iz;
        private int _turn;
        private bool _sorted;
        private int _next;
        private int _shift;
        private int _stage;
        private int _rays;
        private float _roughness = float.MaxValue;

        /// <param name="hillRadius">0 = no hilltops; <paramref name="fieldRadius"/> likewise.</param>
        /// <param name="allowed">What the ground does not show: units on it, runways, enemies, risk. Asked once per place, before the exact look.</param>
        public StolSearch(double x, double z, float fieldRadius, float hillRadius, bool wantHeight, GroundHeight coarse, GroundHeight exact,
            Func<StolSite, bool> allowed)
        {
            _x = x;
            _z = z;
            _fieldRadius = fieldRadius;
            _hillRadius = hillRadius;
            _wantHeight = wantHeight;
            _coarse = coarse;
            _exact = (px, pz) =>
            {
                _rays++;
                return exact(px, pz);
            };
            _allowed = allowed;
            _hill = fieldRadius <= 0f;
            Rewind();
        }

        public bool Done { get; private set; }

        public bool Found { get; private set; }

        public StolSite Result { get; private set; }

        /// <summary>Exact looks at the ground so far, and places that passed the coarse one.</summary>
        public int Rays => _rays;

        public int Candidates => _best.Count;

        /// <summary>Goes on until it is done or has used up about <paramref name="places"/> coarse checks or <paramref name="rays"/> exact ones.</summary>
        public void Step(int places, int rays)
        {
            for (int i = 0; i < places && !_sorted; i++)
            {
                if (!NextPlace())
                {
                    _best.Sort((a, b) => b.score.CompareTo(a.score));
                    _sorted = true;
                }
            }
            int until = _rays + rays;
            while (_sorted && !Done && _rays < until)
            {
                NextCheck();
            }
        }

        private float Radius => _hill ? _hillRadius : _fieldRadius;

        private float Grid => _hill ? HilltopGrid : FieldGrid;

        private void Rewind()
        {
            _ix = -(int)(Radius / Grid);
            _iz = _ix;
            _turn = 0;
        }

        private bool NextPlace()
        {
            int n = (int)(Radius / Grid);
            if (_iz > n)
            {
                if (_hill || _hillRadius <= 0f)
                {
                    return false;
                }
                _hill = true;
                Rewind();
                return true;
            }
            double mx = _x + _ix * (double)Grid;
            double mz = _z + _iz * (double)Grid;
            float heading = _turn * Turn;
            if (Radius > 0f && (_ix * _ix + _iz * _iz) * Grid * Grid <= Radius * Radius)
            {
                float length = _hill ? StolSites.HilltopMeters : StolSites.FieldMeters;
                StolSites.Direction(heading, out double dx, out double dz);
                // The place is the middle of the strip, where the cargo comes out.
                var site = new StolSite { X = mx - dx * length * 0.5, Z = mz - dz * length * 0.5, Heading = heading, Length = length, Hilltop = _hill };
                if (StolSites.Promising(_coarse, in site))
                {
                    Keep(in site);
                }
            }
            if (++_turn * Turn >= 360f)
            {
                _turn = 0;
                if (++_ix > n)
                {
                    _ix = -n;
                    _iz++;
                }
            }
            return true;
        }

        private void Keep(in StolSite site)
        {
            float score = StolSites.Score(in site, _x, _z, Math.Max(_fieldRadius, _hillRadius), _wantHeight);
            int near = 0;
            int worstNear = -1;
            int worst = -1;
            int kept = 0;
            for (int i = 0; i < _best.Count; i++)
            {
                StolSite b = _best[i].site;
                if (b.Hilltop != site.Hilltop)
                {
                    continue;
                }
                kept++;
                if (worst < 0 || _best[i].score < _best[worst].score)
                {
                    worst = i;
                }
                if (Math.Abs(b.X - site.X) < PlaceMeters && Math.Abs(b.Z - site.Z) < PlaceMeters)
                {
                    near++;
                    if (worstNear < 0 || _best[i].score < _best[worstNear].score)
                    {
                        worstNear = i;
                    }
                }
            }
            if (near >= PerPlace)
            {
                if (_best[worstNear].score < score)
                {
                    _best[worstNear] = (site, score);
                }
            }
            else if (kept < Kept)
            {
                _best.Add((site, score));
            }
            else if (_best[worst].score < score)
            {
                _best[worst] = (site, score);
            }
        }

        private void NextCheck()
        {
            if (_next >= _best.Count)
            {
                Done = true;
                return;
            }
            StolSite s = _best[_next].site;
            if (Found && (Math.Abs(s.X - Result.X) > PlaceMeters || Math.Abs(s.Z - Result.Z) > PlaceMeters))
            {
                _next++; // the other ways to use the hilltop that was found
                return;
            }
            if (_shift == 0 && _stage == 0 && _allowed != null && !_allowed(s))
            {
                _next++;
                return;
            }
            Shift(ref s, _shift);
            if (StolSites.Check(_exact, in s, _stage) != null)
            {
                NextShift(s.Hilltop);
                return;
            }
            if (++_stage >= StolSites.Stages)
            {
                s.Y = _exact(s.X, s.Z);
                float roughness = s.Hilltop ? StolSites.Roughness(_exact, in s) : 0f;
                if (roughness < _roughness)
                {
                    _roughness = roughness;
                    Result = s;
                    Found = true;
                }
                Done = !s.Hilltop;
                NextShift(s.Hilltop);
            }
        }

        private void NextShift(bool hilltop)
        {
            _stage = 0;
            if (++_shift >= Shifts(hilltop))
            {
                _shift = 0;
                _next++;
            }
        }

        private static int Shifts(bool hilltop) => hilltop ? 27 : 3;

        private static void Shift(ref StolSite s, int i)
        {
            StolSites.Direction(s.Heading, out double dx, out double dz);
            float along = s.Hilltop ? Near(i % 9) * 15f : 0f;
            float side = s.Hilltop ? Near(i / 9) * 20f : Near(i) * 50f;
            s.X += dx * along + dz * side;
            s.Z += dz * along - dx * side;
        }

        /// <summary>0, 1, -1, 2, -2, …</summary>
        private static int Near(int i) => (i & 1) == 1 ? (i + 1) / 2 : -i / 2;
    }
}

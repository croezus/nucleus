using System.Collections.Generic;

namespace Nucleus.Pure.Risk
{
    /// <summary>What a checkpoint is for, in the order a sortie passes them.</summary>
    public enum CheckpointKind : byte
    {
        /// <summary>A bend of the route.</summary>
        Transit = 0,
        /// <summary>A point the aircraft holds at: package rendezvous, patrol or orbit anchor.</summary>
        Rendezvous,
        /// <summary>Initial point: the run-in to the launch point starts here, lined up with the target.</summary>
        Ip,
        /// <summary>Weapon release. Never skipped by <see cref="RoutePlan.Advance"/> or <see cref="RoutePlan.Rejoin"/>: only <see cref="RoutePlan.Complete"/> passes it.</summary>
        Launch,
        /// <summary>Way out after the release.</summary>
        Egress,
        /// <summary>The home base.</summary>
        Home,
    }

    /// <summary>Altitude a checkpoint is flown at.</summary>
    public enum CheckpointAlt : byte
    {
        /// <summary>The altitude of the caller (its band, the goal's altitude).</summary>
        Auto = 0,
        /// <summary>The bands of <see cref="RiskBands"/>, in the same order.</summary>
        Nap,
        Low,
        Mask,
        General,
        VeryHigh,
    }

    /// <summary>One point of a <see cref="RoutePlan"/>.</summary>
    public struct Checkpoint
    {
        public XZ Pos;
        public CheckpointAlt AltMode;
        public CheckpointKind Kind;

        public Checkpoint(XZ pos, CheckpointKind kind, CheckpointAlt alt = CheckpointAlt.Auto)
        {
            Pos = pos;
            Kind = kind;
            AltMode = alt;
        }
    }

    /// <summary>
    /// An aircraft's route as a list of checkpoints, flown in order. A straight line is a plan too (one checkpoint, its risk checked), so
    /// an aircraft always has a plan. Points are passed when reached or when abeam and already closer to the next one; after a defence
    /// <see cref="Rejoin"/> picks the nearest point ahead, so the aircraft goes on instead of turning back.
    /// </summary>
    public sealed class RoutePlan
    {
        /// <summary>Share of the leg after a point that must be behind the aircraft before the point counts as passed abeam.</summary>
        public const double AbeamShare = 0.25;

        private readonly List<Checkpoint> _points = new List<Checkpoint>(12);

        public int Next { get; private set; }

        /// <summary>Worst risk and exposure of the way to the goal, and the acceptable risk it was judged by.</summary>
        public PathRiskResult Risk;
        public float Alr;

        /// <summary>The way to the goal is a straight line.</summary>
        public bool Direct;

        /// <summary>The way to the goal is above the acceptable risk and no detour is under it: hold instead of going through.</summary>
        public bool Blocked;

        public int Count => _points.Count;

        public Checkpoint this[int i] => _points[i];

        public bool HasCurrent => Next >= 0 && Next < _points.Count;

        /// <summary>The checkpoint to fly to now; the last one once all are passed.</summary>
        public Checkpoint Current => _points[Next < _points.Count ? Next : _points.Count - 1];

        public void Clear()
        {
            _points.Clear();
            Next = 0;
            Risk = default;
            Alr = 0f;
            Direct = false;
            Blocked = false;
        }

        public void Add(XZ pos, CheckpointKind kind, CheckpointAlt alt = CheckpointAlt.Auto) => _points.Add(new Checkpoint(pos, kind, alt));

        /// <summary>Moves the first remaining checkpoint of <paramref name="kind"/> (a goal that drifts, such as a moving target).</summary>
        public bool Move(CheckpointKind kind, XZ pos)
        {
            for (int i = Next; i < _points.Count; i++)
            {
                if (_points[i].Kind == kind)
                {
                    Checkpoint c = _points[i];
                    c.Pos = pos;
                    _points[i] = c;
                    return true;
                }
            }
            return false;
        }

        public bool Has(CheckpointKind kind)
        {
            for (int i = Next; i < _points.Count; i++)
            {
                if (_points[i].Kind == kind)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// True when an aircraft at <paramref name="self"/> has passed <paramref name="cur"/> on the side: well along the leg to
        /// <paramref name="next"/> and closer to it than the point itself is.
        /// </summary>
        public static bool PastAbeam(XZ self, XZ cur, XZ next)
        {
            double dx = next.X - cur.X;
            double dz = next.Z - cur.Z;
            double segSq = dx * dx + dz * dz;
            if (segSq <= 1.0)
            {
                return false;
            }
            double proj = ((self.X - cur.X) * dx + (self.Z - cur.Z) * dz) / segSq;
            return proj > AbeamShare && XZ.Distance(self, next) < XZ.Distance(cur, next);
        }

        /// <summary>Passes the points reached or left abeam. The last point and a launch point stay current. Returns the number passed.</summary>
        public int Advance(XZ self, double radius)
        {
            int passed = 0;
            while (Next < _points.Count - 1 && _points[Next].Kind != CheckpointKind.Launch)
            {
                XZ cur = _points[Next].Pos;
                if (XZ.Distance(self, cur) >= radius && !PastAbeam(self, cur, _points[Next + 1].Pos))
                {
                    break;
                }
                Next++;
                passed++;
            }
            return passed;
        }

        /// <summary>Continues from point <paramref name="index"/> (clamped); used when the same route gets a new end.</summary>
        public void SkipTo(int index)
        {
            Next = index < 0 ? 0 : index > _points.Count - 1 ? System.Math.Max(0, _points.Count - 1) : index;
        }

        /// <summary>Marks every point up to and including the first remaining one of <paramref name="kind"/> as passed.</summary>
        public bool Complete(CheckpointKind kind)
        {
            for (int i = Next; i < _points.Count; i++)
            {
                if (_points[i].Kind == kind)
                {
                    Next = i + 1;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// After leaving the route (a missile defeated, a fight): continue from the nearest remaining point, never an earlier one, and not one
        /// behind the aircraft (<paramref name="dirX"/>, <paramref name="dirZ"/> = its horizontal direction, 0 = unknown) while another lies
        /// ahead. A launch point that has not been used is never jumped over. Returns the number of points skipped.
        /// </summary>
        public int Rejoin(XZ self, double dirX = 0.0, double dirZ = 0.0)
        {
            if (_points.Count == 0 || Next >= _points.Count)
            {
                return 0;
            }
            int last = _points.Count - 1;
            for (int i = Next; i <= last; i++)
            {
                if (_points[i].Kind == CheckpointKind.Launch)
                {
                    last = i;
                    break;
                }
            }
            int best = -1;
            double bestDist = double.MaxValue;
            for (int i = Next; i <= last; i++)
            {
                XZ p = _points[i].Pos;
                double ahead = (p.X - self.X) * dirX + (p.Z - self.Z) * dirZ;
                if (ahead < 0.0 && i < last)
                {
                    continue; // behind: would mean turning back
                }
                double d = XZ.Distance(self, p);
                if (d < bestDist && (i < last || best < 0))
                {
                    bestDist = d;
                    best = i;
                }
            }
            if (best < 0)
            {
                best = last;
            }
            while (best < last && PastAbeam(self, _points[best].Pos, _points[best + 1].Pos))
            {
                best++;
            }
            int skipped = best - Next;
            Next = best;
            return skipped;
        }

        /// <summary>Distance left to fly through the remaining points up to and including the first of <paramref name="until"/> (or the last), m.</summary>
        public double DistanceLeft(XZ self, CheckpointKind until)
        {
            double sum = 0.0;
            XZ from = self;
            for (int i = Next; i < _points.Count; i++)
            {
                sum += XZ.Distance(from, _points[i].Pos);
                from = _points[i].Pos;
                if (_points[i].Kind == until)
                {
                    break;
                }
            }
            return sum;
        }
    }
}

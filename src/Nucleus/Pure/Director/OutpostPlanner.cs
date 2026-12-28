using System;
using System.Collections.Generic;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>What <see cref="OutpostPlanner"/> looks at. Lists may be reused by the caller.</summary>
    public sealed class OutpostPicture
    {
        public readonly List<XZ> OwnBases = new List<XZ>(8);
        public readonly List<XZ> EnemyBases = new List<XZ>(8);
        public readonly List<XZ> EnemyGround = new List<XZ>(64);
        public readonly List<XZ> AirDefence = new List<XZ>(64);
        /// <summary>Standing outposts, and places that were lost or had no landing strip.</summary>
        public readonly List<XZ> Refused = new List<XZ>(8);
        /// <summary>Ground height, m; 0 or less = water.</summary>
        public GroundHeight Ground;
        /// <summary>True where a transport plane may not go.</summary>
        public Func<XZ, bool> Dangerous;
    }

    /// <summary>
    /// Where a new air-defence position away from airbases is worth a flight: on the own side, in a gap of the air defence, with a view of
    /// low flying aircraft that come from the enemy, and with ground that a plane can probably land on. Works in steps.
    /// </summary>
    public sealed class OutpostPlanner
    {
        public const float GapMeters = 6000f;
        public const float EnemyGroundMeters = 6000f;
        /// <summary>A strip that sees less than this from the ground is no place for a position.</summary>
        public const float MinView = 0.5f;
        private const float RefusedMeters = 4000f;
        private const float MinHomeMeters = 6000f;
        private const float MaxHomeMeters = 30000f;
        private const float MinEnemyBaseMeters = 15000f;
        /// <summary>Distance to the own airbase over the distance to the enemy's: beyond this it is not the own side any more.</summary>
        private const float OwnSideShare = 0.8f;
        private const float Grid = 1500f;
        private const float HilltopBonus = 0.4f;
        private const float ViewMeters = 15000f;
        private const float ViewStep = 1000f;
        private const float EyeMeters = 10f;
        private const float LowFlight = 100f;

        private readonly OutpostPicture _p;
        private readonly List<(XZ at, XZ enemy, float front)> _cells = new List<(XZ, XZ, float)>();
        private float _best = float.MinValue;
        private int _next;

        /// <summary>The picture is read at once except for the ground, which <see cref="Step"/> looks at.</summary>
        public OutpostPlanner(OutpostPicture p)
        {
            _p = p;
            if (p.OwnBases.Count == 0 || p.EnemyBases.Count == 0 || p.Ground == null)
            {
                return;
            }
            var seen = new HashSet<long>();
            int reach = (int)(MaxHomeMeters / Grid);
            for (int b = 0; b < p.OwnBases.Count; b++)
            {
                long cx = (long)Math.Round(p.OwnBases[b].X / Grid);
                long cz = (long)Math.Round(p.OwnBases[b].Z / Grid);
                for (long ix = cx - reach; ix <= cx + reach; ix++)
                {
                    for (long iz = cz - reach; iz <= cz + reach; iz++)
                    {
                        var at = new XZ(ix * Grid, iz * Grid);
                        if (seen.Add(ix * 1000003L + iz) && Allowed(p, at, out XZ enemy, out float front))
                        {
                            _cells.Add((at, enemy, front));
                        }
                    }
                }
            }
        }

        public bool Done => _next >= _cells.Count;

        public bool Found => _best > float.MinValue;

        public XZ Spot { get; private set; }

        /// <summary>The enemy airbase it looks towards, and the share of the low airspace it sees there.</summary>
        public XZ Enemy { get; private set; }

        public float SpotView { get; private set; }

        /// <summary>Looks at the next <paramref name="cells"/> places: can a plane probably land there, and what is seen from it.</summary>
        public void Step(int cells)
        {
            for (int end = Math.Min(_cells.Count, _next + cells); _next < end; _next++)
            {
                (XZ at, XZ enemy, float front) = _cells[_next];
                bool hill = Landable(at, hilltop: true);
                if (!hill && !Landable(at, hilltop: false))
                {
                    continue;
                }
                float view = View(_p.Ground, at, enemy);
                float score = 2f * view + front + (hill ? HilltopBonus : 0f);
                if (view >= MinView && score > _best)
                {
                    _best = score;
                    Spot = at;
                    Enemy = enemy;
                    SpotView = view;
                }
            }
        }

        private bool Landable(XZ at, bool hilltop)
        {
            float length = hilltop ? StolSites.HilltopMeters : StolSites.FieldMeters;
            for (float heading = 0f; heading < 360f; heading += 15f)
            {
                StolSites.Direction(heading, out double dx, out double dz);
                var site = new StolSite { X = at.X - dx * length * 0.5, Z = at.Z - dz * length * 0.5, Heading = heading, Length = length, Hilltop = hilltop };
                if (StolSites.Promising(_p.Ground, in site))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool Allowed(OutpostPicture p, XZ at, out XZ enemy, out float front)
        {
            enemy = default;
            front = 0f;
            double home = Nearest(p.OwnBases, at, out _);
            double foe = Nearest(p.EnemyBases, at, out enemy);
            if (home < MinHomeMeters || home > MaxHomeMeters || foe < MinEnemyBaseMeters || home > foe * OwnSideShare
                || !(p.Ground(at.X, at.Z) > 1f)
                || Nearest(p.AirDefence, at, out _) < GapMeters || Nearest(p.Refused, at, out _) < RefusedMeters
                || Nearest(p.EnemyGround, at, out _) < EnemyGroundMeters || (p.Dangerous != null && p.Dangerous(at)))
            {
                return false;
            }
            front = (float)(home / foe); // towards the front rather than behind the airbase
            return true;
        }

        /// <summary>Share of the airspace 100 m over the ground towards <paramref name="enemy"/> (45 degrees to both sides) that is seen from there.</summary>
        public static float View(GroundHeight ground, XZ at, XZ enemy)
        {
            float eye = ground(at.X, at.Z) + EyeMeters;
            float heading = (float)(Math.Atan2(enemy.X - at.X, enemy.Z - at.Z) * 180.0 / Math.PI);
            int seen = 0;
            int all = 0;
            for (int i = -3; i <= 3; i++)
            {
                StolSites.Direction(heading + i * 15f, out double dx, out double dz);
                float steepest = float.MinValue;
                for (float d = ViewStep; d <= ViewMeters; d += ViewStep)
                {
                    float h = Math.Max(0f, ground(at.X + dx * d, at.Z + dz * d));
                    all++;
                    seen += (h + LowFlight - eye) / d >= steepest ? 1 : 0;
                    steepest = Math.Max(steepest, (h - eye) / d);
                }
            }
            return (float)seen / all;
        }

        private static double Nearest(List<XZ> places, XZ at, out XZ nearest)
        {
            double best = double.MaxValue;
            nearest = default;
            for (int i = 0; i < places.Count; i++)
            {
                double d = XZ.Distance(places[i], at);
                if (d < best)
                {
                    best = d;
                    nearest = places[i];
                }
            }
            return best;
        }
    }
}

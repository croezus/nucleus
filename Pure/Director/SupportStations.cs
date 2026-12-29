using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// How far a jamming pod blinds a radar, from the game's own code. The pod adds <c>falloff(distance) · power</c> every 0.2 s, divided by
    /// the radar's <c>jamTolerance</c>; the sum decays by itself each second, and the radar is blind while it is above the tolerance. So one
    /// pod holds a radar down while <c>strength &gt; tolerance² / 5</c>. The pod has no range limit of its own, but the game does not aim it
    /// beyond the weapon's listed range (50 km).
    /// </summary>
    public static class JamPhysics
    {
        public const float TicksPerSecond = 5f;
        /// <summary>The sum sags between two ticks and the pod's power supply rarely stays full.</summary>
        public const float Reserve = 1.5f;
        private const float StepMeters = 500f;

        public static float NeededStrength(float tolerance)
        {
            return Math.Max(0f, tolerance) * Math.Max(tolerance, 0.1f) / TicksPerSecond;
        }

        /// <summary>The largest distance up to <paramref name="maxRange"/> at which one pod blinds the radar; 0 = never.</summary>
        public static float EffectiveRange(Func<float, float> falloff, float tolerance, float maxRange)
        {
            if (falloff == null)
            {
                return maxRange;
            }
            float needed = NeededStrength(tolerance) * Reserve;
            for (float d = maxRange; d > 0f; d -= StepMeters)
            {
                if (falloff(d) >= needed)
                {
                    return d;
                }
            }
            return 0f;
        }
    }

    /// <summary>
    /// The station of a stand-off jammer: an orbit at the edge of the effective jamming range, on the own side of the radar, with the orbit
    /// and the way to it outside hostile air defence. No such orbit means the radar is not worth the aircraft (deep targets).
    /// </summary>
    public static class JamStation
    {
        public const float EdgeMargin = 1500f;
        /// <summary>A station in use is kept up to this much more risk, so that it does not jump with every map update.</summary>
        public const float KeepRiskFactor = 1.4f;
        /// <summary>The station against an aircraft is this much closer: an AWACS circles about as wide as the jammer.</summary>
        public const float MovingMargin = 6000f;
        public const int OrbitSamples = 8;
        /// <summary>A pod needs a line of sight: at least this many of the points of a new orbit see the target. One in use is kept with half of them.</summary>
        public const int MinInSight = 6;
        private const double PathStep = 4000.0;
        /// <summary>The first part of the way is over the own airbase, whatever the map says.</summary>
        private const double PathSkip = 8000.0;

        /// <summary>From the own side outwards; past 90° the orbit would lie behind the radar.</summary>
        private static readonly double[] Angles = { 0, 15, -15, 30, -30, 45, -45, 60, -60, 75, -75, 90, -90 };

        /// <summary>Horizontal distance from the radar to the orbit's centre: the far side of the orbit still reaches the radar.</summary>
        public static float Standoff(float effectiveRange, float altitude, float orbitRadius)
        {
            float flat = (float)Math.Sqrt(Math.Max(0f, effectiveRange * effectiveRange - altitude * altitude));
            return Math.Max(0f, flat - orbitRadius - EdgeMargin);
        }

        /// <summary>
        /// The station against a target that moves: closer than the edge, kept while the target stays inside the edge, then moved after it.
        /// The edge itself when closer is too hot.
        /// </summary>
        /// <param name="sees">Whether the target is in sight from a point at the altitude of the orbit; null = always. No orbit with a view: as without.</param>
        public static bool TryFindMoving(XZ target, XZ home, float standoff, float orbitRadius, float alr, Func<XZ, float> risk,
            double mapX, double mapZ, bool hasPrevious, XZ previous, out XZ station, Func<XZ, bool> sees = null)
        {
            float near = standoff - MovingMargin;
            float edge = standoff + EdgeMargin;
            return (sees != null && (Search(target, home, near, edge, orbitRadius, alr, risk, mapX, mapZ, hasPrevious, previous, sees, out station)
                    || Search(target, home, standoff, edge, orbitRadius, alr, risk, mapX, mapZ, hasPrevious, previous, sees, out station)))
                || Search(target, home, near, edge, orbitRadius, alr, risk, mapX, mapZ, hasPrevious, previous, null, out station)
                || Search(target, home, standoff, edge, orbitRadius, alr, risk, mapX, mapZ, hasPrevious, previous, null, out station);
        }

        /// <param name="home">The own airbase nearest to the radar.</param>
        /// <param name="risk">Risk at a point, at the altitude of the orbit.</param>
        public static bool TryFind(XZ radar, XZ home, float standoff, float orbitRadius, float alr, Func<XZ, float> risk,
            double mapX, double mapZ, bool hasPrevious, XZ previous, out XZ station, Func<XZ, bool> sees = null)
            => (sees != null && Search(radar, home, standoff, standoff + EdgeMargin, orbitRadius, alr, risk, mapX, mapZ, hasPrevious, previous, sees, out station))
                || Search(radar, home, standoff, standoff + EdgeMargin, orbitRadius, alr, risk, mapX, mapZ, hasPrevious, previous, null, out station);

        /// <summary>How many of the <see cref="OrbitSamples"/> points of the orbit see the target.</summary>
        public static int InSight(XZ c, float radius, Func<XZ, bool> sees)
        {
            int n = 0;
            for (int i = 0; i < OrbitSamples; i++)
            {
                double a = i * 2.0 * Math.PI / OrbitSamples;
                n += sees(new XZ(c.X + Math.Cos(a) * radius, c.Z + Math.Sin(a) * radius)) ? 1 : 0;
            }
            return n;
        }

        /// <param name="keepWithin">A station in use is kept up to this distance from the radar.</param>
        private static bool Search(XZ radar, XZ home, float standoff, float keepWithin, float orbitRadius, float alr, Func<XZ, float> risk,
            double mapX, double mapZ, bool hasPrevious, XZ previous, Func<XZ, bool> sees, out XZ station)
        {
            station = home;
            if (standoff < orbitRadius)
            {
                return false;
            }
            if (hasPrevious)
            {
                double d = XZ.Distance(previous, radar);
                if (d <= keepWithin && d >= standoff * 0.8
                    && OrbitRisk(previous, orbitRadius, risk) <= alr * KeepRiskFactor
                    && (sees == null || InSight(previous, orbitRadius, sees) >= OrbitSamples / 2))
                {
                    station = previous;
                    return true;
                }
            }
            double dx = home.X - radar.X;
            double dz = home.Z - radar.Z;
            double len = Math.Sqrt(dx * dx + dz * dz);
            if (len < 1.0)
            {
                return false;
            }
            for (int i = 0; i < Angles.Length; i++)
            {
                double a = Angles[i] * Math.PI / 180.0;
                double ux = (dx * Math.Cos(a) - dz * Math.Sin(a)) / len;
                double uz = (dx * Math.Sin(a) + dz * Math.Cos(a)) / len;
                var p = new XZ(radar.X + ux * standoff, radar.Z + uz * standoff);
                if (MapBounds.Contains(p, mapX, mapZ, MapBounds.DefaultMarginMeters)
                    && OrbitRisk(p, orbitRadius, risk) <= alr && PathRisk(home, p, risk) <= alr
                    && (sees == null || InSight(p, orbitRadius, sees) >= MinInSight))
                {
                    station = p;
                    return true;
                }
            }
            return false;
        }

        private static float OrbitRisk(XZ c, float radius, Func<XZ, float> risk)
        {
            float worst = risk(c);
            for (int i = 0; i < OrbitSamples; i++)
            {
                double a = i * 2.0 * Math.PI / OrbitSamples;
                worst = Math.Max(worst, risk(new XZ(c.X + Math.Cos(a) * radius, c.Z + Math.Sin(a) * radius)));
            }
            return worst;
        }

        private static float PathRisk(XZ from, XZ to, Func<XZ, float> risk)
        {
            double len = XZ.Distance(from, to);
            float worst = 0f;
            for (double d = PathSkip; d < len; d += PathStep)
            {
                double t = d / len;
                worst = Math.Max(worst, risk(new XZ(from.X + (to.X - from.X) * t, from.Z + (to.Z - from.Z) * t)));
            }
            return worst;
        }
    }

    /// <summary>An airbase as <see cref="AwacsStations"/> sees it. <see cref="Id"/> tells it apart from the others (a carrier moves).</summary>
    public struct StationBase
    {
        public int Id;
        public XZ Pos;

        public StationBase(int id, XZ pos)
        {
            Id = id;
            Pos = pos;
        }
    }

    /// <summary>An own high-value object (airbase, strategic building, ship) an AWACS should watch over.</summary>
    public struct HvtPoint
    {
        public XZ Pos;
        public float Weight;

        public HvtPoint(XZ pos, float weight)
        {
            Pos = pos;
            Weight = weight;
        }
    }

    public enum AwacsStationKind : byte
    {
        /// <summary>Behind a front airbase.</summary>
        Front,
        /// <summary>Behind a front airbase far from the first station.</summary>
        Flank,
        /// <summary>Above own high-value objects the first station does not cover.</summary>
        Hvt,
    }

    /// <summary>The airbase or the objects an AWACS station belongs to, and the orbit that follows from it.</summary>
    public struct AwacsStation
    {
        public bool Valid;
        public AwacsStationKind Kind;
        /// <summary>The airbase of a front or flank station.</summary>
        public int BaseId;
        /// <summary>The object an <see cref="AwacsStationKind.Hvt"/> station belongs to.</summary>
        public XZ Anchor;
        public XZ Orbit;
        /// <summary>The own airbase farthest from the enemy: the orbit is pulled back toward it.</summary>
        public XZ Rear;
    }

    /// <summary>
    /// Where the AWACS stations are: behind a front airbase, and on a wide front a second one behind the front airbase farthest from the
    /// first. A station keeps its airbase while it can: an airbase that changes hands on the other flank must not send the AWACS there.
    /// </summary>
    public static class AwacsStations
    {
        /// <summary>The orbit keeps this distance to the nearest enemy airbase when the map allows, m.</summary>
        public const double Standoff = 60000.0;
        /// <summary>A lone station moves only to an airbase this many times closer to the enemy.</summary>
        public const double KeepRatio = 1.3;
        /// <summary>The second station stays until the two are closer than this share of the separation.</summary>
        public const double KeepSeparation = 0.8;
        private const double OneBaseBack = 15000.0;

        /// <summary>
        /// Updates both stations. <paramref name="second"/> = a second one is allowed. No enemy or no own airbase = no station
        /// (the caller falls back to its home airbase).
        /// </summary>
        public static void Update(IReadOnlyList<StationBase> own, IReadOnlyList<StationBase> enemy, bool second, double separation,
            ref AwacsStation a, ref AwacsStation b)
        {
            if (own.Count == 0 || enemy.Count == 0)
            {
                a = default;
                b = default;
                return;
            }
            int best = 0;
            for (int i = 1; i < own.Count; i++)
            {
                if (EnemyDistance(own[i].Pos, enemy, out _) < EnemyDistance(own[best].Pos, enemy, out _))
                {
                    best = i;
                }
            }
            double front = Math.Max(Standoff, EnemyDistance(own[best].Pos, enemy, out _));
            int ia = a.Valid ? IndexOf(own, a.BaseId) : -1;
            int ib = second && b.Valid ? IndexOf(own, b.BaseId) : -1;
            if (ib >= 0 && !NearFront(own, enemy, ib, front))
            {
                ib = -1;
            }
            if (ia >= 0 && ib < 0 && Math.Max(Standoff, EnemyDistance(own[ia].Pos, enemy, out _)) > KeepRatio * front)
            {
                ia = -1;
            }
            if (ia < 0 && ib >= 0)
            {
                // The other station stays where it is; this one looks for another front airbase, or takes over the only place left.
                ia = Farthest(own, enemy, At(own, enemy, ib).Orbit, separation);
                if (ia < 0)
                {
                    ia = ib;
                    ib = -1;
                }
            }
            if (ia < 0)
            {
                ia = best;
            }
            a = At(own, enemy, ia);
            if (ib >= 0 && XZ.Distance(a.Orbit, At(own, enemy, ib).Orbit) < separation * KeepSeparation)
            {
                ib = -1;
            }
            if (second && ib < 0)
            {
                ib = Farthest(own, enemy, a.Orbit, separation);
            }
            b = ib >= 0 ? At(own, enemy, ib) : default;
            if (b.Valid)
            {
                b.Kind = AwacsStationKind.Flank;
            }
        }

        /// <summary>An AWACS sees a stealth aircraft from about 35 km; less the radius of its orbit, this is what it covers, m.</summary>
        public const double CoverRadius = 30000.0;
        /// <summary>Objects this close together count as one, with the largest weight: an airbase has dozens of hangars.</summary>
        public const double GroupRadius = 8000.0;
        /// <summary>A station above objects keeps this distance to the first one, m.</summary>
        public const double MinHvtSeparation = 40000.0;
        /// <summary>What watching the other flank is worth, in weights of an object (an airbase is 3).</summary>
        public const float FlankBonus = 3f;
        /// <summary>The second station moves only to a place worth this many times more.</summary>
        public const float KeepScoreRatio = 1.5f;

        /// <summary>
        /// Updates both stations; the second one goes where it covers the most own high-value objects the first does not, with a bonus for
        /// the other flank. Nothing left to cover and no other flank = no second station. Without objects only the flanks count.
        /// </summary>
        public static void Update(IReadOnlyList<StationBase> own, IReadOnlyList<StationBase> enemy, IReadOnlyList<HvtPoint> hvts, bool second,
            double separation, ref AwacsStation a, ref AwacsStation b)
        {
            bool wasHvt = b.Valid && b.Kind == AwacsStationKind.Hvt;
            AwacsStation flank = wasHvt ? default : b;
            Update(own, enemy, second && !wasHvt, separation, ref a, ref flank);
            if (!second || !a.Valid || hvts == null || hvts.Count == 0)
            {
                b = flank;
                return;
            }
            List<HvtPoint> groups = Group(hvts);
            AwacsStation best = default;
            float bestScore = 0f;
            AwacsStation kept = default;
            float keptScore = 0f;
            for (int i = 0; i < own.Count; i++)
            {
                bool same = !wasHvt && flank.Valid && own[i].Id == flank.BaseId; // checked with its looser limits by the update above
                if (!same && !IsFront(own, enemy, i))
                {
                    continue;
                }
                AwacsStation c = At(own, enemy, i);
                c.Kind = AwacsStationKind.Flank;
                if (own[i].Id == a.BaseId || (!same && XZ.Distance(c.Orbit, a.Orbit) < separation))
                {
                    continue;
                }
                float score = FlankBonus + NewWeight(groups, c.Orbit, a.Orbit);
                Take(c, score, same && b.Valid && b.BaseId == own[i].Id, ref best, ref bestScore, ref kept, ref keptScore);
            }
            int anchor = wasHvt ? Nearest(groups, b.Anchor, GroupRadius) : -1;
            for (int i = 0; i < groups.Count; i++)
            {
                AwacsStation c = Above(own, enemy, groups[i].Pos);
                double min = i == anchor ? MinHvtSeparation * KeepSeparation : MinHvtSeparation;
                if (EnemyDistance(c.Orbit, enemy, out _) < Standoff * 0.9 || XZ.Distance(c.Orbit, a.Orbit) < min)
                {
                    continue;
                }
                Take(c, NewWeight(groups, c.Orbit, a.Orbit), i == anchor, ref best, ref bestScore, ref kept, ref keptScore);
            }
            b = kept.Valid && bestScore < keptScore * KeepScoreRatio ? kept : best;
        }

        /// <summary>The weight of the objects within <see cref="CoverRadius"/> of a valid station, each group counted once.</summary>
        public static float CoveredWeight(IReadOnlyList<HvtPoint> hvts, in AwacsStation a, in AwacsStation b, out float total)
        {
            total = 0f;
            float covered = 0f;
            List<HvtPoint> groups = Group(hvts);
            for (int i = 0; i < groups.Count; i++)
            {
                total += groups[i].Weight;
                if ((a.Valid && XZ.Distance(groups[i].Pos, a.Orbit) <= CoverRadius) || (b.Valid && XZ.Distance(groups[i].Pos, b.Orbit) <= CoverRadius))
                {
                    covered += groups[i].Weight;
                }
            }
            return covered;
        }

        private static void Take(in AwacsStation c, float score, bool current, ref AwacsStation best, ref float bestScore,
            ref AwacsStation kept, ref float keptScore)
        {
            if (score <= 0f)
            {
                return;
            }
            if (current)
            {
                kept = c;
                keptScore = score;
            }
            if (score > bestScore)
            {
                best = c;
                bestScore = score;
            }
        }

        /// <summary>The weight near <paramref name="orbit"/> that the first station does not cover.</summary>
        private static float NewWeight(List<HvtPoint> groups, XZ orbit, XZ first)
        {
            float sum = 0f;
            for (int i = 0; i < groups.Count; i++)
            {
                if (XZ.Distance(groups[i].Pos, orbit) <= CoverRadius && XZ.Distance(groups[i].Pos, first) > CoverRadius)
                {
                    sum += groups[i].Weight;
                }
            }
            return sum;
        }

        /// <summary>Heaviest first, in the order given among equals.</summary>
        private static List<HvtPoint> Group(IReadOnlyList<HvtPoint> hvts)
        {
            var groups = new List<HvtPoint>();
            var taken = new bool[hvts.Count];
            while (true)
            {
                int top = -1;
                for (int i = 0; i < hvts.Count; i++)
                {
                    if (!taken[i] && hvts[i].Weight > 0f && (top < 0 || hvts[i].Weight > hvts[top].Weight))
                    {
                        top = i;
                    }
                }
                if (top < 0)
                {
                    return groups;
                }
                groups.Add(hvts[top]);
                for (int i = 0; i < hvts.Count; i++)
                {
                    taken[i] |= XZ.Distance(hvts[i].Pos, hvts[top].Pos) < GroupRadius;
                }
            }
        }

        private static int Nearest(List<HvtPoint> groups, XZ p, double within)
        {
            int found = -1;
            for (int i = 0; i < groups.Count; i++)
            {
                double d = XZ.Distance(groups[i].Pos, p);
                if (d < within)
                {
                    within = d;
                    found = i;
                }
            }
            return found;
        }

        /// <summary>An orbit right above the objects, pulled back only when an enemy airbase is near.</summary>
        private static AwacsStation Above(IReadOnlyList<StationBase> own, IReadOnlyList<StationBase> enemy, XZ pos)
        {
            double dist = EnemyDistance(pos, enemy, out XZ foe);
            XZ rear = Rearmost(own, own[0].Pos, foe);
            return new AwacsStation
            {
                Valid = true,
                Kind = AwacsStationKind.Hvt,
                Anchor = pos,
                Orbit = dist >= Standoff ? pos : OrbitOf(pos, foe, rear),
                Rear = rear,
            };
        }

        private static XZ Rearmost(IReadOnlyList<StationBase> own, XZ rear, XZ foe)
        {
            for (int k = 0; k < own.Count; k++)
            {
                if (XZ.Distance(own[k].Pos, foe) > XZ.Distance(rear, foe))
                {
                    rear = own[k].Pos;
                }
            }
            return rear;
        }

        /// <summary>
        /// The orbit behind <paramref name="ownBase"/>: at least <see cref="Standoff"/> from the enemy airbase, pulled back toward
        /// <paramref name="rear"/>; a little ahead of the airbase when the enemy is far.
        /// </summary>
        public static XZ OrbitOf(XZ ownBase, XZ enemy, XZ rear)
        {
            double dist = XZ.Distance(ownBase, enemy);
            if (dist > Standoff)
            {
                return Toward(ownBase, enemy, Math.Min(dist * 0.15, dist - Standoff) / dist);
            }
            double toRear = XZ.Distance(ownBase, rear);
            if (toRear > 1000.0)
            {
                return Toward(ownBase, rear, Math.Min(1.0, (Standoff - dist) / toRear));
            }
            return dist > 1.0 ? Toward(ownBase, enemy, -Math.Min(OneBaseBack, Standoff - dist) / dist) : ownBase;
        }

        private static AwacsStation At(IReadOnlyList<StationBase> own, IReadOnlyList<StationBase> enemy, int i)
        {
            EnemyDistance(own[i].Pos, enemy, out XZ foe);
            XZ rear = Rearmost(own, own[i].Pos, foe);
            return new AwacsStation { Valid = true, BaseId = own[i].Id, Orbit = OrbitOf(own[i].Pos, foe, rear), Rear = rear };
        }

        /// <summary>The front airbase whose orbit is farthest from <paramref name="from"/>, at least <paramref name="separation"/> away; -1 = none.</summary>
        private static int Farthest(IReadOnlyList<StationBase> own, IReadOnlyList<StationBase> enemy, XZ from, double separation)
        {
            int found = -1;
            double far = separation;
            for (int i = 0; i < own.Count; i++)
            {
                if (!IsFront(own, enemy, i))
                {
                    continue;
                }
                double d = XZ.Distance(At(own, enemy, i).Orbit, from);
                if (d >= far)
                {
                    far = d;
                    found = i;
                }
            }
            return found;
        }

        private static bool NearFront(IReadOnlyList<StationBase> own, IReadOnlyList<StationBase> enemy, int i, double front)
            => IsFront(own, enemy, i) || EnemyDistance(own[i].Pos, enemy, out _) <= KeepRatio * front;

        /// <summary>A front airbase is the nearest own one to some enemy airbase.</summary>
        private static bool IsFront(IReadOnlyList<StationBase> own, IReadOnlyList<StationBase> enemy, int i)
        {
            for (int e = 0; e < enemy.Count; e++)
            {
                double d = XZ.Distance(own[i].Pos, enemy[e].Pos);
                bool nearest = true;
                for (int k = 0; k < own.Count && nearest; k++)
                {
                    nearest = k == i || XZ.Distance(own[k].Pos, enemy[e].Pos) >= d;
                }
                if (nearest)
                {
                    return true;
                }
            }
            return false;
        }

        private static double EnemyDistance(XZ p, IReadOnlyList<StationBase> enemy, out XZ nearest)
        {
            nearest = enemy[0].Pos;
            double best = XZ.Distance(p, nearest);
            for (int i = 1; i < enemy.Count; i++)
            {
                double d = XZ.Distance(p, enemy[i].Pos);
                if (d < best)
                {
                    best = d;
                    nearest = enemy[i].Pos;
                }
            }
            return best;
        }

        private static int IndexOf(IReadOnlyList<StationBase> list, int id)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Id == id)
                {
                    return i;
                }
            }
            return -1;
        }

        private static XZ Toward(XZ from, XZ to, double t) => new XZ(from.X + (to.X - from.X) * t, from.Z + (to.Z - from.Z) * t);
    }

    /// <summary>
    /// Keeps the AWACS station manned: two request slots take turns. While the aircraft of one is about to leave (fuel, damage), the other
    /// slot asks for its relief, so the new one arrives before the old one is gone.
    /// </summary>
    public static class StationRelief
    {
        /// <summary>Above this fuel level the burn rate of the climb says nothing about the time left.</summary>
        public const float MaxFuel = 0.6f;

        /// <summary>The slot (0 / 1) that must have an aircraft.</summary>
        public static int NextSlot(int current, bool live0, bool leaving0, bool live1, bool leaving1)
        {
            bool live = current == 0 ? live0 : live1;
            bool leaving = current == 0 ? leaving0 : leaving1;
            bool otherLive = current == 0 ? live1 : live0;
            bool otherLeaving = current == 0 ? leaving1 : leaving0;
            if (live)
            {
                return leaving && !(otherLive && otherLeaving) ? 1 - current : current;
            }
            // The current slot waits for its aircraft; a good one in the other slot already does the job.
            return otherLive && !otherLeaving ? 1 - current : current;
        }

        /// <summary>The aircraft reaches bingo before a relief launched now would arrive.</summary>
        public static bool FuelRunsOut(float fuel, float bingo, float burnPerSecond, float reliefSeconds)
        {
            return reliefSeconds > 0f && fuel < MaxFuel && fuel - bingo < Math.Max(0f, burnPerSecond) * reliefSeconds;
        }
    }
}

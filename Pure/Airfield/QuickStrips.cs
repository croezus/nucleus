using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Airfield
{
    /// <summary>A runway as <see cref="QuickStrips"/> needs it: horizontal ends and what may be done with it.</summary>
    public readonly struct StripRunway
    {
        public readonly TaxiPoint Start;
        public readonly TaxiPoint End;
        public readonly float Width;
        public readonly bool Takeoff;
        public readonly bool Reversable;

        public StripRunway(TaxiPoint start, TaxiPoint end, float width, bool takeoff, bool reversable)
        {
            Start = start;
            End = end;
            Width = width;
            Takeoff = takeoff;
            Reversable = reversable;
        }
    }

    /// <summary>A straight to take off from and the way to it.</summary>
    public sealed class QuickStrip
    {
        /// <summary>Index of the runway it lies on, -1 = a taxiway.</summary>
        public int Runway;
        /// <summary>Against the runway's own direction.</summary>
        public bool Reverse;
        public TaxiPoint Start;
        public float DirX;
        public float DirZ;
        /// <summary>Straight metres from the start.</summary>
        public float Length;
        public float TaxiMeters;
        /// <summary>Time saved against the way to the runway the game chose, s, with <see cref="Wait"/>.</summary>
        public float Saving;
        /// <summary>Part of <see cref="Saving"/>: the wait behind those already on their way to that runway, s.</summary>
        public float Wait;
        /// <summary>Points to drive over, the last two on the straight.</summary>
        public List<TaxiPoint> Route;
    }

    /// <summary>
    /// Straights of an airbase that are long enough for a takeoff, and the one an aircraft reaches first (QT1, tracker #133): taxiways, and
    /// runways entered where a taxiway meets them. The network is resampled once per airbase; every search is one Dijkstra run.
    /// </summary>
    public sealed class QuickStrips
    {
        /// <summary>How far the taxiway may leave the straight line, m.</summary>
        public const float MaxLateral = 3f;
        /// <summary>Usual taxi speed with its corners and stops, m/s (measured).</summary>
        public const float TaxiSpeed = 11f;
        /// <summary>Lost on lining up out of a turn, m.</summary>
        public const float TurnMeters = 25f;
        /// <summary>From one takeoff to the next in a line (the median of a match with 100 of them, tracker #133).</summary>
        public const float QueueSeconds = 15f;
        /// <summary>Room of one aircraft in the line before the runway, m.</summary>
        private const float QueueMeters = 25f;
        private const float StepMeters = 20f;
        private const float JoinMeters = 10f;
        private const float OnePlace = 0.5f;
        private const float MaxFromNetwork = 150f;
        private const float RunwayReach = 15f;
        /// <summary>Cosine of the sharpest turn onto the straight, 100°.</summary>
        private const float MinEntryCos = -0.17f;
        /// <summary>Cosine of the sharpest corner on the way, 120°.</summary>
        private const float MinCornerCos = -0.5f;
        private const float LegMeters = 15f;
        private const float SamePlace = 40f;

        private struct Straight
        {
            public int Node;
            public int Runway;
            public bool Reverse;
            public TaxiPoint Start;
            public float DirX;
            public float DirZ;
            public float Length;
        }

        private readonly List<TaxiPoint> _points = new List<TaxiPoint>();
        private readonly List<List<(int to, float meters)>> _links = new List<List<(int, float)>>();
        private readonly List<Straight> _straights = new List<Straight>();
        private readonly HashSet<int> _walked = new HashSet<int>();
        private readonly List<int> _place = new List<int>();

        public QuickStrips(IReadOnlyList<IReadOnlyList<TaxiPoint>> roads, IReadOnlyList<StripRunway> runways)
        {
            var ends = new List<int>();
            for (int r = 0; r < roads.Count; r++)
            {
                AddRoad(roads[r], ends);
            }
            for (int e = 0; e < ends.Count; e++)
            {
                for (int j = 0; j < _points.Count; j++)
                {
                    float d = Distance(_points[ends[e]], _points[j]);
                    if (j != ends[e] && d < JoinMeters)
                    {
                        Link(ends[e], j, d);
                    }
                }
            }
            for (int i = 0; i < _points.Count; i++)
            {
                if (!OnRunway(_points[i], runways))
                {
                    for (int k = 0; k < _links[i].Count; k++)
                    {
                        AddTaxiway(i, _links[i][k].to);
                    }
                }
                for (int r = 0; r < runways.Count; r++)
                {
                    AddRunway(i, r, runways[r]);
                }
            }
        }

        public int Count => _straights.Count;

        /// <summary>The longest taxiway straight, m.</summary>
        public float LongestTaxiway
        {
            get
            {
                float best = 0f;
                for (int i = 0; i < _straights.Count; i++)
                {
                    best = _straights[i].Runway < 0 ? Math.Max(best, _straights[i].Length) : best;
                }
                return best;
            }
        }

        /// <summary>
        /// Straights of at least <paramref name="need"/> metres that save <paramref name="minSaving"/> seconds against the way to
        /// <paramref name="usual"/>, the nearest first, one per place and direction. <paramref name="longEnough"/>: there is one that can be
        /// reached, whatever it saves.
        /// </summary>
        /// <param name="ahead">Aircraft already on their way to <paramref name="usual"/>. The wait behind them counts as saved on a straight that
        /// begins before the end of their line.</param>
        public List<QuickStrip> Find(TaxiPoint self, float noseX, float noseZ, TaxiPoint usual, float need, bool runwaysToo, float minSaving,
            int max, out bool longEnough, int ahead = 0)
        {
            var found = new List<QuickStrip>();
            longEnough = false;
            int from = Entry(self, noseX, noseZ);
            if (from < 0 || !(need > 0f))
            {
                return found;
            }
            Reach(from, Distance(self, _points[from]), out float[] meters, out int[] previous);
            int goal = Nearest(usual, meters);
            float baseline = meters[goal] + Distance(_points[goal], usual);

            var order = new List<int>();
            for (int i = 0; i < _straights.Count; i++)
            {
                Straight s = _straights[i];
                if (s.Length >= need && (runwaysToo || s.Runway < 0) && meters[s.Node] < float.MaxValue)
                {
                    order.Add(i);
                }
            }
            order.Sort((a, b) => Way(a, meters).CompareTo(Way(b, meters)));
            for (int n = 0; n < order.Count && found.Count < max; n++)
            {
                Straight s = _straights[order[n]];
                float way = Way(order[n], meters);
                float wait = ahead > 0 && baseline - way >= (ahead + 1) * QueueMeters ? ahead * QueueSeconds : 0f;
                float saving = (baseline - way) / TaxiSpeed + wait;
                if (longEnough && saving < minSaving)
                {
                    break; // the rest is further
                }
                if (Known(found, in s))
                {
                    continue;
                }
                List<TaxiPoint> route = RouteTo(self, noseX, noseZ, in s, previous, out bool turns);
                if (route == null || s.Length < need + (turns ? TurnMeters : 0f))
                {
                    continue;
                }
                longEnough = true;
                if (saving >= minSaving)
                {
                    found.Add(new QuickStrip
                    {
                        Runway = s.Runway, Reverse = s.Reverse, Start = s.Start, DirX = s.DirX, DirZ = s.DirZ, Length = s.Length,
                        TaxiMeters = way, Saving = saving, Wait = wait, Route = route,
                    });
                }
            }
            return found;
        }

        private float Way(int straight, float[] meters)
        {
            Straight s = _straights[straight];
            return meters[s.Node] + Distance(_points[s.Node], s.Start);
        }

        private static bool Known(List<QuickStrip> found, in Straight s)
        {
            for (int i = 0; i < found.Count; i++)
            {
                if (Distance(found[i].Start, s.Start) < SamePlace && found[i].DirX * s.DirX + found[i].DirZ * s.DirZ > 0.95f)
                {
                    return true;
                }
            }
            return false;
        }

        // ---------------------------------------------------------------- network

        private void AddRoad(IReadOnlyList<TaxiPoint> road, List<int> ends)
        {
            if (road == null || road.Count < 2)
            {
                return;
            }
            int previous = AddPoint(road[0]);
            ends.Add(previous);
            for (int i = 1; i < road.Count; i++)
            {
                TaxiPoint a = road[i - 1];
                TaxiPoint b = road[i];
                float length = Distance(a, b);
                int parts = Math.Max(1, (int)Math.Ceiling(length / StepMeters));
                for (int k = 1; k <= parts; k++)
                {
                    float u = (float)k / parts;
                    int next = AddPoint(new TaxiPoint(a.X + (b.X - a.X) * u, a.Y + (b.Y - a.Y) * u, a.Z + (b.Z - a.Z) * u));
                    Link(previous, next, length / parts);
                    previous = next;
                }
            }
            ends.Add(previous);
        }

        private int AddPoint(TaxiPoint p)
        {
            _points.Add(p);
            _links.Add(new List<(int, float)>(2));
            return _points.Count - 1;
        }

        private void Link(int a, int b, float meters)
        {
            _links[a].Add((b, meters));
            _links[b].Add((a, meters));
        }

        /// <summary>
        /// Follows the network from <paramref name="i"/> over <paramref name="next"/> as long as one straight line through the first point
        /// passes all points within <see cref="MaxLateral"/>: every point narrows the bearings that are still possible.
        /// </summary>
        private void AddTaxiway(int i, int next)
        {
            _walked.Clear(); // several road ends in one place would lead round in a circle
            _walked.Add(i);
            TaxiPoint o = _points[i];
            double first = Math.Atan2(_points[next].X - o.X, _points[next].Z - o.Z);
            double low = -Math.PI / 4.0;
            double high = Math.PI / 4.0;
            float length = 0f;
            int to = next;
            while (to >= 0)
            {
                float d = Distance(o, _points[to]);
                double bearing = Turn(Math.Atan2(_points[to].X - o.X, _points[to].Z - o.Z) - first);
                double slack = d > MaxLateral ? Math.Asin(MaxLateral / d) : Math.PI / 4.0;
                if (d > 1f)
                {
                    low = Math.Max(low, bearing - slack);
                    high = Math.Min(high, bearing + slack);
                }
                length = Math.Max(length, d);
                to = Onward(to, o, first, low, high, length);
            }
            if (length < 2f * StepMeters)
            {
                return;
            }
            double heading = first + (low + high) * 0.5;
            _straights.Add(new Straight
            {
                Node = i, Runway = -1, Start = o, DirX = (float)Math.Sin(heading), DirZ = (float)Math.Cos(heading), Length = length,
            });
        }

        /// <summary>
        /// The next point of the straight after <paramref name="at"/>, -1 = it ends here. The road ends that meet in one place count as one point:
        /// going from one to the next of them would end in a road that leads elsewhere (tracker #133).
        /// </summary>
        private int Onward(int at, TaxiPoint o, double first, double low, double high, float length)
        {
            int next = -1;
            double best = double.MaxValue;
            _place.Clear();
            _place.Add(at);
            _walked.Add(at);
            for (int n = 0; n < _place.Count; n++)
            {
                List<(int to, float meters)> links = _links[_place[n]];
                for (int k = 0; k < links.Count; k++)
                {
                    int c = links[k].to;
                    if (_walked.Contains(c))
                    {
                        continue;
                    }
                    if (links[k].meters < OnePlace)
                    {
                        _walked.Add(c);
                        _place.Add(c);
                        continue;
                    }
                    float d = Distance(o, _points[c]);
                    if (d < length - 0.01f)
                    {
                        continue;
                    }
                    double b = Turn(Math.Atan2(_points[c].X - o.X, _points[c].Z - o.Z) - first);
                    double slack = d > MaxLateral ? Math.Asin(MaxLateral / d) : Math.PI / 4.0;
                    double off = Math.Abs(b - (low + high) * 0.5);
                    if (Math.Max(low, b - slack) <= Math.Min(high, b + slack) && off < best)
                    {
                        best = off;
                        next = c;
                    }
                }
            }
            return next;
        }

        private void AddRunway(int i, int index, in StripRunway r)
        {
            if (!r.Takeoff || !Along(_points[i], in r, out float along, out float side, out float length)
                || Math.Abs(side) > r.Width * 0.5f + RunwayReach || along < -2f * RunwayReach || along > length + 2f * RunwayReach)
            {
                return;
            }
            float a = Math.Max(0f, Math.Min(length, along));
            float ux = (r.End.X - r.Start.X) / length;
            float uz = (r.End.Z - r.Start.Z) / length;
            var start = new TaxiPoint(r.Start.X + ux * a, r.Start.Y + (r.End.Y - r.Start.Y) * a / length, r.Start.Z + uz * a);
            _straights.Add(new Straight { Node = i, Runway = index, Start = start, DirX = ux, DirZ = uz, Length = length - a });
            if (r.Reversable)
            {
                _straights.Add(new Straight { Node = i, Runway = index, Reverse = true, Start = start, DirX = -ux, DirZ = -uz, Length = a });
            }
        }

        private static bool OnRunway(TaxiPoint p, IReadOnlyList<StripRunway> runways)
        {
            for (int r = 0; r < runways.Count; r++)
            {
                StripRunway w = runways[r];
                if (Along(p, in w, out float along, out float side, out float length) && along >= 0f && along <= length
                    && Math.Abs(side) < w.Width * 0.5f)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool Along(TaxiPoint p, in StripRunway r, out float along, out float side, out float length)
        {
            length = Distance(r.Start, r.End);
            along = side = 0f;
            if (length < 1f)
            {
                return false;
            }
            Project(p.X, p.Z, r.Start.X, r.Start.Z, (r.End.X - r.Start.X) / length, (r.End.Z - r.Start.Z) / length, out along, out side);
            return true;
        }

        // ---------------------------------------------------------------- the way

        /// <summary>Where the aircraft joins the network: the nearest point, one behind it only when it is much nearer.</summary>
        private int Entry(TaxiPoint self, float noseX, float noseZ)
        {
            int best = -1;
            float cost = float.MaxValue;
            for (int i = 0; i < _points.Count; i++)
            {
                float d = Distance(self, _points[i]);
                if (d > MaxFromNetwork)
                {
                    continue;
                }
                bool behind = d > LegMeters && (_points[i].X - self.X) * noseX + (_points[i].Z - self.Z) * noseZ < 0f;
                float c = behind ? 3f * d : d;
                if (c < cost)
                {
                    cost = c;
                    best = i;
                }
            }
            return best;
        }

        private int Nearest(TaxiPoint p, float[] meters)
        {
            int best = 0;
            float distance = float.MaxValue;
            for (int i = 0; i < _points.Count; i++)
            {
                float d = Distance(p, _points[i]);
                if (d < distance && meters[i] < float.MaxValue)
                {
                    distance = d;
                    best = i;
                }
            }
            return best;
        }

        private void Reach(int from, float start, out float[] meters, out int[] previous)
        {
            meters = new float[_points.Count];
            previous = new int[_points.Count];
            for (int i = 0; i < meters.Length; i++)
            {
                meters[i] = float.MaxValue;
                previous[i] = -1;
            }
            meters[from] = start;
            var open = new SortedSet<(float meters, int node)> { (start, from) };
            while (open.Count > 0)
            {
                (float m, int node) = open.Min;
                open.Remove((m, node));
                List<(int to, float meters)> links = _links[node];
                for (int k = 0; k < links.Count; k++)
                {
                    float d = m + links[k].meters;
                    int to = links[k].to;
                    if (d < meters[to])
                    {
                        open.Remove((meters[to], to));
                        meters[to] = d;
                        previous[to] = node;
                        open.Add((d, to));
                    }
                }
            }
        }

        /// <summary>The points to the straight and two on it; null when a corner on the way is too sharp.</summary>
        private List<TaxiPoint> RouteTo(TaxiPoint self, float noseX, float noseZ, in Straight s, int[] previous, out bool turns)
        {
            var route = new List<TaxiPoint>();
            for (int n = s.Node; n >= 0; n = previous[n])
            {
                route.Add(_points[n]);
            }
            route.Reverse();
            if (Distance(route[route.Count - 1], s.Start) > 1f)
            {
                route.Add(s.Start);
            }
            // The corners between legs of 15 m and more; the nose is the first leg.
            float dx = noseX;
            float dz = noseZ;
            Normalize(ref dx, ref dz);
            TaxiPoint at = self;
            turns = false;
            for (int i = 0; i < route.Count; i++)
            {
                float d = Distance(at, route[i]);
                if (d < LegMeters)
                {
                    continue;
                }
                float ex = (route[i].X - at.X) / d;
                float ez = (route[i].Z - at.Z) / d;
                if (ex * dx + ez * dz < MinCornerCos)
                {
                    return null;
                }
                dx = ex;
                dz = ez;
                at = route[i];
            }
            float entry = dx * s.DirX + dz * s.DirZ;
            if (entry < MinEntryCos)
            {
                return null;
            }
            turns = entry < 0.94f;
            route.Add(new TaxiPoint(s.Start.X + s.DirX * 40f, s.Start.Y, s.Start.Z + s.DirZ * 40f));
            route.Add(new TaxiPoint(s.Start.X + s.DirX * 80f, s.Start.Y, s.Start.Z + s.DirZ * 80f));
            return route;
        }

        // ---------------------------------------------------------------- traffic

        private const float FastSpeed = 15f;
        private const float ClimbOut = 300f;

        /// <summary>
        /// Something <paramref name="along"/> metres ahead of the aircraft that takes off (or of the start) and <paramref name="side"/> beside, moving with <paramref name="vAlong"/> /
        /// <paramref name="vSide"/>, is in the way. What waits or taxis behind is not.
        /// </summary>
        /// <param name="clear">Half of the room both need side by side, m.</param>
        public static bool Blocks(float along, float side, float vAlong, float vSide, float clear, float length)
        {
            float far = length + ClimbOut;
            if (along > 0f && along < far && Math.Abs(side) < clear)
            {
                return true;
            }
            // A roll or a landing from behind, or one from the other end.
            if (Math.Abs(side) < clear + 15f && ((along <= 0f && along > -2000f && vAlong > FastSpeed)
                || (along > 0f && along < length + 2500f && vAlong < -FastSpeed)))
            {
                return true;
            }
            if (along <= 0f)
            {
                return false; // the next one behind
            }
            for (float t = 4f; t <= 12f; t += 4f)
            {
                float a = along + vAlong * t;
                float s = side + vSide * t;
                if (a > 0f && a < far && (Math.Abs(s) < clear || s * side < 0f))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>A taxiing aircraft that is about to drive onto the straight ahead of the one that takes off there.</summary>
        public static bool MustHold(float along, float side, float vSide, float noseSide, float rollerAlong, float clear, float length)
        {
            float off = Math.Abs(side);
            return along > rollerAlong && along < length + ClimbOut && off >= clear && off < clear + 25f + 2f * Math.Abs(vSide)
                && noseSide * side < 0f;
        }

        /// <summary>Metres along a direction and to its right.</summary>
        public static void Project(float x, float z, float startX, float startZ, float dirX, float dirZ, out float along, out float side)
        {
            float dx = x - startX;
            float dz = z - startZ;
            along = dx * dirX + dz * dirZ;
            side = dx * dirZ - dz * dirX;
        }

        /// <summary>Shortest horizontal distance of two straights, given by start, unit direction and length.</summary>
        public static float Gap(TaxiPoint a, float ax, float az, float aLength, TaxiPoint b, float bx, float bz, float bLength)
        {
            float cross = ax * bz - az * bx;
            float ox = b.X - a.X;
            float oz = b.Z - a.Z;
            if (Math.Abs(cross) > 1e-4f)
            {
                float s = (ox * bz - oz * bx) / cross;
                float t = (ox * az - oz * ax) / cross;
                if (s >= 0f && s <= aLength && t >= 0f && t <= bLength)
                {
                    return 0f;
                }
            }
            float end1 = Math.Min(ToSegment(a.X, a.Z, b, bx, bz, bLength), ToSegment(a.X + ax * aLength, a.Z + az * aLength, b, bx, bz, bLength));
            float end2 = Math.Min(ToSegment(b.X, b.Z, a, ax, az, aLength), ToSegment(b.X + bx * bLength, b.Z + bz * bLength, a, ax, az, aLength));
            return Math.Min(end1, end2);
        }

        /// <summary>Horizontal distance of a point to a straight, given by start, unit direction and length.</summary>
        public static float ToSegment(float x, float z, TaxiPoint s, float dx, float dz, float length)
        {
            Project(x, z, s.X, s.Z, dx, dz, out float along, out float side);
            float beyond = along < 0f ? -along : Math.Max(0f, along - length);
            return (float)Math.Sqrt(beyond * beyond + side * side);
        }

        private static double Turn(double a)
        {
            while (a > Math.PI)
            {
                a -= 2.0 * Math.PI;
            }
            while (a < -Math.PI)
            {
                a += 2.0 * Math.PI;
            }
            return a;
        }

        private static void Normalize(ref float x, ref float z)
        {
            float l = (float)Math.Sqrt(x * x + z * z);
            if (l > 1e-4f)
            {
                x /= l;
                z /= l;
            }
        }

        private static float Distance(TaxiPoint a, TaxiPoint b)
        {
            float dx = a.X - b.X;
            float dz = a.Z - b.Z;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }
    }
}

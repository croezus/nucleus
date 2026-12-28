using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Logistics
{
    /// <summary>
    /// Undirected road graph with shortest distances from one node to all others. A node in another part of the network is
    /// <see cref="float.PositiveInfinity"/> away: the game finds no route there and the vehicle never starts.
    /// </summary>
    public sealed class RoadGraph
    {
        private readonly List<KeyValuePair<int, float>>[] _edges;
        private readonly SortedSet<(float dist, int node)> _open = new SortedSet<(float dist, int node)>();

        public RoadGraph(int nodes)
        {
            _edges = new List<KeyValuePair<int, float>>[Math.Max(0, nodes)];
        }

        public int Count => _edges.Length;

        public void AddRoad(int a, int b, float length)
        {
            if (a < 0 || b < 0 || a >= Count || b >= Count || a == b)
            {
                return;
            }
            (_edges[a] ??= new List<KeyValuePair<int, float>>(4)).Add(new KeyValuePair<int, float>(b, Math.Max(0f, length)));
            (_edges[b] ??= new List<KeyValuePair<int, float>>(4)).Add(new KeyValuePair<int, float>(a, Math.Max(0f, length)));
        }

        /// <summary>
        /// Fills <paramref name="dist"/> (at least <see cref="Count"/> long) with road metres from <paramref name="source"/>, and
        /// <paramref name="lastHop"/> with the node a vehicle passes right before it reaches the source; -1 = none.
        /// </summary>
        public void DistancesFrom(int source, float[] dist, int[] lastHop = null)
        {
            for (int i = 0; i < Count; i++)
            {
                dist[i] = float.PositiveInfinity;
                if (lastHop != null)
                {
                    lastHop[i] = -1;
                }
            }
            if (source < 0 || source >= Count)
            {
                return;
            }
            _open.Clear();
            dist[source] = 0f;
            _open.Add((0f, source));
            while (_open.Count > 0)
            {
                (float d, int node) = _open.Min;
                _open.Remove((d, node));
                List<KeyValuePair<int, float>> edges = _edges[node];
                for (int i = 0; edges != null && i < edges.Count; i++)
                {
                    int next = edges[i].Key;
                    float nd = d + edges[i].Value;
                    if (nd < dist[next])
                    {
                        _open.Remove((dist[next], next));
                        dist[next] = nd;
                        if (lastHop != null)
                        {
                            lastHop[next] = node == source ? next : lastHop[node];
                        }
                        _open.Add((nd, next));
                    }
                }
            }
        }
    }

    /// <summary>
    /// Where a vehicle joins or leaves the road network: the node vanilla plans with (<see cref="Near"/>) and the other end of the road it uses.
    /// The metres include the way across country between the spot and the road.
    /// </summary>
    public struct RoadSpot
    {
        /// <summary>Index of the road; -1 = the node itself.</summary>
        public int Road;
        public int Near;
        public int Far;
        public float ToNear;
        public float ToFar;
        /// <summary>Metres of the road between its ends.</summary>
        public float RoadLength;
        /// <summary>From the start of the road to the point nearest to the spot.</summary>
        public float Along;
        public float OffRoad;
    }

    /// <summary>Length of a whole drive (tracker #98): to the road, along it and from the road to the target, not only from node to node.</summary>
    public static class RoadTrip
    {
        private const float SameMeters = 1f;

        /// <param name="dist">Road metres to <c>end.Near</c>, from <see cref="RoadGraph.DistancesFrom"/>.</param>
        /// <param name="lastHop">The node passed right before <c>end.Near</c>, from the same call.</param>
        public static float Meters(in RoadSpot start, in RoadSpot end, float straight, float[] dist, int[] lastHop)
        {
            if (start.Road >= 0 && start.Road == end.Road)
            {
                return Math.Max(straight, start.OffRoad + Math.Abs(start.Along - end.Along) + end.OffRoad);
            }
            float total = dist[start.Near];
            if (float.IsPositiveInfinity(total))
            {
                return total;
            }
            int from = start.Near;
            float access = start.ToNear;
            // The route leads along the road the vehicle is on: it does not go to the nearer end first.
            if (start.Road >= 0 && start.Near != end.Near && Math.Abs(dist[start.Far] + start.RoadLength - total) < SameMeters)
            {
                from = start.Far;
                access = start.ToFar;
                total = dist[from];
            }
            float exit = end.ToNear;
            // It arrives along the road of the target: it leaves the road there, before the last node.
            if (end.Road >= 0 && lastHop[from] == end.Far && Math.Abs(dist[end.Far] - end.RoadLength) < SameMeters)
            {
                total -= dist[end.Far];
                exit = end.ToFar;
            }
            return Math.Max(straight, access + total + exit);
        }
    }
}

using System.Collections.Generic;
using HarmonyLib;
using Nucleus.Pure.Logistics;
using RoadPathfinding;

namespace Nucleus.AI.Logistics
{
    /// <summary>
    /// Can a ground vehicle drive to a point, and how far is it by road? Follows vanilla <c>RoadPathfinder.TryPathfind</c>: the same
    /// start and end nodes, straight across country when the target is nearer than its road. Where vanilla finds no connection
    /// it gives the vehicle no waypoints at all, so an order there does nothing. One search from the target serves all starts. The way
    /// to the road and from it counts too (tracker #98): vehicles 441 m away were sent over a junction 2 km off.
    /// </summary>
    internal static class RoadReach
    {
        private static RoadNetwork _network;
        private static int _roads;
        private static RoadGraph _graph;
        private static float[] _dist = new float[0];
        private static int[] _lastHop = new int[0];
        private static RoadSpot _end;
        private static readonly List<Node> NodeScratch = new List<Node>(1);
        private static GlobalPosition _target;
        private static float _direct;
        private static bool _ready;
        private static readonly AccessTools.FieldRef<PathfindingAgent, List<Node>> NodesRef =
            LogisticsDirector.SafeField<PathfindingAgent, List<Node>>("nodes");
        private static readonly AccessTools.FieldRef<PathfindingAgent, List<GlobalPosition>> WaypointsRef =
            LogisticsDirector.SafeField<PathfindingAgent, List<GlobalPosition>>("waypoints");
        private static readonly AccessTools.FieldRef<PathfindingAgent, RoadPoint> EndRef =
            LogisticsDirector.SafeField<PathfindingAgent, RoadPoint>("endingRoadPoint");

        public static void Reset()
        {
            _network = null;
            _graph = null;
            _roads = 0;
            _ready = false;
        }

        /// <summary>Sets the point the next <see cref="MetersFrom"/> calls ask about.</summary>
        public static void SetTarget(GlobalPosition target)
        {
            _ready = false;
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            RoadNetwork network = level != null ? level.roadNetwork : null;
            if (network == null || network.roads.Count == 0 || network.nodes.Count == 0)
            {
                return;
            }
            if (_graph == null || !ReferenceEquals(network, _network) || _roads != network.roads.Count || _graph.Count != network.nodes.Count)
            {
                Build(network);
            }
            if (!TryGetNode(target, out Node node, out Road road))
            {
                return;
            }
            _target = target;
            _direct = FastMath.Distance(node.position, target);
            if (road != null)
            {
                _direct = float.MaxValue;
                for (int i = 0; i < road.points.Count; i++)
                {
                    _direct = System.Math.Min(_direct, FastMath.Distance(road.points[i], target));
                }
            }
            _end = Spot(target, node, RoadPathfinder.GetNearestRoadPoint(target, node));
            _graph.DistancesFrom(node.id, _dist, _lastHop);
            _ready = true;
        }

        /// <summary>Metres to drive from <paramref name="start"/> to the target; infinite when vanilla would find no route.</summary>
        public static float MetersFrom(GlobalPosition start)
        {
            if (!_ready)
            {
                return float.PositiveInfinity;
            }
            float straight = FastMath.Distance(start, _target);
            if (straight < _direct)
            {
                return straight;
            }
            if (!TryGetNode(start, out Node node, out _))
            {
                return float.PositiveInfinity;
            }
            if (float.IsPositiveInfinity(_dist[node.id]) || node.connectionsLookup.Count == 0)
            {
                return float.PositiveInfinity;
            }
            NodeScratch.Clear();
            NodeScratch.Add(node);
            RoadSpot from = Spot(start, node, RoadPathfinder.GetStartingRoadPoint(start, NodeScratch));
            NodeScratch.Clear();
            return RoadTrip.Meters(in from, in _end, straight, _dist, _lastHop);
        }

        /// <summary>
        /// Metres of the route vanilla would give <paramref name="vehicle"/>, without giving it an order. Exact, but a search of its own: for a
        /// vehicle that was already picked. 0 when there is no route.
        /// </summary>
        public static float PlannedMeters(Unit vehicle, GlobalPosition target)
        {
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (vehicle == null || level == null || level.roadNetwork == null)
            {
                return 0f;
            }
            var probe = new PathfindingAgent(vehicle);
            probe.Pathfind(level.roadNetwork, target, null);
            return RouteMeters(probe, vehicle.GlobalPosition(), target);
        }

        private static RoadSpot Spot(GlobalPosition pos, Node near, RoadPoint at)
        {
            var spot = new RoadSpot { Road = -1, Near = near.id, Far = near.id, ToNear = FastMath.Distance(pos, near.position) };
            spot.ToFar = spot.ToNear;
            Road road = at.road;
            if (road == null || at.index < 0 || at.index >= road.points.Count || road.startNode == null || road.endNode == null)
            {
                return spot;
            }
            float along = 0f;
            float length = 0f;
            for (int i = 1; i < road.points.Count; i++)
            {
                length += FastMath.Distance(road.points[i - 1], road.points[i]);
                along = i == at.index ? length : along;
            }
            bool nearIsStart = road.startNode == near;
            spot.Road = _network.roads.IndexOf(road);
            spot.Far = nearIsStart ? road.endNode.id : road.startNode.id;
            spot.OffRoad = FastMath.Distance(pos, road.points[at.index]);
            spot.Along = along;
            spot.RoadLength = road.length;
            spot.ToNear = spot.OffRoad + (nearIsStart ? along : length - along);
            spot.ToFar = spot.OffRoad + (nearIsStart ? length - along : along);
            return spot;
        }

        /// <summary>
        /// Metres of the route vanilla has just planned for a vehicle: its waypoints, the road nodes after them, the target. It sees a vehicle
        /// that goes kilometres to a junction and back for a spot on the next road. 0 when there is no route.
        /// </summary>
        public static float RouteMeters(PathfindingAgent agent, GlobalPosition start, GlobalPosition target)
        {
            List<GlobalPosition> waypoints = agent != null && WaypointsRef != null ? WaypointsRef(agent) : null;
            if (waypoints == null || waypoints.Count == 0)
            {
                return 0f;
            }
            float sum = 0f;
            GlobalPosition at = start;
            for (int i = 0; i < waypoints.Count; i++)
            {
                sum += FastMath.Distance(at, waypoints[i]);
                at = waypoints[i];
            }
            List<Node> nodes = NodesRef != null ? NodesRef(agent) : null;
            int count = nodes != null ? nodes.Count : 0;
            if (count >= 2 && EndRef != null)
            {
                // On the road of the target the vehicle leaves before the last node (vanilla GetWaypointsFromEndNode).
                Road last = EndRef(agent).road;
                if (last != null && (last.startNode == nodes[count - 2] || last.endNode == nodes[count - 2]))
                {
                    count--;
                }
            }
            for (int i = 0; i < count; i++)
            {
                sum += FastMath.Distance(at, nodes[i].position);
                at = nodes[i].position;
            }
            return sum + FastMath.Distance(at, target);
        }

        private static void Build(RoadNetwork network)
        {
            _network = network;
            _roads = network.roads.Count;
            _graph = new RoadGraph(network.nodes.Count);
            _dist = new float[network.nodes.Count];
            _lastHop = new int[network.nodes.Count];
            for (int i = 0; i < network.roads.Count; i++)
            {
                Road r = network.roads[i];
                if (r != null && r.startNode != null && r.endNode != null)
                {
                    _graph.AddRoad(r.startNode.id, r.endNode.id, r.length);
                }
            }
        }

        private static bool TryGetNode(GlobalPosition pos, out Node node, out Road road)
        {
            if (_network.TryGetRoadOn(pos, out road))
            {
                node = FastMath.SquareDistance(pos, road.startNode.position) < FastMath.SquareDistance(pos, road.endNode.position)
                    ? road.startNode : road.endNode;
            }
            else
            {
                RoadPathfinder.TryFindNearestNode(_network, pos, out node);
            }
            return node != null && node.id >= 0 && node.id < _dist.Length;
        }
    }
}

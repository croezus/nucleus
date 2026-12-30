using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.AI.Brain;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Airfield;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Airfield
{
    /// <summary>
    /// QT1 (tracker #133): bot planes take off from the nearest straight that is long enough, a taxiway or the rest of a runway entered in the
    /// middle, without the runway queue. Vanilla's taxi and takeoff states get a runway of their own on that straight, which the airbase does
    /// not know; whether it is free is looked up in the world, not in a queue. When that fails the bot taxis to the runway as usual.
    /// </summary>
    internal static class QuickTakeoff
    {
        private const float ScanStep = 25f;
        private const float ScanHeight = 3f;
        private const float MaxGrade = 0.05f;
        private const float ClimbGrade = 0.06f;
        private const float ClimbMeters = 1200f;
        private const float LowTraffic = 60f;
        private const float RunwayGap = 45f;
        private const float StripGap = 60f;
        private const float MaxWait = 10f;
        private const float RollStart = 12f;
        /// <summary>Slower than this it can still stop for something on the straight.</summary>
        private const float LastStop = 18f;
        private const float ClearedSeconds = 40f;
        private const float AirborneMeters = 3f;
        private const int Candidates = 6;

        private sealed class Plan
        {
            public Aircraft Aircraft;
            public Airbase Airbase;
            public Airbase.Runway Runway;
            public QuickStrip Strip;
            public PullLaw Pull;
            public float Need;
            /// <summary>The airbase's own runways that this takeoff uses or crosses.</summary>
            public readonly List<Airbase.Runway> Shares = new List<Airbase.Runway>(2);
            public bool Cleared;
            public float ClearedAt;
            public bool Rolling;
            public float RollingAt;
            public float NextLook;
            public float BusySince = -1f;
            public bool Free;
            public bool GiveUp;
            public GlobalPosition RunFrom;
            public float RunFromAt = -1f;
            public bool Airborne;
        }

        private sealed class Field
        {
            public int Roads;
            public QuickStrips Strips;
            public List<StripRunway> Runways;
        }

        private static readonly AccessTools.FieldRef<PathfindingAgent, List<GlobalPosition>> WaypointsRef = AgentField<List<GlobalPosition>>("waypoints");
        private static readonly AccessTools.FieldRef<PathfindingAgent, List<RoadPathfinding.Node>> NodesRef = AgentField<List<RoadPathfinding.Node>>("nodes");
        private static readonly AccessTools.FieldRef<PathfindingAgent, GlobalPosition> TargetRef = AgentField<GlobalPosition>("targetPos");
        private static readonly AccessTools.FieldRef<PathfindingAgent, Transform> MovingTargetRef = AgentField<Transform>("movingTarget");

        private static readonly Dictionary<uint, Plan> Plans = new Dictionary<uint, Plan>(16);
        /// <summary>Bots that have tried: one attempt per launch.</summary>
        private static readonly HashSet<uint> Tried = new HashSet<uint>();
        private static readonly Dictionary<Airbase, Field> Fields = new Dictionary<Airbase, Field>(32);
        private static readonly List<Unit> NearUnits = new List<Unit>(64);
        private static readonly List<uint> Gone = new List<uint>(8);
        private static string _blocker = "";

        /// <summary>Added to the aim point of the autopilot while the takeoff state runs: the nose comes further up on the ground.</summary>
        internal static Vector3 ActivePull;
        private static AircraftParameters _pulled;
        private static float _vanillaSpeed;

        private static AccessTools.FieldRef<PathfindingAgent, T> AgentField<T>(string name)
        {
            try
            {
                return AccessTools.FieldRefAccess<PathfindingAgent, T>(name);
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Core, "QuickTakeoff: PathfindingAgent." + name + " not found (" + e.GetType().Name + "); no quick takeoffs.");
                return null;
            }
        }

        public static void Reset()
        {
            EndTick();
            Plans.Clear();
            Tried.Clear();
            Fields.Clear();
            NearUnits.Clear();
        }

        // ---------------------------------------------------------------- choice

        /// <summary>Called when the taxi state has found its airbase and runway: replaces both by a straight that is reached sooner.</summary>
        public static void Choose(Pilot pilot, Aircraft aircraft, Airbase airbase, PathfindingAgent agent, ref Transform destination,
            ref Airbase.Runway.RunwayUsage? usage, ref Airbase.Runway runway)
        {
            if (!AirfieldConfig.QuickTakeoffOn || aircraft == null || aircraft.disabled || airbase == null || agent == null || !usage.HasValue
                || pilot == null || pilot.flightInfo.HasTakenOff || destination == null || airbase.AttachedAirbase || usage.Value.Runway.SkiJump
                || WaypointsRef == null || NodesRef == null || TargetRef == null || MovingTargetRef == null)
            {
                return;
            }
            BotState bot = BotRegistry.Get(aircraft);
            uint id = aircraft.persistentID.Id;
            if (bot == null || Plans.ContainsKey(id) || !Tried.Add(id))
            {
                return;
            }
            Sweep();
            AircraftParameters ap = aircraft.GetAircraftParameters();
            Field field = FieldOf(airbase);
            if (ap == null || field == null)
            {
                return;
            }
            float tw = EngineBook.Get(aircraft).Known ? EngineBook.ThrustToWeight(aircraft) : float.NaN;
            PullLaw pull = TakeoffRun.Pull(ap.takeoffSpeed, ap.verticalLanding, tw, aircraft.maxRadius);
            float most = aircraft.definition.aircraftInfo != null ? aircraft.definition.aircraftInfo.maxWeight : 0f;
            float share = most > 1f ? Mathf.Clamp(aircraft.GetMass() / most, 0.3f, 1.3f) : 1f;
            float need = TakeoffRun.Needed(aircraft.definition.unitName, share, aircraft.airDensity, ap.takeoffSpeed, tw, pull.RunShare)
                * TakeoffRun.Flown(aircraft.definition.unitName);
            if (float.IsNaN(need))
            {
                Trace(bot, "refused", "unknown_run", null, need);
                return;
            }
            Vector3 nose = aircraft.transform.forward;
            int ahead = RunwayControl.OnTheWay(aircraft, airbase, destination.position);
            List<QuickStrip> found = field.Strips.Find(Point(aircraft.GlobalPosition()), nose.x, nose.z, Point(destination.GlobalPosition()), need,
                AirfieldConfig.QuickTakeoffFromRunway.Value, AirfieldConfig.QuickTakeoffMinSaving.Value, Candidates, out bool longEnough, ahead);
            string why = longEnough ? "no_saving" : "too_short";
            for (int i = 0; i < found.Count; i++)
            {
                string obstacle = Obstacle(found[i], need, aircraft.maxRadius);
                if (obstacle != null)
                {
                    why = obstacle;
                    continue;
                }
                Plan plan = new Plan { Aircraft = aircraft, Airbase = airbase, Strip = found[i], Pull = pull, Need = need };
                plan.Runway = MakeRunway(airbase, found[i], need);
                Share(plan, field, airbase);
                Plans[id] = plan;
                usage = new Airbase.Runway.RunwayUsage(plan.Runway, reverse: false);
                runway = plan.Runway;
                destination = plan.Runway.Start;
                Send(agent, found[i]);
                Trace(bot, "planned", "", plan, need);
                return;
            }
            Trace(bot, "refused", why, null, need);
        }

        private static Field FieldOf(Airbase airbase)
        {
            RoadPathfinding.RoadNetwork network = airbase.GetTaxiNetwork();
            if (network == null || !network.Exists() || airbase.runways == null)
            {
                return null;
            }
            if (Fields.TryGetValue(airbase, out Field field) && field.Roads == network.roads.Count && field.Runways.Count == airbase.runways.Length)
            {
                return field;
            }
            var roads = new List<IReadOnlyList<TaxiPoint>>(network.roads.Count);
            foreach (RoadPathfinding.Road road in network.roads)
            {
                var points = new List<TaxiPoint>(road.points.Count);
                foreach (GlobalPosition p in road.points)
                {
                    points.Add(Point(p));
                }
                roads.Add(points);
            }
            var runways = new List<StripRunway>(airbase.runways.Length);
            foreach (Airbase.Runway r in airbase.runways)
            {
                bool usable = r != null && r.Start != null && r.End != null;
                runways.Add(usable
                    ? new StripRunway(Point(r.Start.GlobalPosition()), Point(r.End.GlobalPosition()), Mathf.Max(20f, r.GetWidth()),
                        r.Takeoff && !r.SkiJump, r.Reversable)
                    : default);
            }
            field = new Field { Roads = network.roads.Count, Runways = runways, Strips = new QuickStrips(roads, runways) };
            Fields[airbase] = field;
            return field;
        }

        /// <summary>Drives the way that was searched, not the one vanilla would find to the same place.</summary>
        private static void Send(PathfindingAgent agent, QuickStrip strip)
        {
            List<GlobalPosition> waypoints = WaypointsRef(agent);
            NodesRef(agent).Clear();
            waypoints.Clear();
            for (int i = 0; i < strip.Route.Count; i++)
            {
                waypoints.Add(new GlobalPosition(strip.Route[i].X, strip.Route[i].Y, strip.Route[i].Z));
            }
            MovingTargetRef(agent) = null;
            // Vanilla ignores a new target within 10 m of the last one: a later way to the usual runway must count as new.
            TargetRef(agent) = new GlobalPosition(strip.Start.X, strip.Start.Y, strip.Start.Z);
        }

        private static Airbase.Runway MakeRunway(Airbase airbase, QuickStrip s, float need)
        {
            float length = Mathf.Min(s.Length, need * 1.1f);
            var runway = new Airbase.Runway
            {
                Start = MakePoint(airbase, At(s, 0f, 0f)),
                End = MakePoint(airbase, At(s, length, 0f)),
                Takeoff = true,
                AllowSimultaneousTakeoff = true,
            };
            runway.entryPoints = new[] { runway.Start };
            runway.exitPoints = new[] { runway.Start, runway.End };
            runway.Setup(airbase, 0);
            RunwayControl.SetWidth(runway, 20f);
            return runway;
        }

        private static Transform MakePoint(Airbase airbase, GlobalPosition p)
        {
            Transform t = new GameObject("nucleus_quick_takeoff").transform;
            t.parent = airbase.transform;
            t.position = p.ToLocalPosition();
            return t;
        }

        /// <summary>Which real runways the roll and the climb-out touch.</summary>
        private static void Share(Plan plan, Field field, Airbase airbase)
        {
            QuickStrip s = plan.Strip;
            for (int i = 0; i < field.Runways.Count && i < airbase.runways.Length; i++)
            {
                StripRunway r = field.Runways[i];
                float dx = r.End.X - r.Start.X;
                float dz = r.End.Z - r.Start.Z;
                float length = Mathf.Sqrt(dx * dx + dz * dz);
                if (length > 1f && airbase.runways[i] != null
                    && QuickStrips.Gap(s.Start, s.DirX, s.DirZ, plan.Need + 300f, r.Start, dx / length, dz / length, length) < RunwayGap)
                {
                    plan.Shares.Add(airbase.runways[i]);
                }
            }
        }

        // ---------------------------------------------------------------- the ground

        /// <summary>What stands in the way of the roll or the climb-out; null = nothing. Units are not looked at here.</summary>
        private static string Obstacle(QuickStrip s, float need, float radius)
        {
            float half = Mathf.Max(6f, radius);
            float last = Mathf.Min(s.Length, need) + 25f;
            float height = 0f;
            for (float a = 0f; a <= last; a += ScanStep)
            {
                float h = Ground(At(s, a, 0f), s.Start.Y, out _);
                if (float.IsNaN(h))
                {
                    return "no_ground";
                }
                if (a > 0f)
                {
                    if (Mathf.Abs(h - height) > MaxGrade * ScanStep + 0.3f)
                    {
                        return "uneven";
                    }
                    if (Hits(s, a - ScanStep, height + ScanHeight, a, h + ScanHeight, half))
                    {
                        return "obstacle";
                    }
                }
                height = h;
            }
            return Hits(s, last, height + ScanHeight, last + ClimbMeters, height + ScanHeight + ClimbGrade * ClimbMeters, half) ? "climb_out" : null;
        }

        private static bool Hits(QuickStrip s, float a, float ya, float b, float yb, float half)
        {
            for (int k = -1; k <= 1; k++)
            {
                GlobalPosition p = At(s, a, k * half);
                GlobalPosition q = At(s, b, k * half);
                p.y = ya;
                q.y = yb;
                if (Physics.Linecast(p.ToLocalPosition(), q.ToLocalPosition(), PhysicsLayers.StaticsMask))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Height of what lies under <paramref name="p"/>, NaN = water or nothing within 40 m of <paramref name="around"/>.</summary>
        internal static float Ground(GlobalPosition p, float around, out bool grass)
        {
            p.y = around;
            Vector3 local = p.ToLocalPosition();
            if (!Physics.Linecast(local + Vector3.up * 40f, local - Vector3.up * 40f, out RaycastHit hit, PhysicsLayers.StaticsMask)
                || hit.point.y < Datum.LocalSeaY + 0.5f)
            {
                grass = false;
                return float.NaN;
            }
            grass = hit.collider.sharedMaterial == GameAssets.i.terrainMaterial;
            return hit.point.ToGlobalPosition().y;
        }

        private static GlobalPosition At(QuickStrip s, float along, float side)
        {
            return new GlobalPosition(s.Start.X + s.DirX * along + s.DirZ * side, s.Start.Y, s.Start.Z + s.DirZ * along - s.DirX * side);
        }

        private static TaxiPoint Point(GlobalPosition p) => new TaxiPoint(p.x, p.y, p.z);

        // ---------------------------------------------------------------- traffic

        /// <summary>The bot's own runway answers for vanilla's queue. False when <paramref name="runway"/> is not one of these.</summary>
        public static bool Answers(Airbase.Runway runway, Aircraft querier, out bool available)
        {
            available = false;
            if (Plans.Count == 0 || !TryGet(querier, out Plan plan) || plan.Runway != runway)
            {
                return false;
            }
            available = Look(plan);
            return true;
        }

        /// <summary>Another bot takes off across or on this real runway without being in its queue.</summary>
        public static bool Occupies(Airbase.Runway runway, Aircraft querier)
        {
            if (Plans.Count == 0)
            {
                return false;
            }
            foreach (KeyValuePair<uint, Plan> pair in Plans)
            {
                Plan p = pair.Value;
                if (Active(p) && p.Aircraft != querier && p.Shares.Contains(runway))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Cleared or rolling, and not in the air yet.</summary>
        private static bool Active(Plan p)
        {
            return (p.Cleared || p.Rolling) && !p.Airborne && !p.GiveUp && p.Aircraft != null && !p.Aircraft.disabled;
        }

        /// <summary>One look a second at most; keeps the straight for this bot once it is free, and gives up after <see cref="MaxWait"/>.</summary>
        private static bool Look(Plan plan)
        {
            float now = Time.timeSinceLevelLoad;
            if (now < plan.NextLook)
            {
                return plan.Free;
            }
            plan.NextLook = now + 0.5f;
            plan.Free = IsFree(plan);
            if (plan.Free)
            {
                plan.BusySince = -1f;
                if (!plan.Cleared)
                {
                    plan.Cleared = true;
                    plan.ClearedAt = now;
                }
                return true;
            }
            plan.Cleared = false;
            if (plan.BusySince < 0f)
            {
                plan.BusySince = now;
                Trace(BotRegistry.Get(plan.Aircraft), "busy", _blocker, plan, plan.Need);
            }
            else if (now - plan.BusySince > MaxWait)
            {
                plan.GiveUp = true;
            }
            return false;
        }

        private static bool IsFree(Plan plan)
        {
            Sweep();
            QuickStrip s = plan.Strip;
            foreach (KeyValuePair<uint, Plan> pair in Plans)
            {
                Plan o = pair.Value;
                if (o != plan && Active(o)
                    && QuickStrips.Gap(s.Start, s.DirX, s.DirZ, plan.Need + 300f, o.Strip.Start, o.Strip.DirX, o.Strip.DirZ, o.Need + 300f) < StripGap)
                {
                    _blocker = "quick_takeoff";
                    return false;
                }
            }
            for (int i = 0; i < plan.Shares.Count; i++)
            {
                Airbase.Runway r = plan.Shares[i];
                if (r.OtherAircraftUsingRunway(plan.Aircraft) || RunwayControl.RollsOn(r, plan.Aircraft))
                {
                    _blocker = "runway";
                    return false;
                }
            }
            GlobalPosition me = plan.Aircraft.GlobalPosition();
            QuickStrips.Project(me.x, me.z, s.Start.X, s.Start.Z, s.DirX, s.DirZ, out float from, out _);
            from = Mathf.Max(0f, from);
            float reach = plan.Need * 0.5f + 2200f;
            BattlefieldGrid.GetUnitsInRangeNonAlloc(At(s, plan.Need * 0.5f, 0f), reach, NearUnits);
            bool free = true;
            for (int i = 0; i < NearUnits.Count && free; i++)
            {
                Unit u = NearUnits[i];
                if (u == null || u == plan.Aircraft || u is Missile || u is Building || u is Ship || u.radarAlt > LowTraffic)
                {
                    continue; // the rays have seen the buildings
                }
                GlobalPosition p = u.GlobalPosition();
                QuickStrips.Project(p.x, p.z, s.Start.X, s.Start.Z, s.DirX, s.DirZ, out float along, out float side);
                Vector3 v = u.disabled ? Vector3.zero : u.transform.forward * u.speed;
                QuickStrips.Project(v.x, v.z, 0f, 0f, s.DirX, s.DirZ, out float vAlong, out float vSide);
                if (QuickStrips.Blocks(along - from, side, vAlong, vSide, plan.Aircraft.maxRadius + u.maxRadius + 2f, plan.Need))
                {
                    free = false;
                    _blocker = u is Aircraft ? "aircraft" : "vehicle";
                }
            }
            NearUnits.Clear();
            return free;
        }

        /// <summary>
        /// After a tick of a bot's taxi state. It stops before a straight in use by another bot, and a bot whose own straight stays busy goes
        /// to the runway as usual.
        /// </summary>
        public static void AfterTaxiTick(Pilot pilot, Aircraft aircraft, ControlInputs inputs)
        {
            if (Plans.Count == 0 || pilot == null || aircraft == null || inputs == null || !(pilot.currentState is AIPilotTaxiState))
            {
                return;
            }
            if (TryGet(aircraft, out Plan own) && own.GiveUp)
            {
                TaxiAsUsual(pilot, own);
                return;
            }
            foreach (KeyValuePair<uint, Plan> pair in Plans)
            {
                Plan p = pair.Value;
                if (p == own || !Active(p) || p.Airbase == null)
                {
                    continue;
                }
                QuickStrip s = p.Strip;
                GlobalPosition me = aircraft.GlobalPosition();
                GlobalPosition him = p.Aircraft.GlobalPosition();
                Vector3 nose = aircraft.transform.forward;
                QuickStrips.Project(me.x, me.z, s.Start.X, s.Start.Z, s.DirX, s.DirZ, out float along, out float side);
                QuickStrips.Project(him.x, him.z, s.Start.X, s.Start.Z, s.DirX, s.DirZ, out float roller, out _);
                QuickStrips.Project(nose.x, nose.z, 0f, 0f, s.DirX, s.DirZ, out _, out float noseSide);
                if (QuickStrips.MustHold(along, side, noseSide * aircraft.speed, noseSide, roller, aircraft.maxRadius + p.Aircraft.maxRadius + 2f, p.Need))
                {
                    inputs.throttle = 0.01f;
                    inputs.brake = 1f;
                    return;
                }
            }
        }

        private static void TaxiAsUsual(Pilot pilot, Plan plan)
        {
            Trace(BotRegistry.Get(plan.Aircraft), "gave_up", _blocker, plan, plan.Need);
            Release(plan.Aircraft.persistentID.Id, plan);
            pilot.SwitchStateNew(pilot.AITaxiState); // starts over; Tried keeps it on the usual way
        }

        // ---------------------------------------------------------------- the takeoff

        /// <summary>Vanilla's takeoff state has asked the airbase for a runway again: it gets the bot's own one. False = no quick takeoff.</summary>
        public static bool OnEnterTakeoff(Aircraft aircraft, ref Airbase airbase, ref Airbase.Runway.RunwayUsage? usage, ref Vector3 runwayVector,
            ref float runwayLength)
        {
            if (Plans.Count == 0 || !TryGet(aircraft, out Plan plan) || plan.Runway.Start == null || plan.Airbase == null)
            {
                return false;
            }
            airbase = plan.Airbase;
            usage = new Airbase.Runway.RunwayUsage(plan.Runway, reverse: false);
            runwayVector = plan.Runway.GetDirection(reverse: false);
            runwayLength = plan.Runway.Length;
            plan.Rolling = true;
            plan.RollingAt = Time.timeSinceLevelLoad;
            plan.NextLook = 0f;
            plan.BusySince = -1f;
            Trace(BotRegistry.Get(aircraft), "lined_up", "", plan, plan.Need);
            return true;
        }

        /// <summary>
        /// Before a tick of the takeoff state: vanilla pulls (and turns the nozzles) at 70 % of the takeoff speed of the type, so that number is
        /// lowered for this one tick; <see cref="EndTick"/> puts it back.
        /// </summary>
        public static void BeginTick(Aircraft aircraft, AircraftParameters parameters)
        {
            EndTick();
            if (Plans.Count == 0 || parameters == null || !TryGet(aircraft, out Plan plan) || !plan.Rolling)
            {
                return;
            }
            _pulled = parameters;
            _vanillaSpeed = parameters.takeoffSpeed;
            parameters.takeoffSpeed = Mathf.Min(_vanillaSpeed, plan.Pull.Speed / 0.7f);
            if (aircraft.radarAlt < 1f && aircraft.speed > plan.Pull.Speed + 3f && Vector3.Dot(aircraft.transform.forward,
                new Vector3(plan.Strip.DirX, 0f, plan.Strip.DirZ)) > 0.95f)
            {
                // Vanilla aims 50 m up in 300 m; on its wheels the autopilot points the nose there.
                ActivePull = Vector3.up * Mathf.Max(0f, 300f * Mathf.Tan(plan.Pull.Pitch * Mathf.Deg2Rad) - 50f);
            }
        }

        public static void EndTick()
        {
            ActivePull = Vector3.zero;
            if ((object)_pulled != null)
            {
                _pulled.takeoffSpeed = _vanillaSpeed;
                _pulled = null;
            }
        }

        /// <summary>After a tick of the takeoff state: stops while it still can when something is on the straight, and measures the run.</summary>
        public static void AfterTakeoffTick(Pilot pilot, Aircraft aircraft, ControlInputs inputs)
        {
            if (Plans.Count == 0 || !TryGet(aircraft, out Plan plan) || !plan.Rolling || plan.Airborne || pilot == null || inputs == null
                || !(pilot.currentState is AIPilotTakeoffState))
            {
                return;
            }
            float now = Time.timeSinceLevelLoad;
            if (aircraft.radarAlt > AirborneMeters)
            {
                Trace(BotRegistry.Get(aircraft), "airborne", "", plan, plan.Need);
                plan.Airborne = true;
                return;
            }
            if (aircraft.speed < LastStop && !Look(plan))
            {
                if (plan.GiveUp)
                {
                    TaxiAsUsual(pilot, plan);
                    return;
                }
                inputs.throttle = 0f;
                inputs.brake = 1f;
                return;
            }
            if (plan.RunFromAt < 0f && aircraft.speed >= RollStart)
            {
                plan.RunFrom = aircraft.GlobalPosition();
                plan.RunFromAt = now;
            }
        }

        public static void OnLeaveTakeoff(Aircraft aircraft)
        {
            if (Plans.Count == 0 || !TryGet(aircraft, out Plan plan) || plan.GiveUp)
            {
                return;
            }
            Trace(BotRegistry.Get(aircraft), plan.Airborne ? "done" : "failed", "", plan, plan.Need);
            Release(aircraft.persistentID.Id, plan);
        }

        private static bool TryGet(Aircraft aircraft, out Plan plan)
        {
            plan = null;
            return aircraft != null && Plans.TryGetValue(aircraft.persistentID.Id, out plan);
        }

        /// <summary>Drops the plans of aircraft that are gone or do something else, and a clearance that was not used.</summary>
        private static void Sweep()
        {
            Gone.Clear();
            float now = Time.timeSinceLevelLoad;
            foreach (KeyValuePair<uint, Plan> pair in Plans)
            {
                Plan p = pair.Value;
                Aircraft a = p.Aircraft;
                Pilot pilot = a != null && a.pilots != null && a.pilots.Length > 0 ? a.pilots[0] : null;
                if (pilot == null || a.disabled || !(pilot.currentState is AIPilotTaxiState || pilot.currentState is AIPilotTakeoffState))
                {
                    Gone.Add(pair.Key);
                }
                else if (p.Cleared && !p.Rolling && now - p.ClearedAt > ClearedSeconds)
                {
                    p.Cleared = false;
                    p.GiveUp = true;
                }
            }
            for (int i = 0; i < Gone.Count; i++)
            {
                Release(Gone[i], Plans[Gone[i]]);
            }
        }

        private static void Release(uint id, Plan plan)
        {
            Plans.Remove(id);
            RunwayControl.Forget(plan.Runway);
            if (plan.Runway.Start != null)
            {
                UnityEngine.Object.Destroy(plan.Runway.Start.gameObject);
            }
            if (plan.Runway.End != null)
            {
                UnityEngine.Object.Destroy(plan.Runway.End.gameObject);
            }
        }

        private static void Trace(BotState bot, string state, string reason, Plan plan, float need)
        {
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.QuickTakeoff);
            e.A = state;
            e.B = reason;
            e.F0 = need;
            if (plan != null)
            {
                Aircraft a = plan.Aircraft;
                e.C = plan.Strip.Runway < 0 ? "taxiway" : "runway";
                e.F1 = plan.Strip.Length;
                e.F2 = plan.Strip.TaxiMeters;
                e.F3 = plan.Strip.Saving;
                e.F7 = plan.Strip.Wait;
                e.F4 = a != null ? a.speed : float.NaN;
                e.F5 = plan.RunFromAt >= 0f && a != null ? FastMath.Distance(plan.RunFrom, a.GlobalPosition()) : float.NaN;
                e.F6 = plan.RunFromAt >= 0f ? Time.timeSinceLevelLoad - plan.RunFromAt : float.NaN;
            }
            else
            {
                e.F1 = e.F2 = e.F3 = e.F4 = e.F5 = e.F6 = float.NaN;
            }
            TraceLog.Emit(ref e, bot);
        }
    }
}

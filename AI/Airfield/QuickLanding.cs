using System.Collections.Generic;
using Nucleus.AI.Logistics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Airfield;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Airfield
{
    /// <summary>
    /// QL1 (tracker #133): a bot plane that has touched down brakes, turns off the runway onto level grass, stops there and the crew leaves. The
    /// aircraft goes back to stock (vanilla asks only for a standstill near an own airbase), the runway is free at once and nothing taxis in.
    /// The approach is vanilla's. Without a good place the landing goes on as usual.
    /// </summary>
    internal static class QuickLanding
    {
        private const float Settle = 1f;
        /// <summary>The search begins this much above the turn-off speed; light jets sooner, they brake harder.</summary>
        private const float SearchMargin = 25f;
        private const float LightSearchMargin = 35f;
        private const int Starts = 10;
        private const float StartStep = 40f;
        private const float MaxGrade = 0.06f;
        private const float RayHeight = 2f;
        private const float Rest = 1f;
        private const float RestSeconds = 0.7f;
        private const float MaxSeconds = 45f;
        private const float MaxOff = 25f;
        private static readonly float[] Angles = { 45f, 30f, 60f };

        private enum Phase
        {
            Wait,
            Search,
            Follow,
            Stop,
            Done,
            Refused,
        }

        private sealed class Landing
        {
            public Phase Phase;
            public float TouchedAt;
            public float PlannedAt;
            public int Step;
            public string Why = "no_place";
            public GrassStop Way;
            public GlobalPosition From;
            public Vector3 Dir;
            public int Side;
            public float Angle;
            public int At;
            public bool Turned;
            public bool Cleared;
            public float RestSince = -1f;
            public float Bank;
            public float SideAtStart;
        }

        private static readonly Dictionary<uint, Landing> Landings = new Dictionary<uint, Landing>(16);
        private static readonly List<Unit> NearUnits = new List<Unit>(32);

        public static void Reset()
        {
            Landings.Clear();
            NearUnits.Clear();
        }

        public static void Forget(uint id) => Landings.Remove(id);

        /// <summary>The mod drives this aircraft: vanilla's rollout and its change to the taxi state wait.</summary>
        public static bool Owns(Aircraft aircraft)
        {
            return Landings.Count > 0 && aircraft != null && Landings.TryGetValue(aircraft.persistentID.Id, out Landing l)
                && (l.Phase == Phase.Follow || l.Phase == Phase.Stop || l.Phase == Phase.Done);
        }

        /// <summary>Seconds until this plane is off the runway; NaN = it is not on its way to the grass.</summary>
        public static float ClearIn(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.disabled || !Landings.TryGetValue(aircraft.persistentID.Id, out Landing l) || l.Way == null
                || (l.Phase != Phase.Follow && !l.Cleared))
            {
                return float.NaN;
            }
            return l.Cleared ? 0f : l.Way.ClearIn(l.At * GrassStop.Step, aircraft.speed);
        }

        /// <summary>Before a tick of the landing state. True = the mod has set the controls, vanilla skips the tick.</summary>
        public static bool Tick(Aircraft aircraft, Airbase airbase, Airbase.Runway.RunwayUsage usage, bool touchedDown, bool tailHook, ControlInputs inputs)
        {
            if (!touchedDown || aircraft == null || aircraft.disabled || inputs == null || aircraft.rb == null)
            {
                return false;
            }
            uint id = aircraft.persistentID.Id;
            float now = Time.timeSinceLevelLoad;
            if (!Landings.TryGetValue(id, out Landing l))
            {
                l = new Landing { TouchedAt = now, Phase = Suits(aircraft, airbase, usage, tailHook) ? Phase.Wait : Phase.Refused };
                Landings[id] = l;
            }
            switch (l.Phase)
            {
                case Phase.Refused:
                    return false;
                case Phase.Wait:
                    if (now - l.TouchedAt >= Settle && aircraft.radarAlt < 1f
                        && aircraft.speed < GrassStop.SpeedFor(aircraft.maxRadius)
                        + (GrassStop.BrakingFor(aircraft.maxRadius) > GrassStop.Braking ? LightSearchMargin : SearchMargin))
                    {
                        l.Phase = Phase.Search;
                    }
                    return false;
                case Phase.Search:
                    Search(l, aircraft, usage);
                    return false; // vanilla brakes meanwhile
                default:
                    return Drive(l, aircraft, airbase, usage, inputs, now);
            }
        }

        private static bool Suits(Aircraft aircraft, Airbase airbase, Airbase.Runway.RunwayUsage usage, bool tailHook)
        {
            if (!AirfieldConfig.QuickLandingOn || airbase == null || usage.Runway == null || BotRegistry.Get(aircraft) == null)
            {
                return false;
            }
            AircraftParameters ap = aircraft.GetAircraftParameters();
            return ap != null && !ap.verticalLanding && !airbase.AttachedAirbase && !(tailHook && usage.Runway.Arrestor)
                && usage.Runway.GetVelocity().sqrMagnitude < 0.25f && LogisticsDirector.TaskOf(aircraft) == null
                && !Director.SortieFactory.HasAircraftCargoOrTroops(aircraft);
        }

        // ---------------------------------------------------------------- the place

        /// <summary>One starting point per tick, the nearest first.</summary>
        private static void Search(Landing l, Aircraft aircraft, Airbase.Runway.RunwayUsage usage)
        {
            Vector3 dir = usage.Runway.GetDirection(usage.Reverse);
            dir.y = 0f;
            dir.Normalize();
            var right = new Vector3(dir.z, 0f, -dir.x);
            Vector3 nose = aircraft.transform.forward;
            float turnSpeed = GrassStop.SpeedFor(aircraft.maxRadius);
            float braking = GrassStop.BrakingFor(aircraft.maxRadius);
            float start = GrassStop.BrakeLength(aircraft.speed, turnSpeed, braking) + 10f + l.Step * StartStep;
            Vector3 toEnd = usage.GetEnd().position - aircraft.transform.position;
            if (l.Step >= Starts || Vector3.Dot(nose, dir) < 0.95f || start > Vector3.Dot(toEnd, dir) - 30f)
            {
                Refuse(l, aircraft);
                return;
            }
            l.Step++;
            float right0 = -Vector3.Dot(toEnd, right); // metres right of the centreline
            float half = usage.Runway.GetWidth() * 0.5f;
            GlobalPosition from = aircraft.GlobalPosition();
            for (int k = 0; k < Angles.Length; k++)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    float lateral = half - side * right0 + aircraft.maxRadius + 10f;
                    if (lateral < 5f)
                    {
                        continue;
                    }
                    var way = new GrassStop(start, side, Angles[k], lateral, turnSpeed, braking);
                    string why = Obstacle(way, from, dir, side, half - side * right0, aircraft, usage.Runway.airbase);
                    if (why != null)
                    {
                        l.Why = why;
                        continue;
                    }
                    l.Way = way;
                    l.From = from;
                    l.Dir = dir;
                    l.Side = side;
                    l.Angle = Angles[k];
                    l.SideAtStart = right0;
                    l.PlannedAt = Time.timeSinceLevelLoad;
                    l.Phase = Phase.Follow;
                    Trace(l, aircraft, "planned", "");
                    return;
                }
            }
        }

        private static void Refuse(Landing l, Aircraft aircraft)
        {
            l.Phase = Phase.Refused;
            Trace(l, aircraft, "refused", l.Why);
        }

        private static GlobalPosition At(GlobalPosition from, Vector3 dir, GrassPoint p, float extra)
        {
            float side = p.Side + extra;
            return new GlobalPosition(from.x + dir.x * p.Along + dir.z * side, from.y, from.z + dir.z * p.Along - dir.x * side);
        }

        /// <summary>What makes this way a bad one; null = level grass, clear of taxiways, buildings and units.</summary>
        private static string Obstacle(GrassStop way, GlobalPosition from, Vector3 dir, int side, float edge, Aircraft aircraft, Airbase airbase)
        {
            float half = Mathf.Max(5f, aircraft.maxRadius);
            GlobalPosition stop = At(from, dir, way.Points[way.Points.Count - 1], 0f);
            if (aircraft.NetworkHQ == null || !aircraft.NetworkHQ.AnyNearAirbase(stop.ToLocalPosition(), out _))
            {
                return "outside_airbase";
            }
            if (Traffic(way, from, dir, side, half, aircraft))
            {
                return "traffic";
            }
            var h = new float[3];
            var last = new float[3];
            bool first = true;
            // Every second point: 10 m; from where the way leaves the straight, the runway before it is level.
            for (int i = Mathf.Max(0, (int)(way.TurnAt / GrassStop.Step)); i < way.Points.Count; i += 2)
            {
                GrassPoint p = way.Points[i];
                bool off = p.Side * side > edge + 3f;
                for (int k = 0; k < 3; k++)
                {
                    h[k] = QuickTakeoff.Ground(At(from, dir, p, (k - 1) * half), from.y, out bool grass);
                    if (float.IsNaN(h[k]))
                    {
                        return "no_ground";
                    }
                    if (off && k == 1 && i * GrassStop.Step >= way.ClearAt && !grass)
                    {
                        return "no_grass";
                    }
                }
                if (Mathf.Abs(h[2] - h[0]) > MaxGrade * 2f * half + 0.3f || Mathf.Abs(h[0] + h[2] - 2f * h[1]) > 0.8f)
                {
                    return "uneven";
                }
                if (!first)
                {
                    GrassPoint q = way.Points[i - 2];
                    for (int k = 0; k < 3; k++)
                    {
                        if (Mathf.Abs(h[k] - last[k]) > MaxGrade * GrassStop.Step * 2f + 0.15f)
                        {
                            return "uneven";
                        }
                        GlobalPosition a = At(from, dir, q, (k - 1) * half);
                        GlobalPosition b = At(from, dir, p, (k - 1) * half);
                        a.y = last[k] + RayHeight;
                        b.y = h[k] + RayHeight;
                        if (Physics.Linecast(a.ToLocalPosition(), b.ToLocalPosition(), PhysicsLayers.StaticsMask))
                        {
                            return "obstacle";
                        }
                    }
                }
                h.CopyTo(last, 0);
                first = false;
            }
            return NearTaxiway(way, from, dir, half + 8f, airbase) ? "taxiway" : null;
        }

        /// <summary>It would stand on, or with a wing over, a taxiway.</summary>
        private static bool NearTaxiway(GrassStop way, GlobalPosition from, Vector3 dir, float clear, Airbase airbase)
        {
            RoadPathfinding.RoadNetwork network = airbase != null ? airbase.GetTaxiNetwork() : null;
            if (network == null || !network.Exists())
            {
                return false;
            }
            GlobalPosition a = At(from, dir, way.Points[(int)(way.ClearAt / GrassStop.Step)], 0f);
            GlobalPosition b = At(from, dir, way.Points[way.Points.Count - 1], 0f);
            float ax = b.x - a.x;
            float az = b.z - a.z;
            float length = Mathf.Sqrt(ax * ax + az * az);
            var p0 = new TaxiPoint(a.x, a.y, a.z);
            foreach (RoadPathfinding.Road road in network.roads)
            {
                for (int i = 1; i < road.points.Count; i++)
                {
                    GlobalPosition r = road.points[i - 1];
                    float bx = road.points[i].x - r.x;
                    float bz = road.points[i].z - r.z;
                    float d = Mathf.Sqrt(bx * bx + bz * bz);
                    if (d > 0.1f && QuickStrips.Gap(p0, ax / length, az / length, length, new TaxiPoint(r.x, r.y, r.z), bx / d, bz / d, d) < clear)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool Traffic(GrassStop way, GlobalPosition from, Vector3 dir, int side, float half, Aircraft self)
        {
            GlobalPosition middle = At(from, dir, way.Points[way.Points.Count / 2], 0f);
            BattlefieldGrid.GetUnitsInRangeNonAlloc(middle, way.Length * 0.5f + 300f, NearUnits);
            bool blocked = false;
            int turn = (int)(way.TurnAt / GrassStop.Step);
            for (int u = 0; u < NearUnits.Count && !blocked; u++)
            {
                Unit unit = NearUnits[u];
                if (unit == null || unit == self || unit is Missile || unit is Building || unit.radarAlt > 30f)
                {
                    continue;
                }
                GlobalPosition g = unit.GlobalPosition();
                QuickStrips.Project(g.x, g.z, from.x, from.z, dir.x, dir.z, out float along, out float right);
                // A plane that lands beside this one: not across its nose.
                if (unit is Aircraft && !unit.disabled && right * side > 3f && right * side < 80f && along > -250f && along < way.Length)
                {
                    blocked = true;
                    break;
                }
                Vector3 v = unit.disabled ? Vector3.zero : unit.transform.forward * unit.speed;
                QuickStrips.Project(v.x, v.z, 0f, 0f, dir.x, dir.z, out float vAlong, out float vRight);
                float clear = half + unit.maxRadius + 5f;
                for (int i = turn; i < way.Points.Count && !blocked; i += 2)
                {
                    for (float t = 0f; t <= 9f; t += 3f)
                    {
                        float a = along + vAlong * t - way.Points[i].Along;
                        float s = right + vRight * t - way.Points[i].Side;
                        bool onRunway = i * GrassStop.Step < way.ClearAt && t > 0f; // the next landing passes behind
                        if (!onRunway && a * a + s * s < clear * clear)
                        {
                            blocked = true;
                            break;
                        }
                    }
                }
            }
            NearUnits.Clear();
            return blocked;
        }

        // ---------------------------------------------------------------- the way

        private static bool Drive(Landing l, Aircraft aircraft, Airbase airbase, Airbase.Runway.RunwayUsage usage, ControlInputs inputs, float now)
        {
            inputs.customAxis1 = 1f;
            if (l.Phase == Phase.Done)
            {
                inputs.throttle = 0f;
                inputs.brake = 1f;
                return true;
            }
            if (aircraft.radarAlt > 4f || now - l.PlannedAt > MaxSeconds)
            {
                l.Phase = Phase.Refused; // vanilla goes on: go-around, exit or ejection
                Trace(l, aircraft, "gave_up", aircraft.radarAlt > 4f ? "airborne" : "time");
                return false;
            }
            GlobalPosition me = aircraft.GlobalPosition();
            QuickStrips.Project(me.x, me.z, l.From.x, l.From.z, l.Dir.x, l.Dir.z, out float along, out float side);
            l.At = l.Way.Nearest(l.At, along, side, out float off);
            float metres = l.At * GrassStop.Step;
            float speed = aircraft.speed;
            l.Bank = Mathf.Max(l.Bank, Mathf.Abs(Mathf.DeltaAngle(0f, aircraft.transform.eulerAngles.z)));
            if (!l.Turned && metres >= l.Way.TurnAt)
            {
                l.Turned = true;
                Trace(l, aircraft, "turn", "");
            }
            float clear = usage.Runway.GetWidth() * 0.5f + aircraft.maxRadius + 5f;
            if (!l.Cleared && l.Turned && l.Side * (l.SideAtStart + side) >= clear)
            {
                l.Cleared = true;
                usage.Runway.DeregisterLanding(aircraft);
                airbase.RpcRegisterUsage(aircraft, isUsing: false, usage.Runway.index);
                Trace(l, aircraft, "clear", "");
            }
            if (off > MaxOff)
            {
                l.Phase = Phase.Stop;
            }
            l.Way.Speed(metres, speed, out float throttle, out float brake);
            if (l.Phase == Phase.Stop)
            {
                throttle = 0f;
                brake = 1f;
            }
            inputs.throttle = throttle;
            inputs.brake = brake;
            GrassPoint ahead = l.Way.Ahead(l.At, speed);
            aircraft.autopilot.AutoAim(At(me.y, l, ahead), aimVelocity: false, ignoreCollisions: true, runwayAlign: true, 1.01f, 5f,
                followTerrain: false, 0f, Vector3.zero);

            if (speed >= Rest)
            {
                l.RestSince = -1f;
            }
            else if (l.RestSince < 0f)
            {
                l.RestSince = now;
            }
            else if (now - l.RestSince > (brake > 0.9f ? RestSeconds : 6f)) // stuck on the way after 6 s with some throttle
            {
                l.Phase = Phase.Done;
                BotState bot = BotRegistry.Get(aircraft);
                if (bot != null)
                {
                    bot.QuickStopped = true;
                }
                Trace(l, aircraft, "stopped", l.Cleared ? "" : "on_runway");
                aircraft.StartEjectionSequence(); // at rest near an own airbase: back to stock
            }
            return true;
        }

        private static GlobalPosition At(float height, Landing l, GrassPoint p)
        {
            GlobalPosition g = At(l.From, l.Dir, p, 0f);
            g.y = height;
            return g;
        }

        private static void Trace(Landing l, Aircraft aircraft, string state, string reason)
        {
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.QuickLanding);
            e.A = state;
            e.B = reason;
            e.I0 = state == "stopped" ? aircraft.GetComponentsInChildren<LandingGear>().Length : -1;
            e.F0 = aircraft.speed;
            e.F1 = Time.timeSinceLevelLoad - l.TouchedAt;
            e.F2 = l.Way != null ? l.Side * l.Angle : float.NaN;
            e.F3 = l.Way != null ? l.Way.TurnAt : float.NaN;
            e.F4 = l.Way != null ? l.Way.ClearAt : float.NaN;
            e.F5 = l.Bank;
            e.F6 = aircraft.partDamageTracker != null ? aircraft.partDamageTracker.GetDetachedRatio() : float.NaN;
            TraceLog.Emit(ref e, BotRegistry.Get(aircraft));
        }
    }
}

using System;
using System.Collections.Generic;
using Nucleus.AI.Logistics;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// C-75 Mercators that carry Q-4D drones to a strike of the director and launch them in flight (DC1, tracker #103). The rules are in
    /// <see cref="DroneCarrier"/>; <see cref="SortieFactory"/> launches the carrier, <c>TransportPlaneChooseModePatch</c> flies it.
    /// </summary>
    internal static class DroneCarriers
    {
        internal sealed class Task
        {
            public FactionHQ Hq;
            /// <summary>0 = still in the hangar.</summary>
            public uint AircraftId;
            public int RequestId;
            public uint TargetId;
            public XZ Target;
            /// <summary>Where the target was when <see cref="Point"/> was chosen.</summary>
            public XZ PointTarget;
            public XZ Point;
            public double OrderedAt;
            public double NextCheckAt;
            public bool Releasing;
            public bool Released;
            public bool GoingHome;
        }

        public enum Step
        {
            ToPoint,
            Release,
            Home,
        }

        private const double SpawnTimeoutSeconds = 180.0;
        private const double CheckSeconds = 10.0;
        private const double SkipTraceSeconds = 60.0;
        private const double RetrySeconds = 10.0;
        private const float ReachedMeters = 2500f;
        /// <summary>A drone falls without control for the first 4 s.</summary>
        private const float MinReleaseRadarAlt = 200f;
        /// <summary>A drone appears next to its carrier.</summary>
        private const float LaunchRadius = 500f;
        public const float FlightAltitude = 500f;

        private static readonly List<Task> Tasks = new List<Task>(4);
        /// <summary>Drones launched before their bot exists: the request they were brought for.</summary>
        private static readonly Dictionary<uint, int> Intents = new Dictionary<uint, int>(8);
        private static readonly Dictionary<FactionHQ, double> NextTry = new Dictionary<FactionHQ, double>(2);
        private static readonly Dictionary<FactionHQ, double> NextSkipTrace = new Dictionary<FactionHQ, double>(2);
        private static readonly List<SortieDemand> Others = new List<SortieDemand>(8);
        private static readonly List<XZ> OtherTargets = new List<XZ>(8);

        private static RiskGrid _grid;
        private static int _band;
        private static readonly Func<XZ, float> GridRisk = p => _grid != null ? _grid.RiskAt(p.X, p.Z, _band) : 0f;

        public static bool On => DirectorConfig.On && DirectorConfig.DroneCarriers != null && DirectorConfig.DroneCarriers.Value;

        public static void Reset()
        {
            Tasks.Clear();
            Intents.Clear();
            NextTry.Clear();
            NextSkipTrace.Clear();
            Others.Clear();
            OtherTargets.Clear();
            _grid = null;
        }

        public static void Forget(uint aircraftId)
        {
            Intents.Remove(aircraftId);
            for (int i = Tasks.Count - 1; i >= 0; i--)
            {
                if (Tasks[i].AircraftId == aircraftId)
                {
                    Tasks.RemoveAt(i);
                }
            }
        }

        public static Task TaskOf(Aircraft aircraft)
        {
            uint id = aircraft.persistentID.Id;
            for (int i = 0; i < Tasks.Count; i++)
            {
                if (Tasks[i].AircraftId == id)
                {
                    return Tasks[i];
                }
            }
            return null;
        }

        /// <summary>A carrier may be planned now: none of the faction has drones aboard, and the last search is not too recent.</summary>
        public static bool MayPlan(FactionHQ hq, double now)
        {
            for (int i = Tasks.Count - 1; i >= 0; i--)
            {
                Task t = Tasks[i];
                if (t.AircraftId == 0 && now - t.OrderedAt > SpawnTimeoutSeconds)
                {
                    Tasks.RemoveAt(i); // the hangar never brought it out
                }
                else if (ReferenceEquals(t.Hq, hq) && !t.Released)
                {
                    return false;
                }
            }
            return !NextTry.TryGetValue(hq, out double at) || now >= at;
        }

        /// <summary>
        /// The most urgent strike worth a carrier: its launch point, and which of <paramref name="launchBases"/> the carrier starts from.
        /// <paramref name="droneBases"/>: own airbases that launch the drones themselves.
        /// </summary>
        public static bool TryPlan(FactionHQ hq, List<XZ> launchBases, List<XZ> droneBases, double now, out Task task, out int launchBase)
        {
            task = null;
            launchBase = -1;
            FactionDirector.DirectorState s = FactionDirector.StateOf(hq);
            if (s == null || launchBases.Count == 0)
            {
                return false;
            }
            float gain = DirectorConfig.DroneCarrierMinGainMeters.Value;
            float alr = LogisticsDirector.TransportAlr(plane: true);
            string reason = null;
            var failed = default(SortieDemand);
            double failedBase = double.NaN;
            for (int i = 0; i < s.Demands.Count; i++)
            {
                SortieDemand d = s.Demands[i];
                if (!Suits(s, in d))
                {
                    continue;
                }
                double droneBase = Nearest(droneBases, d.Target, out _);
                Nearest(launchBases, d.Target, out int from);
                string why;
                if (!DroneCarrier.WorthIt(droneBase, DroneCarrier.MinRelease, gain))
                {
                    why = "base_near";
                }
                else if (!TryFindPoint(hq, d.Target, launchBases[from], alr, out XZ point))
                {
                    why = "no_safe_point";
                }
                else if (!DroneCarrier.WorthIt(droneBase, XZ.Distance(point, d.Target), gain))
                {
                    why = "base_near";
                }
                else
                {
                    MissionRequest r = s.Queue.Find(d.RequestId);
                    task = new Task
                    {
                        Hq = hq,
                        RequestId = d.RequestId,
                        TargetId = r != null ? r.TargetId : 0u,
                        Target = d.Target,
                        PointTarget = d.Target,
                        Point = point,
                        OrderedAt = now,
                    };
                    launchBase = from;
                    return true;
                }
                if (reason == null)
                {
                    reason = why;
                    failed = d;
                    failedBase = droneBase;
                }
            }
            NextTry[hq] = now + RetrySeconds;
            if (reason != null)
            {
                TraceSkip(hq, reason, failed.RequestId, failedBase, now);
            }
            return false;
        }

        /// <summary>Before the game is asked for the aircraft: a hangar may bring it out inside that call.</summary>
        public static void Add(Task task) => Tasks.Add(task);

        /// <summary>The game refused the launch.</summary>
        public static void Cancel(Task task) => Tasks.Remove(task);

        public static void TraceLaunch(Task task, List<XZ> droneBases)
            => Trace(task, "launch", null, null, DroneCarrier.Drones, Nearest(droneBases, task.Target, out _));

        public static void TraceSkip(FactionHQ hq, string reason, int requestId, double droneBase, double now)
        {
            if (NextSkipTrace.TryGetValue(hq, out double at) && now < at)
            {
                return;
            }
            NextSkipTrace[hq] = now + SkipTraceSeconds;
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DroneCarrier);
            e.Faction = SortieFactory.FactionName(hq);
            e.A = "skip";
            e.B = reason;
            e.I0 = requestId;
            e.F3 = Finite(droneBase);
            TraceLog.Emit(ref e, null);
        }

        /// <summary>An aircraft came out of a hangar: a transport with drones is the carrier that was ordered.</summary>
        public static void OnSpawned(Aircraft aircraft, Loadout loadout)
        {
            if (Tasks.Count == 0 || !SortieFactory.IsTransportPlane(aircraft.definition) || !SortieFactory.HasMountedUnit(loadout))
            {
                return;
            }
            for (int i = 0; i < Tasks.Count; i++)
            {
                if (Tasks[i].AircraftId == 0 && ReferenceEquals(Tasks[i].Hq, aircraft.NetworkHQ))
                {
                    Tasks[i].AircraftId = aircraft.persistentID.Id;
                    return;
                }
            }
        }

        /// <summary>
        /// An aircraft appeared in the air: a drone with A-G weapons next to its carrier belongs to the strike it was brought for. The ones
        /// with A-A missiles stay free: the director sends them like any fighter.
        /// </summary>
        public static void OnAirSpawn(Aircraft drone, Loadout loadout)
        {
            if (Tasks.Count == 0)
            {
                return;
            }
            for (int i = 0; i < Tasks.Count; i++)
            {
                Task t = Tasks[i];
                if (!t.Releasing || !ReferenceEquals(t.Hq, drone.NetworkHQ)
                    || !UnitRegistry.TryGetUnit(new PersistentID { Id = t.AircraftId }, out Unit carrier) || carrier == null
                    || (carrier.transform.position - drone.transform.position).sqrMagnitude > LaunchRadius * LaunchRadius)
                {
                    continue;
                }
                bool strike = CapabilityReader.Of(loadout, drone.weaponManager).AgStores > 0;
                if (strike)
                {
                    BotState bot = BotRegistry.Get(drone);
                    if (bot != null)
                    {
                        bot.SpawnRequestId = t.RequestId;
                        bot.SpawnRole = MissionType.Strike;
                        bot.OriginalRequestId = t.RequestId;
                        bot.OriginalRole = MissionType.Strike;
                    }
                    else
                    {
                        Intents[drone.persistentID.Id] = t.RequestId;
                    }
                }
                Trace(t, "drone", strike ? "strike" : "free", drone, DronesAboard(carrier as Aircraft, out _));
                return;
            }
        }

        /// <summary>The request a drone was brought for, told once.</summary>
        public static bool TryTakeIntent(uint droneId, out int requestId)
            => Intents.TryGetValue(droneId, out requestId) && Intents.Remove(droneId);

        /// <summary>What the carrier does now. Called once a second while it flies in the transport state.</summary>
        /// <param name="attacked">A missile threatens it: the drones leave at once, as in vanilla.</param>
        public static Step Decide(Aircraft aircraft, Task t, bool attacked, double now, out WeaponStation station)
        {
            int aboard = DronesAboard(aircraft, out station);
            if (aboard == 0)
            {
                if (!t.Released)
                {
                    t.Released = true;
                    Trace(t, "home", "released", aircraft, 0);
                }
                return Step.Home;
            }
            if (t.Released)
            {
                return Step.Home; // rearmed on the ground: its task is over
            }
            if (t.Releasing)
            {
                return Step.Release;
            }
            GlobalPosition gp = aircraft.GlobalPosition();
            var self = new XZ(gp.x, gp.z);
            bool reached = !t.GoingHome && XZ.Distance(self, t.Point) <= ReachedMeters;
            if ((attacked || reached) && aircraft.radarAlt >= MinReleaseRadarAlt)
            {
                t.Releasing = true;
                Trace(t, "release", attacked ? "attacked" : "point", aircraft, aboard);
                return Step.Release;
            }
            if (t.GoingHome)
            {
                return Step.Home;
            }
            if (now >= t.NextCheckAt)
            {
                t.NextCheckAt = now + CheckSeconds;
                Review(aircraft, t, self, aboard);
            }
            return t.GoingHome ? Step.Home : Step.ToPoint;
        }

        /// <summary>Is the strike still wanted and its launch point still safe? Otherwise the nearest other strike, or home.</summary>
        private static void Review(Aircraft aircraft, Task t, XZ self, int aboard)
        {
            FactionDirector.DirectorState s = FactionDirector.StateOf(t.Hq);
            if (s == null)
            {
                return;
            }
            float alr = LogisticsDirector.TransportAlr(plane: true);
            MissionRequest r = s.Queue.Find(t.RequestId);
            bool alive = r != null && r.State != RequestState.Done && r.State != RequestState.Rejected;
            string why = alive ? "taken" : "request_ended";
            bool good = false;
            if (alive)
            {
                t.Target = r.PlanPos;
                good = DroneCarrier.Keeps(RiskAt(t.Hq, t.Point), alr, XZ.Distance(t.Target, t.PointTarget));
                if (!good && TryFindPoint(t.Hq, t.Target, self, alr, out XZ moved))
                {
                    t.Point = moved;
                    t.PointTarget = t.Target;
                    good = true;
                }
                if (good && s.Queue.TakesAircraft(t.RequestId))
                {
                    return;
                }
                if (!good)
                {
                    why = "no_safe_point";
                }
            }
            Others.Clear();
            OtherTargets.Clear();
            for (int i = 0; i < s.Demands.Count; i++)
            {
                SortieDemand d = s.Demands[i];
                if (d.RequestId != t.RequestId && Suits(s, in d))
                {
                    Others.Add(d);
                    OtherTargets.Add(d.Target);
                }
            }
            XZ next = default;
            int pick = DroneCarrier.PickNext(self, OtherTargets, i => TryFindPoint(t.Hq, OtherTargets[i], self, alr, out next));
            if (pick >= 0)
            {
                MissionRequest other = s.Queue.Find(Others[pick].RequestId);
                t.RequestId = Others[pick].RequestId;
                t.TargetId = other != null ? other.TargetId : 0u;
                t.Target = t.PointTarget = OtherTargets[pick];
                t.Point = next;
                Trace(t, "retask", why, aircraft, aboard);
            }
            else if (!good)
            {
                t.GoingHome = true;
                Trace(t, "home", why, aircraft, aboard);
            }
        }

        private static bool Suits(FactionDirector.DirectorState s, in SortieDemand d)
            => d.Role == MissionType.Strike && d.Count > 0 && !d.Stratobomb && d.Raid == RaidKind.None && s.Queue.TakesAircraft(d.RequestId);

        private static int DronesAboard(Aircraft aircraft, out WeaponStation station)
        {
            station = null;
            int n = 0;
            if (aircraft == null || aircraft.weaponStations == null)
            {
                return 0;
            }
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws != null && ws.WeaponInfo != null && ws.WeaponInfo.mountedUnit && ws.Ammo > 0)
                {
                    n += ws.Ammo;
                    station = station ?? ws;
                }
            }
            return n;
        }

        private static double Nearest(List<XZ> points, XZ target, out int index)
        {
            index = -1;
            double best = double.PositiveInfinity;
            for (int i = 0; i < points.Count; i++)
            {
                double d = XZ.Distance(points[i], target);
                if (d < best)
                {
                    best = d;
                    index = i;
                }
            }
            return best;
        }

        private static void UseGrid(FactionHQ hq)
        {
            _grid = RiskConfig.On ? RiskMap.GridOf(hq) : null;
            _band = RiskConfig.Bands.Of(FlightAltitude);
        }

        private static float RiskAt(FactionHQ hq, XZ p)
        {
            UseGrid(hq);
            float risk = GridRisk(p);
            _grid = null;
            return risk;
        }

        private static bool TryFindPoint(FactionHQ hq, XZ target, XZ from, float alr, out XZ point)
        {
            UseGrid(hq);
            bool found = DroneCarrier.TryFindRelease(target, from, alr, GridRisk, MapInfo.SizeX, MapInfo.SizeZ, out point);
            _grid = null;
            return found;
        }

        private static float Finite(double v) => double.IsInfinity(v) || double.IsNaN(v) ? float.NaN : (float)v;

        private static void Trace(Task t, string action, string reason, Aircraft unit, int aboard, double droneBase = double.NaN)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DroneCarrier);
            e.Faction = SortieFactory.FactionName(t.Hq);
            e.A = action;
            e.B = reason;
            e.I0 = t.RequestId;
            e.I1 = t.TargetId;
            e.I2 = aboard;
            XZ at = t.Point;
            if (action == "release" && unit != null)
            {
                GlobalPosition p = unit.GlobalPosition();
                at = new XZ(p.x, p.z);
            }
            e.F0 = (float)at.X;
            e.F1 = (float)at.Z;
            e.F2 = (float)XZ.Distance(at, t.Target);
            e.F3 = Finite(droneBase);
            e.F4 = RiskAt(t.Hq, at);
            e.F5 = LogisticsDirector.TransportAlr(plane: true);
            if (unit != null)
            {
                e.UnitId = unit.persistentID.Id;
                e.UnitType = unit.definition != null ? unit.definition.unitName : unit.name;
            }
            TraceLog.Emit(ref e, null);
        }
    }
}

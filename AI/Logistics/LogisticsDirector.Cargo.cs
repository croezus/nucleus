using System;
using System.Collections.Generic;
using Nucleus.Core;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Logistics
{
    /// <summary>
    /// Where the cargo comes down (CD1–CD6, tracker #82, #83): supplies follow a vehicle that drives on, and <c>cargo_landed</c> /
    /// <c>helo_approach</c> / <c>helo_sink</c> show the result in the trace.
    /// </summary>
    internal static partial class LogisticsDirector
    {
        private const float StandingSpeed = 1f;
        /// <summary>Supplies are only sent to a vehicle that has stood this long: a moving one is gone when they arrive.</summary>
        private const double StandingSeconds = 20.0;
        private const float ApproachMeters = 500f;
        private const float OverPointMeters = 60f;

        /// <summary>Vehicle that needs ammunition → time since which it stands.</summary>
        private static readonly Dictionary<uint, double> StandingSince = new Dictionary<uint, double>(32);

        private struct FallingCargo
        {
            public FactionHQ Hq;
            public int NeedId;
            public uint CarrierId;
            public uint TargetUnitId;
            public GlobalPosition Target;
            /// <summary>Where it is wanted; <see cref="Target"/> can lie on better ground beside it.</summary>
            public GlobalPosition Slot;
            public Vector3 Dir;
            public string Detail;
            public int Index;
        }

        private static readonly Dictionary<uint, FallingCargo> Falling = new Dictionary<uint, FallingCargo>(16);

        /// <summary>Naval supplies that no ship has taken yet.</summary>
        private static readonly Dictionary<uint, FallingCargo> NavalCargo = new Dictionary<uint, FallingCargo>(16);

        /// <summary>A vehicle that has just left the ramp of an AI aircraft.</summary>
        private struct RampExit
        {
            public GroundVehicle Vehicle;
            public Aircraft Carrier;
            /// <summary>Vanilla switches it on for the slide and destroys it when the vehicle starts.</summary>
            public Collider Slide;
            public FactionHQ Hq;
            public uint Id;
            public string Name;
            public GlobalPosition At;
            public double Since;
            public bool Driving;
        }

        private static readonly List<RampExit> RampExits = new List<RampExit>(16);
        private const double RampWatchSeconds = 10.0;

        /// <summary>Starts the engine of an unloaded vehicle as soon as it is clear, see <see cref="RampDelivery.DrivesOff"/> (LR11, tracker #135).</summary>
        public static void RegisterRampExit(Aircraft carrier, GroundVehicle vehicle, Collider slide)
        {
            RampExits.Add(new RampExit
            {
                Vehicle = vehicle,
                Carrier = carrier,
                Slide = slide,
                Hq = carrier.NetworkHQ,
                Id = vehicle.persistentID.Id,
                Name = vehicle.definition != null ? vehicle.definition.unitName : "?",
                At = vehicle.GlobalPosition(),
                Since = Time.timeSinceLevelLoad,
            });
        }

        private static void TickRampExits()
        {
            double now = Time.timeSinceLevelLoad;
            for (int i = RampExits.Count - 1; i >= 0; i--)
            {
                RampExit e = RampExits[i];
                double seconds = now - e.Since;
                if (e.Vehicle == null || e.Vehicle.disabled)
                {
                    RampExits.RemoveAt(i);
                    if (seconds < RampWatchSeconds)
                    {
                        TraceLogistics(e.Hq, "ramp_lost", e.Name, 0, e.Id, new XZ(e.At.x, e.At.z), 0f, (float)seconds, 1);
                    }
                    continue;
                }
                e.At = e.Vehicle.GlobalPosition();
                if (!e.Driving)
                {
                    float distance = e.Carrier != null ? FastMath.Distance(e.At, e.Carrier.GlobalPosition()) : float.MaxValue;
                    if (e.Vehicle.enabled || e.Carrier == null || RampDelivery.DrivesOff(distance, e.Carrier.maxRadius, seconds))
                    {
                        if (e.Slide != null)
                        {
                            e.Slide.enabled = false; // else it drags along the ground
                        }
                        e.Vehicle.enabled = true;
                        e.Driving = true;
                        TraceLogistics(e.Hq, "ramp_drive", e.Name, 0, e.Id, new XZ(e.At.x, e.At.z), e.Carrier != null ? distance : 0f, (float)seconds, 1);
                    }
                }
                if (e.Driving && seconds >= RampWatchSeconds)
                {
                    RampExits.RemoveAt(i);
                    continue;
                }
                RampExits[i] = e;
            }
        }

        private static void ResetCargo()
        {
            RampExits.Clear();
            NavalCargo.Clear();
            StandingSince.Clear();
            Falling.Clear();
            CutOff.Clear();
            NoDropGround.Clear();
        }

        private static bool HasStood(Unit vehicle, double now)
        {
            uint id = vehicle.persistentID.Id;
            if (vehicle.speed >= StandingSpeed)
            {
                StandingSince.Remove(id);
                return false;
            }
            if (!StandingSince.TryGetValue(id, out double since))
            {
                StandingSince[id] = now;
                return false;
            }
            return now - since >= StandingSeconds;
        }

        private static bool TryGetTargetUnit(uint id, out Unit unit)
        {
            unit = null;
            return id != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out unit) && unit != null && !unit.disabled;
        }

        /// <summary>
        /// Drops the landing point of a supply helicopter when its vehicle has driven away, so that a new one is searched. False = it keeps driving
        /// away: another need, or home (<see cref="HeloTask.TargetMoved"/>).
        /// </summary>
        private static bool FollowSupply(Aircraft aircraft, HeloTask task)
        {
            if (task.Kind != LogisticsNeedKind.LandSupply || !task.HasTouchdown || task.FirstDropAt > 0.0 || task.UnloadHere
                || aircraft.radarAlt < 1.5f || !TryGetTargetUnit(task.TargetUnitId, out Unit vehicle))
            {
                return true;
            }
            float toLanding = FlatDistance(aircraft.GlobalPosition(), task.TouchdownPos);
            float moved = FlatDistance(vehicle.GlobalPosition(), task.TargetPos);
            switch (HeloApproach.Supply(toLanding, moved, task.LateFollows))
            {
                case SupplyStep.GiveUp:
                    task.TargetMoved = true;
                    return false;
                case SupplyStep.Follow:
                    if (toLanding <= HeloApproach.FollowFromMeters)
                    {
                        task.LateFollows++;
                    }
                    ReleaseDropZone(task);
                    task.HasTouchdown = false;
                    ResetApproach(task);
                    return true;
                default:
                    return true;
            }
        }

        private static float FlatDistance(GlobalPosition a, GlobalPosition b)
        {
            Vector3 d = a - b;
            d.y = 0f;
            return d.magnitude;
        }

        private static void ResetApproach(HeloTask task)
        {
            task.ApproachSince = 0.0;
            task.ApproachNearest = float.MaxValue;
            task.Overshoot = 0f;
            task.OverPointSince = 0.0;
            task.SinkMax = task.VortexMax = 0f;
        }

        /// <summary>Forgets the run and the approach of the need before.</summary>
        private static void ResetRun(HeloTask task)
        {
            task.RunActive = false;
            task.RunMissed = false;
            task.DropPlanned = false;
            task.HasLevel = task.LevelRun = false;
            task.HoverDrop = false;
            task.HoverSince = 0.0;
            task.LateFollows = 0;
            task.TargetMoved = false;
            ResetApproach(task);
        }

        /// <summary>Once a second on the way to a landing: how far it flew past the point, and for how long.</summary>
        public static void TrackApproach(Aircraft aircraft, HeloTask task, float distance)
        {
            double now = Time.timeSinceLevelLoad;
            if (task.ApproachSince <= 0.0)
            {
                if (distance > ApproachMeters)
                {
                    return;
                }
                task.ApproachSince = now;
            }
            task.ApproachNearest = Math.Min(task.ApproachNearest, distance);
            if (task.OverPointSince <= 0.0 && distance <= OverPointMeters)
            {
                task.OverPointSince = now;
                task.OverPointHeight = aircraft.GlobalPosition().y - task.TouchdownPos.y;
            }
            if (distance > task.ApproachNearest + 50f)
            {
                task.Overshoot = Math.Max(task.Overshoot, distance);
            }
            if (task.FirstDropAt > 0.0 && !task.ApproachTraced)
            {
                task.ApproachTraced = true;
                TraceLogistics(task.Hq, "helo_approach", task.Kind.ToString(), task.NeedId, aircraft.persistentID.Id,
                    new XZ(task.TouchdownPos.x, task.TouchdownPos.z), task.Overshoot, distance, (int)(now - task.ApproachSince));
                if (task.OverPointSince > 0.0)
                {
                    TraceLogistics(task.Hq, "helo_sink", "vortex " + task.VortexMax.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                        task.NeedId, aircraft.persistentID.Id, new XZ(task.TouchdownPos.x, task.TouchdownPos.z), task.OverPointHeight, task.SinkMax,
                        (int)(now - task.OverPointSince));
                }
            }
        }

        /// <summary>
        /// <c>drop_plan</c> (tracker #128): another heading than the direct one, <c>dist</c> = metres from the target to the drop point, <c>prio</c> =
        /// degrees turned; <c>none</c> = no ground near the target that vehicles could leave.
        /// </summary>
        public static void TraceDropPlan(Aircraft aircraft, HeloTask task, float turnedDegrees)
        {
            TraceLogistics(task.Hq, "drop_plan", task.DropPlanOk ? "turned" : "none", task.NeedId, aircraft.persistentID.Id,
                new XZ(task.DropPoint.x, task.DropPoint.z), FlatDistance(task.DropPoint, task.TargetPos), turnedDegrees, task.MissedPasses);
        }

        /// <summary>Places where no plane can drop its load, until the pause is over.</summary>
        private static readonly DeliveryFailures NoDropGround = new DeliveryFailures();

        public static void CloseDropGround(HeloTask task)
        {
            for (int i = 0; i < DeliveryFailures.Limit; i++)
            {
                NoDropGround.Lost(FactionName(task.Hq), task.AnchorKey, Time.timeSinceLevelLoad); // the next plane would find none either
            }
        }

        /// <summary>Vehicle that cannot drive to its place → where it stood then (tracker #128). It defends nothing there.</summary>
        private static readonly Dictionary<uint, GlobalPosition> CutOff = new Dictionary<uint, GlobalPosition>(8);
        private const float CutOffMeters = 150f;

        internal static bool HasWay(GlobalPosition from, GlobalPosition to) =>
            DropGround.IsReachable(CargoRun.GroundOrNull, new XZ(from.x, from.z), new XZ(to.x, to.z));

        /// <summary>It holds where it stands and does not count as a delivery.</summary>
        private static void MarkCutOff(GroundVehicle gv)
        {
            uint id = gv.persistentID.Id;
            gv.SetHoldPosition(true);
            CutOff[id] = gv.GlobalPosition();
            Garrison.Remove(id);
            if (LogisticsCatalog.RoleOf(gv.definition) == GroundRole.AirDefence)
            {
                Strays.Add(id);
            }
        }

        /// <summary>False again once it has moved on, by a player's order for example.</summary>
        private static bool IsCutOff(Unit unit)
        {
            uint id = unit.persistentID.Id;
            if (CutOff.Count == 0 || !CutOff.TryGetValue(id, out GlobalPosition at))
            {
                return false;
            }
            if (FlatDistance(unit.GlobalPosition(), at) <= CutOffMeters)
            {
                return true;
            }
            CutOff.Remove(id);
            return false;
        }

        /// <summary>A unit left an AI transport on parachutes.</summary>
        public static void RegisterFalling(Aircraft carrier, Unit cargo)
        {
            HeloTask task = TaskOf(carrier);
            if (task == null || cargo == null || cargo.disabled || !cargo.IsServer)
            {
                return;
            }
            Vector3 dir = carrier.rb != null ? carrier.rb.linearVelocity : carrier.transform.forward;
            dir.y = 0f;
            Falling[cargo.persistentID.Id] = new FallingCargo
            {
                Hq = task.Hq,
                NeedId = task.NeedId,
                CarrierId = carrier.persistentID.Id,
                TargetUnitId = task.TargetUnitId,
                Target = CargoRun.AimPoint(task),
                Slot = task.TargetPos,
                Dir = task.RunActive ? task.RunDir : dir.normalized,
                Detail = CargoDetail(cargo, task.OverWater ? "naval" : task.HoverDrop ? "hover" : task.IsPlane ? "plane" : "flyby"),
                Index = ++task.FallingCount,
            };
            if (task.OverWater)
            {
                NavalCargo[cargo.persistentID.Id] = Falling[cargo.persistentID.Id];
            }
        }

        /// <summary>
        /// A ship took naval supplies, or they are gone before one did (a pallet sinks at once): <c>dist</c> to the ship, <c>prio</c> = the part
        /// of it along the ship's course, positive = in front of it.
        /// </summary>
        public static void OnNavalCargo(Unit cargo, Unit ship, bool picked)
        {
            if (cargo == null || !NavalCargo.TryGetValue(cargo.persistentID.Id, out FallingCargo f))
            {
                return;
            }
            NavalCargo.Remove(cargo.persistentID.Id);
            if (ship == null)
            {
                TryGetTargetUnit(f.TargetUnitId, out ship);
            }
            TraceNaval(cargo, ship, in f, picked ? "naval_picked" : "naval_lost");
        }

        private static void TraceNaval(Unit cargo, Unit ship, in FallingCargo f, string action)
        {
            GlobalPosition at = cargo.GlobalPosition();
            Vector3 off = at - (ship != null ? ship.GlobalPosition() : f.Target);
            off.y = 0f;
            Vector3 bow = ship != null ? ship.transform.forward : f.Dir;
            bow.y = 0f;
            TraceLogistics(f.Hq, action, f.Detail, f.NeedId, f.CarrierId, new XZ(at.x, at.z), off.magnitude, Vector3.Dot(off, bow.normalized), f.Index);
        }

        private static string CargoDetail(Unit cargo, string way)
        {
            return (cargo is Container ? "container" : LogisticsCatalog.CanDrive(cargo.definition) ? "vehicle" : "static") + ":" + way + ":"
                + (cargo.definition != null ? cargo.definition.unitName : "?");
        }

        /// <summary>It stands on the ground: <c>dist</c> to the target, <c>prio</c> = the part of it along the flight path, positive = too far.</summary>
        public static void OnCargoLanded(Unit cargo)
        {
            if (cargo == null || !cargo.IsServer || !Falling.TryGetValue(cargo.persistentID.Id, out FallingCargo f))
            {
                return;
            }
            Falling.Remove(cargo.persistentID.Id);
            if (cargo.disabled)
            {
                return;
            }
            TraceLanded(cargo, f);
        }

        /// <summary>A container that came out over the ramp of a landed transport.</summary>
        public static void OnContainerUnloaded(Aircraft carrier, Container container)
        {
            HeloTask task = TaskOf(carrier);
            if (task == null)
            {
                return;
            }
            TraceLanded(container, new FallingCargo
            {
                Hq = task.Hq,
                NeedId = task.NeedId,
                CarrierId = carrier.persistentID.Id,
                TargetUnitId = task.TargetUnitId,
                Target = task.TargetPos,
                Slot = task.TargetPos,
                Dir = carrier.transform.forward,
                Detail = CargoDetail(container, "ramp"),
                Index = 1,
            });
        }

        private static void TraceLanded(Unit cargo, in FallingCargo f)
        {
            if (NavalCargo.ContainsKey(cargo.persistentID.Id))
            {
                TryGetTargetUnit(f.TargetUnitId, out Unit ship);
                TraceNaval(cargo, ship, in f, "cargo_landed");
                return;
            }
            GlobalPosition at = cargo.GlobalPosition();
            GlobalPosition target = TryGetTargetUnit(f.TargetUnitId, out Unit unit) ? unit.GlobalPosition() : f.Target;
            Vector3 off = at - target;
            off.y = 0f;
            float grade = DropGround.PathGrade(CargoRun.GroundOrNull, new XZ(at.x, at.z), new XZ(f.Slot.x, f.Slot.z));
            TraceLogistics(f.Hq, "cargo_landed", f.Detail, f.NeedId, f.CarrierId, new XZ(at.x, at.z), off.magnitude, Vector3.Dot(off, f.Dir), f.Index,
                grade: grade);
        }
    }
}

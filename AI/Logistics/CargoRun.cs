using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.AI.Brain;
using Nucleus.AI.Terrain;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Patches;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Logistics
{
    /// <summary>
    /// Parachute release of transports with a Nucleus task (CD1, CD2, CD4; tracker #82, #83): vanilla and the first version opened the ramp over
    /// the target and decided once a second, 117 m of flight. <see cref="Begin"/> at the run-in, <see cref="Step"/> every physics step.
    /// </summary>
    internal static class CargoRun
    {
        private const float FlyThroughMeters = 5000f;
        private const float MaxOffCourseDegrees = 25f;
        private const float MaxOffLineMeters = 200f;
        private const float LowerAfterFirstMeters = 30f;
        private const double FireRetrySeconds = 0.1;
        private const double DoorRepeatSeconds = 1.0;
        private const double EmergencyCheckSeconds = 0.25;
        /// <summary>Distance to the target at which the heading of the drop is chosen.</summary>
        private const float PlanMeters = 14000f;
        private const float MaxShiftMeters = 1500f;
        /// <summary>A container stays where it comes down.</summary>
        private const float MaxShiftContainerMeters = 300f;
        private const float CaptureRadiusUsed = 0.9f;
        private const float PlaneLeadInMeters = 5000f;
        private const float HeloLeadInMeters = 800f;
        private const float LookAheadMeters = 2000f;
        private const float TargetMovedMeters = 150f;

        private static readonly Func<double, double, float> Ground = TerrainMap.GroundAt;

        private static readonly AccessTools.FieldRef<UnitCargo, List<CarriedUnit>> CarriedUnitsRef
            = LogisticsDirector.SafeField<UnitCargo, List<CarriedUnit>>("carriedUnits");
        private static readonly List<CarriedUnit> OrderScratch = new List<CarriedUnit>(8);
        private static readonly List<bool> StaticScratch = new List<bool>(8);
        private static readonly Comparison<CarriedUnit> RearFirst =
            (a, b) => a.transform.localPosition.z.CompareTo(b.transform.localPosition.z);

        /// <summary>Which release brings cargo to the target that cannot drive; the middle one without such cargo.</summary>
        public static float AimIndex(Aircraft aircraft, out bool allDrive)
        {
            ReadOrder(aircraft);
            allDrive = !StaticScratch.Contains(true);
            return AirdropRun.AimIndex(StaticScratch);
        }

        /// <summary>One entry per release, true = something in it cannot drive. A station fires all of its bays at once, the rearmost unit of each.</summary>
        private static void ReadOrder(Aircraft aircraft)
        {
            StaticScratch.Clear();
            for (int s = 0; aircraft.weaponStations != null && s < aircraft.weaponStations.Count; s++)
            {
                WeaponStation ws = aircraft.weaponStations[s];
                if (ws == null || ws.Ammo <= 0 || ws.WeaponInfo == null || !ws.WeaponInfo.cargo || ws.Weapons == null)
                {
                    continue;
                }
                int first = StaticScratch.Count;
                for (int w = 0; w < ws.Weapons.Count; w++)
                {
                    if (!(ws.Weapons[w] is UnitCargo bay))
                    {
                        continue;
                    }
                    OrderScratch.Clear();
                    List<CarriedUnit> carried = CarriedUnitsRef != null ? CarriedUnitsRef(bay) : null;
                    int count = carried != null ? carried.Count : bay.GetAmmoLoaded();
                    if (carried != null)
                    {
                        OrderScratch.AddRange(carried);
                        OrderScratch.Sort(RearFirst);
                    }
                    for (int i = 0; i < count; i++)
                    {
                        if (first + i >= StaticScratch.Count)
                        {
                            StaticScratch.Add(false);
                        }
                        // Without the order of the units the middle of the string is the best guess.
                        StaticScratch[first + i] |= carried != null && !LogisticsCatalog.CanDrive(OrderScratch[i].GetDefinition());
                    }
                }
            }
            OrderScratch.Clear();
        }

        /// <summary>Shortest pickup range of the naval supplies aboard; that of a pallet while they are unknown.</summary>
        public static float NavalReach(Aircraft aircraft, LogisticsDirector.HeloTask task)
        {
            if (task.NavalReach > 0f)
            {
                return task.NavalReach;
            }
            float reach = 0f;
            for (int s = 0; CarriedUnitsRef != null && aircraft.weaponStations != null && s < aircraft.weaponStations.Count; s++)
            {
                List<Weapon> weapons = aircraft.weaponStations[s]?.Weapons;
                for (int w = 0; weapons != null && w < weapons.Count; w++)
                {
                    List<CarriedUnit> carried = weapons[w] is UnitCargo bay ? CarriedUnitsRef(bay) : null;
                    for (int c = 0; carried != null && c < carried.Count; c++)
                    {
                        UnitDefinition def = carried[c] != null ? carried[c].GetDefinition() : null;
                        if (def != null && def.unitPrefab != null && def.unitPrefab.TryGetComponent(out Rearmer rearmer) && rearmer.Naval
                            && rearmer.Range > 0f)
                        {
                            reach = reach > 0f ? Mathf.Min(reach, rearmer.Range) : rearmer.Range;
                        }
                    }
                }
            }
            task.NavalReach = reach;
            return reach > 0f ? reach : NavalDrop.PalletReachMeters;
        }

        /// <summary>Terrain heights for <see cref="DropGround"/>; null while there is no map.</summary>
        public static Func<double, double, float> GroundOrNull => TerrainMap.IsReady ? Ground : null;

        /// <summary>The point the string is dropped over: the target, or the good ground nearest to it (tracker #128).</summary>
        public static GlobalPosition AimPoint(LogisticsDirector.HeloTask task) =>
            task.DropPlanned && task.DropPlanOk && !task.OverWater && !task.HoverDrop ? task.DropPoint : task.TargetPos;

        /// <summary>
        /// Chooses over which point and on which heading the load goes out, so that all of it can drive to its places. Decided once near the target,
        /// again after a missed pass. False = there is no such ground.
        /// </summary>
        public static bool PlanDrop(Aircraft aircraft, LogisticsDirector.HeloTask task, float dropSpeed)
        {
            if (task.OverWater || task.RunActive)
            {
                return true;
            }
            if (task.DropPlanned && FlatDistance(task.TargetPos, task.DropFor) <= TargetMovedMeters)
            {
                return task.DropPlanOk;
            }
            task.DropPlanned = task.HasLevel = false;
            Vector3 to = task.TargetPos - aircraft.GlobalPosition();
            to.y = 0f;
            float distance = to.magnitude;
            if (distance > PlanMeters)
            {
                return true;
            }
            Vector3 dir = distance > 1f ? to / distance : aircraft.transform.forward;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward;
            float aim = AimIndex(aircraft, out bool allDrive);
            var target = new XZ(task.TargetPos.x, task.TargetPos.z);
            DropPlan plan = default;
            task.DropSpacing = AirdropRun.SpacingSeconds * dropSpeed;
            float maxShift = allDrive ? MaxShiftMeters : MaxShiftContainerMeters;
            if (task.CaptureKey != null)
            {
                // Only what stands within the capture radius takes the airbase (tracker #129).
                float room = LogisticsDirector.TryGetCaptureBase(task, out Airbase airbase)
                    ? airbase.SavedAirbase.CaptureRange * CaptureRadiusUsed - FlatDistance(airbase.center.GlobalPosition(), task.TargetPos) : -1f;
                maxShift = Mathf.Min(maxShift, room - DropGround.Reach(StaticScratch.Count, aim, task.DropSpacing));
            }
            task.DropPlanOk = maxShift >= 0f && DropGround.TryPlan(GroundOrNull, target, dir.x, dir.z, StaticScratch.Count, aim,
                task.DropSpacing, maxShift, out plan);
            task.DropPlanned = true;
            task.DropFor = task.TargetPos;
            task.DropLinedUp = false;
            task.DropTurned = task.DropPlanOk && plan.Turned;
            task.DropDir = task.DropPlanOk ? new Vector3((float)plan.DirX, 0f, (float)plan.DirZ) : dir;
            task.DropPoint = task.DropPlanOk && XZ.Distance(plan.Aim, target) > 1.0
                ? new GlobalPosition((float)plan.Aim.X, TerrainMap.GroundAt(plan.Aim.X, plan.Aim.Z), (float)plan.Aim.Z) : task.TargetPos;
            if (!task.DropPlanOk || task.DropTurned)
            {
                LogisticsDirector.TraceDropPlan(aircraft, task, Vector3.Angle(dir, task.DropDir));
            }
            return task.DropPlanOk;
        }

        /// <summary>
        /// On another heading than the direct one the aircraft first flies to the beginning of its line and then along it. True while
        /// <paramref name="destination"/> is on that way; <paramref name="toStart"/> = not on the line yet, so a safe route may lead there.
        /// </summary>
        public static bool LineUp(Aircraft aircraft, LogisticsDirector.HeloTask task, float runIn, out GlobalPosition destination, out bool toStart)
        {
            destination = default;
            toStart = false;
            if (!task.DropPlanned || !task.DropTurned || task.RunActive || task.OverWater)
            {
                return false;
            }
            GlobalPosition self = aircraft.GlobalPosition();
            GlobalPosition aim = task.DropPoint;
            var at = new XZ(self.x, self.z);
            var over = new XZ(aim.x, aim.z);
            if (!task.DropLinedUp)
            {
                XZ start = DropGround.RunStart(over, task.DropDir.x, task.DropDir.z, runIn + (task.IsPlane ? PlaneLeadInMeters : HeloLeadInMeters));
                float behind = Vector3.Dot(aim - self, task.DropDir);
                bool onLine = behind > runIn && DropGround.OffLine(at, over, task.DropDir.x, task.DropDir.z) <= MaxOffLineMeters
                    && Vector3.Angle(aircraft.transform.forward, task.DropDir) <= MaxOffCourseDegrees;
                if (!onLine && XZ.Distance(at, start) > (task.IsPlane ? 1500.0 : 400.0))
                {
                    toStart = true;
                    destination = new GlobalPosition((float)start.X, aim.y, (float)start.Z);
                    return true;
                }
                task.DropLinedUp = true;
            }
            destination = OnLine(self, task);
            return true;
        }

        private static GlobalPosition OnLine(GlobalPosition self, LogisticsDirector.HeloTask task)
        {
            GlobalPosition aim = task.DropPoint;
            XZ p = DropGround.OnLine(new XZ(self.x, self.z), new XZ(aim.x, aim.z), task.DropDir.x, task.DropDir.z, LookAheadMeters);
            return new GlobalPosition((float)p.X, aim.y, (float)p.Z);
        }

        private static float FlatDistance(GlobalPosition a, GlobalPosition b)
        {
            Vector3 d = a - b;
            d.y = 0f;
            return d.magnitude;
        }

        /// <summary>After a run without a drop, or with a part of the load still aboard: the next one is planned anew.</summary>
        public static void EndMissedRun(LogisticsDirector.HeloTask task)
        {
            task.RunActive = task.RunMissed = false;
            task.DropPlanned = task.HasLevel = false;
            task.FirstDropAt = 0.0; // the rest of a load gets its full time again
            task.MissedPasses++;
        }

        /// <summary>A pass that ends with units still aboard: how the aircraft flew then, for the trace.</summary>
        public static void NoteMiss(Aircraft aircraft, LogisticsDirector.HeloTask task)
        {
            Vector3 to = AimPoint(task) - aircraft.GlobalPosition();
            to.y = 0f;
            Vector3 velocity = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
            float along = Vector3.Dot(to, task.RunDir);
            task.MissRadarAlt = aircraft.radarAlt;
            task.MissSink = velocity.y;
            velocity.y = 0f;
            task.MissSpeed = velocity.magnitude;
            task.MissLate = -AirdropRun.ToRelease(along, task.MissSpeed, task.RunAim - task.RunDropped);
            task.MissOffLine = (to - task.RunDir * along).magnitude;
        }

        /// <summary>
        /// Chooses one height for the whole run over land (tracker #82) once the plane is near its beginning. True once it is
        /// known.
        /// </summary>
        public static bool PlanLevel(Aircraft aircraft, LogisticsDirector.HeloTask task, float runIn)
        {
            if (task.HasLevel)
            {
                return true;
            }
            if (task.OverWater || !TerrainMap.IsReady || !task.DropPlanned || (task.DropTurned && !task.DropLinedUp))
            {
                return false;
            }
            GlobalPosition aim = AimPoint(task);
            Vector3 to = aim - aircraft.GlobalPosition();
            to.y = 0f;
            float distance = to.magnitude;
            if (distance < 1f || (!task.RunActive && distance > runIn + AirdropRun.LevelLeadMeters))
            {
                return false;
            }
            Vector3 dir = task.DropTurned ? task.DropDir : task.RunActive ? task.RunDir : to / distance;
            float index = AimIndex(aircraft, out _);
            float after = Mathf.Max(0f, StaticScratch.Count - 1 - index) * task.DropSpacing;
            task.LevelAlt = AirdropRun.LevelAltitude(Ground, new XZ(aim.x, aim.z), dir.x, dir.z, distance, after);
            task.HasLevel = true;
            return true;
        }

        /// <summary>The height above the sea this plane holds on its run now, for <c>TerrainFollower</c>; NaN = it is on no such run.</summary>
        public static float LevelOf(Aircraft aircraft)
        {
            LogisticsDirector.HeloTask task = LogisticsConfig.On ? LogisticsDirector.TaskOf(aircraft) : null;
            return task != null && task.IsPlane && task.LevelRun && !task.Delivered ? task.LevelAlt : float.NaN;
        }

        /// <summary>Starts the run once the aircraft is close enough. True while it is on it.</summary>
        public static bool Begin(Aircraft aircraft, LogisticsDirector.HeloTask task, GlobalPosition target)
        {
            Vector3 to = target - aircraft.GlobalPosition();
            to.y = 0f;
            float distance = to.magnitude;
            if (task.RunActive)
            {
                // A ship may turn: the run follows its point until shortly before the release. An aircraft may start the run before it has turned in.
                if (AirdropRun.FollowsTarget(task.DropPlanned && task.DropTurned, task.RunMissed, task.FirstDropAt > 0.0, distance, aircraft.speed,
                    task.RunAim))
                {
                    task.RunDir = to / distance;
                }
                return true;
            }
            float aim = AimIndex(aircraft, out bool allDrive);
            if (distance > AirdropRun.RunInMeters(aircraft.speed, aim))
            {
                return false;
            }
            bool turned = !task.OverWater && task.DropPlanned && task.DropTurned;
            if (turned && !task.DropLinedUp)
            {
                return false;
            }
            Vector3 dir = turned ? task.DropDir : distance > 1f ? to / distance : aircraft.transform.forward;
            dir.y = 0f;
            if (!turned && !task.OverWater && task.DropPlanned && !DropGround.StringIsSafe(GroundOrNull, new XZ(target.x, target.z), dir.x, dir.z,
                StaticScratch.Count, aim, task.DropSpacing))
            {
                task.DropPlanned = false; // it did not arrive on the heading that was looked at
                return false;
            }
            dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward;
            float late = task.OverWater ? NavalDrop.LateMeters(NavalReach(aircraft, task))
                : AirdropRun.LateLimit(task.IsPlane, allDrive, task.MissedPasses >= LogisticsPlanner.MaxAirdropPasses - 1);
            if (task.IsPlane && !task.OverWater && AirdropRun.StartsTooLate(Vector3.Dot(to, dir), aircraft.speed, aim, late))
            {
                // Just taken off beside the target, for example: not a missed pass, it first needs room.
                task.GoingAround = true;
                Vector3 ahead = aircraft.transform.forward;
                ahead.y = 0f;
                task.GoAroundDir = ahead.sqrMagnitude > 0.01f ? ahead.normalized : dir;
                task.DropPlanned = task.HasLevel = false;
                return false;
            }
            task.RunActive = true;
            task.RunMissed = false;
            task.RunDir = dir;
            task.RunAim = aim;
            task.RunDropped = 0;
            task.RunBlock = null;
            task.RunLateMeters = late;
            return true;
        }

        /// <summary>A point far behind the target, so that the aircraft flies over it in a straight line.</summary>
        public static GlobalPosition FlyThrough(Aircraft aircraft, LogisticsDirector.HeloTask task, GlobalPosition target) =>
            !task.OverWater && task.DropPlanned && task.DropTurned ? OnLine(aircraft.GlobalPosition(), task) : target + task.RunDir * FlyThroughMeters;

        public static void Step(Aircraft aircraft, Pilot pilot, LogisticsDirector.HeloTask task, double now)
        {
            if (task.Delivered || (!task.RunActive && !task.HoverDrop) || task.RunMissed || aircraft.rb == null)
            {
                return;
            }
            WeaponStation station = LoadedStation(aircraft);
            if (station == null)
            {
                return;
            }
            Vector3 to = AimPoint(task) - aircraft.GlobalPosition();
            to.y = 0f;
            Vector3 velocity = aircraft.rb.linearVelocity;
            float vy = velocity.y;
            velocity.y = 0f;
            float speed = velocity.magnitude;
            bool started = task.FirstDropAt > 0.0;
            double sinceDrop = now - task.LastDropAt;
            float minAlt = LogisticsConfig.MinAirdropAltMeters != null ? LogisticsConfig.MinAirdropAltMeters.Value : 140f;
            minAlt = started ? minAlt - LowerAfterFirstMeters : minAlt;
            bool safe = LogisticsPlanner.CanSafelyAirdrop(aircraft.radarAlt, vy, minAlt, steep: task.IsPlane && !task.OverWater);

            if (task.HoverDrop)
            {
                StepHover(aircraft, pilot, task, station, to.magnitude, speed, safe && sinceDrop >= AirdropRun.SpacingSeconds, now);
                return;
            }

            float along = Vector3.Dot(to, task.RunDir);
            float offLine = (to - task.RunDir * along).magnitude;
            RunStep step = AirdropRun.Decide(along, speed, task.RunAim - task.RunDropped, started, sinceDrop, task.RunLateMeters);
            if (step == RunStep.Missed || (started && !task.OverWater && sinceDrop > AirdropRun.SpacingSeconds * 2f
                && AirdropRun.GivesUpRest(along, speed)))
            {
                task.RunMissed = true; // the check of the state, once a second, decides what comes next
                NoteMiss(aircraft, task);
                return;
            }
            if (step == RunStep.Wait)
            {
                return;
            }
            OpenDoors(aircraft, station, task, now);
            if (step != RunStep.Release)
            {
                return;
            }
            if (!safe)
            {
                task.RunBlock = LogisticsPlanner.CanSafelyAirdrop(aircraft.radarAlt, 0f, minAlt) ? "sink" : "low";
                return;
            }
            if (task.OverWater)
            {
                // What counts is where it comes down: a ship reaches only a few dozen metres.
                Vector3 off = to - velocity * (AirdropRun.DriftSeconds + AirdropRun.ExitSeconds);
                if (started || (off - task.RunDir * Vector3.Dot(off, task.RunDir)).magnitude <= NavalDrop.SideMeters(NavalReach(aircraft, task)))
                {
                    Fire(aircraft, pilot, station, task, now);
                }
                else
                {
                    task.RunBlock = "line";
                }
                return;
            }
            bool onLine = started || (Vector3.Angle(velocity, task.RunDir) <= MaxOffCourseDegrees
                && offLine <= MaxOffLineMeters);
            if (!onLine)
            {
                task.RunBlock = "line";
            }
            else if (!LogisticsDirector.IsDropCorridorDry(aircraft.GlobalPosition(), task.RunDir, AirdropRun.Lead(speed)))
            {
                task.RunBlock = "water";
            }
            else if (!ComesDownWell(aircraft, task, velocity, speed))
            {
                task.RunBlock = "terrain";
            }
            else
            {
                Fire(aircraft, pilot, station, task, now);
            }
        }

        /// <summary>True when a vehicle released now can drive from where it lands to the target (tracker #128).</summary>
        private static bool ComesDownWell(Aircraft aircraft, LogisticsDirector.HeloTask task, Vector3 velocity, float speed)
        {
            GlobalPosition self = aircraft.GlobalPosition();
            Vector3 way = velocity * (AirdropRun.Lead(speed) / Mathf.Max(1f, speed));
            GlobalPosition aim = AimPoint(task);
            return DropGround.IsReachable(GroundOrNull, new XZ(self.x + way.x, self.z + way.z), new XZ(aim.x, aim.z));
        }

        private static void StepHover(Aircraft aircraft, Pilot pilot, LogisticsDirector.HeloTask task, WeaponStation station, float distance,
            float speed, bool ready, double now)
        {
            if (distance > HeloApproach.HoverOffMeters)
            {
                task.HoverSince = 0.0;
                return;
            }
            if (task.HoverSince <= 0.0)
            {
                task.HoverSince = now;
            }
            OpenDoors(aircraft, station, task, now);
            if (ready && AirdropRun.HoverRelease(distance, speed, now - task.HoverSince))
            {
                Fire(aircraft, pilot, station, task, now);
            }
        }

        /// <summary>
        /// CD9 (tracker #156): lets the load go before the aircraft is lost. Every physics step in the transport states; the reason is looked up 4 times a second.
        /// </summary>
        public static void StepEmergency(BotState bot, Aircraft aircraft, Pilot pilot, LogisticsDirector.HeloTask task, float now)
        {
            if (bot == null || task.Delivered || task.Troops || aircraft.rb == null || !aircraft.IsServer || aircraft.Player != null
                || LogisticsConfig.EmergencyDrop == null || !LogisticsConfig.EmergencyDrop.Value || aircraft.HasEjected())
            {
                return;
            }
            if (now >= task.EmergencyCheckAt)
            {
                task.EmergencyCheckAt = now + EmergencyCheckSeconds;
                CheckEmergency(bot, aircraft, task, now);
            }
            if (task.Emergency == EmergencyCause.None)
            {
                return;
            }
            WeaponStation station = LoadedStation(aircraft);
            if (station == null)
            {
                return;
            }
            if (!CanReleaseNow(aircraft, task, out string block))
            {
                if (block != task.EmergencyBlock)
                {
                    TraceEmergency(bot, aircraft, task, "blocked", block);
                }
                task.EmergencyBlock = block;
            }
            else
            {
                task.EmergencyBlock = null;
                OpenDoors(aircraft, station, task, now);
                if (EmergencyDrop.Releases(task.Emergency, task.MissileSeconds))
                {
                    int dropped = Release(aircraft, pilot, station, task, now);
                    if (dropped > 0)
                    {
                        task.EmergencyUnits += dropped;
                        task.EmergencyDelivers = EmergencyDrop.Delivers(LandingToTarget(aircraft, task, out bool way), way);
                        TraceEmergency(bot, aircraft, task, "drop", null);
                    }
                }
            }
            if (task.CrewSince > 0.0 && CountUnits(aircraft, out _) > 0 && !CrewStays(aircraft, task, now))
            {
                // Vanilla looks again only every 5 s, and the ground is near.
                TraceEmergency(bot, aircraft, task, "eject", task.EmergencyBlock);
                task.CrewSince = 0.0;
                aircraft.StartEjectionSequence();
            }
        }

        private static void CheckEmergency(BotState bot, Aircraft aircraft, LogisticsDirector.HeloTask task, float now)
        {
            int aboard = CountUnits(aircraft, out int chutes);
            EmergencyCause cause = EmergencyCause.None;
            task.MissileSeconds = float.PositiveInfinity;
            if (aboard > 0)
            {
                var input = new EmergencyInput { Aboard = aboard, Chutes = chutes, Severe = DamageCheck.Severe(bot, now) };
                input.MissileSeconds = task.MissileSeconds = TransportDefence.MissileSeconds(aircraft);
                if (!input.Severe && input.MissileSeconds <= EmergencyDrop.DoorSeconds && !task.OverWater)
                {
                    input.TargetMeters = LandingToTarget(aircraft, task, out input.HasWay);
                }
                cause = EmergencyDrop.Cause(in input);
            }
            if (cause == task.Emergency)
            {
                return;
            }
            EmergencyCause before = task.Emergency;
            task.EmergencyBlock = null;
            if (cause != EmergencyCause.None)
            {
                task.Emergency = cause;
                TraceEmergency(bot, aircraft, task, "begin", null);
            }
            else
            {
                if (before == EmergencyCause.Missile && aboard > 0)
                {
                    TraceEmergency(bot, aircraft, task, "clear", null); // the rest of the load goes on
                }
                task.Emergency = cause;
            }
        }

        /// <summary>From where a unit released now comes down to the target, and whether it can drive there.</summary>
        private static float LandingToTarget(Aircraft aircraft, LogisticsDirector.HeloTask task, out bool hasWay)
        {
            GlobalPosition self = aircraft.GlobalPosition();
            Vector3 way = aircraft.rb.linearVelocity * (AirdropRun.DriftSeconds + AirdropRun.ExitSeconds);
            var landing = new XZ(self.x + way.x, self.z + way.z);
            var target = new XZ(task.TargetPos.x, task.TargetPos.z);
            float distance = (float)XZ.Distance(landing, target);
            hasWay = distance <= LogisticsPlanner.MaxPostDropDriveMeters && LogisticsDirector.HasDryPath(landing, target)
                && DropGround.IsReachable(GroundOrNull, landing, target);
            return distance;
        }

        private static bool CanReleaseNow(Aircraft aircraft, LogisticsDirector.HeloTask task, out string block)
        {
            Vector3 velocity = aircraft.rb.linearVelocity;
            float vy = velocity.y;
            velocity.y = 0f;
            // Supplies for a ship float.
            bool dry = task.OverWater || LogisticsDirector.IsDropCorridorDry(aircraft.GlobalPosition(), velocity, AirdropRun.Lead(velocity.magnitude));
            block = !dry ? "water" : EmergencyDrop.CanRelease(aircraft.radarAlt, vy, true) ? null : "low";
            return block == null;
        }

        /// <summary>Vanilla would eject the crew now: true = it stays, because units still come out.</summary>
        public static bool HoldCrew(BotState bot, Aircraft aircraft, LogisticsDirector.HeloTask task, float now)
        {
            if (task.EmergencyUnits > 0 && CountUnits(aircraft, out _) == 0 && now - task.LastDropAt < LogisticsDirector.LastUnitOutSeconds + 1.5)
            {
                return EmergencyDrop.CanRelease(aircraft.radarAlt, aircraft.rb.linearVelocity.y, true); // EndEmergency is about to send it home, where V60 decides
            }
            if (task.Emergency != EmergencyCause.Damage || !CrewStays(aircraft, task, now))
            {
                return false;
            }
            if (task.CrewSince <= 0.0)
            {
                task.CrewSince = now;
                TraceEmergency(bot, aircraft, task, "crew", null);
            }
            return true;
        }

        private static bool CrewStays(Aircraft aircraft, LogisticsDirector.HeloTask task, float now)
        {
            CountUnits(aircraft, out int chutes);
            return EmergencyDrop.CrewStays(chutes, CanReleaseNow(aircraft, task, out _), task.CrewSince > 0.0 ? now - task.CrewSince : 0.0);
        }

        /// <summary>
        /// Once a second, when the last unit left in an emergency: ends the task as soon as that unit is out and has its orders. True = the caller stops.
        /// </summary>
        public static bool EndEmergency(Aircraft aircraft, Pilot pilot, LogisticsDirector.HeloTask task, int cargoLeft, double now)
        {
            if (cargoLeft > 0 || task.EmergencyUnits == 0)
            {
                return false;
            }
            if (now - task.LastDropAt < LogisticsDirector.LastUnitOutSeconds)
            {
                return true;
            }
            TraceEmergency(BotRegistry.Get(aircraft), aircraft, task, "end", task.EmergencyDelivers ? "delivered" : "far");
            if (task.EmergencyDelivers)
            {
                LogisticsDirector.OnHeloCargoDeployed(aircraft, task, task.DroppedCount);
            }
            else
            {
                LogisticsDirector.AbortAirTask(aircraft, task, "emergency"); // opens the need again
            }
            pilot.SwitchState(task.IsPlane ? pilot.AILandingState : (PilotBaseState)pilot.AIHeloLandingState);
            return true;
        }

        private static void TraceEmergency(BotState bot, Aircraft aircraft, LogisticsDirector.HeloTask task, string action, string detail)
        {
            var e = TraceEvent.Of(Subsystem.Logistics, TraceKind.CargoEmergency);
            e.A = action;
            e.B = task.Emergency == EmergencyCause.Missile ? "missile" : "damage";
            e.C = detail;
            e.I0 = task.NeedId;
            e.I1 = CountUnits(aircraft, out int chutes);
            e.I2 = chutes;
            e.F0 = aircraft.radarAlt;
            e.F1 = aircraft.rb.linearVelocity.y;
            e.F2 = aircraft.speed;
            e.F3 = LandingToTarget(aircraft, task, out _);
            e.F4 = float.IsInfinity(task.MissileSeconds) ? float.NaN : task.MissileSeconds;
            e.F5 = aircraft.partDamageTracker != null ? aircraft.partDamageTracker.GetDetachedRatio() : 0f;
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>Units still aboard, and how many of them have a parachute.</summary>
        private static int CountUnits(Aircraft aircraft, out int chutes)
        {
            chutes = 0;
            int units = 0;
            for (int s = 0; CarriedUnitsRef != null && aircraft.weaponStations != null && s < aircraft.weaponStations.Count; s++)
            {
                WeaponStation ws = aircraft.weaponStations[s];
                for (int w = 0; ws != null && ws.Ammo > 0 && ws.Weapons != null && w < ws.Weapons.Count; w++)
                {
                    List<CarriedUnit> carried = ws.Weapons[w] is UnitCargo bay ? CarriedUnitsRef(bay) : null;
                    for (int c = 0; carried != null && c < carried.Count; c++)
                    {
                        UnitDefinition def = carried[c] != null ? carried[c].GetDefinition() : null;
                        units += def != null ? 1 : 0;
                        chutes += def != null && def.IsAirdroppable ? 1 : 0;
                    }
                }
            }
            return units;
        }

        /// <summary>Does nothing but open the doors while they are shut, and nothing while the last unit still slides out.</summary>
        private static void Fire(Aircraft aircraft, Pilot pilot, WeaponStation station, LogisticsDirector.HeloTask task, double now)
        {
            if (Release(aircraft, pilot, station, task, now) > 0 && task.FirstDropAt <= 0.0)
            {
                task.FirstDropAt = now;
            }
        }

        /// <summary>One release, also outside a run; returns the units that left.</summary>
        private static int Release(Aircraft aircraft, Pilot pilot, WeaponStation station, LogisticsDirector.HeloTask task, double now)
        {
            if (now - task.FireTriedAt < FireRetrySeconds)
            {
                return 0;
            }
            task.FireTriedAt = now;
            if (aircraft.weaponManager != null)
            {
                aircraft.weaponManager.currentWeaponStation = station;
            }
            int before = station.Ammo;
            pilot.Fire();
            int dropped = before - station.Ammo;
            if (dropped <= 0)
            {
                task.RunBlock = "doors";
                return 0;
            }
            task.LastDropAt = now;
            task.RunBlock = null; // from here on what holds the next unit
            task.DroppedCount += dropped;
            task.RunDropped++;
            if (pilot.flightInfo != null)
            {
                pilot.flightInfo.LastCargoDelivery = (float)now;
            }
            return dropped;
        }

        private static void OpenDoors(Aircraft aircraft, WeaponStation station, LogisticsDirector.HeloTask task, double now)
        {
            if (now - task.DoorsAt >= DoorRepeatSeconds)
            {
                task.DoorsAt = now;
                HeloTransportSearchPatch.PreOpenCargoBay(aircraft, station);
            }
        }

        public static int UnitsAboard(Aircraft aircraft)
        {
            int units = 0;
            for (int i = 0; aircraft.weaponStations != null && i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                units += ws != null && ws.WeaponInfo != null && ws.WeaponInfo.cargo ? Mathf.Max(0, ws.Ammo) : 0;
            }
            return units;
        }

        private static WeaponStation LoadedStation(Aircraft aircraft)
        {
            for (int i = 0; aircraft.weaponStations != null && i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws != null && ws.WeaponInfo != null && ws.WeaponInfo.cargo && ws.Ammo > 0)
                {
                    return ws;
                }
            }
            return null;
        }
    }
}

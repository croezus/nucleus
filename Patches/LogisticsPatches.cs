using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Nucleus.AI.Logistics;
using Nucleus.AI.Risk;
using Nucleus.AI.Terrain;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.Patches
{
    /// <summary>
    /// Initializes <c>targetAlt</c>, <c>targetDist</c>, and <c>destination</c> immediately on
    /// <c>AIHeloTransportState.EnterState</c> so vanilla <c>FixedUpdateState</c> does not fly a newly airborne
    /// helicopter into the ground at <c>targetAlt = 0</c> / <c>followTerrain = false</c> during the up-to-1 s gap
    /// before <c>pilot.On1sCheck</c> invokes <c>ChooseTransportMode</c> (Cold Front 20261219: 59 UH-90 Ibis stall ejects).
    /// </summary>
    [HarmonyPatch(typeof(AIHeloTransportState), nameof(AIHeloTransportState.EnterState))]
    internal static class HeloTransportEnterPatch
    {
        private static void Postfix(Aircraft ___aircraft, ref GlobalPosition ___destination,
            ref GlobalPosition ___transportPosition, ref float ___targetAlt, ref float ___targetDist, ref bool ___airdrop)
        {
            if (___aircraft == null || ___aircraft.disabled)
            {
                return;
            }
            try
            {
                float minAlt = ___aircraft.definition != null && ___aircraft.definition.aircraftParameters != null
                    ? ___aircraft.definition.aircraftParameters.minimumRadarAlt
                    : 40f;
                float safeCruiseAlt = Mathf.Max(minAlt, 90f);

                LogisticsDirector.HeloTask task = LogisticsConfig.On ? LogisticsDirector.TaskOf(___aircraft) : null;
                if (task != null && !task.Delivered)
                {
                    bool useAirdrop = LogisticsPlanner.ShouldHeloAirdrop(
                        task.Kind, task.OverWater, hotLz: false, LogisticsCatalog.CanAirdropAllCargo(___aircraft),
                        LogisticsCatalog.HasContainer(___aircraft));
                    GlobalPosition goal = useAirdrop || !task.HasTouchdown ? task.TargetPos : task.TouchdownPos;
                    Vector3 horiz = goal - ___aircraft.GlobalPosition();
                    horiz.y = 0f;
                    float dist = horiz.magnitude;
                    ___airdrop = useAirdrop;
                    ___transportPosition = task.TargetPos;
                    ___destination = dist > 50f
                        ? goal
                        : ___aircraft.GlobalPosition() + ___aircraft.transform.forward * 2000f;
                    ___targetDist = Mathf.Max(dist, 500f);
                    ___targetAlt = useAirdrop ? 200f : safeCruiseAlt;
                }
                else
                {
                    if (___targetAlt < minAlt)
                    {
                        ___targetAlt = safeCruiseAlt;
                    }
                    if (___targetDist < 200f)
                    {
                        ___targetDist = 5000f;
                    }
                    if (___destination == default)
                    {
                        ___destination = ___aircraft.GlobalPosition() + ___aircraft.transform.forward * 5000f;
                    }
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIHeloTransportState.EnterState.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>
    /// Guides Nucleus-directed transport helicopters (<c>AIHeloTransportState.ChooseTransportMode</c>, 1 Hz) to their
    /// assigned airbase repair, airbase AD, hold-position AD replacement, or Stratolance radar drop zone,
    /// manages landing and multi-unit <see cref="UnitCargo"/> unloading, and notifies <see cref="LogisticsDirector"/>
    /// once all cargo bays are empty and the ramp is clear.
    /// Never patches any struct methods (Mono JIT safety); updates the private <c>touchdownPlan</c> field via cached reflection.
    /// </summary>
    [HarmonyPatch(typeof(AIHeloTransportState), "ChooseTransportMode")]
    internal static class HeloTransportSearchPatch
    {
        private const double MaxDropWaitSeconds = 25.0;
        private const double PostLastDropRampClearSeconds = 3.0;
        /// <summary>From here vanilla keeps the destination it has, so a holding point would become the landing zone.</summary>
        private const float VanillaCommitMeters = 5000f;
        /// <summary>Closer than this vanilla flies the run-in of a parachute drop and releases it.</summary>
        private const float RunInMeters = 2600f;
        private const float AirdropAlt = 200f;

        private static readonly FieldInfo TouchdownPlanField = AccessTools.Field(typeof(AIHeloTransportState), "touchdownPlan");
        private static readonly Type TouchdownPlanType = TouchdownPlanField?.FieldType;
        private static readonly FieldInfo TpTouchdownPos = TouchdownPlanType != null ? AccessTools.Field(TouchdownPlanType, "touchdownPosition") : null;
        private static readonly FieldInfo TpTransportPos = TouchdownPlanType != null ? AccessTools.Field(TouchdownPlanType, "transportPosition") : null;
        private static readonly FieldInfo TpSlope = TouchdownPlanType != null ? AccessTools.Field(TouchdownPlanType, "slope") : null;

        private static readonly MethodInfo ManageLandingMethod = AccessTools.Method(typeof(AIHeloTransportState), "ManageLanding", new[] { typeof(float) });
        private static readonly MethodInfo DeployCargoMethod = AccessTools.Method(typeof(AIHeloTransportState), "DeployCargo");

        private static bool Prefix(AIHeloTransportState __instance, Aircraft ___aircraft, Pilot ___pilot,
            ref GlobalPosition ___destination, ref GlobalPosition ___transportPosition, ref float ___targetAlt,
            ref float ___targetDist, ref bool ___airdrop, ref string ___stateDisplayName, ref WeaponStation ___cargoWeaponStation,
            ref float ___stuckTimer)
        {
            SetOwnCourse(___aircraft != null ? BotRegistry.Get(___aircraft) : null, false); // decided anew at every check
            if (!LogisticsConfig.On || ___aircraft == null || ___pilot == null || ___aircraft.disabled)
            {
                return true;
            }
            try
            {
                LogisticsDirector.HeloTask task = LogisticsDirector.TaskOf(___aircraft);
                if (task == null && LogisticsDirector.IsHomeBound(___aircraft))
                {
                    ___pilot.SwitchState(___pilot.AIHeloLandingState); // no free pad sends it back here with its cargo
                    return false;
                }
                if (task != null && task.Troops)
                {
                    return FlyCapture(__instance, ___aircraft, ___pilot, task, ref ___destination, ref ___transportPosition, ref ___targetAlt,
                        ref ___targetDist, ref ___airdrop, ref ___stateDisplayName, ref ___stuckTimer);
                }
                if (task == null || task.Delivered)
                {
                    return true;
                }

                double now = Time.timeSinceLevelLoad;
                int remainingCargo = 0;
                WeaponStation activeStation = null;
                if (___aircraft.weaponStations != null)
                {
                    for (int i = 0; i < ___aircraft.weaponStations.Count; i++)
                    {
                        WeaponStation ws = ___aircraft.weaponStations[i];
                        if (ws == null || ws.WeaponInfo == null || !ws.WeaponInfo.cargo || ws.Ammo <= 0)
                        {
                            continue;
                        }
                        remainingCargo += ws.Ammo;
                        if (activeStation == null)
                        {
                            activeStation = ws;
                        }
                    }
                }

                if (CargoRun.EndEmergency(___aircraft, ___pilot, task, remainingCargo, now))
                {
                    return false;
                }
                float absVy = ___aircraft.rb != null ? Math.Abs(___aircraft.rb.linearVelocity.y) : 0f;
                bool settledOnGround = ___aircraft.radarAlt < 1.5f
                    || (___aircraft.radarAlt < 10f && ___aircraft.speed < 1.5f && absVy < 0.5f);

                // All cargo unloaded (or timed out): wait briefly for the last vehicle to clear the ramp, then take off.
                bool timedOut = task.FirstDropAt > 0.0 && now - task.FirstDropAt >= MaxDropWaitSeconds;
                if (remainingCargo == 0 || timedOut)
                {
                    if (task.LastDropAt > 0.0 && now - task.LastDropAt < PostLastDropRampClearSeconds
                        && now - task.FirstDropAt < MaxDropWaitSeconds + PostLastDropRampClearSeconds)
                    {
                        ___targetAlt = settledOnGround || ___aircraft.radarAlt < 12f ? -100f : AirdropAlt;
                        return false;
                    }
                    ReleaseHover(___aircraft, "delivered", 0f);
                    LogisticsDirector.OnHeloCargoDeployed(___aircraft, task, Math.Max(1, task.DroppedCount));
                    if (!settledOnGround && ___aircraft.radarAlt > 10f)
                    {
                        ___pilot.SwitchState(___pilot.AIHeloCombatState);
                    }
                    else
                    {
                        ___pilot.SwitchState(___pilot.AIHeloTakeoffState);
                    }
                    return false;
                }

                // The airbase was captured on the way: take the cargo to another need, or home.
                if (LogisticsDirector.IsTargetBaseLost(task) && !LogisticsDirector.TryRetask(___aircraft, task, "base_lost"))
                {
                    LogisticsDirector.AbortAirTask(___aircraft, task, "base_lost");
                    ___airdrop = false;
                    ___stateDisplayName = "Logistics Aborted (Base Lost)";
                    ___pilot.SwitchState(___pilot.AIHeloLandingState);
                    return false;
                }

                ___cargoWeaponStation = activeStation;
                if (___aircraft.weaponManager != null)
                {
                    ___aircraft.weaponManager.currentWeaponStation = activeStation;
                }
                if (___pilot.flightInfo != null)
                {
                    ___pilot.flightInfo.EnemyContact = true;
                }

                // Supplies for a ship fall on it or in front of its bow while it sails on (NS1, tracker #93); CargoRun.Step releases them.
                if (task.OverWater)
                {
                    if (!LogisticsDirector.TryResolveAirdropTarget(___aircraft, task, out GlobalPosition navalTarget, out _))
                    {
                        GiveUpShip(___aircraft, ___pilot, task, "ship_lost", ref ___airdrop, ref ___stateDisplayName);
                        return false;
                    }
                    Vector3 toShip = navalTarget - ___aircraft.GlobalPosition();
                    toShip.y = 0f;
                    float shipDist = toShip.magnitude;
                    ___targetDist = shipDist;
                    ___airdrop = true;
                    ___transportPosition = navalTarget;
                    ___targetAlt = AirdropAlt;
                    ___stateDisplayName = task.DisplayName + " (Airdrop)";
                    ReleaseHover(___aircraft, "airdrop", shipDist);
                    BotState nBot = BotRegistry.Get(___aircraft);
                    if (task.FirstDropAt <= 0.0 && AvoidHotZone(nBot, ___aircraft, ___pilot, task, navalTarget, shipDist, ref ___destination,
                        ref ___targetAlt, ref ___targetDist, ref ___stateDisplayName))
                    {
                        task.RunActive = task.GoingAround = false;
                        return false;
                    }
                    float navalRunIn = AirdropRun.RunInMeters(___aircraft.speed, CargoRun.AimIndex(___aircraft, out _));
                    task.GoingAround = task.GoingAround && NavalDrop.KeepsGoingAround(shipDist, navalRunIn);
                    if (!task.GoingAround && CargoRun.Begin(___aircraft, task, navalTarget))
                    {
                        ___destination = CargoRun.FlyThrough(___aircraft, task, navalTarget);
                        if (!task.RunMissed)
                        {
                            return false;
                        }
                        task.RunActive = task.RunMissed = false;
                        task.MissedPasses++;
                        LogisticsDirector.TraceMissedPass(___aircraft, task, shipDist);
                        if (task.MissedPasses >= LogisticsPlanner.MaxAirdropPasses)
                        {
                            GiveUpShip(___aircraft, ___pilot, task, "missed", ref ___airdrop, ref ___stateDisplayName);
                            return false;
                        }
                        task.GoingAround = true;
                        task.GoAroundDir = task.RunDir;
                    }
                    if (task.GoingAround)
                    {
                        ___destination = ___aircraft.GlobalPosition() + task.GoAroundDir * 5000f;
                        ___stateDisplayName = task.DisplayName + " (Going Around)";
                        return false;
                    }
                    float navalTerminal = Math.Max(RunInMeters, navalRunIn + 400f);
                    if (shipDist > navalTerminal && nBot != null && RiskConfig.RoutingOn
                        && RiskRoutes.Steer(nBot, ___aircraft, navalTarget, navalTerminal, "helo_naval_supply", out GlobalPosition nWp))
                    {
                        ___destination = nWp;
                        SetOwnCourse(nBot, true);
                    }
                    else
                    {
                        ___destination = navalTarget;
                    }
                    return false;
                }

                bool allChutes = LogisticsCatalog.CanAirdropAllCargo(___aircraft);
                bool noSiteDrop = false;
                bool canLand = LogisticsDirector.TryResolveHeloTouchdown(___aircraft, task, out GlobalPosition touchdown);
                if (!canLand)
                {
                    noSiteDrop = task.NoSite && allChutes;
                    touchdown = task.TargetPos;
                }
                if (!canLand && !noSiteDrop)
                {
                    string reason = task.TargetMoved ? "target_moved" : task.NoSite ? "no_lz" : "hot_lz";
                    ReleaseHover(___aircraft, reason, 0f);
                    if (LogisticsDirector.TryRetask(___aircraft, task, reason))
                    {
                        return false; // the next check, 1 s later, flies to the new need
                    }
                    LogisticsDirector.AbortAirTask(___aircraft, task, reason);
                    ___airdrop = false;
                    ___stateDisplayName = task.TargetMoved ? "Logistics Aborted (Target Moved)"
                        : task.NoSite ? "Logistics Aborted (No LZ)" : "Logistics Aborted (LZ Hot)";
                    ___pilot.SwitchState(___pilot.AIHeloLandingState);
                    return false;
                }

                Vector3 horiz = touchdown - ___aircraft.GlobalPosition();
                horiz.y = 0f;
                float destDist = horiz.magnitude;
                ___targetDist = destDist;

                // Vehicles for an airbase repair or into a hot landing zone go out on parachutes in flight; supplies are landed beside the
                // unit that needs them, or dropped from a hover over it when there is no flat ground (CD3, tracker #83).
                MissileWarning mw = ___aircraft.GetMissileWarningSystem();
                bool hotLz = mw != null && mw.knownMissiles != null && mw.knownMissiles.Count > 0 && destDist > 500f && destDist < 5000f;
                bool container = LogisticsCatalog.HasContainer(___aircraft);
                bool dropping = task.FirstDropAt > 0.0 && (task.RunActive || task.HoverDrop);
                bool useAirdrop = dropping || (!task.UnloadHere
                    && (noSiteDrop || LogisticsPlanner.ShouldHeloAirdrop(task.Kind, task.OverWater, hotLz, allChutes, container)));
                bool capture = task.CaptureKey != null && !noSiteDrop;
                if (task.GoingAround)
                {
                    Vector3 toTarget = task.TargetPos - ___aircraft.GlobalPosition();
                    toTarget.y = 0f;
                    task.GoingAround = useAirdrop && capture && NavalDrop.KeepsGoingAround(toTarget.magnitude,
                        AirdropRun.RunInMeters(___aircraft.speed, CargoRun.AimIndex(___aircraft, out _)));
                }
                if (useAirdrop && !dropping && capture && !task.GoingAround
                    && (!AirdropRun.CaptureFliesAgain(task.MissedPasses) || !CargoRun.PlanDrop(___aircraft, task, ___aircraft.speed)))
                {
                    useAirdrop = false; // the load would not come down within the capture radius: it lands beside the airbase (tracker #129)
                }
                bool hoverDrop = useAirdrop && (dropping ? task.HoverDrop : (noSiteDrop && container) || (task.MissedPasses > 0 && !capture));
                if (useAirdrop)
                {
                    if (hoverDrop && task.Kind == LogisticsNeedKind.LandSupply)
                    {
                        LogisticsDirector.TryResolveAirdropTarget(___aircraft, task, out _, out _); // stays over a vehicle that moves
                    }
                    // Beside a cliff or a pit it takes a heading on which every vehicle can drive off; without one it drops from a hover.
                    hoverDrop = hoverDrop || (!dropping && !task.GoingAround && !CargoRun.PlanDrop(___aircraft, task, ___aircraft.speed));
                    task.HoverDrop = hoverDrop;
                    horiz = CargoRun.AimPoint(task) - ___aircraft.GlobalPosition();
                    horiz.y = 0f;
                    destDist = horiz.magnitude;
                    ___targetDist = destDist;
                }
                task.HoverDrop = hoverDrop;
                if (!useAirdrop || hoverDrop)
                {
                    task.RunActive = false;
                }
                // Room to slow down before a landing, or to fly the straight run of a drop.
                float runIn = !useAirdrop || hoverDrop ? HeloApproach.MaxBrakeMeters
                    : Math.Max(RunInMeters, AirdropRun.RunInMeters(___aircraft.speed, CargoRun.AimIndex(___aircraft, out _)) + 400f);

                ___airdrop = useAirdrop;
                ___transportPosition = task.TargetPos;
                GlobalPosition rawGoal = useAirdrop ? CargoRun.AimPoint(task) : touchdown;
                BotState hBot = BotRegistry.Get(___aircraft);
                if (hBot != null && !dropping && !settledOnGround && ___aircraft.radarAlt > 12f
                    && AI.Brain.TransportDefence.TrySteerEvade(hBot, ___aircraft, isHelo: true, out GlobalPosition evadeDest, out float evadeAlt))
                {
                    ___destination = evadeDest;
                    ___targetAlt = evadeAlt;
                    ___stateDisplayName = task.DisplayName + " (Evading)";
                    SetOwnCourse(hBot, destDist > RunInMeters);
                    ReleaseHover(___aircraft, "evade", destDist);
                    task.RunActive = task.HoverDrop = task.GoingAround = false;
                    return false;
                }
                if (task.FirstDropAt <= 0.0 && !settledOnGround && AvoidHotZone(hBot, ___aircraft, ___pilot, task, rawGoal, destDist, ref ___destination,
                    ref ___targetAlt, ref ___targetDist, ref ___stateDisplayName))
                {
                    task.RunActive = task.HoverDrop = task.GoingAround = false;
                    return false;
                }
                if (task.GoingAround)
                {
                    ___destination = ___aircraft.GlobalPosition() + task.GoAroundDir * 5000f;
                    ___targetAlt = AirdropAlt;
                    ___stateDisplayName = task.DisplayName + " (Going Around)";
                    ReleaseHover(___aircraft, "airdrop", destDist);
                    return false;
                }
                bool liningUp = useAirdrop && !hoverDrop && CargoRun.LineUp(___aircraft, task, runIn, out rawGoal, out _);
                if (!liningUp && useAirdrop)
                {
                    rawGoal = CargoRun.AimPoint(task);
                }
                if ((liningUp || destDist > runIn) && hBot != null && RiskConfig.RoutingOn
                    && RiskRoutes.Steer(hBot, ___aircraft, rawGoal, runIn, "helo_logistics", out GlobalPosition hWp))
                {
                    ___destination = hWp;
                    SetOwnCourse(hBot, true);
                }
                else
                {
                    ___destination = rawGoal;
                }
                ___stateDisplayName = useAirdrop ? task.DisplayName + " (Airdrop)" : task.DisplayName;

                if (useAirdrop)
                {
                    ___targetAlt = AirdropAlt;
                    if (hoverDrop)
                    {
                        ___stateDisplayName = task.DisplayName + " (Hover Drop)";
                        ManageHover(___aircraft, task.TargetPos, destDist, ref task.HoverNearest, stay: true);
                        return false;
                    }
                    ReleaseHover(___aircraft, "airdrop", destDist);
                    if (CargoRun.Begin(___aircraft, task, CargoRun.AimPoint(task)))
                    {
                        ___destination = CargoRun.FlyThrough(___aircraft, task, CargoRun.AimPoint(task));
                        if (task.RunMissed)
                        {
                            // The next check turns it round for a drop from the hover; a capture flies another pass first (tracker #155).
                            CargoRun.EndMissedRun(task);
                            task.GoingAround = capture && AirdropRun.CaptureFliesAgain(task.MissedPasses);
                            task.GoAroundDir = task.RunDir;
                            LogisticsDirector.TraceMissedPass(___aircraft, task, destDist);
                        }
                    }
                    return false;
                }

                PlanApproach(__instance, ___aircraft, task, touchdown, destDist, ref ___targetAlt);

                if ((destDist < UnloadGate(task) || task.UnloadHere) && (___aircraft.radarAlt < 12f || settledOnGround))
                {
                    int before = activeStation.Ammo;
                    if (settledOnGround)
                    {
                        ___targetAlt = -100f;
                        if (task.FirstDropAt <= 0.0)
                        {
                            task.FirstDropAt = now;
                        }
                        if (DeployCargoMethod != null)
                        {
                            DeployCargoMethod.Invoke(__instance, null);
                        }
                        else
                        {
                            ___pilot.Fire();
                        }
                    }
                    else
                    {
                        // Pre-open bay doors / cargo ramp safely just before touchdown (never via Fire(), which drops cargo once doors open).
                        PreOpenCargoBay(___aircraft, activeStation);
                    }
                    if (activeStation.Ammo < before)
                    {
                        task.DroppedCount += before - activeStation.Ammo;
                        task.LastDropAt = now;
                    }
                }
                LogisticsDirector.TrackApproach(___aircraft, task, destDist);
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIHeloTransportState.ChooseTransportMode.Prefix", e, ___aircraft);
                return true;
            }
        }

        /// <summary>The ship is gone, or could not be hit: another one that needs the same supplies, or home.</summary>
        private static void GiveUpShip(Aircraft aircraft, Pilot pilot, LogisticsDirector.HeloTask task, string reason, ref bool airdrop,
            ref string stateDisplayName)
        {
            if (task.FirstDropAt <= 0.0 && LogisticsDirector.TryRetask(aircraft, task, reason))
            {
                return; // the next check, 1 s later, flies to the new need
            }
            LogisticsDirector.AbortAirTask(aircraft, task, reason);
            airdrop = false;
            stateDisplayName = "Naval Supply Aborted";
            pilot.SwitchState(pilot.AIHeloLandingState);
        }

        /// <summary>Tells the vanilla state where it lands (its ejection check measures from there) and sets the height for the distance.</summary>
        private static void PlanApproach(AIHeloTransportState state, Aircraft aircraft, LogisticsDirector.HeloTask task, GlobalPosition touchdown,
            float destDist, ref float targetAlt)
        {
            // Vanilla ejects the crew at once when it stands over 200 m from here; the 35 s limit stays.
            SetTouchdownPlan(state, task, aircraft.radarAlt < 5f && aircraft.speed < 1.5f ? aircraft.GlobalPosition() : touchdown);
            ManageHover(aircraft, touchdown, destDist, ref task.HoverNearest);

            // 0.22.9: explicitly manage cruise / approach / hover altitude since skipping vanilla ChooseTransportMode
            // otherwise leaves targetAlt at 0 m AGL, causing helos to descend into terrain right after takeoff.
            float minAlt = aircraft.definition != null && aircraft.definition.aircraftParameters != null
                ? aircraft.definition.aircraftParameters.minimumRadarAlt
                : 40f;
            float cruiseAlt = Mathf.Max(minAlt, 90f);
            float approachFloor = Mathf.Max(minAlt, 35f);
            if (destDist > 500f)
            {
                targetAlt = cruiseAlt;
            }
            else if (destDist > 200f)
            {
                float frac = Mathf.Clamp01((destDist - 200f) / 300f);
                float alt = Mathf.Lerp(approachFloor, cruiseAlt, frac);
                if (aircraft.speed > 25f)
                {
                    alt = Mathf.Max(alt, approachFloor);
                }
                targetAlt = alt;
            }
            else
            {
                targetAlt = approachFloor;
                ManageLandingMethod?.Invoke(state, new object[] { destDist });
                if (aircraft.speed > 25f)
                {
                    targetAlt = Mathf.Max(targetAlt, approachFloor);
                }
                else if (aircraft.speed > 12f)
                {
                    targetAlt = Mathf.Max(targetAlt, 15f);
                }
            }
        }

        /// <summary>
        /// Slows down in the hover from the braking distance on (CD5, tracker #82): it flew past the point at 75–95 m/s and turned back. Only over
        /// ground that is lower all the way, because the hover climbs at 4 m/s at most. Closer than <see cref="HeloApproach.HoverOnMeters"/> vanilla
        /// <c>ManageLanding</c> turns the hover on, except for a drop from the hover (<paramref name="stay"/>).
        /// </summary>
        /// <param name="nearest">Kept by the caller: nearest to the point since the hover is on, 0 = it is off.</param>
        internal static void ManageHover(Aircraft aircraft, GlobalPosition point, float distance, ref float nearest, bool stay = false)
        {
            bool on = aircraft.IsAutoHoverEnabled();
            bool allowed = HeloApproach.HoverAllowed(distance, on, aircraft.speed, aircraft.autopilot is AutopilotTiltwing, nearest);
            if (on && !allowed)
            {
                nearest = 0f;
                ReleaseHover(aircraft, "far", distance);
            }
            else if (on)
            {
                nearest = nearest > 0f ? Mathf.Min(nearest, distance) : distance;
            }
            else if (allowed && aircraft.radarAlt > MinBrakeAlt && (distance <= HeloApproach.HoverOnMeters
                ? stay
                : TerrainMap.IsReady && aircraft.GlobalPosition().y - HighestGround(aircraft.GlobalPosition(), point, distance) > BrakeClearance))
            {
                // The toggle starts from the present throttle, SetAutoHover from the one of the last hover. It also turns the flight assist off.
                aircraft.GetControlsFilter().ToggleAutoHover();
                aircraft.SetFlightAssistToDefault();
                nearest = distance;
                TraceFix(aircraft, "helo_brake", Mathf.RoundToInt(aircraft.speed) + "mps", distance);
            }
        }

        private const float MinBrakeAlt = 15f;
        private const float BrakeClearance = 30f;
        private const int GroundSamples = 8;

        /// <summary>Highest ground between the helicopter and <paramref name="reach"/> metres towards the point.</summary>
        internal static float HighestGround(GlobalPosition from, GlobalPosition to, float reach)
        {
            Vector3 dir = to - from;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 1f ? dir.normalized : Vector3.zero;
            float top = 0f;
            for (int i = 0; i <= GroundSamples; i++)
            {
                float d = reach * i / GroundSamples;
                top = Math.Max(top, TerrainMap.GroundAt(from.x + dir.x * d, from.z + dir.z * d));
            }
            return top;
        }

        /// <summary>Closer than this the normal landing unloads the cargo.</summary>
        internal static float UnloadGate(LogisticsDirector.HeloTask task) => task.Kind == LogisticsNeedKind.LandSupply ? 60f : 150f;

        /// <summary>Vanilla flies its landing descent wherever the helicopter is while the auto-hover is on.</summary>
        private static void ReleaseHover(Aircraft aircraft, string reason, float distance)
        {
            if (aircraft.IsAutoHoverEnabled())
            {
                aircraft.GetControlsFilter().SetAutoHover(enabled: false);
                TraceFix(aircraft, "helo_hover_off", reason, distance);
            }
        }

        internal static void TraceFix(Aircraft aircraft, string what, string reason, float distance)
        {
            var e = TraceEvent.Of(Subsystem.Logistics, TraceKind.Fix);
            e.A = what;
            e.B = reason + ":" + Mathf.RoundToInt(distance) + "m";
            TraceLog.Emit(ref e, BotRegistry.Get(aircraft));
        }

        /// <summary>Infantry: land near the centre of the airbase and stay until it is taken or the time is up.</summary>
        private static bool FlyCapture(AIHeloTransportState state, Aircraft aircraft, Pilot pilot, LogisticsDirector.HeloTask task,
            ref GlobalPosition destination, ref GlobalPosition transportPosition, ref float targetAlt, ref float targetDist, ref bool airdrop,
            ref string stateDisplayName, ref float stuckTimer)
        {
            airdrop = false;
            string end = null;
            GlobalPosition touchdown = default;
            if (task.Delivered)
            {
                end = "home";
            }
            else if (!LogisticsDirector.TryGetCaptureBase(task, out Airbase airbase))
            {
                end = "gone";
            }
            else if (airbase.CurrentHQ == task.Hq)
            {
                end = "captured";
            }
            else if (task.CaptureSince > 0.0 && Time.timeSinceLevelLoad - task.CaptureSince > CaptureMath.MaxHoldSeconds)
            {
                end = "timeout";
            }
            else if (!LogisticsDirector.TryResolveHeloTouchdown(aircraft, task, out touchdown))
            {
                end = "no_lz";
            }
            else if (aircraft.radarAlt < 1f && aircraft.speed < 2f
                && FastMath.InRange(aircraft.GlobalPosition(), airbase.center.GlobalPosition(), airbase.SavedAirbase.CaptureRange * 0.95f))
            {
                if (task.CaptureSince <= 0.0)
                {
                    LogisticsDirector.OnCaptureStarted(aircraft, task, airbase);
                }
                stuckTimer = 0f; // vanilla ejects the crew after 35 s on the ground
                destination = aircraft.GlobalPosition();
                transportPosition = task.TargetPos;
                targetDist = 0f;
                targetAlt = -100f;
                stateDisplayName = task.DisplayName + " (Holding)";
                SetTouchdownPlan(state, task, aircraft.GlobalPosition());
                return false;
            }
            if (end != null)
            {
                if (!task.Delivered)
                {
                    LogisticsDirector.OnCaptureEnded(aircraft, task, end);
                }
                stateDisplayName = "Infantry Returning";
                pilot.SwitchState(pilot.AIHeloLandingState);
                return false;
            }

            if (pilot.flightInfo != null)
            {
                pilot.flightInfo.EnemyContact = true;
            }
            Vector3 to = touchdown - aircraft.GlobalPosition();
            to.y = 0f;
            float distance = to.magnitude;
            targetDist = distance;
            transportPosition = task.TargetPos;
            stateDisplayName = task.DisplayName;
            BotState bot = BotRegistry.Get(aircraft);
            if (bot != null && aircraft.radarAlt > 12f
                && AI.Brain.TransportDefence.TrySteerEvade(bot, aircraft, isHelo: true, out GlobalPosition evadeDest, out float evadeAlt))
            {
                destination = evadeDest;
                targetAlt = evadeAlt;
                stateDisplayName = task.DisplayName + " (Evading)";
                ReleaseHover(aircraft, "evade", distance);
                return false;
            }
            if (AvoidHotZone(bot, aircraft, pilot, task, touchdown, distance, ref destination, ref targetAlt, ref targetDist, ref stateDisplayName))
            {
                return false;
            }
            destination = distance > HeloApproach.MaxBrakeMeters && bot != null && RiskConfig.RoutingOn
                && RiskRoutes.Steer(bot, aircraft, touchdown, HeloApproach.MaxBrakeMeters, "helo_capture", out GlobalPosition wp) ? wp : touchdown;
            PlanApproach(state, aircraft, task, touchdown, distance, ref targetAlt);
            return false;
        }

        /// <summary>
        /// The landing zone became dangerous on the way: waits at a safe point, and after <see cref="TransportRisk.GiveUpSeconds"/> takes the cargo to
        /// another need or home. <paramref name="task"/> null = vanilla chose the landing zone. True when it steered the helicopter.
        /// </summary>
        private static bool AvoidHotZone(BotState bot, Aircraft aircraft, Pilot pilot, LogisticsDirector.HeloTask task, GlobalPosition zone,
            float distance, ref GlobalPosition destination, ref float targetAlt, ref float targetDist, ref string stateDisplayName)
        {
            RiskGrid grid = bot != null && RiskConfig.RoutingOn ? RiskMap.GridOf(aircraft.NetworkHQ) : null;
            if (grid == null)
            {
                return false;
            }
            double now = Time.timeSinceLevelLoad;
            // This helicopter's own risk, as in SafeAnchor and Steer: the risk of the faction called zones hot that both found safe (tracker #146).
            float risk = grid.RiskAt(zone.x, zone.z, RiskBands.Low, RiskRoutes.MaskOf(bot));
            float adRisk = grid.RiskAt(zone.x, zone.z, RiskBands.Low, RiskRoutes.MaskOf(bot, ignoreAir: true));
            double held = now - bot.Route.LzHotSince;
            TransportStep step = TransportRisk.Decide(adRisk, risk, LogisticsDirector.TransportAlr(plane: false), distance, held);
            if (step == TransportStep.Continue)
            {
                if (!double.IsNaN(held))
                {
                    LogisticsDirector.TraceZone(aircraft, task, "lz_clear", zone, distance, adRisk, risk, held);
                }
                bot.Route.LzHotSince = double.NaN;
                return false;
            }
            if (step == TransportStep.GiveUp)
            {
                bot.Route.LzHotSince = double.NaN;
                if (task != null && task.Troops)
                {
                    LogisticsDirector.OnCaptureEnded(aircraft, task, "hot_lz");
                }
                else if (task == null)
                {
                    LogisticsDirector.SendHome(aircraft, "hot_lz");
                }
                else if (LogisticsDirector.TryRetask(aircraft, task, "hot_lz"))
                {
                    return true; // the next check, 1 s later, flies to the new need
                }
                else
                {
                    LogisticsDirector.AbortAirTask(aircraft, task, "hot_lz");
                }
                stateDisplayName = "Logistics Aborted (LZ Hot)";
                pilot.SwitchState(pilot.AIHeloLandingState);
                return true;
            }
            if (double.IsNaN(bot.Route.LzHotSince))
            {
                bot.Route.LzHotSince = now;
                LogisticsDirector.TraceZone(aircraft, task, "lz_hot", zone, distance, adRisk, risk, 0.0);
            }
            if (!RiskRoutes.SafeAnchor(bot, aircraft, zone, "helo_hot_lz", out GlobalPosition hold))
            {
                hold = aircraft.NetworkHQ.TryGetNearestAirbase(aircraft.transform.position, out Airbase home) && home.center != null
                    ? home.center.GlobalPosition()
                    : aircraft.GlobalPosition();
            }
            destination = RiskRoutes.Steer(bot, aircraft, hold, 2600f, "helo_hot_lz", out GlobalPosition wp) ? wp : hold;
            targetAlt = Mathf.Max(targetAlt, 90f);
            targetDist = Mathf.Max(targetDist, 2500f);
            stateDisplayName = "Holding (LZ Hot)";
            ReleaseHover(aircraft, "hot_lz", distance);
            SetOwnCourse(bot, true);
            return true;
        }

        /// <summary>True = the destination set now holds until the next check, see <see cref="HeloTransportOwnCoursePatch"/>.</summary>
        private static void SetOwnCourse(BotState bot, bool own)
        {
            if (bot != null)
            {
                bot.Route.OwnCourse = own;
            }
        }

        private static void SetTouchdownPlan(AIHeloTransportState state, LogisticsDirector.HeloTask task, GlobalPosition touchdown)
        {
            if (TouchdownPlanField == null)
            {
                return;
            }
            object boxed = TouchdownPlanField.GetValue(state);
            TpTouchdownPos?.SetValue(boxed, (GlobalPosition?)touchdown);
            TpTransportPos?.SetValue(boxed, (GlobalPosition?)task.TargetPos);
            TpSlope?.SetValue(boxed, 1f);
            TouchdownPlanField.SetValue(state, boxed);
        }

        // M4: guard vanilla and directed transport helicopters against high-speed low-altitude terrain descents (90-120 m/s),
        // apply missile evasion, hot-LZ standoff/RTB, and RiskMap routing to vanilla transport helicopter destinations.
        private static void Postfix(bool __runOriginal, Aircraft ___aircraft, Pilot ___pilot, ref float ___targetAlt, ref float ___targetDist, ref GlobalPosition ___destination,
            GlobalPosition ___transportPosition, bool ___airdrop, ref string ___stateDisplayName)
        {
            if (___aircraft == null || ___aircraft.disabled)
            {
                return;
            }
            if (___aircraft.rb != null)
            {
                if (___aircraft.speed > 75f && ___aircraft.radarAlt < 120f && ___aircraft.rb.linearVelocity.y < -8f)
                {
                    ___targetAlt = Mathf.Max(___targetAlt, 140f);
                }
                else if (___aircraft.speed > 25f && ___aircraft.radarAlt < 60f && ___aircraft.rb.linearVelocity.y < -2.5f)
                {
                    ___targetAlt = Mathf.Max(___targetAlt, 70f);
                }
            }
            if (!__runOriginal)
            {
                return; // the prefix steered it, or ended the task and changed the state
            }
            if (!LogisticsConfig.On || (LogisticsConfig.VanillaHeloRiskRouting != null && !LogisticsConfig.VanillaHeloRiskRouting.Value)
                || !RiskConfig.RoutingOn)
            {
                return;
            }
            try
            {
                if (LogisticsDirector.TaskOf(___aircraft) != null)
                {
                    return; // Nucleus task already routed in Prefix
                }
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot == null)
                {
                    return;
                }
                // Vanilla's destination can be a point 10 km ahead on the same heading, so the landing zone is read from its source.
                GlobalPosition zone = ___transportPosition != default ? ___transportPosition
                    : ___aircraft.NetworkHQ.TryGetAirbaseNeedingRepair(___aircraft.GlobalPosition(), out Airbase repair) && repair.center != null
                        ? repair.center.GlobalPosition()
                        : ___destination;
                Vector3 toZone = zone - ___aircraft.GlobalPosition();
                toZone.y = 0f;
                float zoneDist = toZone.magnitude;
                if (___aircraft.radarAlt > 12f
                    && AI.Brain.TransportDefence.TrySteerEvade(bot, ___aircraft, isHelo: true, out GlobalPosition evadeDest, out float evadeAlt))
                {
                    ___destination = evadeDest;
                    ___targetAlt = evadeAlt;
                    ___targetDist = Mathf.Max(___targetDist, 2500f);
                    SetOwnCourse(bot, zoneDist > RunInMeters);
                    return;
                }
                if (zoneDist <= VanillaCommitMeters)
                {
                    bot.Route.LzHotSince = double.NaN;
                    return; // vanilla flies the approach
                }
                if (___pilot == null || !(___pilot.currentState is AIHeloTransportState))
                {
                    return;
                }
                if (AvoidHotZone(bot, ___aircraft, ___pilot, null, zone, zoneDist, ref ___destination, ref ___targetAlt, ref ___targetDist,
                    ref ___stateDisplayName))
                {
                    return;
                }
                if (RiskRoutes.Steer(bot, ___aircraft, zone, VanillaCommitMeters, "vanilla_helo_transport", out GlobalPosition wp))
                {
                    ___destination = wp;
                    if (___airdrop)
                    {
                        ___targetAlt = Mathf.Max(___targetAlt, 200f); // as vanilla RunTransportMode, which does not run now
                    }
                    SetOwnCourse(bot, true);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIHeloTransportState.ChooseTransportMode.Postfix", e, ___aircraft);
            }
        }

        /// <summary>
        /// Opens cargo bay doors / ramp on <paramref name="station"/> without invoking <c>UnitCargo.Fire()</c>
        /// (which immediately calls <c>ServerCargoDrop()</c> once doors are open).
        /// </summary>
        internal static void PreOpenCargoBay(Aircraft aircraft, WeaponStation station)
        {
            if (aircraft == null || station == null || station.Weapons == null)
            {
                return;
            }
            for (int w = 0; w < station.Weapons.Count; w++)
            {
                if (station.Weapons[w] is UnitCargo uc)
                {
                    uc.SpringOpenBayDoors();
                    if (aircraft.IsServer)
                    {
                        aircraft.RpcSpringOpenBayDoors(station.Number, (byte)w);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Vanilla <c>RunTransportMode</c> writes the destination of parachute drops (vehicles, naval supply) every physics step and drops the cargo.
    /// It must not run while <see cref="HeloTransportSearchPatch"/> flies a risk route, evades a missile or holds off a hot landing zone, and
    /// never for a delivery with a Nucleus task.
    /// </summary>
    [HarmonyPatch(typeof(AIHeloTransportState), "RunTransportMode")]
    internal static class HeloTransportOwnCoursePatch
    {
        private static bool Prefix(Aircraft ___aircraft)
        {
            try
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot != null && bot.Route.OwnCourse)
                {
                    return false;
                }
                // It drops at its own moment and then goes to combat; ours go out in CargoRun.Step.
                LogisticsDirector.HeloTask task = LogisticsConfig.On ? LogisticsDirector.TaskOf(___aircraft) : null;
                return task == null || task.Delivered;
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIHeloTransportState.RunTransportMode.Prefix", e, ___aircraft);
                return true;
            }
        }
    }

    /// <summary>
    /// Universal safety guard on <c>AIHeloTransportState.DeployCargo</c> blocking AI helicopter drops inside the
    /// lethal 5–120 m AGL dead zone (above vanilla 5 m ramp-deploy ceiling, below safe parachute opening altitude)
    /// or during steep descents (<c>vy &lt; -12 m/s</c>). Protects both Nucleus-directed and vanilla AI helos.
    /// </summary>
    [HarmonyPatch(typeof(AIHeloTransportState), "DeployCargo")]
    internal static class HeloDeployCargoSafetyPatch
    {
        private static bool Prefix(Aircraft ___aircraft)
        {
            if (___aircraft == null || ___aircraft.disabled || ___aircraft.Player != null)
            {
                return true;
            }
            try
            {
                float alt = ___aircraft.radarAlt;
                if (LogisticsPlanner.IsInHeloDropDeadZone(alt))
                {
                    return false;
                }
                if (alt > 5f && ___aircraft.rb != null && ___aircraft.rb.linearVelocity.y < -12f)
                {
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIHeloTransportState.DeployCargo.Prefix", e, ___aircraft);
                return true;
            }
        }
    }

    /// <summary>
    /// Unloads transport helicopters directly on their spawn pad without taking off when tasked with a local
    /// own-airbase logistics delivery (<see cref="LogisticsDirector.HeloTask.DropOnSpawnPad"/>). Verifies rear ramp
    /// clearance via raycast (falling back to normal takeoff if backed against a hangar wall), ramp-deploys cargo
    /// at <c>radarAlt &lt;= 5 m</c>, and cleanly returns the empty aircraft to parked state.
    /// </summary>
    [HarmonyPatch(typeof(AIHeloTakeoffState), nameof(AIHeloTakeoffState.FixedUpdateState))]
    internal static class HeloTakeoffOwnBaseDropPatch
    {
        private const double PadDropTimeoutSeconds = 20.0;
        private const double PadRampClearSeconds = 3.0;
        private const float RearClearanceMeters = 14f;

        private static bool Prefix(Aircraft ___aircraft, Pilot ___pilot, ControlInputs ___controlInputs,
            ref float ___spawnTime, ref string ___stateDisplayName)
        {
            if (!LogisticsConfig.On || (LogisticsConfig.OwnAirbasePadDrop != null && !LogisticsConfig.OwnAirbasePadDrop.Value)
                || ___aircraft == null || ___pilot == null || ___aircraft.disabled || ___aircraft.Player != null)
            {
                return true;
            }
            try
            {
                if (___pilot.flightInfo != null && ___pilot.flightInfo.HasTakenOff)
                {
                    return true;
                }
                LogisticsDirector.HeloTask task = LogisticsDirector.TaskOf(___aircraft);
                if (task == null || !task.DropOnSpawnPad || task.Delivered)
                {
                    return true;
                }

                ___spawnTime += Time.fixedDeltaTime;
                if (___controlInputs != null)
                {
                    ___controlInputs.brake = 1f;
                    ___controlInputs.throttle = 0f;
                    ___controlInputs.pitch = 0f;
                    ___controlInputs.roll = 0f;
                    ___controlInputs.yaw = 0f;
                }

                // Wait briefly for spawn physics to settle on the pad before checking clearance and deploying.
                if (___spawnTime < 1.0f || ___aircraft.radarAlt >= 1.5f || ___aircraft.speed >= 2f)
                {
                    if (___spawnTime > 12.0f)
                    {
                        task.DropOnSpawnPad = false;
                        return true;
                    }
                    ___stateDisplayName = task.DisplayName + " (Pad Unload)";
                    return false;
                }

                if (!task.PadDropClearanceChecked)
                {
                    task.PadDropClearanceChecked = true;
                    Vector3 origin = ___aircraft.transform.position + Vector3.up * 1.5f;
                    if (Physics.Raycast(origin, -___aircraft.transform.forward, RearClearanceMeters, PhysicsLayers.StaticsMask))
                    {
                        // Backed against a hangar wall or obstacle: fall back to normal takeoff & delivery.
                        task.DropOnSpawnPad = false;
                        return true;
                    }
                }

                double now = Time.timeSinceLevelLoad;
                int remainingCargo = 0;
                WeaponStation activeStation = null;
                if (___aircraft.weaponStations != null)
                {
                    for (int i = 0; i < ___aircraft.weaponStations.Count; i++)
                    {
                        WeaponStation ws = ___aircraft.weaponStations[i];
                        if (ws == null || ws.WeaponInfo == null || !ws.WeaponInfo.cargo || ws.Ammo <= 0)
                        {
                            continue;
                        }
                        remainingCargo += ws.Ammo;
                        if (activeStation == null)
                        {
                            activeStation = ws;
                        }
                    }
                }

                bool timedOut = task.FirstDropAt > 0.0 && now - task.FirstDropAt >= PadDropTimeoutSeconds;
                if (remainingCargo == 0 || timedOut)
                {
                    if (task.LastDropAt > 0.0 && now - task.LastDropAt < PadRampClearSeconds
                        && now - task.FirstDropAt < PadDropTimeoutSeconds + PadRampClearSeconds)
                    {
                        ___stateDisplayName = task.DisplayName + " (Clearing Ramp)";
                        return false;
                    }
                    LogisticsDirector.OnHeloCargoDeployed(___aircraft, task, Math.Max(1, task.DroppedCount));
                    BotState bot = BotRegistry.Get(___aircraft);
                    if (bot != null)
                    {
                        bot.ParkedCleanly = true;
                    }
                    ___pilot.SwitchState(___pilot.parkedState);
                    ___aircraft.StartEjectionSequence();
                    return false;
                }

                ___stateDisplayName = task.DisplayName + " (Pad Unload)";
                if (now - task.LastPadDropAttemptAt >= 1.0 && activeStation != null && activeStation.Weapons != null)
                {
                    task.LastPadDropAttemptAt = now;
                    if (task.FirstDropAt <= 0.0)
                    {
                        task.FirstDropAt = now;
                    }
                    if (___aircraft.weaponManager != null)
                    {
                        ___aircraft.weaponManager.currentWeaponStation = activeStation;
                    }
                    for (int w = 0; w < activeStation.Weapons.Count; w++)
                    {
                        // Every loaded bay of the station, as vanilla WeaponStation.Fire does.
                        if (activeStation.Weapons[w] is UnitCargo uc && uc.GetAmmoLoaded() > 0)
                        {
                            uc.ServerCargoDrop();
                            task.LastDropAt = now;
                        }
                    }
                }
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIHeloTakeoffState.FixedUpdateState.Prefix", e, ___aircraft);
                return true;
            }
        }
    }

    /// <summary>
    /// 0.22.9 (C14): vanilla <c>AIHeloTakeoffState.Takeoff_OnTakeDamage</c> unconditionally calls
    /// <c>StartEjectionSequence()</c> on any <c>onApplyDamage</c> event before takeoff — even a 1 HP ramp scrape.
    /// Suppresses premature ejection on minor non-combat impact scrapes during an active own-airbase pad drop while
    /// preserving normal ejection on real combat hits or severe structural damage.
    /// </summary>
    [HarmonyPatch(typeof(AIHeloTakeoffState), "Takeoff_OnTakeDamage")]
    internal static class HeloTakeoffDamageGuardPatch
    {
        private static bool Prefix(Aircraft ___aircraft, Pilot ___pilot, UnitPart.OnApplyDamage __0)
        {
            if (!LogisticsConfig.On || ___aircraft == null || ___aircraft.Player != null
                || ___pilot == null || (___pilot.flightInfo != null && ___pilot.flightInfo.HasTakenOff))
            {
                return true;
            }
            try
            {
                LogisticsDirector.HeloTask task = LogisticsDirector.TaskOf(___aircraft);
                if (task == null)
                {
                    return true;
                }
                return !LogisticsPlanner.ShouldSuppressPadDropTakeoffEject(
                    task.DropOnSpawnPad,
                    task.Delivered,
                    __0.pierceDamage,
                    __0.blastDamage,
                    __0.fireDamage,
                    __0.detached,
                    __0.hitPoints);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIHeloTakeoffState.Takeoff_OnTakeDamage.Prefix", e, ___aircraft);
                return true;
            }
        }
    }

    /// <summary>
    /// Server-side 2 Hz datalink missile scan, countermeasures (ECM / pre-ramp IR flares), and stuck-on-pad recovery
    /// for transport helicopters (VL-49 Tarantula, UH-90 Ibis).
    /// </summary>
    [HarmonyPatch(typeof(AIHeloTransportState), nameof(AIHeloTransportState.FixedUpdateState))]
    internal static class HeloTransportFixedUpdatePatch
    {
        private const double GroundRecoveryCooldownSeconds = 8.0;

        private static void Postfix(AIHeloTransportState __instance, Aircraft ___aircraft, Pilot ___pilot)
        {
            if (___aircraft == null || ___aircraft.disabled)
            {
                return;
            }
            try
            {
                float now = Time.timeSinceLevelLoad;
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot != null)
                {
                    AI.Sensors.PreWarning.ScanDatalinkForBot(bot, now);
                    AI.Brain.TransportDefence.TickCountermeasures(bot, ___aircraft, now);
                }

                // An undelivered helicopter that came down short of its landing point: vanilla leaves it there until the crew ejects.
                LogisticsDirector.HeloTask task = LogisticsConfig.On ? LogisticsDirector.TaskOf(___aircraft) : null;
                if (task != null && ___pilot != null && ___pilot.currentState == __instance)
                {
                    CargoRun.StepEmergency(bot, ___aircraft, ___pilot, task, now); // CD9
                    CargoRun.Step(___aircraft, ___pilot, task, now);
                }
                if (task == null || ___pilot == null || task.Delivered || task.UnloadHere || task.FirstDropAt > 0.0
                    || task.CaptureSince > 0.0)
                {
                    return;
                }
                if (___aircraft.radarAlt >= 1.5f || ___aircraft.speed >= 1.5f)
                {
                    task.GroundedSince = 0.0;
                    return;
                }
                if (task.GroundedSince <= 0.0)
                {
                    task.GroundedSince = now;
                    return;
                }
                if (now - task.GroundedSince < HeloApproach.GroundedSeconds)
                {
                    return;
                }
                Vector3 toGoal = (task.HasTouchdown ? task.TouchdownPos : task.TargetPos) - ___aircraft.GlobalPosition();
                toGoal.y = 0f;
                float distance = toGoal.magnitude;
                GroundedStep step = HeloApproach.Grounded(now - task.GroundedSince, distance, HeloTransportSearchPatch.UnloadGate(task),
                    task.Kind == LogisticsNeedKind.LandSupply, task.GroundRecoveryCount);
                if (step == GroundedStep.Unload)
                {
                    task.UnloadHere = true;
                    HeloTransportSearchPatch.TraceFix(___aircraft, "helo_ground_unload", task.Kind.ToString(), distance);
                }
                else if (step == GroundedStep.Liftoff && now - task.LastGroundRecoveryAt >= GroundRecoveryCooldownSeconds)
                {
                    task.GroundRecoveryCount++;
                    task.LastGroundRecoveryAt = now;
                    task.GroundedSince = 0.0;
                    HeloTransportSearchPatch.TraceFix(___aircraft, "helo_ground_liftoff", task.Kind.ToString(), distance);
                    ___pilot.SwitchState(___pilot.AIHeloTakeoffState);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("AIHeloTransportState.FixedUpdateState.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>
    /// Vanilla <c>AIHeloTransportState</c> passes -100 m to the hover, so it sinks from the moment the auto-hover is on. A helicopter with a
    /// Nucleus task keeps its height until it is above the landing point (<see cref="HeloApproach.HoverHold"/>, tracker #80).
    /// </summary>
    [HarmonyPatch(typeof(Autopilot), nameof(Autopilot.Hover))]
    internal static class HeloHoverHeightPatch
    {
        private const float MinLookAhead = 300f;
        private const float LookAheadSeconds = 10f;

        private static void Prefix(Aircraft ___aircraft, GlobalPosition destination, ref float altitudeHold)
        {
            if (!LogisticsConfig.On || ___aircraft == null || ___aircraft.Player != null)
            {
                return;
            }
            try
            {
                LogisticsDirector.HeloTask task = LogisticsDirector.TaskOf(___aircraft);
                if (task == null || task.Delivered || ___aircraft.pilots == null || ___aircraft.pilots.Length == 0
                    || !(___aircraft.pilots[0]?.currentState is AIHeloTransportState))
                {
                    return;
                }
                Vector3 to = destination - ___aircraft.GlobalPosition();
                to.y = 0f;
                float distance = to.magnitude;
                float above = TerrainAbove(___aircraft, destination, distance);
                altitudeHold = task.HoverDrop
                    ? AirdropRun.HoverDropAltMeters + above
                    : HeloApproach.HoverHold(distance, ___aircraft.radarAlt,
                        task.UnloadHere || task.FirstDropAt > 0.0 || task.CaptureSince > 0.0, above);
                PlanSink(___aircraft, task, destination, altitudeHold);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Autopilot.Hover.Prefix", e, ___aircraft);
            }
        }

        /// <summary>How far the ground on the way rises above the landing point and above the ground below the helicopter, m.</summary>
        internal static float TerrainAbove(Aircraft aircraft, GlobalPosition destination, float distance)
        {
            if (distance <= HeloApproach.DescendMeters || !TerrainMap.IsReady)
            {
                return 0f;
            }
            GlobalPosition self = aircraft.GlobalPosition();
            float reach = Math.Min(distance, Math.Max(MinLookAhead, aircraft.speed * LookAheadSeconds));
            return Math.Max(0f, HeloTransportSearchPatch.HighestGround(self, destination, reach) - Math.Max(destination.y, self.y - aircraft.radarAlt));
        }

        private static void PlanSink(Aircraft aircraft, LogisticsDirector.HeloTask task, GlobalPosition destination, float altitudeHold)
        {
            GlobalPosition self = aircraft.GlobalPosition();
            if (task.Rotors == null)
            {
                task.Rotors = aircraft.GetComponentsInChildren<RotorShaft>();
            }
            float vortex = 0f;
            foreach (RotorShaft rotor in task.Rotors)
            {
                if (rotor != null)
                {
                    vortex = Math.Max(vortex, rotor.GetVRSFactor());
                }
            }
            // The flow RotorShaft uses, without the sink itself.
            Vector3 up = aircraft.transform.up;
            Vector3 flow = aircraft.rb.linearVelocity;
            flow.y = 0f;
            if (NetworkSceneSingleton<LevelInfo>.i != null)
            {
                flow += NetworkSceneSingleton<LevelInfo>.i.GetWind(self);
            }
            float axial = Vector3.Dot(flow, -up);
            // The height error as vanilla Hover computes it.
            float error = Math.Max(destination.y - self.y, -aircraft.radarAlt) + altitudeHold;
            task.Sink = HeloApproach.SinkRate(error, aircraft.radarAlt, axial, (flow + up * axial).magnitude, vortex);
            task.SinkAt = Time.fixedTime;
            task.SinkMax = Math.Max(task.SinkMax, -aircraft.rb.linearVelocity.y);
            task.VortexMax = Math.Max(task.VortexMax, vortex);
        }
    }

    /// <summary>
    /// The auto-hover turns the throttle into a vertical speed, and <c>Autopilot.Hover</c> never asks it for more than about 2.7 m/s down. In the
    /// step for which <see cref="HeloHoverHeightPatch"/> has planned a faster sink, it asks for that one (CD6, tracker #83).
    /// </summary>
    [HarmonyPatch]
    internal static class HeloHoverSinkPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(AccessTools.Inner(typeof(ControlsFilter), "AutoHover"), "Hover");

        private static void Prefix(ControlInputs inputs, Aircraft aircraft, bool ___Active, float ___hoverBaseThrottle, float ___climbSensitivity)
        {
            if (!___Active || !LogisticsConfig.On || aircraft == null || aircraft.Player != null || ___climbSensitivity <= 0f)
            {
                return;
            }
            try
            {
                LogisticsDirector.HeloTask task = LogisticsDirector.TaskOf(aircraft);
                if (task != null && task.Sink > 0f && task.SinkAt == Time.fixedTime)
                {
                    // Not limited to 0..1: the auto-hover only reads it as a rate and then writes its own throttle.
                    inputs.throttle = ___hoverBaseThrottle - task.Sink / ___climbSensitivity;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("ControlsFilter.AutoHover.Hover.Prefix", e, aircraft);
            }
        }
    }

    /// <summary>
    /// 0.35: records Nucleus-airdropped vehicles when they exit a transport aircraft on parachutes so
    /// <see cref="CargoDeploymentHoldPatch"/> can lock <c>holdPosition</c> or drive them to their exact tactical slot
    /// after <c>CargoDeploymentSystem.LandSequence</c> finishes.
    /// </summary>
    [HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.RpcAirdrop))]
    internal static class GroundVehicleAirdropPatch
    {
        private static void Postfix(GroundVehicle __instance, Unit ownerUnit)
        {
            if (!LogisticsConfig.On || __instance == null || __instance.disabled || !__instance.IsServer)
            {
                return;
            }
            try
            {
                if (ownerUnit is Aircraft aircraft && aircraft.Player == null)
                {
                    LogisticsDirector.RegisterAirdroppedUnit(aircraft, __instance);
                    LogisticsDirector.RegisterFalling(aircraft, __instance);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("GroundVehicle.RpcAirdrop.Postfix", e);
            }
        }
    }

    /// <summary>A ship took supplies, or they are gone unused: <c>naval_picked</c> / <c>naval_lost</c> in the trace (NS1, tracker #93).</summary>
    [HarmonyPatch(typeof(Rearmer), nameof(Rearmer.ProcessRearmRequest))]
    internal static class NavalPickupPatch
    {
        private static void Postfix(Rearmer __instance, Unit unitToRearm, bool __result)
        {
            if (!__result || __instance == null)
            {
                return;
            }
            try
            {
                LogisticsDirector.OnNavalCargo(__instance.attachedUnit, unitToRearm, picked: true);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Rearmer.ProcessRearmRequest.Postfix", e);
            }
        }
    }

    [HarmonyPatch(typeof(Container), nameof(Container.UnitDisabled))]
    internal static class NavalCargoLostPatch
    {
        private static void Postfix(Container __instance)
        {
            try
            {
                LogisticsDirector.OnNavalCargo(__instance, null, picked: false);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Container.UnitDisabled.Postfix", e);
            }
        }
    }

    /// <summary>Containers from AI transports, for <c>cargo_landed</c> in the trace (CD3, tracker #83).</summary>
    [HarmonyPatch(typeof(Container))]
    internal static class ContainerDeliveryPatch
    {
        [HarmonyPatch(nameof(Container.RpcAirdrop))]
        [HarmonyPostfix]
        private static void Airdropped(Container __instance, Unit parentUnit) => Report(__instance, parentUnit, falling: true);

        [HarmonyPatch(nameof(Container.DeployFromRamp))]
        [HarmonyPostfix]
        private static void Unloaded(Container __instance, Unit parentUnit) => Report(__instance, parentUnit, falling: false);

        private static void Report(Container container, Unit parent, bool falling)
        {
            if (!LogisticsConfig.On || container == null || container.disabled || !container.IsServer
                || !(parent is Aircraft aircraft) || aircraft.Player != null)
            {
                return;
            }
            try
            {
                if (falling)
                {
                    LogisticsDirector.RegisterFalling(aircraft, container);
                }
                else
                {
                    LogisticsDirector.OnContainerUnloaded(aircraft, container);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("Container.Delivery.Postfix", e);
            }
        }
    }

    /// <summary>Artillery drives off a taxiway or a runway before it fires (TX10, <see cref="ArtilleryParking"/>). Skipped, the attack is a finished task.</summary>
    [HarmonyPatch(typeof(MobileArtilleryAI), "Attack")]
    internal static class ArtilleryAttackPatch
    {
        private static bool Prefix(MobileArtilleryAI __instance, GroundVehicle ___vehicle)
        {
            try
            {
                return !ArtilleryParking.PutOffAttack(__instance, ___vehicle);
            }
            catch (Exception e)
            {
                PatchGuard.Report("MobileArtilleryAI.Attack.Prefix", e);
                return true;
            }
        }
    }

    /// <summary>
    /// Vanilla <c>GroundVehicle.DeployFromRamp</c> sets <c>holdPosition = false</c> for AI-dropped vehicles.
    /// For Nucleus deliveries (airbase repair Jackknives/HLT-CEV, airbase AD, hold-position AD replacement, and Stratolance HLT-R)
    /// as well as any AI-dropped repair vehicle, set <c>holdPosition = true</c> so vanilla ground AI
    /// does not send them driving toward enemy objectives. (<c>Repairer.SearchForRepair</c> still drives repair vehicles to damaged buildings.)
    /// </summary>
    [HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.DeployFromRamp))]
    internal static class CargoDeployFromRampPatch
    {
        private static readonly List<Collider> GvColliderScratch = new List<Collider>(16);
        private static readonly List<Collider> AcColliderScratch = new List<Collider>(32);

        /// <summary>The collider vanilla is about to switch on for the slide: the first one that is off.</summary>
        private static void Prefix(Collider[] ___colliders, out Collider __state)
        {
            __state = null;
            for (int i = 0; ___colliders != null && i < ___colliders.Length; i++)
            {
                if (___colliders[i] != null && !___colliders[i].enabled)
                {
                    __state = ___colliders[i];
                    return;
                }
            }
        }

        private static void Postfix(GroundVehicle __instance, Unit ownerUnit, Collider __state)
        {
            if (!LogisticsConfig.On || __instance == null || __instance.disabled || !__instance.IsServer)
            {
                return;
            }
            try
            {
                if (!(ownerUnit is Aircraft aircraft) || aircraft.Player != null)
                {
                    return;
                }
                // C14: CarriedUnit.Deploy() spawns ground ramp cargo at deployLength = 1 m (tangible when radarAlt <= 50 m),
                // leaving large vehicles (e.g. MSV R9 Stratolance Launcher) overlapping the Tarantula's rear cargo bay.
                // Ignoring collisions specifically between the deployed vehicle and its carrier aircraft prevents self-cargo
                // impact damage and shoving while keeping the vehicle fully tangible against terrain and other units.
                IgnoreRampExitCollisions(__instance, aircraft);
                LogisticsDirector.RegisterRampExit(aircraft, __instance, __state);

                LogisticsDirector.HeloTask task = LogisticsDirector.TaskOf(aircraft);
                GroundRole role = LogisticsCatalog.RoleOf(__instance.definition);
                if (task == null)
                {
                    AI.Hosting.FieldStolState.Park(aircraft, __instance);
                }
                if (task != null && task.DropOnSpawnPad)
                {
                    task.DroppedCount++;
                    task.LastDropAt = Time.timeSinceLevelLoad;
                }
                if ((task != null && task.HoldOnDrop) || role == GroundRole.Repair)
                {
                    __instance.SetHoldPosition(true);
                }
                if (task != null)
                {
                    LogisticsDirector.RegisterGarrison(task.Hq, task.Kind, task.AnchorKey, __instance);
                }
                if (task != null && task.Land)
                {
                    task.LastUnloadedId = LogisticsCatalog.IsMobile(__instance) ? __instance.persistentID.Id : 0;
                    task.LastDropAt = Time.timeSinceLevelLoad;
                    task.LastExitMeters = FastMath.Distance(__instance.GlobalPosition(), aircraft.GlobalPosition());
                    task.LastLength = __instance.definition != null ? __instance.definition.length : 0f;
                }
                if (task != null && ((task.DropOnSpawnPad && role != GroundRole.Repair) || task.Land))
                {
                    LogisticsDirector.RegisterPadDroppedRelocation(task, __instance);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("GroundVehicle.DeployFromRamp.Postfix", e);
            }
        }

        private static void IgnoreRampExitCollisions(GroundVehicle gv, Aircraft aircraft)
        {
            try
            {
                GvColliderScratch.Clear();
                AcColliderScratch.Clear();
                gv.GetComponentsInChildren(true, GvColliderScratch);
                aircraft.GetComponentsInChildren(true, AcColliderScratch);
                for (int i = 0; i < GvColliderScratch.Count; i++)
                {
                    Collider gc = GvColliderScratch[i];
                    if (gc == null || !gc.enabled || !gc.gameObject.activeInHierarchy)
                    {
                        continue;
                    }
                    for (int j = 0; j < AcColliderScratch.Count; j++)
                    {
                        Collider ac = AcColliderScratch[j];
                        if (ac == null || !ac.enabled || !ac.gameObject.activeInHierarchy)
                        {
                            continue;
                        }
                        Physics.IgnoreCollision(gc, ac, true);
                    }
                }
            }
            finally
            {
                GvColliderScratch.Clear();
                AcColliderScratch.Clear();
            }
        }
    }

    /// <summary>
    /// Vanilla <c>CargoDeploymentSystem.LandSequence</c> calls <c>SetHoldPosition(false)</c> 5 s after an airdropped
    /// vehicle touches down and then destroys the <see cref="CargoDeploymentSystem"/>. Delegates to
    /// <see cref="LogisticsDirector.OnAirdropLanded"/> so all Nucleus-dropped defensive units (SAMs, SPAAGs, HLT-R,
    /// repair vehicles) hold position or drive into their exact tactical slot, and assault armor rolls toward its objective.
    /// </summary>
    [HarmonyPatch(typeof(CargoDeploymentSystem), "OnDestroy")]
    internal static class CargoDeploymentHoldPatch
    {
        private static void Postfix(Unit ___attachedUnit)
        {
            if (!LogisticsConfig.On || ___attachedUnit == null)
            {
                return;
            }
            try
            {
                LogisticsDirector.OnCargoLanded(___attachedUnit);
                if (!(___attachedUnit is GroundVehicle gv) || gv.disabled || !gv.IsServer)
                {
                    return;
                }
                LogisticsDirector.OnAirdropLanded(gv);
            }
            catch (Exception e)
            {
                PatchGuard.Report("CargoDeploymentSystem.OnDestroy.Postfix", e);
            }
        }
    }

    /// <summary>
    /// When <c>FactionHQ.DeployVehicles</c> has RDR or AD vehicles in <c>VehicleSupply</c> above <c>reserveVehicles</c>
    /// and an unfilled ground logistics need exists, spawns them from the ready <see cref="VehicleDepot"/> closest to that need
    /// before vanilla spawns the rest.
    /// </summary>
    [HarmonyPatch(typeof(FactionHQ), "DeployVehicles")]
    internal static class DeployVehiclesDepotPatch
    {
        private static readonly List<VehicleDefinition> SpawnedScratch = new List<VehicleDefinition>(8);

        private static void Prefix(FactionHQ __instance)
        {
            if (!LogisticsConfig.On || !LogisticsConfig.DepotRouting.Value || __instance == null)
            {
                return;
            }
            try
            {
                SpawnedScratch.Clear();
                foreach (KeyValuePair<VehicleDefinition, FactionHQ.RuntimeSupply> kv in __instance.VehicleSupply)
                {
                    if (kv.Value.Count <= __instance.reserveVehicles || kv.Key == null)
                    {
                        continue;
                    }
                    if (LogisticsDirector.TryGetPreferredDepot(__instance, kv.Key, out VehicleDepot depot) && depot.TrySpawnVehicle(kv.Key))
                    {
                        SpawnedScratch.Add(kv.Key);
                    }
                }
                for (int i = 0; i < SpawnedScratch.Count; i++)
                {
                    __instance.ModifyUnitSupply(SpawnedScratch[i], -1);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("FactionHQ.DeployVehicles.Prefix", e);
            }
        }
    }
}

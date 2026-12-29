using System;
using System.Collections.Generic;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Logistics
{
    /// <summary>
    /// Server-side coordinator that temporarily orders depleted mobile ground vehicles (e.g. Boltstrike SAMs,
    /// SPAAGs, artillery, armor) to drive into range of a nearby friendly <see cref="Rearmer"/> (dropped munition
    /// container/pallet, airbase rearm point, or idle munition truck) using the built-in <see cref="UnitCommand"/>
    /// waypoint system, stop to rearm, and return to their original position.
    /// Strictly respects player commands and player-ordered hold-position flags.
    /// </summary>
    internal static class GroundRearmShuttle
    {
        private const double RearmWaitSeconds = 15.0;
        private const double MaxShuttleSeconds = 240.0;
        private const double MaxReturnSeconds = 150.0;
        private const float ArrivalToleranceMeters = 35f;

        private sealed class ShuttleTask
        {
            public FactionHQ Hq;
            public uint VehicleId;
            public uint RearmerUnitId;
            public GlobalPosition OriginPos;
            public GlobalPosition AmmoTargetPos;
            public float RearmerRange;
            public bool OriginalHoldPosition;
            public RearmShuttlePhase Phase;
            public double StartedAt;
            public double PhaseStartedAt;
            public GlobalPosition LastProgressPos;
            public double LastProgressAt;
        }

        private static readonly List<ShuttleTask> Active = new List<ShuttleTask>(16);
        private static readonly HashSet<uint> ActiveVehicleIds = new HashSet<uint>();

        /// <summary>Vehicle id → time its last shuttle got stuck or timed out.</summary>
        private static readonly Dictionary<uint, double> FailedAt = new Dictionary<uint, double>(8);

        public static void Reset()
        {
            FailedAt.Clear();
            Active.Clear();
            ActiveVehicleIds.Clear();
        }

        /// <summary>True while <paramref name="vehicleId"/> is actively executing a temporary rearm shuttle.</summary>
        public static bool IsShuttling(uint vehicleId)
        {
            return vehicleId != 0 && ActiveVehicleIds.Contains(vehicleId);
        }

        /// <summary>Number of active ground rearm shuttles for <paramref name="hq"/>.</summary>
        public static int ActiveCount(FactionHQ hq)
        {
            if (hq == null)
            {
                return 0;
            }
            int n = 0;
            for (int i = 0; i < Active.Count; i++)
            {
                if (Active[i].Hq == hq)
                {
                    n++;
                }
            }
            return n;
        }

        /// <summary>
        /// Advances active shuttles and assigns new shuttles for depleted mobile units near a live rearmer.
        /// Called from <see cref="LogisticsDirector"/> on its per-faction server tick.
        /// </summary>
        public static void TickFaction(FactionHQ hq, double now, HashSet<uint> assignedGroundIds, Func<XZ, XZ, bool> hasDryPath)
        {
            if (hq == null || !LogisticsConfig.On || (LogisticsConfig.RearmShuttle != null && !LogisticsConfig.RearmShuttle.Value))
            {
                return;
            }
            RearmMissionController rmc = hq.RearmMissionController;
            if (rmc == null)
            {
                return;
            }

            UpdateActive(hq, rmc, now);
            if (ImprovedAiCompat.OwnsGroundRearm)
            {
                return; // IA4: that mod drives vehicles to ammunition itself; a trip already begun ends normally
            }
            AssignNew(hq, rmc, now, assignedGroundIds, hasDryPath);
        }

        private static void UpdateActive(FactionHQ hq, RearmMissionController rmc, double now)
        {
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                ShuttleTask st = Active[i];
                if (st.Hq != hq)
                {
                    continue;
                }
                if (!UnitRegistry.TryGetUnit(new PersistentID { Id = st.VehicleId }, out Unit u)
                    || !(u is GroundVehicle gv) || gv.disabled || gv.NetworkHQ != hq)
                {
                    RemoveAt(i);
                    continue;
                }

                // Immediately yield if a player took command or toggled player hold-position.
                if (gv.GetHoldOrderedByPlayer() || (gv.UnitCommand != null && gv.UnitCommand.GetCommandCached().FromPlayer))
                {
                    TraceShuttle(hq, "rearm_shuttle_abort", "player_override", st.VehicleId, st.RearmerUnitId, gv.GlobalPosition(), 0f);
                    RemoveAt(i);
                    continue;
                }

                GlobalPosition curPos = gv.GlobalPosition();
                if (st.Phase == RearmShuttlePhase.GoingToAmmo || st.Phase == RearmShuttlePhase.Returning)
                {
                    float moved = FastMath.Distance(curPos, st.LastProgressPos);
                    if (moved >= RearmShuttlePolicy.DefaultStuckMoveMeters)
                    {
                        st.LastProgressPos = curPos;
                        st.LastProgressAt = now;
                    }
                }

                if (st.Phase == RearmShuttlePhase.GoingToAmmo)
                {
                    Rearmer rearmer = FindLiveRearmer(rmc, st.RearmerUnitId);
                    bool rearmerValid = rearmer != null && rearmer.Capacity > 0f;
                    bool timedOut = now - st.StartedAt >= MaxShuttleSeconds;
                    bool stuck = RearmShuttlePolicy.ShouldAbortForStuck(
                        FastMath.Distance(curPos, st.LastProgressPos),
                        now - st.LastProgressAt);

                    if (!gv.HasRequestedRearm || !rearmerValid || timedOut || stuck)
                    {
                        if (gv.HasRequestedRearm && rearmerValid)
                        {
                            FailedAt[st.VehicleId] = now; // stuck or out of time
                        }
                        BeginReturnOrFinish(i, st, gv, curPos, now,
                            !gv.HasRequestedRearm ? "already_rearmed" : !rearmerValid ? "rearmer_gone" : stuck ? "stuck_outbound" : "timeout");
                        continue;
                    }

                    GlobalPosition rearmerPos = rearmer.GetPosition();
                    float triggerRange = Mathf.Max(15f, rearmer.Range * 0.9f);
                    if (FastMath.InRange(curPos, rearmerPos, triggerRange))
                    {
                        gv.StopImmediately();
                        st.Phase = RearmShuttlePhase.Rearming;
                        st.PhaseStartedAt = now;
                        TraceShuttle(hq, "rearm_shuttle_rearm", gv.definition != null ? gv.definition.unitName : "vehicle",
                            st.VehicleId, st.RearmerUnitId, curPos, FastMath.Distance(curPos, rearmerPos));
                    }
                    else if (FastMath.OutOfRange(st.AmmoTargetPos, rearmerPos, Math.Max(20f, rearmer.Range * 0.8f)))
                    {
                        // Rearmer moved (e.g. munition truck repositioned): refresh stop point.
                        XZ stopXz = RearmShuttlePolicy.ComputeRearmStopPoint(
                            new XZ(curPos.x, curPos.z), new XZ(rearmerPos.x, rearmerPos.z), rearmer.Range);
                        st.AmmoTargetPos = new GlobalPosition((float)stopXz.X, rearmerPos.y, (float)stopXz.Z);
                        gv.UnitCommand?.SetDestination(st.AmmoTargetPos, playerCommand: false);
                    }
                }
                else if (st.Phase == RearmShuttlePhase.Rearming)
                {
                    // Ensure vehicle remains stationary (< 1 m/s) so RearmMissionController.TryGetRearmer succeeds.
                    if (gv.speed > 0.8f)
                    {
                        gv.StopImmediately();
                    }
                    Rearmer rearmer = FindLiveRearmer(rmc, st.RearmerUnitId);
                    bool rearmerValid = rearmer != null && rearmer.Capacity > 0f;
                    bool waitedEnough = now - st.PhaseStartedAt >= RearmWaitSeconds;
                    if (!gv.HasRequestedRearm || !rearmerValid || waitedEnough)
                    {
                        BeginReturnOrFinish(i, st, gv, curPos, now,
                            !gv.HasRequestedRearm ? "rearmed" : !rearmerValid ? "rearmer_depleted" : "wait_done");
                    }
                }
                else if (st.Phase == RearmShuttlePhase.Returning)
                {
                    float distHome = FastMath.Distance(curPos, st.OriginPos);
                    bool arrived = distHome <= ArrivalToleranceMeters;
                    bool timedOut = now - st.PhaseStartedAt >= MaxReturnSeconds;
                    bool stuck = RearmShuttlePolicy.ShouldAbortForStuck(
                        FastMath.Distance(curPos, st.LastProgressPos),
                        now - st.LastProgressAt);
                    if (arrived || timedOut || stuck)
                    {
                        if (!arrived)
                        {
                            FailedAt[st.VehicleId] = now;
                        }
                        gv.StopImmediately();
                        gv.SetHoldPosition(st.OriginalHoldPosition);
                        TraceShuttle(hq, "rearm_shuttle_done", arrived ? "returned" : stuck ? "return_stuck" : "return_timeout",
                            st.VehicleId, st.RearmerUnitId, curPos, distHome);
                        RemoveAt(i);
                    }
                }
            }
        }

        private static void BeginReturnOrFinish(int index, ShuttleTask st, GroundVehicle gv, GlobalPosition curPos, double now, string reason)
        {
            if (st.OriginalHoldPosition && FastMath.OutOfRange(curPos, st.OriginPos, ArrivalToleranceMeters))
            {
                st.Phase = RearmShuttlePhase.Returning;
                st.PhaseStartedAt = now;
                st.LastProgressPos = curPos;
                st.LastProgressAt = now;
                gv.SetHoldPosition(true);
                gv.UnitCommand?.SetDestination(st.OriginPos, playerCommand: false);
                TraceShuttle(st.Hq, "rearm_shuttle_return", reason, st.VehicleId, st.RearmerUnitId, st.OriginPos, FastMath.Distance(curPos, st.OriginPos));
            }
            else
            {
                gv.SetHoldPosition(st.OriginalHoldPosition);
                TraceShuttle(st.Hq, "rearm_shuttle_done", reason, st.VehicleId, st.RearmerUnitId, curPos, FastMath.Distance(curPos, st.OriginPos));
                RemoveAt(index);
            }
        }

        private static void AssignNew(FactionHQ hq, RearmMissionController rmc, double now,
            HashSet<uint> assignedGroundIds, Func<XZ, XZ, bool> hasDryPath)
        {
            if (rmc.UnitsNeedingRearm == null || rmc.UnitsNeedingRearm.Count == 0
                || rmc.Rearmers == null || rmc.Rearmers.Count == 0)
            {
                return;
            }
            float maxDist = LogisticsConfig.RearmShuttleMaxMeters != null ? LogisticsConfig.RearmShuttleMaxMeters.Value : 1200f;

            for (int i = 0; i < rmc.UnitsNeedingRearm.Count; i++)
            {
                Unit u = rmc.UnitsNeedingRearm[i];
                if (!(u is GroundVehicle gv) || gv.disabled || gv.NetworkHQ != hq || !gv.HasRequestedRearm)
                {
                    continue;
                }
                uint vid = gv.persistentID.Id;
                if (vid == 0 || ActiveVehicleIds.Contains(vid))
                {
                    continue;
                }
                if (FailedAt.TryGetValue(vid, out double failedAt))
                {
                    if (!RearmShuttlePolicy.CanRetry(failedAt, now))
                    {
                        continue;
                    }
                    FailedAt.Remove(vid);
                }
                bool alreadyAssigned = assignedGroundIds != null && assignedGroundIds.Contains(vid);
                bool playerCmd = gv.UnitCommand != null && gv.UnitCommand.GetCommandCached().FromPlayer;
                bool playerHold = gv.GetHoldOrderedByPlayer();
                GroundRole role = LogisticsCatalog.RoleOf(gv.definition);
                float missing = gv.GetAmmoValue().Missing;

                if (!RearmShuttlePolicy.IsEligibleForShuttle(
                    role,
                    LogisticsCatalog.IsMobile(gv),
                    gv.IsSlung(),
                    playerCmd,
                    playerHold,
                    alreadyAssigned,
                    missing))
                {
                    continue;
                }
                if (HasActiveRearmTruckMission(rmc, gv))
                {
                    continue;
                }

                GlobalPosition unitPos = gv.GlobalPosition();
                XZ unitXz = new XZ(unitPos.x, unitPos.z);

                // Find nearest eligible land rearmer within maxDist; skip if already inside a live rearmer's range.
                Rearmer bestRearmer = null;
                float bestDist = maxDist;
                bool alreadyInRange = false;
                for (int r = 0; r < rmc.Rearmers.Count; r++)
                {
                    Rearmer cand = rmc.Rearmers[r];
                    if (cand == null || cand.attachedUnit == null || cand.attachedUnit.disabled
                        || cand.attachedUnit == gv || cand.Capacity <= 0f || cand.Naval || cand.attachedUnit is Ship)
                    {
                        continue;
                    }
                    GlobalPosition rPos = cand.GetPosition();
                    float dist = FastMath.Distance(unitPos, rPos);
                    if (dist <= cand.Range * 0.95f)
                    {
                        alreadyInRange = true;
                        break;
                    }
                    if (dist < bestDist)
                    {
                        XZ rXz = new XZ(rPos.x, rPos.z);
                        if (hasDryPath == null || hasDryPath(unitXz, rXz))
                        {
                            bestDist = dist;
                            bestRearmer = cand;
                        }
                    }
                }
                if (alreadyInRange || bestRearmer == null)
                {
                    continue;
                }

                GlobalPosition bestRearmerPos = bestRearmer.GetPosition();
                XZ stopXz = RearmShuttlePolicy.ComputeRearmStopPoint(
                    unitXz, new XZ(bestRearmerPos.x, bestRearmerPos.z), bestRearmer.Range);
                GlobalPosition stopPos = new GlobalPosition((float)stopXz.X, bestRearmerPos.y, (float)stopXz.Z);
                bool origHold = gv.GetHoldPosition();

                // Lock holdPosition=true temporarily so GroundVehicle.CheckObstacles() does not override our waypoint
                // with an enemy objective while driving to the ammo box; restored upon completion.
                gv.SetHoldPosition(true);
                gv.UnitCommand?.SetDestination(stopPos, playerCommand: false);

                var task = new ShuttleTask
                {
                    Hq = hq,
                    VehicleId = vid,
                    RearmerUnitId = bestRearmer.attachedUnit.persistentID.Id,
                    OriginPos = unitPos,
                    AmmoTargetPos = stopPos,
                    RearmerRange = bestRearmer.Range,
                    OriginalHoldPosition = origHold,
                    Phase = RearmShuttlePhase.GoingToAmmo,
                    StartedAt = now,
                    PhaseStartedAt = now,
                    LastProgressPos = unitPos,
                    LastProgressAt = now,
                };
                Active.Add(task);
                ActiveVehicleIds.Add(vid);
                TraceShuttle(hq, "rearm_shuttle_start", gv.definition != null ? gv.definition.unitName : "vehicle",
                    vid, task.RearmerUnitId, bestRearmerPos, bestDist);
            }
        }

        private static Rearmer FindLiveRearmer(RearmMissionController rmc, uint rearmerUnitId)
        {
            if (rmc == null || rmc.Rearmers == null || rearmerUnitId == 0)
            {
                return null;
            }
            for (int i = 0; i < rmc.Rearmers.Count; i++)
            {
                Rearmer r = rmc.Rearmers[i];
                if (r != null && r.attachedUnit != null && !r.attachedUnit.disabled && r.attachedUnit.persistentID.Id == rearmerUnitId)
                {
                    return r;
                }
            }
            return null;
        }

        private static bool HasActiveRearmTruckMission(RearmMissionController rmc, Unit requester)
        {
            if (rmc.RearmersWithMissions == null)
            {
                return false;
            }
            for (int i = 0; i < rmc.RearmersWithMissions.Count; i++)
            {
                if (ReferenceEquals(rmc.RearmersWithMissions[i].RequesterUnit, requester))
                {
                    return true;
                }
            }
            return false;
        }

        private static void RemoveAt(int index)
        {
            uint id = Active[index].VehicleId;
            Active.RemoveAt(index);
            ActiveVehicleIds.Remove(id);
        }

        private static void TraceShuttle(FactionHQ hq, string action, string detail, uint vehicleId, uint rearmerId, GlobalPosition pos, float dist)
        {
            var e = TraceEvent.Of(Subsystem.Logistics, TraceKind.Logistics);
            e.Faction = hq != null && hq.faction != null ? hq.faction.factionName : "none";
            e.A = action;
            e.B = detail;
            e.I0 = (int)rearmerId;
            e.I1 = vehicleId;
            e.F0 = pos.x;
            e.F1 = pos.z;
            e.F2 = dist;
            TraceLog.Emit(ref e, null);
        }
    }
}

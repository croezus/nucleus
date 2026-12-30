using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.AI.Airfield;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Airfield;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Logistics
{
    /// <summary>
    /// Self-propelled artillery does not fire from a taxiway or a runway (TX10). Vanilla <c>MobileArtilleryAI</c> leaves the road near its goal
    /// and attacks from where it stops; at an airbase that was the taxiway, and no plane got past it for the rest of the match. Its attack is
    /// put off while it drives to a clear place; the vanilla driving state asks again every second.
    /// </summary>
    internal static class ArtilleryParking
    {
        private const int DrivingToDestination = 2; // MobileArtilleryAI.AIState
        private const float MaxSeconds = 60f;
        private const float RetrySeconds = 10f;
        /// <summary>After this a move that failed is forgotten: the vehicle has been elsewhere since.</summary>
        private const float ForgetSeconds = 600f;
        private const float MaxSlope = 15f;

        private sealed class Move
        {
            public float Since;
            public float OrderedAt;
            public bool GivenUp;
        }

        private static readonly System.Reflection.FieldInfo StateField = AccessTools.Field(typeof(MobileArtilleryAI), "currentState");
        private static readonly AccessTools.FieldRef<GroundVehicle, PathfindingAgent> PathfinderRef = SafePathfinder();
        private static readonly Dictionary<uint, Move> Moves = new Dictionary<uint, Move>(8);

        private static AccessTools.FieldRef<GroundVehicle, PathfindingAgent> SafePathfinder()
        {
            try
            {
                return AccessTools.FieldRefAccess<GroundVehicle, PathfindingAgent>("pathfinder");
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Core, "ArtilleryParking: GroundVehicle.pathfinder not found (" + e.GetType().Name + ").");
                return null;
            }
        }

        public static void Reset()
        {
            Moves.Clear();
        }

        /// <summary>True: do not attack from here, it is moving off a taxiway.</summary>
        public static bool PutOffAttack(MobileArtilleryAI ai, GroundVehicle vehicle)
        {
            if (!Taxiways.KeepClear || StateField == null || PathfinderRef == null
                || vehicle == null || vehicle.disabled || !vehicle.IsServer || vehicle.NetworkHQ == null || vehicle.UnitCommand == null
                || vehicle.GetHoldPosition() || vehicle.UnitCommand.GetCommandCached().FromPlayer
                || Convert.ToInt32(StateField.GetValue(ai)) != DrivingToDestination
                || !vehicle.NetworkHQ.AnyNearAirbase(vehicle.transform.position, out Airbase airbase) || airbase.AttachedAirbase)
            {
                return false;
            }
            uint id = vehicle.persistentID.Id;
            float now = Time.timeSinceLevelLoad;
            GlobalPosition at = vehicle.GlobalPosition();
            ParkingSpot spots = Taxiways.Of(airbase);
            Moves.TryGetValue(id, out Move move);
            if (move != null && now - move.Since > ForgetSeconds)
            {
                Moves.Remove(id);
                move = null;
            }
            if (spots.IsClear(at.x, at.z))
            {
                if (move != null)
                {
                    Moves.Remove(id);
                    Trace(vehicle, "artillery_parked", at, now - move.Since);
                }
                return false;
            }
            if (move != null)
            {
                if (move.GivenUp)
                {
                    return false;
                }
                if (now - move.Since > MaxSeconds)
                {
                    move.GivenUp = true;
                    Trace(vehicle, "artillery_no_spot", at, now - move.Since);
                    return false;
                }
                if (now - move.OrderedAt < RetrySeconds)
                {
                    return true; // it has just been sent off
                }
            }
            else
            {
                move = new Move { Since = now };
                Moves[id] = move;
            }
            if (!spots.TryFind(at.x, at.z, (x, z) => Usable(at, x, z, out _), out float sx, out float sz) || !Usable(at, sx, sz, out GlobalPosition spot))
            {
                move.GivenUp = true;
                Trace(vehicle, "artillery_no_spot", at, now - move.Since);
                return false;
            }
            move.OrderedAt = now;
            vehicle.UnitCommand.SetDestination(spot, playerCommand: false); // also starts a vehicle that stands still
            PathfinderRef(vehicle)?.Shortcut(spot);
            Trace(vehicle, "artillery_moves_off", spot, FastMath.Distance(at, spot));
            return true;
        }

        /// <summary>Level dry ground with nothing in the way.</summary>
        private static bool Usable(GlobalPosition from, float x, float z, out GlobalPosition ground)
        {
            ground = new GlobalPosition(x, from.y, z);
            Vector3 local = ground.ToLocalPosition();
            if (!Physics.Linecast(local + Vector3.up * 40f, local - Vector3.up * 40f, out RaycastHit hit, PhysicsLayers.StaticsMask)
                || hit.point.y < Datum.LocalSeaY + 1f || Vector3.Angle(hit.normal, Vector3.up) > MaxSlope)
            {
                return false;
            }
            ground = hit.point.ToGlobalPosition();
            return !Physics.Linecast(from.ToLocalPosition() + Vector3.up * 2f, hit.point + Vector3.up * 2f, PhysicsLayers.StaticsMask)
                && LogisticsDirector.HasWay(from, ground);
        }

        private static void Trace(GroundVehicle vehicle, string action, GlobalPosition pos, float dist)
        {
            FactionHQ hq = vehicle.NetworkHQ;
            var e = TraceEvent.Of(Subsystem.Logistics, TraceKind.Logistics);
            e.Faction = hq != null && hq.faction != null ? hq.faction.factionName : "none";
            e.A = action;
            e.B = vehicle.definition != null ? vehicle.definition.unitName : "vehicle";
            e.I1 = vehicle.persistentID.Id;
            e.F0 = pos.x;
            e.F1 = pos.z;
            e.F2 = dist;
            TraceLog.Emit(ref e, null);
        }
    }
}

using System;
using System.Collections.Generic;
using Nucleus.Core;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// Server-side, strictly read-only observer of live friendly human player aircraft per <see cref="FactionHQ"/>.
    /// Infers each player's current mission role from their airframe, live loadout/cargo, position, and velocity vector
    /// without ever registering players in <see cref="BotRegistry"/>, touching <see cref="Core.Diagnostics.PlayerTracker"/>,
    /// or modifying any player aircraft state.
    /// </summary>
    internal static class PlayerMissionObserver
    {
        internal sealed class FactionSnapshot
        {
            public FactionHQ Hq;
            public double UpdatedAt;
            public PlayerPresenceSummary Summary;
            public readonly List<PlayerObservation> Players = new List<PlayerObservation>(8);
        }

        private static readonly List<FactionSnapshot> Snapshots = new List<FactionSnapshot>(4);
        private static readonly FactionSnapshot EmptySnapshot = new FactionSnapshot();

        public static void Reset()
        {
            Snapshots.Clear();
        }

        public static FactionSnapshot SnapshotOf(FactionHQ hq)
        {
            if (hq == null)
            {
                return EmptySnapshot;
            }
            for (int i = 0; i < Snapshots.Count; i++)
            {
                if (ReferenceEquals(Snapshots[i].Hq, hq))
                {
                    return Snapshots[i];
                }
            }
            return EmptySnapshot;
        }

        private static FactionSnapshot GetOrCreate(FactionHQ hq)
        {
            for (int i = 0; i < Snapshots.Count; i++)
            {
                if (ReferenceEquals(Snapshots[i].Hq, hq))
                {
                    return Snapshots[i];
                }
            }
            var snap = new FactionSnapshot { Hq = hq };
            Snapshots.Add(snap);
            return snap;
        }

        /// <summary>
        /// Scans live human player aircraft belonging to <paramref name="hq"/> and updates the cached snapshot.
        /// Called once per <see cref="FactionDirector"/> tick on the server.
        /// </summary>
        public static PlayerPresenceSummary Observe(
            FactionHQ hq,
            IReadOnlyList<XZ> friendlyDefendPoints,
            XZ enemyFrontCenter,
            bool hasEnemyFront,
            double now)
        {
            if (hq == null)
            {
                return default;
            }
            FactionSnapshot snap = GetOrCreate(hq);
            snap.UpdatedAt = now;
            snap.Players.Clear();

            List<Aircraft> all = UnitRegistry.allAircraft;
            if (all != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    Aircraft ac = all[i];
                    if ((object)ac == null || ac == null || ac.disabled || ac.NetworkHQ != hq || ac.Player == null)
                    {
                        continue;
                    }
                    GlobalPosition gp = ac.GlobalPosition();
                    var pos = new XZ(gp.x, gp.z);
                    Vector3 vel = ac.rb != null ? ac.rb.linearVelocity : ac.transform.forward * ac.speed;
                    float vx = vel.x;
                    float vz = vel.z;
                    float horizSpeed = Mathf.Sqrt(vx * vx + vz * vz);

                    Capability cap = CapabilityReader.Of(ac);
                    bool hasCargo = SortieFactory.HasAircraftCargoOrTroops(ac);
                    AircraftDefinition def = ac.definition;
                    AirframeClass airCls = def != null ? SortieFactory.Classify(def) : AirframeClass.Plane;
                    bool isHelo = airCls == AirframeClass.CombatHelo
                        || airCls == AirframeClass.TransportHelo
                        || airCls == AirframeClass.DualRoleHelo;
                    AirframeKinematics kin = def != null ? AirframeCatalog.KinematicsOf(def) : default;
                    AircraftSubClass subClass = AircraftSubClassifier.Classify(
                        isHelo,
                        hasCargo,
                        in cap,
                        in kin);

                    bool hasDef = TryFindNearest(pos, friendlyDefendPoints, out XZ nearestDef);
                    PlayerMissionRole role = PlayerComplementPolicy.ClassifyRole(
                        subClass,
                        pos,
                        vx,
                        vz,
                        horizSpeed,
                        hasDef,
                        nearestDef,
                        hasEnemyFront,
                        enemyFrontCenter);

                    snap.Players.Add(new PlayerObservation
                    {
                        UnitId = ac.persistentID.Id,
                        SubClass = subClass,
                        Pos = pos,
                        VelX = vx,
                        VelZ = vz,
                        SpeedMps = horizSpeed,
                        HasAg = cap.AgStores > 0 || cap.GunshipCannonRange > 0f,
                        HasArm = cap.ArmStores > 0,
                        HasAa = cap.AaStores > 0,
                        HasJammer = cap.Jammer,
                        HasRadome = cap.Radome,
                        HasCargo = hasCargo,
                        Role = role,
                    });
                }
            }

            snap.Summary = PlayerPresenceSummary.Summarize(snap.Players);
            return snap.Summary;
        }

        /// <summary>
        /// True when a friendly human player in a matching role is actively flying toward <paramref name="targetPos"/>.
        /// Used for soft target / logistics de-confliction so AI picks uncovered objectives instead of racing players.
        /// </summary>
        public static bool IsPlayerHeadingToTarget(FactionHQ hq, XZ targetPos, bool logisticsOnly)
        {
            PlayerComplementTuning tuning = DirectorConfig.PlayerComplementTuning;
            if (!tuning.Enabled || tuning.Strength <= 0f)
            {
                return false;
            }
            if (logisticsOnly ? !tuning.DeconflictLogisticsNeeds : !tuning.DeconflictStrikeTargets)
            {
                return false;
            }
            FactionSnapshot snap = SnapshotOf(hq);
            if (snap.Players.Count == 0)
            {
                return false;
            }
            float maxDist = logisticsOnly
                ? PlayerComplementPolicy.LogisticsDeconflictRadiusMeters
                : PlayerComplementPolicy.StrikeDeconflictRadiusMeters;
            for (int i = 0; i < snap.Players.Count; i++)
            {
                PlayerObservation obs = snap.Players[i];
                bool roleMatches = logisticsOnly
                    ? obs.Role == PlayerMissionRole.Logistics
                    : (obs.Role == PlayerMissionRole.Strike || obs.Role == PlayerMissionRole.Sead);
                if (!roleMatches)
                {
                    continue;
                }
                if (PlayerComplementPolicy.IsHeadingToward(obs.Pos, obs.VelX, obs.VelZ, targetPos, maxDist))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool TryFindNearest(XZ pos, IReadOnlyList<XZ> points, out XZ nearest)
        {
            nearest = default;
            if (points == null || points.Count == 0)
            {
                return false;
            }
            double best = double.PositiveInfinity;
            for (int i = 0; i < points.Count; i++)
            {
                double d = XZ.Distance(pos, points[i]);
                if (d < best)
                {
                    best = d;
                    nearest = points[i];
                }
            }
            return !double.IsPositiveInfinity(best);
        }
    }
}

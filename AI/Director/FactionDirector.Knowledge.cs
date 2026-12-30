using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Collections;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Director
{
    internal static partial class FactionDirector
    {
        // ------------------------------------------------------------------ knowledge

        /// <summary>
        /// Enemy units the faction knows: in its vanilla tracking database (the risk
        /// map's rule). Ground units are priced for targeting; aircraft are kept for intercepts.
        /// </summary>
        private static void ReadKnowledge(DirectorState s, double now)
        {
            KnownGround.Clear();
            EnemyAir = s.EnemyAir;
            EnemyAwacs = s.EnemyAwacs;
            EnemyAir.Clear();
            EnemyAwacs.Clear();
            EnemyTbms.Clear();
            TbmCandidatesScratch.Clear();
            FriendlyHvts.Clear();
            FriendlyHvtPoints.Clear();
            FriendlyGround.Clear();
            FactionHQ hq = s.Hq;
            CollectFriendlyAssets(hq);
            PriorityTable table = DirectorTable.Table;
            string set = DirectorConfig.PrioritySet.Value;
            bool includeNukeCruise = DirectorConfig.InterceptNuclearCruise == null || DirectorConfig.InterceptNuclearCruise.Value;
            foreach (KeyValuePair<PersistentID, TrackingInfo> pair in hq.trackingDatabase)
            {
                TrackingInfo info = pair.Value;
                if (info == null || !info.TryGetUnit(out Unit unit) || unit == null || unit.disabled || unit.NetworkHQ == null
                    || unit.NetworkHQ == hq)
                {
                    continue;
                }
                GlobalPosition p = info.GetPosition();
                var xz = new XZ(p.x, p.z);
                if (unit is Missile msl)
                {
                    if (TargetGate.IsInterceptableTbm(msl, includeNukeCruise))
                    {
                        Vector3 mv = msl.rb != null ? msl.rb.linearVelocity : msl.transform.forward * msl.speed;
                        WeaponInfo mwi = msl.GetWeaponInfo();
                        bool isPiledriver = mwi != null && Pure.Brain.MissileIntercept.IsPiledriver(mwi.weaponName, mwi.shortName);
                        EnemyTbms.Add(new TbmContact
                        {
                            Id = pair.Key.Id,
                            Pos = xz,
                            Vel = new Pure.Brain.Vec3(mv.x, mv.y, mv.z),
                            IsStrategic = TargetGate.IsStrategicTbm(msl),
                            IsPiledriver = isPiledriver,
                        });
                    }
                    continue;
                }
                if (unit is Aircraft ac)
                {
                    Vector3 av = ac.rb != null ? ac.rb.linearVelocity : ac.transform.forward * ac.speed;
                    bool isAwacs = IsEnemyAwacs(ac);
                    bool isHeavy = IsHeavyOrBomberAirframe(ac);
                    float value = ac.definition != null ? ac.definition.value : 0f;
                    EnemyAir.Add(new InterceptCandidate
                    {
                        Id = pair.Key.Id,
                        Pos = xz,
                        VelX = av.x,
                        VelZ = av.z,
                        Altitude = p.y,
                        TrackAge = Time.timeSinceLevelLoad - info.lastSpottedTime,
                        IsHeavyOrBomber = isHeavy,
                        IsAwacs = isAwacs,
                        Hvt = EnemyHvtKind(ac, isAwacs, value),
                        Value = value,
                    });
                    if (isAwacs)
                    {
                        EnemyAwacs.Add(new KeyValuePair<uint, XZ>(pair.Key.Id, xz));
                    }
                    continue;
                }
                TargetClass cls = ClassOf(unit);
                UnitDefinition def = unit.definition;
                KnownGround[pair.Key.Id] = new Known
                {
                    Unit = unit,
                    Pos = xz,
                    Class = cls,
                    Priority = table.Of(set, cls, def != null ? def.jsonKey : null, def != null ? def.unitName : null),
                };
            }
        }

        /// <summary>True for a tracked enemy aircraft carrying a radome mount or operating an active omni-directional long-range airborne radar.</summary>
        private static bool IsEnemyAwacs(Aircraft ac)
        {
            if (ac == null || ac.disabled)
            {
                return false;
            }
            if (CapabilityReader.Of(ac).Radome)
            {
                return true;
            }
            if (ac.radar is Radar r && r.activated)
            {
                RadarParams rp = r.RadarParameters;
                float cone = Brain.BrainAccess.RadarCone(ac);
                bool omni = cone <= 0f || cone >= 150f;
                if (omni && rp.maxRange >= 60000f)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>By the type alone: what an enemy carries is not known.</summary>
        private static HvtKind EnemyHvtKind(Aircraft ac, bool isAwacs, float value)
        {
            if (ac.definition == null)
            {
                return isAwacs ? HvtKind.Awacs : HvtKind.None;
            }
            AirframeClass cls = SortieFactory.Classify(ac.definition);
            bool transport = cls == AirframeClass.TransportHelo || cls == AirframeClass.DualRoleHelo
                || cls == AirframeClass.TransportPlane || cls == AirframeClass.DualRolePlane;
            bool known = AirframeCatalog.TryGet(ac.definition, out RoleWeights rw);
            return HvtPolicy.ClassifyEnemy(isAwacs, transport, value, known, rw.Interceptor, DirectorConfig.HvtMinValue.Value);
        }

        /// <summary>Observable airframe-level check (no hidden bay inspection): strategic bombers and Mercator-class heavy support planes.</summary>
        private static bool IsHeavyOrBomberAirframe(Aircraft ac)
        {
            if (ac == null || ac.definition == null)
            {
                return false;
            }
            AirframeClass cls = SortieFactory.Classify(ac.definition);
            if (cls == AirframeClass.DualRolePlane || cls == AirframeClass.TransportPlane)
            {
                return true;
            }
            return AirframeCatalog.TryGet(ac.definition, out RoleWeights rw) && rw.StrategicBomber >= 0.45f;
        }

        /// <summary>0.22.9: true for aircraft spawn structures (revetments, helipads, hardened shelters, hangars) via Hangar component.</summary>
        internal static bool IsAircraftSpawnBuilding(Unit unit)
        {
            if (!(unit is Building b))
            {
                return false;
            }
            UnitDefinition def = b.definition;
            if (def != null && AircraftSpawnCache.TryGetValue(def, out bool cached))
            {
                return cached;
            }
            bool isSpawn = b.TryGetComponent<Hangar>(out _) || b.GetComponentInChildren<Hangar>(true) != null;
            if (def != null)
            {
                AircraftSpawnCache[def] = isSpawn;
            }
            return isSpawn;
        }

        private static TargetClass ClassOf(Unit unit)
        {
            UnitDefinition def = unit.definition;
            if (def != null && def.typeIdentity.strategic > 0f)
            {
                return TargetClass.Strategic;
            }
            if (AirDefenceTypes.Of(unit).Length > 0)
            {
                return TargetClass.AirDefence;
            }
            if (unit is Ship)
            {
                return TargetClass.Ship;
            }
            if (def != null && def.typeIdentity.radar > 0f && (unit.weaponStations == null || unit.weaponStations.Count == 0))
            {
                return TargetClass.Radar;
            }
            if (IsAircraftSpawnBuilding(unit))
            {
                return TargetClass.AircraftSpawn;
            }
            if (unit is GroundVehicle)
            {
                return TargetClass.Vehicle;
            }
            if (unit is Building)
            {
                return TargetClass.Building;
            }
            return TargetClass.Other;
        }

        /// <summary>0.22.4: collects own active airbases, factories/ships (HVTs), and ground units for CAS &amp; CAP proximity urgency.</summary>
        private static void CollectFriendlyAssets(FactionHQ hq)
        {
            foreach (Airbase ab in hq.GetAirbases())
            {
                if (ab == null || ab.disabled || ab.center == null)
                {
                    continue;
                }
                GlobalPosition p = ab.center.GlobalPosition();
                FriendlyHvts.Add(new XZ(p.x, p.z));
                FriendlyHvtPoints.Add(new HvtPoint(new XZ(p.x, p.z), DefenceZonePlanner.AssetImportance(true, TargetClass.Strategic)));
            }
            List<Unit> units = UnitRegistry.allUnits;
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || u.disabled || u.NetworkHQ != hq || u is Aircraft || u is Missile)
                {
                    continue;
                }
                GlobalPosition p = u.GlobalPosition();
                var xz = new XZ(p.x, p.z);
                bool hvt = u is Ship || (u.definition != null && u.definition.typeIdentity.strategic > 0f)
                    || IsAircraftSpawnBuilding(u);
                if (hvt)
                {
                    FriendlyHvts.Add(xz);
                    FriendlyHvtPoints.Add(new HvtPoint(xz, DefenceZonePlanner.AssetImportance(false, TargetClass.Strategic)));
                }
                else
                {
                    FriendlyGround.Add(xz);
                }
            }
        }

        private static double MinDistTo(XZ pos, List<XZ> points)
        {
            double best = double.PositiveInfinity;
            for (int i = 0; i < points.Count; i++)
            {
                double d = XZ.Distance(pos, points[i]);
                if (d < best)
                {
                    best = d;
                }
            }
            return best;
        }

        private const float CaptureDefenderBonus = 15f;
        private const double CaptureDefenderRadius = 5000.0;

        private static float GroundProximityBonus(XZ pos)
        {
            float bonus = ProximityUrgency.GroundBonus(MinDistTo(pos, FriendlyHvts), MinDistTo(pos, FriendlyGround));
            if (CaptureAirbases.Count > 0 && MinDistTo(pos, CaptureAirbases) <= CaptureDefenderRadius)
            {
                bonus += CaptureDefenderBonus;
            }
            return bonus;
        }
    }
}

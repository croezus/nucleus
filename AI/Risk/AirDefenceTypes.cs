using System.Collections.Generic;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Risk;

namespace Nucleus.AI.Risk
{
    /// <summary>One air-defence weapon of a unit type: what the risk map stamps for it.</summary>
    internal readonly struct AdStation
    {
        public readonly ThreatClass Class;
        public readonly float Range;
        public readonly float MinAltitude;
        public readonly float MaxAltitude;
        public readonly string Weapon;

        public AdStation(ThreatClass cls, float range, float minAltitude, float maxAltitude, string weapon)
        {
            Class = cls;
            Range = range;
            MinAltitude = minAltitude;
            MaxAltitude = maxAltitude;
            Weapon = weapon;
        }
    }

    /// <summary>
    /// Which unit types are air defence (ROADMAP phase 4), from their own weapon data (IL 0.34.6: <c>Unit.weaponStations</c>,
    /// <c>WeaponInfo.effectiveness</c>, <c>targetRequirements</c>), so modded units work without a table. A station counts when
    /// <c>antiAir ≥ AirDefenceMinAntiAir</c> and <c>antiAir ≥ antiSurface</c> (the phase 2 A-A rule). Cached per
    /// <c>UnitDefinition</c>; each station is written once to the trace (<c>risk_type</c>) so the rule can be checked on data.
    /// Vanilla's own estimate (<c>CombatAI.GetSafeStandoffDist</c>) takes every known ground unit's max range × 1.2, A-A or not.
    /// </summary>
    internal static class AirDefenceTypes
    {
        private static readonly Dictionary<UnitDefinition, AdStation[]> Cache = new Dictionary<UnitDefinition, AdStation[]>();
        private static readonly List<AdStation> Scratch = new List<AdStation>(8);
        private static readonly AdStation[] None = new AdStation[0];
        private static float _cachedMinAntiAir = float.NaN;
        private static AdStation[] _external;

        public static void Reset()
        {
            Cache.Clear();
            _external = null;
            _cachedMinAntiAir = float.NaN;
        }

        /// <summary>The unit's air-defence stations (empty when it has none). Not cached while the unit has no stations yet.</summary>
        public static AdStation[] Of(Unit unit)
        {
            UnitDefinition def = unit.definition;
            if (def == null || unit is Aircraft || unit is Missile)
            {
                return None;
            }
            float minAntiAir = RiskConfig.AdMinAntiAir.Value;
            if (minAntiAir != _cachedMinAntiAir)
            {
                _external = null;
                Cache.Clear(); // the rule changed: classify again
                _cachedMinAntiAir = minAntiAir;
            }
            if (Cache.TryGetValue(def, out AdStation[] known))
            {
                return known;
            }
            List<WeaponStation> stations = unit.weaponStations;
            if (stations == null || stations.Count == 0)
            {
                return None; // weapons may register after spawn: ask again later
            }
            Scratch.Clear();
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponInfo w = stations[i] != null ? stations[i].WeaponInfo : null;
                if (w == null)
                {
                    continue;
                }
                ThreatClass c = ClassOf(w, minAntiAir);
                Trace(unit, def, w, c);
                if (c != ThreatClass.None)
                {
                    TargetRequirements req = w.targetRequirements;
                    Scratch.Add(new AdStation(c, req.maxRange, req.minAltitude, req.maxAltitude, w.name));
                }
            }
            AdStation[] result = Scratch.Count == 0 ? None : Scratch.ToArray();
            Cache[def] = result;
            if (result.Length > 0)
            {
                ModLog.Info(Subsystem.RiskMap, "Air defence type " + def.unitName + ": " + result.Length + " station(s), best "
                    + Best(result).Weapon + " " + (Best(result).Range / 1000f).ToString("0.#") + " km.");
            }
            return result;
        }

        /// <summary>A launcher that takes its targets from a radar truck nearby (StratoLance R9).</summary>
        public static bool IsRadarlessLauncher(Unit unit)
        {
            return unit is GroundVehicle && Logistics.LogisticsCatalog.NeedsExternalRadar(unit.definition) && HasRadarSam(Of(unit));
        }

        /// <summary>A radar truck that can guide such launchers (HLT-R, MSV Radar).</summary>
        public static bool IsRadarTruck(Unit unit)
        {
            return unit is GroundVehicle && Logistics.LogisticsCatalog.RoleOf(unit.definition) == Pure.Logistics.GroundRole.Radar;
        }

        /// <summary>
        /// The missile of the launchers that need a radar truck, read from their prefabs (the longest range of all): what a truck is
        /// assumed to guide while no launcher beside it is known. Empty when the game has no such launcher.
        /// </summary>
        public static AdStation[] ExternalRadarStations()
        {
            if (_external != null)
            {
                return _external;
            }
            List<VehicleDefinition> vehicles = Encyclopedia.i != null ? Encyclopedia.i.vehicles : null;
            if (vehicles == null)
            {
                return None;
            }
            AdStation best = default;
            for (int i = 0; i < vehicles.Count; i++)
            {
                VehicleDefinition def = vehicles[i];
                if (def == null || def.unitPrefab == null || !Logistics.LogisticsCatalog.NeedsExternalRadar(def))
                {
                    continue;
                }
                // The stations of a prefab are empty until the unit wakes up: ask the weapons.
                Weapon[] weapons = def.unitPrefab.GetComponentsInChildren<Weapon>(true);
                for (int k = 0; k < weapons.Length; k++)
                {
                    WeaponInfo w = weapons[k] != null ? weapons[k].info : null;
                    if (w == null || ClassOf(w, RiskConfig.AdMinAntiAir.Value) != ThreatClass.SamRadar)
                    {
                        continue;
                    }
                    TargetRequirements req = w.targetRequirements;
                    if (req.maxRange > best.Range)
                    {
                        best = new AdStation(ThreatClass.SamRadar, req.maxRange, req.minAltitude, req.maxAltitude, w.name);
                    }
                }
            }
            _external = best.Range > 0f ? new[] { best } : None;
            ModLog.Info(Subsystem.RiskMap, _external.Length > 0
                ? "Radar trucks guide " + best.Weapon + ", " + (best.Range / 1000f).ToString("0.#") + " km."
                : "No launcher needs a radar truck.");
            return _external;
        }

        private static bool HasRadarSam(AdStation[] stations)
        {
            for (int i = 0; i < stations.Length; i++)
            {
                if (stations[i].Class == ThreatClass.SamRadar)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Reads live surface-radar parameters from any non-aircraft unit (ground Radar Station, radar SAM, or warship).
        /// Explicitly ignores enemy aircraft and missiles so the Detection layer tracks surface radar coverage only.
        /// </summary>
        public static bool TryReadSurfaceRadar(Unit unit, GlobalPosition knownPos, out SurfaceRadarSite site)
        {
            site = default;
            if (unit == null || unit.disabled || unit is Aircraft || unit is Missile)
            {
                return false;
            }
            Radar radar = unit.radar as Radar;
            if (radar == null || !radar.activated)
            {
                return false;
            }
            RadarParams rp = radar.RadarParameters;
            if (!(rp.maxRange > 0f))
            {
                return false;
            }
            float eyeY = knownPos.y + (unit.definition != null && unit.definition.height > 2f ? unit.definition.height : 12f);
            UnityEngine.Transform sp = radar.GetScanPoint();
            if (sp != null)
            {
                float spY = sp.GlobalPosition().y;
                if (spY > eyeY)
                {
                    eyeY = spY;
                }
            }
            string name = unit.definition != null ? unit.definition.unitName : unit.name;
            site = new SurfaceRadarSite(
                unit.persistentID.Id,
                knownPos.x, eyeY, knownPos.z,
                rp.maxRange, rp.maxSignal, rp.minSignal, rp.clutterFactor,
                name);
            return true;
        }

        /// <summary>
        /// Reads live airborne-radar parameters from an enemy aircraft (AWACS radome or fighter with active, unjammed radar).
        /// Directional fighter radars (<c>radarCone &lt; 150°</c>) carry a <c>0.75×</c> confidence scale vs <c>1.0×</c> for 360° AWACS radomes.
        /// </summary>
        public static bool TryReadAirRadar(Aircraft aircraft, GlobalPosition knownPos, out SurfaceRadarSite site)
        {
            site = default;
            if (aircraft == null || aircraft.disabled)
            {
                return false;
            }
            Radar radar = aircraft.radar as Radar;
            if (radar == null || !radar.activated || radar.IsJammed())
            {
                return false;
            }
            RadarParams rp = radar.RadarParameters;
            if (!(rp.maxRange > 0f))
            {
                return false;
            }
            float eyeY = knownPos.y;
            UnityEngine.Transform sp = radar.GetScanPoint();
            if (sp != null)
            {
                float spY = sp.GlobalPosition().y;
                if (spY > eyeY)
                {
                    eyeY = spY;
                }
            }
            float cone = Brain.BrainAccess.RadarCone(aircraft);
            bool omni = cone <= 0f || cone >= 150f;
            float scale = omni ? 1f : 0.75f;
            string name = aircraft.definition != null ? aircraft.definition.unitName : aircraft.name;
            site = new SurfaceRadarSite(
                aircraft.persistentID.Id,
                knownPos.x, eyeY, knownPos.z,
                rp.maxRange, rp.maxSignal, rp.minSignal, rp.clutterFactor,
                name, scale);
            return true;
        }

        /// <summary>The longest-reaching station of a list (overlay, logs).</summary>
        public static AdStation Best(AdStation[] stations)
        {
            AdStation best = stations[0];
            for (int i = 1; i < stations.Length; i++)
            {
                if (stations[i].Range > best.Range)
                {
                    best = stations[i];
                }
            }
            return best;
        }

        /// <summary>
        /// An enemy aircraft's reach for the aircraft layer: the longest range among its A-A weapons and guns (its live
        /// loadout; BMS also uses the unit's actual weapons). 0 = no air-to-air weapon.
        /// </summary>
        public static float AircraftReach(Aircraft aircraft)
        {
            List<WeaponStation> stations = aircraft.weaponStations;
            float best = 0f;
            if (stations == null)
            {
                return 0f;
            }
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponInfo w = stations[i] != null ? stations[i].WeaponInfo : null;
                if (w == null || w.cargo || w.troops || w.sling || w.jammer || w.energy || w.bomb || w.glideBomb)
                {
                    continue;
                }
                RoleIdentity role = w.effectiveness;
                if (w.gun || (role.antiAir > 0f && role.antiAir >= role.antiSurface))
                {
                    if (w.targetRequirements.maxRange > best)
                    {
                        best = w.targetRequirements.maxRange;
                    }
                }
            }
            return best;
        }

        private static ThreatClass ClassOf(WeaponInfo w, float minAntiAir)
        {
            if (w.cargo || w.troops || w.sling || w.jammer || w.energy || w.bomb || w.glideBomb || w.nuclear)
            {
                return ThreatClass.None;
            }
            RoleIdentity role = w.effectiveness;
            if (role.antiAir < minAntiAir || role.antiAir < role.antiSurface || !(w.targetRequirements.maxRange > 0f))
            {
                return ThreatClass.None;
            }
            if (w.gun)
            {
                return ThreatClass.Gun;
            }
            MissileSeeker seeker = w.weaponPrefab != null ? w.weaponPrefab.GetComponent<MissileSeeker>() : null;
            if (seeker is IRSeeker)
            {
                return ThreatClass.SamIr;
            }
            if (seeker is ARHSeeker || seeker is SARHSeeker)
            {
                return ThreatClass.SamRadar;
            }
            return ThreatClass.SamOther;
        }

        private static void Trace(Unit unit, UnitDefinition def, WeaponInfo w, ThreatClass c)
        {
            var e = TraceEvent.Of(Subsystem.RiskMap, TraceKind.RiskType);
            e.UnitId = unit.persistentID.Id; // the first unit of the type (the JSON writes type / fac only with an id)
            e.UnitType = def.unitName;
            e.Faction = unit.NetworkHQ != null && unit.NetworkHQ.faction != null ? unit.NetworkHQ.faction.factionName : null;
            e.A = ThreatClasses.Name(c);
            e.B = w.name;
            RoleIdentity role = w.effectiveness;
            TargetRequirements req = w.targetRequirements;
            e.F0 = role.antiAir;
            e.F1 = role.antiSurface;
            e.F2 = req.minRange;
            e.F3 = req.maxRange;
            e.F4 = req.minAltitude;
            e.F5 = req.maxAltitude;
            e.F6 = req.maxSpeed;
            e.I0 = w.gun ? 1 : 0;
            e.I1 = req.lineOfSight ? 1 : 0;
            TraceLog.Emit(ref e, null);
        }
    }
}

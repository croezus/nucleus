using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// <see cref="Capability"/> of a live aircraft (its weapon stations and ammo) or of a loadout (0.6.2), from the weapons' own data
    /// (IL 0.34.6 <c>WeaponInfo</c>: <c>effectiveness</c>, <c>targetRequirements.maxRange</c>, <c>jammer</c>, <c>gun</c>,
    /// <c>bomb</c> / <c>glideBomb</c> / <c>laserGuided</c>; cargo, troops, sling loads and energy weapons are not stores).
    /// </summary>
    internal static class CapabilityReader
    {
        private struct PrefabMeta
        {
            public float Speed;
            public float Rcs;
            public float Cost;
            public float Mass;
            public float ArmDelay;
            public bool Submunition;
            public bool Ballistic;
            public bool HasMissile;
            public float MissileYield;
            public float MissilePierce;
            public float LaserPowerKw;
            public float LaserMinChargeKj;
            public float JammerPowerKw;
            public bool Flak;
        }

        private struct PowerSpec
        {
            public float MaxChargeKj;
            public float ChargePerRpm;
        }

        private struct CapacitorSpec
        {
            public float CapacitanceKj;
            public float ExtraGenPower;
        }

        private static readonly FieldInfo OpticalArmDelayField = AccessTools.Field(typeof(OpticalSeeker), "armDelay");
        private static readonly FieldInfo BombArmDelayField = AccessTools.Field(typeof(OpticalSeekerBomb), "armDelay");
        private static readonly FieldInfo MissilePierceField = AccessTools.Field(typeof(Missile), "pierceDamage");
        private static readonly FieldInfo PowerMaxChargeField = AccessTools.Field(typeof(PowerSupply), "maxCharge");
        private static readonly FieldInfo PowerChargePerRpmField = AccessTools.Field(typeof(PowerSupply), "chargePerRPM");
        private static readonly FieldInfo RadarJammerCapField = AccessTools.Field(typeof(RadarJammer), "capacitance");
        private static readonly FieldInfo RadarJammerGenField = AccessTools.Field(typeof(RadarJammer), "extraGenPower");
        private static readonly FieldInfo LaserPowerField = AccessTools.Field(typeof(Laser), "power");
        private static readonly FieldInfo LaserMinChargeField = AccessTools.Field(typeof(Laser), "minCharge");
        private static readonly FieldInfo JammingPodPowerField = AccessTools.Field(typeof(JammingPod), "power");
        private static readonly FieldInfo GunProximityTimerField = AccessTools.Field(typeof(Gun), "proximityTimer");
        private static readonly FieldInfo RadarPowerDrawField = AccessTools.Field(typeof(Radar), "powerDraw");
        private static readonly Dictionary<WeaponInfo, PrefabMeta> MetaCache = new Dictionary<WeaponInfo, PrefabMeta>(64);
        /// <summary>The laser of each energy weapon. <c>WeaponInfo.weaponPrefab</c> is empty for lasers: the component sits on the mount's prefab.</summary>
        private static readonly Dictionary<WeaponInfo, Laser> Lasers = new Dictionary<WeaponInfo, Laser>(4);
        private static bool _lasersRead;
        private static readonly Dictionary<AircraftDefinition, bool> IntegratedEcmCache = new Dictionary<AircraftDefinition, bool>(16);
        private static readonly Dictionary<AircraftDefinition, int> DesignatorCache = new Dictionary<AircraftDefinition, int>(16);
        private static readonly Dictionary<AircraftDefinition, PowerSpec> PowerSupplyCache = new Dictionary<AircraftDefinition, PowerSpec>(16);
        private static readonly Dictionary<WeaponMount, CapacitorSpec> CapacitorCache = new Dictionary<WeaponMount, CapacitorSpec>(32);
        private static readonly Dictionary<WeaponMount, float> RadarPowerCache = new Dictionary<WeaponMount, float>(16);

        public static void Reset()
        {
            MetaCache.Clear();
            Lasers.Clear();
            _lasersRead = false;
            IntegratedEcmCache.Clear();
            DesignatorCache.Clear();
            PowerSupplyCache.Clear();
            CapacitorCache.Clear();
            RadarPowerCache.Clear();
        }

        /// <summary>0.35: reads base <c>PowerSupply</c> capacitance (kJ) and generator rate from an aircraft prefab.</summary>
        public static void ReadPowerSupply(AircraftDefinition def, out float maxChargeKj, out float chargePerRpm)
        {
            maxChargeKj = 0f;
            chargePerRpm = 0f;
            if (def == null)
            {
                return;
            }
            if (PowerSupplyCache.TryGetValue(def, out PowerSpec cached))
            {
                maxChargeKj = cached.MaxChargeKj;
                chargePerRpm = cached.ChargePerRpm;
                return;
            }
            var spec = default(PowerSpec);
            if (def.unitPrefab != null)
            {
                PowerSupply ps = def.unitPrefab.GetComponentInChildren<PowerSupply>(true);
                if (ps != null)
                {
                    if (PowerMaxChargeField != null && PowerMaxChargeField.GetValue(ps) is float mc && mc > 0f)
                    {
                        spec.MaxChargeKj = mc;
                    }
                    if (PowerChargePerRpmField != null && PowerChargePerRpmField.GetValue(ps) is float cr && cr > 0f)
                    {
                        spec.ChargePerRpm = cr;
                    }
                }
            }
            PowerSupplyCache[def] = spec;
            maxChargeKj = spec.MaxChargeKj;
            chargePerRpm = spec.ChargePerRpm;
        }

        /// <summary>0.35: reads <c>RadarJammer.capacitance</c> and <c>extraGenPower</c> from a countermeasure/capacitor mount prefab.</summary>
        public static void ReadCapacitor(WeaponMount m, out float capacitanceKj, out float extraGenPower)
        {
            capacitanceKj = 0f;
            extraGenPower = 0f;
            if (m == null || !m.countermeasure)
            {
                return;
            }
            if (CapacitorCache.TryGetValue(m, out CapacitorSpec cached))
            {
                capacitanceKj = cached.CapacitanceKj;
                extraGenPower = cached.ExtraGenPower;
                return;
            }
            var spec = default(CapacitorSpec);
            if (m.prefab != null)
            {
                RadarJammer[] jammers = m.prefab.GetComponentsInChildren<RadarJammer>(true);
                if (jammers != null)
                {
                    for (int i = 0; i < jammers.Length; i++)
                    {
                        RadarJammer rj = jammers[i];
                        if (rj == null) continue;
                        if (RadarJammerCapField != null && RadarJammerCapField.GetValue(rj) is float c && c > 0f)
                        {
                            spec.CapacitanceKj += c;
                        }
                        if (RadarJammerGenField != null && RadarJammerGenField.GetValue(rj) is float g && g > 0f)
                        {
                            spec.ExtraGenPower += g;
                        }
                    }
                }
            }
            CapacitorCache[m] = spec;
            capacitanceKj = spec.CapacitanceKj;
            extraGenPower = spec.ExtraGenPower;
        }

        /// <summary>0.35: reads continuous <c>Radar.powerDraw</c> (kW) from a radome mount prefab (0 if none/unknown).</summary>
        public static float ReadRadarPowerDraw(WeaponMount m)
        {
            if (m == null || !m.radar)
            {
                return 0f;
            }
            if (RadarPowerCache.TryGetValue(m, out float cached))
            {
                return cached;
            }
            float draw = 0f;
            if (m.prefab != null && RadarPowerDrawField != null)
            {
                Radar[] radars = m.prefab.GetComponentsInChildren<Radar>(true);
                if (radars != null)
                {
                    for (int i = 0; i < radars.Length; i++)
                    {
                        Radar r = radars[i];
                        if (r != null && RadarPowerDrawField.GetValue(r) is float pd && pd > draw)
                        {
                            draw = pd;
                        }
                    }
                }
            }
            RadarPowerCache[m] = draw;
            return draw;
        }

        /// <summary>0.22.9: true when the aircraft prefab has an integrated radar jammer (ARH/SARH countermeasure built in).</summary>
        public static bool HasIntegratedEcm(AircraftDefinition def)
        {
            if (def == null)
            {
                return true;
            }
            if (IntegratedEcmCache.TryGetValue(def, out bool cached))
            {
                return cached;
            }
            bool has = false;
            if (def.unitPrefab != null)
            {
                Countermeasure[] cms = def.unitPrefab.GetComponentsInChildren<Countermeasure>(true);
                if (cms != null)
                {
                    for (int i = 0; i < cms.Length; i++)
                    {
                        Countermeasure cm = cms[i];
                        if (cm == null) continue;
                        List<string> threats = cm.GetThreatTypes();
                        if (threats != null && (threats.Contains("ARH") || threats.Contains("SARH")))
                        {
                            has = true;
                            break;
                        }
                    }
                }
            }
            IntegratedEcmCache[def] = has;
            return has;
        }

        /// <summary>Laser-guided rocket or missile (the rockets have no <c>missile</c> flag).</summary>
        public static bool IsLaserStore(WeaponInfo w) => w != null && LaserDesignation.IsLaserStore(w.laserGuided, w.gun, w.energy);

        /// <summary>Targets the type can lase at once (<c>LaserDesignator.maxTargets</c> of its prefab); 0 = no designator.</summary>
        public static int LaserDesignatorsOf(AircraftDefinition def)
        {
            if (def == null || def.unitPrefab == null)
            {
                return LaserDesignation.Unknown;
            }
            if (DesignatorCache.TryGetValue(def, out int cached))
            {
                return cached;
            }
            int max = 0;
            LaserDesignator[] all = def.unitPrefab.GetComponentsInChildren<LaserDesignator>(true);
            for (int i = 0; i < all.Length; i++)
            {
                max = Mathf.Max(max, all[i].GetMaxTargets());
            }
            DesignatorCache[def] = max;
            return max;
        }

        /// <summary>Minimum flight arming time (<c>armDelay</c> of <c>OpticalSeekerBomb</c> or <c>OpticalSeeker</c>) for <paramref name="w"/>, s (0 if none/unknown).</summary>
        public static float ArmDelayOf(WeaponInfo w) => w != null ? ReadMeta(w).ArmDelay : 0f;

        private static float ReadArmDelay(FieldInfo field, MissileSeeker seeker)
        {
            return field != null && seeker != null && field.GetValue(seeker) is float f && f > 0f ? f : 0f;
        }

        private static void ReadLasers()
        {
            if (_lasersRead || Encyclopedia.i == null || Encyclopedia.i.weaponMounts == null)
            {
                return;
            }
            _lasersRead = true;
            foreach (WeaponMount mount in Encyclopedia.i.weaponMounts)
            {
                if (mount == null || mount.info == null || !mount.info.energy || mount.info.jammer || mount.prefab == null
                    || Lasers.ContainsKey(mount.info))
                {
                    continue;
                }
                Laser laser = mount.prefab.GetComponentInChildren<Laser>(true);
                if (laser != null)
                {
                    Lasers[mount.info] = laser;
                }
                else if (mount.info.name.IndexOf("laser", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    ModLog.Warn(Subsystem.Director, "CapabilityReader: no Laser component found for " + mount.info.name
                        + "; its power reads as 0 (no Piledriver duty, no preference as AWACS).");
                }
            }
        }

        private static PrefabMeta ReadMeta(WeaponInfo w)
        {
            if (MetaCache.TryGetValue(w, out PrefabMeta cached))
            {
                return cached;
            }
            var m = default(PrefabMeta);
            try
            {
                float spd = w.GetMaxSpeed();
                if (spd > 10f)
                {
                    m.Speed = spd;
                }
            }
            catch
            {
                m.Speed = 0f;
            }
            if (w.weaponPrefab != null)
            {
                Unit u = w.weaponPrefab.GetComponent<Unit>();
                if (u != null)
                {
                    UnitDefinition def = u.definition;
                    if (def != null)
                    {
                        m.Rcs = def.radarSize > 0f ? def.radarSize : u.RCS;
                        m.Cost = def.value;
                        m.Mass = def.mass;
                    }
                    else
                    {
                        m.Rcs = u.RCS;
                    }
                }
                // Glide bombs and missiles carry OpticalSeeker; free-fall and nuclear bombs OpticalSeekerBomb, an unrelated class.
                m.ArmDelay = Mathf.Max(
                    ReadArmDelay(OpticalArmDelayField, w.weaponPrefab.GetComponentInChildren<OpticalSeeker>(true)),
                    ReadArmDelay(BombArmDelayField, w.weaponPrefab.GetComponentInChildren<OpticalSeekerBomb>(true)));
                if (w.nuclear && w.bomb && m.ArmDelay <= 0f)
                {
                    ModLog.Warn(Subsystem.Director, "CapabilityReader: no arming delay found for " + w.name + "; it may be dropped too low to arm.");
                }
                m.Ballistic = w.weaponPrefab.GetComponentInChildren<BallisticMissileGuidance>(true) != null;
                Missile msl = w.weaponPrefab.GetComponent<Missile>();
                if (msl != null)
                {
                    m.HasMissile = true;
                    try
                    {
                        m.MissileYield = msl.GetYield();
                    }
                    catch
                    {
                        m.MissileYield = 0f;
                    }
                    if (MissilePierceField != null)
                    {
                        object pv = MissilePierceField.GetValue(msl);
                        if (pv is float pf)
                        {
                            m.MissilePierce = pf;
                        }
                    }
                }
                if (w.jammer)
                {
                    JammingPod jp = w.weaponPrefab.GetComponentInChildren<JammingPod>(true);
                    if (jp != null && JammingPodPowerField != null && JammingPodPowerField.GetValue(jp) is float jpw && jpw > 0f)
                    {
                        m.JammerPowerKw = jpw;
                    }
                }
                if (w.gun && GunProximityTimerField != null)
                {
                    Gun gun = w.weaponPrefab.GetComponentInChildren<Gun>(true);
                    if (gun != null && GunProximityTimerField.GetValue(gun) is bool pt && pt)
                    {
                        m.Flak = true;
                    }
                }
            }
            if (w.energy && !w.jammer)
            {
                ReadLasers();
                if (Lasers.TryGetValue(w, out Laser laser) && laser != null)
                {
                    if (LaserPowerField != null && LaserPowerField.GetValue(laser) is float lp && lp > 0f)
                    {
                        m.LaserPowerKw = lp;
                    }
                    if (LaserMinChargeField != null && LaserMinChargeField.GetValue(laser) is float lmc && lmc > 0f)
                    {
                        m.LaserMinChargeKj = lmc;
                    }
                }
                if (!_lasersRead)
                {
                    return m; // the encyclopedia is not loaded yet: read again next time
                }
            }
            string name = w.weaponName ?? w.shortName ?? w.name ?? "";
            if (w.gun && !m.Flak && (name.IndexOf("flak", System.StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("prox", System.StringComparison.OrdinalIgnoreCase) >= 0))
            {
                m.Flak = true;
            }
            if (w.glideBomb && (name.IndexOf("GBM", System.StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("cluster", System.StringComparison.OrdinalIgnoreCase) >= 0))
            {
                m.Submunition = true;
            }
            MetaCache[w] = m;
            return m;
        }

        /// <summary>
        /// True when a gun mount occupies an optional external pylon (precludes sets, competes with non-gun stores like
        /// missiles/bombs/cargo on the same hardpoint set, or adds external RCS/drag).
        /// 0.22.9: dedicated gun-only hardpoint sets (even with <c>null</c> or multiple gun caliber options) with negligible
        /// RCS and drag return <c>false</c> so zero-penalty internal guns are always equipped.
        /// </summary>
        public static bool IsExternalGunpod(WeaponMount m, HardpointSet set)
        {
            if (m == null || m.info == null || !m.info.gun)
            {
                return false;
            }
            if (set != null)
            {
                if (set.precludingHardpointSets != null && set.precludingHardpointSets.Count > 0)
                {
                    return true;
                }
                if (set.weaponOptions != null)
                {
                    for (int i = 0; i < set.weaponOptions.Count; i++)
                    {
                        WeaponMount opt = set.weaponOptions[i];
                        if (opt != null && (opt.info == null || !opt.info.gun))
                        {
                            // Competes with non-gun munitions/pods/cargo on the same hardpoint set.
                            return true;
                        }
                    }
                }
            }
            return !m.missileBay && (m.RCS > 0.0005f || m.drag > 0.001f);
        }

        /// <summary>
        /// 0.22.6 / 0.22.9: true for non-lethal recon/scout utility missiles (e.g. Eyeball Mk.II: 0 kg TNT warhead
        /// and vanilla antiRadar = 0.53). Uses the prefab <c>Missile</c> warhead (<c>GetYield()</c> / <c>pierceDamage</c>)
        /// because vanilla leaves <c>WeaponInfo.blastDamage</c> = 0 on A-A and ARAD missiles.
        /// </summary>
        public static bool IsReconUtility(WeaponInfo w)
        {
            if (w == null)
            {
                return false;
            }
            PrefabMeta meta = ReadMeta(w);
            string name = w.weaponName ?? w.shortName ?? w.name ?? "";
            return Capability.IsReconUtilityMissile(
                w.missile, w.nuclear, w.jammer, w.energy,
                w.effectiveness.antiAir, w.blastDamage + w.pierceDamage,
                meta.HasMissile, meta.MissileYield, meta.MissilePierce,
                name);
        }

        public static WeaponFacts Facts(WeaponInfo w, int rounds, float mountRcs = 0f, bool isInternalBay = false, bool isExternalGunpod = false)
        {
            var f = default(WeaponFacts);
            if (w == null)
            {
                f.Ignore = true;
                return f;
            }
            PrefabMeta meta = ReadMeta(w);
            RoleIdentity role = w.effectiveness;
            f.AntiAir = role.antiAir;
            f.AntiSurface = role.antiSurface;
            f.AntiRadar = role.antiRadar;
            f.MinRange = w.targetRequirements.minRange;
            f.MaxRange = w.targetRequirements.maxRange;
            f.Rounds = rounds;
            f.IsIr = w.targetRequirements.minIR > 0f && w.targetRequirements.minRadar <= 0f;
            f.Jammer = w.jammer;
            f.PointDefense = w.energy && !w.jammer;
            f.Gun = w.gun;
            f.IsExternalGunpod = isExternalGunpod;
            f.GroundOrdnance = w.bomb || w.glideBomb || w.laserGuided;
            f.OverHorizon = w.overHorizon;
            f.VolleyMissile = Pure.Tactics.RocketSalvo.IsVolleyMissile(w.overHorizon, w.missile, w.nuclear, role.antiSurface, role.antiRadar,
                w.targetRequirements.maxRange);
            f.Ballistic = meta.Ballistic;
            f.GlideBomb = w.glideBomb;
            f.IsGravityBomb = w.bomb && !w.glideBomb;
            f.HasMotor = LaserDesignation.IsPowered(w.laserGuided, w.missile, w.bomb, w.glideBomb, w.gun, w.energy);
            f.LaserGuided = IsLaserStore(w);
            f.IsSubmunition = meta.Submunition;
            f.BlastDamage = w.blastDamage > 0f ? w.blastDamage : meta.MissileYield;
            f.PierceDamage = w.pierceDamage > 0f ? w.pierceDamage : meta.MissilePierce;
            f.HeavyYield = w.strategic || (f.BlastDamage + f.PierceDamage >= 400f);
            f.Speed = meta.Speed;
            f.MunitionRcs = meta.Rcs;
            f.UnitCost = meta.Cost;
            f.UnitMass = meta.Mass;
            f.IsInternalBay = isInternalBay;
            f.MountRcs = mountRcs;
            f.Nuclear = w.nuclear;
            f.ArmDelay = meta.ArmDelay;
            f.LaserPowerKw = meta.LaserPowerKw;
            f.LaserMinChargeKj = meta.LaserMinChargeKj;
            f.JammerPowerKw = meta.JammerPowerKw;
            f.Flak = meta.Flak;
            f.Ignore = w.cargo || w.troops || w.sling || IsReconUtility(w);
            if (w.jammer || f.PointDefense)
            {
                f.Rounds = Mathf.Max(1, rounds); // a pod / laser's "ammo" is not a store count
            }
            return f;
        }

        /// <summary>
        /// Estimates the radar cross-section added by an external mount. Falls back to the carried munition's
        /// prefab RCS when 0.35 external mounts (e.g. GBM-500LR) leave <c>WeaponMount.RCS</c> at 0.
        /// </summary>
        public static float ExternalMountRcs(WeaponMount m, HardpointSet set)
        {
            if (m == null || m.missileBay)
            {
                return 0f;
            }
            if (m.info != null && m.info.gun && !IsExternalGunpod(m, set))
            {
                return 0f;
            }
            int hpCount = set != null && set.hardpoints != null && set.hardpoints.Count > 0 ? set.hardpoints.Count : 1;
            float mountRcs = Mathf.Max(0f, m.RCS);
            if (m.info != null)
            {
                PrefabMeta meta = ReadMeta(m.info);
                float munitionRcs = meta.Rcs * 0.5f * Mathf.Max(1, m.ammo);
                if (munitionRcs > mountRcs)
                {
                    mountRcs = munitionRcs;
                }
            }
            return mountRcs * hpCount;
        }

        /// <summary>What the aircraft can do with what it carries now.</summary>
        public static Capability Of(Aircraft aircraft)
        {
            var cap = default(Capability);
            if (aircraft == null)
            {
                return cap;
            }
            if (aircraft.weaponManager != null && aircraft.weaponManager.hardpointSets != null)
            {
                HardpointSet[] sets = aircraft.weaponManager.hardpointSets;
                for (int i = 0; i < sets.Length; i++)
                {
                    WeaponMount hm = sets[i].mount.WeaponMount;
                    if (hm == null)
                    {
                        continue;
                    }
                    if (hm.radar)
                    {
                        cap.Radome = true;
                        float rpd = ReadRadarPowerDraw(hm);
                        if (rpd > cap.RadarPowerDrawKw)
                        {
                            cap.RadarPowerDrawKw = rpd;
                        }
                    }
                    if (hm.countermeasure && !hm.Cargo && !hm.Troops && !hm.slingloadHook)
                    {
                        int mult = sets[i].hardpoints != null && sets[i].hardpoints.Count > 0 ? sets[i].hardpoints.Count : 1;
                        cap.DefensiveEcm = true;
                        cap.DefensiveEcmCount++;
                        ReadCapacitor(hm, out float capKj, out float genPwr);
                        cap.ExtraCapacitanceKj += capKj * mult;
                        cap.ExtraGenPower += genPwr * mult;
                    }
                }
            }
            List<WeaponStation> stations = aircraft.weaponStations;
            if (stations == null)
            {
                return cap;
            }
            HardpointSet[] hpSets = aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponStation s = stations[i];
                if (s == null || s.Cargo || s.WeaponInfo == null)
                {
                    continue;
                }
                bool inBay = false;
                float extRcs = 0f;
                if (hpSets != null)
                {
                    for (int h = 0; h < hpSets.Length; h++)
                    {
                        WeaponMount wm = hpSets[h].mount.WeaponMount;
                        if (wm == null || !ReferenceEquals(wm.info, s.WeaponInfo))
                        {
                            continue;
                        }
                        if (wm.missileBay)
                        {
                            inBay = true;
                        }
                        else
                        {
                            extRcs += ExternalMountRcs(wm, hpSets[h]);
                        }
                    }
                }
                WeaponFacts f = Facts(s.WeaponInfo, s.Ammo, extRcs, inBay);
                cap.Add(in f);
            }
            return cap;
        }

        /// <summary>What a loadout carries (0.6.2 sorties): each set's mount, its ammo times the set's hardpoints.</summary>
        public static Capability Of(NuclearOption.SavedMission.Loadout loadout, WeaponManager wm)
        {
            var cap = default(Capability);
            if (loadout == null || loadout.mounts == null || wm == null || wm.hardpointSets == null)
            {
                return cap;
            }
            HardpointSet[] sets = wm.hardpointSets;
            for (int i = 0; i < loadout.mounts.Count && i < sets.Length; i++)
            {
                WeaponMount m = loadout.mounts[i].WeaponMount;
                if (m == null)
                {
                    continue;
                }
                if (m.radar)
                {
                    cap.Radome = true;
                    float rpd = ReadRadarPowerDraw(m);
                    if (rpd > cap.RadarPowerDrawKw)
                    {
                        cap.RadarPowerDrawKw = rpd;
                    }
                }
                if (m.countermeasure && !m.Cargo && !m.Troops && !m.slingloadHook)
                {
                    int mult = sets[i].hardpoints != null && sets[i].hardpoints.Count > 0 ? sets[i].hardpoints.Count : 1;
                    cap.DefensiveEcm = true;
                    cap.DefensiveEcmCount++;
                    ReadCapacitor(m, out float capKj, out float genPwr);
                    cap.ExtraCapacitanceKj += capKj * mult;
                    cap.ExtraGenPower += genPwr * mult;
                }
                if (m.info == null || m.Cargo || m.Troops)
                {
                    continue;
                }
                float extRcs = ExternalMountRcs(m, sets[i]);
                WeaponFacts f = Facts(m.info, m.ammo * Mathf.Max(1, sets[i].hardpoints.Count), extRcs, m.missileBay, IsExternalGunpod(m, sets[i]));
                cap.Add(in f);
            }
            return cap;
        }

        /// <summary>The station a role uses (strike: A-G; SEAD: anti-radar; SOJ: jammer; air roles: A-A), or null.</summary>
        public static bool StationFits(WeaponStation s, MissionType role)
        {
            if (s == null || s.WeaponInfo == null || s.Cargo)
            {
                return false;
            }
            var cap = default(Capability);
            WeaponFacts f = Facts(s.WeaponInfo, s.Ammo);
            cap.Add(in f);
            switch (role)
            {
                case MissionType.Strike: return cap.AgStores > 0 || cap.ArmStores > 0;
                case MissionType.Sead: return cap.ArmStores > 0;
                case MissionType.Soj: return cap.Jammer;
                default: return cap.AaStores > 0 || cap.GunRange > 0f;
            }
        }
    }
}

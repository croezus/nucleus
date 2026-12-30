using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Nucleus.Pure.Brain;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// Air-to-air weapons of an aircraft as the brain needs them: all live A-A missile stations (0.17.0 full-spectrum selection),
    /// best ranges and speeds per seeker kind, and the gun station.
    /// For an enemy this is "his type's loadout" (pilot-behaviour §2 <c>inHisRange</c>), read from his weapon stations.
    /// </summary>
    internal struct AirLoadout
    {
        public const int MaxAaStations = 8;

        /// <summary>Best air-to-air missile range of any kind, m (0 = none).</summary>
        public float BestRange;
        public float BestSpeed;

        /// <summary>Best radar-guided (ARH / SARH) missile.</summary>
        public float RadarRange;
        public float RadarSpeed;
        public WeaponStation RadarStation;

        /// <summary>Best IR missile.</summary>
        public float IrRange;
        public float IrSpeed;
        public WeaponStation IrStation;

        public float IrMinRange;
        public float RadarMinRange;

        /// <summary>Smallest minRange across all live A-A missile stations (m, 0 if none).</summary>
        public float MinAaRange;

        /// <summary>All live A-A missile stations and their static specs (Ammo/Ready refreshed live before launch).</summary>
        public WeaponStation[] AaStations;
        public AaWeaponSpec[] AaSpecs;
        public int AaStationCount;

        public WeaponStation GunStation;
        public float GunRange;
        public float GunMuzzle;
        /// <summary>Bullet drag and gravity multiplier of the gun (WeaponInfo; BulletSim, 0.15.6).</summary>
        public float GunDrag;
        public float GunGravMult;

        /// <summary>TU1: a gun in a turret (Chicane, under 5 km of range) and its limits; null = none. It shoots where the nose does not point.</summary>
        public WeaponStation TurretStation;
        public TurretGun TurretGun;

        public int AaMissiles;

        /// <summary>Armed with a standard gun (&lt; 5 km) only, from the start: the gun is its main weapon.</summary>
        public bool GunFighter;

        public bool HasAaMissile => HasLiveAaMissile();
        public bool HasRadarMissile => RadarStation != null && RadarStation.Ammo > 0;
        public bool HasIrMissile => IrStation != null && IrStation.Ammo > 0;
        public bool HasGunAmmo => GunStation != null && GunStation.Ammo > 0;

        /// <summary>True when carrying either live A-A missiles or gun ammo (used for enemy threat assessment).</summary>
        public bool HasAnyAirWeapon => HasLiveAaMissile() || HasGunAmmo;

        /// <summary>True when only gun ammo remains (no live A-A missiles).</summary>
        public bool GunOnly => !HasLiveAaMissile() && HasGunAmmo;

        /// <summary>
        /// Air-to-air capable for offensive engagement now. When <c>Brain.Separate.GunOnlyRtb</c> is enabled,
        /// standard guns are treated as a last resort rather than a true A-A weapon, so only live A-A missiles count,
        /// except for a <see cref="GunFighter"/>, which fights until its gun is empty.
        /// </summary>
        public bool Armed => GunsLogic.ArmedForAir(Core.BrainConfig.GunOnlyRtb == null || Core.BrainConfig.GunOnlyRtb.Value,
            HasLiveAaMissile(), HasGunAmmo, GunFighter);

        /// <summary>Total live A-A missiles remaining across tracked stations right now.</summary>
        public int LiveAaMissileCount()
        {
            if (AaStations == null || AaStationCount <= 0)
            {
                return AaMissiles > 0 ? AaMissiles : 0;
            }
            int sum = 0;
            for (int i = 0; i < AaStationCount; i++)
            {
                WeaponStation s = AaStations[i];
                if (s != null && s.Ammo > 0)
                {
                    sum += s.Ammo;
                }
            }
            return sum;
        }

        /// <summary>True when at least one A-A missile station still has live ammo right now.</summary>
        public bool HasLiveAaMissile()
        {
            return LiveAaMissileCount() > 0;
        }
    }

    internal static class AirLoadouts
    {
        private const float RefreshSeconds = 5f;

        private struct Cached
        {
            public float At;
            public AirLoadout Value;
        }

        private static readonly Dictionary<uint, Cached> ByUnit = new Dictionary<uint, Cached>(64);
        private static readonly Dictionary<WeaponInfo, string> SeekerByWeapon = new Dictionary<WeaponInfo, string>(32);
        private static readonly Dictionary<WeaponInfo, float> SpeedByWeapon = new Dictionary<WeaponInfo, float>(32);
        private static readonly Dictionary<WeaponInfo, float> LoftByWeapon = new Dictionary<WeaponInfo, float>(32);
        private static readonly FieldInfo HojField = AccessTools.Field(typeof(ARHSeeker), "homeOnJam");
        private static readonly Dictionary<WeaponInfo, bool> HojByWeapon = new Dictionary<WeaponInfo, bool>(32);

        public static void Reset()
        {
            ByUnit.Clear();
        }

        public static void Forget(uint id) => ByUnit.Remove(id);

        /// <summary>The aircraft's air-to-air loadout, re-read at most every 5 s (stores are used up).</summary>
        public static AirLoadout Get(Aircraft aircraft, float now)
        {
            uint id = aircraft.persistentID.Id;
            if (ByUnit.TryGetValue(id, out Cached c) && now - c.At < RefreshSeconds)
            {
                return c.Value;
            }
            AirLoadout l = Read(aircraft);
            ByUnit[id] = new Cached { At = now, Value = l };
            return l;
        }

        /// <summary>"IR", "ARH", "SARH" … from the missile prefab's seeker component (cached per weapon); null when it is not a missile.</summary>
        public static string Seeker(WeaponInfo w)
        {
            if (w == null)
            {
                return null;
            }
            if (SeekerByWeapon.TryGetValue(w, out string s))
            {
                return s;
            }
            s = null;
            if (w.missile && w.weaponPrefab != null)
            {
                MissileSeeker seeker = w.weaponPrefab.GetComponent<MissileSeeker>();
                if (seeker != null)
                {
                    try
                    {
                        s = seeker.GetSeekerType();
                    }
                    catch
                    {
                        s = null;
                    }
                }
            }
            SeekerByWeapon[w] = s;
            return s;
        }

        public static AaSeekerKind SeekerKind(string seeker)
        {
            if (seeker == "IR")
            {
                return AaSeekerKind.Ir;
            }
            if (seeker == "ARH")
            {
                return AaSeekerKind.Arh;
            }
            if (seeker == "SARH")
            {
                return AaSeekerKind.Sarh;
            }
            return AaSeekerKind.Other;
        }

        /// <summary>Whether the weapon's seeker supports home-on-jam (e.g. AAM-36), cached.</summary>
        public static bool HomeOnJam(WeaponInfo w)
        {
            if (w == null)
            {
                return false;
            }
            if (HojByWeapon.TryGetValue(w, out bool hoj))
            {
                return hoj;
            }
            hoj = false;
            if (w.missile && w.weaponPrefab != null)
            {
                ARHSeeker arh = w.weaponPrefab.GetComponent<ARHSeeker>();
                if (arh != null)
                {
                    // The game's own flag (ARHSeeker_OnJam turns the missile to the jammer); the long-range class if it cannot be read.
                    hoj = HojField != null ? (bool)HojField.GetValue(arh) : Ranges.IsLongMissile(w.targetRequirements.maxRange);
                }
            }
            HojByWeapon[w] = hoj;
            return hoj;
        }

        /// <summary>Loft assumed for a radar missile whose own value cannot be read: nearly straight, so no shot relies on an arc that is not there.</summary>
        private const float UnknownLoft = 0.1f;

        /// <summary><c>ARHSeeker.loftAmount</c> of the missile prefab, cached; 0 for a missile without a radar seeker of its own.</summary>
        public static float Loft(WeaponInfo w)
        {
            if (w == null)
            {
                return 0f;
            }
            if (LoftByWeapon.TryGetValue(w, out float v))
            {
                return v;
            }
            v = 0f;
            if (w.missile && w.weaponPrefab != null)
            {
                ARHSeeker arh = w.weaponPrefab.GetComponent<ARHSeeker>();
                if (arh != null)
                {
                    v = BrainAccess.LoftAmount(arh);
                    if (!(v >= 0f))
                    {
                        v = UnknownLoft;
                    }
                }
            }
            LoftByWeapon[w] = v;
            return v;
        }

        /// <summary>The missile's top speed (vanilla <c>WeaponInfo.GetMaxSpeed</c>), cached; a fallback of 900 m/s when unknown.</summary>
        public static float Speed(WeaponInfo w)
        {
            if (w == null)
            {
                return 900f;
            }
            if (SpeedByWeapon.TryGetValue(w, out float v))
            {
                return v;
            }
            try
            {
                v = w.GetMaxSpeed();
            }
            catch
            {
                v = -1f;
            }
            if (!(v > 50f))
            {
                v = 900f;
            }
            SpeedByWeapon[w] = v;
            return v;
        }

        private static AirLoadout Read(Aircraft aircraft)
        {
            var l = default(AirLoadout);
            List<WeaponStation> stations = aircraft != null ? aircraft.weaponStations : null;
            if (stations == null)
            {
                return l;
            }
            WeaponStation[] aaStations = null;
            AaWeaponSpec[] aaSpecs = null;
            int aaCount = 0;
            float minAa = float.MaxValue;
            bool standardGun = false;
            bool otherStation = false;

            for (int i = 0; i < stations.Count; i++)
            {
                WeaponStation s = stations[i];
                WeaponInfo w = s != null ? s.WeaponInfo : null;
                if (w != null)
                {
                    // Before the ammo check: an empty missile station stays in the list and means the missiles were used.
                    if (w.gun && !s.Cargo && w.targetRequirements.maxRange < 5000f)
                    {
                        standardGun = true;
                    }
                    else
                    {
                        otherStation = true;
                    }
                }
                if (w == null || s.Cargo || s.Ammo <= 0 || w.cargo || w.troops || w.sling)
                {
                    continue;
                }
                if (w.gun)
                {
                    if (w.targetRequirements.maxRange < 5000f && w.targetRequirements.maxRange > l.TurretGun.Range && s.GetTurret() is Turret turret && turret != null)
                    {
                        BrainAccess.TurretElevation(turret, out float minElevation, out float maxElevation);
                        l.TurretStation = s;
                        l.TurretGun = new TurretGun
                        {
                            Range = w.targetRequirements.maxRange,
                            MaxTargetSpeed = w.targetRequirements.maxSpeed,
                            TraverseDeg = turret.GetTraverseRange(),
                            MinElevationDeg = minElevation,
                            MaxElevationDeg = maxElevation,
                        };
                    }
                    if (w.targetRequirements.maxRange > l.GunRange)
                    {
                        l.GunRange = w.targetRequirements.maxRange;
                        l.GunStation = s;
                        l.GunMuzzle = w.muzzleVelocity > 0f ? w.muzzleVelocity : 900f;
                        l.GunDrag = w.dragCoef > 0f ? w.dragCoef : 0f;
                        l.GunGravMult = w.gravMult;
                    }
                    continue;
                }
                if (!w.missile || w.jammer || w.energy)
                {
                    continue;
                }
                RoleIdentity role = w.effectiveness;
                if (!(role.antiAir > 0f && role.antiAir >= role.antiSurface))
                {
                    continue;
                }
                float range = w.targetRequirements.maxRange;
                float minRange = w.targetRequirements.minRange;
                float speed = Speed(w);
                string seeker = Seeker(w);
                AaSeekerKind kind = SeekerKind(seeker);

                l.AaMissiles += s.Ammo;
                if (minRange < minAa)
                {
                    minAa = minRange;
                }
                if (range > l.BestRange)
                {
                    l.BestRange = range;
                    l.BestSpeed = speed;
                }
                if (kind == AaSeekerKind.Ir)
                {
                    if (range > l.IrRange)
                    {
                        l.IrRange = range;
                        l.IrSpeed = speed;
                        l.IrStation = s;
                        l.IrMinRange = minRange;
                    }
                }
                else if (range > l.RadarRange)
                {
                    l.RadarRange = range;
                    l.RadarSpeed = speed;
                    l.RadarStation = s;
                    l.RadarMinRange = minRange;
                }

                if (aaCount < AirLoadout.MaxAaStations)
                {
                    if (aaStations == null)
                    {
                        aaStations = new WeaponStation[AirLoadout.MaxAaStations];
                        aaSpecs = new AaWeaponSpec[AirLoadout.MaxAaStations];
                    }
                    aaStations[aaCount] = s;
                    aaSpecs[aaCount] = new AaWeaponSpec
                    {
                        StationIndex = i,
                        Seeker = kind,
                        MinRange = minRange,
                        MaxRange = range,
                        MaxSpeed = speed,
                        BoresightDeg = w.targetRequirements.minAlignment > 0f ? w.targetRequirements.minAlignment : 30f,
                        TargetMaxSpeed = w.targetRequirements.maxSpeed,
                        MinIr = w.targetRequirements.minIR,
                        DisallowMissileTarget = role.antiMissile <= 0f,
                        HomeOnJam = HomeOnJam(w),
                        LoftAmount = Loft(w),
                        Ammo = s.Ammo,
                        Ready = true,
                    };
                    aaCount++;
                }
            }

            l.GunFighter = GunsLogic.IsGunFighter(standardGun, otherStation);
            l.AaStations = aaStations;
            l.AaSpecs = aaSpecs;
            l.AaStationCount = aaCount;
            l.MinAaRange = aaCount > 0 ? minAa : 0f;
            return l;
        }
    }
}

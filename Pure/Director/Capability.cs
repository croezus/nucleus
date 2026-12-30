using System;

namespace Nucleus.Pure.Director
{
    /// <summary>One weapon type on an aircraft or in a loadout (from <c>WeaponInfo</c> by the game side).</summary>
    public struct WeaponFacts
    {
        public float AntiAir;
        public float AntiSurface;
        public float AntiRadar;
        public float MinRange;
        public float MaxRange;
        public int Rounds;
        public bool IsIr;
        public bool Jammer;
        /// <summary>Point-defense energy weapon (e.g. EW-25 Medusa 120 kW Laser).</summary>
        public bool PointDefense;
        public bool Gun;
        public bool GroundOrdnance; // bomb, glide bomb, laser-guided
        /// <summary>0.22.0: over-the-horizon cruise / anti-ship / ballistic missile (AShM-300, AGM-99, ALM-C450, Tusko-B, Piledriver).</summary>
        public bool OverHorizon;
        /// <summary>A conventional missile for a long-range volley (<see cref="Tactics.RocketSalvo.IsVolleyMissile"/>), the Tusko-B included, which the game does not mark as over-horizon.</summary>
        public bool VolleyMissile;
        /// <summary>A ballistic missile (Piledriver): only a long-range SAM or a strong airborne laser stops it (<see cref="Tactics.AgShotPk"/>).</summary>
        public bool Ballistic;
        /// <summary>0.22.0: glide bomb (GBM-500LR, PAB-250LR, PAB-80LR).</summary>
        public bool GlideBomb;
        /// <summary>0.22.0: high blast/pierce yield or strategic munition (GPO-2P Auger, GPO-500, Demolition, ALM-C450, AShM-300).</summary>
        public bool HeavyYield;
        /// <summary>0.22.0: external mount radar cross-section penalty (WeaponMount.RCS).</summary>
        public float MountRcs;
        /// <summary>Top speed of the munition (WeaponInfo.GetMaxSpeed()), m/s (0 = unknown).</summary>
        public float Speed;
        /// <summary>Munition's own radar cross-section in flight (0 = unknown; &lt;= 0.01 = stealth munition like PAB-80LR / GBM-500LR / AShM-300).</summary>
        public float MunitionRcs;
        /// <summary>True for powered missiles/rockets (vs unpowered glide/gravity bombs which have zero IR signature).</summary>
        public bool HasMotor;
        /// <summary>True for unpowered freefall gravity bombs (bomb &amp;&amp; !glideBomb: GPO-500, PAB-250, PAB-125, Auger).</summary>
        public bool IsGravityBomb;
        /// <summary>True for submunition dispensers (e.g. GBM-500LR carrying 12x GS25).</summary>
        public bool IsSubmunition;
        public float BlastDamage;
        public float PierceDamage;
        /// <summary>Per-unit munition cost, $M (0 = unknown).</summary>
        public float UnitCost;
        /// <summary>Per-unit munition mass, kg (0 = unknown).</summary>
        public float UnitMass;
        /// <summary>True when mounted inside an internal weapons bay (WeaponMount.missileBay).</summary>
        public bool IsInternalBay;
        /// <summary>True for optional external gunpods (competing with missiles/bombs or precluding pylons) vs dedicated internal cannons.</summary>
        public bool IsExternalGunpod;
        /// <summary>True for nuclear ordnance (GPO-N, ALND-4, Piledriver 20kt).</summary>
        public bool Nuclear;
        /// <summary>Minimum arming time in flight (<c>armDelay</c> of the bomb or missile seeker), s (0 = instant/unknown).</summary>
        public float ArmDelay;
        /// <summary>0.35: continuous power draw of a laser weapon (<c>Laser.power</c>), kW (0 = unknown).</summary>
        public float LaserPowerKw;
        /// <summary>0.35: minimum capacitor charge required for laser damage (<c>Laser.minCharge</c>), kJ (0 = none/unknown).</summary>
        public float LaserMinChargeKj;
        /// <summary>0.35: continuous power draw of an offensive jamming pod (<c>JammingPod.power</c>), kW (0 = unknown).</summary>
        public float JammerPowerKw;
        /// <summary>0.35: proximity-fuze / flak anti-missile gun (<c>Gun.proximityTimer</c>, e.g. SAH-46 Chicane flak chaingun).</summary>
        public bool Flak;
        /// <summary>Semi-active laser missile / rocket (AGR-18 Lynchpin, AGR-24 Kingpin): needs a laser designator per target.</summary>
        public bool LaserGuided;
        public bool Ignore; // cargo, troops, sling, energy, fuel tanks

        /// <summary>From this mass on a bomb counts as a heavy one, kg.</summary>
        public const float HeavyBombMass = 200f;

        /// <summary>A small glide bomb (PAB-80LR, 125 kg). Guns shot most of them down: 15 % of 112 hit, about half of the PAB-250LR (SV5).</summary>
        public bool IsLightGlideBomb => GlideBomb && !IsSubmunition && UnitMass > 0f && UnitMass < HeavyBombMass;
    }

    /// <summary>
    /// What an aircraft (or a candidate loadout) can do for each role (ROADMAP phase 5 package roles). The weapon rule is the
    /// phase 2 one (<c>PilotProfile</c>): A-A when antiAir &gt; 0 and ≥ antiSurface; an anti-radar missile when antiRadar ≥ 0.5
    /// (ARAD-116 / ARAD-45 = 1.0); a jammer is the Radar Jamming Pod; other surface weapons are A-G.
    /// </summary>
    public struct Capability
    {
        public int AaStores;
        public float AaRange;
        /// <summary>0.21.1: IR A-A missiles (IRM-S1/S2, MMR-S3): close-in WVR and light self-defence.</summary>
        public int IrAaStores;
        public float IrAaRange;
        /// <summary>0.21.1: Frontline medium-range ARH (e.g. AAM-29 Scythe): low minRange, fast boost, agile.</summary>
        public int MedAaStores;
        public float MedAaRange;
        /// <summary>0.21.1: Heavy long-range BVR / ramjet (e.g. AAM-36 Scimitar): high minRange, suited for Intercept.</summary>
        public int LongAaStores;
        public float LongAaRange;
        public int AgStores;
        public float AgRange;
        /// <summary>0.22.0: standoff A-G stores (OverHorizon / GlideBomb / range &gt;= 25 km).</summary>
        public int StandoffAgStores;
        public float StandoffAgRange;
        /// <summary>0.22.0: over-horizon anti-ship / cruise missiles.</summary>
        public int OverHorizonStores;
        /// <summary>Missiles for a long-range volley (<see cref="WeaponFacts.VolleyMissile"/>).</summary>
        public int VolleyStores;
        /// <summary>Speed (m/s) and radar cross-section summed over the over-horizon missiles, and how many of them are ballistic (<see cref="StrikeVolley"/>).</summary>
        public float OverHorizonSpeedSum;
        public float OverHorizonRcsSum;
        public int BallisticStores;
        /// <summary>0.22.0: glide bombs (GBM-500LR, PAB-250LR, PAB-80LR).</summary>
        public int GlideBombStores;
        /// <summary>Glide bombs of the smallest size (PAB-80LR), which guns shoot down (<see cref="WeaponFacts.IsLightGlideBomb"/>).</summary>
        public int LightGlideStores;
        /// <summary>0.22.0: heavy bunker/ship-busting ordnance.</summary>
        public int HeavyAgStores;
        /// <summary>0.22.0: tactical CAS / anti-armor ordnance (AGM-48/68, Kingpin, Lynchpin, light bombs).</summary>
        public int AntiArmorAgStores;
        /// <summary>0.22.0: summed external mount RCS (0 for internal bays) across all weapon types.</summary>
        public float LoadoutRcs;
        /// <summary>Count of non-ignored external weapon mounts adding measurable RCS (&gt; 0.0005 m²).</summary>
        public int ExternalMountCount;
        /// <summary>Count of stealth A-G munitions (MunitionRcs &lt;= 0.012, e.g. PAB-80LR, GBM-500LR, AGM-99, AShM-300).</summary>
        public int StealthAgStores;
        /// <summary>Count of supersonic A-G munitions (Speed &gt;= 420 m/s, e.g. Tusko-B, AShM-300, Piledriver, Kingpin).</summary>
        public int SupersonicAgStores;
        /// <summary>Count of submunition dispensers (e.g. GBM-500LR).</summary>
        public int SubmunitionAgStores;
        /// <summary>Count of heavy unpowered gravity bombs (GPO-500, PAB-250, Auger).</summary>
        public int HeavyGravityBombStores;
        /// <summary>Count of all unpowered gravity bombs.</summary>
        public int GravityBombStores;
        /// <summary>Count of gravity/glide bombs carried strictly inside internal weapon bays.</summary>
        public int InternalBombStores;
        /// <summary>Count of nuclear bombs/missiles carried.</summary>
        public int NuclearStores;
        /// <summary>True when the loadout carries internal-bay bombs with near-zero external RCS (stratobombing-ready).</summary>
        public bool HasInternalOnlyBombs => InternalBombStores > 0 && LoadoutRcs <= 0.01f;
        /// <summary>Count of powered tactical A-G missiles/rockets (AGM-48/68, Kingpin, Lynchpin).</summary>
        public int PoweredCasAgStores;
        /// <summary>Count of laser-guided A-G stores (<see cref="LaserDesignation"/>).</summary>
        public int LaserAgStores;
        /// <summary>Number of optional external gunpod mounts carried.</summary>
        public int ExternalGunpods;
        public int ArmStores;
        public float ArmRange;
        public bool Jammer;
        public float JamRange;
        /// <summary>0.22.9: true when carrying a defensive ECM / capacitor pod (<c>WeaponMount.countermeasure == true</c>).</summary>
        public bool DefensiveEcm;
        /// <summary>0.35: number of mounted defensive ECM / capacitor pods.</summary>
        public int DefensiveEcmCount;
        /// <summary>0.35: extra capacitor capacity added by mounted ECM/capacitor pods (<c>RadarJammer.capacitance</c>), kJ.</summary>
        public float ExtraCapacitanceKj;
        /// <summary>0.35: extra generator charge rate added by mounted ECM/capacitor pods (<c>RadarJammer.extraGenPower</c>).</summary>
        public float ExtraGenPower;
        public bool PointDefense;
        /// <summary>0.35: summed laser power draw across mounted laser stations, kW.</summary>
        public float LaserPowerKw;
        /// <summary>0.35: highest <c>Laser.minCharge</c> requirement among mounted lasers, kJ.</summary>
        public float LaserMinChargeKj;
        /// <summary>0.35: summed offensive jamming pod power draw, kW.</summary>
        public float JammerPowerKw;
        public bool Radome;
        /// <summary>0.35: continuous power draw of a mounted radome / aircraft radar (<c>Radar.powerDraw</c>), kW (0 = negligible/unknown).</summary>
        public float RadarPowerDrawKw;
        public float GunRange;
        /// <summary>0.35: true when carrying a proximity-fuze / flak gun (e.g. SAH-46 Chicane flak chaingun).</summary>
        public bool HasFlakGun;
        /// <summary>0.22.9: long-range guided gunship cannon (e.g. VL-49 Tarantula 76 mm Cannon, maxRange &gt;= 5 km).</summary>
        public float GunshipCannonRange;

        public const float ArmMinAntiRadar = 0.5f;

        /// <summary>Minimum laser power (kW) qualifying an energy turret for Piledriver TBM BMD (e.g. C-75 Mercator 1.1 MW vs EW-25 Medusa 120 kW).</summary>
        public const float BmdLaserMinPowerKw = 500f;

        /// <summary>True when this loadout carries a high-power BMD laser capable of engaging Piledriver TBMs at long range.</summary>
        public bool HasBmdLaser => PointDefense && LaserPowerKw >= BmdLaserMinPowerKw;

        /// <summary>A-A range from which one missile type makes an air-role loadout (radar-guided, beyond visual range).</summary>
        public const float AirRoleMinRange = 20000f;

        /// <summary>Short-range A-A missiles that make an air-role loadout without a radar missile.</summary>
        public const int AirRoleMinStores = 4;

        /// <summary>
        /// Pure classification for non-lethal recon/scout utility missiles (e.g. Eyeball Mk.II: 0 kg TNT warhead,
        /// antiAir = 0, antiRadar &gt; 0). Fails open (returns false) when prefab warhead data is unavailable so real
        /// A-A / ARAD / AGM missiles whose <c>WeaponInfo.blastDamage</c> is 0 are never mistakenly ignored.
        /// </summary>
        public static bool IsReconUtilityMissile(
            bool isMissile, bool isNuclear, bool isJammer, bool isEnergy,
            float antiAir, float weaponInfoDamage,
            bool hasPrefabMissile, float prefabYield, float prefabPierce,
            string weaponName)
        {
            if (!string.IsNullOrEmpty(weaponName)
                && weaponName.IndexOf("eyeball", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            if (!isMissile || isNuclear || isJammer || isEnergy || antiAir > 0f)
            {
                return false;
            }
            return hasPrefabMissile && prefabYield <= 0.01f && prefabPierce <= 0.01f && weaponInfoDamage <= 0.01f;
        }

        public void Add(in WeaponFacts w)
        {
            if (w.Ignore || w.Rounds <= 0)
            {
                return;
            }
            if (!w.IsInternalBay && w.MountRcs > 0.0005f)
            {
                LoadoutRcs += w.MountRcs;
                ExternalMountCount++;
            }
            if (w.Jammer)
            {
                Jammer = true;
                JamRange = Math.Max(JamRange, w.MaxRange);
                JammerPowerKw += w.JammerPowerKw;
                return;
            }
            if (w.PointDefense)
            {
                PointDefense = true;
                LaserPowerKw += w.LaserPowerKw;
                if (w.LaserMinChargeKj > LaserMinChargeKj)
                {
                    LaserMinChargeKj = w.LaserMinChargeKj;
                }
                return;
            }
            if (w.Gun)
            {
                GunRange = Math.Max(GunRange, w.MaxRange);
                if (w.Flak)
                {
                    HasFlakGun = true;
                }
                if (w.IsExternalGunpod)
                {
                    ExternalGunpods++;
                }
                // 0.22.9: long-range guided gunship cannon (e.g. Tarantula 76 mm Cannon, 500 guided shells, 16-29 km reach)
                // counts as genuine standoff CAS / anti-armor A-G firepower.
                if (w.MaxRange >= 5000f && w.AntiSurface > 0f)
                {
                    int virtualStores = Math.Max(1, Math.Min(12, w.Rounds / 25));
                    float effRange = Math.Min(w.MaxRange, 22000f);
                    GunshipCannonRange = Math.Max(GunshipCannonRange, effRange);
                    AgStores += virtualStores;
                    AntiArmorAgStores += virtualStores;
                    PoweredCasAgStores += virtualStores;
                    AgRange = Math.Max(AgRange, effRange);
                    if (effRange >= 14000f)
                    {
                        StandoffAgStores += virtualStores;
                        StandoffAgRange = Math.Max(StandoffAgRange, effRange);
                    }
                }
                return;
            }
            if (w.AntiAir > 0f && w.AntiAir >= w.AntiSurface)
            {
                AaStores += w.Rounds;
                AaRange = Math.Max(AaRange, w.MaxRange);
                if (w.IsIr || (w.MaxRange > 0f && w.MaxRange <= 18000f && w.MinRange <= 1500f))
                {
                    IrAaStores += w.Rounds;
                    IrAaRange = Math.Max(IrAaRange, w.MaxRange);
                }
                else if (Brain.Ranges.IsLongMissile(w.MaxRange) || w.MinRange > 4000f)
                {
                    LongAaStores += w.Rounds;
                    LongAaRange = Math.Max(LongAaRange, w.MaxRange);
                }
                else
                {
                    MedAaStores += w.Rounds;
                    MedAaRange = Math.Max(MedAaRange, w.MaxRange);
                }
                return;
            }
            if (w.AntiRadar >= ArmMinAntiRadar)
            {
                ArmStores += w.Rounds;
                ArmRange = Math.Max(ArmRange, w.MaxRange);
                return;
            }
            if (w.AntiSurface > 0f || w.AntiRadar > 0f || w.GroundOrdnance)
            {
                AgStores += w.Rounds;
                AgRange = Math.Max(AgRange, w.MaxRange);
                if (w.VolleyMissile)
                {
                    VolleyStores += w.Rounds;
                }
                if (w.OverHorizon)
                {
                    OverHorizonStores += w.Rounds;
                    OverHorizonSpeedSum += w.Speed * w.Rounds;
                    OverHorizonRcsSum += w.MunitionRcs * w.Rounds;
                    if (w.Ballistic)
                    {
                        BallisticStores += w.Rounds;
                    }
                }
                if (w.GlideBomb)
                {
                    GlideBombStores += w.Rounds;
                    if (w.IsLightGlideBomb)
                    {
                        LightGlideStores += w.Rounds;
                    }
                }
                if (w.OverHorizon || w.GlideBomb || w.MaxRange >= 25000f)
                {
                    StandoffAgStores += w.Rounds;
                    StandoffAgRange = Math.Max(StandoffAgRange, w.MaxRange);
                }
                if (w.HeavyYield)
                {
                    HeavyAgStores += w.Rounds;
                }
                else if (!w.OverHorizon)
                {
                    AntiArmorAgStores += w.Rounds;
                }
                if (w.MunitionRcs > 0f && w.MunitionRcs <= 0.012f)
                {
                    StealthAgStores += w.Rounds;
                }
                if (w.Speed >= 420f)
                {
                    SupersonicAgStores += w.Rounds;
                }
                if (w.IsSubmunition)
                {
                    SubmunitionAgStores += w.Rounds;
                }
                if (w.IsGravityBomb)
                {
                    GravityBombStores += w.Rounds;
                    if (w.HeavyYield || w.UnitMass >= 200f || (w.BlastDamage + w.PierceDamage >= 250f))
                    {
                        HeavyGravityBombStores += w.Rounds;
                    }
                }
                if (w.IsInternalBay && (w.IsGravityBomb || w.GlideBomb))
                {
                    InternalBombStores += w.Rounds;
                }
                if (w.Nuclear)
                {
                    NuclearStores += w.Rounds;
                }
                if (w.HasMotor && !w.OverHorizon)
                {
                    PoweredCasAgStores += w.Rounds;
                }
                if (w.LaserGuided)
                {
                    LaserAgStores += w.Rounds;
                }
            }
        }

        public bool Any => AaStores > 0 || AgStores > 0 || ArmStores > 0 || Jammer || Radome;

        /// <summary>
        /// True when this aircraft still has usable A-G ordnance for a strike against <paramref name="threatRange"/> /
        /// <paramref name="kind"/>. Matches <c>FactionDirector.Unable</c> (<c>winchester_standoff</c>) so standoff bombers
        /// that expended cruise missiles (leaving only short-range gravity bombs) are not immediately re-assigned.
        /// </summary>
        public bool CanFlyStrike(float threatRange, StrikeKind kind, bool suppressed = false)
        {
            if (AgStores <= 0)
            {
                return false;
            }
            bool needsStandoff = kind == StrikeKind.AntiShip
                || (!suppressed && (threatRange > 10000f || kind == StrikeKind.Standoff));
            return !(needsStandoff && StandoffAgStores == 0 && AgRange < Math.Max(12000f, threatRange * 0.85f));
        }

        public float Fit(MissionType role, float threatRange) => Fit(role, threatRange, StrikeKind.General);

        public float Fit(MissionType role, float threatRange, StrikeKind kind)
            => Fit(role, threatRange, kind, default, default, false);

        /// <summary>
        /// How well this fits <paramref name="role"/> (0 = cannot fly it). <paramref name="threatRange"/> is the reach of the threat
        /// to suppress (SEAD must outrange it; a jammer's vanilla orbit, half its range, must stay outside it).
        /// Accounts for <paramref name="kind"/>, known <paramref name="target"/> air defence / cluster profile, and
        /// <paramref name="carrier"/> speed/maneuverability kinematics.
        /// </summary>
        public float Fit(MissionType role, float threatRange, StrikeKind kind, in TargetProfile target,
            in AirframeKinematics carrier, bool kinematicsEnabled = true)
        {
            switch (role)
            {
                case MissionType.Strike:
                    if (AgStores <= 0)
                    {
                        return 0f;
                    }
                    if (carrier.Known && carrier.LaserDesignators == 0 && LaserAgStores >= AgStores)
                    {
                        return 0f; // only laser-guided stores and nothing to guide them with
                    }
                    float baseScore = 1f + Math.Min(AgRange, 60000f) / 20000f;
                    bool volley = target.RewardVolley && OverHorizonStores > 0;
                    float volleyKills = volley ? StrikeVolley.ExpectedKills(in this, in target) : 0f;
                    switch (kind)
                    {
                        case StrikeKind.AntiShip:
                            if (OverHorizonStores > 0)
                            {
                                baseScore += 2.2f;
                            }
                            else if (GlideBombStores > 0 || HeavyAgStores > 0)
                            {
                                baseScore += 1.0f;
                            }
                            else
                            {
                                baseScore *= 0.45f;
                            }
                            break;
                        case StrikeKind.Fortified:
                            if (HeavyAgStores > 0 || OverHorizonStores > 0)
                            {
                                baseScore += 1.4f;
                            }
                            else if (GlideBombStores > 0)
                            {
                                baseScore += 0.6f;
                            }
                            break;
                        case StrikeKind.AntiArmor:
                            if (PoweredCasAgStores > 0)
                            {
                                baseScore += target.TargetMobile ? 1.6f : 1.3f;
                            }
                            else if (AntiArmorAgStores > 0 || GlideBombStores > 0)
                            {
                                baseScore += 1.05f;
                            }
                            else if (OverHorizonStores > 0)
                            {
                                // Save expensive cruise missiles for ships / fortified targets, unless there is money and many targets.
                                baseScore *= volleyKills >= 3f ? 0.85f : 0.55f;
                            }
                            break;
                        case StrikeKind.Standoff:
                            if (StandoffAgStores > 0)
                            {
                                baseScore += 1.6f;
                            }
                            break;
                    }
                    // SV5: guns shoot down light glide bombs, so a load of them earns no glide-bomb bonus there.
                    bool gunsStopLoad = target.HasPointDef && LightGlideStores * 2 > AgStores;
                    if (gunsStopLoad)
                    {
                        baseScore *= 0.65f;
                    }
                    // Target air-defence survivability & saturation bonuses (boltstrike / CIWS / laser / IR-only / clusters).
                    if (target.HasRadarSam && !target.SuppressedBySead)
                    {
                        if (StealthAgStores > 0) baseScore *= 1.25f;
                        if (SupersonicAgStores > 0) baseScore *= 1.15f;
                        if (GravityBombStores > 0 && StandoffAgStores == 0 && StealthAgStores == 0) baseScore *= 0.45f;
                    }
                    else if (target.HasIrSam && !target.HasRadarSam && GlideBombStores > 0 && !gunsStopLoad)
                    {
                        baseScore *= 1.22f; // IR-invisible glide bombs
                    }
                    if (volley && SubmunitionAgStores == 0)
                    {
                        baseScore *= StrikeVolley.Factor(volleyKills);
                    }
                    else if (target.HasPointDef || target.ClusterSize >= 3)
                    {
                        if (SubmunitionAgStores > 0) baseScore *= 1.25f;
                        else
                        {
                            // One or two designators cannot turn a rocket pod into a saturating volley.
                            bool fewDesignators = kinematicsEnabled && carrier.Known
                                && LaserDesignation.CannotSaturate(carrier.LaserDesignators);
                            if (AgStores - (fewDesignators ? LaserAgStores : 0) >= 8) baseScore *= 1.18f;
                        }
                    }
                    // Carrier kinematics & coherence check (e.g. penalize slow Brawler carrying heavy gravity bombs + gunpods).
                    if (kinematicsEnabled && carrier.Known)
                    {
                        if (carrier.IsSlowAttacker)
                        {
                            if (HeavyGravityBombStores > 0 && ExternalGunpods > 0)
                            {
                                baseScore *= 0.30f; // anti-Frankenstein: slow attacker with both heavy bombs and gunpods
                            }
                            else if (HeavyGravityBombStores > 0 && PoweredCasAgStores == 0)
                            {
                                baseScore *= target.HasAnyAd ? 0.35f : 0.60f;
                            }
                        }
                        else if (carrier.IsFastJet && GlideBombStores > 0 && !gunsStopLoad)
                        {
                            baseScore *= 1.12f;
                        }
                        if (LaserAgStores > 0)
                        {
                            float laserShare = Math.Min(1f, LaserAgStores / (float)AgStores);
                            baseScore *= 1f + (LaserDesignation.Factor(carrier.LaserDesignators, target.ClusterSize) - 1f) * laserShare;
                        }
                        if (!carrier.HasIntegratedEcm && DefensiveEcm)
                        {
                            baseScore *= 1.06f;
                        }
                    }
                    if (AaStores >= 2)
                    {
                        baseScore *= 1.10f; // 0.22.9: reward Strike loadouts carrying self-defence A-A missiles
                    }
                    baseScore *= EnergyPowerFactor(in carrier);
                    float effThreat = target.EffectiveRadarRange > 0f ? target.EffectiveRadarRange : threatRange;
                    if (effThreat > 0f)
                    {
                        // Reward standoff A-G weapons that outrange known target air defence, without crushing tactical AGMs
                        // (AGM-68 15 km / AGM-48 10 km) under a -85% cliff when threats are Boltstrike-class or SEAD-suppressed.
                        if (AgRange >= effThreat * 0.9f)
                        {
                            return baseScore + 1.1f;
                        }
                        if (PoweredCasAgStores > LaserAgStores && AgRange >= 9000f) // rockets reach 6-8 km: not a standoff weapon
                        {
                            if (effThreat <= 20000f || target.SuppressedBySead)
                            {
                                return baseScore * (target.SuppressedBySead ? 0.92f : 0.72f);
                            }
                            return baseScore * 0.38f;
                        }
                        return baseScore * 0.15f;
                    }
                    return baseScore;
                case MissionType.Sead:
                    if (ArmStores <= 0 || ArmRange < threatRange * 1.05f)
                    {
                        return 0f;
                    }
                    {
                        // SEAD strongly values ARAD capacity (so 4+ ARAD Medusa/Vortex/Ifrit/Alkyon beat 2-ARAD Revokers),
                        // Jammer + PointDefense, and rewards DEAD follow-up A-G ordnance on combat SEAD jets.
                        float sead = 1f + Math.Min(ArmRange - threatRange, 60000f) / 20000f
                            + Math.Min(ArmStores, 8) * 0.45f
                            + (Jammer ? 0.85f : 0f)
                            + (PointDefense ? 0.35f : 0f);
                        if (ArmStores <= 2)
                        {
                            sead *= 0.65f;
                        }
                        if (AgStores > 0 && !(kinematicsEnabled && carrier.Known && carrier.IsSupportAirframe))
                        {
                            sead += 0.25f;
                        }
                        if (Radome)
                        {
                            sead *= 0.55f;
                        }
                        if (kinematicsEnabled && carrier.Known && carrier.IsSupportAirframe && !Jammer)
                        {
                            sead *= 0.30f;
                        }
                        return sead * EnergyPowerFactor(in carrier);
                    }
                case MissionType.Soj:
                    // Allow standoff jammers to suppress SAMs up to 1.25x jam range (e.g. 50 km JammingPod1 vs 50 km StratoLance R9
                    // from 42-46 km standoff/NOE/stealth orbit), matching ProduceSupport and FactionDirector.Advance.
                    return Jammer && (threatRange <= 0f || JamRange >= threatRange * 0.80f)
                        ? (1f + JamRange / 100000f + (Radome ? 0.35f : 0f) + (PointDefense ? 0.35f : 0f)) * EnergyPowerFactor(in carrier)
                        : 0f;
                case MissionType.Awacs:
                    if (!Radome)
                    {
                        return 0f;
                    }
                    {
                        int capPods = DefensiveEcmCount > 0 ? Math.Min(DefensiveEcmCount, 2) : (DefensiveEcm ? 1 : 0);
                        float awacs = 2.0f
                            + (Jammer ? 0.5f : 0f)
                            + (PointDefense ? 0.85f : 0f)
                            + (ExtraCapacitanceKj > 0f && (PointDefense || Jammer || RadarPowerDrawKw >= 50f) ? 0.25f * capPods : 0f)
                            + (ExtraGenPower > 0f && (PointDefense || RadarPowerDrawKw >= 50f) ? 0.30f * capPods : 0f)
                            - (AgStores > 0 ? 0.5f : 0f);
                        return Math.Max(0.1f, awacs) * EnergyPowerFactor(in carrier);
                    }
                case MissionType.Escort:
                case MissionType.Cap:
                    // Frontline air superiority / escort: prefer agile medium-range ARH (Scythe) + IR mix over heavy long-range ramjets (Scimitar).
                    // A radome-equipped AWACS or dedicated EW/support airframe is never a fighter either.
                    if (Radome || (kinematicsEnabled && carrier.Known && carrier.IsSupportAirframe)
                        || AaStores <= 0 || (AaRange < AirRoleMinRange && AaStores < AirRoleMinStores))
                    {
                        return 0f;
                    }
                    {
                        float clean = AgStores > 0 || ArmStores > 0 ? 0.30f : 1f;
                        float ecmBonus = kinematicsEnabled && carrier.Known && !carrier.HasIntegratedEcm && DefensiveEcm ? 1.06f : 1f;
                        float medScore = MedAaStores > 0 ? 1.8f + Math.Min(MedAaRange, 55000f) / 40000f + (IrAaStores > 0 ? 0.35f : 0f) : 0f;
                        float irOnly = MedAaStores == 0 && LongAaStores == 0 ? 1.0f + Math.Min(IrAaRange, 18000f) / 20000f : 0f;
                        float longOnly = MedAaStores == 0 && LongAaStores > 0 ? (1.0f + Math.Min(LongAaRange, 100000f) / 80000f) * 0.60f : 0f;
                        float best = Math.Max(medScore, Math.Max(irOnly, longOnly));
                        if (kinematicsEnabled && carrier.Known && carrier.IsSlowAttacker && MedAaStores == 0 && LongAaStores == 0)
                        {
                            best *= 0.35f;
                        }
                        return best * clean * ecmBonus;
                    }
                case MissionType.Intercept:
                    // Long-range interception values reach (Scimitar + Scythe). Never assign support/EW/bomber airframes.
                    if (Radome || (kinematicsEnabled && carrier.Known && carrier.IsSupportAirframe)
                        || AaStores <= 0 || (AaRange < AirRoleMinRange && AaStores < AirRoleMinStores))
                    {
                        return 0f;
                    }
                    return (1f + Math.Min(AaRange, 100000f) / 45000f) * (AgStores > 0 || ArmStores > 0 ? 0.30f : 1f);
                default:
                    return 0f;
            }
        }

        /// <summary>
        /// 0.35: evaluates capacitor + laser / jammer power synergy on a full loadout.
        /// Penalizes mounting a laser whose <c>minCharge</c> cannot be met by <c>BaseMaxChargeKj + ExtraCapacitanceKj</c>,
        /// and rewards pairing extra capacitor/ECM pods with high-power lasers or offensive jammers.
        /// </summary>
        public float EnergyPowerFactor(in AirframeKinematics carrier)
        {
            bool powerHungryRadar = Radome && RadarPowerDrawKw >= 50f;
            if (!PointDefense && !Jammer && !powerHungryRadar)
            {
                return 1f;
            }
            float f = 1f;
            float totalCap = carrier.BaseMaxChargeKj + ExtraCapacitanceKj;
            bool hasCapPod = DefensiveEcm || ExtraCapacitanceKj > 0f;
            if (PointDefense)
            {
                if (LaserMinChargeKj > 0f && (carrier.BaseMaxChargeKj > 0f || ExtraCapacitanceKj > 0f))
                {
                    if (totalCap < LaserMinChargeKj * 1.1f)
                    {
                        f *= 0.35f; // insufficient capacitance to sustain laser damage
                    }
                    else if (hasCapPod)
                    {
                        f *= 1.22f; // capacitor + laser synergy
                    }
                }
                else if (hasCapPod)
                {
                    f *= 1.15f;
                }
            }
            if (powerHungryRadar)
            {
                if (hasCapPod)
                {
                    bool dualGen = ExtraGenPower > 0f && DefensiveEcmCount >= 2;
                    f *= dualGen ? 1.32f : (ExtraGenPower > 0f ? 1.20f : 1.12f);
                }
                else if (PointDefense && carrier.BaseMaxChargeKj > 0f)
                {
                    // Power-hungry radome + laser with zero extra capacitors risks starving both systems.
                    f *= 0.78f;
                }
            }
            if (Jammer && hasCapPod)
            {
                f *= 1.10f;
            }
            return f;
        }
    }
}

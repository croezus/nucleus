using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// Known air-defence and physical characteristics of a strike target area (built strictly from the faction's shared tracking
    /// database + <c>AirDefenceTypes</c>, zero cheating). Guides per-munition survivability, saturation, and cost-fit scoring.
    /// </summary>
    public struct TargetProfile
    {
        public int RadarSamCount;
        public float MaxRadarSamRange;
        public int IrSamCount;
        public float MaxIrSamRange;
        /// <summary>SPAAG, CRAM, ship CIWS, and autocannon air-defence units covering the target.</summary>
        public int PointDefCount;
        /// <summary>High-energy laser CIWS units (e.g. HLT-HEL, MSV LADS, Cursor LFD) covering the target.</summary>
        public int LaserAdCount;
        /// <summary>Number of known enemy ground/naval units in the target cluster (1 = single target).</summary>
        public int ClusterSize;
        /// <summary>Known enemy ground / naval units within <see cref="StrikeVolley.Radius"/>, at most <see cref="StrikeVolley.MaxTargets"/> (0 = not counted).</summary>
        public int TargetsInReach;
        /// <summary>The side has money to spare: a loadout is worth more the more targets its missiles destroy (<see cref="StrikeVolley"/>).</summary>
        public bool RewardVolley;
        public bool TargetHardened;
        public bool TargetArmored;
        /// <summary>The target itself is an air-defence unit.</summary>
        public bool TargetIsAirDefence;
        /// <summary>A Stratolance-class SAM or an airborne laser can stop ballistic missiles there.</summary>
        public bool BallisticDefence;
        public bool TargetMobile;
        /// <summary>True when SEAD / SOJ is suppressing the target's radar air defence.</summary>
        public bool SuppressedBySead;

        public bool HasRadarSam => RadarSamCount > 0 || MaxRadarSamRange > 0f;
        public bool HasIrSam => IrSamCount > 0 || MaxIrSamRange > 0f;
        public bool HasPointDef => PointDefCount > 0 || LaserAdCount > 0;
        public bool HasAnyAd => HasRadarSam || HasIrSam || HasPointDef;

        /// <summary>Effective non-suppressed radar SAM reach, m.</summary>
        public float EffectiveRadarRange => SuppressedBySead ? MaxRadarSamRange * 0.45f : MaxRadarSamRange;
    }

    /// <summary>
    /// Kinematic and stealth profile of the carrying airframe (purely from prefab/parameters, zero hardcoded names).
    /// Drives carrier-dependent glide-bomb reach, slow-attacker gravity-bomb penalties, and stealth bay preference.
    /// </summary>
    public struct AirframeKinematics
    {
        public bool Known;
        /// <summary>Level top speed, m/s (e.g. Brawler ~205 m/s, Cricket ~150 m/s, Revoker/Vortex/Ifrit ~450-550 m/s).</summary>
        public float MaxSpeed;
        /// <summary>Sustained turn proxy (cornerSpeed / turningRadius), rad/s.</summary>
        public float TurnRate;
        /// <summary>Max thrust-to-weight ratio.</summary>
        public float ThrustWeight;
        /// <summary>Clean radar cross-section (<c>definition.radarSize</c>; &lt; <see cref="SortieChoice.StealthRcsMax"/> = stealth).</summary>
        public float CleanRcs;
        public bool IsHelo;
        /// <summary>True for dedicated EW / AWACS / strategic bomber support airframes (e.g. EW-25 Medusa, C-75 Mercator, SFB-81 Darkreach) that must never fly fighter roles.</summary>
        public bool IsSupportAirframe;
        public bool HasInternalGun;
        /// <summary>0.22.9: true when the airframe has a built-in radar jammer (false for Cricket, Tarantula, Ibis).</summary>
        public bool HasIntegratedEcm;
        /// <summary>0.35: base onboard <c>PowerSupply.maxCharge</c> in kJ (0 = no power supply / unknown).</summary>
        public float BaseMaxChargeKj;
        /// <summary>0.35: base onboard <c>PowerSupply.chargePerRPM</c> (0 = unknown).</summary>
        public float BaseChargePerRpm;
        /// <summary>Targets the aircraft can lase at once (<c>LaserDesignator.maxTargets</c>); 0 = none, <see cref="LaserDesignation.Unknown"/> = unreadable.</summary>
        public int LaserDesignators;

        /// <summary>A slow CAS platform. A low thrust-to-weight ratio also counts, but not for a stealth jet: the Darkreach (300 m/s, T/W 0.55) is a
        /// strategic bomber and flies long ways with standoff weapons (EC21). <c>maxSpeed</c> alone cannot tell it from the Mercator.</summary>
        public bool IsSlowAttacker => Known && (IsHelo || MaxSpeed < 245f || (ThrustWeight > 0f && ThrustWeight < 0.62f && !IsStealth));
        public bool IsFastJet => Known && !IsHelo && MaxSpeed >= 320f;
        public bool IsStealth => IsStealthBelow(SortieChoice.StealthRcsMax);
        public bool IsStealthBelow(float maxRcs) => SortieChoice.IsStealthRcs(CleanRcs, maxRcs);
    }

    /// <summary>
    /// High-level loadout doctrine chosen for a composed sortie so pylons harmonize around one coherent delivery profile
    /// instead of mixing incompatible weapons (e.g. external gunpods + heavy gravity bombs, or 60 km cruise + 4 km bombs).
    /// </summary>
    public enum LoadoutArchetype : byte
    {
        Balanced,
        /// <summary>Over-the-horizon cruise / supersonic standoff missiles (AShM-300, AGM-99, ALM-C450, Tusko-B).</summary>
        StandoffCruise,
        /// <summary>Stealth / high-count glide-bomb swarm (PAB-80LR, PAB-250LR, GBM-500LR) to saturate AD or clusters.</summary>
        GlideSwarm,
        /// <summary>Powered tactical CAS missiles &amp; laser rockets (AGM-68, AGM-48, Kingpin, Lynchpin).</summary>
        PrecisionCas,
        /// <summary>Slow-attacker gunship: optional heavy gunpod + powered CAS missiles/rockets (never heavy gravity bombs).</summary>
        GunshipCas,
        /// <summary>Heavy freefall / bunker-busting ordnance for uncontested or SEAD-suppressed fortified targets.</summary>
        HeavyBombing,
        /// <summary>Internal-bay-only stealth stratobombing (GPO-500, GPO-N, PAB-80LR/125/250; zero external pylons).</summary>
        Stratobomb,
        /// <summary>A raid on a surface target: one low pass, everything released at once, few external stores (<see cref="RaidLoadout"/>).</summary>
        RaidLow,
        /// <summary>A raid on an aircraft: radar missiles and two infrared ones, nothing for the ground.</summary>
        RaidAir,
    }

    /// <summary>Live-tunable parameters for the loadout rework (config <c>[Director.Loadout]</c>).</summary>
    public struct LoadoutTuning
    {
        /// <summary>Always compose target-tailored loadouts alongside vanilla standard presets.</summary>
        public bool SmartCompose;
        /// <summary>Maximum top-ranked candidates eligible for stochastic selection (1 = strict argmax).</summary>
        public int TopK;
        /// <summary>Minimum score fraction of the best candidate eligible for Top-K selection.</summary>
        public float DiversityBand;
        /// <summary>Exponent applied to normalized score ratio in Top-K weighting (lower = more variety).</summary>
        public float DiversityExponent;
        /// <summary>With good money, aircraft types below this share of the best type's quality do not fly (0 = off, <see cref="EconomyEvaluator.PrefersTopAirframes"/>).</summary>
        public float TopAirframeBand;
        /// <summary>Soft penalty per recent sortie using the same primary weapon key (0 = off).</summary>
        public float RecentPenalty;
        /// <summary>Enable airframe speed/turn/TWR weapon preference and anti-Frankenstein coherence.</summary>
        public bool KinematicsPreference;
        /// <summary>Keep external wing pylons empty on stealth airframes that have internal bays capable of the mission.</summary>
        public bool PreserveStealthBays;
        /// <summary>Maximum RCS considered meaningfully stealthy when choosing stealth loadouts (default 0.025).</summary>
        public float StealthRcsMax;

        public static LoadoutTuning Default => new LoadoutTuning
        {
            SmartCompose = true,
            TopK = 3,
            DiversityBand = 0.62f,
            DiversityExponent = 1.5f,
            TopAirframeBand = SortieChoice.DefaultTopAirframeBand,
            RecentPenalty = 0.22f,
            KinematicsPreference = true,
            PreserveStealthBays = true,
            StealthRcsMax = SortieChoice.StealthRcsMax,
        };
    }

    /// <summary>
    /// Physics-driven munition survivability, saturation, kinematics, and Top-K selection engine.
    /// Evaluates whether a weapon can reach the target, penetrate its known air defence, saturate CIWS/lasers/clusters,
    /// and match the carrying airframe's speed, maneuverability, stealth, and loadout coherence.
    /// </summary>
    public static class LoadoutEvaluator
    {
        /// <summary>From this unit cost ($M, the game's unit) a munition is overkill on a soft target without radar SAMs.</summary>
        private const float ExpensiveMunitionCost = 1f;

        /// <summary>Rank multipliers for Top-1 / Top-2 / Top-3 candidates so #2 and #3 appear organically without picking junk.</summary>
        private static readonly float[] RankWeights = { 1.00f, 0.72f, 0.48f, 0.30f, 0.20f };

        public static string ArchetypeName(LoadoutArchetype a)
        {
            switch (a)
            {
                case LoadoutArchetype.StandoffCruise: return "standoff_cruise";
                case LoadoutArchetype.GlideSwarm: return "glide_swarm";
                case LoadoutArchetype.PrecisionCas: return "precision_cas";
                case LoadoutArchetype.GunshipCas: return "gunship_cas";
                case LoadoutArchetype.HeavyBombing: return "heavy_bombing";
                case LoadoutArchetype.Stratobomb: return "stratobomb";
                case LoadoutArchetype.RaidLow: return "raid_low";
                case LoadoutArchetype.RaidAir: return "raid_air";
                default: return "balanced";
            }
        }

        /// <summary>
        /// 0.35: returns true when a hardpoint bay should be kept explicitly empty during AWACS loadout composition
        /// (e.g. C-75 Mercator Cargo Bay, so mutually exclusive Forward/Rear Drop Bays remain free for dual Power Modules).
        /// </summary>
        public static bool ShouldLeaveBayEmptyForAwacs(
            bool isCargoBay, bool bayHasAwacsCore, bool bayHasPowerModule,
            bool precludesPowerOrCoreBay, int precludedPowerBayCount)
        {
            if (bayHasAwacsCore)
            {
                return false;
            }
            if (isCargoBay)
            {
                // Always keep Cargo Bay empty on AWACS when it precludes drop bays with power modules or does not carry a power module itself.
                return !bayHasPowerModule || precludedPowerBayCount >= 1;
            }
            if (precludesPowerOrCoreBay && !bayHasPowerModule)
            {
                return true;
            }
            // If a non-core bay precludes 2+ power-module drop bays (e.g. Forward + Rear Drop Bays), leave it empty to mount both.
            return precludedPowerBayCount >= 2;
        }

        /// <summary>
        /// Effective kinematic reach of a weapon when launched from <paramref name="carrier"/>.
        /// Glide bombs depend heavily on carrier launch speed and altitude; slow propfans/helicopters get much shorter glide range
        /// than supersonic jets.
        /// </summary>
        public static float EffectiveRange(in WeaponFacts w, in AirframeKinematics carrier)
        {
            float range = w.MaxRange;
            if (range <= 0f)
            {
                return 0f;
            }
            if (w.GlideBomb && carrier.Known)
            {
                if (carrier.IsHelo)
                {
                    return range * 0.25f;
                }
                // Scale glide range smoothly from ~0.45x at 150 m/s to ~1.05x at 420+ m/s.
                float t = Clamp01((carrier.MaxSpeed - 150f) / 270f);
                return range * (0.45f + 0.60f * t);
            }
            if (w.IsGravityBomb && carrier.Known && carrier.MaxSpeed < 250f)
            {
                // Slow aircraft cannot toss gravity bombs from afar.
                return range * 0.65f;
            }
            return range;
        }

        /// <summary>
        /// 4th-root radar detection-range multiplier caused by adding <paramref name="addedRcs"/> of external mounts onto
        /// an airframe with clean RCS <paramref name="cleanRcs"/> (<c>((cleanRcs + addedRcs) / cleanRcs)^0.25</c>).
        /// Returns 1.0 when internal-only or unknown.
        /// </summary>
        public static float RcsBlowupFactor(float cleanRcs, float addedRcs)
        {
            if (cleanRcs <= 0f || addedRcs <= 0.0005f)
            {
                return 1f;
            }
            return (float)Math.Pow((cleanRcs + addedRcs) / cleanRcs, 0.25);
        }

        /// <summary>
        /// Evaluates a single hardpoint mount option for a composed loadout, accounting for:
        /// 1) Reach vs target air defence (carrier-scaled for glide bombs + stealth RCS scaling);
        /// 2) Penetration vs Radar SAM / IR SAM / SPAAG / CIWS / Laser;
        /// 3) Salvo saturation / spam efficiency vs air defence and multi-unit clusters;
        /// 4) Cost/damage fit, target mobility, and stealth bay preservation;
        /// 5) Carrier speed/maneuverability preference and anti-Frankenstein loadout coherence.
        /// </summary>
        public static float ScoreMount(in WeaponFacts w, in Capability mountCap, MissionType role, StrikeKind kind,
            in TargetProfile target, in AirframeKinematics carrier, in Capability current, LoadoutArchetype archetype,
            bool kinematicsEnabled = true, bool reserveSelfDefAa = false,
            bool laserAvailable = false, bool capacitorAvailable = false, float radomePowerDrawKw = 0f,
            bool preserveStealthBays = false, bool allowExternalSeadJammer = false,
            float stealthRcsMax = SortieChoice.StealthRcsMax, float capacitorKj = DefaultCapacitorKj)
        {
            // Keep external wing pylons empty on stealth airframes (CleanRcs < stealthRcsMax) with internal mission bays
            // (e.g. Alkyon AB-4, Vortex, Ifrit) whenever adding the mount would break stealth RCS or blow up detection range,
            // except when SOJ/AWACS requires an external pod or when SEAD has no friendly EW/SOJ airborne and needs one jammer pod.
            if (preserveStealthBays && !carrier.IsHelo && carrier.IsStealthBelow(stealthRcsMax) && !w.IsInternalBay
                && !(w.Gun && !w.IsExternalGunpod) && !mountCap.PointDefense && !mountCap.DefensiveEcm
                && role != MissionType.Soj && role != MissionType.Awacs)
            {
                bool seadJammerException = allowExternalSeadJammer && role == MissionType.Sead && w.Jammer && !current.Jammer;
                // An EW airframe (Medusa) with its pod mounted is no longer clean, so the free pylons carry ARADs (tracker #72).
                bool seadArmException = role == MissionType.Sead && carrier.IsSupportAirframe && current.Jammer && mountCap.ArmStores > 0;
                if (!seadJammerException && !seadArmException)
                {
                    if (w.MountRcs <= 0.0005f)
                    {
                        // External wing pylon with unreported/zero mount RCS (e.g. 0.35 GBM-500LR): keep external pylons empty on stealth jets.
                        return 0f;
                    }
                    float projectedRcs = carrier.CleanRcs + current.LoadoutRcs + w.MountRcs;
                    if (!SortieChoice.IsStealthRcs(projectedRcs, stealthRcsMax)
                        || RcsBlowupFactor(carrier.CleanRcs, w.MountRcs) >= 1.35f)
                    {
                        return 0f;
                    }
                }
            }
            if (RaidLoadout.IsRaid(archetype))
            {
                if (mountCap.DefensiveEcm)
                {
                    // A pod under the wing of a stealth jet that jams by itself costs more than it brings.
                    return current.DefensiveEcm || (carrier.HasIntegratedEcm && carrier.IsStealthBelow(stealthRcsMax)) ? 0f : RaidLoadout.EcmPodScore;
                }
                float factor = RaidLoadout.Factor(in w, in mountCap, archetype, kind, in current);
                return factor <= 0f ? 0f : factor * ScoreMount(in w, in mountCap, role, kind, in target, in carrier, in current,
                    LoadoutArchetype.Balanced, kinematicsEnabled, false, laserAvailable, capacitorAvailable, radomePowerDrawKw,
                    preserveStealthBays, allowExternalSeadJammer, stealthRcsMax, capacitorKj);
            }
            // 0.22.9 / 0.35: defensive ECM / capacitor pods.
            // Strongly pair capacitor/APU pods with power-hungry radomes (e.g. C-75 Mercator), lasers, and offensive jammers,
            // scaling pod count to the combined capacitance / generator budget instead of a fixed 2-pod cap.
            if (mountCap.DefensiveEcm)
            {
                if (archetype == LoadoutArchetype.Stratobomb)
                {
                    return 0f;
                }
                float radarDraw = Math.Max(current.RadarPowerDrawKw, radomePowerDrawKw);
                bool energyDemand = current.PointDefense || current.Jammer || laserAvailable
                    || radarDraw >= 50f || role == MissionType.Awacs || role == MissionType.Soj;
                if (energyDemand)
                {
                    int capCount = current.DefensiveEcmCount > 0 ? current.DefensiveEcmCount : (current.DefensiveEcm ? 1 : 0);
                    float totalCap = carrier.BaseMaxChargeKj + current.ExtraCapacitanceKj;
                    float genBonus = mountCap.ExtraGenPower > 0f ? 4f : 0f;
                    if (capCount == 0)
                    {
                        return 34f + genBonus;
                    }
                    int maxPods = (role == MissionType.Awacs || role == MissionType.Soj || radarDraw >= 50f) ? 4 : 2;
                    float desiredCap = Math.Max(
                        laserAvailable ? 1500f : 0f,
                        current.LaserMinChargeKj * 3.0f + current.LaserPowerKw * 1.5f + radarDraw * 6.0f);
                    bool highDemand = current.LaserPowerKw >= 400f || radarDraw >= 50f
                        || (role == MissionType.Awacs && (mountCap.ExtraGenPower > 0f || laserAvailable || current.PointDefense || radarDraw > 0f))
                        || (current.LaserMinChargeKj > 0f && totalCap < current.LaserMinChargeKj * 2.5f)
                        || (desiredCap > 0f && totalCap < desiredCap);
                    if (capCount < maxPods && (highDemand || (desiredCap > 0f && totalCap < desiredCap)))
                    {
                        // Decaying priority for 2nd / 3rd / 4th capacitor pod so primary weapons/radome still win their slots.
                        float baseScore = capCount == 1 ? 24f : (capCount == 2 ? 18f : 14f);
                        return baseScore + genBonus;
                    }
                    return 0f;
                }
                return (!carrier.HasIntegratedEcm && !current.DefensiveEcm) ? 30f : 0f;
            }
            if (mountCap.Radome)
            {
                if (archetype == LoadoutArchetype.Stratobomb)
                {
                    return 0f;
                }
                switch (role)
                {
                    case MissionType.Awacs: return 20f;
                    case MissionType.Soj: return 16f;
                    case MissionType.Sead: // SEAD and strike preserve stealth RCS, weight, power, and cost — never mount radome
                    case MissionType.Strike: return 0f;
                    default: return 0f;
                }
            }
            if (role != MissionType.Strike)
            {
                return ScoreNonStrikeMount(in w, in mountCap, role, in carrier, in current, kinematicsEnabled,
                    capacitorKj, capacitorAvailable);
            }
            if (archetype == LoadoutArchetype.Stratobomb)
            {
                return ScoreStratobombMount(in w, in mountCap, kind, in target, in current);
            }

            // Anti-Frankenstein coherence: external gunpods and heavy gravity bombs never mix on the same aircraft.
            if (kinematicsEnabled)
            {
                if (w.IsExternalGunpod && (current.HeavyGravityBombStores > 0 || current.StandoffAgStores > 0))
                {
                    return 0f;
                }
                if (w.IsGravityBomb && current.ExternalGunpods > 0)
                {
                    return 0f;
                }
                // Never waste pylons on short-range gravity bombs when carrying standoff cruise missiles into air defence.
                if (w.IsGravityBomb && current.OverHorizonStores > 0 && (target.HasRadarSam || kind == StrikeKind.Standoff || kind == StrikeKind.AntiShip))
                {
                    return 0f;
                }
            }

            // Dedicated zero-penalty internal gun (e.g. Brawler 35mm, Vortex/Revoker 20mm, Ifrit 27mm, Ibis door guns)
            // or long-range gunship cannon (Tarantula 76mm): always beneficial, zero pylon/stealth/drag penalty.
            if (w.Gun && !w.IsExternalGunpod)
            {
                if (w.MaxRange >= 5000f && w.AntiSurface > 0f)
                {
                    return 22f; // Tarantula 76mm guided cannon is a premier standoff gunship weapon
                }
                float gunScore = 3.0f + w.AntiSurface * 1.2f + w.AntiAir * 0.4f;
                if (w.Flak)
                {
                    // 0.35: SAH-46 Chicane proximity-fuze flak chaingun intercepts incoming missiles;
                    // strongly favor flak in contested air-defence airspace.
                    gunScore += target.HasAnyAd ? 4.5f : (carrier.IsHelo ? 1.0f : 0.5f);
                }
                return gunScore;
            }

            // Optional external gunpod (e.g. Brawler 30mm / 57mm centerline pod) or Tarantula 76mm forward-bay cannon.
            if (w.IsExternalGunpod)
            {
                if (w.MaxRange >= 5000f && w.AntiSurface > 0f)
                {
                    // 0.22.9: Tarantula 76mm forward-bay cannon competes with cargo options, so IsExternalGunpod is true,
                    // yet it is the signature standoff gunship weapon (16-29 km). Always strongly prefer it for CAS/Strike.
                    return target.EffectiveRadarRange > 22000f ? 8f : 24f;
                }
                if (!kinematicsEnabled || current.ExternalGunpods > 0)
                {
                    return 0f;
                }
                if (carrier.IsFastJet || target.EffectiveRadarRange > 10000f || kind == StrikeKind.AntiShip || kind == StrikeKind.Standoff)
                {
                    return 0f;
                }
                if (archetype == LoadoutArchetype.GunshipCas)
                {
                    return 16f;
                }
                if (archetype == LoadoutArchetype.PrecisionCas && carrier.IsSlowAttacker && !target.HasRadarSam)
                {
                    return 7f;
                }
                return 0f;
            }

            if (mountCap.PointDefense)
            {
                return ScoreLaserMount(in w, role, target.HasAnyAd, in carrier, in current, capacitorAvailable, capacitorKj);
            }

            // Primary A-G ordnance evaluation.
            if (mountCap.AgStores > 0)
            {
                bool lased = w.LaserGuided && carrier.Known;
                if (lased && carrier.LaserDesignators == 0)
                {
                    return 0f; // nothing to guide it with
                }
                lased &= kinematicsEnabled;
                float effRange = EffectiveRange(in w, in carrier);
                float score = 10f + Math.Min(effRange, 50000f) / 7500f + Math.Min(w.Rounds, 10) * 0.55f;

                score *= ReachFactor(in w, effRange, in target, in carrier, stealthRcsMax);
                score *= PenetrationFactor(in w, in target);
                score *= SaturationFactor(in w, in target, lased && LaserDesignation.CannotSaturate(carrier.LaserDesignators));
                score *= TargetMatchFactor(in w, kind, in target);
                score *= StealthFactor(in w, in target, in carrier, stealthRcsMax);

                if (kinematicsEnabled)
                {
                    score *= KinematicsFactor(in w, in target, in carrier, kind);
                }

                score *= ArchetypeFactor(in w, archetype, in current);

                if (lased)
                {
                    score *= LaserDesignation.Factor(carrier.LaserDesignators, target.ClusterSize);
                    if (current.LaserAgStores >= LaserDesignation.UsefulStores(carrier.LaserDesignators))
                    {
                        score *= LaserDesignation.SurplusFactor;
                    }
                }

                // Diminishing returns so multi-pylon aircraft carry realistic mixed ordnance (e.g. AGM-68 + PAB-80LR
                // or AGM-68 + AGM-48) instead of cloning 12-14x PAB-80LR or one heavy cruise missile everywhere.
                if (w.OverHorizon && current.OverHorizonStores >= 4
                    && !(target.RewardVolley && current.OverHorizonStores < StrikeVolley.UsefulRounds(in target)))
                {
                    score *= 0.65f;
                }
                if (w.GlideBomb)
                {
                    if (current.GlideBombStores >= 10)
                    {
                        score *= 0.48f;
                    }
                    else if (current.GlideBombStores >= 6)
                    {
                        score *= 0.68f;
                    }
                }
                if (w.HasMotor && !w.OverHorizon && current.PoweredCasAgStores >= 10)
                {
                    score *= 0.75f;
                }
                if (w.IsGravityBomb && current.HeavyGravityBombStores >= 6)
                {
                    score *= 0.72f;
                }

                return score;
            }

            // Self-defence A-A pylons on Strike: IR or agile medium ARH (Scythe) only — never heavy Scimitar.
            // 0.22.9+: on the designated self-defence pylon (when current.AaStores == 0), guarantee victory over scaled A-G scores.
            if (mountCap.IrAaStores > 0)
            {
                float s = 1.8f + Math.Min(mountCap.IrAaRange, 20000f) / 20000f;
                return reserveSelfDefAa && current.AaStores == 0 ? s + 200f : s;
            }
            if (mountCap.MedAaStores > 0)
            {
                float s = 1.3f + Math.Min(mountCap.MedAaRange, 55000f) / 100000f;
                return reserveSelfDefAa && current.AaStores == 0 ? s + 195f : s;
            }
            return 0f;
        }

        /// <summary>
        /// Internal-bay-only stealth stratobombing mount scoring: keeps external wing pylons empty (zero external RCS),
        /// picks GPO-500 for factories/ships/fortified targets, GPO-N (with optional PAB-125/80 saturation) for large clusters
        /// or high-value targets when nuclear is offered, and PAB-80LR / PAB-125 / PAB-250 for large clusters.
        /// </summary>
        private static float ScoreStratobombMount(in WeaponFacts w, in Capability mountCap, StrikeKind kind,
            in TargetProfile target, in Capability current)
        {
            if (w.IsExternalGunpod)
            {
                return 0f;
            }
            if (w.Gun)
            {
                return 2.5f;
            }
            if (!w.IsInternalBay || w.MountRcs > 0.0005f)
            {
                return 0f;
            }
            if (w.IsGravityBomb || w.GlideBomb)
            {
                bool largeCluster = target.ClusterSize >= 3;
                bool heavyTarget = kind == StrikeKind.Fortified || kind == StrikeKind.AntiShip || target.TargetHardened;
                if (w.Nuclear)
                {
                    if (current.NuclearStores > 0)
                    {
                        // Already carrying a nuke in bay 1: allow saturation PAB-125/PAB-80 in bay 2 or a second nuke.
                        return largeCluster ? 14f : 18f;
                    }
                    return (largeCluster || heavyTarget) ? 36f : 22f;
                }
                if (w.IsGravityBomb && w.HeavyYield)
                {
                    // GPO-500: premier conventional stratobomb for factories, bunkers, and ships.
                    return heavyTarget ? 28f : (largeCluster ? 15f : 18f);
                }
                // PAB-80LR / PAB-125 / PAB-250: high-count racks ideal for large clusters and AD saturation alongside GPO-N.
                float rackScore = 14f + Math.Min(w.Rounds, 12) * 1.15f;
                if (largeCluster)
                {
                    rackScore *= 1.45f;
                }
                else if (current.NuclearStores > 0)
                {
                    rackScore *= 1.35f; // saturation / backup bombs in secondary bay alongside GPO-N
                }
                else if (heavyTarget)
                {
                    rackScore *= 0.85f;
                }
                return rackScore;
            }
            // Dedicated internal side-bay IR self-defence missiles (e.g. KR-67 Ifrit side IRM-S2 bay).
            if (mountCap.IrAaStores > 0)
            {
                return 1.8f;
            }
            return 0f;
        }

        /// <summary>Capacity assumed for a capacitor pod that is available but not measured (kJ).</summary>
        public const float DefaultCapacitorKj = 500f;

        private static float ScoreLaserMount(in WeaponFacts w, MissionType role, bool contested,
            in AirframeKinematics carrier, in Capability current, bool capacitorAvailable, float capacitorKj)
        {
            float availCap = carrier.BaseMaxChargeKj + current.ExtraCapacitanceKj + (capacitorAvailable ? capacitorKj : 0f);
            if (w.LaserMinChargeKj > 0f && (carrier.BaseMaxChargeKj > 0f || current.ExtraCapacitanceKj > 0f || capacitorAvailable)
                && availCap < w.LaserMinChargeKj * 1.05f)
            {
                return 0.5f; // cannot sustain laser damage without sufficient capacitance
            }
            bool hasCapBacking = current.DefensiveEcm || current.ExtraCapacitanceKj > 0f || capacitorAvailable
                || (carrier.BaseMaxChargeKj > 0f && (w.LaserMinChargeKj <= 0f || carrier.BaseMaxChargeKj >= w.LaserMinChargeKj * 1.15f));
            if (role == MissionType.Awacs || role == MissionType.Soj || role == MissionType.Sead)
            {
                return hasCapBacking ? 14f : 10f;
            }
            float baseScore = contested ? 9f : 7f;
            if (hasCapBacking)
            {
                baseScore += 4f;
            }
            return baseScore;
        }

        private static float ScoreNonStrikeMount(in WeaponFacts w, in Capability mountCap, MissionType role,
            in AirframeKinematics carrier, in Capability current, bool kinematicsEnabled, float capacitorKj,
            bool capacitorAvailable)
        {
            if (mountCap.PointDefense)
            {
                return ScoreLaserMount(in w, role, contested: true, in carrier, in current, capacitorAvailable, capacitorKj);
            }
            if (w.Gun && !w.IsExternalGunpod)
            {
                // 0.22.9 / 0.35: zero-penalty internal gun is always beneficial; flak rounds get a point-defence bonus.
                return 3.0f + w.AntiAir * 1.2f + Math.Min(w.MaxRange, 4000f) / 4000f + (w.Flak ? 3.5f : 0f);
            }
            if (kinematicsEnabled && w.IsExternalGunpod && (role == MissionType.Cap || role == MissionType.Escort || role == MissionType.Intercept))
            {
                // Fighters do not bolt draggy external gunpods onto missile pylons for BVR/CAP.
                if (carrier.IsFastJet || carrier.HasInternalGun)
                {
                    return 0f;
                }
            }
            if (role == MissionType.Sead)
            {
                return ScoreSeadMount(in w, in mountCap, in carrier, in current);
            }
            return SortieChoice.MountScore(in mountCap, role, StrikeKind.General, in current);
        }

        private static float ScoreSeadMount(in WeaponFacts w, in Capability mountCap, in AirframeKinematics carrier, in Capability current)
        {
            // 1) Primary offensive jammer on jammer-capable SEAD platforms (e.g. EW-25 Medusa, Alkyon).
            if (mountCap.Jammer && !current.Jammer)
            {
                return 28f;
            }
            // 2) Anti-radiation missiles (ARAD-116).
            if (mountCap.ArmStores > 0)
            {
                return 14f + Math.Min(mountCap.ArmRange, 100000f) / 10000f + Math.Min(mountCap.ArmStores, 4) * 1.2f;
            }
            // 3) Secondary jammer pod on dedicated EW/support airframes (beats self-defence A-A on Medusa/Alkyon).
            if (mountCap.Jammer)
            {
                return 10f;
            }
            // 4) One self-defence A-A pylon (IR or agile Med ARH) so SEAD jets can defend themselves.
            if (current.AaStores == 0)
            {
                if (mountCap.IrAaStores > 0)
                {
                    return 8.5f + Math.Min(mountCap.IrAaRange, 20000f) / 20000f;
                }
                if (mountCap.MedAaStores > 0)
                {
                    return 7.8f + Math.Min(mountCap.MedAaRange, 55000f) / 100000f;
                }
            }
            // 5) DEAD follow-up ordnance on leftover A-G pylons of combat SEAD jets (AGM-68/AGM-48 preferred over stuffing 6-8 A-A).
            if (!carrier.IsSupportAirframe && mountCap.AgStores > 0 && !w.IsGravityBomb)
            {
                if (mountCap.PoweredCasAgStores > mountCap.LaserAgStores) // not laser-guided rockets: they reach 6-8 km
                {
                    return 7.2f + Math.Min(mountCap.AgRange, 20000f) / 20000f;
                }
                if (mountCap.GlideBombStores > 0)
                {
                    return 6.0f + Math.Min(mountCap.AgRange, 35000f) / 35000f;
                }
            }
            // 6) Spare A-A pylons only if no DEAD A-G option fits.
            if (mountCap.IrAaStores > 0)
            {
                return 1.5f + Math.Min(mountCap.IrAaRange, 20000f) / 20000f;
            }
            if (mountCap.MedAaStores > 0)
            {
                return 1.2f + Math.Min(mountCap.MedAaRange, 55000f) / 100000f;
            }
            return 0f;
        }

        /// <summary>1. Will the weapon reach the target safely relative to known SAM envelopes?</summary>
        private static float ReachFactor(in WeaponFacts w, float effRange, in TargetProfile target, in AirframeKinematics carrier, float stealthRcsMax)
        {
            float f = 1f;
            float radarRange = target.EffectiveRadarRange;
            if (radarRange > 0f)
            {
                // Stealth airframes shrink effective radar SAM engagement range (~RCS^0.25).
                float carrierRcsScale = carrier.IsStealthBelow(stealthRcsMax)
                    ? (float)Math.Pow(Math.Max(0.002f, carrier.CleanRcs) / 1.0f, 0.25)
                    : 1f;
                float effectiveThreat = Math.Max(4000f, radarRange * Math.Max(0.45f, carrierRcsScale));
                if (effRange >= effectiveThreat * 1.05f)
                {
                    f *= 1.35f;
                }
                else if (effRange >= effectiveThreat * 0.75f)
                {
                    f *= 0.95f;
                }
                else if (w.HasMotor && !w.OverHorizon && effRange >= effectiveThreat * 0.50f && (target.SuppressedBySead || radarRange <= 20000f))
                {
                    f *= 0.85f; // tactical AGMs (AGM-68/AGM-48) remain viable vs Boltstrike-class or SEAD-suppressed SAMs
                }
                else if (w.IsGravityBomb)
                {
                    f *= 0.22f; // flying directly over an active Boltstrike / Stratolance with freefall bombs is suicide
                }
                else
                {
                    f *= 0.45f;
                }
            }
            else if (target.MaxIrSamRange > 0f)
            {
                if (effRange >= target.MaxIrSamRange * 0.95f)
                {
                    f *= 1.20f;
                }
                else if (w.IsGravityBomb)
                {
                    f *= 0.55f;
                }
            }
            return f;
        }

        /// <summary>2. Will enemy air defence intercept the munition in flight?</summary>
        private static float PenetrationFactor(in WeaponFacts w, in TargetProfile target)
        {
            if (w.Ballistic)
            {
                return target.BallisticDefence ? 0.55f : target.HasAnyAd ? 1.75f : 1.10f;
            }
            float f = 1f;
            bool stealthMunition = w.MunitionRcs > 0f && w.MunitionRcs <= 0.012f;
            bool largeRcsMunition = w.MunitionRcs >= 0.08f;
            bool supersonic = w.Speed >= 420f;
            bool slowMunition = w.Speed > 0f && w.Speed < 340f;

            if (target.HasRadarSam && !target.SuppressedBySead)
            {
                if (w.MunitionRcs > 0f)
                {
                    // Smooth 4th-root radar physics curve aligned with AgShotPk (ref conventional munition RCS ~0.08 m²).
                    float munRcsFactor = Pure.Risk.ThreatModel.RcsRangeFactor(w.MunitionRcs, 0.08f, 0.25f);
                    if (munRcsFactor < 0.90f)
                    {
                        float t = Clamp01((0.90f - munRcsFactor) / 0.65f);
                        f *= 1.0f + 0.28f * t; // moderate stealth-munition bonus (avoid over-stacking PAB-80LR over AGMs)
                    }
                    else if (largeRcsMunition)
                    {
                        f *= 0.48f;
                    }
                }

                if (supersonic)
                {
                    // Supersonic / semi-ballistic (Tusko-B, AShM-300, Piledriver): short SAM reaction window.
                    f *= 1.28f;
                }
                else if (slowMunition && !stealthMunition)
                {
                    f *= 0.65f;
                }
            }

            if (target.HasIrSam && !target.HasRadarSam)
            {
                // Unpowered glide bombs have zero IR signature — IR SAMs cannot lock or intercept them!
                if (!w.HasMotor && w.GlideBomb && !(target.HasPointDef && w.IsLightGlideBomb))
                {
                    f *= 1.35f;
                }
                else if (supersonic)
                {
                    f *= 1.15f; // an IR SAM needs several shots for a fast munition
                }
            }

            if (target.HasPointDef)
            {
                // SPAAG / CRAM / CIWS / HLT-HEL laser shred single slow munitions unless saturated or supersonic/submunition.
                if (w.IsSubmunition)
                {
                    f *= 1.38f;
                }
                else if (w.IsLightGlideBomb)
                {
                    f *= 0.55f; // guns shoot them down, however many there are (SV5)
                }
                else if (supersonic)
                {
                    f *= 1.22f;
                }
                else if (w.HasMotor && !w.OverHorizon && target.LaserAdCount == 0)
                {
                    // AGM-48 / AGM-68 perform erratic terminal jinking against gun CIWS / SPAAG.
                    f *= 1.25f;
                }
                else if (slowMunition && w.Rounds <= 2)
                {
                    f *= target.LaserAdCount > 0 ? 0.55f : 0.70f;
                }
            }

            return f;
        }

        /// <summary>3. Salvo saturation / spam optimality against air defence and multi-unit clusters.</summary>
        private static float SaturationFactor(in WeaponFacts w, in TargetProfile target, bool fewDesignators)
        {
            float f = 1f;
            int adLayers = target.RadarSamCount + target.PointDefCount + target.LaserAdCount;
            bool needSpam = adLayers >= 1 || target.ClusterSize >= 3;
            if (!needSpam || (target.PointDefCount > 0 && w.IsLightGlideBomb)) // guns stop three or six of them alike (GB3)
            {
                return f;
            }

            if (w.IsSubmunition)
            {
                // GBM-500LR deploys 12x GS25 bomblets per bomb — king of cluster & CIWS saturation.
                f *= target.ClusterSize >= 3 ? 1.45f : 1.25f;
            }
            else if (fewDesignators && w.Rounds >= 3)
            {
                return f; // a volley covers only the lased targets, however many rockets the pod holds
            }
            else if (w.Rounds >= 6)
            {
                // High-count racks (PAB-80LR, AGM-48, Kingpin, Lynchpin) overwhelm point defence & wipe convoys.
                f *= 1.28f;
            }
            else if (w.Rounds >= 3)
            {
                f *= 1.12f;
            }
            else if (w.Rounds == 1 && adLayers >= 2 && w.Speed < 420f)
            {
                // Single slow missile per pylon struggles to penetrate layered Boltstrike + CIWS/Laser alone.
                f *= 0.72f;
            }

            return f;
        }

        private static bool ManyTargetsForVolley(in TargetProfile target)
            => target.RewardVolley && target.TargetsInReach >= StrikeVolley.ManyTargets;

        /// <summary>A target that justifies a ballistic missile ($8M each): air defence, ships, strategic and hardened objects.</summary>
        public static bool WorthBallistic(StrikeKind kind, in TargetProfile target)
            => target.TargetIsAirDefence || target.TargetHardened || kind == StrikeKind.AntiShip || kind == StrikeKind.Fortified;

        /// <summary>4. Target class, hardening, mobility, and cost-efficiency (anti-overkill).</summary>
        private static float TargetMatchFactor(in WeaponFacts w, StrikeKind kind, in TargetProfile target)
        {
            if (w.Ballistic)
            {
                return !WorthBallistic(kind, in target) ? 0f : target.TargetHardened ? 1.55f : 1.40f;
            }
            float f = 1f;
            float totalDamage = w.BlastDamage + w.PierceDamage;

            switch (kind)
            {
                case StrikeKind.AntiShip:
                    if (w.OverHorizon) f *= 1.55f;
                    else if (w.IsSubmunition || w.GlideBomb || w.HeavyYield) f *= 1.20f;
                    else f *= 0.50f;
                    break;
                case StrikeKind.Fortified:
                    if (w.HeavyYield || w.OverHorizon) f *= 1.42f;
                    else if (w.GlideBomb && totalDamage >= 150f) f *= 1.15f;
                    else if (totalDamage > 0f && totalDamage < 80f) f *= 0.45f; // don't plink bunkers with 3 kg rockets
                    break;
                case StrikeKind.AntiArmor:
                    if (w.OverHorizon)
                    {
                        // Avoid overkill with $1.5M+ strategic cruise missiles on light armored vehicles unless heavily defended.
                        f *= target.HasRadarSam || ManyTargetsForVolley(in target) ? 0.85f : 0.45f;
                    }
                    else if (w.HasMotor && !w.OverHorizon)
                    {
                        // Powered optical AGMs (AGM-68, AGM-48, ATP-1, Kingpin) are premier anti-armor weapons.
                        f *= 1.38f;
                    }
                    else if (w.IsSubmunition)
                    {
                        f *= 1.30f;
                    }
                    else if (w.GlideBomb)
                    {
                        f *= 1.05f;
                    }
                    else if (w.IsGravityBomb)
                    {
                        f *= target.TargetMobile ? 0.60f : 0.85f;
                    }
                    break;
                case StrikeKind.General:
                    if (w.HasMotor && !w.OverHorizon)
                    {
                        f *= 1.12f;
                    }
                    break;
                case StrikeKind.Standoff:
                    if (w.OverHorizon || w.GlideBomb || w.MaxRange >= 25000f) f *= 1.45f;
                    else f *= 0.45f;
                    break;
            }

            // Extra mobility check: moving targets reward powered optically guided AGMs and penalize slow/unpowered bombs.
            if (target.TargetMobile)
            {
                if (w.HasMotor && !w.OverHorizon)
                {
                    f *= 1.22f;
                }
                else if (w.GlideBomb && !w.IsSubmunition)
                {
                    f *= 0.82f;
                }
                else if (w.IsGravityBomb)
                {
                    f *= 0.60f;
                }
            }

            // Hardened targets reward heavy yield.
            if (target.TargetHardened && w.HeavyYield)
            {
                f *= 1.20f;
            }

            // Anti-overkill cost guard on cheap uncontested targets.
            if (!target.HasRadarSam && !target.TargetHardened && kind != StrikeKind.AntiShip && w.UnitCost >= ExpensiveMunitionCost
                && !(w.OverHorizon && ManyTargetsForVolley(in target)))
            {
                f *= 0.60f;
            }

            return f;
        }

        /// <summary>5. Preserve stealth aircraft low-RCS advantage in radar-contested airspace.</summary>
        private static float StealthFactor(in WeaponFacts w, in TargetProfile target, in AirframeKinematics carrier, float stealthRcsMax)
        {
            if (!carrier.IsStealthBelow(stealthRcsMax))
            {
                return 1f;
            }
            if (w.IsInternalBay || w.MountRcs <= 0.0005f)
            {
                return (target.HasRadarSam && !target.SuppressedBySead) ? 1.28f : 1.12f;
            }
            float blowup = RcsBlowupFactor(carrier.CleanRcs, w.MountRcs);
            if (blowup >= 1.35f)
            {
                // External mount significantly degrades stealth radar detection range (e.g. Alkyon wing pylon).
                float penalty = (target.HasRadarSam && !target.SuppressedBySead) ? 0.50f : 0.72f;
                return blowup >= 1.80f ? penalty * 0.80f : penalty;
            }
            return 1f;
        }

        /// <summary>6. Carrier speed, turn-rate, and T/W weapon preference (e.g. slow Brawler avoids heavy gravity bombs).</summary>
        private static float KinematicsFactor(in WeaponFacts w, in TargetProfile target, in AirframeKinematics carrier, StrikeKind kind)
        {
            if (!carrier.Known)
            {
                return 1f;
            }
            float f = 1f;
            if (carrier.IsSlowAttacker)
            {
                // Slow CAS platforms (A-19 Brawler, CI-22 Cricket, SAH-46 Chicane):
                // Heavy gravity bombs (GPO-500, PAB-250, Auger) ruin agility and force suicidal overflights.
                if (w.IsGravityBomb)
                {
                    bool heavyBomb = w.HeavyYield || w.UnitMass >= 200f || (w.BlastDamage + w.PierceDamage >= 250f);
                    if (heavyBomb)
                    {
                        f *= target.HasAnyAd ? 0.25f : (kind == StrikeKind.Fortified ? 0.55f : 0.35f);
                    }
                    else
                    {
                        f *= target.HasAnyAd ? 0.45f : 0.70f;
                    }
                }
                // Powered tactical CAS missiles & laser rockets shine on slow, stable platforms.
                else if (w.HasMotor && !w.OverHorizon)
                {
                    f *= 1.30f;
                }
                // Glide bombs work on slow aircraft only at reduced range; mildly discount vs powered missiles.
                else if (w.GlideBomb)
                {
                    f *= 0.80f;
                }
            }
            else if (carrier.IsFastJet)
            {
                // Supersonic / fast multirole jets excel at high-energy glide-bomb lofting, standoff strikes, and AGM-68 runs.
                if (w.GlideBomb)
                {
                    f *= 1.08f;
                }
                else if (w.OverHorizon)
                {
                    f *= 1.12f;
                }
                else if (w.HasMotor && (kind == StrikeKind.AntiArmor || kind == StrikeKind.General))
                {
                    f *= 1.06f;
                }
            }
            return f;
        }

        /// <summary>7. Archetype steering so generated Variant 0 / 1 / 2 represent genuinely distinct, coherent doctrines.</summary>
        private static float ArchetypeFactor(in WeaponFacts w, LoadoutArchetype archetype, in Capability current)
        {
            switch (archetype)
            {
                case LoadoutArchetype.StandoffCruise:
                    if (w.OverHorizon) return 1.45f;
                    if (w.GlideBomb) return 1.05f;
                    if (w.IsGravityBomb) return 0.25f;
                    return 0.70f;
                case LoadoutArchetype.GlideSwarm:
                    if (w.GlideBomb || w.IsSubmunition) return 1.50f;
                    if (w.OverHorizon) return 0.75f;
                    if (w.IsGravityBomb) return 0.30f;
                    return 0.80f;
                case LoadoutArchetype.PrecisionCas:
                    if (w.HasMotor && !w.OverHorizon) return 1.70f;
                    if (w.GlideBomb) return 0.62f;
                    if (w.OverHorizon) return 0.55f;
                    if (w.IsGravityBomb) return 0.35f;
                    return 0.80f;
                case LoadoutArchetype.GunshipCas:
                    if (w.HasMotor && !w.OverHorizon) return 1.35f;
                    if (w.IsGravityBomb) return 0.0f; // hard rule: gunship never carries gravity bombs
                    if (w.GlideBomb) return 0.60f;
                    return 0.70f;
                case LoadoutArchetype.HeavyBombing:
                    if (w.HeavyYield || w.IsGravityBomb) return 1.35f;
                    if (w.GlideBomb) return 1.10f;
                    return 0.85f;
                default:
                    return 1f;
            }
        }

        /// <summary>
        /// Picks up to 3 distinct, tactically sensible archetypes to compose for a given airframe and strike target,
        /// ensuring Variant 0 / 1 / 2 offer real weapon variety rather than 3 clones of the same loadout.
        /// </summary>
        public static void SelectArchetypes(in TargetProfile target, in AirframeKinematics carrier, StrikeKind kind,
            List<LoadoutArchetype> output)
        {
            output.Clear();
            if (carrier.IsSlowAttacker)
            {
                output.Add(LoadoutArchetype.PrecisionCas);
                if (!target.HasRadarSam && kind != StrikeKind.AntiShip && kind != StrikeKind.Standoff)
                {
                    output.Add(LoadoutArchetype.GunshipCas);
                }
                if (!carrier.IsHelo)
                {
                    output.Add(LoadoutArchetype.GlideSwarm);
                }
                return;
            }
            if (kind == StrikeKind.AntiShip || kind == StrikeKind.Standoff || target.EffectiveRadarRange > 20000f)
            {
                output.Add(LoadoutArchetype.StandoffCruise);
                output.Add(LoadoutArchetype.GlideSwarm);
                output.Add(LoadoutArchetype.PrecisionCas);
                return;
            }
            if (kind == StrikeKind.Fortified)
            {
                output.Add(target.HasRadarSam ? LoadoutArchetype.StandoffCruise : LoadoutArchetype.HeavyBombing);
                output.Add(LoadoutArchetype.GlideSwarm);
                output.Add(LoadoutArchetype.PrecisionCas);
                return;
            }
            // AntiArmor / General on fast jets: lead with PrecisionCas (AGMs) alongside GlideSwarm.
            output.Add(LoadoutArchetype.PrecisionCas);
            output.Add(LoadoutArchetype.GlideSwarm);
            output.Add(target.HasRadarSam || ManyTargetsForVolley(in target) ? LoadoutArchetype.StandoffCruise : LoadoutArchetype.HeavyBombing);
        }

        /// <summary>
        /// Leaves one rack size per weapon among the mounts of a hardpoint set, so Top-K selection picks between weapons and not
        /// between a triple and a double rack of the same missile. The best score before the cost factor wins (that factor grows
        /// with the number of rounds, so it would favour the smaller rack), then the most rounds, then the first in the list.
        /// The others get score 0. Unusable mounts (score 0) and mounts without a weapon (null) are left alone.
        /// </summary>
        public static void KeepBestRacks(List<float> scores, IReadOnlyList<float> rawScores, IReadOnlyList<object> weapons,
            IReadOnlyList<int> rounds)
        {
            const float tie = 0.001f;
            for (int i = 0; i < scores.Count; i++)
            {
                if (!(scores[i] > 0f) || weapons[i] == null)
                {
                    continue;
                }
                int best = i;
                for (int j = i + 1; j < scores.Count; j++)
                {
                    if (!(scores[j] > 0f) || !ReferenceEquals(weapons[j], weapons[i]))
                    {
                        continue;
                    }
                    float gain = rawScores[j] - rawScores[best];
                    if (gain > tie || (gain >= -tie && rounds[j] > rounds[best]))
                    {
                        scores[best] = 0f;
                        best = j;
                    }
                    else
                    {
                        scores[j] = 0f;
                    }
                }
            }
        }

        /// <summary>
        /// Ranked Top-K stochastic selection: picks among the top <paramref name="topK"/> indices whose score is at least
        /// <c>bestScore × band</c>, weighting each rank by <c>(score / bestScore)^exponent × RankWeight[rank]</c>.
        /// When <paramref name="roll"/> is null or <paramref name="topK"/> &lt;= 1, returns strict argmax (rank 1).
        /// </summary>
        public static int PickTopK(IReadOnlyList<float> scores, int topK, float band, float exponent, double? roll, out int chosenRank)
        {
            chosenRank = 0;
            int n = scores.Count;
            if (n == 0)
            {
                return -1;
            }
            int kLimit = Math.Max(1, Math.Min(topK, RankWeights.Length));
            var topIdx = new int[kLimit];
            var topScore = new float[kLimit];
            int found = 0;

            for (int i = 0; i < n; i++)
            {
                float s = scores[i];
                if (!(s > 0f))
                {
                    continue;
                }
                // Insert into descending top-K buffer.
                int pos = found < kLimit ? found : kLimit - 1;
                if (found == kLimit && s <= topScore[pos])
                {
                    continue;
                }
                if (found < kLimit)
                {
                    found++;
                }
                while (pos > 0 && s > topScore[pos - 1])
                {
                    topScore[pos] = topScore[pos - 1];
                    topIdx[pos] = topIdx[pos - 1];
                    pos--;
                }
                topScore[pos] = s;
                topIdx[pos] = i;
            }

            if (found == 0)
            {
                return -1;
            }
            if (!roll.HasValue || kLimit <= 1 || found == 1)
            {
                chosenRank = 1;
                return topIdx[0];
            }

            float best = topScore[0];
            float floor = best * Clamp01(band);
            float exp = Math.Max(0.25f, Math.Min(4f, exponent));
            double total = 0.0;
            var weights = new double[found];
            int eligible = 0;
            for (int r = 0; r < found; r++)
            {
                if (topScore[r] < floor)
                {
                    break;
                }
                double ratio = topScore[r] / best;
                double w = Math.Pow(ratio, exp) * RankWeights[r];
                weights[r] = w;
                total += w;
                eligible++;
            }
            if (eligible <= 1 || !(total > 0.0))
            {
                chosenRank = 1;
                return topIdx[0];
            }

            double pick = Math.Max(0.0, Math.Min(0.999999, roll.Value)) * total;
            double acc = 0.0;
            for (int r = 0; r < eligible; r++)
            {
                acc += weights[r];
                if (acc >= pick)
                {
                    chosenRank = r + 1;
                    return topIdx[r];
                }
            }
            chosenRank = eligible;
            return topIdx[eligible - 1];
        }

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}

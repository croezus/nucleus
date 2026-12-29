using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Brain
{
    /// <summary>Priority category for an offensive radar jamming pod (<c>JammingPod</c>) target.</summary>
    public enum JamCandidateKind : byte
    {
        /// <summary>Radar emitter (SAM / ship) guiding an active SARH missile at us — jamming it breaks all its missiles.</summary>
        OwnSarhLauncher = 0,
        /// <summary>Incoming SARH missile targeting us directly.</summary>
        OwnSarhMissile = 1,
        /// <summary>Incoming active non-HoJ ARH missile targeting us (e.g. AAM-29 Scythe, NL-98).</summary>
        OwnActiveArh = 2,
        /// <summary>Radar emitter guiding a SARH missile at a nearby ally.</summary>
        AllySarhLauncher = 3,
        /// <summary>Active non-HoJ ARH or SARH missile targeting a nearby ally.</summary>
        AllyMissile = 4,
        /// <summary>Enemy radar/SAM explicitly requested by an ally or the FactionDirector (<c>JamRequestBoard</c>).</summary>
        RequestedRadar = 5,
        /// <summary>Emitting enemy ground or naval Radar SAM (Boltstrike, Stratolance, Shard/Dynamo).</summary>
        EnemySamRadar = 6,
        /// <summary>Emitting enemy search radar / AWACS within jamming reach (offensive SEAD/SOJ).</summary>
        EnemyRadar = 7,
        /// <summary>Other emitting enemy aircraft (lowest active offensive priority).</summary>
        EnemyAircraft = 8,
        /// <summary>Previously jammed emitter whose radar recently went dark (tail persistence hold; yields to any active emitter).</summary>
        HeldRadarOff = 9,
    }

    /// <summary>One eligible target for an offensive radar jamming pod.</summary>
    public struct JamCandidate
    {
        public uint Id;
        public JamCandidateKind Kind;
        public float Range;
        /// <summary>True for Home-on-Jam missiles (e.g. AAM-36 Scimitar, maxRange &gt; 65 km): never jam these.</summary>
        public bool HomeOnJam;
        /// <summary>Optional priority tie-breaker (higher wins within the same <see cref="Kind"/>, e.g. JamRequest priority).</summary>
        public float Priority;
    }

    /// <summary>One eligible target (incoming missile or high-altitude hostile aircraft) for a point-defense energy laser.</summary>
    public struct LaserCandidate
    {
        public uint Id;
        public float Range;
        public float OffNoseDeg;
        public bool TargetingMe;
        /// <summary>A missile at us that must be shot now (<see cref="AuxWeaponPlanner.IsUrgent"/>): goes before a Piledriver.</summary>
        public bool Urgent;
        /// <summary>True for non-missile threats (hostile aircraft/drones); false (default) for incoming missiles.</summary>
        public bool IsNonMissile;
        /// <summary>True for high-value Piledriver TBMs (prioritized above regular allied missiles with extended burn budget).</summary>
        public bool IsPiledriver;
        /// <summary>Theoretical laser effectiveness at target's range &amp; altitude (from <c>Laser.GetTheoreticalEffectiveness</c>; 0 = unknown → treated as 1).</summary>
        public float Effectiveness;
        /// <summary>Time the turret needs to get on this target (s); 0 for a nose laser or where it does not matter.</summary>
        public float AimSeconds;
        /// <summary>The laser is on this target now.</summary>
        public bool Current;
        /// <summary>Target altitude MSL in meters (used for high-altitude aircraft lasing evaluation).</summary>
        public float AltitudeMsl;
    }

    /// <summary>
    /// Pure decision logic for parallel auxiliary weapon channels (offensive radar jamming pods and point-defense energy lasers)
    /// that operate concurrently alongside any flight maneuver mode (<see cref="BrainMode"/>).
    /// </summary>
    public static class AuxWeaponPlanner
    {
        /// <summary>Default maximum effective range of the EW-25 Medusa 120 kW Laser against missiles (m).</summary>
        public const float DefaultLaserRange = 10000f;

        /// <summary>Forward gimbal half-angle of the 120 kW Laser (deg).</summary>
        public const float DefaultLaserConeDeg = 30f;

        /// <summary>Capacitor charge hysteresis for offensive jamming pods (0..1 charge).</summary>
        public static bool JammerPowerAllowed(float charge, bool wasActive, bool emergency)
        {
            if (float.IsNaN(charge))
            {
                return true;
            }
            if (emergency)
            {
                return charge >= (wasActive ? 0.08f : 0.15f);
            }
            return charge >= (wasActive ? 0.20f : 0.45f);
        }

        /// <summary>
        /// How many jamming pods may run at this charge. Four pods and the radar of an EW-25 ask for 57 kW, its engines make 24 kW at full
        /// throttle, so with all pods on the charge settles at 29 %. One pod (18 kW with the radar) lets it recharge while jamming.
        /// <paramref name="previous"/> is the last answer (0 = none yet). An own-missile emergency gets every pod.
        /// </summary>
        public static int JamPodsAllowed(float charge, int podCount, int previous, bool emergency)
        {
            if (podCount <= 1 || emergency || float.IsNaN(charge))
            {
                return podCount;
            }
            int prev = previous <= 0 ? podCount : Math.Min(previous, podCount);
            if (charge < 0.50f)
            {
                return 1;
            }
            if (charge < 0.60f)
            {
                return Math.Min(prev, 2);
            }
            if (charge >= 0.80f)
            {
                return podCount;
            }
            return prev == 1 && charge >= 0.62f ? 2 : prev;
        }

        /// <summary>Engines to full power for the generator: from below 85 % charge until 97 %.</summary>
        public static bool WantsChargePower(float charge, bool was)
        {
            return !float.IsNaN(charge) && charge < (was ? 0.97f : 0.85f);
        }

        /// <summary>
        /// Capacitor charge hysteresis for the 120 kW point-defense laser (wiki: output drops linearly below 70% charge,
        /// so normal ops wait for 50%+ and pause below 35%, while imminent impacts &lt; 3.5 km override down to 12%).
        /// </summary>
        public static bool LaserPowerAllowed(float charge, bool wasActive, bool emergency)
        {
            return LaserPowerAllowed(charge, wasActive, emergency, float.NaN, 0f, false);
        }

        /// <summary>Default capacitor reserve floor below which allied/distant missile laser intercepts pause.</summary>
        public const float DefaultLaserAllyPauseCharge = 0.40f;

        /// <summary>Default capacitor fraction required to start/resume allied/distant missile laser intercepts.</summary>
        public const float DefaultLaserAllyResumeCharge = 0.50f;

        /// <summary>Capacitor fraction down to which a turret laser (C-75 Mercator) fires at missiles; it starts again
        /// <see cref="LaserTurretResumeMargin"/> above (tracker #77).</summary>
        public const float DefaultLaserTurretMinCharge = 0.30f;

        public const float LaserTurretResumeMargin = 0.10f;

        /// <summary>Seconds without steady aim after which a turret laser gives a target up for the next one, and for how long.</summary>
        public const float LaserAimTimeoutSeconds = 8f;

        public const float LaserAimCooldownSeconds = 5f;

        /// <summary>
        /// Seconds a turret laser has not been on its target: they add up while it is off and are worked off twice as fast while it is on,
        /// so a turret that only touches the target for moments counts as not aiming.
        /// </summary>
        public static float LaserAimlessSeconds(float seconds, bool onTarget, float dt)
            => onTarget ? Math.Max(0f, seconds - 2f * dt) : seconds + dt;

        public static bool LaserAimTimedOut(float aimlessSeconds) => aimlessSeconds >= LaserAimTimeoutSeconds;

        /// <summary>
        /// 0.35: kJ-aware capacitor gate for any energy laser (Medusa 120 kW, C-75 1.1 MW turret, etc.).
        /// Respects <c>Laser.minCharge</c> (below which vanilla deals 0 damage) and enforces distinct reserve thresholds for
        /// own emergency missiles, own normal missiles, allied/distant missiles, and non-missile aircraft/drones.
        /// <paramref name="turretMinCharge"/> (NaN for a nose laser) replaces the limits for allied and own normal missiles.
        /// </summary>
        public static bool LaserPowerAllowed(float charge, bool wasActive, bool emergency,
            float chargeKj, float minChargeKj, bool nonMissileOnly = false,
            bool alliedOnly = false,
            float allyPauseCharge = DefaultLaserAllyPauseCharge,
            float allyResumeCharge = DefaultLaserAllyResumeCharge,
            float turretMinCharge = float.NaN)
        {
            if (minChargeKj > 0f && !float.IsNaN(chargeKj))
            {
                float minRequired = minChargeKj * (wasActive ? 1.05f : 1.15f);
                if (chargeKj < minRequired)
                {
                    return false;
                }
            }
            if (float.IsNaN(charge))
            {
                return true;
            }
            if (nonMissileOnly)
            {
                return charge >= (wasActive ? 0.55f : 0.70f);
            }
            if (!float.IsNaN(turretMinCharge) && !emergency)
            {
                float pause = Math.Max(0.15f, Math.Min(0.85f, turretMinCharge));
                return charge >= (wasActive ? pause : pause + LaserTurretResumeMargin);
            }
            if (alliedOnly)
            {
                float pause = Math.Max(0.15f, Math.Min(0.85f, allyPauseCharge));
                float resume = Math.Max(pause + 0.05f, Math.Min(0.92f, allyResumeCharge));
                return charge >= (wasActive ? pause : resume);
            }
            if (emergency)
            {
                return charge >= (wasActive ? 0.12f : 0.20f);
            }
            return charge >= (wasActive ? 0.35f : 0.50f);
        }

        /// <summary>
        /// 0.35: non-emergency offensive jamming yields capacitor power while the laser is actively intercepting a missile.
        /// </summary>
        public static bool JammerYieldsToLaser(bool laserActive, bool laserOnMissile, bool jamEmergency)
            => laserActive && laserOnMissile && !jamEmergency;

        /// <summary>Minimum seconds to hold a jam target before switching to a same-or-lower priority target (matches Nuclear Option's 2–3 s lock-break time).</summary>
        public const float DefaultMinJamDwellSeconds = 2.5f;

        /// <summary>Range fraction above which a primary SAM/Requested radar benefits from doubling 2 pods onto it.</summary>
        public const float DoublePodRangeFraction = 0.65f;

        /// <summary>Default seconds an EW aircraft keeps jamming a target after its radar turns off (scaled by skill with jitter).</summary>
        public const float DefaultJamRadarOffHoldSeconds = 4.0f;

        /// <summary>Default reaction delay (s) before jamming a newly emitting non-emergency aircraft or search radar.</summary>
        public const float DefaultJamAcquireDelaySeconds = 1.2f;

        /// <summary>
        /// Computes the skill- and jitter-scaled persistence hold (s) after a currently jammed target turns its radar off.
        /// Lower-skill pilots take slightly longer to notice and drop a dark emitter; 0 disables the hold.
        /// </summary>
        public static float ComputeJamRadarOffHoldSeconds(float baseHoldSeconds, float skill, float jitter01)
        {
            if (baseHoldSeconds <= 0f)
            {
                return 0f;
            }
            float clampedSkill = Math.Max(0f, Math.Min(4f, skill));
            float skillFactor = 1.25f - 0.125f * clampedSkill;
            float clampedJitter = Math.Max(0f, Math.Min(1f, jitter01));
            float jitterFactor = 1f + (clampedJitter - 0.5f) * 0.4f;
            return Math.Max(0.5f, baseHoldSeconds * skillFactor * jitterFactor);
        }

        /// <summary>
        /// Initial notice delay (s) inside the radar-off hold during which the EW operator has not yet registered
        /// that the target's radar went dark (capped at 1.5 s).
        /// </summary>
        public static float ComputeJamRadarOffNoticeSeconds(float holdSeconds)
        {
            if (holdSeconds <= 0f)
            {
                return 0f;
            }
            return Math.Min(1.5f, holdSeconds * 0.35f);
        }

        /// <summary>
        /// Computes the skill- and jitter-scaled reaction delay (s) before acquiring a newly emitting non-emergency
        /// aircraft or search radar; 0 disables the delay.
        /// </summary>
        public static float ComputeJamAcquireDelaySeconds(float baseDelaySeconds, float skill, float jitter01)
        {
            if (baseDelaySeconds <= 0f)
            {
                return 0f;
            }
            float clampedSkill = Math.Max(0f, Math.Min(4f, skill));
            float skillFactor = 1.25f - 0.125f * clampedSkill;
            float clampedJitter = Math.Max(0f, Math.Min(1f, jitter01));
            float jitterFactor = 1f + (clampedJitter - 0.5f) * 0.4f;
            return Math.Max(0.25f, baseDelaySeconds * skillFactor * jitterFactor);
        }

        /// <summary>
        /// Evaluates whether a currently jammed target whose radar went off at <paramref name="darkSince"/> should
        /// remain in its persistence hold at <paramref name="now"/>, and whether it is still in the initial notice phase.
        /// </summary>
        public static bool ClassifyDarkHold(double now, double darkSince, float holdSeconds, out bool inNoticePhase)
        {
            inNoticePhase = false;
            if (holdSeconds <= 0f || double.IsNegativeInfinity(darkSince))
            {
                return false;
            }
            double elapsed = now - darkSince;
            if (elapsed < 0.0)
            {
                elapsed = 0.0;
            }
            if (elapsed >= holdSeconds)
            {
                return false;
            }
            inNoticePhase = elapsed < ComputeJamRadarOffNoticeSeconds(holdSeconds);
            return true;
        }

        /// <summary>
        /// Picks up to <paramref name="maxPods"/> unique target IDs for the jamming pods, strictly excluding Home-on-Jam missiles
        /// and out-of-range targets. Writes chosen IDs into <paramref name="outIds"/> and returns the count.
        /// </summary>
        public static int PickJamTargets(IReadOnlyList<JamCandidate> candidates, int maxPods, float maxRange, uint[] outIds)
        {
            return PickJamTargets(candidates, maxPods, maxRange, outIds, null, 0, double.NegativeInfinity, 0.0, 0f);
        }

        /// <summary>
        /// Sticky-dwell target picker for offensive jamming pods: preserves currently jammed valid targets for at least
        /// <paramref name="minDwellSeconds"/> unless a strictly higher-urgency defensive threat (own incoming SARH/ARH) appears,
        /// preventing 0.25 s target flip-flopping that resets radar jam accumulation. Also doubles pods onto a long-range
        /// primary SAM/requested radar when no higher-urgency threat needs the extra pod.
        /// </summary>
        public static int PickJamTargets(
            IReadOnlyList<JamCandidate> candidates,
            int maxPods,
            float maxRange,
            uint[] outIds,
            uint[] prevIds,
            int prevCount,
            double lastSwitchAt,
            double now,
            float minDwellSeconds = DefaultMinJamDwellSeconds)
        {
            if (candidates == null || outIds == null || maxPods <= 0 || outIds.Length == 0 || maxRange <= 0f)
            {
                return 0;
            }
            int limit = Math.Min(maxPods, outIds.Length);
            int picked = 0;

            bool inDwell = prevIds != null && prevCount > 0 && minDwellSeconds > 0f
                && !double.IsNegativeInfinity(lastSwitchAt) && (now - lastSwitchAt) < minDwellSeconds;

            // Emergency override: own incoming SARH launcher / SARH missile / active ARH always breaks dwell immediately.
            bool hasOwnEmergency = false;
            if (inDwell)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    JamCandidate c = candidates[i];
                    if (c.Id != 0 && !c.HomeOnJam && c.Range > 0f && c.Range <= maxRange
                        && c.Kind <= JamCandidateKind.OwnActiveArh)
                    {
                        hasOwnEmergency = true;
                        break;
                    }
                }
            }

            if (inDwell && !hasOwnEmergency)
            {
                // Retain still-valid previously jammed targets first to hold continuous jamming energy on them.
                int firstValidIdx = -1;
                for (int p = 0; p < prevCount && picked < limit; p++)
                {
                    uint pid = prevIds[p];
                    if (pid == 0 || Contains(outIds, picked, pid))
                    {
                        continue;
                    }
                    int idx = FindValidCandidate(candidates, pid, maxRange);
                    if (idx >= 0)
                    {
                        if (picked == 0)
                        {
                            firstValidIdx = idx;
                        }
                        outIds[picked++] = pid;
                    }
                }
                // Preserve pod-doubling across dwell ticks so count doesn't flip-flop 1 -> 2 -> 1 every minDwellSeconds.
                if (picked == 1 && firstValidIdx >= 0 && ShouldDoublePod(candidates[firstValidIdx], candidates, limit, maxRange))
                {
                    return picked;
                }
            }

            while (picked < limit)
            {
                int bestIdx = -1;
                int bestKind = int.MaxValue;
                float bestPrio = float.NegativeInfinity;
                float bestRange = float.MaxValue;

                for (int i = 0; i < candidates.Count; i++)
                {
                    JamCandidate c = candidates[i];
                    if (c.Id == 0 || c.HomeOnJam || c.Range <= 0f || c.Range > maxRange)
                    {
                        continue;
                    }
                    if (Contains(outIds, picked, c.Id))
                    {
                        continue;
                    }
                    int kind = (int)c.Kind;
                    bool better = kind < bestKind
                        || (kind == bestKind && c.Priority > bestPrio + 0.01f)
                        || (kind == bestKind && Math.Abs(c.Priority - bestPrio) <= 0.01f && c.Range < bestRange);
                    if (better)
                    {
                        bestKind = kind;
                        bestPrio = c.Priority;
                        bestRange = c.Range;
                        bestIdx = i;
                    }
                }

                if (bestIdx < 0)
                {
                    break;
                }
                outIds[picked++] = candidates[bestIdx].Id;

                // Pod doubling: if the first target is a long-range RequestedRadar or EnemySamRadar (> 65% pod range)
                // and we have >= 2 pods with no missile emergency waiting, stop at 1 unique target so all pods double up
                // on it (increasing effective range & overcoming high jamTolerance).
                if (picked == 1 && ShouldDoublePod(candidates[bestIdx], candidates, limit, maxRange))
                {
                    break;
                }
            }

            return picked;
        }

        private static bool ShouldDoublePod(in JamCandidate primary, IReadOnlyList<JamCandidate> candidates, int limit, float maxRange)
        {
            return limit >= 2
                && (primary.Kind == JamCandidateKind.RequestedRadar || primary.Kind == JamCandidateKind.EnemySamRadar)
                && primary.Range > maxRange * DoublePodRangeFraction
                && !HasHigherOrEqualUrgencyAlternative(candidates, maxRange, primary.Id, JamCandidateKind.AllyMissile);
        }

        private static bool Contains(uint[] ids, int count, uint id)
        {
            for (int i = 0; i < count; i++)
            {
                if (ids[i] == id)
                {
                    return true;
                }
            }
            return false;
        }

        private static int FindValidCandidate(IReadOnlyList<JamCandidate> candidates, uint id, float maxRange)
        {
            for (int i = 0; i < candidates.Count; i++)
            {
                JamCandidate c = candidates[i];
                if (c.Id == id && !c.HomeOnJam && c.Range > 0f && c.Range <= maxRange)
                {
                    return i;
                }
            }
            return -1;
        }

        private static bool HasHigherOrEqualUrgencyAlternative(IReadOnlyList<JamCandidate> candidates, float maxRange, uint excludeId, JamCandidateKind maxKind)
        {
            for (int i = 0; i < candidates.Count; i++)
            {
                JamCandidate c = candidates[i];
                if (c.Id != 0 && c.Id != excludeId && !c.HomeOnJam && c.Range > 0f && c.Range <= maxRange && c.Kind <= maxKind)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Default maximum continuous firing seconds on one missile before marking it ineffective and switching.</summary>
        public const float DefaultLaserMaxMissileSeconds = 3.0f;

        /// <summary>Default maximum continuous firing seconds on one heavy Piledriver TBM before rotating.</summary>
        public const float DefaultLaserMaxPiledriverSeconds = 12.0f;

        /// <summary>Default temporary cooldown (s) after a missile survives laser firing past <see cref="DefaultLaserMaxMissileSeconds"/>.</summary>
        public const float DefaultLaserIneffectiveCooldownSeconds = 10.0f;

        /// <summary>Short cooldown (s) after a Piledriver TBM hits max continuous burn before re-engaging.</summary>
        public const float DefaultLaserPiledriverCooldownSeconds = 2.0f;

        /// <summary>Minimum continuous radar power draw (kW) that competes with capacitor charging / laser firing (e.g. Mercator radome).</summary>
        public const float PowerHungryRadarMinKw = 50f;

        /// <summary>Normal capacitor fraction below which a power-hungry radar turns OFF to recharge.</summary>
        public const float DefaultRadarChargeOffThreshold = 0.80f;

        /// <summary>Normal capacitor fraction at which a radar silenced for charging turns back ON.</summary>
        public const float DefaultRadarChargeRestoreThreshold = 0.92f;

        /// <summary>Capacitor fraction below which a power-hungry radar turns OFF to pre-charge while Piledrivers are active.</summary>
        public const float DefaultRadarPiledriverChargeOffThreshold = 0.88f;

        /// <summary>Capacitor fraction at which a radar silenced for pre-charging turns back ON while Piledrivers are active.</summary>
        public const float DefaultRadarPiledriverChargeRestoreThreshold = 0.96f;

        /// <summary>Default minimum <c>Laser.GetTheoreticalEffectiveness</c> required to engage a target.</summary>
        public const float DefaultLaserMinEffectiveness = 0.15f;

        /// <summary>Default minimum target altitude MSL (m) for harassing high-altitude aircraft with a turret laser.</summary>
        public const float DefaultLaserAircraftMinAltMeters = 3500f;

        /// <summary>Default maximum continuous firing seconds on one high-altitude aircraft before rotating off.</summary>
        public const float DefaultLaserMaxAircraftSeconds = 5.5f;

        /// <summary>Returns true when the laser has fired continuously on the same target too long without a kill.</summary>
        public static bool IsLaserIneffective(bool isNonMissile, float firingSeconds, float maxMissileSeconds, float maxAircraftSeconds,
            bool isPiledriver = false, float maxPiledriverSeconds = DefaultLaserMaxPiledriverSeconds)
        {
            float limit = isNonMissile
                ? maxAircraftSeconds
                : (isPiledriver ? maxPiledriverSeconds : maxMissileSeconds);
            return limit > 0f && firingSeconds >= limit;
        }

        /// <summary>
        /// Decides whether an aircraft with a power-hungry radar (e.g. C-75 Mercator radome) and an energy laser should
        /// deactivate its radar to recharge its capacitor or maximize laser firing power.
        /// Always returns <c>false</c> (keep radar ON) when this aircraft is the sole friendly illuminator for active
        /// Piledrivers or for its distant (&gt; 5 km) laser target.
        /// </summary>
        public static bool ShouldDeactivateRadarForPower(
            bool hasPowerHungryRadar,
            bool hasLaser,
            bool laserActive,
            float charge,
            bool wasRadarSilencedForPower,
            bool isSoleIlluminatorForPiledriver,
            bool isSoleIlluminatorForLaserTarget,
            bool piledriversActive)
        {
            if (!hasPowerHungryRadar || !hasLaser)
            {
                return false;
            }
            if (isSoleIlluminatorForPiledriver)
            {
                return false;
            }
            if (laserActive)
            {
                return !isSoleIlluminatorForLaserTarget;
            }
            if (float.IsNaN(charge))
            {
                return false;
            }
            float offThresh = piledriversActive ? DefaultRadarPiledriverChargeOffThreshold : DefaultRadarChargeOffThreshold;
            float restoreThresh = piledriversActive ? DefaultRadarPiledriverChargeRestoreThreshold : DefaultRadarChargeRestoreThreshold;
            return wasRadarSilencedForPower ? (charge < restoreThresh) : (charge < offThresh);
        }

        /// <summary>Charge at which the laser may start at a Piledriver or a missile close to impact (<see cref="LaserPowerAllowed(float, bool, bool)"/>):
        /// below it the only illuminator turns its radar off too (tracker #104).</summary>
        public const float BlindChargeOffThreshold = 0.20f;

        /// <summary>Charge at which that radar comes back: about four Piledrivers per cycle instead of two.</summary>
        public const float BlindChargeWakeThreshold = 0.30f;

        /// <summary>After the wake-up the radar stays on for this long (s): it scans every 4 s and only then counts as an illuminator again.</summary>
        public const float BlindChargeWakeSeconds = 6f;

        /// <summary>A Piledriver this close to its target (s) ends the blind charge as soon as the laser can fire.</summary>
        public const float BlindChargeUrgentSeconds = 20f;

        /// <summary>
        /// Blind charge: the only radar on the Piledrivers goes off as well while the laser has no charge to fire at them, and the laser waits
        /// for <see cref="BlindChargeWakeThreshold"/>. <paramref name="soleIlluminator"/> counts only for the start: a silent radar is no
        /// illuminator any more. An <paramref name="urgent"/> target ends it at <see cref="BlindChargeOffThreshold"/>.
        /// </summary>
        public static bool BlindCharge(bool was, bool enabled, bool laserActive, bool soleIlluminator, bool piledriversActive, bool urgent,
            float charge)
        {
            if (!enabled || laserActive || !piledriversActive || float.IsNaN(charge))
            {
                return false;
            }
            return was
                ? charge < (urgent ? BlindChargeOffThreshold : BlindChargeWakeThreshold)
                : soleIlluminator && charge < BlindChargeOffThreshold;
        }

        /// <summary>
        /// Evaluates whether a high-altitude aircraft is eligible for laser harassment (e.g. Mercator 1.1 MW turret
        /// damaging a high-altitude AWACS Medusa to force an RTB).
        /// </summary>
        public static bool AllowHighAltAircraftLase(bool featureEnabled, bool isTurret, float targetAltMsl, float minAltMsl,
            float effectiveness, float minEffectiveness)
        {
            if (!featureEnabled || !isTurret)
            {
                return false;
            }
            if (targetAltMsl < minAltMsl)
            {
                return false;
            }
            float eff = effectiveness > 0f ? effectiveness : 1f;
            return eff >= Math.Max(minEffectiveness, 0.20f);
        }

        public const int TierOwnUrgent = 0;
        public const int TierPiledriver = 1;
        public const int TierOwn = 2;
        public const int TierAlly = 3;
        public const int TierAircraft = 4;

        /// <summary>
        /// Priority of a laser target, lower first: missile about to hit us, Piledriver, other missile at us, missile at an ally, aircraft.
        /// </summary>
        public static int LaserTier(in LaserCandidate c)
        {
            if (c.IsNonMissile)
            {
                return TierAircraft;
            }
            if (c.TargetingMe && c.Urgent)
            {
                return TierOwnUrgent;
            }
            if (c.IsPiledriver)
            {
                return TierPiledriver;
            }
            return c.TargetingMe ? TierOwn : TierAlly;
        }

        /// <summary>Kind of laser target in the trace.</summary>
        public static string LaserKind(int tier)
        {
            switch (tier)
            {
                case TierOwnUrgent:
                case TierOwn: return "own";
                case TierPiledriver: return "piledriver";
                case TierAlly: return "ally";
                default: return "aircraft";
            }
        }

        /// <summary>A missile at us this close to impact (s) goes before a Piledriver.</summary>
        public const float UrgentImpactSeconds = 12f;
        public const float UrgentRange = 3500f;

        /// <summary>NaN = unknown time, taken as urgent; infinity = the missile is not closing.</summary>
        public static bool IsUrgent(float secondsToImpact, float range)
            => range <= UrgentRange || float.IsNaN(secondsToImpact) || secondsToImpact <= UrgentImpactSeconds;

        /// <summary>
        /// Reach of a laser against Piledrivers (m): a turret uses the full range of the weapon (Mercator 150 km). They fly in thin air,
        /// where the beam still works far beyond <paramref name="cappedRange"/>, the reach for other targets; the effectiveness floor
        /// rejects the ones in dense air.
        /// </summary>
        public static float PiledriverReach(float cappedRange, float weaponRange, bool isTurret)
            => isTurret && weaponRange > cappedRange ? weaponRange : cappedRange;

        public const float PiledriverLookaheadSeconds = 90f;
        private const float BoostHorizontalSpeed = 100f;
        private const float BoostRangeFactor = 1.5f;

        /// <summary>
        /// A Piledriver is, or will soon be, within the laser's <paramref name="reach"/>. (<paramref name="dx"/>, <paramref name="dz"/>):
        /// from the aircraft to the missile; the aircraft counts as standing still. Still in vertical boost, it has no direction yet: then
        /// only the distance counts.
        /// </summary>
        public static bool PiledriverExpected(float dx, float dz, float vx, float vz, float range, float reach)
        {
            if (range <= reach)
            {
                return true;
            }
            float v2 = vx * vx + vz * vz;
            if (v2 < BoostHorizontalSpeed * BoostHorizontalSpeed)
            {
                return range <= reach * BoostRangeFactor;
            }
            float t = -(dx * vx + dz * vz) / v2;
            if (t <= 0f)
            {
                return false;
            }
            t = Math.Min(t, PiledriverLookaheadSeconds);
            float cx = dx + vx * t;
            float cz = dz + vz * t;
            return cx * cx + cz * cz <= reach * reach;
        }

        public const float PiledriverReserveStart = 0.85f;
        public const float PiledriverReserveKeep = 0.75f;

        /// <summary>
        /// With a Piledriver expected the capacitor is kept for it: no aircraft, and missiles at allies only from a nearly full charge.
        /// Missiles at us are never held. A nose laser (<paramref name="isTurret"/> false) reaches few Piledrivers: it holds only aircraft.
        /// </summary>
        public static bool HoldForPiledriver(int tier, float charge, bool wasActive, bool isTurret = true)
        {
            if (tier >= TierAircraft)
            {
                return true;
            }
            return isTurret && tier == TierAlly && !float.IsNaN(charge)
                && charge < (wasActive ? PiledriverReserveKeep : PiledriverReserveStart);
        }

        /// <summary>
        /// Picks a prioritized batch of up to <paramref name="maxCount"/> unique targets inside the laser's cone, effective
        /// range, and minimum theoretical effectiveness so the laser station can auto-switch seamlessly on the exact frame
        /// a target dies or becomes ineffective without waiting for the next 4 Hz scan.
        /// Order: <see cref="LaserTier"/>; among Piledrivers and among missiles at allies the target the laser is on, then the one the turret
        /// reaches soonest (<see cref="LaserCandidate.AimSeconds"/>), then the closest.
        /// </summary>
        public static int PickLaserTargets(
            IReadOnlyList<LaserCandidate> candidates,
            float maxRange,
            float maxConeDeg,
            uint[] outIds,
            int maxCount,
            float minEffectiveness = DefaultLaserMinEffectiveness)
        {
            if (candidates == null || outIds == null || maxRange <= 0f || maxConeDeg <= 0f || maxCount <= 0 || outIds.Length == 0)
            {
                return 0;
            }
            int limit = Math.Min(maxCount, outIds.Length);
            int picked = 0;

            while (picked < limit)
            {
                uint bestId = 0;
                int bestTier = int.MaxValue;
                float bestAim = float.MaxValue;
                float bestKey = float.MaxValue; // lower is better (range for missiles, -effectiveness for aircraft)

                for (int i = 0; i < candidates.Count; i++)
                {
                    LaserCandidate c = candidates[i];
                    if (c.Id == 0 || c.Range <= 0f || c.Range > maxRange || c.OffNoseDeg > maxConeDeg)
                    {
                        continue;
                    }
                    if (c.Effectiveness > 0f && c.Effectiveness < minEffectiveness)
                    {
                        continue;
                    }
                    if (Contains(outIds, picked, c.Id))
                    {
                        continue;
                    }
                    int tier = LaserTier(in c);
                    // For missiles: closest range wins; for high-alt aircraft: higher effectiveness (and higher alt) wins.
                    float key = c.IsNonMissile
                        ? -(c.Effectiveness > 0f ? c.Effectiveness : 0.5f) * 10000f + c.Range * 0.1f
                        : c.Range;
                    float aim = tier != TierPiledriver && tier != TierAlly ? 0f : c.Current ? -1f : c.AimSeconds;
                    if (bestId == 0 || tier < bestTier || (tier == bestTier && (aim < bestAim || (aim == bestAim && key < bestKey))))
                    {
                        bestId = c.Id;
                        bestTier = tier;
                        bestAim = aim;
                        bestKey = key;
                    }
                }

                if (bestId == 0)
                {
                    break;
                }
                outIds[picked++] = bestId;
            }

            return picked;
        }

        /// <summary>
        /// Picks the highest-priority target inside the laser's cone and effective range (0 = none).
        /// Order: <see cref="LaserTier"/>.
        /// Within the same tier, shortest range wins.
        /// </summary>
        public static uint PickLaserTarget(IReadOnlyList<LaserCandidate> candidates, float maxRange, float maxConeDeg)
        {
            if (candidates == null || maxRange <= 0f || maxConeDeg <= 0f)
            {
                return 0;
            }
            uint bestId = 0;
            int bestTier = int.MaxValue;
            float bestRange = float.MaxValue;

            for (int i = 0; i < candidates.Count; i++)
            {
                LaserCandidate c = candidates[i];
                if (c.Id == 0 || c.Range <= 0f || c.Range > maxRange || c.OffNoseDeg > maxConeDeg)
                {
                    continue;
                }
                if (c.Effectiveness > 0f && c.Effectiveness < DefaultLaserMinEffectiveness)
                {
                    continue;
                }
                int tier = LaserTier(in c);
                if (bestId == 0
                    || tier < bestTier
                    || (tier == bestTier && c.Range < bestRange))
                {
                    bestId = c.Id;
                    bestTier = tier;
                    bestRange = c.Range;
                }
            }

            return bestId;
        }
    }
}

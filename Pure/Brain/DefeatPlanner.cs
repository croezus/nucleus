using System;
using Nucleus.Pure.Compat;
using Nucleus.Pure.Tactics;

namespace Nucleus.Pure.Brain
{
    /// <summary>Result of evaluating whether to intercept an incoming missile with a point-defense laser instead of evading.</summary>
    public enum LaserInterceptDecision : byte
    {
        /// <summary>Cannot safely intercept with laser (low charge, out of range, salvo overload, or insufficient time) — fly normal evasion.</summary>
        Evade = 0,
        /// <summary>Laser already covers the missile (inside the turret's or nose laser's cone) — hold course/orbit while laser burns it down.</summary>
        HoldAndIntercept = 1,
        /// <summary>The missile is outside the laser's cone and there is enough time (turn + burn + last-ditch margin) — steer toward missile to intercept.</summary>
        TurnToIntercept = 2,
    }

    /// <summary>The countermeasure a missile's seeker reacts to.</summary>
    public enum MissileCounter : byte
    {
        /// <summary>Neither the jammer nor flares do anything (optical, INS, laser, ARAD): manoeuvre, terrain or radar silence only.</summary>
        None = 0,
        /// <summary>The radar jammer (ARH, SARH).</summary>
        Jammer = 1,
        /// <summary>Flares (IR).</summary>
        Flares = 2,
    }

    /// <summary>Pure flare dispensing program: burst hold duration and inter-burst pause.</summary>
    public readonly struct FlareProgram
    {
        public static readonly FlareProgram None = default;

        public readonly bool Active;
        public readonly float BurstHoldSeconds;
        public readonly float BurstGapSeconds;

        public FlareProgram(float burstHoldSeconds, float burstGapSeconds)
        {
            Active = burstHoldSeconds > 0f;
            BurstHoldSeconds = burstHoldSeconds > 0f ? burstHoldSeconds : 0f;
            BurstGapSeconds = burstGapSeconds > 0f ? burstGapSeconds : 0f;
        }
    }

    /// <summary>Pre-warning reaction to a likely shot (pilot-behaviour M2, B4).</summary>
    public enum ThreatReaction : byte
    {
        None,
        /// <summary>Target at the edge of the own radar gimbal: keep the track, cut closure.</summary>
        Crank,
        /// <summary>
        /// Crank while the own missile needs support, then turn cold (drag) before his assumed missile is close: in NO a beam alone does not
        /// break an ARH lock (IL), so the kinematic answer is to run. Not shown to pay off in the traces (the reaction is off by default).
        /// </summary>
        CrankDrag,
        /// <summary>Beam the bearing of an unknown emitter that paints us.</summary>
        SpikeBeam,
    }

    /// <summary>
    /// Missile defeat for brain bots (ROADMAP 3b.6) and the pre-warning reactions (pilot-behaviour M2 / B4).
    /// NO facts that shape it (IL 0.34.6): an ARH missile is heard only at pitbull (≤ 12 km) or seen within 5 km; a seeker loses lock only to
    /// clutter (grows with height difference / radar altitude) or ECM; doppler only <i>boosts</i> a return, so a beam pays off with the jammer.
    /// </summary>
    public static class DefeatPlanner
    {
        /// <summary>BMS distances are in nm for an AMRAAM-class missile; they become fractions of the missile's own range with this reference.</summary>
        public const float BmsReferenceRangeNm = 30f;

        /// <summary>Outside the close band flares are rare (BMS 7.67 s).</summary>
        public const float FlareIntervalFar = 7.67f;

        /// <summary>The BMS close band for flares, as a fraction of the IR missile's max range (4 nm of ~10 nm).</summary>
        public const float FlareCloseFraction = 0.4f;

        /// <summary>
        /// BMS drag window: drag while the missile is between (6 − skill) and (19 − skill) nm, beam outside; here as fractions of the
        /// missile's max range (<see cref="BmsReferenceRangeNm"/>).
        /// </summary>
        public static bool InDragWindow(float missileRange, float missileMaxRange)
        {
            if (missileMaxRange <= 0f || float.IsNaN(missileRange))
            {
                return false;
            }
            float near = DragWindowNearNm / BmsReferenceRangeNm * missileMaxRange;
            float far = DragWindowFarNm / BmsReferenceRangeNm * missileMaxRange;
            return missileRange >= near && missileRange <= far;
        }

        /// <summary>
        /// The defensive manoeuvre against a radar missile: drag only inside the BMS window <b>and</b> when the time-based check of phase 2
        /// (<see cref="DefencePlanner.Best"/>: the motor is out, the missile slow, time to turn away) allows it; otherwise beam.
        /// </summary>
        /// <summary>BMS drag window at the veteran level (6 − 3 and 19 − 3 nm); not a matter of skill since 0.16.1.</summary>
        public const float DragWindowNearNm = 3f;

        public const float DragWindowFarNm = 16f;

        public static DefenceManeuver ChooseRadar(float missileRange, float missileMaxRange, in DefenceSituation s, in DefenceTuning tuning)
        {
            if (InDragWindow(missileRange, missileMaxRange) && DefencePlanner.Best(in s, in tuning) == DefenceManeuver.Drag)
            {
                return DefenceManeuver.Drag;
            }
            return DefenceManeuver.Beam;
        }

        /// <summary>
        /// Altitude to fly while defeating a missile, radar altitude in m. Under a look-down missile or a ground launcher: down to the
        /// skill floor (clutter). Otherwise BMS bands shifted to NO altitudes: above 9 km descend to 6 km, 6–9 km descend 2.4 km, below that
        /// hold; never below the band minimum, which shifts down with skill (1200 m recruit → 300 m ace).
        /// </summary>
        public static float Altitude(float skill, float radarAlt, bool lookDown, bool groundLauncher, in DefenceTuning tuning, float minimumRadarAlt)
        {
            float floor = Math.Max(minimumRadarAlt, PilotSkill.NotchFloor.At(skill));
            if (lookDown || groundLauncher)
            {
                return floor;
            }
            float bandMin = Math.Max(floor, PilotSkill.DefenceBandMin.At(skill));
            float target;
            if (radarAlt > 9000f)
            {
                target = 6000f;
            }
            else if (radarAlt > 6000f)
            {
                target = radarAlt - 2400f;
            }
            else
            {
                target = radarAlt;
            }
            return Math.Max(bandMin, target);
        }

        /// <summary>
        /// 0.22.9+: defence altitude of an AWACS: never below its current radar altitude capped at the AWACS minimum, so a beam
        /// against a long-range SAM does not dive it from 6.5 km into the low IR-SAM / AAA belt.
        /// </summary>
        public static float AwacsAltitude(float defeatAltitude, float radarAlt, float awacsMinAltitude)
        {
            return Math.Max(defeatAltitude, Math.Min(radarAlt, awacsMinAltitude));
        }

        private const float MaxNoseTurnOffNoseDeg = 110f;
        /// <summary>A turn to the missile that has begun is not given up for an estimate this much worse (s).</summary>
        private const float TurnKeepSeconds = 1f;
        private const float MaxTurretTurnOffNoseDeg = 150f;

        /// <summary>
        /// 0.35: evaluates whether a laser-equipped aircraft (turret laser like C-75 Mercator OR gimbaled nose laser like EW-25 Medusa)
        /// should intercept an incoming missile with its laser instead of breaking off into evasive maneuvers.
        /// Both have a limited cone (Mercator turret: 90° around the nose): outside it, turn time via <see cref="DefencePlanner.TurnSeconds"/>
        /// plus <paramref name="aimSeconds"/> (turret slew, 0 for a nose laser) plus burn time must leave enough TTI to still fall back
        /// to <c>LastDitch</c> evasion if the missile survives. A missile still out of reach counts when it comes into reach during the turn.
        /// <paramref name="turning"/>: the aircraft already turns to this missile; a nose laser then keeps the nose on it.
        /// </summary>
        public static LaserInterceptDecision EvaluateLaserIntercept(
            bool hasReadyLaser, bool isTurret, float laserMaxRange, float laserMaxConeDeg, float laserPowerKw,
            float missileDist, float missileOffNoseDeg, float tti, float lastDitchSec,
            int incomingCount, float ownSpeed, float sustainedG,
            float charge, float chargeKj, float laserMinChargeKj, float aimSeconds = 0f, bool turning = false)
        {
            if (!hasReadyLaser || laserMaxRange <= 0f || missileDist <= 30f)
            {
                return LaserInterceptDecision.Evade;
            }
            if (float.IsNaN(tti) || tti <= 0f)
            {
                return LaserInterceptDecision.Evade;
            }
            int maxSalvo = isTurret ? 3 : 2;
            if (incomingCount > maxSalvo)
            {
                return LaserInterceptDecision.Evade;
            }
            if (!float.IsNaN(charge) && charge < 0.28f)
            {
                return LaserInterceptDecision.Evade;
            }
            if (laserMinChargeKj > 0f && !float.IsNaN(chargeKj) && chargeKj < laserMinChargeKj * 1.25f)
            {
                return LaserInterceptDecision.Evade;
            }

            // Estimated laser dwell time to destroy a missile (faster for MW-class turrets than 120 kW nose lasers).
            float burnSeconds = LaserSteerPolicy.BurnSeconds(laserPowerKw);
            float safetyFloor = Math.Max(2.0f, lastDitchSec) + (isTurret ? 1.5f : 0.5f);
            float reach = laserMaxRange * 0.92f;
            float ttiKept = turning ? tti + TurnKeepSeconds : tti;

            float cone = laserMaxConeDeg > 0f ? laserMaxConeDeg : AuxWeaponPlanner.DefaultLaserConeDeg;
            float innerCone = LaserSteerPolicy.InnerCone(cone);
            if (missileOffNoseDeg <= innerCone)
            {
                if (missileDist > reach || ttiKept < safetyFloor + (isTurret ? 0.5f : burnSeconds * 0.5f))
                {
                    return LaserInterceptDecision.Evade;
                }
                // The course would take the narrow cone of a nose laser off the missile again: keep pointing at it.
                return turning && !isTurret ? LaserInterceptDecision.TurnToIntercept : LaserInterceptDecision.HoldAndIntercept;
            }
            // Nose laser (e.g. Medusa 30° cone): never attempt a reversal into a missile. A turret needs only part of the turn.
            if (missileOffNoseDeg > (isTurret ? MaxTurretTurnOffNoseDeg : MaxNoseTurnOffNoseDeg))
            {
                return LaserInterceptDecision.Evade;
            }

            float angleNeeded = missileOffNoseDeg - innerCone;
            float turnSeconds = DefencePlanner.TurnSeconds(angleNeeded, Math.Max(80f, ownSpeed), Math.Max(2f, sustainedG));
            float closure = missileDist / tti;
            if (missileDist - closure * turnSeconds > reach)
            {
                return LaserInterceptDecision.Evade;
            }
            if (turnSeconds + Math.Max(0f, aimSeconds) + burnSeconds + safetyFloor <= ttiKept)
            {
                return LaserInterceptDecision.TurnToIntercept;
            }
            return LaserInterceptDecision.Evade;
        }

        /// <summary>Flare interval: dense inside 2.8 km (or TTI &lt;= 3.5 s), sparse 2.8–3.5 km, off beyond 3.5 km (0.17.3).</summary>
        public static float FlareInterval(float skill, float missileRange, float missileMaxRange)
        {
            return FlareInterval(skill, missileRange, missileMaxRange, 0f, 0f, 0f);
        }

        public static float FlareInterval(float skill, float missileRange, float missileMaxRange, float tti)
        {
            return FlareInterval(skill, missileRange, missileMaxRange, tti, 0f, 0f);
        }

        /// <summary>
        /// 0.35: true when an IR missile with a flare-rejection ramp (<c>extraRejectionStartTime</c>, default 5 s) is in
        /// its pre-ramp window while closing inside 4.5 km / 8.5 s TTI — flaring early before the seeker ramps up gives
        /// much higher decoy probability.
        /// </summary>
        public static bool InIrPreRampWindow(float missileRange, float tti, float missileAge, float irRampStart)
        {
            if (irRampStart <= 0f || missileAge <= 0f)
            {
                return false;
            }
            bool inReach = missileRange <= 4500f || (tti > 0f && tti <= 8.5f);
            return inReach && missileAge >= irRampStart - 2.5f && missileAge <= irRampStart + 1.0f;
        }

        /// <summary>
        /// Flare interval with 0.35 <c>IRSeeker</c> ramp awareness: triggers a dense pre-ramp burst before
        /// <paramref name="irRampStart"/> (5 s) so flares fire while rejection is still at <c>flareRejectionBase</c>.
        /// </summary>
        public static float FlareInterval(float skill, float missileRange, float missileMaxRange, float tti,
            float missileAge, float irRampStart)
        {
            if (InIrPreRampWindow(missileRange, tti, missileAge, irRampStart))
            {
                return PilotSkill.FlareIntervalClose.At(skill);
            }
            if (missileRange > 3500f && (tti <= 0f || tti > 4.5f))
            {
                return float.PositiveInfinity;
            }
            float closeCap = missileMaxRange > 0f ? Math.Min(FlareCloseFraction * missileMaxRange, 2800f) : 2800f;
            bool close = missileRange <= closeCap || (tti > 0f && tti <= 3.5f);
            return close ? PilotSkill.FlareIntervalClose.At(skill) : FlareIntervalFar;
        }

        /// <summary>
        /// Computes a sustained IR flare burst program for active missile defeat, scaled by pilot skill, airframe IR class,
        /// range/TTI urgency, and 0.35 <c>IRSeeker</c> pre-ramp timing. Trigger release on lock-loss stops the burst early.
        /// </summary>
        public static FlareProgram ComputeFlareProgram(
            float skill, float missileRange, float missileMaxRange, float tti,
            float missileAge, float irRampStart, bool coldAirframe, float intervalScale = 1f)
        {
            float scale = intervalScale > 0.05f ? intervalScale : 0.05f;
            bool preRamp = InIrPreRampWindow(missileRange, tti, missileAge, irRampStart);
            if (!preRamp && missileRange > 3500f && (tti <= 0f || tti > 4.5f))
            {
                return FlareProgram.None;
            }
            float closeCap = missileMaxRange > 0f ? Math.Min(FlareCloseFraction * missileMaxRange, 2800f) : 2800f;
            bool urgent = preRamp || missileRange <= closeCap || (tti > 0f && tti <= 4.0f);
            if (urgent)
            {
                float hold = coldAirframe
                    ? PilotSkill.FlareBurstHoldCold.At(skill)
                    : PilotSkill.FlareBurstHoldHot.At(skill);
                float gap = PilotSkill.FlareGapClose.At(skill) * (coldAirframe ? 1.35f : 1.0f) * scale;
                return new FlareProgram(hold, gap);
            }
            float medHold = coldAirframe ? 0.30f : 0.60f;
            float medGap = 1.60f * scale;
            return new FlareProgram(medHold, medGap);
        }

        /// <summary>
        /// Computes a pre-emptive flare burst program when an IR-armed enemy keeps its nose on us inside threat range.
        /// Burst hold populates the 100 m <c>IRSources</c> bubble so <c>IRSeeker.Initialize</c> can pick a flare on launch.
        /// </summary>
        public static FlareProgram ComputePreemptiveFlare(float skill, bool coldAirframe, float intervalScale = 1f)
        {
            float scale = intervalScale > 0.05f ? intervalScale : 0.05f;
            float hold = coldAirframe ? 0.30f : 0.55f;
            float gap = PilotSkill.PreemptiveFlareGap.At(skill) * scale;
            return new FlareProgram(hold, gap);
        }

        /// <summary>
        /// The countermeasure for a vanilla <c>GetSeekerType()</c>. IL 0.35: only <c>ARHSeeker</c> and <c>SARHSeeker</c> listen to
        /// <c>onJam</c>, only <c>IRSeeker</c> looks for flares (tracker #85).
        /// </summary>
        public static MissileCounter CounterFor(string seeker)
        {
            switch (seeker)
            {
                case "ARH":
                case "SARH":
                    return MissileCounter.Jammer;
                case "IR":
                    return MissileCounter.Flares;
                default:
                    return MissileCounter.None;
            }
        }

        /// <summary>
        /// 0.22.1: radar ECM pre-jam from ~7 km (conserves capacitor instead of jamming at 9.5+ km).
        /// Passive mid-course ARH pre-jams inside &lt;= 7.0 km and TTI &lt;= 8 s;
        /// active ARH or SARH jams inside &lt;= 7.5 km and TTI &lt;= 10 s (or TTI &lt;= 7 s).
        /// </summary>
        public static bool ShouldJam(bool isArhPassive, float dist, float tti)
        {
            if (isArhPassive)
            {
                return dist <= 7000f && tti > 0f && tti <= 8f;
            }
            return (dist <= 7500f && tti > 0f && tti <= 10f) || (tti > 0f && tti <= 7f);
        }

        /// <summary>Speed (m/s) along the radar's line of sight up to which the ECM breaks a lock, and up to which a running jammer stays on.</summary>
        public const float NotchRadialSpeed = 25f;
        public const float NotchLeaveSpeed = 35f;

        /// <summary>This late (s) the ECM works also outside the notch.</summary>
        public const float JamAnywhereSeconds = 4f;

        /// <summary>
        /// The zone of the HUD's notch box: the game subtracts the ECM from the return after the doppler boost (10 % per m/s of radial
        /// speed), so the ECM breaks a lock only a few degrees around the exact perpendicular to the radar.
        /// </summary>
        public static bool InNotch(Vec3 own, Vec3 ownVel, Vec3 radar, bool jamming, BalanceProfile profile = null)
        {
            BalanceProfile p = profile ?? BalanceProfile.Current;
            return Math.Abs(Vec3.Dot((own - radar).Normalized, ownVel)) <= (jamming ? p.NotchLeaveSpeed : p.NotchEnterSpeed);
        }

        /// <summary>Whether the beam is now flown exactly (no weave, no terrain or risk-map offset), for the ECM to work.</summary>
        public static bool HoldsNotch(bool hasJammer, bool seekerEmitting, float dist, float tti)
            => hasJammer && seekerEmitting && (dist <= 12000f || (tti > 0f && tti <= 14f));

        /// <summary>The jammer on a beam: in the notch, or at the last moment anywhere; outside it only drains the capacitor.</summary>
        public static bool JamOnBeam(bool wanted, bool inNotch, float tti, BalanceProfile profile = null)
            => wanted && (inNotch || (tti > 0f && tti <= (profile ?? BalanceProfile.Current).JamAnywhereSeconds));

        /// <summary>
        /// Threat priority comparator for <c>DefeatMode.NearestNoticed</c>: prioritizes lowest finite time-to-impact (TTI)
        /// so fast head-on missiles (e.g. Mach 3 Scythes) immediately preempt slower off-axis missiles even when farther away.
        /// Uses a 0.5 s TTI tie-break band with shorter distance to avoid ping-ponging between missiles in the same salvo.
        /// </summary>
        public static bool IsMoreUrgentThreat(float tti, float dist, float bestTti, float bestDist)
        {
            bool hasTti = tti > 0f && !float.IsInfinity(tti) && !float.IsNaN(tti);
            bool bestHasTti = bestTti > 0f && !float.IsInfinity(bestTti) && !float.IsNaN(bestTti);
            if (hasTti && !bestHasTti)
            {
                return true;
            }
            if (!hasTti && bestHasTti)
            {
                return false;
            }
            if (hasTti && bestHasTti && Math.Abs(tti - bestTti) > 0.5f)
            {
                return tti < bestTti;
            }
            return dist < bestDist;
        }

        /// <summary>
        /// Computes reaction delay for an IR missile already alerted via 360° MAWS (<c>MissileWarning</c>) or datalink.
        /// Unlike the legacy blind-cone lockout (which ignored rear-6 MAWS alerts until &lt; 800 m at 1 Hz), every alerted
        /// IR missile is noticed immediately, applying a skill-scaled rear-hemisphere check penalty outside
        /// <see cref="PilotSkill.LookoutHalfAngle"/> and an urgent TTI cap for close ambushes.
        /// </summary>
        public static float ComputeIrNoticeDelay(
            float skill, float dist, float offNose, float tti, bool preWarned,
            float reactionFloor, float alwaysNoticeRange)
        {
            float delay = Math.Max(0f, reactionFloor) + PilotSkill.IrNoticeSeconds.At(skill);
            bool inLookout = preWarned
                || dist <= alwaysNoticeRange
                || offNose <= PilotSkill.LookoutHalfAngle.At(skill);
            if (!inLookout)
            {
                delay += PilotSkill.RearIrPenaltySeconds.At(skill);
            }
            if (tti > 0f && !float.IsInfinity(tti) && !float.IsNaN(tti) && tti < 3.5f)
            {
                float cap = Math.Max(0.15f, tti * 0.25f);
                if (delay > cap)
                {
                    delay = cap;
                }
            }
            return delay;
        }

        /// <summary>
        /// 0.17.1: whether an alerted missile warrants immediate full <c>MissileDefeat</c> (panic notch/dive) vs letting BVR handle long-range threats.
        /// When <paramref name="alreadyDefending"/> is true, applies hysteresis so beaming across the TTI/distance edge does not flip-flop modes.
        /// </summary>
        public static bool IsUrgentThreat(bool isRadar, bool isArhPassive, float dist, float tti, bool alreadyDefending = false)
        {
            if (!isRadar)
            {
                float maxDist = alreadyDefending ? 9000f : 7500f;
                float maxTti = alreadyDefending ? 15f : 12f;
                return dist <= maxDist || (tti > 0f && tti <= maxTti);
            }
            float radarDist = alreadyDefending ? 26000f : 22000f;
            float radarTti = alreadyDefending ? 26f : 22f;
            return dist <= radarDist || (tti > 0f && tti <= radarTti);
        }

        /// <summary>
        /// The RWR still shows this missile: a radar seeker (ARH, SARH) that emits or is guided and has the bot as its target. The defence
        /// goes on until the warning ends, however beaten the missile looks (tracker #87).
        /// </summary>
        public static bool StillWarned(bool radarSeeker, bool seekerEmitting) => radarSeeker && seekerEmitting;

        /// <summary>
        /// 0.17.1: true when a missile has clearly lost lock, been spoofed, or already passed us — stop notching/jamming it.
        /// </summary>
        public static bool IsThreatDefeated(float dist, float closure, float missileOffAxisDeg, float flightTime, float openingSeconds)
        {
            if (closure < -15f && openingSeconds >= 1f)
            {
                return true;
            }
            if (flightTime > 2.5f && dist > 450f && missileOffAxisDeg > 55f)
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// Whether an agile aircraft should execute a terminal orthogonal acceleration snap against a still-tracking missile.
        /// Never interrupts terrain masking, cold IR flaring, non-agile airframes, active radar notch turns, or low-altitude clutter dives.
        /// </summary>
        public static bool ShouldLastDitch(
            bool enabled, bool isRadar, bool isAwacs, bool hasCover, bool coldIrEvade,
            bool turningToNotch, bool flareDryIr, float tti, float lastDitchSec,
            float missileOffAxisDeg, float radarAlt, float defeatAltitude, float ownVelY,
            float gLimit, float speed, float cornerSpeed)
        {
            if (!enabled || isAwacs || hasCover || coldIrEvade)
            {
                return false;
            }
            if (gLimit < 7.0f || (cornerSpeed > 10f && speed < 0.45f * cornerSpeed))
            {
                return false;
            }
            float window = lastDitchSec + (!isRadar && flareDryIr ? 0.35f : 0f);
            if (float.IsNaN(tti) || tti <= 0f || tti > window)
            {
                return false;
            }
            // Missile already off-axis (spoofed / missing / passing): don't break into it.
            if (missileOffAxisDeg > 25f)
            {
                return false;
            }
            if (isRadar)
            {
                // Never abort an active turn onto the beam or a clutter dive below 600 m AGL.
                if (turningToNotch || radarAlt <= 600f)
                {
                    return false;
                }
                if (defeatAltitude <= 250f && ownVelY < -10f)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// After its own active-missile launch the bot lets the missile come off the rail before defending: <c>PilotSkill.PostLaunchHoldSeconds</c>
        /// (1 / 4 / 5 / 5 s at skill 0 / 1 / 2 / 4) + a random fraction. <paramref name="roll"/> is in [0, 1).
        /// </summary>
        public static float PostLaunchHold(float skill, double roll) => PilotSkill.PostLaunchHoldSeconds.At(skill) + (float)roll;

        /// <summary>A passed missile is forgotten after <c>PilotSkill.ForgetSeconds</c> (6 / 3 / 2 / 1 s at skill 0 / 1 / 2 / 4); the bot keeps its manoeuvre that long.</summary>
        public static float ForgetSeconds(float skill) => PilotSkill.ForgetSeconds.At(skill);

        /// <summary>Chance to report a ground launcher: a fixed 64 % at every skill (the BMS (skill + 1)² × 4 % at skill 3). Trace only
        /// (<c>pilot_report</c>); no director request is created.</summary>
        public const float ReportChance = 0.64f;

        /// <summary>
        /// Phase 10 (with the notch, <c>Physics.Notch</c>): the beam heading error of one defence, degrees, signed. A seeker loses the
        /// target only while its radial speed is under the notch speed (30 m/s ≈ 7° off a perfect beam at 250 m/s), so the precision of
        /// the beam is the skill. Uniform in ±(recruit → ace) degrees; <paramref name="roll"/> is in [0, 1).
        /// </summary>
        public static float BeamErrorDeg(float skill, double roll)
        {
            return PilotSkill.BeamErrorDeg.At(skill) * (float)(2.0 * roll - 1.0);
        }

        /// <summary>
        /// 0.22.4: continuous horizontal + vertical evasion weave during missile defeat to break inertial guidance / missile
        /// memory after notch, clutter, ECM, or flare spoof. Radar <c>Beam</c> emphasizes vertical porpoising so the aircraft
        /// stays inside the Doppler notch while shifting its 3D intercept point; <c>Drag</c> and IR defence add stronger
        /// horizontal S-turns to bleed missile energy and step off the extrapolated path.
        /// </summary>
        public static void EvasionWeave(float time, float phaseSeed, float dist, float tti, bool radar, DefenceManeuver maneuver,
            out float headingDeltaDeg, out float altDeltaM, bool notchActive = false)
        {
            headingDeltaDeg = 0f;
            altDeltaM = 0f;
            if (maneuver == DefenceManeuver.Break)
            {
                return;
            }
            // When Doppler notch physics is active, never weave off a radar Beam: ±10..16° heading or ±110 m vertical
            // oscillation immediately pushes 3D radial speed above the 30 m/s notch limit and breaks lock-defeat.
            if (radar && maneuver == DefenceManeuver.Beam && notchActive)
            {
                return;
            }
            bool inWindow = radar
                ? (dist <= 12000f || (tti > 0f && tti <= 14f))
                : (dist <= 4500f || (tti > 0f && tti <= 8f));
            if (!inWindow)
            {
                return;
            }
            bool terminal = (tti > 0f && tti <= 6f) || dist <= 3500f;
            float phase = time * (radar ? 1.95f : 2.1f) + phaseSeed;
            float s1 = (float)Math.Sin(phase);
            float c1 = (float)Math.Cos(phase * 0.85f + 0.6f);
            if (radar)
            {
                if (maneuver == DefenceManeuver.Drag)
                {
                    headingDeltaDeg = s1 * (terminal ? 25f : 20f);
                    altDeltaM = c1 * 120f;
                }
                else
                {
                    // Beam: keep horizontal oscillation tight for Doppler notch, stronger in terminal ECM/clutter phase.
                    headingDeltaDeg = s1 * (terminal ? 16f : 10f);
                    altDeltaM = c1 * (terminal ? 140f : 110f);
                }
            }
            else
            {
                headingDeltaDeg = s1 * (terminal ? 22f : 16f);
                altDeltaM = c1 * 90f;
            }
        }

        /// <summary>
        /// 0.22.4: gentle off-axis jink during post-defeat <c>Hold</c> so a missile coasting on inertial memory after losing
        /// lock misses instead of intersecting a straight-flying aircraft.
        /// </summary>
        public static void HoldWeave(float time, float phaseSeed, out float headingDeltaDeg, out float altDeltaM)
        {
            float sign = Math.Sin(time * 0.9f + phaseSeed) >= 0.0 ? 1f : -1f;
            headingDeltaDeg = sign * 20f;
            altDeltaM = 80f;
        }

        // ---------------------------------------------------------------- pre-warning reactions

        /// <summary>
        /// Seconds of "spiked + hot + inside his range" before the bot assumes a shot (<c>PilotSkill.AssumeShotSeconds</c>, BMS 6 − skill).
        /// </summary>
        public static float AssumeAfter(float skill) => PilotSkill.AssumeShotSeconds.At(skill);

        /// <summary>Crank-drag only against a shot from at least this fraction of his missile range (BMS: a long shot can be outrun).</summary>
        public const float DragShotFraction = 0.7f;

        /// <summary>
        /// Reaction to an assumed shot: crank-then-drag against a long shot (from ≥ 0.7 × his missile range; BMS notches here, but in NO
        /// a notch without clutter does not defeat an ARH: in 0.4.5 Skill1v1 the notching ace lost 10 of 10), crank against a shorter one
        /// (shoot, support, defend at the warning).
        /// </summary>
        public static ThreatReaction AssumedShotReaction(float range, float hisMissileRange)
        {
            bool longShot = hisMissileRange <= 0f || range >= DragShotFraction * hisMissileRange;
            return longShot ? ThreatReaction.CrankDrag : ThreatReaction.Crank;
        }

        /// <summary>Average speed of an air-to-air missile over its flight, as a fraction of its listed speed.</summary>
        public const float AssumedMissileSpeedFraction = 0.8f;

        /// <summary>Drag regardless of own support when his assumed missile is this close (fraction of his missile range).</summary>
        public const float DragNowFraction = 0.3f;

        /// <summary>Drag once the own missile no longer needs support and his assumed missile is this close (fraction of his range).</summary>
        public const float DragFreeFraction = 0.6f;

        /// <summary>
        /// Distance left for his assumed missile, launched from <paramref name="launchDistance"/> m away <paramref name="elapsed"/> s ago at
        /// an average of 0.8 × <paramref name="missileSpeed"/>; never below 0.
        /// </summary>
        public static float AssumedMissileRemaining(float launchDistance, float elapsed, float missileSpeed)
        {
            return Math.Max(0f, launchDistance - Math.Max(0f, elapsed) * AssumedMissileSpeedFraction * Math.Max(0f, missileSpeed));
        }

        /// <summary>Crank-drag: turn cold now? Early when the own missile is gone or active, late (but always) when his is close.</summary>
        public static bool ShouldDrag(float remaining, float hisMissileRange, bool supporting)
        {
            if (hisMissileRange <= 0f)
            {
                return !supporting;
            }
            return remaining <= DragNowFraction * hisMissileRange || (!supporting && remaining <= DragFreeFraction * hisMissileRange);
        }

        /// <summary>
        /// How long to stay cold: until his missile, still <paramref name="remaining"/> m away and chasing at 0.8 × its speed minus ours,
        /// would arrive, plus 5 s; 15–45 s.
        /// </summary>
        public static float DragSeconds(float remaining, float missileSpeed, float ownSpeed)
        {
            float rel = Math.Max(150f, AssumedMissileSpeedFraction * missileSpeed - ownSpeed);
            return Math.Max(15f, Math.Min(45f, remaining / rel + 5f));
        }

        /// <summary>How long to hold the reaction: the expected time of flight of his missile (range / 800 m/s), 10–40 s.</summary>
        public static float AssumedShotSeconds(float range) => Math.Max(10f, Math.Min(40f, range / 800f));

        /// <summary>Beam an unknown emitter's bearing for a fixed 35 s at every skill (FreeFalcon / BMS <c>SetThreat</c> 20 + 5 × skill at
        /// skill 3).</summary>
        public const float SpikeBeamSeconds = 35f;
    }
}

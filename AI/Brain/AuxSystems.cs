using System;
using System.Collections.Generic;
using Nucleus.AI.Director;
using Nucleus.AI.Risk;
using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>Per-bot runtime state for parallel auxiliary weapon channels (<see cref="AuxSystems"/>).</summary>
    internal sealed class AuxState
    {
        public bool Scanned;
        public WeaponStation JamStation;
        public WeaponStation LaserStation;
        public PowerSupply Power;
        public float NextScanAt;

        public bool JamActive;
        public Unit JamPrimary;
        public uint JamPrimaryId;
        public int JamCount;
        public float JamRange;
        public double JamSwitchedAt = double.NegativeInfinity;
        /// <summary>Pods the charge allows (kept between jams for the hysteresis, 0 = not judged yet), and pods running now.</summary>
        public int JamPodsAllowed;
        public int JamPodsOn;
        /// <summary>Engines to full dry power to recharge the capacitor (<c>Brain.Aux.PowerSaver</c>); read by the throttle owners.</summary>
        public bool WantCharge;
        public readonly uint[] JamIds = new uint[8];

        // Per-target persistence hold when a currently jammed target turns its radar OFF.
        public const int MaxJamDarkSlots = 8;
        public readonly uint[] JamDarkIds = new uint[MaxJamDarkSlots];
        public readonly double[] JamDarkSince = new double[MaxJamDarkSlots];
        public readonly float[] JamDarkHold = new float[MaxJamDarkSlots];

        // Per-target reaction delay before acquiring newly emitting non-emergency aircraft or search radars.
        public const int MaxJamSeenSlots = 16;
        public readonly uint[] JamSeenIds = new uint[MaxJamSeenSlots];
        public readonly double[] JamSeenReadyAt = new double[MaxJamSeenSlots];
        public readonly uint[] JamSeenMark = new uint[MaxJamSeenSlots];
        public uint JamSeenGen;

        /// <summary>Emitters left to another jammer of the side, for one trace line each.</summary>
        public readonly HashSet<uint> JamYielded = new HashSet<uint>();

        public bool LaserActive;
        public bool LaserFiring;
        public bool LaserOnMissile;
        public bool LaserOnPiledriver;
        /// <summary>Kind of the current target for the trace (<c>AuxWeaponPlanner.LaserKind</c>).</summary>
        public string LaserKind;
        /// <summary>Piledriver the capacitor is kept for (0 = none), and when one was last expected.</summary>
        public uint LaserHoldId;
        public float LaserHoldAt;
        public Laser LaserWeapon;
        public float LaserPowerKw;
        public float LaserMinChargeKj;
        public float LaserMaxRange;
        /// <summary>Range of the laser weapon itself (m), without the cap for ordinary targets: the reach against Piledrivers.</summary>
        public float LaserWeaponRange;
        public float LaserMaxAngleDeg;
        public bool LaserIsTurret;
        /// <summary>The turret that aims the laser (null for a nose laser); its firing cone gives <see cref="LaserMaxAngleDeg"/>.</summary>
        public Turret LaserTurret;
        public float LaserSlewDegPerSec;

        // Target the aircraft should turn to so the turret can reach it (4 Hz scan; flown by DirectorSteer).
        public Unit LaserSteerTarget;
        public uint LaserSteerId;
        public bool LaserSteerPiledriver;
        public string LaserSteerKind;
        public bool LaserSteering;
        public float LaserSteerAt;
        /// <summary>Target the aircraft is turning to now (0 = none), and when the turn was last commanded.</summary>
        public uint LaserSteerFlownId;
        public float LaserSteerFlownAt;
        /// <summary>When the turret laser was last on a missile, and the course (x, z) kept for it (<c>LaserSteerPolicy.WantsSteady</c>).</summary>
        public float LaserMissileAt = float.NegativeInfinity;
        public bool LaserSteady;
        public Vector2 LaserSteadyCourse;
        /// <summary>The wings are level: the course stays; before, it follows the flight path (<c>LaserSteerPolicy.CourseSettled</c>).</summary>
        public bool LaserSteadySettled;
        /// <summary>When the laser was last on a Piledriver.</summary>
        public float LaserPiledriverAt = float.NegativeInfinity;
        public float LaserSteadyFlownAt;
        /// <summary>Too far from the station: the laser may only lead back to it (<c>LaserSteerPolicy.ReturnFirst</c>).</summary>
        public bool LaserReturning;
        /// <summary>The missile at us the aircraft turns to for its laser (0 = none), see <c>DefeatPlanner.EvaluateLaserIntercept</c>.</summary>
        public uint LaserTurnMissileId;
        public float RadarPowerDrawKw;
        public bool RadarSilencedForPower;
        /// <summary>The only radar on the Piledrivers is off until the laser has charge again (<c>AuxWeaponPlanner.BlindCharge</c>).</summary>
        public bool BlindCharging;
        /// <summary>Until then the radar stays on after a blind charge, and the laser takes only missiles it has found again.</summary>
        public float BlindWakeUntil;
        public Unit LaserTarget;
        public uint LaserTargetId;
        public float LaserRange;
        public float LaserClearTargetsAt;
        public float LaserOnTargetSeconds;
        /// <summary>Seconds of real fire at the current target (for the trace; not reset while the laser burns on).</summary>
        public float LaserFiredSeconds;
        /// <summary>Seconds the turret has not been on the current target (<c>AuxWeaponPlanner.LaserAimlessSeconds</c>).</summary>
        public float LaserAimlessSeconds;
        public bool LaserNoAimTraced;
        public float LaserRadarHoldUntil;

        // Prioritized multi-target laser queue for zero-latency auto-switching in FixedUpdate.
        public const int MaxLaserQueue = 16;
        public readonly uint[] LaserQueueIds = new uint[MaxLaserQueue];
        public readonly Unit[] LaserQueueUnits = new Unit[MaxLaserQueue];
        public readonly bool[] LaserQueueIsMissile = new bool[MaxLaserQueue];
        public readonly bool[] LaserQueueIsPiledriver = new bool[MaxLaserQueue];
        public readonly string[] LaserQueueKind = new string[MaxLaserQueue];
        public int LaserQueueCount;
        public int LaserQueueIndex;

        /// <summary>Hostile Piledrivers in this aircraft's faction tracking database at its last 4 Hz scan.</summary>
        public readonly List<uint> PiledriverIds = new List<uint>(8);

        // Per-target temporary cooldown after continuous firing fails to destroy/neutralize the target.
        public readonly uint[] LaserCooldownIds = new uint[MaxLaserQueue];
        public readonly float[] LaserCooldownUntil = new float[MaxLaserQueue];

        /// <summary>The laser takes another target, or none.</summary>
        public void ResetLaserTimers()
        {
            LaserOnTargetSeconds = 0f;
            LaserFiredSeconds = 0f;
            LaserAimlessSeconds = 0f;
            LaserNoAimTraced = false;
        }

        public void ResetRuntime()
        {
            JamActive = false;
            JamPrimary = null;
            JamPrimaryId = 0;
            JamCount = 0;
            JamRange = 0f;
            JamSwitchedAt = double.NegativeInfinity;
            JamPodsAllowed = 0;
            JamPodsOn = 0;
            WantCharge = false;
            Array.Clear(JamIds, 0, JamIds.Length);
            Array.Clear(JamDarkIds, 0, JamDarkIds.Length);
            Array.Clear(JamDarkSince, 0, JamDarkSince.Length);
            Array.Clear(JamDarkHold, 0, JamDarkHold.Length);
            Array.Clear(JamSeenIds, 0, JamSeenIds.Length);
            Array.Clear(JamSeenReadyAt, 0, JamSeenReadyAt.Length);
            Array.Clear(JamSeenMark, 0, JamSeenMark.Length);
            JamSeenGen = 0;
            JamYielded.Clear();
            LaserActive = false;
            LaserFiring = false;
            LaserOnMissile = false;
            LaserOnPiledriver = false;
            LaserKind = null;
            LaserHoldId = 0;
            LaserHoldAt = 0f;
            RadarSilencedForPower = false;
            BlindCharging = false;
            BlindWakeUntil = 0f;
            ClearLaserSteer();
            LaserSteerFlownId = 0;
            LaserSteerFlownAt = 0f;
            LaserMissileAt = float.NegativeInfinity;
            LaserPiledriverAt = float.NegativeInfinity;
            LaserSteady = false;
            LaserSteadySettled = false;
            LaserReturning = false;
            LaserTurnMissileId = 0;
            LaserTarget = null;
            LaserTargetId = 0;
            LaserRange = 0f;
            LaserClearTargetsAt = 0f;
            ResetLaserTimers();
            LaserRadarHoldUntil = 0f;
            LaserQueueCount = 0;
            LaserQueueIndex = 0;
            PiledriverIds.Clear();
            Array.Clear(LaserQueueIds, 0, LaserQueueIds.Length);
            Array.Clear(LaserQueueUnits, 0, LaserQueueUnits.Length);
            Array.Clear(LaserQueueIsMissile, 0, LaserQueueIsMissile.Length);
            Array.Clear(LaserQueueIsPiledriver, 0, LaserQueueIsPiledriver.Length);
            Array.Clear(LaserCooldownIds, 0, LaserCooldownIds.Length);
            Array.Clear(LaserCooldownUntil, 0, LaserCooldownUntil.Length);
        }

        public void ClearLaserSteer()
        {
            LaserSteerTarget = null;
            LaserSteerId = 0;
            LaserSteerPiledriver = false;
            LaserSteerKind = null;
            LaserSteering = false;
            LaserSteerAt = 0f;
        }
    }

    /// <summary>
    /// Parallel auxiliary weapon &amp; countermeasure channels that execute concurrently alongside ANY active flight maneuver mode
    /// (<c>MissileDefeat</c>, <c>Separate</c>, <c>Threat</c>, <c>Bvr</c>, <c>Wvr</c>, <c>Guns</c>, <c>GunsDefence</c>).
    /// <list type="bullet">
    /// <item><b>Jamming Pods (<c>WeaponInfo.jammer</c>):</b> EW-25 Medusa / Alkyon AB-4 actively jam SARH launchers, active non-HoJ ARH
    /// missiles, ally threats, and emitting enemy radars even while evading missiles or separating.</item>
    /// <item><b>Point-Defense Laser (<c>WeaponInfo.energy</c>):</b> Medusa 120 kW Laser intercepts incoming missiles inside its 30° forward
    /// cone (&lt;= 10 km) without breaking evasion maneuvers.</item>
    /// <item><b>Opportunistic Self-Defence Launch:</b> fires A-A missiles during <c>Separate</c> / <c>MissileDefeat</c> if a clean shot
    /// crosses boresight.</item>
    /// <item><b>Parallel Countermeasures:</b> pops flares / ECM during <c>GunsDefence</c> / <c>Separate</c> / <c>Threat</c> if a missile
    /// enters terminal range.</item>
    /// </list>
    /// </summary>
    internal static class AuxSystems
    {
        private const float ScanInterval = 0.25f;
        private const float AllyMissileMaxRange = 45000f;
        private const float AllyLaserMaxRange = 8000f;
        private const float TurretLaserMaxRangeCap = 35000f;
        private const float AircraftLaserMaxRange = 6000f;
        private const float DefaultJamRange = 50000f;
        private const float LaserClearDelaySeconds = 0.30f;
        private const float LaserAircraftCooldownSeconds = 20f;
        private const float LaserRadarMinRange = 5000f;
        /// <summary>Marks the radar switching of a blind charge in the trace.</summary>
        private const string BlindChargeKind = "low_charge";
        private const float LaserSteerStaleSeconds = 1f;
        /// <summary>The hold ends in the trace only after no Piledriver was expected for this long.</summary>
        private const float LaserHoldEndSeconds = 3f;
        /// <summary>The navigation turn is gentle: part of the G limit it is assumed to use.</summary>
        private const float LaserSteerGFraction = 0.3f;
        private const float LaserSteerMinG = 1.5f;
        /// <summary><c>DirectorSteer</c> commands the turn once a second; without a command for this long the turn is over.</summary>
        private const float LaserSteerFlownSeconds = 2.5f;

        private static readonly System.Reflection.FieldInfo LaserPowerField =
            HarmonyLib.AccessTools.Field(typeof(Laser), "power");
        private static readonly System.Reflection.FieldInfo LaserMinChargeField =
            HarmonyLib.AccessTools.Field(typeof(Laser), "minCharge");
        private static readonly System.Reflection.FieldInfo LaserMaxAngleField =
            HarmonyLib.AccessTools.Field(typeof(Laser), "maxAngle");
        private static readonly System.Reflection.FieldInfo LaserDamageAtRangeField =
            HarmonyLib.AccessTools.Field(typeof(Laser), "damageAtRange");
        private static readonly System.Reflection.FieldInfo TurretTraverseRateField =
            HarmonyLib.AccessTools.Field(typeof(Turret), "traverseRate");
        private static readonly System.Reflection.FieldInfo TurretElevationRateField =
            HarmonyLib.AccessTools.Field(typeof(Turret), "elevationRate");
        private static readonly System.Reflection.FieldInfo RadarPowerDrawField =
            HarmonyLib.AccessTools.Field(typeof(Radar), "powerDraw");

        private static readonly List<JamCandidate> JamBuf = new List<JamCandidate>(24);
        private static readonly List<Unit> JamUnits = new List<Unit>(24);
        private static readonly List<LaserCandidate> LaserBuf = new List<LaserCandidate>(32);
        private static readonly List<Unit> LaserUnits = new List<Unit>(32);
        private static readonly List<LaserCandidate> SteerBuf = new List<LaserCandidate>(32);
        private static readonly List<Unit> SteerUnits = new List<Unit>(32);
        private static readonly uint[] SteerPicked = new uint[1];
        private static readonly uint[] PickedIds = new uint[16];
        private static readonly PersistentID[] SpanIds = new PersistentID[16];
        private static readonly System.Random JamRng = new System.Random();

        /// <summary>
        /// Per FixedUpdate tick for continuous auxiliary weapons (Radar Jamming Pods and 120 kW point-defense Laser).
        /// Runs across ALL brain modes including <see cref="BrainMode.Delegate"/> so orbiting AWACS/SOJ and transiting
        /// SEAD/Strike aircraft jam and lase consistently without vanilla UseJammer interference.
        /// </summary>
        public static void TickWeapons(BrainContext c)
        {
            Aircraft aircraft = c.Aircraft;
            if (aircraft == null || aircraft.disabled)
            {
                return;
            }
            AuxState aux = c.B.Aux;
            if (!aux.Scanned)
            {
                ScanStations(aircraft, aux);
            }
            if (aux.JamStation == null && aux.LaserStation == null)
            {
                return;
            }

            if (c.Now >= aux.NextScanAt)
            {
                aux.NextScanAt = c.Now + ScanInterval;
                aux.WantCharge = PowerSaver && aux.Power != null && !c.B.ShouldRtb && c.B.Fuel.State < 1
                    && AuxWeaponPlanner.WantsChargePower(aux.Power.GetCharge(), aux.WantCharge);

                // Evaluate point-defense laser first so non-emergency offensive jamming yields power during missile intercepts.
                if (BrainConfig.AuxPointDefense != null && BrainConfig.AuxPointDefense.Value && aux.LaserStation != null)
                {
                    UpdateLaserCore(c.Bot, aircraft, c.Hq, c.Now, aux, c);
                }
                else
                {
                    if (aux.LaserActive)
                    {
                        StopLaserCore(aircraft, aux, c);
                    }
                    aux.ClearLaserSteer();
                    EndLaserSteer(c, aux, c.Now);
                    // Nothing manages the radar power with the option off: give back a radar silenced for the capacitor.
                    RestoreRadarIfSilenced(c.Bot, aircraft, aux, c);
                }

                if (BrainConfig.AuxJammingPods != null && BrainConfig.AuxJammingPods.Value && aux.JamStation != null)
                {
                    UpdateJammer(c, aux);
                }
                else if (aux.JamActive)
                {
                    StopJam(c, aux);
                }
            }

            // Continuous weapons (JammingPod / Laser) require per-frame Fire() while active.
            if (aux.JamActive)
            {
                if (aux.JamStation != null && aux.JamPrimary != null && !aux.JamPrimary.disabled && !aux.JamStation.SafetyIsOn(aircraft))
                {
                    FireJamPods(aircraft, aux);
                }
                else
                {
                    StopJam(c, aux);
                }
            }

            TickLaserFire(c.Bot, aircraft, aux, c.Now, c);
        }

        private static bool PowerSaver => BrainConfig.AuxPowerSaver == null || BrainConfig.AuxPowerSaver.Value;

        /// <summary>
        /// Vanilla's <c>WeaponStation.Fire</c> runs every pod; with fewer allowed only the first ones are fired (an unfired pod switches
        /// itself off and draws nothing).
        /// </summary>
        private static void FireJamPods(Aircraft aircraft, AuxState aux)
        {
            WeaponStation st = aux.JamStation;
            if (aux.JamPodsOn <= 0 || aux.JamPodsOn >= AttachedCount(st))
            {
                st.Fire(aircraft, aux.JamPrimary);
                return;
            }
            Vector3 velocity = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
            int fired = 0;
            for (int i = 0; i < st.Weapons.Count && fired < aux.JamPodsOn; i++)
            {
                Weapon w = st.Weapons[i];
                if (w != null && w.IsAttached())
                {
                    w.Fire(aircraft, aux.JamPrimary, velocity, st, default(GlobalPosition));
                    fired++;
                }
            }
            aircraft.SetFiringState(st.Number, true);
        }

        private static int AttachedCount(WeaponStation st)
        {
            int n = 0;
            for (int i = 0; i < st.Weapons.Count; i++)
            {
                if (st.Weapons[i] != null && st.Weapons[i].IsAttached())
                {
                    n++;
                }
            }
            return n;
        }

        /// <summary>Spreads the targets over the pods still on the aircraft, in the order in which they are fired.</summary>
        private static void AssignJamTargets(WeaponStation st, PersistentID[] ids, int count)
        {
            int pod = 0;
            for (int i = 0; i < st.Weapons.Count; i++)
            {
                Weapon w = st.Weapons[i];
                if (w == null || !w.IsAttached())
                {
                    continue;
                }
                if (UnitRegistry.TryGetUnit(ids[pod % count], out Unit u))
                {
                    w.SetTarget(u);
                }
                pod++;
            }
        }

        /// <summary>
        /// 0.35: standalone point-defense laser tick for aircraft not hosted by <see cref="BrainLoop"/>
        /// (e.g. C-75 Mercator flying cargo/drone transport sorties in <c>AIPilotTransportState</c>).
        /// </summary>
        public static void TickLaserOnly(BotState bot, Aircraft aircraft, float now)
        {
            if (bot == null || aircraft == null || aircraft.disabled)
            {
                return;
            }
            if (BrainConfig.AuxPointDefense != null && !BrainConfig.AuxPointDefense.Value)
            {
                ReleaseLaser(bot, aircraft); // switched off live: stop the laser and give back a silenced radar
                TickLaserFire(bot, aircraft, bot.Brain.Aux, now, null); // laser off: only the deferred target clear runs
                return;
            }
            AuxState aux = bot.Brain.Aux;
            if (!aux.Scanned)
            {
                ScanStations(aircraft, aux);
            }
            if (aux.LaserStation == null)
            {
                return;
            }
            if (now >= aux.NextScanAt)
            {
                aux.NextScanAt = now + ScanInterval;
                UpdateLaserCore(bot, aircraft, aircraft.NetworkHQ, now, aux, null);
            }
            TickLaserFire(bot, aircraft, aux, now, null);
        }

        /// <summary>Stops an active point-defense laser when a transport plane leaves <c>AIPilotTransportState</c>.</summary>
        public static void ReleaseLaser(BotState bot, Aircraft aircraft)
        {
            if (bot == null)
            {
                return;
            }
            AuxState aux = bot.Brain.Aux;
            if (aux.LaserActive || aux.LaserFiring)
            {
                StopLaserCore(aircraft, aux, null);
            }
            RestoreRadarIfSilenced(bot, aircraft, aux, null);
        }

        private static void TickLaserFire(BotState bot, Aircraft aircraft, AuxState aux, float now, BrainContext traceCtx)
        {
            if (aux.LaserActive)
            {
                bool stationUnsafe = aux.LaserStation == null || aux.LaserStation.SafetyIsOn(aircraft);
                if (stationUnsafe)
                {
                    StopLaserCore(aircraft, aux, traceCtx);
                    return;
                }

                float maxMslSec = BrainConfig.AuxLaserMaxMissileSeconds != null
                    ? BrainConfig.AuxLaserMaxMissileSeconds.Value
                    : AuxWeaponPlanner.DefaultLaserMaxMissileSeconds;
                float maxAcSec = BrainConfig.AuxLaserMaxAircraftSeconds != null
                    ? BrainConfig.AuxLaserMaxAircraftSeconds.Value
                    : AuxWeaponPlanner.DefaultLaserMaxAircraftSeconds;

                // Detect ineffective continuous lasing (excludes turret slew time because LaserOnTargetSeconds
                // only increments while LaserFiring is true). Heavy Piledriver TBMs get an extended burn budget.
                bool ineffective = aux.LaserTarget != null && !aux.LaserTarget.disabled
                    && AuxWeaponPlanner.IsLaserIneffective(!aux.LaserOnMissile, aux.LaserOnTargetSeconds, maxMslSec, maxAcSec,
                        aux.LaserOnPiledriver, AuxWeaponPlanner.DefaultLaserMaxPiledriverSeconds);
                if (ineffective && aux.LaserOnPiledriver && !HasOtherTarget(aircraft, aux, now, piledriverOnly: true))
                {
                    // Nothing in the queue is worth more than this Piledriver: burn on.
                    aux.LaserOnTargetSeconds = 0f;
                    ineffective = false;
                }
                if (ineffective)
                {
                    float cd = aux.LaserOnPiledriver
                        ? AuxWeaponPlanner.DefaultLaserPiledriverCooldownSeconds
                        : aux.LaserOnMissile
                            ? (BrainConfig.AuxLaserIneffectiveCooldownSeconds != null
                                ? BrainConfig.AuxLaserIneffectiveCooldownSeconds.Value
                                : AuxWeaponPlanner.DefaultLaserIneffectiveCooldownSeconds)
                            : LaserAircraftCooldownSeconds;
                    MarkLaserCooldown(aux, aux.LaserTargetId, now + cd);
                    if (traceCtx != null)
                    {
                        float chg = aux.Power != null ? aux.Power.GetCharge() : float.NaN;
                        TraceAux(traceCtx, "laser_ineffective", aux.LaserTargetId, aux.LaserQueueCount, aux.LaserRange, chg, aux.LaserKind,
                            LaserOffTarget(aircraft, aux), aux.LaserFiredSeconds);
                    }
                }

                bool noAim = !ineffective && LaserCannotAim(aircraft, aux, now, traceCtx);
                bool targetInvalid = ineffective || noAim
                    || aux.LaserTarget == null
                    || aux.LaserTarget.disabled
                    || !IsLaserTargetInEnvelope(aircraft, aux, aux.LaserTarget, aux.LaserOnPiledriver);

                if (targetInvalid)
                {
                    // Zero-latency auto-switch: immediately promote the next live queued target on this exact FixedUpdate
                    // frame without calling StopLaserCore or losing firing momentum.
                    if (!TryAdvanceLaserQueue(aircraft, aux, now, traceCtx))
                    {
                        StopLaserCore(aircraft, aux, traceCtx);
                        return;
                    }
                }

                // Maintain radar lock only when needed (sole illuminator), or deactivate power-hungry radar to boost laser output.
                EnsureLaserRadarLock(bot, aircraft, aircraft.NetworkHQ, aux, now, traceCtx);

                // For turret-mounted lasers (e.g. C-75 Mercator ventral turret), only fire once a turret is actually
                // aimed on target; never force Fire() / SetFiringState(true) while slewing or blocked by the airframe.
                bool readyToFire = !aux.LaserIsTurret || AnyTurretOnTarget(aux.LaserStation);
                if (aux.LaserIsTurret)
                {
                    aux.LaserAimlessSeconds = AuxWeaponPlanner.LaserAimlessSeconds(aux.LaserAimlessSeconds, readyToFire, Time.fixedDeltaTime);
                }
                if (readyToFire)
                {
                    if (!aux.LaserFiring)
                    {
                        aircraft.SetFiringState(aux.LaserStation.Number, true);
                        aux.LaserFiring = true;
                    }
                    aux.LaserOnTargetSeconds += Time.fixedDeltaTime;
                    aux.LaserFiredSeconds += Time.fixedDeltaTime;
                    aux.LaserStation.Fire(aircraft, aux.LaserTarget);
                }
                else if (aux.LaserFiring)
                {
                    aircraft.SetFiringState(aux.LaserStation.Number, false);
                    aux.LaserFiring = false;
                }
            }
            else if (aux.LaserClearTargetsAt > 0f && now >= aux.LaserClearTargetsAt)
            {
                // Deferred clear: Laser.LateUpdate() clears fireCommanded after 0.2s, so clearing targets here
                // guarantees Laser.FixedUpdate() never runs with fireCommanded == true && currentTargetTransform == null.
                aux.LaserClearTargetsAt = 0f;
                if (aux.LaserStation != null && aircraft != null)
                {
                    ClearStationTargets(aircraft, aux.LaserStation);
                }
            }
        }

        private static bool IsLaserTargetInEnvelope(Aircraft aircraft, AuxState aux, Unit tgt, bool isPiledriver)
        {
            if (aircraft == null || tgt == null || tgt.disabled)
            {
                return false;
            }
            Vector3 selfPos = aircraft.transform.position;
            Vector3 to = tgt.transform.position - selfPos;
            float d = to.magnitude;
            if (d > LaserReach(aux, isPiledriver) || d < 25f)
            {
                return false;
            }
            return LaserOffAxis(aircraft, aux, to) <= LaserCone(aux);
        }

        private static float LaserReach(AuxState aux, bool isPiledriver)
        {
            float reach = aux.LaserMaxRange > 0f ? aux.LaserMaxRange : AuxWeaponPlanner.DefaultLaserRange;
            return isPiledriver ? AuxWeaponPlanner.PiledriverReach(reach, aux.LaserWeaponRange, aux.LaserIsTurret) : reach;
        }

        /// <summary>
        /// The turret has not got on its target for <see cref="AuxWeaponPlanner.LaserAimTimeoutSeconds"/>, and the queue holds another one:
        /// the target rests for a moment. Without another target the turret keeps trying.
        /// </summary>
        private static bool LaserCannotAim(Aircraft aircraft, AuxState aux, float now, BrainContext traceCtx)
        {
            if (!aux.LaserIsTurret || aux.LaserTarget == null || aux.LaserTarget.disabled
                || !AuxWeaponPlanner.LaserAimTimedOut(aux.LaserAimlessSeconds))
            {
                return false;
            }
            bool other = HasOtherTarget(aircraft, aux, now, piledriverOnly: false);
            if (traceCtx != null && (other || !aux.LaserNoAimTraced))
            {
                aux.LaserNoAimTraced = true;
                float chg = aux.Power != null ? aux.Power.GetCharge() : float.NaN;
                TraceAux(traceCtx, "laser_no_aim", aux.LaserTargetId, aux.LaserQueueCount, aux.LaserRange, chg, aux.LaserKind,
                    LaserOffTarget(aircraft, aux), aux.LaserFiredSeconds);
            }
            if (other)
            {
                MarkLaserCooldown(aux, aux.LaserTargetId, now + AuxWeaponPlanner.LaserAimCooldownSeconds);
            }
            return other;
        }

        /// <summary>Angle from the axis of the field of fire to the current target (deg), NaN without one.</summary>
        private static float LaserOffTarget(Aircraft aircraft, AuxState aux)
            => aircraft != null && aux.LaserTarget != null
                ? LaserOffAxis(aircraft, aux, aux.LaserTarget.transform.position - aircraft.transform.position)
                : float.NaN;

        /// <summary>The queue holds another target (or another Piledriver) that can be fired at now.</summary>
        private static bool HasOtherTarget(Aircraft aircraft, AuxState aux, float now, bool piledriverOnly)
        {
            for (int i = aux.LaserQueueIndex + 1; i < aux.LaserQueueCount; i++)
            {
                Unit u = aux.LaserQueueUnits[i];
                bool piledriver = aux.LaserQueueIsPiledriver[i];
                if ((piledriver || !piledriverOnly) && u != null && !u.disabled && !IsLaserOnCooldown(aux, aux.LaserQueueIds[i], now)
                    && IsLaserTargetInEnvelope(aircraft, aux, u, piledriver) && HasLos(aircraft.transform.position, u))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Half-angle of the laser's field of fire: the turret's firing cone (Mercator 90°) or the nose laser's gimbal (Medusa 30°).</summary>
        private static float LaserCone(AuxState aux)
        {
            if (aux.LaserMaxAngleDeg > 0f)
            {
                return aux.LaserMaxAngleDeg;
            }
            WeaponInfo wi = aux.LaserStation != null ? aux.LaserStation.WeaponInfo : null;
            return wi != null && wi.targetRequirements.minAlignment > 0f
                ? wi.targetRequirements.minAlignment
                : AuxWeaponPlanner.DefaultLaserConeDeg;
        }

        /// <summary>Angle between the axis of the laser's field of fire and the direction <paramref name="to"/> (deg).</summary>
        private static float LaserOffAxis(Aircraft aircraft, AuxState aux, Vector3 to)
        {
            Vector3 axis = aux.LaserTurret != null && aux.LaserTurret.HasFiringCone(out Vector3 coneForward, out _)
                ? coneForward
                : aircraft.transform.forward;
            return Vector3.Angle(axis, to);
        }

        private static bool TryAdvanceLaserQueue(Aircraft aircraft, AuxState aux, float now, BrainContext traceCtx)
        {
            if (aux.LaserQueueCount <= 0 || aux.LaserStation == null)
            {
                return false;
            }
            for (int i = aux.LaserQueueIndex + 1; i < aux.LaserQueueCount; i++)
            {
                Unit cand = aux.LaserQueueUnits[i];
                uint cid = aux.LaserQueueIds[i];
                if (cand == null || cand.disabled || cid == 0 || IsLaserOnCooldown(aux, cid, now))
                {
                    continue;
                }
                if (!IsLaserTargetInEnvelope(aircraft, aux, cand, aux.LaserQueueIsPiledriver[i]) || !HasLos(aircraft.transform.position, cand))
                {
                    continue;
                }
                aux.LaserQueueIndex = i;
                aux.LaserTarget = cand;
                aux.LaserTargetId = cid;
                aux.LaserOnMissile = aux.LaserQueueIsMissile[i];
                aux.LaserOnPiledriver = aux.LaserQueueIsPiledriver[i];
                aux.LaserKind = aux.LaserQueueKind[i];
                aux.LaserRange = Vector3.Distance(aircraft.transform.position, cand.transform.position);
                float firedBefore = aux.LaserFiredSeconds;
                aux.ResetLaserTimers();
                int assignCount = BuildLaserSpan(aux, i, aux.LaserStation);
                if (assignCount > 0)
                {
                    AssignStationTargets(aircraft, aux.LaserStation, SpanIds, assignCount);
                }
                if (traceCtx != null)
                {
                    float chg = aux.Power != null ? aux.Power.GetCharge() : float.NaN;
                    TraceAux(traceCtx, "laser_switch", cid, aux.LaserQueueCount - i, aux.LaserRange, chg, aux.LaserKind,
                        LaserOffTarget(aircraft, aux), firedBefore);
                }
                return true;
            }
            return false;
        }

        private static int BuildLaserSpan(AuxState aux, int startIndex, WeaponStation st)
        {
            int slots = 1;
            if (st != null)
            {
                int tCount = st.Turrets != null ? st.Turrets.Count : 0;
                int wCount = st.Weapons != null ? st.Weapons.Count : 0;
                slots = Math.Max(1, Math.Min(SpanIds.Length, Math.Max(tCount, wCount)));
            }
            int count = 0;
            for (int i = startIndex; i < aux.LaserQueueCount && count < slots; i++)
            {
                Unit u = aux.LaserQueueUnits[i];
                if (u != null && !u.disabled)
                {
                    SpanIds[count++] = u.persistentID;
                }
            }
            return count;
        }

        private static bool IsLaserOnCooldown(AuxState aux, uint id, float now)
        {
            if (id == 0)
            {
                return false;
            }
            for (int i = 0; i < aux.LaserCooldownIds.Length; i++)
            {
                if (aux.LaserCooldownIds[i] == id)
                {
                    if (now < aux.LaserCooldownUntil[i])
                    {
                        return true;
                    }
                    aux.LaserCooldownIds[i] = 0;
                    aux.LaserCooldownUntil[i] = 0f;
                    return false;
                }
            }
            return false;
        }

        private static void MarkLaserCooldown(AuxState aux, uint id, float until)
        {
            if (id == 0)
            {
                return;
            }
            int slot = 0;
            for (int i = 0; i < aux.LaserCooldownIds.Length; i++)
            {
                if (aux.LaserCooldownIds[i] == id)
                {
                    aux.LaserCooldownUntil[i] = until;
                    return;
                }
                if (aux.LaserCooldownIds[i] == 0 || aux.LaserCooldownUntil[i] < aux.LaserCooldownUntil[slot])
                {
                    slot = i;
                }
            }
            aux.LaserCooldownIds[slot] = id;
            aux.LaserCooldownUntil[slot] = until;
        }

        /// <summary>
        /// Sole-illuminator radar lock hold for non-power-hungry radars (e.g. Medusa) and power-aware radar
        /// management for power-hungry AWACS/laser aircraft (e.g. C-75 Mercator): deactivates radar while firing
        /// the laser unless this aircraft is the sole friendly illuminator for active Piledrivers or its distant target.
        /// </summary>
        private static void EnsureLaserRadarLock(BotState bot, Aircraft aircraft, FactionHQ hq, AuxState aux, float now, BrainContext traceCtx)
        {
            if (aircraft == null || aircraft.radar == null || aux.LaserTarget == null)
            {
                return;
            }
            // ARAD EMCON has highest survival priority: never re-enable radar while an ARAD is homing/tracked.
            if (RadarControl.IsSilencedForArad(bot))
            {
                return;
            }
            bool powerHungry = aux.RadarPowerDrawKw >= AuxWeaponPlanner.PowerHungryRadarMinKw;
            if (powerHungry)
            {
                uint selfId = aircraft.persistentID.Id;
                bool isSolePiledriver = IsSolePiledriverIlluminator(hq, aux, selfId, now);
                bool isSoleLaserTarget = aux.LaserRange > LaserRadarMinRange
                    && AI.Sensors.MissileIlluminatorTracker.IsSoleIlluminator(hq, aux.LaserTargetId, selfId, now);
                if (isSolePiledriver || isSoleLaserTarget)
                {
                    if (aux.RadarSilencedForPower)
                    {
                        RadarControl.SetSilence(bot, RadarSilenceReason.AuxPower, false);
                        aux.RadarSilencedForPower = false;
                    }
                    else if (!aircraft.radar.activated && !RadarControl.IsSilenced(bot))
                    {
                        RadarControl.SetRadarActive(aircraft, true);
                    }
                    aux.LaserRadarHoldUntil = now + 3f;
                }
                else if (aircraft.radar.activated)
                {
                    RadarControl.SetSilence(bot, RadarSilenceReason.AuxPower, true);
                    aux.RadarSilencedForPower = true;
                    if (traceCtx != null)
                    {
                        float chg = aux.Power != null ? aux.Power.GetCharge() : float.NaN;
                        TraceAux(traceCtx, "radar_off_power", aux.LaserTargetId, 1, aux.LaserRange, chg);
                    }
                }
                return;
            }
            if (aux.LaserRange <= LaserRadarMinRange)
            {
                return;
            }
            if (!aircraft.radar.activated && !RadarControl.IsSilenced(bot))
            {
                RadarControl.SetRadarActive(aircraft, true);
            }
            aux.LaserRadarHoldUntil = now + 3f;
        }

        /// <summary>
        /// Evaluates power-hungry radar deactivation for capacitor charging and laser firing on AWACS/laser aircraft
        /// (e.g. C-75 Mercator), keeping radar ON whenever this aircraft is the sole illuminator for tracked Piledrivers
        /// or for its distant (&gt; 5 km) laser target (yielding to ARAD EMCON when active).
        /// </summary>
        private static void ManageLaserRadarPower(BotState bot, Aircraft aircraft, FactionHQ hq, AuxState aux, float now, BrainContext traceCtx)
        {
            if (aircraft == null || aircraft.radar == null || aux.LaserStation == null)
            {
                return;
            }
            bool powerHungry = aux.RadarPowerDrawKw >= AuxWeaponPlanner.PowerHungryRadarMinKw;
            if (!powerHungry)
            {
                return;
            }
            uint selfId = aircraft.persistentID.Id;
            bool piledriversActive = aux.PiledriverIds.Count > 0;
            bool isSolePiledriver = IsSolePiledriverIlluminator(hq, aux, selfId, now);
            bool isSoleLaserTarget = aux.LaserActive && aux.LaserTarget != null && aux.LaserRange > LaserRadarMinRange
                && AI.Sensors.MissileIlluminatorTracker.IsSoleIlluminator(hq, aux.LaserTargetId, selfId, now);
            float charge = aux.Power != null ? aux.Power.GetCharge() : float.NaN;

            bool deactivate = AuxWeaponPlanner.ShouldDeactivateRadarForPower(
                hasPowerHungryRadar: true,
                hasLaser: true,
                laserActive: aux.LaserActive,
                charge: charge,
                wasRadarSilencedForPower: aux.RadarSilencedForPower,
                isSoleIlluminatorForPiledriver: isSolePiledriver,
                isSoleIlluminatorForLaserTarget: isSoleLaserTarget,
                piledriversActive: piledriversActive);

            if (deactivate || aux.BlindCharging)
            {
                if (!aux.RadarSilencedForPower)
                {
                    bool turnedOff = RadarControl.SetSilence(bot, RadarSilenceReason.AuxPower, true);
                    aux.RadarSilencedForPower = true;
                    if (turnedOff && traceCtx != null)
                    {
                        TraceAux(traceCtx, "radar_off_power", aux.LaserTargetId, piledriversActive ? aux.PiledriverIds.Count : 0, aux.LaserRange, charge,
                            aux.BlindCharging ? BlindChargeKind : null);
                    }
                }
            }
            else if (isSolePiledriver || isSoleLaserTarget)
            {
                if (RadarControl.IsSilencedForArad(bot))
                {
                    return;
                }
                if (aux.RadarSilencedForPower)
                {
                    bool turnedOn = RadarControl.SetSilence(bot, RadarSilenceReason.AuxPower, false);
                    aux.RadarSilencedForPower = false;
                    if (turnedOn && traceCtx != null && now < aux.BlindWakeUntil)
                    {
                        TraceAux(traceCtx, "radar_on_power", 0, aux.PiledriverIds.Count, 0f, charge, BlindChargeKind);
                    }
                    else if (turnedOn && traceCtx != null)
                    {
                        TraceAux(traceCtx, "radar_on_illum", aux.LaserTargetId, aux.PiledriverIds.Count, aux.LaserRange, charge);
                    }
                }
                else if (!aircraft.radar.activated && !RadarControl.IsSilenced(bot))
                {
                    RadarControl.SetRadarActive(aircraft, true);
                    if (traceCtx != null)
                    {
                        TraceAux(traceCtx, "radar_on_illum", aux.LaserTargetId, aux.PiledriverIds.Count, aux.LaserRange, charge);
                    }
                }
                aux.LaserRadarHoldUntil = now + 3f;
            }
            else
            {
                RestoreRadarIfSilenced(bot, aircraft, aux, traceCtx);
            }
        }

        /// <summary>
        /// No other friendly sensor sees one of the Piledrivers this aircraft sees. After a blind charge its own last detections are too old
        /// to tell, so it counts as the only one until its radar has scanned again.
        /// </summary>
        private static bool IsSolePiledriverIlluminator(FactionHQ hq, AuxState aux, uint selfId, float now)
            => aux.PiledriverIds.Count > 0
                && (now < aux.BlindWakeUntil
                    || AI.Sensors.MissileIlluminatorTracker.IsSoleIlluminatorForAny(hq, aux.PiledriverIds, selfId, now));

        /// <summary>
        /// Starts and ends the blind charge (tracker #104). True while the laser must wait: also on the scan that ends it, because the missiles
        /// are not found again yet and vanilla fires at their last known position.
        /// </summary>
        private static bool UpdateBlindCharge(Aircraft aircraft, FactionHQ hq, AuxState aux, float now, float charge, bool urgent)
        {
            bool was = aux.BlindCharging;
            bool enabled = BrainConfig.AuxRadarOffLowCharge == null || BrainConfig.AuxRadarOffLowCharge.Value;
            bool sole = !was && aircraft.radar != null && aux.RadarPowerDrawKw >= AuxWeaponPlanner.PowerHungryRadarMinKw
                && IsSolePiledriverIlluminator(hq, aux, aircraft.persistentID.Id, now);
            bool piledrivers = aux.PiledriverIds.Count > 0;
            aux.BlindCharging = AuxWeaponPlanner.BlindCharge(was, enabled, aux.LaserActive, sole, piledrivers, urgent, charge);
            if (aux.BlindCharging)
            {
                aux.BlindWakeUntil = 0f;
                return true;
            }
            if (was && piledrivers)
            {
                aux.BlindWakeUntil = now + AuxWeaponPlanner.BlindChargeWakeSeconds;
                return true;
            }
            return false;
        }

        private static void RestoreRadarIfSilenced(BotState bot, Aircraft aircraft, AuxState aux, BrainContext traceCtx)
        {
            if (aux == null)
            {
                return;
            }
            aux.BlindCharging = false;
            if (!aux.RadarSilencedForPower)
            {
                return;
            }
            aux.RadarSilencedForPower = false;
            bool turnedOn = RadarControl.SetSilence(bot, RadarSilenceReason.AuxPower, false);
            if (turnedOn && traceCtx != null)
            {
                float chg = aux.Power != null ? aux.Power.GetCharge() : float.NaN;
                TraceAux(traceCtx, "radar_on_power", 0, 0, 0f, chg);
            }
        }

        private static bool IsPiledriverMissile(Missile m)
        {
            WeaponInfo wi = m != null ? m.GetWeaponInfo() : null;
            return wi != null && MissileIntercept.IsPiledriver(wi.weaponName, wi.shortName);
        }

        private static bool AnyTurretOnTarget(WeaponStation st)
        {
            if (st == null || st.Turrets == null || st.Turrets.Count == 0)
            {
                return true;
            }
            for (int i = 0; i < st.Turrets.Count; i++)
            {
                Turret t = st.Turrets[i];
                if (t != null && t.IsOnTarget())
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Per FixedUpdate tick while the brain owns flight control (non-Delegate modes) for parallel A-A launch and CMs.</summary>
        public static void TickCombatAux(BrainContext c)
        {
            Aircraft aircraft = c.Aircraft;
            if (aircraft == null || aircraft.disabled)
            {
                return;
            }
            // Parallel opportunistic self-defence A-A missile launch during Separate / MissileDefeat.
            BrainMode mode = c.B.Mode;
            if (BrainConfig.ParallelLaunch != null && BrainConfig.ParallelLaunch.Value
                && (mode == BrainMode.Separate || mode == BrainMode.MissileDefeat)
                && c.Own.AaStationCount > 0 && c.B.Target != null && !c.B.Target.disabled && c.B.Geo.Valid)
            {
                MissileLaunch.MaybeLaunch(c);
            }

            // Parallel countermeasure protection when a non-MissileDefeat mode holds flight control.
            if (mode == BrainMode.GunsDefence || mode == BrainMode.Separate || mode == BrainMode.Threat)
            {
                TickParallelCountermeasures(c);
            }
        }

        /// <summary>Stops any active parallel jamming / laser channels when leaving brain control.</summary>
        public static void Release(BrainContext c)
        {
            if (c == null || c.B == null)
            {
                return;
            }
            AuxState aux = c.B.Aux;
            if (aux.JamActive)
            {
                StopJam(c, aux);
            }
            if (aux.LaserActive)
            {
                StopLaser(c, aux);
            }
            aux.WantCharge = false;
            aux.ClearLaserSteer();
            EndLaserSteer(c, aux, c.Now);
            RestoreRadarIfSilenced(c.Bot, c.Aircraft, aux, c);
        }

        /// <summary>
        /// 0.35: evaluates whether this bot should intercept <paramref name="t"/> with its point-defense laser instead of evading.
        /// Supports both turret lasers (C-75 Mercator, 90° cone) and gimbaled nose lasers (EW-25 Medusa) via turn-time + burn-time margin.
        /// </summary>
        public static LaserInterceptDecision EvaluateLaserIntercept(BrainContext c, MissileThreat t, int incomingCount,
            float dist, float tti, float lastDitchSec)
        {
            if (c == null || c.Aircraft == null || t == null || t.Missile == null || t.Missile.disabled)
            {
                return LaserInterceptDecision.Evade;
            }
            if ((BrainConfig.AuxPointDefense != null && !BrainConfig.AuxPointDefense.Value)
                || (BrainConfig.AuxLaserInterceptOverEvade != null && !BrainConfig.AuxLaserInterceptOverEvade.Value))
            {
                return LaserInterceptDecision.Evade;
            }
            AuxState aux = c.B.Aux;
            if (!aux.Scanned)
            {
                ScanStations(c.Aircraft, aux);
            }
            if (aux.LaserStation == null || aux.LaserStation.SafetyIsOn(c.Aircraft))
            {
                return LaserInterceptDecision.Evade;
            }
            Vector3 selfPos = c.Aircraft.transform.position;
            if (!HasLos(selfPos, t.Missile))
            {
                return LaserInterceptDecision.Evade;
            }
            float maxRange = aux.LaserMaxRange > 0f ? aux.LaserMaxRange : AuxWeaponPlanner.DefaultLaserRange;
            float maxCone = LaserCone(aux);
            float offNose = LaserOffAxis(c.Aircraft, aux, t.Missile.transform.position - selfPos);
            float aimSeconds = aux.LaserIsTurret ? LaserSteerPolicy.AimSeconds(offNose, maxCone, aux.LaserSlewDegPerSec) : 0f;
            float charge = aux.Power != null ? aux.Power.GetCharge() : float.NaN;
            float chargeKj = aux.Power != null ? aux.Power.GetChargeKJ() : float.NaN;
            float sustainedG = Mathf.Max(2f, c.GLimit * 0.65f);
            uint missileId = t.Missile.persistentID.Id;

            LaserInterceptDecision decision = DefeatPlanner.EvaluateLaserIntercept(
                hasReadyLaser: true,
                isTurret: aux.LaserIsTurret,
                laserMaxRange: maxRange,
                laserMaxConeDeg: maxCone,
                laserPowerKw: aux.LaserPowerKw,
                missileDist: dist,
                missileOffNoseDeg: offNose,
                tti: tti,
                lastDitchSec: lastDitchSec,
                incomingCount: incomingCount,
                ownSpeed: c.Speed,
                sustainedG: sustainedG,
                charge: charge,
                chargeKj: chargeKj,
                laserMinChargeKj: aux.LaserMinChargeKj,
                aimSeconds: aimSeconds,
                turning: aux.LaserTurnMissileId == missileId);
            if (decision == LaserInterceptDecision.TurnToIntercept)
            {
                aux.LaserTurnMissileId = missileId;
            }
            else if (aux.LaserTurnMissileId == missileId)
            {
                aux.LaserTurnMissileId = 0;
            }
            return decision;
        }

        private static void ScanStations(Aircraft aircraft, AuxState aux)
        {
            aux.Scanned = true;
            aux.JamStation = null;
            aux.LaserStation = null;
            aux.Power = aircraft.GetPowerSupply();
            aux.RadarPowerDrawKw = 0f;
            if (aircraft.radar != null && RadarPowerDrawField != null && RadarPowerDrawField.GetValue(aircraft.radar) is float rpd && rpd > 0f)
            {
                aux.RadarPowerDrawKw = rpd;
            }
            List<WeaponStation> stations = aircraft.weaponStations;
            if (stations == null)
            {
                return;
            }
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponStation s = stations[i];
                if (s == null || s.WeaponInfo == null || s.Weapons == null || s.Weapons.Count == 0)
                {
                    continue;
                }
                if (s.WeaponInfo.jammer && aux.JamStation == null)
                {
                    aux.JamStation = s;
                }
                else if (s.WeaponInfo.energy && !s.WeaponInfo.jammer && aux.LaserStation == null)
                {
                    aux.LaserStation = s;
                    aux.LaserIsTurret = s.HasTurret();
                    aux.LaserWeapon = null;
                    aux.LaserPowerKw = 0f;
                    aux.LaserMinChargeKj = 0f;
                    aux.LaserMaxAngleDeg = 0f;
                    ScanLaserTurret(s, aux);
                    float rawMax = s.WeaponInfo.targetRequirements.maxRange > 0f
                        ? s.WeaponInfo.targetRequirements.maxRange
                        : AuxWeaponPlanner.DefaultLaserRange;
                    aux.LaserWeaponRange = rawMax;
                    float effectiveMax = aux.LaserIsTurret ? Math.Min(rawMax, TurretLaserMaxRangeCap) : rawMax;
                    for (int wIdx = 0; wIdx < s.Weapons.Count; wIdx++)
                    {
                        if (s.Weapons[wIdx] is Laser l)
                        {
                            aux.LaserWeapon = l;
                            if (LaserPowerField != null && LaserPowerField.GetValue(l) is float lp && lp > aux.LaserPowerKw)
                            {
                                aux.LaserPowerKw = lp;
                            }
                            if (LaserMinChargeField != null && LaserMinChargeField.GetValue(l) is float mc && mc > aux.LaserMinChargeKj)
                            {
                                aux.LaserMinChargeKj = mc;
                            }
                            // A turret's reach is its firing cone; Laser.maxAngle is then only the beam's play around the barrel (1°).
                            if (!aux.LaserIsTurret && LaserMaxAngleField != null && LaserMaxAngleField.GetValue(l) is float ma && ma > aux.LaserMaxAngleDeg)
                            {
                                aux.LaserMaxAngleDeg = ma;
                            }
                            if (!aux.LaserIsTurret && LaserDamageAtRangeField != null && LaserDamageAtRangeField.GetValue(l) is AnimationCurve curve && curve.length > 0)
                            {
                                float curveRange = 0f;
                                Keyframe[] keys = curve.keys;
                                for (int k = 0; k < keys.Length; k++)
                                {
                                    if (keys[k].value > 0.05f && keys[k].time > curveRange)
                                    {
                                        curveRange = keys[k].time;
                                    }
                                }
                                if (curveRange >= 1000f)
                                {
                                    effectiveMax = Math.Min(effectiveMax, curveRange);
                                }
                            }
                            break;
                        }
                    }
                    aux.LaserMaxRange = effectiveMax;
                }
            }
        }

        private static void ScanLaserTurret(WeaponStation s, AuxState aux)
        {
            aux.LaserTurret = null;
            aux.LaserSlewDegPerSec = 0f;
            if (!aux.LaserIsTurret)
            {
                return;
            }
            aux.LaserMaxAngleDeg = 180f;
            for (int i = 0; i < s.Turrets.Count; i++)
            {
                Turret t = s.Turrets[i];
                if (t == null)
                {
                    continue;
                }
                aux.LaserTurret = t;
                if (t.HasFiringCone(out _, out float angle) && angle > 0f)
                {
                    aux.LaserMaxAngleDeg = angle;
                }
                aux.LaserSlewDegPerSec = Mathf.Min(SlewRate(TurretTraverseRateField, t), SlewRate(TurretElevationRateField, t));
                return;
            }
        }

        private static float SlewRate(System.Reflection.FieldInfo field, Turret t)
            => field != null && field.GetValue(t) is float rate && rate > 0f ? rate : LaserSteerPolicy.DefaultSlewDegPerSec;

        private static void UpdateJammer(BrainContext c, AuxState aux)
        {
            Aircraft aircraft = c.Aircraft;
            WeaponStation st = aux.JamStation;
            if (st.SafetyIsOn(aircraft) || st.Weapons == null || st.Weapons.Count == 0)
            {
                if (aux.JamActive)
                {
                    StopJam(c, aux);
                }
                return;
            }

            float maxRange = st.WeaponInfo != null && st.WeaponInfo.targetRequirements.maxRange > 0f
                ? st.WeaponInfo.targetRequirements.maxRange
                : DefaultJamRange;
            int podCount = Math.Min(SpanIds.Length, AttachedCount(st));
            if (podCount == 0)
            {
                if (aux.JamActive)
                {
                    StopJam(c, aux);
                }
                return;
            }

            JamBuf.Clear();
            JamUnits.Clear();
            Vector3 selfPos = aircraft.transform.position;
            PersistentID me = aircraft.persistentID;
            FactionHQ hq = c.Hq;
            bool emergency = false;

            // 1. Incoming threats targeting us (highest priority: SARH launchers, SARH missiles, active non-HoJ ARH).
            List<MissileThreat> threats = c.Bot.Tactics.Threats;
            for (int i = 0; i < threats.Count; i++)
            {
                MissileThreat t = threats[i];
                Missile m = t.Missile;
                if (m == null || m.disabled || m.targetID != me || !t.Radar || float.IsNaN(t.NoticeAt) || c.Now < t.NoticeAt)
                {
                    continue;
                }
                WeaponInfo info = m.GetWeaponInfo();
                bool hoj = AirLoadouts.HomeOnJam(info);
                bool isSarh = t.Seeker == "SARH";
                bool isArhActive = t.Seeker == "ARH" && m.seekerMode != Missile.SeekerMode.passive;

                if (isSarh)
                {
                    if (m.owner != null && !m.owner.disabled && hq != null && hq.IsTargetBeingTracked(m.owner))
                    {
                        float dOwner = Vector3.Distance(selfPos, m.owner.transform.position);
                        if (dOwner <= maxRange && HasLos(selfPos, m.owner))
                        {
                            AddJamCandidate(m.owner, JamCandidateKind.OwnSarhLauncher, dOwner, false);
                            emergency = true;
                        }
                    }
                    if (hq != null && hq.IsTargetBeingTracked(m))
                    {
                        float dMsl = Vector3.Distance(selfPos, m.transform.position);
                        if (dMsl <= maxRange && HasLos(selfPos, m))
                        {
                            AddJamCandidate(m, JamCandidateKind.OwnSarhMissile, dMsl, false);
                            emergency = true;
                        }
                    }
                }
                else if (isArhActive && !hoj && hq != null && hq.IsTargetBeingTracked(m))
                {
                    float dMsl = Vector3.Distance(selfPos, m.transform.position);
                    if (dMsl <= maxRange && HasLos(selfPos, m))
                    {
                        AddJamCandidate(m, JamCandidateKind.OwnActiveArh, dMsl, false);
                        if (dMsl <= 15000f)
                        {
                            emergency = true;
                        }
                    }
                }
            }

            // 2. Ally-threatening radar missiles, requested jam targets, and enemy SAM / search radars in faction tracking DB.
            JamRequestBoard jamBoard = hq != null ? JamCoordinator.BoardOf(hq, create: false) : null;
            float baseRadarOffHold = BrainConfig.AuxJamRadarOffHoldSeconds != null
                ? BrainConfig.AuxJamRadarOffHoldSeconds.Value
                : AuxWeaponPlanner.DefaultJamRadarOffHoldSeconds;
            float baseAcquireDelay = BrainConfig.AuxJamAcquireDelaySeconds != null
                ? BrainConfig.AuxJamAcquireDelaySeconds.Value
                : AuxWeaponPlanner.DefaultJamAcquireDelaySeconds;
            uint seenGen = ++aux.JamSeenGen;
            if (seenGen == 0)
            {
                Array.Clear(aux.JamSeenMark, 0, aux.JamSeenMark.Length);
                seenGen = ++aux.JamSeenGen;
            }
            uint assignedSojTarget = c.Bot.Assignment != null && c.Bot.Assignment.Role == MissionType.Soj ? c.Bot.Assignment.TargetId : 0u;
            uint assignedSeadTarget = c.Bot.Assignment != null && c.Bot.Assignment.Role == MissionType.Sead ? c.Bot.Assignment.TargetId : 0u;
            uint activeSurfaceTarget = 0u;
            if (c.Bot.Pilot != null && c.Bot.Pilot.AICombatState != null)
            {
                Unit ct = AI.Vanilla.CombatModesAccess.GetTarget(c.Bot.Pilot.AICombatState);
                if (ct != null && !ct.disabled && !(ct is Aircraft) && !(ct is Missile))
                {
                    activeSurfaceTarget = ct.persistentID.Id;
                }
            }
            if (hq != null && hq.trackingDatabase != null)
            {
                List<FactionPicture.Entry<Unit>> known = FactionPicture.Of(hq).AirAndRadars;
                for (int k = 0; k < known.Count; k++)
                {
                    Unit u = known[k].Unit;
                    if (u == null || u.disabled || u.NetworkHQ == hq)
                    {
                        continue;
                    }
                    if (u is Missile allyMsl)
                    {
                        if (allyMsl.targetID == me || allyMsl.targetID == PersistentID.None)
                        {
                            continue;
                        }
                        string seeker = allyMsl.GetSeekerType();
                        bool isSarh = seeker == "SARH";
                        bool isArhActive = seeker == "ARH" && allyMsl.seekerMode != Missile.SeekerMode.passive;
                        if (!isSarh && !isArhActive)
                        {
                            continue;
                        }
                        WeaponInfo mInfo = allyMsl.GetWeaponInfo();
                        bool hoj = AirLoadouts.HomeOnJam(mInfo);
                        if (hoj)
                        {
                            continue;
                        }
                        float dMsl = Vector3.Distance(selfPos, allyMsl.transform.position);
                        if (dMsl <= Math.Min(maxRange, AllyMissileMaxRange) && HasLos(selfPos, allyMsl))
                        {
                            AddJamCandidate(allyMsl, JamCandidateKind.AllyMissile, dMsl, false);
                        }
                        if (isSarh && allyMsl.owner != null && !allyMsl.owner.disabled && hq.IsTargetBeingTracked(allyMsl.owner))
                        {
                            float dOwner = Vector3.Distance(selfPos, allyMsl.owner.transform.position);
                            if (dOwner <= maxRange && HasLos(selfPos, allyMsl.owner)
                                && !LeftToOtherJammer(c, aux, hq, allyMsl.owner, dOwner, assignedSojTarget))
                            {
                                AddJamCandidate(allyMsl.owner, JamCandidateKind.AllySarhLauncher, dOwner, false);
                            }
                        }
                    }
                    else
                    {
                        uint uid = u.persistentID.Id;
                        // Keep jamming a radar that is already activated/jammed even if HasRadarEmission() drops while jammed.
                        bool hasActiveRadar = u.HasRadarEmission() || (u.radar is Radar r && r.activated);
                        bool currentlyJammed = aux.JamActive && IsCurrentlyJammed(aux, uid);
                        bool darkHold = false;
                        bool darkInNotice = false;
                        if (!hasActiveRadar)
                        {
                            ClearJamSeenEntry(aux, uid);
                            if (!currentlyJammed || baseRadarOffHold <= 0f)
                            {
                                continue;
                            }
                            GetOrStartJamDark(aux, uid, c.Now, baseRadarOffHold, c.Skill, out double darkSince, out float holdSec);
                            if (!AuxWeaponPlanner.ClassifyDarkHold(c.Now, darkSince, holdSec, out darkInNotice))
                            {
                                ClearJamDarkEntry(aux, uid);
                                continue;
                            }
                            darkHold = true;
                        }
                        else
                        {
                            ClearJamDarkEntry(aux, uid);
                        }
                        float d = Vector3.Distance(selfPos, u.transform.position);
                        if (d > maxRange || !HasLos(selfPos, u))
                        {
                            if (darkHold)
                            {
                                ClearJamDarkEntry(aux, uid);
                            }
                            else
                            {
                                ClearJamSeenEntry(aux, uid);
                            }
                            continue;
                        }
                        if (LeftToOtherJammer(c, aux, hq, u, d, assignedSojTarget))
                        {
                            ClearJamDarkEntry(aux, uid);
                            continue;
                        }
                        if (darkHold && !darkInNotice)
                        {
                            // Phase 2 persistence tail: continue suppressing if pod is free, yield to any active emitter.
                            AddJamCandidate(u, JamCandidateKind.HeldRadarOff, d, false);
                            continue;
                        }
                        if (uid == assignedSojTarget)
                        {
                            AddJamCandidate(u, JamCandidateKind.RequestedRadar, d, false, priority: 120f);
                        }
                        else if (uid == assignedSeadTarget)
                        {
                            // SEAD aircraft carrying a jammer (e.g. EW-25 Medusa) always jam the exact radar they are killing.
                            AddJamCandidate(u, JamCandidateKind.RequestedRadar, d, false, priority: 115f);
                        }
                        else if (uid == activeSurfaceTarget)
                        {
                            AddJamCandidate(u, JamCandidateKind.RequestedRadar, d, false, priority: 112f);
                        }
                        else if (jamBoard != null && jamBoard.TryGet(uid, out JamRequest jr) && c.Now < jr.ExpiresAt)
                        {
                            AddJamCandidate(u, JamCandidateKind.RequestedRadar, d, false, priority: jr.Priority);
                        }
                        else if (u is Aircraft enemyAc)
                        {
                            if (hasActiveRadar && !currentlyJammed && baseAcquireDelay > 0f
                                && !IsJamAcquireReady(aux, uid, c.Now, baseAcquireDelay, c.Skill, seenGen))
                            {
                                continue;
                            }
                            JamCandidateKind kind = Director.CapabilityReader.Of(enemyAc).Radome
                                ? JamCandidateKind.EnemyRadar
                                : JamCandidateKind.EnemyAircraft;
                            AddJamCandidate(u, kind, d, false, priority: darkHold ? 1f : 0f);
                        }
                        else if (HasRadarSamStation(u))
                        {
                            AddJamCandidate(u, JamCandidateKind.EnemySamRadar, d, false);
                        }
                        else
                        {
                            if (hasActiveRadar && !currentlyJammed && baseAcquireDelay > 0f
                                && !IsJamAcquireReady(aux, uid, c.Now, baseAcquireDelay, c.Skill, seenGen))
                            {
                                continue;
                            }
                            AddJamCandidate(u, JamCandidateKind.EnemyRadar, d, false, priority: darkHold ? 1f : 0f);
                        }
                    }
                }
            }
            PruneStaleJamSeen(aux, seenGen);

            float charge = aux.Power != null ? aux.Power.GetCharge() : float.NaN;
            if (AuxWeaponPlanner.JammerYieldsToLaser(aux.LaserActive, aux.LaserOnMissile, emergency)
                || !AuxWeaponPlanner.JammerPowerAllowed(charge, aux.JamActive, emergency))
            {
                if (aux.JamActive)
                {
                    StopJam(c, aux);
                }
                return;
            }

            int pods = podCount;
            if (PowerSaver)
            {
                aux.JamPodsAllowed = AuxWeaponPlanner.JamPodsAllowed(charge, podCount, aux.JamPodsAllowed, false);
                pods = emergency ? podCount : aux.JamPodsAllowed;
            }

            float minDwell = BrainConfig.AuxJamMinDwellSeconds != null
                ? BrainConfig.AuxJamMinDwellSeconds.Value
                : AuxWeaponPlanner.DefaultMinJamDwellSeconds;
            int picked = AuxWeaponPlanner.PickJamTargets(
                JamBuf, pods, maxRange, PickedIds,
                aux.JamActive ? aux.JamIds : null,
                aux.JamActive ? aux.JamCount : 0,
                aux.JamSwitchedAt,
                c.Now,
                minDwell);
            if (picked <= 0)
            {
                if (aux.JamActive)
                {
                    StopJam(c, aux);
                }
                return;
            }

            Unit primary = null;
            float primaryRange = 0f;
            int validCount = 0;
            for (int i = 0; i < picked; i++)
            {
                Unit u = FindUnit(JamBuf, JamUnits, PickedIds[i], out float rng);
                if (u != null && !u.disabled)
                {
                    SpanIds[validCount] = u.persistentID;
                    PickedIds[validCount] = u.persistentID.Id;
                    validCount++;
                    if (primary == null)
                    {
                        primary = u;
                        primaryRange = rng;
                    }
                }
            }
            if (validCount <= 0 || primary == null)
            {
                if (aux.JamActive)
                {
                    StopJam(c, aux);
                }
                return;
            }

            AssignJamTargets(st, SpanIds, validCount);
            if (!aux.JamActive)
            {
                aircraft.SetFiringState(st.Number, true);
            }
            bool changed = !aux.JamActive || aux.JamPrimaryId != primary.persistentID.Id || aux.JamCount != validCount;
            aux.JamActive = true;
            aux.JamPrimary = primary;
            aux.JamPrimaryId = primary.persistentID.Id;
            aux.JamCount = validCount;
            aux.JamRange = primaryRange;
            for (int i = 0; i < validCount; i++)
            {
                aux.JamIds[i] = PickedIds[i];
            }
            for (int i = validCount; i < aux.JamIds.Length; i++)
            {
                aux.JamIds[i] = 0;
            }
            PruneInactiveJamDark(aux);
            if (changed)
            {
                aux.JamSwitchedAt = c.Now;
                TraceAux(c, "jam_on", aux.JamPrimaryId, validCount, primaryRange, charge);
            }
            if (aux.JamPodsOn != pods)
            {
                aux.JamPodsOn = pods;
                TraceAux(c, "jam_pods", aux.JamPrimaryId, pods, primaryRange, charge);
            }
            JamCoordinator.ReportActiveJam(hq, c.Bot.Id, aux.JamIds, validCount, assignedSojTarget, c.Now);
        }

        /// <summary>
        /// Another jammer of the side holds this emitter, so it is no candidate here (tracker #48). Not asked for threats at this aircraft
        /// itself or for missiles at allies: those may be jammed by two.
        /// </summary>
        private static bool LeftToOtherJammer(BrainContext c, AuxState aux, FactionHQ hq, Unit u, float range, uint assignedSojTarget)
        {
            uint id = u.persistentID.Id;
            if (!JamCoordinator.JammedByOther(hq, id, c.Bot.Id, id == assignedSojTarget, c.Now))
            {
                aux.JamYielded.Remove(id);
                return false;
            }
            if (aux.JamYielded.Add(id))
            {
                TraceAux(c, "jam_yield", id, aux.JamCount, range, aux.Power != null ? aux.Power.GetCharge() : float.NaN);
            }
            return true;
        }

        private static void UpdateLaserCore(BotState bot, Aircraft aircraft, FactionHQ hq, float now, AuxState aux, BrainContext traceCtx)
        {
            aux.PiledriverIds.Clear();
            if (aux.LaserSteady && now - aux.LaserSteadyFlownAt > LaserSteerFlownSeconds)
            {
                EndLaserSteady(bot);
            }
            WeaponStation st = aux.LaserStation;
            if (st.SafetyIsOn(aircraft) || st.Weapons == null || st.Weapons.Count == 0)
            {
                aux.ClearLaserSteer();
                EndLaserSteer(traceCtx, aux, now);
                if (aux.LaserActive)
                {
                    StopLaserCore(aircraft, aux, traceCtx);
                }
                return;
            }

            // Use the effective laser damage range (cached in ScanStations) rather than raw WeaponInfo maxRange
            // (which can be 60-80+ km on C-75 Mercator and causes useless laser_on across the map).
            float maxRange = aux.LaserMaxRange > 0f
                ? aux.LaserMaxRange
                : AuxWeaponPlanner.DefaultLaserRange;
            float maxCone = LaserCone(aux);
            // Targets outside the cone count too: DirectorSteer turns the aircraft to the best of them. A nose laser does so on an AWACS
            // station only, and for missiles only. Transport sorties (no brain context) do not turn, the delivery comes first.
            bool onAwacsStation = bot.Assignment != null && bot.Assignment.Role == Pure.Director.MissionType.Awacs;
            bool steerScan = (aux.LaserIsTurret || onAwacsStation) && traceCtx != null && maxCone < 180f
                && (BrainConfig.AuxLaserSteer == null || BrainConfig.AuxLaserSteer.Value);

            LaserBuf.Clear();
            LaserUnits.Clear();
            SteerBuf.Clear();
            SteerUnits.Clear();
            Vector3 selfPos = aircraft.transform.position;
            PersistentID me = aircraft.persistentID;
            bool steerToAircraft = steerScan && aux.LaserIsTurret;
            bool emergency = false;
            bool hasMissileCandidate = false;
            bool hasOwnMissileCandidate = false;
            bool hasPiledriverCandidate = false;
            bool urgentPiledriver = false;
            bool waking = now < aux.BlindWakeUntil;
            float minEff = BrainConfig.AuxLaserMinEffectiveness != null
                ? BrainConfig.AuxLaserMinEffectiveness.Value
                : AuxWeaponPlanner.DefaultLaserMinEffectiveness;

            // Piledrivers first: whether one is coming decides what else the capacitor may be spent on.
            bool hold = ScanPiledrivers(bot, hq, selfPos, now, aux, traceCtx);
            float chargeNow = aux.Power != null ? aux.Power.GetCharge() : float.NaN;
            bool holdAlly = hold && AuxWeaponPlanner.HoldForPiledriver(AuxWeaponPlanner.TierAlly, chargeNow, aux.LaserActive, aux.LaserIsTurret);
            bool holdAircraft = hold && AuxWeaponPlanner.HoldForPiledriver(AuxWeaponPlanner.TierAircraft, chargeNow, aux.LaserActive, aux.LaserIsTurret);

            // 1. Incoming missiles targeting us (Brain Tactics.Threats + vanilla MissileWarning for transport planes).
            List<MissileThreat> threats = bot.Tactics.Threats;
            for (int i = 0; i < threats.Count; i++)
            {
                MissileThreat t = threats[i];
                Missile m = t.Missile;
                if (m == null || m.disabled || m.targetID != me || float.IsNaN(t.NoticeAt) || now < t.NoticeAt
                    || IsLaserOnCooldown(aux, m.persistentID.Id, now))
                {
                    continue;
                }
                Vector3 to = m.transform.position - selfPos;
                float d = to.magnitude;
                if (d > maxRange || d < 30f)
                {
                    continue;
                }
                float cone = LaserOffAxis(aircraft, aux, to);
                if ((steerScan || cone <= maxCone) && HasLos(selfPos, m))
                {
                    float eff = ComputeLaserEffectiveness(aux, m);
                    if (eff > 0f && eff < minEff)
                    {
                        continue;
                    }
                    var cand = new LaserCandidate { Id = m.persistentID.Id, Range = d, OffNoseDeg = cone, TargetingMe = true, Urgent = AuxWeaponPlanner.IsUrgent(SecondsToImpact(m, aircraft), d), Effectiveness = eff, AltitudeMsl = m.GlobalPosition().y };
                    if (steerScan)
                    {
                        AddSteerCandidate(traceCtx, aux, cand, m, to, maxCone);
                    }
                    if (cone > maxCone)
                    {
                        continue;
                    }
                    LaserBuf.Add(cand);
                    LaserUnits.Add(m);
                    hasMissileCandidate = true;
                    hasOwnMissileCandidate = true;
                    if (d <= 3500f)
                    {
                        emergency = true;
                    }
                }
            }

            MissileWarning mw = aircraft.GetMissileWarningSystem();
            if (mw != null && mw.knownMissiles != null)
            {
                for (int i = 0; i < mw.knownMissiles.Count; i++)
                {
                    Missile m = mw.knownMissiles[i];
                    if (m == null || m.disabled || m.targetID != me || ContainsUnit(LaserUnits, m)
                        || IsLaserOnCooldown(aux, m.persistentID.Id, now))
                    {
                        continue;
                    }
                    Vector3 to = m.transform.position - selfPos;
                    float d = to.magnitude;
                    if (d > maxRange || d < 30f)
                    {
                        continue;
                    }
                    float cone = LaserOffAxis(aircraft, aux, to);
                    if ((steerScan || cone <= maxCone) && HasLos(selfPos, m))
                    {
                        float eff = ComputeLaserEffectiveness(aux, m);
                        if (eff > 0f && eff < minEff)
                        {
                            continue;
                        }
                        var cand = new LaserCandidate { Id = m.persistentID.Id, Range = d, OffNoseDeg = cone, TargetingMe = true, Urgent = AuxWeaponPlanner.IsUrgent(SecondsToImpact(m, aircraft), d), Effectiveness = eff, AltitudeMsl = m.GlobalPosition().y };
                        if (steerScan)
                        {
                            AddSteerCandidate(traceCtx, aux, cand, m, to, maxCone);
                        }
                        if (cone > maxCone)
                        {
                            continue;
                        }
                        LaserBuf.Add(cand);
                        LaserUnits.Add(m);
                        hasMissileCandidate = true;
                        hasOwnMissileCandidate = true;
                        if (d <= 3500f)
                        {
                            emergency = true;
                        }
                    }
                }
            }

            // 2. Allied / distant incoming missiles & altitude-evaluated hostile aircraft from faction tracking database.
            if (hq != null && hq.trackingDatabase != null)
            {
                // 0.35: allow high-power / turret lasers (e.g. C-75 Mercator 1.1 MW turret) to use full maxRange against distant missiles.
                float allyRange = aux.LaserIsTurret || maxRange > AuxWeaponPlanner.DefaultLaserRange
                    ? maxRange
                    : Math.Min(maxRange, AllyLaserMaxRange);
                bool allowHighAltAc = BrainConfig.AuxLaserEngageHighAltAircraft == null || BrainConfig.AuxLaserEngageHighAltAircraft.Value;
                float minAcAlt = BrainConfig.AuxLaserAircraftMinAltMeters != null
                    ? BrainConfig.AuxLaserAircraftMinAltMeters.Value
                    : AuxWeaponPlanner.DefaultLaserAircraftMinAltMeters;
                float acRange = aux.LaserIsTurret && allowHighAltAc ? maxRange : Math.Min(maxRange, AircraftLaserMaxRange);
                List<FactionPicture.Entry<Unit>> known = FactionPicture.Of(hq).AirAndRadars;
                for (int k = 0; k < known.Count; k++)
                {
                    Unit u = known[k].Unit;
                    if (u == null || u.disabled || u.NetworkHQ == hq)
                    {
                        continue;
                    }
                    if (IsLaserOnCooldown(aux, u.persistentID.Id, now))
                    {
                        continue;
                    }
                    if (u is Missile m)
                    {
                        bool isPiledriver = IsPiledriverMissile(m);
                        if (m.targetID == me || ContainsUnit(LaserUnits, m) || (holdAlly && !isPiledriver))
                        {
                            continue;
                        }
                        Vector3 to = m.transform.position - selfPos;
                        float d = to.magnitude;
                        if (d > (isPiledriver ? Math.Max(allyRange, LaserReach(aux, true)) : allyRange) || d < 30f)
                        {
                            continue;
                        }
                        float cone = LaserOffAxis(aircraft, aux, to);
                        if ((steerScan || cone <= maxCone) && HasLos(selfPos, m))
                        {
                            float eff = ComputeLaserEffectiveness(aux, m);
                            if (eff > 0f && eff < minEff)
                            {
                                continue;
                            }
                            var cand = new LaserCandidate
                            {
                                Id = m.persistentID.Id,
                                Range = d,
                                OffNoseDeg = cone,
                                TargetingMe = false,
                                IsPiledriver = isPiledriver,
                                Effectiveness = eff,
                                AltitudeMsl = m.GlobalPosition().y,
                                AimSeconds = LaserAimSeconds(aircraft, aux, to),
                                Current = aux.LaserActive && aux.LaserTargetId == m.persistentID.Id,
                            };
                            if (steerScan)
                            {
                                AddSteerCandidate(traceCtx, aux, cand, m, to, maxCone);
                            }
                            if (cone > maxCone)
                            {
                                continue;
                            }
                            if (aux.BlindCharging && isPiledriver && !urgentPiledriver)
                            {
                                urgentPiledriver = UnitRegistry.TryGetUnit(m.targetID, out Unit victim) && victim != null
                                    && SecondsToImpact(m, victim) <= AuxWeaponPlanner.BlindChargeUrgentSeconds;
                            }
                            if (waking && !hq.IsTargetBeingTracked(m))
                            {
                                continue; // the radar has not scanned yet: vanilla would burn at the last known position
                            }
                            LaserBuf.Add(cand);
                            LaserUnits.Add(m);
                            hasMissileCandidate = true;
                            if (isPiledriver)
                            {
                                hasPiledriverCandidate = true;
                                emergency = true;
                            }
                        }
                    }
                    else if (u is Aircraft enemyAc && !hasMissileCandidate && !holdAircraft)
                    {
                        Vector3 to = enemyAc.transform.position - selfPos;
                        float d = to.magnitude;
                        if (d > acRange || d < 50f)
                        {
                            continue;
                        }
                        float altMsl = enemyAc.GlobalPosition().y;
                        float eff = ComputeLaserEffectiveness(aux, enemyAc);
                        if (aux.LaserIsTurret)
                        {
                            // High-power turret laser (e.g. Mercator): only engage high-altitude aircraft where thin air
                            // gives strong laser effectiveness (e.g. forcing enemy AWACS Medusas to RTB).
                            if (!AuxWeaponPlanner.AllowHighAltAircraftLase(allowHighAltAc, true, altMsl, minAcAlt, eff, minEff))
                            {
                                continue;
                            }
                        }
                        else if (d > AircraftLaserMaxRange || (eff > 0f && eff < minEff))
                        {
                            continue;
                        }
                        float cone = LaserOffAxis(aircraft, aux, to);
                        if ((steerToAircraft || cone <= maxCone) && HasLos(selfPos, enemyAc))
                        {
                            var cand = new LaserCandidate { Id = enemyAc.persistentID.Id, Range = d, OffNoseDeg = cone, TargetingMe = false, IsNonMissile = true, Effectiveness = eff, AltitudeMsl = altMsl };
                            if (steerToAircraft)
                            {
                                AddSteerCandidate(traceCtx, aux, cand, enemyAc, to, maxCone);
                            }
                            if (cone > maxCone)
                            {
                                continue;
                            }
                            LaserBuf.Add(cand);
                            LaserUnits.Add(enemyAc);
                        }
                    }
                }
            }

            float charge = chargeNow;
            float chargeKj = aux.Power != null ? aux.Power.GetChargeKJ() : float.NaN;
            // Each candidate was checked against the reach for its kind; only a Piledriver may lie beyond maxRange.
            float pickRange = LaserReach(aux, true);
            UpdateLaserSteer(traceCtx, aux, now, pickRange, maxCone, minEff);
            bool nonMissileOnly = !hasMissileCandidate && LaserBuf.Count > 0;
            bool alliedOnly = hasMissileCandidate && !hasOwnMissileCandidate && !hasPiledriverCandidate;
            float allyPause = BrainConfig.AuxLaserAllyMinCharge != null
                ? BrainConfig.AuxLaserAllyMinCharge.Value
                : AuxWeaponPlanner.DefaultLaserAllyPauseCharge;
            float allyResume = BrainConfig.AuxLaserAllyResumeCharge != null
                ? BrainConfig.AuxLaserAllyResumeCharge.Value
                : AuxWeaponPlanner.DefaultLaserAllyResumeCharge;
            float turretMin = !aux.LaserIsTurret
                ? float.NaN
                : BrainConfig.AuxLaserTurretMinCharge != null
                    ? BrainConfig.AuxLaserTurretMinCharge.Value
                    : AuxWeaponPlanner.DefaultLaserTurretMinCharge;
            bool blind = UpdateBlindCharge(aircraft, hq, aux, now, charge, hasOwnMissileCandidate || urgentPiledriver);
            if (blind || !AuxWeaponPlanner.LaserPowerAllowed(charge, aux.LaserActive, emergency, chargeKj, aux.LaserMinChargeKj,
                nonMissileOnly, alliedOnly, allyPause, allyResume, turretMin))
            {
                if (aux.LaserActive)
                {
                    StopLaserCore(aircraft, aux, traceCtx);
                }
                ManageLaserRadarPower(bot, aircraft, hq, aux, now, traceCtx);
                return;
            }

            int pickedCount = AuxWeaponPlanner.PickLaserTargets(LaserBuf, pickRange, maxCone, PickedIds, AuxState.MaxLaserQueue, minEff);
            if (pickedCount <= 0)
            {
                if (aux.LaserActive)
                {
                    StopLaserCore(aircraft, aux, traceCtx);
                }
                ManageLaserRadarPower(bot, aircraft, hq, aux, now, traceCtx);
                return;
            }

            // Populate prioritized multi-target queue so TickLaserFire auto-switches on the exact FixedUpdate frame
            // a target dies or becomes ineffective (no 0.25 s scan gap).
            int qCount = 0;
            float primaryRange = 0f;
            for (int p = 0; p < pickedCount; p++)
            {
                uint pid = PickedIds[p];
                for (int i = 0; i < LaserBuf.Count; i++)
                {
                    if (LaserBuf[i].Id == pid)
                    {
                        Unit u = LaserUnits[i];
                        if (u != null && !u.disabled)
                        {
                            aux.LaserQueueIds[qCount] = pid;
                            aux.LaserQueueUnits[qCount] = u;
                            aux.LaserQueueIsMissile[qCount] = !LaserBuf[i].IsNonMissile;
                            aux.LaserQueueIsPiledriver[qCount] = LaserBuf[i].IsPiledriver;
                            aux.LaserQueueKind[qCount] = AuxWeaponPlanner.LaserKind(AuxWeaponPlanner.LaserTier(LaserBuf[i]));
                            if (qCount == 0)
                            {
                                primaryRange = LaserBuf[i].Range;
                            }
                            qCount++;
                        }
                        break;
                    }
                }
            }
            for (int i = qCount; i < AuxState.MaxLaserQueue; i++)
            {
                aux.LaserQueueIds[i] = 0;
                aux.LaserQueueUnits[i] = null;
                aux.LaserQueueIsMissile[i] = false;
                aux.LaserQueueIsPiledriver[i] = false;
            }
            aux.LaserQueueCount = qCount;
            aux.LaserQueueIndex = 0;

            if (qCount <= 0)
            {
                if (aux.LaserActive)
                {
                    StopLaserCore(aircraft, aux, traceCtx);
                }
                ManageLaserRadarPower(bot, aircraft, hq, aux, now, traceCtx);
                return;
            }

            Unit tgt = aux.LaserQueueUnits[0];
            uint bestId = aux.LaserQueueIds[0];
            bool isMissileTgt = aux.LaserQueueIsMissile[0];
            bool isPiledriverTgt = aux.LaserQueueIsPiledriver[0];
            int assignCount = BuildLaserSpan(aux, 0, st);
            if (assignCount > 0)
            {
                AssignStationTargets(aircraft, st, SpanIds, assignCount);
            }
            aux.LaserClearTargetsAt = 0f;
            bool changed = !aux.LaserActive || aux.LaserTargetId != bestId;
            float firedAtPrevious = aux.LaserActive ? aux.LaserFiredSeconds : float.NaN;
            if (changed)
            {
                aux.ResetLaserTimers();
            }
            if (!aux.LaserIsTurret && !aux.LaserFiring)
            {
                aircraft.SetFiringState(st.Number, true);
                aux.LaserFiring = true;
            }
            aux.LaserActive = true;
            aux.LaserOnMissile = isMissileTgt;
            aux.LaserOnPiledriver = isPiledriverTgt;
            aux.LaserKind = aux.LaserQueueKind[0];
            aux.LaserTarget = tgt;
            aux.LaserTargetId = bestId;
            aux.LaserRange = primaryRange;
            if (isMissileTgt)
            {
                aux.LaserMissileAt = now;
            }
            if (isPiledriverTgt)
            {
                aux.LaserPiledriverAt = now;
            }

            ManageLaserRadarPower(bot, aircraft, hq, aux, now, traceCtx);

            if (changed && traceCtx != null)
            {
                TraceAux(traceCtx, "laser_on", bestId, qCount, primaryRange, charge, aux.LaserKind,
                    LaserOffTarget(aircraft, aux), firedAtPrevious);
            }
        }

        /// <summary>
        /// Lists the tracked enemy Piledrivers (also those the laser rests from) and tells whether the capacitor is kept for one of them.
        /// </summary>
        private static bool ScanPiledrivers(BotState bot, FactionHQ hq, Vector3 selfPos, float now, AuxState aux, BrainContext traceCtx)
        {
            uint expectedId = 0;
            float expectedRange = float.MaxValue;
            float reach = LaserReach(aux, true);
            List<FactionPicture.Entry<Missile>> missiles = FactionPicture.Of(hq).Missiles;
            for (int i = 0; i < missiles.Count; i++)
            {
                Missile m = missiles[i].Unit;
                if (m == null || m.disabled || m.NetworkHQ == hq || !IsPiledriverMissile(m))
                {
                    continue;
                }
                aux.PiledriverIds.Add(m.persistentID.Id);
                Vector3 to = m.transform.position - selfPos;
                Vector3 v = m.rb != null ? m.rb.linearVelocity : Vector3.zero;
                float d = to.magnitude;
                if (d < expectedRange && AuxWeaponPlanner.PiledriverExpected(to.x, to.z, v.x, v.z, d, reach))
                {
                    expectedId = m.persistentID.Id;
                    expectedRange = d;
                }
            }
            if (BrainConfig.AuxLaserHoldForPiledriver != null && !BrainConfig.AuxLaserHoldForPiledriver.Value)
            {
                expectedId = 0;
            }
            float charge = aux.Power != null ? aux.Power.GetCharge() : float.NaN;
            if (expectedId != 0)
            {
                aux.LaserHoldAt = now;
                if (aux.LaserHoldId == 0 && traceCtx != null)
                {
                    TraceAux(bot, "laser_hold", expectedId, aux.PiledriverIds.Count, expectedRange, charge, "piledriver");
                }
                aux.LaserHoldId = expectedId;
            }
            else if (aux.LaserHoldId != 0 && now - aux.LaserHoldAt > LaserHoldEndSeconds)
            {
                if (traceCtx != null)
                {
                    TraceAux(bot, "laser_hold_end", aux.LaserHoldId, aux.PiledriverIds.Count, 0f, charge, "piledriver");
                }
                aux.LaserHoldId = 0;
            }
            return expectedId != 0;
        }

        /// <summary>Seconds until the missile reaches <paramref name="victim"/> at the present closure.</summary>
        private static float SecondsToImpact(Missile m, Unit victim)
        {
            Vector3 path = victim.transform.position - m.transform.position;
            float dist = path.magnitude;
            Vector3 rel = (m.rb != null ? m.rb.linearVelocity : Vector3.zero) - (victim.rb != null ? victim.rb.linearVelocity : Vector3.zero);
            float closure = dist > 1f ? Vector3.Dot(path / dist, rel) : 0f;
            return DefencePlanner.TimeToImpact(dist, closure);
        }

        private static LaserSteerInput SteerInput(BrainContext c, AuxState aux, in LaserCandidate cand, Unit target, Vector3 to, float maxCone, bool steering)
        {
            float impact = float.NaN;
            if (target is Missile m && UnitRegistry.TryGetUnit(m.targetID, out Unit victim) && victim != null)
            {
                impact = SecondsToImpact(m, victim);
            }
            return new LaserSteerInput
            {
                Steering = steering,
                OffAxisDeg = cand.OffNoseDeg,
                ConeDeg = maxCone,
                ElevationDeg = Mathf.Abs(90f - Vector3.Angle(Vector3.up, to)),
                IsMissile = !cand.IsNonMissile,
                SecondsToImpact = impact,
                Speed = c.Speed,
                TurnG = Mathf.Max(LaserSteerMinG, c.GLimit * LaserSteerGFraction),
                SlewDegPerSec = aux.LaserIsTurret ? aux.LaserSlewDegPerSec : float.PositiveInfinity,
                BurnSeconds = LaserSteerPolicy.BurnSeconds(aux.LaserPowerKw),
                Charge = aux.Power != null ? aux.Power.GetCharge() : float.NaN,
            };
        }

        /// <summary>Notes a target the laser could engage after a turn; one that cannot be engaged in time is left out.</summary>
        private static void AddSteerCandidate(BrainContext c, AuxState aux, in LaserCandidate cand, Unit target, Vector3 to, float maxCone)
        {
            LaserSteerInput input = SteerInput(c, aux, in cand, target, to, maxCone, aux.LaserSteering || aux.LaserActive);
            if (LaserSteerPolicy.CanEngage(in input))
            {
                SteerBuf.Add(cand);
                SteerUnits.Add(target);
            }
        }

        /// <summary>
        /// Chooses the target to turn to: same priority as for firing, but the one the laser is burning, then the one already turned to,
        /// stays unless a more important one appears.
        /// </summary>
        private static void UpdateLaserSteer(BrainContext c, AuxState aux, float now, float maxRange, float maxCone, float minEff)
        {
            int best = -1;
            if (SteerBuf.Count > 0 && AuxWeaponPlanner.PickLaserTargets(SteerBuf, maxRange, 180f, SteerPicked, 1, minEff) > 0)
            {
                best = SteerIndex(SteerPicked[0]);
                int keep = SteerIndex(aux.LaserActive ? aux.LaserTargetId : 0u);
                if (keep < 0)
                {
                    keep = SteerIndex(aux.LaserSteerId);
                }
                if (keep >= 0 && best >= 0 && AuxWeaponPlanner.LaserTier(SteerBuf[keep]) <= AuxWeaponPlanner.LaserTier(SteerBuf[best]))
                {
                    best = keep;
                }
            }
            if (best < 0)
            {
                aux.ClearLaserSteer();
            }
            else
            {
                LaserCandidate cand = SteerBuf[best];
                Unit target = SteerUnits[best];
                LaserSteerInput input = SteerInput(c, aux, in cand, target, target.transform.position - c.Aircraft.transform.position, maxCone, aux.LaserSteering);
                aux.LaserSteering = LaserSteerPolicy.WantsTurn(in input);
                aux.LaserSteerTarget = target;
                aux.LaserSteerId = cand.Id;
                aux.LaserSteerPiledriver = cand.IsPiledriver;
                aux.LaserSteerKind = AuxWeaponPlanner.LaserKind(AuxWeaponPlanner.LaserTier(in cand));
                aux.LaserSteerAt = now;
            }
            if (!aux.LaserSteering || now - aux.LaserSteerFlownAt > LaserSteerFlownSeconds)
            {
                EndLaserSteer(c, aux, now);
            }
        }

        private static int SteerIndex(uint id)
        {
            for (int i = 0; id != 0 && i < SteerBuf.Count; i++)
            {
                if (SteerBuf[i].Id == id)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// The target this bot should turn to for its laser (<c>DirectorSteer</c>, 1 s). <paramref name="piledriverOnly"/>: a missile
        /// defence sortie on its way to a Piledriver does not turn for anything else.
        /// </summary>
        public static bool TryGetLaserSteer(BotState bot, bool piledriverOnly, out Unit target)
        {
            AuxState aux = bot.Brain.Aux;
            target = aux.LaserSteerTarget;
            return aux.LaserSteering && target != null && !target.disabled
                && Time.timeSinceLevelLoad - aux.LaserSteerAt <= LaserSteerStaleSeconds
                && (!piledriverOnly || aux.LaserSteerPiledriver);
        }

        /// <summary>
        /// The course (x, z) to keep while the turret laser works (<c>DirectorSteer</c>, 1 s): the one the aircraft has once its wings are
        /// level, after the orbit or its last turn to a target.
        /// </summary>
        public static bool TryGetLaserSteady(BotState bot, Aircraft aircraft, out Vector2 course)
        {
            AuxState aux = bot.Brain.Aux;
            course = aux.LaserSteadyCourse;
            if (BrainConfig.AuxLaserSteady != null && !BrainConfig.AuxLaserSteady.Value
                || !LaserSteerPolicy.WantsSteady(aux.LaserIsTurret, true, RechargingForPiledriver(aux), Time.timeSinceLevelLoad - aux.LaserMissileAt))
            {
                return false;
            }
            if (!aux.LaserSteady || !aux.LaserSteadySettled)
            {
                Vector3 v = aircraft.rb != null ? aircraft.rb.linearVelocity : aircraft.transform.forward;
                course = new Vector2(v.x, v.z).normalized;
            }
            return course.sqrMagnitude > 0.5f;
        }

        /// <summary>The laser waits only for charge (or for the radar after a blind charge) and fires at Piledrivers again.</summary>
        private static bool RechargingForPiledriver(AuxState aux)
        {
            return !aux.LaserActive && aux.PiledriverIds.Count > 0
                && (aux.BlindCharging || Time.timeSinceLevelLoad < aux.BlindWakeUntil
                    || (aux.Power != null && aux.Power.GetCharge() < AuxWeaponPlanner.BlindChargeOffThreshold));
        }

        /// <summary>
        /// May the laser take the aircraft off its orbit (<c>LaserSteerPolicy.CourseAllowed</c>)? <paramref name="steady"/>: straight on, not a turn.
        /// </summary>
        public static bool LaserCourseAllowed(BotState bot, bool onStation, bool steady, float cosToStation)
        {
            AuxState aux = bot.Brain.Aux;
            bool duty = LaserSteerPolicy.OffStationDefence(steady, bot.Assignment.LaserDuty, aux.PiledriverIds.Count > 0,
                Time.timeSinceLevelLoad - aux.LaserPiledriverAt);
            return LaserSteerPolicy.CourseAllowed(onStation, duty, aux.LaserReturning, cosToStation);
        }

        /// <summary>Once per <c>DirectorSteer.Steer</c>, before the laser's course is asked for.</summary>
        public static void UpdateLaserReturn(BotState bot, float distance, float leash)
        {
            AuxState aux = bot.Brain.Aux;
            aux.LaserReturning = LaserSteerPolicy.ReturnFirst(distance, leash, aux.LaserReturning);
        }

        /// <summary>The course of <see cref="TryGetLaserSteady"/> was commanded.</summary>
        public static void OnLaserSteadyFlown(BotState bot, Vector2 course)
        {
            AuxState aux = bot.Brain.Aux;
            aux.LaserSteadyFlownAt = Time.timeSinceLevelLoad;
            aux.LaserSteadyCourse = course;
            Transform body = bot.Aircraft.transform;
            aux.LaserSteadySettled = LaserSteerPolicy.CourseSettled(aux.LaserSteady && aux.LaserSteadySettled,
                Vector3.Angle(Vector3.ProjectOnPlane(Vector3.up, body.forward), body.up));
            if (!aux.LaserSteady)
            {
                aux.LaserSteady = true;
                TraceAux(bot, "laser_steady", aux.LaserTargetId, aux.LaserQueueCount, aux.LaserRange,
                    aux.Power != null ? aux.Power.GetCharge() : float.NaN, aux.LaserKind, LaserOffTarget(bot.Aircraft, aux));
            }
        }

        /// <summary>The aircraft flies the straight course for its laser now.</summary>
        public static bool OnLaserSteady(BotState bot)
        {
            AuxState aux = bot.Brain.Aux;
            return aux.LaserSteady && Time.timeSinceLevelLoad - aux.LaserSteadyFlownAt <= LaserSteerFlownSeconds;
        }

        public static void EndLaserSteady(BotState bot)
        {
            AuxState aux = bot.Brain.Aux;
            aux.LaserSteadySettled = false;
            if (aux.LaserSteady)
            {
                aux.LaserSteady = false;
                TraceAux(bot, "laser_steady_end", aux.LaserTargetId, aux.LaserQueueCount, aux.LaserRange,
                    aux.Power != null ? aux.Power.GetCharge() : float.NaN, aux.LaserKind, LaserOffTarget(bot.Aircraft, aux));
            }
        }

        /// <summary>Time the turret needs to get from where it points now to the direction <paramref name="to"/> (s); 0 for a nose laser.</summary>
        private static float LaserAimSeconds(Aircraft aircraft, AuxState aux, Vector3 to)
        {
            if (!aux.LaserIsTurret || aux.LaserWeapon == null)
            {
                return 0f;
            }
            Vector3 beam = aircraft.transform.InverseTransformDirection(aux.LaserWeapon.transform.forward);
            Vector3 target = aircraft.transform.InverseTransformDirection(to);
            return LaserSteerPolicy.TurretAimSeconds(new Vec3(beam.x, beam.y, beam.z), new Vec3(target.x, target.y, target.z), aux.LaserSlewDegPerSec);
        }

        /// <summary>The turn to <see cref="TryGetLaserSteer"/>'s target was commanded.</summary>
        public static void OnLaserSteerFlown(BotState bot, float range)
        {
            AuxState aux = bot.Brain.Aux;
            EndLaserSteady(bot); // a new course after the turn
            aux.LaserSteerFlownAt = Time.timeSinceLevelLoad;
            if (aux.LaserSteerFlownId != aux.LaserSteerId)
            {
                aux.LaserSteerFlownId = aux.LaserSteerId;
                TraceAux(bot, "laser_steer", aux.LaserSteerId, 1, range, aux.Power != null ? aux.Power.GetCharge() : float.NaN,
                    aux.LaserSteerKind);
            }
        }

        private static void EndLaserSteer(BrainContext c, AuxState aux, float now)
        {
            if (aux.LaserSteerFlownId == 0)
            {
                return;
            }
            uint prev = aux.LaserSteerFlownId;
            aux.LaserSteerFlownId = 0;
            if (c != null)
            {
                TraceAux(c, "laser_steer_end", prev, 0, now - aux.LaserSteerFlownAt, aux.Power != null ? aux.Power.GetCharge() : float.NaN);
            }
        }

        private static float ComputeLaserEffectiveness(AuxState aux, Unit target)
        {
            if (aux == null || aux.LaserWeapon == null || target == null)
            {
                return 0f; // 0 = unknown → treated as valid by planner
            }
            try
            {
                return aux.LaserWeapon.GetTheoreticalEffectiveness(target.GlobalPosition(), target is Missile);
            }
            catch
            {
                return 0f;
            }
        }

        private static bool ContainsUnit(List<Unit> list, Unit u)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], u)) return true;
            }
            return false;
        }

        /// <summary>BZ2: vanilla flies the attack run of a raid; flares and jammer work beside it.</summary>
        public static void TickAttackRun(BrainContext c)
        {
            RaidState s = c.B.Raid;
            if (RaidControl.InAttackRun(c.Bot))
            {
                s.Countermeasures = true;
                TickParallelCountermeasures(c);
            }
            else if (s.Countermeasures)
            {
                s.Countermeasures = false;
                Executor.ReleaseCountermeasures(c);
            }
        }

        private static void TickParallelCountermeasures(BrainContext c)
        {
            // A closer optical missile must not take the jammer or the flares away from the missile behind it.
            MissileThreat t = DefeatMode.NearestNoticed(c, counterableOnly: true);
            if (t == null || t.Missile == null || t.Missile.disabled)
            {
                Executor.ReleaseFlares(c);
                if (c.B.JamOwned)
                {
                    Executor.Jam(c, false);
                }
                return;
            }
            Missile m = t.Missile;
            Vec3 mp = BrainContext.V(m.GlobalPosition());
            Vec3 mv = BrainContext.V(m.rb != null ? m.rb.linearVelocity : Vector3.zero);
            float dist = Vec3.Distance(mp, c.Self);
            float closure = Vec3.Dot((c.Self - mp).Normalized, mv - c.Vel);
            float tti = DefencePlanner.TimeToImpact(dist, closure);

            if (t.Counter == MissileCounter.Jammer)
            {
                Executor.ReleaseFlares(c);
                bool arhPassive = t.Seeker == "ARH" && m.seekerMode == Missile.SeekerMode.passive;
                WeaponInfo rInfo = m.GetWeaponInfo();
                bool hojHold = AirLoadouts.HomeOnJam(rInfo) && dist > 6000f;
                bool jam = TacticsConfig.Ecm.Value && !hojHold && DefeatPlanner.ShouldJam(arhPassive, dist, tti);
                if (CnoEvilCompat.Active)
                {
                    t.InNotch = RadarDefence.InNotch(c.Aircraft, m, c.B.JamOwned);
                    jam = RadarDefence.WantEcm(c.Bot, c.Aircraft, m, dist, tti,
                        TacticsConfig.Ecm.Value && DefeatPlanner.ShouldJam(arhPassive, dist, tti), t.InNotch, true);
                }
                Executor.Jam(c, jam);
                if (jam && c.B.JamOwned)
                {
                    t.JamSeconds += Time.fixedDeltaTime;
                    t.JamNotchSeconds += t.InNotch ? Time.fixedDeltaTime : 0f;
                }
            }
            else
            {
                WeaponInfo info = m.GetWeaponInfo();
                PilotProfile.TryGetIrRamp(info, out float rampStart, out _);
                float maxRange = info != null ? info.targetRequirements.maxRange : 0f;
                bool coldAirframe = VisionTick.CombatIrIntensity(c.Aircraft) < 0.85f;
                FlareProgram prog = DefeatPlanner.ComputeFlareProgram(
                    c.Skill, dist, maxRange, tti, m.timeSinceSpawn, rampStart, coldAirframe, TacticsConfig.FlareIntervalScale.Value);
                if (prog.Active)
                {
                    Executor.Flares(c, in prog);
                }
                else
                {
                    Executor.ReleaseFlares(c);
                }
            }
        }

        private static void StopJam(BrainContext c, AuxState aux)
        {
            uint prev = aux.JamPrimaryId;
            float charge = aux.Power != null ? aux.Power.GetCharge() : float.NaN;
            if (aux.JamStation != null && c.Aircraft != null)
            {
                ClearStationTargets(aux.JamStation);
                c.Aircraft.SetFiringState(aux.JamStation.Number, false);
            }
            aux.JamActive = false;
            aux.JamPrimary = null;
            aux.JamPrimaryId = 0;
            aux.JamCount = 0;
            aux.JamPodsOn = 0;
            aux.JamRange = 0f;
            Array.Clear(aux.JamIds, 0, aux.JamIds.Length);
            Array.Clear(aux.JamDarkIds, 0, aux.JamDarkIds.Length);
            Array.Clear(aux.JamDarkSince, 0, aux.JamDarkSince.Length);
            Array.Clear(aux.JamDarkHold, 0, aux.JamDarkHold.Length);
            if (prev != 0)
            {
                TraceAux(c, "jam_off", prev, 0, 0f, charge);
            }
        }

        private static void StopLaser(BrainContext c, AuxState aux)
            => StopLaserCore(c.Aircraft, aux, c);

        private static void StopLaserCore(Aircraft aircraft, AuxState aux, BrainContext traceCtx)
        {
            uint prev = aux.LaserTargetId;
            string kind = aux.LaserKind;
            float charge = aux.Power != null ? aux.Power.GetCharge() : float.NaN;
            float off = LaserOffTarget(aircraft, aux);
            float fired = aux.LaserFiredSeconds;
            if (aux.LaserStation != null && aircraft != null)
            {
                aircraft.SetFiringState(aux.LaserStation.Number, false);
                // Clear turret target immediately so vanilla Turret.FixedUpdate() stops calling Fire(),
                // while deferring Laser.SetTarget(null) until after Laser.LateUpdate() clears fireCommanded
                // (prevents vanilla Laser.FixedUpdate's 20 km blind boresight beam when currentTargetTransform == null).
                if (aux.LaserStation.Turrets != null)
                {
                    for (int i = 0; i < aux.LaserStation.Turrets.Count; i++)
                    {
                        Turret t = aux.LaserStation.Turrets[i];
                        if (t != null)
                        {
                            t.SetTarget(default(PersistentID), aux.LaserStation.Number);
                        }
                    }
                }
                aux.LaserClearTargetsAt = Time.timeSinceLevelLoad + LaserClearDelaySeconds;
            }
            aux.LaserActive = false;
            aux.LaserFiring = false;
            aux.LaserOnMissile = false;
            aux.LaserOnPiledriver = false;
            aux.LaserKind = null;
            aux.LaserTarget = null;
            aux.LaserTargetId = 0;
            aux.LaserRange = 0f;
            aux.ResetLaserTimers();
            aux.LaserQueueCount = 0;
            aux.LaserQueueIndex = 0;
            if (prev != 0 && traceCtx != null)
            {
                TraceAux(traceCtx, "laser_off", prev, 0, 0f, charge, kind, off, fired);
            }
        }

        private static void AssignStationTargets(Aircraft aircraft, WeaponStation st, PersistentID[] ids, int count)
        {
            if (st == null || count <= 0)
            {
                return;
            }
            AssignStationTargets(st, ids, count);
            if (st.Turrets != null && st.Turrets.Count > 0)
            {
                int idx = 0;
                for (int i = 0; i < st.Turrets.Count; i++)
                {
                    if (idx >= count)
                    {
                        idx = 0;
                    }
                    Turret t = st.Turrets[i];
                    if (t != null)
                    {
                        t.SetTarget(ids[idx], st.Number);
                    }
                    idx++;
                }
            }
        }

        private static void ClearStationTargets(Aircraft aircraft, WeaponStation st)
        {
            if (st == null)
            {
                return;
            }
            if (st.Turrets != null)
            {
                for (int i = 0; i < st.Turrets.Count; i++)
                {
                    Turret t = st.Turrets[i];
                    if (t != null)
                    {
                        t.SetTarget(default(PersistentID), st.Number);
                    }
                }
            }
            ClearStationTargets(st);
        }

        private static void AssignStationTargets(WeaponStation st, PersistentID[] ids, int count)
        {
            List<Weapon> weapons = st.Weapons;
            if (weapons == null || weapons.Count == 0 || count <= 0)
            {
                return;
            }
            int idx = 0;
            for (int i = 0; i < weapons.Count; i++)
            {
                if (idx >= count)
                {
                    idx = 0;
                }
                if (weapons[i] != null && UnitRegistry.TryGetUnit(ids[idx], out Unit u))
                {
                    weapons[i].SetTarget(u);
                }
                idx++;
            }
        }

        private static void ClearStationTargets(WeaponStation st)
        {
            List<Weapon> weapons = st.Weapons;
            if (weapons == null)
            {
                return;
            }
            for (int i = 0; i < weapons.Count; i++)
            {
                if (weapons[i] != null)
                {
                    weapons[i].SetTarget(null);
                }
            }
        }

        private static void AddJamCandidate(Unit u, JamCandidateKind kind, float range, bool hoj, float priority = 0f)
        {
            JamBuf.Add(new JamCandidate { Id = u.persistentID.Id, Kind = kind, Range = range, HomeOnJam = hoj, Priority = priority });
            JamUnits.Add(u);
        }

        private static bool IsCurrentlyJammed(AuxState aux, uint uid)
        {
            if (uid == 0 || aux.JamCount <= 0)
            {
                return false;
            }
            int limit = Math.Min(aux.JamCount, aux.JamIds.Length);
            for (int i = 0; i < limit; i++)
            {
                if (aux.JamIds[i] == uid)
                {
                    return true;
                }
            }
            return false;
        }

        private static void GetOrStartJamDark(AuxState aux, uint uid, double now, float baseHold, float skill, out double darkSince, out float holdSec)
        {
            int empty = -1;
            int oldest = 0;
            for (int i = 0; i < aux.JamDarkIds.Length; i++)
            {
                if (aux.JamDarkIds[i] == uid)
                {
                    darkSince = aux.JamDarkSince[i];
                    holdSec = aux.JamDarkHold[i];
                    return;
                }
                if (aux.JamDarkIds[i] == 0 && empty < 0)
                {
                    empty = i;
                }
                if (aux.JamDarkSince[i] < aux.JamDarkSince[oldest])
                {
                    oldest = i;
                }
            }
            int slot = empty >= 0 ? empty : oldest;
            darkSince = now;
            holdSec = AuxWeaponPlanner.ComputeJamRadarOffHoldSeconds(baseHold, skill, (float)JamRng.NextDouble());
            aux.JamDarkIds[slot] = uid;
            aux.JamDarkSince[slot] = darkSince;
            aux.JamDarkHold[slot] = holdSec;
        }

        private static void ClearJamDarkEntry(AuxState aux, uint uid)
        {
            for (int i = 0; i < aux.JamDarkIds.Length; i++)
            {
                if (aux.JamDarkIds[i] == uid)
                {
                    aux.JamDarkIds[i] = 0;
                    aux.JamDarkSince[i] = 0.0;
                    aux.JamDarkHold[i] = 0f;
                    return;
                }
            }
        }

        private static void PruneInactiveJamDark(AuxState aux)
        {
            for (int i = 0; i < aux.JamDarkIds.Length; i++)
            {
                uint id = aux.JamDarkIds[i];
                if (id != 0 && !IsCurrentlyJammed(aux, id))
                {
                    aux.JamDarkIds[i] = 0;
                    aux.JamDarkSince[i] = 0.0;
                    aux.JamDarkHold[i] = 0f;
                }
            }
        }

        private static bool IsJamAcquireReady(AuxState aux, uint uid, double now, float baseDelay, float skill, uint seenGen)
        {
            int empty = -1;
            int oldest = 0;
            for (int i = 0; i < aux.JamSeenIds.Length; i++)
            {
                if (aux.JamSeenIds[i] == uid)
                {
                    aux.JamSeenMark[i] = seenGen;
                    return now >= aux.JamSeenReadyAt[i];
                }
                if (aux.JamSeenIds[i] == 0 && empty < 0)
                {
                    empty = i;
                }
                if (aux.JamSeenReadyAt[i] < aux.JamSeenReadyAt[oldest])
                {
                    oldest = i;
                }
            }
            int slot = empty >= 0 ? empty : oldest;
            float delay = AuxWeaponPlanner.ComputeJamAcquireDelaySeconds(baseDelay, skill, (float)JamRng.NextDouble());
            aux.JamSeenIds[slot] = uid;
            aux.JamSeenReadyAt[slot] = now + delay;
            aux.JamSeenMark[slot] = seenGen;
            return delay <= 0f;
        }

        private static void ClearJamSeenEntry(AuxState aux, uint uid)
        {
            for (int i = 0; i < aux.JamSeenIds.Length; i++)
            {
                if (aux.JamSeenIds[i] == uid)
                {
                    aux.JamSeenIds[i] = 0;
                    aux.JamSeenReadyAt[i] = 0.0;
                    aux.JamSeenMark[i] = 0;
                    return;
                }
            }
        }

        private static void PruneStaleJamSeen(AuxState aux, uint seenGen)
        {
            for (int i = 0; i < aux.JamSeenIds.Length; i++)
            {
                if (aux.JamSeenIds[i] != 0 && aux.JamSeenMark[i] != seenGen)
                {
                    aux.JamSeenIds[i] = 0;
                    aux.JamSeenReadyAt[i] = 0.0;
                    aux.JamSeenMark[i] = 0;
                }
            }
        }

        private static bool HasRadarSamStation(Unit u)
        {
            AdStation[] specs = AirDefenceTypes.Of(u);
            for (int i = 0; i < specs.Length; i++)
            {
                if (specs[i].Class == ThreatClass.SamRadar)
                {
                    return true;
                }
            }
            return false;
        }

        private static Unit FindUnit(List<JamCandidate> buf, List<Unit> units, uint id, out float range)
        {
            for (int i = 0; i < buf.Count; i++)
            {
                if (buf[i].Id == id)
                {
                    range = buf[i].Range;
                    return units[i];
                }
            }
            range = 0f;
            return null;
        }

        private static bool HasLos(Vector3 from, Unit target)
        {
            Transform t = target.radar != null ? target.radar.GetScanPoint() : target.transform;
            if (t == null)
            {
                return false;
            }
            return !Physics.Linecast(from, t.position, out _, PhysicsLayers.StaticsMask);
        }

        internal static void TraceAux(BrainContext c, string channel, uint tgtId, int count, float range, float charge, string kind = null,
            float off = float.NaN, float fired = float.NaN)
            => TraceAux(c.Bot, channel, tgtId, count, range, charge, kind, off, fired);

        private static void TraceAux(BotState bot, string channel, uint tgtId, int count, float range, float charge, string kind = null,
            float off = float.NaN, float fired = float.NaN)
        {
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainAux);
            e.A = channel;
            e.B = BrainModes.Name(bot.Brain.Mode);
            e.C = kind;
            e.I0 = tgtId;
            e.I1 = count;
            e.F0 = range;
            e.F1 = float.IsNaN(charge) ? -1f : charge;
            e.F2 = off;
            e.F3 = fired;
            TraceLog.Emit(ref e, bot);
        }
    }
}

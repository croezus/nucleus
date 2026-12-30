using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using HarmonyLib;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>A type's fly-by-wire limits (IL <c>ControlsFilter.FlyByWire</c>, serialized per prefab).</summary>
    internal struct FbwLimits
    {
        public bool Read;
        public bool Known;
        public float GLimit;
        public float AlphaLimit;
        public float MaxPitchRate;
        public float Corner;
        public float YawTightness;
        public float Weathervane;
    }

    /// <summary>
    /// Flight assist for brain bots (0.14.0). With assist off the game's fly-by-wire turns the stick into a raw pitch-rate demand below
    /// ~1.1× corner speed (no G limit, no 25° alpha limiter; IL <c>ControlsFilter.FlyByWire.Filter</c>), as a player with the limiter off.
    /// The bot carries the player's G-LOC model, so it can never out-pull a player. Only bots: the executor runs for bots alone.
    /// </summary>
    internal static class FlightAssistControl
    {
        private const string Off = "off";
        private const string On = "on";
        private const string WhyFight = "fight";
        private const string WhyDone = "done";
        private const string WhyFlip = "flip";
        private const string WhyMax = "max";
        private const string WhyEnergy = "energy";
        private const string WhyGround = "ground";
        private const string WhyGloc = "gloc";
        private const string WhyLeave = "leave";
        private const string WhyDeparted = "departed";

        /// <summary>Per FixedUpdate, after the manoeuvre is flown.</summary>
        public static void Apply(BrainContext c, in Maneuver m)
        {
            PilotBrain b = c.B;
            bool mechanical = c.Bot != null && c.Bot.IsMechanical;
            if (b.AssistOff)
            {
                Measure(c);
            }
            MeasureFight(c);
            if (b.AssistUnsupported || !BrainConfig.FlightAssist.Value)
            {
                if (b.AssistOff)
                {
                    Set(c, false, WhyLeave);
                }
                return;
            }
            if (m.PostStall)
            {
                if (!b.AssistOff)
                {
                    Set(c, true, WhyFlip);
                }
                return; // V59: the manoeuvre is past the stall on purpose and ends by itself
            }
            if (b.Departed)
            {
                if (b.AssistOff)
                {
                    Set(c, false, WhyDeparted);
                }
                return; // V14: a snap in the middle of the recovery took a Revoker from 45° to 65° (2026-12-26 173525)
            }
            if (Snapshot(c, in m))
            {
                b.AssistRequestAt = c.Now;
            }
            bool evasiveOn = BrainConfig.AssistEvasiveManeuver == null || BrainConfig.AssistEvasiveManeuver.Value;
            // Mechanical high-G UCAVs (e.g. Q-4D Hammerhead: 12 G, 1.10 rad/s, no G-LOC) must keep FBW on during GroundAvoid
            // so terrain pull-ups retain pitch-rate damping and alpha limiting.
            bool allowGroundAssistOff = b.GroundAvoidOn && !mechanical;
            bool evasiveOrEmergency = evasiveOn && (allowGroundAssistOff
                || b.Mode == BrainMode.MissileDefeat || b.Mode == BrainMode.GunsDefence
                || b.Mode == BrainMode.Separate || b.Mode == BrainMode.Threat);
            var input = new AssistInput
            {
                Requested = !(b.GroundAvoidOn && mechanical) && AllowsAssistOff(b.Mode, b, evasiveOn) && c.Now - b.AssistRequestAt <= BrainConfig.AssistRequestHold.Value,
                QRatio = AssistPolicy.QRatio(c.Speed, c.Aircraft.airDensity, c.IasCorner),
                SpeedRatio = c.Speed / Mathf.Max(1f, c.Corner),
                RadarAlt = c.RadarAlt,
                // 0.16.2 / 0.35: no 300 m assist-on floor during GroundAvoid pull-outs or LastDitch missile breaks.
                MinAltitude = (allowGroundAssistOff || (evasiveOn && b.Mode == BrainMode.MissileDefeat && m.Effort >= 1.9f))
                    ? 0f
                    // V36: in a dogfight the room for a pull down decides, as for the pull itself (V30); most fights run below 300 m.
                    : IsFight(b.Mode) && c.RoomToPullDown ? Mathf.Min(BrainConfig.AssistMinAltitude.Value, Mathf.Max(FightAssistFloor, c.MinAlt))
                    : Mathf.Max(BrainConfig.AssistMinAltitude.Value, c.MinAlt),
                // 0.35: Pilot.Category.Mechanical (UCAVs like Q-4D Hammerhead) have no human G-LOC; structural G/alpha limits still apply.
                BloodPressure = mechanical ? 1f : b.Gloc.BloodPressure,
                CurrentlyOff = b.AssistOff,
                AllowPostStall = !IsFight(b.Mode) && (m.WantKillPull || m.WantHighAoa && EngineBook.Get(c.Aircraft).HasPitchTvc),
                Now = c.Now,
                LastSwitchAt = b.AssistSwitchAt,
            };
            AssistTuning t = BrainConfig.AssistTuning;
            if (IsFight(b.Mode) && !b.GroundAvoidOn)
            {
                t = AssistPolicy.InDogfight(t); // V23
            }
            else if (evasiveOrEmergency && BrainConfig.AssistEvasiveEnterSpeed != null)
            {
                t.EnterSpeed = Mathf.Min(t.EnterSpeed, BrainConfig.AssistEvasiveEnterSpeed.Value);
            }
            bool off = AssistPolicy.Decide(in input, in t);
            if (off != b.AssistOff)
            {
                Set(c, off, off ? WhyFight : Why(in input, in t));
            }
        }

        /// <summary>V36: lowest height for flight assist off in a dogfight, m: below it <see cref="RecoverDeparture"/> has no room either.</summary>
        private const float FightAssistFloor = 150f;

        /// <summary>Assist back on (brain hands the bot to vanilla, the bot leaves the combat state).</summary>
        public static void Restore(BrainContext c)
        {
            if (c.B.AssistOff)
            {
                Set(c, false, WhyLeave);
            }
        }

        /// <summary>Ensures <c>b.Fbw</c> is populated once per bot.</summary>
        public static void EnsureFbw(Aircraft a, PilotBrain b)
        {
            if (!b.Fbw.Read)
            {
                b.Fbw = ReadFbw(a);
            }
        }

        /// <summary>The bot's own stick limit with assist off (<see cref="AssistLimiter"/>); called from the FilterInputs prefix.</summary>
        public static void LimitStick(Aircraft a, PilotBrain b)
        {
            EnsureFbw(a, b);
            if (!b.Fbw.Known || b.Flip.Flying(Time.timeSinceLevelLoad))
            {
                return;
            }
            ControlInputs inputs = a.GetInputs();
            Vector3 local = Quaternion.Inverse(a.transform.rotation) * a.rb.linearVelocity;
            float alpha = Mathf.Atan2(local.y, local.z) * Mathf.Rad2Deg;
            float beta = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            float rho = Mathf.Clamp(a.airDensity, 0.25f, 1.225f);
            float tasCorner = b.Fbw.Corner * Mathf.Sqrt(1.225f / rho);
            float alphaMax = BrainConfig.HighAoa != null && BrainConfig.HighAoa.Value
                ? AssistLimiter.AlphaCeiling(b.Fbw.AlphaLimit, BrainConfig.AssistAlphaMargin.Value,
                    EngineBook.Get(a).HasPitchTvc, b.Last.WantHighAoa, a.speed, tasCorner, b.Last.WantKillPull)
                : b.Fbw.AlphaLimit + BrainConfig.AssistAlphaMargin.Value;
            b.AssistAlphaMax = alphaMax;
            float raw = inputs.pitch;
            inputs.pitch = AssistLimiter.Stick(raw, alpha, a.speed, tasCorner, b.Fbw.GLimit, b.Fbw.MaxPitchRate, alphaMax);
            if (BrainConfig.HighAoa != null && BrainConfig.HighAoa.Value)
            {
                inputs.yaw = AssistLimiter.DepartureYaw(inputs.yaw, alpha, beta);
            }
            b.AssistFrames++;
            if (inputs.pitch != raw)
            {
                b.AssistLimited++;
            }
        }

        /// <summary>
        /// V14: a fighting bot out of controlled flight brings the nose back to the flight path at full power, wings left alone: the pursuit's roll
        /// kept a Vortex at 50–79° for 7 s (2026-12-26 173131). Once begun it goes on until the wing flies again, also in a mode that is no fight.
        /// Without it a KR-67 fell tail first and the vanilla ejection check took the pilot out of an undamaged aircraft (2026-12-25 130111).
        /// </summary>
        public static void RecoverDeparture(Aircraft a, BotState bot)
        {
            PilotBrain b = bot.Brain;
            if (!(b.Departed || IsFight(b.Mode)) || a.rb == null || a.gearDeployed || a.speed < 25f || a.radarAlt < 150f || IsControlsLocked(a)
                || b.Flip.Flying(Time.timeSinceLevelLoad))
            {
                b.Departed = false;
                return;
            }
            EnsureFbw(a, b);
            if (!b.Fbw.Known)
            {
                return;
            }
            float alpha = -AngleOfAttack(a); // the game's sign
            bool was = b.Departed;
            b.Departed = AssistLimiter.Departed(was, alpha, a.flightAssist ? 0f : b.AssistAlphaMax + 6f);
            if (!b.Departed)
            {
                return;
            }
            ControlInputs inputs = a.GetInputs();
            Quaternion inv = Quaternion.Inverse(a.transform.rotation);
            Vector3 local = inv * a.rb.linearVelocity;
            inputs.pitch = AssistLimiter.Recovery(alpha, (inv * a.rb.angularVelocity).x, a.speed, b.Fbw.Corner, b.Fbw.GLimit,
                AssistPolicy.QRatio(a.speed, a.airDensity, b.Fbw.Corner));
            inputs.roll = 0f;
            inputs.yaw = AssistLimiter.DepartureYaw(0f, alpha, Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg);
            inputs.throttle = 1f;
            if (EngineBook.Get(a).HasNozzles)
            {
                inputs.customAxis1 = 1f; // V24: nozzles back
                b.Tvc.Reset();
            }
            if (!was)
            {
                var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
                e.A = "departure_recovery";
                e.B = BrainModes.Name(b.Mode);
                TraceLog.Emit(ref e, bot);
            }
        }

        /// <summary>TV3: keeps a 12 G airframe out of a pitch oscillation (<see cref="PitchGuard"/>); called from the FilterInputs prefix.</summary>
        public static void GuardPitch(Aircraft a, PilotBrain b)
        {
            if (BrainConfig.PitchGuard == null || !BrainConfig.PitchGuard.Value || a.rb == null || a.gearDeployed)
            {
                return;
            }
            EnsureFbw(a, b);
            if (!b.Fbw.Known || b.Fbw.GLimit < PitchGuard.MinGLimit || a.speed < 25f || IsControlsLocked(a))
            {
                b.GuardAt = float.NegativeInfinity;
                return;
            }
            float now = Time.fixedTime;
            float previous = now - b.GuardAt < 0.1f ? b.GuardStick : float.NaN;
            Quaternion inv = Quaternion.Inverse(a.transform.rotation);
            Vector3 local = inv * a.rb.linearVelocity;
            float aoa = -Mathf.Atan2(local.y, local.z) * Mathf.Rad2Deg;
            ControlInputs inputs = a.GetInputs();
            inputs.pitch = PitchGuard.Stick(inputs.pitch, previous, aoa, (inv * a.rb.angularVelocity).x, a.radarAlt, b.Fbw.GLimit,
                Time.fixedDeltaTime);
            b.GuardStick = inputs.pitch;
            b.GuardAt = now;
        }

        private const float SlipReportSeconds = 120f;
        private const float SlipMinSeconds = 20f;

        /// <summary>
        /// YW1: yaw of a swing-wing aircraft with its rudders folded (<see cref="YawGuard"/>); called from the FilterInputs prefix, after
        /// every other stick source. The sweep comes from <c>SwingWingPatch</c>, which also brings the rudders out.
        /// </summary>
        public static void GuardYaw(Aircraft a, BotState bot)
        {
            PilotBrain b = bot.Brain;
            if (float.IsNegativeInfinity(b.SweepAt))
            {
                return; // the wings do not swing
            }
            float now = Time.timeSinceLevelLoad;
            if (a.rb == null || now - b.SweepAt > 0.5f || b.SweepAxis <= YawGuard.FoldAxis || a.gearDeployed || a.speed < 25f)
            {
                b.Rudders = default;
                ReportSlip(bot);
                return;
            }
            Quaternion inv = Quaternion.Inverse(a.transform.rotation);
            Vector3 local = inv * a.rb.linearVelocity;
            float slip = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            float dt = Time.fixedDeltaTime;
            b.Slip.Step(slip, b.Rudders.Out, dt);
            if (b.Slip.Seconds >= SlipReportSeconds)
            {
                ReportSlip(bot);
            }
            if (b.Departed || b.Flip.Flying(now) || IsControlsLocked(a))
            {
                b.Rudders = default;
                return;
            }
            if (BrainConfig.YawGuardRudders != null && BrainConfig.YawGuardRudders.Value)
            {
                b.Rudders.Step(slip, 0.5f * a.airDensity * a.speed * a.speed, dt);
            }
            else
            {
                b.Rudders = default;
            }
            EnsureFbw(a, b);
            if (BrainConfig.YawGuard == null || !BrainConfig.YawGuard.Value || !b.Fbw.Known)
            {
                return;
            }
            float remap = 1f / Mathf.Max(AssistPolicy.QRatio(a.speed, a.airDensity, b.Fbw.Corner), 1f);
            ControlInputs inputs = a.GetInputs();
            inputs.yaw = YawGuard.Stick(inputs.yaw, (inv * a.rb.angularVelocity).y, remap, b.Fbw.YawTightness, b.Fbw.Weathervane);
        }

        private static void ReportSlip(BotState bot)
        {
            YawSlipMeter m = bot.Brain.Slip;
            bot.Brain.Slip = default;
            if (m.Seconds < SlipMinSeconds)
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.YawSlip);
            e.I0 = m.Swings;
            e.F0 = m.Seconds;
            e.F1 = m.MaxSlip;
            e.F2 = m.BigSeconds;
            e.F3 = m.RudderSeconds;
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>
        /// HP1, HP2: pitch envelope and collective floor of a transport helicopter (<see cref="HeloPitchGuard"/>); called from the FilterInputs
        /// prefix. Not for gunships, boresight aiming or the tiltwing.
        /// </summary>
        public static void GuardHeloPitch(Aircraft a, BotState bot)
        {
            if (BrainConfig.HeloPitchGuard == null || !BrainConfig.HeloPitchGuard.Value || !(a.autopilot is AutopilotHelo)
                || a.rb == null || a.speed < HeloPitchGuard.MinSpeed || a.pilots == null || a.pilots.Length == 0 || a.pilots[0] == null)
            {
                return;
            }
            PilotBaseState state = a.pilots[0].currentState;
            if (!(state is AIHeloTransportState || state is AIHeloLandingState) || a.IsAutoHoverEnabled() || IsControlsLocked(a))
            {
                return;
            }
            Quaternion inv = Quaternion.Inverse(a.transform.rotation);
            Vector3 velocity = a.rb.linearVelocity;
            Vector3 local = inv * velocity;
            float aoa = -Mathf.Atan2(local.y, local.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Asin(Mathf.Clamp(a.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            ControlInputs inputs = a.GetInputs();
            inputs.pitch = HeloPitchGuard.Stick(inputs.pitch, pitch, aoa, (inv * a.rb.angularVelocity).x, a.radarAlt, velocity.y, out bool nose);
            inputs.throttle = HeloPitchGuard.Collective(inputs.throttle, a.radarAlt, velocity.y, out bool sink);
            if ((nose || sink) && Time.timeSinceLevelLoad - bot.Brain.HeloGuardLoggedAt >= 10f)
            {
                bot.Brain.HeloGuardLoggedAt = Time.timeSinceLevelLoad;
                var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
                e.A = "helo_pitch_guard";
                e.B = nose ? "attitude" : "sink";
                TraceLog.Emit(ref e, bot);
            }
        }

        /// <summary>Angle of attack, deg (positive = nose above the flight path); 0 with no rigidbody or at rest.</summary>
        public static float AngleOfAttack(Aircraft a)
        {
            if (a == null || a.rb == null || a.speed < 5f)
            {
                return 0f;
            }
            Vector3 local = Quaternion.Inverse(a.transform.rotation) * a.rb.linearVelocity;
            return -Mathf.Atan2(local.y, local.z) * Mathf.Rad2Deg;
        }

        private static AccessTools.FieldRef<ControlsFilter.FlyByWire, float> _gLimit;
        private static AccessTools.FieldRef<ControlsFilter.FlyByWire, float> _alpha;
        private static AccessTools.FieldRef<ControlsFilter.FlyByWire, float> _maxRate;
        private static AccessTools.FieldRef<ControlsFilter.FlyByWire, float> _corner;
        private static AccessTools.FieldRef<ControlsFilter.FlyByWire, float> _lockFactor;
        private static AccessTools.FieldRef<ControlsFilter.FlyByWire, float> _yawTightness;
        private static AccessTools.FieldRef<ControlsFilter.FlyByWire, float> _weathervane;
        private static bool _refsTried;
        private static readonly System.Collections.Generic.HashSet<string> Logged = new System.Collections.Generic.HashSet<string>();

        public static void ResetScene() => Logged.Clear();

        /// <summary>
        /// 0.35: true while the aircraft's FlyByWire controls are locked (<c>SetControlsLocked(true)</c> → <c>lockFactor == 0</c>),
        /// e.g. during the 4-second stabilization window after <c>MountedUnit.RailLaunch</c> air-launches a drone from a C-75 Mercator.
        /// </summary>
        public static bool IsControlsLocked(Aircraft a)
        {
            if (a == null)
            {
                return false;
            }
            EnsureFbwRefs();
            if (_lockFactor == null)
            {
                return false;
            }
            ControlsFilter f = a.GetControlsFilter();
            ControlsFilter.FlyByWire w = f != null ? f.GetFlyByWire() : null;
            return w != null && _lockFactor(w) <= 0.01f;
        }

        private static void EnsureFbwRefs()
        {
            if (_refsTried)
            {
                return;
            }
            _refsTried = true;
            try
            {
                _gLimit = AccessTools.FieldRefAccess<ControlsFilter.FlyByWire, float>("gLimitPositive");
                _alpha = AccessTools.FieldRefAccess<ControlsFilter.FlyByWire, float>("alphaLimiter");
                _maxRate = AccessTools.FieldRefAccess<ControlsFilter.FlyByWire, float>("maxPitchAngularVel");
                _corner = AccessTools.FieldRefAccess<ControlsFilter.FlyByWire, float>("cornerSpeed");
            }
            catch (System.Exception e)
            {
                ModLog.Warn(Subsystem.Brain, "FlightAssist: fly-by-wire fields not found, no assist-off limiter: " + e.Message);
                _gLimit = null;
            }
            try
            {
                _lockFactor = AccessTools.FieldRefAccess<ControlsFilter.FlyByWire, float>("lockFactor");
            }
            catch (System.Exception)
            {
                _lockFactor = null;
            }
            try
            {
                _yawTightness = AccessTools.FieldRefAccess<ControlsFilter.FlyByWire, float>("yawTightness");
                _weathervane = AccessTools.FieldRefAccess<ControlsFilter.FlyByWire, float>("yawWeathervaning");
            }
            catch (System.Exception)
            {
                _yawTightness = null; // the guard then only drops the autopilot's command
            }
        }

        private static FbwLimits ReadFbw(Aircraft a)
        {
            var r = new FbwLimits { Read = true };
            EnsureFbwRefs();
            ControlsFilter f = a.GetControlsFilter();
            ControlsFilter.FlyByWire w = f != null ? f.GetFlyByWire() : null;
            if (_gLimit == null || w == null || !w.Enabled)
            {
                return r;
            }
            r.GLimit = _gLimit(w);
            r.AlphaLimit = _alpha(w);
            r.MaxPitchRate = _maxRate(w);
            r.Corner = _corner(w);
            if (_yawTightness != null && _weathervane != null)
            {
                r.YawTightness = _yawTightness(w);
                r.Weathervane = _weathervane(w);
            }
            r.Known = r.MaxPitchRate > 0f && r.GLimit > 0f;
            string type = a.definition != null ? a.definition.unitName : a.name;
            if (Logged.Add(type))
            {
                var ic = System.Globalization.CultureInfo.InvariantCulture;
                ModLog.Info(Subsystem.Brain, "FlyByWire " + type + ": g limit " + r.GLimit.ToString("0.0", ic) + ", alpha limiter " + r.AlphaLimit.ToString("0.0", ic)
                    + " deg, max pitch rate " + r.MaxPitchRate.ToString("0.00", ic) + " rad/s, corner " + r.Corner.ToString("0", ic) + " m/s");
            }
            return r;
        }

        /// <summary>Turn and alpha over the assist-off period, for the trace when assist comes back on.</summary>
        private static void Measure(BrainContext c)
        {
            PilotBrain b = c.B;
            Vector3 v = c.Aircraft.rb.linearVelocity;
            if (b.AssistPrevVel.sqrMagnitude > 1f && v.sqrMagnitude > 1f)
            {
                b.AssistTurnDeg += Vector3.Angle(b.AssistPrevVel, v);
            }
            b.AssistPrevVel = v;
            Vector3 local = Quaternion.Inverse(c.Aircraft.transform.rotation) * v;
            float alpha = Mathf.Abs(Mathf.Atan2(local.y, local.z) * Mathf.Rad2Deg);
            if (alpha > b.AssistMaxAlpha)
            {
                b.AssistMaxAlpha = alpha;
            }
        }

        /// <summary>Turn rate and speed change in fights with assist on and off (power trace), to tell whether assist off pays.</summary>
        private static void MeasureFight(BrainContext c)
        {
            PowerLog p = c.B.Power;
            Vector3 v = c.Aircraft.rb.linearVelocity;
            if (!IsFight(c.B.Mode))
            {
                p.FightPrevVel = Vector3.zero;
                return;
            }
            if (p.FightPrevVel.sqrMagnitude > 1f && v.sqrMagnitude > 1f)
            {
                int k = c.B.AssistOff ? 1 : 0;
                p.FightTime[k] += Time.fixedDeltaTime;
                p.FightTurn[k] += Vector3.Angle(p.FightPrevVel, v);
                p.FightDv[k] += v.magnitude - p.FightPrevVel.magnitude;
            }
            p.FightPrevVel = v;
        }

        /// <summary>
        /// The manoeuvre asks for a nose snap: a hard pull in a fight mode, and in WVR / guns the target close and a little off the nose
        /// (the fly-by-wire's pitch rate is the limit there; a sustained pull gains nothing, measured 0.14.0).
        /// </summary>
        private static bool Snapshot(BrainContext c, in Maneuver m)
        {
            PilotBrain b = c.B;
            bool evasiveOn = BrainConfig.AssistEvasiveManeuver == null || BrainConfig.AssistEvasiveManeuver.Value;
            if (evasiveOn && b.GroundAvoidOn)
            {
                return true; // 0.35: allow max pitch authority for emergency terrain pull-out
            }
            if (!AllowsAssistOff(b.Mode, b, evasiveOn) || m.Unload)
            {
                return false;
            }
            if (m.Steer == SteerMode.Stick || m.Follow)
            {
                return false; // fine gun tracking keeps flight assist on for smooth aim
            }
            if (BrainConfig.HighAoa != null && BrainConfig.HighAoa.Value && m.WantHighAoa)
            {
                if (b.Mode == BrainMode.MissileDefeat
                    || (evasiveOn && (b.Mode == BrainMode.Separate || b.Mode == BrainMode.Threat)))
                {
                    return true;
                }
            }
            if (IsFight(b.Mode) && !m.WantKillPull && !(b.Mode == BrainMode.Guns && m.WantHighAoa))
            {
                return false; // V23: a break or a turn with assist off gains no rate and loses 8–10 m/s every second; only for the shot
            }
            if (m.Effort < BrainConfig.AssistMinEffort.Value)
            {
                return false;
            }
            if (b.Mode == BrainMode.MissileDefeat)
            {
                return true;
            }
            if (evasiveOn && (b.Mode == BrainMode.Separate || b.Mode == BrainMode.Threat))
            {
                return m.Effort >= 1.4f; // defensive break / urgent spike beam
            }
            return b.Geo.Valid && AssistPolicy.NoseSnap(b.Geo.Range, b.Geo.Ata, BrainConfig.AssistSnapRange.Value,
                BrainConfig.AssistSnapMinAta.Value, BrainConfig.AssistSnapAta.Value);
        }

        private static bool AllowsAssistOff(BrainMode mode, PilotBrain b, bool evasiveOn)
        {
            if (IsFight(mode))
            {
                return true;
            }
            if (!evasiveOn)
            {
                return false;
            }
            return b.GroundAvoidOn || mode == BrainMode.Separate || mode == BrainMode.Threat;
        }

        public static bool IsFight(BrainMode mode)
        {
            return mode == BrainMode.Wvr || mode == BrainMode.Merge || mode == BrainMode.Guns || mode == BrainMode.GunsDefence
                || mode == BrainMode.MissileDefeat;
        }

        private static string Why(in AssistInput i, in AssistTuning t)
        {
            if (i.BloodPressure <= t.GlocFloor)
            {
                return WhyGloc;
            }
            if (i.RadarAlt <= i.MinAltitude)
            {
                return WhyGround;
            }
            if (i.SpeedRatio <= t.EnergyFloor)
            {
                return WhyEnergy;
            }
            if (i.Now - i.LastSwitchAt >= t.MaxOff)
            {
                return WhyMax;
            }
            return WhyDone;
        }

        private static void Set(BrainContext c, bool off, string why)
        {
            PilotBrain b = c.B;
            Aircraft a = c.Aircraft;
            float held = c.Now - b.AssistSwitchAt;
            a.SetFlightAssist(!off);
            if (off && a.flightAssist)
            {
                b.AssistUnsupported = true; // no named flight assist on this type: the game keeps the limits
                b.AssistOff = false;
                return;
            }
            bool timed = !off && held > 0.1f && !float.IsInfinity(held);
            float turnRate = timed ? b.AssistTurnDeg / held : 0f;
            float dSpeed = timed ? c.Speed - b.AssistOffSpeed : 0f;
            float maxAlpha = timed ? b.AssistMaxAlpha : 0f;
            float limited = timed && b.AssistFrames > 0 ? (float)b.AssistLimited / b.AssistFrames : (timed ? -1f : 0f);
            b.AssistFrames = 0;
            b.AssistLimited = 0;
            b.AssistOff = off;
            b.AssistSwitchAt = c.Now;
            b.AssistOffSpeed = c.Speed;
            b.AssistTurnDeg = 0f;
            b.AssistMaxAlpha = 0f;
            b.AssistPrevVel = Vector3.zero;
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.FlightAssist);
            e.A = off ? Off : On;
            e.B = why;
            e.F0 = c.Speed;
            e.F1 = AssistPolicy.QRatio(c.Speed, a.airDensity, c.IasCorner);
            e.F2 = c.Pilot.gForce;
            e.F3 = b.Gloc.BloodPressure;
            e.F4 = float.IsInfinity(held) ? 0f : held;
            e.F5 = turnRate;
            e.F6 = dSpeed;
            e.F7 = maxAlpha;
            e.F8 = limited;
            TraceLog.Emit(ref e, c.Bot);
        }
    }

    /// <summary>MIL power unless the situation pays for the afterburner (0.14.0, <see cref="PowerPolicy"/>).</summary>
    internal static class PowerControl
    {
        /// <summary>
        /// A bot the brain does not fly (vanilla transit, brain off or delegated): vanilla <c>FlyToTarget</c> sets throttle 1, full
        /// afterburner all the way to the target. Not on takeoff or late in a landing. Called from the FilterInputs prefix, before the engines read the throttle.
        /// </summary>
        public static void CapVanilla(BotState bot, Aircraft a)
        {
            PilotBrain b = bot.Brain;
            if (!bot.IsPlane || !BrainConfig.Power.Value || !BrainConfig.PowerVanilla.Value || (b.Active && b.Mode != BrainMode.Delegate))
            {
                return;
            }
            EngineData d = EngineBook.Get(a);
            if (!d.Known || !d.HasAfterburner)
            {
                return;
            }
            ControlInputs inputs = a.GetInputs();
            if (inputs.throttle > d.MilThrottle && Airfield.RunwayControl.NeedsFullPower(bot.Pilot))
            {
                return;
            }
            float now = Time.timeSinceLevelLoad;
            PowerLog p = b.Power;
            if (now >= p.NextVanillaCheckAt)
            {
                p.NextVanillaCheckAt = now + 1f;
                bool isAwacs = AI.Tactics.PilotProfile.Loadout(bot).IsAwacs
                    || (bot.Assignment != null && bot.Assignment.Role == Pure.Director.MissionType.Awacs);
                bool conserveFuel = b.ShouldRtb || b.Fuel.State >= 1 || isAwacs;
                p.Climbing = VanillaClimb(bot, a, p.Climbing);
                var input = new PowerInput
                {
                    Mode = BrainMode.Delegate,
                    EfficientAfterburner = d.EfficientAfterburner,
                    LowFuel = conserveFuel,
                    Climb = p.Climbing,
                    StratoReturn = StratoReturn(bot, a, d),
                };
                p.VanillaAb = PowerPolicy.AfterburnerAllowed(in input) || VanillaFight(a, conserveFuel);
            }
            if (!p.VanillaAb && inputs.throttle > d.MilThrottle)
            {
                inputs.throttle = d.MilThrottle;
            }
            float dt = Time.fixedDeltaTime;
            bool ab = inputs.throttle > d.MilThrottle + 0.001f;
            if (ab)
            {
                AccountWhy(p, dt);
            }
            if (p.VanillaAb)
            {
                if (ab)
                {
                    p.FightAb += dt;
                }
                else
                {
                    p.FightDry += dt;
                }
            }
            else if (ab)
            {
                p.TransitAb += dt;
            }
            else
            {
                p.TransitDry += dt;
            }
            if (now >= p.NextTraceAt)
            {
                if (p.NextTraceAt > 0f)
                {
                    var e = TraceEvent.Of(Subsystem.Brain, TraceKind.Power);
                    e.A = "vanilla";
                    e.F0 = p.TransitDry;
                    e.F1 = p.TransitAb;
                    e.F2 = p.FightDry;
                    e.F3 = p.FightAb;
                    e.F4 = a.GetFuelLevel();
                    e.F5 = bot.Tactics.Skill;
                    e.F10 = p.ClimbAb;
                    e.F11 = p.StratoReturnAb;
                    TraceLog.Emit(ref e, bot);
                }
                p.NextTraceAt = now + 60f;
            }
        }

        private static void AccountWhy(PowerLog p, float dt)
        {
            if (p.ReturnAb)
            {
                p.StratoReturnAb += dt;
            }
            else if (p.Climbing)
            {
                p.ClimbAb += dt;
            }
        }

        /// <summary>Whether a plane the brain flies climbs with full power now: a big climb, the fuel for it and a burner to use.</summary>
        public static bool WantsClimbPower(BrainContext c, float heightToGain)
        {
            return EngineBook.Get(c.Aircraft).HasAfterburner && c.B.Fuel.State < 1 && !c.B.ShouldRtb
                && IsClimb(heightToGain, c.B.Power.Climbing);
        }

        private static bool IsClimb(float heightToGain, bool was)
        {
            return BrainConfig.PowerClimb.Value && PowerPolicy.Climbing(heightToGain, was, BrainConfig.PowerClimbMin.Value);
        }

        /// <summary>Vanilla flies and really climbs towards its target height (which stays high in an attack dive).</summary>
        private static bool VanillaClimb(BotState bot, Aircraft a, bool was)
        {
            return BrainAccess.CanNavigate && bot.Pilot != null && bot.Pilot.currentState is AIPilotCombatModes state
                && a.rb != null && a.rb.linearVelocity.y > 5f
                && IsClimb(BrainAccess.GetTargetHeight(state) - a.radarAlt, was);
        }

        /// <summary>Tracker #61: a stratobomber on its way home with fuel for the afterburner; checked at 1 Hz.</summary>
        private static bool StratoReturn(BotState bot, Aircraft a, EngineData d)
        {
            PilotBrain b = bot.Brain;
            PowerLog p = b.Power;
            if (!b.Stratobomb.GoingHome || !BrainConfig.StratobombFullAb.Value)
            {
                p.ReturnAb = false;
                return false;
            }
            float now = Time.timeSinceLevelLoad;
            if (now >= p.NextReturnCheckAt)
            {
                p.NextReturnCheckAt = now + 1f;
                GlobalPosition self = a.GlobalPosition();
                p.ReturnAb = StratobombMode.TryNearestAirbase(a.NetworkHQ, self, out GlobalPosition home)
                    && PowerPolicy.ReturnAfterburner(a.GetFuelLevel(), StratobombMode.HorizontalDist(self, home), a.speed, d.MaxBurn,
                        d.FuelCapacity, BrainConfig.FuelBingoReserve.Value, p.ReturnAb);
            }
            return p.ReturnAb;
        }

        /// <summary>
        /// Vanilla's landing state writes its own throttle (cruise at most) after the autopilot, so the way home of a stratobomber needs
        /// this after it: full power while it is still joining the pattern. Called from the postfix of its <c>FixedUpdateState</c>.
        /// </summary>
        public static void PushHome(BotState bot, Aircraft a, AIPilotLandingState state)
        {
            if (!bot.IsPlane || !BrainConfig.Power.Value || !bot.Brain.Stratobomb.GoingHome || !Airfield.RunwayControl.IsJoiningPattern(state))
            {
                return;
            }
            EngineData d = EngineBook.Get(a);
            if (d.Known && d.HasAfterburner && StratoReturn(bot, a, d))
            {
                a.GetInputs().throttle = 1f;
            }
        }

        /// <summary>A missile warning is up, or (when not conserving fuel) an enemy aircraft the faction tracks is within the fight range.</summary>
        private static bool VanillaFight(Aircraft a, bool conserveFuel)
        {
            MissileWarning w = a.GetMissileWarningSystem();
            if (w != null && w.knownMissiles != null && w.knownMissiles.Count > 0)
            {
                return true;
            }
            if (conserveFuel)
            {
                return false;
            }
            FactionHQ hq = a.NetworkHQ;
            if (hq == null)
            {
                return false;
            }
            float r = BrainConfig.PowerVanillaFightRange.Value * 1000f;
            float r2 = r * r;
            GlobalPosition me = a.GlobalPosition();
            System.Collections.Generic.List<FactionPicture.Entry<Aircraft>> known = FactionPicture.Of(hq).Aircraft;
            for (int i = 0; i < known.Count; i++)
            {
                Aircraft enemy = known[i].Unit;
                if (enemy == null || enemy.disabled || enemy.NetworkHQ == null || enemy.NetworkHQ == hq)
                {
                    continue;
                }
                if ((known[i].Info.GetPosition() - me).sqrMagnitude <= r2)
                {
                    return true;
                }
            }
            return false;
        }

        public static float Cap(BrainContext c, in Maneuver m, float throttle)
        {
            c.B.Power.Climbing = IsClimb(m.ClimbMeters, c.B.Power.Climbing);
            float t = CapInner(c, throttle);
            Account(c, t);
            return t;
        }

        /// <summary>Seconds in afterburner / below it, in transit (task, search) and in fights; a power trace every 60 s per bot.</summary>
        private static void Account(BrainContext c, float throttle)
        {
            PilotBrain b = c.B;
            EngineData d = EngineBook.Get(c.Aircraft);
            if (!d.Known || !d.HasAfterburner)
            {
                return;
            }
            float dt = Time.fixedDeltaTime;
            bool ab = throttle > d.MilThrottle + 0.001f;
            if (ab)
            {
                AccountWhy(b.Power, dt);
            }
            if (b.Mode == BrainMode.Navigate)
            {
                if (ab)
                {
                    b.Power.TransitAb += dt;
                }
                else
                {
                    b.Power.TransitDry += dt;
                }
            }
            else if (ab)
            {
                b.Power.FightAb += dt;
            }
            else
            {
                b.Power.FightDry += dt;
            }
            if (c.Now >= b.Power.NextTraceAt)
            {
                if (b.Power.NextTraceAt > 0f)
                {
                    var e = TraceEvent.Of(Subsystem.Brain, TraceKind.Power);
                    e.A = d.EfficientAfterburner ? "ab_transit" : "mil";
                    e.F0 = b.Power.TransitDry;
                    e.F1 = b.Power.TransitAb;
                    e.F2 = b.Power.FightDry;
                    e.F3 = b.Power.FightAb;
                    e.F4 = c.Aircraft.GetFuelLevel();
                    e.F5 = c.Skill;
                    PowerLog p = b.Power;
                    e.F6 = p.FightTime[0] > 1f ? p.FightTurn[0] / p.FightTime[0] : 0f;
                    e.F7 = p.FightTime[0] > 1f ? p.FightDv[0] / p.FightTime[0] : 0f;
                    e.F8 = p.FightTime[1] > 1f ? p.FightTurn[1] / p.FightTime[1] : 0f;
                    e.F9 = p.FightTime[1] > 1f ? p.FightDv[1] / p.FightTime[1] : 0f;
                    e.F10 = p.ClimbAb;
                    e.F11 = p.StratoReturnAb;
                    TraceLog.Emit(ref e, c.Bot);
                }
                b.Power.NextTraceAt = c.Now + 60f;
            }
        }

        private static float CapInner(BrainContext c, float throttle)
        {
            PilotBrain b = c.B;
            b.AtMil = false;
            if (!BrainConfig.Power.Value)
            {
                return throttle;
            }
            EngineData d = EngineBook.Get(c.Aircraft);
            if (!d.Known || !d.HasAfterburner || throttle <= d.MilThrottle)
            {
                return throttle;
            }
            bool urgent = b.Mode == BrainMode.Separate
                ? b.Last.Effort > 1.3f
                : ((b.Geo.Valid && b.Geo.Range <= 22000f) || c.Speed < c.Corner * 0.95f);
            var input = new PowerInput
            {
                Mode = b.Mode,
                EfficientAfterburner = d.EfficientAfterburner,
                LowFuel = b.Fuel.State >= 1 || b.ShouldRtb,
                Urgent = urgent,
                Climb = b.Power.Climbing,
                Slow = BrainConfig.PowerClimb.Value && c.Speed < PowerPolicy.SlowFactor * c.Corner,
                StratoReturn = StratoReturn(c.Bot, c.Aircraft, d),
            };
            bool ab = PowerPolicy.AfterburnerAllowed(in input);
            b.AtMil = !ab;
            return PowerPolicy.Apply(throttle, ab, d.MilThrottle);
        }
    }

    /// <summary>
    /// 0.22.6: Good/Ace EW-25 Medusa slow-loiter TVC controller (&lt; 250 kts) on high-altitude AWACS orbit.
    /// Runs from <c>Aircraft.FilterInputs</c> prefix when the bot is not fighting and vanilla is in its <c>NoTarget</c> check (<c>Navigate</c> or <c>Delegate</c>).
    /// </summary>
    internal static class AwacsLoiterControl
    {
        public static bool IsAwacs(BotState bot) => AI.Tactics.PilotProfile.Loadout(bot).IsAwacs
            || (bot.Assignment != null && bot.Assignment.Role == Pure.Director.MissionType.Awacs);

        public static void Apply(BotState bot, Aircraft a)
        {
            if (bot == null || !bot.IsPlane || a == null || a.disabled)
            {
                return;
            }
            if (DirectorConfig.AwacsSlowLoiter == null || !DirectorConfig.AwacsSlowLoiter.Value)
            {
                return;
            }
            if (bot.Assignment != null && bot.Assignment.LaserBmd)
            {
                return; // Piledriver laser BMD interceptors fly at cruise speed rather than slow AWACS loiter
            }
            if (!IsAwacs(bot))
            {
                return;
            }
            EngineData eng = EngineBook.Get(a);
            if (!eng.HasDuctedThrust)
            {
                return;
            }
            PilotBrain b = bot.Brain;
            if (b.Active && BrainModes.IsFighting(b.Mode))
            {
                return; // brain Executor owns throttle & TVC in active modes
            }
            ControlInputs inputs = a.GetInputs();
            if (inputs == null)
            {
                return;
            }

            float minSkill = DirectorConfig.AwacsLoiterMinSkill != null ? DirectorConfig.AwacsLoiterMinSkill.Value : 1.0f;
            float minAlt = DirectorConfig.AwacsMinAltitude != null ? DirectorConfig.AwacsMinAltitude.Value : 5000f;
            bool inCombatNoTarget = bot.Pilot != null && bot.Pilot.currentState is AIPilotCombatModes cm
                && Vanilla.CombatModesAccess.GetAttackMode(cm) == Vanilla.CombatModesAccess.NoTargetMode;
            MissileWarning mw = a.GetMissileWarningSystem();
            bool hasThreat = mw != null && mw.knownMissiles != null && mw.knownMissiles.Count > 0;
            bool onStation = false;
            if (inCombatNoTarget && !hasThreat && !b.ShouldRtb && bot.Tactics.Skill >= minSkill
                && bot.Assignment != null && bot.Assignment.HasAnchor)
            {
                GlobalPosition self = a.GlobalPosition();
                // The hold point the AWACS actually flies to: SafeAnchor may move it up to 20 km from the raw anchor.
                Pure.Risk.XZ hold = Risk.RiskRoutes.EffectiveAnchor(bot, bot.Assignment.Anchor);
                float dist = (float)Pure.Risk.XZ.Distance(new Pure.Risk.XZ(self.x, self.z), hold);
                onStation = dist <= 13000f && self.y >= minAlt - 400f;
            }

            float dt = Time.fixedDeltaTime;
            float density = a.airDensity > 0.05f ? Mathf.Clamp(a.airDensity, 0.25f, 1.5f) : 1.225f;
            float ias = a.speed * Mathf.Sqrt(density / 1.225f);
            if (!onStation)
            {
                // Off-station stall-recovery guard: if an AWACS ever enters a low-IAS stall while airborne,
                // force full forward thrust and full throttle so it cannot fall into the ground.
                bool airborneStall = ias < 82f && a.radarAlt > 100f;
                if (airborneStall)
                {
                    inputs.throttle = 1f;
                    if (!b.Tvc.Initialized)
                    {
                        b.Tvc.CustomAxis1 = 1f; // nozzles start forward, not at the full swivel of an empty state
                        b.Tvc.Initialized = true;
                    }
                    b.Tvc.CustomAxis1 = Mathf.Min(1f, b.Tvc.CustomAxis1 + 1.8f * dt);
                    inputs.customAxis1 = b.Tvc.CustomAxis1;
                }
                else if (b.Tvc.Initialized && b.Tvc.CustomAxis1 < 0.999f)
                {
                    // Smoothly restore nozzles to 0 deg forward when climbing, transiting, or leaving orbit.
                    b.Tvc.CustomAxis1 = Mathf.Min(1f, b.Tvc.CustomAxis1 + 1.2f * dt);
                    inputs.customAxis1 = b.Tvc.CustomAxis1;
                }
                return;
            }

            var loiterIn = new AwacsLoiterInput
            {
                Speed = a.speed,
                TargetSpeed = DirectorConfig.AwacsLoiterSpeedMps != null ? DirectorConfig.AwacsLoiterSpeedMps.Value : 105f,
                VelY = a.rb != null ? a.rb.linearVelocity.y : 0f,
                Altitude = a.GlobalPosition().y,
                MinAltitude = minAlt,
                SwivelLimitDeg = eng.SwivelLimit,
                AirDensity = a.airDensity,
                WantCharge = b.Aux.WantCharge,
                Dt = dt,
            };
            TvcController.AwacsLoiterStep(in loiterIn, ref b.Tvc, out float thr, out float axis1);
            inputs.throttle = thr;
            inputs.customAxis1 = axis1;
        }
    }
}

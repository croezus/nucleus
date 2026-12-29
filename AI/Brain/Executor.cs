using System.Collections.Generic;
using Nucleus.AI.Tactics;
using Nucleus.AI.Vanilla;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// Flies a <see cref="Maneuver"/> (ROADMAP 3b.1 "Executor"): the vanilla autopilot (<c>AutoAim</c>) or the direct-stick adapter, a speed
    /// controller on the throttle, and terrain safety as the last word. Fires the gun and missiles with the vanilla weapon manager.
    /// </summary>
    internal static class Executor
    {
        /// <summary>Returns false when the manoeuvre is not flyable (NaN): the caller falls back to vanilla for this frame.</summary>
        public static bool Fly(BrainContext c, ref Maneuver m)
        {
            Aircraft aircraft = c.Aircraft;
            ControlInputs controls = c.State.Controls;
            if (controls == null)
            {
                return false;
            }
            if (!m.IsFinite())
            {
                Anomalies.Report(c.Bot, "brain_nan", "non-finite manoeuvre in " + BrainModes.Name(c.B.Mode), 0f, 0f);
                return false;
            }
            if (m.Effort > 1f && c.Speed < 0.5f * c.Corner && c.RadarAlt < 3000f && !c.B.LowSpeedPullReported)
            {
                c.B.LowSpeedPullReported = true;
                bool damaged = c.B.Damage.Rtb;
                Anomalies.Report(c.Bot, "brain_slow_pull", "effort " + m.Effort.ToString("0.0") + " at " + c.Speed.ToString("0") + (damaged ? " m/s, damaged" : " m/s"),
                    c.Speed, 0.5f * c.Corner, damaged ? AuditSeverity.Info : AuditSeverity.Medium);
            }
            c.B.Last = m;

            float dt = Time.fixedDeltaTime;
            PilotBrain b = c.B;
            TrackMotion(c, dt);

            EngineData eng = EngineBook.Get(aircraft);
            FlightAssistControl.EnsureFbw(aircraft, b);
            float gLimit = b.Fbw.Known ? b.Fbw.GLimit : 9f;

            float throttle;
            bool groundOverride = false;
            float pitchOut = 0f;
            float rollOut = 0f;
            float yawOut = 0f;

            bool useBfmStick = m.Steer == SteerMode.BfmStick && BrainConfig.BfmStick != null && BrainConfig.BfmStick.Value;
            bool inDive = StratobombMode.IsInDive(b);
            float followHold = !useBfmStick && m.Steer != SteerMode.Stick && !inDive
                ? TerrainFollower.HoldFor(c.Bot, aircraft, m.FollowTerrain, FollowedHold(c, in m)) : 0f;
            // On an AWACS station the loiter controller (called from FilterInputs, inside AutoAim) owns throttle and nozzles.
            bool loiter = b.Mode == BrainMode.Navigate && eng.HasDuctedThrust && AwacsLoiterControl.IsAwacs(c.Bot);
            if (loiter)
            {
                controls.throttle = Mathf.Clamp01(m.Throttle);
            }
            if (useBfmStick || m.Steer == SteerMode.Stick || (c.RadarAlt < 600f && !inDive))
            {
                TerrainProbe.Update(c); // 0.16.2 / M4: direct-stick and low-altitude AutoAim paths need terrain look-ahead
            }
            b.Upright = BrainConfig.DogfightCore && (b.Mode == BrainMode.Wvr || b.Mode == BrainMode.Guns)
                && GroundAvoid.Upright(b.Upright, c.RadarAlt, c.MinAlt, c.Speed, c.Vel.Y, c.GLimit);
            float trackRateUp = 0f;
            float trackYawRate = 0f;
            float trackRateRight = 0f;
            if (m.LeadRate)
            {
                // Also stepped while the fine gun stick flies, so the rate is ready when the error grows again.
                Vec3 omega = b.TrackRate.Step(m.TrackPoint - c.Self, b.Target != null ? b.Target.persistentID.Id : 0u, dt);
                Vector3 bodyRate = aircraft.transform.InverseTransformDirection(BrainContext.U(omega)) * Mathf.Rad2Deg;
                trackRateUp = -bodyRate.x;
                trackRateRight = bodyRate.y;
                trackYawRate = omega.Y;
            }
            else
            {
                b.TrackRate.Reset();
            }
            if (useBfmStick)
            {
                Vector3 toPoint = BrainContext.G(m.TrackPoint) - aircraft.GlobalPosition();
                Vector3 bodyDir = aircraft.transform.InverseTransformDirection(toPoint);
                bool follow = m.Follow && Mathf.Abs(m.FollowUp) < 45f && Mathf.Abs(m.FollowRight) < 45f;
                if (follow)
                {
                    bodyDir = new Vector3(Mathf.Tan(m.FollowRight * Mathf.Deg2Rad), Mathf.Tan(m.FollowUp * Mathf.Deg2Rad), 1f); // the gun, not the nose
                }
                Vector3 bodyUp = aircraft.transform.InverseTransformDirection(Vector3.up);
                Vector3 localAngVel = aircraft.rb != null
                    ? aircraft.transform.InverseTransformDirection(aircraft.rb.angularVelocity)
                    : Vector3.zero;
                var stickIn = new BfmStickInput
                {
                    BodyDir = new Vec3(bodyDir.x, bodyDir.y, bodyDir.z),
                    BodyUp = new Vec3(bodyUp.x, bodyUp.y, bodyUp.z),
                    LocalAngVel = new Vec3(localAngVel.x, localAngVel.y, localAngVel.z),
                    Speed = c.Speed,
                    VtDot = b.VtDot,
                    CornerSpeed = c.Corner,
                    GLimit = gLimit,
                    Skill = c.Skill,
                    Effort = m.Effort,
                    Unload = m.Unload,
                    FlatTurn = BrainConfig.FlatTurn != null && BrainConfig.FlatTurn.Value && c.Skill <= BrainConfig.FlatTurnMaxSkill.Value,
                    LeadRate = m.LeadRate,
                    TrackRateUp = trackRateUp,
                    TrackYawRate = trackYawRate,
                    Follow = follow,
                    TrackRateRight = trackRateRight,
                    ThroughRoll = m.ThroughRoll && (bodyUp.y >= 0f || c.RoomToPullDown),
                    Upright = b.Upright,
                    DownBankDeg = b.Upright && m.LowPass ? LowTerrain.DownBankDeg(c, gLimit) : 0f,
                    Alpha = FlightAssistControl.AngleOfAttack(aircraft),
                    AlphaCap = FlightAssistControl.IsFight(b.Mode) && b.Fbw.Known
                        ? BfmStick.AlphaCapFor(b.Fbw.AlphaLimit, m.Effort, m.WantKillPull, c.Speed / Mathf.Max(1f, c.Corner), c.Skill) : 0f,
                    Dt = dt,
                };
                BfmStick.Step(in stickIn, ref b.StickState, out pitchOut, out rollOut, out yawOut);
                throttle = ComputeThrottle(c, in m, eng, pitchOut, dt);

                var gaIn = BuildGroundAvoidInput(c, bodyUp, localAngVel, gLimit, m.LowPass);
                GroundAvoidCheck gaCheck = default;
                groundOverride = !(inDive && StratobombLogic.DiveOwnsGround(c.RadarAlt, c.Speed, c.Vel.Y, c.GLimit))
                    && GroundAvoid.Apply(in gaIn, ref pitchOut, ref rollOut, ref yawOut, ref throttle, out gaCheck);
                TraceGroundAvoid(c, groundOverride, in gaCheck, in gaIn);

                controls.pitch = Mathf.Clamp(pitchOut, -1f, 1f);
                controls.roll = Mathf.Clamp(rollOut, -1f, 1f);
                controls.yaw = Mathf.Clamp(yawOut, -1f, 1f);
                b.StickOut = controls.pitch;
                b.StickBy = groundOverride ? "ground" : stickIn.Follow ? "follow" : stickIn.Upright ? "upright" : "bfm";
                aircraft.FilterInputs();
            }
            else if (m.Steer == SteerMode.Stick)
            {
                // V30: the fine gun stick has the same ground override as the BFM stick (was 6 s of descent in reserve).
                pitchOut = m.Pitch;
                rollOut = m.Roll;
                yawOut = m.Yaw;
                throttle = ComputeThrottle(c, in m, eng, Mathf.Clamp(pitchOut, -1f, 1f), dt);
                Vector3 bodyUp = aircraft.transform.InverseTransformDirection(Vector3.up);
                Vector3 localAngVel = aircraft.rb != null
                    ? aircraft.transform.InverseTransformDirection(aircraft.rb.angularVelocity)
                    : Vector3.zero;
                if (b.Upright && !m.OwnRoll)
                {
                    // V42: the fine stick keeps its pitch and rudder; the bank comes from the upright turn.
                    Vector3 to = aircraft.transform.InverseTransformDirection(BrainContext.G(m.TrackPoint) - aircraft.GlobalPosition());
                    rollOut = BfmStick.UprightRoll(new BfmStickInput
                    {
                        BodyDir = new Vec3(to.x, to.y, to.z),
                        BodyUp = new Vec3(bodyUp.x, bodyUp.y, bodyUp.z),
                        LocalAngVel = new Vec3(localAngVel.x, localAngVel.y, localAngVel.z),
                        Speed = c.Speed,
                        GLimit = gLimit,
                        LeadRate = m.LeadRate,
                        TrackYawRate = trackYawRate,
                        DownBankDeg = m.LowPass ? LowTerrain.DownBankDeg(c, gLimit) : 0f,
                    });
                }
                var gaIn = BuildGroundAvoidInput(c, bodyUp, localAngVel, gLimit, m.LowPass);
                groundOverride = GroundAvoid.Apply(in gaIn, ref pitchOut, ref rollOut, ref yawOut, ref throttle, out GroundAvoidCheck gaCheck);
                TraceGroundAvoid(c, groundOverride, in gaCheck, in gaIn);
                pitchOut = Mathf.Clamp(pitchOut, -1f, 1f);
                controls.pitch = pitchOut;
                controls.roll = Mathf.Clamp(rollOut, -1f, 1f);
                controls.yaw = Mathf.Clamp(yawOut, -1f, 1f);
                b.StickOut = pitchOut;
                b.StickBy = groundOverride ? "ground" : "fine";
                aircraft.FilterInputs();
            }
            else if (!inDive && c.RadarAlt < 600f && TryAutoAimGroundAvoid(c, gLimit, followHold, controls, out pitchOut, out throttle))
            {
                groundOverride = true;
            }
            else
            {
                Vec3 point = m.TrackPoint;
                if (BrainConfig.NoEnergyClimb.Value)
                {
                    point = Geometry.OutsideEnergyClimb(c.Self, point);
                }
                // 0.20.1 / 0.22.6 / M4: universal terrain-clearance floor for AutoAim modes; keep low-speed aircraft above stall-crash AGL.
                bool followTerrain = m.FollowTerrain;
                float minHold = MinHold(c, in m);
                bool lowSpeed = c.Corner > 10f && c.Speed < c.Corner * 0.55f;
                if (lowSpeed && !inDive && !loiter)
                {
                    followTerrain = true;
                    minHold = Mathf.Max(minHold, c.MinAlt + 120f);
                }
                if (!followTerrain && c.RadarAlt < 1500f && b.Mode != BrainMode.Guns && !inDive)
                {
                    followTerrain = true;
                    minHold = Mathf.Max(minHold, c.MinAlt + 120f);
                }
                float maxHold = b.Mode == BrainMode.Stratobomb ? 25000f : 12000f;
                float hold = Mathf.Clamp(m.AltitudeHold > 0f ? m.AltitudeHold : c.RadarAlt, minHold, maxHold);
                bool slowClimb = false;
                bool slowPolicy = !inDive && !loiter && b.Mode != BrainMode.Stratobomb && b.Mode != BrainMode.MissileDefeat && b.Mode != BrainMode.Guns;
                if (slowPolicy ? StepSlowClimb(c, point, dt) : LeaveSlowClimb(c))
                {
                    slowClimb = true;
                    if (b.SlowClimb.Turn)
                    {
                        point = c.Along(new Vec3(b.SlowClimb.DirX, 0f, b.SlowClimb.DirZ), 3000f, c.Self.Y);
                        m.AimVelocity = true;
                    }
                    if (b.SlowClimb.Speed)
                    {
                        followTerrain = true;
                        hold = Mathf.Min(hold, b.SlowClimb.Hold);
                    }
                }
                float effort = m.Effort > 0f ? m.Effort : 0.7f;
                if (lowSpeed && c.RadarAlt < 250f)
                {
                    effort = Mathf.Min(effort, 0.6f);
                }
                if (!slowClimb && !lowSpeed && !loiter && LowFlight.Wanted(c, in m, followHold, gLimit))
                {
                    LowFlight.Fly(c, point, followHold, gLimit, controls);
                }
                else
                {
                    b.LowTurnOn = false;
                    aircraft.autopilot.AutoAim(BrainContext.G(point), m.AimVelocity, m.IgnoreCollision, false, effort, BankAllowed(c, in m),
                        followTerrain, hold, BrainContext.U(m.TargetVelocity));
                }
                pitchOut = controls.pitch;
                throttle = ComputeThrottle(c, in m, eng, pitchOut, dt);
            }

            LowFlight.Measure(c, followHold, dt);
            b.FlownSeconds += dt;
            b.GroundSeconds += groundOverride ? dt : 0f;
            if (!useBfmStick && !groundOverride && b.GroundAvoidOn)
            {
                TraceGroundAvoid(c, false, default, default);
            }

            if (loiter && !groundOverride)
            {
                throttle = controls.throttle;
            }
            throttle = m.PostStall ? throttle : PowerControl.Cap(c, in m, throttle); // 0.14.0: MIL unless the afterburner pays
            b.ThrottleOut = throttle;
            controls.throttle = throttle;

            bool tvc = !loiter && BrainConfig.Tvc != null && BrainConfig.Tvc.Value;
            if (tvc && eng.HasNozzles && FlightAssistControl.IsFight(b.Mode))
            {
                bool braking = b.Wvr.Core.Trap.On && BrainConfig.DogfightCore;
                float alpha = FlightAssistControl.AngleOfAttack(aircraft);
                var nozzles = new NozzleFightInput
                {
                    SwivelLimitDeg = eng.SwivelLimit,
                    MaxSpeed = eng.HasSwivelDuct ? eng.MaxSwivelSpeed : 0f,
                    MaxReverseSpeed = eng.HasDuctedThrust ? eng.MaxReverseSpeed : 0f,
                    Speed = c.Speed,
                    CornerSpeed = c.Corner,
                    RadarAlt = c.RadarAlt,
                    MinAlt = c.MinAlt,
                    PitchStick = pitchOut,
                    AlphaDeg = alpha,
                    Deep = braking || TvcController.AssistInDogfight(m.WantKillPull || (b.Mode == BrainMode.Guns && m.WantHighAoa), c.Speed, c.Corner, alpha),
                    Reverse = m.WantAirbrake,
                    WantSpeed = m.Unload || groundOverride || (b.Mode == BrainMode.Wvr && (b.Wvr.Core.Regain || b.Wvr.Plan.Intent == DogfightIntent.Extend)),
                    Skill = c.Skill,
                    Dt = dt,
                };
                controls.customAxis1 = TvcController.StepFight(in nozzles, ref b.Tvc);
            }
            else if (eng.HasSwivelDuct && b.Tvc.Initialized)
            {
                controls.customAxis1 = 1f; // the fight is over; outside it the Vortex's nozzles are not ours
                b.Tvc.Reset();
            }
            else if (tvc && eng.HasDuctedThrust)
            {
                var tvcIn = new TvcInput
                {
                    HasDuctedThrust = true,
                    SwivelLimitDeg = eng.SwivelLimit,
                    MaxReverseSpeed = eng.MaxReverseSpeed,
                    Speed = c.Speed,
                    CornerSpeed = c.Corner,
                    RadarAlt = c.RadarAlt,
                    MinAlt = c.MinAlt,
                    PitchStick = pitchOut,
                    AtaDeg = b.Geo.Valid ? b.Geo.Ata : 0f,
                    Skill = c.Skill,
                    Unload = m.Unload || groundOverride,
                    WantReverse = m.WantAirbrake && !groundOverride,
                    WantVectorAssist = m.WantHighAoa && !groundOverride,
                    Dt = dt,
                };
                controls.customAxis1 = TvcController.Step(in tvcIn, ref b.Tvc);
            }

            if (b.Departed)
            {
                // V14: the lines above came after the recovery (in FilterInputs) and took its power and nozzles away.
                b.ThrottleOut = 1f;
                controls.throttle = 1f;
                if (eng.HasNozzles)
                {
                    controls.customAxis1 = 1f;
                    b.Tvc.Reset();
                }
            }

            FlightAssistControl.Apply(c, in m); // 0.14.0: assist off in a hard pull / high-AoA snap below corner speed

            if (m.FireGun)
            {
                FireGun(c);
            }
            return true;
        }

        /// <summary>Smoothed change of the speed and of the climb rate, for the throttle and the ground avoidance. Every frame flown.</summary>
        internal static void TrackMotion(BrainContext c, float dt)
        {
            PilotBrain b = c.B;
            if (b.HasPrevSpeed && dt > 0f && dt < 0.5f)
            {
                float rawDot = (c.Speed - b.PrevSpeed) / dt;
                b.VtDot += (rawDot - b.VtDot) * Mathf.Clamp01(dt / 0.15f);
                float rawAy = (c.Vel.Y - b.PrevVelY) / dt;
                b.AccelY += (rawAy - b.AccelY) * Mathf.Clamp01(dt / 0.25f);
            }
            else
            {
                b.VtDot = 0f;
                b.AccelY = 0f;
                b.HasPrevSpeed = true;
            }
            b.PrevSpeed = c.Speed;
            b.PrevVelY = c.Vel.Y;
        }

        /// <summary>The ground override has ended: one <c>ground_avoid</c> "off" record if it was on.</summary>
        internal static void EndGroundAvoid(BrainContext c)
        {
            if (c.B.GroundAvoidOn)
            {
                TraceGroundAvoid(c, false, default, default);
            }
        }

        /// <summary>Lowest radar altitude an AutoAim mode may hold; under the aircraft's minimum only in the nap band or over gentle ground (TF6).</summary>
        private static float MinHold(BrainContext c, in Maneuver m)
        {
            float size = c.Aircraft.maxRadius * 2f;
            if (c.B.Mode == BrainMode.Navigate && m.FollowTerrain && m.AltitudeHold < RiskBands.DefaultNapTop
                && Risk.RiskRoutes.BandOf(c.Bot, c.Aircraft) == RiskBands.Nap && Risk.RiskRoutes.CanNap(c.Bot, c.Aircraft))
            {
                return Mathf.Max(size, LowAltPolicy.AbsoluteFloorMeters);
            }
            float min = c.MinAlt;
            if (c.Bot.IsPlane && m.FollowTerrain && m.AltitudeHold > 0f && m.AltitudeHold < min && TerrainFollower.On)
            {
                min = Mathf.Min(min, Risk.RiskRoutes.LowRadarAlt(c.Bot, c.Aircraft));
            }
            return Mathf.Max(size, Mathf.Max(min, LowAltPolicy.AbsoluteFloorMeters));
        }

        /// <summary>The hold <c>AutoAim</c> will get for this manoeuvre.</summary>
        private static float FollowedHold(BrainContext c, in Maneuver m)
        {
            return Mathf.Max(m.AltitudeHold > 0f ? m.AltitudeHold : c.RadarAlt, MinHold(c, in m));
        }

        /// <summary>TV4: a slow plane near the ground gains speed first and turns away from ground it cannot outclimb.</summary>
        private static bool StepSlowClimb(BrainContext c, Vec3 point, float dt)
        {
            PilotBrain b = c.B;
            if (!c.Bot.IsPlane || c.Aircraft.rb == null || BrainConfig.SlowClimb == null || !BrainConfig.SlowClimb.Value)
            {
                return LeaveSlowClimb(c);
            }
            Vector3 vel = c.Aircraft.rb.linearVelocity;
            Vector3 local = Quaternion.Inverse(c.Aircraft.transform.rotation) * vel;
            var p = new SlowClimbInput
            {
                Now = c.Now,
                Dt = dt,
                Speed = c.Speed,
                Corner = c.Corner,
                AoaDeg = -Mathf.Atan2(local.y, local.z) * Mathf.Rad2Deg,
                RadarAlt = c.RadarAlt,
                ClimbRate = vel.y,
                VtDot = b.VtDot,
                X = c.Self.X,
                Y = c.Self.Y,
                Z = c.Self.Z,
                GoalX = point.X - c.Self.X,
                GoalZ = point.Z - c.Self.Z,
            };
            bool wasTurn = b.SlowClimb.Turn;
            bool wasSpeed = b.SlowClimb.Speed;
            bool on = SlowClimbPolicy.Step(ref b.SlowClimb, in p, Terrain.TerrainMap.Grid);
            if (b.SlowClimb.Turn && !wasTurn)
            {
                TraceSlowClimb(c, "turn", p.AoaDeg);
            }
            if (b.SlowClimb.Speed && !wasSpeed)
            {
                TraceSlowClimb(c, "speed", p.AoaDeg);
            }
            if (!on && (wasTurn || wasSpeed))
            {
                TraceSlowClimb(c, "end", p.AoaDeg);
            }
            return on;
        }

        private static bool LeaveSlowClimb(BrainContext c)
        {
            if (c.B.SlowClimb.Active)
            {
                TraceSlowClimb(c, "end", float.NaN);
            }
            c.B.SlowClimb = SlowClimbState.New;
            return false;
        }

        private static void TraceSlowClimb(BrainContext c, string action, float aoa)
        {
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.SlowClimb);
            e.A = action;
            e.F0 = c.Speed;
            e.F1 = c.Corner;
            e.F2 = aoa;
            e.F3 = c.RadarAlt;
            e.F4 = c.B.SlowClimb.Hold;
            e.F5 = c.B.SlowClimb.Available;
            TraceLog.Emit(ref e, c.Bot);
        }

        private static float ComputeThrottle(BrainContext c, in Maneuver m, EngineData eng, float pitchStick, float dt)
        {
            if (m.PostStall)
            {
                return Mathf.Clamp01(m.Throttle); // V59
            }
            float throttle = UncappedThrottle(c, in m, eng, pitchStick, dt);
            return m.ThrottleCap > 0f ? Mathf.Min(throttle, m.ThrottleCap) : throttle;
        }

        private static float UncappedThrottle(BrainContext c, in Maneuver m, EngineData eng, float pitchStick, float dt)
        {
            if (c.B.Mode == BrainMode.MissileDefeat && m.SpeedTarget <= 0f && m.Throttle <= 0.35f)
            {
                // 0.20.6: obey IR missile idle / low-dry throttle directly without MachHold overriding it.
                return Mathf.Clamp01(m.Throttle);
            }
            if (BrainConfig.MachHold != null && BrainConfig.MachHold.Value)
            {
                var thrIn = new ThrottleInput
                {
                    Speed = c.Speed,
                    VtDot = c.B.VtDot,
                    SpeedTarget = m.SpeedTarget,
                    FixedThrottle = m.Throttle,
                    PitchStick = pitchStick,
                    WantAirbrake = m.WantAirbrake,
                    HasAirbrake = eng.HasAirbrake,
                    Dt = dt,
                };
                return ThrottleController.Step(in thrIn, ref c.B.Throttle);
            }
            if (m.SpeedTarget > 0f)
            {
                float err = m.SpeedTarget - c.Speed;
                float gain = BrainConfig.SpeedGain.Value;
                float t = c.B.ThrottleOut + gain * err * dt * 5f;
                if (err > 40f)
                {
                    t = 1f;
                }
                else if (err < -40f)
                {
                    t = 0f;
                }
                return Mathf.Clamp01(t);
            }
            return Mathf.Clamp01(m.Throttle);
        }

        /// <summary>
        /// M4: emergency terrain pull-up for <see cref="BrainMode.Delegate"/> aircraft below 450 m AGL so vanilla
        /// strike/SEAD transits cannot fly into ridges or steep descents without <c>ground_avoid</c>.
        /// </summary>
        public static bool TryDelegateGroundAvoid(BrainContext c)
        {
            PilotBrain b = c.B;
            Aircraft aircraft = c.Aircraft;
            if (aircraft == null || aircraft.disabled || StratobombMode.IsInDive(b))
            {
                if (b.GroundAvoidOn)
                {
                    TraceGroundAvoid(c, false, default, default);
                }
                return false;
            }
            if (c.RadarAlt >= 450f)
            {
                if (b.GroundAvoidOn)
                {
                    TraceGroundAvoid(c, false, default, default);
                }
                return false;
            }
            TerrainProbe.Update(c);
            ControlInputs controls = aircraft.GetInputs();
            if (controls == null)
            {
                return false;
            }
            float gLimit = b.Fbw.Known ? b.Fbw.GLimit : 9f;
            float hold = c.State != null
                ? TerrainFollower.HoldFor(c.Bot, aircraft, BrainAccess.GetFollowTerrain(c.State), BrainAccess.GetTargetHeight(c.State)) : 0f;
            if (TryAutoAimGroundAvoid(c, gLimit, hold, controls, out _, out float throttle))
            {
                b.ThrottleOut = throttle;
                controls.throttle = throttle;
                return true;
            }
            if (b.GroundAvoidOn)
            {
                TraceGroundAvoid(c, false, default, default);
            }
            return false;
        }

        private static GroundAvoidInput BuildGroundAvoidInput(BrainContext c, Vector3 bodyUp, Vector3 localAngVel, float gLimit, bool lowPass = false)
        {
            bool map = lowPass && c.B.MapKnown && TerrainFollower.On;
            return new GroundAvoidInput
            {
                MapKnown = map,
                MapClear = map ? LowTerrain.Clearance(c, new Vec3(bodyUp.x, bodyUp.y, bodyUp.z), gLimit) : 0f,
                RadarAlt = c.RadarAlt,
                MinAlt = c.MinAlt,
                Speed = c.Speed,
                VelY = c.Vel.Y,
                AccelY = c.B.AccelY,
                BodyUp = new Vec3(bodyUp.x, bodyUp.y, bodyUp.z),
                RollRateRight = -localAngVel.z,
                GLimit = gLimit,
                ObstacleDist = c.B.ObstacleDist,
                ObstacleFacing = c.B.ObstacleFacing,
                LowPass = lowPass,
            };
        }

        /// <summary>
        /// M4 / 0.22.9: runs predictive <see cref="GroundAvoid"/> on <see cref="SteerMode.AutoAim"/> and <see cref="BrainMode.Delegate"/> paths.
        /// Unlike BFM direct stick, mild NOE descents do not hijack vanilla AutoAim; only terrain ahead, steep dives, or sub-floor
        /// descents override the stick, with G-scaling, +20 deg pitch cap, and hysteresis to prevent PIO on high-G mechanical UCAVs.
        /// </summary>
        internal static bool TryAutoAimGroundAvoid(BrainContext c, float gLimit, float followHold, ControlInputs controls, out float pitchOut, out float throttle)
        {
            Aircraft aircraft = c.Aircraft;
            Vector3 bodyUp = aircraft.transform.InverseTransformDirection(Vector3.up);
            Vector3 localAngVel = aircraft.rb != null
                ? aircraft.transform.InverseTransformDirection(aircraft.rb.angularVelocity)
                : Vector3.zero;
            var autoIn = new GroundAvoid.AutoAimInput
            {
                Base = BuildGroundAvoidInput(c, bodyUp, localAngVel, gLimit),
                NosePitchDeg = Mathf.Asin(Mathf.Clamp(aircraft.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg,
                PitchRateUp = -localAngVel.x,
                MaxPitchRate = c.B.Fbw.Known && c.B.Fbw.MaxPitchRate > 0.2f ? c.B.Fbw.MaxPitchRate : 0.9f,
                GroundAvoidOn = c.B.GroundAvoidOn,
            };
            if (followHold > 0f)
            {
                autoIn.Base.FollowHold = followHold;
                float bank = Mathf.Abs(Mathf.Atan2(bodyUp.x, bodyUp.y)) * Mathf.Rad2Deg;
                autoIn.Base.FollowClearance = TerrainFollower.RecoveryClearance(c.Bot, aircraft, bank / GroundAvoid.RollRateDeg + GroundAvoid.GOnset, gLimit);
                autoIn.PathDeg = c.B.GroundAvoidOn || c.B.ObstacleDist < c.Speed * 6f ? TerrainFollower.PathAlongTurn(c.Bot, aircraft, 0f, followHold, gLimit) : 0f;
            }
            GroundAvoid.AutoAimResult res = GroundAvoid.ComputeAutoAimRecovery(in autoIn);
            if (!res.Override)
            {
                pitchOut = 0f;
                throttle = 0f;
                return false;
            }
            pitchOut = res.Pitch;
            throttle = res.Throttle;
            TraceGroundAvoid(c, true, in res.Check, in autoIn.Base);
            controls.pitch = res.Pitch;
            controls.roll = res.Roll;
            controls.yaw = res.Yaw;
            aircraft.FilterInputs();
            return true;
        }

        /// <summary>
        /// 0.16.2: one <c>ground_avoid</c> record per transition of the terrain override (on with the prediction, off with the time it held).
        /// </summary>
        private static void TraceGroundAvoid(BrainContext c, bool on, in GroundAvoidCheck check, in GroundAvoidInput inp)
        {
            PilotBrain b = c.B;
            if (on == b.GroundAvoidOn)
            {
                return;
            }
            b.GroundAvoidOn = on;
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.GroundAvoid);
            e.A = on ? "on" : "off";
            e.B = BrainModes.Name(b.Mode);
            e.F0 = c.RadarAlt;
            e.F1 = c.Speed;
            e.F2 = c.Vel.Y;
            e.F3 = b.AccelY;
            if (on)
            {
                b.GroundAvoidSince = c.Now;
                c.Bot.Scorecard.GroundAvoidBy[(int)check.Trigger]++;
                e.F4 = check.Needed;
                e.F5 = check.AltPred;
                e.F6 = check.VelYPred;
                e.F7 = check.BankDeg;
                e.F8 = check.React;
            }
            else
            {
                e.F4 = float.NaN;
                e.F5 = float.NaN;
                e.F6 = float.NaN;
                e.F7 = float.NaN;
                e.F8 = float.NaN;
            }
            e.F9 = on ? 0f : c.Now - b.GroundAvoidSince;
            e.I0 = on ? (long)check.Trigger : 0L;
            e.I1 = !float.IsInfinity(b.ObstacleDist) ? (long)b.ObstacleDist : 0L;
            TraceLog.Emit(ref e, c.Bot);
        }

        /// <summary>Resets direct-stick and TVC nozzle state when the brain hands control back to vanilla.</summary>
        public static void RestoreControls(BrainContext c)
        {
            PilotBrain b = c.B;
            b.StickState.Reset();
            b.Throttle.Reset();
            bool nozzles = b.Tvc.Initialized;
            b.Tvc.Reset();
            b.HasPrevSpeed = false;
            b.VtDot = 0f;
            b.AccelY = 0f;
            b.GroundAvoidOn = false;
            b.Upright = false;
            b.LowTurnOn = false;
            b.ObstacleDist = float.PositiveInfinity;
            b.ObstacleFacing = 0f;
            b.ProbeAt = float.NegativeInfinity;
            EngineData eng = EngineBook.Get(c.Aircraft);
            if (c.State != null && c.State.Controls != null && (eng.HasDuctedThrust || (eng.HasSwivelDuct && nozzles)))
            {
                c.State.Controls.customAxis1 = 1f;
            }
        }

        /// <summary>
        /// 0.15.7: AutoAim (IL 0.34.6) scales <c>bankAllowed</c> by <c>Clamp(num5 · 0.05 + 1, 1.2, 0.5)</c> with <c>num5 = waypoint.y − velocity.y</c>
        /// (a unit vector minus m/s, and the bounds reversed): descending faster than ~4 m/s halves the bank, climbing allows ×1.2. With
        /// vanilla's 180 a turning fight at 4 km and k = 0.75 may bank ~60° going down and ~145° going up, so every descending turn is
        /// cut short and the fight drifts upward (0.15.7 run 133431: +40 m/s climbing with the bandit 500 m below). Passed ≥ 180 after
        /// the scaling, the roll target is not clamped at all. Fight modes only, and not near the ground.
        /// </summary>
        private static float BankAllowed(BrainContext c, in Maneuver man)
        {
            if (man.BankLimit > 0f)
            {
                return man.BankLimit;
            }
            BrainMode m = c.B.Mode;
            if (m == BrainMode.MissileDefeat)
            {
                // Avoid AutoAim's descending/low-alt bank choke (180 * 0.6 * 0.5 = 54 deg) during defensive notch / last-ditch turns.
                return c.RadarAlt > 120f ? 360f : 180f;
            }
            bool fight = m == BrainMode.Merge || m == BrainMode.Wvr || m == BrainMode.Guns || m == BrainMode.GunsDefence;
            return BrainConfig.FullBankInFight.Value && fight && c.RadarAlt > GroundAvoid.TurnDeck(c.MinAlt, c.Speed, c.GLimit) ? 1000f : 180f;
        }

        // ---------------------------------------------------------------- weapons

        /// <summary>
        /// Fires one missile from <paramref name="station"/> at <paramref name="target"/> only (vanilla recipe without the salvo):
        /// current station, a one-entry target list, <c>Pilot.Fire</c>.
        /// </summary>
        public static bool FireMissile(BrainContext c, WeaponStation station, Unit target)
        {
            Aircraft aircraft = c.Aircraft;
            WeaponManager wm = aircraft.weaponManager;
            if (station == null || target == null || wm == null || !station.Ready() || station.SalvoInProgress || station.Ammo <= 0
                || station.SafetyIsOn(aircraft))
            {
                return false;
            }
            Select(c, station);
            List<Unit> list = wm.GetTargetList();
            list.Clear();
            list.Add(target);
            wm.TargetListChanged();
            int before = station.Ammo;
            c.Pilot.Fire();
            return station.Ammo < before || station.SalvoInProgress || !station.Ready();
        }

        /// <summary>
        /// <see cref="FireMissile"/>, then the station and the targets of the attack under way come back. A missile takes its target when it is
        /// fired, so this is safe for one that leaves an internal bay later.
        /// </summary>
        public static bool FireMissileInPassing(BrainContext c, WeaponStation station, Unit target)
        {
            WeaponManager wm = c.Aircraft.weaponManager;
            if (wm == null)
            {
                return false;
            }
            WeaponStation before = wm.currentWeaponStation;
            List<Unit> list = wm.GetTargetList();
            var targets = new List<Unit>(list);
            bool fired = FireMissile(c, station, target);
            if (before != null)
            {
                Select(c, before);
            }
            list.Clear();
            list.AddRange(targets);
            wm.TargetListChanged();
            return fired;
        }

        /// <summary>Holds the trigger of the linked fixed guns for this frame.</summary>
        public static void FireGun(BrainContext c)
        {
            WeaponStation gun = c.Own.GunStation;
            Unit target = c.B.Target;
            WeaponManager wm = c.Aircraft.weaponManager;
            if (gun == null || wm == null || gun.Ammo <= 0)
            {
                return;
            }
            if (!ReferenceEquals(wm.currentWeaponStation, gun))
            {
                Select(c, gun);
                if (target != null)
                {
                    List<Unit> list = wm.GetTargetList();
                    list.Clear();
                    list.Add(target);
                    wm.TargetListChanged();
                }
            }
            c.Pilot.Fire();
        }

        /// <summary>Makes the gun the current station, so <c>AutoAim</c> with aimVelocity off points the gun axis (vanilla adds the gun's forward).</summary>
        public static void SelectGun(BrainContext c)
        {
            WeaponStation gun = c.Own.GunStation;
            WeaponManager wm = c.Aircraft.weaponManager;
            if (gun != null && wm != null && !ReferenceEquals(wm.currentWeaponStation, gun))
            {
                Select(c, gun);
                Unit target = c.B.Target;
                if (target != null)
                {
                    System.Collections.Generic.List<Unit> list = wm.GetTargetList();
                    list.Clear();
                    list.Add(target);
                    wm.TargetListChanged();
                }
            }
        }

        private static void Select(BrainContext c, WeaponStation station)
        {
            c.Aircraft.weaponManager.currentWeaponStation = station;
            BrainAccess.SetWeaponInfo(c.State, station.WeaponInfo);
        }

        // ---------------------------------------------------------------- countermeasures

        /// <summary>Jammer on / off on the jammer station, only on a change (an RPC on the server). The brain owns it while on.</summary>
        public static void Jam(BrainContext c, bool on)
        {
            on &= !RadarDefence.Pulsing(c.Bot);
            byte station = PilotProfile.Loadout(c.Bot).JammerStation;
            Aircraft aircraft = c.Aircraft;
            if (station == CountermeasureAccess.None)
            {
                c.B.JamOwned = false;
                return;
            }
            bool active = aircraft.countermeasureTrigger && aircraft.countermeasureManager.activeIndex == station;
            if (on && !active)
            {
                c.B.FlareOwned = false;
                aircraft.Countermeasures(true, station);
            }
            else if (!on && active && c.B.JamOwned)
            {
                aircraft.Countermeasures(false, station);
            }
            c.B.JamOwned = on;
        }

        /// <summary>
        /// Drives sustained IR flare bursts according to <paramref name="program"/>, measuring the inter-burst gap from
        /// burst end and releasing immediately when <paramref name="program"/> becomes inactive (e.g. seeker lock broken).
        /// </summary>
        public static void Flares(BrainContext c, in FlareProgram program)
        {
            if (!program.Active)
            {
                ReleaseFlares(c);
                return;
            }
            if (RadarDefence.Pulsing(c.Bot))
            {
                return;
            }
            byte station = PilotProfile.Loadout(c.Bot).FlareStation;
            Aircraft aircraft = c.Aircraft;
            if (station == CountermeasureAccess.None)
            {
                return;
            }
            PilotBrain b = c.B;
            if (b.FlareOwned)
            {
                bool onFlareStation = aircraft.countermeasureTrigger
                    && aircraft.countermeasureManager != null
                    && aircraft.countermeasureManager.activeIndex == station;
                if (!onFlareStation || c.Now >= b.FlareOffAt)
                {
                    if (onFlareStation)
                    {
                        aircraft.Countermeasures(false, station);
                    }
                    b.FlareOwned = false;
                    b.FlareOffAt = c.Now;
                    b.NextFlareAt = c.Now + Mathf.Max(0.10f, Rng.Main.Jitter(program.BurstGapSeconds, 0.15f));
                }
            }
            if (!b.FlareOwned && (c.Now >= b.NextFlareAt || c.Now >= b.FlareOffAt + program.BurstGapSeconds))
            {
                if (CountermeasureAccess.Ammo(aircraft.countermeasureManager, station) <= 0)
                {
                    return;
                }
                b.LastFlareAt = c.Now;
                b.JamOwned = false;
                if (!aircraft.countermeasureTrigger || aircraft.countermeasureManager.activeIndex != station)
                {
                    aircraft.Countermeasures(true, station);
                }
                b.FlareOwned = true;
                b.FlareOffAt = c.Now + program.BurstHoldSeconds;
            }
        }

        /// <summary>Immediately releases an active flare burst without disturbing an active radar jammer.</summary>
        public static void ReleaseFlares(BrainContext c)
        {
            PilotBrain b = c.B;
            if (!b.FlareOwned)
            {
                return;
            }
            Aircraft aircraft = c.Aircraft;
            byte station = PilotProfile.Loadout(c.Bot).FlareStation;
            if (aircraft != null && aircraft.countermeasureTrigger && aircraft.countermeasureManager != null
                && station != CountermeasureAccess.None && aircraft.countermeasureManager.activeIndex == station)
            {
                aircraft.Countermeasures(false, station);
            }
            b.FlareOwned = false;
            b.FlareOffAt = c.Now;
            b.NextFlareAt = 0f;
        }

        /// <summary>Releases any trigger the brain holds (mode exit, state exit).</summary>
        public static void ReleaseCountermeasures(BrainContext c)
        {
            PilotBrain b = c.B;
            Aircraft aircraft = c.Aircraft;
            if ((b.JamOwned || b.FlareOwned) && aircraft != null && aircraft.countermeasureTrigger)
            {
                aircraft.Countermeasures(false, aircraft.countermeasureManager.activeIndex);
            }
            b.JamOwned = false;
            b.FlareOwned = false;
        }
    }
}

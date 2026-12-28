using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// LT1: flies a low leg with <see cref="LowTurn"/> instead of <c>AutoAim</c>, and records the height gained in low turns whoever flies them.
    /// Defence, dogfights, attack runs and landings keep their own control. TF7: also flies the way home until near the pattern.
    /// </summary>
    internal static class LowFlight
    {
        private static bool ModeFits(BrainMode mode) => mode == BrainMode.Navigate || mode == BrainMode.Bvr || mode == BrainMode.Separate;

        /// <summary><paramref name="hold"/> = height of the terrain follower, 0 when terrain is not followed.</summary>
        public static bool Wanted(BrainContext c, in Maneuver m, float hold, float gLimit)
        {
            PilotBrain b = c.B;
            // An effort over 1 is a break away from a bandit: all the pull the game's autopilot gives.
            return hold > 0f && BrainConfig.LowTurns != null && BrainConfig.LowTurns.Value && b.Fbw.Known && ModeFits(b.Mode)
                && m.AimVelocity && m.Effort <= 1f && c.Aircraft.rb != null
                && LowTurn.Applies(b.LowTurnOn, c.RadarAlt, c.Speed, c.Corner, gLimit)
                && !BrainAccess.NearExclusionZone(c.Aircraft.autopilot);
        }

        public static void Fly(BrainContext c, Vec3 point, float hold, float gLimit, ControlInputs controls)
        {
            PilotBrain b = c.B;
            Aircraft aircraft = c.Aircraft;
            Vector3 vel = aircraft.rb.linearVelocity;
            Vec3 to = (point - c.Self).Flat;
            float turn = to.Length > 200f ? Vector3.SignedAngle(new Vector3(vel.x, 0f, vel.z), new Vector3(to.X, 0f, to.Z), Vector3.up) : 0f;
            if (!b.LowTurnOn || c.Now - b.LowPathAt >= LowTurn.PathSeconds)
            {
                b.LowPathAt = c.Now;
                b.LowPathDeg = TerrainFollower.PathAlongTurn(c.Bot, aircraft, turn, hold, gLimit);
            }
            b.LowTurnOn = true;
            Vector3 up = aircraft.transform.InverseTransformDirection(Vector3.up);
            var inp = new LowTurnInput
            {
                BodyUp = new Vec3(up.x, up.y, up.z),
                RollRateRight = -aircraft.transform.InverseTransformDirection(aircraft.rb.angularVelocity).z,
                Speed = c.Speed,
                ClimbDeg = Mathf.Atan2(vel.y, Mathf.Sqrt(vel.x * vel.x + vel.z * vel.z)) * Mathf.Rad2Deg,
                PathDeg = b.LowPathDeg,
                TurnDeg = turn,
                CornerSpeed = c.Corner,
                GLimit = gLimit,
            };
            LowTurn.Step(in inp, out float pitch, out float roll);
            controls.pitch = pitch;
            controls.roll = roll;
            controls.yaw = 0f;
            aircraft.FilterInputs();
        }

        /// <summary>
        /// TF7 (tracker #78): the way home in vanilla's landing state, instead of its <c>AutoAim</c>: the ground override first, then the low
        /// flight of the other legs. False = the game's autopilot flies this frame (too slow, heavy, damaged, high or near the pattern).
        /// </summary>
        public static bool TryFlyHome(BotState bot, Aircraft aircraft, GlobalPosition destination, float vanillaHold, float dist)
        {
            PilotBrain b = bot.Brain;
            BrainContext c = b.Context;
            ControlInputs controls = aircraft.GetInputs();
            if (controls == null || dist < LowAltPolicy.HomeHandoverMeters || !HomeAllowed(bot, aircraft) || !c.Fill(bot, null, Time.timeSinceLevelLoad))
            {
                EndHome(bot);
                return false;
            }
            float gLimit = b.Fbw.GLimit;
            float hold = TerrainFollower.HoldFor(bot, aircraft, true, LowAltPolicy.HomeHold(vanillaHold, Risk.RiskRoutes.LowRadarAlt(bot, aircraft), dist, true));
            if (!b.Fbw.Known || hold <= 0f || !LowTurn.Applies(b.HomeOn, c.RadarAlt, c.Speed, c.Corner, gLimit)
                || BrainAccess.NearExclusionZone(aircraft.autopilot))
            {
                EndHome(bot);
                return false;
            }
            if (!b.HomeOn)
            {
                // The combat state may have left its own values behind.
                b.HomeOn = true;
                b.HasPrevSpeed = false;
                b.LowTurnOn = false;
                b.ProbeAt = float.NegativeInfinity;
            }
            Executor.TrackMotion(c, Time.fixedDeltaTime);
            TerrainProbe.Update(c);
            if (Executor.TryAutoAimGroundAvoid(c, gLimit, hold, controls, out _, out float throttle))
            {
                b.HomeThrottle = throttle;
                b.LowTurnOn = false;
            }
            else
            {
                Executor.EndGroundAvoid(c);
                Fly(c, BrainContext.V(destination), hold, gLimit, controls);
            }
            Sample(c, hold);
            return true;
        }

        private static bool HomeAllowed(BotState bot, Aircraft aircraft)
        {
            PilotBrain b = bot.Brain;
            return BrainConfig.On && BrainConfig.HomeGuard != null && BrainConfig.HomeGuard.Value && BrainConfig.LowTurns != null && BrainConfig.LowTurns.Value
                && !b.Disabled && !b.Damage.Rtb && aircraft.rb != null && !aircraft.disabled && !FlightAssistControl.IsControlsLocked(aircraft);
        }

        /// <summary>Another control has the aircraft again: nothing of the way home stays behind.</summary>
        public static void EndHome(BotState bot)
        {
            PilotBrain b = bot.Brain;
            if (!b.HomeOn)
            {
                return;
            }
            Executor.EndGroundAvoid(b.Context);
            b.HomeOn = false;
            b.HomeThrottle = float.NaN;
            b.LowTurnOn = false;
            b.HasPrevSpeed = false;
            b.AccelY = 0f;
            b.ObstacleDist = float.PositiveInfinity;
            b.ProbeAt = float.NegativeInfinity;
        }

        /// <summary>After vanilla's landing state, which writes its own throttle last: the ground override needs the power.</summary>
        public static void PushOverride(BotState bot, Aircraft aircraft)
        {
            if (!float.IsNaN(bot.Brain.HomeThrottle))
            {
                aircraft.GetInputs().throttle = bot.Brain.HomeThrottle;
                bot.Brain.HomeThrottle = float.NaN;
            }
        }

        private static void Sample(BrainContext c, float hold)
        {
            if (c.Now - c.B.LowSampleAt >= 0.5f)
            {
                c.B.LowSampleAt = c.Now;
                TerrainFollower.Count(c.Bot, c.Aircraft, hold);
            }
        }

        /// <summary>Every frame of the brain: one <c>low_turn</c> event per turn begun low, and the <c>low_flight</c> samples of <see cref="Fly"/>.</summary>
        public static void Measure(BrainContext c, float hold, float dt)
        {
            PilotBrain b = c.B;
            b.LowTurnOn &= hold > 0f && ModeFits(b.Mode);
            if (b.LowTurnOn)
            {
                Sample(c, hold);
            }
            bool ended;
            if (hold > 0f && c.Bot.IsPlane && ModeFits(b.Mode))
            {
                Vector3 up = c.Aircraft.transform.InverseTransformDirection(Vector3.up);
                b.TurnMode = b.Mode;
                ended = b.TurnMeter.Step(Mathf.Atan2(-up.x, up.y) * Mathf.Rad2Deg, c.RadarAlt, hold, b.LowTurnOn, dt);
            }
            else
            {
                ended = b.TurnMeter.Stop();
            }
            if (!ended)
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.LowTurn);
            e.A = BrainModes.Name(b.TurnMode);
            e.F0 = b.TurnMeter.Seconds;
            e.F1 = b.TurnMeter.StartAlt;
            e.F2 = b.TurnMeter.TopAlt;
            e.F3 = b.TurnMeter.EndAlt;
            e.F4 = b.TurnMeter.MeanHold;
            e.F5 = b.TurnMeter.OwnSeconds / b.TurnMeter.Seconds;
            TraceLog.Emit(ref e, c.Bot);
        }
    }
}

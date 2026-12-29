using System;
using Nucleus.AI.Hosting;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// GL1 (tracker #132): the player's G-LOC for bots in the combat state. Out = no stick, no decisions, no weapons, no ejection, the
    /// throttle stays, as in vanilla <c>PilotPlayerState</c>. Good pilots ease the pull before (<see cref="GlocGuard"/>).
    /// </summary>
    internal static class GlocControl
    {
        /// <summary>A pilot not stepped this long (landing, rearming) has recovered, s.</summary>
        private const float RestedSeconds = 10f;

        /// <summary>Effort of a last-ditch missile break.</summary>
        private const float LastDitchEffort = 1.9f;

        /// <summary>Once per FixedUpdate of the combat state. True while the pilot is out.</summary>
        public static bool Step(BotState bot)
        {
            try
            {
                return StepModel(bot);
            }
            catch (Exception e)
            {
                PatchGuard.Report("GlocControl.Step", e, bot.Aircraft);
                return false; // the brain or vanilla flies
            }
        }

        private static bool StepModel(BotState bot)
        {
            Pilot pilot = bot.Pilot;
            Aircraft a = bot.Aircraft;
            if (bot.IsMechanical || pilot == null || a == null)
            {
                return false;
            }
            PilotBrain b = bot.Brain;
            float now = Time.timeSinceLevelLoad;
            if (now - b.GlocAt > RestedSeconds)
            {
                b.Gloc.Reset();
            }
            b.GlocAt = now;
            bool was = b.Gloc.Conscious;
            bool on = BrainConfig.On && BrainConfig.Gloc.Value;
            if (b.Gloc.Step(pilot.gForce, Time.fixedDeltaTime, on))
            {
                b.Gloc.Faint(Rng.Main.Range(GlocModel.MinOutSeconds, GlocModel.MaxOutSeconds));
                LetGo(a, b);
                Trace(bot, "out");
            }
            else if (!was && b.Gloc.Conscious)
            {
                b.HasPrevSpeed = false; // the speed trend is as old as the blackout
                Trace(bot, "awake");
            }
            return !b.Gloc.Conscious;
        }

        /// <summary>The pilot is out now. Only in the combat state: no other state steps the model.</summary>
        public static bool Out(BotState bot) =>
            bot != null && !bot.Brain.Gloc.Conscious && bot.Pilot != null && bot.Pilot.currentState is NucleusCombatState;

        public static void Hold(BotState bot)
        {
            Release(bot.Aircraft.GetInputs());
            bot.Aircraft.FilterInputs();
        }

        public static void Release(ControlInputs inputs)
        {
            inputs.pitch = 0f;
            inputs.roll = 0f;
            inputs.yaw = 0f;
        }

        /// <summary>From the FilterInputs prefix, after every other stick source. Not where the pull is worth passing out for.</summary>
        public static void Ease(Aircraft a, BotState bot)
        {
            PilotBrain b = bot.Brain;
            if (bot.IsMechanical || !BrainConfig.On || !BrainConfig.Gloc.Value || b.Gloc.BloodPressure >= GlocModel.BlackoutLevel + GlocGuard.Fade
                || b.GroundAvoidOn || (b.Mode == BrainMode.MissileDefeat && b.Last.Effort >= LastDitchEffort)
                || b.Flip.Flying(Time.timeSinceLevelLoad) || !(bot.Pilot != null && bot.Pilot.currentState is NucleusCombatState))
            {
                return;
            }
            FlightAssistControl.EnsureFbw(a, b);
            ControlInputs inputs = a.GetInputs();
            inputs.pitch = GlocGuard.Stick(inputs.pitch,
                GlocGuard.PitchCap(b.Gloc.BloodPressure, bot.Tactics.Skill, b.Fbw.Known ? b.Fbw.GLimit : 9f));
        }

        private static void LetGo(Aircraft a, PilotBrain b)
        {
            if (a.countermeasureTrigger)
            {
                a.Countermeasures(false, a.countermeasureManager.activeIndex);
            }
            b.JamOwned = false;
            b.FlareOwned = false;
        }

        private static void Trace(BotState bot, string state)
        {
            PilotBrain b = bot.Brain;
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.Gloc);
            e.A = state;
            e.B = BrainModes.Name(b.Mode);
            e.F0 = bot.Pilot.gForce;
            e.F1 = b.Gloc.BloodPressure;
            e.F2 = b.Gloc.Stamina;
            e.F3 = b.Gloc.OutLeft;
            e.F4 = bot.Aircraft.radarAlt;
            e.F5 = bot.Aircraft.speed;
            e.F6 = bot.Tactics.Skill;
            TraceLog.Emit(ref e, bot);
        }
    }
}

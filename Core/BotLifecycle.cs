using System;
using System.Collections.Generic;
using System.Globalization;
using Nucleus.AI.Hosting;
using Nucleus.AI.Tactics;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.Core
{
    /// <summary>
    /// Bot registration, removal and the per-FixedUpdate bot loop (state changes, death, recorder, anomalies).
    /// The loop reads cached fields only; sampling is staggered per bot at the recorder rate.
    /// </summary>
    internal static class BotLifecycle
    {
        private static readonly Dictionary<Type, string> StateNames = new Dictionary<Type, string>();

        /// <summary>Called right after vanilla created a pilot's AI states (server, AI only).</summary>
        public static void OnAiStatesCreated(Pilot pilot)
        {
            Aircraft aircraft = pilot != null ? pilot.aircraft : null;
            if (aircraft == null || !aircraft.IsServer || aircraft.Player != null)
            {
                return;
            }
            if (pilot.AICombatState == null && pilot.AIHeloCombatState == null)
            {
                return; // parked: no HQ, no AI
            }
            Session.EnsureStarted();
            BotState bot = BotRegistry.Add(pilot);
            if (bot == null)
            {
                return;
            }
            bot.NextSampleTime = Time.timeSinceLevelLoad + Rng.Main.Range(0f, 1f / Mathf.Max(1f, NucleusConfig.RecorderHz.Value));
            PilotProfile.AssignSkill(bot);
            bot.Brain.Skill = bot.Tactics.Skill;

            bool hosted = false;
            if (NucleusConfig.HostCombatState.Value)
            {
                try
                {
                    hosted = BrainHost.Install(bot);
                }
                catch (Exception e)
                {
                    PatchGuard.Report("BrainHost.Install", e, aircraft);
                }
            }

            var ev = TraceEvent.Of(Subsystem.Core, TraceKind.BotSpawn);
            ev.A = bot.IsPlane ? "plane" : "helo";
            ev.B = hosted ? "hosted" : "vanilla";
            ev.F0 = bot.Tactics.Skill;
            TraceLog.Emit(ref ev, bot);
            AuditSession.RegisterSortie(bot);
            bot.Scorecard.Skill = bot.Tactics.Skill;
            bot.Scorecard.SpawnRole = bot.SpawnRole;
            ModLog.Info(Subsystem.Core, "Bot " + bot.Label + " (" + bot.Faction + ", " + ev.A + ", skill " + bot.Tactics.Skill.ToString("0.##", CultureInfo.InvariantCulture)
                + ") registered, " + ev.B + ".");
            try
            {
                PilotProfile.TraceLoadout(bot);
            }
            catch (Exception e)
            {
                PatchGuard.Report("PilotProfile.TraceLoadout", e, aircraft);
            }
        }

        public static void OnAircraftDestroyed(Aircraft aircraft)
        {
            BotState bot = BotRegistry.Get(aircraft);
            if (bot == null)
            {
                return;
            }
            Unregister(bot);
        }

        /// <summary>
        /// Why the bot is out of the fight, or null if it is not: plain fields, so this also works on an aircraft whose
        /// GameObject is being destroyed. A destroyed aircraft with a live, seated pilot and no <c>disabled</c> flag was
        /// despawned (mission exit, scene unload, landing cleanup), not killed.
        /// </summary>
        private static string OutReason(Aircraft aircraft, Pilot pilot, BotState bot)
        {
            if ((object)pilot == null)
            {
                return "no pilot";
            }
            if (pilot.ejected)
            {
                // 0.22.9 follow-up: vanilla sets ejected when the crew leaves a parked or rolled-out aircraft before cleanup; that is a
                // despawn, not a loss (MP run 20261218_084320: ~90 of 287 "ejected" deaths came 3 s after PilotParkedState).
                return ParkedExit(aircraft, bot) ? null : "ejected";
            }
            if (pilot.dead)
            {
                return "pilot dead";
            }
            if ((object)aircraft != null && aircraft.disabled)
            {
                return "disabled";
            }
            return null;
        }

        /// <summary>An intact aircraft at rest on the ground, or one whose pilot cleanly entered the vanilla parked state.</summary>
        private static bool ParkedExit(Aircraft aircraft, BotState bot)
        {
            if (bot != null && (bot.ParkedCleanly || bot.QuickStopped))
            {
                return true;
            }
            if (bot != null && (bot.LastPilotState is PilotParkedState || bot.LastNonNullPilotState is PilotParkedState))
            {
                return true;
            }
            // Vanilla ends a clean landing when no hangar/taxi slot is available by stopping on the ground and calling
            // StartEjectionSequence() (which sets aircraft.disabled = true and currentState = null). Treat an intact
            // aircraft that rolled out to a stop in AIPilotLandingState / AIHeloLandingState as a clean landing despawn.
            // A plane must have touched down in that state: one that flew into a slope and slid to a stop did not (TV2).
            if (bot != null && bot.HasLastSample
                && ((bot.LastNonNullPilotState is AIPilotLandingState && (bot.TouchedDown || !AI.Airfield.RunwayControl.KnowsLandingMode))
                    || bot.LastNonNullPilotState is AIHeloLandingState)
                && bot.LastSample.RadarAlt >= 0f && bot.LastSample.RadarAlt < 3f && bot.LastSample.Speed < 5f)
            {
                bool intact = (object)aircraft == null || aircraft.partDamageTracker == null
                    || aircraft.partDamageTracker.GetDetachedRatio() <= 0.02f;
                if (intact)
                {
                    return true;
                }
            }
            if ((object)aircraft == null || aircraft.disabled)
            {
                return false;
            }
            if (bot != null && bot.IsPlane && (!double.IsNaN(bot.Audit.GroundContactAt) || bot.LastNonNullPilotState is AIPilotTakeoffState
                || bot.LastNonNullPilotState is AIPilotCombatModes))
            {
                return false; // a wreck, a failed takeoff or a crash out of a fight is no parked aircraft
            }
            try
            {
                return aircraft.radarAlt < 5f && aircraft.speed < 10f;
            }
            catch (Exception)
            {
                return false; // the object is being destroyed
            }
        }

        /// <summary>Registers bots that already exist (ScriptEngine reload in the middle of a mission).</summary>
        public static void RescanExisting()
        {
            foreach (Aircraft aircraft in UnityEngine.Object.FindObjectsByType<Aircraft>(FindObjectsSortMode.None))
            {
                if (aircraft.pilots == null || aircraft.pilots.Length == 0)
                {
                    continue;
                }
                Pilot pilot = aircraft.pilots[0];
                if (pilot != null && pilot.currentState != null && !(pilot.currentState is PilotPlayerState))
                {
                    OnAiStatesCreated(pilot);
                }
            }
            if (BotRegistry.Count > 0)
            {
                ModLog.Info(Subsystem.Core, "Picked up " + BotRegistry.Count + " bots already in the mission.");
            }
        }

        /// <summary>Per FixedUpdate.</summary>
        public static void Tick()
        {
            if (!Net.NetRole.IsServer)
            {
                if (BotRegistry.Count > 0)
                {
                    BotRegistry.Clear();
                }
                return;
            }
            IReadOnlyList<BotState> bots = BotRegistry.All;
            if (bots.Count == 0)
            {
                return;
            }
            double now = Time.timeSinceLevelLoad;
            double sampleInterval = 1.0 / Mathf.Max(1f, NucleusConfig.RecorderHz.Value);
            for (int i = bots.Count - 1; i >= 0; i--)
            {
                BotState bot = bots[i];
                try
                {
                    TickBot(bot, now, sampleInterval);
                }
                catch (Exception e)
                {
                    PatchGuard.Report("BotLifecycle.Tick", e, bot.Aircraft);
                }
            }

            if (NucleusConfig.SelfTestThrow.Value && bots.Count > 0)
            {
                try
                {
                    throw new InvalidOperationException("Nucleus self-test exception (Debug.SelfTestThrow = true). Turn it off in the config.");
                }
                catch (Exception e)
                {
                    PatchGuard.Report("SelfTest", e, bots[0].Aircraft);
                }
            }
        }

        private static void TickBot(BotState bot, double now, double sampleInterval)
        {
            Aircraft aircraft = bot.Aircraft;
            if (aircraft == null)
            {
                Unregister(bot);
                return;
            }
            Pilot pilot = bot.Pilot;

            if (!bot.DeathReported)
            {
                // A destroyed Pilot component (Unity null) counts as "no pilot", as before.
                string reason = OutReason(aircraft, pilot == null ? null : pilot, bot);
                if (reason != null)
                {
                    ReportDeath(bot, reason);
                }
            }
            if (pilot == null)
            {
                return;
            }

            PilotBaseState state = pilot.currentState;
            if (!ReferenceEquals(state, bot.LastPilotState))
            {
                if (state is PilotParkedState)
                {
                    bot.ParkedCleanly = true;
                }
                if (state != null)
                {
                    bot.LastNonNullPilotState = state;
                    bot.OnFinal = false;
                    if (state is AIPilotTaxiState)
                    {
                        bot.Audit.GroundContactAt = double.NaN; // a hard landing it taxis away from is no crash
                    }
                    bot.TouchedDown = bot.TouchedDown && !(state is AIPilotTakeoffState) && !(state is AIPilotCombatModes);
                }
                if ((bot.LastPilotState is AIPilotTakeoffState || bot.LastPilotState is AIHeloTakeoffState)
                    && state != null && !(state is AIPilotTaxiState) && !(state is PilotParkedState))
                {
                    bot.AirborneAt = now;
                }
                if (bot.LastPilotState is AIPilotTaxiState taxi)
                {
                    AI.Airfield.HangarBlocks.OnTaxiEnded(bot, taxi, state);
                }
                var change = TraceEvent.Of(Subsystem.Core, TraceKind.PilotState);
                change.A = StateName(bot.LastPilotState);
                change.B = StateName(state);
                bot.LastPilotState = state;
                TraceLog.Emit(ref change, bot);
            }
            AI.Brain.RadarControl.TickGround(bot, state, (float)now);

            if (now < bot.NextSampleTime || bot.DeathReported)
            {
                return;
            }
            bot.NextSampleTime = now + sampleInterval;
            if (state is AIPilotLandingState landing)
            {
                AI.Airfield.RunwayControl.ReadLandingPhase(landing, out bot.OnFinal, out bool down);
                bot.TouchedDown |= down;
            }
            var sample = default(RecorderSample);
            Recorder.Sample(bot, now, ref sample);
            bool inCombat = state != null && ReferenceEquals(state, pilot.AICombatState);
            Anomalies.OnSample(bot, in sample, inCombat);
        }

        /// <summary>Phase 2: missiles still flying at a bot that is out get an msl_end record.</summary>
        private static void CloseThreats(BotState bot)
        {
            try
            {
                MissileDefence.OnBotOut(bot);
            }
            catch (Exception e)
            {
                PatchGuard.Report("BotLifecycle.CloseThreats", e, bot.Aircraft);
            }
        }

        private static void ReportDeath(BotState bot, string reason)
        {
            bot.DeathReported = true;
            double now = TraceLog.MissionTime;
            float detached = bot.Aircraft != null && bot.Aircraft.partDamageTracker != null
                ? bot.Aircraft.partDamageTracker.GetDetachedRatio()
                : float.NaN;
            if (!float.IsNaN(detached) && detached > 0.02f)
            {
                Anomalies.OnDamageSeen(bot, now);
            }
            bool suspicious = Anomalies.OnDeath(bot, now, reason);

            var death = TraceEvent.Of(Subsystem.Core, TraceKind.BotDeath);
            death.A = reason;
            death.B = bot.Scorecard.DeathCause;
            death.C = bot.Assignment != null
                ? bot.Assignment.Role.ToString().ToLowerInvariant()
                : StateName(bot.LastNonNullPilotState);
            death.I0 = bot.Scorecard.KillerId;
            death.I1 = bot.Scorecard.AgLast;
            death.I2 = bot.Scorecard.AaLast;
            death.F0 = bot.HasLastSample ? bot.LastSample.LocalRisk : float.NaN;
            death.F1 = bot.HasLastSample ? bot.LastSample.Alr : float.NaN;
            death.F2 = bot.HasLastSample ? bot.LastSample.RadarAlt : float.NaN;
            death.F3 = bot.HasLastSample ? bot.LastSample.Speed : float.NaN;
            death.F4 = detached;
            death.F5 = bot.HasLastSample ? bot.LastSample.Fuel : float.NaN;
            PilotDamage hurt = bot.PilotDamage;
            death.F6 = hurt.Any ? hurt.Pierce : float.NaN;
            death.F7 = hurt.Any ? hurt.Blast : float.NaN;
            death.F8 = hurt.Any ? hurt.Fire : float.NaN;
            death.F9 = hurt.Any ? hurt.Impact : float.NaN;
            death.F10 = hurt.Any ? hurt.G : float.NaN;
            death.F11 = hurt.Any ? (float)(now - hurt.At) : float.NaN;
            TraceLog.Emit(ref death, bot);

            bool dumpOnNormal = NucleusConfig.RecorderDumpOnNormalDeath != null && NucleusConfig.RecorderDumpOnNormalDeath.Value;
            if (suspicious || dumpOnNormal || bot.Scorecard.AnomalyCount > 0)
            {
                Recorder.Dump(bot, "death:" + (string.IsNullOrEmpty(bot.Scorecard.DeathCause) ? reason : bot.Scorecard.DeathCause), force: true);
            }
            AuditSession.FinalizeSortie(bot, "dead", now);
            ModLog.Info(Subsystem.Core, "Bot " + bot.Label + " is out: " + reason
                + (string.IsNullOrEmpty(bot.Scorecard.DeathCause) ? "." : " (" + bot.Scorecard.DeathCause + ")."));
            CloseThreats(bot);
        }

        /// <summary>
        /// The aircraft object is gone. A death is reported only if the bot was really out (<see cref="OutReason"/>);
        /// otherwise it was despawned and the <c>removed</c> event says so, so a mission exit is not counted as a kill.
        /// </summary>
        private static void Unregister(BotState bot)
        {
            string how = "after death";
            if (!bot.DeathReported)
            {
                string reason = OutReason(bot.Aircraft, bot.Pilot, bot);
                if (reason != null)
                {
                    ReportDeath(bot, reason);
                }
                else
                {
                    how = "despawned";
                    AuditSession.FinalizeSortie(bot, "despawned", TraceLog.MissionTime);
                    CloseThreats(bot);
                    ModLog.Info(Subsystem.Core, "Bot " + bot.Label + " despawned alive (mission exit or cleanup).");
                }
            }
            AI.Airfield.HangarBlocks.Forget(bot.Id);
            AI.Element.ElementController.OnBotOut(bot, how);
            AI.Director.FactionDirector.OnBotOut(bot, how);
            var removed = TraceEvent.Of(Subsystem.Core, TraceKind.BotRemoved);
            removed.A = how;
            TraceLog.Emit(ref removed, bot);
            BotRegistry.Remove(bot.Aircraft);
        }

        private static string StateName(PilotBaseState state)
        {
            if (state == null)
            {
                return "none";
            }
            Type type = state.GetType();
            if (!StateNames.TryGetValue(type, out string name))
            {
                name = type.Name;
                StateNames[type] = name;
            }
            return name;
        }
    }
}

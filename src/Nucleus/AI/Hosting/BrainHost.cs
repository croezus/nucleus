using System;
using System.Reflection;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;

namespace Nucleus.AI.Hosting
{
    /// <summary>
    /// Swaps a bot's vanilla <see cref="AIPilotCombatModes"/> for <see cref="NucleusCombatState"/> and back.
    /// The vanilla constructor subscribes to <c>MissileWarning.onMissileWarning</c>; the replaced instance must be
    /// unsubscribed, either by <c>LeaveState</c> (when it is the current state) or explicitly.
    /// On unload (ScriptEngine reload, config off) every bot gets a fresh vanilla instance, so no bot keeps running mod code.
    /// </summary>
    internal static class BrainHost
    {
        private static readonly MethodInfo MissileAlertHandler = AccessTools.Method(typeof(AIPilotCombatModes), "AICombat_OnMissileAlert");
        private static readonly MethodInfo HeloMissileAlertHandler = AccessTools.Method(typeof(AIHeloCombatState), "AIHeloCombatState_OnMissileAlert");

        public static string Problems => MissileAlertHandler == null ? "AIPilotCombatModes.AICombat_OnMissileAlert" : null;

        public static bool Install(BotState bot)
        {
            Pilot pilot = bot.Pilot;
            if (pilot == null || bot.Aircraft == null)
            {
                return false;
            }
            if (bot.IsPlane && !bot.IsTransportPlane)
            {
                AIPilotCombatModes old = pilot.AICombatState;
                if (old == null || old is NucleusCombatState)
                {
                    return false;
                }
                var hosted = new NucleusCombatState(bot.Aircraft) { Bot = bot };
                Replace(pilot, bot.Aircraft, old, hosted);
                bot.Hosted = hosted;
                Emit(bot, "install", old.GetType().Name + " -> " + nameof(NucleusCombatState));
                return true;
            }
            if (bot.IsCombatHelo && NucleusHeloCombatState.AccessAvailable)
            {
                AIHeloCombatState oldHelo = pilot.AIHeloCombatState;
                if (oldHelo == null || oldHelo is NucleusHeloCombatState)
                {
                    return false;
                }
                var hostedHelo = new NucleusHeloCombatState(pilot) { Bot = bot };
                ReplaceHelo(pilot, bot.Aircraft, oldHelo, hostedHelo);
                bot.HostedHelo = hostedHelo;
                Emit(bot, "install", oldHelo.GetType().Name + " -> " + nameof(NucleusHeloCombatState));
                return true;
            }
            return false;
        }

        public static void Uninstall(BotState bot)
        {
            Pilot pilot = bot.Pilot;
            if (pilot == null || bot.Aircraft == null)
            {
                bot.Hosted = null;
                bot.HostedHelo = null;
                return;
            }
            var hosted = pilot.AICombatState as NucleusCombatState;
            bot.Hosted = null;
            if (hosted != null)
            {
                var vanilla = new AIPilotCombatModes(bot.Aircraft);
                Replace(pilot, bot.Aircraft, hosted, vanilla); // LeaveState of the hosted state releases what the brain held
                hosted.Bot = null; // a late tick of the old instance passes straight to vanilla
                Emit(bot, "uninstall", nameof(NucleusCombatState) + " -> " + nameof(AIPilotCombatModes));
            }
            var hostedHelo = pilot.AIHeloCombatState as NucleusHeloCombatState;
            bot.HostedHelo = null;
            if (hostedHelo != null)
            {
                var vanillaHelo = new AIHeloCombatState(pilot);
                ReplaceHelo(pilot, bot.Aircraft, hostedHelo, vanillaHelo);
                hostedHelo.Bot = null;
                Emit(bot, "uninstall", nameof(NucleusHeloCombatState) + " -> " + nameof(AIHeloCombatState));
            }
        }

        /// <summary>Installs or uninstalls on every registered bot (config toggle, plugin unload).</summary>
        public static void ApplyAll(bool enabled)
        {
            foreach (BotState bot in BotRegistry.All)
            {
                try
                {
                    if (enabled)
                    {
                        Install(bot);
                    }
                    else
                    {
                        Uninstall(bot);
                    }
                }
                catch (Exception e)
                {
                    PatchGuard.Report(enabled ? "BrainHost.Install" : "BrainHost.Uninstall", e, bot.Aircraft);
                }
            }
        }

        private static void Replace(Pilot pilot, Aircraft aircraft, AIPilotCombatModes from, AIPilotCombatModes to)
        {
            pilot.AICombatState = to;
            if (ReferenceEquals(pilot.currentState, from))
            {
                // LeaveState of `from` unsubscribes it, EnterState of `to` subscribes the interval and radar events.
                pilot.SwitchState(to);
            }
            else
            {
                // Not entered (e.g. taxiing): only the constructor's missile-warning subscription is live.
                DetachMissileAlert(from, aircraft);
            }
        }

        private static void DetachMissileAlert(AIPilotCombatModes state, Aircraft aircraft)
        {
            MissileWarning warning = aircraft.GetMissileWarningSystem();
            if (MissileAlertHandler == null || warning == null)
            {
                return;
            }
            var handler = (Action<MissileWarning.OnMissileWarning>)Delegate.CreateDelegate(
                typeof(Action<MissileWarning.OnMissileWarning>), state, MissileAlertHandler, false);
            if (handler != null)
            {
                warning.onMissileWarning -= handler;
            }
        }

        private static void ReplaceHelo(Pilot pilot, Aircraft aircraft, AIHeloCombatState from, AIHeloCombatState to)
        {
            pilot.AIHeloCombatState = to;
            if (ReferenceEquals(pilot.currentState, from))
            {
                pilot.SwitchState(to);
            }
            else
            {
                DetachHeloMissileAlert(from, aircraft);
            }
        }

        private static void DetachHeloMissileAlert(AIHeloCombatState state, Aircraft aircraft)
        {
            MissileWarning warning = aircraft.GetMissileWarningSystem();
            if (HeloMissileAlertHandler == null || warning == null)
            {
                return;
            }
            var handler = (Action<MissileWarning.OnMissileWarning>)Delegate.CreateDelegate(
                typeof(Action<MissileWarning.OnMissileWarning>), state, HeloMissileAlertHandler, false);
            if (handler != null)
            {
                warning.onMissileWarning -= handler;
            }
        }

        private static void Emit(BotState bot, string action, string detail)
        {
            var e = TraceEvent.Of(Subsystem.Hosting, TraceKind.Hosting);
            e.A = action;
            e.B = detail;
            TraceLog.Emit(ref e, bot);
        }
    }
}

using System;
using System.Reflection;
using HarmonyLib;

namespace Nucleus.AI.Tactics
{
    /// <summary>
    /// Phase 2.5. IL 0.34.6: <c>AIPilotCombatModes</c> subscribes <c>AICombat_OnMissileAlert</c> to <c>MissileWarning.onMissileWarning</c>
    /// in its constructor, but <c>LeaveState</c> unsubscribes it and <c>EnterState</c> never subscribes it again. The instance is reused
    /// (landing → takeoff → combat), so after the first exit <c>missileReactTime</c> is no longer set negative on an alert and the bot
    /// reacts to every later missile with no delay and a stale random error.
    /// </summary>
    internal static class MissileAlertFix
    {
        private static readonly MethodInfo Handler = AccessTools.Method(typeof(AIPilotCombatModes), "AICombat_OnMissileAlert");

        /// <summary>Backing field of <c>MissileWarning.onMissileWarning</c>; null when it could not be found. Also raises the launch cue.</summary>
        internal static readonly AccessTools.FieldRef<MissileWarning, Action<MissileWarning.OnMissileWarning>> EventField = BuildEventField();

        /// <summary>Subscribes the state's handler if it is missing. Returns true when it had to.</summary>
        public static bool EnsureSubscribed(AIPilotCombatModes state, Aircraft aircraft)
        {
            MissileWarning warning = aircraft.GetMissileWarningSystem();
            if (Handler == null || warning == null)
            {
                return false;
            }
            if (EventField != null)
            {
                Action<MissileWarning.OnMissileWarning> current = EventField(warning);
                if (current != null)
                {
                    foreach (Delegate d in current.GetInvocationList())
                    {
                        if (ReferenceEquals(d.Target, state) && d.Method == Handler)
                        {
                            return false;
                        }
                    }
                }
            }
            var handler = (Action<MissileWarning.OnMissileWarning>)Delegate.CreateDelegate(
                typeof(Action<MissileWarning.OnMissileWarning>), state, Handler, false);
            if (handler == null)
            {
                return false;
            }
            warning.onMissileWarning -= handler; // never twice, also when the backing field could not be read
            warning.onMissileWarning += handler;
            return EventField != null;
        }

        private static AccessTools.FieldRef<MissileWarning, Action<MissileWarning.OnMissileWarning>> BuildEventField()
        {
            try
            {
                FieldInfo field = AccessTools.Field(typeof(MissileWarning), "onMissileWarning");
                return field != null && field.FieldType == typeof(Action<MissileWarning.OnMissileWarning>)
                    ? AccessTools.FieldRefAccess<MissileWarning, Action<MissileWarning.OnMissileWarning>>(field)
                    : null;
            }
            catch
            {
                return null;
            }
        }
    }
}

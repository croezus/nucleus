using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// Phase 11 (community item 6): in Exclusive mode an aircraft the director launched and no longer needs goes home instead of
    /// patrolling. After <c>Director.Idle.GraceSeconds</c> with no assignment, no threat and no assigned wingman / lead it lands (vanilla
    /// landing state: the airframe returns to stock and its AI slot is free for the type the director needs next). Mission-placed AI
    /// aircraft are left alone. Called once a second from the vanilla <c>NoTarget</c> check and from the brain's task mode.
    /// </summary>
    internal static class IdleLanding
    {
        /// <summary>Checks further apart than this (the bot had a target, left the combat state) restart the idle time.</summary>
        private const double GapSeconds = 3.0;

        public static bool Due(BotState bot, double now)
        {
            if (!Eligible(bot))
            {
                bot.IdleSince = double.NaN;
                return false;
            }
            if (bot.UpgradeRtb)
            {
                if (double.IsNaN(bot.IdleSince))
                {
                    bot.IdleSince = now;
                }
                bot.IdleCheckAt = now;
                return true;
            }
            if (double.IsNaN(bot.IdleSince) || now - bot.IdleCheckAt > GapSeconds)
            {
                bot.IdleSince = now;
            }
            bot.IdleCheckAt = now;
            return now - bot.IdleSince >= DirectorConfig.IdleGraceSeconds.Value;
        }

        /// <summary>The lasting conditions (settings, who launched it): false = this aircraft is never sent home from here (N-26).</summary>
        public static bool CanLand(BotState bot)
        {
            if (!DirectorConfig.ExclusiveSorties || !DirectorConfig.LandIdle.Value || !bot.IsDirectorCombatant)
            {
                return false;
            }
            Aircraft aircraft = bot.Aircraft;
            bool allowPlane = SortieFactory.Directed(bot.Id)
                || (DirectorConfig.LandMissionPlaced != null && DirectorConfig.LandMissionPlaced.Value);
            return aircraft != null && allowPlane && FactionDirector.StateOf(aircraft.NetworkHQ) != null;
        }

        private static bool Eligible(BotState bot)
        {
            if (bot.Assignment != null || !CanLand(bot))
            {
                return false;
            }
            if (bot.Tactics.Threats.Count > 0 || (!bot.UpgradeRtb && bot.HasOpportunity(Time.timeSinceLevelLoad)))
            {
                return false;
            }
            BotState partner = bot.Element != null ? bot.Element.Partner : null;
            return partner == null || partner.Assignment == null;
        }

        /// <summary>Traced once per landing decision.</summary>
        public static void Trace(BotState bot, double now, Airbase airbase)
        {
            if (bot.IdleLandTraced)
            {
                return;
            }
            bot.IdleLandTraced = true;
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.IdleLand);
            e.A = "land";
            e.B = bot.Type;
            e.F0 = (float)(now - bot.IdleSince);
            e.F1 = bot.Aircraft != null ? bot.Aircraft.GetFuelLevel() : 0f;
            e.F2 = airbase != null && airbase.center != null && bot.Aircraft != null
                ? Vector3.Distance(airbase.center.position, bot.Aircraft.transform.position) : -1f;
            TraceLog.Emit(ref e, bot);
        }
    }
}

using System.Collections.Generic;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Assist;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Assist
{
    /// <summary>
    /// Bot cheat (<c>Assist.SpoofDelete</c>, the F4 "spoofed missile is destroyed" rule): a missile the bot knows, fired at it,
    /// whose range to the bot has kept opening for a skill-scaled time (<c>PilotSkill.SpoofSeconds</c>) is detonated on the server.
    /// IL 0.34.6: missiles are simulated on the server (<c>Missile.StartMissile</c>: <c>SetLocalSim(Server.Active)</c>), and
    /// <c>Missile.Detonate</c> sets the synced <c>disabled</c> and sends <c>RpcDetonate</c> to every client, then destroys the
    /// object after 2 s: the same path as a proximity miss, so clients (vanilla or modded) see a normal detonation.
    /// </summary>
    internal static class SpoofKill
    {
        private const float TickSeconds = 0.25f;
        private const string What = "spoof";

        private static readonly SpoofTracker Tracker = new SpoofTracker();
        private static readonly List<Missile> Doomed = new List<Missile>();
        private static float _next;

        public static void Reset()
        {
            Tracker.Clear();
            Doomed.Clear();
            _next = 0f;
        }

        public static void Tick()
        {
            if (!AssistConfig.SpoofDeleteOn || !Session.Started || !Net.NetRole.IsServer)
            {
                return;
            }
            float now = Time.timeSinceLevelLoad;
            if (now < _next)
            {
                return;
            }
            _next = now + TickSeconds;
            float minSeconds = AssistConfig.SpoofMinSeconds.Value;
            float minFlight = AssistConfig.SpoofMinFlightSeconds.Value;
            Tracker.BeginTick();
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int b = 0; b < bots.Count; b++)
            {
                BotState bot = bots[b];
                Aircraft aircraft = bot.Aircraft;
                if ((object)aircraft == null || aircraft == null || aircraft.disabled)
                {
                    continue;
                }
                MissileWarning warning = aircraft.GetMissileWarningSystem();
                List<Missile> known = warning != null ? warning.knownMissiles : null;
                if (known == null || known.Count == 0)
                {
                    continue;
                }
                uint self = aircraft.persistentID.Id;
                float need = SpoofTracker.Needed(bot.Tactics.Skill, minSeconds);
                for (int i = 0; i < known.Count; i++)
                {
                    Missile missile = known[i];
                    if ((object)missile == null || missile == null || missile.disabled || missile.targetID.Id != self)
                    {
                        continue;
                    }
                    float range = Vector3.Distance(missile.transform.position, aircraft.transform.position);
                    double open = Tracker.Sample(missile.persistentID.Id, range, now);
                    if (open >= need && missile.timeSinceSpawn >= minFlight)
                    {
                        Doomed.Add(missile);
                        Trace(bot, missile, range, (float)open, need);
                    }
                }
            }
            Tracker.EndTick();

            // Detonate outside the loop: Detonate fires offMissileWarning, which edits knownMissiles.
            for (int i = 0; i < Doomed.Count; i++)
            {
                Missile missile = Doomed[i];
                if ((object)missile != null && missile != null && !missile.disabled)
                {
                    Tracker.Forget(missile.persistentID.Id);
                    missile.Detonate(Vector3.up, hitArmor: false, hitTerrain: false);
                }
            }
            Doomed.Clear();
        }

        private static void Trace(BotState bot, Missile missile, float range, float open, float need)
        {
            var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.Assist);
            e.A = What;
            e.B = missile.unitName ?? "";
            e.I0 = missile.persistentID.Id;
            e.I1 = (object)missile.owner != null && missile.owner != null ? missile.owner.persistentID.Id : 0u;
            e.F0 = range;
            e.F1 = open;
            e.F2 = need;
            e.F3 = missile.timeSinceSpawn;
            TraceLog.Emit(ref e, bot);
            ModLog.Debug(Subsystem.Tactics, bot.Label + " assist spoof: missile " + missile.persistentID.Id + " destroyed at "
                + range.ToString("0") + " m after opening " + open.ToString("0.0") + " s (need " + need.ToString("0.0") + " s)");
        }
    }
}

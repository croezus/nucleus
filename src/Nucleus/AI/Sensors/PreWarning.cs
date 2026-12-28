using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.AI.Brain;
using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Sensors
{
    /// <summary>
    /// Missile cues before the vanilla warning for brain bots of the configured level (0.14.0, community request). Both are what a
    /// player has on screen (IL 0.34.6):
    /// <list type="bullet">
    /// <item>pitbull: an ARH seeker in terminal mode pings its target every 0.5 s (<c>ARHSeeker.GetRadarReturn</c> → <c>RpcGetRadarWarning</c>
    /// with the missile as the emitter); the player's RWR plays the warning sound and the tac screen shows the ping. Vanilla AI drops it
    /// (<c>detected</c> is false for a missile);</item>
    /// <item>datalink: an enemy missile in the faction's tracking database is drawn on the player's map and HUD; a pilot whose own
    /// position its flight path points at (<see cref="ThreatGeometry"/>) treats it as a shot at him.</item>
    /// </list>
    /// A cue moves the missile from <c>MissileWarning.unknownMissiles</c> to <c>knownMissiles</c> and raises <c>onMissileWarning</c>, so the
    /// existing defence (skill reaction delay, defeat, flares) runs unchanged. Only missiles already locked on the bot are promoted: the
    /// game keeps an unrelated missile out of that list, so a missile aimed at a wingman never starts this pilot's defence.
    /// </summary>
    internal static class PreWarning
    {
        private static readonly AccessTools.FieldRef<MissileWarning, List<Missile>> UnknownRef = Build();
        private static readonly Dictionary<uint, int> ViaById = new Dictionary<uint, int>();

        public const int ViaSeeker = 0;
        public const int ViaPitbull = 3;
        public const int ViaDatalink = 4;

        private const string Pitbull = "pitbull";
        private const string Datalink = "datalink";

        public static void ResetScene()
        {
            ViaById.Clear();
        }

        /// <summary>How a missile became known when one of these cues promoted it (else -1).</summary>
        public static int Via(uint missileId) => ViaById.TryGetValue(missileId, out int via) ? via : -1;

        /// <summary>RWR event whose emitter is a missile (from the bot's <c>AICombat_OnRadarWarning</c>).</summary>
        public static void OnPitbull(BotState bot, Missile missile)
        {
            if (!BrainConfig.On || missile == null || missile.disabled
                || missile.seekerMode == Missile.SeekerMode.passive)
            {
                return;
            }
            Aircraft a = bot.Aircraft;
            float range = Vector3.Distance(missile.transform.position, a.transform.position);
            Vector3 v = missile.rb != null ? missile.rb.linearVelocity : missile.transform.forward;
            Promote(bot, missile, ViaPitbull, Pitbull, range, float.NaN, Vector3.Angle(v, a.transform.position - missile.transform.position));
        }

        private const float ScanIntervalSeconds = 0.5f;

        /// <summary>Server-side 2 Hz scan for hosted brain bots: enemy missiles on the faction datalink whose path points at this pilot.</summary>
        public static void ScanDatalink(BrainContext c)
        {
            if (c == null)
            {
                return;
            }
            ScanDatalinkForBot(c.Bot, c.Now);
        }

        /// <summary>
        /// Server-side only (2 Hz throttled per bot): scans <c>MissileWarning.unknownMissiles</c> for any AI aircraft in
        /// <see cref="BotRegistry"/> (fighters, helos, Tarantula, Mercator) and promotes missiles already visible on the
        /// faction's datalink (<c>FactionHQ.trackingDatabase</c>) whose 3D or 2D horizontal path threatens this aircraft
        /// within <c>DatalinkHorizonSeconds</c> (~10–12 s). Never touches player aircraft or client-side state.
        /// </summary>
        public static void ScanDatalinkForBot(BotState bot, float now)
        {
            if (bot == null || !BrainConfig.OnFeature(BrainConfig.MissileDefeat) || UnknownRef == null)
            {
                return;
            }
            if (bot.NextDatalinkScanAt <= 0f)
            {
                // Stagger 2 Hz scans across ~25 physics frames by bot ID so 40+ active bots do not burst in the same FixedUpdate.
                bot.NextDatalinkScanAt = now + (bot.Id % 25u) * 0.02f;
                if (now < bot.NextDatalinkScanAt)
                {
                    return;
                }
            }
            if (now < bot.NextDatalinkScanAt)
            {
                return;
            }
            bot.NextDatalinkScanAt = now + ScanIntervalSeconds;

            Aircraft aircraft = bot.Aircraft;
            if ((object)aircraft == null || aircraft == null || aircraft.disabled || !aircraft.IsServer || aircraft.Player != null)
            {
                return;
            }
            FactionHQ hq = aircraft.NetworkHQ;
            if (hq == null)
            {
                return;
            }
            MissileWarning warning = aircraft.GetMissileWarningSystem();
            if (warning == null)
            {
                return;
            }
            List<Missile> unknown = UnknownRef(warning);
            if (unknown == null || unknown.Count == 0)
            {
                return;
            }
            Vec3 selfPos = BrainContext.V(aircraft.GlobalPosition());
            Vec3 selfVel = aircraft.rb != null
                ? BrainContext.V(aircraft.rb.linearVelocity)
                : BrainContext.V(aircraft.transform.forward) * aircraft.speed;
            MissileThreatTuning t = BrainConfig.DatalinkTuning;
            for (int i = unknown.Count - 1; i >= 0; i--)
            {
                Missile m = unknown[i];
                if (m == null || m.disabled || m.targetID != aircraft.persistentID || hq.GetTrackingData(m.persistentID) == null)
                {
                    continue; // not on our datalink (a player would not see it on the map either)
                }
                Vec3 mp = BrainContext.V(m.GlobalPosition());
                Vec3 mv = m.rb != null ? BrainContext.V(m.rb.linearVelocity) : BrainContext.V(m.transform.forward) * m.speed;
                if (!ThreatGeometry.IsThreat(mp, mv, selfPos, selfVel, in t, out float tgo))
                {
                    continue;
                }
                Promote(bot, m, ViaDatalink, Datalink, Vec3.Distance(mp, selfPos), tgo, Vec3.Angle(mv, selfPos - mp));
            }
        }

        private static void Promote(BotState bot, Missile m, int via, string viaName, float range, float tgo, float off)
        {
            Aircraft a = bot.Aircraft;
            MissileWarning warning = a.GetMissileWarningSystem();
            AccessTools.FieldRef<MissileWarning, Action<MissileWarning.OnMissileWarning>> eventField = MissileAlertFix.EventField;
            if (warning == null || eventField == null || UnknownRef == null || m.targetID != a.persistentID)
            {
                return;
            }
            List<Missile> unknown = UnknownRef(warning);
            if (unknown == null || warning.knownMissiles.Contains(m) || !unknown.Remove(m))
            {
                return; // already known, or not locked on us (yet)
            }
            warning.knownMissiles.Add(m);
            uint id = m.persistentID.Id;
            ViaById[id] = via;
            var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.MissileCue);
            e.A = viaName;
            e.B = m.GetSeekerType() ?? "?";
            e.I0 = id;
            e.I1 = m.owner != null ? m.owner.persistentID.Id : 0;
            e.F0 = range;
            e.F1 = tgo;
            e.F2 = off;
            TraceLog.Emit(ref e, bot);
            eventField(warning)?.Invoke(new MissileWarning.OnMissileWarning { missile = m });
        }

        private static AccessTools.FieldRef<MissileWarning, List<Missile>> Build()
        {
            try
            {
                return AccessTools.Field(typeof(MissileWarning), "unknownMissiles") != null
                    ? AccessTools.FieldRefAccess<MissileWarning, List<Missile>>("unknownMissiles")
                    : null;
            }
            catch
            {
                return null;
            }
        }
    }
}

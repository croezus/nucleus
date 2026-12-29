using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Nucleus.AI.Sensors;
using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>Per-missile state tracked on <see cref="BotState"/> while holding radar silent against an ARAD.</summary>
    internal sealed class AradTrack
    {
        public Missile Missile;
        public uint Id;
        public float SilencedAt;
        public float LastHomingAt;
        public float OpeningSince = float.NaN;
    }

    /// <summary>
    /// Centralized, server-safe radar activation and EMCON silence coordinator for all AI aircraft
    /// (fighters, AWACS, bombers, helicopters, transports). Coordinates independent silence reasons
    /// (<see cref="RadarSilenceReason"/>: <c>Stratobomb</c>, <c>AuxPower</c>, <c>AradEmcon</c>, <c>StealthEmcon</c>, <c>Ground</c>) so subsystems
    /// never fight over <c>aircraft.radar.activated</c>, with <c>AradEmcon</c> holding highest survival priority.
    /// </summary>
    internal static class RadarControl
    {
        internal const string AradSeeker = "ARAD";

        /// <summary>Error up to which a surface target counts as located, m (vanilla's own limit for an attack).</summary>
        private const float SurfaceTrackMeters = 100f;

        private static readonly MethodInfo RpcToggleRadarMethod =
            AccessTools.Method(typeof(Aircraft), "RpcToggleRadar", new[] { typeof(bool) });

        /// <summary>True when this bot's radar is currently silenced due to an incoming ARAD threat.</summary>
        public static bool IsSilencedForArad(BotState bot)
        {
            return bot != null && (bot.RadarSilenceMask & RadarSilenceReason.AradEmcon) != 0;
        }

        /// <summary>True when any subsystem is currently holding this bot's radar silent, or CNO-EVIL does (CE3).</summary>
        public static bool IsSilenced(BotState bot)
        {
            return bot != null && (bot.RadarSilenceMask != RadarSilenceReason.None || CnoEvilCompat.HoldsRadarOff(bot.Aircraft));
        }

        /// <summary>
        /// Updates one silence reason bit on <paramref name="bot"/> and toggles <c>aircraft.radar</c> via server-safe
        /// <c>RpcToggleRadar(bool)</c>. Radar turns OFF as soon as any reason bit is set, and turns back ON only when
        /// transitioning from silenced to <see cref="RadarSilenceReason.None"/>.
        /// </summary>
        public static bool SetSilence(BotState bot, RadarSilenceReason reason, bool silenced)
        {
            if (bot == null || reason == RadarSilenceReason.None)
            {
                return false;
            }
            Aircraft a = bot.Aircraft;
            if ((object)a == null || a == null || a.disabled || !a.IsServer || a.Player != null || a.radar == null)
            {
                if (!silenced)
                {
                    bot.RadarSilenceMask &= ~reason;
                }
                return false;
            }

            RadarSilenceReason prev = bot.RadarSilenceMask;
            if (silenced)
            {
                bot.RadarSilenceMask = prev | reason;
                if (a.radar.activated)
                {
                    SetRadarActive(a, false);
                    return true;
                }
                return false;
            }

            bot.RadarSilenceMask = prev & ~reason;
            if (prev != RadarSilenceReason.None && bot.RadarSilenceMask == RadarSilenceReason.None && !a.radar.activated
                && !CnoEvilCompat.HoldsRadarOff(a))
            {
                SetRadarActive(a, true);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Server-safe radar toggle for AI aircraft. Never calls <c>Aircraft.CmdToggleRadar()</c>, which is a
        /// client-authority Mirage <c>[ServerRpc]</c> that throws <c>InvalidOperationException</c> on AI units.
        /// Invokes the private <c>[ClientRpc] RpcToggleRadar(bool)</c> on the server (matching vanilla's own
        /// <c>UserCode_CmdToggleRadar</c>) so both server and observers stay synchronized.
        /// </summary>
        internal static void SetRadarActive(Aircraft a, bool active)
        {
            if ((object)a == null || a == null || a.radar == null || a.Player != null)
            {
                return;
            }
            try
            {
                if (a.IsServer && RpcToggleRadarMethod != null)
                {
                    RpcToggleRadarMethod.Invoke(a, new object[] { active });
                    a.radar.activated = active; // the RPC runs here only with a local client (a host), not on a server without one
                }
                else
                {
                    a.radar.activated = active;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("RadarControl.SetRadarActive", e, a);
                a.radar.activated = active;
            }
        }

        /// <summary>
        /// Clears ARAD EMCON tracking and releases the <see cref="RadarSilenceReason.AradEmcon"/> bit
        /// (the brain gives the bot up, or the feature is switched off).
        /// </summary>
        public static void ResetAradEmcon(BotState bot)
        {
            if (bot == null)
            {
                return;
            }
            bot.AradTracks?.Clear();
            bot.AradPendingNotice?.Clear();
            SetSilence(bot, RadarSilenceReason.AradEmcon, false);
        }

        /// <summary>
        /// Per FixedUpdate for every bot, whatever flies it (tracker #17). Keeps the radar off on the ground
        /// (<see cref="GroundEmconPlanner"/>), watches for ARADs in the takeoff, landing and taxi states, which have no brain of their
        /// own, and goes on with a silence that began in the state before.
        /// </summary>
        public static void TickGround(BotState bot, PilotBaseState state, float now)
        {
            Aircraft a = bot.Aircraft;
            if ((object)a == null || a == null || a.disabled || !a.IsServer || a.Player != null || a.radar == null)
            {
                return;
            }
            GroundPhase phase = PhaseOf(state);
            if (phase == GroundPhase.Taxi || phase == GroundPhase.Runway)
            {
                PreWarning.ScanDatalinkForBot(bot, now);
                TickAradEmcon(bot, now);
            }
            else if (IsSilencedForArad(bot))
            {
                TickAradEmcon(bot, now);
            }

            bool was = (bot.RadarSilenceMask & RadarSilenceReason.Ground) != 0;
            bool silent = BrainConfig.OnFeature(BrainConfig.GroundRadarOff) && GroundEmconPlanner.WantsSilence(phase, a.radarAlt, was);
            if (!silent && !was)
            {
                return;
            }
            SetSilence(bot, RadarSilenceReason.Ground, silent); // also while it stays silent: a radar attached later comes switched on
            if (silent != was)
            {
                EmitTrace(bot, silent ? "ground_radar_off" : "ground_radar_on", 0, a.radarAlt, 0f);
            }
        }

        private static GroundPhase PhaseOf(PilotBaseState state)
        {
            switch (state)
            {
                case null:
                case PilotParkedState _:
                    return GroundPhase.Parked;
                case AIPilotTaxiState _:
                    return GroundPhase.Taxi;
                case AIPilotTakeoffState _:
                case AIPilotLandingState _:
                case AIHeloTakeoffState _:
                case AIHeloLandingState _:
                case Hosting.FieldRearmState _:
                case Hosting.FieldStolState _:
                    return GroundPhase.Runway;
                default:
                    return GroundPhase.Flying;
            }
        }

        /// <summary>
        /// Per-FixedUpdate ARAD EMCON monitor for any AI aircraft (fixed-wing brain, helos, transports).
        /// Strictly obeys fog-of-war: reacts only to ARADs already promoted into <c>Tactics.Threats</c> or
        /// <c>MissileWarning.knownMissiles</c> (via datalink <c>PreWarning</c> or &lt; 5 km visual warning)
        /// after the pilot's skill reaction delay.
        /// </summary>
        public static void TickAradEmcon(BotState bot, float now)
        {
            if (bot == null)
            {
                return;
            }
            Aircraft a = bot.Aircraft;
            if ((object)a == null || a == null || a.disabled || !a.IsServer || a.Player != null || a.radar == null)
            {
                return;
            }
            if (CnoEvilCompat.Active && bot.RadarSilenceMask != RadarSilenceReason.None && a.radar.activated)
            {
                SetRadarActive(a, false); // CE3: CNO-EVIL switched it on after an ARAD while another reason still holds
                EmitTrace(bot, "cno_radar_off", 0, a.radarAlt, 0f);
            }
            if (!BrainConfig.OnFeature(BrainConfig.AradEmcon) || CnoEvilCompat.OwnsArmSilence)
            {
                if (IsSilencedForArad(bot) || (bot.AradTracks != null && bot.AradTracks.Count > 0))
                {
                    ResetAradEmcon(bot);
                }
                return;
            }

            List<AradTrack> tracks = bot.AradTracks;
            List<MissileThreat> threats = bot.Tactics.Threats;
            MissileWarning mw = a.GetMissileWarningSystem();
            List<Missile> known = mw != null ? mw.knownMissiles : null;

            bool hasTracks = tracks != null && tracks.Count > 0;
            bool hasThreats = threats != null && threats.Count > 0;
            bool hasKnown = known != null && known.Count > 0;
            if (!hasTracks && !hasThreats && !hasKnown)
            {
                if (bot.AradPendingNotice != null && bot.AradPendingNotice.Count > 0)
                {
                    bot.AradPendingNotice.Clear();
                }
                if (IsSilencedForArad(bot))
                {
                    SetSilence(bot, RadarSilenceReason.AradEmcon, false);
                }
                return;
            }

            PersistentID me = a.persistentID;
            Vector3 selfPos = a.transform.position;
            Vector3 selfVel = a.rb != null ? a.rb.linearVelocity : Vector3.zero;

            // 1. Detect noticed ARADs targeting this aircraft.
            if (hasThreats)
            {
                for (int i = 0; i < threats.Count; i++)
                {
                    MissileThreat t = threats[i];
                    if (t.Seeker != AradSeeker || float.IsNaN(t.NoticeAt) || now < t.NoticeAt)
                    {
                        continue;
                    }
                    Missile m = t.Missile;
                    if ((object)m == null || m == null || m.disabled || m.targetID != me)
                    {
                        continue;
                    }
                    EngageAradEmcon(bot, a, m, selfPos, selfVel, now);
                }
            }
            else if (hasKnown)
            {
                // Non-brain aircraft (helos, transports): scan knownMissiles with skill reaction delay.
                for (int i = 0; i < known.Count; i++)
                {
                    Missile m = known[i];
                    if ((object)m == null || m == null || m.disabled || m.targetID != me || m.GetSeekerType() != AradSeeker)
                    {
                        continue;
                    }
                    uint mid = m.persistentID.Id;
                    if (bot.AradPendingNotice == null)
                    {
                        bot.AradPendingNotice = new Dictionary<uint, float>(4);
                    }
                    if (!bot.AradPendingNotice.TryGetValue(mid, out float noticeAt))
                    {
                        float skill = bot.Tactics.Skill;
                        bool preWarned = Sensors.PreWarning.Via(mid) >= 0;
                        float radarDelay = preWarned && skill >= 0.5f ? 0f : PilotSkill.RadarNoticeSeconds.At(skill);
                        noticeAt = now + TacticsConfig.ReactionFloor.Value + radarDelay;
                        bot.AradPendingNotice[mid] = noticeAt;
                    }
                    if (now >= noticeAt)
                    {
                        EngageAradEmcon(bot, a, m, selfPos, selfVel, now);
                    }
                }
            }

            // 2. Evaluate tracked ARADs and release EMCON once all are dead, retargeted, or safely past.
            tracks = bot.AradTracks;
            if (tracks == null || tracks.Count == 0)
            {
                return;
            }

            float minHold = BrainConfig.AradEmconMinHoldSeconds != null
                ? BrainConfig.AradEmconMinHoldSeconds.Value
                : AradEmconPlanner.DefaultMinHoldSeconds;
            float maxHold = BrainConfig.AradEmconMaxHoldSeconds != null
                ? BrainConfig.AradEmconMaxHoldSeconds.Value
                : AradEmconPlanner.DefaultMaxHoldSeconds;

            uint lastClearedId = 0;
            float longestHold = 0f;

            for (int i = tracks.Count - 1; i >= 0; i--)
            {
                AradTrack tr = tracks[i];
                Missile m = tr.Missile;
                bool dead = (object)m == null || m == null || m.disabled;

                AradTrackSample sample = default;
                sample.Disabled = dead;
                sample.ElapsedSeconds = now - tr.LastHomingAt;

                if (!dead)
                {
                    sample.TargetingSelf = m.targetID == me;
                    sample.RetargetedOther = m.targetID.IsValid && m.targetID != me;
                    if (sample.TargetingSelf)
                    {
                        tr.LastHomingAt = now;
                        tr.OpeningSince = float.NaN;
                        sample.ElapsedSeconds = 0f;
                    }
                    else
                    {
                        Vector3 toMe = selfPos - m.transform.position;
                        float dist = toMe.magnitude;
                        Vector3 mv = m.rb != null ? m.rb.linearVelocity : m.transform.forward * m.speed;
                        Vector3 dirToMe = dist > 1f ? toMe / dist : Vector3.forward;
                        float closure = Vector3.Dot(dirToMe, mv - selfVel);
                        if (closure < AradEmconPlanner.OpeningClosureThreshold)
                        {
                            if (float.IsNaN(tr.OpeningSince))
                            {
                                tr.OpeningSince = now;
                            }
                        }
                        else
                        {
                            tr.OpeningSince = float.NaN;
                        }
                        sample.DistanceMeters = dist;
                        sample.ClosureMps = closure;
                        sample.OpeningSeconds = float.IsNaN(tr.OpeningSince) ? 0f : now - tr.OpeningSince;
                        sample.OffAxisDeg = mv.sqrMagnitude > 25f ? Vector3.Angle(mv, dirToMe) : 0f;
                    }
                }

                if (AradEmconPlanner.ShouldClearTrack(in sample, minHold, maxHold))
                {
                    lastClearedId = tr.Id;
                    float held = now - tr.SilencedAt;
                    if (held > longestHold)
                    {
                        longestHold = held;
                    }
                    bot.AradPendingNotice?.Remove(tr.Id);
                    tracks.RemoveAt(i);
                }
            }

            if (tracks.Count == 0 && IsSilencedForArad(bot))
            {
                SetSilence(bot, RadarSilenceReason.AradEmcon, false);
                EmitTrace(bot, "arad_radar_on", lastClearedId, longestHold, 0f);
            }
        }

        private static void EngageAradEmcon(BotState bot, Aircraft a, Missile m, Vector3 selfPos, Vector3 selfVel, float now)
        {
            if (bot.AradTracks == null)
            {
                bot.AradTracks = new List<AradTrack>(4);
            }
            uint id = m.persistentID.Id;
            for (int i = 0; i < bot.AradTracks.Count; i++)
            {
                if (bot.AradTracks[i].Id == id)
                {
                    bot.AradTracks[i].LastHomingAt = now;
                    bot.AradTracks[i].OpeningSince = float.NaN;
                    if (!IsSilencedForArad(bot))
                    {
                        SetSilence(bot, RadarSilenceReason.AradEmcon, true);
                    }
                    return;
                }
            }

            Vector3 toMe = selfPos - m.transform.position;
            float dist = toMe.magnitude;
            Vector3 mv = m.rb != null ? m.rb.linearVelocity : m.transform.forward * m.speed;
            float closure = dist > 1f ? Vector3.Dot(toMe / dist, mv - selfVel) : 0f;
            float tti = DefencePlanner.TimeToImpact(dist, closure);

            bot.AradTracks.Add(new AradTrack
            {
                Missile = m,
                Id = id,
                SilencedAt = now,
                LastHomingAt = now,
                OpeningSince = float.NaN,
            });

            bool wasAlreadyAradSilenced = IsSilencedForArad(bot);
            SetSilence(bot, RadarSilenceReason.AradEmcon, true);

            // Brief off-axis weave for brain aircraft so a close inertial-drifting ARAD misses cleanly.
            if (bot.Brain.Active && AradEmconPlanner.ShouldHoldCoastEvade(dist, tti))
            {
                float holdUntil = now + AradEmconPlanner.CoastEvadeHoldSeconds;
                if (holdUntil > bot.Brain.DefeatHoldUntil)
                {
                    bot.Brain.DefeatHoldUntil = holdUntil;
                }
            }

            if (!wasAlreadyAradSilenced)
            {
                EmitTrace(bot, "arad_radar_off", id, dist, tti);
            }
        }

        /// <summary>Ends the stealth radar silence (the brain gives the bot up, or the feature is switched off).</summary>
        public static void ResetStealthEmcon(BotState bot)
        {
            if (bot == null)
            {
                return;
            }
            bot.StealthEmcon = StealthEmconState.New;
            SetSilence(bot, RadarSilenceReason.StealthEmcon, false);
        }

        /// <summary>
        /// The bot flies radar-off and another friendly sensor sees this contact now: the datalink gives its position, speed and heading,
        /// so its last own look must not be used instead.
        /// </summary>
        public static bool DatalinkHolds(BrainContext c, uint contactId)
        {
            return c.Bot.StealthEmcon.Silent
                && DatalinkCoverage.CoveredByOther(c.Hq, contactId, c.Aircraft.persistentID.Id, c.Now);
        }

        /// <summary>Stealth planes only: radar off while it is not needed (<see cref="StealthEmconPlanner"/>), checked twice a second.</summary>
        public static void TickStealthEmcon(BrainContext c)
        {
            BotState bot = c.Bot;
            if (c.Now < bot.StealthEmcon.NextCheckAt)
            {
                return;
            }
            bot.StealthEmcon.NextCheckAt = c.Now + StealthEmconPlanner.CheckInterval;
            Aircraft a = c.Aircraft;
            if (!a.IsServer || a.Player != null || a.radar == null)
            {
                return;
            }
            if (!BrainConfig.OnFeature(BrainConfig.StealthRadarSilence))
            {
                if (bot.StealthEmcon.Silent)
                {
                    ResetStealthEmcon(bot);
                }
                return;
            }
            float stealthMax = DirectorConfig.LoadoutStealthRcsThreshold != null
                ? DirectorConfig.LoadoutStealthRcsThreshold.Value
                : SortieChoice.StealthRcsMax;
            var s = new StealthEmconInput { Stealth = SortieChoice.IsStealthRcs(a.RCS, stealthMax) };
            uint targetId = 0;
            if (s.Stealth)
            {
                Assignment task = bot.Assignment;
                s.Support = AwacsLoiterControl.IsAwacs(bot)
                    || (task != null ? task.Role == MissionType.Soj : bot.SubClass == AircraftSubClass.EwSoj);
                s.CloseFight = BrainLoop.IsDogfight(c.B.Mode);
                s.LaserHold = c.Now < c.B.Aux.LaserRadarHoldUntil;
                s.OwnMissileNeedsRadar = OwnMissileNeedsRadar(c);
                Unit target = EmconTarget(c);
                if (target != null)
                {
                    targetId = target.persistentID.Id;
                    s.AirTarget = target is Aircraft || target is Missile;
                    s.SurfaceTarget = !s.AirTarget;
                    s.AirCovered = s.AirTarget && DatalinkCoverage.CoveredByOther(c.Hq, targetId, a.persistentID.Id, c.Now);
                    // An aircraft radar gets no return from surface units; only a radar that is also the visual detector can find one.
                    s.SurfaceNeedsRadar = s.SurfaceTarget && a.radar.GetVisualRange() > 0f
                        && (c.Hq == null || !c.Hq.IsTargetPositionAccurate(target, SurfaceTrackMeters));
                }
            }
            float minOn = BrainConfig.StealthRadarMinOnSeconds != null
                ? BrainConfig.StealthRadarMinOnSeconds.Value
                : StealthEmconPlanner.DefaultMinOnSeconds;
            if (!StealthEmconPlanner.Step(ref bot.StealthEmcon, in s, c.Now, minOn, out string reason))
            {
                return;
            }
            bool silent = bot.StealthEmcon.Silent;
            SetSilence(bot, RadarSilenceReason.StealthEmcon, silent);
            EmitTrace(bot, silent ? "emcon_radar_off" : "emcon_radar_on", targetId, 0f, 0f, reason);
        }

        /// <summary>What the bot fights, attacks or flies to: its air target, vanilla's target, then the target of its task or opportunity.</summary>
        private static Unit EmconTarget(BrainContext c)
        {
            Unit target = c.B.Target;
            if (target != null && !target.disabled)
            {
                return target;
            }
            if (c.B.ShouldRtb)
            {
                return null;
            }
            target = BrainAccess.GetTarget(c.State);
            if (target != null && !target.disabled)
            {
                return target;
            }
            Assignment task = c.Bot.Assignment;
            uint id = 0;
            if (task != null)
            {
                if (task.Role == MissionType.Strike || task.Role == MissionType.Sead || task.Role == MissionType.Intercept)
                {
                    id = task.TargetId;
                }
            }
            else if (c.Bot.HasOpportunity(c.Now))
            {
                id = c.Bot.OpportunityTargetId;
            }
            return id != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out target) && target != null && !target.disabled
                ? target
                : null;
        }

        /// <summary>An own missile rides our radar (SARH), or flies on a faction track that only our radar feeds (ARH before pitbull).</summary>
        private static bool OwnMissileNeedsRadar(BrainContext c)
        {
            List<Missile> own = c.Bot.Tactics.OwnMissiles;
            for (int i = 0; i < own.Count; i++)
            {
                Missile m = own[i];
                if (m == null || m.disabled || !m.targetID.IsValid)
                {
                    continue;
                }
                string seeker = m.GetSeekerType();
                if (LauncherLock.Holds(seeker, (byte)m.seekerMode)
                    && (seeker == "SARH" || !DatalinkCoverage.CoveredByOther(c.Hq, m.targetID.Id, c.Aircraft.persistentID.Id, c.Now)))
                {
                    return true;
                }
            }
            return false;
        }

        private static void EmitTrace(BotState bot, string action, uint missileId, float f0, float f1, string reason = null)
        {
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainAux);
            e.A = action;
            e.B = reason;
            e.I0 = missileId;
            e.F0 = f0;
            e.F1 = f1;
            TraceLog.Emit(ref e, bot);
        }
    }
}

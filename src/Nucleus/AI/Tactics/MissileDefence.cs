using System.Collections.Generic;
using Nucleus.AI.Vanilla;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Tactics
{
    /// <summary>
    /// Phase 2.2–2.3: missile defence by skill, built on how Nuclear Option missiles actually work (IL 0.34.6, docs/vanilla-ai-map.md).
    /// <list type="bullet">
    /// <item>Reaction: the vanilla 1–4 s delay (<c>missileReactTime</c>) is replaced by a per-missile notice time —
    /// radar missiles heard on the RWR after a skill delay, IR missiles only once inside the pilot's lookout.</item>
    /// <item>Radar missile (replaces vanilla <c>EvadeModeRadar</c>): a true beam (perpendicular to the line of sight), a dive only under a
    /// look-down missile, the radar jammer in a skill window before impact, drag only against a burnt-out slow missile, and a last-ditch
    /// break perpendicular to the missile's flight path.</item>
    /// <item>IR missile: flares at a skill interval; skilled pilots cut the throttle and beam the missile (each flare counts up to twice,
    /// the decoy threshold is lowest on the beam), then break at the end.</item>
    /// <item>Pre-emptive flares when a seen enemy aircraft is close with its nose on us (an IR missile launched with a flare near us
    /// may pick the flare as its target).</item>
    /// </list>
    /// The bot never learns about a missile earlier than vanilla: the input is still <c>MissileWarning.knownMissiles</c>.
    /// 0.16.0: the vanilla-pilot evade methods (the gate on <c>missileReactTime</c>, the radar / IR evade replacements) are shelved; what
    /// stays is the threat bookkeeping the brain's <c>DefeatMode</c> flies on (notice times, threats, last-ditch direction, pre-emptive
    /// flares, the trace records).
    /// </summary>
    internal static class MissileDefence
    {
        private const string Noticed = "noticed";
        private const string Unseen = "unseen";
        private const string SeenLate = "seen";
        private const string Best = "best";
        private const string Error = "error";
        private const string Flares = "flares";
        private const string FlaresBeam = "flares+beam";
        private const string LastDitchName = "last_ditch";
        private const string IrSeeker = "IR";
        private const string OutcomeGone = "gone";
        private const string OutcomeDetonated = "detonated";
        private const string OutcomeLostLock = "lost_lock";
        private const string OutcomeDropped = "dropped";
        private const string OutcomeOwnerOut = "owner_out";
        private const float FlarePulseSeconds = 0.1f;

        /// <summary>Vanilla <c>EvadeModeRadar</c>: countermeasures within 8 s of impact while within 20° of the beam (used with ECM off).</summary>
        private const float VanillaCmSeconds = 8f;
        private const float VanillaCmBeamAngle = 20f;

        // ---------------------------------------------------------------- alerts and noticing

        /// <summary>A missile entered <c>knownMissiles</c> (vanilla <c>onMissileWarning</c>), or was found there by <see cref="Sync"/>.</summary>
        public static void OnAlert(BotState bot, Missile missile)
        {
            Aircraft aircraft = bot.Aircraft;
            if (missile == null || aircraft == null || bot.Tactics.FindThreat(missile) != null || missile.targetID != aircraft.persistentID)
            {
                return;
            }
            TacticsState t = bot.Tactics;
            float now = Time.timeSinceLevelLoad;
            var threat = new MissileThreat
            {
                Missile = missile,
                Id = missile.persistentID.Id,
                Seeker = missile.GetSeekerType() ?? "?",
                AlertAt = now,
            };
            threat.Radar = threat.Seeker != IrSeeker;
            threat.Counter = DefeatPlanner.CounterFor(threat.Seeker);

            Vector3 to = missile.transform.position - aircraft.transform.position;
            float dist = to.magnitude;
            threat.MinDistance = dist;
            float offNose = Vector3.Angle(aircraft.transform.forward, to);
            float delay;
            int via = Sensors.PreWarning.Via(threat.Id);
            bool preWarned = via >= 0;
            if (threat.Radar)
            {
                float radarDelay = preWarned && t.Skill >= 0.5f
                    ? 0f
                    : PilotSkill.RadarNoticeSeconds.At(t.Skill);
                delay = Jitter(TacticsConfig.ReactionFloor.Value + radarDelay);
            }
            else
            {
                float tti = EstimateTti(aircraft, missile, to, dist);
                delay = Jitter(DefeatPlanner.ComputeIrNoticeDelay(
                    t.Skill, dist, offNose, tti, preWarned,
                    TacticsConfig.ReactionFloor.Value, TacticsConfig.AlwaysNoticeRange.Value));
            }
            threat.NoticeAt = float.IsNaN(delay) ? float.NaN : now + delay;
            t.Threats.Add(threat);
            UpdateReactAt(t);
            if (missile.owner != null && !(missile.owner is Aircraft))
            {
                bot.ShooterId = missile.owner.persistentID.Id;
                bot.ShooterAt = now;
            }

            var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.MissileAlert);
            e.A = threat.Seeker;
            e.B = float.IsNaN(delay) ? Unseen : Noticed;
            e.I0 = threat.Id;
            e.I1 = via >= 0 ? via : Sensors.PreWarning.ViaSeeker;
            e.F0 = dist;
            e.F1 = delay;
            e.F2 = offNose;
            e.F3 = missile.owner != null ? missile.owner.persistentID.Id : 0f;
            e.C = missile.owner != null && missile.owner.definition != null ? missile.owner.definition.unitName : null;
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>Every 1 s (before vanilla <c>ChooseEvadeMode</c>): drop ended threats, pick up missed ones, look for unseen IR missiles.</summary>
        public static void Tick1s(BotState bot, List<Missile> alerts)
        {
            TacticsState t = bot.Tactics;
            Aircraft aircraft = bot.Aircraft;
            for (int i = t.Threats.Count - 1; i >= 0; i--)
            {
                MissileThreat threat = t.Threats[i];
                Missile m = threat.Missile;
                if (m == null || m.disabled || m.targetID != aircraft.persistentID)
                {
                    EndThreat(bot, threat, null);
                    t.Threats.RemoveAt(i);
                }
            }
            Sync(bot, alerts);
            if (t.Threats.Count == 0)
            {
                ReleaseCountermeasures(bot);
                t.ResetDefence();
                return;
            }

            float now = Time.timeSinceLevelLoad;
            foreach (MissileThreat threat in t.Threats)
            {
                if (!float.IsNaN(threat.NoticeAt))
                {
                    continue;
                }
                Vector3 to = threat.Missile.transform.position - aircraft.transform.position;
                float dist = to.magnitude;
                float offNose = Vector3.Angle(aircraft.transform.forward, to);
                float tti = EstimateTti(aircraft, threat.Missile, to, dist);
                float delay = Jitter(DefeatPlanner.ComputeIrNoticeDelay(
                    t.Skill, dist, offNose, tti, preWarned: false,
                    TacticsConfig.ReactionFloor.Value, TacticsConfig.AlwaysNoticeRange.Value));
                threat.NoticeAt = now + delay;
                var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.MissileAlert);
                e.A = threat.Seeker;
                e.B = SeenLate;
                e.I0 = threat.Id;
                e.F0 = dist;
                e.F1 = delay;
                e.F2 = offNose;
                e.F3 = threat.Missile.owner != null ? threat.Missile.owner.persistentID.Id : 0f;
                e.C = threat.Missile.owner != null && threat.Missile.owner.definition != null ? threat.Missile.owner.definition.unitName : null;
                TraceLog.Emit(ref e, bot);
            }
            UpdateReactAt(t);
        }

        /// <summary>Adds a threat for every known missile we have not seen an alert for (e.g. alert before registration).</summary>
        private static void Sync(BotState bot, List<Missile> alerts)
        {
            for (int i = 0; i < alerts.Count; i++)
            {
                Missile m = alerts[i];
                if (m != null && bot.Tactics.FindThreat(m) == null)
                {
                    OnAlert(bot, m);
                }
            }
        }

        // ---------------------------------------------------------------- brain (phase 3b) entry points

        /// <summary>Per FixedUpdate for brain bots (vanilla <see cref="Gate"/> does not run): closest approach of each threat for msl_end.</summary>
        internal static void TrackDistances(BotState bot)
        {
            Vector3 self = bot.Aircraft.transform.position;
            foreach (MissileThreat threat in bot.Tactics.Threats)
            {
                Missile m = threat.Missile;
                if (m != null && !m.disabled)
                {
                    float d = Vector3.Distance(m.transform.position, self);
                    if (d < threat.MinDistance)
                    {
                        threat.MinDistance = d;
                    }
                }
            }
        }

        /// <summary>The brain reacted to <paramref name="threat"/> (its own choice and trace): latch it for msl_end.</summary>
        internal static void MarkDefending(BotState bot, MissileThreat threat, DefenceManeuver maneuver, bool error)
        {
            threat.Defending = true;
            threat.Maneuver = maneuver;
            threat.Error = error;
            threat.HoldAltitude = bot.Aircraft.radarAlt;
            threat.FlaresAtStart = CountermeasureAccess.Ammo(bot.Aircraft.countermeasureManager, PilotProfile.Loadout(bot).FlareStation);
            bot.Tactics.Reacted = true;
        }

        // ---------------------------------------------------------------- radar missile

        /// <summary>
        /// Last-ditch: delegates to <see cref="Geometry.LastDitchDirection"/> for an orthogonal out-of-plane acceleration snap.
        /// </summary>
        internal static Vector3 LastDitchDirection(Aircraft aircraft, Missile missile)
        {
            Vec3 ownPos = Brain.BrainContext.V(aircraft.GlobalPosition());
            Vec3 ownVel = aircraft.rb != null ? Brain.BrainContext.V(aircraft.rb.linearVelocity) : default;
            Vec3 mPos = Brain.BrainContext.V(missile.GlobalPosition());
            Vec3 mVel = missile.rb != null ? Brain.BrainContext.V(missile.rb.linearVelocity) : default;
            Vec3 dir = Geometry.LastDitchDirection(ownPos, ownVel, mPos, mVel, aircraft.radarAlt, 1f);
            return new Vector3(dir.X, dir.Y, dir.Z);
        }

        // ---------------------------------------------------------------- IR missile

        // ---------------------------------------------------------------- pre-emptive flares

        /// <summary>
        /// At 4 Hz: a seen IR-armed enemy aircraft inside threat range with its nose on us → a short sustained pre-flare burst
        /// on the flare station so flares populate the 100 m <c>IRSources</c> bubble (vanilla <c>PopFlares</c> always uses station 0).
        /// </summary>
        public static void Preemptive(BotState bot, List<Missile> alerts)
        {
            TacticsState t = bot.Tactics;
            float now = Time.timeSinceLevelLoad;
            Aircraft aircraft = bot.Aircraft;
            if (now < t.NextPreemptiveAt || bot.Brain.FlareOwned || aircraft.countermeasureTrigger)
            {
                return;
            }
            byte station = PilotProfile.Loadout(bot).FlareStation;
            if (station == CountermeasureAccess.None || t.FlaresMax <= 0)
            {
                return;
            }
            int ammo = CountermeasureAccess.Ammo(aircraft.countermeasureManager, station);
            if (ammo <= 0 || ammo <= t.FlaresMax * TacticsConfig.PreemptiveMinFlares.Value)
            {
                return;
            }
            FactionHQ hq = aircraft.NetworkHQ;
            if (hq == null)
            {
                return;
            }
            float range = TacticsConfig.PreemptiveRange.Value;
            float rangeSq = range * range;
            float noseLimit = TacticsConfig.PreemptiveNoseAngle.Value;
            Vector3 self = aircraft.transform.position;
            Unit threat = null;
            float bestSq = float.MaxValue;
            float bestNose = 0f;
            List<Brain.FactionPicture.Entry<Aircraft>> known = Brain.FactionPicture.Of(hq).Aircraft;
            for (int i = 0; i < known.Count; i++)
            {
                Aircraft enemyAc = known[i].Unit;
                Unit unit = enemyAc;
                if (unit == null || unit.disabled || !known[i].Info.Observed() || unit.NetworkHQ == null || unit.NetworkHQ == hq)
                {
                    continue;
                }
                // 0.17.1: only pre-flare against aircraft that actually carry IR missiles.
                if (!Brain.AirLoadouts.Get(enemyAc, now).HasIrMissile)
                {
                    continue;
                }
                Vector3 fromEnemy = self - unit.transform.position;
                float sq = fromEnemy.sqrMagnitude;
                if (sq > rangeSq || sq >= bestSq)
                {
                    continue;
                }
                float nose = Vector3.Angle(unit.transform.forward, fromEnemy);
                if (nose > noseLimit)
                {
                    continue;
                }
                threat = unit;
                bestSq = sq;
                bestNose = nose;
            }
            if (threat == null)
            {
                return;
            }
            bool coldAirframe = Brain.VisionTick.CombatIrIntensity(aircraft) < 0.85f;
            FlareProgram prog = DefeatPlanner.ComputePreemptiveFlare(t.Skill, coldAirframe, TacticsConfig.FlareIntervalScale.Value);
            aircraft.Countermeasures(true, station);
            t.PreFlareOffAt = now + prog.BurstHoldSeconds;
            t.NextPreemptiveAt = t.PreFlareOffAt + Mathf.Max(0.25f, Rng.Main.Jitter(prog.BurstGapSeconds, 0.15f));
            var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.PreemptiveFlare);
            e.I0 = threat.persistentID.Id;
            e.F0 = Mathf.Sqrt(bestSq);
            e.F1 = bestNose;
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>
        /// 0.22.9: releases the pre-emptive flare trigger after its 0.06 s pulse so <c>countermeasureTrigger</c> never
        /// stays latched and empties the aircraft's entire flare stock.
        /// </summary>
        public static void TickPreemptiveRelease(BotState bot)
        {
            if (bot == null)
            {
                return;
            }
            TacticsState t = bot.Tactics;
            if (t.PreFlareOffAt <= 0f)
            {
                return;
            }
            float now = Time.timeSinceLevelLoad;
            if (now < t.PreFlareOffAt)
            {
                return;
            }
            t.PreFlareOffAt = 0f;
            Aircraft aircraft = bot.Aircraft;
            if (aircraft == null || aircraft.disabled || bot.Brain.FlareOwned)
            {
                return;
            }
            byte station = PilotProfile.Loadout(bot).FlareStation;
            if (station != CountermeasureAccess.None
                && aircraft.countermeasureTrigger
                && aircraft.countermeasureManager != null
                && aircraft.countermeasureManager.activeIndex == station)
            {
                aircraft.Countermeasures(false, station);
            }
        }

        // ---------------------------------------------------------------- launches and outcomes

        /// <summary>One of our bot's own missiles has started (vanilla <c>onRegisterMissile</c>).</summary>
        public static void OnLaunch(BotState bot, Missile missile)
        {
            Aircraft aircraft = bot.Aircraft;
            WeaponInfo info = missile.GetWeaponInfo();
            var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.MissileLaunch);
            e.A = missile.GetSeekerType();
            e.B = info != null ? info.shortName : null;
            e.I0 = missile.persistentID.Id;
            e.I1 = missile.targetID.Id;
            e.F1 = aircraft.radarAlt;
            e.F4 = info != null ? info.targetRequirements.maxRange : float.NaN;
            if (UnitRegistry.TryGetUnit(missile.targetID, out Unit target) && target != null)
            {
                Vector3 toTarget = target.transform.position - aircraft.transform.position;
                e.F0 = toTarget.magnitude;
                e.F2 = target.radarAlt;
                e.F3 = Vector3.Angle(target.transform.forward, toTarget);
                e.F5 = Vector3.Angle(aircraft.transform.forward, toTarget);
            }
            else
            {
                e.F0 = e.F2 = e.F3 = float.NaN;
            }
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>The bot is out (death, ejection, removal): close the remaining threats in the trace.</summary>
        public static void OnBotOut(BotState bot)
        {
            if (bot.Tactics.Threats.Count > 0)
            {
                EndAll(bot, OutcomeOwnerOut);
            }
        }

        internal static void EndAll(BotState bot, string outcome)
        {
            TacticsState t = bot.Tactics;
            foreach (MissileThreat threat in t.Threats)
            {
                EndThreat(bot, threat, outcome);
            }
            ReleaseCountermeasures(bot);
            t.ResetDefence();
        }

        /// <summary>
        /// msl_end: how the missile left the threat list. <c>detonated</c> with a small <c>minDist</c> is a hit or a near miss;
        /// <c>lost_lock</c> = it no longer targets us (flare, lost track, dumb flight).
        /// </summary>
        private static void EndThreat(BotState bot, MissileThreat threat, string outcome)
        {
            Aircraft aircraft = bot.Aircraft;
            Missile m = threat.Missile;
            if (outcome == null)
            {
                if (m == null)
                {
                    outcome = OutcomeGone;
                }
                else if (m.disabled)
                {
                    outcome = OutcomeDetonated;
                    if (threat.MinDistance < 80f)
                    {
                        Anomalies.OnCombatHit(bot, TraceLog.MissionTime);
                    }
                }
                else if (aircraft != null && m.targetID != aircraft.persistentID)
                {
                    outcome = OutcomeLostLock;
                }
                else
                {
                    outcome = OutcomeDropped;
                }
            }
            var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.MissileEnd);
            e.A = outcome;
            e.B = !threat.Defending ? "none" : threat.Radar ? DefencePlanner.Name(threat.Maneuver) : Flares;
            e.I0 = threat.Id;
            e.F0 = threat.MinDistance;
            e.F1 = m != null ? m.timeSinceSpawn : float.NaN;
            int flares = aircraft != null ? CountermeasureAccess.Ammo(aircraft.countermeasureManager, bot.Tactics.Loadout.FlareStation) : -1;
            e.F2 = threat.FlaresAtStart >= 0 && flares >= 0 ? threat.FlaresAtStart - flares : float.NaN;
            e.F3 = threat.JamSeconds;
            e.F4 = threat.Defending ? 1f : 0f;
            e.F5 = flares >= 0 ? flares : float.NaN;
            e.F6 = threat.JamNotchSeconds;
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>Turns off the trigger if we hold it (jammer or flare program) when the last threat is gone.</summary>
        private static void ReleaseCountermeasures(BotState bot)
        {
            TacticsState t = bot.Tactics;
            Aircraft aircraft = bot.Aircraft;
            if ((t.JamOn || t.FlareOn || t.PreFlareOffAt > 0f) && aircraft != null && aircraft.countermeasureTrigger)
            {
                aircraft.Countermeasures(false, aircraft.countermeasureManager.activeIndex);
            }
            t.JamOn = false;
            t.FlareOn = false;
            t.PreFlareOffAt = 0f;
        }

        // ---------------------------------------------------------------- helpers

        private static float EstimateTti(Aircraft aircraft, Missile missile, Vector3 toMissile, float dist)
        {
            if (dist <= 1f)
            {
                return 0.01f;
            }
            Vector3 mv = missile != null && missile.rb != null ? missile.rb.linearVelocity : Vector3.zero;
            Vector3 ov = aircraft != null && aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
            float closure = Vector3.Dot(-toMissile / dist, mv - ov);
            return DefencePlanner.TimeToImpact(dist, closure);
        }

        private static float Jitter(float seconds)
        {
            return Mathf.Max(0f, Rng.Main.Jitter(seconds, TacticsConfig.ReactionJitter.Value));
        }

        private static void UpdateReactAt(TacticsState t)
        {
            float earliest = float.PositiveInfinity;
            foreach (MissileThreat threat in t.Threats)
            {
                if (!float.IsNaN(threat.NoticeAt) && threat.NoticeAt < earliest)
                {
                    earliest = threat.NoticeAt;
                }
            }
            t.ReactAt = earliest;
        }
    }
}

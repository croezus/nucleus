using System;
using System.Collections.Generic;
using Nucleus.AI.Hosting;
using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// The brain's entry points from <see cref="NucleusCombatState"/> (ROADMAP 3b.1): perception, mode arbitration and the manoeuvre of
    /// the winning mode. Every exception is a fault: vanilla flies that frame / tick, and after <c>FaultLimit</c> faults the brain is
    /// switched off for the bot.
    /// </summary>
    internal static class BrainLoop
    {
        /// <summary>Decisions (candidates + arbitration) per second; staggered between bots by the first tick.</summary>
        private const float DecideInterval = 0.25f;

        private const string ReasonDelegate = "vanilla";

        private sealed class TbmCacheEntry
        {
            public float RefreshedAt = float.NegativeInfinity;
            public readonly List<Missile> Missiles = new List<Missile>(8);
        }

        private static readonly Dictionary<FactionHQ, TbmCacheEntry> TbmCache = new Dictionary<FactionHQ, TbmCacheEntry>(4);
        private const float TbmCacheSeconds = 0.5f;

        public static void ResetScene()
        {
            TbmCache.Clear();
            TerrainMask.ResetScene();
            FactionPicture.ResetScene();
            FightWorthGate.Reset();
            Budget.Reset();
            _budgetFrame = -1;
        }

        private static readonly BrainBudget Budget = new BrainBudget();
        private static int _budgetFrame = -1;

        /// <summary>
        /// Whether scheduled thinking due at <paramref name="dueAt"/> runs in this step (<see cref="BrainBudget"/>). A bot under attack
        /// (missile in the air, defensive mode) never waits.
        /// </summary>
        private static bool MayThink(BrainContext c, ThinkKind kind, float dueAt)
        {
            if (c.Now < dueAt)
            {
                return false;
            }
            if (_budgetFrame != Time.frameCount)
            {
                _budgetFrame = Time.frameCount;
                Budget.BeginFrame(c.Now, Risk.RiskMap.FrameBudgetTicks(BrainConfig.MaxThinkMsPerFrame.Value));
            }
            return BrainModes.IsDefensive(c.B.Mode) || c.Bot.Tactics.Threats.Count > 0
                || c.Aircraft.GetMissileWarningSystem().knownMissiles.Count > 0
                || Budget.TryRun(c.Bot.Id, kind, c.Now, dueAt);
        }

        private static long Clock => System.Diagnostics.Stopwatch.GetTimestamp();

        /// <summary>Whether the brain may fly this bot now (config, not faulted, ticks hooked, combat plane, FBW unlocked, off the launch sled).</summary>
        public static bool Usable(NucleusCombatState s)
        {
            BotState bot = s.Bot;
            return bot != null && BrainConfig.On && !bot.Brain.Disabled && s.Hooked && bot.IsPlane && !bot.IsTransportPlane
                && (object)bot.Aircraft != null && bot.Aircraft != null && !bot.Aircraft.disabled
                && !FlightAssistControl.IsControlsLocked(bot.Aircraft) && !HydraCompat.OnSled(bot.Aircraft);
        }

        public static void OnEnter(NucleusCombatState s)
        {
            PilotBrain b = s.Bot.Brain;
            float now = Time.timeSinceLevelLoad;
            LowFlight.EndHome(s.Bot);
            b.Active = false;
            b.Arbiter.Reset(BrainMode.Delegate, now);
            NavigateMode.OnEnter(b, now);
            b.NextPerceiveAt = now + Rng.Main.Range(0f, 1f);
            b.NextVisionAt = now + Rng.Main.Range(0f, 0.5f);
            b.Lookout.Reset();
            b.NextDecideAt = now + Rng.Main.Range(0f, DecideInterval);
        }

        public static void OnLeave(NucleusCombatState s)
        {
            PilotBrain b = s.Bot.Brain;
            if (b.Active)
            {
                Deactivate(s, leaving: true);
            }
        }

        /// <param name="leaving">The pilot changes state: a radar silence against an ARAD goes on there (<c>RadarControl.TickGround</c>).</param>
        private static void Deactivate(NucleusCombatState s, bool leaving = false)
        {
            PilotBrain b = s.Bot.Brain;
            b.Active = false;
            s.RestoreVanillaDisplayName();
            BrainContext c = b.Context;
            if (c.Fill(s.Bot, s, Time.timeSinceLevelLoad))
            {
                AuxSystems.Release(c);
                if (!leaving)
                {
                    RadarControl.ResetAradEmcon(s.Bot);
                }
                RadarControl.ResetStealthEmcon(s.Bot);
                Executor.ReleaseCountermeasures(c);
                FlightAssistControl.Restore(c);
                Executor.RestoreControls(c);
                BrainAccess.SetAllowAssessment(s, true);
            }
        }

        // ---------------------------------------------------------------- ticks

        /// <summary>The 1 s check. Returns true when the brain handled it (vanilla's 1 s check must not run).</summary>
        public static bool Tick1s(NucleusCombatState s)
        {
            if (!Usable(s))
            {
                if (s.Bot != null && s.Bot.Brain.Active)
                {
                    Deactivate(s);
                }
                return false;
            }
            long perf = Perf.Begin(Subsystem.Brain);
            try
            {
                BrainContext c = s.Bot.Brain.Context;
                if (!c.Fill(s.Bot, s, Time.timeSinceLevelLoad))
                {
                    return false;
                }
                PilotBrain b = c.B;
                b.Active = true;
                GunDry(c);
                SyncTarget(c); // a target vanilla just picked must be claimed in this tick, or vanilla fires at it through delegate
                SeparateMode.TickFuel(c);
                DamageCheck.Tick(c.Bot, c.Now);
                if (BrainConfig.OnFeature(BrainConfig.MissileDefeat))
                {
                    AI.Sensors.PreWarning.ScanDatalink(c); // 0.14.0: a datalink missile aimed at us is known before the warning
                }
                Missiles1s(c);
                Decide(c);
                FightTrace.Tick1s(c);
                if (!BrainModes.IsFighting(b.Mode))
                {
                    if (AI.Logistics.FieldRearm.TickJet(c, s.PilotRef))
                    {
                        return true; // to a supply point in the field; vanilla's check would send it to an airbase
                    }
                    ValidateVanillaTarget(c);
                    return false; // Navigate too: vanilla's check chooses targets, sends idle bots home and writes the destination
                }
                return true;
            }
            finally
            {
                Perf.End(Subsystem.Brain, perf);
            }
        }

        /// <summary>
        /// 0.15.7: the gun just ran dry. Both loadout caches are re-read at once (the air-to-air one and the tactics one), so the dogfight
        /// modes see it this tick instead of 5 s later (0.16.0: with the separation shelved, an unarmed bot is handed to vanilla).
        /// </summary>
        private static void GunDry(BrainContext c)
        {
            WeaponStation gun = c.Own.GunStation;
            if (gun == null || gun.Ammo > 0)
            {
                return;
            }
            AirLoadouts.Forget(c.Aircraft.persistentID.Id);
            c.Own = AirLoadouts.Get(c.Aircraft, c.Now);
            LoadoutInfo l = PilotProfile.Loadout(c.Bot, force: true);
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainGuns);
            e.A = "dry";
            e.B = l.HasWeapons ? "armed" : "unarmed";
            e.I0 = (object)c.B.Target != null ? c.B.Target.persistentID.Id : 0u;
            e.F0 = c.B.Geo.Valid ? c.B.Geo.Range : 0f;
            e.F9 = c.Own.AaMissiles;
            TraceLog.Emit(ref e, c.Bot);
        }

        /// <summary>Phase 2 missile bookkeeping (vanilla <c>ChooseEvadeMode</c> housekeeping) for brain bots.</summary>
        private static void Missiles1s(BrainContext c)
        {
            List<Missile> alerts = c.Aircraft.GetMissileWarningSystem().knownMissiles;
            PersistentID me = c.Aircraft.persistentID;
            for (int i = alerts.Count - 1; i >= 0; i--)
            {
                if (alerts[i] == null || alerts[i].targetID != me)
                {
                    alerts.RemoveAt(i);
                }
            }
            bool awareness = TacticsConfig.On(TacticsConfig.MissileDefence) || BrainConfig.OnFeature(BrainConfig.MissileDefeat);
            if (awareness && (alerts.Count > 0 || c.Bot.Tactics.Threats.Count > 0))
            {
                MissileDefence.Tick1s(c.Bot, alerts);
            }
        }

        /// <summary>Per FixedUpdate. Returns true when the brain flew this frame (vanilla must not).</summary>
        public static bool Fixed(NucleusCombatState s)
        {
            if (!Usable(s))
            {
                if (s.Bot != null && s.Bot.Brain.Active)
                {
                    Deactivate(s);
                }
                return false;
            }
            long perf = Perf.Begin(Subsystem.Brain);
            try
            {
                BrainContext c = s.Bot.Brain.Context;
                if (!c.Fill(s.Bot, s, Time.timeSinceLevelLoad))
                {
                    return false;
                }
                PilotBrain b = c.B;
                if (!b.Active)
                {
                    b.Active = true;
                    Decide(c);
                }
                if (BrainConfig.OwnVisionOn && MayThink(c, ThinkKind.Vision, b.NextVisionAt))
                {
                    long started = Clock;
                    using (Perf.Stage(PerfStage.BrainVision))
                    {
                        VisionTick.Tick(c);
                    }
                    Budget.Charge(Clock - started);
                }
                if (BrainConfig.OnFeature(BrainConfig.MissileDefeat))
                {
                    AI.Sensors.PreWarning.ScanDatalinkForBot(c.Bot, c.Now); // 2 Hz server-side datalink missile warning (~10-12 s window)
                }
                bool decideDue = MayThink(c, ThinkKind.Decide, b.NextDecideAt);
                if (MayThink(c, ThinkKind.Perceive, b.NextPerceiveAt))
                {
                    long started = Clock;
                    using (Perf.Stage(PerfStage.BrainPerceive))
                    {
                        Perception.Refresh(c);
                    }
                    Budget.Charge(Clock - started);
                }
                else if (decideDue)
                {
                    using (Perf.Stage(PerfStage.BrainPerceive))
                    {
                        Perception.Advance(c);
                    }
                }
                Unit vt = BrainAccess.GetTarget(c.State);
                bool vtAirChanged = (vt is Aircraft || vt is Missile) && !ReferenceEquals(vt, b.Target);
                if (decideDue || vtAirChanged)
                {
                    UpdateWinchesterRtb(c);
                    LowFlares.Update(c);
                    SyncTarget(c);
                }
                if (c.Now >= b.NextGeometryAt || EveryFrameGeometry(b.Mode))
                {
                    Perception.UpdateGeometry(c);
                }
                if (decideDue)
                {
                    b.NextDecideAt = c.Now + DecideInterval;
                    long started = Clock;
                    Decide(c);
                    if (TacticsConfig.On(TacticsConfig.PreemptiveFlares) && b.Mode != BrainMode.MissileDefeat)
                    {
                        MissileDefence.Preemptive(c.Bot, c.Aircraft.GetMissileWarningSystem().knownMissiles);
                    }
                    Budget.Charge(Clock - started);
                }
                if (c.Bot.Tactics.Threats.Count > 0)
                {
                    MissileDefence.TrackDistances(c.Bot);
                }
                RadarControl.TickAradEmcon(c.Bot, c.Now);
                RadarControl.TickStealthEmcon(c);
                MissileDefence.TickPreemptiveRelease(c.Bot);
                using (Perf.Stage(PerfStage.BrainAux))
                {
                    AuxSystems.TickWeapons(c);
                    MissileLaunch.TickPassingShot(c);
                }
                if (b.Mode == BrainMode.Delegate && c.Bot.Field.Point != null)
                {
                    Maneuver toPoint = AI.Logistics.FieldRearm.FlyJet(c);
                    return Executor.Fly(c, ref toPoint);
                }
                if (b.Mode == BrainMode.Delegate)
                {
                    AuxSystems.TickAttackRun(c);
                    return c.RadarAlt < 600f && Executor.TryDelegateGroundAvoid(c);
                }
                bool flew;
                using (Perf.Stage(PerfStage.BrainFly))
                {
                    Maneuver m = Fly(c);
                    flew = Executor.Fly(c, ref m);
                }
                if (flew && b.Mode != BrainMode.Navigate)
                {
                    using (Perf.Stage(PerfStage.BrainAux))
                    {
                        AuxSystems.TickCombatAux(c);
                    }
                }
                return flew;
            }
            catch (Exception e)
            {
                Fault(s, "Fixed", e);
                return false;
            }
            finally
            {
                Perf.End(Subsystem.Brain, perf);
            }
        }

        /// <summary>Follows vanilla's current target (air targets only); a new target gets its geometry at once.</summary>
        /// <summary>The brain keeps a bandit vanilla dropped at most this long (the faction picture forgets a contact after 60 s unseen).</summary>
        private const float KeepTargetSeconds = 60f;

        /// <summary>
        /// Updates <see cref="PilotBrain.WinchesterRtb"/>: combat planes with zero true weapons remaining (only a standard
        /// &lt; 5 km gun or empty) RTB immediately instead of continuing to fight, while waiting for any supported radar
        /// missile, laser-guided weapon designation, or committed stratobomb dive to finish. A bot armed with a gun only
        /// from the start (<see cref="AirLoadout.GunFighter"/>) fights until the gun is empty. A bot with nothing but A-A missiles goes home
        /// too when they are too few for its airframe and price (<see cref="FightWorthGate.MissilesNotWorthStaying"/>).
        /// </summary>
        private static void UpdateWinchesterRtb(BrainContext c)
        {
            PilotBrain b = c.B;
            FightWorthGate.UpdateCornered(c);
            if (BrainConfig.GunOnlyRtb != null && !BrainConfig.GunOnlyRtb.Value)
            {
                b.WinchesterRtb = false;
                return;
            }
            if (!c.Bot.IsDirectorCombatant
                || AI.Tactics.PilotProfile.Loadout(c.Bot).IsAwacs
                || Pure.Director.AircraftSubClassifier.IsAwacs(c.Bot.SubClass)
                || c.Bot.SubClass == Pure.Director.AircraftSubClass.EwSoj)
            {
                b.WinchesterRtb = false;
                return;
            }
            if ((b.Bvr.Supporting && b.Launch.InFlight > 0) || b.Egress.LaserOut || StratobombMode.IsInDive(b))
            {
                b.WinchesterRtb = false;
                return;
            }
            if (c.Own.GunFighter && c.Own.HasGunAmmo)
            {
                b.WinchesterRtb = false;
                return;
            }
            Pure.Director.Capability cap = Director.CapabilityReader.Of(c.Aircraft);
            bool otherWork = cap.AgStores > 0 || cap.ArmStores > 0 || cap.Jammer || cap.Radome || cap.HasBmdLaser;
            b.WinchesterRtb = !otherWork && (cap.AaStores <= 0 || FightWorthGate.MissilesNotWorthStaying(c, in cap));
        }

        private static void SyncTarget(BrainContext c)
        {
            using var perf = Perf.Stage(PerfStage.BrainTarget);
            PilotBrain b = c.B;
            if (DirectorConfig.On)
            {
                Director.EscortWard.Tick(c.Bot, c.Now);
            }
            Unit vt = BrainAccess.GetTarget(c.State);
            Unit target = (vt is Aircraft || IsEngageableTbm(c, vt)) && !vt.disabled && !BdaGuard.OutFor(vt) ? vt : null;
            if (target is Aircraft && !FightWorthGate.Allows(c.Bot, target, FastMath.Distance(target.GlobalPosition(), c.Aircraft.GlobalPosition()), c.Now))
            {
                // Vanilla chose it before the answer changed: take it away, or delegate flies at it.
                BrainAccess.SetTarget(c.State, null);
                target = null;
                vt = null;
            }
            else if (target is Aircraft && Director.EscortWard.BreaksOff(c.Bot, target))
            {
                BrainAccess.SetTarget(c.State, null); // EL1: too far from the aircraft it protects, back to it
                target = null;
                vt = null;
            }
            else if (target == null && vt is Missile && c.Bot.Assignment != null && c.Bot.Assignment.SalvoDefence)
            {
                BrainAccess.SetTarget(c.State, null); // out of reach: wait for it at the station instead of chasing it
                vt = null;
            }
            Unit hunted = HuntedAwacs(c);
            if (hunted != null)
            {
                target = hunted;
                b.TargetKeptSince = float.NaN;
            }
            else if (target is Aircraft && HoldsCurrent(c, target))
            {
                target = b.Target;
                BrainAccess.RestoreTarget(c.State, c.Aircraft, target);
                vt = target;
                b.TargetKeptSince = float.NaN;
            }
            else if (target == null && KeepTarget(c))
            {
                target = b.Target;
            }
            else if (target == null && c.Own.Armed)
            {
                // Immediate air target pickup: do not wait 5-10 s in delegate for vanilla AssessHQTargets when a hostile aircraft is already in BVR/WVR range.
                target = NearestEngageableEnemy(c);
                b.TargetKeptSince = float.NaN;
            }
            else
            {
                b.TargetKeptSince = float.NaN;
            }
            if (target == null && b.Separate.Active && c.Own.HasAaMissile)
            {
                // Running from a refused fight: the pursuer stays the target, so AuxSystems can still shoot at it in passing.
                int from = b.FindContact(b.Separate.From);
                target = from >= 0 && !b.Contacts[from].Unit.disabled && !BdaGuard.OutFor(b.Contacts[from].Unit) ? b.Contacts[from].Unit : null;
            }
            // Prevent tunnel-vision on a slow/non-fighter (e.g. CI-22 Cricket) while a lethal enemy fighter (e.g. Revoker) closes and locks us.
            if (target is Aircraft && c.Own.Armed && !b.ShouldRtb)
            {
                Unit lethal = FindLethalFighterOverride(c, target);
                if (lethal != null)
                {
                    target = lethal;
                    b.TargetKeptSince = float.NaN;
                    if (!ReferenceEquals(lethal, vt))
                    {
                        // Also when the brain already had it: else vanilla offers the other one again every frame (tracker #160).
                        BrainAccess.RestoreTarget(c.State, c.Aircraft, lethal);
                        vt = lethal;
                    }
                }
            }
            if (!ReferenceEquals(target, b.Target))
            {
                b.Target = target;
                b.TargetSince = c.Now;
                if (target != null && !ReferenceEquals(target, vt))
                {
                    BrainAccess.SetTarget(c.State, target);
                }
                Perception.UpdateGeometry(c);
            }
        }

        /// <summary>
        /// True when the bot stays on its current aircraft although vanilla's 5 s choice offers another one (<see cref="TargetHold"/>).
        /// A current target that is dead, forbidden or out of the picture is never held.
        /// </summary>
        private static bool HoldsCurrent(BrainContext c, Unit offered)
        {
            PilotBrain b = c.B;
            if (!(b.Target is Aircraft) || ReferenceEquals(b.Target, offered) || b.Target.disabled || b.ShouldRtb || !c.Own.Armed
                || BdaGuard.OutFor(b.Target))
            {
                return false;
            }
            int ci = b.FindContact(b.Target.persistentID.Id);
            int oi = b.FindContact(offered.persistentID.Id);
            if (ci < 0 || !AllowedAirTarget(c, b.Target, b.Contacts[ci].PosAt(c.Now), b.Contacts[ci].Range))
            {
                return false;
            }
            if (CnoEvilCompat.Active)
            {
                // CE1: a target the launch doctrine keeps refusing gives way to any other for a while.
                if (b.Launch.Doctrine.Avoids(b.Target.persistentID.Id, c.Now))
                {
                    return false;
                }
                if (b.Launch.Doctrine.Avoids(offered.persistentID.Id, c.Now))
                {
                    return true;
                }
            }
            Pure.Director.Assignment a = c.Bot.Assignment;
            uint assigned = a != null ? a.TargetId : 0u;
            var current = new HoldTarget
            {
                Range = b.Contacts[ci].Range,
                Commit = CommitRange(c, in b.Contacts[ci]),
                Assigned = assigned != 0 && b.Contacts[ci].Id == assigned,
            };
            var next = new HoldTarget
            {
                Range = oi >= 0 ? b.Contacts[oi].Range : FastMath.Distance(offered.GlobalPosition(), c.Aircraft.GlobalPosition()),
                Commit = oi >= 0 ? CommitRange(c, in b.Contacts[oi]) : 0f,
                Assigned = assigned != 0 && offered.persistentID.Id == assigned,
            };
            HoldVerdict verdict = TargetHold.Decide(in current, in next, c.Now - b.TargetSince);
            bool hold = TargetHold.Holds(verdict);
            TraceHold(c, ref b.HoldTrace, HoldName(verdict), b.Target.persistentID.Id, offered.persistentID.Id, current.Range);
            return hold;
        }

        private static void TraceHold(BrainContext c, ref HoldTraceGate gate, string mode, uint target, uint other, float range)
        {
            if (!gate.Pass(mode, target, other, c.Now))
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainAux);
            e.A = "target_hold";
            e.B = mode;
            e.I0 = target;
            e.I1 = other;
            e.F0 = range;
            TraceLog.Emit(ref e, c.Bot);
        }

        /// <summary>How far an enemy without air weapons may be to be shot before a far armed one (<see cref="FinishNear"/>), m.</summary>
        private static float FinishReach(BrainContext c)
        {
            float ir = c.Own.HasIrMissile
                ? Ranges.Rlaunch(c.Own.IrRange, c.Own.IrRange, c.Skill, true, false, c.Self.Y, MissileLaunch.MapSizeKm)
                : 0f;
            return FinishNear.Reach(ir, c.Own.HasGunAmmo ? Ranges.WvrEntry(c.TurnRadius, 0f) : 0f);
        }

        /// <summary>This armed enemy cannot wait until a near unarmed one is shot.</summary>
        private static bool ThreatFirst(BrainContext c, in ContactView v) =>
            FinishNear.ThreatFirst(v.Range, Ranges.WvrEntry(c.TurnRadius, v.HisIr), v.Locked, v.InHisRange, v.HisBest, v.HisIr);

        /// <summary>
        /// True when the bot shoots the unarmed <paramref name="near"/> before it turns to the armed <paramref name="threat"/>
        /// (tracker #160). <paramref name="pressing"/>: some armed enemy cannot wait.
        /// </summary>
        private static bool FinishesFirst(BrainContext c, in ContactView near, uint threat, bool pressing)
        {
            PilotBrain b = c.B;
            float reach = FinishReach(c);
            if (near.Range > reach || !AllowedAirTarget(c, near.Unit, near.PosAt(c.Now), near.Range))
            {
                return false;
            }
            bool finish = !pressing
                && b.Finish.Allows(near.Id, near.Range, reach, MissileLaunch.InFlightAt(c, near.Unit.persistentID) > 0, c.Now);
            TraceHold(c, ref b.FinishTrace, finish ? "finish_near" : "threat_first", near.Id, threat, near.Range);
            return finish;
        }

        /// <summary>The closest enemy aircraft without air weapons that is still a target, -1 = none.</summary>
        private static int NearestUnarmed(BrainContext c)
        {
            PilotBrain b = c.B;
            int best = -1;
            for (int i = 0; i < b.ContactCount; i++)
            {
                ref ContactView v = ref b.Contacts[i];
                if (v.Fighter || v.Unit == null || v.Unit.disabled || BdaGuard.OutFor(v.Unit) || WvrMode.Banned(c, v.Id))
                {
                    continue;
                }
                if (best < 0 || v.Range < b.Contacts[best].Range)
                {
                    best = i;
                }
            }
            return best;
        }

        private static string HoldName(HoldVerdict v)
        {
            switch (v)
            {
                case HoldVerdict.HoldCommit: return "hold_commit";
                case HoldVerdict.HoldAssigned: return "hold_assigned";
                case HoldVerdict.SwitchCloser: return "switch_closer";
                case HoldVerdict.SwitchAssigned: return "switch_assigned";
                default: return "switch_out_of_reach";
            }
        }

        private static float CommitRange(BrainContext c, in ContactView v) =>
            Mathf.Max(Ranges.WvrEntry(c.TurnRadius, v.HisIr), Ranges.Commit(c.Own.BestRange, v.HisBest, Mathf.Max(0f, v.Closure), c.Bravery, 0f,
                MissileLaunch.LaunchReach(c, !v.Fighter)));

        /// <summary>
        /// The AWACS an <c>AwacsHunt</c> assignment names, while the bot has a Scimitar for it and the faction knows where it is. It goes before
        /// vanilla's own choice, which changes every few seconds. Null (the usual rules) in a dogfight, with a fighter inside WVR range, while an
        /// own missile at another target needs support, and against a TBM.
        /// </summary>
        private static Unit HuntedAwacs(BrainContext c)
        {
            PilotBrain b = c.B;
            Pure.Director.Assignment a = c.Bot.Assignment;
            bool raid = RaidControl.OnAirRaid(c.Bot);
            if (a == null || (!a.AwacsHunt && !raid) || a.TargetId == 0 || b.ShouldRtb || c.Hq == null || !BrainConfig.OnFeature(BrainConfig.Bvr)
                || IsDogfight(b.Mode) || b.Target is Missile
                || !UnitRegistry.TryGetUnit(new PersistentID { Id = a.TargetId }, out Unit awacs) || awacs == null || awacs.disabled
                || !(raid ? c.Own.Armed : BvrMode.IsAwacsHuntTarget(c, awacs)) || BdaGuard.OutFor(awacs)
                || !c.Hq.TryGetKnownPosition(awacs, out GlobalPosition known))
            {
                return null;
            }
            if (raid)
            {
                if (RaidControl.Pressing(c.Bot))
                {
                    return awacs; // whoever is near
                }
                if (FastMath.Distance(known, c.Aircraft.GlobalPosition()) > Mathf.Max(c.Own.BestRange * 2f, 65000f))
                {
                    return null; // the route leads there
                }
            }
            if (b.Bvr.Supporting && b.Target != null && !b.Target.disabled && !ReferenceEquals(b.Target, awacs))
            {
                return null;
            }
            for (int i = 0; i < b.ContactCount; i++)
            {
                ContactView v = b.Contacts[i];
                if (v.Fighter && v.Id != a.TargetId && v.Unit != null && !v.Unit.disabled && !BdaGuard.OutFor(v.Unit)
                    && v.Range <= Ranges.WvrEntry(c.TurnRadius, v.HisIr))
                {
                    return null;
                }
            }
            return awacs;
        }

        /// <summary>
        /// If we are currently chasing a non-fighter (e.g. CI-22 Cricket / attacker / transport) that is not immediately
        /// threatening our nose, and a lethal enemy fighter is locking us or closing hot inside 12-18 km, switch to the fighter.
        /// </summary>
        private static Unit FindLethalFighterOverride(BrainContext c, Unit currentTarget)
        {
            if (AI.Tactics.PilotProfile.Loadout(c.Bot).IsAwacs
                || (c.Bot.Assignment != null && c.Bot.Assignment.Role == Pure.Director.MissionType.Awacs))
            {
                return null;
            }
            PilotBrain b = c.B;
            if (RaidControl.Pressing(c.Bot) && RaidControl.IsRaidTarget(c.Bot, currentTarget))
            {
                return null;
            }
            int curIdx = b.FindContact(currentTarget.persistentID.Id);
            if (curIdx >= 0 && b.Contacts[curIdx].Fighter && !BvrMode.IsAwacsHuntTarget(c, currentTarget))
            {
                return null; // already fighting a fighter
            }
            // Don't break off a point-blank non-fighter that is pointing directly at us.
            if (b.Geo.Valid && b.Geo.Range < 1200f && b.Geo.HisAta < 45f)
            {
                return null;
            }
            Unit best = null;
            float bestThreat = 0f;
            Unit pressing = null;
            float pressingThreat = 0f;
            for (int i = 0; i < b.ContactCount; i++)
            {
                ContactView cv = b.Contacts[i];
                if (!cv.Fighter || cv.Unit == null || cv.Unit.disabled || BdaGuard.OutFor(cv.Unit) || cv.Id == currentTarget.persistentID.Id)
                {
                    continue;
                }
                bool lethal = cv.Locked
                    || (cv.Spiked && cv.Hot && cv.Range <= 18000f)
                    || (cv.Hot && cv.Range <= 12000f && cv.Closure > 40f);
                if (!lethal)
                {
                    continue;
                }
                if (!AllowedAirTarget(c, cv.Unit, cv.PosAt(c.Now), cv.Range))
                {
                    continue;
                }
                if (cv.Threat > bestThreat)
                {
                    bestThreat = cv.Threat;
                    best = cv.Unit;
                }
                if (cv.Threat > pressingThreat && ThreatFirst(c, in cv))
                {
                    pressingThreat = cv.Threat;
                    pressing = cv.Unit;
                }
            }
            if (best != null && curIdx >= 0 && !b.Contacts[curIdx].Fighter
                && FinishesFirst(c, in b.Contacts[curIdx], (pressing ?? best).persistentID.Id, pressing != null))
            {
                return null;
            }
            return pressing ?? best;
        }

        private static Unit NearestEngageableEnemy(BrainContext c)
        {
            if (AI.Tactics.PilotProfile.Loadout(c.Bot).IsAwacs
                || (c.Bot.Assignment != null && c.Bot.Assignment.Role == Pure.Director.MissionType.Awacs))
            {
                return null;
            }
            PilotBrain b = c.B;
            if (b.ShouldRtb)
            {
                return null;
            }
            // Never prioritize intercepting a missile over an immediate hot/closing enemy fighter inside 18 km or WVR.
            Unit immediateFighter = null;
            float immediateFighterRange = float.MaxValue;
            bool pressing = false;
            for (int i = 0; i < b.ContactCount; i++)
            {
                ContactView cv = b.Contacts[i];
                if (!cv.Fighter || cv.Unit == null || cv.Unit.disabled || BdaGuard.OutFor(cv.Unit))
                {
                    continue;
                }
                float wvrR = Ranges.WvrEntry(c.TurnRadius, cv.HisIr);
                bool hotClose = cv.Range <= wvrR || (cv.Range <= 18000f && (cv.Hot || cv.Locked || cv.Spiked));
                if (hotClose && AllowedAirTarget(c, cv.Unit, cv.PosAt(c.Now), cv.Range))
                {
                    pressing |= ThreatFirst(c, in cv);
                    if (cv.Range < immediateFighterRange)
                    {
                        immediateFighterRange = cv.Range;
                        immediateFighter = cv.Unit;
                    }
                }
            }
            if (immediateFighter != null)
            {
                int near = NearestUnarmed(c);
                if (near >= 0 && b.Contacts[near].Range < immediateFighterRange
                    && FinishesFirst(c, in b.Contacts[near], immediateFighter.persistentID.Id, pressing))
                {
                    return b.Contacts[near].Unit;
                }
                return immediateFighter;
            }
            // High-skill CAP / Director-assigned interception of incoming Piledriver TBMs & nuclear cruise missiles.
            if (c.Own.HasAaMissile)
            {
                Unit tbm = FindInterceptableTbm(c);
                if (tbm != null)
                {
                    return tbm;
                }
            }
            // 0.18.0: highest air priority — clear a hostile fighter off a pair partner's or nearby friendly striker's six.
            Unit help = AI.Element.ElementController.FindClearSixTarget(c.Bot, c.Now);
            if (help != null && !help.disabled && !BdaGuard.OutFor(help) && !Director.EscortWard.BreaksOff(c.Bot, help)
                && FightWorthGate.Allows(c.Bot, help, FastMath.Distance(help.GlobalPosition(), c.Aircraft.GlobalPosition()), c.Now))
            {
                return help;
            }
            // 0.18.0: if paired with a valid sorted target in Contacts, prefer it so the pair splits bandits cleanly.
            AI.Element.ElementSlot slot = c.Bot.Element;
            if (ElementConfig.On && slot != null && slot.Task.TargetId != 0 && c.Now - slot.Task.IssuedAt <= AI.Element.ElementController.TaskMaxAge)
            {
                int si = b.FindContact(slot.Task.TargetId);
                if (si >= 0 && b.Contacts[si].Unit != null && !b.Contacts[si].Unit.disabled && !BdaGuard.OutFor(b.Contacts[si].Unit)
                    && AllowedAirTarget(c, b.Contacts[si].Unit, b.Contacts[si].PosAt(c.Now), b.Contacts[si].Range))
                {
                    return b.Contacts[si].Unit;
                }
            }
            Unit best = null;
            float bestRange = float.MaxValue;
            Unit assignedInterceptTarget = null;
            bool assignedInCommit = false;
            Unit banned = null; // V35: a bandit under the ban is the target only when there is no other
            float bannedRange = float.MaxValue;
            bool bvrOn = BrainConfig.OnFeature(BrainConfig.Bvr) && !b.ShouldRtb;
            if (b.ShouldRtb)
            {
                return null;
            }
            Pure.Director.Assignment interceptAssign = c.Bot.Assignment;
            bool hasAssignedIntercept = interceptAssign != null
                && interceptAssign.Role == Pure.Director.MissionType.Intercept
                && interceptAssign.TargetId != 0;
            for (int i = 0; i < b.ContactCount; i++)
            {
                ContactView v = b.Contacts[i];
                if (v.Unit == null || v.Unit.disabled || BdaGuard.OutFor(v.Unit))
                {
                    continue;
                }
                if (!AllowedAirTarget(c, v.Unit, v.PosAt(c.Now), v.Range))
                {
                    continue;
                }
                float entry = Ranges.WvrEntry(c.TurnRadius, v.HisIr);
                // 0.17.2: use faction datalink too (no SeenByMe gate) so a bandit closing from behind is engaged immediately.
                bool inWvr = v.Range <= entry;
                if (WvrMode.Banned(c, v.Id))
                {
                    if (inWvr && v.Range < bannedRange)
                    {
                        bannedRange = v.Range;
                        banned = v.Unit;
                    }
                    continue;
                }
                if (hasAssignedIntercept && v.Id == interceptAssign.TargetId && bvrOn
                    && v.Range <= Mathf.Max(entry, Mathf.Max(c.Own.BestRange * 2.0f, 65000f)))
                {
                    assignedInterceptTarget = v.Unit;
                    assignedInCommit = interceptAssign.AwacsHunt || RaidControl.IsRaidTarget(c.Bot, v.Unit) || v.Range <= CommitRange(c, in v);
                }
                bool inBvr = bvrOn && v.Range <= CommitRange(c, in v);
                if ((inWvr || inBvr) && v.Range < bestRange)
                {
                    bestRange = v.Range;
                    best = v.Unit;
                }
            }
            // Prefer the assigned Intercept / AWACS-hunt target unless an enemy fighter is already inside WVR self-defence range, or
            // the assigned one is still beyond commit range while another enemy is within it (tracker #65).
            if (assignedInterceptTarget != null && (best == null || assignedInCommit && bestRange > Ranges.WvrEntry(c.TurnRadius, 0f)))
            {
                return assignedInterceptTarget;
            }
            return best != null ? best : banned;
        }

        /// <summary>
        /// 0.20.3: keeps BrainLoop target pickup aligned with TargetGate (no chasing into known SamCover &gt; 12 km,
        /// and respect Director CAP / Escort / Strike tether radii outside self-defence range).
        /// </summary>
        private static bool AllowedAirTarget(BrainContext c, Unit unit, GlobalPosition pos, float range)
        {
            if (AI.Tactics.PilotProfile.Loadout(c.Bot).IsAwacs || !FightWorthGate.Allows(c.Bot, unit, range, c.Now))
            {
                return false;
            }
            if (RaidControl.IsRaidTarget(c.Bot, unit))
            {
                return true;
            }
            if (range > Director.TargetGate.RaidSelfDefenceRange && RaidControl.Pressing(c.Bot))
            {
                return false;
            }
            bool awacsHuntTarget = c.Bot.Assignment != null && c.Bot.Assignment.AwacsHunt
                && unit.persistentID.Id == c.Bot.Assignment.TargetId && Ranges.IsLongMissile(c.Own.BestRange);
            if (!awacsHuntTarget && range > 12000f && RiskConfig.On && Risk.SamCover.Hot(c.Bot, Risk.RiskMap.GridOf(c.Hq), pos, unit.radarAlt, out _))
            {
                return false;
            }
            if (!DirectorConfig.On || c.Bot.Assignment == null)
            {
                if (range > DirectorConfig.SelfDefenceRadius.Value)
                {
                    Pure.Director.MissionType sr = c.Bot.SpawnRole;
                    if (sr == Pure.Director.MissionType.Strike || sr == Pure.Director.MissionType.Sead
                        || sr == Pure.Director.MissionType.Soj || sr == Pure.Director.MissionType.Awacs)
                    {
                        return false;
                    }
                    Pure.Director.Capability cap = Director.CapabilityReader.Of(c.Aircraft);
                    if (cap.ArmStores > 0 || cap.Jammer || (cap.AgStores > 0 && cap.MedAaStores == 0 && cap.LongAaStores == 0))
                    {
                        return false;
                    }
                }
                return true;
            }
            Pure.Director.Assignment a = c.Bot.Assignment;
            if (a.Role == Pure.Director.MissionType.Awacs)
            {
                return false;
            }
            float selfDef = DirectorConfig.SelfDefenceRadius.Value;
            if (range <= selfDef && a.Role != Pure.Director.MissionType.Escort)
            {
                if (a.Role == Pure.Director.MissionType.Strike || a.Role == Pure.Director.MissionType.Sead
                    || a.Role == Pure.Director.MissionType.Soj)
                {
                    Pure.Director.Capability cap = Director.CapabilityReader.Of(c.Aircraft);
                    if (cap.AgStores > 0 || cap.ArmStores > 0)
                    {
                        if (range <= 7000f)
                        {
                            return true; // close self-defence
                        }
                        int ci = c.B.FindContact(unit.persistentID.Id);
                        if (ci >= 0)
                        {
                            ContactView cv = c.B.Contacts[ci];
                            if (cv.Fighter && (cv.Hot || cv.Spiked || cv.Locked || cv.Closure > 40f))
                            {
                                return true; // actively threatening fighter
                            }
                        }
                        if (c.Own.HasAaMissile && range <= c.Own.BestRange)
                        {
                            float ata = Geometry.HisNoseOnUs(c.Self, c.Fwd, BrainContext.V(pos));
                            if (ata <= 45f)
                            {
                                return true; // opportunistic in-corridor A-A missile shot without abandoning route
                            }
                        }
                        return false;
                    }
                }
                return true;
            }
            var tXZ = new Pure.Risk.XZ(pos.x, pos.z);
            switch (a.Role)
            {
                case Pure.Director.MissionType.Cap:
                    float capR = a.EngageRadius > 0f ? a.EngageRadius : DirectorConfig.CapRadius.Value;
                    if (a.HasAnchor && Pure.Risk.XZ.Distance(tXZ, a.Anchor) > capR)
                    {
                        return false;
                    }
                    if (RiskConfig.On)
                    {
                        GlobalPosition self = c.Aircraft.GlobalPosition();
                        if (Risk.RiskRoutes.CorridorHot(c.Bot, Risk.RiskMap.GridOf(c.Hq), new Pure.Risk.XZ(self.x, self.z), tXZ, unit.radarAlt))
                        {
                            return false;
                        }
                    }
                    return true;
                case Pure.Director.MissionType.Escort:
                    return Director.EscortWard.Allows(c.Bot, unit, pos);
                case Pure.Director.MissionType.Strike:
                case Pure.Director.MissionType.Sead:
                case Pure.Director.MissionType.Soj:
                    return false;
                default:
                    return true;
            }
        }

        /// <summary>
        /// Vanilla drops a target its radar no longer holds, so a bot that turns cold to defeat a missile or pump loses the bandit and comes back
        /// without a target while the bandit keeps his (0.4.5 Skill1v1: the ace flew 90 s untargeted). The brain keeps an armed bandit it is
        /// fighting while the contact is still in its picture.
        /// </summary>
        private static bool KeepTarget(BrainContext c)
        {
            PilotBrain b = c.B;
            if (b.ShouldRtb || b.Target == null || b.Target.disabled || BdaGuard.OutFor(b.Target))
            {
                return false;
            }
            if (b.Target is Missile)
            {
                if (!IsEngageableTbm(c, b.Target) || !c.Own.HasAaMissile || c.Hq == null || !c.Hq.IsTargetBeingTracked(b.Target))
                {
                    return false;
                }
                return true;
            }
            if (!(b.Target is Aircraft))
            {
                return false;
            }
            bool fighting = b.Mode == BrainMode.Threat || b.Mode == BrainMode.MissileDefeat
                || (c.Own.Armed && (IsDogfight(b.Mode) || b.Mode == BrainMode.Bvr || b.Mode == BrainMode.MissileEngage));
            int i = b.FindContact(b.Target.persistentID.Id);
            bool assignedIntercept = c.Bot.Assignment != null
                && c.Bot.Assignment.Role == Pure.Director.MissionType.Intercept
                && c.Bot.Assignment.TargetId == b.Target.persistentID.Id;
            if (!fighting || i < 0 || (!b.Contacts[i].Fighter && !assignedIntercept)
                || !AllowedAirTarget(c, b.Contacts[i].Unit, b.Contacts[i].PosAt(c.Now), b.Contacts[i].Range))
            {
                return false;
            }
            if (float.IsNaN(b.TargetKeptSince))
            {
                b.TargetKeptSince = c.Now;
            }
            return c.Now - b.TargetKeptSince <= KeepTargetSeconds;
        }

        /// <summary>True when <paramref name="u"/> is an enemy Piledriver TBM or nuclear cruise missile this bot may intercept.</summary>
        internal static bool IsEngageableTbm(BrainContext c, Unit u)
        {
            if (!(u is Missile m) || m.disabled || m.NetworkHQ == null || m.NetworkHQ == c.Hq)
            {
                return false;
            }
            bool includeNukeCruise = DirectorConfig.InterceptNuclearCruise == null || DirectorConfig.InterceptNuclearCruise.Value;
            if (!Director.TargetGate.IsInterceptableTbm(m, includeNukeCruise))
            {
                return false;
            }
            Pure.Director.Assignment a = c.Bot.Assignment;
            if (a != null && a.SalvoDefence)
            {
                return Director.TargetGate.MissileInReach(c.Bot, m, FastMath.Distance(m.GlobalPosition(), c.Aircraft.GlobalPosition()));
            }
            if (a != null && a.Role == Pure.Director.MissionType.Intercept && a.TargetId == m.persistentID.Id)
            {
                return true;
            }
            if (BrainConfig.TbmInterceptEnabled == null || !BrainConfig.TbmInterceptEnabled.Value)
            {
                return false;
            }
            float minSkill = BrainConfig.TbmInterceptMinSkill != null
                ? BrainConfig.TbmInterceptMinSkill.Value
                : MissileIntercept.DefaultMinSkill;
            if (c.Skill < minSkill)
            {
                return false;
            }
            if (AI.Tactics.PilotProfile.Loadout(c.Bot).IsAwacs)
            {
                return false;
            }
            if (a != null && (a.Role == Pure.Director.MissionType.Strike || a.Role == Pure.Director.MissionType.Sead
                || a.Role == Pure.Director.MissionType.Soj || a.Role == Pure.Director.MissionType.Awacs))
            {
                return false;
            }
            return true;
        }

        private static Unit FindInterceptableTbm(BrainContext c)
        {
            FactionHQ hq = c.Hq;
            if (hq == null || hq.trackingDatabase == null)
            {
                return null;
            }
            Pure.Director.Assignment a = c.Bot.Assignment;
            // If Director explicitly assigned us to intercept a specific TBM, acquire it immediately.
            if (a != null && a.Role == Pure.Director.MissionType.Intercept && a.TargetId != 0
                && hq.trackingDatabase.TryGetValue(new PersistentID { Id = a.TargetId }, out TrackingInfo assignedInfo)
                && assignedInfo != null && assignedInfo.TryGetUnit(out Unit assignedUnit)
                && IsEngageableTbm(c, assignedUnit) && !BdaGuard.OutFor(assignedUnit))
            {
                return assignedUnit;
            }
            if (BrainConfig.TbmInterceptEnabled == null || !BrainConfig.TbmInterceptEnabled.Value)
            {
                return null;
            }
            float minSkill = BrainConfig.TbmInterceptMinSkill != null
                ? BrainConfig.TbmInterceptMinSkill.Value
                : MissileIntercept.DefaultMinSkill;
            if (c.Skill < minSkill)
            {
                return null;
            }
            if (a != null && (a.Role == Pure.Director.MissionType.Strike || a.Role == Pure.Director.MissionType.Sead
                || a.Role == Pure.Director.MissionType.Soj || a.Role == Pure.Director.MissionType.Awacs))
            {
                return null;
            }
            float maxRange = BrainConfig.TbmInterceptRangeMeters != null
                ? BrainConfig.TbmInterceptRangeMeters.Value
                : MissileIntercept.DefaultCapRangeMeters;
            bool includeNukeCruise = DirectorConfig.InterceptNuclearCruise == null || DirectorConfig.InterceptNuclearCruise.Value;
            List<Missile> cachedTbms = GetCachedHostileTbms(hq, c.Now, includeNukeCruise);
            if (cachedTbms.Count == 0)
            {
                return null;
            }
            var selfXZ = new Pure.Risk.XZ(c.Self.X, c.Self.Z);

            Unit best = null;
            float bestRange = float.MaxValue;
            for (int ti = 0; ti < cachedTbms.Count; ti++)
            {
                Missile m = cachedTbms[ti];
                if (m == null || m.disabled || BdaGuard.OutFor(m))
                {
                    continue;
                }
                if (!hq.trackingDatabase.TryGetValue(m.persistentID, out TrackingInfo info) || info == null)
                {
                    continue;
                }
                GlobalPosition mp = info.GetPosition();
                float range = Vec3.Distance(BrainContext.V(mp), c.Self);
                if (range > maxRange || range >= bestRange || (a != null && a.SalvoDefence && !Director.TargetGate.MissileInReach(c.Bot, m, range)))
                {
                    continue;
                }
                Vector3 mv = m.rb != null ? m.rb.linearVelocity : m.transform.forward * m.speed;
                var mXZ = new Pure.Risk.XZ(mp.x, mp.z);
                var mVel = new Vec3(mv.x, mv.y, mv.z);
                bool threatens = MissileIntercept.IsThreateningPoint(mXZ, mVel, selfXZ, maxRange);
                if (!threatens)
                {
                    foreach (Airbase ab in hq.GetAirbases())
                    {
                        if (ab == null || ab.disabled || ab.center == null) continue;
                        GlobalPosition abp = ab.center.GlobalPosition();
                        if (MissileIntercept.IsThreateningPoint(mXZ, mVel, new Pure.Risk.XZ(abp.x, abp.z), 120000f))
                        {
                            threatens = true;
                            break;
                        }
                    }
                }
                int inFlight = (int)info.missileAttacks;
                if (MissileIntercept.CanCapSelfIntercept(c.Skill, minSkill, range, maxRange, threatens, inFlight))
                {
                    bestRange = range;
                    best = m;
                }
            }
            return best;
        }

        internal static List<Missile> GetCachedHostileTbms(FactionHQ hq, float now, bool includeNukeCruise)
        {
            if (!TbmCache.TryGetValue(hq, out TbmCacheEntry entry))
            {
                entry = new TbmCacheEntry();
                TbmCache[hq] = entry;
            }
            if (now - entry.RefreshedAt < TbmCacheSeconds && now >= entry.RefreshedAt)
            {
                return entry.Missiles;
            }
            entry.RefreshedAt = now;
            entry.Missiles.Clear();
            List<FactionPicture.Entry<Missile>> known = FactionPicture.Of(hq).Missiles;
            for (int i = 0; i < known.Count; i++)
            {
                Missile m = known[i].Unit;
                if (m == null || m.disabled || m.NetworkHQ == null || m.NetworkHQ == hq)
                {
                    continue;
                }
                if (Director.TargetGate.IsInterceptableTbm(m, includeNukeCruise))
                {
                    entry.Missiles.Add(m);
                }
            }
            return entry.Missiles;
        }

        /// <summary>
        /// 0.15.7: the dogfight modes keep the bandit through a vanilla drop too. Vanilla clears a target untracked for 4 s, and the lookout's
        /// blind cone (behind the tail, under the wings) untracks a bandit 600 m behind in a turning fight; the WVR visual retention
        /// (24 + 2 × level s, then the extrapolated bandit) only works while the brain still has the target. An unarmed bot lets it go (winchester).
        /// </summary>
        internal static bool IsDogfight(BrainMode m) =>
            m == BrainMode.Merge || m == BrainMode.Wvr || m == BrainMode.Guns || m == BrainMode.GunsDefence;

        private static bool EveryFrameGeometry(BrainMode m)
        {
            return m == BrainMode.GunsDefence || m == BrainMode.MissileDefeat || m == BrainMode.Guns || m == BrainMode.Merge || m == BrainMode.Wvr;
        }

        private static Maneuver Fly(BrainContext c)
        {
            switch (c.B.Mode)
            {
                case BrainMode.GunsDefence:
                    return DefeatMode.FlyGunsDefence(c);
                case BrainMode.MissileDefeat:
                    return DefeatMode.FlyMissileDefeat(c);
                case BrainMode.Threat:
                    return DefeatMode.FlyThreat(c);
                case BrainMode.Separate:
                    return c.B.Reason == EgressMode.Reason ? EgressMode.Fly(c) : SeparateMode.Fly(c);
                case BrainMode.MissileEngage:
                case BrainMode.Bvr:
                    return BvrMode.Fly(c);
                case BrainMode.Stratobomb:
                    return StratobombMode.Fly(c);
                case BrainMode.Navigate:
                    return NavigateMode.Fly(c);
                default:
                    return WvrMode.Fly(c); // Merge, Guns, Wvr (Delegate never gets here)
            }
        }

        // ---------------------------------------------------------------- arbitration

        private static void Decide(BrainContext c)
        {
            using var perf = Perf.Stage(PerfStage.BrainDecide);
            PilotBrain b = c.B;
            int candidates = 0;
            RaidControl.Update(c);
            candidates |= DefeatMode.Candidates(c);
            int sep = SeparateMode.Candidate(c);
            if (sep == 0)
            {
                sep = EgressMode.Candidate(c);
            }
            candidates |= sep;
            candidates |= WvrMode.Candidates(c);
            candidates |= BvrMode.Candidates(c);
            candidates |= StratobombMode.Candidate(c);
            candidates |= NavigateMode.Candidate(c);
            b.Reasons[(int)BrainMode.Delegate] = ReasonDelegate;
            b.LastCandidates = candidates;
            double entered = b.Arbiter.EnteredAt;
            if (!b.Arbiter.Resolve(candidates, c.Now, BrainConfig.Arbiter, out BrainMode previous, WvrMode.HoldFight(c)))
            {
                b.Reason = b.Reasons[(int)b.Mode] ?? "";
                IntentPlanner.Update(c);
                return;
            }
            BrainMode now = b.Mode;
            b.Reason = b.Reasons[(int)now] ?? "";
            string traceReason = b.Reason;
            if (!BrainModes.IsFighting(now) && (previous == BrainMode.Wvr || previous == BrainMode.Merge || previous == BrainMode.Guns))
            {
                // V6: say why the fight ended.
                if (!string.IsNullOrEmpty(b.Wvr.DropReason))
                {
                    traceReason = b.Wvr.DropReason;
                }
                WvrMode.OnFightDropped(c);
            }
            IntentPlanner.Update(c);
            OnExit(c, previous, now);
            if (now == BrainMode.Delegate)
            {
                c.State.RestoreVanillaDisplayName();
            }
            else
            {
                c.State.SetBrainDisplayName(BrainModes.DisplayName(now));
            }

            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainMode);
            e.A = BrainModes.Name(now);
            e.B = traceReason;
            e.I0 = (object)b.Target != null && b.Target != null ? b.Target.persistentID.Id : 0;
            e.I1 = b.Arbiter.LastLosers;
            e.F0 = b.Geo.Valid ? b.Geo.Range : 0f;
            e.F1 = c.Speed;
            e.F2 = double.IsNegativeInfinity(entered) ? 0f : (float)(c.Now - entered);
            e.F3 = c.RadarAlt;
            e.F4 = (int)previous;
            TraceLog.Emit(ref e, c.Bot);
            Anomalies.OnModeSwitch(c.Bot, c.Now, (int)previous, (int)now, (uint)e.I0);
            if (e.I0 != 0)
            {
                Anomalies.OnTargetSwitch(c.Bot, c.Now, (uint)e.I0);
            }
        }

        /// <summary>A mode lost: release what it held.</summary>
        private static void OnExit(BrainContext c, BrainMode from, BrainMode to)
        {
            if (from == BrainMode.Threat && to != BrainMode.Threat)
            {
                if (to != BrainMode.MissileDefeat && to != BrainMode.GunsDefence)
                {
                    DefeatMode.EndReaction(c);
                }
            }
            if (BrainModes.IsDefensive(from) && !BrainModes.IsDefensive(to))
            {
                Executor.ReleaseCountermeasures(c);
            }
            if (from == BrainMode.Navigate && to == BrainMode.Delegate)
            {
                Executor.RestoreControls(c);
            }
            else if (!BrainModes.IsFighting(to) && BrainModes.IsFighting(from))
            {
                Risk.RiskRoutes.Rejoin(c.Bot, c.Aircraft);
                // Keep AuxSystems jammer/laser running across Delegate (orbit/transit); only release on Deactivate().
                Executor.ReleaseCountermeasures(c);
                FlightAssistControl.Restore(c);
                Executor.RestoreControls(c);
                BrainAccess.SetAllowAssessment(c.State, true);
                if (ValidateVanillaTarget(c))
                {
                    c.State.Vanilla5s();
                }
            }
            if (from == BrainMode.Guns || (from == BrainMode.Merge && to != BrainMode.Guns)) // V10: a head-on burst is fired in the merge mode
            {
                WvrMode.EndGuns(c);
            }
            if (from == BrainMode.Stratobomb && to != BrainMode.Stratobomb)
            {
                StratobombMode.OnExit(c);
            }
        }

        /// <summary>
        /// Clears vanilla's retained <c>currentTarget</c> when it is no longer permitted by <see cref="Director.TargetGate"/>
        /// (e.g. an air threat left over from <c>MissileDefeat</c> or a ground unit outside the bot's current Strike/SEAD task).
        /// Returns <c>true</c> when a disallowed target was cleared.
        /// </summary>
        internal static bool ValidateVanillaTarget(BrainContext c)
        {
            return ValidateVanillaTarget(c.Bot, c.State);
        }

        internal static bool ValidateVanillaTarget(BotState bot, NucleusCombatState state)
        {
            if (bot == null || state == null)
            {
                return false;
            }
            Unit vt = BrainAccess.GetTarget(state);
            if ((object)vt == null || vt == null)
            {
                return false;
            }
            if (Director.TargetGate.IsTargetStillAllowed(bot, vt))
            {
                return false;
            }
            BrainAccess.SetTarget(state, null);
            BrainAccess.SetWeaponInfo(state, null);
            BrainAccess.ResetTimeWithoutTarget(state);
            if (ReferenceEquals(bot.Brain.Target, vt))
            {
                bot.Brain.Target = null;
                bot.Brain.TargetKeptSince = float.NaN;
            }
            return true;
        }

        // ---------------------------------------------------------------- faults and traces

        public static void Fault(NucleusCombatState s, string where, Exception e)
        {
            BotState bot = s.Bot;
            PatchGuard.Report("Brain." + where, e, bot != null ? bot.Aircraft : null);
            if (bot == null)
            {
                return;
            }
            PilotBrain b = bot.Brain;
            b.Faults++;
            var t = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainFault);
            t.A = where;
            t.B = e.GetType().Name;
            t.I0 = b.Faults;
            TraceLog.Emit(ref t, bot);
            if (b.Faults >= BrainConfig.FaultLimit.Value && !b.Disabled)
            {
                b.Disabled = true;
                try
                {
                    Deactivate(s);
                }
                catch
                {
                    // the bot is handed to vanilla either way
                }
                ModLog.Warn(Subsystem.Brain, "Brain switched off for " + bot.Label + " after " + b.Faults + " faults; vanilla flies it.");
            }
        }

        public static void TraceRoll(BrainContext c, string what, string result, float p, float roll)
        {
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainRoll);
            e.A = what;
            e.B = result;
            e.F0 = p;
            e.F1 = roll;
            TraceLog.Emit(ref e, c.Bot);
        }
    }
}

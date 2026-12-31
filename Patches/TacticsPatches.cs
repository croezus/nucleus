using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.AI.Director;
using Nucleus.AI.Tactics;
using Nucleus.AI.Vanilla;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.Patches
{
    // Hooks of the brain bots in the vanilla combat state (phase 2 origin). Signatures and field names: IL 0.34.6.
    // 0.16.0: the vanilla-pilot tuning (target choice, evade modes, gun error, idle patrol) is in shelved/; what stays feeds the brain:
    // RWR spikes and locks, own missiles, the BDA hold on vanilla shots, missile alerts, the evade takeover, the MissileAlert fix.
    // One class per feature: a game update that breaks one leaves the others working.

    /// <summary>2.1: remember who paints us (vanilla RWR handler, subscribed while in the combat state).</summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), "AICombat_OnRadarWarning")]
    internal static class RadarWarningPatch
    {
        private static void Postfix(Aircraft ___aircraft, Aircraft.OnRadarWarning source)
        {
            try
            {
                if (source.emitter is Missile missile)
                {
                    // 0.14.0: an ARH seeker's terminal ping (the missile is the emitter, never "detected"); players hear it on the RWR.
                    BotState target = BotRegistry.Get(___aircraft);
                    if (target != null)
                    {
                        AI.Sensors.PreWarning.OnPitbull(target, missile);
                    }
                    return;
                }
                if (!source.detected || (object)source.emitter == null || !BrainConfig.On)
                {
                    return;
                }
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot != null)
                {
                    float now = Time.timeSinceLevelLoad;
                    bot.Tactics.MarkPainter(source.emitter.persistentID.Id, now);
                    if (BrainConfig.On)
                    {
                        bot.Brain.OnSpike(source.emitter, now);
                        if (source.isTarget)
                        {
                            bot.Brain.OnLock(source.emitter, now);
                            if (!(source.emitter is Aircraft) && !(source.emitter is Missile))
                            {
                                AI.Director.JamCoordinator.RequestJam(
                                    ___aircraft.NetworkHQ,
                                    source.emitter,
                                    Pure.Director.JamRequestReason.LockedBySam,
                                    bot.Id,
                                    priority: 85f,
                                    ttlSeconds: 18f);
                            }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("AICombat_OnRadarWarning.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>2.1: our own missiles in flight, to tell "someone else's missile" on a target; the launch goes to the trace.</summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), "AICombat_OnRegisterMissile")]
    internal static class RegisterMissilePatch
    {
        private static void Postfix(Aircraft ___aircraft, Missile e)
        {
            try
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot == null || e == null)
                {
                    return;
                }
                List<Missile> own = bot.Tactics.OwnMissiles;
                if (own.Count >= 16)
                {
                    for (int i = own.Count - 1; i >= 0; i--)
                    {
                        if (own[i] == null || own[i].disabled)
                        {
                            own.RemoveAt(i);
                        }
                    }
                }
                own.Add(e);
                MissileDefence.OnLaunch(bot, e); // trace only: written with Tactics off too (vanilla baseline)
                MissileFlightBook.OnLaunch(___aircraft, e);
                if (UnitRegistry.TryGetUnit(e.targetID, out Unit tgt))
                {
                    AI.Director.FactionDirector.OnRaidLaunch(bot, tgt);
                }
                if (tgt != null && !(tgt is Aircraft) && !(tgt is Missile))
                {
                    AI.Risk.RiskRoutes.CompleteCheckpoint(bot, Pure.Risk.CheckpointKind.Launch);
                    AI.Director.FactionDirector.OnSalvoMissileLaunched(bot, e, tgt);
                }
                if (BrainConfig.On)
                {
                    bot.Brain.OnOwnLaunch(e, Time.timeSinceLevelLoad);
                }
            }
            catch (Exception ex)
            {
                PatchGuard.Report("AICombat_OnRegisterMissile.Postfix", ex, ___aircraft);
            }
        }
    }

    [HarmonyPatch(typeof(AIPilotCombatModes), "AICombat_OnDeregisterMissile")]
    internal static class DeregisterMissilePatch
    {
        private static void Postfix(Aircraft ___aircraft, Missile e)
        {
            try
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot == null || e == null)
                {
                    return;
                }
                bot.Tactics.OwnMissiles.Remove(e);
                MissileFlightBook.OnDeregister(e);
                TraceMissileGone(bot, e);
                BdaGuard.OnOwnMissileEnd(bot, e);
            }
            catch (Exception ex)
            {
                PatchGuard.Report("AICombat_OnDeregisterMissile.Postfix", ex, ___aircraft);
            }
        }

        private const string TargetAlive = "alive";
        private const string TargetOut = "out";
        private const string TargetUnknown = "unknown";

        /// <summary>
        /// One of the bot's own missiles was deregistered (it detonated or was removed): the shooter-side end of the missile, written
        /// with or without Tactics so vanilla runs have it too. Not written for missiles still flying when the shooter leaves combat.
        /// </summary>
        private static void TraceMissileGone(BotState bot, Missile missile)
        {
            var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.MissileGone);
            e.A = missile.GetSeekerType();
            e.I0 = missile.persistentID.Id;
            e.I1 = missile.targetID.Id;
            e.F0 = missile.timeSinceSpawn;
            e.F1 = float.NaN;
            e.F2 = missile.speed;
            e.F3 = AI.Terrain.TerrainMap.HeightAbove(missile.GlobalPosition());
            if (!UnitRegistry.TryGetUnit(missile.targetID, out Unit target) || (object)target == null)
            {
                e.B = missile.targetID.Id != 0 ? TargetOut : TargetUnknown;
            }
            else if (target == null || target.disabled)
            {
                e.B = TargetOut;
            }
            else
            {
                e.B = TargetAlive;
                e.F1 = Vector3.Distance(missile.transform.position, target.transform.position);
            }
            TraceLog.Emit(ref e, bot);
        }
    }

    /// <summary>
    /// BDA hold: skip the vanilla missile shot at a target our own missile just hit or whose pilot is out. Only the firing frames
    /// (<c>checkMode == false</c>) are skipped; the 1 s check frames run as vanilla, and the next 5 s target pass moves on (the target
    /// scores 0 there). What a skipped firing frame loses: the lead update of <c>destination</c> for this frame and the shot.
    /// Tracker #92: also skipped when vanilla's nose angle is stale (it is refreshed by the 1 s check only, which does not run while the
    /// brain flies); vanilla then goes back to <c>FlyingToTarget</c>, whose next check renews the angle and the aim point.
    /// </summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), "UseMissiles")]
    internal static class UseMissilesBdaPatch
    {
        private static bool Prefix(AIPilotCombatModes __instance, bool checkMode, Aircraft ___aircraft, Unit ___currentTarget,
            WeaponInfo ___currentWeaponInfo, float ___targetAngle)
        {
            if (checkMode || (object)___currentTarget == null)
            {
                return true;
            }
            try
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot == null)
                {
                    return true;
                }
                if (AngleIsStale(___aircraft, ___currentTarget, ___currentWeaponInfo, ___targetAngle))
                {
                    AgFireGate.TraceHold(bot, ___aircraft, ___currentTarget, ___currentWeaponInfo, AgFireGate.ReasonBoresight);
                    CombatModesAccess.TrySetAttackMode(__instance, CombatModesAccess.FlyingToTargetMode);
                    return false;
                }
                if (AgFireGate.Allows(bot, ___aircraft, ___currentTarget, out string reason))
                {
                    if (AgFireGate.CruiseHeightOk(bot, ___aircraft, ___currentWeaponInfo, ___targetAngle))
                    {
                        return true;
                    }
                    reason = AgFireGate.ReasonLaunchClimb;
                }
                if (!(___currentTarget is Aircraft) || ReferenceEquals(reason, AgFireGate.ReasonIrLowPk))
                {
                    WeaponStation station = ___aircraft.weaponManager != null ? ___aircraft.weaponManager.currentWeaponStation : null;
                    AgFireGate.TraceHold(bot, ___aircraft, ___currentTarget, station != null ? station.WeaponInfo : null, reason);
                }
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("UseMissiles.Bda.Prefix", e, ___aircraft);
                return true;
            }
        }

        private static bool AngleIsStale(Aircraft aircraft, Unit target, WeaponInfo weapon, float storedAngle)
        {
            if (weapon == null || target == null || target.disabled || aircraft.NetworkHQ == null
                || storedAngle >= weapon.targetRequirements.minAlignment
                || !aircraft.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition known))
            {
                return false;
            }
            float live = Vector3.Angle(known - aircraft.GlobalPosition(), aircraft.transform.forward);
            bool vanillaRefreshes = weapon.muzzleVelocity > 0f && target.rb != null; // IL 0.35: computed again in the firing frame
            return Pure.Tactics.LaunchAngle.IsStaleShot(storedAngle, live, weapon.targetRequirements.minAlignment, vanillaRefreshes);
        }
    }

    /// <summary>
    /// Tracker #59: vanilla refuses a level bomb drop only under 8 s of fall, but a GPO-N needs 8 s (1.5 kt) or 16 s (250 kt) to arm.
    /// About to drop a nuclear bomb too low: break the attack off like vanilla does and come back higher.
    /// </summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), "UseBombs")]
    internal static class UseBombsArmingPatch
    {
        private const float BreakOffSeconds = 15f; // vanilla's own value in UseBombs
        private const float AfterDropSeconds = 4f;

        private static bool Prefix(AIPilotCombatModes __instance, bool checkMode, Aircraft ___aircraft, Unit ___currentTarget,
            WeaponInfo ___currentWeaponInfo, float ___bombLastDropped, ref float ___breakOffTimer, ref bool ___allowTargetAssessment)
        {
            if (checkMode || (object)___currentWeaponInfo == null || !___currentWeaponInfo.nuclear || ___currentTarget == null)
            {
                return true;
            }
            try
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot == null || Time.timeSinceLevelLoad - ___bombLastDropped < AfterDropSeconds)
                {
                    return true;
                }
                // The same prediction as vanilla UseBombs.
                Vector3 toTarget = ___currentTarget.transform.position - ___aircraft.transform.position;
                Vector3 velocity = ___aircraft.rb.linearVelocity + ___aircraft.transform.forward * ___currentWeaponInfo.muzzleVelocity;
                float fall = Kinematics.FallTime(-toTarget.y - ___currentWeaponInfo.airburstHeight, velocity.y);
                toTarget.y = 0f;
                float overhead = toTarget.magnitude / Mathf.Max(Vector3.Dot(velocity, toTarget.normalized), 1f);
                if (!StratobombLogic.LevelDropTooLow(overhead, fall, CapabilityReader.ArmDelayOf(___currentWeaponInfo))
                    || !CombatModesAccess.TrySetAttackMode(__instance, CombatModesAccess.BreakOffMode))
                {
                    return true;
                }
                ___breakOffTimer = BreakOffSeconds;
                ___allowTargetAssessment = true;
                AgFireGate.TraceHold(bot, ___aircraft, ___currentTarget, ___currentWeaponInfo, AgFireGate.ReasonNukeArm);
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("UseBombs.Arming.Prefix", e, ___aircraft);
                return true;
            }
        }
    }

    /// <summary>
    /// Trace only: vanilla launches an ARAD in line of sight only; <c>ag_hold</c> with <c>obscured</c> shows a target in range behind terrain.
    /// </summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), "FlyToTarget")]
    internal static class AradObscuredPatch
    {
        private static void Postfix(bool checkMode, Aircraft ___aircraft, Unit ___currentTarget, WeaponInfo ___currentWeaponInfo,
            bool ___targetObscured, float ___targetDist)
        {
            if (!checkMode || !___targetObscured || ___currentTarget == null || ___currentWeaponInfo == null || ___currentTarget is Aircraft)
            {
                return;
            }
            try
            {
                if (___currentWeaponInfo.effectiveness.antiRadar < Pure.Director.Capability.ArmMinAntiRadar
                    || ___targetDist > ___currentWeaponInfo.targetRequirements.maxRange)
                {
                    return;
                }
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot != null)
                {
                    AgFireGate.TraceHold(bot, ___aircraft, ___currentTarget, ___currentWeaponInfo, AgFireGate.ReasonObscured);
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("FlyToTarget.AradObscured.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>2.2: a missile became known — schedule the pilot's reaction by seeker type and skill.</summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), "AICombat_OnMissileAlert")]
    internal static class MissileAlertPatch
    {
        private static void Postfix(Aircraft ___aircraft, MissileWarning.OnMissileWarning e)
        {
            try
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot == null)
                {
                    return;
                }
                if (!TacticsConfig.On(TacticsConfig.MissileDefence) && !BrainConfig.OnFeature(BrainConfig.MissileDefeat))
                {
                    return;
                }
                MissileDefence.OnAlert(bot, e.missile);
            }
            catch (Exception ex)
            {
                PatchGuard.Report("AICombat_OnMissileAlert.Postfix", ex, ___aircraft);
            }
        }
    }

    /// <summary>
    /// The brain owns missile defence: vanilla must not evade in delegate frames, and the vanilla reaction must not latch before the
    /// brain's own choice (0.16.0: the phase 2 vanilla evade tuning is shelved).
    /// </summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), "RunEvadeMode")]
    internal static class RunEvadeModePatch
    {
        private static void Prefix(Aircraft ___aircraft, ref float ___missileReactTime)
        {
            try
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot != null && bot.Brain.Active && BrainConfig.OnFeature(BrainConfig.MissileDefeat))
                {
                    ___missileReactTime = -1f;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("RunEvadeMode.Prefix", e, ___aircraft);
            }
        }
    }

    /// <summary>
    /// 2.5: vanilla subscribes <c>AICombat_OnMissileAlert</c> in the constructor and removes it in <c>LeaveState</c>, so a bot that
    /// left the combat state (landing, re-takeoff) loses its missile reaction delay. Re-subscribe on entering.
    /// </summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.EnterState))]
    internal static class MissileAlertResubscribePatch
    {
        private static void Postfix(AIPilotCombatModes __instance, Pilot pilot)
        {
            try
            {
                if (!TacticsConfig.On(TacticsConfig.FixMissileAlert) || pilot == null || pilot.aircraft == null)
                {
                    return;
                }
                if (MissileAlertFix.EnsureSubscribed(__instance, pilot.aircraft))
                {
                    BotState bot = BotRegistry.Get(pilot.aircraft);
                    var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.Fix);
                    e.A = "missile_alert";
                    e.B = "resubscribed";
                    TraceLog.Emit(ref e, bot);
                    ModLog.Info(Subsystem.Tactics, "Missile-warning handler re-subscribed for " + (bot != null ? bot.Label : pilot.aircraft.name)
                        + " (vanilla removed it in LeaveState).");
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("EnterState.MissileAlertFix.Postfix", e, pilot != null ? pilot.aircraft : null);
            }
        }
    }

    /// <summary>
    /// Caps excessive vanilla laser-guided rocket salvos (AGR-18 Lynchpin / AGR-24 Kingpin) on non-air-defence, non-ship
    /// targets for AI bots while keeping full salvos against SPAAGs, IR/radar SAMs, and warships. Cruise missiles are shared
    /// out by air defence and value (<see cref="ShareCruiseMissiles"/>), glide bombs to one per ground vehicle where nothing is likely to intercept it.
    /// </summary>
    [HarmonyPatch(typeof(CombatAI), nameof(CombatAI.LookForMissileTargets))]
    internal static class RocketSalvoPatch
    {
        private static readonly Dictionary<Unit, int> Counts = new Dictionary<Unit, int>(16);

        /// <summary>Most missiles of one station that a raid fires at its target.</summary>
        private const int RaidSalvo = 8;

        private static void Postfix(Aircraft aircraft, Unit currentTarget, WeaponStation weaponStation, List<Unit> outTargets)
        {
            try
            {
                if (aircraft == null || weaponStation == null || weaponStation.WeaponInfo == null
                    || outTargets == null || outTargets.Count == 0)
                {
                    return;
                }
                BotState bot = BotRegistry.Get(aircraft);
                if (bot == null)
                {
                    return;
                }
                using var perf = Perf.Stage(PerfStage.PatchesMissileTargets);
                WeaponInfo wi = weaponStation.WeaponInfo;
                if (currentTarget != null && wi.effectiveness.antiRadar >= Pure.Director.Capability.ArmMinAntiRadar
                    && AI.Risk.RiskRoutes.ForcedSead(bot, currentTarget.persistentID.Id))
                {
                    // SP2: one pass at a StratoLance, so every ARAD of the station goes at its radar.
                    outTargets.Clear();
                    for (int i = 0; i < weaponStation.Ammo; i++)
                    {
                        outTargets.Add(currentTarget);
                    }
                    return;
                }
                if (currentTarget != null && wi.missile && !wi.glideBomb && AI.Brain.RaidControl.OnSurfaceRaid(bot)
                    && AI.Brain.RaidControl.IsRaidTarget(bot, currentTarget))
                {
                    // BZ2: one pass, so the whole salvo goes at the target of the raid.
                    outTargets.Clear();
                    for (int i = 0; i < Math.Min(weaponStation.Ammo, RaidSalvo); i++)
                    {
                        outTargets.Add(currentTarget);
                    }
                    return;
                }
                // 0.22.6: move convoy Air Defence units (Anvil, AeroSentry, SAMs) to the front of A-G missile salvo lists.
                if (wi.missile && wi.effectiveness.antiSurface > 0f && outTargets.Count > 1)
                {
                    // Guns shoot light glide bombs down, so they are not moved to the front for them (tracker #147) but taken out (BL2).
                    bool notAtGuns = wi.glideBomb && AI.Director.CapabilityReader.Facts(wi, weaponStation.Ammo).IsLightGlideBomb;
                    int write = 0;
                    for (int i = 0; i < outTargets.Count; i++)
                    {
                        Unit u = outTargets[i];
                        bool isAd = u != null && !(u is Aircraft) && !(u is Ship)
                            && (AI.Risk.AirDefenceTypes.Of(u).Length > 0
                                || (u.definition != null && (u.definition.roleIdentity.antiAir >= 0.35f || u.definition.typeIdentity.radar > 0f)))
                            && !(notAtGuns && AI.Director.TargetGate.IsGunAirDefence(u));
                        if (isAd)
                        {
                            if (i != write)
                            {
                                outTargets.RemoveAt(i);
                                outTargets.Insert(write, u);
                            }
                            write++;
                        }
                    }
                    if (notAtGuns)
                    {
                        DropGuns(outTargets);
                    }
                }
                if (Pure.Tactics.RocketSalvo.IsVolleyMissile(wi.overHorizon, wi.missile, wi.nuclear, wi.effectiveness.antiSurface,
                    wi.effectiveness.antiRadar, wi.targetRequirements.maxRange))
                {
                    ShareCruiseMissiles(aircraft, currentTarget, weaponStation, outTargets);
                    return;
                }
                if (outTargets.Count <= 1)
                {
                    return;
                }
                if (wi.glideBomb)
                {
                    CapGlideBombs(aircraft, wi, outTargets);
                    return;
                }
                if (outTargets.Count <= 2 || !AI.Director.CapabilityReader.IsLaserStore(wi))
                {
                    return;
                }
                Counts.Clear();
                for (int i = 0; i < outTargets.Count; i++)
                {
                    Unit u = outTargets[i];
                    if (u == null)
                    {
                        continue;
                    }
                    Counts.TryGetValue(u, out int seen);
                    float antiAir = u.definition != null ? u.definition.roleIdentity.antiAir : 0f;
                    float dmgTol = u.definition != null ? u.definition.damageTolerance : 1f;
                    bool isShip = u is Ship;
                    int cap = Pure.Tactics.RocketSalvo.CapAttacks(true, antiAir, dmgTol, isShip, outTargets.Count);
                    if (seen >= cap)
                    {
                        outTargets.RemoveAt(i);
                        i--;
                    }
                    else
                    {
                        Counts[u] = seen + 1;
                    }
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("CombatAI.LookForMissileTargets.RocketSalvo.Postfix", e, aircraft);
            }
        }

        /// <summary>Takes the guns out of a volley of light glide bombs (BL2), unless there is nothing else in it.</summary>
        private static void DropGuns(List<Unit> targets)
        {
            int guns = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                guns += RefusedForGlideBomb(targets[i]) ? 1 : 0;
            }
            if (guns == 0 || guns == targets.Count)
            {
                return;
            }
            for (int i = targets.Count - 1; i >= 0; i--)
            {
                if (RefusedForGlideBomb(targets[i]))
                {
                    targets.RemoveAt(i);
                }
            }
        }

        private static bool RefusedForGlideBomb(Unit u)
            => u != null && !(u is Aircraft) && Pure.Tactics.AgShotPk.GlideBombRefused(true, AI.Director.TargetGate.IsGunAirDefence(u), u is Ship);

        private static readonly List<Unit> CruiseTargets = new List<Unit>(16);
        private static readonly List<int> CruiseWanted = new List<int>(16);

        /// <summary>
        /// Rewrites the salvo of an over-horizon missile or the Tusko-B (tracker #108). Vanilla gives every target one missile, whatever defends it; here a
        /// defended, hard or valuable one gets two to four, an undefended soft one still one, and no target more than the ammunition allows.
        /// The attacked target comes first, then air defence, then by value.
        /// </summary>
        private static void ShareCruiseMissiles(Aircraft aircraft, Unit currentTarget, WeaponStation station, List<Unit> outTargets)
        {
            FactionHQ hq = aircraft.NetworkHQ;
            if (hq == null || station.Ammo <= 0)
            {
                return;
            }
            CruiseTargets.Clear();
            CruiseWanted.Clear();
            Counts.Clear();
            for (int i = 0; i < outTargets.Count; i++)
            {
                Unit u = outTargets[i];
                if (u == null)
                {
                    continue;
                }
                if (!Counts.TryGetValue(u, out int seen))
                {
                    CruiseTargets.Add(u);
                }
                Counts[u] = seen + 1;
            }
            if (CruiseTargets.Count == 0)
            {
                return;
            }
            CruiseTargets.Sort((a, b) =>
            {
                int byRank = SalvoRank(b, currentTarget).CompareTo(SalvoRank(a, currentTarget));
                return byRank != 0 ? byRank : a.persistentID.Id.CompareTo(b.persistentID.Id);
            });
            GlobalPosition self = aircraft.GlobalPosition();
            var selfXZ = new Pure.Risk.XZ(self.x, self.z);
            bool ballistic = AI.Director.CapabilityReader.Facts(station.WeaponInfo, 1).Ballistic;
            int firstCover = 0, firstRounds = 0, firstOnTheWay = 0;
            for (int i = 0; i < CruiseTargets.Count; i++)
            {
                Unit u = CruiseTargets[i];
                TrackingInfo track = hq.GetTrackingData(u.persistentID);
                GlobalPosition up = track != null ? track.GetPosition() : u.GlobalPosition();
                var targetXZ = new Pure.Risk.XZ(up.x, up.z);
                bool isShip = u is Ship;
                UnitDefinition def = u.definition;
                float tolerance = def != null ? def.damageTolerance : 1f;
                bool isHard = isShip || tolerance >= Pure.Tactics.RocketSalvo.HeavyTargetDamageTolerance
                    || (def != null && (def.typeIdentity.strategic > 0f || def.value >= Pure.Tactics.RocketSalvo.ValuableTarget));
                int rounds;
                int cover;
                int vanilla = Counts[u];
                if (ballistic)
                {
                    cover = AI.Director.TargetGate.HasBallisticDefence(hq, targetXZ) ? 1 : 0;
                    rounds = Pure.Tactics.RocketSalvo.CruiseRounds(cover, false);
                }
                else
                {
                    cover = AI.Director.TargetGate.CountCoveringAd(hq, selfXZ, targetXZ);
                    vanilla = Pure.Tactics.RocketSalvo.CapCruiseSalvo(true, false, isShip, isHard, tolerance, cover, vanilla);
                    rounds = Pure.Tactics.RocketSalvo.CruiseRounds(cover, isHard);
                }
                int onTheWay = track != null ? Math.Max(0, (int)track.missileAttacks) : 0;
                CruiseWanted.Add(Pure.Tactics.RocketSalvo.CruiseNeed(rounds, vanilla, onTheWay));
                if (i == 0)
                {
                    firstCover = cover;
                    firstRounds = rounds;
                    firstOnTheWay = onTheWay;
                }
            }
            Pure.Tactics.RocketSalvo.ShareCruise(CruiseWanted, station.Ammo);
            outTargets.Clear();
            for (int i = 0; i < CruiseTargets.Count; i++)
            {
                for (int n = 0; n < CruiseWanted[i]; n++)
                {
                    outTargets.Add(CruiseTargets[i]);
                }
            }
            if (TraceLog.SessionOpen)
            {
                Unit first = CruiseTargets[0];
                var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.VolleyShare);
                e.A = station.WeaponInfo.shortName;
                e.B = first.definition != null ? first.definition.unitName : null;
                e.I0 = first.persistentID.Id;
                e.I1 = station.Ammo;
                e.I2 = CruiseTargets.Count;
                e.F0 = firstCover;
                e.F1 = firstRounds;
                e.F2 = firstOnTheWay;
                e.F3 = CruiseWanted[0];
                e.F4 = outTargets.Count;
                TraceLog.Emit(ref e, BotRegistry.Get(aircraft));
            }
            CruiseTargets.Clear();
            Counts.Clear();
        }

        private static float SalvoRank(Unit u, Unit currentTarget)
        {
            if (ReferenceEquals(u, currentTarget))
            {
                return float.MaxValue;
            }
            float value = u.definition != null ? u.definition.value : 0f;
            return AI.Risk.AirDefenceTypes.Of(u).Length > 0 ? 100000f + value : value;
        }

        /// <summary>
        /// Drops repeated entries of a vehicle over its cap. The first entry of every target stays: vanilla fires without a target
        /// when the list is empty.
        /// </summary>
        private static void CapGlideBombs(Aircraft aircraft, WeaponInfo wi, List<Unit> outTargets)
        {
            Counts.Clear();
            for (int i = 0; i < outTargets.Count; i++)
            {
                Unit u = outTargets[i];
                if (u == null)
                {
                    continue;
                }
                Counts.TryGetValue(u, out int seen);
                // Only a repeat asks for the cap: the air-defence scan is skipped for targets with one bomb.
                if (seen > 0 && seen >= AI.Director.TargetGate.GlideBombCap(aircraft, u, wi, outTargets.Count))
                {
                    outTargets.RemoveAt(i);
                    i--;
                }
                else
                {
                    Counts[u] = seen + 1;
                }
            }
        }
    }
}

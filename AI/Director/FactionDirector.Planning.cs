using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Collections;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Director
{
    internal static partial class FactionDirector
    {
        // ------------------------------------------------------------------ planning

        /// <summary>Free airborne bots of the faction (in the combat state, fuel above the minimum, some role they can fly).</summary>
        private static void CollectCandidates(DirectorState s, double now)
        {
            Candidates.Clear();
            CandidateBots.Clear();
            IReadOnlyList<BotState> bots = BotRegistry.All;
            float minFuel = DirectorConfig.MinFuel.Value;
            bool planned = DirectorConfig.Fuel.Value == FuelMode.Planned;
            bool seadWork = SeadWorkOpen(s);
            for (int i = 0; i < bots.Count; i++)
            {
                BotState bot = bots[i];
                Aircraft aircraft = bot.Aircraft;
                Pilot pilot = bot.Pilot;
                if (!bot.IsDirectorCombatant || bot.DeathReported || bot.Assignment != null || bot.Brain.ShouldRtb || bot.UpgradeRtb
                    || aircraft == null || pilot == null || aircraft.NetworkHQ != s.Hq)
                {
                    continue;
                }
                bool inCombat = bot.IsPlane
                    ? pilot.AICombatState != null && ReferenceEquals(pilot.currentState, pilot.AICombatState)
                    : pilot.AIHeloCombatState != null && ReferenceEquals(pilot.currentState, pilot.AIHeloCombatState);
                if (!inCombat)
                {
                    continue;
                }
                // Phase 11: with planned fuel a type with engine data is checked per request (PackagePlanner.Fill); a sortie spawned with
                // fuel for a short mission is below the flat minimum from the start.
                FuelSpec spec = planned && aircraft.definition != null ? AirframeCatalog.FuelOf(aircraft.definition) : default;
                if (!spec.Known && aircraft.GetFuelLevel() < minFuel)
                {
                    continue;
                }
                if (Element.ElementController.Busy(bot))
                {
                    continue; // phase 6: a pair that is fighting is not diverted
                }
                Capability cap = CapabilityReader.Of(aircraft);
                if (!cap.Any)
                {
                    continue;
                }
                GlobalPosition p = aircraft.GlobalPosition();
                float speed = DefaultSpeed;
                AircraftParameters ap = aircraft.GetAircraftParameters();
                if (ap != null && ap.maxSpeed > 0f)
                {
                    speed = Mathf.Max(DefaultSpeed, ap.maxSpeed * 0.6f);
                }
                if (bot.SpawnRequestId == 0 && SortieFactory.TryGetSpawnIntent(bot.Id, out int intentReq, out MissionType intentRole))
                {
                    bot.SpawnRequestId = intentReq;
                    bot.SpawnRole = intentRole;
                    bot.OriginalRequestId = intentReq;
                    bot.OriginalRole = intentRole;
                }
                if (bot.SpawnRequestId != 0 && !s.Queue.TakesAircraft(bot.SpawnRequestId))
                {
                    bot.SpawnRequestId = 0;
                    bot.SpawnRole = MissionType.None;
                }
                bot.Refused.Prune(now);
                var pc = new PlanCandidate
                {
                    Refused = bot.Refused.Any ? bot.Refused : null,
                    Id = bot.Id,
                    Pos = new XZ(p.x, p.z),
                    Speed = speed,
                    Cap = cap,
                    SpawnRequestId = bot.SpawnRequestId,
                    SpawnRole = bot.SpawnRole,
                    OperationId = now < bot.OperationUntil ? bot.OperationId : 0,
                    IsHelo = bot.IsCombatHelo,
                    AttackHelo = SortieFactory.IsAttackHelo(aircraft.definition),
                    IsSupportAirframe = bot.Scorecard.IsSupportAirframe,
                    KeepForSead = seadWork && now < bot.KeepForSeadUntil && cap.ArmStores > 0,
                };
                if (aircraft.definition != null)
                {
                    pc.HasRoles = AirframeCatalog.TryGet(aircraft.definition, out pc.Roles);
                    pc.Kinematics = AirframeCatalog.CombatKinematicsOf(aircraft.definition);
                    pc.WorthCost = AirframeCatalog.WorthCostOf(aircraft.definition);
                    pc.Fuel = spec.Known ? spec : AirframeCatalog.FuelOf(aircraft.definition);
                    pc.FuelKg = aircraft.GetFuelLevel() * pc.Fuel.Capacity;
                }
                Candidates.Add(pc);
                CandidateBots[bot.Id] = bot;
                SortieFactory.OnCandidate(bot.Id);
            }
        }

        /// <summary>A bot released from SEAD with anti-radar missiles left waits this long for other SEAD work (SP3), s.</summary>
        private const double KeepForSeadSeconds = 60.0;

        /// <summary>Whether a SEAD request wants aircraft or a flying package has a free SEAD slot.</summary>
        private static bool SeadWorkOpen(DirectorState s)
        {
            IReadOnlyList<MissionRequest> items = s.Queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Type == MissionType.Sead && s.Queue.TakesAircraft(items[i].Id))
                {
                    return true;
                }
            }
            for (int i = 0; i < s.Packages.Count; i++)
            {
                List<PackageSlot> slots = s.Packages[i].Slots;
                for (int k = 0; k < slots.Count; k++)
                {
                    if (slots[k].Role == MissionType.Sead && slots[k].Free)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>One step per bot that is worth a look.</summary>
        private static IEnumerator<PerfStage> EvaluateUpgrades(DirectorState s, double now)
        {
            if (!DirectorConfig.ExclusiveSorties
                || (DirectorConfig.AllowUpgradeRtb != null && !DirectorConfig.AllowUpgradeRtb.Value))
            {
                yield break;
            }
            var tuning = new UpgradeTuning
            {
                MinFlightSeconds = DirectorConfig.UpgradeMinFlightSeconds != null ? DirectorConfig.UpgradeMinFlightSeconds.Value : 180f,
                LowImpactSeconds = DirectorConfig.UpgradeLowImpactSeconds != null ? DirectorConfig.UpgradeLowImpactSeconds.Value : 240f,
                SuitabilityRatio = DirectorConfig.UpgradeSuitabilityRatio != null ? DirectorConfig.UpgradeSuitabilityRatio.Value : 1.55f,
                LowImpactSuitabilityRatio = 1.25f,
                CooldownSeconds = DirectorConfig.UpgradeCooldownSeconds != null ? DirectorConfig.UpgradeCooldownSeconds.Value : 90f,
                StrikeHoldSeconds = UpgradeTuning.Default.StrikeHoldSeconds,
            };
            float sinceFaction = (float)(now - s.LastUpgradeRtbAt);
            if (sinceFaction < tuning.CooldownSeconds)
            {
                yield break;
            }

            IReadOnlyList<BotState> bots = BotRegistry.All;
            int activeUpgrades = 0;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState b = bots[i];
                if (b != null && !b.DeathReported && b.UpgradeRtb && b.Aircraft != null && b.Aircraft.NetworkHQ == s.Hq)
                {
                    if (b.IsPlane && !IdleLanding.CanLand(b))
                    {
                        b.UpgradeRtb = false; // a setting changed: it would never land and block every further upgrade
                        continue;
                    }
                    activeUpgrades++;
                }
            }
            if (activeUpgrades >= 1)
            {
                yield break;
            }
            Array.Clear(BestSuitability, 0, BestSuitability.Length);

            string posture = DirectorConfig.PrioritySet.Value;
            bool hasOpenDemands = s.Demands.Count > 0;
            bool contested = EnemyAir.Count > 0;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState bot = bots[i];
                Aircraft aircraft = bot.Aircraft;
                if (!bot.IsDirectorCombatant || bot.DeathReported || bot.UpgradeRtb || bot.Brain.ShouldRtb
                    || aircraft == null || aircraft.disabled || aircraft.NetworkHQ != s.Hq || aircraft.definition == null)
                {
                    continue;
                }
                if (bot.IsPlane && (bot.Pilot == null || bot.Pilot.AICombatState == null || !ReferenceEquals(bot.Pilot.currentState, bot.Pilot.AICombatState)))
                {
                    continue;
                }
                if (bot.IsPlane && !IdleLanding.CanLand(bot))
                {
                    continue; // helicopters go home by UpgradeRtb itself (HeloBrainLoop)
                }
                if (bot.IsCombatHelo && (bot.Pilot == null || bot.Pilot.AIHeloCombatState == null || !ReferenceEquals(bot.Pilot.currentState, bot.Pilot.AIHeloCombatState)))
                {
                    continue;
                }
                Assignment a = bot.Assignment;
                MissionType role = a != null ? a.Role : (bot.SpawnRole != MissionType.None ? bot.SpawnRole : MissionType.Strike);
                if (role == MissionType.Awacs || role == MissionType.Soj || role == MissionType.Sead)
                {
                    continue;
                }
                bool isAwacs = AI.Tactics.PilotProfile.Loadout(bot).IsAwacs;
                Capability cap = role == MissionType.Strike ? CapabilityReader.Of(aircraft) : default;
                bool unfired = false;
                if (role == MissionType.Strike && a != null)
                {
                    MissionRequest job = s.Queue.Find(a.RequestId);
                    unfired = job != null ? CanFlyStrike(aircraft, in cap, job) : cap.AgStores > 0;
                }
                float currentSuit = AirframeCatalog.Suitability(aircraft.definition, role, contested, posture, cap.OverHorizonStores > 0);
                float? known = BestSuitability[(int)role];
                float bestSuit = known ?? SortieFactory.BestAvailableSuitability(s.Hq, role, contested); // the same for every bot of this tick
                BestSuitability[(int)role] = bestSuit;
                bool inCombat = Pure.Brain.BrainModes.IsFighting(bot.Brain.Mode);
                var input = new UpgradeInput
                {
                    UnderThreat = bot.Tactics.Threats.Count > 0,
                    InActiveCombat = inCombat,
                    HasActiveTarget = bot.Brain.Target != null || bot.HasOpportunity(now),
                    IsAwacs = isAwacs,
                    IsStratobomb = a != null && (a.Stratobomb || a.Raid != RaidKind.None),
                    IsIdle = a == null,
                    Role = role,
                    FlightSeconds = UpgradePolicy.SinceTakeoff(now, bot.SpawnedAt, bot.AirborneAt, bot.SpawnedAt),
                    TimeSinceLastEngagement = UpgradePolicy.SinceTakeoff(now, bot.LastEngagedAt, bot.AirborneAt, bot.SpawnedAt),
                    HasUnfiredStrikeStores = unfired,
                    CurrentSuitability = currentSuit,
                    BestStockedSuitability = bestSuit,
                    HasOpenDemands = hasOpenDemands,
                    SecondsSinceFactionUpgrade = sinceFaction,
                    ActiveUpgradeRtbCount = activeUpgrades,
                };
                if (!UpgradePolicy.ShouldUpgrade(in input, in tuning, out string reason))
                {
                    yield return PerfStage.DirectorUpgrades;
                    continue;
                }
                bot.UpgradeRtb = true;
                s.LastUpgradeRtbAt = now;
                LeavePackage(s, bot, "upgrade_rtb", now);
                LogDecision(s, DecisionCategory.Package, DecisionTone.Neutral, a != null ? a.RequestId : 0, a != null ? a.PackageId : 0, bot.Id,
                    "Upgrade RTB " + bot.Label,
                    reason + " (suit " + currentSuit.ToString("0.00", CultureInfo.InvariantCulture)
                    + " -> " + bestSuit.ToString("0.00", CultureInfo.InvariantCulture) + ")");
                yield break;
            }
        }

        private static readonly float?[] BestSuitability = new float?[32];

        private static readonly Predicate<SlotNeed> IsSeadNeed = n => n.Role == MissionType.Sead;

        /// <summary>One step per request.</summary>
        private static IEnumerator<PerfStage> Plan(DirectorState s, double now)
        {
            s.Queue.Ordered(now, Ordered);
            s.NextDemands.Clear();
            ClaimedDeparting.Clear();
            FillOpenSlots(s, escorts: false, now);
            bool reassignOn = DirectorConfig.AllowReassign == null || DirectorConfig.AllowReassign.Value;
            ReinforceSalvos(s, reassignOn, now);
            for (int i = 0; i < Ordered.Count; i++)
            {
                if (i > 0)
                {
                    yield return PerfStage.DirectorPlan;
                }
                MissionRequest r = Ordered[i];
                if ((r.Type == MissionType.Strike || r.Type == MissionType.Sead || r.Type == MissionType.Soj) && r.TargetId != 0 && !TargetAlive(r.TargetId))
                {
                    SetState(s, r, RequestState.Done, RequestLife.TargetDead, now);
                    continue;
                }
                if (r.Raid)
                {
                    PlanRaid(s, r, now);
                    continue;
                }
                if ((r.Type == MissionType.Strike || r.Type == MissionType.Sead || r.Type == MissionType.Intercept) && RaidFlying(s, r.TargetId))
                {
                    Wait(s, r, "covered_by_raid", now); // no demand
                    continue;
                }
                int interceptors = r.IsSalvo ? SalvoSlots(s, r) : 1;
                if (interceptors <= 0)
                {
                    Wait(s, r, "interceptors_busy", now);
                    continue;
                }
                uint radarId = r.ThreatId != 0 ? r.ThreatId : r.TargetId;
                if (r.Type == MissionType.Soj && (JammerOn(s, radarId, r.Id) != null || ClaimCover(s, radarId, r.Id, now) != 0))
                {
                    Wait(s, r, "radar_already_jammed", now); // no demand: a second jammer must not be launched for it
                    continue;
                }
                if (r.Type == MissionType.Sead && CoveredByPackage(s, r.TargetId))
                {
                    Wait(s, r, "covered_by_package", now); // no demand: the strike package brings its own SEAD
                    continue;
                }
                bool isStandingCap = r.Type == MissionType.Cap && r.TaskId != null && r.TaskId.StartsWith("standing:", StringComparison.Ordinal);
                int capCount = isStandingCap
                    ? Math.Max(DirectorConfig.CapCount.Value, Math.Min(2, Math.Max(1, SortieFactory.FreeSlots(s.Hq, out _))))
                    : r.TaskId == MissilePatrol ? LaserDuty.PatrolCount : DirectorConfig.CapCount.Value;
                // N-20: with no free aircraft the other types go on to TryFillWithReassign, which is needed exactly then. A CAP
                // waits here: it takes nobody off a task, and its risk check would use up the few checks of this tick.
                if (Candidates.Count == 0 && r.Type != MissionType.Strike && (r.Type == MissionType.Cap || !reassignOn))
                {
                    if (RejectUnfittable(s, r, r.Type, now))
                    {
                        continue;
                    }
                    Demand(s, r, r.Type, r.Type == MissionType.Cap ? capCount : 1, now);
                    Wait(s, r, "no_aircraft", now);
                    continue;
                }
                CheckVerdict verdict = CheckVerdict.Accept;
                if (r.Type == MissionType.Strike || r.Type == MissionType.Cap)
                {
                    // 0.22.5: a NeedSead the package re-check just found from the member's own position and weapons also stands while
                    // the request is Open again; re-checking from a candidate / the stock's standoff range on the same tick said
                    // "accept" and re-made the package every 10-20 s (strike #11, Domination 2026-11-26).
                    if (now - r.CheckedAt < RecheckSeconds
                        && (r.State == RequestState.Waiting || (r.State == RequestState.Open && r.LastVerdict == CheckVerdict.NeedSead)))
                    {
                        verdict = r.LastVerdict; // rationed: the last check stands for a while
                    }
                    else
                    {
                        if (_checksLeft <= 0)
                        {
                            continue; // next tick
                        }
                        _checksLeft--;
                        verdict = Check(s, r, now, out bool deferred);
                        if (deferred)
                        {
                            continue; // the risk map has not been rebuilt since the request appeared
                        }
                    }
                }
                if (r.Type == MissionType.Strike)
                {
                    bool wasStratobomb = r.Stratobomb;
                    ConsiderStratobomb(s, r, ref verdict, now);
                    if (wasStratobomb && !r.Stratobomb)
                    {
                        // Its "accept" was for the stratobomber: an ordinary strike needs a check of its own (tracker #106).
                        r.CheckedAt = double.NegativeInfinity;
                        continue;
                    }
                }
                if (verdict == CheckVerdict.Reject)
                {
                    r.Rejections++;
                    r.CooldownUntil = now + DirectorConfig.RejectCooldown.Value;
                    SetState(s, r, RequestState.Rejected, r.Reason, now);
                    continue;
                }
                if (verdict == CheckVerdict.NeedSead && !r.Stratobomb && HeldByOperation(s, r))
                {
                    Wait(s, r, "op_suppress", now); // no demand: the SEAD requests around it go first
                    r.WaitCycles = 0;
                    continue;
                }
                bool packages = DirectorConfig.PackagesOn && !r.Stratobomb;
                if (verdict == CheckVerdict.NeedSead && !packages)
                {
                    Wait(s, r, "need_sead", now);
                    continue;
                }
                int strikeCount = r.Stratobomb ? 1
                    : (r.Source == RequestSource.Editor || r.Value >= 2f * DirectorTable.Table.WorthyThreshold
                        ? DirectorConfig.StrikeCountHigh.Value : DirectorConfig.StrikeCount.Value);
                if (r.Type == MissionType.Strike && !r.Stratobomb && r.Kind == StrikeKind.AntiShip)
                {
                    strikeCount = Math.Max(strikeCount, 2); // 0.22.0: naval CIWS / RAM-45 requires a 2+ ship salvo
                }
                if (r.Type == MissionType.Strike && !r.Stratobomb
                    && (DirectorConfig.SaturateLayeredAd == null || DirectorConfig.SaturateLayeredAd.Value))
                {
                    SortieFactory.FreeSlots(s.Hq, out float aiLim);
                    if (aiLim >= 8f)
                    {
                        TargetProfile tp = BuildTargetProfile(s.Hq, r);
                        if (tp.RadarSamCount >= 2 || tp.LaserAdCount >= 1 || tp.PointDefCount >= 2)
                        {
                            strikeCount = Math.Max(strikeCount, 2); // 0.22.9: saturate layered AD / Laser CIWS with 2-ship strike
                        }
                    }
                }
                bool allowSeadEscort = DirectorConfig.SeadEscort == null || DirectorConfig.SeadEscort.Value;
                int enemyAir = packages && (r.Type == MissionType.Strike || (r.Type == MissionType.Sead && allowSeadEscort))
                    && DirectorConfig.EscortCount.Value > 0
                    ? EnemyAirNear(r.TargetPos, DirectorConfig.EscortThreatRadius.Value) : 0;
                r.LastEnemyAirNear = enemyAir;
                bool escort = enemyAir > 0;
                int escorts = Math.Min(MaxEscorts, Math.Max(DirectorConfig.EscortCount.Value, enemyAir));
                radarId = r.ThreatId != 0 ? r.ThreatId : r.TargetId; // the check above may have found another threat
                bool radarCover = packages && RadarCovered(r);
                bool suppress = r.Type == MissionType.Sead || verdict == CheckVerdict.NeedSead || radarCover;
                bool jammerThere = suppress && JammerOn(s, radarId, r.Id) != null;
                bool covered = suppress && !jammerThere && ClaimCover(s, radarId, r.Id, now) != 0;
                bool sojReaches = jammerThere || !suppress
                    || TrySojStation(s, null, radarId, r.ThreatId != 0 ? ThreatPos(s, r) : r.TargetPos, out _);
                bool needSojForSead = packages
                    && r.Type == MissionType.Sead
                    && (DirectorConfig.CombinedSeadSojPackages == null || DirectorConfig.CombinedSeadSojPackages.Value)
                    && r.ThreatRange >= 15000f
                    && sojReaches && AnyRoleCapable(s, MissionType.Soj, r.ThreatRange);
                PackagePlanner.Needs(r.Type, verdict, strikeCount, escort, escorts, capCount, Needs, needSojForSead,
                    seadPair: DirectorConfig.SeadPair == null || DirectorConfig.SeadPair.Value, radarCover: radarCover, interceptCount: interceptors);
                if (jammerThere || !sojReaches)
                {
                    PackagePlanner.WithoutJammer(Needs); // another package jams it, or it lies too deep to jam it from a safe orbit
                }
                else if (covered)
                {
                    // An AWACS or another jammer reaches it. A strike that may not go in without SEAD can still take a jammer when the side
                    // has no SEAD aircraft.
                    PackagePlanner.WithoutJammer(Needs, keepAlternative: verdict == CheckVerdict.NeedSead && !AnyRoleCapable(s, MissionType.Sead, r.ThreatRange));
                }
                if (radarCover && verdict == CheckVerdict.Accept && SeadPackageOn(s, radarId) != null)
                {
                    Needs.RemoveAll(IsSeadNeed); // its aircraft moves over (TakeOverSead); a second one is not needed
                }
                if (Needs.Count == 0)
                {
                    continue;
                }
                r.LastNeedsSummary = FormatNeeds(Needs);
                bool ok;
                if (r.Stratobomb)
                {
                    ok = FillStratobomb(s, r, Picks, Unfilled);
                }
                else
                {
                    bool isTbmReq = r.TaskId != null && r.TaskId.StartsWith("tbm:", StringComparison.Ordinal);
                    IReadOnlyList<PlanCandidate> pool = Candidates;
                    if (isTbmReq && !r.LaserBmd)
                    {
                        pool = SalvoPool(r);
                    }
                    else if (r.LaserOnly || r.TaskId == MissilePatrol)
                    {
                        TbmCandidatesScratch.Clear();
                        for (int ci = 0; ci < Candidates.Count; ci++)
                        {
                            if (r.LaserOnly ? Candidates[ci].Cap.HasBmdLaser : Candidates[ci].Cap.AaRange >= r.MinAaRange)
                            {
                                TbmCandidatesScratch.Add(Candidates[ci]);
                            }
                        }
                        pool = TbmCandidatesScratch;
                    }
                    else if (r.Type == MissionType.Escort)
                    {
                        TbmCandidatesScratch.Clear();
                        for (int ci = 0; ci < Candidates.Count; ci++)
                        {
                            if (Candidates[ci].Id != r.TargetId) // an aircraft does not escort itself
                            {
                                TbmCandidatesScratch.Add(Candidates[ci]);
                            }
                        }
                        pool = TbmCandidatesScratch;
                    }
                    float maxHeloRange = DirectorConfig.MaxCombatHeloRangeMeters != null
                        ? DirectorConfig.MaxCombatHeloRangeMeters.Value : 30000f;
                    float maxHeloIntercept = DirectorConfig.MaxHeloInterceptRangeMeters != null
                        ? DirectorConfig.MaxHeloInterceptRangeMeters.Value : 15000f;
                    XZ avoidOrigin = default;
                    bool hasAvoidOrigin = r.AwacsHunt && TryGetAwacsHuntSiblingOrigin(s, r, out avoidOrigin);
                    ok = PackagePlanner.Fill(Needs, pool, r.PlanPos, r.ThreatRange, DistanceScale, Picks, Unfilled,
                        DirectorConfig.Roles.Value ? DirectorConfig.RoleTuning : (RoleTuning?)null,
                        DirectorConfig.Fuel.Value == FuelMode.Planned ? DirectorConfig.FuelTuning : (FuelTuning?)null,
                        Contested(r), r.Type == MissionType.Strike ? EffectiveStrikeKind(r) : StrikeKind.General, r.Id,
                        maxHeloRange, maxHeloIntercept, r.AwacsHunt, hasAvoidOrigin, avoidOrigin, r.LaserBmd, r.OperationId,
                        Brain.FightWorthGate.ShortMissilesRtb, TargetKindOf(r), SortieFactory.CloseCasRange);
                    if (ok && IsPlainIntercept(r) && Picks.Count == 1)
                    {
                        // Tracker #101: the request order knows nothing of distance.
                        double pickDistance = PickDistance(Picks[0], r, out bool launchedForIt);
                        if (!launchedForIt && LeftForCloser(s, i, r, Picks[0], pickDistance, now))
                        {
                            Demand(s, r, MissionType.Intercept, 1, now);
                            Wait(s, r, "closer_target", now); // the aircraft is left for a later request of this tick
                            continue;
                        }
                        if (!launchedForIt && reassignOn && !IsUrgentOrRear(r) && pickDistance > InterceptPairing.FarFreeDistance)
                        {
                            ok = TryFillWithReassign(s, r, now) || Picks.Count > 0; // the free aircraft competes there too
                        }
                    }
                    bool isStandingReq = r.TaskId != null && r.TaskId.StartsWith("standing:", StringComparison.Ordinal);
                    if (!ok && !isStandingReq && reassignOn)
                    {
                        ok = TryFillWithReassign(s, r, now);
                    }
                }
                if (!ok)
                {
                    r.LastUnfilledSummary = FormatUnfilled(Unfilled);
                    if (r.CloserIntercept)
                    {
                        Wait(s, r, "interceptors_busy", now); // no demand: only aircraft in the air are meant for it
                        continue;
                    }
                    bool seadMissing = verdict == CheckVerdict.NeedSead && !PackagePlanner.Has(Picks, MissionType.Sead) && !PackagePlanner.Has(Picks, MissionType.Soj);
                    for (int u = 0; u < Unfilled.Count; u++)
                    {
                        if (Unfilled[u].MinCount > 0)
                        {
                            Demand(s, r, Unfilled[u].Role, r.IsSalvo ? Unfilled[u].Count : Unfilled[u].MinCount, now);
                        }
                    }
                    if (!seadMissing && RejectUnfittable(s, r, r.Type, now))
                    {
                        continue;
                    }
                    if (seadMissing && (r.WaitCycles >= DirectorConfig.WaitCycles.Value || SortieFactory.Unfittable(s.Hq, r.Id, MissionType.Sead))
                        && !SortieFactory.HasPending(s.Hq, r.Id))
                    {
                        // F4: after PackageCyclesToWait the package flies without the missing members if the risk allows; a strike
                        // that needed SEAD does not, so it is refused until its cooldown.
                        r.WaitCycles = 0;
                        r.Rejections++;
                        r.CooldownUntil = now + DirectorConfig.RejectCooldown.Value;
                        SortieFactory.ClearUnfit(s.Hq, r.Id);
                        SetState(s, r, RequestState.Rejected, "no_sead_aircraft", now);
                        continue;
                    }
                    Wait(s, r, seadMissing ? "waiting_sead" : "no_aircraft", now);
                    continue;
                }
                r.LastUnfilledSummary = null;
                r.WaitCycles = 0;
                CreatePackage(s, r, verdict, now);
            }
            FillOpenSlots(s, escorts: true, now);
            List<SortieDemand> last = s.Demands;
            s.Demands = s.NextDemands;
            s.NextDemands = last;
        }

        /// <summary>Distance from the chosen free aircraft to the target of the request, m.</summary>
        private static double PickDistance(SlotPick pick, MissionRequest r, out bool launchedForIt)
        {
            launchedForIt = false;
            for (int c = 0; c < Candidates.Count; c++)
            {
                if (Candidates[c].Id == pick.Id)
                {
                    launchedForIt = Candidates[c].SpawnRequestId == r.Id;
                    return XZ.Distance(Candidates[c].Pos, r.PlanPos);
                }
            }
            return 0.0;
        }

        /// <summary>
        /// The free aircraft chosen for request <paramref name="index"/> is left for a much closer enemy it can take: one with a later request
        /// of this tick, or one without a request, which gets it here as the next in line.
        /// </summary>
        private static bool LeftForCloser(DirectorState s, int index, MissionRequest r, SlotPick pick, double distance, double now)
        {
            int c = CandidateIndex(pick.Id);
            if (distance <= InterceptPairing.MinCurrentDistance || c < 0)
            {
                return false;
            }
            PlanCandidate aircraft = Candidates[c];
            bool critical = IsUrgentOrRear(r);
            for (int j = index + 1; j < Ordered.Count; j++)
            {
                MissionRequest other = Ordered[j];
                if (IsPlainIntercept(other)
                    && InterceptPairing.PrefersOther(distance, r.Priority, critical, XZ.Distance(aircraft.Pos, other.TargetPos), other.Priority, IsUrgentOrRear(other))
                    && CanTake(aircraft, other.TargetPos))
                {
                    return true;
                }
            }
            if (s.InterceptBase <= 0f)
            {
                return false;
            }
            InterceptorsOnTask.Clear();
            InterceptorsOnTask.Add(new InterceptorOnTask
            {
                Pos = aircraft.Pos, TargetDistance = distance, Priority = UnweightedPriority(s, r), Critical = critical,
            });
            MissionRequest closer = UpsertCloser(s, now, aircraft);
            if (closer == null || (closer.State != RequestState.Open && closer.State != RequestState.Waiting))
            {
                return false; // refused and still cooling down
            }
            if (!Ordered.Contains(closer))
            {
                Ordered.Insert(index + 1, closer);
            }
            return true;
        }

        /// <summary>This aircraft alone has the weapons and the fuel for an ordinary intercept at <paramref name="target"/>.</summary>
        private static bool CanTake(PlanCandidate aircraft, XZ target)
        {
            TrialPool.Clear();
            TrialPool.Add(aircraft);
            TrialNeeds.Clear();
            TrialNeeds.Add(new SlotNeed(MissionType.Intercept, 1, 1));
            return PackagePlanner.Fill(TrialNeeds, TrialPool, target, 0f, DistanceScale, TrialPicks, TrialUnfilled,
                DirectorConfig.Roles.Value ? DirectorConfig.RoleTuning : (RoleTuning?)null,
                DirectorConfig.Fuel.Value == FuelMode.Planned ? DirectorConfig.FuelTuning : (FuelTuning?)null,
                shortMissilesRtb: Brain.FightWorthGate.ShortMissilesRtb);
        }

        private static bool BusyInCombat(BotState bot)
            => Element.ElementController.Busy(bot)
                || (bot.Brain.Active && (bot.Brain.Mode == Pure.Brain.BrainMode.MissileDefeat
                    || bot.Brain.Mode == Pure.Brain.BrainMode.GunsDefence
                    || bot.Brain.Mode == Pure.Brain.BrainMode.Wvr
                    || bot.Brain.Mode == Pure.Brain.BrainMode.Guns));

        private static bool SupportsMissile(BotState bot) => bot.Brain.Bvr.Supporting || bot.Brain.Launch.InFlight > 0;

        /// <summary>
        /// 0.22.9: Pass 2 package fill — checks already-airborne bots on standing tasks or lower-priority uncommitted
        /// packages via <see cref="ReassignPolicy.CanPreempt"/> and reassigns them when their remaining loadout and fuel
        /// fit a higher-priority request.
        /// </summary>
        private static bool TryFillWithReassign(DirectorState s, MissionRequest newReq, double now)
        {
            bool isTbmReq = newReq.TaskId != null && newReq.TaskId.StartsWith("tbm:", StringComparison.Ordinal);
            bool filterTbmSkill = isTbmReq && !newReq.LaserBmd;
            float tbmMinSkill = DirectorConfig.TbmInterceptMinSkill != null
                ? DirectorConfig.TbmInterceptMinSkill.Value
                : Pure.Brain.MissileIntercept.DefaultMinSkill;
            if (newReq.LaserOnly)
            {
                return false; // the station has an AWACS; the strong laser comes from the ground
            }
            ReassignCandidates.Clear();
            ReassignSourcePkg.Clear();
            for (int i = 0; i < Candidates.Count; i++)
            {
                if (filterTbmSkill && (!CandidateBots.TryGetValue(Candidates[i].Id, out BotState cb) || cb.Aircraft == null || cb.Tactics.Skill < tbmMinSkill))
                {
                    continue;
                }
                if (Candidates[i].Id == newReq.TargetId || Candidates[i].Cap.AaRange < newReq.MinAaRange)
                {
                    continue;
                }
                ReassignCandidates.Add(Candidates[i]);
            }

            float newPrio = s.Queue.Effective(newReq, now);
            float dwell = DirectorConfig.ReassignDwellSeconds != null ? DirectorConfig.ReassignDwellSeconds.Value : ReassignPolicy.DefaultDwellSeconds;
            float ratio = DirectorConfig.ReassignPriorityRatio != null ? DirectorConfig.ReassignPriorityRatio.Value : ReassignPolicy.DefaultPriorityRatio;
            float minFuel = DirectorConfig.MinFuel.Value;
            bool planned = DirectorConfig.Fuel.Value == FuelMode.Planned;

            for (int p = 0; p < s.Packages.Count; p++)
            {
                Package pkg = s.Packages[p];
                MissionRequest curReq = pkg.Request;
                if (curReq == null || curReq.Id == newReq.Id)
                {
                    continue;
                }
                bool curStanding = curReq.TaskId != null && curReq.TaskId.StartsWith("standing:", StringComparison.Ordinal);
                float curPrio = s.Queue.Effective(curReq, now);
                bool bothIntercept = curReq.Type == MissionType.Intercept && newReq.Type == MissionType.Intercept;

                for (int k = 0; k < pkg.Members.Count; k++)
                {
                    Member m = pkg.Members[k];
                    BotState bot = BotRegistry.FindById(m.BotId);
                    if (bot == null || bot.DeathReported || bot.Aircraft == null || bot.Pilot == null
                        || !bot.IsDirectorCombatant || bot.Brain.ShouldRtb || CandidateBots.ContainsKey(bot.Id)
                        || bot.Id == newReq.TargetId)
                    {
                        continue;
                    }
                    if (filterTbmSkill && bot.Tactics.Skill < tbmMinSkill)
                    {
                        continue;
                    }
                    bool inCombat = bot.IsPlane
                        ? bot.Pilot.AICombatState != null && ReferenceEquals(bot.Pilot.currentState, bot.Pilot.AICombatState)
                        : bot.Pilot.AIHeloCombatState != null && ReferenceEquals(bot.Pilot.currentState, bot.Pilot.AIHeloCombatState);
                    if (!inCombat)
                    {
                        continue;
                    }
                    FuelSpec spec = planned && bot.Aircraft.definition != null ? AirframeCatalog.FuelOf(bot.Aircraft.definition) : default;
                    if (!spec.Known && bot.Aircraft.GetFuelLevel() < minFuel)
                    {
                        continue;
                    }
                    GlobalPosition gp = bot.Aircraft.GlobalPosition();
                    var selfXZ = new XZ(gp.x, gp.z);
                    bool committedFinal = (m.Role == MissionType.Strike || m.Role == MissionType.Sead)
                        && XZ.Distance(selfXZ, curReq.TargetPos) <= Mathf.Max(15000f, m.Range * 1.5f);

                    bool insideCapRing = bot.Assignment != null && bot.Assignment.Role == MissionType.Cap
                        && bot.Assignment.HasAnchor && newReq.Type == MissionType.Intercept
                        && XZ.Distance(newReq.PlanPos, bot.Assignment.Anchor)
                            <= (bot.Assignment.EngageRadius > 0f ? bot.Assignment.EngageRadius : DirectorConfig.CapRadius.Value);
                    bool urgentRearIntercept = newReq.Type == MissionType.Intercept
                        && newReq.TaskId != null
                        && (newReq.TaskId.StartsWith("intercept:rear:", StringComparison.Ordinal)
                            || newReq.TaskId.StartsWith("awacs_intercept:", StringComparison.Ordinal)
                            || newReq.TaskId.StartsWith("awacs_hunt:", StringComparison.Ordinal));
                    Capability cap = CapabilityReader.Of(bot.Aircraft);
                    var check = new ReassignCheckInput
                    {
                        CurrentRole = m.Role,
                        CurrentIsStanding = curStanding,
                        CurrentPriority = bothIntercept ? curReq.Priority : curPrio,
                        NewRole = newReq.Type,
                        NewPriority = bothIntercept ? newReq.Priority : newPrio,
                        NewIsStanding = false,
                        InsideCapRing = insideCapRing,
                        UrgentRearIntercept = urgentRearIntercept,
                        UrgentHvtIntercept = newReq.Type == MissionType.Intercept && newReq.UrgentIntercept,
                        CurrentIsPlainIntercept = IsPlainIntercept(curReq),
                        CurrentIsUrgentIntercept = IsUrgentOrRear(curReq),
                        NewIsPlainIntercept = IsPlainIntercept(newReq),
                        SupportsMissile = SupportsMissile(bot),
                        CurrentTargetDistance = (float)XZ.Distance(selfXZ, curReq.TargetPos),
                        NewTargetDistance = (float)XZ.Distance(selfXZ, newReq.TargetPos),
                        UrgentHvtEscort = newReq.Type == MissionType.Escort && newReq.HvtThreatDistance <= HvtPolicy.UrgentDistance,
                        NewIsLaserBmd = newReq.LaserBmd,
                        HasBmdLaser = cap.HasBmdLaser,
                        IsAwacs = AI.Tactics.PilotProfile.Loadout(bot).IsAwacs,
                        IsStratobomb = curReq.Stratobomb,
                        IsRaid = curReq.Raid,
                        IsBusyInCombat = BusyInCombat(bot),
                        ShouldRtb = bot.Brain.ShouldRtb,
                        CommittedOnFinal = committedFinal,
                        Now = now,
                        LastReassignedAt = bot.LastReassignedAt,
                        AssignedAt = bot.Assignment != null ? bot.Assignment.IssuedAt : double.NegativeInfinity,
                        DwellSeconds = dwell,
                        SameRoleDwellSeconds = DirectorConfig.SameRoleDwellSeconds.Value,
                        SurfaceStoresLeft = m.Role == MissionType.Sead ? cap.ArmStores > 0 : cap.AgStores > 0,
                        PriorityRatio = ratio,
                    };
                    if (!ReassignPolicy.CanPreempt(in check))
                    {
                        continue;
                    }
                    if (!cap.Any || cap.AaRange < newReq.MinAaRange)
                    {
                        continue;
                    }
                    float speed = DefaultSpeed;
                    AircraftParameters ap = bot.Aircraft.GetAircraftParameters();
                    if (ap != null && ap.maxSpeed > 0f)
                    {
                        speed = Mathf.Max(DefaultSpeed, ap.maxSpeed * 0.6f);
                    }
                    bot.Refused.Prune(now);
                    var pc = new PlanCandidate { Refused = bot.Refused.Any ? bot.Refused : null, Id = bot.Id, Pos = selfXZ, Speed = speed, Cap = cap, IsHelo = bot.IsCombatHelo, AttackHelo = SortieFactory.IsAttackHelo(bot.Aircraft.definition), IsSupportAirframe = bot.Scorecard.IsSupportAirframe };
                    if (bot.Aircraft.definition != null)
                    {
                        pc.HasRoles = AirframeCatalog.TryGet(bot.Aircraft.definition, out pc.Roles);
                        pc.Kinematics = AirframeCatalog.CombatKinematicsOf(bot.Aircraft.definition);
                        pc.WorthCost = AirframeCatalog.WorthCostOf(bot.Aircraft.definition);
                        pc.Fuel = spec.Known ? spec : AirframeCatalog.FuelOf(bot.Aircraft.definition);
                        pc.FuelKg = bot.Aircraft.GetFuelLevel() * pc.Fuel.Capacity;
                    }
                    ReassignCandidates.Add(pc);
                    ReassignSourcePkg[bot.Id] = pkg;
                }
            }

            if (ReassignSourcePkg.Count == 0)
            {
                return false; // nobody to preempt
            }

            float maxHeloRange = DirectorConfig.MaxCombatHeloRangeMeters != null
                ? DirectorConfig.MaxCombatHeloRangeMeters.Value : 30000f;
            float maxHeloIntercept = DirectorConfig.MaxHeloInterceptRangeMeters != null
                ? DirectorConfig.MaxHeloInterceptRangeMeters.Value : 15000f;
            XZ avoidOrigin = default;
            bool hasAvoidOrigin = newReq.AwacsHunt && TryGetAwacsHuntSiblingOrigin(s, newReq, out avoidOrigin);
            bool filled = PackagePlanner.Fill(Needs, ReassignCandidates, newReq.PlanPos, newReq.ThreatRange, DistanceScale, Picks, Unfilled,
                DirectorConfig.Roles.Value ? DirectorConfig.RoleTuning : (RoleTuning?)null,
                DirectorConfig.Fuel.Value == FuelMode.Planned ? DirectorConfig.FuelTuning : (FuelTuning?)null,
                Contested(newReq), newReq.Type == MissionType.Strike ? EffectiveStrikeKind(newReq) : StrikeKind.General, newReq.Id,
                maxHeloRange, maxHeloIntercept, newReq.AwacsHunt, hasAvoidOrigin, avoidOrigin, newReq.LaserBmd, newReq.OperationId,
                Brain.FightWorthGate.ShortMissilesRtb, TargetKindOf(newReq), SortieFactory.CloseCasRange);
            if (!filled || !StrikerAccepts(s, newReq, now))
            {
                return false;
            }

            // Detach any picked preempted bots from their old packages and register them in Candidates/CandidateBots for CreatePackage.
            for (int i = 0; i < Picks.Count; i++)
            {
                uint id = Picks[i].Id;
                if (!ReassignSourcePkg.TryGetValue(id, out Package oldPkg))
                {
                    continue;
                }
                BotState bot = BotRegistry.FindById(id);
                if (bot == null)
                {
                    continue;
                }
                DetachForReassign(s, oldPkg, bot, newReq, now);
                for (int rc = 0; rc < ReassignCandidates.Count; rc++)
                {
                    if (ReassignCandidates[rc].Id == id)
                    {
                        Candidates.Add(ReassignCandidates[rc]);
                        CandidateBots[id] = bot;
                        break;
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// PC1: the plan's check started from the nearest free aircraft, or from an airbase with the longest weapon in stock. An aircraft taken
        /// from another task has its own place, weapon and band: checked from there before it moves, not 30 s later (<see cref="Recheck"/>).
        /// </summary>
        private static bool StrikerAccepts(DirectorState s, MissionRequest r, double now)
        {
            if (r.Type != MissionType.Strike || r.Stratobomb)
            {
                return true;
            }
            for (int i = 0; i < Picks.Count; i++)
            {
                if (Picks[i].Role != MissionType.Strike || !ReassignSourcePkg.ContainsKey(Picks[i].Id))
                {
                    continue;
                }
                BotState bot = BotRegistry.FindById(Picks[i].Id);
                if (bot == null || bot.Aircraft == null || _checksLeft <= 0)
                {
                    return false; // next tick
                }
                _checksLeft--;
                CheckVerdict v = Check(s, r, now, out bool deferred, bot, CapabilityReader.Of(bot.Aircraft).AgRange, "reassign");
                if (deferred || v != CheckVerdict.Reject)
                {
                    return !deferred;
                }
                bot.Refused.Add(r.Id, now + RefusedRequests.DefaultSeconds);
                r.CheckedAt = double.NegativeInfinity; // too dangerous for this one only: the request gets a check of its own again
                return false;
            }
            return true;
        }

        private static void DetachForReassign(DirectorState s, Package oldPkg, BotState bot, MissionRequest newReq, double now)
        {
            for (int k = oldPkg.Members.Count - 1; k >= 0; k--)
            {
                if (oldPkg.Members[k].BotId == bot.Id)
                {
                    Member m = oldPkg.Members[k];
                    bot.Assignment = null;
                    bot.LastReassignedAt = now;
                    TraceRelease(s, bot, m.A, "reassigned");
                    oldPkg.Members.RemoveAt(k);
                    LogDecision(s, DecisionCategory.Package, DecisionTone.Neutral, newReq.Id, oldPkg.Id, bot.Id,
                        "Reassigned " + bot.Label,
                        "From Req #" + oldPkg.Request.Id + " (" + MissionTypes.Name(m.Role) + ") -> Req #" + newReq.Id + " (" + MissionTypes.Name(newReq.Type) + ")");
                    break;
                }
            }
            if (oldPkg.Members.Count == 0)
            {
                oldPkg.Request.CooldownUntil = Math.Max(oldPkg.Request.CooldownUntil, now + 15.0);
                EndPackage(s, oldPkg, "reassigned", RequestState.Open, now);
                s.Packages.Remove(oldPkg);
            }
        }

        /// <summary>
        /// 0.22.5: no free bot and no stocked airframe can fly <paramref name="role"/> for this request (several deploy ticks in a row):
        /// refuse it until the reject cooldown, as F4 does with a request the side cannot task, instead of leaving it open forever.
        /// </summary>
        private static bool RejectUnfittable(DirectorState s, MissionRequest r, MissionType role, double now)
        {
            if (!DirectorConfig.DirectedSorties || !SortieFactory.Unfittable(s.Hq, r.Id, role) || SortieFactory.HasPending(s.Hq, r.Id))
            {
                return false;
            }
            SortieFactory.ClearUnfit(s.Hq, r.Id);
            r.WaitCycles = 0;
            r.Rejections++;
            r.CooldownUntil = now + DirectorConfig.RejectCooldown.Value;
            SetState(s, r, RequestState.Rejected, "no_capable_airframe", now);
            return true;
        }

        private static void Wait(DirectorState s, MissionRequest r, string reason, double now)
        {
            r.WaitCycles++;
            if (r.State != RequestState.Waiting || !string.Equals(r.Reason, reason, StringComparison.Ordinal))
            {
                SetState(s, r, RequestState.Waiting, reason, now);
            }
        }

        /// <summary>
        /// The risk check (ROADMAP phase 5 item 3). Strike: the attack ring at the striker's weapon range around the target and the
        /// route to the best point on it (phase 4 router), from the nearest suitable bot (else the nearest own airbase), in that bot's
        /// band; again with the radar SAMs over the target left out. CAP: the risk at the station.
        /// </summary>
        private static CheckVerdict Check(DirectorState s, MissionRequest r, double now, out bool deferred, BotState member = null, float memberRange = 0f,
            string stage = "plan")
        {
            deferred = false;
            RiskMap.FactionMap fm = RiskConfig.On ? RiskMap.MapOf(s.Hq) : null;
            if (fm != null && fm.BuiltAt < r.CreatedAt)
            {
                deferred = true; // the targets just became known: their air defence may not be on the map yet
                return r.LastVerdict;
            }
            r.CheckedAt = now;
            long start = Stopwatch.GetTimestamp();
            RiskGrid grid = fm?.Grid;
            float baseAlr = DirectorConfig.AlrOf(r.Type);
            if (EconomyConfig.Enabled && EconomyConfig.EconomyRiskScaling)
            {
                EconomyContext eco = DirectorEconomy.GetCachedContext(s.Hq);
                float econMult = EconomyRiskPolicy.StrategicAlrMultiplier(in eco, r.Type);
                if (Math.Abs(econMult - 1f) > 0.001f)
                {
                    baseAlr = Mathf.Clamp(baseAlr * econMult, AmmoRiskPolicy.MinEffectiveAlr, AmmoRiskPolicy.MaxEffectiveAlr);
                }
            }
            var input = new CheckInput { Alr = baseAlr };
            XZ from = r.TargetPos;
            int band = RiskBands.Low;
            float range = 0f;
            uint own = 0;
            uint mainId = 0;
            float mainRange = 0f;
            int suppressible = 0;
            if (grid != null && r.Type == MissionType.Cap)
            {
                float risk = grid.RiskAt(r.TargetPos.X, r.TargetPos.Z, RiskBands.General);
                input.RingRisk = risk;
                input.RingRiskSuppressed = risk;
            }
            else if (grid != null)
            {
                range = DefaultAgRange;
                int c = member != null ? -1 : Nearest(MissionType.Strike, r.TargetPos, r.Id);
                if (member != null && member.Aircraft != null)
                {
                    GlobalPosition mp = member.Aircraft.GlobalPosition();
                    from = new XZ(mp.x, mp.z);
                    own = member.Id;
                    range = Mathf.Max(3000f, memberRange);
                    band = RiskRoutes.BandOf(member, member.Aircraft);
                }
                else if (c >= 0)
                {
                    from = Candidates[c].Pos;
                    own = Candidates[c].Id;
                    // M5: evaluate airborne candidates with their real weapon range so short-range strikers do not pass Check()
                    // on faction standoff stock and immediately fail Recheck() 20 s later.
                    range = Mathf.Max(3000f, Candidates[c].Cap.AgRange);
                    if (CandidateBots.TryGetValue(Candidates[c].Id, out BotState cb) && cb.Aircraft != null)
                    {
                        band = RiskRoutes.BandOf(cb, cb.Aircraft);
                    }
                }
                else
                {
                    from = NearestAirbase(s.Hq, r.TargetPos);
                    if (DirectorConfig.DirectedSorties)
                    {
                        range = Mathf.Max(range, SortieFactory.MaxStandoffRange(s.Hq));
                    }
                }
                float ringRadius = range * DirectorConfig.CommitFraction.Value; // where a committed striker ends up
                int samples = RiskConfig.RingSamples.Value;
                input.RingRisk = AttackRisk.BestOnRing(grid, r.TargetPos, from, ringRadius, band, samples, out XZ attack, AdOnly);
                XZ attackS = attack;
                input.RouteMax = RouteMax(grid, from, attack, band, input.Alr, AdOnly);
                CheckMask.Clear();
                suppressible = RiskMap.AddSuppressible(s.Hq, r.TargetPos.X, r.TargetPos.Z, ringRadius + 5000f, CheckMask, out mainId, out mainRange);
                if (suppressible > 0)
                {
                    input.RingRiskSuppressed = AttackRisk.BestOnRing(grid, r.TargetPos, from, ringRadius, band, samples, out attackS, CheckMask);
                    input.RouteMaxSuppressed = RouteMax(grid, from, attackS, band, input.Alr, CheckMask);
                }
                else
                {
                    input.RingRiskSuppressed = input.RingRisk;
                    input.RouteMaxSuppressed = input.RouteMax;
                }
                input.SuppressionAvailable = DirectorConfig.SeadMissions.Value && suppressible > 0 && AnySuppressor(s, mainRange);
                r.Radius = ringRadius; // the attack ring of this check (the package's rendezvous and suppression area use it)
                r.AttackPoint = attack;
                r.HasAttackPoint = true;
                if (suppressible > 0 && input.RingRisk > input.Alr)
                {
                    r.AttackPoint = attackS;
                }
            }
            CheckVerdict v = RequestCheck.Check(in input, out float total, out float residual, out string reason);
            if (r.Type == MissionType.Cap && v == CheckVerdict.NeedSead)
            {
                v = CheckVerdict.Reject;
                reason = "station_hot";
            }
            float ms = (float)((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
            bool changed = v != r.LastVerdict || Math.Abs(total - r.LastRisk) > 0.05f || r.ThreatId != mainId || r.CheckedAt <= r.CreatedAt + 0.001;
            r.LastVerdict = v;
            r.LastRisk = total;
            r.LastResidual = residual;
            r.LastRouteMax = input.RouteMax;
            r.LastRingRisk = input.RingRisk;
            r.LastRouteMaxSup = input.RouteMaxSuppressed;
            r.LastRingRiskSup = input.RingRiskSuppressed;
            r.LastAlr = input.Alr;
            r.LastSuppressibleCount = suppressible;
            r.LastSuppressionAvail = input.SuppressionAvailable;
            r.ThreatId = mainId;
            r.ThreatRange = mainRange;
            r.Reason = reason;
            // Post JamRequest for blocking Radar SAM(s) so airborne EW / SOJ immediately suppresses them and lowers RiskMap.
            if (r.Type == MissionType.Strike && suppressible > 0 && mainId != 0
                && (v == CheckVerdict.NeedSead || v == CheckVerdict.Reject))
            {
                RiskMap.AdThreat mt = RiskMap.ThreatOf(s.Hq, mainId);
                XZ jamPos = mt != null ? new XZ(mt.X, mt.Z) : r.TargetPos;
                float jamPrio = 90f + Math.Min(60f, r.Priority * 0.25f);
                JamCoordinator.RequestJamById(s.Hq, mainId, jamPos, JamRequestReason.DirectorStrike, 0u, jamPrio, 30f);
            }
            if (changed || member != null || r.State == RequestState.Open)
            {
                var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirCheck);
                e.Faction = s.Name;
                e.A = MissionTypes.Name(v);
                e.B = MissionTypes.Name(r.Type) + ":" + reason;
                e.I0 = r.Id;
                e.I1 = mainId;
                e.F0 = input.RouteMax;
                e.F1 = input.RingRisk;
                e.F2 = input.RouteMaxSuppressed;
                e.F3 = input.RingRiskSuppressed;
                e.F4 = input.Alr;
                e.F5 = total;
                e.F6 = residual;
                e.F7 = mainRange;
                e.F8 = suppressible;
                e.F9 = ms;
                e.C = stage;
                e.F10 = own;
                e.F11 = range;
                e.F12 = band;
                e.F13 = (float)from.X;
                e.F14 = (float)from.Z;
                TraceLog.Emit(ref e, null);
                DecisionTone tone = v == CheckVerdict.Accept ? DecisionTone.Good
                    : v == CheckVerdict.NeedSead ? DecisionTone.Warn : DecisionTone.Bad;
                LogDecision(s, DecisionCategory.RiskCheck, tone, r.Id, r.PackageId, 0,
                    "Check #" + r.Id + " -> " + MissionTypes.Name(v).ToUpperInvariant(),
                    reason + " (route " + DirectorExplain.Pct(input.RouteMax) + ", ring " + DirectorExplain.Pct(input.RingRisk)
                    + ", sup " + DirectorExplain.Pct(residual) + ", ALR " + DirectorExplain.Pct(input.Alr) + ")");
            }
            return v;
        }

        /// <summary>The worst cell of the route a bot would fly to <paramref name="goal"/> (phase 4 rule: the safe route when it is short enough).</summary>
        internal static float RouteMax(RiskGrid grid, XZ from, XZ goal, int band, float alr, RiskMask mask)
        {
            if (XZ.Distance(from, goal) < grid.CellSize)
            {
                return grid.RiskAt(goal.X, goal.Z, band, mask);
            }
            RouteParams p = RouteParams.Default;
            p.Band = band;
            p.Alr = alr;
            p.TerminalRadius = 0f;
            p.NodeSize = RiskConfig.NodeSize.Value;
            p.Weight = RiskConfig.Weight.Value;
            p.AlrPenalty = RiskConfig.AlrPenalty.Value;
            p.SampleStep = grid.CellSize * 0.5f;
            p.Mask = mask;
            Router.Plan(grid, in p, from, goal, RouteScratch);
            float direct = RouteScratch.Direct.Max;
            if (RouteScratch.Points.Count > 2 && RouteScratch.LengthRatio <= RiskConfig.MaxDetour.Value)
            {
                return Math.Min(direct, RouteScratch.Route.Max);
            }
            return direct;
        }

        private static int Nearest(MissionType role, XZ target, int requestId)
        {
            int best = -1;
            double bestDist = double.MaxValue;
            for (int i = 0; i < Candidates.Count; i++)
            {
                if (Candidates[i].Cap.Fit(role, 0f) <= 0f || (Candidates[i].Refused != null && Candidates[i].Refused.Has(requestId)))
                {
                    continue;
                }
                double d = XZ.Distance(Candidates[i].Pos, target);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = i;
                }
            }
            return best;
        }

        internal static XZ NearestAirbase(FactionHQ hq, XZ target)
        {
            XZ best = target;
            double bestDist = double.MaxValue;
            foreach (Airbase ab in hq.GetAirbases())
            {
                if (ab == null || ab.center == null)
                {
                    continue;
                }
                GlobalPosition p = ab.center.GlobalPosition();
                var xz = new XZ(p.x, p.z);
                double d = XZ.Distance(xz, target);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = xz;
                }
            }
            return best;
        }
    }
}

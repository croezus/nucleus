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
        /// <summary>
        /// Proactively counters tracked enemy AWACS: posts an immediate EW jam request in the meantime and
        /// coordinates up to 2 independent high-altitude Scimitar hunter flights from different areas/airbases.
        /// </summary>
        private static void ProduceAwacsCounter(DirectorState s, double now)
        {
            if (EnemyAwacs.Count == 0 || (DirectorConfig.AwacsCounterEnabled != null && !DirectorConfig.AwacsCounterEnabled.Value))
            {
                return;
            }
            XZ home = NearestAirbase(s.Hq, new XZ(0, 0));
            uint targetId = 0;
            XZ targetPos = default;

            // Stick to an enemy AWACS we are already hunting if it is still alive/tracked.
            for (int i = 0; i < s.Packages.Count; i++)
            {
                MissionRequest pr = s.Packages[i].Request;
                if (pr.AwacsHunt && pr.TargetId != 0 && TryFindEnemyAwacs(pr.TargetId, out XZ pos))
                {
                    targetId = pr.TargetId;
                    targetPos = pos;
                    break;
                }
            }
            if (targetId == 0)
            {
                double bestDist = double.MaxValue;
                for (int i = 0; i < EnemyAwacs.Count; i++)
                {
                    double d = XZ.Distance(home, EnemyAwacs[i].Value);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        targetId = EnemyAwacs[i].Key;
                        targetPos = EnemyAwacs[i].Value;
                    }
                }
            }
            if (targetId == 0)
            {
                return;
            }

            // 1. Immediate EW jamming in the meantime (serviced by airborne jammers & SupportEw).
            float jamPrio = DirectorConfig.AwacsJamPriority != null
                ? DirectorConfig.AwacsJamPriority.Value
                : AwacsCounterPolicy.DefaultJamPriority;
            JamCoordinator.RequestJamById(s.Hq, targetId, targetPos, JamRequestReason.EnemyAwacs, 0u, jamPrio, 20f);

            // 2. Coordinated 2-flight high-altitude Scimitar hunt (reuses airborne Scimitar sorties or spawns from different airbases).
            //    When no LongAa (Scimitar) is available, fall back to a 1-flight standard medium-range Intercept within 85 km of own airbase.
            int maxFlights = DirectorConfig.AwacsHuntMaxFlights != null
                ? DirectorConfig.AwacsHuntMaxFlights.Value
                : AwacsCounterPolicy.DefaultMaxFlights;
            if (maxFlights <= 0)
            {
                return;
            }
            float interceptWeight = DirectorTable.Table.MissionWeight(DirectorConfig.PrioritySet.Value, MissionType.Intercept);
            if (AnyLongAaCapable(s))
            {
                for (int slot = 0; slot < maxFlights; slot++)
                {
                    string taskId = "awacs_hunt:" + targetId + ":" + slot;
                    MissionRequest req = Upsert(s, MissionType.Intercept, targetId, taskId, targetPos,
                        150f * interceptWeight, RequestSource.Director, now, matchByTaskId: true);
                    req.AwacsHunt = true;
                    req.AwacsHuntSlot = (byte)slot;
                }
            }
            else
            {
                double fallbackMaxDist = Math.Max(110000.0, Math.Max(MapInfo.SizeX, MapInfo.SizeZ) * 0.75);
                if (XZ.Distance(NearestAirbase(s.Hq, targetPos), targetPos) <= fallbackMaxDist
                    && AnyRoleCapable(s, MissionType.Intercept, 0f))
                {
                    string taskId = "awacs_intercept:" + targetId;
                    MissionRequest req = Upsert(s, MissionType.Intercept, targetId, taskId, targetPos,
                        135f * interceptWeight, RequestSource.Director, now, matchByTaskId: true);
                    req.AwacsHunt = false;
                    req.AwacsHuntSlot = 0;
                }
            }
        }

        private static bool TryFindEnemyAwacs(uint id, out XZ pos)
        {
            for (int i = 0; i < EnemyAwacs.Count; i++)
            {
                if (EnemyAwacs[i].Key == id)
                {
                    pos = EnemyAwacs[i].Value;
                    return true;
                }
            }
            pos = default;
            return false;
        }

        private static bool AnyLongAaCapable(DirectorState s)
        {
            if (SortieFactory.CanSupply(s.Hq, MissionType.Intercept, 0f, requireLongAa: true))
            {
                return true;
            }
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState bot = bots[i];
                if (!bot.IsDirectorCombatant || bot.DeathReported || bot.Aircraft == null || bot.Aircraft.disabled
                    || bot.Aircraft.NetworkHQ != s.Hq || bot.Brain.ShouldRtb)
                {
                    continue;
                }
                if (CapabilityReader.Of(bot.Aircraft).LongAaStores > 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Finds the live position or pending spawn airbase of an already-flying / spawning sibling AWACS hunt flight
        /// targeting the same enemy AWACS, so Flight #2 chooses a different area/airbase.
        /// </summary>
        private static bool TryGetAwacsHuntSiblingOrigin(DirectorState s, MissionRequest r, out XZ originPos)
        {
            if (r != null && r.AwacsHunt && r.TargetId != 0)
            {
                for (int i = 0; i < s.Packages.Count; i++)
                {
                    Package pkg = s.Packages[i];
                    if (pkg.Request.Id == r.Id || !pkg.Request.AwacsHunt || pkg.Request.TargetId != r.TargetId)
                    {
                        continue;
                    }
                    for (int m = 0; m < pkg.Members.Count; m++)
                    {
                        BotState b = BotRegistry.FindById(pkg.Members[m].BotId);
                        if (b != null && !b.DeathReported && b.Aircraft != null && !b.Aircraft.disabled)
                        {
                            GlobalPosition gp = b.Aircraft.GlobalPosition();
                            originPos = new XZ(gp.x, gp.z);
                            return true;
                        }
                    }
                }
                IReadOnlyList<MissionRequest> items = s.Queue.Items;
                for (int i = 0; i < items.Count; i++)
                {
                    MissionRequest other = items[i];
                    if (other.Id != r.Id && other.AwacsHunt && other.TargetId == r.TargetId
                        && SortieFactory.TryGetPendingOrigin(s.Hq, other.Id, out originPos))
                    {
                        return true;
                    }
                }
            }
            originPos = default;
            return false;
        }

        /// <summary>
        /// 0.21.0: support orbits — 1 AWACS (radome) behind the front and up to 1 EW stand-off jammer (SOJ) against enemy radar SAMs.
        /// </summary>
        private static void ProduceSupport(DirectorState s, double now)
        {
            PriorityTable table = DirectorTable.Table;
            string set = DirectorConfig.PrioritySet.Value;
            SortieFactory.FreeSlots(s.Hq, out float limit);
            XZ home = NearestAirbase(s.Hq, new XZ(0, 0));
            PlayerComplementTuning pcTuning = DirectorConfig.PlayerComplementTuning;

            PostPlayerStrikeJamRequests(s, now);

            bool airborneAwacs = HasAirborneSupport(s.Hq, awacs: true);
            bool suppressAwacs = PlayerComplementPolicy.ShouldSuppressNewAwacs(in s.LastPlayers, in pcTuning) && !airborneAwacs;
            if (suppressAwacs)
            {
                if (!s.LastAwacsSuppressedByPlayer)
                {
                    s.LastAwacsSuppressedByPlayer = true;
                    LogDecision(s, DecisionCategory.Request, DecisionTone.Neutral, 0, 0, 0,
                        "AWACS covered by player",
                        "Skipping duplicate AI AWACS demand while " + s.LastPlayers.AwacsCount + " player AWACS active");
                }
            }
            else
            {
                s.LastAwacsSuppressedByPlayer = false;
            }
            int awacsMinLimit = PlayerComplementPolicy.EffectiveAwacsMinLimit(DirectorConfig.AwacsMinLimit.Value, in s.LastPlayers, in pcTuning);
            s.AwacsStationsWanted = 0;
            if (DirectorConfig.AwacsEnabled.Value && !suppressAwacs && (limit >= awacsMinLimit || airborneAwacs) && AnyRoleCapable(s, MissionType.Awacs, 0f))
            {
                float weight = table.MissionWeight(set, MissionType.Awacs)
                    * PlayerComplementPolicy.PriorityMultiplier(MissionType.Awacs, in s.LastPlayers, in pcTuning);
                ProduceAwacs(s, home, limit, weight, now);
            }

            bool airborneSoj = HasAirborneSupport(s.Hq, awacs: false);
            bool suppressEw = PlayerComplementPolicy.ShouldSuppressDuplicateEw(limit, in s.LastPlayers, in pcTuning) && !airborneSoj;
            bool allowEwSmall = PlayerComplementPolicy.ShouldAllowEwOnSmallLimit(in s.LastPlayers, in pcTuning);
            if (DirectorConfig.EwEnabled.Value && !suppressEw && (allowEwSmall || !(limit <= 6f && ActiveAwacsHasJammer(s)) || airborneSoj))
            {
                uint bestRadarId = 0;
                XZ bestRadarPos = default;
                float bestRange = 0f;
                float ewPrio = 55f;

                // Keep an active SupportEw package's current target if it is still alive/known and no higher-priority
                // unserviced JamRequest preempts it; prevents Medusa from ping-ponging or self-killing SupportEw as "gone".
                uint activeEwTarget = 0;
                MissionRequest activeEw = null;
                uint activeEwBot = 0;
                XZ sojPos = default;
                for (int pi = 0; pi < s.Packages.Count; pi++)
                {
                    if (s.Packages[pi].Request.Type == MissionType.Soj
                        && string.Equals(s.Packages[pi].Request.TaskId, SupportEw, StringComparison.Ordinal))
                    {
                        activeEw = s.Packages[pi].Request;
                        activeEwTarget = activeEw.TargetId;
                        activeEwBot = FirstOf(s.Packages[pi], MissionType.Soj);
                        break;
                    }
                }
                if (activeEwTarget != 0 && KnownGround.TryGetValue(activeEwTarget, out Known ak) && ak.Unit != null && !ak.Unit.disabled)
                {
                    bestRadarId = activeEwTarget;
                    bestRadarPos = ak.Pos;
                    ewPrio = 70f;
                    AdStation[] aspecs = AirDefenceTypes.Of(ak.Unit);
                    for (int i = 0; i < aspecs.Length; i++)
                    {
                        if (aspecs[i].Class == ThreatClass.SamRadar)
                        {
                            bestRange = Mathf.Max(bestRange, aspecs[i].Range);
                        }
                    }
                }
                else if (activeEwTarget != 0 && TryFindEnemyAwacs(activeEwTarget, out XZ activeAwacsPos))
                {
                    bestRadarId = activeEwTarget;
                    bestRadarPos = activeAwacsPos;
                    ewPrio = DirectorConfig.AwacsJamPriority != null
                        ? DirectorConfig.AwacsJamPriority.Value
                        : AwacsCounterPolicy.DefaultJamPriority;
                    bestRange = 0f;
                }
                // Only a radar that can be blinded from outside the hot zones is worth the aircraft; deep targets are left alone.
                if (bestRadarId != 0 && !TrySojStation(s, activeEw, bestRadarId, bestRadarPos, out sojPos))
                {
                    bestRadarId = 0;
                    bestRange = 0f;
                    ewPrio = 55f;
                }

                // Prioritize unserviced JamRequests from locked allies / blocked strikes (or refresh active target priority).
                if (TryGetSafeJamRequest(s, activeEw, now, out JamRequest jr, out XZ jrStation))
                {
                    float jrPrio = Math.Max(80f, jr.Priority);
                    if (bestRadarId == 0 || jr.TargetId == bestRadarId
                        || JamCover.ShouldRetarget(Covered(s, bestRadarId, bestRadarPos, activeEw.Id, needRoom: false), ewPrio, jrPrio,
                            XZ.Distance(BotPos(activeEwBot, sojPos), sojPos), XZ.Distance(BotPos(activeEwBot, sojPos), jrStation)))
                    {
                        bestRadarId = jr.TargetId;
                        bestRadarPos = jr.Pos;
                        sojPos = jrStation;
                        ewPrio = jrPrio;
                        bestRange = 0f;
                        if (KnownGround.TryGetValue(jr.TargetId, out Known jk) && jk.Unit != null && !jk.Unit.disabled)
                        {
                            AdStation[] jspecs = AirDefenceTypes.Of(jk.Unit);
                            for (int i = 0; i < jspecs.Length; i++)
                            {
                                if (jspecs[i].Class == ThreatClass.SamRadar)
                                {
                                    bestRange = Mathf.Max(bestRange, jspecs[i].Range);
                                }
                            }
                        }
                    }
                }

                if (bestRadarId == 0)
                {
                    double bestDist = double.MaxValue;
                    foreach (KeyValuePair<uint, Known> pair in KnownGround)
                    {
                        Known k = pair.Value;
                        if (k.Unit == null || k.Unit.disabled)
                        {
                            continue;
                        }
                        float samRange = 0f;
                        bool radar = k.Class == TargetClass.Radar;
                        AdStation[] specs = AirDefenceTypes.Of(k.Unit);
                        for (int i = 0; i < specs.Length; i++)
                        {
                            if (specs[i].Class == ThreatClass.SamRadar)
                            {
                                radar = true;
                                samRange = Mathf.Max(samRange, specs[i].Range);
                            }
                        }
                        if (!radar)
                        {
                            continue;
                        }
                        double d = XZ.Distance(home, k.Pos);
                        if (d < bestDist && JammerOn(s, pair.Key, activeEw != null ? activeEw.Id : 0) == null
                            && !Covered(s, pair.Key, k.Pos, activeEw != null ? activeEw.Id : 0, needRoom: false)
                            && TrySojStation(s, null, pair.Key, k.Pos, out XZ station))
                        {
                            bestDist = d;
                            bestRadarId = pair.Key;
                            bestRadarPos = k.Pos;
                            sojPos = station;
                            bestRange = samRange;
                        }
                    }
                }
                if (bestRadarId == 0 && activeEw != null && TargetAlive(activeEwTarget))
                {
                    // Nothing can be jammed safely now: the jammer in the air waits behind the own lines (Advance), it does not go home.
                    bestRadarId = activeEwTarget;
                    sojPos = SojRetreat(s, activeEw.TargetPos);
                }
                if (bestRadarId != 0 && AnyRoleCapable(s, MissionType.Soj, bestRange))
                {
                    float sojFinalPrio = ewPrio * table.MissionWeight(set, MissionType.Soj)
                        * PlayerComplementPolicy.PriorityMultiplier(MissionType.Soj, in s.LastPlayers, in pcTuning);
                    MissionRequest r = Upsert(s, MissionType.Soj, bestRadarId, SupportEw, sojPos,
                        sojFinalPrio, RequestSource.Director, now, matchByTaskId: true);
                    r.ThreatRange = bestRange;
                    r.TargetType = TypeOf(bestRadarId);
                }
            }
        }

        private static float ComplementPriority(DirectorState s, MissionType role, XZ targetPos, bool isStanding = false, bool allowDeconflict = false)
        {
            PlayerComplementTuning t = DirectorConfig.PlayerComplementTuning;
            float mult = PlayerComplementPolicy.PriorityMultiplier(role, in s.LastPlayers, in t, isStanding);
            if (allowDeconflict && (role == MissionType.Strike || role == MissionType.Sead)
                && PlayerMissionObserver.IsPlayerHeadingToTarget(s.Hq, targetPos, logisticsOnly: false))
            {
                mult *= PlayerComplementPolicy.StrikeDeconflictMultiplier;
            }
            return mult;
        }

        private static void PostPlayerStrikeJamRequests(DirectorState s, double now)
        {
            PlayerComplementTuning t = DirectorConfig.PlayerComplementTuning;
            if (!t.Enabled || !t.PlayerStrikeEwSupport || t.Strength <= 0f || s.LastPlayers.TotalPlayers <= 0)
            {
                return;
            }
            PlayerMissionObserver.FactionSnapshot snap = PlayerMissionObserver.SnapshotOf(s.Hq);
            for (int i = 0; i < snap.Players.Count; i++)
            {
                PlayerObservation obs = snap.Players[i];
                if ((obs.Role != PlayerMissionRole.Strike && obs.Role != PlayerMissionRole.Sead)
                    || obs.SpeedMps < PlayerComplementPolicy.MinHeadingSpeedMps)
                {
                    continue;
                }
                uint bestRadarId = 0;
                XZ bestRadarPos = default;
                double bestDist = double.MaxValue;
                foreach (KeyValuePair<uint, Known> pair in KnownGround)
                {
                    Known k = pair.Value;
                    if (k.Unit == null || k.Unit.disabled)
                    {
                        continue;
                    }
                    bool isRadar = k.Class == TargetClass.Radar;
                    if (!isRadar)
                    {
                        AdStation[] specs = AirDefenceTypes.Of(k.Unit);
                        for (int si = 0; si < specs.Length; si++)
                        {
                            if (specs[si].Class == ThreatClass.SamRadar)
                            {
                                isRadar = true;
                                break;
                            }
                        }
                    }
                    if (!isRadar)
                    {
                        continue;
                    }
                    if (!PlayerComplementPolicy.IsHeadingToward(
                        obs.Pos, obs.VelX, obs.VelZ, k.Pos, PlayerComplementPolicy.PlayerStrikeEwSupportRadiusMeters))
                    {
                        continue;
                    }
                    double d = XZ.Distance(obs.Pos, k.Pos);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestRadarId = pair.Key;
                        bestRadarPos = k.Pos;
                    }
                }
                if (bestRadarId != 0)
                {
                    JamCoordinator.RequestJamById(
                        s.Hq, bestRadarId, bestRadarPos,
                        JamRequestReason.PlayerStrike, obs.UnitId, 95f, 20f);
                }
            }
        }

        private static bool HasAirborneSupport(FactionHQ hq, bool awacs)
        {
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState b = bots[i];
                if (b == null || !b.IsDirectorCombatant || b.Aircraft == null || b.Aircraft.disabled || b.Aircraft.NetworkHQ != hq)
                {
                    continue;
                }
                bool isAwacs = AI.Tactics.PilotProfile.Loadout(b).IsAwacs;
                if (awacs)
                {
                    if (isAwacs)
                    {
                        return true;
                    }
                }
                else if (!isAwacs)
                {
                    Capability cap = CapabilityReader.Of(b.Aircraft);
                    if (cap.Jammer && cap.AgStores == 0 && cap.ArmStores == 0)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool HasAirborneBmdLaser(FactionHQ hq)
        {
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState b = bots[i];
                if (b == null || b.DeathReported || !b.IsDirectorCombatant || b.Brain.ShouldRtb
                    || b.Aircraft == null || b.Aircraft.disabled || b.Aircraft.NetworkHQ != hq)
                {
                    continue;
                }
                if (CapabilityReader.Of(b.Aircraft).HasBmdLaser)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ActiveAwacsHasJammer(DirectorState s)
        {
            for (int i = 0; i < s.Packages.Count; i++)
            {
                Package pkg = s.Packages[i];
                if (pkg.Request.Type != MissionType.Awacs)
                {
                    continue;
                }
                for (int k = 0; k < pkg.Members.Count; k++)
                {
                    BotState b = BotRegistry.FindById(pkg.Members[k].BotId);
                    if (b != null && !b.DeathReported && b.Aircraft != null && CapabilityReader.Of(b.Aircraft).Jammer)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool AnyRoleCapable(DirectorState s, MissionType role, float threatRange)
        {
            if (SortieFactory.CanSupply(s.Hq, role, threatRange))
            {
                return true;
            }
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState bot = bots[i];
                if (!bot.IsDirectorCombatant || bot.DeathReported || bot.Aircraft == null || bot.Aircraft.NetworkHQ != s.Hq)
                {
                    continue;
                }
                if (CapabilityReader.Of(bot.Aircraft).Fit(role, threatRange) > 0f)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Phase 11 standing tasks + 0.21.0 Exclusive anti-air filler: keeps a side active when it has no work of its own, AND
        /// spawns extra anti-air sweeps/CAPs when free AI aircraft slots remain so Exclusive mode never idles below limit.
        /// </summary>
        private static void ProduceStanding(DirectorState s, double now)
        {
            if (!DirectorConfig.ExclusiveSorties || !DirectorConfig.StandingTasks.Value)
            {
                return;
            }
            string set = DirectorConfig.PrioritySet.Value;
            bool defense = string.Equals(set, "defense", StringComparison.OrdinalIgnoreCase);
            int freeSlots = SortieFactory.FreeSlots(s.Hq, out _);
            bool hasOwnWork = false;
            bool hasUnfilledWork = false;
            IReadOnlyList<MissionRequest> items = s.Queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                if (!r.Seen || (r.TaskId != null && r.TaskId.StartsWith("standing:", StringComparison.Ordinal)))
                {
                    continue;
                }
                if (r.State == RequestState.Open || r.State == RequestState.Waiting)
                {
                    hasUnfilledWork = true;
                }
                bool own = defense ? r.Type == MissionType.Cap || r.Type == MissionType.Intercept
                    : r.Type == MissionType.Strike || r.Type == MissionType.Sead;
                if (own && r.State != RequestState.Rejected && r.State != RequestState.Done)
                {
                    hasOwnWork = true;
                }
            }
            // If the faction already has work AND either no free slots or unfilled higher-priority requests waiting, no filler needed.
            if (hasOwnWork && (freeSlots <= 0 || hasUnfilledWork))
            {
                return;
            }
            PriorityTable table = DirectorTable.Table;
            XZ home = NearestAirbase(s.Hq, new XZ(0, 0));
            if (!defense && !hasOwnWork)
            {
                if (BestKnownGround(home, 0f, out uint id, out XZ pos, out float priority, out string type)
                    && !IsRecentlyRejected(s.Queue, id, now))
                {
                    float standingStrikePrio = Math.Max(priority, 10f) * table.MissionWeight(set, MissionType.Strike)
                        * ComplementPriority(s, MissionType.Strike, pos, isStanding: true, allowDeconflict: true);
                    MissionRequest r = Upsert(s, MissionType.Strike, id, StandingStrike, pos,
                        standingStrikePrio, RequestSource.Director, now);
                    r.Value = priority;
                    r.TargetType = type;
                    if (freeSlots <= 1)
                    {
                        return;
                    }
                }
            }
            if (DirectorConfig.AllowCap != null && !DirectorConfig.AllowCap.Value)
            {
                return;
            }
            if (!defense && NearestEnemyAirbase(s.Hq, home, out XZ epos))
            {
                XZ ownBase = NearestAirbase(s.Hq, epos);
                var mid = new XZ(0.5 * (ownBase.X + epos.X), 0.5 * (ownBase.Z + epos.Z));
                XZ sweepStation = SafeCapStation(s.Hq, mid, ownBase, pullToFrontline: false);
                float sweepPrio = 30f * table.MissionWeight(set, MissionType.Cap)
                    * ComplementPriority(s, MissionType.Cap, sweepStation, isStanding: true);
                Upsert(s, MissionType.Cap, 0, StandingSweep, sweepStation, sweepPrio, RequestSource.Director, now);
                return;
            }
            bool found = false;
            double best = double.MaxValue;
            XZ point = home;
            foreach (Airbase ab in s.Hq.GetAirbases())
            {
                if (ab == null || ab.center == null || ab.disabled)
                {
                    continue;
                }
                GlobalPosition c = ab.center.GlobalPosition();
                var xz = new XZ(c.x, c.z);
                double dist = NearestEnemyAir(xz);
                double score = double.IsNaN(dist) ? 1e12 : dist;
                if (!found || score < best)
                {
                    best = score;
                    point = xz;
                    found = true;
                }
            }
            if (found)
            {
                float capPrio = 30f * table.MissionWeight(set, MissionType.Cap)
                    * ComplementPriority(s, MissionType.Cap, point, isStanding: true);
                Upsert(s, MissionType.Cap, 0, StandingCap, point, capPrio, RequestSource.Director, now);
            }
        }

        private static bool IsRecentlyRejected(RequestQueue q, uint targetId, double now)
        {
            IReadOnlyList<MissionRequest> items = q.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                if (r.TargetId == targetId && r.State == RequestState.Rejected && now < r.CooldownUntil)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Keeps CAP (Combat Air Patrol) stations on the friendly side of the AO and clear of active enemy airbases
        /// (at least <see cref="DirectorConfig.CapMinEnemyAirbaseDistance"/>, default 25 km), so CAP fighters never
        /// orbit directly over an enemy runway or its situational airbase risk ring.
        /// </summary>
        private static XZ SafeCapStation(FactionHQ ownHq, XZ raw, XZ ownHome, bool pullToFrontline)
        {
            XZ station = raw;
            if (pullToFrontline)
            {
                double distHome = XZ.Distance(ownHome, raw);
                if (distHome > 1000.0)
                {
                    // Pull unspotted-objective CAP back to 65 % of the friendly->objective leg so it covers the AO approach.
                    station = new XZ(ownHome.X + (raw.X - ownHome.X) * 0.65, ownHome.Z + (raw.Z - ownHome.Z) * 0.65);
                }
            }
            float minDist = DirectorConfig.CapMinEnemyAirbaseDistance != null
                ? DirectorConfig.CapMinEnemyAirbaseDistance.Value : 25000f;
            if (minDist <= 0f || FactionRegistry.airbaseLookup == null)
            {
                return station;
            }
            for (int pass = 0; pass < 2; pass++)
            {
                bool moved = false;
                foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
                {
                    if (ab == null || ab.center == null || ab.disabled || ab.CurrentHQ == null || ab.CurrentHQ == ownHq)
                    {
                        continue;
                    }
                    GlobalPosition p = ab.center.GlobalPosition();
                    var ep = new XZ(p.x, p.z);
                    double d = XZ.Distance(station, ep);
                    if (d >= minDist)
                    {
                        continue;
                    }
                    double dx = ownHome.X - ep.X;
                    double dz = ownHome.Z - ep.Z;
                    double len = Math.Sqrt(dx * dx + dz * dz);
                    if (len < 1.0)
                    {
                        dx = station.X - ep.X;
                        dz = station.Z - ep.Z;
                        len = Math.Sqrt(dx * dx + dz * dz);
                    }
                    if (len < 1.0)
                    {
                        dx = 1.0;
                        dz = 0.0;
                        len = 1.0;
                    }
                    double push = Math.Min(minDist, len);
                    station = new XZ(ep.X + (dx / len) * push, ep.Z + (dz / len) * push);
                    moved = true;
                }
                if (!moved)
                {
                    break;
                }
            }
            return MapBounds.Clamp(station, MapInfo.SizeX, MapInfo.SizeZ);
        }

        /// <summary>Nearest active enemy airbase to <paramref name="from"/> (for standing sweeps when no ground target is known).</summary>
        private static bool NearestEnemyAirbase(FactionHQ ownHq, XZ from, out XZ pos)
        {
            pos = default;
            double best = double.MaxValue;
            bool found = false;
            foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
            {
                if (ab == null || ab.center == null || ab.disabled || ab.CurrentHQ == null || ab.CurrentHQ == ownHq)
                {
                    continue;
                }
                GlobalPosition p = ab.center.GlobalPosition();
                var xz = new XZ(p.x, p.z);
                double d = XZ.Distance(from, xz);
                if (d < best)
                {
                    best = d;
                    pos = xz;
                    found = true;
                }
            }
            return found;
        }

        internal static MissionRequest Upsert(DirectorState s, MissionType type, uint targetId, string taskId, XZ pos, float priority, RequestSource source,
            double now, bool matchByTaskId = false)
        {
            MissionRequest r = s.Queue.Upsert(type, targetId, taskId, pos, priority, source, now, out bool created, matchByTaskId);
            if (string.IsNullOrEmpty(r.OriginTag))
            {
                r.OriginTag = DirectorExplain.OriginOf(source, type, taskId);
            }
            if (created)
            {
                TraceRequest(s, r, "new", source == RequestSource.Editor ? "objective"
                    : source == RequestSource.Generator ? "generator"
                    : taskId != null && taskId.StartsWith("report:", StringComparison.Ordinal) ? "report"
                    : taskId != null && taskId.StartsWith("clear:", StringComparison.Ordinal) ? "clear"
                    : taskId != null && taskId.StartsWith("standing:", StringComparison.Ordinal) ? "standing"
                    : HvtPolicy.IsHvtTask(taskId) ? "hvt"
                    : type == MissionType.Strike ? "worthy" : "defence");
                LogDecision(s, DecisionCategory.Request, DecisionTone.Neutral, r.Id, 0, 0,
                    "New " + MissionTypes.Name(type).ToUpperInvariant() + " #" + r.Id,
                    r.OriginTag + " prio " + F(priority, "0") + (taskId != null ? " (" + taskId + ")" : ""));
            }
            else if (r.State == RequestState.Open && (r.Reason == "retry" || r.Reason == "again") && r.LastChangeAt == now)
            {
                TraceRequest(s, r, "open", r.Reason);
                LogDecision(s, DecisionCategory.Request, DecisionTone.Neutral, r.Id, 0, 0,
                    "Retry " + MissionTypes.Name(type).ToUpperInvariant() + " #" + r.Id,
                    r.Reason == "again" ? "Target is back; re-evaluating" : "Cooldown expired; re-evaluating");
            }
            return r;
        }

        // ------------------------------------------------------------------ element reports (0.8.0)

        private const string ReasonRtb = "rtb";

        private static readonly string[] PairReportNames = { "pair_idle", "pair_engaged", "pair_defending", "pair_winchester", "pair_separated" };

        /// <summary>
        /// Phase 6: a pair's state changed (engaged, defending, winchester, separated). Members of a package carry it: an engaged or
        /// defending pair is not diverted (<see cref="CollectCandidates"/>), a member whose brain went home is released.
        /// </summary>
        public static void OnElementReport(BotState lead, BotState wing, Pure.Element.PairState state, int elementId)
        {
            if (!DirectorConfig.On || lead == null || lead.Aircraft == null)
            {
                return;
            }
            DirectorState s = StateOf(lead.Aircraft.NetworkHQ);
            if (s == null)
            {
                return;
            }
            for (int i = 0; i < s.Packages.Count; i++)
            {
                Package pkg = s.Packages[i];
                for (int k = 0; k < pkg.Members.Count; k++)
                {
                    Member m = pkg.Members[k];
                    if (m.BotId != lead.Id && (wing == null || m.BotId != wing.Id))
                    {
                        continue;
                    }
                    m.Pair = state;
                    var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirReport);
                    e.A = PairReportNames[(int)state < PairReportNames.Length ? (int)state : 0];
                    e.B = MissionTypes.Name(m.Role);
                    e.I0 = elementId;
                    e.I1 = pkg.Request.Id;
                    TraceLog.Emit(ref e, BotRegistry.FindById(m.BotId));
                }
            }
        }

        internal static bool Knows(FactionHQ hq, Unit unit, double now)
        {
            return hq.trackingDatabase.ContainsKey(unit.persistentID);
        }

        private static string TypeOf(uint id)
        {
            return KnownGround.TryGetValue(id, out Known k) && k.Unit != null && k.Unit.definition != null ? k.Unit.definition.unitName : null;
        }
    }
}

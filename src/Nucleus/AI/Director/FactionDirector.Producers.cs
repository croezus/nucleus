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
        // ------------------------------------------------------------------ producers

        /// <summary>
        /// Own objectives: known DestroyUnits targets → a strike per cluster (objective bonus); targets the faction does not know yet →
        /// a recce CAP over them (the objective marker is shown to the players too). CaptureAirbase objectives are recorded as a passive
        /// defender-clearing bonus for Strike/SEAD rather than spawning CAP (Combat Air Patrol) over enemy airbases.
        /// </summary>
        private static void ProduceObjectives(DirectorState s, double now)
        {
            ObjectiveUnits.Clear();
            CaptureAirbases.Clear();
            s.Objectives = ObjectiveReader.ReadOwn(s.Hq, OwnTargets);
            PriorityTable table = DirectorTable.Table;
            string set = DirectorConfig.PrioritySet.Value;
            float strikeWeight = table.MissionWeight(set, MissionType.Strike);
            float capWeight = table.MissionWeight(set, MissionType.Cap);
            UnknownCount.Clear();
            UnknownSum.Clear();

            // Group by objective: known units cluster into strikes.
            string current = null;
            Contacts.Clear();
            for (int i = 0; i <= OwnTargets.Count; i++)
            {
                ObjTarget t = i < OwnTargets.Count ? OwnTargets[i] : default;
                string name = i < OwnTargets.Count ? t.Objective : null;
                if (!string.Equals(name, current, StringComparison.Ordinal) && current != null)
                {
                    FlushObjectiveStrikes(s, current, now, strikeWeight, table.ObjectiveBonus);
                    Contacts.Clear();
                }
                current = name;
                if (i == OwnTargets.Count)
                {
                    break;
                }
                if (t.Kind == ObjKind.Capture)
                {
                    var abPos = new XZ(t.Pos.x, t.Pos.z);
                    bool duplicate = false;
                    for (int cIdx = 0; cIdx < CaptureAirbases.Count; cIdx++)
                    {
                        if (XZ.Distance(abPos, CaptureAirbases[cIdx]) <= 2000.0)
                        {
                            duplicate = true;
                            break;
                        }
                    }
                    if (!duplicate)
                    {
                        CaptureAirbases.Add(abPos);
                    }
                    TraceObjective(s, t.Objective, "capture", 1, 0, t.Pos);
                    continue;
                }
                uint id = t.Unit.persistentID.Id;
                ObjectiveUnits.Add(id);
                if (KnownGround.TryGetValue(id, out Known k))
                {
                    Contacts.Add(new GroundContact(id, k.Pos, k.Priority + table.ObjectiveBonus + GroundProximityBonus(k.Pos)));
                }
                else
                {
                    UnknownCount.TryGetValue(t.Objective, out int n);
                    UnknownSum.TryGetValue(t.Objective, out XZ sum);
                    UnknownCount[t.Objective] = n + 1;
                    UnknownSum[t.Objective] = new XZ(sum.X + t.Pos.x, sum.Z + t.Pos.z);
                }
            }
            if ((DirectorConfig.AllowCap == null || DirectorConfig.AllowCap.Value)
                && DirectorConfig.AllowObjectiveRecceCap != null && DirectorConfig.AllowObjectiveRecceCap.Value)
            {
                foreach (KeyValuePair<string, int> pair in UnknownCount)
                {
                    XZ sum = UnknownSum[pair.Key];
                    var raw = new XZ(sum.X / pair.Value, sum.Z / pair.Value);
                    XZ ownHome = NearestAirbase(s.Hq, raw);
                    XZ station = SafeCapStation(s.Hq, raw, ownHome, pullToFrontline: true);
                    Upsert(s, MissionType.Cap, 0, "recce:" + pair.Key, station, 30f * capWeight + table.ObjectiveBonus * 0.5f, RequestSource.Editor, now);
                }
            }
        }

        private static void FlushObjectiveStrikes(DirectorState s, string objective, double now, float weight, float bonus)
        {
            UnknownCount.TryGetValue(objective, out int unknown);
            int known = Contacts.Count;
            if (known == 0 && unknown == 0)
            {
                return;
            }
            XZ pos = known > 0 ? Contacts[0].Pos : default;
            TraceObjective(s, objective, "destroy", known + unknown, known, new GlobalPosition((float)pos.X, 0f, (float)pos.Z));
            if (known == 0)
            {
                return;
            }
            Clusterer.Build(Contacts, DirectorConfig.ClusterRadius.Value, Clusters);
            for (int c = 0; c < Clusters.Count; c++)
            {
                Cluster cl = Clusters[c];
                AimOf(s, cl, objective, out uint aimId, out XZ aimPos);
                float prio = cl.Value * weight * ComplementPriority(s, MissionType.Strike, aimPos, allowDeconflict: true);
                MissionRequest r = Upsert(s, MissionType.Strike, aimId, objective, aimPos, prio, RequestSource.Editor, now);
                r.Value = cl.Value;
                r.TargetType = TypeOf(aimId);
                r.Kind = StrikeKindOf(aimId);
            }
        }

        /// <summary>The cluster's aim unit: its seed, or the target of the strike already flying against it (N-19).</summary>
        private static void AimOf(DirectorState s, Cluster cl, string taskId, out uint id, out XZ pos)
        {
            MissionRequest flying = RequestLife.FlyingAmong(s.Queue, MissionType.Strike, taskId, cl.Members);
            if (flying != null && KnownGround.TryGetValue(flying.TargetId, out Known k))
            {
                id = flying.TargetId;
                pos = k.Pos;
                return;
            }
            id = cl.SeedId;
            pos = cl.SeedPos;
        }

        /// <summary>Clusters of known enemy ground units (not objective targets) worth the threshold → strike requests.</summary>
        private static void ProduceWorthy(DirectorState s, double now)
        {
            PriorityTable table = DirectorTable.Table;
            float weight = table.MissionWeight(DirectorConfig.PrioritySet.Value, MissionType.Strike);
            Contacts.Clear();
            foreach (KeyValuePair<uint, Known> pair in KnownGround)
            {
                if (!ObjectiveUnits.Contains(pair.Key))
                {
                    Contacts.Add(new GroundContact(pair.Key, pair.Value.Pos, pair.Value.Priority + GroundProximityBonus(pair.Value.Pos)));
                }
            }
            if (Contacts.Count == 0)
            {
                return;
            }
            Clusterer.Build(Contacts, DirectorConfig.ClusterRadius.Value, Clusters);
            int made = 0;
            for (int c = 0; c < Clusters.Count && made < MaxStrikeClusters; c++)
            {
                Cluster cl = Clusters[c];
                if (cl.Value < table.WorthyThreshold)
                {
                    continue;
                }
                AimOf(s, cl, null, out uint aimId, out XZ aimPos);
                float prio = cl.Value * weight * ComplementPriority(s, MissionType.Strike, aimPos, allowDeconflict: true);
                MissionRequest r = Upsert(s, MissionType.Strike, aimId, null, aimPos, prio, RequestSource.Director, now);
                r.Value = cl.Value;
                r.TargetType = TypeOf(aimId);
                r.Kind = StrikeKindOf(aimId);
                made++;
            }
        }

        /// <summary>Own units / airbases enemy objectives target → a CAP per group; known enemy aircraft near them → intercepts.</summary>
        private static void ProduceDefence(DirectorState s, double now)
        {
            ObjectiveReader.ReadThreatsTo(s.Hq, Threatened);
            DefendPoints.Clear();
            DefendPointInfos.Clear();
            s.InterceptBase = 0f;
            DefenceAssetsScratch.Clear();
            DefenceZonesScratch.Clear();
            PriorityTable table = DirectorTable.Table;
            string set = DirectorConfig.PrioritySet.Value;
            float capWeight = table.MissionWeight(set, MissionType.Cap);
            float interceptWeight = table.MissionWeight(set, MissionType.Intercept);
            bool alert = DirectorConfig.ExclusiveSorties && DirectorConfig.GroundAlert.Value
                && !string.Equals(set, "defense", StringComparison.OrdinalIgnoreCase);
            float alertRadius = Math.Max(1f, DirectorConfig.InterceptRadius.Value) * DirectorConfig.AlertRadiusFactor.Value;
            float rearDepth = DirectorConfig.DefenceRearDepth != null
                ? DirectorConfig.DefenceRearDepth.Value
                : DefenceZonePlanner.DefaultRearDepthMeters;
            if (Threatened.Count > 0)
            {
                DefenceAssetsScratch.Clear();
                for (int i = 0; i < Threatened.Count; i++)
                {
                    ObjTarget item = Threatened[i];
                    var pos = new XZ(item.Pos.x, item.Pos.z);
                    bool isAirbase = item.Unit == null;
                    TargetClass cls = isAirbase ? TargetClass.Strategic : ClassOf(item.Unit);
                    float importance = DefenceZonePlanner.AssetImportance(isAirbase, cls);
                    bool isRear = NearestEnemyAirbase(s.Hq, pos, out XZ enemyAb) && XZ.Distance(pos, enemyAb) > rearDepth;
                    bool isHvt = isAirbase || cls == TargetClass.Strategic || cls == TargetClass.Ship || cls == TargetClass.AircraftSpawn;
                    // Keep DefendPoints populated across all threatened objects so Intercept & TBM Intercept still react to every asset.
                    bool nearDefPt = false;
                    for (int k = 0; k < DefendPoints.Count; k++)
                    {
                        if (XZ.Distance(pos, DefendPoints[k]) < 8000.0)
                        {
                            DefendPointInfo existing = DefendPointInfos[k];
                            existing.IsRear |= isRear;
                            existing.IsHvt |= isHvt;
                            DefendPointInfos[k] = existing;
                            nearDefPt = true;
                            break;
                        }
                    }
                    if (!nearDefPt)
                    {
                        DefendPoints.Add(pos);
                        DefendPointInfos.Add(new DefendPointInfo { Pos = pos, IsRear = isRear, IsHvt = isHvt });
                    }
                    DefenceAssetsScratch.Add(new DefenceAsset
                    {
                        Id = (uint)(i + 1),
                        Pos = pos,
                        Importance = importance,
                        IsAirbase = isAirbase,
                        IsRear = isRear,
                        AnchorKey = isAirbase && !string.IsNullOrEmpty(item.Name) ? item.Name : null,
                    });
                }

                bool allowCap = DirectorConfig.AllowCap == null || DirectorConfig.AllowCap.Value;
                if (allowCap)
                {
                    var zoneTuning = new DefenceZoneTuning
                    {
                        FrontClusterRadius = DirectorConfig.DefenceFrontClusterRadius != null ? DirectorConfig.DefenceFrontClusterRadius.Value : 25000f,
                        RearClusterRadius = DirectorConfig.DefenceRearClusterRadius != null ? DirectorConfig.DefenceRearClusterRadius.Value : 55000f,
                        FrontCapRadius = DirectorConfig.CapRadius.Value,
                        RearCapRadius = DirectorConfig.DefenceRearCapRadius != null ? DirectorConfig.DefenceRearCapRadius.Value : 65000f,
                        MinZoneImportance = DirectorConfig.DefenceMinZoneImportance != null ? DirectorConfig.DefenceMinZoneImportance.Value : 2.0f,
                        MaxZones = DirectorConfig.MaxDefenceCapRequests != null ? DirectorConfig.MaxDefenceCapRequests.Value : 2,
                    };
                    DefenceZonePlanner.Plan(
                        DefenceAssetsScratch,
                        in zoneTuning,
                        alert,
                        (center, isRear, capR) => EnemyAirNear(center, isRear ? Math.Max(alertRadius, capR * 1.25f) : alertRadius) > 0,
                        DefenceZonesScratch);

                    for (int z = 0; z < DefenceZonesScratch.Count; z++)
                    {
                        DefenceZone zone = DefenceZonesScratch[z];
                        XZ defHome = NearestAirbase(s.Hq, zone.Center);
                        XZ defStation = SafeCapStation(s.Hq, zone.Center, defHome, pullToFrontline: false);
                        float zonePrio = (40f + 8f * Math.Min(zone.Importance, 10f) + (zone.EnemyAirNear ? 15f : 0f)) * capWeight
                            * ComplementPriority(s, MissionType.Cap, defStation);
                        MissionRequest req = Upsert(s, MissionType.Cap, 0, "defend:" + zone.ZoneKey, defStation, zonePrio, RequestSource.Director, now);
                        req.Radius = zone.CapRadius;
                    }
                }
            }
            // 0.22.4: always defend own active airbases and strategic HVTs (factories/ships) against approaching enemy aircraft,
            // even when no explicit editor objective targets them.
            for (int i = 0; i < FriendlyHvts.Count; i++)
            {
                XZ hvt = FriendlyHvts[i];
                bool isRear = NearestEnemyAirbase(s.Hq, hvt, out XZ enemyAb) && XZ.Distance(hvt, enemyAb) > rearDepth;
                bool nearExisting = false;
                for (int k = 0; k < DefendPoints.Count; k++)
                {
                    if (XZ.Distance(hvt, DefendPoints[k]) < 8000.0)
                    {
                        DefendPointInfo existing = DefendPointInfos[k];
                        existing.IsRear |= isRear;
                        existing.IsHvt = true;
                        DefendPointInfos[k] = existing;
                        nearExisting = true;
                        break;
                    }
                }
                if (!nearExisting)
                {
                    DefendPoints.Add(hvt);
                    DefendPointInfos.Add(new DefendPointInfo { Pos = hvt, IsRear = isRear, IsHvt = true });
                }
            }
            if (DefendPoints.Count == 0)
            {
                return;
            }
            float radius = DirectorConfig.InterceptRadius.Value;
            if (radius <= 0f)
            {
                return;
            }
            float priority = table.Of(set, TargetClass.Aircraft, null, null);
            if (priority <= 0f)
            {
                priority = 50f;
            }
            s.InterceptBase = priority;
            s.InterceptWeight = interceptWeight;
            int maxIntercepts = Math.Min(16, Math.Max(1, DirectorConfig.MaxInterceptRequests != null ? DirectorConfig.MaxInterceptRequests.Value : 3));
            InterceptPolicy.Select(EnemyAir, DefendPointInfos, radius, priority, maxIntercepts, InterceptSelections);
            // Intercepts under way count against the limit; one new rear intruder or enemy close to an HVT is always let in.
            int newLeft = maxIntercepts - FlyingIntercepts(s);
            bool extraLeft = true;
            for (int si = 0; si < InterceptSelections.Count; si++)
            {
                InterceptSelection sel = InterceptSelections[si];
                if (RequestLife.HvtInterceptFlying(s.Queue, sel.TargetId))
                {
                    continue;
                }
                MissionRequest flying = RequestLife.FlyingIntercept(s.Queue, sel.TargetId);
                if (flying == null)
                {
                    bool extra = sel.IsRearIntruder || sel.IsUrgent;
                    if (newLeft <= 0 && !(extra && extraLeft))
                    {
                        continue;
                    }
                    newLeft--;
                    extraLeft &= !extra;
                }
                // A target that turns from a frontline one into a rear intruder (or back) keeps the request that is flying.
                string taskId = flying != null ? flying.TaskId
                    : sel.IsRearIntruder ? RequestLife.RearInterceptPrefix + sel.TargetId : null;
                float interceptPrio = sel.BasePriority * interceptWeight
                    * ComplementPriority(s, MissionType.Intercept, sel.TargetPos);
                MissionRequest ir = Upsert(s, MissionType.Intercept, sel.TargetId, taskId, sel.TargetPos, interceptPrio,
                    RequestSource.Director, now, matchByTaskId: taskId != null);
                ir.UrgentIntercept = sel.IsUrgent;
                ir.CloserIntercept = false;
            }
            RequestCloserIntercept(s, now);

            s.MissileAims.Clear();
            // Clustered Intercept requests for incoming TBMs & long-range cruise salvos threatening friendly assets.
            // Grouping missiles into salvos prevents munition spam (e.g. 10x AGM-99) from creating 10 separate requests.
            if ((DirectorConfig.InterceptTbms == null || DirectorConfig.InterceptTbms.Value) && EnemyTbms.Count > 0)
            {
                float tbmRadius = DirectorConfig.TbmInterceptRadius != null
                    ? DirectorConfig.TbmInterceptRadius.Value
                    : Pure.Brain.MissileIntercept.DefaultDirectorRadiusMeters;
                float salvoRadius = DirectorConfig.TbmSalvoRadius != null
                    ? DirectorConfig.TbmSalvoRadius.Value
                    : Pure.Brain.MissileIntercept.DefaultSalvoRadiusMeters;
                int maxSalvos = DirectorConfig.MaxTbmInterceptRequests != null
                    ? DirectorConfig.MaxTbmInterceptRequests.Value
                    : Pure.Brain.MissileIntercept.DefaultMaxSalvoRequests;
                TbmSalvoInputs.Clear();
                float piledriverBmdRadius = Math.Max(tbmRadius, Pure.Brain.MissileIntercept.DefaultPiledriverBmdRadiusMeters);
                uint bestPiledriverId = 0;
                XZ bestPiledriverPos = default;
                float bestPiledriverTti = float.PositiveInfinity;
                for (int i = 0; i < EnemyTbms.Count; i++)
                {
                    TbmContact tbm = EnemyTbms[i];
                    if (tbm.IsPiledriver)
                    {
                        s.LastPiledriverAt = now;
                    }
                    float minTti = float.PositiveInfinity;
                    float checkRadius = tbm.IsPiledriver ? piledriverBmdRadius : tbmRadius;
                    for (int k = 0; k < DefendPoints.Count; k++)
                    {
                        if (Pure.Brain.MissileIntercept.Threatens(tbm.Pos, tbm.Vel, DefendPoints[k], checkRadius, tbm.IsPiledriver))
                        {
                            float tti = Pure.Brain.MissileIntercept.TtiSeconds(tbm.Pos, tbm.Vel, DefendPoints[k], tbm.IsPiledriver);
                            if (tti < minTti)
                            {
                                minTti = tti;
                            }
                        }
                    }
                    if (tbm.IsPiledriver && minTti < bestPiledriverTti)
                    {
                        bestPiledriverTti = minTti;
                        bestPiledriverId = tbm.Id;
                        bestPiledriverPos = tbm.Pos;
                    }
                    if (Pure.Brain.MissileIntercept.AimPoint(tbm.Pos, tbm.Vel, DefendPoints, tbmRadius, tbm.IsPiledriver, out XZ aim))
                    {
                        s.MissileAims[tbm.Id] = aim;
                        TbmSalvoInputs.Add(new Pure.Brain.TbmSalvoInput
                        {
                            Id = tbm.Id,
                            Pos = tbm.Pos,
                            Vel = tbm.Vel,
                            IsStrategic = tbm.IsStrategic,
                            IsPiledriver = tbm.IsPiledriver,
                            MinTti = minTti,
                            Aim = aim,
                        });
                    }
                }
                Pure.Brain.MissileIntercept.ClusterSalvos(TbmSalvoInputs, salvoRadius, maxSalvos, TbmSalvos);
                for (int si = 0; si < TbmSalvos.Count; si++)
                {
                    Pure.Brain.TbmSalvo salvo = TbmSalvos[si];
                    bool canScramble = salvo.IsStrategic && salvo.MinTti >= Pure.Brain.MissileIntercept.MinScrambleTtiSeconds;
                    float salvoPrio = (salvo.IsStrategic ? 220f : 125f) * interceptWeight;
                    // A strategic salvo becomes "air" when too little time is left to scramble; its interceptor flies on.
                    string taskId = RequestLife.FlyingTask(s.Queue, MissionType.Intercept,
                        (canScramble ? "tbm:strat:" : "tbm:air:") + si, (canScramble ? "tbm:air:" : "tbm:strat:") + si);
                    MissionRequest r = Upsert(s, MissionType.Intercept, salvo.LeadId, taskId, salvo.Pos, salvoPrio, RequestSource.Director, now, matchByTaskId: true);
                    r.DefendPoint = salvo.Aim;
                    r.HasDefendPoint = true;
                    r.SalvoIds.Clear();
                    r.SalvoIds.AddRange(salvo.Ids);
                    r.MinAaRange = salvo.IsPiledriver ? Pure.Brain.MissileIntercept.MinAaRangeMeters : 0f;
                }
                // The AWACS on station takes the lasers' part (UpdateLaserDuty), and an empty station asks for a Mercator itself.
                // Only a faction without AWACS stations (small AI limit, AWACS off or flown by a player) launches a laser sortie of its own.
                if (bestPiledriverId != 0 && s.AwacsStationsWanted > 0)
                {
                    TraceBmdDemand(s, null, bestPiledriverId, bestPiledriverTti, now);
                }
                else if (bestPiledriverId != 0)
                {
                    float bmdPrio = 260f * interceptWeight;
                    MissionRequest bmdReq = Upsert(s, MissionType.Intercept, bestPiledriverId, "tbm:laser:0",
                        bestPiledriverPos, bmdPrio, RequestSource.Director, now, matchByTaskId: true);
                    if (bmdReq != null)
                    {
                        bmdReq.LaserBmd = true;
                        TraceBmdDemand(s, bmdReq, bestPiledriverId, bestPiledriverTti, now);
                    }
                }
            }
        }

        /// <summary>
        /// Tracker #101: one request above the limit for an enemy much closer to an interceptor on its way than the interceptor's own target.
        /// <see cref="TryFillWithReassign"/> moves the aircraft over.
        /// </summary>
        private static void RequestCloserIntercept(DirectorState s, double now)
        {
            InterceptorsOnTask.Clear();
            if (DirectorConfig.AllowReassign != null && !DirectorConfig.AllowReassign.Value)
            {
                return;
            }
            float dwell = Math.Max(ReassignPolicy.DefaultDwellSeconds,
                DirectorConfig.ReassignDwellSeconds != null ? DirectorConfig.ReassignDwellSeconds.Value : 0f);
            for (int p = 0; p < s.Packages.Count; p++)
            {
                Package pkg = s.Packages[p];
                if (!IsPlainIntercept(pkg.Request) || IsUrgentOrRear(pkg.Request))
                {
                    continue;
                }
                for (int k = 0; k < pkg.Members.Count; k++)
                {
                    BotState bot = BotRegistry.FindById(pkg.Members[k].BotId);
                    if (bot == null || bot.DeathReported || bot.Aircraft == null || bot.Assignment == null || bot.Brain.ShouldRtb
                        || BusyInCombat(bot) || SupportsMissile(bot) || now - Math.Max(bot.LastReassignedAt, bot.Assignment.IssuedAt) < dwell)
                    {
                        continue;
                    }
                    GlobalPosition gp = bot.Aircraft.GlobalPosition();
                    var pos = new XZ(gp.x, gp.z);
                    InterceptorsOnTask.Add(new InterceptorOnTask
                    {
                        Pos = pos,
                        TargetDistance = XZ.Distance(pos, pkg.Request.TargetPos),
                        Priority = UnweightedPriority(s, pkg.Request),
                    });
                }
            }
            UpsertCloser(s, now);
        }

        /// <summary>Priority of an intercept as <see cref="InterceptPolicy"/> scores it, without the mission weight.</summary>
        private static float UnweightedPriority(DirectorState s, MissionRequest r) => s.InterceptWeight > 0f ? r.Priority / s.InterceptWeight : 0f;

        /// <summary>
        /// The request above the limit for the enemy without one that is closest to an aircraft of <see cref="InterceptorsOnTask"/>, or null.
        /// No aircraft is launched for it. With <paramref name="trial"/> only when that aircraft can take it.
        /// </summary>
        private static MissionRequest UpsertCloser(DirectorState s, double now, PlanCandidate? trial = null)
        {
            float weight = s.InterceptWeight;
            if (!InterceptPairing.PickCloser(EnemyAir, DefendPointInfos, DirectorConfig.InterceptRadius.Value, s.InterceptBase, InterceptorsOnTask, id => InterceptAsked(s, id),
                    out InterceptSelection sel)
                || (trial.HasValue && !CanTake(trial.Value, sel.TargetPos)))
            {
                return null;
            }
            string taskId = sel.IsRearIntruder ? RequestLife.RearInterceptPrefix + sel.TargetId : null;
            MissionRequest r = Upsert(s, MissionType.Intercept, sel.TargetId, taskId, sel.TargetPos,
                sel.BasePriority * weight * ComplementPriority(s, MissionType.Intercept, sel.TargetPos), RequestSource.Director, now,
                matchByTaskId: taskId != null);
            r.UrgentIntercept = sel.IsUrgent;
            r.CloserIntercept = true;
            return r;
        }

        /// <summary>This enemy has an intercept in the air, or one its producer named in this tick.</summary>
        private static bool InterceptAsked(DirectorState s, uint targetId)
        {
            IReadOnlyList<MissionRequest> items = s.Queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                if (r.Type == MissionType.Intercept && r.TargetId == targetId && (r.State == RequestState.Flying || (r.Seen && r.State != RequestState.Done)))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>An intercept of an enemy aircraft near own points; not a missile, AWACS or HVT task.</summary>
        private static bool IsPlainIntercept(MissionRequest r)
            => r != null && r.Type == MissionType.Intercept && RequestLife.ReasonOf(r.Type, r.TaskId) == FlyingReason.AirThreat;

        private static bool IsUrgentOrRear(MissionRequest r)
            => r.UrgentIntercept || (r.TaskId != null && r.TaskId.StartsWith(RequestLife.RearInterceptPrefix, StringComparison.Ordinal));

        private const double BmdTraceSeconds = 30.0;

        /// <summary>Whether a laser aircraft is up against the Piledrivers and, if not, what the last launch attempt of the faction failed on.</summary>
        private static void TraceBmdDemand(DirectorState s, MissionRequest r, uint missileId, float tti, double now)
        {
            if (now < s.NextBmdTraceAt)
            {
                return;
            }
            s.NextBmdTraceAt = now + BmdTraceSeconds;
            int free = SortieFactory.FreeSlots(s.Hq, out float limit);
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.BmdDemand);
            e.Faction = s.Name;
            bool up = r != null ? HasAirborneBmdLaser(s.Hq) : LaserOnStation(s);
            e.A = up ? "airborne" : LaserUnderway(s) ? "launching" : "needed";
            e.C = s.LaserSupply ? "can_launch" : s.LaserWanted ? "no_supply" : null;
            e.B = SortieFactory.LastBlockOf(s.Hq);
            e.I0 = r != null ? r.Id : 0;
            e.I1 = (int)missileId;
            e.I2 = (int)s.LaserNeed;
            e.F0 = tti;
            e.F1 = free;
            e.F2 = limit;
            e.F3 = DirectorEconomy.GetCachedContext(s.Hq).Balance;
            ReadEscalation(out float escalation, out float threshold);
            e.F4 = threshold > 0f ? escalation / threshold : float.NaN;
            TraceLog.Emit(ref e, null);
        }

        /// <summary>Plain and rear intercepts in the air whose target still threatens something.</summary>
        private static int FlyingIntercepts(DirectorState s)
        {
            int n = 0;
            IReadOnlyList<MissionRequest> items = s.Queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                if (r.State == RequestState.Flying && r.Type == MissionType.Intercept
                    && RequestLife.ReasonOf(r.Type, r.TaskId) == FlyingReason.AirThreat && StillWanted(r))
                {
                    n++;
                }
            }
            return n;
        }

        private const string StandingCap = "standing:cap";
        private const string StandingSweep = "standing:sweep";
        private const string StandingStrike = "standing:strike";
        private const string SupportAwacs = "support:awacs";
        private const string SupportAwacsB = "support:awacs:b";
        private const string SupportEw = "support:ew";

        /// <summary>
        /// 0.21.0 / 0.22.9: prioritized standalone SEAD requests (ARAD) against known enemy radar SAMs and search radars,
        /// ranked by threat reach, proximity to active/waiting/rejected strike targets, and proximity to friendly airbases.
        /// </summary>
        private static void ProduceSead(DirectorState s, double now)
        {
            PriorityTable table = DirectorTable.Table;
            string set = DirectorConfig.PrioritySet.Value;
            float seadWeight = table.MissionWeight(set, MissionType.Sead);
            int maxSead = DirectorConfig.MaxSeadRequests != null ? DirectorConfig.MaxSeadRequests.Value : 3;
            if (maxSead <= 0)
            {
                return;
            }
            XZ home = NearestAirbase(s.Hq, new XZ(0, 0));
            IReadOnlyList<MissionRequest> existing = s.Queue.Items;
            SeadScratch.Clear();

            foreach (KeyValuePair<uint, Known> pair in KnownGround)
            {
                Known k = pair.Value;
                if (k.Unit == null || k.Unit.disabled)
                {
                    continue;
                }
                bool isRadar = k.Class == TargetClass.Radar;
                float samRange = 0f;
                if (!isRadar)
                {
                    AdStation[] specs = AirDefenceTypes.Of(k.Unit);
                    for (int i = 0; i < specs.Length; i++)
                    {
                        if (specs[i].Class == ThreatClass.SamRadar)
                        {
                            isRadar = true;
                            samRange = Mathf.Max(samRange, specs[i].Range);
                        }
                    }
                }
                if (!isRadar || !AnyRoleCapable(s, MissionType.Sead, samRange))
                {
                    continue;
                }

                float score = Mathf.Max(55f, k.Priority * 1.15f) + Mathf.Min(samRange, 60000f) / 1500f;
                // Boost radars covering an active, waiting, or rejected Strike request.
                float coverRadius = Mathf.Max(15000f, samRange + 3000f);
                for (int rIdx = 0; rIdx < existing.Count; rIdx++)
                {
                    MissionRequest er = existing[rIdx];
                    if (er.Type == MissionType.Strike && er.State != RequestState.Done
                        && XZ.Distance(k.Pos, er.TargetPos) <= coverRadius)
                    {
                        score += er.State == RequestState.Rejected || er.State == RequestState.Waiting ? 55f : 30f;
                        break;
                    }
                }
                double dHome = XZ.Distance(home, k.Pos);
                score += (float)(20.0 / (1.0 + dHome / 40000.0));
                if (CaptureAirbases.Count > 0 && MinDistTo(k.Pos, CaptureAirbases) <= CaptureDefenderRadius)
                {
                    score += CaptureDefenderBonus;
                }
                SeadScratch.Add((pair.Key, k, samRange, score));
            }

            SeadScratch.Sort((a, b) => b.Score.CompareTo(a.Score));
            // Targets already being flown keep their places; the best of the others take what is left of the limit.
            int places = maxSead;
            for (int i = 0; i < SeadScratch.Count; i++)
            {
                if (IsFlying(existing, MissionType.Sead, SeadScratch[i].Id))
                {
                    places--;
                }
            }
            for (int i = 0; i < SeadScratch.Count; i++)
            {
                var item = SeadScratch[i];
                if (!IsFlying(existing, MissionType.Sead, item.Id) && !CoveredByPackage(s, item.Id) && places-- <= 0)
                {
                    continue;
                }
                float seadPrio = item.Score * seadWeight * ComplementPriority(s, MissionType.Sead, item.Known.Pos, allowDeconflict: true);
                MissionRequest r = Upsert(s, MissionType.Sead, item.Id, "sead:" + item.Id, item.Known.Pos,
                    seadPrio, RequestSource.Director, now);
                r.Value = item.Known.Priority;
                r.ThreatRange = item.SamRange;
                r.TargetType = TypeOf(item.Id);
            }
        }

        private static bool IsFlying(IReadOnlyList<MissionRequest> items, MissionType type, uint targetId)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].State == RequestState.Flying && items[i].Type == type && items[i].TargetId == targetId)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 0.22.9: DEAD (Destruction of Enemy Air Defences) follow-up — when a Strike request is blocked by unsuppressible
        /// or non-radar AD (Laser CIWS, IR SAM, SPAAG, or a Radar SAM outranging ARMs), generate high-priority Strike
        /// requests targeting the blocking AD units directly so standoff/stealth/CAS strikers dismantle the umbrella.
        /// </summary>
        private static void ProduceDead(DirectorState s, double now)
        {
            PriorityTable table = DirectorTable.Table;
            string set = DirectorConfig.PrioritySet.Value;
            float strikeWeight = table.MissionWeight(set, MissionType.Strike);
            IReadOnlyList<MissionRequest> items = s.Queue.Items;
            DeadQueuedScratch.Clear();
            int created = 0;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest f = items[i];
                if (f.State == RequestState.Flying && f.TaskId != null && f.TaskId.StartsWith("dead:", StringComparison.Ordinal))
                {
                    created++; // kept by KeepFlyingRequests while the unit lives (N-21)
                }
            }

            for (int i = 0; i < items.Count && created < 2; i++)
            {
                MissionRequest req = items[i];
                if (req.Type != MissionType.Strike || (req.TaskId != null && req.TaskId.StartsWith("dead:", StringComparison.Ordinal)))
                {
                    continue;
                }
                bool blocked = (req.State == RequestState.Rejected
                    && (string.Equals(req.Reason, RequestCheck.ReasonUnsuppressible, StringComparison.Ordinal)
                        || string.Equals(req.Reason, RequestCheck.ReasonNoSuppression, StringComparison.Ordinal)
                        || string.Equals(req.Reason, "no_sead_aircraft", StringComparison.Ordinal)))
                    || (req.State == RequestState.Waiting && string.Equals(req.Reason, "waiting_sead", StringComparison.Ordinal));
                if (!blocked)
                {
                    continue;
                }

                uint bestAdId = 0;
                Known bestAd = default;
                float bestAdScore = 0f;
                float bestAdRange = 0f;
                foreach (KeyValuePair<uint, Known> pair in KnownGround)
                {
                    if (DeadQueuedScratch.Contains(pair.Key))
                    {
                        continue;
                    }
                    Known k = pair.Value;
                    if (k.Unit == null || k.Unit.disabled || k.Unit is Ship)
                    {
                        continue;
                    }
                    AdStation[] specs = AirDefenceTypes.Of(k.Unit);
                    float adRange = 0f;
                    bool hasLaser = false;
                    bool isRadarOnly = k.Class == TargetClass.Radar;
                    for (int sp = 0; sp < specs.Length; sp++)
                    {
                        adRange = Mathf.Max(adRange, specs[sp].Range);
                    }
                    if (k.Unit.weaponStations != null)
                    {
                        for (int ws = 0; ws < k.Unit.weaponStations.Count; ws++)
                        {
                            WeaponInfo lwi = k.Unit.weaponStations[ws] != null ? k.Unit.weaponStations[ws].WeaponInfo : null;
                            if (lwi != null && lwi.energy && !lwi.jammer)
                            {
                                hasLaser = true;
                                adRange = Mathf.Max(adRange, Mathf.Max(lwi.targetRequirements.maxRange, 6000f));
                                break;
                            }
                        }
                    }
                    if (adRange <= 0f && !isRadarOnly)
                    {
                        continue;
                    }
                    double d = XZ.Distance(k.Pos, req.TargetPos);
                    if (d > Math.Max(8000.0, adRange + 2500.0))
                    {
                        continue;
                    }
                    float sc = k.Priority + (hasLaser ? 45f : 0f) + (isRadarOnly ? 35f : 0f) + adRange / 1000f;
                    if (sc > bestAdScore)
                    {
                        bestAdScore = sc;
                        bestAdId = pair.Key;
                        bestAd = k;
                        bestAdRange = adRange;
                    }
                }
                if (bestAdId != 0)
                {
                    DeadQueuedScratch.Add(bestAdId);
                    float prio = Mathf.Max(75f, bestAd.Priority * 1.25f) * strikeWeight;
                    MissionRequest deadReq = Upsert(s, MissionType.Strike, bestAdId, "dead:" + bestAdId, bestAd.Pos, prio, RequestSource.Director, now);
                    deadReq.Value = Mathf.Max(bestAd.Priority, table.WorthyThreshold);
                    deadReq.ThreatRange = bestAdRange;
                    deadReq.TargetType = TypeOf(bestAdId);
                    deadReq.Kind = bestAdRange > 15000f ? StrikeKind.Standoff : StrikeKind.AntiArmor;
                    if (deadReq.State != RequestState.Flying)
                    {
                        created++;
                    }
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using Nucleus.AI.Logistics;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Director
{
    internal static partial class FactionDirector
    {
        private const float HvtAirborneAltitude = 10f;
        /// <summary>A route check of an HVT intercept stands this long, s.</summary>
        private const double HvtRouteSeconds = 30.0;
        private const double HvtLookAheadSeconds = 120.0;

        internal struct HvtRoute
        {
            public double At;
            public float Risk;
        }

        private static readonly List<HvtPick> HvtPicks = new List<HvtPick>(16);
        private static readonly List<LogisticsDirector.AirMissionSnapshot> HvtTransports = new List<LogisticsDirector.AirMissionSnapshot>(16);
        private static readonly List<uint> HvtRouteScratch = new List<uint>(16);

        /// <summary>
        /// An escort for own HVTs in the air (players' aircraft are only read) that a known enemy fighter endangers. The producer alone
        /// keeps the request: it is named again for <see cref="HvtPolicy.HoldSeconds"/> after the threat is gone or the HVT has landed.
        /// </summary>
        private static void ProduceHvtEscorts(DirectorState s, double now)
        {
            if (!DirectorConfig.HvtEscortEnabled.Value || !DirectorConfig.PackagesOn || DirectorConfig.HvtMaxEscorts.Value <= 0)
            {
                return;
            }
            float minValue = DirectorConfig.HvtMinValue.Value;
            float radius = DirectorConfig.HvtThreatRadius.Value;
            LogisticsDirector.FillAirMissions(s.Hq, HvtTransports);
            HvtPicks.Clear();
            List<Aircraft> all = UnitRegistry.allAircraft;
            for (int i = 0; i < all.Count; i++)
            {
                Aircraft ac = all[i];
                if (ac == null || ac.disabled || ac.NetworkHQ != s.Hq || ac.definition == null
                    || (ac.Player != null && !DirectorConfig.HvtEscortPlayers.Value))
                {
                    continue;
                }
                uint id = ac.persistentID.Id;
                BotState bot = BotRegistry.FindById(id);
                if (bot != null && (bot.DeathReported || (bot.Assignment != null && bot.Assignment.Stratobomb)))
                {
                    continue; // an escort would give the stratobomber away
                }
                GlobalPosition gp = ac.GlobalPosition();
                var pos = new XZ(gp.x, gp.z);
                XZ destination = HvtDestination(ac, bot, pos, out bool delivered, out bool assault);
                Capability cap = CapabilityReader.Of(ac);
                bool cargo = !delivered && SortieFactory.HasAircraftCargoOrTroops(ac);
                float value = ac.definition.value;
                AirframeCatalog.TryGet(ac.definition, out RoleWeights roles);
                HvtKind kind = HvtPolicy.ClassifyOwn(in cap, cargo, assault, value, roles.Interceptor, minValue);
                MissionRequest live = LiveHvtRequest(s, MissionType.Escort, HvtPolicy.EscortPrefix, id);
                bool airborne = ac.radarAlt > HvtAirborneAltitude;
                HvtThreat threat = default;
                if (kind != HvtKind.None && airborne)
                {
                    threat = HvtPolicy.FindThreat(pos, destination, kind, EnemyAir, radius);
                }
                bool flying = live != null && live.State == RequestState.Flying;
                float priority;
                if (threat.Found && !HasPackageEscort(s, id))
                {
                    priority = HvtPolicy.EscortPriority(kind, value, threat.Distance, radius);
                }
                else if (live != null && live.State != RequestState.Rejected && now - live.LastWantedAt <= HvtPolicy.HoldSeconds)
                {
                    priority = live.Priority;
                }
                else
                {
                    continue;
                }
                HvtPicks.Add(new HvtPick
                {
                    Id = id,
                    Pos = pos,
                    Kind = kind,
                    Priority = priority,
                    Flying = flying,
                    CoolingDown = live != null && live.State == RequestState.Rejected && now < live.CooldownUntil,
                    Threat = threat.Found ? threat : new HvtThreat { Pos = destination },
                    TypeName = ac.definition.unitName,
                });
            }
            HvtPolicy.Rank(HvtPicks);
            float weight = DirectorTable.Table.MissionWeight(DirectorConfig.PrioritySet.Value, MissionType.Escort);
            int n = Math.Min(DirectorConfig.HvtMaxEscorts.Value, HvtPicks.Count);
            for (int i = 0; i < n; i++)
            {
                HvtPick p = HvtPicks[i];
                // A held request keeps its (already weighted) priority.
                float priority = p.Threat.Found ? p.Priority * weight : p.Priority;
                MissionRequest r = Upsert(s, MissionType.Escort, p.Id, HvtPolicy.EscortPrefix + p.Id, p.Pos, priority,
                    RequestSource.Director, now);
                r.TargetType = p.TypeName;
                r.EscortAxis = p.Threat.Pos;
                r.HvtThreatDistance = p.Threat.Found ? (float)p.Threat.Distance : float.PositiveInfinity;
                if (p.Threat.Found)
                {
                    r.LastWantedAt = now;
                }
                if (r.CreatedAt == now)
                {
                    LogDecision(s, DecisionCategory.Request, DecisionTone.Neutral, r.Id, 0, 0, "HVT needs an escort",
                        p.TypeName + " (" + p.Kind + "), enemy " + DirectorExplain.Km((float)p.Threat.Distance));
                }
            }
        }

        /// <summary>Where an own aircraft is going: its transport mission, its task's anchor, else along its course.</summary>
        private static XZ HvtDestination(Aircraft ac, BotState bot, XZ pos, out bool delivered, out bool assault)
        {
            delivered = false;
            assault = false;
            uint id = ac.persistentID.Id;
            for (int i = 0; i < HvtTransports.Count; i++)
            {
                LogisticsDirector.AirMissionSnapshot m = HvtTransports[i];
                if (m.AircraftId == id)
                {
                    delivered = m.Delivered;
                    assault = m.Kind == LogisticsNeedKind.AirbaseCapture;
                    return delivered ? pos : m.TargetPos;
                }
            }
            if (bot != null && bot.Assignment != null && bot.Assignment.HasAnchor)
            {
                return bot.Assignment.Anchor;
            }
            Vector3 v = ac.rb != null ? ac.rb.linearVelocity : Vector3.zero;
            return new XZ(pos.X + v.x * HvtLookAheadSeconds, pos.Z + v.z * HvtLookAheadSeconds);
        }

        /// <summary>True when the aircraft flies in a strike / SEAD package that has an escort of its own.</summary>
        private static bool HasPackageEscort(DirectorState s, uint id)
        {
            for (int i = 0; i < s.Packages.Count; i++)
            {
                Package pkg = s.Packages[i];
                if (pkg.Request.Type != MissionType.Escort && IsMember(pkg, id) && HasRole(pkg, MissionType.Escort))
                {
                    return true;
                }
            }
            return false;
        }

        private static MissionRequest LiveHvtRequest(DirectorState s, MissionType type, string prefix, uint id)
        {
            IReadOnlyList<MissionRequest> items = s.Queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                if (r.Type == type && r.TargetId == id && r.State != RequestState.Done
                    && r.TaskId != null && r.TaskId.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return r;
                }
            }
            return null;
        }

        /// <summary>
        /// Intercepts of tracked enemy HVTs anywhere within reach that known air defence and fighters do not cover. Runs after the
        /// defence producer: a target that one already names is left to it.
        /// </summary>
        private static void ProduceHvtIntercepts(DirectorState s, double now)
        {
            int max = DirectorConfig.HvtMaxIntercepts.Value;
            if (!DirectorConfig.HvtInterceptEnabled.Value || max <= 0)
            {
                return;
            }
            bool counterOn = DirectorConfig.AwacsCounterEnabled.Value;
            float maxReach = DirectorConfig.HvtInterceptReach.Value;
            float maxRisk = DirectorConfig.HvtInterceptAlr.Value;
            RiskGrid grid = RiskConfig.On ? RiskMap.GridOf(s.Hq) : null;
            HvtPicks.Clear();
            for (int i = 0; i < EnemyAir.Count; i++)
            {
                InterceptCandidate e = EnemyAir[i];
                if (e.Hvt == HvtKind.None || (e.IsAwacs && counterOn) || !TargetAlive(e.Id) || HasOtherIntercept(s, e.Id))
                {
                    continue;
                }
                MissionRequest live = LiveHvtRequest(s, MissionType.Intercept, HvtPolicy.InterceptPrefix, e.Id);
                bool flying = live != null && live.State == RequestState.Flying;
                XZ home = NearestAirbase(s.Hq, e.Pos);
                float risk = grid != null ? grid.RiskAt(e.Pos.X, e.Pos.Z, RiskBands.General, AdOnly) : 0f;
                float priority = HvtPolicy.InterceptPriority(in e, HvtReach(s, e.Pos, home), home, risk,
                    HvtPolicy.CountCover(e.Id, e.Pos, EnemyAir), flying, maxReach, maxRisk);
                if (priority <= 0f)
                {
                    continue;
                }
                HvtPicks.Add(new HvtPick
                {
                    Id = e.Id,
                    Pos = e.Pos,
                    Kind = e.Hvt,
                    Priority = priority,
                    Flying = flying,
                    CoolingDown = live != null && live.State == RequestState.Rejected && now < live.CooldownUntil,
                });
            }
            HvtPolicy.Rank(HvtPicks);
            PruneHvtRoutes(s, now);
            float weight = DirectorTable.Table.MissionWeight(DirectorConfig.PrioritySet.Value, MissionType.Intercept);
            int left = max;
            bool checkedOne = false;
            for (int i = 0; i < HvtPicks.Count && left > 0; i++)
            {
                HvtPick p = HvtPicks[i];
                // The way there is checked before the launch only, one route per tick; the risk at the target is watched all the time.
                if (!p.Flying && grid != null)
                {
                    if (!s.HvtRoutes.TryGetValue(p.Id, out HvtRoute route) || now - route.At > HvtRouteSeconds)
                    {
                        if (checkedOne)
                        {
                            continue;
                        }
                        checkedOne = true;
                        route = new HvtRoute
                        {
                            At = now,
                            Risk = RouteMax(grid, NearestAirbase(s.Hq, p.Pos), p.Pos, RiskBands.General, maxRisk, AdOnly),
                        };
                        s.HvtRoutes[p.Id] = route;
                    }
                    if (route.Risk > maxRisk)
                    {
                        continue;
                    }
                }
                left--;
                MissionRequest r = Upsert(s, MissionType.Intercept, p.Id, HvtPolicy.InterceptPrefix + p.Id, p.Pos,
                    p.Priority * weight * ComplementPriority(s, MissionType.Intercept, p.Pos), RequestSource.Director, now);
                if (r.CreatedAt == now)
                {
                    r.TargetType = TypeOf(p.Id);
                    LogDecision(s, DecisionCategory.Request, DecisionTone.Neutral, r.Id, 0, 0, "Enemy HVT within reach",
                        r.TargetType + " (" + p.Kind + ")");
                }
            }
        }

        /// <summary>Distance to an enemy aircraft from the nearest own airbase or free fighter.</summary>
        private static double HvtReach(DirectorState s, XZ target, XZ home)
        {
            double best = XZ.Distance(home, target);
            if (best <= 0.0)
            {
                best = double.MaxValue; // NearestAirbase returns the target itself when the faction has no airbase
            }
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState b = bots[i];
                if (!b.IsDirectorCombatant || b.DeathReported || b.Aircraft == null || b.Aircraft.NetworkHQ != s.Hq || b.Brain.ShouldRtb
                    || (b.Assignment != null && b.Assignment.Role != MissionType.Cap))
                {
                    continue;
                }
                GlobalPosition p = b.Aircraft.GlobalPosition();
                double d = XZ.Distance(new XZ(p.x, p.z), target);
                if (d < best && CapabilityReader.Of(b.Aircraft).Fit(MissionType.Intercept, 0f) > 0f)
                {
                    best = d;
                }
            }
            return best;
        }

        /// <summary>True when a defence intercept or an AWACS hunt deals with this aircraft.</summary>
        private static bool HasOtherIntercept(DirectorState s, uint id)
        {
            IReadOnlyList<MissionRequest> items = s.Queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                if (r.Type == MissionType.Intercept && r.TargetId == id && !HvtPolicy.IsIntercept(r.TaskId)
                    && ((r.Seen && r.State != RequestState.Done) || r.State == RequestState.Flying))
                {
                    return true;
                }
            }
            return false;
        }

        private static void PruneHvtRoutes(DirectorState s, double now)
        {
            HvtRouteScratch.Clear();
            foreach (KeyValuePair<uint, HvtRoute> pair in s.HvtRoutes)
            {
                if (now - pair.Value.At > HvtRouteSeconds * 4)
                {
                    HvtRouteScratch.Add(pair.Key);
                }
            }
            for (int i = 0; i < HvtRouteScratch.Count; i++)
            {
                s.HvtRoutes.Remove(HvtRouteScratch[i]);
            }
        }
    }
}

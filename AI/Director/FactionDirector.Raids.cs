using System;
using System.Collections.Generic;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// Raids: deliberately risky attacks on targets that pay for the loss (<see cref="RaidPolicy"/>). The producer weighs one target per
    /// tick; a raid that may go is a request <c>raid:&lt;id&gt;</c> which skips the ordinary risk checks and is judged by its own.
    /// </summary>
    internal static partial class FactionDirector
    {
        /// <summary>An evaluation older than this no longer starts a raid, s.</summary>
        private const double RaidEvalSeconds = 45.0;
        private const double RaidRecheckSeconds = 10.0;
        /// <summary>Targets weighed in turn, the most valuable first.</summary>
        private const int MaxRaidTargets = 12;
        /// <summary>An air target is approached low as far as this, m; then the attacker climbs.</summary>
        internal const float RaidClimbDistance = 40000f;
        /// <summary>Price assumed for the weapons of one aircraft until it is known, $M.</summary>
        private const float RaidWeaponCost = 5f;
        /// <summary>A target that dies within this time after the release counts as destroyed by the raid, s.</summary>
        private const double RaidKillSeconds = 90.0;
        /// <summary>A raider launched so long ago and still on the ground is not waited for, s.</summary>
        private const double RaidDepartSeconds = 240.0;
        /// <summary>An aircraft this close to its entry point is there, m; it circles there while it waits.</summary>
        private const float RaidEntryRadius = 6000f;

        internal struct RaidEval
        {
            public double At;
            public RaidVerdict Verdict;
            public float Loss;
            public XZ Origin;
        }

        /// <summary>A target a raid released its weapons at; they may arrive after the raid has ended.</summary>
        internal struct RaidShot
        {
            public uint Target;
            public int Request;
            public RaidKind Kind;
            public RaidVerdict Verdict;
            public double At;
        }

        private struct RaidTarget
        {
            public uint Id;
            public XZ Pos;
            public RaidKind Kind;
            public MissionType Type;
            public float Worth;
            public float TrackAge;
            public bool Mobile;
        }

        private static readonly List<RaidTarget> RaidTargets = new List<RaidTarget>(32);
        private static readonly List<XZ> RaidWay = new List<XZ>(2);
        private static readonly List<PlanCandidate> RaidPoolScratch = new List<PlanCandidate>(16);
        private static readonly List<uint> RaidEvalScratch = new List<uint>(16);

        private static void ProduceRaids(DirectorState s, double now)
        {
            TraceRaidKills(s, now);
            RiskGrid grid = RiskConfig.On ? RiskMap.GridOf(s.Hq) : null;
            if (!DirectorConfig.RaidsOn || grid == null)
            {
                return;
            }
            CollectRaidTargets(s, now);
            PruneRaidEvals(s, now);
            WeighOneRaid(s, grid, now);

            int left = DirectorConfig.RaidMaxActive.Value - CountFlyingRaids(s);
            for (int i = 0; i < RaidTargets.Count && left > 0; i++)
            {
                RaidTarget t = RaidTargets[i];
                if (RaidFlying(s, t.Id) || !s.RaidEvals.TryGetValue(t.Id, out RaidEval eval) || !eval.Verdict.Go || now - eval.At > RaidEvalSeconds
                    || NormalTaskFlying(s, t.Id))
                {
                    continue;
                }
                left--;
                float weight = DirectorTable.Table.MissionWeight(DirectorConfig.PrioritySet.Value, t.Type);
                MissionRequest r = Upsert(s, t.Type, t.Id, RaidPolicy.Prefix + t.Id, t.Pos, eval.Verdict.Priority * weight, RequestSource.Director, now);
                r.RaidKind = t.Kind;
                r.RaidVerdict = eval.Verdict;
                r.RaidLoss = eval.Loss;
                r.RaidWeapons = RaidWeaponCost;
                if (t.Type == MissionType.Strike)
                {
                    r.Kind = t.Kind == RaidKind.Ship ? StrikeKind.AntiShip : StrikeKindOf(t.Id); // a warship counts as air defence there
                }
                if (r.CreatedAt == now)
                {
                    r.TargetType = RaidTargetName(t.Id);
                    LogDecision(s, DecisionCategory.Request, DecisionTone.Warn, r.Id, 0, 0, "Raid on " + r.TargetType,
                        "reach " + DirectorExplain.Pct(eval.Verdict.Reach) + ", worth an aircraft of up to $" + F(eval.Verdict.MaxHull, "0") + "M");
                }
            }
        }

        /// <summary>The target of a raid died soon after the release.</summary>
        private static void TraceRaidKills(DirectorState s, double now)
        {
            for (int i = s.RaidShots.Count - 1; i >= 0; i--)
            {
                RaidShot shot = s.RaidShots[i];
                bool dead = !TargetAlive(shot.Target);
                if (!dead && now - shot.At <= RaidKillSeconds)
                {
                    continue;
                }
                s.RaidShots.RemoveAt(i);
                if (dead)
                {
                    SurvivalResult none = default;
                    none.WorstAt = -1f;
                    TraceRaid(s, "kill", shot.Kind, null, null, shot.Request, shot.Target, in shot.Verdict, float.NaN, float.NaN, 0f, float.NaN, in none);
                }
            }
        }

        private static void CollectRaidTargets(DirectorState s, double now)
        {
            RaidTargets.Clear();
            for (int i = 0; i < EnemyAir.Count; i++)
            {
                InterceptCandidate e = EnemyAir[i];
                RaidKind kind = e.IsAwacs ? RaidKind.Awacs : e.Hvt != HvtKind.None ? RaidKind.Air : RaidKind.None;
                if (kind == RaidKind.None || !TargetAlive(e.Id))
                {
                    continue;
                }
                RaidTargets.Add(new RaidTarget
                {
                    Id = e.Id, Pos = e.Pos, Kind = kind, Type = MissionType.Intercept,
                    Worth = RaidPolicy.TargetWorth(kind, e.Value, 0f), TrackAge = e.TrackAge, Mobile = true,
                });
            }
            foreach (KeyValuePair<uint, Known> pair in KnownGround)
            {
                Known k = pair.Value;
                RaidKind kind = RaidKindOf(in k);
                if (kind == RaidKind.None || k.Unit == null || k.Unit.disabled || k.Unit.definition == null)
                {
                    continue;
                }
                RaidTargets.Add(new RaidTarget
                {
                    Id = pair.Key, Pos = k.Pos, Kind = kind, Type = kind == RaidKind.AirDefence ? MissionType.Sead : MissionType.Strike,
                    Worth = RaidPolicy.TargetWorth(kind, k.Unit.definition.value, BlindedValue(in k)),
                    TrackAge = s.Hq.trackingDatabase.TryGetValue(new PersistentID { Id = pair.Key }, out TrackingInfo info) && info != null
                        ? (float)now - info.lastSpottedTime : float.PositiveInfinity,
                    Mobile = !(k.Unit is Building),
                });
            }
            RaidTargets.Sort((a, b) =>
            {
                int c = b.Worth.CompareTo(a.Worth);
                return c != 0 ? c : a.Id.CompareTo(b.Id);
            });
            if (RaidTargets.Count > MaxRaidTargets)
            {
                RaidTargets.RemoveRange(MaxRaidTargets, RaidTargets.Count - MaxRaidTargets);
            }
        }

        /// <summary>
        /// Ships, strategic buildings, radars and radar SAMs. A launcher without a radar of its own is left alone: its radar truck is the target.
        /// </summary>
        private static RaidKind RaidKindOf(in Known k)
        {
            if (k.Unit is Ship)
            {
                return RaidKind.Ship;
            }
            if (k.Class == TargetClass.Strategic)
            {
                return k.Unit is Building ? RaidKind.Strategic : RaidKind.None;
            }
            if (k.Class == TargetClass.Radar || AirDefenceTypes.IsRadarTruck(k.Unit))
            {
                return RaidKind.AirDefence;
            }
            if (k.Class != TargetClass.AirDefence || AirDefenceTypes.IsRadarlessLauncher(k.Unit))
            {
                return RaidKind.None;
            }
            AdStation[] stations = AirDefenceTypes.Of(k.Unit);
            for (int i = 0; i < stations.Length; i++)
            {
                if (stations[i].Class == ThreatClass.SamRadar)
                {
                    return RaidKind.AirDefence;
                }
            }
            return RaidKind.None;
        }

        /// <summary>Price of the known launchers that see nothing without this radar truck, $M.</summary>
        private static float BlindedValue(in Known radar)
        {
            float sum = 0f;
            if (!AirDefenceTypes.IsRadarTruck(radar.Unit))
            {
                return sum;
            }
            foreach (KeyValuePair<uint, Known> pair in KnownGround)
            {
                Known k = pair.Value;
                if (k.Unit != null && !k.Unit.disabled && k.Unit.definition != null && XZ.Distance(k.Pos, radar.Pos) <= SamBattery.LinkRadius
                    && AirDefenceTypes.IsRadarlessLauncher(k.Unit))
                {
                    sum += k.Unit.definition.value;
                }
            }
            return sum;
        }

        /// <summary>One route per tick: the target whose evaluation is the oldest.</summary>
        private static void WeighOneRaid(DirectorState s, RiskGrid grid, double now)
        {
            int pick = -1;
            double oldest = double.PositiveInfinity;
            for (int i = 0; i < RaidTargets.Count; i++)
            {
                double at = s.RaidEvals.TryGetValue(RaidTargets[i].Id, out RaidEval known) ? known.At : double.NegativeInfinity;
                if (at < oldest && !RaidFlying(s, RaidTargets[i].Id))
                {
                    oldest = at;
                    pick = i;
                }
            }
            if (pick < 0)
            {
                return;
            }
            RaidTarget t = RaidTargets[pick];
            XZ from = RaidOrigin(s, t.Type, t.Pos);
            SurvivalResult way = RaidSurvival(grid, t.Kind, t.Type, from, t.Pos, RaidPolicy.ReleaseDistance(t.Kind));
            EconomyContext eco = DirectorEconomy.GetCachedContext(s.Hq);
            float loss = eco.Losses != null ? eco.Losses.Blend(t.Type, null, way.Loss) : way.Loss;
            var input = new RaidInput
            {
                Kind = t.Kind,
                Worth = t.Worth,
                Reach = way.Reach,
                ReachFactor = s.RaidMemory.Factor(t.Id, way.Reach, t.Pos, from),
                Loss = loss,
                Weapons = RaidWeaponCost,
                TrackAge = t.TrackAge,
                Mobile = t.Mobile,
                SaferWay = SaferWay(s, in t, way.Max, now),
                Opening = RaidOpening(s, in t, now),
            };
            RaidTuning tuning = DirectorConfig.RaidTuning;
            RaidVerdict v = RaidPolicy.Evaluate(in input, in tuning);
            bool changed = !s.RaidEvals.TryGetValue(t.Id, out RaidEval last) || !string.Equals(last.Verdict.Reason, v.Reason, StringComparison.Ordinal);
            s.RaidEvals[t.Id] = new RaidEval { At = now, Verdict = v, Loss = loss, Origin = from };
            if (changed)
            {
                TraceRaid(s, v.Go ? "allow" : "refuse", t.Kind, v.Reason, null, 0, t.Id, in v, loss, float.NaN, RaidWeaponCost,
                    (float)XZ.Distance(from, t.Pos), in way);
            }
        }

        /// <summary>
        /// The way to the target in low flight, straight or as the router leads it, whichever gives the better chance. Fighters count
        /// too, not only air defence.
        /// </summary>
        private static SurvivalResult RaidSurvival(RiskGrid grid, RaidKind kind, MissionType type, XZ from, XZ target, float release)
        {
            int final = RaidPolicy.IsAir(kind) ? RiskBands.General : RiskBands.Low;
            float step = grid.CellSize * 0.5f;
            RaidWay.Clear();
            RaidWay.Add(from);
            RaidWay.Add(target);
            SurvivalResult best = PathSurvival.Along(grid, RaidWay, RiskBands.Low, release, step, null, final, RaidClimbDistance);
            if (XZ.Distance(from, target) <= release)
            {
                return best;
            }
            RouteMax(grid, from, target, RiskBands.Low, DirectorConfig.AlrOf(type), null); // leaves the route in RouteScratch
            if (RouteScratch.Points.Count > 2 && RouteScratch.LengthRatio <= RiskConfig.MaxDetour.Value)
            {
                SurvivalResult around = PathSurvival.Along(grid, RouteScratch.Points, RiskBands.Low, release, step, null, final, RaidClimbDistance);
                if (around.Reach > best.Reach)
                {
                    best = around;
                }
            }
            return best;
        }

        /// <summary>Nearest own airbase or free aircraft with the weapons for it.</summary>
        private static XZ RaidOrigin(DirectorState s, MissionType type, XZ target)
        {
            XZ best = NearestAirbase(s.Hq, target);
            double bestDistance = XZ.Distance(best, target);
            if (bestDistance <= 0.0)
            {
                bestDistance = double.MaxValue; // no airbase
            }
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState b = bots[i];
                if (!b.IsDirectorCombatant || !b.IsPlane || b.DeathReported || b.Assignment != null || b.Aircraft == null
                    || b.Aircraft.NetworkHQ != s.Hq || b.Brain.ShouldRtb)
                {
                    continue;
                }
                GlobalPosition p = b.Aircraft.GlobalPosition();
                var xz = new XZ(p.x, p.z);
                double d = XZ.Distance(xz, target);
                if (d < bestDistance && CapabilityReader.Of(b.Aircraft).Fit(type, 0f) > 0f)
                {
                    bestDistance = d;
                    best = xz;
                }
            }
            return best;
        }

        /// <summary>
        /// An ordinary sortie can do it: one is flying or was asked for a short while ago, or the way there is within the ordinary limit
        /// and the producers have only not come to it yet.
        /// </summary>
        private static bool SaferWay(DirectorState s, in RaidTarget t, float routeRisk, double now)
        {
            bool tried = false;
            IReadOnlyList<MissionRequest> items = s.Queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                if (r.TargetId != t.Id || r.Raid || r.Type == MissionType.Soj || r.Type == MissionType.Escort)
                {
                    continue;
                }
                if (r.Stratobomb && r.State != RequestState.Done && r.State != RequestState.Rejected)
                {
                    return true; // the mark goes when no bomber can do it any more (ConsiderStratobomb)
                }
                switch (r.State)
                {
                    case RequestState.Flying:
                        return true;
                    case RequestState.Rejected:
                        tried = true;
                        break;
                    case RequestState.Open:
                    case RequestState.Waiting:
                        if (r.Rejections == 0 && now - r.LastChangeAt < RaidPolicy.SaferWaitSeconds)
                        {
                            return true;
                        }
                        tried = true;
                        break;
                }
            }
            return !tried && (routeRisk <= DirectorConfig.AlrOf(t.Type) || BomberMayCome(s, in t, now));
        }

        /// <summary>Nobody asked for the target yet, and a stealth bomber could take it out from high above.</summary>
        private static bool BomberMayCome(DirectorState s, in RaidTarget t, double now)
        {
            if (!RaidPolicy.BomberFirst(t.Kind) || DirectorConfig.StratobombEnabled == null || !DirectorConfig.StratobombEnabled.Value
                || now - s.LastStratobombLossAt < DirectorConfig.StratobombLossCooldownSeconds.Value
                || CountActiveStratobombers(s) >= DirectorConfig.StratobombMaxActive.Value)
            {
                return false;
            }
            XZ home = NearestAirbase(s.Hq, t.Pos);
            if (TryFindBlockingAwacs(home, t.Pos, DirectorConfig.StratobombAwacsAvoidRadius.Value, out _, out _)
                || (!StratobombRoutes.On && HighAltCorridorDetected(s.Hq, home, t.Pos)))
            {
                return false;
            }
            return SortieFactory.CanSupplyStratobomb(s.Hq, t.Pos, out _, out _, out bool undecided) || undecided;
        }

        /// <summary>The target is weak now: no fighters near it, its radar is jammed, or it guides its missiles at own aircraft.</summary>
        private static bool RaidOpening(DirectorState s, in RaidTarget t, double now)
        {
            if (RaidPolicy.IsAir(t.Kind))
            {
                return HvtPolicy.CountCover(t.Id, t.Pos, EnemyAir) == 0;
            }
            if (JamCoordinator.IsActivelyJammed(s.Hq, t.Id, now))
            {
                return true;
            }
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState b = bots[i];
                if (b.DeathReported || b.Aircraft == null || b.Aircraft.NetworkHQ != s.Hq)
                {
                    continue;
                }
                for (int k = 0; k < b.Tactics.Threats.Count; k++)
                {
                    Missile m = b.Tactics.Threats[k].Missile;
                    if (m == null || m.owner == null)
                    {
                        continue;
                    }
                    GlobalPosition p = m.owner.GlobalPosition();
                    if (SamBattery.SameSite(t.Id, t.Pos, m.owner.persistentID.Id, new XZ(p.x, p.z)))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool NormalTaskFlying(DirectorState s, uint target)
        {
            IReadOnlyList<MissionRequest> items = s.Queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].TargetId == target && !items[i].Raid && items[i].State == RequestState.Flying
                    && (items[i].Type == MissionType.Strike || items[i].Type == MissionType.Sead || items[i].Type == MissionType.Intercept))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool RaidFlying(DirectorState s, uint target)
        {
            for (int i = 0; i < s.Packages.Count && target != 0; i++)
            {
                if (s.Packages[i].Request.Raid && s.Packages[i].Request.TargetId == target)
                {
                    return true;
                }
            }
            return false;
        }

        private static int CountFlyingRaids(DirectorState s)
        {
            int n = 0;
            for (int i = 0; i < s.Packages.Count; i++)
            {
                n += s.Packages[i].Request.Raid ? 1 : 0;
            }
            return n;
        }

        private static void PruneRaidEvals(DirectorState s, double now)
        {
            RaidEvalScratch.Clear();
            foreach (KeyValuePair<uint, RaidEval> pair in s.RaidEvals)
            {
                if (now - pair.Value.At > RaidEvalSeconds * 4)
                {
                    RaidEvalScratch.Add(pair.Key);
                }
            }
            for (int i = 0; i < RaidEvalScratch.Count; i++)
            {
                s.RaidEvals.Remove(RaidEvalScratch[i]);
            }
        }

        private static string RaidTargetName(uint id)
            => UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit u) && u != null && u.definition != null ? u.definition.unitName : "Unit #" + id;

        // ------------------------------------------------------------------ planning

        /// <summary>The plan step of a raid: no risk check, no escort, no rendezvous; an aircraft the target is worth.</summary>
        private static void PlanRaid(DirectorState s, MissionRequest r, double now)
        {
            if (CountFlyingRaids(s) >= DirectorConfig.RaidMaxActive.Value)
            {
                Wait(s, r, "raid_limit", now);
                return;
            }
            RaidPoolScratch.Clear();
            for (int i = 0; i < Candidates.Count; i++)
            {
                if (MayRaid(Candidates[i], r))
                {
                    RaidPoolScratch.Add(Candidates[i]);
                }
            }
            // The first of equals is taken: the cheapest.
            RaidPoolScratch.Sort((a, b) => HullOf(a.Id).CompareTo(HullOf(b.Id)));
            int want = RaidAircraft(r);
            Needs.Clear();
            Needs.Add(new SlotNeed(r.Type, want, 1));
            r.LastNeedsSummary = FormatNeeds(Needs);
            bool ok = PackagePlanner.Fill(Needs, RaidPoolScratch, r.TargetPos, 0f, DistanceScale, Picks, Unfilled,
                DirectorConfig.Roles.Value ? DirectorConfig.RoleTuning : (RoleTuning?)null,
                DirectorConfig.Fuel.Value == FuelMode.Planned ? DirectorConfig.FuelTuning : (FuelTuning?)null,
                requestId: r.Id);
            if (!ok)
            {
                r.LastUnfilledSummary = FormatUnfilled(Unfilled);
                Demand(s, r, r.Type, want, now);
                Wait(s, r, "no_aircraft", now);
                return;
            }
            DropDearSecond(r);
            if (Picks.Count < want && RaidPolicy.BomberFirst(r.RaidKind) && RaiderOnTheWay(s, r, now))
            {
                Wait(s, r, "raid_pair", now); // the second one was launched already
                return;
            }
            r.LastUnfilledSummary = null;
            r.WaitCycles = 0;
            CreatePackage(s, r, CheckVerdict.Accept, now);
            Package pkg = FindPackage(s, r.PackageId);
            if (pkg == null || pkg.Members.Count == 0)
            {
                return;
            }
            BotState lead = BotRegistry.FindById(pkg.Members[0].BotId);
            pkg.RaidReach = r.RaidVerdict.Reach;
            pkg.RaidOrigin = BotXz(lead, r.TargetPos);
            SurvivalResult none = default;
            none.WorstAt = -1f;
            for (int i = 0; i < pkg.Members.Count; i++)
            {
                BotState bot = BotRegistry.FindById(pkg.Members[i].BotId);
                TraceRaid(s, "plan", r.RaidKind, null, bot, r.Id, r.TargetId, in r.RaidVerdict, r.RaidLoss, HullOf(pkg.Members[i].BotId), r.RaidWeapons,
                    (float)XZ.Distance(BotXz(bot, r.TargetPos), r.TargetPos), in none);
            }
            PlanRaidPair(s, pkg, now);
        }

        /// <summary>Two when the second is still worth its loss.</summary>
        private static int RaidAircraft(MissionRequest r)
            => r.RaidVerdict.MaxHullSecond > 0f ? Math.Min(2, DirectorConfig.RaidMaxAircraft.Value) : 1;

        /// <summary>The target pays less for the second aircraft: one that is too dear stays out.</summary>
        private static void DropDearSecond(MissionRequest r)
        {
            if (Picks.Count < 2)
            {
                return;
            }
            int cheap = HullOf(Picks[0].Id) <= HullOf(Picks[1].Id) ? 0 : 1;
            if (HullOf(Picks[cheap].Id) > r.RaidVerdict.MaxHullSecond)
            {
                Picks.RemoveAt(1 - cheap);
            }
        }

        /// <summary>An aircraft launched for this raid is not free in the air yet.</summary>
        private static bool RaiderOnTheWay(DirectorState s, MissionRequest r, double now)
        {
            if (SortieFactory.HasPending(s.Hq, r.Id))
            {
                return true;
            }
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState b = bots[i];
                if (b.SpawnRequestId == r.Id && b.Assignment == null && !b.DeathReported && b.Aircraft != null && double.IsNaN(b.AirborneAt)
                    && now - b.SpawnedAt < RaidDepartSeconds)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>The dearest aircraft that may be launched for the raid now; less for the second one.</summary>
        private static float RaidHullLimit(DirectorState s, MissionRequest r, bool bought)
        {
            if (bought && !RaidMayBuy(s))
            {
                return 0f;
            }
            float limit = bought ? r.RaidVerdict.MaxHullBought : r.RaidVerdict.MaxHull;
            return SortieFactory.HasPending(s.Hq, r.Id) ? Mathf.Min(limit, r.RaidVerdict.MaxHullSecond) : limit;
        }

        // ------------------------------------------------------------------ two aircraft

        private static RiskGrid _entryGrid;
        private static readonly Func<XZ, float> EntryRisk = p =>
            MapInfo.SizeX > 0f && XZ.Distance(MapBounds.Clamp(p, MapInfo.SizeX, MapInfo.SizeZ), p) > 1.0
                ? float.PositiveInfinity : _entryGrid.RiskAt(p.X, p.Z, RiskBands.Low, null);

        /// <summary>
        /// Gives the two aircraft of a surface raid their entry points: from two sides at once, or the one with a jammer first. Without a way
        /// to do that both simply go.
        /// </summary>
        private static void PlanRaidPair(DirectorState s, Package pkg, double now)
        {
            MissionRequest r = pkg.Request;
            RiskGrid grid = RiskConfig.On ? RiskMap.GridOf(s.Hq) : null;
            if (pkg.Members.Count != 2 || RaidPolicy.IsAir(r.RaidKind) || grid == null)
            {
                return;
            }
            Member first = pkg.Members[0], second = pkg.Members[1];
            bool jamFirst = HasJammer(first.BotId), jamSecond = HasJammer(second.BotId);
            if (jamSecond && !jamFirst)
            {
                Member m = first;
                first = second;
                second = m;
            }
            double entry = RaidPolicy.CommitDistance(RaidPolicy.ReleaseDistance(r.RaidKind)) * RaidPair.EntryFactor;
            XZ a = BotPos(first.BotId, r.TargetPos), b = BotPos(second.BotId, r.TargetPos);
            if (XZ.Distance(a, r.TargetPos) < entry || XZ.Distance(b, r.TargetPos) < entry)
            {
                return; // inside already
            }
            _entryGrid = grid;
            bool found = RaidPair.TryEntries(r.TargetPos, a, b, entry, EntryRisk, DirectorConfig.AlrOf(r.Type), out XZ entryA, out XZ entryB);
            _entryGrid = null;
            if (!found)
            {
                return;
            }
            pkg.RaidPair = r.RaidKind == RaidKind.AirDefence && jamFirst != jamSecond ? RaidPairPlan.Decoy : RaidPairPlan.Pincer;
            pkg.RaidFirst = first.BotId;
            pkg.RaidEntryFirst = entryA;
            pkg.RaidEntrySecond = entryB;
            AdvanceRaidPair(s, pkg, now);
            TraceRaidOf(s, pkg, BotRegistry.FindById(first.BotId), "pair", pkg.RaidPair.ToString().ToLowerInvariant(), r.TargetPos);
        }

        private static bool HasJammer(uint botId)
        {
            BotState bot = BotRegistry.FindById(botId);
            if (bot == null || bot.Aircraft == null)
            {
                return false;
            }
            Capability cap = CapabilityReader.Of(bot.Aircraft);
            return cap.Jammer || cap.DefensiveEcm;
        }

        /// <summary>Runs after the ordinary package step, whose anchors it replaces until the aircraft goes in.</summary>
        private static void AdvanceRaidPair(DirectorState s, Package pkg, double now)
        {
            if (double.IsNaN(pkg.RaidBeganAt))
            {
                bool begin = pkg.Members.Count < 2 || pkg.RaidReleased;
                if (!begin)
                {
                    float etaA = RaidEntryEta(pkg, pkg.Members[0]), etaB = RaidEntryEta(pkg, pkg.Members[1]);
                    begin = RaidPair.Begin(etaA <= 0f, etaB <= 0f, etaA, etaB, UnderFire(pkg.Members[0].BotId) || UnderFire(pkg.Members[1].BotId));
                }
                if (begin)
                {
                    pkg.RaidBeganAt = now;
                }
            }
            bool alone = pkg.Members.Count < 2;
            for (int i = 0; i < pkg.Members.Count; i++)
            {
                Member m = pkg.Members[i];
                bool goes = !double.IsNaN(pkg.RaidBeganAt)
                    && (alone || pkg.RaidReleased || m.BotId == pkg.RaidFirst || RaidPair.SecondGoes(pkg.RaidPair, now - pkg.RaidBeganAt));
                m.A.Phase = goes ? AssignmentPhase.Push : AssignmentPhase.Ingress;
                if (!goes)
                {
                    m.A.Anchor = RaidEntryOf(pkg, m);
                }
            }
        }

        private static XZ RaidEntryOf(Package pkg, Member m) => m.BotId == pkg.RaidFirst ? pkg.RaidEntryFirst : pkg.RaidEntrySecond;

        /// <summary>Seconds to the entry point, 0 = there.</summary>
        private static float RaidEntryEta(Package pkg, Member m)
        {
            BotState bot = BotRegistry.FindById(m.BotId);
            if (bot == null || bot.Aircraft == null)
            {
                return float.PositiveInfinity;
            }
            double left = XZ.Distance(BotXz(bot, pkg.Request.TargetPos), RaidEntryOf(pkg, m)) - RaidEntryRadius;
            return left <= 0.0 ? 0f : (float)left / Mathf.Max(100f, bot.Aircraft.speed);
        }

        private static bool UnderFire(uint botId)
        {
            BotState bot = BotRegistry.FindById(botId);
            return bot != null && bot.Tactics.Threats.Count > 0;
        }

        /// <summary>A plane without passengers, radome or jamming station whose price the target pays for.</summary>
        private static bool MayRaid(PlanCandidate c, MissionRequest r)
        {
            float hull = HullOf(c.Id);
            return !c.IsHelo && !c.IsSupportAirframe && !c.Cap.Radome && hull > 0f && hull <= r.RaidVerdict.MaxHull
                && (r.Type != MissionType.Intercept || c.Cap.MedAaStores + c.Cap.LongAaStores > 0);
        }

        private static bool RaidMayBuy(DirectorState s)
        {
            EconomyContext eco = DirectorEconomy.GetCachedContext(s.Hq);
            return DirectorConfig.RaidAllowPurchase.Value && (!eco.Enabled || eco.Posture == BudgetPosture.Flush || eco.Posture == BudgetPosture.Balanced);
        }

        private static float HullOf(uint botId)
        {
            BotState bot = BotRegistry.FindById(botId);
            return bot != null && bot.Aircraft != null && bot.Aircraft.definition != null ? bot.Aircraft.definition.value : 0f;
        }

        private static XZ BotXz(BotState bot, XZ otherwise)
        {
            if (bot == null || bot.Aircraft == null)
            {
                return otherwise;
            }
            GlobalPosition p = bot.Aircraft.GlobalPosition();
            return new XZ(p.x, p.z);
        }

        // ------------------------------------------------------------------ in flight

        /// <summary>
        /// A raid still on its way in is weighed again from where its lead is: it turns back only when the chance to get there has become
        /// poor. From the attack distance on, and once a weapon is away, it is not called back. True = ended.
        /// </summary>
        private static bool RecheckRaid(DirectorState s, Package pkg, double now)
        {
            MissionRequest r = pkg.Request;
            if (RaidPassOver(pkg, now))
            {
                EndPackage(s, pkg, "raid_pass_over", RequestState.Done, now);
                return true;
            }
            BotState bot = pkg.Members.Count > 0 ? BotRegistry.FindById(pkg.Members[0].BotId) : null;
            RiskGrid grid = RiskConfig.On ? RiskMap.GridOf(s.Hq) : null;
            if (bot == null || bot.Aircraft == null || grid == null)
            {
                return false;
            }
            float release = Mathf.Min(RaidPolicy.ReleaseDistance(r.RaidKind), Mathf.Max(3000f, pkg.Members[0].Range));
            XZ at = BotXz(bot, r.TargetPos);
            double distance = XZ.Distance(at, r.TargetPos);
            if (r.RaidKind == RaidKind.AirDefence && distance <= RaidPolicy.CommitDistance(release) * 1.5f)
            {
                JamCoordinator.RequestJamById(s.Hq, r.TargetId, r.TargetPos, JamRequestReason.DirectorStrike, 0u, 115f, 15f);
            }
            if (pkg.RaidReleased || distance <= RaidPolicy.CommitDistance(release) || _checksLeft <= 0
                || now - Math.Max(pkg.CreatedAt, r.CheckedAt) < RaidRecheckSeconds || bot.Brain.Mode == Pure.Brain.BrainMode.MissileDefeat)
            {
                return false;
            }
            _checksLeft--;
            r.CheckedAt = now;
            SurvivalResult way = RaidSurvival(grid, r.RaidKind, r.Type, at, r.TargetPos, release);
            pkg.RaidReach = way.Reach;
            if (way.Reach >= RaidPolicy.AbortReach)
            {
                return false;
            }
            RaidVerdict v = r.RaidVerdict;
            v.Reach = way.Reach;
            TraceRaid(s, "abort", r.RaidKind, "too_hot", bot, r.Id, r.TargetId, in v, way.Loss, HullOf(bot.Id), r.RaidWeapons, (float)distance, in way);
            s.RaidEvals.Remove(r.TargetId);
            EndPackage(s, pkg, "raid_too_hot", RequestState.Done, now);
            return true;
        }

        /// <summary>The raider begins its final attack (<see cref="Brain.RaidControl"/>).</summary>
        internal static void OnRaidPress(BotState bot)
        {
            Assignment a = bot.Assignment;
            DirectorState s = a != null && bot.Aircraft != null ? StateOf(bot.Aircraft.NetworkHQ) : null;
            Package pkg = s != null ? FindPackage(s, a.PackageId) : null;
            if (pkg != null && pkg.Request.Raid)
            {
                TraceRaidOf(s, pkg, bot, "press", null, pkg.Request.TargetPos);
            }
        }

        /// <summary>Everybody left in a surface raid has flown its one pass.</summary>
        private static bool RaidPassOver(Package pkg, double now)
        {
            if (RaidPolicy.IsAir(pkg.Request.RaidKind) || pkg.Members.Count == 0)
            {
                return false;
            }
            for (int i = 0; i < pkg.Members.Count; i++)
            {
                if (!Brain.RaidControl.PassOver(pkg.Members[i].A, now))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Called for every weapon a bot releases: the first one at the target of its raid means that it got there.</summary>
        internal static void OnRaidLaunch(BotState bot, Unit target)
        {
            Assignment a = bot != null ? bot.Assignment : null;
            if (a == null || a.Raid == RaidKind.None || target == null || bot.Aircraft == null || !double.IsNaN(a.RaidReleasedAt))
            {
                return;
            }
            GlobalPosition p = target.GlobalPosition();
            var pos = new XZ(p.x, p.z);
            if (!SamBattery.SameSite(a.TargetId, a.TargetPos, target.persistentID.Id, pos))
            {
                return;
            }
            a.RaidReleasedAt = Time.timeSinceLevelLoad;
            DirectorState s = StateOf(bot.Aircraft.NetworkHQ);
            Package pkg = s != null ? FindPackage(s, a.PackageId) : null;
            if (pkg == null)
            {
                return;
            }
            if (!pkg.RaidReleased)
            {
                s.RaidShots.Add(new RaidShot
                {
                    Target = a.TargetId, Request = pkg.Request.Id, Kind = pkg.Request.RaidKind, Verdict = pkg.Request.RaidVerdict, At = a.RaidReleasedAt,
                });
            }
            pkg.RaidReleased = true;
            s.RaidMemory.OnReleased(a.TargetId);
            TraceRaidOf(s, pkg, bot, "release", null, pos);
        }

        /// <summary>A raider is gone. Lost before anybody released a weapon: the next raid there has to look better.</summary>
        private static void OnRaidOut(DirectorState s, Package pkg, BotState bot, bool lost, string reason)
        {
            MissionRequest r = pkg.Request;
            if (lost && !pkg.RaidReleased)
            {
                s.RaidMemory.OnFailed(r.TargetId, pkg.RaidReach, r.TargetPos, pkg.RaidOrigin);
                s.RaidEvals.Remove(r.TargetId);
            }
            TraceRaidOf(s, pkg, bot, "end", lost ? (pkg.RaidReleased ? "lost_after_release" : "lost_before_release") : reason, r.TargetPos);
        }

        private static void TraceRaidOf(DirectorState s, Package pkg, BotState bot, string action, string reason, XZ target)
        {
            MissionRequest r = pkg.Request;
            SurvivalResult none = default;
            none.WorstAt = -1f;
            TraceRaid(s, action, r.RaidKind, reason, bot, r.Id, r.TargetId, in r.RaidVerdict, r.RaidLoss, HullOf(bot.Id), r.RaidWeapons,
                (float)XZ.Distance(BotXz(bot, target), target), in none);
        }

        private static void TraceRaid(DirectorState s, string action, RaidKind kind, string reason, BotState bot, int request, uint target,
            in RaidVerdict v, float loss, float hull, float weapons, float distance, in SurvivalResult way)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.Raid);
            e.Faction = s.Name;
            e.A = action;
            e.B = kind.ToString().ToLowerInvariant();
            e.C = reason;
            e.I0 = request;
            e.I1 = target;
            e.F0 = v.Reach;
            e.F1 = v.Pk;
            e.F2 = v.Pk * v.Reach > 0f ? v.Gain / (v.Pk * v.Reach) : float.NaN;
            e.F3 = float.IsNaN(hull) ? float.NaN : Mathf.Max(RaidPolicy.MinLoss, loss) * hull + weapons;
            e.F4 = float.IsNaN(hull) ? float.NaN : RaidPolicy.Ratio(v.Gain, hull, loss, weapons);
            e.F5 = distance;
            e.F6 = loss;
            e.F7 = hull;
            e.F8 = v.MaxHull;
            e.F9 = way.WorstAt >= 0f ? way.WorstAt : float.NaN;
            TraceLog.Emit(ref e, bot);
        }
    }
}

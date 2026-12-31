using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Collections;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Director
{
    internal static partial class FactionDirector
    {
        private static void CreatePackage(DirectorState s, MissionRequest r, CheckVerdict verdict, double now)
        {
            var pkg = new Package
            {
                Id = s.NextPackageId++,
                Request = r,
                CreatedAt = now,
                PushTime = now,
                SeadPush = now,
                Verdict = verdict,
                RingRadius = r.Type == MissionType.Strike && r.Radius > 0f ? r.Radius : DefaultAgRange,
                Covered = !r.Raid && (verdict == CheckVerdict.NeedSead || RadarCovered(r)),
            };
            bool hasEscort = PackagePlanner.Has(Picks, MissionType.Escort);
            bool seadPackage = DirectorConfig.PackagesOn && r.Type == MissionType.Sead
                && (hasEscort || PackagePlanner.Has(Picks, MissionType.Soj));
            bool packages = (DirectorConfig.PackagesOn && r.Type == MissionType.Strike && !r.Stratobomb && !r.Raid) || seadPackage;
            MissionType leadRole = r.Type == MissionType.Sead ? MissionType.Sead : MissionType.Strike;
            if (packages)
            {
                // Rendezvous short of the target (where the risk map is cold, at most the threat's reach × factor), push = slowest arrival + margin.
                double sx = 0, sz = 0;
                int n = 0;
                XZ leadPos = r.TargetPos;
                bool foundLead = false;
                for (int i = 0; i < Picks.Count; i++)
                {
                    int c = CandidateIndex(Picks[i].Id);
                    if (c >= 0)
                    {
                        sx += Candidates[c].Pos.X;
                        sz += Candidates[c].Pos.Z;
                        n++;
                        if (!foundLead && Picks[i].Role == leadRole)
                        {
                            leadPos = Candidates[c].Pos;
                            foundLead = true;
                        }
                    }
                }
                double maxLeadEscortSep = 0.0;
                if (hasEscort && foundLead)
                {
                    for (int i = 0; i < Picks.Count; i++)
                    {
                        if (Picks[i].Role != MissionType.Escort)
                        {
                            continue;
                        }
                        int c = CandidateIndex(Picks[i].Id);
                        if (c >= 0)
                        {
                            double sep = XZ.Distance(leadPos, Candidates[c].Pos);
                            if (sep > maxLeadEscortSep) maxLeadEscortSep = sep;
                        }
                    }
                }
                float formUpRadius = DirectorConfig.EscortFormUpRadius != null
                    ? DirectorConfig.EscortFormUpRadius.Value : PackageFormUp.DefaultFormUpRadius;
                var from = n > 0 ? new XZ(sx / n, sz / n) : r.TargetPos;
                pkg.Standoff = Mathf.Max(DirectorConfig.RendezvousMin.Value,
                    DirectorConfig.RendezvousStandoffFactor.Value * Mathf.Max(r.ThreatRange, pkg.RingRadius));
                // Whether there is a rendezvous at all depends on the threat's reach; where it is, on the risk.
                pkg.HasRendezvous = XZ.Distance(from, r.TargetPos) > pkg.Standoff
                    || (hasEscort && maxLeadEscortSep > formUpRadius);
                pkg.Standoff = HoldDistance(s, from, r.TargetPos, pkg.RingRadius, pkg.Standoff, leadRole);
                pkg.Rendezvous = PushTiming.Rendezvous(from, r.TargetPos, pkg.Standoff);
                if (!pkg.HasRendezvous && pkg.Covered && !PackagePlanner.Has(Picks, MissionType.Sead) && !PackagePlanner.Has(Picks, MissionType.Soj)
                    && MayOrder(s, r) && CanOrderSuppressor(s, r))
                {
                    // The strikers are close already: they wait for the ordered SEAD further out, not at the edge of the air defence.
                    pkg.Rendezvous = MapBounds.Clamp(PushTiming.Holding(from, r.TargetPos, pkg.Standoff), MapInfo.SizeX, MapInfo.SizeZ);
                    pkg.HasRendezvous = true;
                }
                Etas.Clear();
                for (int i = 0; i < Picks.Count; i++)
                {
                    int c = CandidateIndex(Picks[i].Id);
                    if (c >= 0)
                    {
                        Etas.Add((float)(XZ.Distance(Candidates[c].Pos, pkg.Rendezvous) / Math.Max(50f, Candidates[c].Speed)));
                    }
                }
                pkg.PushTime = pkg.HasRendezvous
                    ? PushTiming.Push(now, Etas, DirectorConfig.PushMargin.Value, DirectorConfig.PushMaxWait.Value, DirectorConfig.PushImmediateEta.Value)
                    : now;
                bool sead = r.Type == MissionType.Strike && (PackagePlanner.Has(Picks, MissionType.Sead) || PackagePlanner.Has(Picks, MissionType.Soj));
                bool sojOnSead = r.Type == MissionType.Sead && PackagePlanner.Has(Picks, MissionType.Soj);
                pkg.SeadPush = (sead || sojOnSead) ? Math.Max(now, pkg.PushTime - DirectorConfig.SeadLead.Value) : pkg.PushTime;
                if ((sead || sojOnSead) && pkg.PushTime < pkg.SeadPush + DirectorConfig.SeadLead.Value)
                {
                    pkg.PushTime = pkg.SeadPush + DirectorConfig.SeadLead.Value; // the strike/SEAD never goes in before its suppressor lead
                }
            }
            for (int i = 0; i < Picks.Count; i++)
            {
                SlotPick pick = Picks[i];
                if (!CandidateBots.TryGetValue(pick.Id, out BotState bot))
                {
                    continue;
                }
                int c = CandidateIndex(pick.Id);
                AddMember(s, pkg, bot, pick, c >= 0 ? Candidates[c].Cap : default, c >= 0 ? Candidates[c].Speed : DefaultSpeed, now);
                RemoveCandidate(pick.Id);
            }
            pkg.BasePush = pkg.PushTime;
            RefreshRoles(pkg);
            OpenPackageSlots(s, pkg, now);
            Advance(s, pkg, now);
            s.Packages.Add(pkg);
            r.PackageId = pkg.Id;
            SetState(s, r, RequestState.Flying, "planned", now);

            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirPackage);
            e.Faction = s.Name;
            e.A = "plan";
            e.B = pkg.Roles;
            e.C = pkg.Slots.Count > 0 ? PackageSlots.Describe(pkg.Slots) : null;
            e.I0 = pkg.Id;
            e.I1 = r.Id;
            e.F0 = pkg.Members.Count;
            e.F1 = (float)(pkg.PushTime - now);
            e.F2 = pkg.HasRendezvous ? (float)pkg.Rendezvous.X : float.NaN;
            e.F3 = pkg.HasRendezvous ? (float)pkg.Rendezvous.Z : float.NaN;
            e.F4 = pkg.HasRendezvous ? (float)XZ.Distance(pkg.Rendezvous, r.TargetPos) : pkg.Standoff;
            e.F5 = MaxEta();
            e.F6 = r.WaitCycles;
            e.F7 = pkg.Mask.Count;
            TraceLog.Emit(ref e, null);
            LogDecision(s, DecisionCategory.Package, DecisionTone.Good, r.Id, pkg.Id, 0,
                "Planned Pkg #" + pkg.Id + " (" + pkg.Roles + ")",
                "Req #" + r.Id + " " + MissionTypes.Name(r.Type)
                + (pkg.PushTime > now ? ", push in " + F((float)(pkg.PushTime - now), "0") + "s" : ", immediate push"));
        }

        private static RiskGrid _holdGrid;
        private static readonly bool[] HoldBands = new bool[RiskBands.Count];
        private static readonly Func<XZ, float> HoldRisk = p =>
        {
            float worst = 0f;
            for (int b = 0; b < HoldBands.Length; b++)
            {
                if (HoldBands[b])
                {
                    worst = Math.Max(worst, _holdGrid.RiskAt(p.X, p.Z, b, AdOnly));
                }
            }
            return worst;
        };

        /// <summary>
        /// PK6: how far from the target the picked <paramref name="leadRole"/> aircraft wait: the nearest cold place in the altitude bands
        /// they fly in, <paramref name="reach"/> when there is none or no risk map.
        /// </summary>
        private static float HoldDistance(DirectorState s, XZ from, XZ target, float ringRadius, float reach, MissionType leadRole)
        {
            RiskGrid grid = RiskConfig.On ? RiskMap.GridOf(s.Hq) : null;
            if (grid == null)
            {
                return reach;
            }
            Array.Clear(HoldBands, 0, HoldBands.Length);
            bool any = false;
            for (int i = 0; i < Picks.Count; i++)
            {
                if (Picks[i].Role == leadRole && CandidateBots.TryGetValue(Picks[i].Id, out BotState bot) && bot.Aircraft != null)
                {
                    HoldBands[RiskRoutes.BandOf(bot, bot.Aircraft)] = true;
                    any = true;
                }
            }
            if (!any)
            {
                return reach;
            }
            _holdGrid = grid;
            float min = Mathf.Max(DirectorConfig.RendezvousMin.Value, ringRadius + SojOrbitRadius);
            float distance = PushTiming.SafeStandoff(from, target, min, reach, SojOrbitRadius, DirectorConfig.RendezvousMaxRisk.Value, HoldRisk);
            _holdGrid = null;
            return distance;
        }

        /// <summary>
        /// Evaluates whether a high-value strike request should be flown as a solo stealth stratobombing sortie, enforcing
        /// enemy AWACS avoidance (and optional AWACS hunter-intercept), a way hidden from radar, and rate/stock limits.
        /// </summary>
        private static void ConsiderStratobomb(DirectorState s, MissionRequest r, ref CheckVerdict verdict, double now)
        {
            if (DirectorConfig.StratobombEnabled == null || !DirectorConfig.StratobombEnabled.Value)
            {
                r.Stratobomb = false;
                return;
            }
            // Only high-value targets warrant a stealth stratobombing sortie.
            TargetProfile prof = BuildTargetProfile(s.Hq, r);
            bool worthy = r.Kind == StrikeKind.Fortified || r.Kind == StrikeKind.AntiShip
                || r.Source == RequestSource.Editor || prof.ClusterSize >= 4
                || r.Value >= 1.5f * DirectorTable.Table.WorthyThreshold;
            if (!worthy)
            {
                r.Stratobomb = false;
                return;
            }

            // 1. Enemy AWACS counterplay: discourage stratobombing near a known enemy AWACS and hunt it down first.
            XZ home = NearestAirbase(s.Hq, r.TargetPos);
            float avoidRadius = DirectorConfig.StratobombAwacsAvoidRadius != null ? DirectorConfig.StratobombAwacsAvoidRadius.Value : 32000f;
            if (TryFindBlockingAwacs(home, r.TargetPos, avoidRadius, out uint awacsId, out XZ awacsPos))
            {
                r.Stratobomb = false;
                if (DirectorConfig.StratobombHuntEnemyAwacs != null && DirectorConfig.StratobombHuntEnemyAwacs.Value)
                {
                    float weight = DirectorTable.Table.MissionWeight(DirectorConfig.PrioritySet.Value, MissionType.Intercept);
                    if (DirectorConfig.AwacsCounterEnabled == null || DirectorConfig.AwacsCounterEnabled.Value)
                    {
                        IReadOnlyList<MissionRequest> qItems = s.Queue.Items;
                        for (int qi = 0; qi < qItems.Count; qi++)
                        {
                            MissionRequest qr = qItems[qi];
                            if (qr.AwacsHunt && qr.TargetId == awacsId && qr.Priority < 170f * weight)
                            {
                                qr.Priority = 170f * weight;
                            }
                        }
                    }
                    else
                    {
                        Upsert(s, MissionType.Intercept, awacsId, "awacs_hunt:" + awacsId, awacsPos, 150f * weight, RequestSource.Director, now);
                    }
                }
                return;
            }

            // 2. Tracker #106: an earmarked request stays one while its aircraft is on the way or a hidden way to the target is open.
            if (r.Stratobomb)
            {
                if (!SortieFactory.HasPending(s.Hq, r.Id) && !StratobombPossible(s, r, now))
                {
                    r.Stratobomb = false;
                    return;
                }
                verdict = CheckVerdict.Accept;
                return;
            }

            // 3. Rate, active count, loss cooldown, and stock margin limits (item 9).
            int maxActive = DirectorConfig.StratobombMaxActive != null ? DirectorConfig.StratobombMaxActive.Value : 2;
            if (maxActive <= 0 || CountActiveStratobombers(s, r.Id) >= maxActive)
            {
                return;
            }
            float cd = DirectorConfig.StratobombCooldownSeconds != null ? DirectorConfig.StratobombCooldownSeconds.Value : 90f;
            float lossCd = DirectorConfig.StratobombLossCooldownSeconds != null ? DirectorConfig.StratobombLossCooldownSeconds.Value : 300f;
            if (now - s.LastStratobombAt < cd || now - s.LastStratobombLossAt < lossCd)
            {
                return;
            }

            // 4. Prefer stratobombing when conventional strikes face radar SAMs/high risk, or on strategic/fortified/nuclear-worthy targets.
            bool tacticallyAttractive = verdict == CheckVerdict.Reject || verdict == CheckVerdict.NeedSead
                || prof.HasRadarSam || r.Kind == StrikeKind.Fortified || r.Kind == StrikeKind.AntiShip || prof.ClusterSize >= 4;
            if (!tacticallyAttractive)
            {
                return;
            }

            if (!StratobombPossible(s, r, now))
            {
                return;
            }

            r.Stratobomb = true;
            verdict = CheckVerdict.Accept;
            r.LastVerdict = CheckVerdict.Accept;
            r.Reason = "stratobomb";
        }

        /// <summary>A stealth jet in the air or in stock can fly there; with <see cref="StratobombRoutes.On"/> unseen by the known radars.</summary>
        private static bool StratobombPossible(DirectorState s, MissionRequest r, double now)
        {
            if (!StratobombRoutes.On && HighAltCorridorDetected(s.Hq, NearestAirbase(s.Hq, r.TargetPos), r.TargetPos))
            {
                return false;
            }
            if (HasAirborneStratobomber(s, r.TargetPos)
                || SortieFactory.CanSupplyStratobomb(s.Hq, r.TargetPos, out string from, out StratobombPlan refused, out bool undecided))
            {
                return true;
            }
            if (undecided)
            {
                return r.Stratobomb; // the search goes on next tick: neither chosen nor given up yet
            }
            if (refused.RadarId != 0 && now - r.NoHiddenRouteAt >= NoRouteTraceSeconds)
            {
                r.NoHiddenRouteAt = now;
                StratobombRoutes.Trace("none", from, r.Id, r.TargetId, refused.Length, in refused, null);
            }
            return false;
        }

        private const double NoRouteTraceSeconds = 60.0;

        internal static bool TryFindBlockingAwacs(XZ from, XZ target, float avoidRadius, out uint awacsId, out XZ awacsPos)
        {
            awacsId = 0;
            awacsPos = default;
            var mid = new XZ(0.5 * (from.X + target.X), 0.5 * (from.Z + target.Z));
            double best = double.MaxValue;
            for (int i = 0; i < EnemyAwacs.Count; i++)
            {
                XZ pos = EnemyAwacs[i].Value;
                double dTgt = XZ.Distance(pos, target);
                double dMid = XZ.Distance(pos, mid);
                double d = Math.Min(dTgt, dMid);
                if (d <= avoidRadius && d < best)
                {
                    best = d;
                    awacsId = EnemyAwacs[i].Key;
                    awacsPos = pos;
                }
            }
            return awacsId != 0;
        }

        /// <summary>A known enemy AWACS of <paramref name="hq"/> is near a point; safe outside the director tick.</summary>
        internal static bool AnyEnemyAwacsNear(FactionHQ hq, XZ point, float radius)
        {
            DirectorState s = StateOf(hq);
            if (s == null)
            {
                return false;
            }
            for (int i = 0; i < s.EnemyAwacs.Count; i++)
            {
                if (XZ.Distance(s.EnemyAwacs[i].Value, point) <= radius)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool HighAltCorridorDetected(FactionHQ hq, XZ from, XZ target)
        {
            RiskMap.FactionMap fm = RiskConfig.On ? RiskMap.MapOf(hq) : null;
            if (fm == null || (fm.SurfaceRadars.Count == 0 && fm.AirRadars.Count == 0))
            {
                return false;
            }
            // Check midpoint and 22 km approach point at 16.5 km MSL for clean stealth RCS (0.0015).
            double dist = XZ.Distance(from, target);
            if (dist < 25000.0)
            {
                return false;
            }
            double t1 = 0.5;
            double t2 = Math.Max(0.5, (dist - 22000.0) / dist);
            var p1 = new XZ(from.X + (target.X - from.X) * t1, from.Z + (target.Z - from.Z) * t1);
            var p2 = new XZ(from.X + (target.X - from.X) * t2, from.Z + (target.Z - from.Z) * t2);
            float d1 = ThreatModel.Union(
                RadarDetection.NetworkDetection(fm.SurfaceRadars, p1.X, 16500f, p1.Z, 16000f, 0.0015f, 9f, Terrain.TerrainMap.Grid),
                RadarDetection.NetworkDetection(fm.AirRadars, p1.X, 16500f, p1.Z, 16000f, 0.0015f, 9f, Terrain.TerrainMap.Grid));
            float d2 = ThreatModel.Union(
                RadarDetection.NetworkDetection(fm.SurfaceRadars, p2.X, 16500f, p2.Z, 16000f, 0.0015f, 9f, Terrain.TerrainMap.Grid),
                RadarDetection.NetworkDetection(fm.AirRadars, p2.X, 16500f, p2.Z, 16000f, 0.0015f, 9f, Terrain.TerrainMap.Grid));
            return d1 >= 0.70f && d2 >= 0.70f;
        }

        private static int CountActiveStratobombers(DirectorState s, int excludeRequestId = 0)
        {
            int n = SortieFactory.PendingStratobombCount(s.Hq);
            for (int i = 0; i < s.Packages.Count; i++)
            {
                if (s.Packages[i].Request != null && s.Packages[i].Request.Stratobomb)
                {
                    n++;
                }
            }
            IReadOnlyList<MissionRequest> items = s.Queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest q = items[i];
                if (q != null && q.Id != excludeRequestId && q.Stratobomb
                    && (q.State == RequestState.Open || q.State == RequestState.Waiting)
                    && !SortieFactory.HasPending(s.Hq, q.Id))
                {
                    n++;
                }
            }
            return n;
        }

        private static bool HasAirborneStratobomber(DirectorState s, XZ target)
        {
            for (int i = 0; i < Candidates.Count; i++)
            {
                if (CandidateBots.TryGetValue(Candidates[i].Id, out BotState bot) && IsStratobombCandidate(bot, Candidates[i].Cap)
                    && (!StratobombRoutes.On || StratobombRoutes.FromAircraft(s.Hq, bot.Aircraft, target).Hidden))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsStratobombCandidate(BotState bot, Capability cap)
        {
            if (bot == null || bot.Aircraft == null || bot.Aircraft.definition == null || !cap.HasInternalOnlyBombs)
            {
                return false;
            }
            AircraftDefinition def = bot.Aircraft.definition;
            float cleanRcs = AirframeCatalog.CleanRcsOf(def);
            float maxSpeed = def.aircraftParameters != null ? def.aircraftParameters.maxSpeed : 0f;
            float flameout = AI.Brain.EngineBook.Get(def).FlameoutAltitude;
            float maxRcs = DirectorConfig.StratobombMaxCleanRcs != null ? DirectorConfig.StratobombMaxCleanRcs.Value : Pure.Brain.StratobombLogic.DefaultMaxCleanRcs;
            return Pure.Brain.StratobombLogic.IsEligibleAirframe(cleanRcs, cap.LoadoutRcs, maxSpeed, flameout, maxRcs);
        }

        private static bool FillStratobomb(DirectorState s, MissionRequest r, List<SlotPick> picks, List<SlotNeed> unfilled)
        {
            picks.Clear();
            unfilled.Clear();
            int bestIdx = -1;
            double bestDist = double.MaxValue;
            bool planned = DirectorConfig.Fuel.Value == FuelMode.Planned;
            FuelTuning ft = DirectorConfig.FuelTuning;
            float minFuel = DirectorConfig.MinFuel.Value;
            for (int i = 0; i < Candidates.Count; i++)
            {
                if (!CandidateBots.TryGetValue(Candidates[i].Id, out BotState bot) || !IsStratobombCandidate(bot, Candidates[i].Cap))
                {
                    continue;
                }
                if (bot.Brain.Fuel.Rtb || bot.Brain.Fuel.State > 0)
                {
                    continue;
                }
                PlanCandidate cand = Candidates[i];
                double d = XZ.Distance(cand.Pos, r.TargetPos);
                if (StratobombRoutes.On)
                {
                    StratobombPlan way = StratobombRoutes.FromAircraft(s.Hq, bot.Aircraft, r.TargetPos);
                    if (!way.Hidden)
                    {
                        continue;
                    }
                    d = Math.Max(d, way.Length);
                }
                if (planned && cand.Fuel.Known)
                {
                    // Tracker #61: the afterburner climb and way out, so airborne stratobombers never accept a run they cannot finish.
                    if (!FuelPlan.EnoughStratobomb(in cand.Fuel, cand.FuelKg, d, in ft))
                    {
                        continue;
                    }
                }
                else if (bot.Aircraft.GetFuelLevel() < minFuel)
                {
                    continue;
                }
                if (d < bestDist)
                {
                    bestDist = d;
                    bestIdx = i;
                }
            }
            if (bestIdx >= 0)
            {
                PlanCandidate pc = Candidates[bestIdx];
                picks.Add(new SlotPick
                {
                    Id = pc.Id,
                    Role = MissionType.Strike,
                    Score = 10f,
                    Eta = (float)(bestDist / Math.Max(150f, pc.Speed)),
                });
                return true;
            }
            unfilled.Add(new SlotNeed(MissionType.Strike, 1, 1));
            return false;
        }

        private static XZ EnemyFrontlineCentroid(XZ fallback)
        {
            if (KnownGround.Count == 0 && EnemyAwacs.Count == 0)
            {
                return fallback;
            }
            double sx = 0.0, sz = 0.0;
            int n = 0;
            foreach (Known k in KnownGround.Values)
            {
                sx += k.Pos.X;
                sz += k.Pos.Z;
                n++;
            }
            for (int i = 0; i < EnemyAwacs.Count; i++)
            {
                sx += EnemyAwacs[i].Value.X * 2.0;
                sz += EnemyAwacs[i].Value.Z * 2.0;
                n += 2;
            }
            return n > 0 ? new XZ(sx / n, sz / n) : fallback;
        }

        private static int CandidateIndex(uint id)
        {
            for (int i = 0; i < Candidates.Count; i++)
            {
                if (Candidates[i].Id == id)
                {
                    return i;
                }
            }
            return -1;
        }

        private static void TracePush(DirectorState s, Package pkg, string action, double now)
        {
            int at = 0;
            int late = 0;
            for (int k = 0; k < pkg.Members.Count; k++)
            {
                if (!pkg.HasRendezvous || BotNear(pkg.Members[k].BotId, HoldOf(pkg, pkg.Members[k]), AtRendezvous))
                {
                    at++;
                }
                else
                {
                    late++;
                }
            }
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirPush);
            e.Faction = s.Name;
            e.A = action;
            e.B = pkg.Roles;
            e.I0 = pkg.Id;
            e.I1 = pkg.Request.Id;
            e.F0 = at;
            e.F1 = pkg.Members.Count;
            e.F2 = late;
            e.F3 = pkg.Mask.Count;
            TraceLog.Emit(ref e, null);
            LogDecision(s, DecisionCategory.Push, DecisionTone.Good, pkg.Request.Id, pkg.Id, 0,
                "Pkg #" + pkg.Id + " " + action,
                at + "/" + pkg.Members.Count + " at RV" + (pkg.Mask.Count > 0 ? ", suppressing " + pkg.Mask.Count + " SAM(s)" : ""));
        }

        private static Assignment Assign(DirectorState s, Package pkg, BotState bot, SlotPick pick, double now)
        {
            MissionRequest r = pkg.Request;
            MissionType role = pick.Role;
            double push = role == MissionType.Sead || role == MissionType.Soj ? pkg.SeadPush
                : MissionTypes.IsAttack(role) || role == MissionType.Escort ? pkg.PushTime : now;
            bool attackOrEscort = MissionTypes.IsAttack(role) || role == MissionType.Escort;
            float engageRadius = DirectorConfig.SelfDefenceRadius.Value;
            if (role == MissionType.Cap)
            {
                float maxCap = r.Radius > 0f ? Math.Max(DirectorConfig.CapRadius.Value, r.Radius) : DirectorConfig.CapRadius.Value;
                AirframeKinematics kin = bot.Aircraft != null && bot.Aircraft.definition != null
                    ? AirframeCatalog.KinematicsOf(bot.Aircraft.definition)
                    : default;
                Capability liveCap = bot.Aircraft != null ? CapabilityReader.Of(bot.Aircraft) : default;
                engageRadius = kin.Known
                    ? CapRadiusPolicy.EffectiveRadius(maxCap, kin.MaxSpeed, liveCap.AaRange, kin.ThrustWeight)
                    : maxCap;
            }
            else if (role == MissionType.Escort)
            {
                engageRadius = DirectorConfig.EscortTether.Value;
            }
            var a = new Assignment
            {
                Role = role,
                HvtEscort = role == MissionType.Escort && HvtPolicy.IsEscort(r.TaskId),
                RequestId = r.Id,
                PackageId = pkg.Id,
                Phase = !attackOrEscort ? AssignmentPhase.Station : push > now ? AssignmentPhase.Ingress : AssignmentPhase.Push,
                TargetId = r.Type == MissionType.Cap || r.Type == MissionType.Escort ? 0 : r.TargetId, // an escort request names an own aircraft
                TargetPos = r.TargetPos,
                Anchor = pkg.HasRendezvous && push > now ? pkg.Rendezvous : r.TargetPos,
                HasAnchor = true,
                PushTime = push,
                EngageRadius = engageRadius,
                TargetRadius = role == MissionType.Strike ? DirectorConfig.TargetRadius.Value
                    : role == MissionType.Sead || role == MissionType.Soj ? r.ThreatRange + pkg.RingRadius + SuppressMargin : 0f,
                Alr = r.LaserBmd && role == MissionType.Intercept
                    ? DirectorConfig.AlrOf(MissionType.Awacs)
                    : DirectorConfig.AlrOf(role),
                Stratobomb = r.Stratobomb && role == MissionType.Strike,
                Raid = r.Raid ? r.RaidKind : RaidKind.None,
                AwacsHunt = r.AwacsHunt && role == MissionType.Intercept,
                AwacsHuntSlot = r.AwacsHuntSlot,
                LaserBmd = r.LaserBmd && role == MissionType.Intercept,
                LaserDuty = role == MissionType.Awacs && s.LaserDuty.BotId == bot.Id, // a new package must not interrupt it until the next tick
                SalvoDefence = r.IsSalvo && role == MissionType.Intercept,
                ClimbRef = r.Stratobomb ? EnemyFrontlineCentroid(r.TargetPos) : default,
                HasClimbRef = r.Stratobomb,
                IssuedAt = now,
            };
            if (a.Stratobomb)
            {
                s.LastStratobombAt = now;
            }
            bot.Assignment = a;
            bot.LastReassignedAt = now;
            bot.SpawnRequestId = 0;
            bot.SpawnRole = MissionType.None;
            DirectorEconomy.OnRoleAssigned(s.Hq, bot.Id, role);
            if (bot.Hosted != null)
            {
                AI.Brain.BrainLoop.ValidateVanillaTarget(bot, bot.Hosted);
            }
            Aircraft aircraft = bot.Aircraft;
            GlobalPosition p = aircraft.GlobalPosition();
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirAssign);
            e.A = MissionTypes.Name(role);
            e.B = MissionTypes.Name(a.Phase);
            e.I0 = pkg.Id;
            e.I1 = a.TargetId;
            e.F0 = (float)XZ.Distance(new XZ(p.x, p.z), r.TargetPos);
            e.F1 = a.Alr;
            e.F2 = a.EngageRadius;
            e.F3 = (float)(a.PushTime - now);
            e.F4 = pick.Score;
            e.F5 = r.Id;
            if (IsPlainIntercept(r))
            {
                e.F6 = NearestFreeEnemy(s, new XZ(p.x, p.z), r, out float nearDistance, out float nearShare);
                e.F7 = nearDistance;
                e.F8 = 1f;
                e.F9 = nearShare;
            }
            TraceLog.Emit(ref e, bot);
            Anomalies.OnDirAssign(bot, role, a.TargetId);
            LogDecision(s, DecisionCategory.Assign, DecisionTone.Good, r.Id, pkg.Id, bot.Id,
                bot.Label + " -> " + MissionTypes.Name(role).ToUpperInvariant(),
                "Pkg #" + pkg.Id + " (" + MissionTypes.Name(a.Phase) + ", " + DirectorExplain.Km(e.F0) + ")");
            return a;
        }

        /// <summary>
        /// The closest enemy aircraft that threatens an own point and that no aircraft is sent after, besides the target (0 = none).
        /// <paramref name="share"/>: its priority against that of the target; 0 when no intercept would be asked for it, or when the target
        /// is not left for it (<see cref="InterceptPairing.MayYield"/>).
        /// </summary>
        private static uint NearestFreeEnemy(DirectorState s, XZ from, MissionRequest r, out float distance, out float share)
        {
            uint best = 0;
            int bestIndex = -1;
            share = float.NaN;
            distance = float.NaN;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < EnemyAir.Count; i++)
            {
                InterceptCandidate enemy = EnemyAir[i];
                double d = XZ.Distance(from, enemy.Pos);
                if (enemy.Id == r.TargetId || d >= bestDistance || InterceptFlying(s, enemy.Id)
                    || !InterceptPolicy.Threatens(in enemy, DefendPointInfos, DirectorConfig.InterceptRadius.Value, 1f))
                {
                    continue;
                }
                best = enemy.Id;
                bestIndex = i;
                bestDistance = d;
                distance = (float)d;
            }
            if (bestIndex >= 0)
            {
                InterceptCandidate enemy = EnemyAir[bestIndex];
                float priority = UnweightedPriority(s, r);
                share = priority > 0f
                    && InterceptPolicy.TryScore(in enemy, bestIndex, DefendPointInfos, DirectorConfig.InterceptRadius.Value, s.InterceptBase, out InterceptSelection sel)
                    && InterceptPairing.MayYield(IsUrgentOrRear(r), sel.IsRearIntruder || sel.IsUrgent)
                        ? sel.BasePriority / priority : 0f;
            }
            return best;
        }

        private static bool InterceptFlying(DirectorState s, uint targetId) => IsFlying(s.Queue.Items, MissionType.Intercept, targetId);

        private static void RemoveCandidate(uint id)
        {
            for (int i = Candidates.Count - 1; i >= 0; i--)
            {
                if (Candidates[i].Id == id)
                {
                    Candidates.RemoveAt(i);
                }
            }
        }

        private static float MaxEta()
        {
            float max = 0f;
            for (int i = 0; i < Picks.Count; i++)
            {
                max = Mathf.Max(max, Picks[i].Eta);
            }
            return max;
        }

        private static void AppendRoles(StringBuilder sb, Package pkg)
        {
            for (int t = 1; t <= (int)MissionType.Intercept; t++)
            {
                int n = 0;
                for (int k = 0; k < pkg.Members.Count; k++)
                {
                    if ((int)pkg.Members[k].Role == t)
                    {
                        n++;
                    }
                }
                if (n > 0)
                {
                    if (sb.Length > 0)
                    {
                        sb.Append(',');
                    }
                    sb.Append(MissionTypes.Name((MissionType)t)).Append(n);
                }
            }
            if (sb.Length == 0)
            {
                sb.Append('-');
            }
        }
    }
}

using System;
using System.Collections.Generic;
using Nucleus.AI.Risk;
using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Director
{
    internal static partial class FactionDirector
    {
        private const float SalvoPositionRadiusMeters = 4500f;
        private static int _nextSalvoId = 1; // shared by all factions: the trace groups events by this id
        private static readonly List<SalvoShooterInput> SalvoInputs = new List<SalvoShooterInput>(4);
        private static readonly List<SalvoAdSite> SalvoAdScratch = new List<SalvoAdSite>(32);

        /// <summary>
        /// Runs at the end of <see cref="Advance"/> on the director tick (never per frame). Coordinates launch timing
        /// for SEAD and Strike packages with 2+ missile-armed attackers so missiles arrive together (corridor radar SAMs
        /// 4 s earlier). Starts after the package's own push gates (escort form-up, SEAD lead, jam sync). One timeout
        /// (<see cref="DirectorConfig.SalvoMaxWaitSeconds"/>) governs all waiting on top of the planned transit.
        /// </summary>
        private static void AdvanceSalvo(DirectorState s, Package pkg, double now)
        {
            bool enabled = DirectorConfig.CoordinatedSalvo == null || DirectorConfig.CoordinatedSalvo.Value;
            MissionRequest r = pkg.Request;
            if (!enabled || (r.Type != MissionType.Sead && r.Type != MissionType.Strike) || r.Stratobomb)
            {
                if (pkg.SalvoState != SalvoState.None)
                {
                    ClearSalvo(pkg);
                }
                return;
            }
            if (pkg.SalvoState == SalvoState.Aborted)
            {
                return;
            }
            if (pkg.SalvoState == SalvoState.Assess)
            {
                // The salvo id keeps the fire-time jam gates off for the rest of the burst; it ends with the planned impact.
                if (!double.IsNaN(pkg.SalvoImpactAt) && now >= pkg.SalvoImpactAt)
                {
                    pkg.SalvoImpactAt = double.NaN;
                    ReleaseSalvoHolds(pkg);
                }
                return;
            }
            if (pkg.SalvoState == SalvoState.None && !AttackRolesPushed(pkg))
            {
                return; // the escort, the SEAD lead and the jam sync come first
            }

            // Collect eligible UseMissiles attackers (Strike or Sead with live A-G missile ammo).
            SalvoInputs.Clear();
            int activeCount = 0;
            for (int i = 0; i < pkg.Members.Count; i++)
            {
                Member m = pkg.Members[i];
                if (m.Role != MissionType.Strike && m.Role != MissionType.Sead)
                {
                    continue;
                }
                BotState bot = BotRegistry.FindById(m.BotId);
                if (!TryBuildShooterInput(bot, m, now, out SalvoShooterInput inp))
                {
                    continue;
                }
                SalvoInputs.Add(inp);
                if (!StrikeSalvoPlanner.IsShooterLost(inp.Alive, inp.ShouldRtb, inp.EvadingSeconds))
                {
                    activeCount++;
                }
            }

            if (pkg.SalvoFiredBots.Count > 0 && pkg.SalvoState != SalvoState.Fire)
            {
                // Somebody had to fire before the salvo was timed (self-defence): there is nothing left to synchronise.
                TraceSalvoAbort(s, pkg, "early_fire", activeCount, now);
                ClearSalvo(pkg);
                return;
            }

            // Starting a new salvo requires at least 2 active missile-armed attackers.
            if (pkg.SalvoState == SalvoState.None)
            {
                if (activeCount < 2)
                {
                    return;
                }
                pkg.SalvoId = _nextSalvoId++;
                pkg.SalvoStartedAt = now;
                pkg.SalvoInitialShooters = activeCount;
                pkg.SalvoFiredBots.Clear();
                pkg.SalvoState = SalvoState.Plan;
            }

            RiskGrid grid = RiskMap.GridOf(s.Hq);
            float minPk = BrainConfig.AgShotPkMin != null ? BrainConfig.AgShotPkMin.Value : StrikeSalvoPlanner.DefaultMinPk;
            float maxWait = DirectorConfig.SalvoMaxWaitSeconds != null
                ? DirectorConfig.SalvoMaxWaitSeconds.Value
                : StrikeSalvoPlanner.DefaultMaxWaitSeconds;

            CollectAdSites(s.Hq, now, SalvoAdScratch);
            KnownTargetMeta(r.TargetId, out bool tgtMobile, out bool tgtHardened, out bool tgtIsAd);

            // Re-plan on initial Plan or whenever a shooter was lost.
            bool inFlight = pkg.SalvoState == SalvoState.Fire && pkg.SalvoFiredBots.Count > 0;
            if (inFlight)
            {
                // Missiles are on the way: the impact time is fixed. Lost shooters that have not fired drop out, the others keep their times.
                DropLostShooters(pkg);
            }
            bool needReplan = !inFlight
                && (pkg.SalvoState == SalvoState.Plan
                    || !pkg.SalvoPlan.Feasible
                    || activeCount < pkg.SalvoPlan.Shooters.Count);

            if (needReplan)
            {
                bool useReadyTiming = pkg.SalvoState == SalvoState.Ready || pkg.SalvoState == SalvoState.Fire;
                PlanSalvo(grid, r, tgtMobile, tgtHardened, tgtIsAd, now, minPk, pkg.SalvoPlan, useReadyTiming);

                if (!pkg.SalvoPlan.Feasible)
                {
                    string reason = pkg.SalvoPlan.AbortReason ?? "infeasible";
                    if (pkg.SalvoState == SalvoState.Plan && activeCount >= 2 && now - pkg.SalvoStartedAt < maxWait
                        && HasRole(pkg, MissionType.Soj) && !SalvoJamActive(s, r, now))
                    {
                        HoldForJam(pkg); // the jammer may still open the way: plan again on the next tick
                        return;
                    }
                    if (activeCount == 1 && pkg.SalvoInitialShooters >= 2 && reason == "low_pk")
                    {
                        TraceSalvoAbort(s, pkg, "solo_low_pk", activeCount, now);
                        ClearSalvo(pkg);
                        EndPackage(s, pkg, "salvo_solo_low_pk", RequestState.Open, now);
                        return;
                    }
                    TraceSalvoAbort(s, pkg, reason, activeCount, now);
                    ClearSalvo(pkg);
                    return;
                }
                if (pkg.SalvoState == SalvoState.Plan)
                {
                    pkg.SalvoStartedAt = now + pkg.SalvoPlan.MaxTransitSeconds; // the wait starts when the slowest shooter should be there
                }
                TraceSalvoPlan(s, pkg, pkg.SalvoState == SalvoState.Plan ? "plan" : "replan");
            }

            // Evaluate positioning & SOJ readiness.
            bool allPositioned = pkg.SalvoPlan.Shooters.Count > 0;
            double earliestLaunch = double.PositiveInfinity;
            double latestLaunch = double.NegativeInfinity;
            double latestImpact = double.NegativeInfinity;
            int firedCount = 0;

            for (int i = 0; i < pkg.SalvoPlan.Shooters.Count; i++)
            {
                SalvoShooterPlan sp = pkg.SalvoPlan.Shooters[i];
                if (sp.LaunchAt < earliestLaunch) earliestLaunch = sp.LaunchAt;
                if (sp.LaunchAt > latestLaunch) latestLaunch = sp.LaunchAt;
                if (sp.ImpactAt > latestImpact) latestImpact = sp.ImpactAt;
                if (pkg.SalvoFiredBots.Contains(sp.BotId))
                {
                    firedCount++;
                }
                BotState bot = BotRegistry.FindById(sp.BotId);
                if (bot == null || bot.Aircraft == null)
                {
                    allPositioned = false;
                    continue;
                }
                GlobalPosition bp = bot.Aircraft.GlobalPosition();
                var bXZ = new XZ(bp.x, bp.z);
                // A holding aircraft orbits its anchor at this radius: the tolerance must cover the whole orbit.
                float tolerance = Mathf.Max(SalvoPositionRadiusMeters, DirectorSteer.OrbitRadius(bot.Aircraft) * 1.3f);
                if (XZ.Distance(bXZ, sp.HoldPoint) > tolerance
                    && XZ.Distance(bXZ, sp.LaunchPoint) > tolerance)
                {
                    allPositioned = false;
                }
            }

            bool hasSoj = HasRole(pkg, MissionType.Soj);
            bool sojReady = true;
            if (hasSoj)
            {
                float jamMaxWait = DirectorConfig.JamSyncMaxWaitSeconds != null ? DirectorConfig.JamSyncMaxWaitSeconds.Value : 35f;
                sojReady = SalvoJamActive(s, r, now)
                    || (pkg.SeadPushed && now >= pkg.SeadPush + jamMaxWait);
            }

            var stepInp = new SalvoStepInput
            {
                CurrentState = pkg.SalvoState,
                Now = now,
                StartedAt = pkg.SalvoStartedAt,
                MaxWaitSeconds = maxWait,
                PlanFeasible = pkg.SalvoPlan.Feasible,
                AllPositioned = allPositioned,
                HasSoj = hasSoj,
                SojReady = sojReady,
                EarliestLaunchAt = earliestLaunch,
                LatestLaunchAt = latestLaunch,
                LatestImpactAt = latestImpact,
                PushLeadSeconds = StrikeSalvoPlanner.DefaultPushLeadSeconds,
                ActiveShooters = inFlight ? Math.Max(1, pkg.SalvoPlan.Shooters.Count) : activeCount,
                InitialShooters = pkg.SalvoInitialShooters,
                SoloPkSufficient = pkg.SalvoPlan.Feasible,
                AnyFired = firedCount > 0,
                AllFired = pkg.SalvoPlan.Shooters.Count > 0 && firedCount >= pkg.SalvoPlan.Shooters.Count,
            };

            SalvoState prevState = pkg.SalvoState;
            SalvoState nextState = StrikeSalvoPlanner.StepState(in stepInp, out string abortReason);

            // When entering Ready, lock final launch/impact times relative to now + PushLeadSeconds so Push begins immediately.
            if (prevState == SalvoState.Position && nextState == SalvoState.Ready)
            {
                PlanSalvo(grid, r, tgtMobile, tgtHardened, tgtIsAd, now, minPk, pkg.SalvoPlan, useReadyNowTiming: true);
                if (!pkg.SalvoPlan.Feasible)
                {
                    TraceSalvoAbort(s, pkg, pkg.SalvoPlan.AbortReason ?? "ready_infeasible", activeCount, now);
                    ClearSalvo(pkg);
                    return;
                }
                nextState = SalvoState.Fire;
                TraceSalvoPlan(s, pkg, "fire");
            }

            pkg.SalvoState = nextState;

            if (nextState == SalvoState.Aborted)
            {
                string why = abortReason ?? "aborted";
                TraceSalvoAbort(s, pkg, why, activeCount, now);
                ClearSalvo(pkg);
                if (why == "solo_low_pk")
                {
                    EndPackage(s, pkg, "salvo_solo_low_pk", RequestState.Open, now);
                }
                return;
            }

            if (nextState == SalvoState.Assess)
            {
                // Release launch holds so follow-up attacks proceed freely; the salvo id stays until the planned impact.
                for (int i = 0; i < pkg.Members.Count; i++)
                {
                    Assignment a = pkg.Members[i].A;
                    a.LaunchAt = double.NaN;
                    a.PlannedImpactAt = double.NaN;
                }
                return;
            }

            pkg.SalvoImpactAt = pkg.SalvoPlan.ImpactTime;
            pkg.SalvoLatestLaunchAt = latestLaunch;

            // Apply salvo phase, anchors, launch points, and fire times to each participating member's Assignment.
            for (int i = 0; i < pkg.SalvoPlan.Shooters.Count; i++)
            {
                SalvoShooterPlan sp = pkg.SalvoPlan.Shooters[i];
                Member m = FindMember(pkg, sp.BotId);
                if (m == null)
                {
                    continue;
                }
                Assignment a = m.A;
                a.LaunchPoint = MapBounds.Clamp(sp.LaunchPoint, MapInfo.SizeX, MapInfo.SizeZ);
                a.HasLaunchPoint = true;
                a.FireTargetId = sp.FireTargetId;
                a.SalvoId = pkg.SalvoId;
                a.PlannedImpactAt = sp.ImpactAt;

                if (nextState == SalvoState.Fire && now >= sp.LaunchAt - StrikeSalvoPlanner.DefaultPushLeadSeconds)
                {
                    a.Phase = AssignmentPhase.Push;
                    a.Anchor = a.LaunchPoint;
                    a.LaunchAt = pkg.SalvoFiredBots.Contains(sp.BotId) ? double.NaN : sp.LaunchAt;
                }
                else
                {
                    a.Phase = AssignmentPhase.Hold;
                    a.Anchor = MapBounds.Clamp(sp.HoldPoint, MapInfo.SizeX, MapInfo.SizeZ);
                    a.LaunchAt = pkg.SalvoFiredBots.Contains(sp.BotId) ? double.NaN : sp.LaunchAt;
                }
            }
        }

        /// <summary>True when every attack role of the package has passed its own push gate.</summary>
        private static bool AttackRolesPushed(Package pkg)
        {
            // A strike's SEAD goes ahead on SeadPushed; its strikers and a standalone SEAD go on Pushed, which is never earlier.
            return pkg.Pushed && (pkg.SeadPushed || !HasRole(pkg, MissionType.Sead));
        }

        /// <summary>True when the package's radar threat is jammed now, or there is none to jam.</summary>
        private static bool SalvoJamActive(DirectorState s, MissionRequest r, double now)
        {
            uint id = r.ThreatId != 0 ? r.ThreatId : (r.Type == MissionType.Sead ? r.TargetId : 0u);
            return id == 0 || JamCoordinator.IsActivelyJammed(s.Hq, id, now);
        }

        /// <summary>Keeps the salvo's shooters back while the jammer is not working yet.</summary>
        private static void HoldForJam(Package pkg)
        {
            for (int i = 0; i < SalvoInputs.Count; i++)
            {
                Member m = FindMember(pkg, SalvoInputs[i].BotId);
                if (m == null)
                {
                    continue;
                }
                m.A.Phase = AssignmentPhase.Hold;
                if (pkg.HasRendezvous)
                {
                    m.A.Anchor = HoldOf(pkg, m);
                }
            }
        }

        /// <summary>Removes the shooters that are lost and have not fired; the ones whose missiles are flying stay in the plan.</summary>
        private static void DropLostShooters(Package pkg)
        {
            List<SalvoShooterPlan> plan = pkg.SalvoPlan.Shooters;
            for (int i = plan.Count - 1; i >= 0; i--)
            {
                uint id = plan[i].BotId;
                if (pkg.SalvoFiredBots.Contains(id))
                {
                    continue;
                }
                bool ready = false;
                for (int k = 0; k < SalvoInputs.Count; k++)
                {
                    SalvoShooterInput inp = SalvoInputs[k];
                    if (inp.BotId == id)
                    {
                        ready = !StrikeSalvoPlanner.IsShooterLost(inp.Alive, inp.ShouldRtb, inp.EvadingSeconds);
                        break;
                    }
                }
                if (ready)
                {
                    continue;
                }
                Member m = FindMember(pkg, id);
                if (m != null)
                {
                    ReleaseSalvoHold(m.A);
                }
                plan.RemoveAt(i);
            }
        }

        /// <summary>Called from <c>RegisterMissilePatch</c> when a bot launches a surface missile while in a coordinated salvo.</summary>
        public static void OnSalvoMissileLaunched(BotState bot, Missile missile, Unit target)
        {
            if (bot == null || missile == null || bot.Assignment == null || bot.Assignment.SalvoId == 0)
            {
                return;
            }
            Assignment a = bot.Assignment;
            double now = Time.timeSinceLevelLoad;
            float range = target != null && bot.Aircraft != null
                ? FastMath.Distance(bot.Aircraft.GlobalPosition(), target.GlobalPosition())
                : 0f;
            WeaponStation ws = bot.Aircraft != null && bot.Aircraft.weaponManager != null
                ? bot.Aircraft.weaponManager.currentWeaponStation : null;
            float tof = ws != null && ws.WeaponInfo != null
                ? MissileFlightBook.EstimateFlightTime(ws.WeaponInfo, range)
                : (missile.speed > 50f ? range / missile.speed : 0f);
            double plannedAt = a.LaunchAt;
            double planImpact = a.PlannedImpactAt;
            double estImpact = now + tof;
            double delta = !double.IsNaN(planImpact) ? estImpact - planImpact : double.NaN;

            // Mark shooter fired in its package and clear LaunchAt: follow-up rounds of the burst are free (SalvoId keeps the jam gates off).
            if (bot.Aircraft != null && bot.Aircraft.NetworkHQ != null)
            {
                DirectorState ds = StateOf(bot.Aircraft.NetworkHQ);
                if (ds != null)
                {
                    for (int i = 0; i < ds.Packages.Count; i++)
                    {
                        Package pkg = ds.Packages[i];
                        if (pkg.SalvoId == a.SalvoId)
                        {
                            pkg.SalvoFiredBots.Add(bot.Id);
                            break;
                        }
                    }
                }
            }
            a.LaunchAt = double.NaN;

            var e = TraceEvent.Of(Subsystem.Director, TraceKind.SalvoFire);
            e.A = missile.definition != null ? missile.definition.unitName : "?";
            e.I0 = a.SalvoId;
            e.I1 = target != null ? (int)target.persistentID.Id : 0;
            e.I2 = (int)missile.persistentID.Id;
            e.F0 = double.IsNaN(plannedAt) ? float.NaN : (float)plannedAt;
            e.F1 = (float)now;
            e.F2 = tof;
            e.F3 = (float)estImpact;
            e.F4 = double.IsNaN(planImpact) ? float.NaN : (float)planImpact;
            e.F5 = double.IsNaN(delta) ? float.NaN : (float)delta;
            TraceLog.Emit(ref e, bot);
        }

        private static void PlanSalvo(
            RiskGrid grid,
            MissionRequest r,
            bool tgtMobile,
            bool tgtHardened,
            bool tgtIsAd,
            double now,
            float minPk,
            SalvoPlanResult into,
            bool useReadyNowTiming)
        {
            Func<XZ, uint, float> riskSampler = null;
            if (grid != null)
            {
                // Each shooter's own band and mask (package suppression, stealth, IR), as its routes and target choice see the map.
                uint botId = 0;
                int band = RiskBands.Low;
                RiskMask mask = null;
                riskSampler = (pt, id) =>
                {
                    if (id != botId)
                    {
                        botId = id;
                        BotState bot = BotRegistry.FindById(id);
                        band = bot != null && bot.Aircraft != null ? RiskRoutes.BandOf(bot, bot.Aircraft) : RiskBands.Low;
                        mask = RiskRoutes.MaskOf(bot, ignoreAir: true);
                    }
                    return grid.RiskAt(pt.X, pt.Z, band, mask);
                };
            }
            StrikeSalvoPlanner.Plan(
                SalvoInputs, SalvoAdScratch,
                r.TargetId, r.TargetPos,
                tgtMobile, tgtHardened, tgtIsAd,
                now, minPk, riskSampler, into,
                useReadyNowTiming: useReadyNowTiming,
                readyMarginSeconds: StrikeSalvoPlanner.DefaultPushLeadSeconds);
        }

        private static bool TryBuildShooterInput(BotState bot, Member m, double now, out SalvoShooterInput inp)
        {
            inp = default;
            if (bot == null || bot.Aircraft == null || bot.DeathReported || bot.Aircraft.disabled)
            {
                return false;
            }
            Aircraft ac = bot.Aircraft;
            WeaponStation bestWs = BestAgMissileStation(ac, m.Role == MissionType.Sead);
            if (bestWs == null || bestWs.WeaponInfo == null)
            {
                return false;
            }
            WeaponInfo wi = bestWs.WeaponInfo;
            WeaponFacts wf = CapabilityReader.Facts(wi, bestWs.Ammo);
            bool isArad = wf.AntiRadar >= Capability.ArmMinAntiRadar;
            int totalCruise = wf.OverHorizon ? TargetGate.CountMatchingCruiseAmmo(ac) : 0;
            int salvoRounds = AmmoRiskPolicy.EstimateAgSalvoRounds(bestWs.Ammo, totalCruise, wf.OverHorizon, isArad, wf.IsSubmunition);
            GlobalPosition pos = ac.GlobalPosition();
            float evadingSec = BrainModes.IsDefensive(bot.Brain.Mode) && !double.IsNegativeInfinity(bot.Brain.Arbiter.EnteredAt)
                ? (float)Math.Max(0.0, now - bot.Brain.Arbiter.EnteredAt)
                : 0f;

            inp = new SalvoShooterInput
            {
                BotId = bot.Id,
                Pos = new XZ(pos.x, pos.z),
                Speed = Mathf.Max(m.Speed, ac.speed),
                WeaponRange = wi.targetRequirements.maxRange,
                MunitionSpeed = wf.Speed,
                EffectiveFlightSpeed = MissileFlightBook.EffectiveSpeed(wi),
                MunitionRcs = wf.MunitionRcs,
                MunitionMass = wf.UnitMass,
                IsArad = isArad,
                OverHorizon = wf.OverHorizon,
                Ballistic = wf.Ballistic,
                BallisticDefence = wf.Ballistic && bot.Assignment != null && TargetGate.HasBallisticDefence(ac.NetworkHQ, bot.Assignment.TargetPos),
                Nuclear = wf.Nuclear,
                HasMotor = wf.HasMotor,
                GlideBomb = wf.GlideBomb,
                IsSubmunition = wf.IsSubmunition,
                SalvoRounds = salvoRounds,
                Alr = RiskRoutes.AlrOf(bot),
                Alive = true,
                ShouldRtb = bot.Brain.ShouldRtb,
                EvadingSeconds = evadingSec,
            };
            return true;
        }

        private static WeaponStation BestAgMissileStation(Aircraft ac, bool preferArad)
        {
            List<WeaponStation> stations = ac.weaponStations;
            if (stations == null)
            {
                return null;
            }
            WeaponStation best = null;
            float bestRange = 0f;
            bool bestIsArad = false;
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponStation st = stations[i];
                WeaponInfo wi = st != null ? st.WeaponInfo : null;
                if (wi == null || st.Ammo <= 0 || st.Cargo || !wi.missile || wi.bomb || wi.gun || wi.energy || wi.jammer)
                {
                    continue;
                }
                RoleIdentity eff = wi.effectiveness;
                bool isArad = eff.antiRadar > 0.25f;
                bool isAg = isArad || eff.antiSurface > 0f || wi.overHorizon;
                bool isAaOnly = eff.antiAir > 0f && eff.antiAir > eff.antiSurface && !isArad && !wi.overHorizon;
                if (!isAg || isAaOnly)
                {
                    continue;
                }
                float r = wi.targetRequirements.maxRange;
                if (preferArad && isArad && !bestIsArad)
                {
                    best = st;
                    bestRange = r;
                    bestIsArad = true;
                }
                else if ((!preferArad || isArad == bestIsArad) && r > bestRange)
                {
                    best = st;
                    bestRange = r;
                    bestIsArad = isArad;
                }
            }
            return best;
        }

        private static void CollectAdSites(FactionHQ hq, double now, List<SalvoAdSite> into)
        {
            into.Clear();
            if (hq == null || hq.trackingDatabase == null)
            {
                return;
            }
            foreach (KeyValuePair<PersistentID, TrackingInfo> item in hq.trackingDatabase)
            {
                TrackingInfo info = item.Value;
                if (info == null || !info.TryGetUnit(out Unit u) || u == null || u.disabled
                    || u.NetworkHQ == null || u.NetworkHQ == hq || u is Aircraft || u is Missile)
                {
                    continue;
                }
                GlobalPosition up = info.GetPosition();
                var uXZ = new XZ(up.x, up.z);
                uint uid = u.persistentID.Id;
                bool jammed = JamCoordinator.IsActivelyJammed(hq, uid, now);

                AdStation[] specs = AirDefenceTypes.Of(u);
                float radarR = 0f, irR = 0f, gunR = 0f, laserR = 0f;
                for (int k = 0; k < specs.Length; k++)
                {
                    if (specs[k].Class == ThreatClass.SamRadar) radarR = Mathf.Max(radarR, specs[k].Range);
                    else if (specs[k].Class == ThreatClass.SamIr) irR = Mathf.Max(irR, specs[k].Range);
                    else if (specs[k].Class == ThreatClass.Gun) gunR = Mathf.Max(gunR, Mathf.Max(specs[k].Range, 3500f));
                }
                if (u.weaponStations != null)
                {
                    for (int k = 0; k < u.weaponStations.Count; k++)
                    {
                        WeaponInfo lwi = u.weaponStations[k] != null ? u.weaponStations[k].WeaponInfo : null;
                        if (lwi != null && lwi.energy && !lwi.jammer)
                        {
                            laserR = Mathf.Max(laserR, Mathf.Max(lwi.targetRequirements.maxRange, 6000f));
                            break;
                        }
                    }
                }
                if (radarR > 0f) into.Add(new SalvoAdSite { Id = uid, Pos = uXZ, Range = radarR, Class = SalvoAdClass.RadarSam, Jammed = jammed });
                if (irR > 0f) into.Add(new SalvoAdSite { Id = uid, Pos = uXZ, Range = irR, Class = SalvoAdClass.IrSam, Jammed = false });
                if (gunR > 0f) into.Add(new SalvoAdSite { Id = uid, Pos = uXZ, Range = gunR, Class = SalvoAdClass.PointDef, Jammed = false });
                if (laserR > 0f) into.Add(new SalvoAdSite { Id = uid, Pos = uXZ, Range = laserR, Class = SalvoAdClass.Laser, Jammed = false });
            }
        }

        private static void KnownTargetMeta(uint targetId, out bool mobile, out bool hardened, out bool isAd)
        {
            mobile = false;
            hardened = false;
            isAd = false;
            if (targetId == 0 || !UnitRegistry.TryGetUnit(new PersistentID { Id = targetId }, out Unit u) || u == null)
            {
                return;
            }
            mobile = u is GroundVehicle || u is Ship;
            hardened = u is Ship || (u.definition != null && u.definition.typeIdentity.strategic > 0f);
            isAd = AirDefenceTypes.Of(u).Length > 0;
        }

        private static Member FindMember(Package pkg, uint botId)
        {
            for (int i = 0; i < pkg.Members.Count; i++)
            {
                if (pkg.Members[i].BotId == botId)
                {
                    return pkg.Members[i];
                }
            }
            return null;
        }

        private static void ClearSalvo(Package pkg)
        {
            pkg.SalvoState = SalvoState.Aborted;
            pkg.SalvoStartedAt = double.NaN;
            pkg.SalvoImpactAt = double.NaN;
            pkg.SalvoLatestLaunchAt = double.NaN;
            pkg.SalvoPlan.Clear();
            pkg.SalvoFiredBots.Clear();
            ReleaseSalvoHolds(pkg);
        }

        private static void ReleaseSalvoHolds(Package pkg)
        {
            for (int i = 0; i < pkg.Members.Count; i++)
            {
                ReleaseSalvoHold(pkg.Members[i].A);
            }
        }

        private static void ReleaseSalvoHold(Assignment a)
        {
            a.HasLaunchPoint = false;
            a.LaunchAt = double.NaN;
            a.PlannedImpactAt = double.NaN;
            a.FireTargetId = 0;
            a.SalvoId = 0;
        }

        private static void TraceSalvoPlan(DirectorState s, Package pkg, string phase)
        {
            SalvoPlanResult plan = pkg.SalvoPlan;
            for (int i = 0; i < plan.Shooters.Count; i++)
            {
                SalvoShooterPlan sp = plan.Shooters[i];
                BotState bot = BotRegistry.FindById(sp.BotId);
                var e = TraceEvent.Of(Subsystem.Director, TraceKind.SalvoPlan);
                e.A = phase;
                e.B = pkg.Roles ?? "";
                e.I0 = pkg.SalvoId;
                e.I1 = (int)sp.FireTargetId;
                e.I2 = plan.Shooters.Count;
                e.F0 = (float)sp.ImpactAt;
                e.F1 = (float)sp.LaunchAt;
                e.F2 = sp.FlightTime;
                e.F3 = sp.Pk;
                e.F4 = (float)sp.LaunchPoint.X;
                e.F5 = (float)sp.LaunchPoint.Z;
                if (bot != null)
                {
                    TraceLog.Emit(ref e, bot);
                }
                else
                {
                    e.Faction = s.Name;
                    TraceLog.Emit(ref e, null);
                }
            }
        }

        private static void TraceSalvoAbort(DirectorState s, Package pkg, string reason, int activeShooters, double now)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.SalvoAbort);
            e.Faction = s.Name;
            e.A = reason;
            e.B = pkg.SalvoState.ToString();
            e.I0 = pkg.SalvoId;
            e.I1 = (int)pkg.Request.TargetId;
            e.I2 = activeShooters;
            e.F0 = double.IsNaN(pkg.SalvoStartedAt) ? 0f : (float)Math.Max(0.0, now - pkg.SalvoStartedAt);
            e.F1 = pkg.SalvoPlan.CombinedPk;
            TraceLog.Emit(ref e, null);
        }
    }
}

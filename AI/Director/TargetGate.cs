using System;
using System.Collections.Generic;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// Stage 5b (0.20.2 / 0.22.4): inline target selector for <c>CombatAI.ChooseHQTarget</c> on registered AI director
    /// combatants. Replaces the old Postfix filter so that a disallowed #1 vanilla candidate (e.g. a distant enemy fighter
    /// or a <see cref="RiskRoutes.TooHot"/> surface unit) never zeroes the result and starves a valid secondary or
    /// Director-assigned target.
    /// <list type="bullet">
    /// <item>Skips surface `(station, target)` pairs whose launch ring exceeds the bot's ALR (<see cref="RiskRoutes.TooHot"/>).</item>
    /// <item>Skips distant air targets inside known <see cref="SamCover"/> (&gt; 12 km).</item>
    /// <item>Enforces <see cref="BotState.Assignment"/> role/tether boundaries for CAP, Escort, Strike, SEAD, SOJ, and AWACS,
    /// and boosts the score of the explicitly assigned <see cref="Assignment.TargetId"/>.</item>
    /// <item>Never blocks missile interception; energy weapons (e.g. EW-25 Medusa 120 kW Laser) are free except on AWACS / SOJ (0.22.5).</item>
    /// </list>
    /// </summary>
    internal static class TargetGate
    {
        private const float SamCoverMinRange = 12000f;
        private const float AssignedTargetBoost = 4f;

        private struct Candidate
        {
            public Unit Unit;
            public TrackingInfo Tracking;
            public GlobalPosition Pos;
            public XZ PosXZ;
            public float Range;
            public uint Id;
            public bool IsAir;
            public bool IsMissile;
            public bool IsAssigned;
            public bool IsAirDefence;
            public bool IsHighValueStatic;
            public bool IsMobile;
            public bool HasRadarSam;
            public bool HasIrSam;
            public bool HasPointDef;
            public bool HasLaserAd;
            public float AdInterceptRange;
            /// <summary>Reach of its anti-aircraft guns, m (0 = none).</summary>
            public float GunRange;
        }

        // Main thread only — reused across calls for zero per-call GC allocations.
        private static readonly List<Candidate> Candidates = new List<Candidate>(64);

        /// <summary>
        /// Runs filtered target selection for <paramref name="aircraft"/>. Returns <c>true</c> when handled (skipping vanilla
        /// <c>CombatAI.ChooseHQTarget</c>), or <c>false</c> to fall back to vanilla (unregistered / non-combatant aircraft).
        /// </summary>
        public static bool TryChoose(Aircraft aircraft, float bravery, List<WeaponStation> stationList,
            out CombatAI.TargetSearchResults result)
        {
            result = default;
            if (aircraft == null || stationList == null)
            {
                return false;
            }
            BotState bot = BotRegistry.Get(aircraft);
            if (bot == null || !bot.IsDirectorCombatant)
            {
                return false;
            }
            FactionHQ hq = aircraft.NetworkHQ;
            if (hq == null)
            {
                return false;
            }
            if (bot.Brain.ShouldRtb)
            {
                EndOpportunity(bot, "rtb");
                return true;
            }

            bool outOfAmmo = stationList.Count == 0;
            bool waitingForAlliedAttacks = false;
            bool isAwacs = AircraftSubClassifier.IsAwacs(bot.SubClass) || AI.Tactics.PilotProfile.Loadout(bot).IsAwacs;
            Assignment assignment = DirectorConfig.On ? bot.Assignment : null;
            bool pureAwacs = isAwacs && (assignment == null || assignment.Role == MissionType.Awacs);
            Capability selfCap = CapabilityReader.Of(aircraft);
            bool hasPrimaryAg = selfCap.AgStores > 0 || selfCap.ArmStores > 0;
            bool isSeadRole = assignment != null && assignment.Role == MissionType.Sead;
            bool pureEw = bot.SubClass == AircraftSubClass.EwSoj
                || (!isAwacs && selfCap.Jammer && selfCap.AgStores == 0 && selfCap.ArmStores == 0 && selfCap.AaRange <= 15000f);
            bool supportGated = pureAwacs || pureEw
                || (assignment != null && (assignment.Role == MissionType.Awacs || assignment.Role == MissionType.Soj));
            RiskGrid grid = RiskConfig.On ? RiskMap.GridOf(hq) : null;
            GlobalPosition self = aircraft.GlobalPosition();
            var selfXZ = new XZ(self.x, self.z);

            Candidates.Clear();
            foreach (KeyValuePair<PersistentID, TrackingInfo> item in hq.trackingDatabase)
            {
                TrackingInfo info = item.Value;
                if (info == null || !info.TryGetUnit(out Unit unit) || unit == null || unit.disabled
                    || unit.NetworkHQ == null || unit.NetworkHQ == hq)
                {
                    continue;
                }
                GlobalPosition pos = info.GetPosition();
                float range = FastMath.Distance(pos, self);
                bool isMissile = unit is Missile;
                bool isAir = unit is Aircraft;
                if (!isMissile && !AllowsUnit(bot, grid, assignment, selfXZ, unit, pos, isAir))
                {
                    continue;
                }
                uint id = unit.persistentID.Id;
                bool isAssigned = assignment != null
                    && ((assignment.TargetId != 0 && id == assignment.TargetId)
                        || (assignment.FireTargetId != 0 && id == assignment.FireTargetId));
                bool isAd = !isAir && !isMissile && IsSurfaceAirDefence(unit);
                bool isHvtStatic = !isAir && !isMissile && (unit is Ship
                    || (unit.definition != null && unit.definition.typeIdentity.strategic > 0f)
                    || FactionDirector.IsAircraftSpawnBuilding(unit));
                bool hasRadarSam = false;
                bool hasIrSam = false;
                bool hasPointDef = false;
                bool hasLaserAd = false;
                float adRange = 0f;
                float gunRange = 0f;
                if (!isAir && !isMissile)
                {
                    AdStation[] adSpecs = AirDefenceTypes.Of(unit);
                    for (int k = 0; k < adSpecs.Length; k++)
                    {
                        AdStation st = adSpecs[k];
                        if (st.Class == ThreatClass.SamRadar) { hasRadarSam = true; adRange = Mathf.Max(adRange, st.Range); }
                        else if (st.Class == ThreatClass.SamIr) { hasIrSam = true; adRange = Mathf.Max(adRange, st.Range); }
                        else if (st.Class == ThreatClass.Gun) { hasPointDef = true; gunRange = Mathf.Max(gunRange, st.Range); adRange = Mathf.Max(adRange, Mathf.Max(st.Range, 3500f)); }
                    }
                    if (unit.weaponStations != null)
                    {
                        for (int k = 0; k < unit.weaponStations.Count; k++)
                        {
                            WeaponInfo lwi = unit.weaponStations[k] != null ? unit.weaponStations[k].WeaponInfo : null;
                            if (lwi != null && lwi.energy && !lwi.jammer)
                            {
                                hasLaserAd = true;
                                adRange = Mathf.Max(adRange, Mathf.Max(lwi.targetRequirements.maxRange, 6000f));
                                break;
                            }
                        }
                    }
                    if (hasLaserAd)
                    {
                        isAd = true;
                    }
                }
                Candidates.Add(new Candidate
                {
                    Unit = unit,
                    Tracking = info,
                    Pos = pos,
                    PosXZ = new XZ(pos.x, pos.z),
                    Range = range,
                    Id = id,
                    IsAir = isAir,
                    IsMissile = isMissile,
                    IsAssigned = isAssigned,
                    IsAirDefence = isAd,
                    IsHighValueStatic = isHvtStatic,
                    IsMobile = unit is GroundVehicle || unit is Ship,
                    HasRadarSam = hasRadarSam,
                    HasIrSam = hasIrSam,
                    HasPointDef = hasPointDef,
                    HasLaserAd = hasLaserAd,
                    AdInterceptRange = adRange,
                    GunRange = gunRange,
                });
            }

            float maxOpportunity = 0f;
            float bestRange = 0f;
            float bestScore = 0f;
            Unit bestUnit = null;
            WeaponStation bestStation = null;
            bool bestIsAssigned = false;
            GlobalPosition bestPos = default;
            bool bestIsHvtStatic = false;
            bool bestIsAir = false;
            bool bestIsMissile = false;
            bool bestAdBlocked = false;
            XZ bestPosXZ = default;

            // 0.22.6 / 0.22.9: track best eligible covering/corridor Air Defence unit separately so strikers prioritize
            // AD protecting convoys OR buildings/HVTs (next to or in front of the target along the approach corridor).
            float bestAdScore = 0f;
            float bestAdRange = 0f;
            Unit bestAdUnit = null;
            WeaponStation bestAdStation = null;
            bool bestAdIsAssigned = false;
            GlobalPosition bestAdPos = default;
            XZ bestAdPosXZ = default;
            float bestAdInterceptRange = 0f;

            bool useAgShotPk = BrainConfig.AgShotPk == null || BrainConfig.AgShotPk.Value;
            bool prioritizeBlockingAd = BrainConfig.PrioritizeBlockingAd == null || BrainConfig.PrioritizeBlockingAd.Value;
            double now = Time.timeSinceLevelLoad;
            bool tbmCapable = CanInterceptTbm(bot, assignment);
            bool includeNukeCruise = DirectorConfig.InterceptNuclearCruise == null || DirectorConfig.InterceptNuclearCruise.Value;
            bool postedJamRequestThisPass = false;
            // No task, but surface weapons and a known target: attack it (OpportunityPolicy).
            bool opportunity = assignment == null && DirectorConfig.On && DirectorConfig.OpportunityAttack.Value
                && bot.IsPlane && !supportGated && hasPrimaryAg;
            bool ingress = OnIngress(assignment);

            bool hasHotCloseFighter = false;
            for (int i = 0; i < Candidates.Count; i++)
            {
                Candidate cand = Candidates[i];
                if (cand.IsAir && cand.Range <= 18000f && cand.Unit is Aircraft candAc)
                {
                    Vector3 toMe = self - cand.Pos;
                    if (toMe.sqrMagnitude > 1f && Vector3.Angle(candAc.transform.forward, toMe) <= 55f)
                    {
                        hasHotCloseFighter = true;
                        break;
                    }
                }
            }

            bool gunOnlyRtb = (BrainConfig.GunOnlyRtb == null || BrainConfig.GunOnlyRtb.Value)
                && !AI.Brain.AirLoadouts.Get(aircraft, Time.timeSinceLevelLoad).GunFighter;
            int usableStations = 0;
            for (int s = 0; s < stationList.Count; s++)
            {
                WeaponStation station = stationList[s];
                if (station == null || station.WeaponInfo == null)
                {
                    continue;
                }
                WeaponInfo wi = station.WeaponInfo;
                if (station.Ammo <= 0 || (wi.energy && aircraft.GetPowerSupply() != null && aircraft.GetPowerSupply().GetCharge() < 0.6f))
                {
                    outOfAmmo = true;
                    continue;
                }
                if (station.Cargo || wi.mountedUnit || CapabilityReader.IsReconUtility(wi))
                {
                    continue;
                }
                // Treat standard aircraft guns (< 5 km) as a last resort rather than a true mission weapon so
                // winchester fighters/strikers RTB instead of chasing targets with only a gun (Tarantula 76 mm >= 5 km kept).
                // Aircraft armed with a gun only from the start keep it as their main weapon.
                if (gunOnlyRtb && wi.gun && wi.targetRequirements.maxRange < 5000f)
                {
                    continue;
                }
                usableStations++;
                bool isEnergy = wi.energy;
                bool isJammer = wi.jammer;
                // 0.22.9: AuxSystems owns jamming pods across all flight modes (and point-defence lasers on AWACS/SOJ),
                // so never let ChooseHQTarget pick a missile (e.g. ARAD-116) or surface unit for those stations.
                if (isJammer && BrainConfig.On && BrainConfig.AuxJammingPods != null && BrainConfig.AuxJammingPods.Value)
                {
                    continue;
                }
                if (supportGated && isEnergy && BrainConfig.On && BrainConfig.AuxPointDefense != null && BrainConfig.AuxPointDefense.Value)
                {
                    continue;
                }
                float maxRange = wi.targetRequirements.maxRange;

                for (int i = 0; i < Candidates.Count; i++)
                {
                    Candidate c = Candidates[i];
                    // 0.22.5 / 0.22.9: an AWACS / SOJ gates its energy/jammer stations AND distant missiles (e.g. ARAD-116 at 30 km)
                    // so vanilla FlyToTarget never drags AWACS off orbit or keeps ARAD missiles stuck in its target list.
                    if (c.IsMissile)
                    {
                        if (supportGated && (isJammer || isEnergy || c.Range > 12000f))
                        {
                            continue;
                        }
                        if (!isEnergy && !isJammer && !(c.Unit is Missile tgtMsl && IsInterceptableTbm(tgtMsl, includeNukeCruise)
                            && MayTurnToMissile(bot, assignment, tgtMsl, c.Range)))
                        {
                            continue;
                        }
                    }
                    else if ((!isEnergy || supportGated) && !AllowsStation(pureAwacs, assignment, isJammer, isEnergy, c.IsAir, c.Range))
                    {
                        continue;
                    }
                    // Skip short-range guns (< 4 km) against surface targets on SEAD or while carrying primary AG/ARM stores,
                    // preventing spurious Gun20mm RiskRoutes.TooHot rejections and StrikeBlocked jam requests.
                    if (!c.IsAir && !c.IsMissile && wi.gun && maxRange < 4000f && (isSeadRole || hasPrimaryAg))
                    {
                        continue;
                    }
                    // 0.22.9: block cruise missiles/bombs against airborne aircraft, and restrict tactical AGMs against airborne
                    // aircraft to non-maneuverable targets (helicopters, tiltwings, hovering/slow aircraft).
                    if (c.IsAir && c.Unit is Aircraft tgtAc && !AllowsWeaponOnAircraft(wi, tgtAc))
                    {
                        continue;
                    }
                    bool surface = !c.IsAir && !c.IsMissile;
                    if (surface && useAgShotPk && c.GunRange > 0f && wi.glideBomb && Pure.Tactics.AgShotPk.GlideBombRefused(
                        CapabilityReader.Facts(wi, station.Ammo).IsLightGlideBomb, true, c.Unit is Ship))
                    {
                        continue;
                    }
                    if (surface && ingress && !OpportunityPolicy.AnswerAirDefence(FiredAtUs(bot, c.Id), true, c.Range, maxRange,
                        Vector3.Angle(aircraft.transform.forward, c.Pos - self), wi.gun, wi.effectiveness.antiRadar >= Capability.ArmMinAntiRadar, selfCap.AgStores))
                    {
                        continue;
                    }
                    float opportunityFactor = 1f;
                    if (surface && opportunity && !isEnergy && !isJammer)
                    {
                        OpportunityInput oi = OpportunityOf(bot, in c, wi);
                        if (!OpportunityPolicy.Allowed(in oi))
                        {
                            continue;
                        }
                        opportunityFactor = OpportunityPolicy.ScoreFactor(in oi);
                    }
                    if (surface && !isEnergy && !isJammer && OwnGlideBombIsEnough(bot, aircraft, c.Unit))
                    {
                        waitingForAlliedAttacks = true;
                        continue;
                    }
                    OpportunityThreat ot = CombatAI.AnalyzeTarget(station, aircraft, c.Tracking, out bool waiting, 0f, c.Range, 100f);
                    if (waiting)
                    {
                        waitingForAlliedAttacks = true;
                    }
                    if (ot.opportunity <= 0f)
                    {
                        continue;
                    }
                    if (!c.IsMissile && !c.IsAir && !isEnergy && !isJammer && grid != null && RiskConfig.TargetsOn
                        && !(assignment != null && assignment.Stratobomb)
                        && RiskRoutes.TooHot(bot, grid, aircraft, c.Unit, c.Pos, station))
                    {
                        if (!postedJamRequestThisPass)
                        {
                            postedJamRequestThisPass = RequestJamForCoveringRadarSam(hq, bot.Id, selfXZ, c.PosXZ);
                        }
                        continue;
                    }
                    maxOpportunity = Mathf.Max(maxOpportunity, ot.opportunity);
                    float score = ot.opportunity * (1f + ot.threat) / Mathf.Max(1f, c.Range) * opportunityFactor;
                    if (c.Range > maxRange * 1.2f)
                    {
                        score *= 0.5f;
                    }
                    bool agAdBlocked = false;
                    bool glideWasted = false;
                    if (useAgShotPk && !c.IsMissile && !c.IsAir && !isEnergy && !isJammer && !wi.nuclear)
                    {
                        Pure.Tactics.AgShotPkResult pkRes = EvaluateAgShotPk(hq, aircraft, selfXZ, in c, station, now, out int effectiveSalvo, out glideWasted);
                        agAdBlocked = pkRes.AdBlocked;
                        if (glideWasted || (wi.overHorizon && !c.IsAirDefence && Pure.Tactics.AgShotPk.IsSmallSalvoBlocked(in pkRes, effectiveSalvo)))
                        {
                            score *= 0.15f;
                        }
                        else
                        {
                            score *= Mathf.Lerp(0.35f, 1.15f, pkRes.Pk);
                        }
                        if (agAdBlocked && !postedJamRequestThisPass)
                        {
                            postedJamRequestThisPass = RequestJamForCoveringRadarSam(hq, bot.Id, selfXZ, c.PosXZ);
                        }
                    }
                    if (c.IsMissile && tbmCapable && !hasHotCloseFighter && c.Unit is Missile msl && IsInterceptableTbm(msl, includeNukeCruise))
                    {
                        score *= 6f;
                    }
                    if (c.IsAssigned)
                    {
                        score *= AssignedTargetBoost;
                    }
                    if (hq.IsTargetPositionAccurate(c.Unit, 1000f))
                    {
                        if (score > bestScore)
                        {
                            bestUnit = c.Unit;
                            bestScore = score;
                            bestStation = station;
                            bestRange = c.Range;
                            bestIsAssigned = c.IsAssigned;
                            bestPos = c.Pos;
                            bestPosXZ = c.PosXZ;
                            bestIsHvtStatic = c.IsHighValueStatic;
                            bestIsAir = c.IsAir;
                            bestIsMissile = c.IsMissile;
                            bestAdBlocked = agAdBlocked;
                        }
                        // Not with a light glide bomb the guns shoot down: that would only trade the target for a harder one (tracker #147).
                        if (c.IsAirDefence && !isEnergy && !isJammer && !wi.nuclear && !glideWasted && score > bestAdScore)
                        {
                            bestAdUnit = c.Unit;
                            bestAdScore = score;
                            bestAdStation = station;
                            bestAdRange = c.Range;
                            bestAdIsAssigned = c.IsAssigned;
                            bestAdPos = c.Pos;
                            bestAdPosXZ = c.PosXZ;
                            bestAdInterceptRange = c.AdInterceptRange;
                        }
                    }
                }
            }

            // 0.22.6 / 0.22.9: prioritize killing enemy Air Defence sitting near the target (<= 5 km) OR along the approach
            // corridor in front of the target. Applies to CAS targets always, and also to buildings/HVTs whenever AD degrades
            // our ground-attack hit certainty (bestAdBlocked) so strikers clear blocking AD instead of feeding munitions into it.
            if (prioritizeBlockingAd && bestUnit != null && bestAdUnit != null && !bestIsAir && !bestIsMissile
                && !ReferenceEquals(bestUnit, bestAdUnit)
                && (!bestIsHvtStatic || bestAdBlocked))
            {
                bool adCoversTargetOrCorridor = Pure.Tactics.AgShotPk.CoversCorridorOrTarget(
                    bestAdPosXZ, Mathf.Max(5000f, bestAdInterceptRange), selfXZ, bestPosXZ, 5000f);
                bool adNearAssigned = assignment != null && assignment.TargetId != 0
                    && XZ.Distance(bestAdPosXZ, assignment.TargetPos) <= 5000.0;
                if (adCoversTargetOrCorridor || adNearAssigned)
                {
                    bestUnit = bestAdUnit;
                    bestStation = bestAdStation;
                    bestRange = bestAdRange;
                    bestIsAssigned = bestAdIsAssigned;
                    bestPos = bestAdPos;
                }
            }

            if (bestUnit != null)
            {
                bot.LastEngagedAt = Time.timeSinceLevelLoad;
            }
            // 0.22.6: do not let vanilla aircraft-threat abandonment drop a Director-assigned Strike/SEAD ground target.
            bool committedStrike = assignment != null
                && (assignment.Role == MissionType.Strike || assignment.Role == MissionType.Sead)
                && !bestIsAir && !bestIsMissile
                && XZ.Distance(new XZ(bestPos.x, bestPos.z), assignment.TargetPos) <= DirectorConfig.TargetRadius.Value * 4f;
            bool chosenOpportunity = opportunity && bestUnit != null && !bestIsAir && !bestIsMissile;
            if (bestUnit != null && !bestIsAssigned && !committedStrike && !chosenOpportunity
                && maxOpportunity * bravery * 2f < 0.35f
                && hq.GetAircraftThreat(bestUnit.persistentID) > maxOpportunity * bravery * 2f
                && bestRange > bestStation.WeaponInfo.targetRequirements.maxRange * 2f)
            {
                bestUnit = null;
                maxOpportunity = 0f;
            }

            if (chosenOpportunity)
            {
                TakeOpportunity(bot, bestUnit, bestStation, bestRange);
            }
            else if (bestUnit == null || !opportunity)
            {
                EndOpportunity(bot, assignment != null ? "assigned" : "none"); // an air target in between does not end it
            }

            if (usableStations == 0)
            {
                outOfAmmo = true;
            }
            result = new CombatAI.TargetSearchResults(bestUnit, bestStation, maxOpportunity, outOfAmmo, waitingForAlliedAttacks);
            return true;
        }

        private static OpportunityInput OpportunityOf(BotState bot, in Candidate c, WeaponInfo wi)
        {
            float range = wi.targetRequirements.maxRange;
            return new OpportunityInput
            {
                Range = c.Range,
                WeaponRange = range,
                IsGun = wi.gun,
                AdRange = c.AdInterceptRange,
                Attackers = OthersOn(bot, c.Id),
                Held = bot.OpportunityTargetId == c.Id,
                Fuel = bot.Aircraft.GetFuelLevel(),
                FuelNeeded = Brain.SeparateMode.FuelFor(bot, OpportunityPolicy.FlightDistance(c.Range, range, BaseDistance(bot.Aircraft.NetworkHQ, c.PosXZ)),
                    bot.Brain.Context.Corner),
                MaxRange = DirectorConfig.OpportunityMaxMeters.Value,
            };
        }

        /// <summary>Other friendly bots going for the unit: on their own, or as their assigned target.</summary>
        private static int OthersOn(BotState bot, uint targetId)
        {
            int n = 0;
            double now = Time.timeSinceLevelLoad;
            IReadOnlyList<BotState> all = BotRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                BotState b = all[i];
                if (ReferenceEquals(b, bot) || b.DeathReported || b.Aircraft == null || b.Aircraft.NetworkHQ != bot.Aircraft.NetworkHQ)
                {
                    continue;
                }
                if ((b.OpportunityTargetId == targetId && b.HasOpportunity(now)) || (b.Assignment != null && b.Assignment.TargetId == targetId))
                {
                    n++;
                }
            }
            return n;
        }

        private static float BaseDistance(FactionHQ hq, XZ from)
        {
            double best = double.MaxValue;
            foreach (Airbase ab in hq.GetAirbases())
            {
                if (ab == null || ab.disabled || ab.center == null)
                {
                    continue;
                }
                GlobalPosition p = ab.center.GlobalPosition();
                best = Math.Min(best, XZ.Distance(from, new XZ(p.x, p.z)));
            }
            return best < double.MaxValue ? (float)best : 20000f;
        }

        private static void TakeOpportunity(BotState bot, Unit target, WeaponStation station, float range)
        {
            uint id = target.persistentID.Id;
            bot.OpportunityAt = Time.timeSinceLevelLoad;
            if (bot.OpportunityTargetId != id)
            {
                bot.OpportunityTargetId = id;
                TraceOpportunity(bot, "take", target, station.WeaponInfo, range);
            }
        }

        private static void EndOpportunity(BotState bot, string why)
        {
            if (bot.OpportunityTargetId == 0)
            {
                return;
            }
            TraceOpportunity(bot, why, null, null, float.NaN);
            bot.OpportunityTargetId = 0;
        }

        private static void TraceOpportunity(BotState bot, string action, Unit target, WeaponInfo wi, float range)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.Opportunity);
            e.A = action;
            e.B = target != null && target.definition != null ? target.definition.unitName : "";
            e.C = wi != null ? wi.name : "";
            e.I0 = bot.OpportunityTargetId;
            e.F0 = range;
            e.F1 = wi != null ? wi.targetRequirements.maxRange : float.NaN;
            e.F2 = bot.Aircraft.GetFuelLevel();
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>A strike / SEAD bot before its push: surface targets are closed to it except air defence it may answer.</summary>
        private static bool OnIngress(Assignment a)
        {
            return a != null && (a.Role == MissionType.Strike || a.Role == MissionType.Sead) && a.Phase != AssignmentPhase.Push;
        }

        private static bool FiredAtUs(BotState bot, uint unitId)
        {
            return bot.ShooterId == unitId && Time.timeSinceLevelLoad - bot.ShooterAt <= OpportunityPolicy.ShooterMemorySeconds;
        }

        /// <summary>On the way in: an air-defence unit that fired at the bot or whose reach covers the way to the next point.</summary>
        private static bool MayAnswer(BotState bot, Assignment a, XZ selfXZ, Unit target, XZ tXZ)
        {
            if (a.Stratobomb || !DirectorConfig.AnswerAirDefence.Value || !IsSurfaceAirDefence(target))
            {
                return false;
            }
            return FiredAtUs(bot, target.persistentID.Id)
                || Pure.Tactics.AgShotPk.CoversCorridorOrTarget(tXZ, SurfaceAdRange(target), selfXZ, a.HasAnchor ? a.Anchor : a.TargetPos, 0f);
        }

        /// <summary>Sums live ammo across all non-nuclear over-horizon cruise missile stations on <paramref name="aircraft"/>.</summary>
        internal static int CountMatchingCruiseAmmo(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.weaponStations == null)
            {
                return 0;
            }
            int total = 0;
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation st = aircraft.weaponStations[i];
                WeaponInfo wi = st != null ? st.WeaponInfo : null;
                if (wi != null && st.Ammo > 0 && wi.missile && wi.overHorizon && !wi.nuclear && !st.Cargo)
                {
                    total += st.Ammo;
                }
            }
            return total;
        }

        /// <summary>0.22.9: evaluates A-G hit certainty against covering and corridor enemy AD from <see cref="Candidates"/>.</summary>
        /// <param name="glideWasted"><see cref="Pure.Tactics.AgShotPk.GlideBombWasted"/> with the guns that reach the target itself.</param>
        private static Pure.Tactics.AgShotPkResult EvaluateAgShotPk(FactionHQ hq, Aircraft aircraft, XZ selfXZ, in Candidate target, WeaponStation station, double now,
            out int effectiveSalvo, out bool glideWasted)
        {
            WeaponInfo wi = station.WeaponInfo;
            WeaponFacts wf = CapabilityReader.Facts(wi, station.Ammo);
            int radarSam = 0;
            int irSam = 0;
            int pointDef = 0;
            int laserAd = 0;
            int gunsAtTarget = 0;
            for (int k = 0; k < Candidates.Count; k++)
            {
                Candidate ad = Candidates[k];
                if (!ad.IsAirDefence || ad.AdInterceptRange <= 0f)
                {
                    continue;
                }
                if (!Pure.Tactics.AgShotPk.CoversCorridorOrTarget(ad.PosXZ, ad.AdInterceptRange, selfXZ, target.PosXZ, 5000f))
                {
                    continue;
                }
                if (ad.HasRadarSam) radarSam++;
                if (ad.HasIrSam) irSam++;
                if (ad.HasPointDef)
                {
                    pointDef++;
                    if (XZ.Distance(ad.PosXZ, target.PosXZ) <= ad.GunRange)
                    {
                        gunsAtTarget++;
                    }
                }
                if (ad.HasLaserAd) laserAd++;
            }
            glideWasted = Pure.Tactics.AgShotPk.GlideBombWasted(wf.GlideBomb, wf.IsSubmunition, wf.UnitMass, gunsAtTarget);
            bool suppressedBySead = false;
            if (radarSam > 0)
            {
                InspectCoveringRadarSams(hq, selfXZ, target.PosXZ, now, out int covRadar, out bool allJammed, out _);
                suppressedBySead = covRadar > 0 && allJammed;
            }
            bool isArad = wf.AntiRadar >= Capability.ArmMinAntiRadar;
            int totalCruise = wf.OverHorizon ? CountMatchingCruiseAmmo(aircraft) : 0;
            int salvoRounds = AmmoRiskPolicy.EstimateAgSalvoRounds(station.Ammo, totalCruise, wf.OverHorizon, isArad, wf.IsSubmunition);
            int activeMissiles = target.Tracking != null ? Math.Max(0, (int)target.Tracking.missileAttacks) : 0;
            effectiveSalvo = salvoRounds + activeMissiles;
            var inp = new Pure.Tactics.AgShotPkInput
            {
                Range = target.Range,
                MaxRange = wi.targetRequirements.maxRange,
                MunitionSpeed = wf.Speed,
                MunitionRcs = wf.MunitionRcs,
                MunitionMass = wf.UnitMass,
                HasMotor = wf.HasMotor,
                GlideBomb = wf.GlideBomb,
                IsGravityBomb = wf.IsGravityBomb,
                IsSubmunition = wf.IsSubmunition,
                IsArad = isArad,
                OverHorizon = wf.OverHorizon,
                Ballistic = wf.Ballistic,
                BallisticDefence = wf.Ballistic && HasBallisticDefence(hq, target.PosXZ),
                Nuclear = wf.Nuclear,
                IsGun = wf.Gun,
                SalvoRounds = salvoRounds,
                TargetMobile = target.IsMobile,
                TargetHardened = target.IsHighValueStatic,
                TargetIsAd = target.IsAirDefence,
                RadarSamCovering = radarSam,
                IrSamCovering = irSam,
                PointDefCovering = pointDef,
                LaserAdCovering = laserAd,
                SuppressedBySead = suppressedBySead,
                ActiveMissilesOnTarget = activeMissiles,
            };
            return Pure.Tactics.AgShotPk.Evaluate(in inp);
        }

        /// <summary>0.22.9: live fire-time A-G hit certainty helper for <c>UseMissilesBdaPatch</c>.</summary>
        internal static Pure.Tactics.AgShotPkResult EvaluateLiveAgShotPk(BotState bot, Aircraft aircraft, Unit target, WeaponStation station, out int effectiveSalvo)
        {
            return EvaluateLiveAgShotPk(aircraft, target, station != null ? station.WeaponInfo : null, station != null ? station.Ammo : 0,
                false, out effectiveSalvo, out _);
        }

        /// <summary>
        /// Most glide bombs worth dropping on <paramref name="target"/> now, given <paramref name="rawAttacks"/> of vanilla
        /// (<see cref="Pure.Tactics.RocketSalvo.CapGlideBombs"/>). Only ground vehicles that are not air defence are capped.
        /// </summary>
        internal static int GlideBombCap(Aircraft aircraft, Unit target, WeaponInfo wi, int rawAttacks)
        {
            if (rawAttacks <= 1 || wi == null || !wi.glideBomb || wi.nuclear || !(target is GroundVehicle) || IsSurfaceAirDefence(target)
                || (BrainConfig.GlideBombSingleShot != null && !BrainConfig.GlideBombSingleShot.Value))
            {
                return rawAttacks;
            }
            Pure.Tactics.AgShotPkResult one = EvaluateLiveAgShotPk(aircraft, target, wi, 1, true, out _, out int closeDefence);
            return Pure.Tactics.RocketSalvo.CapGlideBombs(rawAttacks, false, closeDefence, one.SurviveAd);
        }

        /// <summary>A surface unit with anti-aircraft guns (AeroSentry, Anvil, AFV6 AA, CRAM).</summary>
        internal static bool IsGunAirDefence(Unit unit)
        {
            AdStation[] specs = AirDefenceTypes.Of(unit);
            for (int k = 0; k < specs.Length; k++)
            {
                if (specs[k].Class == ThreatClass.Gun)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>The bot's own glide bomb is on its way to this vehicle and one is enough: wait for its result.</summary>
        private static bool OwnGlideBombIsEnough(BotState bot, Aircraft aircraft, Unit target)
        {
            if (!(target is GroundVehicle))
            {
                return false;
            }
            List<Missile> own = bot.Tactics.OwnMissiles;
            for (int i = 0; i < own.Count; i++)
            {
                Missile m = own[i];
                if (m == null || m.disabled || m.targetID != target.persistentID)
                {
                    continue;
                }
                WeaponInfo wi = m.GetWeaponInfo();
                if (wi != null && wi.glideBomb)
                {
                    return GlideBombCap(aircraft, target, wi, 2) == 1;
                }
            }
            return false;
        }

        /// <param name="singleRound">Rate one round alone: no salvo and no missiles already in flight.</param>
        /// <param name="closeDefence">Point-defence and laser units that cover the target or the way to it.</param>
        private static Pure.Tactics.AgShotPkResult EvaluateLiveAgShotPk(Aircraft aircraft, Unit target, WeaponInfo wi, int ammo,
            bool singleRound, out int effectiveSalvo, out int closeDefence)
        {
            effectiveSalvo = 1;
            closeDefence = 0;
            if (aircraft == null || target == null || wi == null || aircraft.NetworkHQ == null)
            {
                return new Pure.Tactics.AgShotPkResult { Pk = 1f, SurviveAd = 1f, AdBlocked = false };
            }
            FactionHQ hq = aircraft.NetworkHQ;
            GlobalPosition self = aircraft.GlobalPosition();
            GlobalPosition tPos = target.GlobalPosition();
            var selfXZ = new XZ(self.x, self.z);
            var tXZ = new XZ(tPos.x, tPos.z);
            int radarSam = 0;
            int irSam = 0;
            int pointDef = 0;
            int laserAd = 0;
            List<Brain.FactionPicture.Entry<Unit>> known = Brain.FactionPicture.Of(hq).AirDefence;
            for (int i = 0; i < known.Count; i++)
            {
                TrackingInfo info = known[i].Info;
                Unit u = known[i].Unit;
                if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq)
                {
                    continue;
                }
                AdStation[] specs = AirDefenceTypes.Of(u);
                bool hasR = false, hasI = false, hasG = false, hasL = false;
                float adR = 0f;
                for (int k = 0; k < specs.Length; k++)
                {
                    if (specs[k].Class == ThreatClass.SamRadar) { hasR = true; adR = Mathf.Max(adR, specs[k].Range); }
                    else if (specs[k].Class == ThreatClass.SamIr) { hasI = true; adR = Mathf.Max(adR, specs[k].Range); }
                    else if (specs[k].Class == ThreatClass.Gun) { hasG = true; adR = Mathf.Max(adR, Mathf.Max(specs[k].Range, 3500f)); }
                }
                if (u.weaponStations != null)
                {
                    for (int k = 0; k < u.weaponStations.Count; k++)
                    {
                        WeaponInfo lwi = u.weaponStations[k] != null ? u.weaponStations[k].WeaponInfo : null;
                        if (lwi != null && lwi.energy && !lwi.jammer)
                        {
                            hasL = true;
                            adR = Mathf.Max(adR, Mathf.Max(lwi.targetRequirements.maxRange, 6000f));
                            break;
                        }
                    }
                }
                if (adR <= 0f) continue;
                GlobalPosition up = info.GetPosition();
                if (!Pure.Tactics.AgShotPk.CoversCorridorOrTarget(new XZ(up.x, up.z), adR, selfXZ, tXZ, 5000f))
                {
                    continue;
                }
                if (hasR) radarSam++;
                if (hasI) irSam++;
                if (hasG) pointDef++;
                if (hasL) laserAd++;
            }
            closeDefence = pointDef + laserAd;
            WeaponFacts wf = CapabilityReader.Facts(wi, ammo);
            TrackingInfo trk = hq.GetTrackingData(target.persistentID);
            bool suppressed = false;
            if (radarSam > 0)
            {
                InspectCoveringRadarSams(hq, selfXZ, tXZ, Time.timeSinceLevelLoad, out int covRadar, out bool allJammed, out _);
                suppressed = covRadar > 0 && allJammed;
            }
            bool isArad = wf.AntiRadar >= Capability.ArmMinAntiRadar;
            int totalCruise = wf.OverHorizon ? CountMatchingCruiseAmmo(aircraft) : 0;
            int salvoRounds = singleRound ? 1 : AmmoRiskPolicy.EstimateAgSalvoRounds(ammo, totalCruise, wf.OverHorizon, isArad, wf.IsSubmunition);
            int activeMissiles = !singleRound && trk != null ? Math.Max(0, (int)trk.missileAttacks) : 0;
            effectiveSalvo = salvoRounds + activeMissiles;
            var inp = new Pure.Tactics.AgShotPkInput
            {
                Range = FastMath.Distance(self, tPos),
                MaxRange = wi.targetRequirements.maxRange,
                MunitionSpeed = wf.Speed,
                MunitionRcs = wf.MunitionRcs,
                MunitionMass = wf.UnitMass,
                HasMotor = wf.HasMotor,
                GlideBomb = wf.GlideBomb,
                IsGravityBomb = wf.IsGravityBomb,
                IsSubmunition = wf.IsSubmunition,
                IsArad = isArad,
                OverHorizon = wf.OverHorizon,
                Ballistic = wf.Ballistic,
                BallisticDefence = wf.Ballistic && HasBallisticDefence(hq, tXZ),
                Nuclear = wf.Nuclear,
                IsGun = wf.Gun,
                SalvoRounds = salvoRounds,
                TargetMobile = target is GroundVehicle || target is Ship,
                TargetHardened = target is Ship || (target.definition != null && target.definition.typeIdentity.strategic > 0f),
                TargetIsAd = IsSurfaceAirDefence(target),
                RadarSamCovering = radarSam,
                IrSamCovering = irSam,
                PointDefCovering = pointDef,
                LaserAdCovering = laserAd,
                SuppressedBySead = suppressed,
                ActiveMissilesOnTarget = activeMissiles,
            };
            return Pure.Tactics.AgShotPk.Evaluate(in inp);
        }

        /// <summary>
        /// The side knows something at <paramref name="targetXZ"/> that stops ballistic missiles: a long-range radar SAM (Stratolance) in
        /// reach, or an enemy aircraft with a strong laser (Mercator) nearby. The turret is seen like the radome of an AWACS.
        /// </summary>
        internal static bool HasBallisticDefence(FactionHQ hq, XZ targetXZ)
        {
            Brain.FactionPicture picture = Brain.FactionPicture.Of(hq);
            List<Brain.FactionPicture.Entry<Unit>> ground = picture.AirDefence;
            for (int i = 0; i < ground.Count; i++)
            {
                Unit u = ground[i].Unit;
                if (u == null || u.disabled || u.NetworkHQ == null)
                {
                    continue;
                }
                AdStation[] specs = AirDefenceTypes.Of(u);
                for (int k = 0; k < specs.Length; k++)
                {
                    if (specs[k].Class != ThreatClass.SamRadar || specs[k].Range < Pure.Tactics.AgShotPk.BallisticDefenceSamRange)
                    {
                        continue;
                    }
                    GlobalPosition p = ground[i].Info.GetPosition();
                    if (Pure.Tactics.AgShotPk.IsBallisticDefence(specs[k].Range, XZ.Distance(new XZ(p.x, p.z), targetXZ)))
                    {
                        return true;
                    }
                }
            }
            List<Brain.FactionPicture.Entry<Aircraft>> air = picture.Aircraft;
            for (int i = 0; i < air.Count; i++)
            {
                Aircraft a = air[i].Unit;
                if (a == null || a.disabled || a.NetworkHQ == null)
                {
                    continue;
                }
                GlobalPosition p = air[i].Info.GetPosition();
                if (XZ.Distance(new XZ(p.x, p.z), targetXZ) <= Pure.Tactics.AgShotPk.BallisticDefenceLaserRadius
                    && CapabilityReader.Of(a).HasBmdLaser)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Counts tracked enemy surface AD units (Radar/IR SAM, CIWS/SPAAG, Laser) covering <paramref name="targetXZ"/> or the flight corridor from <paramref name="selfXZ"/>.</summary>
        internal static int CountCoveringAd(FactionHQ hq, XZ selfXZ, XZ targetXZ)
        {
            if (hq == null || hq.trackingDatabase == null)
            {
                return 0;
            }
            int count = 0;
            List<Brain.FactionPicture.Entry<Unit>> known = Brain.FactionPicture.Of(hq).AirDefence;
            for (int i = 0; i < known.Count; i++)
            {
                TrackingInfo info = known[i].Info;
                Unit u = known[i].Unit;
                if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq)
                {
                    continue;
                }
                float adR = SurfaceAdRange(u);
                if (adR <= 0f)
                {
                    continue;
                }
                GlobalPosition up = info.GetPosition();
                if (Pure.Tactics.AgShotPk.CoversCorridorOrTarget(new XZ(up.x, up.z), adR, selfXZ, targetXZ, 5000f))
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>
        /// Inspects tracked enemy radar SAMs covering the flight corridor to <paramref name="targetXZ"/> for the
        /// fire-time <see cref="Pure.Tactics.SuppressionGate"/>: counts active radar SAMs, checks whether they are
        /// actively jammed via <see cref="JamCoordinator.IsActivelyJammed"/>, and returns the closest unjammed SAM.
        /// </summary>
        internal static void InspectCoveringRadarSams(FactionHQ hq, XZ selfXZ, XZ targetXZ, double now,
            out int radarSamCount, out bool allJammed, out Unit unjammedSam)
        {
            radarSamCount = 0;
            allJammed = true;
            unjammedSam = null;
            if (hq == null || hq.trackingDatabase == null)
            {
                return;
            }
            double bestDist = double.MaxValue;
            List<Brain.FactionPicture.Entry<Unit>> known = Brain.FactionPicture.Of(hq).AirDefence;
            for (int i = 0; i < known.Count; i++)
            {
                TrackingInfo info = known[i].Info;
                Unit u = known[i].Unit;
                if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq)
                {
                    continue;
                }
                AdStation[] specs = AirDefenceTypes.Of(u);
                float samRange = 0f;
                for (int k = 0; k < specs.Length; k++)
                {
                    if (specs[k].Class == ThreatClass.SamRadar)
                    {
                        samRange = Mathf.Max(samRange, specs[k].Range);
                    }
                }
                if (samRange <= 0f)
                {
                    continue;
                }
                GlobalPosition up = info.GetPosition();
                var uXZ = new XZ(up.x, up.z);
                if (!Pure.Tactics.AgShotPk.CoversCorridorOrTarget(uXZ, samRange, selfXZ, targetXZ, 5000f))
                {
                    continue;
                }
                radarSamCount++;
                if (!JamCoordinator.IsActivelyJammed(hq, u.persistentID.Id, now))
                {
                    allJammed = false;
                    double d = XZ.Distance(uXZ, targetXZ);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        unjammedSam = u;
                    }
                }
            }
        }

        /// <summary>0.22.9: gates surface ordnance (cruise missiles, bombs, AGMs) against airborne aircraft.</summary>
        internal static bool AllowsWeaponOnAircraft(WeaponInfo wi, Aircraft tgtAc)
        {
            if (wi == null || tgtAc == null)
            {
                return true;
            }
            AircraftParameters ap = tgtAc.GetAircraftParameters();
            float maxSpd = ap != null ? ap.maxSpeed : 0f;
            float gLim = ap != null ? ap.aircraftGLimit : 0f;
            bool isHeloOrTilt = false;
            if (tgtAc.pilots != null && tgtAc.pilots.Length > 0 && tgtAc.pilots[0] != null)
            {
                Pilot.PilotType pt = tgtAc.pilots[0].pilotType;
                isHeloOrTilt = pt == Pilot.PilotType.Helo || pt == Pilot.PilotType.Tiltwing;
            }
            return Pure.Tactics.AgVsAirPolicy.AllowSurfaceWeaponOnAircraft(
                wi.overHorizon,
                wi.bomb && !wi.glideBomb,
                wi.glideBomb,
                wi.effectiveness.antiAir,
                wi.effectiveness.antiSurface,
                wi.gun,
                wi.energy,
                wi.jammer,
                tgtAc.radarAlt,
                tgtAc.speed,
                maxSpd,
                gLim,
                isHeloOrTilt);
        }

        /// <summary>0.22.6: true for ground air-defence vehicles/installations (Anvil, AeroSentry, IR/Radar SAMs, Search Radars).</summary>
        private static bool IsSurfaceAirDefence(Unit unit)
        {
            if (unit == null || unit is Aircraft || unit is Missile || unit is Ship)
            {
                return false;
            }
            if (AirDefenceTypes.Of(unit).Length > 0)
            {
                return true;
            }
            UnitDefinition def = unit.definition;
            return def != null && (def.roleIdentity.antiAir >= 0.35f || def.typeIdentity.radar > 0f);
        }

        /// <summary>Reach of a surface unit's own air defence (missiles, guns, laser), m; 0 = none.</summary>
        internal static float SurfaceAdRange(Unit unit)
        {
            if (unit == null)
            {
                return 0f;
            }
            float range = 0f;
            AdStation[] specs = AirDefenceTypes.Of(unit);
            for (int k = 0; k < specs.Length; k++)
            {
                if (specs[k].Class == ThreatClass.Gun)
                {
                    range = Mathf.Max(range, Mathf.Max(specs[k].Range, 3500f));
                }
                else
                {
                    range = Mathf.Max(range, specs[k].Range);
                }
            }
            if (unit.weaponStations != null)
            {
                for (int k = 0; k < unit.weaponStations.Count; k++)
                {
                    WeaponInfo lwi = unit.weaponStations[k] != null ? unit.weaponStations[k].WeaponInfo : null;
                    if (lwi != null && lwi.energy && !lwi.jammer)
                    {
                        range = Mathf.Max(range, Mathf.Max(lwi.targetRequirements.maxRange, 6000f));
                        break;
                    }
                }
            }
            return range;
        }

        /// <summary>
        /// Validates whether vanilla's currently retained <c>currentTarget</c> is still permitted for <paramref name="bot"/>
        /// under its current Director assignment, phase, RTB state, and SAM cover rules. Used on <c>BrainMode -&gt; Delegate</c>
        /// exits (e.g. after <c>MissileDefeat</c>) and assignment changes so vanilla never stays stuck attacking a stale/wrong target.
        /// </summary>
        internal static bool IsTargetStillAllowed(BotState bot, Unit target)
        {
            if (bot == null || bot.Aircraft == null || target == null || target.disabled || bot.Brain.ShouldRtb)
            {
                return false;
            }
            FactionHQ hq = bot.Aircraft.NetworkHQ;
            if (hq == null || target.NetworkHQ == null || target.NetworkHQ == hq)
            {
                return false;
            }
            GlobalPosition self = bot.Aircraft.GlobalPosition();
            GlobalPosition pos = target.GlobalPosition();
            var selfXZ = new XZ(self.x, self.z);
            bool isAwacs = AircraftSubClassifier.IsAwacs(bot.SubClass) || AI.Tactics.PilotProfile.Loadout(bot).IsAwacs;
            Assignment assignment = DirectorConfig.On ? bot.Assignment : null;
            bool pureAwacs = isAwacs && (assignment == null || assignment.Role == MissionType.Awacs);
            Capability selfCap = CapabilityReader.Of(bot.Aircraft);
            bool pureEw = bot.SubClass == AircraftSubClass.EwSoj
                || (!isAwacs && selfCap.Jammer && selfCap.AgStores == 0 && selfCap.ArmStores == 0 && selfCap.AaRange <= 15000f);
            bool supportGated = pureAwacs || pureEw
                || (assignment != null && (assignment.Role == MissionType.Awacs || assignment.Role == MissionType.Soj));
            if (target is Missile)
            {
                return !supportGated || FastMath.Distance(pos, self) <= 12000f;
            }
            bool isAir = target is Aircraft;
            if (pureAwacs && (!isAir || FastMath.Distance(pos, self) > 12000f))
            {
                return false;
            }
            if (assignment != null && assignment.Role == MissionType.Soj
                && BrainConfig.On && BrainConfig.AuxJammingPods != null && BrainConfig.AuxJammingPods.Value
                && (!isAir || FastMath.Distance(pos, self) > DirectorConfig.SelfDefenceRadius.Value))
            {
                return false;
            }
            RiskGrid grid = RiskConfig.On ? RiskMap.GridOf(hq) : null;
            return AllowsUnit(bot, grid, assignment, selfXZ, target, pos, isAir);
        }

        private static bool AllowsUnit(BotState bot, RiskGrid grid, Assignment a, XZ selfXZ, Unit target, GlobalPosition pos, bool isAir)
        {
            var tXZ = new XZ(pos.x, pos.z);
            double dist = XZ.Distance(selfXZ, tXZ);

            bool awacsHuntTarget = a != null && a.AwacsHunt && a.TargetId == target.persistentID.Id
                && bot.Aircraft != null && CapabilityReader.Of(bot.Aircraft).LongAaStores > 0;
            if (!awacsHuntTarget && grid != null && isAir && dist > SamCoverMinRange && SamCover.Hot(bot, grid, pos, target.radarAlt, out _))
            {
                return false;
            }
            if (isAir && !Brain.FightWorthGate.Allows(bot, target, (float)dist, Time.timeSinceLevelLoad))
            {
                return false;
            }
            if (a == null)
            {
                return true;
            }

            switch (a.Role)
            {
                case MissionType.Cap:
                    if (!isAir)
                    {
                        return false;
                    }
                    if (dist <= DirectorConfig.SelfDefenceRadius.Value)
                    {
                        return true;
                    }
                    float capR = a.EngageRadius > 0f ? a.EngageRadius : DirectorConfig.CapRadius.Value;
                    if (a.HasAnchor && XZ.Distance(tXZ, a.Anchor) > capR)
                    {
                        return false;
                    }
                    return grid == null || !RiskRoutes.CorridorHot(bot, grid, selfXZ, tXZ, target.radarAlt);

                case MissionType.Escort:
                    if (!isAir)
                    {
                        return false;
                    }
                    if (a.Phase == AssignmentPhase.Ingress)
                    {
                        // 0.22.9: while still en route to Rendezvous to join Lead, only engage close self-defence threats
                        // or bandits directly threatening Lead (<= 20 km) so Escort does not wander 30 km off-course before forming up.
                        if (dist <= DirectorConfig.SelfDefenceRadius.Value)
                        {
                            return true;
                        }
                        if (a.LeadId != 0)
                        {
                            BotState lb = BotRegistry.FindById(a.LeadId);
                            if (lb != null && lb.Aircraft != null && !lb.DeathReported)
                            {
                                GlobalPosition lp = lb.Aircraft.GlobalPosition();
                                if (XZ.Distance(tXZ, new XZ(lp.x, lp.z)) <= 20000.0)
                                {
                                    return true;
                                }
                            }
                        }
                        return false;
                    }
                    return !a.HasAnchor
                        || XZ.Distance(tXZ, a.Anchor) <= DirectorConfig.EscortTether.Value
                        || dist <= DirectorConfig.SelfDefenceRadius.Value;

                case MissionType.Strike:
                    if (!isAir && OnIngress(a))
                    {
                        return MayAnswer(bot, a, selfXZ, target, tXZ);
                    }
                    if (!isAir && a.FireTargetId != 0 && target.persistentID.Id == a.FireTargetId)
                    {
                        return true;
                    }
                    if (!isAir && a.TargetId != 0 && target.persistentID.Id != a.TargetId)
                    {
                        float spread = Mathf.Max(a.TargetRadius, DirectorConfig.TargetRadius.Value);
                        bool isAd = IsSurfaceAirDefence(target);
                        float adRange = isAd ? SurfaceAdRange(target) : 0f;
                        if (!Pure.Tactics.AgShotPk.AllowStrikeSurfaceTarget(
                            a.TargetId, a.TargetPos, spread, selfXZ, target.persistentID.Id, tXZ, isAd, adRange))
                        {
                            return false;
                        }
                    }
                    return !isAir || AllowAgSortieAirTarget(bot, grid, a, target, (float)dist);

                case MissionType.Sead:
                    if (!isAir && OnIngress(a))
                    {
                        return MayAnswer(bot, a, selfXZ, target, tXZ);
                    }
                    if (!isAir && a.FireTargetId != 0 && target.persistentID.Id == a.FireTargetId)
                    {
                        return true;
                    }
                    if (!isAir && a.TargetId != 0 && target.persistentID.Id != a.TargetId
                        && XZ.Distance(tXZ, a.TargetPos) > DirectorConfig.TargetRadius.Value * 4f)
                    {
                        return false;
                    }
                    return !isAir || AllowAgSortieAirTarget(bot, grid, a, target, (float)dist);

                case MissionType.Soj:
                case MissionType.Awacs:
                    // Surface emitters stay eligible for jamming pods (enforced per-station in AllowsStation).
                    return true;

                default:
                    return true;
            }
        }

        private static bool AllowsStation(bool isAwacs, Assignment a, bool isJammer, bool isEnergy, bool isAir, float range)
        {
            if (isJammer && BrainConfig.On && BrainConfig.AuxJammingPods != null && BrainConfig.AuxJammingPods.Value)
            {
                // Unified EW control: AuxSystems manages offensive jamming pods across all flight modes including Delegate,
                // so vanilla FlyToTarget / UseJammer never yanks AWACS, SOJ, or Alkyon/Medusa off their safe orbit/corridor.
                return false;
            }
            if (isEnergy && BrainConfig.On && BrainConfig.AuxPointDefense != null && BrainConfig.AuxPointDefense.Value)
            {
                // AuxSystems manages point-defense lasers (including C-75 Mercator turret & Medusa nose laser);
                // prevent vanilla AIPilotCombatModes.UseEnergyWeapon from competing on the same station.
                return false;
            }
            if (isAwacs)
            {
                // 0.22.5: parallel AuxSystems handles jamming pods & lasers; never let vanilla FlyingToTarget drag AWACS off orbit for a
                // 50 km jammer or laser target. Only self-defence A-A missiles against an air target inside 12 km.
                return isAir && range <= 12000f && !isJammer && !isEnergy;
            }
            if (a == null)
            {
                return true;
            }
            switch (a.Role)
            {
                case MissionType.Soj:
                    return isJammer || (isAir && range <= DirectorConfig.SelfDefenceRadius.Value);
                case MissionType.Awacs:
                    return isAir && range <= 12000f && !isJammer && !isEnergy;
                default:
                    return true;
            }
        }

        private static bool AllowAgSortieAirTarget(BotState bot, RiskGrid grid, Assignment a, Unit target, float dist)
        {
            float selfDef = DirectorConfig.SelfDefenceRadius != null ? DirectorConfig.SelfDefenceRadius.Value : 15000f;
            if (dist > selfDef)
            {
                return false;
            }
            if (!(target is Aircraft tgtAc))
            {
                return true;
            }
            bool hasPrimaryAg = bot.Scorecard.AgLast > 0;
            if (!hasPrimaryAg)
            {
                return true;
            }
            bool targetIsHelo = IsHeloOrTiltwing(tgtAc);
            int ci = bot.Brain.FindContact(tgtAc.persistentID.Id);
            bool locked = ci >= 0 && bot.Brain.Contacts[ci].Locked;
            Vector3 toMe = bot.Aircraft.GlobalPosition() - tgtAc.GlobalPosition();
            float hisAta = toMe.sqrMagnitude > 1f ? Vector3.Angle(tgtAc.transform.forward, toMe) : 180f;
            float localRisk = bot.HasLastSample ? bot.LastSample.LocalRisk : float.NaN;
            bool samHot = grid != null && Risk.SamCover.Hot(bot, bot.Aircraft.NetworkHQ, tgtAc, out _);

            var inp = new Pure.Brain.SelfDefenceInput
            {
                IsAgMission = true,
                HasPrimaryAg = true,
                HasAaMissile = bot.Scorecard.AaLast > 0,
                Range = dist,
                SelfDefRadius = selfDef,
                HisAtaDeg = hisAta,
                HisSpeedMps = tgtAc.speed,
                TargetIsHelo = targetIsHelo,
                BanditLockedUs = locked,
                LocalRisk = localRisk,
                Alr = RiskRoutes.AlrOf(bot),
                TargetInSamCover = samHot,
            };
            return Pure.Brain.SelfDefencePolicy.AllowAirEngagement(in inp, isWvr: dist <= 8000f);
        }

        internal static bool IsHeloOrTiltwing(Aircraft ac)
        {
            if (ac == null || ac.pilots == null || ac.pilots.Length == 0 || ac.pilots[0] == null)
            {
                return false;
            }
            Pilot.PilotType pt = ac.pilots[0].pilotType;
            return pt == Pilot.PilotType.Helo || pt == Pilot.PilotType.Tiltwing;
        }

        private static bool RequestJamForCoveringRadarSam(FactionHQ hq, uint botId, XZ selfXZ, XZ targetXZ)
        {
            Unit bestSam = null;
            double bestDist = double.MaxValue;
            for (int k = 0; k < Candidates.Count; k++)
            {
                Candidate ad = Candidates[k];
                if (!ad.HasRadarSam || ad.Unit == null || ad.Unit.disabled)
                {
                    continue;
                }
                if (!Pure.Tactics.AgShotPk.CoversCorridorOrTarget(ad.PosXZ, Mathf.Max(5000f, ad.AdInterceptRange), selfXZ, targetXZ, 5000f))
                {
                    continue;
                }
                double d = XZ.Distance(ad.PosXZ, targetXZ);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestSam = ad.Unit;
                }
            }
            if (bestSam == null)
            {
                return false;
            }
            JamCoordinator.RequestJam(hq, bestSam, JamRequestReason.StrikeBlocked, botId, priority: 75f, ttlSeconds: 25f);
            return true;
        }

        private static bool CanInterceptTbm(BotState bot, Assignment a)
        {
            if (bot == null || bot.Aircraft == null)
            {
                return false;
            }
            if (a != null && a.Role == MissionType.Intercept && a.TargetId != 0)
            {
                return true;
            }
            if (BrainConfig.TbmInterceptEnabled == null || !BrainConfig.TbmInterceptEnabled.Value)
            {
                return false;
            }
            float minSkill = BrainConfig.TbmInterceptMinSkill != null
                ? BrainConfig.TbmInterceptMinSkill.Value
                : Pure.Brain.MissileIntercept.DefaultMinSkill;
            if (bot.Tactics.Skill < minSkill)
            {
                return false;
            }
            if (a != null && (a.Role == MissionType.Strike || a.Role == MissionType.Sead
                || a.Role == MissionType.Soj || a.Role == MissionType.Awacs))
            {
                return false;
            }
            return !AI.Tactics.PilotProfile.Loadout(bot).IsAwacs;
        }

        /// <summary>
        /// Aircraft on strike, SEAD and support tasks never turn to a missile (the brain lets a striker shoot at one in passing); one that waits
        /// for a salvo turns to a missile within its reach.
        /// </summary>
        private static bool MayTurnToMissile(BotState bot, Assignment a, Missile m, float range)
        {
            if (a == null)
            {
                return true;
            }
            if (a.Role == MissionType.Strike || a.Role == MissionType.Sead || a.Role == MissionType.Soj || a.Role == MissionType.Awacs)
            {
                return false;
            }
            return !a.SalvoDefence || MissileInReach(bot, m, range);
        }

        /// <summary><see cref="Pure.Brain.MissileIntercept.InReach"/> with the best A-A missile on board.</summary>
        internal static bool MissileInReach(BotState bot, Missile m, float range)
        {
            Aircraft aircraft = bot.Aircraft;
            AI.Brain.AirLoadout own = AI.Brain.AirLoadouts.Get(aircraft, Time.timeSinceLevelLoad);
            Vector3 to = m.transform.position - aircraft.transform.position;
            Vector3 vel = (aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero) - (m.rb != null ? m.rb.linearVelocity : Vector3.zero);
            float closure = Vector3.Dot(vel, to.normalized);
            return Pure.Brain.MissileIntercept.InReach(range, Pure.Brain.Ranges.Rdyn(own.BestRange, closure, own.BestSpeed),
                ReferenceEquals(bot.Brain.Target, m));
        }

        internal static bool IsInterceptableTbm(Missile m, bool includeNuclearCruise)
        {
            if (m == null || m.disabled)
            {
                return false;
            }
            WeaponInfo wi = m.GetWeaponInfo();
            if (wi == null || wi.targetRequirements.minRadar > 0f || CapabilityReader.IsReconUtility(wi))
            {
                return false;
            }
            bool isAntiAir = wi.effectiveness.antiAir > 0f && wi.effectiveness.antiAir >= wi.effectiveness.antiSurface;
            float effectiveSpeed = Mathf.Max(m.speed, wi.GetMaxSpeed());
            return Pure.Brain.MissileIntercept.IsInterceptableMissile(
                wi.weaponName,
                wi.shortName,
                wi.missile,
                wi.overHorizon,
                wi.strategic,
                wi.nuclear,
                wi.targetRequirements.maxRange,
                includeNuclearCruise,
                effectiveSpeed,
                isAntiAir);
        }

        internal static bool IsStrategicTbm(Missile m)
        {
            if (m == null || m.disabled)
            {
                return false;
            }
            WeaponInfo wi = m.GetWeaponInfo();
            if (wi == null)
            {
                return false;
            }
            return Pure.Brain.MissileIntercept.IsStrategicMissile(
                wi.weaponName,
                wi.shortName,
                wi.missile,
                wi.strategic,
                wi.nuclear);
        }
    }
}

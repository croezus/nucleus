using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Collections;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Nucleus.AI.Director
{
    internal static partial class SortieFactory
    {
        internal static bool IsPlane(AircraftDefinition def) => Classify(def) == AirframeClass.Plane;

        internal static bool IsTransportCapable(AircraftDefinition def)
        {
            AirframeClass cls = Classify(def);
            return cls == AirframeClass.TransportHelo || cls == AirframeClass.DualRoleHelo;
        }

        internal static bool IsTransportPlane(AircraftDefinition def)
        {
            AirframeClass cls = Classify(def);
            return cls == AirframeClass.TransportPlane || cls == AirframeClass.DualRolePlane;
        }

        internal static bool IsCombatant(AircraftDefinition def)
        {
            AirframeClass cls = Classify(def);
            if (cls == AirframeClass.Plane || cls == AirframeClass.DualRolePlane)
            {
                return true;
            }
            bool helosOn = DirectorConfig.CombatHelosInDirector != null && DirectorConfig.CombatHelosInDirector.Value;
            if (cls == AirframeClass.CombatHelo)
            {
                return helosOn;
            }
            if (cls == AirframeClass.DualRoleHelo)
            {
                return helosOn && DirectorConfig.AllowGunshipCas != null && DirectorConfig.AllowGunshipCas.Value;
            }
            return false;
        }

        private static bool CanOfferDualRoleCas(FactionHQ hq)
        {
            int maxGunships = DirectorConfig.MaxGunshipCas != null ? DirectorConfig.MaxGunshipCas.Value : 2;
            if (maxGunships <= 0)
            {
                return false;
            }
            bool hasCasStrike = false;
            for (int d = 0; d < Work.Count; d++)
            {
                SortieDemand wd = Work[d];
                if (wd.Role != MissionType.Strike || wd.Stratobomb)
                {
                    continue;
                }
                if (DirectorConfig.GunshipRequireAirSuperiority != null && DirectorConfig.GunshipRequireAirSuperiority.Value)
                {
                    // Bolder air-superiority gate: allow gunship CAS unless enemy fighters outnumber friendly air in the sector (> 1 and > friendly).
                    int enemyAir = FactionDirector.EnemyAirNear(hq, wd.Target, DirectorConfig.EscortThreatRadius.Value);
                    int friendlyAir = CountFriendlyAirNear(hq, wd.Target, DirectorConfig.EscortThreatRadius.Value);
                    if (enemyAir > 1 && enemyAir > friendlyAir)
                    {
                        continue;
                    }
                }
                hasCasStrike = true;
                break;
            }
            if (!hasCasStrike)
            {
                return false;
            }
            int activeGunships = 0;
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState b = bots[i];
                if (b != null && b.IsCombatHelo && !b.DeathReported && b.Aircraft != null
                    && b.Aircraft.NetworkHQ == hq && Classify(b.Aircraft.definition) == AirframeClass.DualRoleHelo)
                {
                    activeGunships++;
                }
            }
            return activeGunships < maxGunships;
        }

        /// <summary>
        /// 0.35: caps active pure combat helicopters (e.g. SAH-46 Chicane) at 25% of AI limit (or <c>Director.MaxCombatHelos</c>)
        /// while fixed-wing combat planes are still stocked above reserve; relaxes automatically when zero planes are stocked.
        /// </summary>
        private static bool CanOfferCombatHelo(FactionHQ hq)
        {
            if (hq == null)
            {
                return false;
            }
            FreeSlots(hq, out float limit);
            int configured = DirectorConfig.MaxCombatHelos != null ? DirectorConfig.MaxCombatHelos.Value : 0;
            bool anyPlane = AnyFixedWingCombatantStocked(hq);
            int cap = Pure.Brain.HeloTactics.CombatHeloCap(limit, configured, anyPlane);
            if (cap == int.MaxValue)
            {
                return true;
            }
            return ActiveCombatHelos(hq) < cap;
        }

        internal static bool IsAttackHelo(AircraftDefinition def) => Classify(def) == AirframeClass.CombatHelo;

        /// <summary>Pure combat helicopters of the faction that fly or are about to appear.</summary>
        private static int ActiveCombatHelos(FactionHQ hq)
        {
            int active = 0;
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState b = bots[i];
                if (b != null && b.IsCombatHelo && !b.DeathReported && b.Aircraft != null
                    && b.Aircraft.NetworkHQ == hq && IsAttackHelo(b.Aircraft.definition))
                {
                    active++;
                }
            }
            for (int i = 0; i < PendingList.Count; i++)
            {
                if (PendingList[i].AttackHelo && PendingList[i].AircraftId == 0 && PendingList[i].Hq == hq)
                {
                    active++;
                }
            }
            return active;
        }

        private static bool AnyFixedWingCombatantStocked(FactionHQ hq)
        {
            if (hq == null || Encyclopedia.i == null || Encyclopedia.i.aircraft == null)
            {
                return false;
            }
            int reserve = SortieGates.Reserve(hq.reserveAirframes, hq.factionPlayers.Count, hq.extraReservesPerPlayer);
            bool respect = DirectorConfig.RespectRestrictions.Value;
            List<AircraftDefinition> types = Encyclopedia.i.aircraft;
            for (int i = 0; i < types.Count; i++)
            {
                AircraftDefinition d = types[i];
                if (d == null || Classify(d) != AirframeClass.Plane)
                {
                    continue;
                }
                if (respect && hq.restrictedAircraft.Contains(d.jsonKey))
                {
                    continue;
                }
                if (hq.AircraftSupply.TryGetValue(d, out FactionHQ.RuntimeSupply sup) && SortieGates.HasStock(sup.Count, reserve))
                {
                    return true;
                }
            }
            return false;
        }

        private static int CountFriendlyAirNear(FactionHQ hq, XZ point, float radius)
        {
            int n = 0;
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState b = bots[i];
                if (b == null || b.DeathReported || !b.IsPlane || b.Aircraft == null || b.Aircraft.NetworkHQ != hq)
                {
                    continue;
                }
                GlobalPosition p = b.Aircraft.GlobalPosition();
                if (XZ.Distance(new XZ(p.x, p.z), point) <= radius)
                {
                    n++;
                }
            }
            return n;
        }

        internal static AirframeClass Classify(AircraftDefinition def)
        {
            if (def == null)
            {
                return AirframeClass.Other;
            }
            if (ClassCache.TryGetValue(def, out AirframeClass cached))
            {
                return cached;
            }
            // The flying pilot is Aircraft.pilots[0] (IL: the player / AI state is switched on it).
            Aircraft prefab = def.unitPrefab != null ? def.unitPrefab.GetComponent<Aircraft>() : null;
            Pilot pilot = prefab != null && prefab.pilots != null && prefab.pilots.Length > 0 && prefab.pilots[0] != null ? prefab.pilots[0]
                : def.unitPrefab != null ? def.unitPrefab.GetComponentInChildren<Pilot>(true) : null;
            AirframeClass cls = AirframeClass.Other;
            if (pilot != null)
            {
                if (pilot.pilotType == Pilot.PilotType.Plane)
                {
                    if (!CanCarryTransportCargo(def, prefab))
                    {
                        cls = AirframeClass.Plane;
                    }
                    else if (HasAwacsOrSupportArmament(prefab))
                    {
                        cls = AirframeClass.DualRolePlane;
                    }
                    else
                    {
                        cls = HasGunshipCasArmament(prefab) ? AirframeClass.Plane : AirframeClass.TransportPlane;
                    }
                }
                else if (pilot.pilotType == Pilot.PilotType.Helo || pilot.pilotType == Pilot.PilotType.Tiltwing)
                {
                    bool canTransport = CanCarryTransportCargo(def, prefab);
                    if (!canTransport)
                    {
                        cls = AirframeClass.CombatHelo;
                    }
                    else
                    {
                        cls = HasGunshipCasArmament(prefab) ? AirframeClass.DualRoleHelo : AirframeClass.TransportHelo;
                    }
                }
            }
            ClassCache[def] = cls;
            return cls;
        }

        private static bool HasAwacsOrSupportArmament(Aircraft prefab)
        {
            WeaponManager wm = prefab != null ? prefab.weaponManager : null;
            if (wm == null || wm.hardpointSets == null)
            {
                return false;
            }
            for (int i = 0; i < wm.hardpointSets.Length; i++)
            {
                List<WeaponMount> opts = wm.hardpointSets[i].weaponOptions;
                if (opts == null) continue;
                for (int k = 0; k < opts.Count; k++)
                {
                    WeaponMount m = opts[k];
                    if (m == null) continue;
                    if (m.radar || (m.info != null && (m.info.jammer || m.info.energy)))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool HasGunshipCasArmament(Aircraft prefab)
        {
            WeaponManager wm = prefab != null ? prefab.weaponManager : null;
            if (wm == null || wm.hardpointSets == null)
            {
                return false;
            }
            int maxAg = 0;
            bool hasGunshipCannon = false;
            for (int i = 0; i < wm.hardpointSets.Length; i++)
            {
                HardpointSet set = wm.hardpointSets[i];
                if (set == null || set.weaponOptions == null)
                {
                    continue;
                }
                int bestSetAg = 0;
                int count = Math.Max(1, set.hardpoints != null ? set.hardpoints.Count : 1);
                for (int k = 0; k < set.weaponOptions.Count; k++)
                {
                    WeaponMount m = set.weaponOptions[k];
                    if (m == null || m.info == null || m.Cargo || m.Troops || m.slingloadHook || m.info.nuclear)
                    {
                        continue;
                    }
                    WeaponFacts wf = CapabilityReader.Facts(m.info, m.ammo * count);
                    var cap = default(Capability);
                    cap.Add(in wf);
                    if (cap.GunshipCannonRange >= 5000f)
                    {
                        hasGunshipCannon = true;
                    }
                    if (cap.AgStores > bestSetAg)
                    {
                        bestSetAg = cap.AgStores;
                    }
                }
                maxAg += bestSetAg;
            }
            return hasGunshipCannon || maxAg >= 8;
        }

        private static bool CanCarryTransportCargo(AircraftDefinition def, Aircraft prefab)
        {
            WeaponManager wm = prefab != null ? prefab.weaponManager : null;
            if (wm != null && wm.hardpointSets != null)
            {
                for (int i = 0; i < wm.hardpointSets.Length; i++)
                {
                    HardpointSet set = wm.hardpointSets[i];
                    if (set == null || set.weaponOptions == null)
                    {
                        continue;
                    }
                    for (int k = 0; k < set.weaponOptions.Count; k++)
                    {
                        WeaponMount m = set.weaponOptions[k];
                        if (m != null && (m.Cargo || m.Troops || m.slingloadHook
                            || (m.info != null && (m.info.cargo || m.info.troops || m.info.sling))))
                        {
                            return true;
                        }
                    }
                }
            }
            AircraftParameters ap = def.aircraftParameters;
            if (ap != null && ap.StandardLoadouts != null)
            {
                for (int i = 0; i < ap.StandardLoadouts.Length; i++)
                {
                    StandardLoadout sl = ap.StandardLoadouts[i];
                    if (sl != null && !sl.disabled && HasCargoOrTroops(sl.loadout))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsAirbaseUndetected(FactionHQ hq, Airbase ab, float cleanRcs)
        {
            if (hq == null || ab == null)
            {
                return true;
            }
            XZ pos = AirbasePos(ab);
            float avoidAwacs = DirectorConfig.StratobombAwacsAvoidRadius != null ? DirectorConfig.StratobombAwacsAvoidRadius.Value : 32000f;
            if (FactionDirector.AnyEnemyAwacsNear(hq, pos, avoidAwacs))
            {
                return false;
            }
            AI.Risk.RiskMap.FactionMap fm = RiskConfig.On ? AI.Risk.RiskMap.MapOf(hq) : null;
            if (fm == null || (fm.SurfaceRadars.Count == 0 && fm.AirRadars.Count == 0))
            {
                return true;
            }
            float rcs = cleanRcs > 0.0005f ? cleanRcs : 0.0015f;
            float groundY = AI.Terrain.TerrainMap.Grid != null ? AI.Terrain.TerrainMap.Grid.SampleHeight(pos.X, pos.Z) : 0f;
            float detLow = ThreatModel.Union(
                RadarDetection.NetworkDetection(fm.SurfaceRadars, pos.X, groundY + 600f, pos.Z, 600f, rcs, 9f, AI.Terrain.TerrainMap.Grid),
                RadarDetection.NetworkDetection(fm.AirRadars, pos.X, groundY + 600f, pos.Z, 600f, rcs, 9f, AI.Terrain.TerrainMap.Grid));
            float detClimb = ThreatModel.Union(
                RadarDetection.NetworkDetection(fm.SurfaceRadars, pos.X, groundY + 3500f, pos.Z, 3500f, rcs, 9f, AI.Terrain.TerrainMap.Grid),
                RadarDetection.NetworkDetection(fm.AirRadars, pos.X, groundY + 3500f, pos.Z, 3500f, rcs, 9f, AI.Terrain.TerrainMap.Grid));
            return detLow < 0.25f && detClimb < 0.45f;
        }

        private static XZ AirbasePos(Airbase ab)
        {
            GlobalPosition p = ab.center != null ? ab.center.GlobalPosition() : ab.transform.GlobalPosition();
            return new XZ(p.x, p.z);
        }

        private static string AirbaseName(Airbase ab)
        {
            return ab.SavedAirbase != null && !string.IsNullOrEmpty(ab.SavedAirbase.UniqueName) ? ab.SavedAirbase.UniqueName : ab.name;
        }

        internal static string FactionName(FactionHQ hq)
        {
            return hq != null && hq.faction != null ? hq.faction.factionName : "none";
        }

        /// <summary>
        /// Phase 11 pools: the AI limit split into defence / offence / flex by posture and unmet demand; a demand whose pool (and the
        /// flex slots backing it) is full is dropped from this tick's work. False when nothing is left.
        /// </summary>
        private static bool GatePools(FactionHQ hq, FactionDirector.DirectorState s, float limit, string posture, double now)
        {
            if (limit <= RolePools.SmallLimit)
            {
                // 0.22.1: on small AI limits (3-6), still prevent CAP/Intercept from consuming 100% of slots when Strike/SEAD/AWACS are waiting.
                bool hasOffenceOrSupport = false;
                for (int i = 0; i < Work.Count; i++)
                {
                    Pool p = PoolOf(Work[i]);
                    if (p == Pool.Offence || Work[i].Role == MissionType.Awacs)
                    {
                        hasOffenceOrSupport = true;
                        break;
                    }
                }
                if (hasOffenceOrSupport)
                {
                    CountPools(hq, limit, out int defUsed, out _, out _);
                    if (RolePools.SmallLimitDefenceFull(limit, defUsed, othersWaiting: true))
                    {
                        for (int i = Work.Count - 1; i >= 0; i--)
                        {
                            if (PoolOf(Work[i]) == Pool.Defence)
                            {
                                Work.RemoveAt(i);
                            }
                        }
                    }
                }
                return Work.Count > 0;
            }
            float defUrgency = 0f;
            float offUrgency = 0f;
            for (int i = 0; i < Work.Count; i++)
            {
                Pool p = PoolOf(Work[i]);
                if (p == Pool.Defence)
                {
                    defUrgency = Math.Max(defUrgency, Work[i].Priority);
                }
                else if (p == Pool.Offence)
                {
                    offUrgency = Math.Max(offUrgency, Work[i].Priority);
                }
            }
            CountPools(hq, limit, out int inDef, out int inOff, out int inFlex);
            int defWaiting = 0;
            int offWaiting = 0;
            for (int i = 0; i < Work.Count; i++)
            {
                Pool p = PoolOf(Work[i]);
                if (p == Pool.Defence)
                {
                    defWaiting += Work[i].Count;
                }
                else if (p == Pool.Offence)
                {
                    offWaiting += Work[i].Count;
                }
            }
            PoolTuning t = DirectorConfig.PoolTuning;
            float playerShift = PlayerComplementPolicy.PoolDefenceShift(
                PlayerMissionObserver.SnapshotOf(hq).Summary,
                DirectorConfig.PlayerComplementTuning);
            EconomyContext eco = DirectorEconomy.GetCachedContext(hq);
            float econShift = EconomyRiskPolicy.PoolDefenceShift(in eco);
            float totalDefenceShift = Math.Min(0.35f, playerShift + econShift);
            PoolCaps caps = RolePools.Split(limit, posture, defUrgency, offUrgency, in t, totalDefenceShift);
            if (!LastCaps.TryGetValue(hq, out PoolCaps last) || last.Defence != caps.Defence || last.Offence != caps.Offence
                || last.Flex != caps.Flex || last.FlexTo != caps.FlexTo)
            {
                LastCaps[hq] = caps;
                TracePools(s.Name, "split", posture, limit, 0, in caps, inDef, inOff, inFlex);
            }
            for (int i = Work.Count - 1; i >= 0; i--)
            {
                if (Work[i].NeedBmdLaser || RolePools.HasRoom(in caps, PoolOf(Work[i]), inDef, inOff, inFlex, defWaiting, offWaiting))
                {
                    continue;
                }
                if (!LastFullTrace.TryGetValue(hq, out double at) || now - at >= VanillaTraceSeconds)
                {
                    LastFullTrace[hq] = now;
                    TracePools(s.Name, "full", MissionTypes.Name(Work[i].Role), limit, Work[i].RequestId, in caps, inDef, inOff, inFlex);
                    RecordDecision(hq, s, DecisionTone.Warn, Work[i].RequestId, Work[i].Role, "POOL FULL",
                        PoolOf(Work[i]) + " pool full (Def " + inDef + "/" + caps.Defence
                        + ", Off " + inOff + "/" + caps.Offence + ", Flex " + inFlex + "/" + caps.Flex + ")");
                }
                SetBlock(s, Work[i].RequestId, PoolFullBlock);
                Work.RemoveAt(i);
            }
            return Work.Count > 0;
        }

        private static Pool PoolOf(in SortieDemand d) => RolePools.PoolOf(d.Role, d.HvtEscort);

        private const string NoStockBlock = "no stocked airframe above reserve";
        private const string NoFitBlock = "no airframe / loadout fits (e.g. weapons outranged by the SAM)";
        private const string PoolFullBlock = "role pool full";

        private static void SetBlock(FactionDirector.DirectorState s, int requestId, string block)
        {
            MissionRequest r = s.Queue.Find(requestId);
            if (r != null)
            {
                r.SpawnBlock = block;
            }
        }

        /// <summary>
        /// The faction's AI aircraft the vanilla limit counts (<c>activeAIAircraft</c>; mission-placed AI is not in it) per pool: a sortie
        /// still pending by its role, an assigned bot by its assignment, the rest (no task yet) flex; an untasked bot going home counts
        /// nowhere (0.22.5). Pending sorties not yet
        /// spawned (a carrier's queue) count by their role too.
        /// </summary>
        private static void CountPools(FactionHQ hq, float limit, out int inDef, out int inOff, out int inFlex)
        {
            float wDef = 0f;
            float wOff = 0f;
            float wFlex = 0f;
            bool separateLogi = UseSeparateLogistics(limit, out _);
            PendingIds.Clear();
            for (int i = 0; i < PendingList.Count; i++)
            {
                Pending p = PendingList[i];
                if (p.Hq != hq)
                {
                    continue;
                }
                if (p.AircraftId != 0)
                {
                    PendingIds.Add(p.AircraftId);
                }
                CountWeight(RolePools.PoolOf(p.Role, p.HvtEscort), p.SlotWeight, ref wDef, ref wOff, ref wFlex);
            }
            List<Aircraft> active = ActiveAi(hq);
            for (int i = 0; i < active.Count; i++)
            {
                Aircraft a = active[i];
                if (a == null || a.disabled || PendingIds.Contains(a.persistentID.Id))
                {
                    continue;
                }
                BotState b = BotRegistry.Get(a);
                if (b != null && b.DeathReported)
                {
                    continue;
                }
                if (separateLogi && IsLogisticsAircraft(a))
                {
                    continue;
                }
                if (b != null && b.Assignment == null && b.Brain != null && b.Brain.ShouldRtb)
                {
                    continue; // 0.22.5: going home (bingo / damage) with no task: leaves soon, holds no pool slot
                }
                CountWeight(b != null && b.Assignment != null ? RolePools.PoolOf(b.Assignment.Role, b.Assignment.HvtEscort) : Pool.Flex,
                    SlotWeightOf(a), ref wDef, ref wOff, ref wFlex);
            }
            inDef = (int)Math.Floor(wDef + 0.5f);
            inOff = (int)Math.Floor(wOff + 0.5f);
            inFlex = (int)Math.Floor(wFlex + 0.5f);
        }

        private static void CountWeight(Pool p, float weight, ref float wDef, ref float wOff, ref float wFlex)
        {
            if (p == Pool.Defence)
            {
                wDef += weight;
            }
            else if (p == Pool.Offence)
            {
                wOff += weight;
            }
            else
            {
                wFlex += weight;
            }
        }

        private static void TracePools(string faction, string action, string detail, float limit, int req, in PoolCaps caps, int inDef, int inOff,
            int inFlex)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirPools);
            e.Faction = faction;
            e.A = action;
            e.B = detail;
            e.I0 = (int)limit;
            e.I1 = req;
            e.F0 = caps.Defence;
            e.F1 = caps.Offence;
            e.F2 = caps.Flex;
            e.F3 = caps.FlexTo == Pool.Defence ? 1f : 0f;
            e.F4 = inDef;
            e.F5 = inOff;
            e.F6 = inFlex;
            TraceLog.Emit(ref e, null);
        }

        private static void TraceVanilla(FactionHQ hq, double now, int reserve, int active, float limit, int airbases)
        {
            if (LastVanillaTrace.TryGetValue(hq, out double last) && now - last < VanillaTraceSeconds)
            {
                return;
            }
            LastVanillaTrace[hq] = now;
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirSortie);
            e.Faction = FactionName(hq);
            e.A = DirectorConfig.ExclusiveSorties ? "none" : "vanilla";
            e.B = "no_fit";
            e.I0 = Work[0].RequestId;
            e.I1 = (int)Work[0].Role;
            e.F1 = reserve;
            e.F2 = active;
            e.F3 = limit;
            e.F6 = airbases;
            e.F7 = Work.Count;
            TraceLog.Emit(ref e, null);
        }

        private static void RecordDecision(FactionHQ hq, FactionDirector.DirectorState s, DecisionTone tone, int requestId, MissionType role, string outcome, string detail)
        {
            if (hq == null)
            {
                return;
            }
            if (!DecisionsByHq.TryGetValue(hq, out RingBuffer<SortieDecision> buf))
            {
                buf = new RingBuffer<SortieDecision>(24);
                DecisionsByHq[hq] = buf;
            }
            var sd = new SortieDecision
            {
                Time = Time.timeSinceLevelLoad,
                Tone = tone,
                RequestId = requestId,
                Role = role,
                Outcome = outcome,
                Detail = detail,
            };
            buf.Add(in sd);
            if (s != null)
            {
                FactionDirector.LogExternalDecision(s, DecisionCategory.Sortie, tone, requestId, 0, 0,
                    outcome + " " + MissionTypes.Name(role).ToUpperInvariant() + " #" + requestId, detail);
            }
        }

        public static RingBuffer<SortieDecision> DecisionsOf(FactionHQ hq)
        {
            return hq != null && DecisionsByHq.TryGetValue(hq, out RingBuffer<SortieDecision> buf) ? buf : null;
        }

        public static void FillPending(FactionHQ hq, List<PendingInfo> output)
        {
            output.Clear();
            if (hq == null)
            {
                return;
            }
            double now = Time.timeSinceLevelLoad;
            for (int i = 0; i < PendingList.Count; i++)
            {
                Pending p = PendingList[i];
                if (p.Hq != hq)
                {
                    continue;
                }
                output.Add(new PendingInfo
                {
                    RequestId = p.RequestId,
                    Role = p.Role,
                    AircraftId = p.AircraftId,
                    AgeSeconds = (float)Math.Max(0.0, now - p.At),
                });
            }
        }

        public static PoolSnapshot GetSnapshot(FactionHQ hq)
        {
            var snap = new PoolSnapshot();
            if (hq == null || ActiveAi == null)
            {
                return snap;
            }
            snap.Valid = true;
            float rem = FreeSlotsFloat(hq, out float limit, out float weightedActive,
                out int physicalActive, out int ucavActive, out int pendingPhysical, out int maxPhysical);
            snap.FreeSlots = physicalActive + pendingPhysical >= maxPhysical ? 0 : Math.Max(0, (int)Math.Floor(rem + 0.001f));
            snap.Limit = limit;
            snap.Active = physicalActive;
            snap.WeightedActive = weightedActive;
            snap.UcavActive = ucavActive;
            snap.MaxPhysical = maxPhysical;
            snap.Reserve = SortieGates.Reserve(hq.reserveAirframes, hq.factionPlayers.Count, hq.extraReservesPerPlayer);
            if (hq.AircraftSupply != null)
            {
                List<(Airbase airbase, float distance)> sorted = AirbasesSorted != null ? AirbasesSorted(hq) : null;
                bool respectRestrictions = DirectorConfig.RespectRestrictions != null && DirectorConfig.RespectRestrictions.Value;
                foreach (KeyValuePair<AircraftDefinition, FactionHQ.RuntimeSupply> kv in hq.AircraftSupply)
                {
                    AircraftDefinition def = kv.Key;
                    int count = kv.Value.Count;
                    if (def == null || count <= 0)
                    {
                        continue;
                    }
                    snap.StockTotal += count;
                    if (count > snap.Reserve
                        && IsCombatant(def)
                        && (!respectRestrictions || !hq.restrictedAircraft.Contains(def.jsonKey))
                        && (sorted == null || AnyAirbase(sorted, def)))
                    {
                        snap.StockSpawnable += count - snap.Reserve;
                    }
                }
            }
            snap.Posture = DirectorConfig.PrioritySet.Value;
            snap.PoolsEnabled = DirectorConfig.Pools.Value;
            snap.SmallLimitMode = limit <= 6f;
            CountPools(hq, limit, out snap.InDef, out snap.InOff, out snap.InFlex);
            snap.SeparateLogisticsPool = UseSeparateLogistics(limit, out snap.LogisticsLimit);
            snap.LogisticsActive = CountLogisticsActive(hq, out snap.LogisticsHelos, out snap.LogisticsPlanes);
            AI.Logistics.LogisticsDirector.PendingAirCount(hq, out int pendingHelos, out int pendingPlanes);
            snap.LogisticsPending = pendingHelos + pendingPlanes;
            snap.LogisticsFreeSlots = snap.SeparateLogisticsPool
                ? SortieGates.LogisticsFreeSlots(snap.LogisticsLimit, snap.LogisticsActive, snap.LogisticsPending)
                : 0;
            int pending = 0;
            for (int i = 0; i < PendingList.Count; i++)
            {
                if (PendingList[i].Hq == hq)
                {
                    pending++;
                }
            }
            snap.PendingCount = pending;
            if (LastCaps.TryGetValue(hq, out PoolCaps caps))
            {
                snap.Caps = caps;
            }
            else if (!snap.SmallLimitMode)
            {
                PoolTuning pt = DirectorConfig.PoolTuning;
                float playerShift = PlayerComplementPolicy.PoolDefenceShift(
                    PlayerMissionObserver.SnapshotOf(hq).Summary,
                    DirectorConfig.PlayerComplementTuning);
                snap.Caps = RolePools.Split(limit, snap.Posture, 0f, 0f, in pt, playerShift);
            }
            else
            {
                int total = (int)Math.Floor(limit);
                snap.Caps = new PoolCaps { Defence = Math.Max(2, total - 2), Offence = total, Flex = 0, FlexTo = Pool.Offence };
            }
            LastBlockByHq.TryGetValue(hq, out snap.LastBlockReason);
            return snap;
        }
    }
}

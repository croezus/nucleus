using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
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
        /// <summary>Outcome of <see cref="Deploy"/>.</summary>
        private enum DeployResult : byte
        {
            /// <summary>Nothing launched; the caller may let another spawner try.</summary>
            None,
            Launched,
            /// <summary>Nothing affordable fits: no free vanilla combat sortie may fly instead, transports still may (N-28).</summary>
            NoFunds,
        }

        /// <summary>What a launch decision was started with; it is finished some frames later.</summary>
        private sealed class DeployPlan
        {
            public FactionHQ Hq;
            public FactionDirector.DirectorState State;
            public EconomyContext Eco;
            public int Reserve;
            public float RemainingSlots;
            public int PhysicalTotal;
            public int MaxPhysical;
            /// <summary>Prepared for a strong laser in a slot another aircraft gave up.</summary>
            public bool LaserGrant;
        }

        /// <summary>The types and airbases of the launch being decided. Copies: vanilla shuffles and sorts its own lists.</summary>
        private static readonly List<AircraftDefinition> DeployTypes = new List<AircraftDefinition>(32);
        private static readonly List<Airbase> DeployBases = new List<Airbase>(16);

        /// <summary>The gates of a launch; false = no open demand, no free slot or no pool with room.</summary>
        private static bool Prepare(FactionHQ hq, out DeployPlan plan)
        {
            plan = null;
            if (!DirectorConfig.DirectedSorties || ActiveAi == null || AirbasesSorted == null || hq == null)
            {
                return false;
            }
            FactionDirector.DirectorState s = FactionDirector.StateOf(hq);
            if (s == null || s.Demands.Count == 0)
            {
                return false;
            }
            double now = Time.timeSinceLevelLoad;
            Expire(now);
            Work.Clear();
            for (int i = 0; i < s.Demands.Count; i++)
            {
                SortieDemand d = s.Demands[i];
                d.Count -= PendingCount(hq, d.RequestId, d.Role);
                if (d.Count > 0)
                {
                    d.HeloRisks = IsLightStrike(in d) ? new List<HeloRisk>(4) : null;
                    Work.Add(d);
                }
            }
            if (Work.Count == 0)
            {
                return false;
            }

            // 0.35 float-weighted AI slots: manned = 1.0, Mechanical UCAV = UcavSlotWeight (default 0.5), capped at MaxPhysical.
            int own = hq.factionPlayers.Count;
            float remainingSlots = FreeSlotsFloat(hq, out float limit, out float weightedActive,
                out int active, out _, out int pendingPhysical, out int maxPhysical);
            int physicalTotal = active + pendingPhysical;
            int reserve = SortieGates.Reserve(hq.reserveAirframes, own, hq.extraReservesPerPlayer);
            DeployTypes.Clear();
            DeployTypes.AddRange(Encyclopedia.i.aircraft);
            DeployBases.Clear();
            foreach ((Airbase airbase, float _) in AirbasesSorted(hq))
            {
                DeployBases.Add(airbase);
            }
            TraceHeloWait(hq, s.Name, reserve, remainingSlots, now);
            SlotGrant grant = GrantLaserSlot(hq, ref remainingSlots);
            float minUnitWeight = DirectorConfig.UcavSlotWeight != null ? Math.Min(1f, DirectorConfig.UcavSlotWeight.Value) : SortieGates.DefaultUcavSlotWeight;
            if (!SortieGates.CanFitSlot(remainingSlots, minUnitWeight, physicalTotal, maxPhysical))
            {
                LastBlockByHq[hq] = physicalTotal >= maxPhysical
                    ? "Physical AI cap reached (" + physicalTotal + "/" + maxPhysical + ")"
                    : "AI limit reached (" + weightedActive.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "/" + (int)Math.Floor(Math.Max(0f, limit)) + ")";
                return false;
            }
            string posture = DirectorConfig.PrioritySet.Value;
            if (DirectorConfig.Pools.Value && !GatePools(hq, s, limit, posture, now))
            {
                LastBlockByHq[hq] = "Role pool full for open demands";
                return false; // every pool with an open demand is full
            }

            EconomyContext eco = DirectorEconomy.GetContext(hq);
            Options.Clear();
            OptionTypes.Clear();
            OptionLoadouts.Clear();
            OptionFuel.Clear();
            OptionNames.Clear();
            OptionAirbases.Clear();
            LoadoutIndex.Clear();
            StoresChoices.Clear();
            plan = new DeployPlan
            {
                Hq = hq,
                State = s,
                Eco = eco,
                Reserve = reserve,
                RemainingSlots = remainingSlots,
                PhysicalTotal = physicalTotal,
                MaxPhysical = maxPhysical,
                LaserGrant = grant != SlotGrant.None,
            };
            return true;
        }

        /// <summary>
        /// Another aircraft gave up its slot for a strong laser (<see cref="FactionDirector.LaserSlotGrant"/>): only that demand is launched now,
        /// if need be one above the limit.
        /// </summary>
        private static SlotGrant GrantLaserSlot(FactionHQ hq, ref float remainingSlots)
        {
            SlotGrant grant = FactionDirector.LaserSlotGrant(hq);
            if (grant == SlotGrant.None || !Work.Exists(d => d.NeedBmdLaser))
            {
                return SlotGrant.None;
            }
            Work.RemoveAll(d => !d.NeedBmdLaser);
            for (int i = 0; i < Work.Count; i++)
            {
                SortieDemand d = Work[i];
                d.LaserOnly = true;
                Work[i] = d;
            }
            if (grant == SlotGrant.OverLimit && remainingSlots + 0.001f < 1f)
            {
                remainingSlots += 1f;
            }
            return grant;
        }

        /// <summary>The faction has no whole slot left, and the ceiling for all AI aircraft is not reached.</summary>
        internal static bool OnlyLimitBlocks(FactionHQ hq)
        {
            float free = FreeSlotsFloat(hq, out float limit, out _, out int active, out _, out int pending, out int maxPhysical);
            return limit >= 1f && free + 0.001f < 1f && free >= -0.001f && active + pending < maxPhysical;
        }

        /// <summary>Trace names of <see cref="PassedOver"/>.</summary>
        private static readonly string[] PassedOverNames = { "none", "quality", "tier", "variety", "price", "roll", "close_cas" };

        /// <summary>Tracker #106: which stratobomb options have a way that no known radar sees.</summary>
        private static void FindHiddenRoutes(FactionHQ hq)
        {
            if (!StratobombRoutes.On)
            {
                return;
            }
            for (int d = 0; d < Work.Count; d++)
            {
                SortieDemand wd = Work[d];
                if (!wd.Stratobomb)
                {
                    continue;
                }
                wd.HiddenRoutes = new Dictionary<int, float>();
                for (int o = 0; o < Options.Count; o++)
                {
                    if (Options[o].Archetype != LoadoutArchetype.Stratobomb && !Options[o].Cap.HasInternalOnlyBombs)
                    {
                        continue;
                    }
                    Airbase ab = OptionAirbases[Options[o].Airbase];
                    if (ab == null)
                    {
                        continue;
                    }
                    StratobombPlan plan = StratobombRoutes.FromAirbase(hq, ab, Options[o].AirbasePos, OptionTypes[Options[o].Type], wd.Target);
                    if (plan.Hidden)
                    {
                        wd.HiddenRoutes[o] = plan.Length;
                    }
                }
                Work[d] = wd;
            }
        }

        /// <summary>Chooses among the collected options and launches. Slots, stock and money are read again: some frames have passed.</summary>
        private static DeployResult Launch(DeployPlan plan)
        {
            FactionHQ hq = plan.Hq;
            FactionDirector.DirectorState s = plan.State;
            double now = Time.timeSinceLevelLoad;
            string posture = DirectorConfig.PrioritySet.Value;
            int reserve = SortieGates.Reserve(hq.reserveAirframes, hq.factionPlayers.Count, hq.extraReservesPerPlayer);
            float freeSlots = FreeSlotsFloat(hq, out float limit, out _, out int active, out _, out int pendingPhysical, out int maxPhysical);
            float remainingSlots = freeSlots;
            if (GrantLaserSlot(hq, ref remainingSlots) == SlotGrant.None && plan.LaserGrant)
            {
                return DeployResult.None; // the grant ended meanwhile: decide anew
            }
            EconomyContext eco = DirectorEconomy.GetContext(hq);
            int airbases = OptionAirbases.Count;
            RoleTuning? roles = null;
            if (DirectorConfig.Roles.Value)
            {
                RoleTuning rt = DirectorConfig.RoleTuning;
                if (string.Equals(posture, "attrition", StringComparison.OrdinalIgnoreCase))
                {
                    rt.CostWeight *= 2f; // attrition: airframes are what the side runs out of
                }
                roles = rt;
            }
            FuelTuning ft = DirectorConfig.FuelTuning;
            bool planned = DirectorConfig.Fuel.Value == FuelMode.Planned;
            double? divRoll = DirectorConfig.SortieDiversity != null && DirectorConfig.SortieDiversity.Value
                ? Rng.Main.NextDouble()
                : (double?)null;
            LoadoutTuning lt = DirectorConfig.LoadoutTuning;
            float maxHeloRange = DirectorConfig.MaxCombatHeloRangeMeters != null
                ? DirectorConfig.MaxCombatHeloRangeMeters.Value : 30000f;
            float maxHeloIntercept = DirectorConfig.MaxHeloInterceptRangeMeters != null
                ? DirectorConfig.MaxHeloInterceptRangeMeters.Value : 15000f;
            bool preferBetter = DirectorConfig.PreferBetterAirframesOverDistance == null
                || DirectorConfig.PreferBetterAirframesOverDistance.Value;
            FindHiddenRoutes(hq);
            int di = -1, oi = -1, chosenRank = 0;
            float fit = 0f, cheapestUnfundedCost = 0f;
            bool blockedByFunds = false;
            SortieEconomyAudit econAudit = default;
            bool Choose(List<SortieDemand> from) => SortieChoice.Choose(from, Options, DistanceScale, out di, out oi, out fit, out chosenRank,
                out blockedByFunds, out cheapestUnfundedCost, out econAudit, roles,
                planned ? ft : (FuelTuning?)null, divRoll, lt, maxHeloRange, maxHeloIntercept, eco, preferBetter, CloseCasRange);
            // CH1: while no attack helicopter flies, a close target gets the free slot before intercepts and CAP.
            bool heloFirst = ActiveCombatHelos(hq) == 0 && HeloCasPolicy.HeloFirst(Work, Options, CloseCasRange, HeloWork) && Choose(HeloWork);
            if (!heloFirst && !Choose(Work))
            {
                if (blockedByFunds && eco.Enabled)
                {
                    SortieDemand topDemand = Work[0];
                    DirectorEconomy.RecordUnfundedBlock(hq, cheapestUnfundedCost, topDemand.RequestId, topDemand.Role,
                        topDemand.TargetValue, topDemand.EstimatedLossProb, in econAudit);
                    string ecoReason = $"Insufficient funds (${eco.Balance:F1}M < ${cheapestUnfundedCost:F1}M, {EconomyEvaluator.PostureName(eco.Posture)})";
                    LastBlockByHq[hq] = ecoReason;
                    RecordDecision(hq, s, DecisionTone.Warn, topDemand.RequestId, topDemand.Role, "NO FUNDS", ecoReason);
                    // Suppress vanilla random DeployAIAircraft so the AI cannot bypass its budget with free sorties.
                    return DeployResult.NoFunds;
                }
                bool allHeld = true;
                for (int i = 0; i < Work.Count; i++)
                {
                    allHeld &= econAudit.Held(i);
                }
                if (allHeld)
                {
                    // Something fits, it just must not be bought yet: neither "no fit" (which would refuse the request) nor a savings goal.
                    LastBlockByHq[hq] = "Purchase held (request too young, or one support aircraft at a time)";
                    return DeployResult.NoFunds;
                }
                string reason = Options.Count == 0
                    ? "No stocked airframes above reserve (" + reserve + ") at " + airbases + " airbase(s)"
                    : "No airframe/loadout fits " + MissionTypes.Name(Work[0].Role) + " (Req #" + Work[0].RequestId + ")";
                LastBlockByHq[hq] = reason;
                for (int i = 0; i < Work.Count; i++)
                {
                    if (econAudit.Held(i))
                    {
                        continue;
                    }
                    var key = (hq, Work[i].RequestId, Work[i].Role);
                    NoFitTicks.TryGetValue(key, out int n);
                    NoFitTicks[key] = n + 1; // no option fitted any open demand this tick
                    SetBlock(s, Work[i].RequestId, Options.Count == 0 ? NoStockBlock : NoFitBlock);
                }
                if (Options.Count > 0)
                {
                    TraceVanilla(hq, now, reserve, active, limit, airbases); // stock that does not fit; no stock at all is not news
                    RecordDecision(hq, s, DecisionTone.Bad, Work[0].RequestId, Work[0].Role, "NO FIT", reason);
                }
                return DeployResult.None;
            }
            SortieDemand demand = heloFirst ? HeloWork[di] : Work[di];
            SortieOption option = Options[oi];
            AircraftDefinition def = OptionTypes[option.Type];
            Loadout loadout = OptionLoadouts[option.Loadout];
            Airbase airbase = OptionAirbases[option.Airbase];
            if (airbase == null || !SortieGates.CanFitSlot(remainingSlots, option.CloseCasOnly ? HeloCasPolicy.MinFreeSlots : SlotWeightOf(def), active + pendingPhysical, maxPhysical)
                || !TrySource(hq, def, reserve, in eco, out HullSource source) || source.UsesOwned != option.UsesDirectorOwnedHull
                || source.LastReserve != option.LastReserve || (eco.Enabled && source.HullPurchaseCost != option.Cost.HullPurchaseCost))
            {
                return DeployResult.None; // the base, the slot or the airframe went meanwhile: the next launch tick decides anew
            }
            hq.AircraftSupply.TryGetValue(def, out FactionHQ.RuntimeSupply supply);
            int livery = def.aircraftParameters.GetRandomLiveryForFaction(hq.faction); // cosmetic; vanilla's own UnityEngine.Random
            double dist = XZ.Distance(option.AirbasePos, demand.Target);
            float fuel = OptionFuel[option.Loadout];
            if (demand.Stratobomb && demand.HiddenRoutes != null)
            {
                StratobombPlan way = StratobombRoutes.FromAirbase(hq, airbase, option.AirbasePos, def, demand.Target);
                StratobombRoutes.Trace("launch", AirbaseName(airbase), demand.RequestId, 0, (float)dist, in way, null);
                dist = Math.Max(dist, way.Length); // the fuel for the way around the radars
            }
            if (planned && !option.Helicopter && !option.Kinematics.IsHelo)
            {
                // Phase 11: out and back at MIL + the mission's allowance + the reserve instead of the loadout's fixed ratio.
                fuel = demand.Stratobomb && option.Fuel.Known
                    ? FuelPlan.FractionStratobomb(in option.Fuel, dist, in ft, BrainConfig.StratobombFullAb.Value)
                    : FuelPlan.SpawnFraction(in option.Fuel, demand.Role, dist, in ft, fuel);
            }
            // Registered before the call: an airstrip spawns inside TrySpawnAircraft (the postfix binds it then); a carrier queues it.
            var pending = new Pending
            {
                Hq = hq,
                RequestId = demand.RequestId,
                Role = demand.Role,
                HvtEscort = demand.HvtEscort,
                Stratobomb = demand.Stratobomb,
                BmdLaser = option.Cap.HasBmdLaser,
                AttackHelo = option.AttackHelo,
                AirbasePos = option.AirbasePos,
                Loadout = loadout,
                SlotWeight = SlotWeightOf(def),
                UsesDirectorOwnedHull = option.UsesDirectorOwnedHull,
                ChargedEconomy = eco.Enabled,
                Cost = option.Cost,
                At = now,
            };
            var pendingNuclear = option.Nuclear ? new Pending { Hq = hq, RequestId = demand.RequestId, Role = demand.Role, Loadout = loadout, At = now } : null;
            PendingList.Add(pending);
            if (pendingNuclear != null)
            {
                NuclearList.Add(pendingNuclear);
            }
            Airbase.TrySpawnResult result;
            if (option.UsesDirectorOwnedHull)
            {
                DirectorEconomy.SuppressAircraftSupplyDelta = true;
            }
            try
            {
                using (Perf.Stage(PerfStage.DirectorGameSpawn))
                {
                    result = airbase.TrySpawnAircraft(null, def, new LiveryKey(livery), loadout, null, fuel);
                }
            }
            catch
            {
                PendingList.Remove(pending);
                NuclearList.Remove(pendingNuclear);
                throw;
            }
            finally
            {
                DirectorEconomy.SuppressAircraftSupplyDelta = false;
            }
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirSortie);
            e.Faction = s.Name;
            e.A = result.Allowed ? "spawn" : "refused";
            e.B = def.unitName + " / " + OptionNames[option.Loadout] + " (#" + chosenRank + ") @ " + AirbaseName(airbase);
            e.I0 = demand.RequestId;
            e.I1 = (int)demand.Role;
            e.F0 = supply.Count;
            e.F1 = reserve;
            e.F2 = active;
            e.F3 = limit;
            e.F4 = fit;
            e.F5 = option.Composed ? 1f : 0f;
            e.F6 = airbases;
            e.F7 = Work.Count;
            e.F8 = option.Nuclear ? 1f : 0f;
            e.F9 = fuel;
            SortieRunnerUp up = econAudit.RunnerUp;
            e.F10 = up.ChosenQuality;
            e.F13 = up.TopOnly ? 1f : 0f;
            e.F14 = demand.HvtEscort ? 1f : 0f;
            LossStats exchange = demand.Role == MissionType.Sead && eco.Enabled ? eco.Losses : null;
            e.F15 = exchange != null ? exchange.ExchangeFactor(demand.Role, def.unitName) : float.NaN;
            e.F16 = float.NaN;
            if (up.Why != PassedOver.None)
            {
                SortieOption other = Options[up.Option];
                e.C = OptionTypes[other.Type].unitName + ": " + PassedOverNames[(int)up.Why];
                e.F11 = up.Quality;
                e.F12 = other.ActiveSameType;
                e.F16 = exchange != null ? exchange.ExchangeFactor(demand.Role, other.TypeName) : float.NaN;
            }
            TraceLog.Emit(ref e, null);
            if (result.Allowed)
            {
                TraceStores(s.Name, in option, in demand, def.unitName);
                TraceHeloCas(hq, plan, s.Name, in demand, in option, def, remainingSlots);
            }
            else
            {
                LastBlockByHq[hq] = "Airbase refused " + def.unitName + " @ " + AirbaseName(airbase);
                RecordDecision(hq, s, DecisionTone.Warn, demand.RequestId, demand.Role, "REFUSED", e.B);
                PendingList.Remove(pending);
                NuclearList.Remove(pendingNuclear);
                return DeployResult.None;
            }
            if (eco.Enabled)
            {
                DirectorEconomy.OnSortieLaunched(hq, def, in option.Cost, option.UsesDirectorOwnedHull,
                    demand.RequestId, demand.Role, demand.TargetValue, demand.EstimatedLossProb, in econAudit);
            }
            FactionDirector.RecordLaunch(s, airbase, now);
            if (plan.LaserGrant && freeSlots + 0.001f < SlotWeightOf(def))
            {
                FactionDirector.OnLaserOverLimit(hq);
            }
            LastBlockByHq.Remove(hq);
            NoFitTicks.Remove((hq, demand.RequestId, demand.Role));
            SetBlock(s, demand.RequestId, null);
            RecordDecision(hq, s, DecisionTone.Good, demand.RequestId, demand.Role, option.Nuclear ? "NUKE SPAWN" : "SPAWN", e.B);
            RecordRecentWeapon(hq, PrimaryWeaponKey(loadout));
            if (option.Nuclear)
            {
                ModLog.Info(Subsystem.Director, "Nuclear sortie of " + s.Name + ": " + def.unitName + " / " + OptionNames[option.Loadout]
                    + " for request " + demand.RequestId + ".");
            }
            return DeployResult.Launched;
        }

        /// <summary>
        /// The faction could launch a sortie for <paramref name="role"/>: a stocked plane type (above the reserve, not restricted) that
        /// some own airbase can spawn, with a standard loadout that fits, or (composing on) a hardpoint option
        /// that does. Used by the risk check (suppression is available when it can be flown, not only when it is already in the air)
        /// and by <c>FactionDirector.AnyRoleCapable</c>.
        /// </summary>
        public static bool CanSupply(FactionHQ hq, MissionType role, float threatRange, bool requireLongAa = false)
        {
            if (!DirectorConfig.DirectedSorties || AirbasesSorted == null || hq == null)
            {
                return false;
            }
            int reserve = SortieGates.Reserve(hq.reserveAirframes, hq.factionPlayers.Count, hq.extraReservesPerPlayer);
            List<(Airbase airbase, float distance)> sorted = AirbasesSorted(hq);
            List<AircraftDefinition> types = Encyclopedia.i.aircraft;
            bool allowLastReserve = SortieGates.MayTakeLastReserve(role, false);
            EconomyContext eco = DirectorEconomy.GetContext(hq);
            for (int t = 0; t < types.Count; t++)
            {
                AircraftDefinition def = types[t];
                bool canAcquire = Eligible(hq, def, reserve, false, allowLastReserve);
                if (!canAcquire && eco.Enabled && def != null && IsCombatant(def)
                    && (!DirectorConfig.RespectRestrictions.Value || !hq.restrictedAircraft.Contains(def.jsonKey)))
                {
                    if (DirectorEconomy.OwnedAvailableCount(hq, def) > 0)
                    {
                        canAcquire = true;
                    }
                    else if (EconomyConfig.AllowAirframePurchase && def.value > 0f && eco.Balance >= def.value
                        && !(role == MissionType.Awacs && eco.HoldAwacsPurchase) && !(role == MissionType.Soj && eco.HoldSojPurchase))
                    {
                        canAcquire = true;
                    }
                }
                if (!canAcquire || !AnyAirbase(sorted, def))
                {
                    continue;
                }
                if (TypeCanFly(hq, def, role, threatRange, requireLongAa))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The faction could launch an AWACS with a strong laser now: an airframe in stock or the money for one, and an airbase for it.
        /// Free slots are not looked at. Asked only while <see cref="FactionDirector.LaserWanted"/>, so a held purchase does not count.
        /// </summary>
        public static bool CanSupplyLaser(FactionHQ hq)
        {
            if (!DirectorConfig.DirectedSorties || AirbasesSorted == null || hq == null)
            {
                return false;
            }
            int reserve = SortieGates.Reserve(hq.reserveAirframes, hq.factionPlayers.Count, hq.extraReservesPerPlayer);
            List<(Airbase airbase, float distance)> sorted = AirbasesSorted(hq);
            List<AircraftDefinition> types = Encyclopedia.i.aircraft;
            EconomyContext eco = DirectorEconomy.GetContext(hq);
            eco.HoldAwacsPurchase = false;
            for (int t = 0; t < types.Count; t++)
            {
                AircraftDefinition def = types[t];
                if (def == null || !IsCombatant(def) || !TypeCanFly(hq, def, MissionType.Awacs, 0f, laserBmd: true) || !AnyAirbase(sorted, def))
                {
                    continue;
                }
                if (Eligible(hq, def, reserve, false, true))
                {
                    return true;
                }
                if (!eco.Enabled || (DirectorConfig.RespectRestrictions.Value && hq.restrictedAircraft.Contains(def.jsonKey)))
                {
                    continue;
                }
                var hull = new SortieCost { HullPurchaseCost = def.value, HullReplacementValue = def.value };
                if (DirectorEconomy.OwnedAvailableCount(hq, def) > 0
                    || (EconomyConfig.AllowAirframePurchase && def.value > 0f
                        && EconomyEvaluator.CheckAffordability(in eco, in hull, MissionType.Awacs, 180f, laserBmd: true) == AffordabilityBlockReason.None))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The type has a standard loadout, or (composing on) a hardpoint option, that can fly <paramref name="role"/>
        /// (<paramref name="laserBmd"/>: carries a missile-defence laser). Stock, money and airbases are not looked at.
        /// </summary>
        private static bool TypeCanFly(FactionHQ hq, AircraftDefinition def, MissionType role, float threatRange, bool requireLongAa = false,
            bool laserBmd = false)
        {
            if ((role == MissionType.Cap || role == MissionType.Escort || role == MissionType.Intercept)
                && (Classify(def) == AirframeClass.CombatHelo || Classify(def) == AirframeClass.DualRoleHelo))
            {
                return false;
            }
            if (role == MissionType.Strike && !laserBmd && NeverStrikes(def))
            {
                return false;
            }
            Aircraft prefab = def.unitPrefab != null ? def.unitPrefab.GetComponent<Aircraft>() : null;
            WeaponManager wm = prefab != null ? prefab.weaponManager : null;
            StandardLoadout[] standard = def.aircraftParameters != null ? def.aircraftParameters.StandardLoadouts : null;
            if (wm == null)
            {
                return false;
            }
            if (standard != null)
            {
                for (int i = 0; i < standard.Length; i++)
                {
                    StandardLoadout sl = standard[i];
                    if (sl != null && !sl.disabled && sl.loadout != null && sl.AllowedByHQ(wm, hq))
                    {
                        Capability slCap = CapabilityReader.Of(sl.loadout, wm);
                        if (CanFly(in slCap, role, threatRange, requireLongAa, laserBmd))
                        {
                            return true;
                        }
                    }
                }
            }
            if (DirectorConfig.ComposeLoadouts.Value && wm.hardpointSets != null)
            {
                foreach (HardpointSet set in wm.hardpointSets)
                {
                    foreach (WeaponMount m in set.weaponOptions)
                    {
                        if (m == null || hq.restrictedWeapons.Contains(m.name))
                        {
                            continue;
                        }
                        if (role == MissionType.Awacs && m.radar)
                        {
                            return true;
                        }
                        if (m.info == null || m.info.nuclear)
                        {
                            continue;
                        }
                        var cap = default(Capability);
                        WeaponFacts f = CapabilityReader.Facts(m.info, m.ammo * Math.Max(1, set.hardpoints.Count));
                        cap.Add(in f);
                        if (CanFly(in cap, role, threatRange, requireLongAa, laserBmd))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        /// <summary><see cref="AirframeRoles.NeverStrikes"/> for an aircraft type.</summary>
        private static bool NeverStrikes(AircraftDefinition def)
        {
            return AirframeCatalog.TryGet(def, out RoleWeights roles) && AirframeRoles.NeverStrikes(in roles, AirframeCatalog.CombatKinematicsOf(def));
        }

        private static bool CanFly(in Capability cap, MissionType role, float threatRange, bool requireLongAa, bool laserBmd)
        {
            return laserBmd ? cap.HasBmdLaser : cap.Fit(role, threatRange) > 0f && (!requireLongAa || cap.LongAaStores > 0);
        }

        /// <summary>
        /// 0.22.1: longest standoff A-G weapon range (capped at 60 km) that a stocked, spawnable faction aircraft can carry.
        /// Used by <see cref="FactionDirector"/> risk checks so cruise-missile strikes (AGM-99, AShM-300, Tusko-B, PAB-250LR)
        /// are evaluated at their real standoff launch ring instead of a 25 km fallback.
        /// </summary>
        public static float MaxStandoffRange(FactionHQ hq)
        {
            float best = 25000f;
            if (!DirectorConfig.DirectedSorties || AirbasesSorted == null || hq == null)
            {
                return best;
            }
            int reserve = SortieGates.Reserve(hq.reserveAirframes, hq.factionPlayers.Count, hq.extraReservesPerPlayer);
            List<(Airbase airbase, float distance)> sorted = AirbasesSorted(hq);
            List<AircraftDefinition> types = Encyclopedia.i.aircraft;
            EconomyContext eco = DirectorEconomy.GetContext(hq);
            for (int t = 0; t < types.Count; t++)
            {
                AircraftDefinition def = types[t];
                if (NeverStrikes(def) || !CanAcquireCapability(hq, def, reserve, in eco) || !AnyAirbase(sorted, def))
                {
                    continue;
                }
                Aircraft prefab = def.unitPrefab != null ? def.unitPrefab.GetComponent<Aircraft>() : null;
                WeaponManager wm = prefab != null ? prefab.weaponManager : null;
                if (wm == null)
                {
                    continue;
                }
                StandardLoadout[] standard = def.aircraftParameters != null ? def.aircraftParameters.StandardLoadouts : null;
                if (standard != null)
                {
                    for (int i = 0; i < standard.Length; i++)
                    {
                        StandardLoadout sl = standard[i];
                        if (sl != null && !sl.disabled && sl.loadout != null && sl.AllowedByHQ(wm, hq))
                        {
                            Capability cap = CapabilityReader.Of(sl.loadout, wm);
                            if (cap.StandoffAgStores > 0)
                            {
                                best = Mathf.Max(best, Mathf.Min(60000f, cap.StandoffAgRange));
                            }
                        }
                    }
                }
                if (DirectorConfig.ComposeLoadouts.Value && wm.hardpointSets != null)
                {
                    foreach (HardpointSet set in wm.hardpointSets)
                    {
                        foreach (WeaponMount m in set.weaponOptions)
                        {
                            if (m == null || m.info == null || m.info.nuclear || hq.restrictedWeapons.Contains(m.name))
                            {
                                continue;
                            }
                            var cap = default(Capability);
                            WeaponFacts f = CapabilityReader.Facts(m.info, m.ammo * Math.Max(1, set.hardpoints.Count));
                            cap.Add(in f);
                            if (cap.StandoffAgStores > 0)
                            {
                                best = Mathf.Max(best, Mathf.Min(60000f, cap.StandoffAgRange));
                            }
                        }
                    }
                }
            }
            return best;
        }

        /// <summary>
        /// 0.22.9: highest role suitability among currently stocked, spawnable, non-restricted faction airframes above reserve.
        /// Used by <see cref="FactionDirector"/>'s <see cref="UpgradePolicy"/> to detect when a significantly better airframe
        /// is ready to replace an airborne low-tier / low-impact sortie.
        /// </summary>
        public static float BestAvailableSuitability(FactionHQ hq, MissionType role, bool contested)
        {
            if (!DirectorConfig.ExclusiveSorties || AirbasesSorted == null || hq == null)
            {
                return 0f;
            }
            int reserve = SortieGates.Reserve(hq.reserveAirframes, hq.factionPlayers.Count, hq.extraReservesPerPlayer);
            List<(Airbase airbase, float distance)> sorted = AirbasesSorted(hq);
            List<AircraftDefinition> types = Encyclopedia.i.aircraft;
            string posture = DirectorConfig.PrioritySet.Value;
            EconomyContext eco = DirectorEconomy.GetContext(hq);
            float best = 0f;
            for (int t = 0; t < types.Count; t++)
            {
                AircraftDefinition def = types[t];
                if (!CanAcquireCapability(hq, def, reserve, in eco) || !AnyAirbase(sorted, def))
                {
                    continue;
                }
                if ((role == MissionType.Cap || role == MissionType.Escort || role == MissionType.Intercept)
                    && (Classify(def) == AirframeClass.CombatHelo || Classify(def) == AirframeClass.DualRoleHelo))
                {
                    continue;
                }
                if (role == MissionType.Strike && NeverStrikes(def))
                {
                    continue;
                }
                float suit = AirframeCatalog.Suitability(def, role, contested, posture);
                if (suit > best)
                {
                    best = suit;
                }
            }
            return best;
        }

        private static bool CanAcquireCapability(FactionHQ hq, AircraftDefinition def, int reserve, in EconomyContext eco,
            bool allowLastReserve = false)
        {
            if (Eligible(hq, def, reserve, false, allowLastReserve))
            {
                return true;
            }
            if (!eco.Enabled || def == null || !IsCombatant(def)
                || (DirectorConfig.RespectRestrictions.Value && hq.restrictedAircraft.Contains(def.jsonKey)))
            {
                return false;
            }
            if (DirectorEconomy.OwnedAvailableCount(hq, def) > 0)
            {
                return true;
            }
            return EconomyConfig.AllowAirframePurchase
                && EconomyEvaluator.ShouldPreferPurchaseOverSurplus(in eco, def.value);
        }

        /// <summary>
        /// Computes total spawnable combatant airframes above faction player reserves (<c>AircraftSupply - reserve</c>)
        /// and their aggregate replacement value ($M) for <see cref="DirectorEconomy"/> airframe-currency posture.
        /// </summary>
        internal static AirframeInventory ComputeCombatAirframeSurplus(FactionHQ hq)
        {
            var inv = default(AirframeInventory);
            if (hq == null || AirbasesSorted == null || Encyclopedia.i == null || Encyclopedia.i.aircraft == null)
            {
                return inv;
            }
            int own = hq.factionPlayers != null ? hq.factionPlayers.Count : 0;
            int reserve = SortieGates.Reserve(hq.reserveAirframes, own, hq.extraReservesPerPlayer);
            List<(Airbase airbase, float distance)> sorted = AirbasesSorted(hq);
            if (sorted == null || sorted.Count == 0)
            {
                return inv;
            }
            List<AircraftDefinition> types = Encyclopedia.i.aircraft;
            bool respectRestrictions = DirectorConfig.RespectRestrictions != null && DirectorConfig.RespectRestrictions.Value;
            for (int t = 0; t < types.Count; t++)
            {
                AircraftDefinition def = types[t];
                if (def == null || !IsCombatant(def))
                {
                    continue;
                }
                if (respectRestrictions && hq.restrictedAircraft != null && hq.restrictedAircraft.Contains(def.jsonKey))
                {
                    continue;
                }
                if (!hq.AircraftSupply.TryGetValue(def, out FactionHQ.RuntimeSupply supply))
                {
                    continue;
                }
                int surplus = supply.Count - reserve;
                if (surplus <= 0 || !AnyAirbase(sorted, def))
                {
                    continue;
                }
                inv.FreeSurplusCount += surplus;
                inv.FreeSurplusValue += surplus * Math.Max(0f, def.value);
            }
            return inv;
        }

        /// <summary>One <c>eco_type</c> record per combat type: price, stock, restriction and how many own airbases can launch it.</summary>
        internal static void TraceTypes(FactionHQ hq)
        {
            if (hq == null || AirbasesSorted == null || Encyclopedia.i == null || Encyclopedia.i.aircraft == null)
            {
                return;
            }
            int own = hq.factionPlayers != null ? hq.factionPlayers.Count : 0;
            int reserve = SortieGates.Reserve(hq.reserveAirframes, own, hq.extraReservesPerPlayer);
            List<(Airbase airbase, float distance)> sorted = AirbasesSorted(hq);
            foreach (AircraftDefinition def in Encyclopedia.i.aircraft)
            {
                if (def == null || !IsCombatant(def))
                {
                    continue;
                }
                int bases = 0;
                for (int a = 0; sorted != null && a < sorted.Count; a++)
                {
                    bases += CanLaunchFrom(sorted[a].airbase, def) ? 1 : 0;
                }
                int stock = hq.AircraftSupply.TryGetValue(def, out FactionHQ.RuntimeSupply supply) ? supply.Count : 0;
                var e = TraceEvent.Of(Subsystem.Director, TraceKind.EcoType);
                e.Faction = FactionName(hq);
                e.A = def.unitName;
                e.I0 = bases;
                e.I1 = hq.restrictedAircraft != null && hq.restrictedAircraft.Contains(def.jsonKey) ? 1 : 0;
                e.F0 = def.value;
                e.F1 = stock;
                e.F2 = reserve;
                TraceLog.Emit(ref e, null);
            }
        }

        private static bool Eligible(FactionHQ hq, AircraftDefinition def, int reserve, bool helicopters, bool allowLastReserve = false)
        {
            if (def == null || (!IsCombatant(def) && !helicopters))
            {
                return false;
            }
            if (!hq.AircraftSupply.TryGetValue(def, out FactionHQ.RuntimeSupply supply))
            {
                return false;
            }
            bool hasStock = allowLastReserve
                ? supply.Count >= Math.Max(1, reserve)
                : SortieGates.HasStock(supply.Count, reserve);
            if (!hasStock)
            {
                return false;
            }
            return !DirectorConfig.RespectRestrictions.Value || !hq.restrictedAircraft.Contains(def.jsonKey);
        }

        private static bool AnyAirbase(List<(Airbase airbase, float distance)> sorted, AircraftDefinition def)
        {
            for (int a = 0; a < sorted.Count; a++)
            {
                if (CanLaunchFrom(sorted[a].airbase, def))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Drops pending sorties that timed out or whose aircraft is already lost, so they hold no demand and no pool slot.</summary>
        internal static void Expire(double now)
        {
            for (int i = PendingList.Count - 1; i >= 0; i--)
            {
                Pending p = PendingList[i];
                bool bound = p.AircraftId != 0;
                if (p.Hq == null || SortieGates.PendingOver(now - p.At, PendingSeconds, bound, bound && AircraftAlive(p.AircraftId)))
                {
                    PendingList.RemoveAt(i);
                }
            }
        }

        private static bool AircraftAlive(uint id)
        {
            BotState bot = BotRegistry.FindById(id);
            return FactionDirector.TargetAlive(id) && (bot == null || !bot.DeathReported);
        }
    }
}

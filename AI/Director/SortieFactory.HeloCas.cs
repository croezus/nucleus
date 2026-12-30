using System;
using System.Collections.Generic;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;

namespace Nucleus.AI.Director
{
    // CH1 (tracker #145): light ground targets near an own airbase go to attack helicopters; the rule is HeloCasPolicy.
    internal static partial class SortieFactory
    {
        /// <summary>Trace names of <see cref="CloseCas"/>.</summary>
        private static readonly string[] CloseCasNames = { "close", "off", "task", "radar_sam", "risk", "far" };

        private const double HeloWaitTraceSeconds = 60.0;

        /// <summary>Waiting targets looked at for one trace round: each costs up to two routes over the risk map.</summary>
        private const int HeloWaitTargets = 3;

        private static readonly RiskMask HeloAdOnly = new RiskMask { IgnoreAir = true };
        private static readonly List<SortieDemand> HeloWork = new List<SortieDemand>(8);
        private static readonly Dictionary<FactionHQ, double> LastHeloWait = new Dictionary<FactionHQ, double>();

        /// <summary>Largest distance from the airbase to a close target, m; 0 = the rule is off.</summary>
        internal static float CloseCasRange => DirectorConfig.HeloCloseCas.Value ? DirectorConfig.HeloCloseCasRangeMeters.Value : 0f;

        private static bool IsLightStrike(in SortieDemand d) => d.Role == MissionType.Strike && !d.Stratobomb && HeloCasPolicy.IsLight(d.TargetKind);

        /// <summary>A whole slot is not free, but an attack helicopter may start for a close target (<see cref="HeloCasPolicy.MinFreeSlots"/>).</summary>
        private static bool FitsHalfSlot(DeployPlan plan, AircraftDefinition def)
        {
            return CloseCasRange > 0f && IsAttackHelo(def)
                && SortieGates.CanFitSlot(plan.RemainingSlots, HeloCasPolicy.MinFreeSlots, plan.PhysicalTotal, plan.MaxPhysical);
        }

        /// <summary>An open demand is a close target for a helicopter from <paramref name="ab"/>.</summary>
        private static bool HasCloseCas(Airbase ab)
        {
            XZ pos = AirbasePos(ab);
            for (int i = 0; i < Work.Count; i++)
            {
                SortieDemand d = Work[i];
                if (HeloCasPolicy.Judge(in d, pos, CloseCasRange) == CloseCas.Close)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>The risk of a low helicopter from <paramref name="pos"/> to every open light target within reach.</summary>
        private static void AddHeloRisks(FactionHQ hq, XZ pos)
        {
            for (int i = 0; i < Work.Count; i++)
            {
                SortieDemand d = Work[i];
                AddHeloRisk(hq, in d, pos);
            }
        }

        /// <summary>
        /// Highest air-defence risk from the airbase to the best firing point, at low altitude over the real terrain. The way starts at the
        /// airbase, so one under fire is ruled out. Nothing is added without a risk map.
        /// </summary>
        private static void AddHeloRisk(FactionHQ hq, in SortieDemand d, XZ pos)
        {
            double dist = XZ.Distance(pos, d.Target);
            if (d.HeloRisks == null || dist > CloseCasRange || HeloCasPolicy.TryRisk(in d, pos, out _))
            {
                return;
            }
            RiskGrid grid = RiskMap.GridOf(hq);
            if (grid == null)
            {
                return;
            }
            float ring = (float)Math.Min(HeloCasPolicy.AttackDistance, dist);
            float risk = AttackRisk.BestOnRing(grid, d.Target, pos, ring, RiskBands.Low, RiskConfig.RingSamples.Value, out XZ attack, HeloAdOnly);
            if (risk <= HeloCasPolicy.MaxLossProb) // else the way there does not matter
            {
                risk = Math.Max(risk, FactionDirector.RouteMax(grid, pos, attack, RiskBands.Low, HeloCasPolicy.MaxLossProb, HeloAdOnly));
            }
            d.HeloRisks.Add(new HeloRisk { Airbase = pos, Risk = risk });
        }

        /// <summary>
        /// The airbase from which an attack helicopter would fly: the nearest, or the second nearest when only from there the target is close.
        /// False when no airbase launches one.
        /// </summary>
        private static bool FindHeloBase(FactionHQ hq, in SortieDemand d, out AircraftDefinition helo, out XZ pos)
        {
            helo = null;
            pos = default;
            AircraftDefinition secondHelo = null;
            XZ secondPos = default;
            double nearest = double.PositiveInfinity;
            double second = double.PositiveInfinity;
            for (int t = 0; t < DeployTypes.Count; t++)
            {
                AircraftDefinition def = DeployTypes[t];
                if (def == null || !IsAttackHelo(def) || !IsCombatant(def))
                {
                    continue;
                }
                for (int a = 0; a < DeployBases.Count; a++)
                {
                    Airbase ab = DeployBases[a];
                    if (ab == null || !CanLaunchFrom(ab, def))
                    {
                        continue;
                    }
                    XZ p = AirbasePos(ab);
                    double dist = XZ.Distance(p, d.Target);
                    if (dist < nearest)
                    {
                        second = nearest;
                        secondHelo = helo;
                        secondPos = pos;
                        nearest = dist;
                        helo = def;
                        pos = p;
                    }
                    else if (dist < second)
                    {
                        second = dist;
                        secondHelo = def;
                        secondPos = p;
                    }
                }
            }
            if (helo == null)
            {
                return false;
            }
            AddHeloRisk(hq, in d, pos);
            if (secondHelo != null && HeloCasPolicy.Judge(in d, pos, CloseCasRange) != CloseCas.Close)
            {
                AddHeloRisk(hq, in d, secondPos);
                if (HeloCasPolicy.Judge(in d, secondPos, CloseCasRange) == CloseCas.Close)
                {
                    helo = secondHelo;
                    pos = secondPos;
                }
            }
            return true;
        }

        /// <summary>One event per launched strike: was it a close target, and if so, what kept the attack helicopters away.</summary>
        private static void TraceHeloCas(FactionHQ hq, DeployPlan plan, string faction, in SortieDemand demand, in SortieOption option,
            AircraftDefinition flown, float freeSlots)
        {
            if (demand.Role != MissionType.Strike || demand.Stratobomb)
            {
                return;
            }
            bool found = FindHeloBase(hq, in demand, out AircraftDefinition helo, out XZ pos);
            if (option.AttackHelo)
            {
                found = true;
                pos = option.AirbasePos;
            }
            string why = option.AttackHelo ? "flown" : WhyNoHelo(hq, plan.Reserve, in plan.Eco, helo, freeSlots);
            EmitHeloCas(faction, in demand, found, pos, flown.unitName, why, freeSlots, option.CloseCasOnly, demand.HeloOnly);
        }

        /// <summary>Close targets nobody was launched for yet, once a minute: without this a target that never gets its turn leaves no trace.</summary>
        private static void TraceHeloWait(FactionHQ hq, string faction, int reserve, float freeSlots, double now)
        {
            if (!(CloseCasRange > 0f) || (LastHeloWait.TryGetValue(hq, out double at) && now - at < HeloWaitTraceSeconds))
            {
                return;
            }
            LastHeloWait[hq] = now;
            EconomyContext eco = DirectorEconomy.GetCachedContext(hq);
            int looked = 0;
            for (int i = 0; i < Work.Count && looked < HeloWaitTargets; i++)
            {
                SortieDemand d = Work[i];
                if (!IsLightStrike(in d) || !FindHeloBase(hq, in d, out AircraftDefinition helo, out XZ pos)
                    || XZ.Distance(pos, d.Target) > CloseCasRange)
                {
                    continue;
                }
                looked++;
                string why = WhyNoHelo(hq, reserve, in eco, helo, freeSlots);
                EmitHeloCas(faction, in d, true, pos, "waiting", why == "no_fit" ? "queue" : why, freeSlots, false, false);
            }
        }

        private static void EmitHeloCas(string faction, in SortieDemand demand, bool found, XZ pos, string type, string why, float freeSlots,
            bool half, bool first)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.HeloCas);
            e.Faction = faction;
            e.A = CloseCasNames[(int)(found ? HeloCasPolicy.Judge(in demand, pos, CloseCasRange) : CloseCas.Far)];
            e.B = type;
            e.C = why;
            e.I0 = demand.RequestId;
            e.F0 = found ? (float)XZ.Distance(pos, demand.Target) : -1f;
            e.F1 = freeSlots;
            e.F2 = demand.EstimatedLossProb;
            e.F3 = half ? 1f : 0f;
            e.F4 = first ? 1f : 0f;
            e.F5 = found && HeloCasPolicy.TryRisk(in demand, pos, out float risk) ? risk : -1f;
            e.F6 = (int)demand.TargetKind;
            TraceLog.Emit(ref e, null);
        }

        private static string WhyNoHelo(FactionHQ hq, int reserve, in EconomyContext eco, AircraftDefinition helo, float freeSlots)
        {
            if (helo == null)
            {
                return "no_base";
            }
            if (!TrySource(hq, helo, reserve, in eco, out HullSource source) || source.LastReserve)
            {
                return "stock";
            }
            if (source.HullPurchaseCost > 0.001f && eco.Posture != BudgetPosture.Flush)
            {
                return "buy";
            }
            if (!CanOfferCombatHelo(hq))
            {
                return "cap";
            }
            return freeSlots + 0.001f < HeloCasPolicy.MinFreeSlots ? "slot" : "no_fit";
        }
    }
}

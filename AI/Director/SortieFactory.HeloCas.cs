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

        /// <summary>Largest distance from the airbase to a close target, m; 0 = the rule is off.</summary>
        private static float CloseCasRange => DirectorConfig.HeloCloseCas.Value ? DirectorConfig.HeloCloseCasRangeMeters.Value : 0f;

        /// <summary>A whole slot is not free, but an attack helicopter may start for a close target (<see cref="HeloCasPolicy.MinFreeSlots"/>).</summary>
        private static bool FitsHalfSlot(DeployPlan plan, AircraftDefinition def)
        {
            return CloseCasRange > 0f && Classify(def) == AirframeClass.CombatHelo
                && SortieGates.CanFitSlot(plan.RemainingSlots, HeloCasPolicy.MinFreeSlots, plan.PhysicalTotal, plan.MaxPhysical);
        }

        /// <summary>An open demand is a close target for a helicopter from <paramref name="ab"/>.</summary>
        private static bool HasCloseCas(Airbase ab)
        {
            XZ pos = AirbasePos(ab);
            for (int i = 0; i < Work.Count; i++)
            {
                SortieDemand d = Work[i];
                if (HeloCasPolicy.Judge(in d, XZ.Distance(pos, d.Target), CloseCasRange) == CloseCas.Close)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>One event per launched strike: was it a close target, and if so, what kept the attack helicopters away.</summary>
        private static void TraceHeloCas(FactionHQ hq, DeployPlan plan, string faction, in SortieDemand demand, in SortieOption option,
            AircraftDefinition flown, float freeSlots)
        {
            if (demand.Role != MissionType.Strike || demand.Stratobomb)
            {
                return;
            }
            double nearest = double.PositiveInfinity;
            AircraftDefinition helo = null;
            for (int t = 0; t < DeployTypes.Count; t++)
            {
                AircraftDefinition def = DeployTypes[t];
                if (def == null || Classify(def) != AirframeClass.CombatHelo || !IsCombatant(def))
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
                    double dist = XZ.Distance(AirbasePos(ab), demand.Target);
                    if (dist < nearest)
                    {
                        nearest = dist;
                        helo = def;
                    }
                }
            }
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.HeloCas);
            e.Faction = faction;
            e.A = CloseCasNames[(int)HeloCasPolicy.Judge(in demand, nearest, CloseCasRange)];
            e.B = flown.unitName;
            e.C = option.AttackHelo ? "flown" : WhyNoHelo(hq, plan, helo, freeSlots);
            e.I0 = demand.RequestId;
            e.F0 = helo != null ? (float)nearest : -1f;
            e.F1 = freeSlots;
            e.F2 = demand.EstimatedLossProb;
            e.F3 = option.CloseCasOnly ? 1f : 0f;
            TraceLog.Emit(ref e, null);
        }

        private static string WhyNoHelo(FactionHQ hq, DeployPlan plan, AircraftDefinition helo, float freeSlots)
        {
            if (helo == null)
            {
                return "no_base";
            }
            if (!TrySource(hq, helo, plan.Reserve, in plan.Eco, out HullSource source) || source.LastReserve)
            {
                return "stock";
            }
            if (source.HullPurchaseCost > 0.001f && plan.Eco.Posture != BudgetPosture.Flush)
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

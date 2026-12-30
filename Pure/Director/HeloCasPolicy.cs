using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>What a low attack helicopter from one airbase meets on its way to a target and at its firing point.</summary>
    public struct HeloRisk
    {
        public XZ Airbase;
        /// <summary>Highest air-defence risk on the way, terrain included, 0..1.</summary>
        public float Risk;
    }

    /// <summary>Why a strike is or is not close support for an attack helicopter.</summary>
    public enum CloseCas : byte
    {
        /// <summary>An attack helicopter from this airbase should fly it.</summary>
        Close,
        Off,
        /// <summary>Not a strike on ground units: another role, a stratobombing, a ship, a building, a stand-off target.</summary>
        Task,
        RadarSam,
        Risk,
        Far,
    }

    /// <summary>
    /// CH1 (tracker #145): light ground targets near an own helibase belong to attack helicopters. The general score never gives them one:
    /// jets are worth several times more per sortie and lose little for distance.
    /// </summary>
    public static class HeloCasPolicy
    {
        public const float DefaultRange = 15000f;

        /// <summary>
        /// Highest <see cref="HeloRisk.Risk"/>; without a risk map the highest <see cref="SortieDemand.EstimatedLossProb"/>: two IR SAMs, or
        /// one and enemy aircraft.
        /// </summary>
        public const float MaxLossProb = 0.30f;

        /// <summary>Distance from which a helicopter fires, m: inside the reach of its missiles, outside that of short-range IR SAMs and guns.</summary>
        public const float AttackDistance = 7000f;

        /// <summary>An entry of <see cref="SortieDemand.HeloRisks"/> belongs to the airbase within this distance (a carrier moves), m.</summary>
        private const double SameAirbase = 500.0;

        /// <summary>
        /// Free AI slots from which a helicopter may take off for such a target. It counts as a whole aircraft, so the limit is exceeded by
        /// half a slot at most, and nothing else starts until that is made up. Else every freed half slot goes to a UCAV.
        /// </summary>
        public const float MinFreeSlots = 0.5f;

        /// <summary>
        /// Whether the strike is close support for a helicopter from <paramref name="airbase"/>. With a risk for that airbase
        /// (<see cref="SortieDemand.HeloRisks"/>) only this decides about the air defence. A SAM of 50 km covers half the front on paper, but
        /// behind the terrain it does not see a low helicopter.
        /// </summary>
        public static CloseCas Judge(in SortieDemand d, XZ airbase, float range)
        {
            if (!(range > 0f))
            {
                return CloseCas.Off;
            }
            bool known = TryRisk(in d, airbase, out float risk);
            if (d.Role != MissionType.Strike || d.Stratobomb || !IsLight(known ? d.TargetKind : d.Kind))
            {
                return CloseCas.Task;
            }
            if (!known && d.TargetProfile.HasRadarSam && !d.TargetProfile.SuppressedBySead)
            {
                return CloseCas.RadarSam;
            }
            if ((known ? risk : d.EstimatedLossProb) > MaxLossProb)
            {
                return CloseCas.Risk;
            }
            return XZ.Distance(airbase, d.Target) <= range ? CloseCas.Close : CloseCas.Far;
        }

        public static bool IsLight(StrikeKind kind) => kind == StrikeKind.AntiArmor || kind == StrikeKind.General;

        public static bool TryRisk(in SortieDemand d, XZ airbase, out float risk)
        {
            for (int i = 0; d.HeloRisks != null && i < d.HeloRisks.Count; i++)
            {
                if (XZ.Distance(d.HeloRisks[i].Airbase, airbase) <= SameAirbase)
                {
                    risk = d.HeloRisks[i].Risk;
                    return true;
                }
            }
            risk = 0f;
            return false;
        }

        /// <summary>
        /// The demand as a helicopter from <paramref name="airbase"/> meets it: the target itself, without the radar SAMs that do not see it.
        /// Unchanged when the risk is not known.
        /// </summary>
        public static SortieDemand AsSeenBy(in SortieDemand d, XZ airbase)
        {
            SortieDemand h = d;
            if (!TryRisk(in d, airbase, out float risk))
            {
                return h;
            }
            h.Kind = d.TargetKind;
            h.ThreatRange = 0f;
            h.Contested = false;
            h.TargetProfile.RadarSamCount = 0;
            h.TargetProfile.MaxRadarSamRange = 0f;
            h.EstimatedLossProb = risk > 0.08f ? risk : 0.08f;
            return h;
        }

        /// <summary>
        /// The threat and kind by which an airborne aircraft is judged able to fly a strike. A long-range SAM asks planes for stand-off
        /// weapons; an attack helicopter comes in low and keeps out of the SAM's sight by its route, so it needs none for a light target.
        /// True when changed.
        /// </summary>
        public static bool StrikeTerms(bool attackHelo, StrikeKind targetKind, ref float threatRange, ref StrikeKind kind)
        {
            if (!attackHelo || !IsLight(targetKind))
            {
                return false;
            }
            threatRange = 0f;
            kind = targetKind;
            return true;
        }

        /// <summary>
        /// The demands to serve before all others while no attack helicopter flies: close targets, for helicopters only, behind the AWACS and
        /// missile defence that already stood before them. False = no close target, or nothing to fly it.
        /// </summary>
        public static bool HeloFirst(IReadOnlyList<SortieDemand> work, IReadOnlyList<SortieOption> options, float range, List<SortieDemand> first)
        {
            first.Clear();
            bool found = false;
            for (int i = 0; i < work.Count; i++)
            {
                SortieDemand d = work[i];
                if (d.Role == MissionType.Awacs || d.LaserBmd || d.MissileDefence)
                {
                    first.Add(d);
                    continue;
                }
                for (int o = 0; o < options.Count; o++)
                {
                    if (options[o].AttackHelo && Judge(in d, options[o].AirbasePos, range) == CloseCas.Close)
                    {
                        d.HeloOnly = true;
                        first.Add(d);
                        found = true;
                        break;
                    }
                }
            }
            return found;
        }
    }
}

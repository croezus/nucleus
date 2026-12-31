using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>A free faction aircraft the director may task.</summary>
    public struct PlanCandidate
    {
        public uint Id;
        public XZ Pos;
        /// <summary>Planning speed (cruise), m/s.</summary>
        public float Speed;
        public Capability Cap;
        /// <summary>Phase 11: the type's role weights (<see cref="HasRoles"/> false = suitability 1).</summary>
        public RoleWeights Roles;
        public bool HasRoles;
        /// <summary>Phase 11: the type's fuel data and the fuel on board, kg (unknown spec = no fuel check).</summary>
        public FuelSpec Fuel;
        public float FuelKg;
        /// <summary>Optional request ID and role this candidate was specifically spawned for (0 / None = general pool).</summary>
        public int SpawnRequestId;
        public MissionType SpawnRole;
        /// <summary>The operation its last target belonged to, for a short time (0 = none).</summary>
        public int OperationId;
        /// <summary>0.22.9: true for combat helicopters (excluded from dedicated CAP/Escort and range-gated).</summary>
        public bool IsHelo;
        /// <summary>CH1: a pure combat helicopter (<see cref="HeloCasPolicy"/>), not a gunship.</summary>
        public bool AttackHelo;
        /// <summary>True for support/EW/AWACS/bomber airframes (Medusa, Mercator, Darkreach) excluded from CAP/Escort/Intercept.</summary>
        public bool IsSupportAirframe;
        /// <summary>Airframe and price against the median type for <see cref="AirRoleWorth"/> (0 = not weighed).</summary>
        public AirframeKinematics Kinematics;
        public float WorthCost;
        /// <summary>SP3: its SEAD package just ended with anti-radar missiles left and there is other SEAD work: no air task.</summary>
        public bool KeepForSead;
        /// <summary>PC1: requests that were too dangerous for it a moment ago, null = none.</summary>
        public RefusedRequests Refused;
    }

    /// <summary>A package slot to fill: role (or its alternative), how many, how many are required for the package to fly.</summary>
    public struct SlotNeed
    {
        public MissionType Role;
        public MissionType Alternative;
        public int Count;
        public int MinCount;

        public SlotNeed(MissionType role, int count, int minCount, MissionType alternative = MissionType.None)
        {
            Role = role;
            Alternative = alternative;
            Count = count;
            MinCount = minCount;
        }
    }

    public struct SlotPick
    {
        public MissionType Role;
        public uint Id;
        public float Score;
        public float Eta;
    }

    /// <summary>
    /// ROADMAP phase 5 item 4: builds a package for a request — strike + SEAD / SOJ (when the check asked for it) + escort (when enemy
    /// aircraft are around) — and fills it from free aircraft, best fit nearest first (F4 "divert someone already airborne").
    /// </summary>
    public static class PackagePlanner
    {
        /// <summary>The slots a request needs, scarce roles first (they are filled in this order).</summary>
        public static void Needs(MissionType type, CheckVerdict verdict, int strikeCount, bool escort, int escortCount, int capCount, List<SlotNeed> needs)
            => Needs(type, verdict, strikeCount, escort, escortCount, capCount, needs, needSojForSead: false);

        /// <summary>
        /// The slots a request needs, scarce roles first (they are filled in this order).
        /// When <paramref name="needSojForSead"/> is true on a standalone <see cref="MissionType.Sead"/> request
        /// against a heavy radar SAM, requests a combined SOJ + SEAD package (with SOJ optional if a self-jamming
        /// SEAD platform fills the SEAD slot or no SOJ is free). <paramref name="seadPair"/> asks for a second SEAD aircraft (optional:
        /// the package flies with one) wherever the request has a jammed radar SAM to deal with. <paramref name="radarCover"/>: a radar SAM
        /// covers a strike that is safe enough without SEAD; one SEAD and one jammer may join it, after the strikers are chosen.
        /// <paramref name="interceptCount"/>: interceptors wanted (one is enough to fly).
        /// </summary>
        public static void Needs(MissionType type, CheckVerdict verdict, int strikeCount, bool escort, int escortCount, int capCount, List<SlotNeed> needs, bool needSojForSead, bool seadPair = false, bool radarCover = false,
            int interceptCount = 1)
        {
            needs.Clear();
            switch (type)
            {
                case MissionType.Strike:
                    if (verdict == CheckVerdict.NeedSead)
                    {
                        needs.Add(new SlotNeed(MissionType.Sead, seadPair ? 2 : 1, 1, MissionType.Soj));
                        needs.Add(new SlotNeed(MissionType.Soj, 1, 0));
                    }
                    needs.Add(new SlotNeed(MissionType.Strike, Math.Max(1, strikeCount), 1));
                    if (radarCover && verdict == CheckVerdict.Accept)
                    {
                        needs.Add(new SlotNeed(MissionType.Sead, 1, 0));
                        needs.Add(new SlotNeed(MissionType.Soj, 1, 0));
                    }
                    if (escort && escortCount > 0)
                    {
                        needs.Add(new SlotNeed(MissionType.Escort, escortCount, 0));
                    }
                    break;
                case MissionType.Cap:
                    needs.Add(new SlotNeed(MissionType.Cap, Math.Max(1, capCount), 1));
                    break;
                case MissionType.Intercept:
                    needs.Add(new SlotNeed(MissionType.Intercept, Math.Max(1, interceptCount), 1));
                    break;
                case MissionType.Escort: // of one own aircraft (HvtPolicy)
                    needs.Add(new SlotNeed(MissionType.Escort, 1, 1));
                    break;
                case MissionType.Sead:
                    needs.Add(new SlotNeed(MissionType.Sead, seadPair && needSojForSead ? 2 : 1, 1));
                    if (needSojForSead)
                    {
                        needs.Add(new SlotNeed(MissionType.Soj, 1, 0));
                    }
                    if (escort && escortCount > 0)
                    {
                        needs.Add(new SlotNeed(MissionType.Escort, escortCount, 0));
                    }
                    break;
                case MissionType.Soj:
                case MissionType.Awacs:
                    needs.Add(new SlotNeed(type, 1, 1));
                    break;
            }
        }

        /// <summary>
        /// Takes the stand-off jammer out of the needs of a strike or SEAD package. <paramref name="keepAlternative"/>: one may still stand in
        /// for a missing SEAD aircraft.
        /// </summary>
        public static void WithoutJammer(List<SlotNeed> needs, bool keepAlternative = false)
        {
            for (int i = needs.Count - 1; i >= 0; i--)
            {
                SlotNeed n = needs[i];
                if (n.Role == MissionType.Soj)
                {
                    needs.RemoveAt(i);
                }
                else if (n.Alternative == MissionType.Soj && !keepAlternative)
                {
                    n.Alternative = MissionType.None;
                    needs[i] = n;
                }
            }
        }

        /// <summary>
        /// Fills <paramref name="needs"/> from <paramref name="candidates"/> (each used once). Score = fit / (1 + distance / scale).
        /// Unfilled counts go to <paramref name="unfilled"/>. Returns true when every slot has at least its minimum.
        /// A package never gets more than one stand-off jammer, whichever slot it came from.
        /// <paramref name="targetKind"/>: what the target of a strike is without the SAMs over it, for attack helicopters launched for the
        /// request or within <paramref name="closeCasRange"/> of the target (<see cref="HeloCasPolicy.StrikeTerms"/>).
        /// </summary>
        public static bool Fill(IReadOnlyList<SlotNeed> needs, IReadOnlyList<PlanCandidate> candidates, XZ target, float threatRange,
            float distanceScale, List<SlotPick> picks, List<SlotNeed> unfilled, RoleTuning? roles = null, FuelTuning? fuel = null,
            bool contested = false, StrikeKind strikeKind = StrikeKind.General, int requestId = 0,
            float maxCombatHeloRange = 0f, float maxHeloInterceptRange = 15000f,
            bool requireLongAa = false, bool hasAvoidOrigin = false, XZ avoidOrigin = default,
            bool laserBmd = false, int operationId = 0, bool shortMissilesRtb = true,
            StrikeKind? targetKind = null, float closeCasRange = 0f)
        {
            picks.Clear();
            unfilled.Clear();
            bool ok = true;
            bool seadPair = false;
            for (int n = 0; n < needs.Count; n++)
            {
                seadPair |= needs[n].Role == MissionType.Sead && needs[n].Count > 1;
            }
            for (int n = 0; n < needs.Count; n++)
            {
                SlotNeed need = needs[n];
                // If an optional SOJ slot follows a SEAD slot that was already filled by a self-jamming SEAD aircraft
                // (e.g. EW-25 Medusa carrying ARADs + Jamming Pod), no separate SOJ escort is needed. A SEAD pair still takes a free jammer:
                // one that shoots cannot keep jamming for the other.
                if (!seadPair && need.Role == MissionType.Soj && need.MinCount == 0 && HasSelfJammingSead(picks, candidates))
                {
                    continue;
                }
                if (need.Role == MissionType.Soj && Has(picks, MissionType.Soj))
                {
                    continue; // the SEAD slot already took the jammer
                }
                int got = 0;
                for (int k = 0; k < need.Count; k++)
                {
                    bool alternativeOpen = need.Alternative != MissionType.None
                        && !(need.Alternative == MissionType.Soj && Has(picks, MissionType.Soj));
                    int best = -1;
                    float bestScore = 0f;
                    MissionType bestRole = MissionType.None;
                    for (int c = 0; c < candidates.Count; c++)
                    {
                        if (Used(picks, candidates[c].Id))
                        {
                            continue;
                        }
                        Capability cap = candidates[c].Cap;
                        if (laserBmd && !cap.HasBmdLaser)
                        {
                            continue;
                        }
                        if (requireLongAa && cap.LongAaStores <= 0)
                        {
                            continue;
                        }
                        bool suppressed = Has(picks, MissionType.Sead) || Has(picks, MissionType.Soj);
                        MissionType role = need.Role;
                        float threat = threatRange;
                        StrikeKind kind = strikeKind;
                        if (targetKind.HasValue && (XZ.Distance(candidates[c].Pos, target) <= closeCasRange
                            || (requestId != 0 && candidates[c].SpawnRequestId == requestId)))
                        {
                            HeloCasPolicy.StrikeTerms(candidates[c].AttackHelo, targetKind.Value, ref threat, ref kind);
                        }
                        float fit = laserBmd
                            ? (cap.Radome ? cap.Fit(MissionType.Awacs, 0f) : 1.5f)
                            : role == MissionType.Strike && !cap.CanFlyStrike(threat, kind, suppressed)
                                ? 0f
                                : cap.Fit(role, role == MissionType.Strike ? threat : threatRange, kind);
                        if (fit <= 0f && !laserBmd && alternativeOpen)
                        {
                            role = need.Alternative;
                            fit = role == MissionType.Strike && !cap.CanFlyStrike(threat, kind, suppressed)
                                ? 0f
                                : cap.Fit(role, role == MissionType.Strike ? threat : threatRange, kind);
                        }
                        PlanCandidate pc0 = candidates[c];
                        if (requestId != 0 && pc0.Refused != null && pc0.Refused.Has(requestId))
                        {
                            continue;
                        }
                        if (fit <= 0f && !laserBmd)
                        {
                            fit = AirRoleWorth.FallbackFit(role, in cap, in pc0.Kinematics, pc0.WorthCost, shortMissilesRtb);
                        }
                        if (fit <= 0f)
                        {
                            continue;
                        }
                        double dist = XZ.Distance(candidates[c].Pos, target);
                        if (!laserBmd && pc0.IsSupportAirframe && (role == MissionType.Cap || role == MissionType.Escort || role == MissionType.Intercept))
                        {
                            continue;
                        }
                        if (pc0.KeepForSead && (role == MissionType.Cap || role == MissionType.Escort || role == MissionType.Intercept))
                        {
                            continue;
                        }
                        if (pc0.IsHelo)
                        {
                            if (role == MissionType.Cap || role == MissionType.Escort || role == MissionType.Intercept)
                            {
                                continue;
                            }
                            if (maxCombatHeloRange > 0f && dist > maxCombatHeloRange)
                            {
                                continue;
                            }
                        }
                        if (fuel.HasValue && pc0.Fuel.Known)
                        {
                            FuelTuning ft = fuel.Value;
                            if (!FuelPlan.Enough(in pc0.Fuel, pc0.FuelKg, role, dist, in ft))
                            {
                                continue; // phase 11: not enough fuel for this mission (out, the allowance, back, the reserve)
                            }
                        }
                        float suit = 1f;
                        if (roles.HasValue && pc0.HasRoles)
                        {
                            RoleTuning rt = roles.Value;
                            suit = AirframeRoles.Suitability(in pc0.Roles, role, contested, in rt);
                        }
                        float score = (float)(fit * suit / (1.0 + dist / Math.Max(1f, distanceScale)));
                        if (requireLongAa)
                        {
                            score *= 1f + 0.12f * Math.Min(cap.LongAaStores, 6);
                        }
                        else if (!laserBmd)
                        {
                            score *= AirRoleWorth.Factor(role, in cap, in pc0.Kinematics, pc0.WorthCost);
                        }
                        if (hasAvoidOrigin)
                        {
                            score *= AwacsCounterPolicy.AxisSeparationFactor(target, avoidOrigin, pc0.Pos);
                        }
                        if (requestId != 0 && pc0.SpawnRequestId != 0)
                        {
                            if (pc0.SpawnRequestId == requestId && pc0.SpawnRole == role)
                            {
                                score *= 3.0f;
                            }
                            else if (pc0.SpawnRequestId != requestId)
                            {
                                score *= 0.5f;
                            }
                        }
                        if (operationId != 0 && pc0.OperationId == operationId)
                        {
                            score *= 2.0f; // it stays with its operation
                        }
                        if (score > bestScore || (score == bestScore && best >= 0 && candidates[c].Id < candidates[best].Id))
                        {
                            best = c;
                            bestScore = score;
                            bestRole = role;
                        }
                    }
                    if (best < 0)
                    {
                        break;
                    }
                    PlanCandidate pc = candidates[best];
                    picks.Add(new SlotPick
                    {
                        Role = bestRole,
                        Id = pc.Id,
                        Score = bestScore,
                        Eta = (float)(XZ.Distance(pc.Pos, target) / Math.Max(50f, pc.Speed)),
                    });
                    got++;
                }
                if (got < need.Count)
                {
                    unfilled.Add(new SlotNeed(need.Role, need.Count - got, Math.Max(0, need.MinCount - got), need.Alternative));
                }
                if (got < need.MinCount)
                {
                    ok = false;
                }
            }
            return ok;
        }

        public static bool Has(List<SlotPick> picks, MissionType role)
        {
            for (int i = 0; i < picks.Count; i++)
            {
                if (picks[i].Role == role)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool HasSelfJammingSead(List<SlotPick> picks, IReadOnlyList<PlanCandidate> candidates)
        {
            for (int i = 0; i < picks.Count; i++)
            {
                if (picks[i].Role != MissionType.Sead)
                {
                    continue;
                }
                uint id = picks[i].Id;
                for (int c = 0; c < candidates.Count; c++)
                {
                    if (candidates[c].Id == id && candidates[c].Cap.Jammer)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool Used(List<SlotPick> picks, uint id)
        {
            for (int i = 0; i < picks.Count; i++)
            {
                if (picks[i].Id == id)
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// ROADMAP phase 5 item 5: a rendezvous point short of the target, push time = the slowest member's arrival + a margin, SEAD /
    /// SOJ ahead of the strike. On a small map (everyone already near the rendezvous) the push is immediate.
    /// </summary>
    public static class PushTiming
    {
        /// <summary>
        /// The point on the line target → <paramref name="from"/> at <paramref name="standoff"/> from the target; <paramref name="from"/>
        /// itself when it is already closer.
        /// </summary>
        public static XZ Rendezvous(XZ from, XZ target, float standoff)
        {
            double d = XZ.Distance(from, target);
            if (d <= standoff || d < 1.0)
            {
                return from;
            }
            double t = standoff / d;
            return new XZ(target.X + (from.X - target.X) * t, target.Z + (from.Z - target.Z) * t);
        }

        /// <summary>The point at <paramref name="standoff"/> from the target on the side of <paramref name="from"/>, also when that is closer.</summary>
        public static XZ Holding(XZ from, XZ target, float standoff)
        {
            double d = XZ.Distance(from, target);
            if (d < 1.0)
            {
                return from;
            }
            double t = standoff / d;
            return new XZ(target.X + (from.X - target.X) * t, target.Z + (from.Z - target.Z) * t);
        }

        /// <summary>
        /// How far from the target a package waits: the shortest distance from <paramref name="min"/> on, along the line target →
        /// <paramref name="from"/>, where the whole holding orbit (<paramref name="orbit"/>, m) has at most <paramref name="maxRisk"/>.
        /// <paramref name="max"/> when there is none.
        /// </summary>
        public static float SafeStandoff(XZ from, XZ target, float min, float max, float orbit, float maxRisk, Func<XZ, float> risk)
        {
            double length = XZ.Distance(from, target);
            if (min >= max || length < 1.0)
            {
                return max;
            }
            double ux = (from.X - target.X) / length;
            double uz = (from.Z - target.Z) / length;
            for (float d = min; d < max; d += StandoffStep)
            {
                if (OrbitRisk(new XZ(target.X + ux * d, target.Z + uz * d), orbit, risk) <= maxRisk)
                {
                    return d;
                }
            }
            return max;
        }

        private const float StandoffStep = 2500f;
        private const int OrbitSamples = 8;

        private static float OrbitRisk(XZ centre, float orbit, Func<XZ, float> risk)
        {
            float worst = risk(centre);
            for (int i = 0; i < OrbitSamples; i++)
            {
                double a = 2.0 * Math.PI * i / OrbitSamples;
                worst = Math.Max(worst, risk(new XZ(centre.X + Math.Cos(a) * orbit, centre.Z + Math.Sin(a) * orbit)));
            }
            return worst;
        }

        /// <summary>
        /// Standoff orbit distance for a pushed SEAD sortie: holds just outside the threat's SAM ring (or 12 km for unarmed
        /// radars), capped at 75% of the ARM's max range so long-range ARMs (e.g. 60 km ARAD-116) advance into effective launch
        /// and radar-provocation distance instead of orbiting at their spawn airbase.
        /// </summary>
        public static float SeadStandoff(float weaponRange, float threatRange)
        {
            float cap = Math.Max(10000f, weaponRange * 0.75f);
            float desired = threatRange > 0f ? threatRange + 4000f : 12000f;
            return Math.Max(10000f, Math.Min(desired, cap));
        }

        /// <summary>
        /// Push time for members whose times to the rendezvous are <paramref name="etas"/> (s): <c>now + max(eta) + margin</c>,
        /// capped at <paramref name="maxWait"/>; <c>now</c> when every member is within <paramref name="immediateEta"/>.
        /// </summary>
        public static double Push(double now, IReadOnlyList<float> etas, float margin, float maxWait, float immediateEta)
        {
            float max = 0f;
            for (int i = 0; i < etas.Count; i++)
            {
                max = Math.Max(max, etas[i]);
            }
            if (max <= immediateEta)
            {
                return now;
            }
            return now + Math.Min(max + margin, maxWait);
        }
    }
}

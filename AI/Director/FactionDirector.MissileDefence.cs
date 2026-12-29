using System;
using System.Collections.Generic;
using Nucleus.Core;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// Fighters against missile salvos (Piledrivers, cruise missiles): as many as the salvo is worth, waiting near the point it flies at, each
    /// with a missile of its own.
    /// </summary>
    internal static partial class FactionDirector
    {
        private static readonly List<Package> SalvoPackages = new List<Package>(4);
        private static readonly List<uint> SalvoTaken = new List<uint>(4);

        /// <summary>The defended point an incoming missile flies at, as of the faction's last tick.</summary>
        internal static bool TryGetMissileAim(FactionHQ hq, uint missileId, out XZ aim)
        {
            aim = default;
            DirectorState s = StateOf(hq);
            return s != null && s.MissileAims.TryGetValue(missileId, out aim);
        }

        private const string MissilePatrol = "support:missile_patrol";
        private const float MissilePatrolPriority = 90f;

        /// <summary>
        /// Tracker #138, the last resort: no Mercator can be had, so two fighters with long-range missiles wait over the most valuable own objects.
        /// A salvo takes them as any other CAP (<see cref="ReinforceSalvos"/>, <see cref="TryFillWithReassign"/>).
        /// </summary>
        private static void ProduceMissilePatrol(DirectorState s, float capWeight, double now)
        {
            if (!s.LaserSupply)
            {
                s.LaserSupplySince = double.NaN;
            }
            else if (double.IsNaN(s.LaserSupplySince))
            {
                s.LaserSupplySince = now;
            }
            double supplyFor = double.IsNaN(s.LaserSupplySince) ? 0.0 : now - s.LaserSupplySince;
            bool allowed = DirectorConfig.AllowCap == null || DirectorConfig.AllowCap.Value;
            if (!allowed || !LaserDuty.WantsPatrol(s.LaserWanted, s.LaserSupply, s.MissilePatrol, supplyFor)
                || !LaserDuty.TryPatrolPoint(FriendlyHvtPoints, s.MissilePatrol, s.MissilePatrolPoint, out XZ point))
            {
                s.MissilePatrol = false;
                return;
            }
            s.MissilePatrol = true;
            s.MissilePatrolPoint = point;
            XZ station = SafeCapStation(s.Hq, point, NearestAirbase(s.Hq, point), pullToFrontline: false);
            MissionRequest r = Upsert(s, MissionType.Cap, 0, MissilePatrol, station, MissilePatrolPriority * capWeight, RequestSource.Director, now);
            r.MinAaRange = MissileIntercept.MinAaRangeMeters;
        }

        /// <summary>How many more interceptors this salvo may have: by its size, and by what the faction has out already.</summary>
        private static int SalvoSlots(DirectorState s, MissionRequest r)
        {
            int own = 0;
            int all = 0;
            for (int i = 0; i < s.Packages.Count; i++)
            {
                Package pkg = s.Packages[i];
                if (pkg.Request.IsSalvo)
                {
                    all += pkg.Members.Count;
                    own += ReferenceEquals(pkg.Request, r) ? pkg.Members.Count : 0;
                }
            }
            return Math.Min(MissileIntercept.InterceptorsFor(r.SalvoIds.Count) - own, DirectorConfig.MaxTbmInterceptors.Value - all);
        }

        /// <summary>Free aircraft good enough for a missile intercept: the pilot's skill and the range of the A-A missiles.</summary>
        private static List<PlanCandidate> SalvoPool(MissionRequest r)
        {
            float minSkill = DirectorConfig.TbmInterceptMinSkill.Value;
            TbmCandidatesScratch.Clear();
            for (int i = 0; i < Candidates.Count; i++)
            {
                if (Candidates[i].Cap.AaRange >= r.MinAaRange && CandidateBots.TryGetValue(Candidates[i].Id, out BotState bot)
                    && bot.Aircraft != null && bot.Tactics.Skill >= minSkill)
                {
                    TbmCandidatesScratch.Add(Candidates[i]);
                }
            }
            return TbmCandidatesScratch;
        }

        /// <summary>A salvo is seen missile by missile: the interceptors it still lacks join the first one in flight.</summary>
        private static void ReinforceSalvos(DirectorState s, bool reassignOn, double now)
        {
            SalvoPackages.Clear(); // a reassignment below can end other packages
            for (int i = 0; i < s.Packages.Count; i++)
            {
                if (s.Packages[i].Request.IsSalvo)
                {
                    SalvoPackages.Add(s.Packages[i]);
                }
            }
            for (int i = 0; i < SalvoPackages.Count; i++)
            {
                Package pkg = SalvoPackages[i];
                MissionRequest r = pkg.Request;
                int missing = SalvoSlots(s, r);
                r.OpenSlots = missing > 0;
                if (missing <= 0)
                {
                    continue;
                }
                PackagePlanner.Needs(MissionType.Intercept, CheckVerdict.Accept, 0, false, 0, 0, Needs, needSojForSead: false, interceptCount: missing);
                bool ok = PackagePlanner.Fill(Needs, SalvoPool(r), r.PlanPos, 0f, DistanceScale, Picks, Unfilled,
                    DirectorConfig.Roles.Value ? DirectorConfig.RoleTuning : (RoleTuning?)null,
                    DirectorConfig.Fuel.Value == FuelMode.Planned ? DirectorConfig.FuelTuning : (FuelTuning?)null,
                    requestId: r.Id, shortMissilesRtb: Brain.FightWorthGate.ShortMissilesRtb);
                if (!ok && (!reassignOn || !TryFillWithReassign(s, r, now)))
                {
                    Demand(s, r, MissionType.Intercept, missing, now);
                    continue;
                }
                for (int p = 0; p < Picks.Count; p++)
                {
                    int c = CandidateIndex(Picks[p].Id);
                    if (c >= 0 && CandidateBots.TryGetValue(Picks[p].Id, out BotState bot) && bot.Aircraft != null)
                    {
                        PlanCandidate pc = Candidates[c];
                        AddMember(s, pkg, bot, Picks[p], pc.Cap, pc.Speed, now);
                        RemoveCandidate(pc.Id);
                    }
                }
                Advance(s, pkg, now);
                r.OpenSlots = SalvoSlots(s, r) > 0;
            }
            SalvoPackages.Clear();
        }

        /// <summary>The salvo goes on without its destroyed missiles: the next one leads it.</summary>
        private static void DropDeadMissiles(MissionRequest r)
        {
            for (int i = r.SalvoIds.Count - 1; i >= 0; i--)
            {
                if (!TargetAlive(r.SalvoIds[i]))
                {
                    r.SalvoIds.RemoveAt(i);
                }
            }
            if (r.SalvoIds.Count > 0 && !r.SalvoIds.Contains(r.TargetId))
            {
                r.TargetId = r.SalvoIds[0];
            }
        }

        private static uint MissileFor(Package pkg, Member m)
        {
            SalvoTaken.Clear();
            for (int k = 0; k < pkg.Members.Count; k++)
            {
                if (!ReferenceEquals(pkg.Members[k], m))
                {
                    SalvoTaken.Add(pkg.Members[k].A.TargetId);
                }
            }
            return MissileIntercept.PickMissile(m.A.TargetId, pkg.Request.SalvoIds, SalvoTaken);
        }
    }
}

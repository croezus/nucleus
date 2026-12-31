using System;
using System.Collections.Generic;
using System.Text;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;

namespace Nucleus.AI.Director
{
    internal static partial class FactionDirector
    {
        // ------------------------------------------------------------------ package slots (PackageSlots)

        /// <summary>No sortie is ordered for a slot when less than this is left of the wait, s: it could not arrive.</summary>
        private const double MinOrderSeconds = 60.0;

        /// <summary>From this AI limit a faction may hold more than one package for ordered aircraft.</summary>
        private const float SeveralOrdersLimit = 12f;

        private static readonly List<PlanCandidate> SlotPool = new List<PlanCandidate>(32);
        private static readonly List<Package> SlotPackages = new List<Package>(8);

        private static bool LateJoinOn => DirectorConfig.PackagesOn && DirectorConfig.LateJoin.Value;

        /// <summary>A radar SAM covers the target of this strike (its last check), and SEAD / jammer slots are wanted for it.</summary>
        private static bool RadarCovered(MissionRequest r)
            => r.Type == MissionType.Strike && !r.Stratobomb && r.ThreatId != 0 && r.LastSuppressibleCount > 0
                && DirectorConfig.PackagesOn && DirectorConfig.RadarCoverSlots.Value && DirectorConfig.SeadMissions.Value;

        /// <summary>The slots of a new strike package from what its plan asked for and found.</summary>
        private static void OpenPackageSlots(DirectorState s, Package pkg, double now)
        {
            MissionRequest r = pkg.Request;
            if (r.Type != MissionType.Strike || r.Stratobomb || r.Raid || !LateJoinOn)
            {
                return;
            }
            PackageSlots.Build(Needs, Picks, Unfilled, pkg.Slots);
            if (pkg.Covered)
            {
                PackageSlots.Ensure(pkg.Slots, MissionType.Sead); // left out of the needs while another package attacks the radar
            }
            OrderSlots(s, pkg, now);
            r.OpenSlots = PackageSlots.AnyFree(pkg.Slots);
        }

        /// <summary>Packages that may hold for aircraft launched for them; the others take only bots already in the air.</summary>
        private static int MaxOrderedPackages(DirectorState s)
        {
            if (!LateJoinOn || !DirectorConfig.OrderEmptySlots.Value)
            {
                return 0;
            }
            SortieFactory.FreeSlots(s.Hq, out float limit);
            int max = DirectorConfig.MaxOrderedPackages.Value;
            return limit < SeveralOrdersLimit ? Math.Min(1, max) : max;
        }

        /// <summary>One more package may order aircraft: fewer than the limit are waiting for theirs.</summary>
        private static bool RoomForMain(DirectorState s)
        {
            int n = 0;
            for (int i = 0; i < s.Packages.Count; i++)
            {
                n += s.Packages[i].Main && !s.Packages[i].Pushed ? 1 : 0;
            }
            return n < MaxOrderedPackages(s);
        }

        /// <summary>The operations choose the packages that sorties are ordered for; without them the first ones get the places.</summary>
        private static bool MayOrder(DirectorState s, MissionRequest r)
            => (!OperationsOn || r.OperationId != 0) && RoomForMain(s);

        private static bool CanOrderSuppressor(DirectorState s, MissionRequest r)
            => SortieFactory.CanSupply(s.Hq, MissionType.Sead, r.ThreatRange) || SortieFactory.CanSupply(s.Hq, MissionType.Soj, r.ThreatRange);

        /// <summary>
        /// Bots in the air take the free slots of packages that have not pushed; a main package orders sorties for what stays empty.
        /// Escort slots are filled in a second call after the plan, so that the intercepts choose their fighters first.
        /// </summary>
        private static void FillOpenSlots(DirectorState s, bool escorts, double now)
        {
            if (!LateJoinOn)
            {
                return;
            }
            SlotPackages.Clear(); // a SEAD package can end below when its aircraft moves over
            SlotPackages.AddRange(s.Packages);
            for (int i = 0; i < SlotPackages.Count; i++)
            {
                Package pkg = SlotPackages[i];
                MissionRequest r = pkg.Request;
                if (!escorts && pkg.JamLeftToOther && pkg.Slots.Count > 0 && !pkg.Pushed
                    && !HasRole(pkg, MissionType.Soj) && r.ThreatId != 0 && JammerWanted(s, r, now))
                {
                    pkg.JamLeftToOther = false; // the AWACS that covered the radar is gone
                    PackageSlots.Ensure(pkg.Slots, MissionType.Soj);
                }
                if (pkg.Pushed || pkg.Members.Count == 0 || !PackageSlots.AnyFree(pkg.Slots))
                {
                    continue;
                }
                PackageSlots.FreeNeeds(pkg.Slots, escorts, Needs);
                if (!escorts && !JammerWanted(s, r, now))
                {
                    PackagePlanner.WithoutJammer(Needs);
                }
                SlotPool.Clear();
                for (int c = 0; c < Candidates.Count && Needs.Count > 0; c++)
                {
                    PlanCandidate pc = Candidates[c];
                    if (LaunchedForThis(s, pc.SpawnRequestId, r)
                        && PackageSlots.CanJoin(now, EtaToPackage(pkg, pc.Pos, pc.Speed), pkg.Pushed, pkg.BasePush, DirectorConfig.SlotMaxWaitSeconds.Value))
                    {
                        SlotPool.Add(pc);
                    }
                }
                if (SlotPool.Count > 0)
                {
                    PackagePlanner.Fill(Needs, SlotPool, r.TargetPos, r.ThreatRange, DistanceScale, Picks, Unfilled,
                        DirectorConfig.Roles.Value ? DirectorConfig.RoleTuning : (RoleTuning?)null,
                        DirectorConfig.Fuel.Value == FuelMode.Planned ? DirectorConfig.FuelTuning : (FuelTuning?)null,
                        Contested(r), EffectiveStrikeKind(r), r.Id,
                        DirectorConfig.MaxCombatHeloRangeMeters.Value, DirectorConfig.MaxHeloInterceptRangeMeters.Value,
                        operationId: r.OperationId, shortMissilesRtb: Brain.FightWorthGate.ShortMissilesRtb,
                        targetKind: TargetKindOf(r), closeCasRange: SortieFactory.CloseCasRange);
                    for (int p = 0; p < Picks.Count; p++)
                    {
                        int c = CandidateIndex(Picks[p].Id);
                        if (c >= 0 && CandidateBots.TryGetValue(Picks[p].Id, out BotState bot) && bot.Aircraft != null)
                        {
                            PlanCandidate pc = Candidates[c];
                            Join(s, pkg, bot, Picks[p], pc.Cap, pc.Speed, EtaToPackage(pkg, pc.Pos, pc.Speed), now);
                            RemoveCandidate(pc.Id);
                        }
                    }
                }
                if (!escorts)
                {
                    TakeOverSead(s, pkg, now);
                    OrderSlots(s, pkg, now);
                }
                r.OpenSlots = PackageSlots.AnyFree(pkg.Slots);
            }
            SlotPackages.Clear();
        }

        /// <summary>A bot launched for another live request goes there, unless that request is the SEAD of this strike's radar.</summary>
        private static bool LaunchedForThis(DirectorState s, int spawnRequestId, MissionRequest r)
        {
            if (spawnRequestId == 0 || spawnRequestId == r.Id)
            {
                return true;
            }
            MissionRequest other = s.Queue.Find(spawnRequestId);
            return other != null && other.Type == MissionType.Sead && r.ThreatId != 0 && other.TargetId == r.ThreatId;
        }

        private static float EtaToPackage(Package pkg, XZ from, float speed)
            => (float)(XZ.Distance(from, pkg.HasRendezvous ? pkg.Rendezvous : pkg.Request.TargetPos) / Math.Max(50f, speed));

        private static bool JammerWanted(DirectorState s, MissionRequest r, double now)
            => r.ThreatId != 0 && JammerOn(s, r.ThreatId, r.Id) == null
                && (ClaimCover(s, r.ThreatId, r.Id, now) == 0
                    || (r.LastVerdict == CheckVerdict.NeedSead && !AnyRoleCapable(s, MissionType.Sead, r.ThreatRange)))
                && TrySojStation(s, null, r.ThreatId, ThreatPos(s, r), out _);

        /// <summary>The package of the separate SEAD request for this radar, or null.</summary>
        private static Package SeadPackageOn(DirectorState s, uint radarId)
        {
            for (int i = 0; i < s.Packages.Count && radarId != 0; i++)
            {
                Package p = s.Packages[i];
                if (p.Request.Type == MissionType.Sead && !p.Request.Raid && p.Request.TargetId == radarId && HasRole(p, MissionType.Sead))
                {
                    return p;
                }
            }
            return null;
        }

        /// <summary>A strike package has a SEAD aircraft for this radar, or ordered one: a separate SEAD request for it would double the work.</summary>
        private static bool CoveredByPackage(DirectorState s, uint radarId)
        {
            for (int i = 0; i < s.Packages.Count && radarId != 0; i++)
            {
                Package p = s.Packages[i];
                if (p.Request.Type != MissionType.Strike || p.Request.ThreatId != radarId)
                {
                    continue;
                }
                PackageSlot slot = PackageSlots.FreeOf(p.Slots, MissionType.Sead);
                if (HasRole(p, MissionType.Sead) || (slot != null && slot.State == SlotState.Ordered))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The SEAD aircraft on its own way to this strike's radar takes the free SEAD slot. One that has fired, is fighting or would come
        /// too late is left alone.
        /// </summary>
        private static void TakeOverSead(DirectorState s, Package pkg, double now)
        {
            MissionRequest r = pkg.Request;
            if (HasRole(pkg, MissionType.Sead) || PackageSlots.FreeOf(pkg.Slots, MissionType.Sead) == null)
            {
                return;
            }
            Package old = SeadPackageOn(s, r.ThreatId);
            if (old == null)
            {
                return;
            }
            for (int k = 0; k < old.Members.Count; k++)
            {
                Member m = old.Members[k];
                BotState bot = BotRegistry.FindById(m.BotId);
                if (m.Role != MissionType.Sead || bot == null || bot.Aircraft == null || bot.DeathReported || bot.Brain.ShouldRtb
                    || Element.ElementController.Busy(bot) || Pure.Brain.BrainModes.IsFighting(bot.Brain.Mode))
                {
                    continue;
                }
                Capability cap = CapabilityReader.Of(bot.Aircraft);
                XZ pos = BotPos(m.BotId, r.TargetPos);
                XZ radar = ThreatPos(s, r);
                // Already past the rendezvous on its way to the radar: it is not called back.
                float eta = XZ.Distance(pos, radar) <= XZ.Distance(pkg.Rendezvous, radar) ? 0f : EtaToPackage(pkg, pos, m.Speed);
                if (RiskRoutes.TrySeadPoint(bot, r.ThreatId, radar, m.Range, out XZ launch))
                {
                    eta = (float)(XZ.Distance(pos, launch) / Math.Max(50f, m.Speed)); // it waits there, not at the rendezvous
                }
                if (cap.ArmStores < m.StartArms || !PackageSlots.CanJoin(now, eta, pkg.Pushed, pkg.BasePush, DirectorConfig.SlotMaxWaitSeconds.Value))
                {
                    continue;
                }
                float speed = m.Speed;
                DetachForReassign(s, old, bot, r, now);
                Join(s, pkg, bot, new SlotPick { Role = MissionType.Sead, Id = bot.Id, Eta = eta }, cap, speed, eta, now);
                return;
            }
        }

        private static void Join(DirectorState s, Package pkg, BotState bot, SlotPick pick, Capability cap, float speed, float eta, double now)
        {
            PackageSlot slot = PackageSlots.FreeOf(pkg.Slots, pick.Role);
            if (slot == null)
            {
                return;
            }
            pkg.PushTime = PackageSlots.PushAfterJoin(now, eta, pkg.PushTime, pkg.BasePush, DirectorConfig.PushMargin.Value,
                DirectorConfig.SlotMaxWaitSeconds.Value);
            if (!pkg.SeadPushed && (pick.Role == MissionType.Sead || pick.Role == MissionType.Soj
                || HasRole(pkg, MissionType.Sead) || HasRole(pkg, MissionType.Soj)))
            {
                pkg.SeadPush = Math.Max(now, pkg.PushTime - DirectorConfig.SeadLead.Value);
            }
            AddMember(s, pkg, bot, pick, cap, speed, now);
            PackageSlots.Take(slot, bot.Id);
            SharePushTimes(pkg);
            RefreshRoles(pkg);
            TraceSlot(s, pkg, "join", pick.Role, now);
        }

        private static void AddMember(DirectorState s, Package pkg, BotState bot, SlotPick pick, Capability cap, float speed, double now)
        {
            MissionType leadRole = pkg.Request.Type == MissionType.Sead ? MissionType.Sead : MissionType.Strike;
            if (pick.Role == leadRole && pkg.LeadId == 0)
            {
                pkg.LeadId = bot.Id;
            }
            pkg.Members.Add(new Member
            {
                BotId = bot.Id,
                Label = bot.Label,
                Role = pick.Role,
                A = Assign(s, pkg, bot, pick, now),
                Range = pick.Role == MissionType.Sead ? cap.ArmRange : pick.Role == MissionType.Soj ? cap.JamRange : cap.AgRange,
                Speed = speed,
                StartArms = cap.ArmStores,
            });
        }

        private static void RefreshRoles(Package pkg)
        {
            var roles = new StringBuilder(24);
            AppendRoles(roles, pkg);
            pkg.Roles = roles.ToString();
        }

        /// <summary>The members' own push times follow the package's.</summary>
        private static void SharePushTimes(Package pkg)
        {
            for (int k = 0; k < pkg.Members.Count; k++)
            {
                Member m = pkg.Members[k];
                m.A.PushTime = m.Role == MissionType.Sead || m.Role == MissionType.Soj ? pkg.SeadPush : pkg.PushTime;
            }
        }

        /// <summary>
        /// Asks for a sortie for the empty SEAD and jammer slots of a main package (one aircraft per role). A slot no stocked airframe
        /// fits is closed; the request itself goes on.
        /// </summary>
        private static void OrderSlots(DirectorState s, Package pkg, double now)
        {
            if (!pkg.Covered || pkg.Pushed || !pkg.HasRendezvous)
            {
                return;
            }
            if (!pkg.Main && !MayOrder(s, pkg.Request))
            {
                return;
            }
            bool sead = OrderSlot(s, pkg, MissionType.Sead, now);
            bool soj = OrderSlot(s, pkg, MissionType.Soj, now);
            pkg.Main |= sead || soj;
        }

        private static bool OrderSlot(DirectorState s, Package pkg, MissionType role, double now)
        {
            MissionRequest r = pkg.Request;
            PackageSlot slot = PackageSlots.FreeOf(pkg.Slots, role);
            if (slot == null || HasRole(pkg, role))
            {
                return false;
            }
            if (SortieFactory.Unfittable(s.Hq, r.Id, role))
            {
                SortieFactory.ClearUnfit(s.Hq, r.Id);
                PackageSlots.Close(pkg.Slots, role);
                TraceSlot(s, pkg, "slot_close", role, now);
                return false;
            }
            bool wanted = role == MissionType.Soj ? JammerWanted(s, r, now) : SeadPackageOn(s, r.ThreatId) == null;
            if (!wanted || now + MinOrderSeconds > pkg.BasePush + DirectorConfig.SlotMaxWaitSeconds.Value
                || !SortieFactory.CanSupply(s.Hq, role, r.ThreatRange))
            {
                return false;
            }
            if (slot.State != SlotState.Ordered)
            {
                slot.State = SlotState.Ordered;
                slot.OrderedAt = now;
                TraceSlot(s, pkg, "slot_order", role, now);
            }
            Demand(s, r, role, 1, now, forSlot: true);
            return true;
        }

        /// <summary>Holds the package while an ordered aircraft is coming, or while it may not go in without SEAD.</summary>
        private static bool SlotsHold(DirectorState s, Package pkg, bool hasSuppressor, double now)
        {
            if (pkg.Slots.Count == 0 || !pkg.HasRendezvous)
            {
                return false; // nowhere to wait
            }
            var input = new SlotGateInput
            {
                Now = now,
                BasePush = pkg.BasePush,
                MaxWait = DirectorConfig.SlotMaxWaitSeconds.Value,
                NeedsSuppressor = pkg.Verdict == CheckVerdict.NeedSead && pkg.Request.ThreatId != 0,
                HasSuppressor = hasSuppressor,
                OrderedAt = PackageSlots.LastOrder(pkg.Slots),
                OnTheWay = SortieFactory.HasPending(s.Hq, pkg.Request.Id),
            };
            return PackageSlots.Gate(in input) == SlotGateVerdict.Wait;
        }

        /// <summary>No attack slot is free and everybody is at the rendezvous: there is nothing to wait for.</summary>
        private static bool FormedUp(Package pkg)
        {
            if (pkg.Slots.Count == 0 || !pkg.HasRendezvous || PackageSlots.AnyFreeAttack(pkg.Slots))
            {
                return false;
            }
            for (int k = 0; k < pkg.Members.Count; k++)
            {
                if (!BotNear(pkg.Members[k].BotId, HoldOf(pkg, pkg.Members[k]), AtRendezvous))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// The re-check found that a package still short of its push needs SEAD, or that a radar SAM covers its target now: it waits for
        /// the new members instead of being broken up. True = handled.
        /// </summary>
        private static bool OpenSuppressorSlots(DirectorState s, Package pkg, CheckVerdict verdict, double now)
        {
            if (pkg.Pushed || pkg.Slots.Count == 0 || !pkg.HasRendezvous)
            {
                return false;
            }
            if (pkg.Verdict != CheckVerdict.NeedSead && verdict == CheckVerdict.NeedSead)
            {
                pkg.Verdict = CheckVerdict.NeedSead;
                pkg.BasePush = Math.Max(now, pkg.PushTime);
            }
            pkg.Covered = true;
            PackageSlots.Ensure(pkg.Slots, MissionType.Sead);
            PackageSlots.Ensure(pkg.Slots, MissionType.Soj);
            pkg.Request.OpenSlots = true;
            return true;
        }

        /// <summary>A package that needs SEAD and has none may still get it.</summary>
        private static bool SuppressorMayCome(Package pkg, double now)
            => pkg.HasRendezvous && now < pkg.BasePush + DirectorConfig.SlotMaxWaitSeconds.Value
                && (PackageSlots.FreeOf(pkg.Slots, MissionType.Sead) != null || PackageSlots.FreeOf(pkg.Slots, MissionType.Soj) != null);

        private static void ClosePackageSlots(DirectorState s, Package pkg, MissionType role, double now)
        {
            if (PackageSlots.Close(pkg.Slots, role) > 0)
            {
                TraceSlot(s, pkg, "slot_close", role, now);
            }
            pkg.Request.OpenSlots = PackageSlots.AnyFree(pkg.Slots);
        }

        private static void TraceSlot(DirectorState s, Package pkg, string action, MissionType role, double now)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirPackage);
            e.Faction = s.Name;
            e.A = action;
            e.B = pkg.Roles;
            e.C = MissionTypes.Name(role);
            e.I0 = pkg.Id;
            e.I1 = pkg.Request.Id;
            e.F0 = pkg.Members.Count;
            e.F1 = (float)(pkg.PushTime - now);
            e.F2 = float.NaN;
            e.F3 = float.NaN;
            e.F4 = float.NaN;
            e.F5 = float.NaN;
            e.F6 = pkg.Request.WaitCycles;
            e.F7 = pkg.Mask.Count;
            TraceLog.Emit(ref e, null);
            LogDecision(s, DecisionCategory.Package, DecisionTone.Neutral, pkg.Request.Id, pkg.Id, 0,
                "Pkg #" + pkg.Id + " " + action + " " + (role == MissionType.None ? "all" : MissionTypes.Name(role)), PackageSlots.Describe(pkg.Slots));
        }
    }
}

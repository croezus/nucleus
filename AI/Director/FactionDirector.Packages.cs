using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Collections;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Director
{
    internal static partial class FactionDirector
    {
        // ------------------------------------------------------------------ packages

        /// <summary>One step per package.</summary>
        private static IEnumerator<PerfStage> RefreshPackages(DirectorState s, double now)
        {
            for (int i = s.Packages.Count - 1; i >= 0; i--)
            {
                if (i < s.Packages.Count - 1)
                {
                    yield return PerfStage.DirectorPackages;
                }
                if (i >= s.Packages.Count)
                {
                    continue;
                }
                Package pkg = s.Packages[i];
                MissionRequest r = pkg.Request;
                for (int k = pkg.Members.Count - 1; k >= 0; k--)
                {
                    Member m = pkg.Members[k];
                    BotState bot = BotRegistry.FindById(m.BotId);
                    if (bot == null || bot.DeathReported || !ReferenceEquals(bot.Assignment, m.A))
                    {
                        pkg.Members.RemoveAt(k);
                        continue;
                    }
                    string unable = Unable(bot, m.Role, r, HasRole(pkg, MissionType.Sead) || HasRole(pkg, MissionType.Soj));
                    if (unable == null && m.Pair == Pure.Element.PairState.Separated && bot.Brain.ShouldRtb && !DropsFirst(bot))
                    {
                        unable = bot.Brain.Damage.Rtb ? "damaged" : ReasonRtb; // phase 6 report: the member's brain decided to go home (bingo / damaged)
                    }
                    if (unable == null && m.Role == MissionType.Soj)
                    {
                        // The radar of a strike can change in flight to one that is jammed already: the older package keeps its jammer.
                        Package other = JammerOn(s, m.A.TargetId, r.Id);
                        if (other != null && other.Id < pkg.Id)
                        {
                            unable = "jam_duplicate";
                        }
                    }
                    if (unable != null)
                    {
                        bot.Assignment = null;
                        TraceRelease(s, bot, m.A, unable);
                        pkg.Members.RemoveAt(k);
                        if (r.Raid)
                        {
                            OnRaidOut(s, pkg, bot, false, unable);
                        }
                    }
                }

                if (r.IsSalvo)
                {
                    DropDeadMissiles(r);
                }
                if (pkg.Slots.Count > 0)
                {
                    PackageSlots.Sync(pkg.Slots, id => IsMember(pkg, id), pkg.Pushed);
                    r.OpenSlots = PackageSlots.AnyFree(pkg.Slots);
                }

                string end = null;
                RequestState next = RequestState.Open;
                if (r.State == RequestState.Done)
                {
                    end = r.Reason ?? "done";
                    next = RequestState.Done;
                }
                else if (pkg.Members.Count == 0)
                {
                    end = "members_out";
                }
                else if ((r.Type == MissionType.Strike || r.Type == MissionType.Intercept || r.Type == MissionType.Sead || r.Type == MissionType.Soj
                        || r.Type == MissionType.Escort)
                    && r.TargetId != 0 && !TargetAlive(r.TargetId))
                {
                    end = RequestLife.TargetDead;
                    next = RequestState.Done;
                }
                else if (r.Type != MissionType.Escort && RequestLife.OnlyEscorts(pkg.Members.Count, CountRole(pkg, MissionType.Escort)))
                {
                    end = "striker_out"; // nobody left to escort: free the fighters and plan the request again
                }
                else if (now - pkg.CreatedAt > DirectorConfig.MaxPackageSeconds.Value)
                {
                    end = "timeout";
                }
                else if (pkg.Verdict == CheckVerdict.NeedSead && !pkg.Pushed && !HasRole(pkg, MissionType.Sead) && !HasRole(pkg, MissionType.Soj)
                    && !SuppressorMayCome(pkg, now))
                {
                    end = "sead_lost"; // the strike must not go in unsuppressed: check again
                }
                else if (r.Type == MissionType.Intercept && !r.IsSalvo && !r.Raid && WayClosed(pkg))
                {
                    end = "too_hot"; // IC1: the target stays in its air defence; the fighters are free for another task
                    next = RequestState.Rejected;
                    r.Rejections++;
                    r.CooldownUntil = now + DirectorConfig.RejectCooldown.Value;
                }
                if (end != null)
                {
                    EndPackage(s, pkg, end, next, now);
                    s.Packages.RemoveAt(i);
                    continue;
                }

                // Moving targets (intercepts, ships) and the anchors that follow them.
                if (r.Type == MissionType.Escort)
                {
                    if (UnitRegistry.TryGetUnit(new PersistentID { Id = r.TargetId }, out Unit hvt) && hvt != null)
                    {
                        GlobalPosition hp = hvt.GlobalPosition();
                        r.TargetPos = new XZ(hp.x, hp.z);
                    }
                }
                else if (r.TargetId != 0 && s.Hq.trackingDatabase.TryGetValue(new PersistentID { Id = r.TargetId }, out TrackingInfo info) && info != null)
                {
                    GlobalPosition p = info.GetPosition();
                    r.TargetPos = new XZ(p.x, p.z);
                }
                if (r.Raid ? RecheckRaid(s, pkg, now) : Recheck(s, pkg, now))
                {
                    s.Packages.RemoveAt(i);
                    continue;
                }
                Advance(s, pkg, now);
            }
        }

        /// <summary>
        /// A flying strike is checked again every <see cref="RecheckFlyingSeconds"/> from its lead's position (the map learns new
        /// threats): too dangerous now → the package is ended and the request refused for its cooldown; it needs SEAD it does not
        /// have → ended and re-planned. A lead already within its weapon range is committed and not checked. True = ended.
        /// </summary>
        private static bool Recheck(DirectorState s, Package pkg, double now)
        {
            MissionRequest r = pkg.Request;
            if (r.Type != MissionType.Strike || r.Stratobomb || _checksLeft <= 0
                || now - pkg.CreatedAt < 30.0
                || now - r.CheckedAt < RecheckFlyingSeconds)
            {
                return false;
            }
            Member lead = null;
            for (int k = 0; k < pkg.Members.Count; k++)
            {
                if (pkg.Members[k].Role == MissionType.Strike)
                {
                    lead = pkg.Members[k];
                    break;
                }
            }
            BotState bot = lead != null ? BotRegistry.FindById(lead.BotId) : null;
            if (bot == null || bot.Aircraft == null)
            {
                return false;
            }
            // Do not cancel an in-flight strike package while the lead is actively evading a missile or gun threat;
            // a temporary defensive beam/notch deflects the bot's position and would spuriously abort the mission as too_hot.
            Pure.Brain.BrainMode leadMode = bot.Brain.Mode;
            if (leadMode == Pure.Brain.BrainMode.MissileDefeat
                || leadMode == Pure.Brain.BrainMode.GunsDefence
                || leadMode == Pure.Brain.BrainMode.Threat)
            {
                return false;
            }
            GlobalPosition p = bot.Aircraft.GlobalPosition();
            // 0.22.6: once committed on final approach (inside 1.5x weapon range or 15 km), do not randomly cancel the strike mid-run.
            if (XZ.Distance(new XZ(p.x, p.z), r.TargetPos) <= Mathf.Max(15000f, lead.Range * 1.5f))
            {
                return false;
            }
            _checksLeft--;
            CheckVerdict v = Check(s, r, now, out bool deferred, bot, lead.Range, "recheck");
            if (deferred)
            {
                return false;
            }
            if (v == CheckVerdict.Reject)
            {
                pkg.RecheckFailCount++;
                if (pkg.RecheckFailCount < 2)
                {
                    return false;
                }
                r.Rejections++;
                r.CooldownUntil = now + DirectorConfig.RejectCooldown.Value;
                EndPackage(s, pkg, "too_hot", RequestState.Rejected, now);
                return true;
            }
            bool suppressor = HasRole(pkg, MissionType.Sead) || HasRole(pkg, MissionType.Soj);
            if (!suppressor && (v == CheckVerdict.NeedSead || (!pkg.Covered && RadarCovered(r))) && OpenSuppressorSlots(s, pkg, v, now))
            {
                pkg.RecheckFailCount = 0;
                return false;
            }
            if (v == CheckVerdict.NeedSead && !suppressor)
            {
                pkg.RecheckFailCount++;
                if (pkg.RecheckFailCount < 2)
                {
                    return false;
                }
                EndPackage(s, pkg, "need_sead", RequestState.Open, now);
                return true;
            }
            pkg.RecheckFailCount = 0;
            return false;
        }

        /// <summary>IC1: an intercept is given up after its fighters have waited this long outside the air defence, s.</summary>
        private const float InterceptGiveUpSeconds = 60f;

        /// <summary>
        /// True when a member of the package has waited <see cref="InterceptGiveUpSeconds"/> for a way to the target and none is in a fight.
        /// A wingman does not wait itself: it flies with its lead.
        /// </summary>
        private static bool WayClosed(Package pkg)
        {
            bool closed = false;
            for (int k = 0; k < pkg.Members.Count; k++)
            {
                BotState bot = BotRegistry.FindById(pkg.Members[k].BotId);
                if (bot == null)
                {
                    continue;
                }
                switch (bot.Brain.Mode)
                {
                    case Pure.Brain.BrainMode.Bvr:
                    case Pure.Brain.BrainMode.MissileEngage:
                    case Pure.Brain.BrainMode.Wvr:
                    case Pure.Brain.BrainMode.Merge:
                    case Pure.Brain.BrainMode.Guns:
                        return false;
                }
                closed |= RiskRoutes.InterceptWaitSeconds(bot) >= InterceptGiveUpSeconds;
            }
            return closed;
        }

        private static bool HasRole(Package pkg, MissionType role) => CountRole(pkg, role) > 0;

        private static int CountRole(Package pkg, MissionType role)
        {
            int n = 0;
            for (int k = 0; k < pkg.Members.Count; k++)
            {
                if (pkg.Members[k].Role == role)
                {
                    n++;
                }
            }
            return n;
        }

        private static bool IsMember(Package pkg, uint botId)
        {
            for (int k = 0; k < pkg.Members.Count; k++)
            {
                if (pkg.Members[k].BotId == botId)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>The jammer of another task is asked for a package's radar this long before the push, s.</summary>
        private const double CoverJamLead = 120.0;

        /// <summary>
        /// One package step: SEAD / SOJ push, strike push, suppression on / off, anchors (rendezvous before the push, then the target
        /// area; SOJ: its stand-off orbit; escort: the strike lead).
        /// </summary>
        private static void Advance(DirectorState s, Package pkg, double now)
        {
            MissionRequest r = pkg.Request;
            bool hasSoj = HasRole(pkg, MissionType.Soj);
            bool hasSead = HasRole(pkg, MissionType.Sead);
            bool suppressors = hasSead || hasSoj;
            if (pkg.Verdict == CheckVerdict.NeedSead)
            {
                pkg.Mask.Clear();
                RiskMap.AddSuppressible(s.Hq, r.TargetPos.X, r.TargetPos.Z, pkg.RingRadius + SuppressMargin, pkg.Mask, out uint mainId, out float mainRange);
                r.ThreatId = mainId;
                if (mainId != 0)
                {
                    r.ThreatRange = mainRange;
                }
            }
            else if (pkg.Covered)
            {
                // The risk is acceptable with the radar SAMs on: they are not masked, the strikers still keep away from them.
                RiskMap.AddSuppressible(s.Hq, r.TargetPos.X, r.TargetPos.Z, pkg.RingRadius + SuppressMargin, null, out uint coverId, out float coverRange);
                r.ThreatId = coverId;
                r.ThreatRange = coverId != 0 ? coverRange : 0f;
            }
            if (pkg.Covered && r.ThreatId == 0 && !pkg.Pushed && pkg.Slots.Count > 0)
            {
                ClosePackageSlots(s, pkg, MissionType.Sead, now); // no radar SAM left there
                ClosePackageSlots(s, pkg, MissionType.Soj, now);
            }
            uint jamTargetId = r.ThreatId != 0 ? r.ThreatId : (r.Type == MissionType.Sead ? r.TargetId : 0u);
            bool combinedSojSync = (DirectorConfig.CombinedSeadSojPackages == null || DirectorConfig.CombinedSeadSojPackages.Value)
                && jamTargetId != 0
                && (hasSoj || (r.Type == MissionType.Sead && r.ThreatRange >= 15000f && JamCoordinator.HasAirborneJammer(s.Hq)));
            if (combinedSojSync && (r.Type == MissionType.Sead || pkg.Covered))
            {
                // Cross-package & in-package coordination: post a high-priority jam request so either the package's
                // SOJ member OR an already-airborne SupportEw SOJ Medusa actively jams this radar.
                XZ jamPos = r.TargetPos;
                RiskMap.AdThreat jt = RiskMap.ThreatOf(s.Hq, jamTargetId);
                if (jt != null)
                {
                    jamPos = new XZ(jt.X, jt.Z);
                }
                JamCoordinator.RequestJamById(s.Hq, jamTargetId, jamPos, JamRequestReason.DirectorStrike, 0u, 115f, 15f);
            }
            bool leftToOther = jamTargetId != 0 && !hasSoj && (r.Type == MissionType.Sead || pkg.Covered || pkg.Verdict == CheckVerdict.NeedSead)
                && JammerOn(s, jamTargetId, r.Id) == null && ClaimCover(s, jamTargetId, r.Id, now) != 0;
            pkg.JamLeftToOther |= leftToOther;
            if (leftToOther && now >= pkg.PushTime - CoverJamLead && TryJamTargetPos(s, jamTargetId, out XZ coverPos))
            {
                // The AWACS or jammer that reaches this radar takes it before the others in its range.
                JamCoordinator.RequestJamById(s.Hq, jamTargetId, coverPos, JamRequestReason.DirectorStrike, 0u, 115f, 15f);
            }
            MissionType leadRole = r.Type == MissionType.Sead ? MissionType.Sead : MissionType.Strike;
            XZ lead = r.TargetPos;
            bool hasLeadPos = false;
            // A lead released alive (winchester, fuel) flies home: the escort must not follow it. CreatePackage adds members first.
            BotState leadBot = pkg.LeadId != 0 && IsMember(pkg, pkg.LeadId) ? BotRegistry.FindById(pkg.LeadId) : null;
            if (leadBot != null && leadBot.Aircraft != null && !leadBot.DeathReported)
            {
                GlobalPosition lp = leadBot.Aircraft.GlobalPosition();
                lead = new XZ(lp.x, lp.z);
                hasLeadPos = true;
            }
            else if (pkg.LeadId != 0)
            {
                pkg.LeadId = FirstOf(pkg, leadRole);
                leadBot = pkg.LeadId != 0 ? BotRegistry.FindById(pkg.LeadId) : null;
                if (leadBot != null && leadBot.Aircraft != null && !leadBot.DeathReported)
                {
                    GlobalPosition lp = leadBot.Aircraft.GlobalPosition();
                    lead = new XZ(lp.x, lp.z);
                    hasLeadPos = true;
                }
            }

            pkg.WaitingForSlots = !pkg.Pushed && SlotsHold(s, pkg, suppressors, now);
            if (!pkg.Pushed && !pkg.WaitingForSlots && FormedUp(pkg))
            {
                pkg.SeadPush = Math.Min(pkg.SeadPush, now);
                pkg.PushTime = Math.Min(pkg.PushTime, suppressors ? now + DirectorConfig.SeadLead.Value : now);
            }
            if (!pkg.SeadPushed && suppressors && now >= pkg.SeadPush && !pkg.WaitingForSlots)
            {
                pkg.SeadPushed = true;
                if (pkg.Slots.Count > 0 && !pkg.Pushed)
                {
                    pkg.SeadPush = now; // after a wait for a slot the strike still gives SEAD its lead
                    pkg.PushTime = Math.Max(pkg.PushTime, now + DirectorConfig.SeadLead.Value);
                    SharePushTimes(pkg);
                }
                TracePush(s, pkg, "sead_push", now);
            }
            pkg.WaitingForEscort = false;
            if (!pkg.Pushed)
            {
                bool formUpOn = DirectorConfig.EscortFormUp == null || DirectorConfig.EscortFormUp.Value;
                bool hasLiveEscort = false;
                double minLeadToEscort = double.MaxValue;
                double minEscortToRv = double.MaxValue;
                if (formUpOn && pkg.HasRendezvous && hasLeadPos)
                {
                    XZ meet = MeetPoint(pkg);
                    for (int k = 0; k < pkg.Members.Count; k++)
                    {
                        Member em = pkg.Members[k];
                        if (em.Role != MissionType.Escort)
                        {
                            continue;
                        }
                        BotState eb = BotRegistry.FindById(em.BotId);
                        if (eb == null || eb.Aircraft == null || eb.DeathReported || eb.Brain.ShouldRtb)
                        {
                            continue;
                        }
                        hasLiveEscort = true;
                        GlobalPosition ep = eb.Aircraft.GlobalPosition();
                        var eXZ = new XZ(ep.x, ep.z);
                        double dLead = XZ.Distance(lead, eXZ);
                        double dRv = XZ.Distance(meet, eXZ);
                        if (dLead < minLeadToEscort) minLeadToEscort = dLead;
                        if (dRv < minEscortToRv) minEscortToRv = dRv;
                    }
                }

                bool wantPush = false;
                string pushReason = "push";
                if (hasLiveEscort)
                {
                    bool seadLeadSatisfied = r.Type != MissionType.Strike || !suppressors
                        || (pkg.SeadPushed && now >= pkg.SeadPush + DirectorConfig.SeadLead.Value);
                    float formUpRadius = DirectorConfig.EscortFormUpRadius != null
                        ? DirectorConfig.EscortFormUpRadius.Value : PackageFormUp.DefaultFormUpRadius;
                    float maxWaitAfterPush = DirectorConfig.EscortFormUpMaxWait != null
                        ? DirectorConfig.EscortFormUpMaxWait.Value : PackageFormUp.DefaultFormUpMaxWait;
                    double leadToRv = XZ.Distance(lead, MeetPoint(pkg));
                    FormUpVerdict fv = PackageFormUp.Evaluate(
                        true, minLeadToEscort, leadToRv, minEscortToRv,
                        now, pkg.PushTime, formUpRadius, AtRendezvous, maxWaitAfterPush, seadLeadSatisfied);
                    if (fv == FormUpVerdict.ReadyPush)
                    {
                        wantPush = true;
                        pushReason = "escort_formup_push";
                    }
                    else if (fv == FormUpVerdict.TimeoutPush)
                    {
                        wantPush = true;
                        pushReason = "escort_formup_timeout";
                    }
                    else
                    {
                        pkg.WaitingForEscort = true;
                    }
                }
                else if (now >= pkg.PushTime)
                {
                    wantPush = true;
                }

                if (wantPush && !pkg.WaitingForSlots)
                {
                    bool waitForActiveJam = false;
                    if (combinedSojSync && hasSoj && pkg.SeadPushed)
                    {
                        float maxWait = DirectorConfig.JamSyncMaxWaitSeconds != null ? DirectorConfig.JamSyncMaxWaitSeconds.Value : 35f;
                        bool activelyJammed = JamCoordinator.IsActivelyJammed(s.Hq, jamTargetId, now);
                        if (!activelyJammed && now < pkg.SeadPush + maxWait)
                        {
                            waitForActiveJam = true;
                        }
                        else
                        {
                            TracePush(s, pkg, activelyJammed ? "jam_sync_push" : "jam_sync_timeout", now);
                        }
                    }
                    if (!waitForActiveJam)
                    {
                        pkg.Pushed = true;
                        pkg.WaitingForEscort = false;
                        TracePush(s, pkg, pushReason, now);
                        ClosePackageSlots(s, pkg, MissionType.None, now);
                    }
                }
            }
            bool suppressing = pkg.Verdict == CheckVerdict.NeedSead && pkg.SeadPushed && suppressors && pkg.Mask.Count > 0;
            if (suppressing != pkg.Suppressing)
            {
                pkg.Suppressing = suppressing;
                TracePush(s, pkg, suppressing ? "suppress_on" : "suppress_off", now);
            }
            XZ threat = r.TargetPos;
            RiskMap.AdThreat t = r.ThreatId != 0 ? RiskMap.ThreatOf(s.Hq, r.ThreatId) : null;
            if (t != null)
            {
                threat = new XZ(t.X, t.Z);
            }
            float escortLeadAhead = DirectorConfig.EscortLeadAhead != null
                ? DirectorConfig.EscortLeadAhead.Value : PackageFormUp.DefaultLeadAhead;
            for (int k = 0; k < pkg.Members.Count; k++)
            {
                Member m = pkg.Members[k];
                Assignment a = m.A;
                a.TargetPos = r.TargetPos;
                // In a standalone SEAD package (r.Type == Sead), SEAD is the package lead and pushes on pkg.Pushed
                // (waiting for SOJ active jam and/or Escort form-up); in Strike+SEAD, SEAD pushes ahead on pkg.SeadPushed.
                bool pushed = m.Role == MissionType.Soj
                    ? pkg.SeadPushed
                    : (m.Role == MissionType.Sead ? (r.Type == MissionType.Sead ? pkg.Pushed : pkg.SeadPushed) : pkg.Pushed);
                bool holdPoint = pkg.HasRendezvous && !pushed;
                if (m.Role == MissionType.Sead)
                {
                    // A heavy SEAD aircraft waits and launches from far out in its missile's range, not where the strikers meet.
                    m.HasHold = RiskRoutes.TrySeadPoint(BotRegistry.FindById(m.BotId), r.ThreatId != 0 ? r.ThreatId : r.TargetId,
                        r.ThreatId != 0 ? threat : r.TargetPos, m.Range, out m.Hold);
                }
                if (!pushed && a.Phase == AssignmentPhase.Ingress && m.A.HasAnchor && BotNear(m.BotId, HoldOf(pkg, m), AtRendezvous))
                {
                    a.Phase = AssignmentPhase.Hold;
                }
                if (pushed && MissionTypes.IsAttack(m.Role) || pushed && m.Role == MissionType.Escort)
                {
                    a.Phase = AssignmentPhase.Push;
                }
                switch (m.Role)
                {
                    case MissionType.Strike:
                        // Not the target itself: a striker that cannot attack (target too hot) must not orbit over it.
                        a.Anchor = holdPoint ? pkg.Rendezvous
                            : r.HasAttackPoint ? r.AttackPoint
                            : PushTiming.Rendezvous(BotPos(m.BotId, r.TargetPos), r.TargetPos, pkg.RingRadius);
                        a.Mask = pkg.Suppressing ? pkg.Mask : null;
                        break;
                    case MissionType.Sead:
                        uint seadTarget = r.ThreatId != 0 ? r.ThreatId : r.TargetId;
                        XZ seadPos = r.ThreatId != 0 ? threat : r.TargetPos;
                        a.TargetId = seadTarget;
                        a.Anchor = m.HasHold ? m.Hold
                            : holdPoint ? pkg.Rendezvous
                            : MapBounds.Clamp(PushTiming.Rendezvous(BotPos(m.BotId, pkg.Rendezvous), seadPos, PushTiming.SeadStandoff(m.Range, r.ThreatRange)), MapInfo.SizeX, MapInfo.SizeZ);
                        break;
                    case MissionType.Soj:
                        // Standalone SupportEw only retargets when its current target is dead/unknown,
                        // preventing Medusa from ping-ponging away from the radar it is actively jamming.
                        if (r.TaskId == SupportEw && !TryJamTargetPos(s, r.TargetId, out _))
                        {
                            if (TryGetSafeJamRequest(s, r, now, out JamRequest jr, out _))
                            {
                                r.TargetId = jr.TargetId;
                                r.TargetPos = jr.Pos;
                            }
                        }
                        uint sojTarget = r.ThreatId != 0 ? r.ThreatId : r.TargetId;
                        // Not r.TargetPos: the producer keeps the station there (it picks the airbase and the aircraft). An AWACS is not in
                        // KnownGround: its jammer took its own station for the target and flew 40 km away from it, back and forth (JM1).
                        XZ sojPos = threat;
                        bool sojKnown = r.ThreatId != 0 || TryJamTargetPos(s, sojTarget, out sojPos);
                        a.TargetId = sojTarget;
                        // The edge of the effective jamming range on the own side, outside the hot zones; none left = back behind the lines.
                        a.Anchor = holdPoint ? pkg.Rendezvous
                            : sojKnown && TrySojStation(s, r, sojTarget, sojPos, out XZ sojStation) ? sojStation
                            : SojRetreat(s, sojKnown ? sojPos : r.TargetPos);
                        TraceSojStation(s, pkg, m.BotId, sojTarget, sojKnown, sojPos, a.Anchor, now);
                        break;
                    case MissionType.Awacs:
                        a.Phase = AssignmentPhase.Station;
                        a.Anchor = MapBounds.Clamp(r.TargetPos, MapInfo.SizeX, MapInfo.SizeZ);
                        TraceAwacsStation(s, pkg, m.BotId, r, now);
                        break;
                    case MissionType.Escort:
                        float lat = (m.BotId & 1) == 0 ? PackageFormUp.DefaultLateralOffset : -PackageFormUp.DefaultLateralOffset;
                        if (r.Type == MissionType.Escort)
                        {
                            // Between the HVT and its threat (DirectorSteer.FollowLead refreshes the point every second).
                            a.LeadId = r.TargetId;
                            a.TargetPos = r.EscortAxis;
                            a.Anchor = PackageFormUp.ForwardEscortPoint(r.TargetPos, r.EscortAxis, escortLeadAhead, lat);
                            break;
                        }
                        a.Anchor = holdPoint ? MeetPoint(pkg) : PackageFormUp.ForwardEscortPoint(lead, r.TargetPos, escortLeadAhead, lat);
                        a.LeadId = pkg.LeadId;
                        a.Mask = pkg.Suppressing ? pkg.Mask : null;
                        break;
                    case MissionType.Intercept when r.IsSalvo:
                        a.TargetId = MissileFor(pkg, m);
                        a.Anchor = MapBounds.Clamp(Pure.Brain.MissileIntercept.StationPoint(r.DefendPoint, r.TargetPos), MapInfo.SizeX, MapInfo.SizeZ);
                        break;
                    case MissionType.Intercept:
                        a.TargetId = r.TargetId; // a TBM request moves to the salvo's new lead missile
                        a.Anchor = r.TargetPos;
                        break;
                    default:
                        a.Anchor = r.TargetPos;
                        break;
                }
            }
            AdvanceSalvo(s, pkg, now);
            if (pkg.RaidPair != RaidPairPlan.None)
            {
                AdvanceRaidPair(s, pkg, now);
            }
        }

        /// <summary>
        /// 0.22.9+: pulls the AWACS orbit back toward the own rear base until its high-band risk is within the AWACS ALR.
        /// Before, the orbit sat in risk above ALR 0.08, so <c>RiskRoutes.SafeAnchor</c> moved the hold 5–15 km away and the
        /// AWACS loitered 20–30 km from its anchor, past the leash (Escalation run, EW-25 #2286).
        /// </summary>
        private static XZ FarthestAirbase(FactionHQ hq, XZ from, XZ fallback)
        {
            if (hq == null)
            {
                return fallback;
            }
            XZ best = fallback;
            double bestD = -1.0;
            foreach (Airbase ab in hq.GetAirbases())
            {
                if (ab == null || ab.disabled || ab.center == null)
                {
                    continue;
                }
                GlobalPosition gp = ab.center.GlobalPosition();
                var p = new XZ(gp.x, gp.z);
                double d = XZ.Distance(p, from);
                if (d > bestD)
                {
                    bestD = d;
                    best = p;
                }
            }
            return best;
        }

        private static XZ SafeAwacsOrbit(FactionHQ hq, XZ orbit, XZ rear)
        {
            RiskGrid grid = RiskConfig.On ? RiskMap.GridOf(hq) : null;
            if (grid == null)
            {
                return orbit;
            }
            float alr = DirectorConfig.AlrAwacs.Value;
            XZ best = orbit;
            float bestRisk = grid.RiskAt(orbit.X, orbit.Z, RiskBands.General);
            const int Steps = 12;
            for (int i = 0; i <= Steps && bestRisk > alr; i++)
            {
                double t = (double)i / Steps;
                var p = new XZ(orbit.X + (rear.X - orbit.X) * t, orbit.Z + (rear.Z - orbit.Z) * t);
                float risk = grid.RiskAt(p.X, p.Z, RiskBands.General);
                if (risk < bestRisk)
                {
                    best = p;
                    bestRisk = risk;
                }
            }
            return best;
        }

        private const double AwacsStationTraceSeconds = 10.0;
        private static readonly Dictionary<uint, double> LastAwacsTrace = new Dictionary<uint, double>();

        /// <summary>0.22.5: how far an AWACS is from its anchor (every 10 s) — the drift was not measurable from the trace before.</summary>
        private static void TraceAwacsStation(DirectorState s, Package pkg, uint botId, MissionRequest r, double now)
        {
            if (LastAwacsTrace.TryGetValue(botId, out double at) && now - at < AwacsStationTraceSeconds)
            {
                return;
            }
            BotState bot = BotRegistry.FindById(botId);
            if (bot == null || bot.Aircraft == null || bot.DeathReported)
            {
                return;
            }
            LastAwacsTrace[botId] = now;
            GlobalPosition p = bot.Aircraft.GlobalPosition();
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.AwacsStation);
            e.Faction = s.Name;
            e.A = bot.Brain != null ? Pure.Brain.BrainModes.Name(bot.Brain.Mode) : "-";
            e.I0 = pkg.Id;
            e.I1 = r.Id;
            e.F0 = (float)XZ.Distance(new XZ(p.x, p.z), r.TargetPos);
            e.F1 = DirectorConfig.AwacsLeash.Value;
            e.F2 = p.y;
            e.F3 = bot.Aircraft.radarAlt;
            e.F4 = bot.Aircraft.speed;
            XZ hold = RiskRoutes.EffectiveAnchor(bot, r.TargetPos);
            e.F5 = (float)XZ.Distance(new XZ(p.x, p.z), hold); // 0.22.9+: distance to the hold point the AWACS actually flies to
            e.I2 = StationNumber(r.TaskId);
            e.F6 = (float)r.TargetPos.X;
            e.F7 = (float)r.TargetPos.Z;
            TraceLog.Emit(ref e, bot);
        }

        private static uint FirstOf(Package pkg, MissionType role)
        {
            for (int k = 0; k < pkg.Members.Count; k++)
            {
                if (pkg.Members[k].Role == role)
                {
                    return pkg.Members[k].BotId;
                }
            }
            return 0;
        }

        /// <summary>Where this member waits for the push: a heavy SEAD aircraft at its own launch point, everyone else at the rendezvous.</summary>
        private static XZ HoldOf(Package pkg, Member m) => m.HasHold ? m.Hold : pkg.Rendezvous;

        /// <summary>Where the escort meets the lead.</summary>
        private static XZ MeetPoint(Package pkg)
        {
            for (int k = 0; k < pkg.Members.Count; k++)
            {
                if (pkg.Members[k].BotId == pkg.LeadId)
                {
                    return HoldOf(pkg, pkg.Members[k]);
                }
            }
            return pkg.Rendezvous;
        }

        private static XZ BotPos(uint id, XZ fallback)
        {
            BotState bot = BotRegistry.FindById(id);
            if (bot == null || bot.Aircraft == null)
            {
                return fallback;
            }
            GlobalPosition p = bot.Aircraft.GlobalPosition();
            return new XZ(p.x, p.z);
        }

        private static bool BotNear(uint id, XZ point, float radius)
        {
            BotState bot = BotRegistry.FindById(id);
            if (bot == null || bot.Aircraft == null)
            {
                return false;
            }
            GlobalPosition p = bot.Aircraft.GlobalPosition();
            return XZ.Distance(new XZ(p.x, p.z), point) <= radius;
        }

        /// <summary>Some faction aircraft (free or busy) can suppress a threat of <paramref name="threatRange"/> (SEAD outranges it, or SOJ).</summary>
        private static bool AnySuppressor(DirectorState s, float threatRange)
        {
            if (SortieFactory.CanSupply(s.Hq, MissionType.Sead, threatRange) || SortieFactory.CanSupply(s.Hq, MissionType.Soj, threatRange))
            {
                return true; // a sortie can fly it (0.6.2)
            }
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState bot = bots[i];
                if (!bot.IsDirectorCombatant || bot.DeathReported || bot.Aircraft == null || bot.Aircraft.NetworkHQ != s.Hq)
                {
                    continue;
                }
                Capability cap = CapabilityReader.Of(bot.Aircraft);
                if (cap.Fit(MissionType.Sead, threatRange) > 0f || cap.Fit(MissionType.Soj, threatRange) > 0f)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Phase 9: the known enemy ground unit (this tick's knowledge of the running faction) with the highest priority within
        /// <paramref name="radius"/> of <paramref name="near"/> (radius ≤ 0: anywhere). Buildings without a strategic value are skipped.
        /// </summary>
        internal static bool BestKnownGround(XZ near, float radius, out uint id, out XZ pos, out float priority, out string type)
        {
            id = 0;
            pos = default;
            priority = 0f;
            type = null;
            foreach (KeyValuePair<uint, Known> kv in KnownGround)
            {
                Known k = kv.Value;
                if (k.Unit == null || k.Unit.disabled || k.Class == TargetClass.Other || k.Priority <= priority
                    || (radius > 0f && XZ.Distance(k.Pos, near) > radius))
                {
                    continue;
                }
                id = kv.Key;
                pos = k.Pos;
                priority = k.Priority;
                type = k.Unit.definition != null ? k.Unit.definition.unitName : null;
            }
            return id != 0;
        }

        /// <summary>Phase 9: a known enemy (this tick's knowledge): where the faction believes it is, and whether it is an aircraft.</summary>
        internal static bool KnownEnemy(uint id, out XZ pos, out bool air)
        {
            for (int i = 0; i < EnemyAir.Count; i++)
            {
                if (EnemyAir[i].Id == id)
                {
                    pos = EnemyAir[i].Pos;
                    air = true;
                    return true;
                }
            }
            air = false;
            if (KnownGround.TryGetValue(id, out Known k))
            {
                pos = k.Pos;
                return true;
            }
            pos = default;
            return false;
        }

        /// <summary>Phase 9: the nearest known enemy aircraft to a point (distance, or NaN with none).</summary>
        internal static double NearestEnemyAir(XZ point)
        {
            double best = double.NaN;
            for (int i = 0; i < EnemyAir.Count; i++)
            {
                double d = XZ.Distance(EnemyAir[i].Pos, point);
                if (double.IsNaN(best) || d < best)
                {
                    best = d;
                }
            }
            return best;
        }

        /// <summary>Known enemy aircraft of <paramref name="hq"/> near a point; safe outside the director tick.</summary>
        internal static int EnemyAirNear(FactionHQ hq, XZ point, float radius)
        {
            DirectorState s = StateOf(hq);
            return s != null ? EnemyAirNear(s.EnemyAir, point, radius) : 0;
        }

        private static int EnemyAirNear(XZ point, float radius) => EnemyAirNear(EnemyAir, point, radius);

        private static int EnemyAirNear(List<InterceptCandidate> enemies, XZ point, float radius)
        {
            int n = 0;
            for (int i = 0; i < enemies.Count; i++)
            {
                if (XZ.Distance(enemies[i].Pos, point) <= radius)
                {
                    n++;
                }
            }
            return n;
        }

        /// <summary>
        /// Known (faction picture) enemy ground vehicles within <paramref name="radius"/> of a point, read this tick: their count and
        /// summed capture strength (phase 5b reinforcement: what would take an own airbase).
        /// </summary>
        internal static int EnemyGroundNear(XZ point, float radius, out float strength)
        {
            int n = 0;
            strength = 0f;
            foreach (Known k in KnownGround.Values)
            {
                if (k.Unit is GroundVehicle && !k.Unit.disabled && XZ.Distance(k.Pos, point) <= radius)
                {
                    n++;
                    strength += Mathf.Max(0f, k.Unit.CaptureStrength);
                }
            }
            return n;
        }

        /// <summary>Escorts at most per package: one per known enemy aircraft near the target, at least EscortCount (0.6.3 runs:
        /// a single escort against a two-ship CAP lost the strikers at the rendezvous).</summary>
        private const int MaxEscorts = 4;

        /// <summary>SB13: a damaged stratobomber in its dive drops its bombs before it goes home.</summary>
        private static bool DropsFirst(BotState bot) => Brain.StratobombMode.IsInDive(bot.Brain);

        /// <summary>Why the bot can no longer fly its role (out of fuel / stores for it), or null.</summary>
        private static string Unable(BotState bot, MissionType role, MissionRequest r, bool suppressed = false)
        {
            Aircraft aircraft = bot.Aircraft;
            if (aircraft == null)
            {
                return "gone";
            }
            if (bot.Brain.Damage.Rtb && !DropsFirst(bot))
            {
                return "damaged";
            }
            if (bot.Brain.FlaresRtb && (r == null || !r.Raid))
            {
                return "flares";
            }
            bool plannedFuel = DirectorConfig.Fuel.Value == FuelMode.Planned
                && aircraft.definition != null
                && AirframeCatalog.FuelOf(aircraft.definition).Known;
            if (bot.Brain.Fuel.Rtb || (!plannedFuel && aircraft.GetFuelLevel() < DirectorConfig.MinFuel.Value * 0.5f))
            {
                return "fuel";
            }
            Capability cap = CapabilityReader.Of(aircraft);
            if (role == MissionType.Awacs)
            {
                return cap.Radome ? null : "no_radome";
            }
            if (role == MissionType.Strike && r != null && r.Stratobomb)
            {
                return (cap.InternalBombStores > 0 || cap.GravityBombStores > 0 || cap.GlideBombStores > 0) ? null : "winchester";
            }
            if (role == MissionType.Strike && r != null && !r.Raid && cap.AgStores > 0 && !CanFlyStrike(aircraft, in cap, r, suppressed))
            {
                // 0.22.1: after expending cruise missiles (e.g. Darkreach AShM-300), RTB instead of suiciding with 5 km bombs into SAMs.
                return "winchester_standoff";
            }
            if (role == MissionType.Intercept && r != null && r.AwacsHunt && cap.LongAaStores <= 0)
            {
                return "winchester_long_aa";
            }
            if ((role == MissionType.Intercept || role == MissionType.Cap) && r != null && cap.AaRange < r.MinAaRange)
            {
                return "winchester_salvo";
            }
            if (cap.Fit(role, 0f) <= 0f && !(role == MissionType.Soj && cap.Jammer))
            {
                AirframeKinematics kin = AirframeCatalog.CombatKinematicsOf(aircraft.definition);
                if (AirRoleWorth.FallbackFit(role, in cap, in kin, AirframeCatalog.WorthCostOf(aircraft.definition),
                    Brain.FightWorthGate.ShortMissilesRtb) > 0f)
                {
                    return null; // the planner took it with these stores
                }
                return "winchester";
            }
            return null;
        }

        private static void EndPackage(DirectorState s, Package pkg, string reason, RequestState next, double now)
        {
            for (int k = 0; k < pkg.Members.Count; k++)
            {
                Member m = pkg.Members[k];
                BotState bot = BotRegistry.FindById(m.BotId);
                if (bot != null && pkg.Request.Raid)
                {
                    TraceRaidOf(s, pkg, bot, "end", reason, pkg.Request.TargetPos);
                }
                if (bot != null && ReferenceEquals(bot.Assignment, m.A))
                {
                    bot.Assignment = null;
                    KeepInOperation(bot, pkg.Request, reason, now);
                    TraceRelease(s, bot, m.A, reason);
                }
            }
            MissionRequest r = pkg.Request;
            r.PackageId = 0;
            r.OpenSlots = false;
            if (r.State != next)
            {
                SetState(s, r, next, reason, now);
            }
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirPackage);
            e.Faction = s.Name;
            e.A = "end:" + reason;
            e.B = pkg.Roles;
            e.I0 = pkg.Id;
            e.I1 = r.Id;
            e.F0 = pkg.Members.Count;
            e.F1 = (float)(now - pkg.CreatedAt);
            e.F2 = float.NaN;
            e.F3 = float.NaN;
            e.F4 = float.NaN;
            e.F5 = float.NaN;
            e.F6 = r.WaitCycles;
            e.F7 = 0f;
            TraceLog.Emit(ref e, null);
            LogDecision(s, DecisionCategory.Package, next == RequestState.Done ? DecisionTone.Good : DecisionTone.Warn, r.Id, pkg.Id, 0,
                "Ended Pkg #" + pkg.Id + " (" + reason + ")",
                "Req #" + r.Id + " -> " + MissionTypes.Name(next) + ", lasted " + F((float)(now - pkg.CreatedAt), "0") + "s");
            pkg.Members.Clear();
        }

        private static void ReleaseAll(string reason)
        {
            double now = Time.timeSinceLevelLoad;
            for (int i = 0; i < States.Count; i++)
            {
                DirectorState s = States[i];
                for (int k = 0; k < s.Packages.Count; k++)
                {
                    EndPackage(s, s.Packages[k], reason, RequestState.Done, now);
                }
                s.Packages.Clear();
            }
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                bots[i].Assignment = null;
            }
        }

        internal static bool TargetAlive(uint id)
        {
            return id != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit u) && u != null && !u.disabled;
        }

        private static Package FindPackage(DirectorState s, int id)
        {
            for (int i = 0; i < s.Packages.Count; i++)
            {
                if (s.Packages[i].Id == id)
                {
                    return s.Packages[i];
                }
            }
            return null;
        }
    }
}

using System;
using System.Collections.Generic;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>One AI aircraft gives up its slot for a needed Mercator (<see cref="SlotRelease"/>, tracker #138).</summary>
    internal static partial class FactionDirector
    {
        internal sealed class SlotReleaseState
        {
            /// <summary>The aircraft that gives up its slot, 0 = none.</summary>
            public uint BotId;
            public bool Ejected;
            public double At;
            public double LastEjectAt = double.NegativeInfinity;
            public double NextAt = double.NegativeInfinity;
        }

        private static readonly List<SlotCandidate> SlotCandidates = new List<SlotCandidate>(16);

        /// <summary>For the launch decision: may a sortie with a strong laser use a freed slot, or one above the limit?</summary>
        internal static SlotGrant LaserSlotGrant(FactionHQ hq)
        {
            DirectorState s = StateOf(hq);
            if (s == null || s.SlotRelease.BotId == 0)
            {
                return SlotGrant.None;
            }
            return SlotRelease.Grant(true, s.LaserWanted, Homebound(s, BotRegistry.FindById(s.SlotRelease.BotId)));
        }

        private static bool Homebound(DirectorState s, BotState bot)
            => bot != null && !s.SlotRelease.Ejected && !bot.DeathReported && bot.Aircraft != null && !bot.Aircraft.disabled
                && bot.Assignment == null && (bot.UpgradeRtb || IsLanding(bot));

        private static bool IsLanding(BotState bot)
        {
            Pilot p = bot.Pilot;
            return p != null && p.currentState != null
                && (ReferenceEquals(p.currentState, p.AILandingState) || ReferenceEquals(p.currentState, p.AIHeloLandingState));
        }

        private static void UpdateSlotRelease(DirectorState s, double now)
        {
            SlotReleaseState r = s.SlotRelease;
            if (r.BotId != 0)
            {
                BotState bot = BotRegistry.FindById(r.BotId);
                if (Homebound(s, bot))
                {
                    return; // the Mercator may be up already: no second aircraft above the limit before this one is gone
                }
                bool wanted = s.LaserWanted;
                if (wanted && now - r.At < SlotRelease.HoldSeconds)
                {
                    return;
                }
                if (wanted)
                {
                    r.NextAt = now + SlotRelease.RetrySeconds;
                }
                TraceSlotRelease(s, bot, "end", wanted ? "no_launch" : bot != null && bot.Assignment != null ? "task" : "done", 0f, now);
                r.BotId = 0;
                r.Ejected = false;
                return;
            }
            if (!s.LaserWanted || !s.LaserSupply || !DirectorConfig.LaserSlotRelease.Value || now < r.NextAt || !AsksForLaser(s)
                || !SortieFactory.OnlyLimitBlocks(s.Hq))
            {
                return;
            }
            CollectSlotCandidates(s);
            int i = SlotRelease.Pick(SlotCandidates, s.LaserNeed, DirectorConfig.LaserSlotEject.Value, DirectorConfig.LaserSlotEjectMaxHull.Value,
                now - r.LastEjectAt, out SlotAction action);
            if (i < 0)
            {
                return;
            }
            SlotCandidate c = SlotCandidates[i];
            BotState chosen = BotRegistry.FindById(c.Id);
            r.BotId = c.Id;
            r.At = now;
            r.Ejected = action == SlotAction.Eject;
            TraceSlotRelease(s, chosen, r.Ejected ? "eject" : "land", c.Use.ToString(), c.HullValue, now);
            LogDecision(s, DecisionCategory.Package, DecisionTone.Neutral, 0, 0, chosen.Id, (r.Ejected ? "Ejects: " : "Goes home: ") + chosen.Label,
                "its slot is needed for a Mercator against Piledrivers (" + c.Use + ")");
            LeavePackage(s, chosen, "slot_release", now);
            if (r.Ejected)
            {
                r.LastEjectAt = now;
                chosen.Aircraft.StartEjectionSequence();
            }
            else if (c.Use != SlotUse.GoingHome)
            {
                chosen.UpgradeRtb = true;
            }
        }

        private static bool AsksForLaser(DirectorState s)
        {
            for (int i = 0; i < s.Demands.Count; i++)
            {
                if (s.Demands[i].NeedBmdLaser)
                {
                    return true;
                }
            }
            return false;
        }

        private static void CollectSlotCandidates(DirectorState s)
        {
            SlotCandidates.Clear();
            string posture = DirectorConfig.PrioritySet.Value;
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState bot = bots[i];
                Aircraft a = bot.Aircraft;
                if (!bot.IsDirectorCombatant || bot.DeathReported || a == null || a.disabled || a.NetworkHQ != s.Hq || a.definition == null
                    || bot.Pilot == null || bot.Pilot.ejected)
                {
                    continue;
                }
                SlotUse use = UseOf(s, bot);
                if (use == SlotUse.Needed)
                {
                    continue;
                }
                GlobalPosition p = a.GlobalPosition();
                var at = new XZ(p.x, p.z);
                bool foe = NearestEnemyAirbase(s.Hq, at, out XZ enemy);
                MissionType role = bot.Assignment != null ? bot.Assignment.Role : MissionType.Cap;
                SlotCandidates.Add(new SlotCandidate
                {
                    Id = bot.Id,
                    Use = use,
                    Busy = bot.Tactics.Threats.Count > 0 || Pure.Brain.BrainModes.IsFighting(bot.Brain.Mode) || BusyInCombat(bot) || SupportsMissile(bot),
                    WholeSlot = SortieFactory.SlotWeightOf(a) >= 1f,
                    CanLand = bot.IsCombatHelo || IdleLanding.CanLand(bot),
                    HullValue = a.definition.value,
                    Suitability = AirframeCatalog.Suitability(a.definition, role, false, posture, false),
                    Height = a.radarAlt,
                    OwnSide = !foe || XZ.Distance(at, NearestAirbase(s.Hq, at)) < XZ.Distance(at, enemy),
                    HasSeat = !bot.IsMechanical,
                });
            }
        }

        private static SlotUse UseOf(DirectorState s, BotState bot)
        {
            Assignment a = bot.Assignment;
            if (a == null && (bot.UpgradeRtb || IsLanding(bot)))
            {
                return SlotUse.GoingHome;
            }
            bool flying = bot.IsPlane
                ? bot.Pilot.AICombatState != null && ReferenceEquals(bot.Pilot.currentState, bot.Pilot.AICombatState)
                : bot.Pilot.AIHeloCombatState != null && ReferenceEquals(bot.Pilot.currentState, bot.Pilot.AIHeloCombatState);
            if (!flying || AI.Tactics.PilotProfile.Loadout(bot).IsAwacs || CapabilityReader.Of(bot.Aircraft).HasBmdLaser)
            {
                return SlotUse.Needed;
            }
            if (a == null)
            {
                // Just taken off for a request: it gets its task in a moment.
                return bot.SpawnRequestId != 0 ? SlotUse.Needed : SlotUse.NoTask;
            }
            MissionRequest r = s.Queue.Find(a.RequestId);
            if (r == null || a.Stratobomb)
            {
                return SlotUse.Needed;
            }
            if (a.Role != MissionType.Cap && a.Role != MissionType.Strike)
            {
                return SlotUse.Needed;
            }
            if (a.Role == MissionType.Strike)
            {
                GlobalPosition p = bot.Aircraft.GlobalPosition();
                if (bot.Scorecard.AgLast < bot.Scorecard.AgInit || XZ.Distance(new XZ(p.x, p.z), r.TargetPos) <= SlotFinalMeters)
                {
                    return SlotUse.Needed;
                }
            }
            if (r.TaskId != null && r.TaskId.StartsWith("standing:", StringComparison.Ordinal))
            {
                return SlotUse.Standing;
            }
            return a.Role == MissionType.Cap ? SlotUse.Cap : SlotUse.UnfiredStrike;
        }

        /// <summary>A striker this close to its target does its job first, m.</summary>
        private const double SlotFinalMeters = 30000.0;

        /// <summary>The bot loses its task; a package without members ends and its request is open again.</summary>
        private static void LeavePackage(DirectorState s, BotState bot, string reason, double now)
        {
            Assignment a = bot.Assignment;
            if (a == null)
            {
                return;
            }
            for (int p = s.Packages.Count - 1; p >= 0; p--)
            {
                Package pkg = s.Packages[p];
                if (pkg.Id != a.PackageId)
                {
                    continue;
                }
                for (int m = pkg.Members.Count - 1; m >= 0; m--)
                {
                    if (pkg.Members[m].BotId == bot.Id)
                    {
                        pkg.Members.RemoveAt(m);
                        break;
                    }
                }
                if (pkg.Members.Count == 0)
                {
                    s.Packages.RemoveAt(p);
                    if (pkg.Request.State == RequestState.Flying)
                    {
                        SetState(s, pkg.Request, RequestState.Open, reason, now);
                    }
                }
                break;
            }
            bot.Assignment = null;
            TraceRelease(s, bot, a, reason);
        }

        /// <summary>A Mercator starts one above the limit.</summary>
        internal static void OnLaserOverLimit(FactionHQ hq)
        {
            DirectorState s = StateOf(hq);
            if (s != null)
            {
                TraceSlotRelease(s, BotRegistry.FindById(s.SlotRelease.BotId), "over_limit", null, 0f, Time.timeSinceLevelLoad);
            }
        }

        private static void TraceSlotRelease(DirectorState s, BotState bot, string action, string reason, float hull, double now)
        {
            int free = SortieFactory.FreeSlots(s.Hq, out float limit);
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.SlotRelease);
            e.Faction = s.Name;
            e.A = action;
            e.B = reason;
            e.I0 = (int)s.SlotRelease.BotId;
            e.I1 = (int)s.LaserNeed;
            e.F0 = hull;
            e.F1 = (float)(now - s.SlotRelease.At);
            e.F2 = free;
            e.F3 = limit;
            TraceLog.Emit(ref e, bot);
        }
    }
}

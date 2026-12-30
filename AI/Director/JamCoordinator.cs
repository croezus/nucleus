using System.Collections.Generic;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// Per-faction coordinator for tactical and operational offensive jamming requests (<see cref="JamRequestBoard"/>).
    /// AI bots (spiked/locked by surface SAMs, or strikers blocked by radar AD) and <see cref="FactionDirector"/> post requests here;
    /// airborne EW aircraft (<see cref="AI.Brain.AuxSystems"/>) service in-range requests immediately and report active jamming back,
    /// while <see cref="FactionDirector"/> tasks or repositions SOJ aircraft to cover unserviced requests.
    /// </summary>
    internal static class JamCoordinator
    {
        private sealed class FactionBoard
        {
            public FactionHQ Hq;
            public readonly JamRequestBoard Board = new JamRequestBoard();
            public readonly JamClaims Claims = new JamClaims();
        }

        private static readonly List<FactionBoard> Boards = new List<FactionBoard>(4);

        public static void Reset()
        {
            Boards.Clear();
        }

        public static JamRequestBoard BoardOf(FactionHQ hq, bool create = false) => FactionOf(hq, create)?.Board;

        private static FactionBoard FactionOf(FactionHQ hq, bool create)
        {
            if (hq == null)
            {
                return null;
            }
            for (int i = 0; i < Boards.Count; i++)
            {
                if (ReferenceEquals(Boards[i].Hq, hq))
                {
                    return Boards[i];
                }
            }
            if (!create)
            {
                return null;
            }
            var fb = new FactionBoard { Hq = hq };
            Boards.Add(fb);
            return fb;
        }

        /// <summary>
        /// Posts a jam request for a tracked enemy radar/SAM emitter. Non-cheating: ignores units not tracked by <paramref name="hq"/>.
        /// </summary>
        public static bool RequestJam(
            FactionHQ hq,
            Unit emitter,
            JamRequestReason reason,
            uint requesterId,
            float priority,
            float ttlSeconds)
        {
            if (hq == null || emitter == null || emitter.disabled || emitter.NetworkHQ == null || emitter.NetworkHQ == hq)
            {
                return false;
            }
            if (emitter is Missile)
            {
                return false;
            }
            TrackingInfo trk = hq.GetTrackingData(emitter.persistentID);
            if (trk == null)
            {
                return false;
            }
            GlobalPosition gp = trk.GetPosition();
            return RequestJamById(hq, emitter.persistentID.Id, new XZ(gp.x, gp.z), reason, requesterId, priority, ttlSeconds);
        }

        /// <summary>Posts a jam request by known tracked unit ID and position (used by <see cref="FactionDirector"/>).</summary>
        public static bool RequestJamById(
            FactionHQ hq,
            uint targetId,
            XZ pos,
            JamRequestReason reason,
            uint requesterId,
            float priority,
            float ttlSeconds)
        {
            if (hq == null || targetId == 0)
            {
                return false;
            }
            JamRequestBoard board = BoardOf(hq, create: true);
            double now = Time.timeSinceLevelLoad;
            bool created = board.Post(targetId, pos, priority, reason, requesterId, now, ttlSeconds);
            if (created)
            {
                var e = TraceEvent.Of(Subsystem.Director, TraceKind.BrainAux);
                e.A = "jam_req";
                e.B = reason.ToString();
                e.I0 = targetId;
                e.I1 = requesterId;
                e.F0 = priority;
                TraceLog.Emit(ref e, requesterId != 0 ? BotRegistry.FindById(requesterId) : null);
            }
            return created;
        }

        /// <summary>Another EW aircraft of <paramref name="hq"/> jams this emitter: one is enough (<see cref="JamClaims"/>).</summary>
        /// <param name="assigned">The Director sent the asking aircraft to jam this very radar.</param>
        public static bool JammedByOther(FactionHQ hq, uint targetId, uint jammerBotId, bool assigned, double now)
        {
            FactionBoard fb = FactionOf(hq, create: false);
            return fb != null && fb.Claims.TakenByOther(targetId, jammerBotId, assigned, now);
        }

        /// <summary>Records that an airborne EW aircraft is actively jamming the given target IDs.</summary>
        /// <param name="assignedTarget">The radar the Director sent it to jam, 0 = none.</param>
        public static void ReportActiveJam(FactionHQ hq, uint jammerBotId, uint[] targetIds, int count, uint assignedTarget, double now)
        {
            if (targetIds == null || count <= 0)
            {
                return;
            }
            FactionBoard fb = FactionOf(hq, create: true);
            if (fb == null)
            {
                return;
            }
            for (int i = 0; i < count; i++)
            {
                if (targetIds[i] != 0)
                {
                    fb.Board.MarkServiced(targetIds[i], jammerBotId, now);
                    fb.Claims.Claim(targetIds[i], jammerBotId, targetIds[i] == assignedTarget, now);
                }
            }
        }

        /// <summary>
        /// Returns true when <paramref name="targetId"/> is currently being actively jammed by a friendly EW aircraft
        /// (via <see cref="JamRequestBoard"/> service timestamp or live <c>Radar.IsJammed()</c> state on the tracked unit).
        /// </summary>
        public static bool IsActivelyJammed(FactionHQ hq, uint targetId, double now, double freshSeconds = 4.0)
        {
            if (hq == null || targetId == 0)
            {
                return false;
            }
            JamRequestBoard board = BoardOf(hq, create: false);
            if (board != null && board.TryGet(targetId, out JamRequest jr) && jr.IsServiced(now, freshSeconds))
            {
                return true;
            }
            if (UnitRegistry.TryGetUnit(new PersistentID { Id = targetId }, out Unit u)
                && u != null && !u.disabled && u.radar is Radar r && r.IsJammed())
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// Returns true when <paramref name="hq"/> currently has at least one live airborne AI aircraft equipped with
        /// an offensive jamming pod (e.g. Medusa SOJ, Medusa SEAD+Jammer, or AWACS+Jammer).
        /// </summary>
        public static bool HasAirborneJammer(FactionHQ hq)
        {
            if (hq == null)
            {
                return false;
            }
            IReadOnlyList<BotState> all = BotRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                BotState b = all[i];
                if (b == null || b.DeathReported || b.Aircraft == null || b.Aircraft.disabled || b.Aircraft.NetworkHQ != hq)
                {
                    continue;
                }
                if (b.Brain.Aux.JamStation != null || CapabilityReader.Of(b.Aircraft).Jammer)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Prunes expired and dead-unit requests across all factions (called from Director tick).</summary>
        public static void PruneAll(double now)
        {
            for (int i = Boards.Count - 1; i >= 0; i--)
            {
                if (Boards[i].Hq == null)
                {
                    Boards.RemoveAt(i);
                    continue;
                }
                JamRequestBoard board = Boards[i].Board;
                board.Prune(now);
                Boards[i].Claims.Prune(now);
                IReadOnlyList<JamRequest> items = board.Items;
                for (int k = items.Count - 1; k >= 0; k--)
                {
                    uint id = items[k].TargetId;
                    if (!UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit u) || u == null || u.disabled)
                    {
                        board.Remove(id);
                    }
                }
            }
        }
    }
}

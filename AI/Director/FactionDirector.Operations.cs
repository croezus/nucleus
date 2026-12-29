using System;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;

namespace Nucleus.AI.Director
{
    internal static partial class FactionDirector
    {
        // ------------------------------------------------------------------ operations (OperationPlanner)

        private static bool OperationsOn => DirectorConfig.PackagesOn && DirectorConfig.OperationsEnabled.Value;

        /// <summary>After the packages were refreshed (their ends decide the steps) and before the candidates are collected.</summary>
        private static void UpdateOperations(DirectorState s, double now)
        {
            if (!OperationsOn)
            {
                if (s.Operations.Count > 0)
                {
                    s.Operations.Clear();
                    for (int i = 0; i < s.Queue.Items.Count; i++)
                    {
                        s.Queue.Items[i].OperationId = 0;
                    }
                }
                return;
            }
            SortieFactory.FreeSlots(s.Hq, out float limit);
            int max = DirectorConfig.OperationsMaxActive.Value;
            var tuning = new OperationTuning
            {
                MaxActive = limit < SeveralOrdersLimit ? Math.Min(1, max) : max,
                FollowUpMeters = DirectorConfig.OperationsFollowUpMeters.Value,
                MaxLosses = DirectorConfig.OperationsMaxLosses.Value,
            };
            OperationPlanner.Update(s.Operations, s.Queue, in tuning, now, ref s.NextOperationId, (op, action) => TraceOperation(s, op, action, now));
        }

        /// <summary>The strike waits for the SEAD / DEAD step of its operation.</summary>
        private static bool HeldByOperation(DirectorState s, MissionRequest r)
            => OperationsOn && r.OperationId != 0 && OperationPlanner.HoldsStrike(OperationPlanner.Find(s.Operations, r.OperationId), r);

        /// <summary>The bot's target died: for a while it prefers the next task of the same operation.</summary>
        private static void KeepInOperation(BotState bot, MissionRequest r, string reason, double now)
        {
            if (r.OperationId != 0 && string.Equals(reason, RequestLife.TargetDead, StringComparison.Ordinal))
            {
                bot.OperationId = r.OperationId;
                bot.OperationUntil = now + OperationPlanner.BotMemorySeconds;
            }
        }

        private static void CountOperationLoss(DirectorState s, MissionRequest r)
        {
            Operation op = OperationPlanner.Find(s.Operations, r.OperationId);
            if (op != null)
            {
                op.Losses++;
            }
        }

        /// <summary>One line per active operation for the debug UI.</summary>
        internal static string DescribeOperation(DirectorState s, Operation op, double now)
        {
            MissionRequest r = s.Queue.Find(op.RequestId);
            string target = r == null || string.IsNullOrEmpty(r.TargetType) ? "Unit #" + op.TargetId : r.TargetType + " #" + op.TargetId;
            return OperationPlanner.Describe(op, target + " (Req #" + op.RequestId + ")", now);
        }

        private static void TraceOperation(DirectorState s, Operation op, string action, double now)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirOperation);
            e.Faction = s.Name;
            e.A = action;
            e.B = op.Step.ToString().ToLowerInvariant();
            e.C = op.End;
            e.I0 = op.Id;
            e.I1 = op.RequestId;
            e.I2 = op.TargetId;
            e.F0 = op.Kills;
            e.F1 = op.Losses;
            e.F2 = op.FailedSteps;
            e.F3 = op.Threats;
            e.F4 = (float)(now - op.CreatedAt);
            TraceLog.Emit(ref e, null);
            LogDecision(s, DecisionCategory.Package, op.End == null || op.End == OperationPlanner.EndDone ? DecisionTone.Good : DecisionTone.Warn,
                op.RequestId, 0, 0, "Operation #" + op.Id + " " + action + (op.End != null ? ": " + op.End : ""), DescribeOperation(s, op, now));
        }
    }
}

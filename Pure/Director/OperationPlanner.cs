using System;
using System.Collections.Generic;
using System.Globalization;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    public enum OperationStep : byte
    {
        /// <summary>The air defence around the target goes first; the strike waits.</summary>
        Suppress,
        Strike,
        /// <summary>The target is dead or gone: the next one near it is looked for.</summary>
        FollowUp,
    }

    /// <summary>A line of tasks around one main target. It owns no aircraft: it marks requests of the queue.</summary>
    public sealed class Operation
    {
        public int Id;
        /// <summary>The strike request it is about now.</summary>
        public int RequestId;
        public uint TargetId;
        public XZ Pos;
        public OperationStep Step;
        public double CreatedAt;
        public double StepSince;
        public int Kills;
        public int Losses;
        /// <summary>Failed steps since the last kill.</summary>
        public int FailedSteps;
        /// <summary>SEAD / DEAD requests around the target at the last update.</summary>
        public int Threats;
        public bool WasFlying;
        /// <summary>The suppression took too long: the strike goes with what its package brings.</summary>
        public bool StrikeAnyway;
        /// <summary>Why it is over (null = active).</summary>
        public string End;
        public double EndedAt;

        public bool Active => End == null;
    }

    public struct OperationTuning
    {
        public int MaxActive;
        /// <summary>The next target is looked for this far from the last one; two operations keep this far apart, m.</summary>
        public float FollowUpMeters;
        public int MaxLosses;

        public static OperationTuning Default => new OperationTuning { MaxActive = 2, FollowUpMeters = 25000f, MaxLosses = 3 };
    }

    /// <summary>
    /// Operations of a faction: suppress the air defence, strike, go on to the next target near it. The requests stay ordinary ones
    /// (life, risk check, economy); an operation marks them (<see cref="MissionRequest.OperationId"/>), which raises their priority.
    /// Zero Unity dependencies.
    /// </summary>
    public static class OperationPlanner
    {
        public const int MaxFailedSteps = 2;
        public const double MaxSeconds = 900.0;
        /// <summary>No new operation starts around the place of one that failed for this long, s.</summary>
        public const double PauseSeconds = 300.0;
        /// <summary>Longest wait of the strike for the suppression, s.</summary>
        public const double SuppressSeconds = 300.0;
        public const double FollowUpSeconds = 60.0;
        /// <summary>A bot whose target died prefers the next task of the same operation for this long, s.</summary>
        public const double BotMemorySeconds = 30.0;
        public const float PriorityBoost = 1.5f;

        public const string DeadPrefix = "dead:";
        public const string EndDone = "done";
        public const string EndNoTarget = "no_target";

        /// <summary>One director tick. <paramref name="onEvent"/>: "start", "step", "next", "end".</summary>
        public static void Update(List<Operation> ops, RequestQueue queue, in OperationTuning tuning, double now, ref int nextId,
            Action<Operation, string> onEvent = null)
        {
            for (int i = ops.Count - 1; i >= 0; i--)
            {
                Operation op = ops[i];
                if (op.Active)
                {
                    Advance(op, ops, queue, in tuning, now, onEvent);
                }
                if (!op.Active && (!Pauses(op) || now - op.EndedAt > PauseSeconds))
                {
                    ops.RemoveAt(i);
                }
            }
            for (int active = ActiveCount(ops); active < tuning.MaxActive; active++)
            {
                MissionRequest main = PickMain(ops, queue, in tuning, now);
                if (main == null)
                {
                    break;
                }
                var op = new Operation { Id = nextId++, CreatedAt = now };
                SetMain(op, main, queue, now);
                ops.Add(op);
                onEvent?.Invoke(op, "start");
            }
            Mark(ops, queue);
        }

        public static int ActiveCount(List<Operation> ops)
        {
            int n = 0;
            for (int i = 0; i < ops.Count; i++)
            {
                n += ops[i].Active ? 1 : 0;
            }
            return n;
        }

        public static Operation Find(List<Operation> ops, int id)
        {
            for (int i = 0; i < ops.Count && id != 0; i++)
            {
                if (ops[i].Id == id && ops[i].Active)
                {
                    return ops[i];
                }
            }
            return null;
        }

        /// <summary>The strike of this operation waits until the air defence around it is dealt with.</summary>
        public static bool HoldsStrike(Operation op, MissionRequest r)
            => op != null && op.RequestId == r.Id && op.Step == OperationStep.Suppress;

        /// <summary>
        /// One radar SAM is the job of the package's own SEAD. Several, or a target refused for its air defence, need a step of their own,
        /// if there is a SEAD / DEAD request to do it.
        /// </summary>
        public static OperationStep StepOf(MissionRequest main, int threats)
        {
            if (main.State == RequestState.Flying || threats == 0)
            {
                return OperationStep.Strike;
            }
            return main.State == RequestState.Rejected || (main.LastVerdict == CheckVerdict.NeedSead && main.LastSuppressibleCount >= 2)
                ? OperationStep.Suppress : OperationStep.Strike;
        }

        /// <summary>A live SEAD or DEAD request against something that covers <paramref name="target"/>.</summary>
        public static bool Suppresses(MissionRequest r, XZ target)
        {
            if (r.State == RequestState.Done || r.State == RequestState.Rejected)
            {
                return false;
            }
            float reach = r.Type == MissionType.Sead ? Math.Max(15000f, r.ThreatRange + 3000f)
                : IsDead(r) ? Math.Max(8000f, r.ThreatRange + 2500f) : 0f;
            return reach > 0f && XZ.Distance(r.TargetPos, target) <= reach;
        }

        public static string Describe(Operation op, string target, double now)
            => "OP #" + op.Id.ToString(CultureInfo.InvariantCulture) + " " + op.Step.ToString().ToUpperInvariant() + "  " + target
                + "  kills " + op.Kills.ToString(CultureInfo.InvariantCulture)
                + "  lost " + op.Losses.ToString(CultureInfo.InvariantCulture)
                + "  failed " + op.FailedSteps.ToString(CultureInfo.InvariantCulture)
                + "  " + (now - op.CreatedAt).ToString("0", CultureInfo.InvariantCulture) + " s";

        private static void Advance(Operation op, List<Operation> ops, RequestQueue queue, in OperationTuning tuning, double now,
            Action<Operation, string> onEvent)
        {
            if (op.Losses >= tuning.MaxLosses)
            {
                Finish(op, "losses", now, onEvent);
                return;
            }
            if (now - op.CreatedAt > MaxSeconds)
            {
                Finish(op, "timeout", now, onEvent);
                return;
            }
            if (op.Step != OperationStep.FollowUp)
            {
                AdvanceMain(op, queue.Find(op.RequestId), queue, now, onEvent);
            }
            if (op.FailedSteps >= MaxFailedSteps)
            {
                Finish(op, "failed", now, onEvent);
                return;
            }
            if (op.Step != OperationStep.FollowUp)
            {
                return;
            }
            MissionRequest next = NextTarget(op, ops, queue, in tuning);
            if (next != null)
            {
                SetMain(op, next, queue, now);
                onEvent?.Invoke(op, "next");
            }
            else if (now - op.StepSince > FollowUpSeconds)
            {
                Finish(op, op.Kills > 0 ? EndDone : EndNoTarget, now, onEvent);
            }
        }

        private static void AdvanceMain(Operation op, MissionRequest main, RequestQueue queue, double now, Action<Operation, string> onEvent)
        {
            if (main == null || main.State == RequestState.Done)
            {
                if (main != null && string.Equals(main.Reason, RequestLife.TargetDead, StringComparison.Ordinal))
                {
                    op.Kills++;
                    op.FailedSteps = 0;
                }
                SetStep(op, OperationStep.FollowUp, now, onEvent);
                return;
            }
            op.Pos = main.TargetPos;
            op.TargetId = main.TargetId;
            bool flying = main.State == RequestState.Flying;
            bool failed = op.WasFlying && !flying && !Replanned(main.Reason);
            op.WasFlying = flying;
            int threats = CountThreats(queue, op.Pos);
            if (main.State == RequestState.Rejected)
            {
                if (threats == 0 || op.StrikeAnyway)
                {
                    op.FailedSteps++; // nothing here can open the way to it: another target
                    SetStep(op, OperationStep.FollowUp, now, onEvent);
                    return;
                }
                if (threats < op.Threats)
                {
                    main.CooldownUntil = Math.Min(main.CooldownUntil, now); // one of them is gone: check the strike again
                    main.CheckedAt = double.NegativeInfinity;
                }
            }
            op.Threats = threats;
            OperationStep want = op.StrikeAnyway ? OperationStep.Strike : StepOf(main, threats);
            if (want == OperationStep.Suppress && op.Step == OperationStep.Suppress && now - op.StepSince > SuppressSeconds)
            {
                failed = true;
                op.StrikeAnyway = true;
                want = OperationStep.Strike;
            }
            op.FailedSteps += failed ? 1 : 0;
            if (want != op.Step)
            {
                SetStep(op, want, now, onEvent);
            }
        }

        /// <summary>The package was taken apart by the director itself, not beaten.</summary>
        private static bool Replanned(string reason)
            => reason == "reassigned" || reason == "need_sead";

        private static void SetMain(Operation op, MissionRequest main, RequestQueue queue, double now)
        {
            op.RequestId = main.Id;
            op.TargetId = main.TargetId;
            op.Pos = main.TargetPos;
            op.WasFlying = main.State == RequestState.Flying;
            op.StrikeAnyway = false;
            op.Threats = CountThreats(queue, op.Pos);
            op.Step = StepOf(main, op.Threats);
            op.StepSince = now;
        }

        private static void SetStep(Operation op, OperationStep step, double now, Action<Operation, string> onEvent)
        {
            op.Step = step;
            op.StepSince = now;
            onEvent?.Invoke(op, "step");
        }

        private static void Finish(Operation op, string reason, double now, Action<Operation, string> onEvent)
        {
            op.End = reason;
            op.EndedAt = now;
            onEvent?.Invoke(op, "end");
        }

        /// <summary>An operation that ran out of targets leaves no pause behind.</summary>
        private static bool Pauses(Operation op) => op.End != EndDone && op.End != EndNoTarget;

        private static MissionRequest PickMain(List<Operation> ops, RequestQueue queue, in OperationTuning tuning, double now)
        {
            MissionRequest best = null;
            IReadOnlyList<MissionRequest> items = queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                if (!Eligible(r, queue) || NearOperation(ops, r.TargetPos, tuning.FollowUpMeters))
                {
                    continue;
                }
                if (best == null || Better(r, best, queue, now))
                {
                    best = r;
                }
            }
            return best;
        }

        private static bool Better(MissionRequest a, MissionRequest b, RequestQueue queue, double now)
        {
            int tier = RequestQueue.Tier(a).CompareTo(RequestQueue.Tier(b));
            return tier != 0 ? tier > 0 : queue.Effective(a, now) > queue.Effective(b, now);
        }

        private static MissionRequest NextTarget(Operation op, List<Operation> ops, RequestQueue queue, in OperationTuning tuning)
        {
            MissionRequest best = null;
            double bestD = tuning.FollowUpMeters;
            IReadOnlyList<MissionRequest> items = queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                double d = XZ.Distance(r.TargetPos, op.Pos);
                if (d <= bestD && Eligible(r, queue) && !IsMain(ops, r.Id, op))
                {
                    best = r;
                    bestD = d;
                }
            }
            return best;
        }

        private static bool Eligible(MissionRequest r, RequestQueue queue)
        {
            if (r.Type != MissionType.Strike || r.TargetId == 0 || r.Stratobomb || r.Raid || IsDead(r) || r.State == RequestState.Done)
            {
                return false;
            }
            return r.State != RequestState.Rejected || (r.Seen && CountThreats(queue, r.TargetPos) > 0);
        }

        private static bool IsDead(MissionRequest r)
            => r.Type == MissionType.Strike && r.TaskId != null && r.TaskId.StartsWith(DeadPrefix, StringComparison.Ordinal);

        private static bool NearOperation(List<Operation> ops, XZ pos, float meters)
        {
            for (int i = 0; i < ops.Count; i++)
            {
                if (XZ.Distance(ops[i].Pos, pos) <= meters)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsMain(List<Operation> ops, int requestId, Operation except)
        {
            for (int i = 0; i < ops.Count; i++)
            {
                if (ops[i].Active && ops[i] != except && ops[i].RequestId == requestId)
                {
                    return true;
                }
            }
            return false;
        }

        private static int CountThreats(RequestQueue queue, XZ target)
        {
            int n = 0;
            IReadOnlyList<MissionRequest> items = queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                n += Suppresses(items[i], target) ? 1 : 0;
            }
            return n;
        }

        /// <summary>Marks the main strike, and the SEAD / DEAD around it during the suppression; one under way keeps its mark.</summary>
        private static void Mark(List<Operation> ops, RequestQueue queue)
        {
            IReadOnlyList<MissionRequest> items = queue.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MissionRequest r = items[i];
                int id = 0;
                for (int k = 0; k < ops.Count && id == 0; k++)
                {
                    Operation op = ops[k];
                    if (op.Active && ((op.Step != OperationStep.FollowUp && op.RequestId == r.Id)
                        || (Suppresses(r, op.Pos) && (op.Step == OperationStep.Suppress
                            || (r.OperationId == op.Id && r.State == RequestState.Flying)))))
                    {
                        id = op.Id;
                    }
                }
                r.OperationId = id;
            }
        }
    }
}

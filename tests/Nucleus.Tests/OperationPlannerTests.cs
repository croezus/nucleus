using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class OperationPlannerTests
    {
        private readonly RequestQueue _q = new RequestQueue();
        private readonly List<Operation> _ops = new List<Operation>();
        private readonly List<string> _events = new List<string>();
        private int _next = 1;

        private void Tick(double now, int maxActive = 1)
        {
            OperationTuning t = OperationTuning.Default;
            t.MaxActive = maxActive;
            OperationPlanner.Update(_ops, _q, in t, now, ref _next, (op, a) => _events.Add(a + ":" + (op.End ?? op.Step.ToString())));
        }

        private MissionRequest Strike(uint id, double x, float prio = 100f)
            => _q.Upsert(MissionType.Strike, id, null, new XZ(x, 0), prio, RequestSource.Director, 0, out _);

        private MissionRequest Sead(uint id, double x)
        {
            MissionRequest r = _q.Upsert(MissionType.Sead, id, "sead:" + id, new XZ(x, 0), 80f, RequestSource.Director, 0, out _);
            r.ThreatRange = 20000f;
            return r;
        }

        private static void End(MissionRequest r, RequestState state, string reason)
        {
            r.State = state;
            r.Reason = reason;
        }

        [Fact]
        public void OneSam_IsLeftToThePackage()
        {
            MissionRequest r = Strike(1, 0);
            r.LastVerdict = CheckVerdict.NeedSead;
            r.LastSuppressibleCount = 1;
            MissionRequest sead = Sead(9, 5000);
            Tick(0);
            Assert.Equal(OperationStep.Strike, _ops[0].Step);
            Assert.False(OperationPlanner.HoldsStrike(_ops[0], r));
            Assert.Equal(_ops[0].Id, r.OperationId);
            Assert.Equal(0, sead.OperationId);
        }

        [Fact]
        public void SeveralSams_SuppressFirst_ThenStrike()
        {
            MissionRequest r = Strike(1, 0);
            r.LastVerdict = CheckVerdict.NeedSead;
            r.LastSuppressibleCount = 2;
            MissionRequest a = Sead(8, 5000);
            MissionRequest b = Sead(9, 6000);
            float before = _q.Effective(a, 0);
            Tick(0);
            Assert.True(OperationPlanner.HoldsStrike(_ops[0], r));
            Assert.Equal(_ops[0].Id, a.OperationId);
            Assert.Equal(before * OperationPlanner.PriorityBoost, _q.Effective(a, 0), 3);

            End(a, RequestState.Done, RequestLife.TargetDead);
            b.State = RequestState.Flying;
            r.LastSuppressibleCount = 1;
            Tick(10);
            Assert.Equal(OperationStep.Strike, _ops[0].Step);
            Assert.Equal(_ops[0].Id, b.OperationId); // under way: it keeps its mark
        }

        [Fact]
        public void SuppressionThatTakesTooLong_LetsTheStrikeGo()
        {
            MissionRequest r = Strike(1, 0);
            r.LastVerdict = CheckVerdict.NeedSead;
            r.LastSuppressibleCount = 3;
            Sead(9, 5000);
            Tick(0);
            Tick(OperationPlanner.SuppressSeconds + 10);
            Assert.False(OperationPlanner.HoldsStrike(_ops[0], r));
            Assert.Equal(1, _ops[0].FailedSteps);
        }

        [Fact]
        public void RefusedStrike_IsCheckedAgainWhenAThreatDies()
        {
            MissionRequest r = Strike(1, 0);
            End(r, RequestState.Rejected, RequestCheck.ReasonUnsuppressible);
            r.CooldownUntil = 500;
            Sead(8, 5000);
            MissionRequest b = Sead(9, 6000);
            Tick(0);
            Assert.Equal(OperationStep.Suppress, _ops[0].Step);
            End(b, RequestState.Done, RequestLife.TargetDead);
            Tick(10);
            Assert.True(r.CooldownUntil <= 10);
        }

        [Fact]
        public void RefusedStrike_WithNothingToSuppress_StartsNoOperation()
        {
            End(Strike(1, 0), RequestState.Rejected, "no_capable_airframe");
            Tick(0);
            Assert.Empty(_ops);
        }

        [Fact]
        public void DeadTarget_MovesToTheNearestOne_ThenEnds()
        {
            MissionRequest r = Strike(1, 0);
            Strike(2, 20000, 10f);
            MissionRequest near = Strike(3, 8000, 10f);
            Strike(4, 60000, 10f);
            Tick(0);
            End(r, RequestState.Done, RequestLife.TargetDead);
            Tick(10);
            Assert.Equal(near.Id, _ops[0].RequestId);
            Assert.Equal(1, _ops[0].Kills);
            Assert.Equal(_ops[0].Id, near.OperationId);
            Assert.Equal(0, r.OperationId);
        }

        [Fact]
        public void NoNextTarget_EndsAsDone_WithoutAPause()
        {
            End(Strike(1, 0), RequestState.Open, null);
            Tick(0);
            End(_q.Items[0], RequestState.Done, RequestLife.TargetDead);
            Tick(10);
            Assert.Equal(OperationStep.FollowUp, _ops[0].Step);
            Tick(10 + OperationPlanner.FollowUpSeconds + 1);
            Assert.Contains("end:done", _events);
            Assert.Empty(_ops);
        }

        [Fact]
        public void TwoFailedStrikes_EndIt_AndPauseThePlace()
        {
            MissionRequest r = Strike(1, 0);
            Tick(0);
            for (int i = 0; i < 2; i++)
            {
                r.State = RequestState.Flying;
                Tick(10 + i * 20);
                End(r, RequestState.Open, "members_out");
                Tick(20 + i * 20);
            }
            Assert.Equal("failed", _ops[0].End);
            Assert.Equal(0, r.OperationId);
            Tick(60);
            Assert.Equal(0, OperationPlanner.ActiveCount(_ops));
            Tick(40 + OperationPlanner.PauseSeconds + 1);
            Assert.Equal(1, OperationPlanner.ActiveCount(_ops));
        }

        [Fact]
        public void ReassignedMembers_AreNoFailure()
        {
            MissionRequest r = Strike(1, 0);
            r.State = RequestState.Flying;
            Tick(0);
            End(r, RequestState.Open, "reassigned");
            Tick(10);
            Assert.Equal(0, _ops[0].FailedSteps);
        }

        [Theory]
        [InlineData(3, 10, "losses")]
        [InlineData(0, 901, "timeout")]
        public void LossesAndTime_EndIt(int losses, double now, string reason)
        {
            Strike(1, 0);
            Tick(0);
            _ops[0].Losses = losses;
            Tick(now);
            Assert.Equal(reason, _ops[0].End);
        }

        [Fact]
        public void TwoOperations_KeepApart()
        {
            Strike(1, 0, 100f);
            Strike(2, 10000, 90f);
            MissionRequest far = Strike(3, 80000, 50f);
            Tick(0, maxActive: 2);
            Assert.Equal(2, _ops.Count);
            Assert.Equal(far.Id, _ops[1].RequestId);
        }

        [Fact]
        public void Fill_PrefersTheBotOfTheOperation()
        {
            var cap = default(Capability);
            cap.Add(new WeaponFacts { AntiSurface = 1f, MaxRange = 15000f, Rounds = 4 });
            var cands = new List<PlanCandidate>
            {
                new PlanCandidate { Id = 1, Pos = new XZ(20000, 0), Speed = 200f, Cap = cap },
                new PlanCandidate { Id = 2, Pos = new XZ(30000, 0), Speed = 200f, Cap = cap, OperationId = 7 },
            };
            var needs = new List<SlotNeed> { new SlotNeed(MissionType.Strike, 1, 1) };
            var picks = new List<SlotPick>();
            PackagePlanner.Fill(needs, cands, new XZ(0, 0), 0f, 50000f, picks, new List<SlotNeed>(), operationId: 7);
            Assert.Equal(2u, picks[0].Id);
            PackagePlanner.Fill(needs, cands, new XZ(0, 0), 0f, 50000f, picks, new List<SlotNeed>());
            Assert.Equal(1u, picks[0].Id);
        }
    }
}

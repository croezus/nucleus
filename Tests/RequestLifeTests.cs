using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class RequestLifeTests
    {
        private static MissionRequest Add(RequestQueue q, MissionType type, uint target, string task, RequestState state)
        {
            MissionRequest r = q.Upsert(type, target, task, default, 50f, RequestSource.Director, 0, out _);
            r.State = state;
            return r;
        }

        [Theory]
        [InlineData(MissionType.Strike, null, FlyingReason.GroundTarget)]
        [InlineData(MissionType.Strike, "objective", FlyingReason.GroundTarget)]
        [InlineData(MissionType.Strike, "dead:7", FlyingReason.GroundTarget)]
        [InlineData(MissionType.Strike, "standing:strike", FlyingReason.Producer)]
        [InlineData(MissionType.Sead, "sead:7", FlyingReason.GroundTarget)]
        [InlineData(MissionType.Intercept, null, FlyingReason.AirThreat)]
        [InlineData(MissionType.Intercept, "intercept:rear:7", FlyingReason.AirThreat)]
        [InlineData(MissionType.Intercept, "awacs_hunt:7:0", FlyingReason.AirTarget)]
        [InlineData(MissionType.Intercept, "awacs_intercept:7", FlyingReason.AirTarget)]
        [InlineData(MissionType.Intercept, "tbm:strat:0", FlyingReason.AirTarget)]
        [InlineData(MissionType.Cap, "defend:a", FlyingReason.Producer)]
        [InlineData(MissionType.Soj, "support:ew", FlyingReason.Producer)]
        [InlineData(MissionType.Awacs, "support:awacs", FlyingReason.Producer)]
        public void ReasonOf_ByTypeAndTask(MissionType type, string task, FlyingReason expected)
        {
            Assert.Equal(expected, RequestLife.ReasonOf(type, task));
        }

        [Fact]
        public void KeepFlying_WhileTheReasonStands()
        {
            Assert.True(RequestLife.KeepFlying(FlyingReason.GroundTarget, true, false));
            Assert.False(RequestLife.KeepFlying(FlyingReason.GroundTarget, false, false));
            Assert.True(RequestLife.KeepFlying(FlyingReason.AirTarget, true, false));
            Assert.False(RequestLife.KeepFlying(FlyingReason.AirTarget, false, true));
            Assert.True(RequestLife.KeepFlying(FlyingReason.AirThreat, true, true));
            Assert.False(RequestLife.KeepFlying(FlyingReason.AirThreat, true, false));
            Assert.False(RequestLife.KeepFlying(FlyingReason.Producer, true, true));
        }

        [Fact]
        public void Threatens_KeepsAMarginOverTheStartRadius()
        {
            var points = new List<DefendPointInfo> { new DefendPointInfo { Pos = new XZ(0, 0) } };
            var inside = new InterceptCandidate { Id = 1, Pos = new XZ(48000, 0) };
            var outside = new InterceptCandidate { Id = 1, Pos = new XZ(52000, 0) };
            var selected = new List<InterceptSelection>();
            InterceptPolicy.Select(new List<InterceptCandidate> { inside }, points, 40000f, 50f, 3, selected);
            Assert.Empty(selected); // beyond the 40 km that starts an intercept
            Assert.True(InterceptPolicy.Threatens(in inside, points, 40000f, RequestLife.InterceptKeepMargin));
            Assert.False(InterceptPolicy.Threatens(in outside, points, 40000f, RequestLife.InterceptKeepMargin));
        }

        [Fact]
        public void Upsert_ReopensAFinishedRequestWhoseTargetIsNamedAgain()
        {
            var q = new RequestQueue();
            MissionRequest r = Add(q, MissionType.Sead, 7, "sead:7", RequestState.Done);
            r.WaitCycles = 3;
            r.Stratobomb = true;
            r.PackageId = 5;
            MissionRequest again = q.Upsert(MissionType.Sead, 7, "sead:7", default, 60f, RequestSource.Director, 20, out bool created);
            Assert.False(created);
            Assert.Same(r, again);
            Assert.Equal(RequestState.Open, r.State);
            Assert.Equal(0, r.WaitCycles);
            Assert.Equal(0, r.PackageId);
            Assert.False(r.Stratobomb);
            Assert.Equal(0.0, r.CreatedAt);
        }

        [Theory]
        [InlineData(MissionType.Strike, 7u, "standing:strike")]
        [InlineData(MissionType.Cap, 0u, "defend:a")]
        public void Upsert_FillersAndStationsStayFinished(MissionType type, uint target, string task)
        {
            var q = new RequestQueue();
            MissionRequest r = Add(q, type, target, task, RequestState.Done);
            q.Upsert(type, target, task, default, 60f, RequestSource.Director, 20, out _);
            Assert.Equal(RequestState.Done, r.State);
        }

        [Fact]
        public void FlyingAmong_FindsTheClustersStrikeAfterItsSeedChanged()
        {
            var q = new RequestQueue();
            MissionRequest strike = Add(q, MissionType.Strike, 7, null, RequestState.Flying);
            Add(q, MissionType.Strike, 9, null, RequestState.Waiting);
            Add(q, MissionType.Strike, 9, "dead:9", RequestState.Flying);
            var members = new List<uint> { 9, 7 }; // 9 is the new seed
            Assert.Same(strike, RequestLife.FlyingAmong(q, MissionType.Strike, null, members));
            Assert.Null(RequestLife.FlyingAmong(q, MissionType.Strike, "objective", members));
        }

        [Fact]
        public void FlyingIntercept_IgnoresHuntsAndTbms()
        {
            var q = new RequestQueue();
            Add(q, MissionType.Intercept, 7, "awacs_hunt:7:0", RequestState.Flying);
            Assert.Null(RequestLife.FlyingIntercept(q, 7));
            MissionRequest rear = Add(q, MissionType.Intercept, 7, "intercept:rear:7", RequestState.Flying);
            Assert.Same(rear, RequestLife.FlyingIntercept(q, 7));
        }

        [Theory]
        [InlineData(0, 0, false)] // empty: "members_out"
        [InlineData(2, 2, true)]
        [InlineData(2, 1, false)] // an escort with a striker or a SEAD aircraft
        public void OnlyEscorts_NobodyLeftToEscort(int members, int escorts, bool expected)
        {
            Assert.Equal(expected, RequestLife.OnlyEscorts(members, escorts));
        }

        [Fact]
        public void FlyingTask_KeepsTheTaskUnderWay()
        {
            var q = new RequestQueue();
            Assert.Equal("tbm:air:0", RequestLife.FlyingTask(q, MissionType.Intercept, "tbm:air:0", "tbm:strat:0"));
            Add(q, MissionType.Intercept, 7, "tbm:strat:0", RequestState.Flying);
            Assert.Equal("tbm:strat:0", RequestLife.FlyingTask(q, MissionType.Intercept, "tbm:air:0", "tbm:strat:0"));
            Add(q, MissionType.Intercept, 8, "tbm:air:0", RequestState.Flying);
            Assert.Equal("tbm:air:0", RequestLife.FlyingTask(q, MissionType.Intercept, "tbm:air:0", "tbm:strat:0"));
        }
    }
}

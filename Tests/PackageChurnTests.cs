using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>PC1, PC2: strikers are not passed from task to task, and an unarmed flight away from a bandit is short.</summary>
    public class PackageChurnTests
    {
        private static ReassignCheckInput Move(MissionType from, MissionType to, double onTask, bool stores = true) => new ReassignCheckInput
        {
            CurrentRole = from, NewRole = to, CurrentPriority = 50f, NewPriority = 500f, SurfaceStoresLeft = stores,
            Now = 1000.0, AssignedAt = 1000.0 - onTask, LastReassignedAt = double.NegativeInfinity,
            DwellSeconds = 25f, SameRoleDwellSeconds = ReassignPolicy.DefaultSameRoleDwellSeconds, PriorityRatio = 1.35f,
        };

        [Theory]
        [InlineData(MissionType.Strike, MissionType.Strike, 60.0, true, false)]
        [InlineData(MissionType.Strike, MissionType.Strike, 121.0, true, true)]
        [InlineData(MissionType.Sead, MissionType.Sead, 60.0, true, false)]
        [InlineData(MissionType.Sead, MissionType.Sead, 121.0, true, true)]
        [InlineData(MissionType.Strike, MissionType.Strike, 60.0, false, true)]
        [InlineData(MissionType.Strike, MissionType.Sead, 60.0, true, true)]
        [InlineData(MissionType.Strike, MissionType.Intercept, 60.0, true, true)]
        [InlineData(MissionType.Cap, MissionType.Cap, 60.0, true, true)]
        public void SameRoleDwell(MissionType from, MissionType to, double onTask, bool stores, bool moved)
        {
            ReassignCheckInput inp = Move(from, to, onTask, stores);
            Assert.Equal(moved, ReassignPolicy.CanPreempt(in inp));
        }

        [Fact]
        public void AFillerTaskStillYieldsAtOnce()
        {
            ReassignCheckInput inp = Move(MissionType.Strike, MissionType.Strike, 10.0);
            inp.CurrentIsStanding = true;
            Assert.True(ReassignPolicy.CanPreempt(in inp));
        }

        [Fact]
        public void ARefusedRequestIsForgottenLater()
        {
            var refused = new RefusedRequests();
            Assert.False(refused.Any);
            refused.Add(43, 200.0);
            refused.Add(52, 300.0);
            refused.Add(43, 250.0); // again: the later time counts
            refused.Prune(210.0);
            Assert.True(refused.Has(43));
            Assert.True(refused.Has(52));
            Assert.False(refused.Has(45));
            refused.Prune(260.0);
            Assert.False(refused.Has(43));
            Assert.True(refused.Any);
            refused.Prune(301.0);
            Assert.False(refused.Any);
        }

        [Theory]
        [InlineData("too_hot", true)]
        [InlineData("need_sead", true)]
        [InlineData("reassigned", false)]
        [InlineData("target_dead", false)]
        [InlineData(null, false)]
        public void OnlyDangerCounts(string reason, bool counts) => Assert.Equal(counts, RefusedRequests.Counts(reason));

        [Fact]
        public void TheSameRequestGoesToAnotherAircraft()
        {
            var refused = new RefusedRequests();
            refused.Add(43, 200.0);
            var cap = new Capability { AgStores = 4, AgRange = 20000f };
            var free = new List<PlanCandidate>
            {
                new PlanCandidate { Id = 339, Pos = new XZ(0, 0), Speed = 250f, Cap = cap, Refused = refused },
                new PlanCandidate { Id = 340, Pos = new XZ(-60000, 0), Speed = 250f, Cap = cap },
            };
            uint Pick(int request)
            {
                var picks = new List<SlotPick>();
                PackagePlanner.Fill(new List<SlotNeed> { new SlotNeed(MissionType.Strike, 1, 1) }, free, new XZ(5000, 0), 0f, 30000f, picks,
                    new List<SlotNeed>(), requestId: request);
                return picks.Count > 0 ? picks[0].Id : 0u;
            }
            Assert.Equal(340u, Pick(43));
            Assert.Equal(339u, Pick(44));
        }

        [Theory]
        [InlineData(5f, 12000f, true, false)] // too soon
        [InlineData(6f, 10500f, true, true)]
        [InlineData(6f, 8000f, true, false)] // still after us
        [InlineData(6f, 8000f, false, true)]
        [InlineData(20f, 6000f, false, false)] // too close to turn back
        public void ALoadedStrikerTurnsBackSoon(float elapsed, float range, bool hot, bool over)
            => Assert.Equal(over, Separation.LoadedWinchesterOver(elapsed, range, hot));
    }
}

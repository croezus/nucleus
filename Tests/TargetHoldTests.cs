using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Tracker #65: numbers of KR-67 #4860 at t=3090-3105 (Vortex near, assigned Mercator far).</summary>
    public class TargetHoldTests
    {
        private static HoldTarget Vortex => new HoldTarget { Range = 30000f, Commit = 36586f };
        private static HoldTarget Mercator => new HoldTarget { Range = 64500f, Commit = 47720f, Assigned = true };

        [Fact]
        public void NearFighterWinsWhicheverIsCurrent()
        {
            Assert.Equal(HoldVerdict.HoldCommit, TargetHold.Decide(Vortex, Mercator, 60f));
            Assert.Equal(HoldVerdict.SwitchOutOfReach, TargetHold.Decide(Mercator, Vortex, 60f));
        }

        [Fact]
        public void CurrentIsKeptALittleBeyondCommitThenDropped()
        {
            HoldTarget cur = Vortex;
            cur.Range = cur.Commit * 1.1f;
            Assert.Equal(HoldVerdict.HoldCommit, TargetHold.Decide(cur, Mercator, 60f));
            cur.Range = cur.Commit * 1.2f;
            Assert.Equal(HoldVerdict.SwitchOutOfReach, TargetHold.Decide(cur, Mercator, 60f));
        }

        [Theory]
        [InlineData(17000f, HoldVerdict.SwitchCloser)]
        [InlineData(20000f, HoldVerdict.HoldCommit)]
        public void OnlyAMuchCloserTargetIsTaken(float range, HoldVerdict expected)
        {
            var other = new HoldTarget { Range = range, Commit = 36000f };
            Assert.Equal(expected, TargetHold.Decide(Vortex, other, 1f));
        }

        [Theory]
        [InlineData(10f, HoldVerdict.HoldCommit)]
        [InlineData(15f, HoldVerdict.SwitchAssigned)]
        public void AssignedTargetInReachIsTakenAfterTheDwell(float held, HoldVerdict expected)
        {
            HoldTarget assigned = Mercator;
            assigned.Range = 40000f;
            Assert.Equal(expected, TargetHold.Decide(Vortex, assigned, held));
        }

        [Fact]
        public void AssignedTargetIsPreferredWhenBothAreOutOfReach()
        {
            HoldTarget far = Vortex;
            far.Range = 50000f;
            Assert.Equal(HoldVerdict.HoldAssigned, TargetHold.Decide(Mercator, far, 5f));
            Assert.Equal(HoldVerdict.SwitchOutOfReach, TargetHold.Decide(far, Mercator, 5f));
        }
    }
}

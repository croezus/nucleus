using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Tracker #160: numbers of FS-12 #1763 at t=500-514 (unarmed Compass #1782 near, armed Compass #1657 far).</summary>
    public class FinishNearTests
    {
        private const float IrLaunch = 9000f; // IRM-S2, 10 km × 0.9
        private const float Wvr = 8600f;      // 2 × 550 m turn radius + half of the 15 km of MMR-S3
        private static float Reach => FinishNear.Reach(IrLaunch, 0f);

        private static bool FarThreatFirst(float range) => FinishNear.ThreatFirst(range, Wvr, false, true, 15000f, 15000f);

        [Fact]
        public void TheNearUnarmedOneIsFinishedWhileTheThreatIsFar()
        {
            var s = new FinishNearState();
            Assert.False(FarThreatFirst(14400f));
            Assert.True(s.Allows(1782, 2400f, Reach, false, 500.4f));
        }

        [Theory]
        [InlineData(8000f, false, false, 15000f)] // inside its own close-fight range
        [InlineData(14400f, true, false, 15000f)] // locks us
        [InlineData(14400f, false, true, 35000f)] // we are inside the range of its radar missile
        public void APressingThreatGoesFirst(float range, bool locked, bool inHisRange, float hisBest)
        {
            Assert.True(FinishNear.ThreatFirst(range, Wvr, locked, inHisRange, hisBest, 15000f));
        }

        [Fact]
        public void ReachIsHalfTheIrLaunchRangeUpToFiveKilometres()
        {
            Assert.Equal(4500f, FinishNear.Reach(9000f, 0f));
            Assert.Equal(5000f, FinishNear.Reach(13500f, 0f));
            Assert.Equal(3000f, FinishNear.Reach(0f, 3000f));
            Assert.Equal(0f, FinishNear.Reach(0f, 0f));
        }

        [Fact]
        public void TooFarOrNoWeaponIsNotFinished()
        {
            var s = new FinishNearState();
            Assert.False(s.Allows(1782, 4600f, Reach, false, 513.8f));
            Assert.False(s.Allows(1782, 2400f, 0f, false, 513.8f));
        }

        [Fact]
        public void OneMissileInTheAirIsEnough()
        {
            var s = new FinishNearState();
            Assert.True(s.Allows(1782, 2400f, Reach, false, 500f));
            Assert.False(s.Allows(1782, 2500f, Reach, true, 506f));
            Assert.False(s.Allows(1782, 2500f, Reach, false, 510f)); // missed: no turning back and forth
        }

        [Fact]
        public void ItTakesFifteenSecondsAtMost()
        {
            var s = new FinishNearState();
            Assert.True(s.Allows(1782, 2400f, Reach, false, 500f));
            Assert.True(s.Allows(1782, 2400f, Reach, false, 514.9f));
            Assert.False(s.Allows(1782, 2400f, Reach, false, 515.1f));
            Assert.False(s.Allows(1782, 2400f, Reach, false, 520f));
        }

        [Fact]
        public void AnotherTargetOrALongPauseStartsAgain()
        {
            var s = new FinishNearState();
            Assert.True(s.Allows(1782, 2400f, Reach, false, 500f));
            Assert.False(s.Allows(1782, 2400f, Reach, false, 516f));
            Assert.True(s.Allows(1790, 2400f, Reach, false, 517f));
            Assert.True(s.Allows(1782, 2400f, Reach, false, 560f));
        }
    }
}

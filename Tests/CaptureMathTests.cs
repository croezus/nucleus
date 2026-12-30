using Nucleus.Pure.Logistics;
using Xunit;

namespace Nucleus.Tests
{
    public class CaptureMathTests
    {
        [Fact]
        public void Rate_IsStrengthOverDefence()
        {
            Assert.Equal(2.25f, CaptureMath.Seconds(0.9f, 4f, 0f, 10f), 3);
            Assert.True(float.IsPositiveInfinity(CaptureMath.Seconds(0.9f, 2f, 2f, 10f)));
            Assert.Equal(2f, CaptureMath.StrengthNeeded(0.9f, 90f, 1f, 100f), 3);
            Assert.Equal(1.9f, CaptureMath.BalanceToWin(true, 1f, false), 3);
            Assert.Equal(0.9f, CaptureMath.BalanceToWin(false, 0f, false), 3);
            Assert.Equal(0.4f, CaptureMath.BalanceToWin(false, 0.6f, true), 3);
        }

        [Fact]
        public void OneInfantryCabin_TakesAWeakHelibase_ButNotAGarrisonedOne()
        {
            const float cabin = 8f; // UH-90 Ibis, 8 troops
            float weak = CaptureMath.StrengthNeeded(CaptureMath.BalanceToWin(true, 1f, false), CaptureMath.PlannedSeconds, 0f, 10f);
            Assert.True(cabin >= weak); // the front bay stays free for AGM-48
            float ifv = CaptureMath.StrengthNeeded(CaptureMath.BalanceToWin(true, 1f, false), CaptureMath.PlannedSeconds, 9f, 20f);
            Assert.True(cabin < ifv);
            Assert.True(2f * cabin >= ifv);
        }

        [Fact]
        public void Target_ObjectiveFirst_NeverDefendedFarOrDangerous()
        {
            float objective = CaptureMath.TargetScore(true, 0.1f, 0.25f, 35000f, 0);
            float near = CaptureMath.TargetScore(false, 0f, 0.25f, 5000f, 0);
            Assert.True(objective > near);
            Assert.True(near > CaptureMath.TargetScore(false, 0f, 0.25f, 20000f, 0));
            Assert.True(float.IsNaN(CaptureMath.TargetScore(true, 0f, 0.25f, 5000f, 1)));
            Assert.True(float.IsNaN(CaptureMath.TargetScore(true, 0f, 0.25f, 41000f, 0)));
            Assert.True(float.IsNaN(CaptureMath.TargetScore(true, 0.3f, 0.25f, 5000f, 0)));
        }

        [Fact]
        public void EasyTarget_IsNearSafeAndWithoutAirDefence()
        {
            Assert.True(CaptureMath.IsEasy(0f, 0.15f, 12000f, 0)); // Fissure station I4 of tracker #162
            Assert.True(CaptureMath.IsEasy(0.07f, 0.15f, 25000f, 0));
            Assert.False(CaptureMath.IsEasy(0.08f, 0.15f, 12000f, 0));
            Assert.False(CaptureMath.IsEasy(0f, 0.15f, 25100f, 0));
            Assert.False(CaptureMath.IsEasy(0f, 0.15f, 12000f, 1));
        }

        [Theory]
        [InlineData(LogisticsStance.Offensive, true, true)]
        [InlineData(LogisticsStance.Offensive, false, true)]
        [InlineData(LogisticsStance.Balanced, true, true)]
        [InlineData(LogisticsStance.Balanced, false, false)]
        [InlineData(LogisticsStance.Defensive, true, false)]
        [InlineData(LogisticsStance.Defensive, false, false)]
        public void Capture_NeedsTheOffensiveOrAnEasyTarget(LogisticsStance stance, bool easy, bool allowed)
        {
            Assert.Equal(allowed, CaptureMath.Allowed(stance, easy));
        }
    }
}

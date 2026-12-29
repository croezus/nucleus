using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>V61: a bot goes home with a damaged engine.</summary>
    public sealed class EngineDamageTests
    {
        private static bool Home(out string reason, params float[] conditions)
        {
            var s = new DamageSnapshot { ThrustRatio = 1f, MinEngineCondition = 1f, FuelLevel = 1f, MinCriticalHpRatio = 1f };
            foreach (float c in conditions)
            {
                s.AddEngine(c > 0f, c);
            }
            return DamageModel.ShouldRtb(in s, out reason);
        }

        [Fact]
        public void HealthyOrScratchedStays()
        {
            Assert.False(Home(out _));
            Assert.False(Home(out _, 1f));
            Assert.False(Home(out _, 1f, 0.6f));
            Assert.False(Home(out _, 1f, 1f, 1f, 1f));
        }

        [Theory]
        [InlineData(0.4f, 1f)]
        [InlineData(0f, 1f)]
        [InlineData(1f, 0f)]
        [InlineData(0f, 0f)]
        public void DamagedGoesHome(float first, float second)
        {
            Assert.True(Home(out string reason, first, second));
            Assert.Equal("engine", reason);
        }

        [Fact]
        public void CountsAndPower()
        {
            var s = new DamageSnapshot { ThrustRatio = 1f, MinEngineCondition = 1f };
            s.AddEngine(true, 1f);
            s.AddEngine(false, 0f);
            Assert.Equal(2, s.TotalEngines);
            Assert.Equal(1, s.DeadEngines);
            Assert.Equal(0.5f, s.ThrustRatio, 3);
            Assert.Equal(1f, s.MinEngineCondition, 3); // of those that work
        }
    }
}

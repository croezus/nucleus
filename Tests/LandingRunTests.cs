using Nucleus.Pure.Airfield;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Tracker #164 (LA5): Hammerhead #3142 flew past Airbase7 (1166 m) because vanilla asks for the take-off distance (1200 m) to land.</summary>
    public class LandingRunTests
    {
        private const float Airbase7 = 1166f;
        private const float Airbase3 = 966f;
        private const float Light = 8f;
        private const float Heavy = 20f;

        [Theory]
        [InlineData(65f)] // Q-4D, usual weight
        [InlineData(75f)] // Q-4D, full
        [InlineData(77f)] // FS-12, usual weight
        public void LightJetsLandAtAirbase7(float speed)
        {
            Assert.True(LandingRun.Required(speed, 1200f, Light) < Airbase7);
        }

        [Fact]
        public void FastLandingKeepsTheLongRunway()
        {
            Assert.Equal(1200f, LandingRun.Required(100f, 1200f, Light)); // FS-12, full
        }

        [Theory]
        [InlineData(40f)]
        [InlineData(65f)]
        public void StripsUnderAKilometreStayClosed(float speed)
        {
            Assert.True(LandingRun.Required(speed, 1200f, Light) > Airbase3);
        }

        [Theory]
        [InlineData(1200f)] // Darkreach, Alkyon
        [InlineData(900f)]  // C-75
        public void HeavyAircraftKeepTheVanillaLength(float takeoff)
        {
            Assert.Equal(takeoff, LandingRun.Required(65f, takeoff, Heavy));
        }

        [Theory]
        [InlineData(300f)] // T/A-30
        [InlineData(500f)] // A-19
        [InlineData(1200f)]
        public void NeverAsksForMoreThanVanilla(float takeoff)
        {
            for (float v = 30f; v <= 120f; v += 5f)
            {
                Assert.True(LandingRun.Required(v, takeoff, Light) <= takeoff);
            }
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(0f)]
        public void UnknownSpeedKeepsTheVanillaLength(float speed)
        {
            Assert.Equal(1200f, LandingRun.Required(speed, 1200f, Light));
        }

        [Fact]
        public void TheRunwayChosenStaysGoodOnFinal()
        {
            // Vanilla asks again every 2 s on final with "longer than".
            Assert.True(LandingRun.OnFinal(1190f, Airbase7) < Airbase7);
            Assert.Equal(1000f, LandingRun.OnFinal(1000f, Airbase7));
            Assert.Equal(1100f, LandingRun.OnFinal(1100f, Airbase3)); // too short for the rule: vanilla goes around
        }
    }
}

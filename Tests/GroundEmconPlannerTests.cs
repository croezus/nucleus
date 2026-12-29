using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    public class GroundEmconPlannerTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TaxiingIsAlwaysSilent(bool was)
        {
            Assert.True(GroundEmconPlanner.WantsSilence(GroundPhase.Taxi, 0f, was));
            Assert.True(GroundEmconPlanner.WantsSilence(GroundPhase.Taxi, 20f, was));
        }

        [Fact]
        public void LandingGoesSilentAtTouchdownNotOnTheApproach()
        {
            Assert.False(GroundEmconPlanner.WantsSilence(GroundPhase.Runway, 150f, false));
            Assert.False(GroundEmconPlanner.WantsSilence(GroundPhase.Runway, 5f, false));
            Assert.True(GroundEmconPlanner.WantsSilence(GroundPhase.Runway, 0f, false));
        }

        [Fact]
        public void TakeoffStaysSilentUntilAirborne()
        {
            Assert.True(GroundEmconPlanner.WantsSilence(GroundPhase.Runway, 0f, true));
            Assert.False(GroundEmconPlanner.WantsSilence(GroundPhase.Runway, 9f, true));
        }

        [Fact]
        public void ABounceDoesNotSwitchTheRadar()
        {
            Assert.True(GroundEmconPlanner.WantsSilence(GroundPhase.Runway, 5f, true));
            Assert.False(GroundEmconPlanner.WantsSilence(GroundPhase.Runway, 5f, false));
        }

        [Fact]
        public void FlyingEndsTheSilenceEvenLow()
        {
            Assert.False(GroundEmconPlanner.WantsSilence(GroundPhase.Flying, 0f, true));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ParkedKeepsWhatItHad(bool was)
        {
            Assert.Equal(was, GroundEmconPlanner.WantsSilence(GroundPhase.Parked, 0f, was));
        }

        [Fact]
        public void GroundBitIsIndependentOfTheOthers()
        {
            RadarSilenceReason mask = RadarSilenceReason.Ground | RadarSilenceReason.AradEmcon | RadarSilenceReason.StealthEmcon;
            Assert.Equal(RadarSilenceReason.AradEmcon | RadarSilenceReason.StealthEmcon, mask & ~RadarSilenceReason.Ground);
            Assert.Equal(RadarSilenceReason.None, RadarSilenceReason.Ground
                & (RadarSilenceReason.AradEmcon | RadarSilenceReason.AuxPower | RadarSilenceReason.Stratobomb | RadarSilenceReason.StealthEmcon));
        }
    }
}

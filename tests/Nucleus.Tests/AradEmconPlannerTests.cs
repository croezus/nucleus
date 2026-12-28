using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    public class AradEmconPlannerTests
    {
        [Fact]
        public void ClearsImmediatelyWhenDisabledOrRetargeted()
        {
            var disabled = new AradTrackSample
            {
                Disabled = true,
                ElapsedSeconds = 0.5f,
                DistanceMeters = 5000f,
                ClosureMps = 800f,
            };
            Assert.True(AradEmconPlanner.ShouldClearTrack(in disabled, 6f, 25f));

            var retargeted = new AradTrackSample
            {
                RetargetedOther = true,
                ElapsedSeconds = 1.0f,
                DistanceMeters = 12000f,
                ClosureMps = 500f,
            };
            Assert.True(AradEmconPlanner.ShouldClearTrack(in retargeted, 6f, 25f));
        }

        [Fact]
        public void NeverClearsWhileStillTargetingSelf()
        {
            var homing = new AradTrackSample
            {
                TargetingSelf = true,
                ElapsedSeconds = 30f,
                OpeningSeconds = 5f,
                OffAxisDeg = 120f,
                DistanceMeters = 70000f,
                ClosureMps = -200f,
            };
            Assert.False(AradEmconPlanner.ShouldClearTrack(in homing, 6f, 25f));
        }

        [Fact]
        public void HoldsDuringMinHoldWindowToPreventReacquisition()
        {
            // Even if opening or off-axis before MinHoldSeconds (6 s > ARMSeeker 4.5 s re-eval window), keep radar OFF.
            var sample = new AradTrackSample
            {
                ElapsedSeconds = 4.5f,
                DistanceMeters = 12000f,
                ClosureMps = -100f,
                OpeningSeconds = 3.0f,
                OffAxisDeg = 95f,
            };
            Assert.False(AradEmconPlanner.ShouldClearTrack(in sample, 6f, 25f));
        }

        [Fact]
        public void ClearsAfterMinHoldWhenOpeningOrPassedOffAxis()
        {
            var opening = new AradTrackSample
            {
                ElapsedSeconds = 6.2f,
                DistanceMeters = 8000f,
                ClosureMps = -40f,
                OpeningSeconds = AradEmconPlanner.OpeningClearSeconds,
                OffAxisDeg = 30f,
            };
            Assert.True(AradEmconPlanner.ShouldClearTrack(in opening, 6f, 25f));

            var offAxis = new AradTrackSample
            {
                ElapsedSeconds = 6.5f,
                DistanceMeters = 10000f,
                ClosureMps = -5f,
                OpeningSeconds = 0f,
                OffAxisDeg = AradEmconPlanner.PassedOffAxisDeg,
            };
            Assert.True(AradEmconPlanner.ShouldClearTrack(in offAxis, 6f, 25f));

            // Still closing toward us even off-axis -> do not clear yet.
            var stillClosing = new AradTrackSample
            {
                ElapsedSeconds = 8.0f,
                DistanceMeters = 10000f,
                ClosureMps = 50f,
                OpeningSeconds = 0f,
                OffAxisDeg = 80f,
            };
            Assert.False(AradEmconPlanner.ShouldClearTrack(in stillClosing, 6f, 25f));
        }

        [Fact]
        public void ClearsAtSafetyMaxHoldTimeout()
        {
            var stuck = new AradTrackSample
            {
                ElapsedSeconds = 25.0f,
                DistanceMeters = 20000f,
                ClosureMps = 200f,
                OpeningSeconds = 0f,
                OffAxisDeg = 5f,
            };
            Assert.True(AradEmconPlanner.ShouldClearTrack(in stuck, 6f, 25f));
        }

        [Fact]
        public void CoastEvadeTriggersOnlyForCloseOrUrgentArad()
        {
            Assert.True(AradEmconPlanner.ShouldHoldCoastEvade(10000f, 30f));
            Assert.True(AradEmconPlanner.ShouldHoldCoastEvade(25000f, 12f));
            Assert.False(AradEmconPlanner.ShouldHoldCoastEvade(35000f, 40f));
            Assert.False(AradEmconPlanner.ShouldHoldCoastEvade(0f, 0f));
        }

        [Fact]
        public void RadarSilenceReasonBitsAreIndependent()
        {
            RadarSilenceReason mask = RadarSilenceReason.None;
            mask |= RadarSilenceReason.Stratobomb;
            mask |= RadarSilenceReason.AuxPower;
            mask |= RadarSilenceReason.AradEmcon;

            Assert.True((mask & RadarSilenceReason.AradEmcon) != 0);
            mask &= ~RadarSilenceReason.AradEmcon;
            Assert.True((mask & RadarSilenceReason.AradEmcon) == 0);
            Assert.NotEqual(RadarSilenceReason.None, mask);

            mask &= ~RadarSilenceReason.Stratobomb;
            mask &= ~RadarSilenceReason.AuxPower;
            Assert.Equal(RadarSilenceReason.None, mask);
        }
    }
}

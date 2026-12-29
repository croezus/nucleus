using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Xunit;

namespace Nucleus.Tests
{
    public class PlayerTelemetryTests
    {
        [Fact]
        public void AlphaDegComputesSignedAngleOfAttack()
        {
            // Nose level, velocity straight forward => 0 deg
            Assert.Equal(0f, PlayerTelemetry.AlphaDeg(0f, 200f), 2);
            // Velocity below nose (localY < 0) => positive AoA
            Assert.Equal(45f, PlayerTelemetry.AlphaDeg(-100f, 100f), 1);
            // Negative-G push (localY > 0) => negative AoA
            Assert.Equal(-15f, PlayerTelemetry.AlphaDeg(26.795f, 100f), 1);
            // Stationary => 0
            Assert.Equal(0f, PlayerTelemetry.AlphaDeg(0f, 0f), 2);
        }

        [Fact]
        public void TurnRateDegPerSecComputesHeadingTurnRate()
        {
            var v0 = new Vec3(0f, 0f, 200f);
            var v1 = new Vec3(200f, 0f, 0f);
            // 90 deg in 5 s => 18 deg/s
            Assert.Equal(18f, PlayerTelemetry.TurnRateDegPerSec(v0, v1, 5f), 2);
            Assert.Equal(0f, PlayerTelemetry.TurnRateDegPerSec(v0, v0, 0.02f), 2);
            Assert.Equal(0f, PlayerTelemetry.TurnRateDegPerSec(v0, v1, 0f), 2);
        }

        [Fact]
        public void BeamErrorDegIsZeroAtNinetyDegrees()
        {
            var vel = new Vec3(200f, 0f, 0f);
            var toMsl = new Vec3(0f, 0f, 5000f);
            Assert.Equal(0f, PlayerTelemetry.BeamErrorDeg(vel, toMsl), 2);
            // Nose-hot directly toward missile => 90 deg error
            Assert.Equal(90f, PlayerTelemetry.BeamErrorDeg(new Vec3(0f, 0f, 200f), toMsl), 2);
        }

        [Fact]
        public void ClassifyPhaseAndSampleInterval()
        {
            Assert.Equal(PlayerTelemetry.PhaseDefend, PlayerTelemetry.ClassifyPhase(30000f, hasMissileWarning: true));
            Assert.Equal(PlayerTelemetry.PhaseWvr, PlayerTelemetry.ClassifyPhase(8000f, hasMissileWarning: false));
            Assert.Equal(PlayerTelemetry.PhaseBvr, PlayerTelemetry.ClassifyPhase(45000f, hasMissileWarning: false));
            Assert.Equal(PlayerTelemetry.PhaseCruise, PlayerTelemetry.ClassifyPhase(95000f, hasMissileWarning: false));
            Assert.Equal(PlayerTelemetry.PhaseCruise, PlayerTelemetry.ClassifyPhase(float.NaN, hasMissileWarning: false));

            Assert.Equal(0.5f, PlayerTelemetry.SampleInterval(PlayerTelemetry.PhaseWvr, 2f), 3);
            Assert.Equal(0.25f, PlayerTelemetry.SampleInterval(PlayerTelemetry.PhaseDefend, 4f), 3);
            Assert.Equal(PlayerTelemetry.BvrSampleIntervalSeconds, PlayerTelemetry.SampleInterval(PlayerTelemetry.PhaseBvr, 2f), 3);
            Assert.True(float.IsNaN(PlayerTelemetry.SampleInterval(PlayerTelemetry.PhaseCruise, 2f)));
        }

        [Fact]
        public void FlagsLabelCoversAllCombinations()
        {
            Assert.Equal("FA", PlayerTelemetry.FlagsLabel(true, 0f));
            Assert.Equal("FA+BRK", PlayerTelemetry.FlagsLabel(true, 0.5f));
            Assert.Equal("FA_OFF", PlayerTelemetry.FlagsLabel(false, 0f));
            Assert.Equal("FA_OFF+BRK", PlayerTelemetry.FlagsLabel(false, 1f));
        }

        [Fact]
        public void GunBurstTrackerAccumulatesAndFlushesOnPauseOrTargetChange()
        {
            var tracker = default(GunBurstTracker);

            Assert.False(tracker.RecordShot(10.0f, "20mm", 42, 5, 900f, 4.5f, 50f, 240f, 210f, 4.2f, 8.0f, out _));
            Assert.False(tracker.RecordShot(10.1f, "20mm", 42, 7, 850f, 2.1f, 55f, 238f, 208f, 5.0f, 9.5f, out _));
            Assert.False(tracker.TryFlushIdle(10.2f, out _));

            // Pause >= 0.25s flushes burst
            Assert.True(tracker.TryFlushIdle(10.4f, out GunBurstSummary s));
            Assert.Equal("20mm", s.Weapon);
            Assert.Equal(42u, s.TargetId);
            Assert.Equal(12, s.Rounds);
            Assert.Equal(0.1f, s.Duration, 3);
            Assert.Equal(900f, s.StartRange, 1);
            Assert.Equal(850f, s.MinRange, 1);
            Assert.Equal(4.5f, s.StartAta, 2);
            Assert.Equal(2.1f, s.MinAta, 2);
            Assert.Equal(5.0f, s.G, 2);
            Assert.Equal(9.5f, s.Aoa, 2);

            // Target switch flushes old burst immediately
            Assert.False(tracker.RecordShot(12.0f, "20mm", 42, 4, 700f, 3f, 20f, 220f, 200f, 3f, 6f, out _));
            Assert.True(tracker.RecordShot(12.05f, "20mm", 99, 6, 1100f, 5f, 10f, 220f, 210f, 2f, 5f, out GunBurstSummary switched));
            Assert.Equal(42u, switched.TargetId);
            Assert.Equal(4, switched.Rounds);
            Assert.True(tracker.Flush(out GunBurstSummary second));
            Assert.Equal(99u, second.TargetId);
            Assert.Equal(6, second.Rounds);
        }

        [Fact]
        public void CmBurstTrackerTracksMinThrottleAndFlares()
        {
            var cm = default(CmBurstTracker);
            Assert.False(cm.Record(20.0f, "Flares", "IR", 501, 2, 2200f, 3.1f, 12f, 0.8f, 6.0f, 260f, 1200f, out _));
            Assert.False(cm.Record(20.15f, "Flares", "IR", 501, 2, 1900f, 2.7f, 8f, 0.0f, 7.5f, 250f, 1180f, out _));
            Assert.True(cm.TryFlushIdle(20.6f, out CmBurstSummary s));

            Assert.Equal("Flares", s.Station);
            Assert.Equal("IR", s.Seeker);
            Assert.Equal(501u, s.MissileId);
            Assert.Equal(4, s.Used);
            Assert.Equal(0.0f, s.MinThrottle, 2);
            Assert.Equal(7.5f, s.MaxG, 2);
            Assert.Equal(2200f, s.MissileDist, 1);
        }

        [Fact]
        public void PlayerAssistStatsMeasuresTurnRateAndSpeedDelta()
        {
            var stats = default(PlayerAssistStats);
            stats.Reset(isOff: false, now: 0f, speed: 250f);

            // Switch OFF at t=10, speed=250
            stats.OnToggle(nowOff: true, now: 10f, speed: 250f, out float heldOn, out float trOn, out float dvOn, out float aoaOn);
            Assert.Equal(10f, heldOn, 2);
            Assert.Equal(0f, trOn, 2);
            Assert.Equal(0f, dvOn, 2);
            Assert.Equal(0f, aoaOn, 2);

            // Turn 90 deg over 3 seconds while OFF, peak AoA 32 deg, speed drops to 190
            stats.Step(new Vec3(0f, 0f, 250f), 18f);
            stats.Step(new Vec3(176f, 0f, 176f), 32f);
            stats.Step(new Vec3(190f, 0f, 0f), 24f);

            stats.OnToggle(nowOff: false, now: 13f, speed: 190f, out float heldOff, out float trOff, out float dvOff, out float aoaOff);
            Assert.Equal(3f, heldOff, 2);
            Assert.Equal(30f, trOff, 1);
            Assert.Equal(-60f, dvOff, 1);
            Assert.Equal(32f, aoaOff, 1);
        }
    }
}

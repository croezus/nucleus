using System;
using Nucleus.Pure.Airfield;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>LA4 (tracker #154): Mercator #1781 flew 6 s after the touchdown on a rising runway, then drove its nose into the ground.</summary>
    public class RolloutAimTests
    {
        private const float Step = 0.02f;

        private static float NoseDegrees(float height, float vy, float speed, float slope)
        {
            return (float)(Math.Atan2(RolloutAim.Rise(height, vy, speed, slope, 100f), 100.0) * 180.0 / Math.PI);
        }

        private static float Degrees(float slope) => (float)(Math.Atan(slope) * 180.0 / Math.PI);

        [Theory]
        [InlineData(0f)]
        [InlineData(0.025f)]
        [InlineData(0.05f)]
        [InlineData(-0.03f)]
        public void OnTheWheelsTheNoseFollowsTheGround(float slope)
        {
            Assert.Equal(Degrees(slope), NoseDegrees(0.05f, slope * 60f, 60f, slope), 2);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(0.025f)]
        [InlineData(0.05f)]
        public void InTheAirTheNoseIsNeverBelowTheSlope(float slope)
        {
            for (float vy = -8f; vy <= 8f; vy += 0.5f)
            {
                for (float h = 1f; h <= 7f; h += 1f)
                {
                    float nose = NoseDegrees(h, vy, 95f, slope);
                    Assert.InRange(nose, Degrees(slope) - 0.01f, Degrees(slope) + RolloutAim.MaxNoseDegrees + 0.1f);
                }
            }
        }

        [Fact]
        public void ClimbingLowersTheNoseAndFallingRaisesIt()
        {
            float steady = NoseDegrees(3f, 2f - RolloutAim.Sink(3f), 100f, 0.02f);
            Assert.True(NoseDegrees(3f, 4f, 100f, 0.02f) < steady);
            Assert.True(NoseDegrees(3f, -3f, 100f, 0.02f) > steady);
        }

        [Fact]
        public void SinksGentlyAndSlowerNearTheGround()
        {
            Assert.InRange(RolloutAim.Sink(0.8f), 0.5f, 1.5f);
            Assert.InRange(RolloutAim.Sink(6.3f), 1.5f, 2.5f);
        }

        [Fact]
        public void NoBrakesInTheAirAndASoftStartAfterEachContact()
        {
            var r = new Rollout();
            Assert.False(r.Started);
            r.Update(10.0, 0.05f, -1f);
            Assert.True(r.Started);
            Assert.True(r.Brake(10.0) < 0.1f);
            Assert.Equal(1f, r.Brake(10.6));
            r.Update(10.6, 3f, 2f);
            Assert.Equal(0f, r.Brake(10.6));
            r.Update(12.6, 6.3f, 0f);
            r.Update(14.6, 0.1f, -2.6f);
            Assert.True(r.Brake(14.6) < 0.1f);
            Assert.InRange(r.Brake(14.8), 0.3f, 0.5f);
            Assert.Equal(4.0, r.AirSeconds, 3);
            Assert.Equal(6.3f, r.MaxHeight);
            Assert.Equal(2.6f, r.HardestSink);
        }

        [Fact]
        public void ANoseHeldUpIsNoBounce()
        {
            var r = new Rollout();
            r.Update(5.0, 0.05f, -1f);
            r.Update(6.0, 0.7f, 0f); // the main wheels roll, the radar altitude stays at 0.5-0.7 m
            Assert.Equal(1f, r.Brake(6.0));
            Assert.Equal(0.0, r.AirSeconds);
        }

        [Fact]
        public void TheNextLandingStartsAnew()
        {
            var r = new Rollout();
            r.Update(1.0, 0f, 0f);
            r.Update(2.0, 4f, 0f);
            r.Update(3.0, 4f, 0f);
            r.Restart();
            Assert.False(r.Started);
            Assert.Equal(0.0, r.AirSeconds);
            Assert.Equal(0f, r.MaxHeight);
        }

        /// <summary>The runway of #1781 rises by 2 % and later by 5 %; the bounce starts 0.5 m up with +0.5 m/s over the ground.</summary>
        [Fact]
        public void TheBounceEndsSoonAndSoftly()
        {
            float x = 0f, speed = 108f, h = 0.9f, climb = 0.5f, nose = 2.2f, sink = 0f;
            float t = 0f;
            for (; t < 12f && h > 0f; t += Step)
            {
                float slope = x > 450f ? 0.05f : 0.02f;
                float vy = climb + slope * speed;
                float want = NoseDegrees(h, vy, speed, slope);
                nose += Math.Max(-3f * Step, Math.Min(3f * Step, want - nose)); // 3 deg/s
                float path = (float)(Math.Atan2(vy, speed) * 180.0 / Math.PI);
                float lift = 9.81f * (nose - path + 0.5f) / 2.9f * (speed / 100f) * (speed / 100f); // 1 g at 2.4 deg and 100 m/s, as in the trace
                climb += (Math.Max(0f, lift) - 9.81f) * Step;
                h += climb * Step;
                x += speed * Step;
                speed -= 4f * Step;
                sink = -climb;
            }
            Assert.True(t < 4f, "in the air for " + t);
            Assert.True(sink < 3.5f, "hits at " + sink);
        }
    }
}

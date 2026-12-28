using System;
using Nucleus.Pure.Airfield;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Tracker #105 (LA1, LA2): Mercator #7420 swung across the centreline, dived at 11.7 m/s, ballooned and hit the runway at 11.8 m/s.</summary>
    public class StableApproachTests
    {
        private const double Step = 0.02;

        private static UnstableApproach Fly(ApproachGate gate, float lateral, float track, float sink, float roll, float height = 60f,
            float from = 14f, float to = 0f, float speed = 85f)
        {
            for (double t = from; t > to; t -= Step)
            {
                UnstableApproach r = gate.Update(100.0 - t, (float)t, height, speed, lateral, track, sink, roll);
                if (r != UnstableApproach.None)
                {
                    return r;
                }
            }
            return UnstableApproach.None;
        }

        [Fact]
        public void DivingMercatorGoesAround()
        {
            // #7420 from t=4143.8: half-second samples of height, lateral, track error, sink, roll.
            float[][] s =
            {
                new[] { 75f, 38f, 7f, 8.8f, 25f }, new[] { 68f, 33f, 7.7f, 10.2f, 18f }, new[] { 62f, 27f, 8.4f, 11.2f, 11f },
                new[] { 55f, 21f, 8.8f, 11.7f, 6f }, new[] { 51f, 14f, 8.9f, 11.7f, 1f }, new[] { 48f, 8f, 8.6f, 11.1f, 3f },
            };
            var gate = new ApproachGate();
            UnstableApproach got = UnstableApproach.None;
            for (int i = 0; i < s.Length * 25 && got == UnstableApproach.None; i++)
            {
                float[] q = s[i / 25];
                got = gate.Update(i * Step, 9.5f - (float)(i * Step), q[0], 87f, q[1], q[2], q[3], q[4]);
            }
            Assert.NotEqual(UnstableApproach.None, got);
            Assert.Equal(1, gate.GoArounds);
        }

        [Fact]
        public void EachLimitHasItsReason()
        {
            Assert.Equal(UnstableApproach.Lateral, Fly(new ApproachGate(), -47f, 0f, 5f, 0f));
            Assert.Equal(UnstableApproach.Track, Fly(new ApproachGate(), 0f, 9f, 5f, 0f));
            Assert.Equal(UnstableApproach.Sink, Fly(new ApproachGate(), 0f, 0f, 11f, 0f));
            Assert.Equal(UnstableApproach.Roll, Fly(new ApproachGate(), 0f, 0f, 5f, -40f));
        }

        [Fact]
        public void SteadyApproachLands()
        {
            Assert.Equal(UnstableApproach.None, Fly(new ApproachGate(), 12f, 3f, 5f, 8f));
        }

        [Fact]
        public void FastAircraftOnTheSlopeIsNotDiving()
        {
            Assert.Equal(UnstableApproach.None, Fly(new ApproachGate(), 0f, 0f, 10f, 0f, speed: 130f));
        }

        [Fact]
        public void OnlyInsideTheWindow()
        {
            Assert.Equal(UnstableApproach.None, Fly(new ApproachGate(), 80f, 0f, 5f, 0f, from: 30f, to: 10.1f));
            Assert.Equal(UnstableApproach.None, Fly(new ApproachGate(), 80f, 0f, 5f, 0f, from: 5.9f));
        }

        [Fact]
        public void ShortSwingIsForgiven()
        {
            var gate = new ApproachGate();
            for (int i = 0; i < 200; i++)
            {
                float roll = i % 45 == 0 ? 0f : 30f; // never a full second
                Assert.Equal(UnstableApproach.None, gate.Update(i * Step, 9.9f - (float)(i * Step), 60f, 85f, 0f, 0f, 5f, roll));
            }
        }

        [Fact]
        public void TooLowToGoAround()
        {
            Assert.Equal(UnstableApproach.None, Fly(new ApproachGate(), 80f, 0f, 5f, 0f, height: 20f));
            Assert.Equal(UnstableApproach.None, Fly(new ApproachGate(), 0f, 0f, 15f, 0f, height: 40f));
        }

        [Fact]
        public void LandsAfterTwoGoArounds()
        {
            var gate = new ApproachGate();
            for (int i = 0; i < 2; i++)
            {
                Assert.NotEqual(UnstableApproach.None, Fly(gate, 80f, 0f, 5f, 0f));
                gate.Restart();
            }
            Assert.Equal(UnstableApproach.None, Fly(gate, 80f, 0f, 5f, 0f));
            Assert.Equal(2, gate.GoArounds);
        }

        [Theory]
        [InlineData(18f, 1.6f, true)]  // #7420
        [InlineData(3f, 3.4f, true)]   // #4171, ballooning
        [InlineData(9f, -4.7f, false)] // on the glideslope
        [InlineData(2f, -0.7f, false)]
        public void OnlyABadFlareIsTakenOver(float height, float vy, bool needed)
        {
            Assert.Equal(needed, FlareLaw.Needed(height, vy));
        }

        [Fact]
        public void SinkFallsWithHeight()
        {
            Assert.Equal(FlareLaw.MaxSink, FlareLaw.Sink(18f));
            Assert.Equal(FlareLaw.TouchSink, FlareLaw.Sink(0f));
            Assert.True(FlareLaw.Sink(3f) < FlareLaw.Sink(6f));
        }

        [Fact]
        public void HighFlareTouchesDownGently()
        {
            // #7420 at t=4151.35: 18 m up, climbing at 1.6 m/s, 79 m/s. The autopilot turns the flight path to the aim point within about a second.
            float h = 18f, vy = 1.6f, worst = 0f;
            const float v = 79f, aimDistance = 200f, dt = 0.02f;
            float t = 0f;
            while (h > 0f && t < 30f)
            {
                float aim = -h - 12f; // the vanilla slope goes on below the runway
                float path = v * (aim + FlareLaw.Correction(h, vy, v, aim, aimDistance)) / aimDistance;
                vy += (path - vy) * dt;
                h += vy * dt;
                worst = Math.Max(worst, -vy);
                t += dt;
            }
            Assert.InRange(worst, 1f, 4.6f);
            Assert.InRange(-vy, 0.3f, 2.5f);
            Assert.InRange(t, 1f, 10f);
        }
    }
}

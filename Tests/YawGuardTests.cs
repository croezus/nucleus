using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>YW1 (tracker #168): the Alkyon swings in yaw with its rudders folded.</summary>
    public class YawGuardTests
    {
        private const float Tightness = 3f;
        private const float Weathervane = 0.05f;
        private const double Deg = 180 / Math.PI;

        /// <summary>
        /// Closed yaw loop: autopilot (0.05 per degree of nose error, the path already on the aim point), guard, fly-by-wire, split drag
        /// surfaces (30° at 45°/s), airframe. <paramref name="stiff"/>, <paramref name="power"/> in 1/s². Returns the largest slip of the last 15 s.
        /// </summary>
        private static double Fly(bool guard, double remap, double stiff, double power)
        {
            const double dt = 0.02;
            double slip = 12 / Deg, rate = 0, surface = 0, late = 0;
            for (int k = 0; k < 3000; k++)
            {
                float stick = (float)Math.Clamp(0.05 * slip * Deg, -1, 1);
                if (guard)
                {
                    stick = YawGuard.Stick(stick, (float)rate, (float)remap, Tightness, Weathervane);
                }
                double want = Math.Clamp(Tightness * remap * (stick - rate) + Weathervane * slip * Deg, -1, 1);
                surface += Math.Clamp(want - surface, -1.5 * dt, 1.5 * dt);
                rate += dt * (stiff * slip - 0.04 * Math.Sqrt(stiff) * rate + power * surface);
                slip -= dt * rate;
                if (Math.Abs(slip) > 3)
                {
                    return 180;
                }
                if (k > 2250)
                {
                    late = Math.Max(late, Math.Abs(slip) * Deg);
                }
            }
            return late;
        }

        [Theory]
        [InlineData(1, 0.4)]
        [InlineData(1, 1.5)]
        [InlineData(3, 0.4)]
        [InlineData(3, 1.5)]
        public void Autopilot_SwingsWithoutTheGuard(double stiff, double power)
        {
            Assert.True(Fly(false, 1, stiff, power) > 20);
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(0.5)]
        [InlineData(0.28)]
        public void Guard_StopsTheSwing(double remap)
        {
            foreach (double stiff in new[] { 0.0, 1.0, 3.0 })
            {
                foreach (double power in new[] { 0.4, 0.8, 1.5 })
                {
                    double late = Fly(true, remap, stiff, power);
                    Assert.True(late < 1, $"remap {remap} stiff {stiff} power {power}: {late:0.0} deg");
                }
            }
        }

        [Fact]
        public void Stick_IsOnlyDamping()
        {
            Assert.Equal(0f, YawGuard.Stick(1f, 0f, 1f, Tightness, Weathervane), 3);
            Assert.True(YawGuard.Stick(0f, 0.3f, 0.28f, Tightness, Weathervane) < -0.3f);
            Assert.Equal(-1f, YawGuard.Stick(0f, 5f, 0.28f, Tightness, Weathervane), 3);
            Assert.Equal(0f, YawGuard.Stick(1f, 0.3f, 1f, Tightness, 0f), 3); // no weathervaning: the fly-by-wire damps alone
            Assert.Equal(0f, YawGuard.Stick(1f, 0.3f, 1f, 0f, Weathervane), 3); // values not read
        }

        [Fact]
        public void Rudders_ComeOutInABigSlip_AndStayForTenCalmSeconds()
        {
            var r = new RudderLatch();
            r.Step(-9f, 20000f, 0.02f);
            Assert.False(r.Out);
            r.Step(-11f, 20000f, 0.02f);
            Assert.True(r.Out);
            r.Step(1f, 20000f, 9f);
            Assert.True(r.Out);
            r.Step(5f, 20000f, 0.02f); // the count begins again
            r.Step(1f, 20000f, 9f);
            Assert.True(r.Out);
            r.Step(1f, 20000f, 1.1f);
            Assert.False(r.Out);
        }

        [Fact]
        public void Rudders_StayInAtHighPressure()
        {
            var r = new RudderLatch();
            r.Step(20f, 42000f, 0.02f);
            Assert.False(r.Out);
            r.Step(20f, 39000f, 0.02f);
            r.Step(20f, 42000f, 0.02f);
            Assert.True(r.Out);
            r.Step(20f, 46000f, 0.02f);
            Assert.False(r.Out);
        }

        [Fact]
        public void Axis_OnlyHoldsTheLastPartOfTheSweep()
        {
            Assert.Equal(1f, YawGuard.Axis(1f, false));
            Assert.Equal(YawGuard.RudderAxis, YawGuard.Axis(1f, true));
            Assert.Equal(0.5f, YawGuard.Axis(0.5f, true));
            Assert.True(YawGuard.RudderAxis < YawGuard.FoldAxis);
        }

        [Fact]
        public void Meter_CountsSwings()
        {
            var m = new YawSlipMeter();
            foreach (float slip in new[] { 20f, 1f, -20f, -1f, 2f, -5f, 9f })
            {
                m.Step(slip, slip < 0f, 1f);
            }
            Assert.Equal(2, m.Swings);
            Assert.Equal(7f, m.Seconds);
            Assert.Equal(20f, m.MaxSlip);
            Assert.Equal(3f, m.BigSeconds);
            Assert.Equal(3f, m.RudderSeconds);
        }
    }
}

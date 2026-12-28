using System;
using Nucleus.Pure.Airfield;
using Xunit;

namespace Nucleus.Tests
{
    public class GrassStopTests
    {
        [Theory]
        [InlineData(1, 45f, 28f)]
        [InlineData(-1, 30f, 28f)]
        [InlineData(1, 45f, 20f)]
        [InlineData(-1, 60f, 20f)]
        public void Way_LeavesTheRunwayWhereItSays(int side, float angle, float speed)
        {
            var g = new GrassStop(120f, side, angle, 55f, speed);
            for (int i = 1; i < g.Points.Count; i++)
            {
                float a = g.Points[i].Along - g.Points[i - 1].Along;
                float s = (g.Points[i].Side - g.Points[i - 1].Side) * side;
                Assert.True(a > 0f && s >= 0f);
                Assert.InRange(Math.Sqrt(a * a + s * s), GrassStop.Step * 0.99, GrassStop.Step * 1.01);
                float metres = i * GrassStop.Step;
                if (metres <= 120f)
                {
                    Assert.Equal(0f, g.Points[i].Side);
                }
                Assert.Equal(metres >= g.ClearAt, Math.Abs(g.Points[i].Side) >= 55f - 0.01f);
            }
            Assert.True(g.Length - g.ClearAt >= GrassStop.StopLength(speed) - GrassStop.Step);
        }

        /// <summary>A plane that brakes and steers no better than the plan expects stops on the grass, off the runway.</summary>
        [Theory]
        [InlineData(53f, 28f)]
        [InlineData(28f, 28f)]
        [InlineData(45f, 20f)]
        [InlineData(15f, 28f)]
        public void Rollout_EndsClearOfTheRunway(float speed, float turnSpeed)
        {
            var g = new GrassStop(GrassStop.BrakeLength(speed, turnSpeed) + 40f, 1, 45f, 55f, turnSpeed);
            const float dt = 0.02f;
            float along = 0f, side = 0f, heading = 0f, worst = 0f, t = 0f;
            int at = 0;
            while (speed > 0.5f && t < 60f)
            {
                at = g.Nearest(at, along, side, out float off);
                worst = Math.Max(worst, off);
                g.Speed(at * GrassStop.Step, speed, out float throttle, out float brake);
                GrassPoint aim = g.Ahead(at, speed);
                float turn = (float)Math.Atan2(aim.Side - side, aim.Along - along) - heading;
                float most = 5f / Math.Max(speed, 5f);
                heading += Math.Max(-most, Math.Min(most, turn * 1.5f)) * dt;
                speed += (throttle * 4f - brake * 6f - 0.3f) * dt;
                along += (float)Math.Cos(heading) * speed * dt;
                side += (float)Math.Sin(heading) * speed * dt;
                t += dt;
            }
            Assert.True(t < 25f, "took " + t);
            Assert.True(side >= 50f, "stopped at " + side);
            Assert.True(worst < 12f, "off the way by " + worst);
        }

        [Fact]
        public void Heavies_TurnOffSlower()
        {
            Assert.Equal(28f, GrassStop.SpeedFor(7f));
            Assert.Equal(20f, GrassStop.SpeedFor(20f));
        }
    }
}

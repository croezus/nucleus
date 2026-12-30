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

        /// <summary>Tracker #133, bookmark 8: a light jet at 53 m/s turned off after 211 m.</summary>
        [Fact]
        public void LightJets_TurnOffSooner()
        {
            Assert.InRange(GrassStop.BrakeLength(53f, 28f, GrassStop.BrakingFor(9f)) + 10f, 140f, 170f);
            Assert.Equal(GrassStop.Braking, GrassStop.BrakingFor(20f));
        }

        /// <summary>The same rollout with the harder braking; on full brakes the bots reached about 7 m/s2.</summary>
        [Theory]
        [InlineData(53f)]
        [InlineData(72f)]
        public void LightJets_EndClearOfTheRunway(float speed)
        {
            float braking = GrassStop.BrakingFor(9f);
            var g = new GrassStop(GrassStop.BrakeLength(speed, 28f, braking) + 10f, -1, 45f, 45f, 28f, braking);
            const float dt = 0.02f;
            float along = 0f, side = 0f, heading = 0f, worst = 0f, t = 0f, atTurn = 0f;
            int at = 0;
            while (speed > 0.5f && t < 60f)
            {
                at = g.Nearest(at, along, side, out float off);
                worst = Math.Max(worst, off);
                atTurn = at * GrassStop.Step < g.TurnAt ? speed : atTurn;
                g.Speed(at * GrassStop.Step, speed, out float throttle, out float brake);
                GrassPoint aim = g.Ahead(at, speed);
                float turn = (float)Math.Atan2(aim.Side - side, aim.Along - along) - heading;
                float most = 5f / Math.Max(speed, 5f);
                heading += Math.Max(-most, Math.Min(most, turn * 1.5f)) * dt;
                speed += (throttle * 4f - brake * 7f - 0.3f) * dt;
                along += (float)Math.Cos(heading) * speed * dt;
                side += (float)Math.Sin(heading) * speed * dt;
                t += dt;
            }
            Assert.InRange(atTurn, 26f, 32f);
            Assert.True(-side >= 40f, "stopped at " + side);
            Assert.True(worst < 12f, "off the way by " + worst);
        }

        /// <summary>Ifrit #2940: 15 m before its turn at 33 m/s, clear of the runway 3.9 s later.</summary>
        [Fact]
        public void ClearIn_LikeTheMeasuredOne()
        {
            var g = new GrassStop(187f, -1, 45f, 25f, 28f); // clear after 293 m, as in the trace
            Assert.InRange(g.ClearIn(172f, 33f), 3f, 6f);
            Assert.Equal(0f, g.ClearIn(g.ClearAt + 5f, 20f));
            Assert.True(float.IsPositiveInfinity(g.ClearIn(172f, 2f))); // it stands
        }

        /// <summary>C-75 #2992 behind that Ifrit: about 1000 m, 122 m/s, lands at about 75.</summary>
        [Fact]
        public void Approach_GoesOn_WhenTheOneAheadIsOffInTime()
        {
            Assert.True(LandingGap.Keeps(4.7f, 1000f, 122f, 75f));
            Assert.False(LandingGap.Keeps(4.7f, 600f, 122f, 75f));
            Assert.False(LandingGap.Keeps(float.PositiveInfinity, 1000f, 122f, 75f));
            Assert.False(LandingGap.Keeps(float.NaN, 1000f, 122f, 75f));
            Assert.True(LandingGap.Keeps(0f, 400f, 80f, 75f)); // off the runway already
        }

        [Fact]
        public void Heavies_TurnOffSlower()
        {
            Assert.Equal(28f, GrassStop.SpeedFor(7f));
            Assert.Equal(20f, GrassStop.SpeedFor(20f));
        }
    }
}

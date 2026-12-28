using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Terrain;
using Xunit;
using Xunit.Abstractions;

namespace Nucleus.Tests
{
    /// <summary>LT4: agile planes are ordered 45 m on steep ground too. LT5: the ground override climbs a slope as steeply as the slope is.</summary>
    public class LowOrderTests
    {
        private readonly ITestOutputHelper _out;

        public LowOrderTests(ITestOutputHelper output) => _out = output;

        private static float Order(float speed, float g, float radius, float skill, float grade)
        {
            float steep = LowAltPolicy.TargetRadarAlt(speed, g, 60f, radius, false, false, false, false);
            float top = LowAltPolicy.AgileTop(steep, LowAltPolicy.DefaultAgileMeters, speed, g, radius, skill, 3f, grade);
            return LowAltPolicy.AdaptiveRadarAlt(top, speed, g, radius, skill, 3f, grade);
        }

        [Theory]
        [InlineData(170f, 7.5f, 9f)]   // A-19
        [InlineData(240f, 9f, 8f)]     // FS-12
        [InlineData(290f, 9f, 9f)]     // KR-67
        [InlineData(230f, 12f, 7f)]    // Q-4D
        public void AgilePlanesAreOrdered45OnAnyGround(float speed, float g, float radius)
        {
            for (float grade = 0f; grade < 1.2f; grade += 0.1f)
            {
                Assert.InRange(Order(speed, g, radius, 3.5f, grade), 35f, 45f);
            }
        }

        [Fact]
        public void OthersKeepTheirHeight()
        {
            float steep = LowAltPolicy.TargetRadarAlt(200f, 5f, 60f, 15f, false, false, false, false);
            Assert.Equal(steep, Order(200f, 5f, 15f, 3.5f, 0.6f));   // big and heavy
            Assert.Equal(LowAltPolicy.TargetRadarAlt(240f, 9f, 60f, 8f, false, false, false, false), Order(240f, 9f, 8f, 2f, 0.6f)); // skill
            Assert.Equal(LowAltPolicy.TargetRadarAlt(100f, 9f, 60f, 8f, false, false, false, false), Order(100f, 9f, 8f, 3.5f, 0.6f)); // slow
            // No terrain map: nothing is known about the ground.
            Assert.Equal(LowAltPolicy.TargetRadarAlt(240f, 9f, 60f, 8f, false, false, false, false), Order(240f, 9f, 8f, 3.5f, float.PositiveInfinity));
            Assert.Equal(0f, LowAltPolicy.AgileTop(0f, 45f, 240f, 9f, 8f, 3.5f, 3f, 0.6f)); // released: AWACS, glide bomb, pop-up
            Assert.Equal(40f, LowAltPolicy.AgileTop(40f, 45f, 240f, 9f, 8f, 3.5f, 3f, 0.6f));
        }

        private static TerrainGrid Slope(double grade)
        {
            const int n = 300;
            var data = new ushort[n * n];
            for (int i = 0; i < data.Length; i++)
            {
                double z = (i / n + 0.5) * 100 - 15000;
                data[i] = TerrainGrid.EncodeHeight((float)Math.Max(0, Math.Min(900, (z - 5000) * grade)));
            }
            return new TerrainGrid("Slope", -15000, -15000, 100f, n, n, data);
        }

        [Theory]
        // At the foot of the slope where a perfect pull still clears it (63 m; at 50 % it would hit), else 400 m before it.
        [InlineData(0.35, 280f, 180f, 9f, 5000f)]
        [InlineData(0.5, 280f, 180f, 9f, 4600f)]
        [InlineData(0.6, 280f, 180f, 9f, 4600f)]
        [InlineData(0.5, 230f, 180f, 12f, 4600f)]
        public void ASteepSlopeSeenLateIsClimbed(double grade, float speed, float corner, float g, float from)
        {
            // Out of a turn over the foot of the slope, level: what killed the aircraft in the simulated flights.
            TerrainGrid t = Slope(grade);
            var s = new LowTurnSim(t, speed, 45f) { Corner = corner, GLimit = g, Guard = true, Push = LowTurn.CrestPush };
            s.Pos = new Vec3(0f, 170f, from);
            s.Fwd = s.Vel.Normalized;
            s.Up = Vec3.Up;
            float worst = 0f;
            for (int i = 0; i < 60; i++)
            {
                s.Run(0.1f);
                worst = Math.Max(worst, (float)Math.Asin(s.Fwd.Y) * 57.3f);
            }
            _out.WriteLine($"lowest {s.Lowest:0} m, nose {worst:0} deg, override {s.Override:0.0} s");
            Assert.True(s.Lowest > 15f, $"lowest {s.Lowest:0} m");
            Assert.True(worst < 45f, $"nose {worst:0} deg");
        }

        [Fact]
        public void TheOverrideFollowsThePathOnlyUpwards()
        {
            var i = new GroundAvoid.AutoAimInput
            {
                Base = new GroundAvoidInput
                {
                    RadarAlt = 90f, MinAlt = 60f, Speed = 280f, VelY = 60f, BodyUp = new Vec3(0f, 0.97f, 0.24f), GLimit = 9f,
                    ObstacleDist = 400f, ObstacleFacing = 0.5f, FollowHold = 45f,
                },
                NosePitchDeg = 15f, GroundAvoidOn = true,
            };
            GroundAvoid.AutoAimResult flat = GroundAvoid.ComputeAutoAimRecovery(in i);
            i.PathDeg = -10f;
            Assert.Equal(flat.Pitch, GroundAvoid.ComputeAutoAimRecovery(in i).Pitch);
            i.PathDeg = 30f;
            GroundAvoid.AutoAimResult up = GroundAvoid.ComputeAutoAimRecovery(in i);
            Assert.True(up.Override);
            Assert.True(up.Pitch < -0.4f, $"{up.Pitch:0.00}, without the path {flat.Pitch:0.00}");
        }
    }
}

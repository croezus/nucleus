using System;
using System.Collections.Generic;
using System.Linq;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Terrain;
using Xunit;
using Xunit.Abstractions;

namespace Nucleus.Tests
{
    /// <summary>Terrain following (TF1, TF2) flown in a closed loop: a point-mass aircraft steered like vanilla <c>AutoAim</c> steers it.</summary>
    public class TerrainFollowTests
    {
        private const float Cell = 100f;
        private readonly ITestOutputHelper _out;

        public TerrainFollowTests(ITestOutputHelper output)
        {
            _out = output;
        }

        private static TerrainGrid Make(Func<double, double, double> height)
        {
            const int w = 400;
            const int h = 60;
            var data = new ushort[w * h];
            for (int iz = 0; iz < h; iz++)
            {
                for (int ix = 0; ix < w; ix++)
                {
                    data[iz * w + ix] = TerrainGrid.EncodeHeight((float)height((ix + 0.5) * Cell, (iz + 0.5) * Cell - 3000));
                }
            }
            return new TerrainGrid("Follow", 0, -3000, Cell, w, h, data);
        }

        private static double Ground(string kind, double x)
        {
            switch (kind)
            {
                case "ridge": return Math.Max(0, 400 * (1 - Math.Abs(x - 12000) / 2000));
                case "hills": return 150 + 90 * Math.Sin(x / 700) + 40 * Math.Sin(x / 260);
                case "cliff": return x > 12000 ? 300 * Math.Min(1, (x - 12000) / 300) : 0;
                case "drop": return x > 12000 ? 100 : 500;
                default: return 100;
            }
        }

        private sealed class Flight
        {
            public readonly List<float> Agl = new List<float>();
            public readonly List<float> X = new List<float>();
            public int Overrides;
            public float Median => Agl.OrderBy(a => a).ElementAt(Agl.Count / 2);
        }

        private static Flight Fly(string kind, float speed, float corner, float gLimit, float hold, bool adaptive = false)
        {
            float steep = hold;
            TerrainGrid grid = Make((x, z) => Ground(kind, x));
            var f = new Flight();
            const float dt = 0.02f;
            float look = Math.Max(speed, 100f) * 6f * (9f / gLimit);
            float x = 1000f;
            float y = (float)Ground(kind, 1000) + hold;
            float gamma = 0f;
            float rate = 0f;
            float wx = x + look;
            float wy = y;
            float next = 0f;
            float maxRate = GroundAvoid.EffectiveG(gLimit) * 9.81f / speed;
            for (float t = 0f; x < 36000f; t += dt)
            {
                var p = new TerrainFollowInput
                {
                    X = x, Y = y, Z = 0, RadarAlt = y - (float)Ground(kind, x), DirX = 1f,
                    VelX = speed * (float)Math.Cos(gamma), VelY = speed * (float)Math.Sin(gamma), Hold = hold, CornerSpeed = corner,
                };
                if (t >= next)
                {
                    if (adaptive)
                    {
                        float grade = LowAltPolicy.GradeAhead(grid, x, 0, speed, 0f);
                        hold = LowAltPolicy.Smooth(hold, LowAltPolicy.AdaptiveRadarAlt(steep, speed, gLimit, 8f, 3.5f, 3f, grade), 0.5f);
                        p.Hold = hold;
                    }
                    next = t + 0.5f; // AutoAim renews its terrain waypoint twice a second
                    wx = x + look;
                    wy = y + (float)Math.Tan(TerrainFollow.PathAngleDeg(grid, in p) * Math.PI / 180) * look;
                }
                var ga = new GroundAvoidInput
                {
                    RadarAlt = p.RadarAlt, MinAlt = 60f, Speed = speed, VelY = p.VelY, BodyUp = new Vec3(0, 1, 0), GLimit = gLimit,
                    ObstacleDist = float.PositiveInfinity, FollowHold = hold,
                    FollowClearance = TerrainFollow.RecoveryClearance(grid, in p, GroundAvoid.GOnset, GroundAvoid.EffectiveG(gLimit)),
                };
                if (GroundAvoid.Check(in ga).Fire)
                {
                    f.Overrides++;
                }
                // Pitch rate towards the point, limited by G (1.5 g at most for a push), with half a second of lag.
                float want = (float)Math.Atan2(wy - y, wx - x) - gamma;
                float cmd = Math.Max(-1.5f * 9.81f / speed, Math.Min(maxRate, want * 1.5f));
                rate += (cmd - rate) * dt / 0.5f;
                gamma += rate * dt;
                x += speed * (float)Math.Cos(gamma) * dt;
                y += speed * (float)Math.Sin(gamma) * dt;
                f.Agl.Add(y - (float)Ground(kind, x));
                f.X.Add(x);
            }
            return f;
        }

        [Theory]
        [InlineData(170f, 150f, 7.5f, 68f)] // A-19
        [InlineData(250f, 190f, 9f, 95f)] // FS-12
        [InlineData(220f, 180f, 12f, 125f)] // Q-4D
        [InlineData(170f, 150f, 7.5f, 38f)] // A-19 in the nap band, gentle ground only
        public void HoldsTheHeight(float speed, float corner, float g, float hold)
        {
            foreach (string kind in hold < 45f ? new[] { "flat" } : new[] { "flat", "ridge", "hills", "cliff", "drop" })
            {
                Flight f = Fly(kind, speed, corner, g, hold);
                _out.WriteLine($"{kind} {speed} hold {hold}: min {f.Agl.Min():0} med {f.Median:0} max {f.Agl.Max():0} overrides {f.Overrides * 100.0 / f.Agl.Count:0.0}%");
                Assert.True(f.Agl.Min() > hold * 0.4f, $"{kind}: min {f.Agl.Min()}");
                // Crests closer together than the push-over allows are flown over, not followed.
                Assert.InRange(f.Median, hold * 0.8f, kind == "hills" ? hold + 80f : hold * 1.3f);
                Assert.True(f.Overrides < f.Agl.Count * 0.02f, $"{kind}: overrides {f.Overrides} of {f.Agl.Count}");
            }
        }

        /// <summary>TF6: the height that follows the slope of the ground is lower than the fixed one and no less safe.</summary>
        [Theory]
        [InlineData(170f, 150f, 7.5f, 75f)] // A-19
        [InlineData(200f, 190f, 9f, 79f)] // FS-12
        [InlineData(220f, 180f, 12f, 111f)] // Q-4D
        public void AdaptiveHoldIsLowerAndClearsTheGround(float speed, float corner, float g, float hold)
        {
            foreach (string kind in new[] { "flat", "ridge", "hills", "cliff", "drop" })
            {
                Flight was = Fly(kind, speed, corner, g, hold);
                Flight f = Fly(kind, speed, corner, g, hold, adaptive: true);
                _out.WriteLine($"{kind} {speed}: min {f.Agl.Min():0} med {f.Median:0} (fixed {was.Median:0}) overrides {f.Overrides * 100.0 / f.Agl.Count:0.0}%");
                Assert.True(f.Agl.Min() > 15f, $"{kind}: min {f.Agl.Min()}");
                Assert.True(f.Median < was.Median, $"{kind}: {f.Median} against {was.Median}");
                Assert.True(f.Overrides < f.Agl.Count * 0.02f, $"{kind}: overrides {f.Overrides} of {f.Agl.Count}");
            }
        }

        [Fact]
        public void DoesNotBalloonOverARidge()
        {
            Flight f = Fly("ridge", 200f, 170f, 9f, 80f);
            float crest = 0f;
            for (int i = 0; i < f.X.Count; i++)
            {
                if (Math.Abs(f.X[i] - 12000f) < 100f)
                {
                    crest = Math.Max(crest, f.Agl[i]);
                }
            }
            Assert.InRange(crest, 50f, 160f); // vanilla passes hundreds of metres above it
        }

        [Fact]
        public void LevelFlightAtTheHoldIsNoEmergencyButADiveIs()
        {
            TerrainGrid grid = Make((x, z) => 100);
            Assert.False(At(grid, 60f, 0f, 65f).Fire);
            Assert.False(At(grid, 60f, -5f, 65f).Fire);
            Assert.True(At(grid, 60f, -40f, 65f).Fire);
            Assert.True(At(grid, 20f, 0f, 65f).Fire);
            Assert.True(At(grid, 60f, 0f, 0f).Fire); // nobody follows terrain: the fixed floor
        }

        private static GroundAvoidCheck At(TerrainGrid grid, float agl, float vy, float hold)
        {
            var p = new TerrainFollowInput { X = 5000, Y = 100 + agl, RadarAlt = agl, VelX = 180f, VelY = vy };
            var ga = new GroundAvoidInput
            {
                RadarAlt = agl, MinAlt = 60f, Speed = 180f, VelY = vy, BodyUp = new Vec3(0, 1, 0), GLimit = 9f,
                ObstacleDist = float.PositiveInfinity, FollowHold = hold,
                FollowClearance = TerrainFollow.RecoveryClearance(grid, in p, 0.5f, 4.5f),
            };
            return GroundAvoid.Check(in ga);
        }

        [Fact]
        public void AWallAheadStillFires()
        {
            TerrainGrid grid = Make((x, z) => x > 5700 ? 500 : 100);
            Assert.True(At(grid, 60f, 0f, 65f).Fire);
        }

        [Fact]
        public void AFarHiddenTargetIsNoReasonToClimb()
        {
            Assert.False(LowAltPolicy.PopUpForHidden(30000f, 15000f));
            Assert.True(LowAltPolicy.PopUpForHidden(16000f, 15000f));
            Assert.True(LowAltPolicy.PopUpForHidden(3500f, 1500f));
        }

        [Fact]
        public void ClimbsAndTakeoffsStayVanilla()
        {
            Assert.True(TerrainFollow.Applies(80f, 90f, 200f, 60f));
            Assert.False(TerrainFollow.Applies(700f, 90f, 200f, 60f));
            Assert.False(TerrainFollow.Applies(80f, 5f, 200f, 60f));
            Assert.False(TerrainFollow.Applies(80f, 90f, 65f, 60f));
        }
    }
}

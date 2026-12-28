using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>LT2, LT3: the path over the ground follows the turn and goes over a crest with a push; <see cref="LowTurnMeter"/>.</summary>
    public class LowTurnPathTests
    {
        private static TerrainGrid Make(Func<double, double, double> height)
        {
            const int n = 300;
            var data = new ushort[n * n];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = TerrainGrid.EncodeHeight((float)height((i % n + 0.5) * 100 - 15000, (i / n + 0.5) * 100 - 15000));
            }
            return new TerrainGrid("Path", -15000, -15000, 100f, n, n, data);
        }

        private static float Path(TerrainGrid g, float turn)
        {
            var p = new TerrainFollowInput
            {
                Y = 60f, RadarAlt = 60f, VelZ = 280f, Hold = 60f, CornerSpeed = 160f, TurnDeg = turn, TurnRateDeg = turn == 0f ? 0f : 12f,
            };
            return TerrainFollow.PathAngleDeg(g, in p);
        }

        [Fact]
        public void AHillTheTurnLeavesBehindIsNotClimbed()
        {
            TerrainGrid hill = Make((x, z) => z > 2600 ? 400 : 0);
            Assert.True(Path(hill, 0f) > 3f, $"straight {Path(hill, 0f):0.0}");
            Assert.InRange(Path(hill, 90f), -1f, 1f);
            Assert.InRange(Path(hill, -90f), -1f, 1f);
        }

        [Fact]
        public void AHillOnTheTurnIsClimbed()
        {
            TerrainGrid right = Make((x, z) => x > 1500 ? 300 : 0);
            Assert.InRange(Path(right, 0f), -1f, 1f);
            Assert.True(Path(right, 90f) > 3f, $"{Path(right, 90f):0.0}");
            Assert.InRange(Path(right, -90f), -1f, 1f);
        }

        [Fact]
        public void TheCrestIsPassedLowerWithAPush()
        {
            TerrainGrid ridge = Make((x, z) => Math.Max(0, 300 - Math.Abs(z - 6000) * 0.2));
            float Mean(float push)
            {
                var s = new LowTurnSim(ridge, 280f, 60f) { Push = push }.Run(38f);
                Assert.True(s.Lowest > 25f, $"lowest {s.Lowest:0} m");
                return s.MeanAgl;
            }
            float before = Mean(0f);
            float now = Mean(LowTurn.CrestPush);
            Assert.True(now < before - 2f, $"{now:0} m, before {before:0} m");
        }

        [Fact]
        public void AGoalStraightBehindDoesNotReverseTheTurn()
        {
            double b = 60 / 57.29578;
            var i = new LowTurnInput { BodyUp = new Vec3(-(float)Math.Sin(b), (float)Math.Cos(b), 0f), Speed = 280f, CornerSpeed = 160f, GLimit = 9f, TurnDeg = -175f };
            LowTurn.Step(in i, out _, out float roll);
            Assert.True(roll > 0f, "keeps rolling into the right turn");
            i.TurnDeg = -90f;
            LowTurn.Step(in i, out _, out roll);
            Assert.True(roll < 0f);
        }

        [Fact]
        public void OnlyAgileAircraftWithSpeedNearTheGround()
        {
            Assert.True(LowTurn.Applies(false, 100f, 200f, 160f, 9f));
            Assert.False(LowTurn.Applies(false, 100f, 200f, 160f, 4f));
            Assert.False(LowTurn.Applies(false, 100f, 125f, 160f, 9f));
            Assert.True(LowTurn.Applies(true, 100f, 125f, 160f, 9f));
            Assert.False(LowTurn.Applies(false, 550f, 200f, 160f, 9f));
            Assert.True(LowTurn.Applies(true, 550f, 200f, 160f, 9f));
        }

        [Fact]
        public void TheMeterReportsATurnBegunLow()
        {
            var m = new LowTurnMeter();
            bool ended = false;
            for (int i = 0; i < 400; i++)
            {
                ended |= m.Step(80f, 70f + i * 0.1f, 60f, true, 0.02f);
            }
            Assert.False(ended);
            Assert.True(m.Step(5f, 90f, 60f, true, 0.02f));
            Assert.Equal(8f, m.Seconds, 1);
            Assert.Equal(70f, m.StartAlt, 1);
            Assert.Equal(109.9f, m.TopAlt, 1);
            Assert.Equal(60f, m.MeanHold, 1);
            Assert.False(m.Stop());
            Assert.False(m.Step(80f, 300f, 60f, true, 10f));
            Assert.False(m.Stop()); // begun high
            Assert.False(m.Step(80f, 100f, 60f, true, 2f));
            Assert.False(m.Stop()); // short
        }
    }
}

using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>LT1: a turn at low height stays at the height ordered. The game's autopilot climbs to where it allows the bank it needs.</summary>
    public class LowTurnTests
    {
        private static readonly TerrainGrid Flat = Make((x, z) => 100);
        private static readonly TerrainGrid Hills = Make((x, z) => 200 + 90 * Math.Sin(x / 700) + 60 * Math.Sin(z / 900));
        private static readonly TerrainGrid Slope = Make((x, z) => Math.Max(0, Math.Min(900, x * 0.12)));

        private static TerrainGrid Make(Func<double, double, double> height)
        {
            const int n = 400;
            var data = new ushort[n * n];
            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    data[z * n + x] = TerrainGrid.EncodeHeight((float)height((x + 0.5) * 100 - 20000, (z + 0.5) * 100 - 20000));
                }
            }
            return new TerrainGrid("Turn", -20000, -20000, 100f, n, n, data);
        }

        /// <summary>The model against the recording of 2026-12-24 14:59: a KR-67 turned for 34 s at 124 m with 84 deg of bank.</summary>
        [Theory]
        [InlineData(45f)]
        [InlineData(60f)]
        [InlineData(90f)]
        public void TheGamesAutopilotClimbsInATurnAsInTheRecording(float hold)
        {
            var s = new LowTurnSim(Flat, 280f, hold) { Game = true }.Run(30f, 120f);
            Assert.InRange(s.SettledAgl, 114f, 134f);
            Assert.InRange(s.SettledBank, 79f, 89f);
        }

        [Theory]
        [InlineData(200f, 45f, 120f, 9f)]
        [InlineData(280f, 45f, -120f, 9f)]
        [InlineData(280f, 60f, 120f, 9f)]
        [InlineData(350f, 60f, -120f, 9f)]
        [InlineData(280f, 90f, 120f, 7.5f)]
        [InlineData(280f, 60f, 120f, 12f)]
        public void ALongTurnStaysAtTheHeight(float speed, float hold, float ahead, float g)
        {
            LowTurnSim s = new LowTurnSim(Flat, speed, hold) { GLimit = g }.Run(30f, ahead);
            Assert.InRange(s.Highest, hold, hold + 20f);
            Assert.True(s.Lowest > hold - 15f, $"lowest {s.Lowest:0} m");
            Assert.InRange(s.SettledBank, 60f, LowTurn.MaxBankDeg + 2f);
        }

        /// <summary>Lower must not mean a turn much slower than the game's.</summary>
        [Theory]
        [InlineData(200f)]
        [InlineData(280f)]
        [InlineData(330f)]
        public void TheTurnIsStillFast(float speed)
        {
            LowTurnSim s = new LowTurnSim(Flat, speed, 60f) { Course = 120f }.Run(25f);
            LowTurnSim game = new LowTurnSim(Flat, speed, 60f) { Course = 120f, Game = true }.Run(25f);
            Assert.True(s.Turned < 2f * game.Turned, $"{s.Turned:0.0} s, the game {game.Turned:0.0} s");
            Assert.InRange(s.SettledBank, 0f, 8f);
            Assert.InRange(s.SettledAgl, 52f, 70f);
        }

        /// <summary>Another wing and a slower roll than the law assumes.</summary>
        [Theory]
        [InlineData(0.75f, 0.4f, 200f)]
        [InlineData(1.25f, 0.4f, 200f)]
        [InlineData(1f, 0.7f, 200f)]
        [InlineData(1f, 0.4f, 90f)]
        public void ItDoesNotNeedAnExactModel(float share, float tau, float rollRate)
        {
            LowTurnSim s = new LowTurnSim(Flat, 280f, 60f) { LiftShare = share, LiftTau = tau, RollRate = rollRate, Course = 170f }.Run(35f);
            Assert.InRange(s.Highest, 60f, 95f);
            Assert.True(s.Lowest > 30f, $"lowest {s.Lowest:0} m");
            Assert.InRange(s.SettledBank, 0f, 8f);
        }

        [Theory]
        [InlineData(230f, 90f)]
        [InlineData(280f, -90f)]
        [InlineData(280f, 170f)]
        [InlineData(330f, 90f)]
        public void HillsAreClearedInTheTurn(float speed, float course)
        {
            LowTurnSim s = new LowTurnSim(Hills, speed, 70f) { Course = course }.Run(40f);
            LowTurnSim game = new LowTurnSim(Hills, speed, 70f) { Course = course, Game = true }.Run(40f);
            Assert.True(s.Lowest > 25f, $"lowest {s.Lowest:0} m, the game {game.Lowest:0} m");
            Assert.True(s.MeanAgl < game.MeanAgl + 2f, $"mean {s.MeanAgl:0} m, the game {game.MeanAgl:0} m");
        }

        [Theory]
        [InlineData(230f)]
        [InlineData(300f)]
        public void ATurnIntoRisingGround(float speed)
        {
            LowTurnSim s = new LowTurnSim(Slope, speed, 60f) { Course = 90f }.Run(25f);
            Assert.True(s.Lowest > 25f, $"lowest {s.Lowest:0} m");
        }

        /// <summary>Too high: down to the height in a gentle descent, also while turning.</summary>
        [Fact]
        public void ComesDownWhileTurning()
        {
            var s = new LowTurnSim(Flat, 280f, 60f) { Course = 170f };
            s.Pos.Y += 250f;
            s.Run(30f);
            Assert.InRange(s.SettledAgl, 50f, 75f);
            Assert.True(s.Lowest > 40f, $"lowest {s.Lowest:0} m");
        }
    }
}

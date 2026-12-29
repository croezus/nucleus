using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>TF7 (tracker #78): the way home is as low as any low leg while the mod's control and ground override fly it.</summary>
    public class LowWayHomeTests
    {
        [Theory]
        [InlineData(20000f, 45f)]
        [InlineData(8000f, 45f)]
        [InlineData(6000f, 135f)]
        [InlineData(4000f, 225f)]
        [InlineData(1000f, 225f)]
        public void GuardedItHasNoFloorAndClimbsLate(float dist, float want)
        {
            Assert.Equal(want, LowAltPolicy.HomeHold(225f, 45f, dist, true), 1);
        }

        [Fact]
        public void UnguardedItKeepsTheOldHeights()
        {
            Assert.Equal(90f, LowAltPolicy.HomeHold(225f, 45f, 20000f, false), 1);
            Assert.Equal(157.5f, LowAltPolicy.HomeHold(225f, 45f, 9000f, false), 1);
            Assert.Equal(225f, LowAltPolicy.HomeHold(225f, 45f, 6000f, false), 1);
            Assert.Equal(75f, LowAltPolicy.HomeHold(75f, 120f, 20000f, true), 1); // never above vanilla
        }

        private static TerrainGrid Hills(float height, float length)
        {
            const int n = 400;
            var data = new ushort[n * n];
            for (int i = 0; i < data.Length; i++)
            {
                double x = (i % n) * 100.0;
                double z = (i / n) * 100.0;
                double h = 100 + height * 0.5 * (1 + Math.Sin(z * 2 * Math.PI / length) * Math.Cos(x * 2 * Math.PI / (length * 1.3)));
                data[i] = TerrainGrid.EncodeHeight((float)h);
            }
            return new TerrainGrid("Hills", -20000, -20000, 100f, n, n, data);
        }

        [Theory]
        [InlineData(200f, 161f, 9f, 150f, 4000f)]
        [InlineData(230f, 180f, 9f, 300f, 5000f)]
        [InlineData(230f, 180f, 12f, 300f, 5000f)] // Q-4D
        [InlineData(180f, 170f, 7.5f, 150f, 4000f)] // A-19
        public void ItClearsHillsAndReachesThePatternHeight(float speed, float corner, float g, float height, float length)
        {
            var s = new LowTurnSim(Hills(height, length), speed, 45f) { Corner = corner, GLimit = g, Guard = true, Push = LowTurn.CrestPush };
            s.Pos = new Vec3(0f, s.Pos.Y, -16000f);
            s.Pos.Y = s.Grid.SampleHeight(0, -16000) + 60f;
            const float pattern = 4000f;
            float low = 0f;
            int samples = 0;
            for (int i = 0; i < 3000 && pattern - s.Pos.Z > LowAltPolicy.HomeHandoverMeters; i++)
            {
                float dist = pattern - s.Pos.Z;
                s.Hold = LowAltPolicy.HomeHold(225f, 45f, dist, true);
                s.Run(0.1f);
                if (dist > 8000f)
                {
                    low += s.Agl;
                    samples++;
                }
            }
            Assert.True(s.Lowest > 15f, $"lowest {s.Lowest:0} m");
            Assert.True(low / samples < 130f, $"mean {low / samples:0} m");
            Assert.True(s.Agl > 130f, $"{s.Agl:0} m where the game takes over");
        }

        [Theory]
        [InlineData(false, false, 0f, 100f, LowLegKind.Leg)]
        [InlineData(true, true, 20000f, 100f, LowLegKind.Home)]
        [InlineData(true, true, 7000f, 100f, LowLegKind.Pattern)]
        [InlineData(true, false, 20000f, 100f, LowLegKind.Pattern)]
        [InlineData(false, false, 0f, 900f, LowLegKind.High)]
        [InlineData(true, true, 20000f, 900f, LowLegKind.High)]
        public void EachSampleBelongsToOnePartOfTheFlight(bool landing, bool joining, float dist, float agl, LowLegKind want)
        {
            Assert.Equal(want, LowLegs.KindOf(landing, joining, dist, agl));
        }

        [Fact]
        public void TheScorecardKeepsThePartsApartAndTheOldTotal()
        {
            var card = new SortieScorecard();
            card.OnLowFlight(45f, 60f, 0.1f, LowLegKind.Leg);
            card.OnLowFlight(45f, 80f, 3f, LowLegKind.Leg);
            card.OnLowFlight(90f, 200f, 0.2f, LowLegKind.Home);
            card.OnLowFlight(45f, 2000f, 0f, LowLegKind.High);
            LowLegStats leg = card.LowLeg[(int)LowLegKind.Leg];
            Assert.Equal(2, leg.Samples);
            Assert.Equal(45f, leg.Hold, 2);
            Assert.Equal(70f, leg.Agl, 2);
            Assert.Equal(0.55f, leg.Grade, 2); // a slope counts as 1 at most
            Assert.Equal(1, card.LowLeg[(int)LowLegKind.Home].Samples);
            Assert.Equal(0, card.LowLeg[(int)LowLegKind.Pattern].Samples);
            Assert.Equal(4, card.LowSamples);
        }
    }
}

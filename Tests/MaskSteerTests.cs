using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Terrain-masking steering (TF4). The goal is north (+z); the aircraft starts at the origin.</summary>
    public class MaskSteerTests
    {
        private static readonly MaskEye[] NoEyes = new MaskEye[MaskSteer.MaxEyes];

        private static TerrainGrid Make(Func<double, double, double> height)
        {
            const int n = 240;
            var data = new ushort[n * n];
            for (int iz = 0; iz < n; iz++)
            {
                for (int ix = 0; ix < n; ix++)
                {
                    data[iz * n + ix] = TerrainGrid.EncodeHeight((float)height((ix + 0.5) * 100 - 12000, (iz + 0.5) * 100 - 12000));
                }
            }
            return new TerrainGrid("Mask", -12000, -12000, 100f, n, n, data);
        }

        private static float Offset(TerrainGrid g, MaskEye[] eyes, int count, float[] risk = null, int current = 0)
            => MaskSteer.Offsets[MaskSteer.Choose(g, 0, 0, 0f, 1f, 80f, eyes, count, risk, current)];

        [Fact]
        public void PositiveOffsetIsRight()
        {
            MaskSteer.Rotate(0f, 1f, 90f, out float x, out float z);
            Assert.Equal(1f, x, 3);
            Assert.Equal(0f, z, 3);
        }

        [Fact]
        public void FlatGroundIsFlownStraight()
        {
            Assert.Equal(0f, Offset(Make((x, z) => 100), NoEyes, 0));
        }

        [Fact]
        public void TakesTheValleyBesideARidge()
        {
            // High ground ahead and to the left, low ground from about 20 deg to the right.
            TerrainGrid g = Make((x, z) => x > 0.25 * z ? 100 : 500);
            Assert.True(Offset(g, NoEyes, 0) > 0f);
        }

        [Fact]
        public void GoesBehindTheRidgeThatHidesIt()
        {
            // The radar in the west sees the straight way; a low ridge just to the right hides what is behind it.
            TerrainGrid g = Make((x, z) => x > 200 && x < 500 && z > 300 ? 200 : 50);
            var eyes = new MaskEye[MaskSteer.MaxEyes];
            eyes[0] = new MaskEye { X = -11000, Y = 80, Z = 3000, Range = 40000 };
            Assert.True(Offset(g, eyes, 1) > 0f);
            Assert.Equal(0f, Offset(g, eyes, 0));
        }

        [Fact]
        public void DoesNotEnterHigherRisk()
        {
            TerrainGrid g = Make((x, z) => x > 0.25 * z ? 100 : 500);
            var risk = new float[MaskSteer.Offsets.Length];
            for (int i = 1; i < risk.Length; i++)
            {
                risk[i] = 0.3f;
            }
            Assert.Equal(0f, Offset(g, NoEyes, 0, risk));
        }

        [Fact]
        public void KeepsItsChoiceBetweenEqualWays()
        {
            // Two equal valleys: the one flown now stays.
            TerrainGrid g = Make((x, z) => Math.Abs(x) > 0.25 * z ? 100 : 500);
            for (int i = 1; i < MaskSteer.Offsets.Length; i++)
            {
                float o = Offset(g, NoEyes, 0, null, i);
                if (Math.Abs(MaskSteer.Offsets[i]) > 20f)
                {
                    Assert.Equal(Math.Sign(MaskSteer.Offsets[i]), Math.Sign(o));
                }
            }
        }
    }
}

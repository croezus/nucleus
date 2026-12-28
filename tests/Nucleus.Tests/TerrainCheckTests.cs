using System.Linq;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    public class TerrainCheckTests
    {
        /// <summary>West half sea, east half rolling land.</summary>
        private static TerrainGrid Map()
        {
            var data = new ushort[100 * 100];
            for (int i = 0; i < data.Length; i++)
            {
                int x = i % 100;
                data[i] = x < 50 ? (ushort)0 : TerrainGrid.EncodeHeight(100f + x * 3f + i / 100);
            }
            return new TerrainGrid("Map", 0, 0, 100f, 100, 100, data);
        }

        private static float[] Heights(TerrainGrid g, int[] cells) => cells.Select(i => g.RawData[i] * TerrainGrid.HeightScale).ToArray();

        [Fact]
        public void TheSampleCoversTheLandOnce()
        {
            TerrainGrid g = Map();
            int[] cells = TerrainCheck.Pick(g);
            Assert.Equal(TerrainCheck.Samples, cells.Length);
            Assert.Equal(cells.Length, cells.Distinct().Count());
            Assert.All(cells, i => Assert.True(g.RawData[i] > 0));
            Assert.InRange(cells.Count(i => i / 100 < 50), 120, 136); // both halves of the land
        }

        [Fact]
        public void TheSameTerrainIsNotStale()
        {
            TerrainGrid g = Map();
            int[] cells = TerrainCheck.Pick(g);
            Assert.Equal(0f, TerrainCheck.ChangedShare(g, cells, Heights(g, cells)));
        }

        [Fact]
        public void AFewNewBuildingsAreNotANewTerrain()
        {
            TerrainGrid g = Map();
            int[] cells = TerrainCheck.Pick(g);
            float[] now = Heights(g, cells);
            for (int i = 0; i < 12; i++)
            {
                now[i * 20] += 30f;
            }
            Assert.False(TerrainCheck.IsStale(TerrainCheck.ChangedShare(g, cells, now)));
        }

        [Fact]
        public void AMovedTerrainIsStale()
        {
            TerrainGrid g = Map();
            int[] cells = TerrainCheck.Pick(g);
            float[] now = Heights(g, cells).Select(h => h + 8f).ToArray();
            Assert.True(TerrainCheck.IsStale(TerrainCheck.ChangedShare(g, cells, now)));
        }

        [Fact]
        public void AMapWithoutLandHasNothingToCheck()
        {
            var sea = new TerrainGrid("Sea", 0, 0, 100f, 10, 10, new ushort[100]);
            Assert.Empty(TerrainCheck.Pick(sea));
            Assert.False(TerrainCheck.IsStale(TerrainCheck.ChangedShare(sea, new int[0], new float[0])));
        }
    }
}

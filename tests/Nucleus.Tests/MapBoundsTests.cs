using System;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class MapBoundsTests
    {
        [Fact]
        public void ContainsAndClampRespectMarginOnAllEdges()
        {
            const double sizeX = 163840.0;
            const double sizeZ = 163840.0;
            const double half = 81920.0;
            const double limit = half - MapBounds.DefaultMarginMeters; // 77920

            Assert.True(MapBounds.Contains(new XZ(0, 0), sizeX, sizeZ));
            Assert.True(MapBounds.Contains(new XZ(limit, -limit), sizeX, sizeZ, MapBounds.DefaultMarginMeters));
            Assert.False(MapBounds.Contains(new XZ(half + 15000, 0), sizeX, sizeZ));

            XZ east = MapBounds.Clamp(new XZ(half + 25000, 10000), sizeX, sizeZ);
            Assert.Equal(limit, east.X, 3);
            Assert.Equal(10000.0, east.Z, 3);

            XZ southWest = MapBounds.Clamp(new XZ(-half - 5000, -half - 9000), sizeX, sizeZ);
            Assert.Equal(-limit, southWest.X, 3);
            Assert.Equal(-limit, southWest.Z, 3);
        }

        [Fact]
        public void SmallMapAndUnknownSizeDegradeSafely()
        {
            // Unknown map size leaves coordinates untouched
            var p = new XZ(95000, -120000);
            XZ unchanged = MapBounds.Clamp(p, 0.0, 0.0);
            Assert.Equal(p.X, unchanged.X);
            Assert.Equal(p.Z, unchanged.Z);
            Assert.True(MapBounds.Contains(p, 0.0, 0.0));
            Assert.False(MapBounds.InwardBias(p, 0.0, 0.0, 4000.0, out _, out _));

            // Small map where half <= margin clamps to half * 0.5 instead of inverting bounds
            XZ small = MapBounds.Clamp(new XZ(10000, -10000), 6000.0, 6000.0, 4000.0);
            Assert.Equal(1500.0, small.X, 3);
            Assert.Equal(-1500.0, small.Z, 3);
        }

        [Fact]
        public void InwardBiasPointsBackIntoMapWhenPastMargin()
        {
            const double size = 160000.0; // half = 80000, margin = 4000 -> limit = 76000

            Assert.False(MapBounds.InwardBias(new XZ(50000, -40000), size, size, 4000.0, out _, out _));

            // Past east border
            Assert.True(MapBounds.InwardBias(new XZ(85000, 0), size, size, 4000.0, out double ex, out double ez));
            Assert.Equal(-1.0, ex, 4);
            Assert.Equal(0.0, ez, 4);

            // Past north-east corner -> normalized diagonal inward (-0.707, -0.707)
            Assert.True(MapBounds.InwardBias(new XZ(82000, 82000), size, size, 4000.0, out double cx, out double cz));
            double expected = -1.0 / Math.Sqrt(2.0);
            Assert.Equal(expected, cx, 4);
            Assert.Equal(expected, cz, 4);
        }
    }
}

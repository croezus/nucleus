using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>V34: what a pilot knows about a target he only has over the datalink, and thrust at altitude.</summary>
    public class DatalinkPictureTests
    {
        [Fact]
        public void TwoPositionsGiveTheVelocity()
        {
            Assert.True(ContactMemory.TrackVelocity(new Vec3(1000f, 500f, 0f), 10f, new Vec3(1000f, 550f, 300f), 11f, out Vec3 v));
            Assert.Equal(0f, v.X, 3);
            Assert.Equal(50f, v.Y, 3);
            Assert.Equal(300f, v.Z, 3);
        }

        [Fact]
        public void ATurnShowsUpInTheNextStep()
        {
            // He turned back after we lost him: the frozen look said +250 m/s, the datalink says −250.
            Assert.True(ContactMemory.TrackVelocity(new Vec3(0f, 0f, 9000f), 20f, new Vec3(0f, 0f, 8875f), 20.5f, out Vec3 v));
            Assert.Equal(-250f, v.Z, 1);
        }

        [Theory]
        [InlineData(0.2f, 60f)] // too close in time
        [InlineData(0f, 0f)] // frozen picture
        [InlineData(1f, 5000f)] // no aircraft
        public void NoVelocityFromBadPairs(float dt, float dz)
        {
            Assert.False(ContactMemory.TrackVelocity(Vec3.Zero, 5f, new Vec3(0f, 0f, dz), 5f + dt, out _));
        }

        [Theory]
        [InlineData(1f, 1.225f, 150f)] // sea level: the density counts as 1
        [InlineData(0.7f, 0.6f, 100f)] // 70 + 50 × 0.6
        [InlineData(0.3f, 0.2f, 50f)] // 30 + 50 × 0.4
        public void ThrustFallsWithAltitudeAsInTheGame(float core, float density, float expected)
        {
            Assert.Equal(expected, PowerPolicy.FullThrustAt(100f, 150f, core, density), 2);
        }
    }
}

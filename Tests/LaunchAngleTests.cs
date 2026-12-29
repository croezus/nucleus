using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Tracker #92: missiles fired at a target behind the aircraft on a stale nose angle.</summary>
    public class LaunchAngleTests
    {
        private const float Limit = 30f; // ARAD-116 and every AAM

        [Theory]
        [InlineData(10f, 150f)] // Alkyon #1391: turned away for 60 s, the stored angle still on the nose
        [InlineData(29f, 30f)]
        public void StoredAngleInsideLiveOutside_HoldsTheShot(float stored, float live)
        {
            Assert.True(LaunchAngle.IsStaleShot(stored, live, Limit, vanillaRefreshes: false));
        }

        [Theory]
        [InlineData(10f, 20f)]  // a good shot
        [InlineData(40f, 150f)] // vanilla does not fire anyway
        [InlineData(150f, 10f)] // vanilla waits for its next 1 s check
        public void NoStaleShot_LeavesVanillaAlone(float stored, float live)
        {
            Assert.False(LaunchAngle.IsStaleShot(stored, live, Limit, vanillaRefreshes: false));
        }

        [Fact]
        public void WeaponWithMuzzleVelocity_IsLeftToVanilla()
        {
            Assert.False(LaunchAngle.IsStaleShot(10f, 150f, Limit, vanillaRefreshes: true));
        }

        [Fact]
        public void LaunchTrace_HasTheNoseAngle()
        {
            Assert.Equal("ata", TraceSchema.For(TraceKind.MissileLaunch).F[5]);
        }
    }
}

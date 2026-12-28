using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Element;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>open-issues V31 (limits audit, group 2): friends in the line of fire and the bar for radar missiles, nine Cold Front matches.</summary>
    public sealed class LaunchPermissionTests
    {
        private static bool Friend(float along, float side, float target) => WvrSupport.IsFriendlyInFireLine(
            (float)Math.Sqrt(along * along + side * side), target, (float)(Math.Atan2(side, along) * 180.0 / Math.PI),
            (float)Math.Sqrt((target - along) * (target - along) + side * side));

        [Fact]
        public void FriendFarFromTheLineDoesNotHoldALongShot()
        {
            Assert.False(Friend(20000f, 2000f, 25000f)); // 5.7° off, 2 km beside the line
            Assert.False(Friend(10000f, 800f, 25000f));
        }

        [Fact]
        public void FriendOnTheLineHoldsTheShot()
        {
            Assert.True(Friend(1500f, 100f, 25000f));
            Assert.True(Friend(12000f, 200f, 25000f));
            Assert.True(Friend(24000f, 300f, 25000f));
        }

        [Fact]
        public void WingmanBesideTheShooterDoesNotHoldTheShot()
        {
            Assert.False(Friend(100f, 80f, 25000f));
        }

        [Fact]
        public void FriendAtTheTargetHoldsEveryMissile()
        {
            Assert.True(Friend(1500f, 300f, 1500f)); // 11° off the line; radar missiles too, before only IR
            Assert.False(Friend(27000f, 0f, 25000f));            // 2 km behind him
        }

        [Fact]
        public void RadarBarStopsOnlyHopelessShots()
        {
            // Hits by the estimate: 0.1–0.2 → 6 of 19, 0.2–0.6 → 30 %, above → 24 %. The bar must not rise with the ammunition either.
            foreach (float skill in new[] { 0f, 1f, 2f, 4f })
            {
                foreach (int ammo in new[] { 1, 2, 4, 8 })
                {
                    float bar = ShotPk.MinThreshold(skill, false, false, ammo <= 2, ammo, 1f, AaSeekerKind.Arh);
                    Assert.InRange(bar, 0.10f, 0.13f);
                }
            }
        }

        [Fact]
        public void StealthTargetKeepsTheOldBar()
        {
            Assert.True(ShotPk.MinThreshold(4f, false, false, false, 8, 1f, AaSeekerKind.Arh, false, 1f) >= 0.47f);
            Assert.True(ShotPk.MinThreshold(4f, false, false, true, 1, 1f, AaSeekerKind.Arh, false, 1f) >= 0.55f);
        }
    }
}

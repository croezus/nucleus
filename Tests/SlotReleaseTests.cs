using System.Collections.Generic;
using Nucleus.Pure.Director;
using Xunit;

namespace Nucleus.Tests
{
    public class SlotReleaseTests
    {
        private const float MaxHull = SlotRelease.DefaultEjectMaxHull;

        private static SlotCandidate Bot(uint id, SlotUse use, float hull) => new SlotCandidate
        {
            Id = id, Use = use, HullValue = hull, Suitability = 1f, Height = 3000f, OwnSide = true, HasSeat = true, WholeSlot = true, CanLand = true,
        };

        private static uint Pick(LaserNeed need, out SlotAction action, params SlotCandidate[] list)
            => Pick(need, true, double.PositiveInfinity, out action, list);

        private static uint Pick(LaserNeed need, bool eject, double sinceEject, out SlotAction action, params SlotCandidate[] list)
        {
            int i = SlotRelease.Pick(new List<SlotCandidate>(list), need, eject, MaxHull, sinceEject, out action);
            return i < 0 ? 0 : list[i].Id;
        }

        [Fact]
        public void TheLeastUsefulGoesFirstThenTheCheapest()
        {
            var strike = Bot(1, SlotUse.UnfiredStrike, 20f);
            var cap = Bot(2, SlotUse.Cap, 20f);
            var standing = Bot(3, SlotUse.Standing, 90f);
            var idle = Bot(4, SlotUse.NoTask, 126f);
            var home = Bot(5, SlotUse.GoingHome, 145f);
            Assert.Equal(5u, Pick(LaserNeed.Expected, out SlotAction action, strike, cap, standing, idle, home));
            Assert.Equal(SlotAction.Land, action);
            Assert.Equal(4u, Pick(LaserNeed.Expected, out _, strike, cap, standing, idle));
            Assert.Equal(3u, Pick(LaserNeed.Expected, out _, strike, cap, standing));
            Assert.Equal(2u, Pick(LaserNeed.Expected, out _, strike, cap));
            Assert.Equal(1u, Pick(LaserNeed.Expected, out _, strike));
            Assert.Equal(7u, Pick(LaserNeed.Expected, out _, Bot(6, SlotUse.Cap, 65f), Bot(7, SlotUse.Cap, 22f)));
            var worse = Bot(8, SlotUse.Cap, 65f);
            worse.Suitability = 0.5f;
            Assert.Equal(8u, Pick(LaserNeed.Expected, out _, Bot(6, SlotUse.Cap, 65f), worse));
        }

        [Fact]
        public void NeededOrFightingAircraftAreLeftAlone()
        {
            var busy = Bot(2, SlotUse.Cap, 20f);
            busy.Busy = true;
            var drone = Bot(3, SlotUse.NoTask, 5f);
            drone.WholeSlot = false;
            var kept = Bot(4, SlotUse.NoTask, 90f);
            kept.CanLand = false;
            foreach (LaserNeed need in new[] { LaserNeed.Expected, LaserNeed.Salvo })
            {
                Assert.Equal(0u, Pick(need, out SlotAction action, Bot(1, SlotUse.Needed, 20f), busy, drone, kept));
                Assert.Equal(SlotAction.None, action);
            }
            Assert.Equal(0u, Pick(LaserNeed.None, out _, Bot(5, SlotUse.NoTask, 20f)));
        }

        [Fact]
        public void OnlyInASalvoThePilotOfACheapOneEjects()
        {
            var compass = Bot(1, SlotUse.Cap, 21.8f);
            var revoker = Bot(2, SlotUse.NoTask, 65f);
            Assert.Equal(2u, Pick(LaserNeed.Expected, out SlotAction action, compass, revoker));
            Assert.Equal(SlotAction.Land, action);
            Assert.Equal(1u, Pick(LaserNeed.Salvo, out action, compass, revoker));
            Assert.Equal(SlotAction.Eject, action);
            Assert.Equal(2u, Pick(LaserNeed.Salvo, false, double.PositiveInfinity, out action, compass, revoker));
            Assert.Equal(SlotAction.Land, action);
            Assert.Equal(2u, Pick(LaserNeed.Salvo, true, SlotRelease.EjectCooldownSeconds - 1.0, out action, compass, revoker));
            Assert.Equal(SlotAction.Land, action);
            Assert.Equal(2u, Pick(LaserNeed.Salvo, out action, revoker));
            Assert.Equal(SlotAction.Land, action);
        }

        [Fact]
        public void NoEjectionLowOrOnTheEnemySideOrWithoutASeat()
        {
            var low = Bot(1, SlotUse.Cap, 20f);
            low.Height = SlotRelease.EjectMinHeight;
            var far = Bot(1, SlotUse.Cap, 20f);
            far.OwnSide = false;
            var unmanned = Bot(1, SlotUse.Cap, 20f);
            unmanned.HasSeat = false;
            foreach (SlotCandidate c in new[] { low, far, unmanned })
            {
                Assert.Equal(1u, Pick(LaserNeed.Salvo, out SlotAction action, c));
                Assert.Equal(SlotAction.Land, action);
            }
        }

        [Fact]
        public void OneAboveTheLimitOnlyWhileTheReleasedAircraftFliesHome()
        {
            Assert.Equal(SlotGrant.OverLimit, SlotRelease.Grant(true, true, true));
            Assert.Equal(SlotGrant.Reserved, SlotRelease.Grant(true, true, false));
            Assert.Equal(SlotGrant.None, SlotRelease.Grant(true, false, true)); // one is up or launching
            Assert.Equal(SlotGrant.None, SlotRelease.Grant(false, true, true));
        }
    }
}

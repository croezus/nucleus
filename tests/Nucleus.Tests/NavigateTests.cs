using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    public class NavigateTests
    {
        private static readonly ArbiterTuning Tuning = ArbiterTuning.Default;

        private static int Bits(params BrainMode[] modes)
        {
            int m = 0;
            foreach (BrainMode x in modes)
            {
                m |= BrainModes.Bit(x);
            }
            return m;
        }

        [Fact]
        public void EveryFightAndDefenceWinsOverNavigate_AndNavigateOverDelegate()
        {
            var a = new ModeArbiter();
            a.Reset(BrainMode.Delegate, 0.0);
            Assert.True(a.Resolve(Bits(BrainMode.Navigate), 1.0, in Tuning, out _));
            Assert.Equal(BrainMode.Navigate, a.Current);
            for (int i = 0; i < BrainModes.Count; i++)
            {
                var m = (BrainMode)i;
                if (!BrainModes.IsFighting(m))
                {
                    continue;
                }
                var b = new ModeArbiter();
                b.Reset(BrainMode.Navigate, 0.0);
                Assert.True(b.Resolve(Bits(BrainMode.Navigate, m), 0.1, in Tuning, out _));
                Assert.Equal(m, b.Current);
            }
            Assert.True(a.Resolve(0, 1.1, in Tuning, out _)); // nothing to fly to: vanilla has it at once
            Assert.Equal(BrainMode.Delegate, a.Current);
        }

        [Fact]
        public void NamesCoverEveryMode()
        {
            Assert.Equal("navigate", BrainModes.Name(BrainMode.Navigate));
            Assert.Equal("delegate", BrainModes.Name(BrainMode.Delegate));
            Assert.Equal((int)BrainMode.Delegate + 1, BrainModes.Count);
            Assert.NotNull(BrainModes.DisplayName(BrainMode.Navigate));
            Assert.Null(BrainModes.DisplayName(BrainMode.Delegate));
        }

        [Fact]
        public void ShortDogfightDropoutIsHeldAgainstNavigateToo()
        {
            var a = new ModeArbiter();
            a.Reset(BrainMode.Wvr, 0.0);
            a.Resolve(Bits(BrainMode.Wvr), 5.0, in Tuning, out _);
            Assert.False(a.Resolve(Bits(BrainMode.Navigate), 5.5, in Tuning, out _, holdDogfight: true));
            Assert.True(a.Resolve(Bits(BrainMode.Navigate), 6.5, in Tuning, out _, holdDogfight: true));
        }

        [Fact]
        public void HandOverHasHysteresisAndLeavesRoomForBombAndGunRuns()
        {
            float d = NavigatePolicy.HandOverDistance(20000f, false, false, 1000f);
            Assert.Equal(26000f, d, 0);
            Assert.True(NavigatePolicy.FliesToTarget(27000f, d, false));
            Assert.False(NavigatePolicy.FliesToTarget(25000f, d, false));
            Assert.False(NavigatePolicy.FliesToTarget(27000f, d, true));
            Assert.True(NavigatePolicy.FliesToTarget(31000f, d, true));
            Assert.True(NavigatePolicy.HandOverDistance(4000f, true, false, 5000f) > 5000f * 2f + 5000f);
            Assert.True(NavigatePolicy.HandOverDistance(3000f, false, true, 500f) > 2f * 3000f);
        }

        [Fact]
        public void AwacsTurnsBackBeforeTheLeash()
        {
            Assert.False(NavigatePolicy.ReturnToStation(11000f, 15000f, false));
            Assert.True(NavigatePolicy.ReturnToStation(12500f, 15000f, false));
            Assert.True(NavigatePolicy.ReturnToStation(10000f, 15000f, true));
            Assert.False(NavigatePolicy.ReturnToStation(8000f, 15000f, true));
        }

        [Theory]
        [InlineData(91f, 69f)]
        [InlineData(150f, 80f)]
        [InlineData(650f, 120f)]
        [InlineData(1400f, 190f)]
        public void StationClimbAfterTakeoffIsShallow(float radarAlt, float speed)
        {
            // EW-25 Medusa: corner 130 m/s, 6 G, station at 7620 m (run 20261222_153722: 83 deg commanded, stall).
            float hold = NavigatePolicy.ClimbHold(7620f, radarAlt, speed, 130f, 6f);
            // Vanilla's waypoint lies on the ground ahead plus the hold altitude.
            double deg = System.Math.Atan((hold - radarAlt) / (System.Math.Max(speed, 100f) * 9f)) * 180.0 / System.Math.PI;
            Assert.InRange(deg, 4.9, 15.1);
        }

        [Fact]
        public void ClimbLimitLeavesLowHeightsAndDescentsAlone()
        {
            Assert.Equal(60f, NavigatePolicy.ClimbHold(60f, 50f, 250f, 180f, 9f));
            Assert.Equal(500f, NavigatePolicy.ClimbHold(500f, 3000f, 250f, 180f, 9f));
            var self = new Vec3(0f, 3000f, 0f);
            var below = new Vec3(5000f, 1000f, 0f);
            Assert.Equal(1000f, NavigatePolicy.ClimbPoint(self, below, 250f, 180f).Y);
            Vec3 steep = NavigatePolicy.ClimbPoint(self, new Vec3(1000f, 8000f, 0f), 250f, 180f);
            Assert.InRange(steep.Y, 3260f, 3275f);
            Assert.Equal(1000f, steep.X);
        }

        [Fact]
        public void LateForPushOnlyWhileThePushIsAhead()
        {
            Assert.True(NavigatePolicy.LateForPush(30000f, 200f, 100.0));
            Assert.False(NavigatePolicy.LateForPush(30000f, 200f, 200.0));
            Assert.False(NavigatePolicy.LateForPush(30000f, 200f, -5.0));
        }
    }
}

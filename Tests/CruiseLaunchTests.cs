using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>ST2: a short climb before cruise missiles are released.</summary>
    public class CruiseLaunchTests
    {
        private static bool Ask(ref CruiseLaunch c, float now, float agl, float climb = 0f, float speed = 130f, float off = 5f, float ahead = float.NaN)
            => c.Ready(now, agl, float.IsNaN(ahead) ? agl : ahead, climb, speed, off);

        [Theory]
        // Launches of 2026-12-26 / 29 whose missile hit the ground: height, climb rate, speed of the carrier.
        [InlineData(130f, -2f, 106f)]
        [InlineData(96f, 5f, 155f)]
        [InlineData(155f, -3f, 116f)]
        [InlineData(278f, -40f, 149f)]
        [InlineData(218f, -10f, 163f)]
        [InlineData(152f, 6f, 104f)]
        public void Launches_that_fell_are_held_and_start_a_climb(float agl, float climb, float speed)
        {
            var c = new CruiseLaunch();
            Assert.False(Ask(ref c, 100f, agl, climb, speed));
            Assert.InRange(c.Hold(100f), 200f, 300f);
        }

        [Fact]
        public void Climb_volley_and_back_down()
        {
            var c = new CruiseLaunch();
            float agl = 110f, t = 50f;
            while (!Ask(ref c, t, agl, 12f))
            {
                Assert.Equal(CruiseLaunch.ClimbMeters, c.Hold(t));
                t += 0.5f;
                agl += 6f;
                Assert.True(t < 65f, "no release");
            }
            Assert.InRange(agl, 200f, 210f);
            for (int i = 0; i < 40; i++) // a volley longer than the give-up time
            {
                t += 2.5f;
                Assert.True(Ask(ref c, t, 250f));
                Assert.True(c.Hold(t + 2f) > 0f);
            }
            Assert.Equal(0f, c.Hold(t + 5f));
        }

        [Fact]
        public void Fast_or_high_carriers_fire_without_a_climb()
        {
            var c = new CruiseLaunch();
            Assert.True(Ask(ref c, 10f, 90f, 0f, 240f));
            Assert.True(Ask(ref c, 11f, 600f, -10f, 130f));
            Assert.Equal(0f, c.Hold(11f));
        }

        [Fact]
        public void Reaching_the_speed_during_the_climb_does_not_release_low()
        {
            var c = new CruiseLaunch();
            Assert.False(Ask(ref c, 10f, 110f, 5f, 175f));
            Assert.False(Ask(ref c, 11f, 120f, 5f, 185f));
        }

        [Fact]
        public void Height_reached_is_kept_for_the_volley_also_without_a_climb()
        {
            var c = new CruiseLaunch();
            Assert.True(Ask(ref c, 10f, 230f));
            Assert.Equal(CruiseLaunch.ClimbMeters, c.Hold(12f));
        }

        [Fact]
        public void Turn_to_the_target_is_flown_low()
        {
            var c = new CruiseLaunch();
            Assert.False(Ask(ref c, 10f, 110f, off: 90f));
            Assert.Equal(0f, c.Hold(10f));
            Assert.False(Ask(ref c, 11f, 110f, off: 30f));
            Assert.True(c.Hold(11f) > 0f);
        }

        [Fact]
        public void Rising_ground_ahead_asks_for_more_height()
        {
            var c = new CruiseLaunch();
            Assert.False(Ask(ref c, 10f, 220f, ahead: 100f));
            Assert.Equal(CruiseLaunch.MaxClimbMeters, c.Hold(10f));
        }

        [Fact]
        public void A_climb_that_leads_nowhere_ends_and_is_tried_again()
        {
            var c = new CruiseLaunch();
            float t = 0f;
            for (; t <= 41f; t += 1f)
            {
                Assert.False(Ask(ref c, t, 120f));
            }
            Assert.Equal(0f, c.Hold(t));
            Assert.False(Ask(ref c, t + 20f, 120f));
            Assert.Equal(0f, c.Hold(t + 20f));
            Assert.False(Ask(ref c, t + 31f, 120f));
            Assert.True(c.Hold(t + 31f) > 0f);
        }
    }
}

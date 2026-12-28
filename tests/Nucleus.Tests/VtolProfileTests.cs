using Nucleus.Pure.Logistics;
using Xunit;

namespace Nucleus.Tests
{
    public class VtolProfileTests
    {
        private const float Wing = 100f;

        [Fact]
        public void SlowsDownEnoughToHover()
        {
            Assert.InRange(VtolProfile.ApproachSpeed(8000f), 110f, 150f);
            Assert.True(VtolProfile.ApproachSpeed(VtolProfile.HoverMeters) < VtolProfile.MaxHoverEntrySpeed);
            // The braking the profile asks for stays small enough for the drag of the aircraft.
            for (float d = 200f; d < 8000f; d += 200f)
            {
                float v = VtolProfile.ApproachSpeed(d);
                float before = VtolProfile.ApproachSpeed(d + 10f);
                Assert.InRange((before * before - v * v) / 20f, 0f, 2.5f);
            }
        }

        [Fact]
        public void ThrottleClosesOnlyWhileTheWingCarries()
        {
            Assert.Equal(0f, VtolProfile.ApproachThrottle(200f, 130f, Wing, 0f));
            Assert.True(VtolProfile.ApproachThrottle(50f, 30f, Wing, 20f) >= 0.6f);
            Assert.True(VtolProfile.ApproachThrottle(40f, 40f, Wing, -10f) > VtolProfile.ApproachThrottle(40f, 40f, Wing, 10f));
        }

        [Fact]
        public void NozzlesGoDownWhenTooFastOrSlowerThanTheWingNeeds()
        {
            Assert.Equal(90f, VtolProfile.ApproachNozzle(130f, 100f, Wing));
            Assert.True(VtolProfile.ApproachNozzle(50f, 50f, Wing) > VtolProfile.ApproachNozzle(110f, 110f, Wing));
        }

        /// <summary>
        /// The approach of a Vagrant that was given up at the point (NUC_FieldRearm, 2026-12-26): 100 m/s with 3400 m to go. With the nozzles
        /// straight down it lost about 1 m/s² all the way and came in at 64 m/s.
        /// </summary>
        [Fact]
        public void AFastJetIsSlowEnoughAtThePoint()
        {
            const float step = 0.1f;
            const float drag = 0.9f;      // m/s², measured on that approach
            const float thrust = 1.28f * 9.81f; // lift / weight of the trace
            float v = 100f;
            for (float left = 3400f; left > VtolProfile.HoverMeters; left -= v * step)
            {
                float wanted = VtolProfile.ApproachSpeed(left);
                double angle = VtolProfile.ApproachNozzle(v, wanted, Wing) * System.Math.PI / 180.0;
                float throttle = VtolProfile.ApproachThrottle(v, wanted, Wing, 0f);
                v += (thrust * throttle * (float)System.Math.Cos(angle) - drag) * step;
            }
            Assert.InRange(v, 20f, VtolProfile.MaxHoverEntrySpeed - 10f);
        }

        [Fact]
        public void NozzlesBrakePastStraightDownOnlyBelowTheWingSpeed()
        {
            Assert.Equal(110f, VtolProfile.ApproachNozzle(70f, 40f, Wing));
            Assert.Equal(90f, VtolProfile.ApproachNozzle(110f, 40f, Wing));
        }

        [Fact]
        public void NozzlesTurnBackWithSpeedAndDownAgainInASink()
        {
            Assert.Equal(80f, VtolProfile.ClimbNozzle(0f, Wing, 1f), 3);
            float last = 90f;
            for (float v = 0f; v <= Wing; v += 5f)
            {
                float a = VtolProfile.ClimbNozzle(v, Wing, 1f);
                Assert.True(a <= last);
                last = a;
            }
            Assert.Equal(0f, last, 3);
            Assert.True(VtolProfile.ClimbNozzle(50f, Wing, -4f) > VtolProfile.ClimbNozzle(50f, Wing, 0f) + 20f);
        }

        [Fact]
        public void FanAddsToTheNozzle()
        {
            Assert.Equal(150f, VtolProfile.BalancedLift(100f, 2f, 4f), 3);
            Assert.Equal(0f, VtolProfile.BalancedLift(100f, 2f, 0f));
            Assert.Equal(0f, VtolProfile.BalancedLift(100f, -1f, 3f));
        }

        [Fact]
        public void GlideEndsAtHoverHeight()
        {
            Assert.Equal(VtolProfile.HoverHeight, VtolProfile.ApproachHeight(100f));
            Assert.InRange(VtolProfile.ApproachHeight(8000f), 200f, 300f);
        }
    }
}

using Nucleus.Pure.Airfield;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Tracker #74 (GA1): Hammerhead #2586 flew 203 km away in an aborted landing, at 156 m/s with a corner speed of 160.</summary>
    public class GoAroundTests
    {
        private const float TakeoffSpeed = 70f;

        /// <summary>Time of the first exit, polled every 2 s as the game does; NaN when there is none in 20 minutes.</summary>
        private static double ExitTime(GoAround g, float radarAlt, float speed, double start = 0)
        {
            for (double t = start; t < start + 1200; t += 2)
            {
                if (g.Update(t, true, radarAlt, speed, TakeoffSpeed))
                {
                    return t - start;
                }
            }
            return double.NaN;
        }

        [Fact]
        public void LeavesBelowCornerSpeed()
        {
            Assert.Equal(20.0, ExitTime(new GoAround(), 200f, 156.3f));
        }

        [Fact]
        public void SlowAircraftGetsLongerButNotForever()
        {
            Assert.Equal(60.0, ExitTime(new GoAround(), 200f, 60f));
        }

        [Fact]
        public void NotNearTheGround()
        {
            Assert.True(double.IsNaN(ExitTime(new GoAround(), 10f, 156.3f)));
        }

        [Fact]
        public void AnotherModeRestartsTheClock()
        {
            var g = new GoAround();
            Assert.False(g.Update(0, true, 200f, 156f, TakeoffSpeed));
            Assert.False(g.Update(18, true, 200f, 156f, TakeoffSpeed));
            Assert.False(g.Update(20, false, 200f, 156f, TakeoffSpeed));
            Assert.Equal(20.0, ExitTime(g, 200f, 156f, 22));
        }
    }
}

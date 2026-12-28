using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>V60: a bot leaves an aircraft that does not obey, not one that lost some parts.</summary>
    public sealed class EjectWatchTests
    {
        private static bool LostAfter(float seconds, float alpha, float rate, bool damaged, float speed = 150f, float height = 3000f, bool excused = false)
        {
            var w = new EjectWatch();
            float now = 10f;
            for (; now < 10f + seconds; now += 0.02f)
            {
                w.Step(now, alpha, rate, speed, excused);
            }
            return w.Lost(now, damaged, height, 50f);
        }

        [Fact]
        public void AnAircraftThatFliesIsKept()
        {
            Assert.False(LostAfter(60f, 12f, 0.6f, true)); // damaged, but it obeys
            Assert.False(LostAfter(2f, 10f, 4f, true)); // a hard roll
            Assert.False(LostAfter(60f, 90f, 0.2f, true, speed: 10f)); // hovering down
            Assert.False(LostAfter(20f, 160f, 1f, true, excused: true)); // V59
        }

        [Fact]
        public void ATumblingOneIsLeft()
        {
            Assert.False(LostAfter(5f, 20f, 4f, true));
            Assert.True(LostAfter(7f, 20f, 4f, true));
            Assert.True(LostAfter(7f, -80f, 0.5f, true));
            Assert.False(LostAfter(7f, 80f, 0.5f, false)); // whole: it has time to recover (V14)
            Assert.True(LostAfter(13f, 80f, 0.5f, false));
            Assert.True(LostAfter(4f, 20f, 4f, true, height: 300f));
        }

        [Fact]
        public void ComingOutOfItStartsAnew()
        {
            var w = new EjectWatch();
            float now = 0f;
            for (; now < 5f; now += 0.02f)
            {
                w.Step(now, 70f, 1f, 120f, false);
            }
            for (; now < 6.5f; now += 0.02f)
            {
                w.Step(now, 15f, 0.5f, 120f, false);
            }
            for (; now < 11f; now += 0.02f)
            {
                w.Step(now, 70f, 1f, 120f, false);
            }
            Assert.False(w.Lost(now, true, 3000f, 50f));
            Assert.False(w.Lost(now + 5f, true, 3000f, 50f)); // not fed any more
        }

        [Fact]
        public void AMomentOfCalmInASpinDoesNot()
        {
            var w = new EjectWatch();
            float now = 0f;
            for (; now < 8f; now += 0.02f)
            {
                bool calm = now % 2f > 1.5f;
                w.Step(now, calm ? 10f : 70f, 1f, 120f, false);
            }
            Assert.True(w.Lost(now, true, 3000f, 50f));
        }
    }
}

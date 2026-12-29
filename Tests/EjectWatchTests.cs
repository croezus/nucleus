using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>V60: a bot leaves a lost aircraft near the ground, not one that lost some parts, rocks its wings or still glides.</summary>
    public sealed class EjectWatchTests
    {
        private const float High = 3000f, Low = 90f;

        private static bool Leaves(float seconds, float alpha, Func<float, float> roll, bool damaged, float height, bool engines = false,
            float sink = 30f, float speed = 150f, bool excused = false, bool attack = false)
        {
            var w = new EjectWatch();
            float now = 10f;
            for (; now < 10f + seconds; now += 0.02f)
            {
                w.Step(now, alpha, 0f, 0f, roll(now), speed, excused);
            }
            return w.Leave(now, engines, damaged, height, sink, attack);
        }

        private static float Still(float t) => 0f;
        private static float Rocking(float t) => 3f * (float)Math.Cos(5.0 * t); // ±35 deg
        private static float Spin(float t) => 4f;

        [Fact]
        public void ARockingWingIsNoTumble()
        {
            Assert.False(Leaves(60f, 2f, Rocking, true, Low));
            Assert.False(Leaves(60f, 2f, Rocking, true, High, sink: 450f));
        }

        [Fact]
        public void AHardRollIsNoTumble()
        {
            Assert.False(Leaves(2f, 10f, Spin, true, Low));
        }

        [Fact]
        public void ADamagedOneThatFliesIsKept()
        {
            Assert.False(Leaves(60f, 12f, Still, true, Low));
            Assert.False(Leaves(60f, 90f, Still, true, Low, speed: 10f)); // hovering down
            Assert.False(Leaves(20f, 160f, Spin, true, Low, excused: true)); // V59
            Assert.False(Leaves(20f, 5f, Still, true, Low, engines: true, excused: true)); // gear down: it lands
        }

        [Fact]
        public void OneOutOfControlIsLeftNearTheGround()
        {
            Assert.False(Leaves(20f, 5f, Spin, true, High));
            Assert.False(Leaves(20f, 80f, Still, true, High));
            Assert.True(Leaves(20f, 5f, Spin, true, Low));
            Assert.True(Leaves(4f, -80f, Still, true, Low));
            Assert.True(Leaves(4f, 80f, Still, true, 350f, sink: 200f)); // under 2 s
            Assert.False(Leaves(2f, 80f, Still, true, Low));
            Assert.False(Leaves(20f, 80f, Still, false, Low)); // whole
        }

        [Fact]
        public void WithoutEnginesItGlidesToTheGround()
        {
            Assert.False(Leaves(20f, 5f, Still, true, High, engines: true));
            Assert.False(Leaves(20f, 5f, Still, true, 350f, engines: true, sink: 200f)); // it may still pull out
            Assert.False(Leaves(20f, 5f, Still, true, Low, engines: true, sink: -5f)); // climbing
            Assert.True(Leaves(20f, 5f, Still, true, Low, engines: true));
        }

        [Fact]
        public void AnAttackDiveGoesOnWhileTheAircraftObeys()
        {
            Assert.False(Leaves(20f, 5f, Still, true, Low, engines: true, attack: true));
            Assert.True(Leaves(20f, 80f, Still, true, Low, engines: true, attack: true));
        }

        [Fact]
        public void ComingOutOfItStartsAnew()
        {
            var w = new EjectWatch();
            float now = 0f;
            for (; now < 5f; now += 0.02f)
            {
                w.Step(now, 70f, 0f, 0f, 0f, 120f, false);
            }
            Assert.True(w.Leave(now, false, true, Low, 30f, false));
            for (; now < 6.5f; now += 0.02f)
            {
                w.Step(now, 15f, 0f, 0f, 0f, 120f, false);
            }
            for (; now < 9f; now += 0.02f)
            {
                w.Step(now, 70f, 0f, 0f, 0f, 120f, false);
            }
            Assert.False(w.Leave(now, false, true, Low, 30f, false));
            Assert.False(w.Leave(now + 5f, false, true, Low, 30f, false)); // not fed any more
        }

        [Fact]
        public void AMomentOfCalmInASpinDoesNot()
        {
            var w = new EjectWatch();
            float now = 0f;
            for (; now < 8f; now += 0.02f)
            {
                bool calm = now % 2f > 1.5f;
                w.Step(now, calm ? 10f : 70f, 0f, 0f, 0f, 120f, false);
            }
            Assert.True(w.Leave(now, false, true, Low, 30f, false));
        }
    }
}

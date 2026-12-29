using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>GL1 (tracker #132): bots lose consciousness as a player does, and good pilots avoid it.</summary>
    public sealed class GlocTests
    {
        private const float Dt = 0.02f;

        /// <summary>Seconds until he is out at a constant g; NaN = not within a minute.</summary>
        private static float OutAfter(float g)
        {
            var m = new GlocModel();
            for (float t = 0f; t < 60f; t += Dt)
            {
                if (m.Step(g, Dt))
                {
                    return t;
                }
            }
            return float.NaN;
        }

        /// <summary>Times out in a minute of full stick; the g follows the stick with a lag of 0.5 s.</summary>
        private static int Faints(float skill, float gLimit)
        {
            var m = new GlocModel();
            float g = 1f;
            int n = 0;
            for (float t = 0f; t < 60f; t += Dt)
            {
                float stick = m.Conscious ? GlocGuard.Stick(-1f, GlocGuard.PitchCap(m.BloodPressure, skill, gLimit)) : 0f;
                g += (-stick * gLimit - g) * Dt / 0.5f;
                n += m.Step(g, Dt) ? 1 : 0;
            }
            return n;
        }

        [Theory]
        [InlineData(1f, 1f)]
        [InlineData(GlocModel.BlackoutLevel, 0.5f)]
        [InlineData(GlocModel.OutLevel, 0f)]
        [InlineData(0f, 0f)]
        public void ReserveRunsFromRestedToOut(float blood, float reserve) => Assert.Equal(reserve, GlocView.Reserve(blood), 3);

        [Fact]
        public void PilotNotSteppedForLongIsShownRested()
        {
            Assert.Equal(0.5f, GlocView.Reserve(GlocModel.BlackoutLevel, GlocView.RestedSeconds - 1f), 3);
            Assert.Equal(1f, GlocView.Reserve(GlocModel.BlackoutLevel, GlocView.RestedSeconds + 1f));
        }

        [Fact]
        public void OutAsLongAsAPlayerWouldLast()
        {
            Assert.InRange(OutAfter(8.5f), 12f, 15f);
            Assert.InRange(OutAfter(-8.5f), 12f, 15f);
            Assert.True(float.IsNaN(OutAfter(6.5f)));
        }

        [Fact]
        public void WakesAfterTheGivenTimeAtTheVanillaLevel()
        {
            var m = new GlocModel();
            while (!m.Step(9f, Dt))
            {
            }
            m.Faint(4f);
            float stamina = m.Stamina;
            float t = 0f;
            while (!m.Conscious)
            {
                m.Step(1f, Dt);
                t += Dt;
            }
            Assert.InRange(t, 3.9f, 4.1f);
            Assert.Equal(GlocModel.OutLevel, m.BloodPressure);
            Assert.Equal(stamina, m.Stamina);
            Assert.False(m.Step(1f, Dt));
            Assert.True(m.Conscious);
        }

        [Fact]
        public void SwitchedOffNobodyFaints()
        {
            var m = new GlocModel();
            for (int i = 0; i < 3000; i++)
            {
                Assert.False(m.Step(9f, Dt, canFaint: false));
            }
            Assert.True(m.Conscious);
        }

        [Theory]
        [InlineData(9f)]
        [InlineData(11f)]
        public void GoodPilotsEaseWeakOnesPassOut(float gLimit)
        {
            Assert.Equal(0, Faints(4f, gLimit));
            Assert.Equal(0, Faints(3.5f, gLimit));
            Assert.Equal(0, Faints(3f, gLimit));
            Assert.True(Faints(1f, gLimit) > 0);
            Assert.True(Faints(0f, gLimit) > 0);
        }

        [Fact]
        public void CapOnlyWithNarrowSightAndForBothSigns()
        {
            Assert.Equal(1f, GlocGuard.PitchCap(0.7f, 4f, 9f));
            Assert.Equal(1f, GlocGuard.PitchCap(0.2f, 4f, 6f));
            float cap = GlocGuard.PitchCap(0.3f, 4f, 9f);
            Assert.Equal(6.5f / 9f, cap, 3);
            Assert.Equal(-cap, GlocGuard.Stick(-1f, cap));
            Assert.Equal(cap, GlocGuard.Stick(1f, cap));
            Assert.Equal(0.3f, GlocGuard.Stick(0.3f, cap));
        }
    }
}

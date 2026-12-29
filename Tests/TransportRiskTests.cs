using Nucleus.Pure.Logistics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Tracker #22: how much risk a transport helicopter accepts, before launch and on the way.</summary>
    public class TransportRiskTests
    {
        private const float Far = 15000f;
        private const float Near = 6000f;

        /// <summary>One known fighter over the landing zone on the low bands: <c>PkAircraft</c> 0.3 × 0.65.</summary>
        private const float OneFighter = 0.3f * 0.65f;

        [Fact]
        public void OneKnownFighter_IsTooMuch()
        {
            float alr = TransportRisk.Alr(0.02f);
            Assert.True(OneFighter > alr);
            Assert.Equal(TransportStep.Hold, TransportRisk.Decide(0f, OneFighter, alr, Near, double.NaN));
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(0.03f)]
        [InlineData(0.10f)]
        public void BackgroundRisk_IsAccepted(float risk)
        {
            Assert.Equal(TransportStep.Continue, TransportRisk.Decide(risk, risk, TransportRisk.Alr(0.02f), Far, double.NaN));
        }

        [Fact]
        public void HigherSetting_IsKept()
        {
            Assert.Equal(0.4f, TransportRisk.Alr(0.4f), 3);
            Assert.Equal(TransportRisk.MinAlr, TransportRisk.Alr(float.NaN), 3);
        }

        [Fact]
        public void Hold_EndsOnlyWellBelowTheLimit()
        {
            float alr = 0.2f;
            Assert.Equal(TransportStep.Continue, TransportRisk.Decide(0.18f, 0.18f, alr, Far, double.NaN));
            Assert.Equal(TransportStep.Hold, TransportRisk.Decide(0.18f, 0.18f, alr, Far, 10.0));
            Assert.Equal(TransportStep.Continue, TransportRisk.Decide(0.14f, 0.14f, alr, Far, 10.0));
        }

        [Fact]
        public void LongHoldOffAirDefence_GivesUp()
        {
            Assert.Equal(TransportStep.Hold, TransportRisk.Decide(0.5f, 0.5f, 0.15f, Far, TransportRisk.GiveUpSeconds - 1.0));
            Assert.Equal(TransportStep.GiveUp, TransportRisk.Decide(0.5f, 0.5f, 0.15f, Far, TransportRisk.GiveUpSeconds));
        }

        [Fact]
        public void CloseToTheLandingZone_ItGoesOn()
        {
            Assert.Equal(TransportStep.Continue, TransportRisk.Decide(0.9f, 0.9f, 0.15f, 2900f, double.NaN));
            Assert.Equal(TransportStep.Continue, TransportRisk.Decide(0.9f, 0.9f, 0.15f, 2900f, 100.0));
        }

        /// <summary>Tracker #146: minutes away from the zone, a fighter there now says nothing about the landing.</summary>
        [Fact]
        public void FighterOverADistantZone_DoesNotStopIt()
        {
            Assert.Equal(TransportStep.Continue, TransportRisk.Decide(0.01f, OneFighter, TransportRisk.MinAlr, Far, double.NaN));
            Assert.Equal(TransportStep.Hold, TransportRisk.Decide(OneFighter, OneFighter, TransportRisk.MinAlr, Far, double.NaN));
        }

        [Fact]
        public void HoldOffAFighter_LastsWhenTheHoldingPointIsFarther()
        {
            Assert.Equal(TransportStep.Hold, TransportRisk.Decide(0f, OneFighter, TransportRisk.MinAlr, Far, 20.0));
        }

        /// <summary>A lost track stays for 30 s, then fades by 0.83 in every cycle of 15 s: the wait must be longer than that.</summary>
        [Theory]
        [InlineData(0.195f)]
        [InlineData(0.35f)]
        public void FighterThatLeft_IsWaitedOut(float risk)
        {
            for (double t = 1.0; t < 1000.0; t += 1.0)
            {
                float now = risk * (float)System.Math.Pow(0.83, System.Math.Floor(System.Math.Max(0.0, t - 30.0) / 15.0));
                TransportStep step = TransportRisk.Decide(0f, now, TransportRisk.MinAlr, Near, t);
                Assert.NotEqual(TransportStep.GiveUp, step);
                if (step == TransportStep.Continue)
                {
                    return;
                }
            }
            Assert.Fail("it never went on");
        }

        [Fact]
        public void FighterThatStays_IsNotWaitedForForever()
        {
            Assert.Equal(TransportStep.GiveUp, TransportRisk.Decide(0f, OneFighter, TransportRisk.MinAlr, Near, TransportRisk.AirGiveUpSeconds));
        }
    }
}

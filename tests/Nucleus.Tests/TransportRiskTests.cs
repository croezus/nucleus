using Nucleus.Pure.Logistics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Tracker #22: how much risk a transport helicopter accepts, before launch and on the way.</summary>
    public class TransportRiskTests
    {
        private const float Far = 12000f;

        /// <summary>One known fighter over the landing zone on the low bands: <c>PkAircraft</c> 0.3 × 0.65.</summary>
        private const float OneFighter = 0.3f * 0.65f;

        [Fact]
        public void OneKnownFighter_IsTooMuch()
        {
            float alr = TransportRisk.Alr(0.02f);
            Assert.True(OneFighter > alr);
            Assert.Equal(TransportStep.Hold, TransportRisk.Decide(OneFighter, alr, Far, 0.0));
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(0.03f)]
        [InlineData(0.10f)]
        public void BackgroundRisk_IsAccepted(float risk)
        {
            Assert.Equal(TransportStep.Continue, TransportRisk.Decide(risk, TransportRisk.Alr(0.02f), Far, double.NaN));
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
            Assert.Equal(TransportStep.Continue, TransportRisk.Decide(0.18f, alr, Far, double.NaN));
            Assert.Equal(TransportStep.Hold, TransportRisk.Decide(0.18f, alr, Far, 10.0));
            Assert.Equal(TransportStep.Continue, TransportRisk.Decide(0.14f, alr, Far, 10.0));
        }

        [Fact]
        public void LongHold_GivesUp()
        {
            Assert.Equal(TransportStep.Hold, TransportRisk.Decide(0.5f, 0.15f, Far, TransportRisk.GiveUpSeconds - 1.0));
            Assert.Equal(TransportStep.GiveUp, TransportRisk.Decide(0.5f, 0.15f, Far, TransportRisk.GiveUpSeconds));
        }

        [Fact]
        public void CloseToTheLandingZone_ItGoesOn()
        {
            Assert.Equal(TransportStep.Continue, TransportRisk.Decide(0.9f, 0.15f, 2900f, double.NaN));
            Assert.Equal(TransportStep.Continue, TransportRisk.Decide(0.9f, 0.15f, 2900f, 100.0));
        }
    }
}

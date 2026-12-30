using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class OverlayBandHoldTests
    {
        [Fact]
        public void FirstBand_IsShownAtOnce()
        {
            Assert.Equal(RiskBands.General, new OverlayBandHold().Of(1, RiskBands.General, 100.0));
        }

        [Fact]
        public void ShortExcursions_DoNotSwitch()
        {
            var hold = new OverlayBandHold();
            hold.Of(1, RiskBands.Low, 0.0);
            for (double t = 0.5; t < 20.0; t += 1.0)
            {
                Assert.Equal(RiskBands.Low, hold.Of(1, RiskBands.Mask, t));
                Assert.Equal(RiskBands.Low, hold.Of(1, RiskBands.Low, t + 0.5));
            }
        }

        [Fact]
        public void LastingBand_SwitchesAfterTheHold()
        {
            var hold = new OverlayBandHold();
            hold.Of(1, RiskBands.Low, 0.0);
            Assert.Equal(RiskBands.Low, hold.Of(1, RiskBands.Mask, 1.0));
            Assert.Equal(RiskBands.Low, hold.Of(1, RiskBands.Mask, 2.9));
            Assert.Equal(RiskBands.Mask, hold.Of(1, RiskBands.Mask, 3.0));
        }

        [Fact]
        public void AnotherCandidate_StartsTheHoldAgain()
        {
            var hold = new OverlayBandHold();
            hold.Of(1, RiskBands.Low, 0.0);
            hold.Of(1, RiskBands.Mask, 1.0);
            Assert.Equal(RiskBands.Low, hold.Of(1, RiskBands.General, 2.9));
            Assert.Equal(RiskBands.Low, hold.Of(1, RiskBands.General, 4.0));
            Assert.Equal(RiskBands.General, hold.Of(1, RiskBands.General, 4.9));
        }

        [Fact]
        public void AnotherAircraft_StaleOrReset_SwitchAtOnce()
        {
            var hold = new OverlayBandHold();
            hold.Of(1, RiskBands.Low, 0.0);
            Assert.Equal(RiskBands.General, hold.Of(2, RiskBands.General, 0.1));
            Assert.Equal(RiskBands.Nap, hold.Of(2, RiskBands.Nap, 60.0));
            hold.Reset();
            Assert.Equal(RiskBands.Mask, hold.Of(2, RiskBands.Mask, 60.1));
            Assert.Equal(RiskBands.Low, hold.Of(2, RiskBands.Low, 1.0)); // a new match: the clock starts again
        }

        [Fact]
        public void Cycle_GoesThroughAutoAndEveryBand()
        {
            bool auto = true;
            int band = 3;
            for (int i = 0; i < RiskBands.Count; i++)
            {
                OverlayBandHold.Cycle(ref auto, ref band);
                Assert.False(auto);
                Assert.Equal(i, band);
            }
            OverlayBandHold.Cycle(ref auto, ref band);
            Assert.True(auto);
        }
    }
}

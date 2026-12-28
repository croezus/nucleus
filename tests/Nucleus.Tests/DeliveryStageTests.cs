using Nucleus.Pure.Logistics;
using Xunit;

namespace Nucleus.Tests
{
    public class DeliveryStageTests
    {
        [Fact]
        public void Airdrop_GoesThroughItsStages()
        {
            var s = new DeliveryState();
            Assert.Equal(DeliveryStage.Queued, DeliveryStages.Of(in s));
            s.HasAircraft = true;
            Assert.Equal(DeliveryStage.EnRoute, DeliveryStages.Of(in s));
            s.GoingAround = true;
            Assert.Equal(DeliveryStage.GoingAround, DeliveryStages.Of(in s));
            s.GoingAround = false;
            s.FirstDropAt = 100.0;
            Assert.Equal(DeliveryStage.Dropping, DeliveryStages.Of(in s));
            s.Delivered = true;
            Assert.Equal(DeliveryStage.Delivered, DeliveryStages.Of(in s));
        }

        [Fact]
        public void Landing_UnloadsOnlyOnTheGround()
        {
            var s = new DeliveryState { HasAircraft = true, Lands = true, UnloadSince = 50.0 }; // left over from before a new order
            Assert.Equal(DeliveryStage.EnRoute, DeliveryStages.Of(in s));
            s.TaxiSince = 90.0;
            s.UnloadSince = 0.0;
            Assert.Equal(DeliveryStage.Taxiing, DeliveryStages.Of(in s));
            s.UnloadSince = 100.0;
            Assert.Equal(DeliveryStage.Unloading, DeliveryStages.Of(in s));
        }

        [Fact]
        public void Infantry_Captures()
        {
            Assert.Equal(DeliveryStage.Capturing, DeliveryStages.Of(new DeliveryState { HasAircraft = true, CaptureSince = 10.0 }));
        }
    }
}

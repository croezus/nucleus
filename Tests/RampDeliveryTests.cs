using Nucleus.Pure.Logistics;
using Xunit;

namespace Nucleus.Tests
{
    public class RampDeliveryTests
    {
        private static RampInput Landed()
        {
            return new RampInput { CargoLeft = 4, HasLanded = true, RunwayClearance = 10f, Speed = 8f, RampClearMeters = 35f };
        }

        [Fact]
        public void UnloadsOnlyClearOfTheRunwayAndAtRest()
        {
            RampInput s = Landed();
            Assert.Equal(RampAction.Taxi, RampDelivery.Decide(in s));
            s.RunwayClearance = 60f;
            Assert.Equal(RampAction.Hold, RampDelivery.Decide(in s));
            s.Speed = 0.2f;
            Assert.Equal(RampAction.Drop, RampDelivery.Decide(in s));
        }

        [Fact]
        public void UnloadsWhereItStandsWhenTheTaxiingEnds()
        {
            RampInput s = Landed();
            s.Speed = 0f;
            s.TaxiEnds = true;
            Assert.Equal(RampAction.Drop, RampDelivery.Decide(in s));
            s.TaxiEnds = false;
            s.TaxiSeconds = 95.0;
            Assert.Equal(RampAction.Drop, RampDelivery.Decide(in s));
            s.CargoLeft = 0;
            Assert.Equal(RampAction.Taxi, RampDelivery.Decide(in s));
        }

        [Fact]
        public void StrandedOnTheRunwayItUnloadsAtOnce()
        {
            RampInput s = Landed();
            s.Stranded = true;
            Assert.Equal(RampAction.Hold, RampDelivery.Decide(in s));
            s.Speed = 0.2f;
            Assert.Equal(RampAction.Drop, RampDelivery.Decide(in s));
            s.Started = true;
            s.SinceDrop = 6.0; // a container: it cannot roll on
            Assert.Equal(RampAction.Drop, RampDelivery.Decide(in s));
            s.CargoLeft = 0;
            Assert.Equal(RampAction.Done, RampDelivery.Decide(in s));
        }

        [Fact]
        public void AtItsOwnAirbaseItLeavesTheHangarFirst()
        {
            RampInput s = Landed();
            s.HasLanded = false;
            s.RunwayClearance = 200f;
            s.Speed = 0f;
            s.Travelled = 20f;
            s.TaxiEnds = true;
            Assert.Equal(RampAction.Taxi, RampDelivery.Decide(in s));
            s.Travelled = 90f;
            Assert.Equal(RampAction.Drop, RampDelivery.Decide(in s));
        }

        [Fact]
        public void WaitsForTheVehicleOnTheRamp()
        {
            RampInput s = Landed();
            s.Started = true;
            s.Speed = 0f;
            s.LastDrivesAway = true;
            s.LastDistance = 15f;
            s.SinceDrop = 8.0;
            Assert.Equal(RampAction.Hold, RampDelivery.Decide(in s));
            s.LastDistance = 40f;
            Assert.Equal(RampAction.Drop, RampDelivery.Decide(in s));
            s.LastDistance = 15f;
            s.SinceDrop = 21.0;
            Assert.Equal(RampAction.Drop, RampDelivery.Decide(in s));
            s.CargoLeft = 0;
            Assert.Equal(RampAction.Done, RampDelivery.Decide(in s));
        }

        [Fact]
        public void RollsOnAfterAContainer()
        {
            RampInput s = Landed();
            s.Started = true;
            s.Speed = 0f;
            s.SinceDrop = 6.0;
            Assert.Equal(RampAction.Taxi, RampDelivery.Decide(in s));
            s.Rolled = 32f;
            s.Speed = 5f;
            Assert.Equal(RampAction.Hold, RampDelivery.Decide(in s));
            s.Speed = 0f;
            Assert.Equal(RampAction.Drop, RampDelivery.Decide(in s));
            s.CargoLeft = 0;
            Assert.Equal(RampAction.Done, RampDelivery.Decide(in s));
        }

        [Fact]
        public void TheNextVehicleFollowsOnceTheRampIsClear()
        {
            RampInput s = Landed();
            s.Started = true;
            s.Speed = 0f;
            s.LastDrivesAway = true;
            s.RampClearMeters = RampDelivery.ClearMeters(12f, 8f, 8f);
            s.SinceDrop = 1.5;
            s.LastDistance = 40f;
            Assert.Equal(RampAction.Hold, RampDelivery.Decide(in s));
            s.SinceDrop = 3.0;
            Assert.Equal(RampAction.Drop, RampDelivery.Decide(in s));
            s.LastDistance = 20f;
            Assert.Equal(RampAction.Hold, RampDelivery.Decide(in s));
            s.SinceDrop = 11.0; // stuck behind the ramp
            Assert.Equal(RampAction.Drop, RampDelivery.Decide(in s));
        }

        [Fact]
        public void LongVehiclesNeedMoreRoomBehindTheRamp()
        {
            Assert.Equal(28f, RampDelivery.ClearMeters(12f, 8f, 8f));
            Assert.Equal(34f, RampDelivery.ClearMeters(12f, 14f, 14f));
        }

        [Theory]
        [InlineData(30f, 4.0, false)]
        [InlineData(46f, 4.0, true)]
        [InlineData(30f, 8.0, true)]
        public void AVehicleDrivesOffAfterThePushOrInTime(float distance, double seconds, bool drives)
        {
            Assert.Equal(drives, RampDelivery.DrivesOff(distance, 38f, seconds));
        }

        [Fact]
        public void AContainerKeepsItsTimes()
        {
            RampInput s = Landed();
            s.Started = true;
            s.Speed = 0f;
            s.SinceDrop = 4.0;
            Assert.Equal(RampAction.Hold, RampDelivery.Decide(in s));
            s.SinceDrop = 15.0;
            Assert.Equal(RampAction.Taxi, RampDelivery.Decide(in s));
        }

        [Fact]
        public void NeverBlocksTheTaxiwayForever()
        {
            RampInput s = Landed();
            s.Started = true;
            s.SinceStart = 181.0;
            Assert.Equal(RampAction.Done, RampDelivery.Decide(in s));
        }

        [Fact]
        public void RequiredRunway_LowersTheVanillaLimitOnly()
        {
            Assert.Equal(799f, RampDelivery.RequiredRunway(900f, 800f)); // vanilla asks for "longer than"
            Assert.Equal(899f, RampDelivery.RequiredRunway(900f, 900f));
            Assert.Equal(600f, RampDelivery.RequiredRunway(600f, 800f));
        }
    }
}

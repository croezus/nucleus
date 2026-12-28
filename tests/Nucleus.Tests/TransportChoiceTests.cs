using Nucleus.Pure.Logistics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Tracker #134: a transport plane leaves a delivery to helicopters that bring the same sooner.</summary>
    public class TransportChoiceTests
    {
        [Fact]
        public void HelicoptersNextDoor_BeatAPlaneFromFarAway()
        {
            // Helibase J3 of the ticket: Mercator from 77 km, Tarantulas 12 km away, two flights for the same load.
            Assert.Equal(HeloAnswer.Better, TransportChoice.Judge(77000f, 4.2f, 12000f, 3f, out int flights));
            Assert.Equal(2, flights);
        }

        [Fact]
        public void FarHelicopter_IsSlower()
        {
            Assert.Equal(HeloAnswer.Slower, TransportChoice.Judge(40000f, 2f, 45000f, 2f, out _));
        }

        [Fact]
        public void ThreeFlights_AreTooMany()
        {
            Assert.Equal(HeloAnswer.Flights, TransportChoice.Judge(77000f, 4.2f, 12000f, 1.5f, out int flights));
            Assert.Equal(3, flights);
        }

        [Fact]
        public void HelicopterThatCarriesNothingUseful_IsNoChoice()
        {
            Assert.Equal(HeloAnswer.Cargo, TransportChoice.Judge(77000f, 2f, 12000f, 0f, out _));
        }

        [Fact]
        public void EqualLoads_NeedOneFlight()
        {
            TransportChoice.Judge(77000f, 1.8f, 12000f, 1.8f, out int flights);
            Assert.Equal(1, flights);
        }

        [Fact]
        public void PlaneWaitsTwoMinutes_ThenFlies()
        {
            var waits = new PlaneWaits();
            Assert.True(waits.Wait("A", "rep_J3", 100.0, out bool first));
            Assert.True(first);
            for (double t = 105.0; t < 220.0; t += 5.0)
            {
                Assert.True(waits.Wait("A", "rep_J3", t, out first));
                Assert.False(first);
            }
            Assert.False(waits.Wait("A", "rep_J3", 220.0, out _));
            Assert.True(waits.Wait("B", "rep_J3", 220.0, out _));
        }

        [Fact]
        public void ServedOrForgottenNeed_StartsANewWait()
        {
            var waits = new PlaneWaits();
            waits.Wait("A", "rep_J3", 0.0, out _);
            waits.Served("A", "rep_J3");
            Assert.True(waits.Wait("A", "rep_J3", 130.0, out bool first));
            Assert.True(first);
            // Nobody asked for a long time: this is another need at the same airbase.
            Assert.True(waits.Wait("A", "rep_J3", 900.0, out first));
            Assert.True(first);
        }
    }
}

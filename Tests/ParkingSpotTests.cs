using System;
using Nucleus.Pure.Airfield;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>TX10: artillery does not fire from a taxiway.</summary>
    public class ParkingSpotTests
    {
        /// <summary>The taxiway of Airbase2 as the drones of 20261226_175909 drove it, and the runway from its start.</summary>
        private static ParkingSpot Airbase2()
        {
            var spot = new ParkingSpot();
            spot.Add(P(-37698, 18692), P(-37601, 18727), 0f);
            spot.Add(P(-37601, 18727), P(-37561, 18735), 0f);
            spot.Add(P(-37561, 18735), P(-37538, 18729), 0f);
            spot.Add(P(-37538, 18729), P(-37518, 18697), 0f);
            spot.Add(P(-37518, 18697), P(-37522, 18668), 0f);
            spot.Add(P(-37522, 18668), P(-38500, 16570), 15f);
            return spot;
        }

        private static TaxiPoint P(float x, float z) => new TaxiPoint(x, 338f, z);

        [Fact]
        public void The_place_of_the_truck_is_on_the_taxiway()
        {
            Assert.False(Airbase2().IsClear(-37546f, 18727f));
        }

        [Fact]
        public void It_finds_a_clear_place_nearby()
        {
            ParkingSpot spot = Airbase2();
            Assert.True(spot.TryFind(-37546f, 18727f, (x, z) => true, out float sx, out float sz));
            Assert.True(spot.IsClear(sx, sz));
            Assert.InRange(Math.Sqrt((sx + 37546) * (sx + 37546) + (sz - 18727) * (sz - 18727)), 30, 100);
        }

        [Fact]
        public void It_takes_only_usable_ground()
        {
            Assert.True(Airbase2().TryFind(-37546f, 18727f, (x, z) => z < 18700f, out _, out float sz));
            Assert.True(sz < 18700f);
        }

        [Fact]
        public void Without_usable_ground_there_is_no_place()
        {
            Assert.False(Airbase2().TryFind(-37546f, 18727f, (x, z) => false, out _, out _));
        }

        [Fact]
        public void The_runway_counts_with_its_width()
        {
            var spot = new ParkingSpot();
            spot.Add(P(0, 0), P(0, 1000), 15f);
            Assert.False(spot.IsClear(45f, 500f));
            Assert.True(spot.IsClear(55f, 500f));
            Assert.True(spot.IsClear(0f, 1100f));
        }

        /// <summary>
        /// tracker #158: the director sent an LCV25 AA (#1652) to (-37871, 18686). Two planes gave up on that taxiway, at (-37876, 18688) in this
        /// match and at (-37860, 18700) in that of tracker #148: the line between them stands for the taxiway.
        /// </summary>
        [Fact]
        public void Air_defence_does_not_stand_where_planes_got_stuck()
        {
            var spot = new ParkingSpot();
            spot.Add(P(-37876, 18688), P(-37860, 18700), 0f);
            Assert.False(spot.IsClear(-37871f, 18686f));
            Assert.True(spot.TryFind(-37871f, 18686f, (x, z) => true, out float sx, out float sz));
            Assert.True(spot.IsClear(sx, sz));
        }

        [Fact]
        public void Far_from_every_taxiway_it_stays()
        {
            Assert.True(Airbase2().IsClear(-37566f, 18870f));
            Assert.True(new ParkingSpot().IsClear(0f, 0f));
        }
    }
}

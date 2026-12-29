using Nucleus.Pure.Airfield;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>TX9: the first in line gets the runway, and those behind it wait instead of going back to the hangar.</summary>
    public class TakeoffTurnTests
    {
        private const float Limit = 45f;

        /// <summary>Permafrost 20261226_175909, Airbase2: #1411 queued at 1259, #1129 landed 1285-1315, evicted at 1304.45.</summary>
        [Fact]
        public void A_head_that_waits_for_a_landing_keeps_its_place()
        {
            var wait = new HeadWait();
            for (double t = 1259; t <= 1317; t++)
            {
                bool moving = t < 1280;
                bool landing = t >= 1285;
                Assert.False(wait.Evict(1411, moving, landing, t, Limit), "t=" + t);
            }
            // The runway is free again: the clock starts now, not at 1259.
            Assert.False(wait.Evict(1411, false, false, 1318, Limit));
            Assert.False(wait.Evict(1411, false, false, 1360, Limit));
        }

        [Fact]
        public void A_head_that_does_not_use_a_free_runway_is_evicted()
        {
            var wait = new HeadWait();
            int evictedAt = 0;
            for (int t = 0; t <= 60 && evictedAt == 0; t++)
            {
                if (wait.Evict(7, false, false, t, Limit))
                {
                    evictedAt = t;
                }
            }
            Assert.InRange(evictedAt, 45, 47);
        }

        [Fact]
        public void A_new_head_starts_its_own_clock()
        {
            var wait = new HeadWait();
            wait.Evict(7, false, false, 0, Limit);
            Assert.False(wait.Evict(8, false, false, 50, Limit));
            Assert.False(wait.Evict(8, false, false, 90, Limit));
            Assert.True(wait.Evict(8, false, false, 96, Limit));
        }

        /// <summary>Metres to the start: #1411 28 m, #1429 behind it 42 m; at Airbase1 two taxiways meet, 22 m and 45 m.</summary>
        [Theory]
        [InlineData(42f, 28f, true)]
        [InlineData(45f, 22f, true)]
        [InlineData(28f, 42f, false)]
        [InlineData(30f, 27f, false)] // side by side: no swapping back and forth
        public void The_place_goes_to_the_one_nearest_to_the_start(float holder, float querier, bool yields)
        {
            Assert.Equal(yields, TakeoffTurn.Yields(holder, querier, holderFixed: false));
        }

        [Fact]
        public void A_player_or_a_plane_on_its_roll_keeps_the_place()
        {
            Assert.False(TakeoffTurn.Yields(90f, 20f, holderFixed: true));
        }

        [Fact]
        public void The_whole_line_waits_when_its_head_waits()
        {
            var line = new TakeoffLine();
            for (double t = 0; t < 200; t += 0.5)
            {
                line.Waits(1, t);
                Assert.True(line.Follows(2, 1, t));
                Assert.True(line.Follows(3, 2, t));
            }
        }

        [Fact]
        public void Behind_an_aircraft_that_is_stuck_nobody_waits()
        {
            var line = new TakeoffLine();
            Assert.False(line.Follows(2, 1, 10));
            line.Waits(1, 20);
            Assert.True(line.Follows(2, 1, 20.5));
            Assert.False(line.Follows(2, 1, 25)); // the head no longer waits
        }

        [Fact]
        public void The_wait_in_line_ends_after_five_minutes()
        {
            var line = new TakeoffLine();
            bool last = true;
            double endedAt = 0;
            for (double t = 0; t < 400 && last; t += 0.5)
            {
                line.Waits(1, t);
                last = line.Follows(2, 1, t);
                endedAt = t;
            }
            Assert.False(last);
            Assert.InRange(endedAt, 299, 302);
            line.Waits(1, 303);
            Assert.False(line.Follows(2, 1, 303)); // no fresh five minutes at once
        }

        [Theory]
        [InlineData(20f, 0f, true)]    // straight ahead
        [InlineData(15f, 12f, true)]   // in a curve
        [InlineData(5f, 20f, false)]   // beside it
        [InlineData(-20f, 0f, false)]  // behind it
        [InlineData(60f, 0f, false)]   // too far to be a queue
        public void The_leader_is_the_one_ahead(float along, float side, bool ahead)
        {
            Assert.Equal(ahead, TakeoffTurn.IsAhead(along, side, 16f));
        }

        /// <summary>The Q-4Ds stood 12-14 m apart, radii 8 m each: they pushed each other.</summary>
        [Theory]
        [InlineData(13f, true)]
        [InlineData(20f, true)]
        [InlineData(22f, false)]
        public void It_stops_before_it_touches_the_one_ahead(float distance, bool brakes)
        {
            Assert.Equal(brakes, TakeoffTurn.MustBrake(distance, 16f));
        }
    }
}

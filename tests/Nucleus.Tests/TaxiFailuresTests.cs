using System.Collections.Generic;
using Nucleus.Pure.Airfield;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>TX1: aircraft sent out again and again from a hangar whose taxiway they cannot pass.</summary>
    public class TaxiFailuresTests
    {
        private const int Hangar = 7;
        private const string Type = "FS-12 Revoker";

        /// <summary>Replays launches (spawn time, seconds until the return or 0 = took off) and returns the spawn times let through.</summary>
        private static List<int> Replay(TaxiFailures f, params (int at, int back)[] launches)
        {
            var sent = new List<int>();
            foreach ((int at, int back) in launches)
            {
                if (f.Blocked(Hangar, Type, at))
                {
                    continue;
                }
                sent.Add(at);
                if (back > 0)
                {
                    f.Returned(Hangar, Type, at, at + back);
                }
                else
                {
                    f.Departed(Hangar, Type);
                }
            }
            return sent;
        }

        [Fact]
        public void ParkedTruck_TwoLaunchesInsteadOfEight()
        {
            // 20261223_193307, Airbase1: a truck stood at the first corner from about t=1100 to 1400.
            List<int> sent = Replay(new TaxiFailures(), (621, 0), (771, 0), (1108, 20), (1133, 20), (1159, 20), (1193, 15), (1213, 20),
                (1239, 21), (1264, 21), (1289, 20), (1869, 0));
            Assert.Equal(new[] { 621, 771, 1108, 1133, 1869 }, sent);
        }

        [Fact]
        public void TypeTooLargeForTheTaxiway_PauseGrows()
        {
            // 20261223_180707, SW Airbase, Alkyon: no launch got out.
            List<int> sent = Replay(new TaxiFailures(), (795, 43), (1330, 46), (1386, 45), (1718, 41), (1766, 41), (1817, 42), (1867, 71), (2819, 43));
            Assert.Equal(new[] { 795, 1330, 1718, 2819 }, sent);
        }

        [Fact]
        public void PauseHasALimit()
        {
            var f = new TaxiFailures();
            double t = 0;
            for (int i = 0; i < 10; i++)
            {
                f.Returned(Hangar, Type, t, t + 20);
                t += 950;
            }
            Assert.False(f.Blocked(Hangar, Type, t));
        }

        [Fact]
        public void TakeoffClearsTheCount()
        {
            Assert.Equal(new[] { 0, 30, 60, 90 }, Replay(new TaxiFailures(), (0, 20), (30, 0), (60, 20), (90, 20), (120, 20)));
        }

        [Fact]
        public void LateReturnDoesNotCount()
        {
            var f = new TaxiFailures();
            Assert.Equal(0, f.Returned(Hangar, Type, 0, 180));
            Assert.Equal(0, f.Returned(Hangar, Type, 30, 200));
            Assert.False(f.Blocked(Hangar, Type, 201));
        }

        [Fact]
        public void StuckAircraftCountsHoweverLongItTaxied()
        {
            // Tracker #89: Alkyons went off the taxiway after 127 s and were back 157 s after the spawn.
            var f = new TaxiFailures();
            Assert.Equal(1, f.Returned(Hangar, Type, 0, 157, stuck: true));
            Assert.Equal(2, f.Returned(Hangar, Type, 165, 322, stuck: true));
            Assert.True(f.Blocked(Hangar, Type, 323));
        }

        [Fact]
        public void OtherHangarsAndTypesStayFree()
        {
            var f = new TaxiFailures();
            f.Returned(Hangar, Type, 0, 20);
            Assert.Equal(2, f.Returned(Hangar, Type, 30, 50));
            Assert.True(f.Blocked(Hangar, Type, 60));
            Assert.False(f.Blocked(Hangar + 1, Type, 60));
            Assert.False(f.Blocked(Hangar, "Q-4D Hammerhead", 60));
        }

        [Fact]
        public void OldReturnsAreForgotten()
        {
            var f = new TaxiFailures();
            f.Returned(Hangar, Type, 0, 20);
            Assert.Equal(1, f.Returned(Hangar, Type, 1300, 1320));
        }
    }
}

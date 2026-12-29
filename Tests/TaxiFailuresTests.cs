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

        private const int Base = 2;

        /// <summary>20261228_090154, Airbase2 (TX8, tracker #148): spawn time, seconds until the return, hangar, type. None of 77 took off.</summary>
        private static readonly (int at, int back, int hangar, string type)[] Airbase2 =
        {
            (139, 40, 1, "Q-4D"), (169, 40, 1, "Q-4D"), (180, 40, 2, "Q-4D"), (200, 40, 1, "Q-4D"), (219, 40, 2, "Q-4D"), (244, 40, 2, "Q-4D"),
            (264, 39, 3, "Q-4D"), (284, 39, 3, "Q-4D"), (701, 59, 1, "KR-67"), (705, 55, 2, "FS-20"), (722, 78, 1, "FS-12"), (725, 48, 3, "Q-4D"),
            (731, 105, 2, "FS-12"), (771, 72, 1, "FS-20"), (776, 104, 2, "KR-67"), (887, 66, 1, "FS-12"), (891, 97, 2, "KR-67"), (911, 51, 1, "FS-12"),
            (931, 64, 1, "FS-20"), (966, 40, 1, "FS-20"), (991, 71, 2, "FS-12"), (1011, 88, 1, "KR-67"), (1102, 40, 2, "FS-20"), (1106, 45, 1, "Q-4D"),
            (1148, 69, 3, "KR-67"), (1218, 39, 3, "FS-20"), (1272, 69, 3, "KR-67"), (1292, 85, 3, "FS-20"), (1348, 71, 2, "KR-67"),
        };

        [Fact]
        public void AirbaseNobodyLeaves_RestsWhateverTheHangarAndType()
        {
            var f = new TaxiFailures();
            var back = new List<(int at, int spawned, int hangar, string type)>();
            int sent = 0;
            foreach ((int at, int seconds, int hangar, string type) in Airbase2)
            {
                back.Sort();
                while (back.Count > 0 && back[0].at <= at)
                {
                    f.Returned(back[0].hangar, back[0].type, back[0].spawned, back[0].at, stuck: true, airbase: Base);
                    back.RemoveAt(0);
                }
                if (!f.AirbaseBlocked(Base, at) && !f.Blocked(hangar, type, at))
                {
                    sent++;
                    back.Add((at + seconds, at, hangar, type));
                }
            }
            Assert.InRange(sent, 4, 10); // 29 without the pause of the airbase
        }

        [Fact]
        public void OneBlockedHangar_DoesNotStopTheAirbase()
        {
            var f = new TaxiFailures();
            for (int i = 0; i < 6; i++)
            {
                f.Returned(Hangar, Type + i, i * 30, i * 30 + 20, airbase: Base);
            }
            Assert.False(f.AirbaseBlocked(Base, 200));
            f.Returned(Hangar + 1, Type, 200, 220, airbase: Base);
            Assert.True(f.AirbaseBlocked(Base, 221));
            Assert.False(f.AirbaseBlocked(Base + 1, 221));
        }

        [Fact]
        public void AirbaseTriesAgainAfterThePause_AndATakeoffClearsIt()
        {
            var f = new TaxiFailures();
            for (int i = 0; i < 4; i++)
            {
                f.Returned(Hangar + i % 2, Type, i * 30, i * 30 + 20, airbase: Base);
            }
            Assert.True(f.AirbaseBlocked(Base, 111));
            Assert.False(f.AirbaseBlocked(Base, 110 + TaxiFailures.PauseSeconds));
            f.Returned(Hangar, Type, 420, 440, airbase: Base);
            Assert.True(f.AirbaseBlocked(Base, 440 + TaxiFailures.PauseSeconds + 1)); // twice as long
            f.Departed(Hangar + 1, Type, Base);
            Assert.False(f.AirbaseBlocked(Base, 441));
        }

        [Fact]
        public void TakeoffsInBetween_KeepTheAirbaseOpen()
        {
            var f = new TaxiFailures();
            for (int i = 0; i < 12; i++)
            {
                f.Returned(Hangar + i % 2, Type + i, i * 30, i * 30 + 20, airbase: Base);
                if (i % 3 == 2)
                {
                    f.Departed(Hangar, "FS-20", Base);
                }
                Assert.False(f.AirbaseBlocked(Base, i * 30 + 21));
            }
        }
    }
}

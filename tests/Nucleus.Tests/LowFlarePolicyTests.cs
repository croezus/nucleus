using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    public class LowFlarePolicyTests
    {
        /// <summary>A close, neutral, even fight with an empty dispenser.</summary>
        private static LowFlareInput Fight() => new LowFlareInput
        {
            Flares = 0,
            MaxFlares = 64,
            LowCount = LowFlarePolicy.DefaultLowCount,
            Opponent = true,
            Engaged = true,
            Armed = true,
            InWvr = true,
            Range = 4000f,
            Ata = 80f,
            HisAta = 80f,
            Worth = true,
            CanSeparate = true,
            SinceChange = 60f,
        };

        private static void Expect(LowFlareAction action, string reason, LowFlareInput i)
        {
            Assert.Equal(action, LowFlarePolicy.Decide(in i, out string why));
            Assert.Equal(reason, why);
        }

        [Theory]
        [InlineData(9, 64, false)]
        [InlineData(8, 64, true)]
        [InlineData(0, 64, true)]
        [InlineData(0, 0, false)]    // carries none
        [InlineData(-1, 64, false)]  // unknown
        [InlineData(8, 12, false)]   // at most half of a small load
        [InlineData(6, 12, true)]
        public void LowStock(int flares, int max, bool low) =>
            Assert.Equal(low, LowFlarePolicy.IsLow(flares, max, LowFlarePolicy.DefaultLowCount));

        [Fact]
        public void EnoughFlaresChangeNothing()
        {
            LowFlareInput i = Fight();
            i.Flares = 30;
            i.HisAta = 5f;
            Expect(LowFlareAction.None, "stocked", i);
        }

        /// <summary>Tracker #102: an Alkyon with 8 of 90 flares and an Ifrit 4.4 km away turned into the fight.</summary>
        [Fact]
        public void OutclassedAirframeLeavesEvenWhenCornered()
        {
            LowFlareInput i = Fight();
            i.Flares = 8;
            i.MaxFlares = 90;
            i.Range = 4428f;
            i.Ata = 74f;
            i.HisAta = 36f;
            i.Worth = false;
            i.CanSeparate = false;
            Expect(LowFlareAction.Fight, "cornered", i);
            i.Outclassed = true;
            Expect(LowFlareAction.Leave, "defensive", i);
        }

        [Fact]
        public void OutOfAFightItGoesHome()
        {
            LowFlareInput i = Fight();
            i.Opponent = false;
            Expect(LowFlareAction.Leave, "clear", i);
            i = Fight();
            i.InWvr = false;
            i.Range = 25000f;
            Expect(LowFlareAction.Leave, "bvr", i);
            i = Fight();
            i.Engaged = false;
            Expect(LowFlareAction.Leave, "not_engaged", i);
        }

        [Fact]
        public void PositionDecidesInACloseFight()
        {
            LowFlareInput i = Fight();
            i.Ata = 20f;
            i.HisAta = 150f;
            i.Worth = false;
            Expect(LowFlareAction.Fight, "advantage", i);

            i = Fight();
            i.Ata = 150f;
            i.HisAta = 20f;
            Expect(LowFlareAction.Leave, "defensive", i);

            i = Fight();
            Expect(LowFlareAction.Fight, "worth", i);
            i.Worth = false;
            Expect(LowFlareAction.Leave, "not_worth", i);
        }

        [Fact]
        public void ABotThatCannotGetAwayFights()
        {
            LowFlareInput i = Fight();
            i.HisAta = 20f;
            i.CanSeparate = false;
            Expect(LowFlareAction.Fight, "cornered", i);
            i.Previous = LowFlareAction.Leave;
            Expect(LowFlareAction.Fight, "cornered", i);
            i.Armed = false;
            Expect(LowFlareAction.Leave, "unarmed", i);
        }

        [Fact]
        public void DecisionsHold()
        {
            LowFlareInput i = Fight();
            i.Previous = LowFlareAction.Fight;
            i.HisAta = 20f;
            i.SinceChange = 2f;
            Expect(LowFlareAction.Fight, "hold", i);
            i.InWvr = false; // the pressing enemy changes to a far one for a moment
            Expect(LowFlareAction.Fight, "hold", i);
            i.InWvr = true;
            i.SinceChange = LowFlarePolicy.FightHoldSeconds;
            Expect(LowFlareAction.Leave, "defensive", i);

            i = Fight();
            i.Previous = LowFlareAction.Leave;
            i.Ata = 10f;
            i.HisAta = 170f;
            Expect(LowFlareAction.Leave, "leaving", i);

            i = Fight();
            i.Ata = 80f;
            i.HisAta = 80f;
            i.Worth = false;
            i.Previous = LowFlareAction.Fight;
            Expect(LowFlareAction.Fight, "advantage", i); // wider limits for a fight that goes on
        }
    }
}

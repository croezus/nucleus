using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    public class FightWorthTests
    {
        private const float Median = 65f;

        private static FightSide Side(float turn, float tw, float speed, bool gun, float value, int shortMissiles, int longMissiles = 0, float reach = 0f)
            => new FightSide
            {
                Agility = FightWorth.Agility(turn, tw, speed, gun),
                Missiles = shortMissiles + longMissiles,
                BvrMissiles = longMissiles,
                Reach = longMissiles > 0 ? reach : shortMissiles > 0 ? 12000f : 0f,
                Gun = gun,
                Value = value,
            };

        private static FightSide Alkyon(int s2, int scimitar = 0) => Side(0.06f, 0.71f, 479f, false, 390f, s2, scimitar, 100000f);

        private static FightSide Ifrit(int s2, int scythe = 0) => Side(0.11f, 1.39f, 417f, true, 126f, s2, scythe, 40000f);

        private static FightSide Hammerhead(int s2) => Side(0.12f, 0.82f, 300f, false, 18f, s2);

        private static float Ratio(FightSide own, FightSide enemy, bool bvr = false, int enemies = 1, int friends = 1)
        {
            var i = new FightInput { Own = own, Enemy = enemy, Bvr = bvr, Enemies = enemies, Friends = friends, Task = 1f };
            return FightWorth.Evaluate(in i).Ratio;
        }

        [Fact]
        public void LowFlaresCountOnlyAgainstIrMissiles()
        {
            FightSide own = Ifrit(2);
            FightSide his = Ifrit(2);
            float even = Ratio(own, his);
            own.LowFlares = true;
            Assert.Equal(even, Ratio(own, his), 4); // no IR missiles on his side
            his.IrMissiles = 2;
            Assert.True(Ratio(own, his) < 0.8f * even);
            own.LowFlares = false;
            Assert.Equal(even, Ratio(own, his), 4);
        }

        [Fact]
        public void TwoShortMissilesAreEnoughForSomeAirframesOnly()
        {
            FightSide revoker = FightWorth.Typical(Median);
            Assert.True(Ratio(Alkyon(2), revoker) < 0.3f);
            Assert.True(Ratio(Ifrit(2), revoker) >= 1f);
            Assert.True(Ratio(Hammerhead(2), revoker) >= 1f);
        }

        [Fact]
        public void HeavyFighterMayShootFromFarButNotTurn()
        {
            FightSide revoker = FightWorth.Typical(Median);
            Assert.True(Ratio(Alkyon(0, 4), revoker, bvr: true) >= 1f);
            Assert.True(Ratio(Alkyon(0, 4), revoker) < FightWorth.KeepShare);
        }

        [Fact]
        public void ShortMissilesDoNotMakeABvrFight()
        {
            FightSide revoker = FightWorth.Typical(Median);
            Assert.True(Ratio(Alkyon(2), revoker, bvr: true) < 0.3f);
            Assert.True(Ratio(Ifrit(2), revoker, bvr: true) < Ratio(Ifrit(2), revoker));
        }

        [Fact]
        public void UnarmedTargetIsAlwaysWorthAMissileButNotWithoutOne()
        {
            var transport = new FightSide { Agility = 0.3f, Value = 280f };
            Assert.Equal(FightWorth.MaxRatio, Ratio(Alkyon(2), transport));
            Assert.Equal(0f, Ratio(Alkyon(0), transport));
        }

        [Fact]
        public void NumbersCount()
        {
            FightSide revoker = FightWorth.Typical(Median);
            float one = Ratio(Ifrit(2), revoker);
            Assert.True(Ratio(Ifrit(2), revoker, enemies: 2) < one);
            Assert.True(Ratio(Ifrit(2), revoker, enemies: 2, friends: 2) == one);
            Assert.True(Ratio(Ifrit(2), revoker, friends: 2) > one);
        }

        [Fact]
        public void GunIsAWeakWeapon()
        {
            FightSide revoker = FightWorth.Typical(Median);
            Assert.True(Ratio(Ifrit(0), revoker) < FightWorth.KeepShare);
            Assert.True(Ratio(Ifrit(0), revoker) < Ratio(Ifrit(1), revoker));
        }

        [Fact]
        public void AcceptedFightGoesOnBelowTheStartLimit()
        {
            Assert.False(FightWorth.Accept(0.8f, 1f, wasAccepted: false));
            Assert.True(FightWorth.Accept(0.8f, 1f, wasAccepted: true));
            Assert.False(FightWorth.Accept(0.7f, 1f, wasAccepted: true));
        }

        [Fact]
        public void WinchesterAgainstTheTypicalFighter()
        {
            Assert.True(FightWorth.BestAgainstTypical(Alkyon(2), Median) < 1f);
            Assert.True(FightWorth.BestAgainstTypical(Alkyon(0, 4), Median) >= 1f);
            Assert.True(FightWorth.BestAgainstTypical(Ifrit(2), Median) >= 1f);
            Assert.True(FightWorth.BestAgainstTypical(Hammerhead(2), Median) >= 1f);
        }

        [Fact]
        public void GunlessAircraftWithShortMissilesOnlyGoesHome()
        {
            Assert.True(FightWorth.ShortMissilesOnly(Hammerhead(2)));
            Assert.True(FightWorth.ShortMissilesOnly(Hammerhead(1)));
            Assert.False(FightWorth.ShortMissilesOnly(Side(0.12f, 0.82f, 300f, false, 18f, 2, 1, 35000f)));
            Assert.False(FightWorth.ShortMissilesOnly(Ifrit(2)));
            Assert.False(FightWorth.ShortMissilesOnly(Hammerhead(0)));
            Assert.False(FightWorth.ShortMissilesOnly(Hammerhead(10))); // a Compass that takes off with ten MMR-S3 has a full load
        }

        [Fact]
        public void HeavyGunlessAirframeIsOutclassed()
        {
            Assert.True(FightWorth.Outclassed(Alkyon(2)));
            Assert.True(FightWorth.Outclassed(Alkyon(2, 4))); // long missiles do not make it turn
            Assert.False(FightWorth.Outclassed(Hammerhead(2)));
            Assert.False(FightWorth.Outclassed(Ifrit(2)));
            Assert.False(FightWorth.Outclassed(Side(0.06f, 0.71f, 479f, true, 390f, 2))); // a gun is worth a try
            Assert.False(FightWorth.Outclassed(Side(0f, 0f, 0f, false, 100f, 2)));         // unknown airframe
        }

        [Fact]
        public void AgilityFollowsTheAirframe()
        {
            Assert.InRange(FightWorth.Agility(0.06f, 0.71f, 479f, false), 0.03f, 0.2f);
            Assert.InRange(FightWorth.Agility(0.12f, 0.82f, 300f, false), 0.5f, 0.8f);
            Assert.InRange(FightWorth.Agility(0.12f, 1.44f, 500f, true), 0.95f, 1f);
            Assert.Equal(0.5f, FightWorth.Agility(0f, 0f, 0f, false));
        }
    }
}

using System.Collections.Generic;
using Nucleus.Pure.Logistics;
using Xunit;

namespace Nucleus.Tests
{
    public class FieldRearmPolicyTests
    {
        private const float MinSaved = 60f;

        private static FieldBot Chicane() => new FieldBot
        {
            Need = FieldNeed.Ammo, RoleAllowed = true, MissingKg = 400f, Cruise = 70f, BaseMeters = 18000f, FuelMeters = 60000f, MaxRisk = 0.4f,
            LiftToWeight = float.NaN,
        };

        private static FieldBot Vortex()
        {
            FieldBot b = Chicane();
            b.Cruise = 260f;
            b.LiftToWeight = 1.2f;
            return b;
        }

        private static FieldPoint Dump(uint id = 1, float meters = 6000f) => new FieldPoint
        {
            Id = id, Gives = FieldNeed.Ammo, StockKg = 10000f, Meters = meters,
        };

        private static FieldChoice Choose(FieldBot b, uint current, params FieldPoint[] points) =>
            FieldRearmPolicy.Choose(in b, new List<FieldPoint>(points), MinSaved, current);

        [Fact]
        public void SlowHelicopterUsesThePointWhereAFastJetGoesHome()
        {
            Assert.Equal(0, Choose(Chicane(), 0, Dump()).Index);
            FieldChoice jet = Choose(Vortex(), 0, Dump());
            Assert.Equal(-1, jet.Index);
            Assert.Equal(FieldReject.NotFaster, jet.Reason);
        }

        [Fact]
        public void FastJetUsesThePointWhenTheAirbaseIsFar()
        {
            FieldBot b = Vortex();
            b.BaseMeters = 60000f;
            Assert.Equal(0, Choose(b, 0, Dump()).Index);
        }

        [Fact]
        public void DamagedBotGoesToTheAirbase()
        {
            FieldBot b = Chicane();
            b.Damaged = true;
            Assert.Equal(FieldReject.Damaged, Choose(b, 0, Dump()).Reason);
        }

        [Fact]
        public void FuelPointIsNoUseWithoutMissiles()
        {
            FieldPoint fuel = Dump();
            fuel.Gives = FieldNeed.Fuel;
            Assert.Equal(FieldReject.WrongSupply, Choose(Chicane(), 0, fuel).Reason);
        }

        [Fact]
        public void BothNeededMeansBothGiven()
        {
            FieldBot b = Chicane();
            b.Need = FieldNeed.Ammo | FieldNeed.Fuel;
            FieldPoint both = Dump(2, 7000f);
            both.Gives = FieldNeed.Ammo | FieldNeed.Fuel;
            Assert.Equal(1, Choose(b, 0, Dump(), both).Index);
        }

        [Theory]
        [InlineData(150f, FieldReject.LowStock)]
        [InlineData(0f, FieldReject.LowStock)]
        [InlineData(250f, FieldReject.None)]
        public void StockMustCoverHalfOfWhatIsMissing(float stock, FieldReject expected)
        {
            FieldPoint p = Dump();
            p.StockKg = stock;
            Assert.Equal(expected, Choose(Chicane(), 0, p).Reason);
        }

        [Fact]
        public void FuelOnlyNeedsNoAmmunitionStock()
        {
            FieldBot b = Chicane();
            b.Need = FieldNeed.Fuel;
            FieldPoint p = Dump();
            p.Gives = FieldNeed.Fuel;
            p.StockKg = 0f;
            Assert.Equal(0, Choose(b, 0, p).Index);
        }

        [Fact]
        public void DangerousOrUnusablePointsAreLeftOut()
        {
            FieldPoint risky = Dump();
            risky.Risk = 0.6f;
            Assert.Equal(FieldReject.Risk, Choose(Chicane(), 0, risky).Reason);
            FieldPoint enemy = Dump();
            enemy.EnemyNear = true;
            Assert.Equal(FieldReject.Enemy, Choose(Chicane(), 0, enemy).Reason);
            FieldPoint ship = Dump();
            ship.Moving = true;
            Assert.Equal(FieldReject.Moving, Choose(Chicane(), 0, ship).Reason);
            FieldPoint taken = Dump();
            taken.Taken = true;
            Assert.Equal(FieldReject.Taken, Choose(Chicane(), 0, taken).Reason);
            FieldBot dry = Chicane();
            dry.FuelMeters = 3000f;
            Assert.Equal(FieldReject.OutOfFuel, Choose(dry, 0, Dump()).Reason);
        }

        [Fact]
        public void JetTooHeavyToTakeOffVerticallyGoesHome()
        {
            FieldBot b = Vortex();
            b.BaseMeters = 60000f;
            b.LiftToWeight = 1.0f;
            Assert.Equal(FieldReject.TooHeavy, Choose(b, 0, Dump()).Reason);
        }

        [Fact]
        public void KeepsItsPointUntilAnotherIsClearlyBetter()
        {
            Assert.Equal(0, Choose(Chicane(), 1, Dump(1, 6000f), Dump(2, 5000f)).Index); // 29 s better
            Assert.Equal(1, Choose(Chicane(), 0, Dump(1, 6000f), Dump(2, 5000f)).Index);
            Assert.Equal(1, Choose(Chicane(), 1, Dump(1, 6000f), Dump(2, 3000f)).Index); // 86 s better
        }

        [Fact]
        public void DoesNotTurnRoundWhenTheAirbaseComesALittleNearer()
        {
            FieldBot b = Chicane();
            b.BaseMeters = 9500f; // saves 40 s
            Assert.Equal(-1, Choose(b, 0, Dump()).Index);
            Assert.Equal(0, Choose(b, 1, Dump()).Index);
        }

        [Fact]
        public void AmmunitionThatNobodyPaysForIsNotTaken()
        {
            FieldBot b = Chicane();
            b.Broke = true;
            Assert.Equal(FieldReject.NoMoney, Choose(b, 0, Dump()).Reason);
        }

        [Fact]
        public void TwoResuppliesPerSortie()
        {
            FieldBot b = Chicane();
            b.Resupplies = 1;
            Assert.Equal(0, Choose(b, 0, Dump()).Index);
            b.Resupplies = 2;
            Assert.Equal(FieldReject.Limit, Choose(b, 0, Dump()).Reason);
        }

        [Fact]
        public void WithoutPointsItSaysSo()
        {
            Assert.Equal(FieldReject.NoPoint, Choose(Chicane(), 0).Reason);
        }

        [Theory]
        [InlineData(true, 250f, false, 0.8f, FieldNeed.Ammo)]
        [InlineData(true, 250f, false, 0.25f, FieldNeed.Ammo | FieldNeed.Fuel)]
        [InlineData(false, 250f, true, 0.1f, FieldNeed.Fuel)]
        [InlineData(false, 250f, false, 0.25f, FieldNeed.None)]
        // No weapon for the targets there are, but every round on board: a supply point adds nothing (two Chicanes landed twice each).
        [InlineData(true, 0f, false, 0.8f, FieldNeed.None)]
        [InlineData(true, 0f, false, 0.25f, FieldNeed.None)]
        [InlineData(true, 0f, true, 0.1f, FieldNeed.Fuel)]
        public void NeedFollowsWeaponsAndFuel(bool noWeapons, float missingKg, bool lowFuel, float fuel, FieldNeed expected)
        {
            Assert.Equal(expected, FieldRearmPolicy.NeedOf(noWeapons, missingKg, lowFuel, fuel, 0.2f));
        }

        [Fact]
        public void LeavesWhenServedInDangerOrLeftWaiting()
        {
            Assert.False(FieldRearmPolicy.ShouldLeave(FieldNeed.None, 1.0, 1.0, false, out _));
            Assert.True(FieldRearmPolicy.ShouldLeave(FieldNeed.None, 5.0, 1.0, false, out bool served));
            Assert.True(served);
            Assert.False(FieldRearmPolicy.ShouldLeave(FieldNeed.Fuel, 10.0, 10.0, false, out _));
            Assert.True(FieldRearmPolicy.ShouldLeave(FieldNeed.Fuel, 20.0, 20.0, false, out served));
            Assert.False(served);
            Assert.True(FieldRearmPolicy.ShouldLeave(FieldNeed.Fuel, 40.0, 3.0, false, out _));
            Assert.True(FieldRearmPolicy.ShouldLeave(FieldNeed.Ammo, 1.0, 1.0, true, out _));
        }
    }
}

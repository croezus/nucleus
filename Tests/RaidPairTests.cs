using System;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class RaidPairTests
    {
        private static readonly XZ Target = new XZ(0, 0);
        private static readonly Func<XZ, float> Safe = p => 0f;

        [Fact]
        public void TwoSidesFromOneAirbase()
        {
            var home = new XZ(0, -100000);
            Assert.True(RaidPair.TryEntries(Target, home, home, 35000, Safe, 0.3f, out XZ a, out XZ b));
            Assert.True(AwacsCounterPolicy.BearingSeparationDeg(Target, a, b) >= RaidPair.MinSeparation - 0.5f);
            Assert.InRange(XZ.Distance(a, Target), 34900, 35100);
            Assert.True(a.Z < 0 && b.Z < 0);
        }

        [Fact]
        public void EachKeepsItsOwnSide()
        {
            Assert.True(RaidPair.TryEntries(Target, new XZ(-80000, 0), new XZ(80000, 0), 35000, Safe, 0.3f, out XZ a, out XZ b));
            Assert.True(a.X < -30000 && b.X > 30000);
        }

        [Fact]
        public void DangerousPointsAreNotUsed()
        {
            Func<XZ, float> west = p => p.X < 0 ? 0.8f : 0f;
            Assert.True(RaidPair.TryEntries(Target, new XZ(0, -100000), new XZ(0, -100000), 35000, west, 0.3f, out XZ a, out XZ b));
            Assert.True(a.X >= 0 && b.X >= 0);
            Assert.False(RaidPair.TryEntries(Target, new XZ(0, -100000), new XZ(0, -100000), 35000, p => 0.8f, 0.3f, out _, out _));
        }

        [Fact]
        public void PairWaitsOnlyForOneThatIsClose()
        {
            Assert.True(RaidPair.Begin(true, true, 0f, 0f, false));
            Assert.False(RaidPair.Begin(true, false, 0f, 40f, false));
            Assert.True(RaidPair.Begin(true, false, 0f, RaidPair.MaxWait + 1f, false));
            Assert.False(RaidPair.Begin(false, false, 300f, 300f, false));
            Assert.True(RaidPair.Begin(false, false, 300f, 300f, true));
        }

        [Fact]
        public void DecoyIsAheadAndPincerIsNot()
        {
            Assert.True(RaidPair.SecondGoes(RaidPairPlan.Pincer, 0.0));
            Assert.False(RaidPair.SecondGoes(RaidPairPlan.Decoy, 5.0));
            Assert.True(RaidPair.SecondGoes(RaidPairPlan.Decoy, RaidPair.DecoyLead));
        }

        [Fact]
        public void SecondAircraftIsWorthLessThanTheFirst()
        {
            var x = new RaidInput { Kind = RaidKind.Ship, Worth = 600f, Reach = 0.8f, ReachFactor = 1f, Loss = 0.5f, Weapons = 5f };
            RaidTuning t = RaidTuning.Default;
            RaidVerdict v = RaidPolicy.Evaluate(in x, in t);
            Assert.True(v.Go);
            Assert.True(v.MaxHullSecond > 0f && v.MaxHullSecond < v.MaxHull);
        }

        [Fact]
        public void BomberComesFirstForShipsAndFactories()
        {
            Assert.True(RaidPolicy.BomberFirst(RaidKind.Ship) && RaidPolicy.BomberFirst(RaidKind.Strategic));
            Assert.False(RaidPolicy.BomberFirst(RaidKind.AirDefence) || RaidPolicy.BomberFirst(RaidKind.Awacs));
        }
    }
}

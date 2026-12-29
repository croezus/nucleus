using System;
using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class DroneCarrierTests
    {
        private const double Map = 400000;
        private static readonly XZ Target = new XZ(0, 0);
        private static readonly XZ Home = new XZ(-90000, 0);
        private static readonly Func<XZ, float> Safe = p => 0f;

        /// <summary>Air defence of the given reach around the target.</summary>
        private static Func<XZ, float> Ring(double reach) => p => XZ.Distance(p, Target) < reach ? 0.9f : 0f;

        private static bool Find(Func<XZ, float> risk, out XZ point) => DroneCarrier.TryFindRelease(Target, Home, 0.25f, risk, Map, Map, out point);

        [Fact]
        public void ReleasesAsCloseAsIsSafe()
        {
            Assert.True(Find(Safe, out XZ near));
            Assert.Equal(DroneCarrier.MinRelease, XZ.Distance(near, Target), 0);
            Assert.True(near.X < 0, "on the own side");
            Assert.True(Find(Ring(42000), out XZ outside));
            Assert.InRange(XZ.Distance(outside, Target), 42000, DroneCarrier.MaxRelease);
        }

        [Fact]
        public void NoSafePointNoSortie()
        {
            Assert.False(Find(Ring(70000), out _));
            Assert.False(Find(p => 0.9f, out _));
        }

        [Fact]
        public void TheWayFromTheOwnAirbaseMustBeSafeToo()
        {
            // A belt across the whole front between the airbase and the target.
            Assert.False(Find(p => p.X > -75000 && p.X < -65000 ? 0.9f : 0f, out _));
        }

        [Fact]
        public void AnAirbaseCloserToTheTargetThanTheReleasePointIsNoObstacle()
        {
            Assert.True(DroneCarrier.TryFindRelease(Target, new XZ(-10000, 0), 0.25f, Safe, Map, Map, out XZ p));
            Assert.InRange(XZ.Distance(p, Target), DroneCarrier.MinRelease - 1, DroneCarrier.MaxRelease);
        }

        [Theory]
        [InlineData(60000, 30000, false)] // the drones take off near the target themselves
        [InlineData(75000, 30000, true)]
        [InlineData(double.PositiveInfinity, 60000, true)] // no airbase launches them
        public void WorthItOnlyWhenTheDronesStartFarAway(double droneBase, double release, bool worth)
        {
            Assert.Equal(worth, DroneCarrier.WorthIt(droneBase, release, 40000f));
        }

        [Fact]
        public void KeepsAReleasePointUntilItIsClearlyWorseOrTheTargetMoves()
        {
            Assert.True(DroneCarrier.Keeps(0.30f, 0.25f, 1000));
            Assert.False(DroneCarrier.Keeps(0.40f, 0.25f, 1000));
            Assert.False(DroneCarrier.Keeps(0f, 0.25f, 9000));
        }

        [Fact]
        public void AfterItsRequestEndedItTakesTheNearestStrikeItCanReachSafely()
        {
            var targets = new List<XZ> { new XZ(200000, 0), new XZ(50000, 0), new XZ(80000, 0) };
            Assert.Equal(1, DroneCarrier.PickNext(Target, targets, i => true));
            Assert.Equal(2, DroneCarrier.PickNext(Target, targets, i => i != 1));
            Assert.Equal(-1, DroneCarrier.PickNext(Target, targets, i => false));
            Assert.Equal(-1, DroneCarrier.PickNext(Target, new List<XZ>(), i => true));
        }
    }
}

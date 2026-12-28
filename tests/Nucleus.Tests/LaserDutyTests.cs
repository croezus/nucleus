using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class LaserDutyTests
    {
        private static readonly XZ Aim = new XZ(0, 0);
        private static readonly XZ Salvo = new XZ(0, 90000);

        private static LaserDutyCandidate Awacs(uint id, double z, float kw) => new LaserDutyCandidate { Id = id, Station = new XZ(0, z), LaserPowerKw = kw };

        [Theory]
        [InlineData(84f, false, 9999.0, false)]
        [InlineData(85f, false, 9999.0, true)]  // launches are near
        [InlineData(10f, true, 9999.0, true)]   // FLUSH
        [InlineData(10f, false, 599.0, true)]   // seen lately
        [InlineData(10f, false, 600.0, false)]
        public void StrongLaserIsPreferredBeforeTheFirstLaunch(float escalation, bool flush, double since, bool expected)
        {
            Assert.Equal(expected, LaserDuty.PreferStrongLaser(escalation, 100f, LaserDuty.DefaultEscalationShare, flush, since, 600f));
        }

        [Theory]
        [InlineData(84f, false, 9999.0, LaserNeed.None)]      // FLUSH alone is no need: Need does not know it
        [InlineData(85f, false, 9999.0, LaserNeed.Expected)]
        [InlineData(10f, false, 599.0, LaserNeed.Expected)]
        [InlineData(10f, false, 600.0, LaserNeed.None)]
        [InlineData(10f, true, 0.0, LaserNeed.Salvo)]
        public void NeedForALaser(float escalation, bool tracked, double since, LaserNeed expected)
        {
            Assert.Equal(expected, LaserDuty.Need(escalation, 100f, LaserDuty.DefaultEscalationShare, tracked, since, 600f));
        }

        private static LaserPost Post(double z, bool manned = true, bool strong = false, bool valid = true)
            => new LaserPost { Valid = valid, Manned = manned, Strong = strong, Orbit = new XZ(0, z) };

        [Fact]
        public void TheStationNearestToTheAimPointGetsTheMercatorAndKeepsIt()
        {
            LaserPost far = Post(-90000);
            LaserPost near = Post(-20000);
            Assert.Equal(0, LaserDuty.PickPost(in far, in near, -1, false, default));
            Assert.Equal(1, LaserDuty.PickPost(in far, in near, -1, true, Aim));
            Assert.Equal(0, LaserDuty.PickPost(in far, in near, 0, true, Aim)); // chosen before: stays
        }

        [Fact]
        public void AnEmptyStationTakesTheMercatorBeforeOneThatHasAnAwacs()
        {
            LaserPost manned = Post(-20000);
            LaserPost empty = Post(-90000, manned: false);
            Assert.Equal(1, LaserDuty.PickPost(in manned, in empty, -1, true, Aim));
        }

        [Fact]
        public void TheStationOfTheMercatorIsTheLaserStation()
        {
            LaserPost weak = Post(-20000);
            LaserPost strong = Post(-90000, strong: true);
            LaserPost none = Post(0, valid: false);
            Assert.Equal(1, LaserDuty.PickPost(in weak, in strong, 0, true, Aim));
            Assert.Equal(0, LaserDuty.PickPost(in weak, in none, 1, true, Aim));
            Assert.Equal(-1, LaserDuty.PickPost(in none, in none, 0, true, Aim));
        }

        [Fact]
        public void EscalationShareCanBeTurnedOff()
        {
            Assert.False(LaserDuty.PreferStrongLaser(500f, 100f, 0f, false, 9999.0, 600f));
            Assert.False(LaserDuty.PreferStrongLaser(0f, float.PositiveInfinity, 0.85f, false, double.PositiveInfinity, 600f));
            Assert.True(LaserDuty.PreferStrongLaser(1f, 0f, 0.85f, false, double.PositiveInfinity, 600f)); // no threshold: launches at once
        }

        [Fact]
        public void MercatorStaysWhenItsLaserReachesAndClosesUpOtherwise()
        {
            LaserDutyCandidate near = Awacs(1, -50000, 1100f);
            Assert.True(LaserDuty.TryPoint(in near, Aim, Salvo, out XZ p, out _));
            Assert.Equal(near.Station, p);
            LaserDutyCandidate far = Awacs(1, -100000, 1100f);
            Assert.True(LaserDuty.TryPoint(in far, Aim, Salvo, out p, out _));
            Assert.Equal(-LaserDuty.StrongReachMeters, p.Z, 1);
        }

        [Fact]
        public void MedusaGoesAheadOfTheAimPointOnlyWhenItIsNear()
        {
            LaserDutyCandidate near = Awacs(1, -30000, 120f);
            Assert.True(LaserDuty.TryPoint(in near, Aim, Salvo, out XZ p, out _));
            Assert.Equal(LaserDuty.WeakAheadMeters, p.Z, 1);
            LaserDutyCandidate far = Awacs(1, -33000, 120f);
            Assert.False(LaserDuty.TryPoint(in far, Aim, Salvo, out p, out string reason));
            Assert.Equal(LaserDuty.ReasonFar, reason);
            Assert.Equal(far.Station, p);
            LaserDutyCandidate none = Awacs(1, 0, 0f);
            Assert.False(LaserDuty.TryPoint(in none, Aim, Salvo, out _, out reason));
            Assert.Equal(LaserDuty.ReasonNoLaser, reason);
        }

        [Fact]
        public void OneAwacsTakesTheDutyAndKeepsIt()
        {
            var list = new List<LaserDutyCandidate> { Awacs(1, -10000, 120f), Awacs(2, -50000, 1100f) };
            Assert.Equal(1, LaserDuty.Choose(list, 0, Aim, Salvo, out _, out _)); // the strong laser, although farther
            Assert.Equal(0, LaserDuty.Choose(list, 1, Aim, Salvo, out _, out _)); // the one on duty stays
            list[1] = Awacs(2, -5000, 120f);
            Assert.Equal(1, LaserDuty.Choose(list, 0, Aim, Salvo, out _, out string reason)); // equal lasers: the nearer
            Assert.Null(reason);
            list[0] = Awacs(1, -90000, 120f);
            list[1] = Awacs(2, 0, 0f);
            Assert.Equal(-1, LaserDuty.Choose(list, 1, Aim, Salvo, out _, out reason));
            Assert.Equal(LaserDuty.ReasonFar, reason);
        }

        [Fact]
        public void FightersPatrolOnlyWithoutAMercator()
        {
            Assert.True(LaserDuty.WantsPatrol(true, false, false, 0.0));
            Assert.False(LaserDuty.WantsPatrol(false, false, true, 0.0)); // not needed, or a laser is up or on its way
            Assert.False(LaserDuty.WantsPatrol(true, true, false, 0.0));
            Assert.True(LaserDuty.WantsPatrol(true, true, true, LaserDuty.PatrolKeepSeconds - 1.0)); // the balance may fall again
            Assert.False(LaserDuty.WantsPatrol(true, true, true, LaserDuty.PatrolKeepSeconds));
        }

        [Fact]
        public void ThePatrolGuardsTheMostValuableGroupAndStaysThere()
        {
            var lone = new HvtPoint(new XZ(200000, 0), 5f);
            var objects = new List<HvtPoint> { lone, new HvtPoint(new XZ(0, 0), 3f), new HvtPoint(new XZ(10000, 0), 3f) };
            Assert.True(LaserDuty.TryPatrolPoint(objects, false, default, out XZ p));
            Assert.Equal(0.0, p.X);
            Assert.True(LaserDuty.TryPatrolPoint(objects, true, lone.Pos, out p)); // 5 of 6: not worth the way
            Assert.Equal(lone.Pos, p);
            objects.Add(new HvtPoint(new XZ(5000, 0), 3f));
            Assert.True(LaserDuty.TryPatrolPoint(objects, true, lone.Pos, out p));
            Assert.Equal(0.0, p.X);
            Assert.False(LaserDuty.TryPatrolPoint(new List<HvtPoint>(), true, lone.Pos, out _));
        }

        [Fact]
        public void TheAimPointStaysWhileAMissileFliesAtIt()
        {
            var urgent = new XZ(50000, 0);
            Assert.Equal(Aim, LaserDuty.PickAim(true, Aim, new[] { urgent, new XZ(5000, 0) }, urgent));
            Assert.Equal(urgent, LaserDuty.PickAim(true, Aim, new[] { urgent }, urgent));
            Assert.Equal(urgent, LaserDuty.PickAim(false, Aim, new[] { Aim, urgent }, urgent));
        }
    }
}

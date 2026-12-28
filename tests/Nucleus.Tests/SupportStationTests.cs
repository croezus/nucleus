using System;
using System.Collections.Generic;
using System.Linq;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class SupportStationTests
    {
        private const float Orbit = 6000f;

        /// <summary>The falloff curve of <c>JammingPod1</c> (0.35 <c>resources.assets</c>): one Hermite segment 1 → 0 over 80 km.</summary>
        private static float Falloff(float d)
        {
            double u = Math.Min(1.0, d / 80000.0);
            double h00 = 2 * u * u * u - 3 * u * u + 1;
            double h10 = u * u * u - 2 * u * u + u;
            double h11 = u * u * u - u * u;
            return (float)(h00 + h10 * 80000.0 * 5.1e-7 + h11 * 80000.0 * -1.77e-6);
        }

        private static Func<XZ, float> Circle(XZ centre, double radius, float risk)
            => p => XZ.Distance(p, centre) <= radius ? risk : 0f;

        [Fact]
        public void OnePodBlindsEveryKnownRadarAtTheListedRange()
        {
            foreach (float tolerance in new[] { 0.5f, 0.7f, 0.8f, 0.9f })
            {
                Assert.Equal(50000f, JamPhysics.EffectiveRange(Falloff, tolerance, 50000f));
            }
            // Beyond it the curve, not the listed range, is the limit; a tougher radar is lost earlier.
            float soft = JamPhysics.EffectiveRange(Falloff, 0.5f, 80000f);
            float tough = JamPhysics.EffectiveRange(Falloff, 0.9f, 80000f);
            Assert.InRange(tough, 50000f, soft - 1000f);
            Assert.True(soft < 80000f);
            Assert.Equal(0f, JamPhysics.EffectiveRange(d => 0f, 0.5f, 50000f));
        }

        [Fact]
        public void StationIsAtTheEdgeOnTheOwnSide()
        {
            float standoff = JamStation.Standoff(50000f, 7620f, Orbit);
            Assert.InRange(standoff, 41000f, 43000f);
            var radar = new XZ(0, 0);
            var home = new XZ(-70000, 0);
            Assert.True(JamStation.TryFind(radar, home, standoff, Orbit, 0.18f, Circle(radar, 30000, 0.9f), 0, 0, false, default, out XZ p));
            Assert.Equal(standoff, XZ.Distance(p, radar), 0);
            Assert.Equal(-standoff, p.X, 0);
            // The far side of the orbit is still inside the range, in three dimensions.
            Assert.True(Math.Sqrt(Math.Pow(standoff + Orbit, 2) + Math.Pow(7620, 2)) <= 50000.0);
        }

        [Fact]
        public void StationGoesAroundASecondSamAndGivesUpOnADeepTarget()
        {
            float standoff = JamStation.Standoff(50000f, 7620f, Orbit);
            var radar = new XZ(0, 0);
            var home = new XZ(-70000, 0);
            Func<XZ, float> flank = Circle(new XZ(-42000, 5000), 9000, 0.6f);
            Assert.True(JamStation.TryFind(radar, home, standoff, Orbit, 0.18f, flank, 0, 0, false, default, out XZ p));
            Assert.True(p.X < 0 && Math.Abs(p.Z) > 5000);
            // 150 km behind the front: the whole ring lies in hostile cover.
            Assert.False(JamStation.TryFind(new XZ(150000, 0), home, standoff, Orbit, 0.18f, q => q.X > 0 ? 0.5f : 0f, 0, 0, false, default, out _));
            // A quiet hole behind a belt does not count: the way there is hot.
            Assert.False(JamStation.TryFind(new XZ(150000, 0), home, standoff, Orbit, 0.18f, q => Math.Abs(q.X) < 10000 ? 0.5f : 0f, 0, 0, false, default, out _));
        }

        [Fact]
        public void StationInUseIsKeptThroughSmallRiskChanges()
        {
            float standoff = JamStation.Standoff(50000f, 7620f, Orbit);
            var radar = new XZ(0, 0);
            var home = new XZ(-70000, 0);
            var used = new XZ(0, standoff);
            Assert.True(JamStation.TryFind(radar, home, standoff, Orbit, 0.18f, p => 0.2f, 0, 0, true, used, out XZ kept));
            Assert.Equal(used.Z, kept.Z, 0);
            Assert.False(JamStation.TryFind(radar, home, standoff, Orbit, 0.18f, p => 0.3f, 0, 0, true, used, out _));
        }

        /// <summary>JS1: a mountain between the orbit and the radar sends the jammer round it; without a better orbit nothing changes.</summary>
        [Fact]
        public void AMountainInTheWayMovesTheStation()
        {
            const int N = 200;
            var data = new ushort[N * N];
            for (int i = 0; i < data.Length; i++)
            {
                double x = -100000 + (i % N + 0.5) * 1000.0;
                double z = -100000 + (i / N + 0.5) * 1000.0;
                data[i] = Nucleus.Pure.Terrain.TerrainGrid.EncodeHeight(Math.Abs(x + 6000) < 1500 && Math.Abs(z) < 4000 ? 2500f : 10f);
            }
            var dem = new Nucleus.Pure.Terrain.TerrainGrid("Mountain", -100000, -100000, 1000f, N, N, data);
            float standoff = JamStation.Standoff(50000f, 7620f, Orbit);
            var radar = new XZ(0, 0);
            var home = new XZ(-70000, 0);
            Func<XZ, float> quiet = p => 0f;
            Func<XZ, bool> sees = p => dem.HasLineOfSight(0, 25f, 0, p.X, 7620f, p.Z);

            Assert.True(JamStation.TryFind(radar, home, standoff, Orbit, 0.18f, quiet, 0, 0, false, default, out XZ blind));
            Assert.True(JamStation.InSight(blind, Orbit, sees) < JamStation.MinInSight);
            Assert.True(JamStation.TryFind(radar, home, standoff, Orbit, 0.18f, quiet, 0, 0, false, default, out XZ p1, sees));
            Assert.True(JamStation.InSight(p1, Orbit, sees) >= JamStation.MinInSight);
            Assert.Equal(standoff, XZ.Distance(p1, radar), 0);
            Assert.True(JamStation.TryFindMoving(radar, home, standoff, Orbit, 0.18f, quiet, 0, 0, false, default, out XZ p2, sees));
            Assert.True(JamStation.InSight(p2, Orbit, sees) >= JamStation.MinInSight);

            Assert.True(JamStation.TryFind(radar, home, standoff, Orbit, 0.18f, quiet, 0, 0, false, default, out XZ open, _ => true));
            Assert.Equal(0.0, XZ.Distance(blind, open), 3);
            Assert.True(JamStation.TryFind(radar, home, standoff, Orbit, 0.18f, quiet, 0, 0, false, default, out XZ none, _ => false));
            Assert.Equal(0.0, XZ.Distance(blind, none), 3);
            // One in use is left when the target is hidden from most of it.
            Assert.True(JamStation.TryFind(radar, home, standoff, Orbit, 0.18f, quiet, 0, 0, true, blind, out XZ moved, sees));
            Assert.True(XZ.Distance(blind, moved) > 5000.0);
        }

        [Fact]
        public void AMovingTargetGetsACloserStationThatFollowsIt()
        {
            float standoff = JamStation.Standoff(50000f, 7620f, Orbit);
            var home = new XZ(-70000, 0);
            Func<XZ, float> quiet = p => 0f;
            Assert.True(JamStation.TryFindMoving(new XZ(0, 0), home, standoff, Orbit, 0.18f, quiet, 0, 0, false, default, out XZ first));
            Assert.Equal(standoff - JamStation.MovingMargin, XZ.Distance(first, new XZ(0, 0)), 0);
            // An AWACS on its own orbit: the station stays, and every point of the jammer's orbit reaches the target.
            for (int deg = 0; deg < 360; deg += 30)
            {
                double a = deg * Math.PI / 180.0;
                var target = new XZ(Orbit * Math.Cos(a), Orbit * Math.Sin(a));
                Assert.True(JamStation.TryFindMoving(target, home, standoff, Orbit, 0.18f, quiet, 0, 0, true, first, out XZ kept));
                Assert.Equal(0.0, XZ.Distance(first, kept), 0);
                Assert.True(Math.Sqrt(Math.Pow(XZ.Distance(kept, target) + Orbit, 2) + Math.Pow(7620, 2)) <= 50000.0);
            }
            // It leaves: the station goes after it.
            var away = new XZ(12000, 0);
            Assert.True(JamStation.TryFindMoving(away, home, standoff, Orbit, 0.18f, quiet, 0, 0, true, first, out XZ next));
            Assert.Equal(standoff - JamStation.MovingMargin, XZ.Distance(next, away), 0);
        }

        [Fact]
        public void AMovingTargetIsJammedFromTheEdgeWhenCloserIsTooHot()
        {
            float standoff = JamStation.Standoff(50000f, 7620f, Orbit);
            var target = new XZ(0, 0);
            Func<XZ, float> hot = Circle(target, standoff - Orbit - 500, 0.6f);
            Assert.True(JamStation.TryFindMoving(target, new XZ(-70000, 0), standoff, Orbit, 0.18f, hot, 0, 0, false, default, out XZ p));
            Assert.Equal(standoff, XZ.Distance(p, target), 0);
        }

        [Fact]
        public void AwacsReliefIsAskedForBeforeTheFirstOneLeaves()
        {
            Assert.Equal(0, StationRelief.NextSlot(0, false, false, false, false)); // nobody yet, or the only one was lost
            Assert.Equal(0, StationRelief.NextSlot(0, true, false, false, false));
            Assert.Equal(1, StationRelief.NextSlot(0, true, true, false, false));
            Assert.Equal(1, StationRelief.NextSlot(1, true, true, false, false)); // still waiting for the relief
            Assert.Equal(1, StationRelief.NextSlot(1, false, false, true, false));
            Assert.Equal(0, StationRelief.NextSlot(1, false, false, true, true)); // and back
            Assert.Equal(0, StationRelief.NextSlot(1, true, false, false, false)); // a good one in the other slot is enough

            Assert.True(StationRelief.FuelRunsOut(0.55f, 0.15f, 0.0015f, 300f));
            Assert.False(StationRelief.FuelRunsOut(0.55f, 0.15f, 0.0010f, 300f));
            Assert.False(StationRelief.FuelRunsOut(0.95f, 0.15f, 0.0040f, 300f)); // the climb
            Assert.False(StationRelief.FuelRunsOut(0.2f, 0.15f, 0.0040f, 0f));
        }

        [Fact]
        public void SpawnFuelHasAMarginAndShortLeggedSupportFliesFull()
        {
            FuelTuning t = FuelTuning.Default;
            var hammerhead = new FuelSpec { Capacity = 500f, MilBurn = 0.2f, MaxBurn = 0.2f, Cruise = 200f };
            Assert.Equal(0.70f, FuelPlan.SpawnFraction(in hammerhead, MissionType.Intercept, 30000.0, in t, 0.4f), 3);
            float far = FuelPlan.SpawnFraction(in hammerhead, MissionType.Strike, 180000.0, in t, 0.4f);
            Assert.InRange(far, 0.95f, 1f);
            Assert.Equal(1f, FuelPlan.SpawnFraction(in hammerhead, MissionType.Awacs, 1000.0, in t, 0.4f));
            Assert.Equal(1f, FuelPlan.SpawnFraction(in hammerhead, MissionType.Soj, 1000.0, in t, 0.4f));
            // No engine data (CI-22, A-19): the loadout's ratio, but not below the floor.
            Assert.Equal(0.70f, FuelPlan.SpawnFraction(default, MissionType.Strike, 1000.0, in t, 0.3f), 3);
            Assert.Equal(0.9f, FuelPlan.SpawnFraction(default, MissionType.Strike, 1000.0, in t, 0.9f), 3);
        }

        [Fact]
        public void SupportFuelIsLimitedByEndurance()
        {
            FuelTuning t = FuelTuning.Default;
            // About 11 h at MIL (C-75 Mercator, 20261222_104648 #1836): full tanks kept it on the ground.
            var longLegs = new FuelSpec { Capacity = 100000f, MilBurn = 2.5f, MaxBurn = 2.5f, Cruise = 150f };
            Assert.InRange(FuelPlan.SpawnFraction(in longLegs, MissionType.Awacs, 40000.0, in t, 0.4f), 0.40f, 0.50f);
            var shortLegs = new FuelSpec { Capacity = 8000f, MilBurn = 2f, MaxBurn = 2f, Cruise = 180f };
            Assert.Equal(1f, FuelPlan.SpawnFraction(in shortLegs, MissionType.Awacs, 40000.0, in t, 0.4f));
            Assert.Equal(1f, FuelPlan.SpawnFraction(in shortLegs, MissionType.Soj, 40000.0, in t, 0.4f));
            Assert.Equal(1f, FuelPlan.SpawnFraction(default, MissionType.Awacs, 40000.0, in t, 0.4f));
            var endless = new FuelSpec { Capacity = 100000f, MilBurn = 0.1f, MaxBurn = 0.1f, Cruise = 150f };
            Assert.Equal(FuelPlan.SupportMinFraction, FuelPlan.SpawnFraction(in endless, MissionType.Awacs, 0.0, in t, 0.4f), 3);
        }

        [Fact]
        public void PackageWithoutAJammerKeepsItsSead()
        {
            var needs = new List<SlotNeed>();
            PackagePlanner.Needs(MissionType.Strike, CheckVerdict.NeedSead, 1, false, 0, 0, needs);
            PackagePlanner.WithoutJammer(needs);
            Assert.DoesNotContain(needs, n => n.Role == MissionType.Soj || n.Alternative == MissionType.Soj);
            Assert.Contains(needs, n => n.Role == MissionType.Sead && n.MinCount == 1);
            Assert.Contains(needs, n => n.Role == MissionType.Strike);
        }

        // About the flanks of Cold Front (tracker #63): two front airbases 108 km apart, an enemy airbase before each, one airbase in the rear.
        private static readonly StationBase East = new StationBase(1, new XZ(47000, -21000));
        private static readonly StationBase West = new StationBase(2, new XZ(-52000, -64000));
        private static readonly StationBase Rear = new StationBase(3, new XZ(0, -110000));
        private static readonly StationBase EnemyEast = new StationBase(11, new XZ(50000, 45000));
        private static readonly StationBase EnemyWest = new StationBase(12, new XZ(-60000, 5000));

        [Fact]
        public void AwacsStationsStandOnBothFlanksOfAWideFront()
        {
            AwacsStation a = default, b = default;
            AwacsStations.Update(new[] { East, West, Rear }, new[] { EnemyEast, EnemyWest }, true, 80000, ref a, ref b);
            Assert.True(a.Valid && b.Valid);
            Assert.Equal(new[] { 1, 2 }, new[] { a.BaseId, b.BaseId }.OrderBy(x => x));
            Assert.True(XZ.Distance(a.Orbit, b.Orbit) >= 80000);

            AwacsStations.Update(new[] { East, West, Rear }, new[] { EnemyEast, EnemyWest }, false, 80000, ref a, ref b);
            Assert.True(a.Valid && !b.Valid); // not allowed
            AwacsStations.Update(new[] { East, West, Rear }, new[] { EnemyEast, EnemyWest }, true, 200000, ref a, ref b);
            Assert.True(a.Valid && !b.Valid); // the front is too narrow for two
            AwacsStations.Update(new[] { East }, new StationBase[0], true, 80000, ref a, ref b);
            Assert.False(a.Valid || b.Valid);
        }

        [Fact]
        public void ALoneAwacsStationStaysWhenAnotherFlankChanges()
        {
            AwacsStation a = default, b = default;
            AwacsStations.Update(new[] { East, West, Rear }, new[] { EnemyEast, EnemyWest }, false, 80000, ref a, ref b);
            int first = a.BaseId;
            XZ orbit = a.Orbit;
            // An enemy airbase appears 40 km from the other flank, then it is captured: both flanks are within the standoff.
            var near = first == 1 ? new StationBase(13, new XZ(-52000, -24000)) : new StationBase(13, new XZ(47000, 19000));
            AwacsStations.Update(new[] { East, West, Rear }, new[] { EnemyEast, EnemyWest, near }, false, 80000, ref a, ref b);
            Assert.Equal(first, a.BaseId);
            AwacsStations.Update(new[] { East, West, Rear, near }, new[] { EnemyEast, EnemyWest }, false, 80000, ref a, ref b);
            Assert.Equal(first, a.BaseId);
            Assert.True(XZ.Distance(orbit, a.Orbit) < 1.0);
        }

        [Fact]
        public void AnAwacsStationMovesOnlyWhenItsAirbaseIsLost()
        {
            AwacsStation a = default, b = default;
            AwacsStations.Update(new[] { East, West, Rear }, new[] { EnemyEast, EnemyWest }, true, 80000, ref a, ref b);
            int second = b.BaseId;
            StationBase kept = second == 1 ? East : West;
            StationBase lost = second == 1 ? West : East;
            AwacsStations.Update(new[] { kept, Rear }, new[] { EnemyEast, EnemyWest, lost }, true, 80000, ref a, ref b);
            Assert.True(a.Valid);
            Assert.NotEqual(lost.Id, a.BaseId);
            Assert.True(b.Valid ? b.BaseId == second && a.BaseId != second : a.BaseId == second); // the aircraft of the other flank is not called away

            // A far airbase whose front moved away: the lone station follows the front.
            a = new AwacsStation { Valid = true, BaseId = 3 };
            b = default;
            AwacsStations.Update(new[] { East, Rear }, new[] { EnemyEast }, false, 80000, ref a, ref b);
            Assert.Equal(1, a.BaseId);
        }

        // A narrow front: one front airbase, one in the rear 70 km behind it (tracker #73).
        private static readonly StationBase Front = new StationBase(1, new XZ(0, 0));
        private static readonly StationBase Back = new StationBase(2, new XZ(0, -70000));
        private static readonly StationBase Foe = new StationBase(11, new XZ(0, 70000));

        private static void Plan(StationBase[] own, StationBase[] enemy, HvtPoint[] hvts, ref AwacsStation a, ref AwacsStation b)
            => AwacsStations.Update(own, enemy, hvts, true, 80000, ref a, ref b);

        [Fact]
        public void OnANarrowFrontTheSecondAwacsWatchesTheRearHvts()
        {
            AwacsStation a = default, b = default;
            var factory = new XZ(40000, -60000);
            Plan(new[] { Front, Back }, new[] { Foe }, new[] { new HvtPoint(Front.Pos, 3), new HvtPoint(factory, 2) }, ref a, ref b);
            Assert.Equal(1, a.BaseId);
            Assert.True(b.Valid);
            Assert.Equal(AwacsStationKind.Hvt, b.Kind);
            Assert.True(XZ.Distance(b.Orbit, factory) < 1.0);

            AwacsStations.Update(new[] { Front, Back }, new[] { Foe }, new[] { new HvtPoint(factory, 2) }, false, 80000, ref a, ref b);
            Assert.True(a.Valid && !b.Valid); // no room for a second one
        }

        [Fact]
        public void NoSecondAwacsWhenTheFirstCoversEverything()
        {
            AwacsStation a = default, b = default;
            Plan(new[] { Front }, new[] { Foe }, new[] { new HvtPoint(Front.Pos, 3), new HvtPoint(new XZ(15000, 0), 2) }, ref a, ref b);
            Assert.True(a.Valid && !b.Valid);
        }

        [Fact]
        public void AWideFrontKeepsItsFlankAwacsUnlessTheRearIsWorthMore()
        {
            AwacsStation a = default, b = default;
            var own = new[] { East, West, Rear };
            var enemy = new[] { EnemyEast, EnemyWest };
            var hvts = new List<HvtPoint> { new HvtPoint(East.Pos, 3), new HvtPoint(West.Pos, 3), new HvtPoint(Rear.Pos, 3) };
            Plan(own, enemy, hvts.ToArray(), ref a, ref b);
            Assert.Equal(AwacsStationKind.Flank, b.Kind);
            Assert.Equal(new[] { 1, 2 }, new[] { a.BaseId, b.BaseId }.OrderBy(x => x));

            for (int i = 0; i < 5; i++)
            {
                hvts.Add(new HvtPoint(new XZ(-20000 + 10000 * i, -120000), 2)); // factories around the rear airbase
            }
            a = b = default;
            Plan(own, enemy, hvts.ToArray(), ref a, ref b);
            Assert.Equal(AwacsStationKind.Hvt, b.Kind);
            Assert.True(XZ.Distance(b.Orbit, Rear.Pos) < 30000);
        }

        [Fact]
        public void TheHvtAwacsFollowsAShipAndIgnoresSmallChanges()
        {
            AwacsStation a = default, b = default;
            var own = new[] { Front, Back };
            var enemy = new[] { Foe };
            var other = new HvtPoint(new XZ(-60000, -60000), 2);
            var ship = new XZ(60000, -60000);
            Plan(own, enemy, new[] { new HvtPoint(ship, 2) }, ref a, ref b);
            for (int i = 0; i < 20; i++)
            {
                ship = new XZ(ship.X, ship.Z - 1000);
                Plan(own, enemy, new[] { other, new HvtPoint(ship, 2) }, ref a, ref b);
                Assert.True(XZ.Distance(b.Orbit, ship) < 1.0);
            }
            // Much more to watch on the other side: now it moves.
            Plan(own, enemy, new[] { other, new HvtPoint(new XZ(-60000, -75000), 3), new HvtPoint(ship, 2) }, ref a, ref b);
            Assert.True(b.Orbit.X < 0);
        }

        [Fact]
        public void HangarsOfOneAirbaseCountOnce()
        {
            var hvts = new List<HvtPoint> { new HvtPoint(new XZ(50000, -60000), 3) };
            for (int i = 0; i < 30; i++)
            {
                hvts.Add(new HvtPoint(new XZ(50000 + 100 * i, -60000), 2));
            }
            var above = new AwacsStation { Valid = true, Orbit = new XZ(50000, -60000) };
            Assert.Equal(3f, AwacsStations.CoveredWeight(hvts, above, default, out float total));
            Assert.Equal(3f, total);
            Assert.Equal(0f, AwacsStations.CoveredWeight(hvts, default, default, out _));
        }

        [Fact]
        public void TheHvtAwacsStaysAwayFromEnemyAirbases()
        {
            AwacsStation a = default, b = default;
            var nearEnemy = new XZ(70000, 0);
            var foes = new[] { Foe, new StationBase(12, new XZ(70000, 40000)) };
            Plan(new[] { Front, Back }, foes, new[] { new HvtPoint(nearEnemy, 2) }, ref a, ref b);
            Assert.True(!b.Valid || foes.All(f => XZ.Distance(b.Orbit, f.Pos) >= 54000));
        }

        [Fact]
        public void AwacsOrbitKeepsItsDistanceToTheEnemy()
        {
            var own = new XZ(0, 0);
            Assert.Equal(60000, XZ.Distance(AwacsStations.OrbitOf(own, new XZ(0, 40000), new XZ(0, -100000)), new XZ(0, 40000)), 0);
            Assert.Equal(15000, AwacsStations.OrbitOf(own, new XZ(0, 100000), new XZ(0, -100000)).Z, 0);
            Assert.Equal(-15000, AwacsStations.OrbitOf(own, new XZ(0, 20000), own).Z, 0); // one airbase
        }
    }
}

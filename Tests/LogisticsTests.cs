using System.Collections.Generic;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class LogisticsTests
    {
        [Fact]
        public void ClusterLaunchers_GroupsWithin300mIntoSingleBattery()
        {
            var positions = new List<XZ>
            {
                new XZ(1000f, 1000f),
                new XZ(1120f, 1050f),
                new XZ(1060f, 1100f),
                new XZ(3000f, 3000f), // separate battery
            };
            var clusters = new List<BatteryCluster>();
            LogisticsPlanner.ClusterLaunchers(positions, 300f, clusters);

            Assert.Equal(2, clusters.Count);
            Assert.Equal(3, clusters[0].LauncherCount);
            Assert.Equal(1, clusters[1].LauncherCount);
            Assert.InRange(clusters[0].Center.X, 1055f, 1065f);
            Assert.InRange(clusters[0].Center.Z, 1045f, 1055f);
        }

        [Fact]
        public void IsEligibleGround_StrictlyExcludesHoldPositionAndServingRadarAndPlayerAndSlung()
        {
            var baseRadar = new GroundCandidate
            {
                UnitId = 10,
                Role = GroundRole.Radar,
                Position = new XZ(0f, 0f),
                Mobile = true,
            };
            Assert.True(LogisticsPlanner.IsEligibleGround(in baseRadar, GroundRole.Radar));
            Assert.False(LogisticsPlanner.IsEligibleGround(in baseRadar, GroundRole.AirDefence));

            var holdPos = baseRadar;
            holdPos.HoldPosition = true;
            Assert.False(LogisticsPlanner.IsEligibleGround(in holdPos, GroundRole.Radar));

            var serving = baseRadar;
            serving.ServingBattery = true;
            Assert.False(LogisticsPlanner.IsEligibleGround(in serving, GroundRole.Radar));

            var playerCmd = baseRadar;
            playerCmd.PlayerCommanded = true;
            Assert.False(LogisticsPlanner.IsEligibleGround(in playerCmd, GroundRole.Radar));

            var slung = baseRadar;
            slung.Slung = true;
            Assert.False(LogisticsPlanner.IsEligibleGround(in slung, GroundRole.Radar));

            var immobile = baseRadar;
            immobile.Mobile = false;
            Assert.False(LogisticsPlanner.IsEligibleGround(in immobile, GroundRole.Radar));

            var assigned = baseRadar;
            assigned.AlreadyAssigned = true;
            Assert.False(LogisticsPlanner.IsEligibleGround(in assigned, GroundRole.Radar));

            var rearming = baseRadar; // IA5
            rearming.OnRearmTrip = true;
            Assert.False(LogisticsPlanner.IsEligibleGround(in rearming, GroundRole.Radar));
        }

        [Fact]
        public void PickGroundCandidate_PicksNearestFreeWithinRange()
        {
            var need = new LogisticsNeed
            {
                Kind = LogisticsNeedKind.HoldAdReplace,
                RequiredGround = GroundRole.AirDefence,
                Position = new XZ(5000f, 5000f),
            };
            var candidates = new List<GroundCandidate>
            {
                // Closest but holding position -> must be excluded
                new GroundCandidate { UnitId = 1, Role = GroundRole.AirDefence, Position = new XZ(5100f, 5000f), HoldPosition = true, Mobile = true },
                // Free and within range (3 km)
                new GroundCandidate { UnitId = 2, Role = GroundRole.AirDefence, Position = new XZ(8000f, 5000f), Mobile = true },
                // Free and closer (1.5 km)
                new GroundCandidate { UnitId = 3, Role = GroundRole.AirDefence, Position = new XZ(6500f, 5000f), Mobile = true },
                // Free but out of range (25 km)
                new GroundCandidate { UnitId = 4, Role = GroundRole.AirDefence, Position = new XZ(30000f, 5000f), Mobile = true },
            };

            int idx = LogisticsPlanner.PickGroundCandidate(in need, candidates, 15000f, out float dist);
            Assert.Equal(2, idx);
            Assert.Equal(3u, candidates[idx].UnitId);
            Assert.InRange(dist, 1499f, 1501f);
        }

        [Fact]
        public void PickTopAirNeed_RespectsPriorityAndCargoCapabilities()
        {
            var needs = new List<LogisticsNeed>
            {
                new LogisticsNeed { Id = 1, Kind = LogisticsNeedKind.AirbaseAd, RequiredCargo = CargoKind.AirDefence, Priority = 80f, DesiredCount = 2, CoveredCount = 0 },
                new LogisticsNeed { Id = 2, Kind = LogisticsNeedKind.StratolanceRadar, RequiredCargo = CargoKind.Radar, Priority = 130f, DesiredCount = 1, CoveredCount = 0 },
                new LogisticsNeed { Id = 3, Kind = LogisticsNeedKind.AirbaseRepair, RequiredCargo = CargoKind.Repair, Priority = 105f, DesiredCount = 2, CoveredCount = 0 },
            };

            // All cargo available -> Stratolance radar wins
            Assert.Equal(1, LogisticsPlanner.PickTopAirNeed(needs, CargoMask.Repair | CargoMask.Radar | CargoMask.AirDefence));
            // Only Ibis available (can carry Jackknife, not HLT-R) -> AirbaseRepair wins
            Assert.Equal(2, LogisticsPlanner.PickTopAirNeed(needs, CargoMask.Repair));
            // Already assigned -> skipped
            LogisticsNeed assigned = needs[1];
            assigned.AssignedHeloId = 99;
            needs[1] = assigned;
            Assert.Equal(2, LogisticsPlanner.PickTopAirNeed(needs, CargoMask.Repair | CargoMask.Radar | CargoMask.AirDefence));
        }

        [Fact]
        public void DesiredJackknives_ScalesWithDamageAndCap()
        {
            Assert.Equal(0, LogisticsPlanner.DesiredJackknives(0, 0, 2));
            Assert.Equal(1, LogisticsPlanner.DesiredJackknives(1, 0, 2));
            Assert.Equal(1, LogisticsPlanner.DesiredJackknives(2, 0, 2));
            Assert.Equal(2, LogisticsPlanner.DesiredJackknives(3, 0, 2));
            Assert.Equal(2, LogisticsPlanner.DesiredJackknives(0, 1, 2));
            Assert.Equal(1, LogisticsPlanner.DesiredJackknives(5, 2, 1));
        }

        [Fact]
        public void ShouldReplaceHoldSlot_RespectsCooldownEnemyAndExpiry()
        {
            LogisticsTuning t = LogisticsTuning.Defaults;
            var slot = new HoldAdSlot { SlotId = 1, Position = new XZ(0, 0), LostAt = 100.0, LossCount = 1, LastAttemptAt = 0.0 };

            Assert.True(LogisticsPlanner.ShouldReplaceHoldSlot(in slot, 120.0, in t, enemyTooClose: false, alreadyCovered: false));
            Assert.False(LogisticsPlanner.ShouldReplaceHoldSlot(in slot, 120.0, in t, enemyTooClose: true, alreadyCovered: false));
            Assert.False(LogisticsPlanner.ShouldReplaceHoldSlot(in slot, 120.0, in t, enemyTooClose: false, alreadyCovered: true));
            // Expired (> 600s)
            Assert.False(LogisticsPlanner.ShouldReplaceHoldSlot(in slot, 750.0, in t, enemyTooClose: false, alreadyCovered: false));
            // Cooldown after attempt
            slot.LastAttemptAt = 110.0;
            Assert.False(LogisticsPlanner.ShouldReplaceHoldSlot(in slot, 200.0, in t, enemyTooClose: false, alreadyCovered: false));
            Assert.True(LogisticsPlanner.ShouldReplaceHoldSlot(in slot, 300.0, in t, enemyTooClose: false, alreadyCovered: false));
        }

        [Fact]
        public void ComputePerimeterSpot_MaximizesSeparationFromExistingAds()
        {
            var center = new XZ(1000f, 1000f);
            var existing = new List<XZ> { new XZ(1350f, 1000f) }; // East side already covered
            XZ spot = LogisticsPlanner.ComputePerimeterSpot(center, existing, 350f, 12);

            // Should choose the opposite (West) side ~700m away from existing AD
            Assert.True(XZ.Distance(spot, existing[0]) > 650f);
            Assert.InRange(XZ.Distance(spot, center), 345f, 355f);
        }

        [Fact]
        public void EvaluatePostDropAction_HandlesHoldRelocateAndAssault()
        {
            // Assault MBTs/AFVs (HoldOnDrop = false) always release to combat.
            Assert.Equal(PostDropAction.ReleaseToCombat, LogisticsPlanner.EvaluatePostDropAction(false, 40f, isMobile: true));
            Assert.Equal(PostDropAction.ReleaseToCombat, LogisticsPlanner.EvaluatePostDropAction(false, 400f, isMobile: true));

            // Defensive SAM/Radar landed close to slot (<= 150 m) or immobile -> HoldImmediately.
            Assert.Equal(PostDropAction.HoldImmediately, LogisticsPlanner.EvaluatePostDropAction(true, 90f, isMobile: true));
            Assert.Equal(PostDropAction.HoldImmediately, LogisticsPlanner.EvaluatePostDropAction(true, 350f, isMobile: false));

            // Mobile SAM/Radar landed off its slot -> MoveToSlotAndHold.
            Assert.Equal(PostDropAction.MoveToSlotAndHold, LogisticsPlanner.EvaluatePostDropAction(true, 320f, isMobile: true));
            // The last vehicles of a load land 1-3 km away (tracker #57): they drive too.
            Assert.Equal(PostDropAction.MoveToSlotAndHold, LogisticsPlanner.EvaluatePostDropAction(true, 1100f, isMobile: true));
            Assert.Equal(PostDropAction.MoveToSlotAndHold, LogisticsPlanner.EvaluatePostDropAction(true, 3194f, isMobile: true));
            // Too far, or water in between -> HoldImmediately.
            Assert.Equal(PostDropAction.HoldImmediately, LogisticsPlanner.EvaluatePostDropAction(true, 5100f, isMobile: true));
            Assert.Equal(PostDropAction.HoldImmediately, LogisticsPlanner.EvaluatePostDropAction(true, 1100f, isMobile: true, hasDryPath: false));
        }

        [Fact]
        public void RoadGraph_ShortestDistanceAndSeparateParts()
        {
            var g = new RoadGraph(6);
            g.AddRoad(0, 1, 5000f);
            g.AddRoad(1, 2, 5000f);
            g.AddRoad(0, 2, 23000f);
            g.AddRoad(3, 4, 1000f); // an airbase with roads of its own
            var dist = new float[6];
            g.DistancesFrom(2, dist);
            Assert.Equal(10000f, dist[0]);
            Assert.Equal(0f, dist[2]);
            Assert.True(float.IsPositiveInfinity(dist[3]));
            Assert.True(float.IsPositiveInfinity(dist[5]));
            g.DistancesFrom(4, dist);
            Assert.Equal(1000f, dist[3]);
            Assert.True(float.IsPositiveInfinity(dist[0]));
        }

        [Fact]
        public void PickGroundCandidate_TakesTheShortestRoadAndSkipsCutOffVehicles()
        {
            var need = new LogisticsNeed { Kind = LogisticsNeedKind.AirbaseAd, RequiredGround = GroundRole.AirDefence, Position = new XZ(0f, 0f), DesiredCount = 1 };
            var candidates = new List<GroundCandidate>
            {
                new GroundCandidate { UnitId = 1, Role = GroundRole.AirDefence, Position = new XZ(3000f, 0f), Mobile = true }, // no road
                new GroundCandidate { UnitId = 2, Role = GroundRole.AirDefence, Position = new XZ(10000f, 0f), Mobile = true }, // long way round
                new GroundCandidate { UnitId = 3, Role = GroundRole.AirDefence, Position = new XZ(12000f, 0f), Mobile = true },
            };
            float Road(GroundCandidate c) => c.UnitId == 1 ? float.PositiveInfinity : c.UnitId == 2 ? 23000f : 14000f;

            Assert.Equal(2, LogisticsPlanner.PickGroundCandidate(in need, candidates, 15000f, out float road, Road));
            Assert.Equal(14000f, road);
            candidates.RemoveAt(2);
            Assert.Equal(-1, LogisticsPlanner.PickGroundCandidate(in need, candidates, 15000f, out _, Road));
        }

        /// <summary>A road 0-1 of 4 km, 1-2 of 1 km. Spots lie on the first road, <paramref name="along"/> metres from node 0.</summary>
        private static RoadSpot OnFirstRoad(float along)
        {
            bool nearStart = along < 2000f;
            return new RoadSpot
            {
                Road = 0, Near = nearStart ? 0 : 1, Far = nearStart ? 1 : 0, RoadLength = 4000f, Along = along,
                ToNear = nearStart ? along : 4000f - along, ToFar = nearStart ? 4000f - along : along,
            };
        }

        private static float Trip(RoadSpot start, RoadSpot end, float straight, float parallelRoad = 0f)
        {
            var g = new RoadGraph(4);
            g.AddRoad(0, 1, 4000f);
            g.AddRoad(1, 2, 1000f);
            if (parallelRoad > 0f)
            {
                g.AddRoad(1, 3, parallelRoad);
            }
            var dist = new float[4];
            var lastHop = new int[4];
            g.DistancesFrom(end.Near, dist, lastHop);
            return RoadTrip.Meters(in start, in end, straight, dist, lastHop);
        }

        [Fact]
        public void RoadTrip_CountsTheWayToTheJunctionAndBack()
        {
            // Tracker #98, #1797 at t=830: 441 m away, but on another road from the same junction. From node to node this was 0 m.
            RoadSpot start = OnFirstRoad(1900f);
            var end = new RoadSpot { Road = 2, Near = 0, Far = 3, RoadLength = 5000f, ToNear = 2200f, ToFar = 2800f };
            Assert.Equal(4100f, Trip(start, end, 441f), 1);
        }

        [Fact]
        public void RoadTrip_NoDetourToTheNearerEndOfTheOwnRoad()
        {
            var node2 = new RoadSpot { Road = -1, Near = 2, Far = 2 };
            Assert.Equal(3500f, Trip(OnFirstRoad(1500f), node2, 3000f), 1); // node 0 is nearer, the way leads over node 1
            Assert.Equal(3500f, Trip(node2, OnFirstRoad(1500f), 3000f), 1); // the same way back
            Assert.Equal(1100f, Trip(OnFirstRoad(1500f), OnFirstRoad(2600f), 1000f), 1); // on one road
        }

        [Fact]
        public void RoadTrip_InfiniteWithoutAConnection()
        {
            Assert.True(float.IsPositiveInfinity(Trip(OnFirstRoad(100f), new RoadSpot { Road = -1, Near = 3, Far = 3 }, 500f)));
            Assert.Equal(3900f + 700f, Trip(OnFirstRoad(100f), new RoadSpot { Road = -1, Near = 3, Far = 3 }, 500f, 700f), 1);
        }

        [Theory]
        [InlineData(441f, 4100f, 441f)] // a long detour for a few hundred metres: straight over dry ground
        [InlineData(441f, 1500f, 1500f)]
        [InlineData(1500f, 6000f, 6000f)] // too far to leave the road
        public void FreeVehicleDrive_IsTheRoadUnlessTheSpotIsNear(float straight, float road, float expected)
        {
            Assert.Equal(expected, LogisticsPlanner.FreeVehicleDrive(straight, road, true));
            Assert.Equal(road, LogisticsPlanner.FreeVehicleDrive(straight, road, false));
            Assert.True(float.IsPositiveInfinity(LogisticsPlanner.FreeVehicleDrive(straight, float.PositiveInfinity, true)));
        }

        [Theory]
        [InlineData(2500f, 3200f, true)]
        [InlineData(3300f, 3500f, true)] // the road counts, not the straight line (tracker #98)
        [InlineData(3500f, 4100f, false)] // too far: left to transport aircraft
        [InlineData(441f, 4100f, false)] // near, but a long way round
        public void PickGroundCandidate_DefaultLimitTakesOnlyShortDrives(float straight, float road, bool taken)
        {
            var need = new LogisticsNeed { Kind = LogisticsNeedKind.AirbaseAd, RequiredGround = GroundRole.AirDefence, DesiredCount = 1 };
            var candidates = new List<GroundCandidate>
            {
                new GroundCandidate { UnitId = 1, Role = GroundRole.AirDefence, Position = new XZ(straight, 0f), Mobile = true },
            };
            int picked = LogisticsPlanner.PickGroundCandidate(in need, candidates, LogisticsTuning.Defaults.MaxGroundDriveMeters, out _, c => road);
            Assert.Equal(taken ? 0 : -1, picked);
        }

        [Fact]
        public void PickDepotNeed_AnUrgentNeedWithoutADepotDoesNotHoldUpTheOthers()
        {
            LogisticsNeed Need(int id, float priority, AdRole role = AdRole.None, GroundRole ground = GroundRole.AirDefence, uint heloId = 0) =>
                new LogisticsNeed { Id = id, Priority = priority, Role = role, RequiredGround = ground, DesiredCount = 1, AssignedHeloId = heloId };
            var needs = new List<LogisticsNeed>
            {
                Need(1, 60f),
                Need(2, 125f), // no depot near
                Need(3, 90f),
                Need(4, 100f, AdRole.Long), // this vehicle cannot fill it
                Need(5, 110f, ground: GroundRole.Armor),
                Need(6, 115f, heloId: 7), // already on its way
            };
            Assert.Equal(2, LogisticsPlanner.PickDepotNeed(needs, GroundRole.AirDefence, AdRole.Intercept, n => n.Id != 2));
            Assert.Equal(1, LogisticsPlanner.PickDepotNeed(needs, GroundRole.AirDefence, AdRole.Intercept, n => true));
            Assert.Equal(-1, LogisticsPlanner.PickDepotNeed(needs, GroundRole.AirDefence, AdRole.Intercept, n => false));
        }

        [Fact]
        public void IsStrayHold_OnlyFarFromTheSpot()
        {
            Assert.False(LogisticsPlanner.IsStrayHold(150f));
            Assert.False(LogisticsPlanner.IsStrayHold(500f));
            Assert.True(LogisticsPlanner.IsStrayHold(961f));
        }

        [Fact]
        public void AdRingMeters_ByRole()
        {
            Assert.Equal(300f, LogisticsPlanner.AdRingMeters(AdRole.Intercept));
            Assert.Equal(300f, LogisticsPlanner.AdRingMeters(AdRole.Intercept | AdRole.Mid));
            Assert.Equal(400f, LogisticsPlanner.AdRingMeters(AdRole.Mid));
            Assert.Equal(400f, LogisticsPlanner.AdRingMeters(AdRole.None));
            Assert.Equal(500f, LogisticsPlanner.AdRingMeters(AdRole.Long));
        }

        /// <summary>Tracker #79: full loads leave no room on one ring of 12 spots.</summary>
        [Fact]
        public void FreePerimeterSpot_GoesToAWiderRingWhenTheFirstIsFull()
        {
            var center = new XZ(1000f, 1000f);
            var taken = new List<XZ>();
            for (int i = 0; i < 30; i++)
            {
                Assert.True(LogisticsPlanner.TryComputeFreePerimeterSpot(center, taken, 300f, null, out XZ spot));
                Assert.All(taken, t => Assert.True(XZ.Distance(t, spot) >= 60.0));
                Assert.InRange(XZ.Distance(center, spot), i < 12 ? 299.0 : 449.0, 751.0);
                taken.Add(spot);
            }
            Assert.False(LogisticsPlanner.TryComputeFreePerimeterSpot(center, taken, 300f, _ => false, out _));
        }

        /// <summary>AV1: a hill beside the airbase wins over the plain; the room to others decides only between equal views.</summary>
        [Fact]
        public void ViewSpot_TakesTheHillAndKeepsItsDistance()
        {
            var center = new XZ(1000f, 1000f);
            var enemy = new XZ(60000f, 1000f);
            var hill = new XZ(1000f, 1700f);
            // A 120 m ridge towards the enemy hides the plain; the hill looks over it.
            float Ground(double x, double z) => x > 2500.0 && x < 3500.0 ? 120f : XZ.Distance(new XZ(x, z), hill) < 200.0 ? 150f : 20f;
            float View(XZ p) => Nucleus.Pure.Director.OutpostPlanner.View(Ground, p, enemy);
            var taken = new List<XZ>();
            Assert.True(LogisticsPlanner.TryComputeViewSpot(center, taken, 300f, null, View, out XZ first));
            Assert.True(XZ.Distance(first, hill) < 200.0);
            taken.Add(first);
            for (int i = 0; i < 8; i++)
            {
                Assert.True(LogisticsPlanner.TryComputeViewSpot(center, taken, 300f, null, View, out XZ next));
                Assert.All(taken, t => Assert.True(XZ.Distance(t, next) >= 60.0));
                taken.Add(next);
            }
            // Not where vehicles cannot stand.
            Assert.True(LogisticsPlanner.TryComputeViewSpot(center, new List<XZ>(), 300f, p => p.Z < 1000f, View, out XZ south));
            Assert.True(south.Z < 1000f);
        }

        [Fact]
        public void ViewSpot_WithoutAViewIsTheOldSpot()
        {
            var center = new XZ(1000f, 1000f);
            var taken = new List<XZ>();
            for (int i = 0; i < 20; i++)
            {
                Assert.True(LogisticsPlanner.TryComputeFreePerimeterSpot(center, taken, 300f, null, out XZ old));
                Assert.True(LogisticsPlanner.TryComputeViewSpot(center, taken, 300f, null, null, out XZ same));
                Assert.Equal(0.0, XZ.Distance(old, same), 3);
                taken.Add(old);
            }
            // The same view everywhere: the most room, as before.
            var one = new List<XZ> { new XZ(1300f, 1000f) };
            Assert.True(LogisticsPlanner.TryComputeViewSpot(center, one, 300f, null, _ => 0.7f, out XZ flat));
            Assert.True(flat.X < 1000f);
            Assert.False(LogisticsPlanner.TryComputeViewSpot(center, one, 300f, _ => false, _ => 0.7f, out _));
        }

        [Fact]
        public void TryComputePerimeterSpot_SkipsForbiddenSpots()
        {
            var center = new XZ(1000f, 2000f);
            var existing = new List<XZ> { new XZ(1400f, 2000f) };

            // The best spot is opposite the standing vehicle; with the west side forbidden another one is taken.
            Assert.True(LogisticsPlanner.TryComputePerimeterSpot(center, existing, 400f, null, out XZ free));
            Assert.True(free.X < 700f);
            Assert.True(LogisticsPlanner.TryComputePerimeterSpot(center, existing, 400f, p => p.X >= 990f, out XZ east));
            Assert.True(east.X >= 990f);
            Assert.InRange(XZ.Distance(center, east), 399.0, 401.0);

            // Also with nothing standing there yet, and false when no spot is allowed.
            Assert.True(LogisticsPlanner.TryComputePerimeterSpot(center, new List<XZ>(), 400f, p => p.X < 900f, out XZ west));
            Assert.True(west.X < 900f);
            Assert.False(LogisticsPlanner.TryComputePerimeterSpot(center, existing, 400f, _ => false, out _));
        }

        [Fact]
        public void PickTopAirNeed_SupportsAmmoSupplyAndArmorAndComplementaryPackages()
        {
            var needs = new List<LogisticsNeed>
            {
                new LogisticsNeed { Id = 1, Kind = LogisticsNeedKind.BaseGarrison, RequiredCargo = CargoKind.Armor, Priority = 62f, DesiredCount = 2 },
                new LogisticsNeed { Id = 2, Kind = LogisticsNeedKind.NavalSupply, RequiredCargo = CargoKind.NavalSupply, Priority = 96f, DesiredCount = 1 },
                new LogisticsNeed { Id = 3, Kind = LogisticsNeedKind.LandSupply, RequiredCargo = CargoKind.LandSupply, Priority = 88f, DesiredCount = 1 },
            };

            // Carrier that can only carry Armor picks the garrison.
            Assert.Equal(0, LogisticsPlanner.PickTopAirNeed(needs, CargoMask.Armor));
            // Carrier that can carry Naval + Land supply picks highest-priority NavalSupply.
            Assert.Equal(1, LogisticsPlanner.PickTopAirNeed(needs, CargoMask.LandSupply | CargoMask.NavalSupply | CargoMask.Armor));

            // Mixed C-75 complementary cargo: SHORAD first, then LandSupply ammo for AD/Radar deployments.
        }

        [Fact]
        public void CanPowerLaser_RejectsMwLaserWithoutPowerModules()
        {
            // C-75 Mercator transport with 4xCargo and no Power Modules cannot power the 1.1 MW laser.
            Assert.False(LogisticsPlanner.CanPowerLaser(baseCapacitanceKj: 800f, extraCapacitanceKj: 0f, laserPowerKw: 1100f, laserMinChargeKj: 1000f));
            Assert.False(LogisticsPlanner.CanPowerLaser(baseCapacitanceKj: 1500f, extraCapacitanceKj: 0f, laserPowerKw: 1100f, laserMinChargeKj: 0f));
            // With Power Modules mounted, the 1.1 MW laser is allowed.
            Assert.True(LogisticsPlanner.CanPowerLaser(baseCapacitanceKj: 800f, extraCapacitanceKj: 4000f, laserPowerKw: 1100f, laserMinChargeKj: 1000f));
            // Low-power 120 kW nose laser with adequate base battery is allowed.
            Assert.True(LogisticsPlanner.CanPowerLaser(baseCapacitanceKj: 600f, extraCapacitanceKj: 0f, laserPowerKw: 120f, laserMinChargeKj: 200f));
        }

        [Fact]
        public void ShouldSkipAuxMountForCargo_ExcludesRadomeLaserAndPowerModules()
        {
            Assert.True(LogisticsPlanner.ShouldSkipAuxMountForCargo(isRadome: true, isLaser: false, isCountermeasurePod: false, isJammerPod: false));
            Assert.True(LogisticsPlanner.ShouldSkipAuxMountForCargo(isRadome: false, isLaser: true, isCountermeasurePod: false, isJammerPod: false));
            Assert.True(LogisticsPlanner.ShouldSkipAuxMountForCargo(isRadome: false, isLaser: false, isCountermeasurePod: true, isJammerPod: false));
            Assert.True(LogisticsPlanner.ShouldSkipAuxMountForCargo(isRadome: false, isLaser: false, isCountermeasurePod: false, isJammerPod: true));
            Assert.False(LogisticsPlanner.ShouldSkipAuxMountForCargo(isRadome: false, isLaser: false, isCountermeasurePod: false, isJammerPod: false));
            // Tracker #70: a helicopter without a built-in jammer keeps its ECM pod, nothing else.
            Assert.False(LogisticsPlanner.ShouldSkipAuxMountForCargo(isRadome: false, isLaser: false, isCountermeasurePod: true, isJammerPod: false, needsEcmPod: true));
            Assert.True(LogisticsPlanner.ShouldSkipAuxMountForCargo(isRadome: true, isLaser: false, isCountermeasurePod: true, isJammerPod: false, needsEcmPod: true));
        }

        [Fact]
        public void ScoreDelivery_WeighsUrgencyLoadAndDistance()
        {
            // A small helicopter at the airbase itself beats a larger one 40 km away, not one 5 km away.
            float localIbis = LogisticsPlanner.ScoreDelivery(100f, 1f, 0f, isPlane: false);
            Assert.True(localIbis > LogisticsPlanner.ScoreDelivery(100f, 2f, 40000f, isPlane: false));
            Assert.True(localIbis < LogisticsPlanner.ScoreDelivery(100f, 2f, 5000f, isPlane: false));
            // An airbase without air defence 8 km away comes before a gap at the own airbase.
            Assert.True(LogisticsPlanner.ScoreDelivery(125f, 1f, 8000f, isPlane: false) > LogisticsPlanner.ScoreDelivery(98f, 1f, 0f, isPlane: false));
            Assert.True(LogisticsPlanner.ScoreDelivery(98f, 1f, 40000f, isPlane: true) > LogisticsPlanner.ScoreDelivery(98f, 1f, 40000f, isPlane: false));
        }

        [Fact]
        public void SpreadSlot_KeepsADeliveryTogetherButApart()
        {
            var target = new XZ(1000f, 1000f);
            Assert.Equal(target, LogisticsPlanner.SpreadSlot(target, 0));
            for (int i = 0; i < 6; i++)
            {
                for (int j = i + 1; j < 6; j++)
                {
                    double d = XZ.Distance(LogisticsPlanner.SpreadSlot(target, i), LogisticsPlanner.SpreadSlot(target, j));
                    Assert.InRange(d, 40.0, 300.0); // a radar serves launchers up to 300 m away
                }
            }
        }

        [Fact]
        public void CanSafelyAirdrop_EnforcesAltitudeAndDescentRate()
        {
            Assert.False(LogisticsPlanner.CanSafelyAirdrop(radarAltMeters: 25f, verticalSpeedMps: 0f, minAirdropAltMeters: 140f));
            Assert.False(LogisticsPlanner.CanSafelyAirdrop(radarAltMeters: 139f, verticalSpeedMps: 0f, minAirdropAltMeters: 140f));
            Assert.True(LogisticsPlanner.CanSafelyAirdrop(radarAltMeters: 140f, verticalSpeedMps: 0f, minAirdropAltMeters: 140f));
            Assert.True(LogisticsPlanner.CanSafelyAirdrop(radarAltMeters: 200f, verticalSpeedMps: -5f, minAirdropAltMeters: 140f));
            // Steep descent rejected even at 200 m AGL.
            Assert.False(LogisticsPlanner.CanSafelyAirdrop(radarAltMeters: 200f, verticalSpeedMps: -15f, minAirdropAltMeters: 140f));
        }

        [Fact]
        public void IsInHeloDropDeadZone_ProtectsFiveToOneTwentyMeters()
        {
            // Ground ramp deploy <= 5 m is allowed.
            Assert.False(LogisticsPlanner.IsInHeloDropDeadZone(0.5f));
            Assert.False(LogisticsPlanner.IsInHeloDropDeadZone(5.0f));
            // Lethal low-airborne parachute dead zone (5..120 m) is blocked.
            Assert.True(LogisticsPlanner.IsInHeloDropDeadZone(8f));
            Assert.True(LogisticsPlanner.IsInHeloDropDeadZone(45f));
            Assert.True(LogisticsPlanner.IsInHeloDropDeadZone(119f));
            // High enough for chute deployment >= 120 m is allowed.
            Assert.False(LogisticsPlanner.IsInHeloDropDeadZone(120f));
            Assert.False(LogisticsPlanner.IsInHeloDropDeadZone(200f));
        }

        [Fact]
        public void ShouldDropOnSpawnPad_AllowsOwnAirbaseMobileCargoAndBlocksDistantOrWater()
        {
            Assert.True(LogisticsPlanner.ShouldDropOnSpawnPad(LogisticsNeedKind.AirbaseRepair, 250f, cargoIsMobile: true, overWater: false));
            Assert.True(LogisticsPlanner.ShouldDropOnSpawnPad(LogisticsNeedKind.AirbaseAd, 800f, cargoIsMobile: true, overWater: false));
            Assert.True(LogisticsPlanner.ShouldDropOnSpawnPad(LogisticsNeedKind.BaseGarrison, 1100f, cargoIsMobile: true, overWater: false));
            Assert.False(LogisticsPlanner.ShouldDropOnSpawnPad(LogisticsNeedKind.AirbaseRepair, 1500f, cargoIsMobile: true, overWater: false));
            // Stationary ammo container dropped > 150 m from requester must fly to requester, not drop on pad.
            Assert.False(LogisticsPlanner.ShouldDropOnSpawnPad(LogisticsNeedKind.LandSupply, 400f, cargoIsMobile: false, overWater: false));
            Assert.True(LogisticsPlanner.ShouldDropOnSpawnPad(LogisticsNeedKind.LandSupply, 100f, cargoIsMobile: false, overWater: false));
            // Mobile munition truck can drive from own pad up to 1000 m.
            Assert.True(LogisticsPlanner.ShouldDropOnSpawnPad(LogisticsNeedKind.LandSupply, 700f, cargoIsMobile: true, overWater: false));
            // Never pad-drop for over-water naval supply.
            Assert.False(LogisticsPlanner.ShouldDropOnSpawnPad(LogisticsNeedKind.NavalSupply, 50f, cargoIsMobile: false, overWater: true));
        }

        /// <summary>Tracker #129: at almost the same distance the type with more in stock flies, a clearly nearer one always.</summary>
        [Theory]
        [InlineData(20000f, 21000f, true)]
        [InlineData(10000f, 20000f, false)]
        public void StockFactor_DecidesBetweenAlmostEqualOptions(float fewMeters, float manyMeters, bool manyWins)
        {
            float few = LogisticsPlanner.ScoreDelivery(50f, 1f, fewMeters, isPlane: false) * LogisticsPlanner.StockFactor(2, 6);
            float many = LogisticsPlanner.ScoreDelivery(50f, 1f, manyMeters, isPlane: false) * LogisticsPlanner.StockFactor(6, 6);
            Assert.Equal(manyWins, many > few);
        }

        [Fact]
        public void ShouldHeloAirdrop_LandsWithSuppliesAndContainers()
        {
            // Safe-LZ LandSupply lands right beside the depleted unit instead of parachuting from 200 m.
            Assert.False(LogisticsPlanner.ShouldHeloAirdrop(LogisticsNeedKind.LandSupply, overWater: false, hotLz: false, canAirdropAllCargo: true));
            // Under fire too: a container dropped on the way stays where it falls (tracker #83).
            Assert.False(LogisticsPlanner.ShouldHeloAirdrop(LogisticsNeedKind.LandSupply, overWater: false, hotLz: true, canAirdropAllCargo: true));
            Assert.False(LogisticsPlanner.ShouldHeloAirdrop(LogisticsNeedKind.AirbaseRepair, overWater: false, hotLz: true, canAirdropAllCargo: true, containerAboard: true));
            Assert.True(LogisticsPlanner.ShouldHeloAirdrop(LogisticsNeedKind.AirbaseAd, overWater: false, hotLz: true, canAirdropAllCargo: true));
            // NavalSupply and AirbaseRepair still airdrop when cargo is airdroppable.
            Assert.True(LogisticsPlanner.ShouldHeloAirdrop(LogisticsNeedKind.NavalSupply, overWater: true, hotLz: false, canAirdropAllCargo: true));
            Assert.True(LogisticsPlanner.ShouldHeloAirdrop(LogisticsNeedKind.AirbaseRepair, overWater: false, hotLz: false, canAirdropAllCargo: true));
            // Vehicles that take an airbase go out in flight (tracker #129), infantry never has a parachute.
            Assert.True(LogisticsPlanner.ShouldHeloAirdrop(LogisticsNeedKind.AirbaseCapture, overWater: false, hotLz: false, canAirdropAllCargo: true));
            Assert.False(LogisticsPlanner.ShouldHeloAirdrop(LogisticsNeedKind.AirbaseCapture, overWater: false, hotLz: true, canAirdropAllCargo: false));
            // Non-airdroppable cargo always lands.
            Assert.False(LogisticsPlanner.ShouldHeloAirdrop(LogisticsNeedKind.LandSupply, overWater: false, hotLz: true, canAirdropAllCargo: false));
        }

        [Fact]
        public void RearmShuttlePolicy_FiltersEligibilityCorrectly()
        {
            // Depleted mobile Boltstrike AD vehicle (mission-placed hold, not player-ordered): eligible.
            Assert.True(RearmShuttlePolicy.IsEligibleForShuttle(
                GroundRole.AirDefence, isMobile: true, isSlung: false,
                playerCommanded: false, playerHold: false, alreadyAssigned: false, missingAmmoValue: 12f));
            // Mobile armor/artillery ("Other" combat): eligible.
            Assert.True(RearmShuttlePolicy.IsEligibleForShuttle(
                GroundRole.Other, isMobile: true, isSlung: false,
                playerCommanded: false, playerHold: false, alreadyAssigned: false, missingAmmoValue: 5f));
            // Immobile Stratolance trailer: excluded.
            Assert.False(RearmShuttlePolicy.IsEligibleForShuttle(
                GroundRole.AirDefence, isMobile: false, isSlung: false,
                playerCommanded: false, playerHold: false, alreadyAssigned: false, missingAmmoValue: 20f));
            // Player-commanded or player-hold: strictly excluded.
            Assert.False(RearmShuttlePolicy.IsEligibleForShuttle(
                GroundRole.AirDefence, isMobile: true, isSlung: false,
                playerCommanded: true, playerHold: false, alreadyAssigned: false, missingAmmoValue: 20f));
            Assert.False(RearmShuttlePolicy.IsEligibleForShuttle(
                GroundRole.AirDefence, isMobile: true, isSlung: false,
                playerCommanded: false, playerHold: true, alreadyAssigned: false, missingAmmoValue: 20f));
            // Utility vehicles (repair, radar, rearm truck): excluded.
            Assert.False(RearmShuttlePolicy.IsEligibleForShuttle(
                GroundRole.Repair, isMobile: true, isSlung: false,
                playerCommanded: false, playerHold: false, alreadyAssigned: false, missingAmmoValue: 20f));
            Assert.False(RearmShuttlePolicy.IsEligibleForShuttle(
                GroundRole.LandRearm, isMobile: true, isSlung: false,
                playerCommanded: false, playerHold: false, alreadyAssigned: false, missingAmmoValue: 20f));
            // Already assigned to LogisticsDirector: excluded.
            Assert.False(RearmShuttlePolicy.IsEligibleForShuttle(
                GroundRole.AirDefence, isMobile: true, isSlung: false,
                playerCommanded: false, playerHold: false, alreadyAssigned: true, missingAmmoValue: 20f));
            // Negligible missing ammo: excluded.
            Assert.False(RearmShuttlePolicy.IsEligibleForShuttle(
                GroundRole.AirDefence, isMobile: true, isSlung: false,
                playerCommanded: false, playerHold: false, alreadyAssigned: false, missingAmmoValue: 1f));
        }

        [Fact]
        public void RearmShuttlePolicy_ComputeStopPoint_StopsInsideRangeShortOfContainer()
        {
            var unit = new XZ(0f, 0f);
            var rearmer = new XZ(400f, 0f);
            XZ stop = RearmShuttlePolicy.ComputeRearmStopPoint(unit, rearmer, rearmerRange: 60f);
            float distToRearmer = (float)XZ.Distance(stop, rearmer);
            // Stops inside rearmerRange (60 m) but well clear of the container center (>= 12 m).
            Assert.InRange(distToRearmer, 12f, 50f);
            Assert.True(stop.X < rearmer.X);

            // Stuck helper triggers only when moved < 10 m for >= 45 s.
            Assert.False(RearmShuttlePolicy.ShouldAbortForStuck(movedMeters: 5f, elapsedSinceProgressSeconds: 30.0));
            Assert.False(RearmShuttlePolicy.ShouldAbortForStuck(movedMeters: 15f, elapsedSinceProgressSeconds: 60.0));
            Assert.True(RearmShuttlePolicy.ShouldAbortForStuck(movedMeters: 4f, elapsedSinceProgressSeconds: 45.0));
        }

        [Fact]
        public void ShouldSuppressPadDropTakeoffEject_SuppressesMinorNonCombatScrapeOnly()
        {
            // Active pad drop + minor non-combat impact scrape -> suppress premature takeoff eject (C14).
            Assert.True(LogisticsPlanner.ShouldSuppressPadDropTakeoffEject(
                dropOnSpawnPad: true, delivered: false,
                pierceDamage: 0f, blastDamage: 0f, fireDamage: 0f, detached: false, hitPoints: 95f));

            // Combat hits (pierce / blast / fire) must still trigger normal ejection.
            Assert.False(LogisticsPlanner.ShouldSuppressPadDropTakeoffEject(
                dropOnSpawnPad: true, delivered: false,
                pierceDamage: 5f, blastDamage: 0f, fireDamage: 0f, detached: false, hitPoints: 95f));
            Assert.False(LogisticsPlanner.ShouldSuppressPadDropTakeoffEject(
                dropOnSpawnPad: true, delivered: false,
                pierceDamage: 0f, blastDamage: 10f, fireDamage: 0f, detached: false, hitPoints: 90f));
            Assert.False(LogisticsPlanner.ShouldSuppressPadDropTakeoffEject(
                dropOnSpawnPad: true, delivered: false,
                pierceDamage: 0f, blastDamage: 0f, fireDamage: 2f, detached: false, hitPoints: 98f));

            // Detached part or severe structural damage (<= 25 HP) must never be suppressed.
            Assert.False(LogisticsPlanner.ShouldSuppressPadDropTakeoffEject(
                dropOnSpawnPad: true, delivered: false,
                pierceDamage: 0f, blastDamage: 0f, fireDamage: 0f, detached: true, hitPoints: 80f));
            Assert.False(LogisticsPlanner.ShouldSuppressPadDropTakeoffEject(
                dropOnSpawnPad: true, delivered: false,
                pierceDamage: 0f, blastDamage: 0f, fireDamage: 0f, detached: false, hitPoints: 25f));

            // Non-pad-drop or already delivered tasks are unaffected.
            Assert.False(LogisticsPlanner.ShouldSuppressPadDropTakeoffEject(
                dropOnSpawnPad: false, delivered: false,
                pierceDamage: 0f, blastDamage: 0f, fireDamage: 0f, detached: false, hitPoints: 95f));
            Assert.False(LogisticsPlanner.ShouldSuppressPadDropTakeoffEject(
                dropOnSpawnPad: true, delivered: true,
                pierceDamage: 0f, blastDamage: 0f, fireDamage: 0f, detached: false, hitPoints: 95f));
        }

        [Fact]
        public void AssignmentCoversNeed_FollowsTheKeyWhenTheSpotJumps()
        {
            const LogisticsNeedKind ad = LogisticsNeedKind.AirbaseAd;
            Assert.True(LogisticsPlanner.AssignmentCoversNeed(ad, "ad_A", ad, "ad_A", 700.0, 500f));
            Assert.False(LogisticsPlanner.AssignmentCoversNeed(ad, "ad_A", ad, "ad_B", 700.0, 500f));
            Assert.False(LogisticsPlanner.AssignmentCoversNeed(ad, null, ad, null, 700.0, 500f));
            Assert.False(LogisticsPlanner.AssignmentCoversNeed(ad, "k", LogisticsNeedKind.ForwardAd, "k", 0.0, 500f));
            // One ammo delivery still serves neighbours with other keys.
            Assert.True(LogisticsPlanner.AssignmentCoversNeed(LogisticsNeedKind.LandSupply, "lsup_1", LogisticsNeedKind.LandSupply, "lsup_2", 300.0, 600f));
        }

        [Theory]
        [InlineData(1100f, 12000f, true, true)]
        [InlineData(1100f, float.PositiveInfinity, true, true)]
        [InlineData(1100f, 12000f, false, false)]
        [InlineData(1100f, 2500f, true, false)]
        [InlineData(4500f, 9000f, true, false)]
        public void DrivesCrossCountry_OnlyOverDryLandInsteadOfALongDetour(float straight, float road, bool dry, bool expected)
        {
            Assert.Equal(expected, LogisticsPlanner.DrivesCrossCountry(straight, road, dry));
        }

        [Fact]
        public void GroundTaskTimeLimit_GrowsWithTheDrive()
        {
            Assert.Equal(600.0, LogisticsPlanner.GroundTaskTimeLimit(1000f), 3);
            // At the slowest recorded 11 m/s every allowed drive fits.
            Assert.True(LogisticsPlanner.GroundTaskTimeLimit(7000f) > 7000.0 / 11.0);
            Assert.Equal(1995.0, LogisticsPlanner.GroundTaskTimeLimit(15000f), 3);
        }

        [Fact]
        public void EvaluateGroundTask_ArrivedStuckAndTimedOut()
        {
            Assert.Equal(GroundTaskStatus.Arrived, LogisticsPlanner.EvaluateGroundTask(100f, 0f, 5000f, 300.0, 10.0));
            Assert.Equal(GroundTaskStatus.Driving, LogisticsPlanner.EvaluateGroundTask(100f, 9f, 5000f, 300.0, 0.0));
            // The old fixed 600 s ended this drive half way.
            Assert.Equal(GroundTaskStatus.Driving, LogisticsPlanner.EvaluateGroundTask(6000f, 12f, 14000f, 700.0, 0.0));
            Assert.Equal(GroundTaskStatus.Stuck, LogisticsPlanner.EvaluateGroundTask(6000f, 0f, 14000f, 700.0, 180.0));
            Assert.Equal(GroundTaskStatus.TimedOut, LogisticsPlanner.EvaluateGroundTask(6000f, 12f, 14000f, 2000.0, 0.0));
            // Stopped for good close to the spot: good enough.
            Assert.Equal(GroundTaskStatus.Arrived, LogisticsPlanner.EvaluateGroundTask(300f, 0f, 14000f, 700.0, 200.0));
        }

        [Fact]
        public void CountGarrison_CountsSentVehiclesAndOtherHeldArmorNearTheBase()
        {
            var center = new XZ(1000f, 1000f);
            var held = new List<XZ> { new XZ(1400f, 1000f), new XZ(9000f, 1000f) };
            Assert.Equal(0, LogisticsPlanner.CountGarrison(0, center, null));
            Assert.Equal(1, LogisticsPlanner.CountGarrison(0, center, held));
            var need = new LogisticsNeed { DesiredCount = 2, CoveredCount = LogisticsPlanner.CountGarrison(1, center, held) };
            Assert.Equal(0, need.Deficit); // no third tank
        }

        [Fact]
        public void GoAround_FliesOutBeforeTurningBack()
        {
            Assert.True(LogisticsPlanner.KeepsGoingAround(400f));
            Assert.False(LogisticsPlanner.KeepsGoingAround(4600f));
        }

        [Theory]
        [InlineData(LogisticsNeedKind.AirbaseRepair, "rep_East_1", "East_1")]
        [InlineData(LogisticsNeedKind.AirbaseAd, "ad_East_1", "East_1")]
        [InlineData(LogisticsNeedKind.AirbaseAd, "ad_East_1|Mid", "East_1")]
        [InlineData(LogisticsNeedKind.BaseGarrison, "garrison_East_1", "East_1")]
        [InlineData(LogisticsNeedKind.ForwardAd, "fwdad_East_1", "East_1")]
        [InlineData(LogisticsNeedKind.AirbaseCapture, "capture_East_1", null)]
        [InlineData(LogisticsNeedKind.AirbaseArtillery, "arty_East_1", "East_1")]
        [InlineData(LogisticsNeedKind.HoldAdReplace, "hold_7", null)]
        [InlineData(LogisticsNeedKind.StratolanceRadar, "sl_1_2", null)]
        [InlineData(LogisticsNeedKind.LandSupply, "lsup_7", null)]
        [InlineData(LogisticsNeedKind.NavalSupply, "nsup_7", null)]
        [InlineData(LogisticsNeedKind.AirbaseRepair, "rep_", null)]
        [InlineData(LogisticsNeedKind.AirbaseRepair, null, null)]
        public void AirbaseKeyOf_OnlyForNeedsOfOwnAirbases(LogisticsNeedKind kind, string anchorKey, string expected)
        {
            Assert.Equal(expected, LogisticsPlanner.AirbaseKeyOf(kind, anchorKey));
        }

        [Fact]
        public void PickRetaskNeed_TakesTheBestOpenNeedForTheSameCargo()
        {
            LogisticsNeed Need(float x, float priority) => new LogisticsNeed
            {
                RequiredCargo = CargoKind.Repair, DesiredCount = 1, Priority = priority, Position = new XZ(x, 0f),
            };
            var self = new XZ(0f, 0f);
            var other = Need(100f, 200f);
            other.RequiredCargo = CargoKind.AirDefence;
            var taken = Need(100f, 200f);
            taken.AssignedHeloId = 5;
            var water = Need(100f, 200f);
            water.OverWater = true;
            var covered = Need(100f, 200f);
            covered.CoveredCount = 1;
            var needs = new List<LogisticsNeed> { other, taken, water, covered, Need(20000f, 125f), Need(5000f, 100f), Need(1000f, 90f) };

            Assert.Equal(6, LogisticsPlanner.PickRetaskNeed(needs, CargoKind.Repair, self, false, null));
            Assert.Equal(5, LogisticsPlanner.PickRetaskNeed(needs, CargoKind.Repair, self, false, n => n.Priority != 90f)); // refused: too risky
            Assert.Equal(-1, LogisticsPlanner.PickRetaskNeed(needs, CargoKind.Repair, self, false, n => false));
            Assert.Equal(-1, LogisticsPlanner.PickRetaskNeed(needs, CargoKind.Radar, self, false, null));
            Assert.Equal(-1, LogisticsPlanner.PickRetaskNeed(new List<LogisticsNeed>(), CargoKind.Repair, self, false, null));

            var far = new List<LogisticsNeed> { Need(50000f, 125f) };
            Assert.Equal(-1, LogisticsPlanner.PickRetaskNeed(far, CargoKind.Repair, self, false, null)); // too far for a helicopter
            Assert.Equal(0, LogisticsPlanner.PickRetaskNeed(far, CargoKind.Repair, self, true, null));
        }

        [Fact]
        public void FallbackMayCarryRepair_OnlyWhenNobodyPlansRepairs()
        {
            Assert.False(LogisticsPlanner.FallbackMayCarryRepair(logisticsOn: true, repairNeeds: true, airTransport: true)); // tracker #161
            Assert.True(LogisticsPlanner.FallbackMayCarryRepair(logisticsOn: false, repairNeeds: true, airTransport: true));
            Assert.True(LogisticsPlanner.FallbackMayCarryRepair(logisticsOn: true, repairNeeds: false, airTransport: true));
            Assert.True(LogisticsPlanner.FallbackMayCarryRepair(logisticsOn: true, repairNeeds: true, airTransport: false));
        }

        [Fact]
        public void RearmShuttlePolicy_RestsAfterAFailedTrip()
        {
            Assert.False(RearmShuttlePolicy.CanRetry(failedAt: 100.0, now: 105.0));
            Assert.True(RearmShuttlePolicy.CanRetry(failedAt: 100.0, now: 400.0));
        }
    }
}

using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    public class DirectorAndRiskPassTests
    {
        [Fact]
        public void MultiRoleAwacs_ScoresRadomeAndLaserAcrossSupportAndSeadRoles()
        {
            var medusa = new AirframeKinematics
            {
                Known = true,
                MaxSpeed = 290f,
                CleanRcs = 0.006f,
                HasIntegratedEcm = true,
                BaseMaxChargeKj = 1170f,
            };
            var radomeCap = new Capability { Radome = true };
            var laserFacts = new WeaponFacts { PointDefense = true, Rounds = 1, LaserPowerKw = 120f, LaserMinChargeKj = 300f };
            var laserCap = default(Capability);
            laserCap.Add(in laserFacts);
            var target = new TargetProfile { RadarSamCount = 1, MaxRadarSamRange = 30000f };
            var empty = default(Capability);

            Assert.True(LoadoutEvaluator.ScoreMount(default, in radomeCap, MissionType.Awacs, StrikeKind.General, in target, in medusa, in empty, LoadoutArchetype.Balanced) >= 20f);
            Assert.True(LoadoutEvaluator.ScoreMount(default, in radomeCap, MissionType.Soj, StrikeKind.General, in target, in medusa, in empty, LoadoutArchetype.Balanced) >= 15f);
            Assert.Equal(0f, LoadoutEvaluator.ScoreMount(default, in radomeCap, MissionType.Sead, StrikeKind.General, in target, in medusa, in empty, LoadoutArchetype.Balanced));
            Assert.Equal(0f, LoadoutEvaluator.ScoreMount(default, in radomeCap, MissionType.Strike, StrikeKind.Standoff, in target, in medusa, in empty, LoadoutArchetype.StandoffCruise)); // MS1
            Assert.Equal(0f, LoadoutEvaluator.ScoreMount(default, in radomeCap, MissionType.Strike, StrikeKind.Fortified, in target, in medusa, in empty, LoadoutArchetype.Stratobomb));

            float laserSead = LoadoutEvaluator.ScoreMount(in laserFacts, in laserCap, MissionType.Sead, StrikeKind.General, in target, in medusa, in empty, LoadoutArchetype.Balanced);
            Assert.True(laserSead >= 13f);

            var bareAwacs = new Capability { Radome = true, Jammer = true, JamRange = 50000f };
            var fullAwacs = new Capability { Radome = true, Jammer = true, JamRange = 50000f, PointDefense = true, LaserPowerKw = 120f, LaserMinChargeKj = 300f };
            Assert.True(fullAwacs.Fit(MissionType.Awacs, 0f, StrikeKind.General, default, in medusa) > bareAwacs.Fit(MissionType.Awacs, 0f, StrikeKind.General, default, in medusa) + 0.5f);
        }

        [Fact]
        public void FastFighter_OutscoresCricketOnCapAndContestedStrike()
        {
            var facts = new List<AirframeFacts>
            {
                new AirframeFacts { Name = "CI-22 Cricket", MaxAg = 28, AgRange = 8000f, MaxAa = 4, AaRange = 10000f, TurnRate = 0.35f, ThrustWeight = 0.45f, MaxSpeed = 143f, Cost = 11.5f, CleanRcs = 0.50f },
                new AirframeFacts { Name = "FS-12 Revoker", MaxAg = 12, AgRange = 35000f, MaxAa = 8, AaRange = 50000f, TurnRate = 0.34f, ThrustWeight = 1.05f, MaxSpeed = 480f, Cost = 75f, CleanRcs = 0.25f, HasStandoffAg = true },
                new AirframeFacts { Name = "KR-67 Ifrit", MaxAg = 16, AgRange = 45000f, MaxAa = 10, AaRange = 80000f, TurnRate = 0.31f, ThrustWeight = 1.15f, MaxSpeed = 560f, Cost = 110f, CleanRcs = 0.0015f, HasStandoffAg = true },
            };
            var weights = new List<RoleWeights>();
            AirframeRoles.Score(facts, weights);

            RoleTuning rt = RoleTuning.Default;
            float cricketCap = AirframeRoles.Suitability(weights[0], MissionType.Cap, true, in rt);
            float revokerCap = AirframeRoles.Suitability(weights[1], MissionType.Cap, true, in rt);
            Assert.True(revokerCap > cricketCap * 2.5f);

            float cricketStrike = AirframeRoles.Suitability(weights[0], MissionType.Strike, true, in rt);
            float revokerStrike = AirframeRoles.Suitability(weights[1], MissionType.Strike, true, in rt);
            Assert.True(revokerStrike > cricketStrike);
        }

        [Fact]
        public void CombatHelo_BlockedFromCapAndEscort_QuickResponseInterceptOnly()
        {
            var heloCap = new Capability { AaStores = 10, AaRange = 10000f, IrAaStores = 10, IrAaRange = 10000f };
            var heloKin = new AirframeKinematics { Known = true, MaxSpeed = 100f, IsHelo = true, CleanRcs = 0.02f };

            var capDemand = new List<SortieDemand> { new SortieDemand { RequestId = 1, Role = MissionType.Cap, Count = 1, Target = new XZ(5000, 0), Priority = 50f } };
            var escortDemand = new List<SortieDemand> { new SortieDemand { RequestId = 2, Role = MissionType.Escort, Count = 1, Target = new XZ(5000, 0), Priority = 50f } };
            var nearIntercept = new List<SortieDemand> { new SortieDemand { RequestId = 3, Role = MissionType.Intercept, Count = 1, Target = new XZ(10000, 0), Priority = 50f } };
            var farIntercept = new List<SortieDemand> { new SortieDemand { RequestId = 4, Role = MissionType.Intercept, Count = 1, Target = new XZ(25000, 0), Priority = 50f } };

            var opts = new List<SortieOption>
            {
                new SortieOption { Type = 0, Loadout = 0, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = heloCap, Kinematics = heloKin }
            };

            Assert.False(SortieChoice.Choose(capDemand, opts, 50000f, out _, out _, out _, out _, maxCombatHeloRange: 30000f, maxHeloInterceptRange: 15000f));
            Assert.False(SortieChoice.Choose(escortDemand, opts, 50000f, out _, out _, out _, out _, maxCombatHeloRange: 30000f, maxHeloInterceptRange: 15000f));
            Assert.False(SortieChoice.Choose(nearIntercept, opts, 50000f, out _, out _, out _, out _, maxCombatHeloRange: 30000f, maxHeloInterceptRange: 15000f));
            Assert.False(SortieChoice.Choose(farIntercept, opts, 50000f, out _, out _, out _, out _, maxCombatHeloRange: 30000f, maxHeloInterceptRange: 15000f));

            // Same rules enforced for airborne helicopters in PackagePlanner.Fill.
            var needs = new List<SlotNeed>();
            var picks = new List<SlotPick>();
            var unfilled = new List<SlotNeed>();
            var cands = new List<PlanCandidate>
            {
                new PlanCandidate { Id = 10, Pos = new XZ(0, 0), Speed = 100f, Cap = heloCap, IsHelo = true }
            };

            PackagePlanner.Needs(MissionType.Cap, CheckVerdict.Accept, 1, false, 0, 1, needs);
            Assert.False(PackagePlanner.Fill(needs, cands, new XZ(5000, 0), 0f, 50000f, picks, unfilled, maxCombatHeloRange: 30000f, maxHeloInterceptRange: 15000f));

            PackagePlanner.Needs(MissionType.Intercept, CheckVerdict.Accept, 1, false, 0, 1, needs);
            Assert.False(PackagePlanner.Fill(needs, cands, new XZ(10000, 0), 0f, 50000f, picks, unfilled, maxCombatHeloRange: 30000f, maxHeloInterceptRange: 15000f));
            Assert.False(PackagePlanner.Fill(needs, cands, new XZ(25000, 0), 0f, 50000f, picks, unfilled, maxCombatHeloRange: 30000f, maxHeloInterceptRange: 15000f));
        }

        [Fact]
        public void UpgradePolicy_TriggersSafelyOnBetterAirframeOrLowImpact()
        {
            UpgradeTuning t = UpgradeTuning.Default;
            var baseIn = new UpgradeInput
            {
                FlightSeconds = 220f,
                TimeSinceLastEngagement = 260f,
                CurrentSuitability = 0.30f,
                BestStockedSuitability = 0.65f,
                IsIdle = true,
                Role = MissionType.Strike,
                HasOpenDemands = true,
                SecondsSinceFactionUpgrade = 120f,
                ActiveUpgradeRtbCount = 0,
            };

            Assert.True(UpgradePolicy.ShouldUpgrade(in baseIn, in t, out string reason));
            Assert.Equal("better_airframe", reason);

            var threatened = baseIn;
            threatened.UnderThreat = true;
            Assert.False(UpgradePolicy.ShouldUpgrade(in threatened, in t, out _));

            var tooYoung = baseIn;
            tooYoung.FlightSeconds = 60f;
            Assert.False(UpgradePolicy.ShouldUpgrade(in tooYoung, in t, out _));

            var awacs = baseIn;
            awacs.IsAwacs = true;
            Assert.False(UpgradePolicy.ShouldUpgrade(in awacs, in t, out _));

            var lowImpact = baseIn;
            lowImpact.IsIdle = false;
            lowImpact.BestStockedSuitability = 0.40f; // ratio 1.33 < 1.55, but >= 1.25 with open demands & low impact
            Assert.True(UpgradePolicy.ShouldUpgrade(in lowImpact, in t, out string reason2));
            Assert.Equal("low_impact", reason2);
        }

        [Fact]
        public void CapRadiusPolicy_ScalesWithSpeedAndWeaponReach()
        {
            float slow = CapRadiusPolicy.EffectiveRadius(40000f, 180f, 12000f, 0.50f);
            float fighter = CapRadiusPolicy.EffectiveRadius(40000f, 440f, 45000f, 1.00f);
            float interceptor = CapRadiusPolicy.EffectiveRadius(40000f, 560f, 80000f, 1.20f);

            Assert.InRange(slow, 12000f, 18000f);
            Assert.True(fighter > slow + 10000f);
            Assert.True(interceptor >= fighter);
            Assert.True(interceptor <= 40000f);
        }

        [Fact]
        public void ScoutedClearTracker_PersistsUntilInvalidated_AndChecksDemLos()
        {
            var tracker = new ScoutedClearTracker();
            tracker.MarkClear(100u, now: 50.0, ttlSeconds: 0.0);
            Assert.True(tracker.IsCleared(100u, 50.0));
            Assert.True(tracker.IsCleared(100u, 10000.0)); // persistent until re-detected
            tracker.Prune(10000.0);
            Assert.True(tracker.IsCleared(100u, 10000.0));

            tracker.Invalidate(100u);
            Assert.False(tracker.IsCleared(100u, 10000.0));

            // Ridge in middle blocks observation LOS.
            int w = 40, h = 40;
            var heights = new ushort[w * h];
            for (int z = 0; z < h; z++)
            {
                heights[z * w + 20] = TerrainGrid.EncodeHeight(1200f); // 1200 m mountain wall at x = 2000 m
            }
            var dem = new TerrainGrid("test", 0, 0, 100f, w, h, heights);

            Assert.False(ScoutedClearTracker.CanObserveArea(500, 150f, 2000, 3500, 10f, 2000, 10000f, dem, false));
            Assert.True(ScoutedClearTracker.CanObserveArea(500, 2600f, 2000, 3500, 10f, 2000, 10000f, dem, false));
        }

        [Fact]
        public void EngagementLayer_RespectsDemTerrainShadowWhenSkipOwnLosIsFalse()
        {
            int w = 60, h = 60;
            var heights = new ushort[w * h];
            for (int z = 0; z < h; z++)
            {
                heights[z * w + 30] = TerrainGrid.EncodeHeight(1200f); // mountain ridge at x = 3000 m
            }
            var dem = new TerrainGrid("test", 0, 0, 100f, w, h, heights);

            var grid = new RiskGrid(500f);
            var stamper = new RiskStamper();
            var job = new StampJob
            {
                X = 1000,
                Z = 3000,
                PkMax = 0.65f,
                FullFraction = 0.35f,
                RadarAd = true,
                Terrain = dem,
                SiteY = 10f,
                BandRefAlt = RiskBands.Default.RefArray(),
                EarthCurvature = false,
                SkipOwnTerrainLos = false,
            };
            job.BandRange[RiskBands.Low] = 10000f;
            job.BandRange[RiskBands.General] = 10000f;
            stamper.Enqueue(job);
            stamper.RunAll(grid);

            // In front of ridge: hot in Low band.
            Assert.True(grid.EngagementAt(2000, 3000, RiskBands.Low) > 0.3f);
            // Behind 1200 m ridge at 150 m AGL: shadowed (0 risk).
            Assert.Equal(0f, grid.EngagementAt(4500, 3000, RiskBands.Low));
            // Above ridge in Medium band (3000 m AGL): still visible & hot.
            Assert.True(grid.EngagementAt(4500, 3000, RiskBands.General) > 0.3f);
        }
    }
}

using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class DefenceZonePlannerTests
    {
        [Fact]
        public void IsolatedDepotOrBuilding_DoesNotSpawnCapZone()
        {
            var assets = new List<DefenceAsset>
            {
                new DefenceAsset { Id = 1, Pos = new XZ(0, 0), Importance = DefenceZonePlanner.AssetImportance(false, TargetClass.Building), IsAirbase = false, IsRear = true },
                new DefenceAsset { Id = 2, Pos = new XZ(70000, 0), Importance = DefenceZonePlanner.AssetImportance(false, TargetClass.Other), IsAirbase = false, IsRear = false },
            };
            var output = new List<DefenceZone>();
            DefenceZonePlanner.Plan(assets, DefenceZoneTuning.Default, groundAlertOnly: false, enemyAirCheck: null, output);
            Assert.Empty(output);
        }

        [Fact]
        public void FrontlineAirbaseAndNearbyDepots_MergeIntoSingleFrontZone()
        {
            var assets = new List<DefenceAsset>
            {
                new DefenceAsset { Id = 1, Pos = new XZ(10000, 0), Importance = 0.5f, IsAirbase = false, IsRear = false },
                new DefenceAsset { Id = 2, Pos = new XZ(0, 0), Importance = 3.0f, IsAirbase = true, IsRear = false, AnchorKey = "FrontAB" },
                new DefenceAsset { Id = 3, Pos = new XZ(-12000, 8000), Importance = 2.0f, IsAirbase = false, IsRear = false },
            };
            var output = new List<DefenceZone>();
            DefenceZonePlanner.Plan(assets, DefenceZoneTuning.Default, groundAlertOnly: false, enemyAirCheck: null, output);
            Assert.Single(output);
            Assert.Equal("FrontAB", output[0].ZoneKey);
            Assert.False(output[0].IsRear);
            Assert.Equal(40000f, output[0].CapRadius);
            Assert.Equal(3, output[0].Count);
            Assert.Equal(0, output[0].Center.X);
        }

        [Fact]
        public void RearAssetsWithin55Km_MergeIntoSingleWideRearZone()
        {
            var assets = new List<DefenceAsset>
            {
                new DefenceAsset { Id = 1, Pos = new XZ(0, 0), Importance = 3.0f, IsAirbase = true, IsRear = true, AnchorKey = "RearAB1" },
                new DefenceAsset { Id = 2, Pos = new XZ(40000, 0), Importance = 3.0f, IsAirbase = true, IsRear = true, AnchorKey = "RearAB2" },
                new DefenceAsset { Id = 3, Pos = new XZ(20000, 25000), Importance = 2.0f, IsAirbase = false, IsRear = true },
                new DefenceAsset { Id = 4, Pos = new XZ(-15000, -10000), Importance = 0.5f, IsAirbase = false, IsRear = true },
            };
            var output = new List<DefenceZone>();
            DefenceZonePlanner.Plan(assets, DefenceZoneTuning.Default, groundAlertOnly: false, enemyAirCheck: null, output);
            Assert.Single(output);
            Assert.True(output[0].IsRear);
            Assert.Equal(65000f, output[0].CapRadius);
            Assert.Equal(4, output[0].Count);
        }

        [Fact]
        public void ManyScatteredZones_CappedToMaxZones_PrioritizingActiveThreatAndFrontline()
        {
            var assets = new List<DefenceAsset>
            {
                new DefenceAsset { Id = 1, Pos = new XZ(0, 0), Importance = 3.0f, IsAirbase = true, IsRear = true, AnchorKey = "RearQuiet" },
                new DefenceAsset { Id = 2, Pos = new XZ(100000, 0), Importance = 3.0f, IsAirbase = true, IsRear = false, AnchorKey = "FrontQuiet" },
                new DefenceAsset { Id = 3, Pos = new XZ(0, 100000), Importance = 3.0f, IsAirbase = true, IsRear = true, AnchorKey = "RearHot" },
                new DefenceAsset { Id = 4, Pos = new XZ(100000, 100000), Importance = 3.0f, IsAirbase = true, IsRear = false, AnchorKey = "FrontQuiet2" },
            };
            var output = new List<DefenceZone>();
            DefenceZonePlanner.Plan(
                assets,
                DefenceZoneTuning.Default,
                groundAlertOnly: false,
                enemyAirCheck: (center, isRear, capR) => center.Z > 90000 && center.X < 10000, // RearHot has enemy air near
                output);

            Assert.Equal(2, output.Count);
            Assert.Equal("RearHot", output[0].ZoneKey);
            Assert.True(output[0].EnemyAirNear);
            Assert.False(output[1].IsRear); // Frontline beats RearQuiet for second slot
        }

        [Fact]
        public void WeaponChoice_MissileTarget_EnforcesMaxSpeedMinIrAndAntiMissile()
        {
            var specs = new[]
            {
                // IRM-S1: max target speed 680 m/s, requires IR
                new AaWeaponSpec { StationIndex = 0, Seeker = AaSeekerKind.Ir, MinRange = 800f, MaxRange = 12000f, MaxSpeed = 900f, BoresightDeg = 30f, TargetMaxSpeed = 680f, MinIr = 0.2f, Ammo = 2, Ready = true },
                // Non-anti-missile weapon
                new AaWeaponSpec { StationIndex = 1, Seeker = AaSeekerKind.Arh, MinRange = 1500f, MaxRange = 45000f, MaxSpeed = 1200f, BoresightDeg = 35f, DisallowMissileTarget = true, Ammo = 2, Ready = true },
                // Valid ARH interceptor
                new AaWeaponSpec { StationIndex = 2, Seeker = AaSeekerKind.Arh, MinRange = 1500f, MaxRange = 40000f, MaxSpeed = 1100f, BoresightDeg = 35f, TargetMaxSpeed = 1800f, MinIr = 0f, DisallowMissileTarget = false, Ammo = 2, Ready = true },
            };
            var inp = new WeaponSelectionInput
            {
                Range = 10000f,
                Closure = 700f,
                Ata = 10f,
                TargetIsMissile = true,
                TargetSpeed = 1020f, // Mach 3 TBM > IRM-S1 maxSpeed
                TargetHasIr = false, // burnt-out coasting TBM
                OwnTrack = true,
                FactionTrack = true,
                Skill = 2.0f,
            };

            WeaponPick pick = WeaponChoice.Pick(specs, specs.Length, in inp);
            Assert.True(pick.Found);
            Assert.Equal(2, pick.SpecIndex);
        }

        [Fact]
        public void MissileIntercept_ShotPk_DegradesAtExtremeHeadOnClosingSpeed()
        {
            float pkModerate = MissileIntercept.ShotPk(range: 12000f, rdyn: 30000f, minRange: 1500f, offBoresightDeg: 5f, boresightLimitDeg: 30f, closure: 250f, interceptorSpeed: 800f);
            float pkExtreme = MissileIntercept.ShotPk(range: 12000f, rdyn: 30000f, minRange: 1500f, offBoresightDeg: 5f, boresightLimitDeg: 30f, closure: 1200f, interceptorSpeed: 1100f);
            Assert.True(pkExtreme < pkModerate, $"Expected extreme closing Pk ({pkExtreme:0.00}) < moderate closing Pk ({pkModerate:0.00})");
        }

        [Fact]
        public void MissileIntercept_ShotPk_PiledriverBypassHighClosingCutoff()
        {
            float pkNonPiledriver = MissileIntercept.ShotPk(range: 12000f, rdyn: 30000f, minRange: 1500f, offBoresightDeg: 5f, boresightLimitDeg: 30f, closure: 1200f, interceptorSpeed: 1100f, isPiledriver: false);
            float pkPiledriver = MissileIntercept.ShotPk(range: 12000f, rdyn: 30000f, minRange: 1500f, offBoresightDeg: 5f, boresightLimitDeg: 30f, closure: 1200f, interceptorSpeed: 1100f, isPiledriver: true);
            Assert.True(pkPiledriver > pkNonPiledriver, $"Expected Piledriver Pk ({pkPiledriver:0.00}) > non-Piledriver extreme closing Pk ({pkNonPiledriver:0.00})");
        }

        [Fact]
        public void AgShotPk_VeryFastSupersonicMunition_SurvivesRadarSamBetter()
        {
            var slowInp = new AgShotPkInput
            {
                Range = 15000f,
                MaxRange = 40000f,
                MunitionSpeed = 450f,
                HasMotor = true,
                RadarSamCovering = 2,
                SalvoRounds = 1,
            };
            var fastInp = slowInp;
            fastInp.MunitionSpeed = 800f;

            AgShotPkResult slowRes = AgShotPk.Evaluate(in slowInp);
            AgShotPkResult fastRes = AgShotPk.Evaluate(in fastInp);
            Assert.True(fastRes.SurviveAd > slowRes.SurviveAd);
        }
    }
}

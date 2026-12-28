using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>
    /// Tracker #108: heavy bombers with a full load of standoff missiles. The numbers of the upgrade tests are those of Darkreach #4201 in the
    /// trace 20261224_094419 (0.22.11): 239 s of taxiing, then sent home 0.05 s after it got its strike.
    /// </summary>
    public sealed class StandoffVolleyTests
    {
        private static UpgradeInput Striker(double now, double spawned, double airborne, bool unfired) => new UpgradeInput
        {
            Role = MissionType.Strike,
            FlightSeconds = UpgradePolicy.SinceTakeoff(now, spawned, airborne, spawned),
            TimeSinceLastEngagement = UpgradePolicy.SinceTakeoff(now, spawned, airborne, spawned),
            HasUnfiredStrikeStores = unfired,
            CurrentSuitability = 0.12f,
            BestStockedSuitability = 0.80f,
            HasOpenDemands = true,
            SecondsSinceFactionUpgrade = 500f,
        };

        [Fact]
        public void TaxiingIsNeitherFlightNorIdleness()
        {
            UpgradeTuning t = UpgradeTuning.Default;
            UpgradeInput justUp = Striker(2187.9, 1947.4, 2186.4, unfired: false);
            Assert.False(UpgradePolicy.ShouldUpgrade(in justUp, in t, out _));
            Assert.Equal(1.5f, justUp.FlightSeconds, 1);
            Assert.Equal(240f, UpgradePolicy.SinceTakeoff(340.0, 100.0, double.NaN, 100.0)); // began in the air
            Assert.Equal(40f, UpgradePolicy.SinceTakeoff(340.0, 300.0, 200.0, 100.0));       // a target seen after takeoff
        }

        [Fact]
        public void AStrikerWithItsLoadFliesOnUntilItCountsAsStalled()
        {
            UpgradeTuning t = UpgradeTuning.Default;
            UpgradeInput loaded = Striker(600.0, 0.0, 100.0, unfired: true);
            Assert.False(UpgradePolicy.ShouldUpgrade(in loaded, in t, out _));
            UpgradeInput empty = Striker(600.0, 0.0, 100.0, unfired: false);
            Assert.True(UpgradePolicy.ShouldUpgrade(in empty, in t, out _));
            UpgradeInput stalled = Striker(1100.0, 0.0, 100.0, unfired: true);
            Assert.True(UpgradePolicy.ShouldUpgrade(in stalled, in t, out _));
        }

        private static AgShotPkInput Shot(float speed, bool ballistic, bool defended, int radarSam, int irSam) => new AgShotPkInput
        {
            Range = 100000f, MaxRange = 250000f, MunitionSpeed = speed, MunitionRcs = ballistic ? 0.1f : 0.005f, HasMotor = true, OverHorizon = true,
            Ballistic = ballistic, BallisticDefence = defended, SalvoRounds = 1, RadarSamCovering = radarSam, IrSamCovering = irSam,
        };

        [Fact]
        public void APiledriverHitsUnlessALongRangeSamOrALaserIsThere()
        {
            float open = AgShotPk.Evaluate(Shot(1430f, true, false, 2, 2)).Pk;
            float defended = AgShotPk.Evaluate(Shot(1430f, true, true, 2, 2)).Pk;
            Assert.True(open > 0.85f, "short-range air defence does not reach it: " + open);
            Assert.True(defended < 0.45f, "defended: " + defended);
            AgShotPkInput four = Shot(1430f, true, true, 2, 2);
            four.SalvoRounds = 4;
            Assert.True(AgShotPk.Evaluate(in four).Pk > defended + 0.2f);
        }

        [Fact]
        public void OnlyALongRangeSamInReachDefendsAgainstBallisticMissiles()
        {
            Assert.True(AgShotPk.IsBallisticDefence(50000f, 45000.0));
            Assert.False(AgShotPk.IsBallisticDefence(50000f, 55000.0));
            Assert.False(AgShotPk.IsBallisticDefence(15000f, 1000.0));
        }

        [Fact]
        public void AnIrSamStopsFewerFastMissiles()
        {
            float slow = AgShotPk.Evaluate(Shot(300f, false, false, 0, 3)).SurviveAd;
            float fast = AgShotPk.Evaluate(Shot(427f, false, false, 0, 3)).SurviveAd;
            float faster = AgShotPk.Evaluate(Shot(900f, false, false, 0, 3)).SurviveAd;
            Assert.True(fast > slow + 0.1f);
            Assert.True(faster > fast);
        }

        private static WeaponFacts Piledriver => new WeaponFacts
        {
            AntiSurface = 1f, MaxRange = 250000f, Rounds = 2, OverHorizon = true, Ballistic = true, HeavyYield = true, HasMotor = true,
            Speed = 1430f, MunitionRcs = 0.1f, UnitCost = 8.35f, IsInternalBay = true,
        };

        private static float Score(in WeaponFacts w, in TargetProfile target, in Capability current)
        {
            var cap = default(Capability);
            cap.Add(in w);
            var carrier = new AirframeKinematics { Known = true, MaxSpeed = 300f, ThrustWeight = 0.55f, CleanRcs = 0.01f, IsSupportAirframe = true };
            return LoadoutEvaluator.ScoreMount(in w, in cap, MissionType.Strike, StrikeKind.Standoff, in target, in carrier, in current,
                LoadoutArchetype.StandoffCruise);
        }

        [Fact]
        public void PiledriversAreTakenForWorthyTargetsWithoutBallisticDefence()
        {
            WeaponFacts w = Piledriver;
            var none = default(Capability);
            var sam = new TargetProfile { RadarSamCount = 1, MaxRadarSamRange = 20000f, TargetIsAirDefence = true, ClusterSize = 3 };
            TargetProfile stratolance = sam;
            stratolance.BallisticDefence = true;
            var trucks = new TargetProfile { ClusterSize = 5, TargetMobile = true };
            Assert.True(Score(in w, in sam, in none) > 2f * Score(in w, in stratolance, in none));
            Assert.Equal(0f, Score(in w, in trucks, in none));
        }

        private static Capability Load(int rounds, float speed)
        {
            var cap = default(Capability);
            cap.Add(new WeaponFacts
            {
                AntiSurface = 1f, MaxRange = 250000f, Rounds = rounds, OverHorizon = true, HeavyYield = true, HasMotor = true, Speed = speed,
                MunitionRcs = 0.005f, IsInternalBay = true,
            });
            return cap;
        }

        private static TargetProfile Defended(bool rich) => new TargetProfile
        {
            RadarSamCount = 2, MaxRadarSamRange = 20000f, PointDefCount = 1, ClusterSize = 4, TargetsInReach = 12, RewardVolley = rich,
        };

        private static float Fit(in Capability cap, in TargetProfile target, StrikeKind kind = StrikeKind.Standoff)
            => cap.Fit(MissionType.Strike, 20000f, kind, in target, default);

        [Fact]
        public void AFullLoadIsWorthMoreThanTwoMissilesOnlyWithMoneyToSpare()
        {
            Capability two = Load(2, 280f), full = Load(20, 280f);
            TargetProfile rich = Defended(true), poor = Defended(false);
            Assert.True(StrikeVolley.ExpectedKills(in full, in rich) > 4f * StrikeVolley.ExpectedKills(in two, in rich));
            Assert.True(Fit(in full, in rich) > 1.25f * Fit(in two, in rich));
            TargetProfile before = poor;
            before.TargetsInReach = 0;
            Assert.Equal(Fit(in full, in before), Fit(in full, in poor));
            Assert.InRange(Fit(in full, in poor) / Fit(in two, in poor), 1f, 1.19f);
        }

        [Fact]
        public void ManyUndefendedTargetsAreWorthAVolley()
        {
            var many = new TargetProfile { ClusterSize = 3, TargetsInReach = 14, RewardVolley = true };
            TargetProfile few = many;
            few.TargetsInReach = 0;
            few.ClusterSize = 1;
            Capability full = Load(16, 280f);
            Assert.Equal(14, StrikeVolley.Engaged(in full, in many));
            // Both carry the constant bonus of a weapon that outranges the defence (+1.1).
            Assert.True(Fit(in full, in many, StrikeKind.AntiArmor) > 1.5f * Fit(in full, in few, StrikeKind.AntiArmor));
            var archetypes = new List<LoadoutArchetype>();
            LoadoutEvaluator.SelectArchetypes(in many, default, StrikeKind.General, archetypes);
            Assert.Contains(LoadoutArchetype.StandoffCruise, archetypes);
        }

        [Fact]
        public void CruiseMissilesFillTheBaysWhileThereAreTargetsForThem()
        {
            var w = new WeaponFacts
            {
                AntiSurface = 1f, MaxRange = 250000f, Rounds = 4, OverHorizon = true, HeavyYield = true, HasMotor = true, Speed = 427f,
                MunitionRcs = 0.005f, IsInternalBay = true,
            };
            Capability eight = Load(8, 427f);
            TargetProfile rich = Defended(true), poor = Defended(false);
            Assert.True(Score(in w, in rich, in eight) > 1.4f * Score(in w, in poor, in eight));
            TargetProfile single = rich;
            single.ClusterSize = 1;
            single.TargetsInReach = 1;
            Assert.True(Score(in w, in single, in eight) < 0.8f * Score(in w, in rich, in eight));
        }

        [Fact]
        public void AStandoffShooterOutrangesTheDefence()
        {
            Capability full = Load(8, 427f);
            TargetProfile rich = Defended(true);
            Assert.True(StrikeVolley.OutrangesDefence(in full, in rich, 50000f));
            Assert.False(StrikeVolley.OutrangesDefence(in full, in rich, 240000f));
        }

        [Fact]
        public void DefendedTargetsGetSeveralMissilesSoftOnesOne()
        {
            Assert.Equal(1, RocketSalvo.CruiseRounds(0, false));
            Assert.Equal(2, RocketSalvo.CruiseRounds(0, true));
            Assert.Equal(2, RocketSalvo.CruiseRounds(1, false));
            Assert.Equal(4, RocketSalvo.CruiseRounds(5, true));
            Assert.Equal(3, RocketSalvo.CruiseNeed(4, 1, 1)); // one is on its way
            Assert.Equal(6, RocketSalvo.CruiseNeed(4, 6, 6)); // the second shooter at a ship keeps its share
        }

        [Theory]
        [InlineData(20, new[] { 3, 2, 1, 1 }, new[] { 3, 2, 1, 1 })]
        [InlineData(4, new[] { 3, 2, 1, 1 }, new[] { 2, 2, 0, 0 })] // never more than aboard, and no single one at a defended target
        [InlineData(4, new[] { 3, 3 }, new[] { 2, 2 })]             // Darkreach #4534, #3420 (2026-12-26): 3 + 1
        [InlineData(3, new[] { 2, 2 }, new[] { 3, 0 })]
        [InlineData(4, new[] { 3 }, new[] { 4 })]                   // Darkreach #1431: the fourth went alone 150 s later
        [InlineData(16, new[] { 3, 3, 3, 3, 3 }, new[] { 3, 3, 3, 3, 4 })]
        [InlineData(16, new[] { 3, 3, 3, 3, 3, 3 }, new[] { 3, 3, 3, 3, 2, 2 })]
        [InlineData(5, new[] { 3, 1, 1, 1 }, new[] { 3, 1, 1, 0 })] // soft targets still get one each
        [InlineData(4, new[] { 1, 1 }, new[] { 1, 1 })]             // nothing defended: the rest stays aboard
        [InlineData(1, new[] { 3, 3 }, new[] { 1, 0 })]             // the last one aboard is still fired
        public void AVolleyIsSharedOutByImportance(int ammo, int[] wanted, int[] expected)
        {
            var share = new List<int>(wanted);
            RocketSalvo.ShareCruise(share, ammo);
            Assert.Equal(expected, share);
        }

        [Theory]
        [InlineData("ASHM-300", true, true, false, 1f, 0f, 250000f, true)]
        [InlineData("Tusko-B", false, true, false, 1f, 0f, 60000f, true)] // not over-horizon in the game data
        [InlineData("AGM-68", false, true, false, 1f, 0f, 15000f, false)]
        [InlineData("ARAD-116", false, true, false, 0.5f, 1f, 60000f, false)]
        [InlineData("AAM-36", false, true, false, 0f, 0f, 100000f, false)]
        [InlineData("ALND-4", true, true, true, 1f, 0f, 1000000f, false)]
        [InlineData("glide bomb", true, false, false, 1f, 0f, 60000f, false)]
        public void LongRangeStrikeMissilesAreSharedOut(string name, bool overHorizon, bool missile, bool nuclear, float antiSurface,
            float antiRadar, float maxRange, bool expected)
            => Assert.True(expected == RocketSalvo.IsVolleyMissile(overHorizon, missile, nuclear, antiSurface, antiRadar, maxRange), name);

        [Theory]
        [InlineData(2, 1, true)]
        [InlineData(8, 2, false)]
        [InlineData(8, 4, true)]
        [InlineData(20, 4, false)]
        public void ALargeVolleyDoesNotWaitForJamming(int rounds, int sams, bool holds)
        {
            var inp = new SuppressionGateInput
            {
                IsOverHorizon = true, WeaponMaxRange = 250000f, CoveringRadarSams = sams, EwAssetAvailable = true, Alr = 0.5f, MaxHoldSeconds = 25f,
                Range = 80000f, SalvoRounds = rounds,
            };
            Assert.Equal(holds, SuppressionGate.ShouldHoldForJam(in inp));
        }
    }
}

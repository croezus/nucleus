using Nucleus.Pure.Brain;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class AmmoRiskPolicyTests
    {
        [Fact]
        public void EffectiveAlr_FloorsShootersButNotSupportAircraft()
        {
            Assert.Equal(0.08f, AmmoRiskPolicy.EffectiveAlr(0.08f, 1f, isSupportAirframe: true), 4);
            Assert.Equal(AmmoRiskPolicy.MinEffectiveAlr, AmmoRiskPolicy.EffectiveAlr(0.15f, 0.6f, isSupportAirframe: false), 4);
            Assert.Equal(AmmoRiskPolicy.MaxEffectiveAlr, AmmoRiskPolicy.EffectiveAlr(1f, 1f, isSupportAirframe: false), 4);
        }

        [Fact]
        public void CompassWithManyScythesPlaysNormally_LastMissilesVeryCareful()
        {
            float fullAlr = AmmoRiskPolicy.AlrMultiplier(
                isAirToAirRole: true, aaMissiles: 8, agMissiles: 0, cruiseMissiles: 0,
                hasAnyMissiles: true, isSupportAirframe: false);
            float twoAlr = AmmoRiskPolicy.AlrMultiplier(
                isAirToAirRole: true, aaMissiles: 2, agMissiles: 0, cruiseMissiles: 0,
                hasAnyMissiles: true, isSupportAirframe: false);
            float lastAlr = AmmoRiskPolicy.AlrMultiplier(
                isAirToAirRole: true, aaMissiles: 1, agMissiles: 0, cruiseMissiles: 0,
                hasAnyMissiles: true, isSupportAirframe: false);

            Assert.Equal(1.00f, fullAlr, 3);
            Assert.InRange(twoAlr, 0.70f, 0.78f);
            Assert.InRange(lastAlr, 0.56f, 0.64f);
            Assert.True(lastAlr < twoAlr && twoAlr < fullAlr);

            Assert.Equal(0f, AmmoRiskPolicy.AaShotPkBias(8), 3);
            Assert.True(AmmoRiskPolicy.AaShotPkBias(2) >= 0.12f);
            Assert.True(AmmoRiskPolicy.AaShotPkBias(1) > AmmoRiskPolicy.AaShotPkBias(2));

            float fullMinPk = ShotPk.MinThreshold(skill: 1.5f, inWvr: false, threatened: false, lowAmmo: false, totalAaAmmo: 8);
            float lastMinPk = ShotPk.MinThreshold(skill: 1.5f, inWvr: false, threatened: false, lowAmmo: true, totalAaAmmo: 1);
            Assert.True(lastMinPk - fullMinPk >= 0.18f);
        }

        [Fact]
        public void HammerheadLowMissileLoadIsCautiousByDefault()
        {
            float freshHammerhead = AmmoRiskPolicy.AlrMultiplier(
                isAirToAirRole: true, aaMissiles: 4, agMissiles: 0, cruiseMissiles: 0,
                hasAnyMissiles: true, isSupportAirframe: false);
            float twoBayHammerhead = AmmoRiskPolicy.AlrMultiplier(
                isAirToAirRole: true, aaMissiles: 2, agMissiles: 0, cruiseMissiles: 0,
                hasAnyMissiles: true, isSupportAirframe: false);
            float winchester = AmmoRiskPolicy.AlrMultiplier(
                isAirToAirRole: true, aaMissiles: 0, agMissiles: 0, cruiseMissiles: 0,
                hasAnyMissiles: true, isSupportAirframe: false);

            Assert.True(freshHammerhead < 0.92f);
            Assert.True(twoBayHammerhead < freshHammerhead);
            Assert.Equal(AmmoRiskPolicy.DefaultMinAlrMultiplier, winchester, 3);

            Assert.True(AmmoRiskPolicy.ShootShootChanceScale(4) < 0.6f);
            Assert.Equal(0f, AmmoRiskPolicy.ShootShootChanceScale(2), 3);
            Assert.Equal(10, AmmoRiskPolicy.BvrDefensiveScoreBonus(4));
            Assert.Equal(20, AmmoRiskPolicy.BvrDefensiveScoreBonus(2));
            Assert.True(AmmoRiskPolicy.BvrBraveryScale(4) < 1f);
            Assert.True(AmmoRiskPolicy.BvrBraveryScale(2) < AmmoRiskPolicy.BvrBraveryScale(4));

            var baseInputs = new ProfileInputs
            {
                Skill = 1.5f,
                OwnBestRange = 35000f,
                HisBestRange = 35000f,
                OwnAaMissiles = 8,
            };
            var lowInputs = baseInputs;
            lowInputs.OwnAaMissiles = 2;
            Assert.Equal(BvrProfile.Score(in baseInputs) + 20, BvrProfile.Score(in lowInputs));
        }

        [Fact]
        public void DarkreachFullCruiseSalvoSaturatesAd_SmallSalvoRecognizedAsIntercepted()
        {
            float fullDarkreachAlr = AmmoRiskPolicy.AlrMultiplier(
                isAirToAirRole: false, aaMissiles: 0, agMissiles: 10, cruiseMissiles: 10,
                hasAnyMissiles: true, isSupportAirframe: false);
            float lowDarkreachAlr = AmmoRiskPolicy.AlrMultiplier(
                isAirToAirRole: false, aaMissiles: 0, agMissiles: 2, cruiseMissiles: 2,
                hasAnyMissiles: true, isSupportAirframe: false);

            Assert.Equal(AmmoRiskPolicy.DefaultCruiseSalvoAlrBonus, fullDarkreachAlr, 3);
            Assert.True(lowDarkreachAlr < 0.82f);

            int fullSalvo = AmmoRiskPolicy.EstimateAgSalvoRounds(stationAmmo: 4, totalMatchingCruiseAmmo: 10, isOverHorizon: true, isArad: false, isSubmunition: false);
            int smallSalvo = AmmoRiskPolicy.EstimateAgSalvoRounds(stationAmmo: 1, totalMatchingCruiseAmmo: 1, isOverHorizon: true, isArad: false, isSubmunition: false);
            Assert.Equal(10, fullSalvo);
            Assert.Equal(1, smallSalvo);

            var heavyAd = new AgShotPkInput
            {
                Range = 40000f,
                MaxRange = 60000f,
                MunitionSpeed = 300f,
                MunitionRcs = 0.05f,
                HasMotor = true,
                OverHorizon = true,
                SalvoRounds = fullSalvo,
                TargetHardened = true,
                RadarSamCovering = 2,
                PointDefCovering = 1,
                LaserAdCovering = 1,
            };
            AgShotPkResult massRes = AgShotPk.Evaluate(in heavyAd);
            Assert.False(massRes.AdBlocked);
            Assert.False(AgShotPk.IsSmallSalvoBlocked(in massRes, fullSalvo));

            heavyAd.SalvoRounds = smallSalvo;
            AgShotPkResult loneRes = AgShotPk.Evaluate(in heavyAd);
            Assert.True(loneRes.AdBlocked);
            Assert.True(AgShotPk.IsSmallSalvoBlocked(in loneRes, smallSalvo));

            // Joining an allied saturation wave lifts the small-salvo block.
            heavyAd.ActiveMissilesOnTarget = 5;
            AgShotPkResult waveRes = AgShotPk.Evaluate(in heavyAd);
            Assert.False(AgShotPk.IsSmallSalvoBlocked(in waveRes, smallSalvo + heavyAd.ActiveMissilesOnTarget));
            Assert.True(waveRes.SurviveAd > loneRes.SurviveAd);
        }

        [Fact]
        public void CruiseSalvoCapTrimsUndefendedOverkill_PreservesDefendedSaturation()
        {
            Assert.Equal(1, RocketSalvo.CapCruiseSalvo(true, false, isShip: false, isHardened: false, targetDamageTolerance: 1f, coveringAdCount: 0, rawAttacks: 8));
            Assert.Equal(2, RocketSalvo.CapCruiseSalvo(true, false, isShip: false, isHardened: true, targetDamageTolerance: 2f, coveringAdCount: 0, rawAttacks: 8));
            Assert.Equal(3, RocketSalvo.CapCruiseSalvo(true, false, isShip: true, isHardened: true, targetDamageTolerance: 5f, coveringAdCount: 0, rawAttacks: 8));

            // Defended HVT / ship retains full saturation salvos up to hard cap.
            Assert.Equal(6, RocketSalvo.CapCruiseSalvo(true, false, isShip: false, isHardened: true, targetDamageTolerance: 2f, coveringAdCount: 2, rawAttacks: 8));
            Assert.Equal(9, RocketSalvo.CapCruiseSalvo(true, false, isShip: true, isHardened: true, targetDamageTolerance: 5f, coveringAdCount: 3, rawAttacks: 10));

            // Nuclear cruise missiles are never trimmed by this policy.
            Assert.Equal(4, RocketSalvo.CapCruiseSalvo(true, isNuclear: true, isShip: false, isHardened: false, targetDamageTolerance: 1f, coveringAdCount: 0, rawAttacks: 4));
        }

        [Fact]
        public void GlideBombCap_OnePerVehicleUnlessItCanBeIntercepted()
        {
            Assert.Equal(1, RocketSalvo.CapGlideBombs(2, isAirDefence: false, closeDefenceCount: 0, surviveAd: 1f));
            Assert.Equal(1, RocketSalvo.CapGlideBombs(1, isAirDefence: false, closeDefenceCount: 0, surviveAd: 1f));
            Assert.Equal(2, RocketSalvo.CapGlideBombs(2, isAirDefence: false, closeDefenceCount: 1, surviveAd: 1f));
            Assert.Equal(2, RocketSalvo.CapGlideBombs(2, isAirDefence: false, closeDefenceCount: 0, surviveAd: 0.5f));
            Assert.Equal(3, RocketSalvo.CapGlideBombs(3, isAirDefence: true, closeDefenceCount: 0, surviveAd: 1f));
        }

        [Theory]
        [InlineData(1, 1)] // one Boltstrike does not justify a second PAB-80LR
        [InlineData(4, 2)]
        public void GlideBombCap_CountsRadarSamsByTheChanceToGetThrough(int radarSams, int expected)
        {
            var one = new AgShotPkInput
            {
                Range = 8000f, MaxRange = 10000f, MunitionSpeed = 250f, MunitionRcs = 0.001f, GlideBomb = true,
                SalvoRounds = 1, TargetMobile = true, RadarSamCovering = radarSams,
            };
            float survive = AgShotPk.Evaluate(in one).SurviveAd;
            Assert.Equal(expected, RocketSalvo.CapGlideBombs(2, isAirDefence: false, closeDefenceCount: 0, surviveAd: survive));
        }

        [Fact]
        public void SupportAndPureBombGunSortiesAreExemptFromAmmoAlrScaling()
        {
            Assert.Equal(1f, AmmoRiskPolicy.AlrMultiplier(false, 0, 0, 0, hasAnyMissiles: false, isSupportAirframe: false), 3);
            Assert.Equal(1f, AmmoRiskPolicy.AlrMultiplier(true, 0, 0, 0, hasAnyMissiles: true, isSupportAirframe: true), 3);
        }
    }
}

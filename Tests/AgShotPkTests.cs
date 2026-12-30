using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class AgShotPkTests
    {
        [Fact]
        public void CorridorAdInFrontOfBuildingIsDetected()
        {
            var shooter = new XZ(0, 0);
            var building = new XZ(0, 20000);
            var adInFront = new XZ(1000, 12000); // 8 km in front of building, right in flight corridor
            var adFarAway = new XZ(18000, 12000);

            Assert.True(AgShotPk.CoversCorridorOrTarget(adInFront, 6000f, shooter, building, 5000f));
            Assert.False(AgShotPk.CoversCorridorOrTarget(adFarAway, 6000f, shooter, building, 5000f));
        }

        [Fact]
        public void SingleSlowMissileIntoLaserAndSamIsAdBlocked()
        {
            var slowIntoAd = new AgShotPkInput
            {
                Range = 14000f,
                MaxRange = 16000f,
                MunitionSpeed = 280f,
                MunitionRcs = 0.08f,
                HasMotor = true,
                SalvoRounds = 1,
                RadarSamCovering = 1,
                LaserAdCovering = 1,
            };
            AgShotPkResult res = AgShotPk.Evaluate(in slowIntoAd);
            Assert.True(res.AdBlocked);
            Assert.True(res.Pk < 0.30f);
        }

        [Fact]
        public void StealthSubmunitionOrSupersonicPenetratesMuchBetterThanSlowMissile()
        {
            var slow = new AgShotPkInput
            {
                Range = 15000f,
                MaxRange = 20000f,
                MunitionSpeed = 260f,
                MunitionRcs = 0.10f,
                HasMotor = true,
                SalvoRounds = 1,
                RadarSamCovering = 1,
                PointDefCovering = 1,
            };
            var stealthSub = slow;
            stealthSub.MunitionRcs = 0.001f;
            stealthSub.GlideBomb = true;
            stealthSub.HasMotor = false;
            stealthSub.IsSubmunition = true;

            AgShotPkResult rSlow = AgShotPk.Evaluate(in slow);
            AgShotPkResult rStealth = AgShotPk.Evaluate(in stealthSub);
            Assert.True(rStealth.Pk > rSlow.Pk + 0.25f);
        }

        [Fact]
        public void UnpoweredGlideBombIsImmuneToIrSam()
        {
            var glide = new AgShotPkInput
            {
                Range = 8000f,
                MaxRange = 12000f,
                MunitionSpeed = 240f,
                HasMotor = false,
                GlideBomb = true,
                SalvoRounds = 2,
                IrSamCovering = 2,
            };
            AgShotPkResult res = AgShotPk.Evaluate(in glide);
            Assert.Equal(1f, res.SurviveAd, 3);
            Assert.False(res.AdBlocked);
        }

        // Tracker #147, attacks measured in 54 traces: PAB-80LR 17-28 % against AeroSentry, Anvil and AFV6 AA at any range; AGM-48 about 60 % up to
        // 6 km and 32 % beyond 8 km.
        private static AgShotPkInput Pab80AtSpaag(float range) => new AgShotPkInput
        {
            Range = range, MaxRange = 10000f, MunitionSpeed = 240f, MunitionRcs = 0.001f, MunitionMass = 125f, GlideBomb = true,
            SalvoRounds = 3, TargetIsAd = true, PointDefCovering = 1,
        };

        private static AgShotPkInput Agm48AtSpaag(float range) => new AgShotPkInput
        {
            Range = range, MaxRange = 10000f, MunitionSpeed = 357f, MunitionRcs = 0.02f, MunitionMass = 50f, HasMotor = true,
            SalvoRounds = 3, TargetIsAd = true, PointDefCovering = 1,
        };

        [Theory]
        [InlineData(3000f)]
        [InlineData(5000f)]
        [InlineData(9000f)]
        public void LightGlideBombSeldomGetsPastGuns(float range)
        {
            AgShotPkInput pab = Pab80AtSpaag(range);
            Assert.InRange(AgShotPk.Evaluate(in pab).SurviveAd, 0.20f, 0.30f);
        }

        [Fact]
        public void PoweredMissileFiredCloseGetsPastGunsMoreOften()
        {
            AgShotPkInput close = Agm48AtSpaag(5000f);
            AgShotPkInput far = Agm48AtSpaag(8500f);
            AgShotPkInput pab = Pab80AtSpaag(5000f);
            Assert.InRange(AgShotPk.Evaluate(in close).SurviveAd, 0.60f, 0.70f);
            Assert.InRange(AgShotPk.Evaluate(in far).SurviveAd, 0.30f, 0.40f);
            Assert.True(AgShotPk.Evaluate(in close).Pk > AgShotPk.Evaluate(in pab).Pk * 2f);
        }

        [Fact]
        public void HeavyGlideBombLiesBetween()
        {
            AgShotPkInput light = Pab80AtSpaag(5000f);
            AgShotPkInput heavy = light;
            heavy.MunitionMass = 285f;
            Assert.InRange(AgShotPk.Evaluate(in heavy).SurviveAd, 0.45f, 0.65f);
            Assert.True(AgShotPk.Evaluate(in heavy).SurviveAd > AgShotPk.Evaluate(in light).SurviveAd);
        }

        [Fact]
        public void LargeVolleyOfGlideBombsStillSaturatesGuns()
        {
            AgShotPkInput three = Pab80AtSpaag(5000f);
            AgShotPkInput many = three;
            many.SalvoRounds = 12;
            Assert.True(AgShotPk.Evaluate(in many).SurviveAd > AgShotPk.Evaluate(in three).SurviveAd + 0.2f);
        }

        [Fact]
        public void GlideBombKeepsItsAdvantageWithoutGuns()
        {
            AgShotPkInput pab = Pab80AtSpaag(8000f);
            pab.PointDefCovering = 0;
            pab.RadarSamCovering = 1;
            pab.IrSamCovering = 1;
            AgShotPkInput agm = Agm48AtSpaag(8000f);
            agm.PointDefCovering = 0;
            agm.RadarSamCovering = 1;
            agm.IrSamCovering = 1;
            Assert.True(AgShotPk.Evaluate(in pab).SurviveAd > 0.85f);
            Assert.True(AgShotPk.Evaluate(in pab).SurviveAd > AgShotPk.Evaluate(in agm).SurviveAd);
        }

        [Theory]
        [InlineData(true, true, false, true)]
        [InlineData(true, false, false, false)] // a target the guns only cover: a last choice, not refused
        [InlineData(false, true, false, false)] // PAB-250LR
        [InlineData(true, true, true, false)] // a ship with guns
        public void GunsAreNoTargetForLightGlideBombs(bool light, bool gun, bool ship, bool refused)
        {
            Assert.Equal(refused, AgShotPk.GlideBombRefused(light, gun, ship));
        }

        [Fact]
        public void OnlyLightGlideBombsAtGunsAreWasted()
        {
            Assert.True(AgShotPk.GlideBombWasted(true, false, 125f, 1));
            Assert.False(AgShotPk.GlideBombWasted(true, false, 125f, 0));  // no gun covers the target
            Assert.False(AgShotPk.GlideBombWasted(true, false, 285f, 1));  // PAB-250LR
            Assert.False(AgShotPk.GlideBombWasted(true, true, 125f, 1));   // submunitions
            Assert.False(AgShotPk.GlideBombWasted(false, false, 50f, 1));  // AGM-48
            Assert.False(AgShotPk.GlideBombWasted(true, false, 0f, 1));    // mass unknown
        }
    }
}

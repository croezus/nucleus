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
    }
}

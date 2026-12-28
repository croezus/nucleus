using Nucleus.Pure.Director;
using Xunit;

namespace Nucleus.Tests
{
    public class OpportunityTests
    {
        private static OpportunityInput Agm() => new OpportunityInput
        {
            Range = 55000f,
            WeaponRange = 20000f,
            Fuel = 0.7f,
            FuelNeeded = 0.4f,
            MaxRange = 120000f,
        };

        [Fact]
        public void UsableMissileIsAllowedWhileTheGunIsNot()
        {
            OpportunityInput agm = Agm();
            OpportunityInput gun = Agm();
            gun.IsGun = true;
            Assert.True(OpportunityPolicy.Allowed(in agm));
            Assert.False(OpportunityPolicy.Allowed(in gun));
        }

        [Fact]
        public void FuelDistanceAndCrowdLimitTheChoice()
        {
            OpportunityInput i = Agm();
            i.FuelNeeded = 0.75f;
            Assert.False(OpportunityPolicy.Allowed(in i));
            i = Agm();
            i.Range = 130000f;
            Assert.False(OpportunityPolicy.Allowed(in i));
            i = Agm();
            i.Attackers = OpportunityPolicy.MaxAttackers;
            Assert.False(OpportunityPolicy.Allowed(in i));
            i.Held = true; // one of the two is this bot
            Assert.True(OpportunityPolicy.Allowed(in i));
        }

        [Fact]
        public void HeldTargetAndOutrangedAirDefenceScoreHigher()
        {
            OpportunityInput i = Agm();
            Assert.Equal(1f, OpportunityPolicy.ScoreFactor(in i));
            i.AdRange = 6000f;
            Assert.Equal(OpportunityPolicy.OutrangeBoost, OpportunityPolicy.ScoreFactor(in i));
            i.AdRange = 40000f;
            Assert.Equal(1f, OpportunityPolicy.ScoreFactor(in i));
            i.Held = true;
            Assert.Equal(OpportunityPolicy.HeldBoost, OpportunityPolicy.ScoreFactor(in i));
        }

        [Fact]
        public void FlightDistanceCountsTheLegToTheLaunchPointAndHome()
        {
            Assert.Equal(39000f + 60000f, OpportunityPolicy.FlightDistance(55000f, 20000f, 60000f));
            Assert.Equal(60000f, OpportunityPolicy.FlightDistance(10000f, 20000f, 60000f));
        }

        [Fact]
        public void StrikerOnItsWayAnswersOnlyWithoutADetour()
        {
            Assert.True(OpportunityPolicy.AnswerAirDefence(true, false, 4500f, 10000f, 20f, false, false, 14));
            Assert.True(OpportunityPolicy.AnswerAirDefence(false, true, 4500f, 10000f, 20f, false, false, 14));
            Assert.False(OpportunityPolicy.AnswerAirDefence(false, false, 4500f, 10000f, 20f, false, false, 14));
            Assert.False(OpportunityPolicy.AnswerAirDefence(true, true, 12000f, 10000f, 20f, false, false, 14));
            Assert.False(OpportunityPolicy.AnswerAirDefence(true, true, 4500f, 10000f, 120f, false, false, 14));
            Assert.False(OpportunityPolicy.AnswerAirDefence(true, true, 900f, 2000f, 5f, true, false, 400));
            // The last round is for the task, an anti-radar missile is not.
            Assert.False(OpportunityPolicy.AnswerAirDefence(true, true, 4500f, 10000f, 20f, false, false, 1));
            Assert.True(OpportunityPolicy.AnswerAirDefence(true, true, 4500f, 40000f, 20f, false, true, 1));
        }
    }
}

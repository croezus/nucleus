using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>V35: the ban after a fight holds for one bandit and never against a threat; nobody turns his tail to a bandit on his six.</summary>
    public class LeavingFightTests
    {
        [Theory]
        [InlineData(true, 7u, 7u, false, true)]
        [InlineData(true, 7u, 8u, false, false)] // another bandit
        [InlineData(true, 0u, 8u, false, true)] // the reason was not the bandit
        [InlineData(true, 0u, 8u, true, false)] // he is about to shoot
        [InlineData(true, 7u, 7u, true, false)]
        [InlineData(false, 7u, 7u, false, false)]
        public void TheBanIsForOneBanditAndNotForAThreat(bool active, uint banned, uint target, bool threatens, bool blocked)
        {
            Assert.Equal(blocked, Separation.FightBanned(active, banned, target, threatens));
        }

        [Theory]
        [InlineData(3000f, 20f, 0f, true)] // guns
        [InlineData(8000f, 20f, 10000f, true)]
        [InlineData(8000f, 20f, 0f, false)]
        [InlineData(3000f, 90f, 10000f, false)] // he flies past
        public void AThreatIsANoseWithinReach(float range, float hisAta, float hisIr, bool threat)
        {
            Assert.Equal(threat, Separation.Threatens(range, hisAta, hisIr));
        }

        [Theory]
        [InlineData(1500f, 160f, 20f, true)]
        [InlineData(1500f, 30f, 20f, false)] // head-on
        [InlineData(1500f, 160f, 120f, false)] // both fly apart
        [InlineData(6000f, 160f, 20f, false)]
        public void OnTheTail(float range, float ownAta, float hisAta, bool onTail)
        {
            Assert.Equal(onTail, Separation.OnTail(range, ownAta, hisAta));
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void AStrikerFightsOnWithABanditOnItsTail(bool onTail, bool fights)
        {
            var i = new SelfDefenceInput
            {
                IsAgMission = true, HasPrimaryAg = true, HasAaMissile = true, Range = 3000f, SelfDefRadius = 15000f, HisAtaDeg = 20f,
                HisSpeedMps = 250f, LocalRisk = 0.8f, Alr = 0.3f, OffMissionSeconds = 40f, Engaged = true, OnTail = onTail,
            };
            Assert.Equal(fights, SelfDefencePolicy.AllowAirEngagement(in i, isWvr: true));
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in i, isWvr: false));
        }
    }
}

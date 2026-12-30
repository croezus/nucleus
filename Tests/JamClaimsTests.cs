using Nucleus.Pure.Director;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>One radar, one jammer: tracker #48, two Medusas of a side with their pods on the same Boltstrike.</summary>
    public class JamClaimsTests
    {
        private const uint Radar = 1387, Awacs = 1652, Second = 1881;

        [Fact]
        public void SecondJammer_LeavesAClaimedRadar_AndTheHolderKeepsIt()
        {
            var claims = new JamClaims();
            Assert.False(claims.TakenByOther(Radar, Awacs, assigned: false, now: 10.0));
            Assert.True(claims.Claim(Radar, Awacs, assigned: false, now: 10.0));

            Assert.True(claims.TakenByOther(Radar, Second, assigned: false, now: 10.25));
            Assert.False(claims.TakenByOther(Radar, Awacs, assigned: false, now: 10.25));
            Assert.False(claims.TakenByOther(1378, Second, assigned: false, now: 10.25));
        }

        [Fact]
        public void Claim_EndsWhenNotRenewed()
        {
            var claims = new JamClaims();
            claims.Claim(Radar, Awacs, assigned: false, now: 10.0);
            claims.Claim(Radar, Awacs, assigned: false, now: 10.9);
            Assert.True(claims.TakenByOther(Radar, Second, assigned: false, now: 11.8));
            Assert.False(claims.TakenByOther(Radar, Second, assigned: false, now: 12.0));
            Assert.True(claims.Claim(Radar, Second, assigned: false, now: 12.0));
            Assert.True(claims.TakenByOther(Radar, Awacs, assigned: false, now: 12.1));
        }

        [Fact]
        public void AssignedJammer_TakesItsRadar_AndDoesNotGiveItBack()
        {
            var claims = new JamClaims();
            claims.Claim(Radar, Awacs, assigned: false, now: 10.0);
            Assert.False(claims.TakenByOther(Radar, Second, assigned: true, now: 10.25));
            Assert.True(claims.Claim(Radar, Second, assigned: true, now: 10.25));

            Assert.True(claims.TakenByOther(Radar, Awacs, assigned: false, now: 10.5));
            Assert.True(claims.TakenByOther(Radar, Awacs, assigned: true, now: 10.5));
            Assert.False(claims.TakenByOther(Radar, Second, assigned: true, now: 10.5));
        }

        [Fact]
        public void EmergencyJamOfAnotherAircraft_DoesNotTakeTheClaim()
        {
            var claims = new JamClaims();
            claims.Claim(Radar, Awacs, assigned: false, now: 10.0);
            Assert.False(claims.Claim(Radar, Second, assigned: false, now: 10.25));
            Assert.False(claims.TakenByOther(Radar, Awacs, assigned: false, now: 10.5));
        }

        [Fact]
        public void Prune_RemovesOldClaimsOnly()
        {
            var claims = new JamClaims();
            claims.Claim(Radar, Awacs, assigned: false, now: 10.0);
            claims.Claim(1378, Second, assigned: false, now: 14.8);
            claims.Prune(15.0);
            Assert.Equal(1, claims.Count);
            Assert.True(claims.TakenByOther(1378, Awacs, assigned: false, now: 15.0));
        }

        [Fact]
        public void Sides_DoNotShareClaims()
        {
            var primeva = new JamClaims();
            var boscali = new JamClaims();
            primeva.Claim(Radar, Awacs, assigned: false, now: 10.0);
            Assert.False(boscali.TakenByOther(Radar, Second, assigned: false, now: 10.0));
        }
    }
}

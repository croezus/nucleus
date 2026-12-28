using Nucleus.Pure.Brain;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class GunshipLoiterTests
    {
        private static GunshipLoiterInput BaseInput(XZ selfPos) => new GunshipLoiterInput
        {
            TargetId = 42,
            SelfPos = selfPos,
            TargetPos = new XZ(0, 0),
            FriendlyAnchor = new XZ(0, -30000), // friendly territory is South (-Z)
            SpeedMps = 95f,
            RadarAlt = 800f,
            WeaponMinRange = 4000f,
            WeaponMaxRange = 22000f,
            CannonOnLeft = true,
            AllowInverted = true,
            Evading = false,
            ShouldRtb = false,
            TerrainUrgency = 0f,
        };

        [Fact]
        public void RacetrackStaysOnFriendlySideAndAlternatesUprightAndInverted()
        {
            var state = default(GunshipLoiterState);
            var inp = BaseInput(new XZ(-8000, -18000));

            // 1. Ingress aims at friendly-side endpoint (negative Z).
            GunshipLoiterOutput step1 = GunshipLoiter.Step(ref state, in inp);
            Assert.True(step1.Destination.Z < -8000.0, "Loiter destination should stay on friendly (South) side.");
            Assert.False(step1.WantInverted);

            // 2. Arrive at EndA -> enters UprightLeg flying toward EndB (target on left).
            inp.SelfPos = step1.Destination;
            GunshipLoiterOutput step2 = GunshipLoiter.Step(ref state, in inp);
            Assert.Equal(GunshipLeg.UprightLeg, step2.Leg);
            Assert.False(step2.WantInverted);
            Assert.True(step2.Destination.Z < -8000.0);

            // 3. Arrive at EndB -> enters outboard TurnToInverted (still upright during turnaround).
            inp.SelfPos = step2.Destination;
            GunshipLoiterOutput step3 = GunshipLoiter.Step(ref state, in inp);
            Assert.Equal(GunshipLeg.TurnToInverted, step3.Leg);
            Assert.False(step3.WantInverted);

            // 4. Complete outboard turn -> enters InvertedLeg (left 76mm cannon now aims right at target).
            inp.SelfPos = step3.Destination;
            GunshipLoiterOutput step4 = GunshipLoiter.Step(ref state, in inp);
            Assert.Equal(GunshipLeg.InvertedLeg, step4.Leg);
            Assert.True(step4.WantInverted);
            Assert.True(step4.Destination.Z < -8000.0);

            // 5. Arrive at EndA -> enters TurnToUpright (rolls upright for outboard turn).
            inp.SelfPos = step4.Destination;
            GunshipLoiterOutput step5 = GunshipLoiter.Step(ref state, in inp);
            Assert.Equal(GunshipLeg.TurnToUpright, step5.Leg);
            Assert.False(step5.WantInverted);
        }

        [Theory]
        [InlineData(60f, 800f, false, false, 0f)]  // too slow
        [InlineData(95f, 180f, false, false, 0f)]  // too low
        [InlineData(95f, 800f, true, false, 0f)]   // evading missile
        [InlineData(95f, 800f, false, true, 0f)]   // RTB
        [InlineData(95f, 800f, false, false, 0.5f)] // terrain warning
        public void InvertedFlightAbortsUnderUnsafeConditions(float speed, float alt, bool evading, bool rtb, float terrainUrgency)
        {
            var state = new GunshipLoiterState { TargetId = 42, Leg = GunshipLeg.InvertedLeg, InvertedLatched = true };
            var inp = BaseInput(new XZ(0, -12320));
            inp.SpeedMps = speed;
            inp.RadarAlt = alt;
            inp.Evading = evading;
            inp.ShouldRtb = rtb;
            inp.TerrainUrgency = terrainUrgency;

            GunshipLoiterOutput res = GunshipLoiter.Step(ref state, in inp);
            Assert.False(res.WantInverted);
        }
    }
}

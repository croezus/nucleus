using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>V41: headless duels of 2026-12-25 (153453, 153653, 153733): below corner speed the bot pulled up after a target 200-400 m above it.</summary>
    public class DogfightEnergyTests
    {
        private const float Corner = 180f;

        private static DogfightPlan Plan(float speedShare, Vec3 his, Vec3 hisVel)
        {
            var inp = new DogfightInput
            {
                Now = 10f, Self = new Vec3(0f, 2000f, 0f), Vel = new Vec3(0f, 0f, speedShare * Corner), Fwd = new Vec3(0f, 0f, 1f),
                Speed = speedShare * Corner, RadarAlt = 2000f, MinAlt = 60f, Corner = Corner, MaxSpeed = 500f, GLimit = 9f,
                HisPos = his, HisVel = hisVel, HisFwd = hisVel.Normalized, GunRange = 1500f, GunMuzzle = 1000f, HisGunRange = 1500f,
            };
            var st = new DogfightState();
            return Dogfight.Step(in inp, ref st);
        }

        private static float ClimbDeg(in DogfightPlan p) =>
            (float)(Math.Atan2(p.Point.Y - 2000f, p.Point.Flat.Length) * 180.0 / Math.PI);

        [Theory]
        [InlineData(1500f, 1500f, 1500f)] // ahead and above, out of gun range
        [InlineData(500f, 400f, -300f)]   // above, behind the wing line
        [InlineData(300f, 400f, 300f)]    // above, off the nose, inside the turning circle
        public void DoesNotClimbAfterHimWithoutSpeed(float x, float up, float z)
        {
            DogfightPlan p = Plan(0.78f, new Vec3(x, 2000f + up, z), new Vec3(180f, 0f, 0f));
            Assert.True(ClimbDeg(in p) <= 5f, $"{p.Intent}/{p.Move}: climbs {ClimbDeg(in p):0} deg at 0.78 of corner speed");
        }

        /// <summary>154543 t 95-110: 70 deg off the nose at 100 m, 129 m/s fell to 67 at full throttle, then into the ground.</summary>
        [Theory]
        [InlineData(1200f, 1100f, 400f)]
        [InlineData(1200f, 300f, 400f)]
        [InlineData(-300f, 300f, -900f)]
        public void TooSlowToTurnLowDownRegainsSpeedFirst(float x, float up, float z)
        {
            var inp = new DogfightInput
            {
                Now = 10f, Self = new Vec3(0f, 100f, 0f), Vel = new Vec3(0f, 0f, 0.55f * Corner), Fwd = new Vec3(0f, 0f, 1f),
                Speed = 0.55f * Corner, RadarAlt = 100f, MinAlt = 60f, Corner = Corner, MaxSpeed = 500f, GLimit = 9f,
                HisPos = new Vec3(x, 100f + up, z), HisVel = new Vec3(180f, 0f, 0f), HisFwd = new Vec3(1f, 0f, 0f),
                GunRange = 1500f, GunMuzzle = 1000f, HisGunRange = 1500f,
            };
            var st = new DogfightState();
            DogfightPlan p = Dogfight.Step(in inp, ref st);
            Assert.Equal(DogfightMove.RegainSpeed, p.Move);
            Assert.False(p.Unload, "0 G at 100 m");
            float climb = (float)(Math.Atan2(p.Point.Y - 100f, p.Point.Flat.Length) * 180.0 / Math.PI);
            Assert.InRange(climb, 0f, 6f);
            // Held until there is speed for a turn.
            inp.Now = 14f;
            inp.Speed = 0.78f * Corner;
            Assert.Equal(DogfightMove.RegainSpeed, Dogfight.Step(in inp, ref st).Move);
            inp.Now = 18f;
            inp.Speed = 0.9f * Corner;
            Assert.NotEqual(DogfightMove.RegainSpeed, Dogfight.Step(in inp, ref st).Move);
        }

        [Fact]
        public void ClimbsAfterHimWithSpeed()
        {
            DogfightPlan p = Plan(1.2f, new Vec3(0f, 3500f, 1500f), new Vec3(0f, 0f, 180f));
            Assert.True(ClimbDeg(in p) > 25f, $"{p.Intent}/{p.Move}: {ClimbDeg(in p):0} deg");
        }

        [Fact]
        public void TakesTheShotAboveWithoutSpeed()
        {
            // The nose is almost on already (11 deg): the shot is worth the speed.
            DogfightPlan p = Plan(0.78f, new Vec3(0f, 2100f, 500f), new Vec3(0f, 0f, 140f));
            Assert.Equal(DogfightIntent.Shoot, p.Intent);
            Assert.True(ClimbDeg(in p) > 8f, $"{ClimbDeg(in p):0} deg");
        }

        // ---- V25 in the core: 20261226_173751 t 94-113, 1050 m of climb at 1.05-1.16 of corner under a target 400-1280 m above

        private static DogfightPlan Leaving(float speedShare, float up)
        {
            var inp = new DogfightInput
            {
                Now = 10f, Self = new Vec3(0f, 2000f, 0f), Vel = new Vec3(0f, 0f, speedShare * Corner), Fwd = new Vec3(0f, 0f, 1f),
                Speed = speedShare * Corner, RadarAlt = 2000f, MinAlt = 60f, Corner = Corner, MaxSpeed = 500f, GLimit = 9f,
                HisPos = new Vec3(0f, 2000f + up, -900f), HisVel = new Vec3(60f, 0f, 0f), HisFwd = new Vec3(1f, 0f, 0f),
                GunRange = 1500f, GunMuzzle = 1000f, HisGunRange = 1500f, Slow = SlowPhase.Extend,
            };
            var st = new DogfightState();
            DogfightPlan p = Dogfight.Step(in inp, ref st);
            Assert.Equal(DogfightMove.Away, p.Move);
            return p;
        }

        [Theory]
        [InlineData(0.95f, 600f)]
        [InlineData(1.1f, 1200f)]
        [InlineData(1.25f, 2200f)]
        public void GainsSpeedBeforeHeightUnderATargetOutOfReach(float speedShare, float up)
        {
            DogfightPlan p = Leaving(speedShare, up);
            Assert.True(ClimbDeg(in p) <= 0.5f, $"climbs {ClimbDeg(in p):0} deg at {speedShare} of corner speed");
        }

        [Theory]
        [InlineData(1.35f, 2500f)] // speed enough now, even with the height still out of reach
        [InlineData(1.1f, 200f)]   // within reach
        public void ClimbsAwayWithSpeedOrUnderATargetWithinReach(float speedShare, float up)
        {
            DogfightPlan p = Leaving(speedShare, up);
            Assert.True(ClimbDeg(in p) > 8f, $"{ClimbDeg(in p):0} deg");
        }

        [Fact]
        public void IsFastSoonUnderATargetHangingFarAbove()
        {
            var d = new DuelSim
            {
                Pos = new Vec3(0f, 2000f, 0f), Vel = new Vec3(0f, 0f, DuelSim.Corner), HisPos = new Vec3(0f, 3700f, 900f), HisVel = new Vec3(50f, 0f, 0f),
            };
            while (d.Now < 60f && d.Vel.Length < 1.3f * DuelSim.Corner)
            {
                d.Run(0.0501f, (t, pos, vel) => vel);
            }
            Assert.True(d.Now < 9f, $"1.3 of corner speed after {d.Now:0.0} s");
        }
    }
}

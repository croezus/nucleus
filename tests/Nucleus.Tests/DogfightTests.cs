using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>V38–V41: the dogfight core attacks, keeps its speed and stays out of the ground.</summary>
    public class DogfightTests
    {
        private static Vec3 Toward(Vec3 vel, float speed) => vel.Normalized * speed;

        private static Vec3 Turn(Vec3 vel, float degPerSec) => Vec3.RotateY(vel, degPerSec * DuelSim.Dt);

        /// <summary>The player of 152315: 25 m up, 345 m/s, from 14 s on slowing down to 110 m/s, straight.</summary>
        private static DuelSim LowAndSlow() => new DuelSim
        {
            Pos = new Vec3(0f, 1090f, 0f), Vel = new Vec3(0f, -60f, 355f), HisPos = new Vec3(500f, 25f, 2900f), HisVel = new Vec3(0f, 0f, 345f),
        }.Run(60f, (t, p, v) => Toward(v, t < 8f ? 345f : Math.Max(110f, v.Length - 6f * DuelSim.Dt)));

        [Fact]
        public void ShootsAPlayerWhoFliesLowAndSlow()
        {
            DuelSim d = LowAndSlow();
            Assert.True(d.FirstShot <= 30f, "first shot at " + d.FirstShot);
            Assert.True(d.ShotSeconds >= 5f, "seconds on aim " + d.ShotSeconds);
            Assert.True(d.LongestPassive <= 6f, "passive for " + d.LongestPassive);
            Assert.True(d.LowestAlt > 30f, "lowest " + d.LowestAlt);
        }

        [Fact]
        public void KeepsAttackingALowSlowTarget()
        {
            // 60 s at 110 m/s and 25 m from the start: more than one pass.
            DuelSim d = new DuelSim
            {
                Pos = new Vec3(0f, 600f, 0f), Vel = new Vec3(0f, 0f, 190f), HisPos = new Vec3(0f, 25f, 1900f), HisVel = new Vec3(0f, 0f, 110f),
            }.Run(90f, (t, p, v) => v);
            Assert.True(d.ShotSeconds >= 8f, "seconds on aim " + d.ShotSeconds);
            Assert.True(d.SlowSeconds < 2f, "slow for " + d.SlowSeconds);
            Assert.True(d.LowestAlt > 30f, "lowest " + d.LowestAlt);
        }

        [Fact]
        public void ShootsATargetThatWeavesLow()
        {
            DuelSim d = new DuelSim
            {
                Pos = new Vec3(0f, 700f, 0f), Vel = new Vec3(0f, 0f, 240f), HisPos = new Vec3(300f, 60f, 2000f), HisVel = new Vec3(0f, 0f, 170f),
            }.Run(90f, (t, p, v) => Turn(v, (int)(t / 6f) % 2 == 0 ? 9f : -9f));
            Assert.True(d.ShotSeconds >= 3f, "seconds on aim " + d.ShotSeconds);
            Assert.True(d.LongestPassive <= 7f, "passive for " + d.LongestPassive);
            Assert.True(d.LowestAlt > 30f, "lowest " + d.LowestAlt);
        }

        [Fact]
        public void ChasesARunnerWithFullPower()
        {
            var d = new DuelSim
            {
                Pos = new Vec3(0f, 800f, 0f), Vel = new Vec3(0f, 0f, 260f), HisPos = new Vec3(0f, 40f, 2500f), HisVel = new Vec3(0f, 0f, 340f),
            };
            d.Run(30f, (t, p, v) => v);
            Assert.True(d.Vel.Length > 340f, "speed " + d.Vel.Length);
            Assert.True(d.LowestAlt > 100f, "lowest " + d.LowestAlt);
        }

        [Fact]
        public void TurningFightReachesAShot()
        {
            // Beside him, he turns level at 12°/s and 170 m/s at 1500 m.
            DuelSim d = new DuelSim
            {
                Pos = new Vec3(0f, 1500f, 0f), Vel = new Vec3(0f, 0f, 230f), HisPos = new Vec3(900f, 1500f, 0f), HisVel = new Vec3(0f, 0f, 170f),
            }.Run(60f, (t, p, v) => Turn(v, 12f));
            Assert.True(d.ShotSeconds >= 3f, "seconds on aim " + d.ShotSeconds);
            Assert.True(d.SlowSeconds < 5f, "slow for " + d.SlowSeconds);
        }

        [Fact]
        public void BreaksWhenHeIsBehindAndRegainsSpeedWhenSlow()
        {
            DogfightInput inp = Behind(200f);
            var st = new DogfightState();
            DogfightPlan p = Dogfight.Step(in inp, ref st);
            Assert.Equal(DogfightIntent.Survive, p.Intent);
            Assert.Equal(DogfightMove.Break, p.Move);
            inp = Behind(115f);
            st = new DogfightState();
            p = Dogfight.Step(in inp, ref st);
            Assert.Equal(DogfightMove.DiveTurn, p.Move);
            Assert.True(p.Point.Y < inp.Self.Y, "goes down for speed");
            Assert.True(p.SpeedTarget > DuelSim.Corner);
            Assert.False(p.HighAoa);
        }

        [Fact]
        public void NoJinkAfterJinkWhenSlow()
        {
            Assert.True(Dogfight.JinkAllowed(200f, 165f, 1f));
            Assert.False(Dogfight.JinkAllowed(120f, 165f, 2f));
            Assert.True(Dogfight.JinkAllowed(120f, 165f, 7f));
        }

        [Fact]
        public void TurnRadiusFollowsTheSpeed()
        {
            Assert.InRange(Dogfight.RadiusNow(190f, 165f, 9f), 380f, 500f);
            Assert.InRange(Dogfight.RadiusNow(300f, 165f, 9f), 950f, 1250f);
            // Below corner speed the lift falls with the square: the radius stays.
            Assert.Equal(Dogfight.RadiusNow(165f, 165f, 9f), Dogfight.RadiusNow(110f, 165f, 9f), 1);
        }

        [Theory]
        [InlineData(150f, 500f, 170f, DogfightMove.OneCircle)]
        [InlineData(190f, 900f, 190f, DogfightMove.TwoCircle)]
        [InlineData(130f, 1300f, 190f, DogfightMove.Slice)]
        [InlineData(260f, 1300f, 180f, DogfightMove.Vertical)]
        public void ChoosesTheTurnByGeometryAndEnergy(float speed, float range, float hisSpeed, DogfightMove move)
        {
            // He is abeam and flies the other way.
            var inp = new DogfightInput
            {
                Self = new Vec3(0f, 2000f, 0f), Vel = new Vec3(0f, 0f, speed), Fwd = new Vec3(0f, 0f, 1f), Speed = speed, RadarAlt = 2000f, MinAlt = 62f,
                Corner = 165f, MaxSpeed = 420f, GLimit = 9f, HisPos = new Vec3(range, 2000f, -100f), HisVel = new Vec3(0f, 0f, -hisSpeed),
                HisFwd = new Vec3(0f, 0f, -1f), GunRange = 1965f, GunMuzzle = 1000f, HisGunRange = 1800f,
            };
            var st = new DogfightState();
            DogfightPlan p = Dogfight.Step(in inp, ref st);
            Assert.Equal(DogfightIntent.Manoeuvre, p.Intent);
            Assert.Equal(move, p.Move);
        }

        [Fact]
        public void NoYoYoFarBehindHim()
        {
            // 152315, t 40: 2.5 km behind, 670 m above, faster than him.
            var inp = new DogfightInput
            {
                Self = new Vec3(0f, 700f, 0f), Vel = new Vec3(0f, 0f, 345f), Fwd = new Vec3(0f, 0f, 1f), Speed = 345f, RadarAlt = 700f, MinAlt = 62f,
                Corner = 165f, MaxSpeed = 420f, GLimit = 9f, HisPos = new Vec3(100f, 30f, 2500f), HisVel = new Vec3(0f, 0f, 280f),
                HisFwd = new Vec3(0f, 0f, 1f), GunRange = 1965f, GunMuzzle = 1000f, HisGunRange = 1800f,
            };
            var st = new DogfightState();
            DogfightPlan p = Dogfight.Step(in inp, ref st);
            Assert.Equal(DogfightIntent.Chase, p.Intent);
            Assert.True(p.Point.Y < 400f, "aims at " + p.Point.Y);
            Assert.True(p.SpeedTarget > 345f);
        }

        [Fact]
        public void LowPassLowersTheRecoveryHeightOnlyInAShallowDive()
        {
            Assert.True(GroundAvoid.RecoveryAltitude(62f, 190f, -33f, 9f, true) < 100f);
            Assert.True(GroundAvoid.RecoveryAltitude(62f, 190f, -33f, 9f, false) > 170f);
            Assert.Equal(GroundAvoid.RecoveryAltitude(62f, 190f, -120f, 9f, false), GroundAvoid.RecoveryAltitude(62f, 190f, -120f, 9f, true), 1);
        }

        private static DogfightInput Behind(float speed) => new DogfightInput
        {
            Self = new Vec3(0f, 900f, 0f), Vel = new Vec3(0f, 0f, speed), Fwd = new Vec3(0f, 0f, 1f), Speed = speed, RadarAlt = 900f, MinAlt = 62f,
            Corner = 165f, MaxSpeed = 420f, GLimit = 9f, HisPos = new Vec3(100f, 900f, -600f), HisVel = new Vec3(0f, 0f, 150f),
            HisFwd = new Vec3(0f, 0f, 1f), GunRange = 1965f, GunMuzzle = 1000f, HisGunRange = 1800f,
        };
    }
}

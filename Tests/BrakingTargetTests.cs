using System;
using System.Linq;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Terrain;
using Xunit;
using Xunit.Abstractions;

namespace Nucleus.Tests
{
    /// <summary>V53-V55, V58: the player of 195559 closes the throttle in a hard turn, then hangs in post-stall in front of the bot.</summary>
    public sealed class BrakingTargetTests
    {
        private readonly ITestOutputHelper _out;

        public BrakingTargetTests(ITestOutputHelper output) => _out = output;

        private static readonly TerrainGrid Flat = new TerrainGrid("flat", -10000.0, -10000.0, 500f, 40, 40,
            Enumerable.Repeat(TerrainGrid.EncodeHeight(3f), 1600).ToArray());

        /// <summary>From 98.7 on in the turn the bot was in.</summary>
        [Theory]
        [InlineData(92f, -14f)]
        [InlineData(95.5f, 0f)]
        [InlineData(97f, -90f)]
        [InlineData(98.7f, -83f)]
        [InlineData(103f, -80f)]
        [InlineData(107.4f, -86f)]
        [InlineData(108.6f, -86f)]
        public void TheBotBrakesWithHimAndShoots(float from, float bank)
        {
            LowChaseSim s = LowChaseSim.Start(BrakeRecording.Bot(from), BrakeRecording.BotVelocity(from), bank);
            s.Now = from;
            s.RealGun = true;
            s.Path = BrakeRecording.Player;
            s.Nose = BrakeRecording.PlayerNose;
            s.Ground = p => 3f;
            s.Map = Flat;
            float log = from;
            s.Log = l =>
            {
                if (s.Now >= log)
                {
                    log += 0.5f;
                    _out.WriteLine(l);
                }
            };
            float cut = float.NaN, worst = 0f, left = 0f;
            s.Each = (ata, throttle, range) =>
            {
                if (float.IsNaN(cut) && s.Now >= BrakeRecording.ThrottleBackAt && throttle <= 0.05f)
                {
                    cut = s.Now;
                }
                if (ata < 10f && range > 320f && range < 1200f && !s.Attacking)
                {
                    left += LowChaseSim.Dt;
                }
                if (s.Now > from + 1.5f && s.Now < 104f)
                {
                    worst = Math.Max(worst, ata);
                }
            };
            s.Run(115f - from);
            LowChaseSim.Shot[] aimed = s.Shots.Where(q => !q.Harass && q.At > 98f).ToArray();
            _out.WriteLine($"{from}: closed at {cut:0.0}, worst angle {worst:0}, first aimed {(aimed.Length > 0 ? aimed[0].At : -1f):0.0}, rounds {aimed.Length}, "
                + $"within 7 m {aimed.Count(q => q.Miss < 7f)}, passed {s.Passed:0.0}, lowest {s.LowestAgl:0}");
            Assert.True(from > 96f || cut < BrakeRecording.ThrottleBackAt + 2f, $"throttle closed at {cut:0.0}"); // his was closed at 97.7
            Assert.True(worst < 35f, $"nose {worst:0} deg off him");
            Assert.True(left < 0.3f, $"nose on him and no attack for {left:0.0} s");
            Assert.True(aimed.Length > 0 && aimed[0].At < 111f, "no aimed burst before 111 s");
            Assert.True(aimed.Count(q => q.Miss < 7f) >= (from < 104f ? 25 : 8), $"within 7 m {aimed.Count(q => q.Miss < 7f)}"); // V58
            Assert.True(s.LowestAgl > 25f, $"lowest {s.LowestAgl:0} m");
        }

        /// <summary>V58: a hit must not depend on how well the simulator knows the aircraft.</summary>
        [Theory]
        [InlineData(0.3f, 1f)]
        [InlineData(0.15f, 1.3f)]
        [InlineData(0.3f, 1.3f)]
        public void HitsWithAnotherAnswerToTheStick(float lag, float gain)
        {
            foreach ((float from, float bank) in new[] { (95.5f, 0f), (98.7f, -83f), (103f, -80f), (107.4f, -86f) })
            {
                LowChaseSim s = LowChaseSim.Start(BrakeRecording.Bot(from), BrakeRecording.BotVelocity(from), bank);
                s.Now = from;
                s.RealGun = true;
                s.Path = BrakeRecording.Player;
                s.Nose = BrakeRecording.PlayerNose;
                s.Ground = p => 3f;
                s.Map = Flat;
                s.Lag = lag;
                s.Gain = gain;
                s.Run(115f - from);
                int near = s.Shots.Count(q => !q.Harass && q.At > 98f && q.Miss < 7f);
                Assert.True(near >= 8, $"from {from}: within 7 m {near}");
            }
        }

        private static BfmSituation Hanging(float ata, float hisAta, float range = 655f) => new BfmSituation
        {
            Range = range, Ata = ata, HisAta = hisAta, OwnSpeed = 180f, HisSpeed = 50f, Corner = 185f, TurnRadius = 500f, RadarAlt = 340f,
        };

        [Fact]
        public void AReadyShotComesBeforeTheExtension()
        {
            // 195559 t 109.4: nose 1.7 deg off him at 680 m, his on us at 60 m/s: the bot flew past him with no round fired.
            BfmSituation s = Hanging(1.7f, 14f);
            Assert.Equal(SlowPhase.Slash, Bfm.NextSlow(SlowPhase.Slash, in s, 150f, Dogfight.SlowEnter, Dogfight.SlowExit));
            Assert.Equal(SlowPhase.Slash, Bfm.NextSlow(SlowPhase.None, in s, 150f, Dogfight.SlowEnter, Dogfight.SlowExit));
            s = Hanging(25f, 10f); // his gun comes on first
            Assert.Equal(SlowPhase.Extend, Bfm.NextSlow(SlowPhase.Slash, in s, 150f, Dogfight.SlowEnter, Dogfight.SlowExit));
            s = Hanging(1.7f, 14f, 280f);
            Assert.Equal(SlowPhase.Extend, Bfm.NextSlow(SlowPhase.Slash, in s, 150f, Dogfight.SlowEnter, Dogfight.SlowExit));
        }

        [Theory]
        [InlineData(1f)]
        [InlineData(-1f)]
        public void TheExtensionGoesPastTheSideAwayFromHisNose(float side)
        {
            var st = new DogfightState();
            var inp = new DogfightInput
            {
                Now = 1f, Self = new Vec3(0f, 1000f, 0f), Vel = new Vec3(0f, 0f, 200f), Fwd = new Vec3(0f, 0f, 1f), Speed = 200f, RadarAlt = 1000f, MinAlt = 60f,
                Corner = 185f, MaxSpeed = 400f, GLimit = 9f, HisPos = new Vec3(0f, 1000f, 500f), HisVel = new Vec3(0f, 0f, -50f),
                HisFwd = new Vec3(side * 0.3f, 0f, -1f).Normalized, GunRange = 2000f, GunMuzzle = 1000f, HisGunRange = 1800f, Slow = SlowPhase.Extend,
            };
            DogfightPlan p = Dogfight.Step(in inp, ref st);
            Assert.Equal(DogfightIntent.Extend, p.Intent);
            Assert.True(p.Point.X * side < -500f, $"point {p.Point.X:0}");
        }
    }
}

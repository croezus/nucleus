using System;
using System.Linq;
using Nucleus.Pure.Brain;
using Xunit;
using Xunit.Abstractions;

namespace Nucleus.Tests
{
    /// <summary>
    /// V48, V49: the bot behind the player of 192316 (<see cref="LowFightRecording"/>) held 800 m and emptied 302 rounds at 870-1355 m: 1 s of
    /// flight, in which he was somewhere else.
    /// </summary>
    public sealed class LowGunfightTests
    {
        private readonly ITestOutputHelper _out;

        public LowGunfightTests(ITestOutputHelper output) => _out = output;

        private static readonly float[] Starts = { 66f, 72f, 88f, 96f };

        [Fact]
        public void TheBotShootsFromClose()
        {
            int rounds = 0, close = 0;
            foreach (float from in Starts)
            {
                LowChaseSim s = Fly(from, 132f);
                float[] ranges = s.Shots.Where(q => !q.Harass).Select(q => q.Range).OrderBy(q => q).ToArray();
                Assert.True(ranges.Length > 30, $"{from}: aimed rounds {ranges.Length}");
                Assert.True(ranges[ranges.Length / 2] < 600f, $"{from}: median range {ranges[ranges.Length / 2]:0} m");
                Assert.True(s.Passed < 1f, $"{from}: in front of him {s.Passed:0.0} s");
                rounds += ranges.Length;
                close += s.Shots.Count(q => !q.Harass && q.Miss < 7f);
            }
            // Before: 16 of 381.
            Assert.True(close > 0.15f * rounds, $"within 7 m {close} of {rounds}");
        }

        private static GunTriggerInput Far(float now, float aimOff, bool jinking = false) => new GunTriggerInput
        {
            Now = now, AimOff = aimOff, TargetRadius = 7f, Range = 900f, FireRange = 1400f, BurstSeconds = 0.6f, AmmoShare = 1f, Skill = 3.5f,
            Jinking = jinking, RollA = 0.5f, RollB = 0.5f,
        };

        /// <summary>Seconds of fire and the longest silence over <paramref name="seconds"/>.</summary>
        private static (float fire, float silent, bool aimed) Hold(float seconds, Func<float, GunTriggerInput> input)
        {
            var t = new GunTrigger();
            t.Begin(0f);
            var rng = new Random(3);
            float fire = 0f, quiet = 0f, silent = 0f;
            bool aimed = false;
            for (float now = 0f; now < seconds; now += 0.02f)
            {
                GunTriggerInput inp = input(now);
                inp.RollA = (float)rng.NextDouble();
                inp.RollB = (float)rng.NextDouble();
                if (t.Step(in inp))
                {
                    fire += 0.02f;
                    quiet = 0f;
                    aimed |= !t.Harassing;
                }
                else
                {
                    quiet += 0.02f;
                    silent = Math.Max(silent, quiet);
                }
            }
            return (fire, silent, aimed);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FarFromAShotTheBotStillSendsShortBursts(bool jinking)
        {
            var r = Hold(60f, now => Far(now, 1.8f, jinking));
            Assert.False(r.aimed);
            Assert.True(r.silent < 5f, $"silent {r.silent:0.0} s");
            // A quarter of 540 rounds at 30 a second.
            Assert.InRange(r.fire, 3f, 9f);
        }

        [Fact]
        public void HarassingBurstsNeedTheNoseNearHimAndRounds()
        {
            Assert.Equal(0f, Hold(20f, now => Far(now, 4f)).fire);
            Assert.Equal(0f, Hold(20f, now =>
            {
                GunTriggerInput i = Far(now, 1.8f);
                i.AmmoShare = 0.3f;
                return i;
            }).fire);
        }

        [Fact]
        public void AnAimedBurstStopsWhenTheAimIsGone()
        {
            GunTriggerInput At(float now, float off)
            {
                GunTriggerInput i = Far(now, off);
                i.Range = 500f;
                return i;
            }
            Assert.True(Hold(0.2f, now => At(now, 0.1f)).fire > 0.15f);
            Assert.True(Hold(0.6f, now => At(now, now < 0.1f ? 0.1f : 5f)).fire < 0.2f);
        }

        private LowChaseSim Fly(float from, float to)
        {
            LowChaseSim s = LowChaseSim.Start(LowFightRecording.Bot(from), LowFightRecording.BotVelocity(from), 0f);
            s.Now = from;
            s.RealGun = true;
            s.Path = LowFightRecording.Player;
            s.Ground = LowFightRecording.Ground;
            s.Map = LowFightRecording.Grid;
            float log = from;
            s.Log = l =>
            {
                if (s.Now >= log)
                {
                    log += 2f;
                    _out.WriteLine(l);
                }
            };
            s.Run(to - from);
            float[] r = s.Shots.Select(q => q.Range).OrderBy(q => q).ToArray();
            _out.WriteLine($"{from}: rounds {r.Length}, harass {s.Shots.Count(q => q.Harass)}, median {(r.Length > 0 ? r[r.Length / 2] : 0f):0} m, within 7 m {s.Shots.Count(q => q.Miss < 7f)}, "
                + $"on {s.NoseOn:0} of {s.Seconds:0} s, passed {s.Passed:0.0}, lowest {s.LowestAgl:0}, override {s.Override:0.0}, inverted {s.Inverted:0.0}");
            return s;
        }
    }
}

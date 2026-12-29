using System;
using Nucleus.Pure.Brain;
using Xunit;
using Xunit.Abstractions;

namespace Nucleus.Tests
{
    /// <summary>V56: the bot makes an attacker who comes in too fast fly past.</summary>
    public sealed class OvershootTrapTests
    {
        private readonly ITestOutputHelper _out;

        public OvershootTrapTests(ITestOutputHelper output) => _out = output;

        private struct Result
        {
            public bool Past;
            public float Hit;
            public float OurShot;
            public float Slowest;
        }

        /// <summary>He flies lead pursuit with 8.5 G and closes the throttle only <paramref name="late"/> s after the bot begins.</summary>
        private Result Duel(float closure, float range, float late, bool trap, float off)
        {
            float own = 230f;
            var d = new DuelSim
            {
                Pos = new Vec3(0f, 2500f, 0f), Vel = new Vec3(0f, 0f, own), HisPos = Vec3.RotateY(new Vec3(0f, 0f, -range), off) + Vec3.Up * 2500f,
                HisVel = new Vec3(0f, 0f, own + closure), Dice = trap ? 0f : 1f,
            };
            var r = new Result { Slowest = own };
            float past = 0f;
            float speed = own + closure;
            d.Run(9f, (t, p, v) =>
            {
                Vec3 aim = Geometry.Lead(p, d.Pos, d.Vel - v, 1000f, 4f) - p;
                float to = Vec3.Distance(p, d.Pos);
                float ahead = Vec3.Angle(v, d.Pos - p);
                if (Vec3.Angle(v, aim) < 1.5f && to < 1000f && to > 60f)
                {
                    r.Hit += DuelSim.Dt;
                }
                bool now = Vec3.Angle(d.Vel, p - d.Pos) < 90f && ahead > 90f;
                past += now ? DuelSim.Dt : 0f;
                r.Past |= past > 0.5f;
                r.Slowest = Math.Min(r.Slowest, d.Vel.Length);
                float n = 8.5f * Math.Min(1f, speed * speed / (150f * 150f));
                speed += (t > late ? -14f : 2f - 0.05f * n * n) * DuelSim.Dt;
                speed = Math.Max(speed, 120f);
                float turn = Math.Min(Vec3.Angle(v, aim), n * 9.81f / speed * 57.3f * DuelSim.Dt);
                Vec3 f = v.Normalized, w = aim.Normalized;
                Vec3 side = w - f * Vec3.Dot(f, w);
                return (side.Length < 1e-4f ? f : (f + side.Normalized * (float)Math.Tan(turn / 57.3f)).Normalized) * speed;
            });
            r.OurShot = d.ShotSeconds;
            return r;
        }

        [Fact]
        public void HeFliesPastMoreOftenAndHitsNoMore()
        {
            int past = 0, pastBefore = 0, n = 0;
            float hit = 0f, hitBefore = 0f, shot = 0f, shotBefore = 0f, slowest = 999f;
            foreach (float closure in new[] { 45f, 60f, 70f, 80f, 100f })
            {
                foreach (float range in new[] { 180f, 250f, 330f })
                {
                    foreach (float late in new[] { 0f, 0.25f, 0.5f }) // in the game he slows down with the bot
                    {
                        foreach (float off in new[] { -20f, 5f, 15f })
                        {
                            Result a = Duel(closure, range, late, true, off), b = Duel(closure, range, late, false, off);
                            n++;
                            past += a.Past ? 1 : 0;
                            pastBefore += b.Past ? 1 : 0;
                            hit += a.Hit;
                            hitBefore += b.Hit;
                            shot += a.OurShot;
                            shotBefore += b.OurShot;
                            slowest = Math.Min(slowest, a.Slowest);
                        }
                    }
                }
            }
            _out.WriteLine($"past {past} (break {pastBefore}) of {n}, his gun on {hit / n:0.00} s ({hitBefore / n:0.00}), ours {shot / n:0.00} s ({shotBefore / n:0.00}), slowest {slowest:0}");
            Assert.True(past > 1.25f * pastBefore, $"past {past}, with the break {pastBefore} of {n}");
            Assert.True(hit <= 1.05f * hitBefore, $"his gun on {hit:0.0} s, with the break {hitBefore:0.0} s");
            Assert.True(shot > shotBefore, $"our gun on {shot:0.0} s, with the break {shotBefore:0.0} s");
        }

        private static OvershootInput In(float now, float skill = 3.5f, float dice = 0f) => new OvershootInput
        {
            Now = now, Range = 250f, Closure = 110f, Ata = 165f, HisAta = 5f, Speed = 200f, HisSpeed = 310f, Corner = 185f, RadarAlt = 2000f, MinAlt = 60f, Alone = true,
            Skill = skill, Dice = dice,
        };

        /// <summary>Tacview of 2026-12-26: 18 brakes, the attacker 35 m/s slower to 78 m/s faster at 380-590 m; none flew past, he slowed down as well.</summary>
        [Theory]
        [InlineData(382f, 1f)]
        [InlineData(545f, 23f)]
        [InlineData(504f, 26f)]
        [InlineData(504f, 44f)]
        [InlineData(531f, 43f)]
        [InlineData(460f, 78f)]
        public void NotOnTheClosureOfAnAttackerOnTheBeam(float range, float faster)
        {
            OvershootInput i = In(0f);
            i.Range = range;
            i.Closure = 100f;
            i.HisSpeed = i.Speed + faster;
            Assert.False(OvershootTrap.Chance(in i));
        }

        [Fact]
        public void OnlyWhenItPays()
        {
            OvershootInput i = In(0f);
            Assert.True(OvershootTrap.Chance(in i));
            i.HisSpeed = i.Speed + 20f;
            Assert.False(OvershootTrap.Chance(in i)); // he would stay behind
            i = In(0f);
            i.Speed = 150f;
            Assert.False(OvershootTrap.Chance(in i));
            i = In(0f);
            i.RadarAlt = 300f;
            Assert.False(OvershootTrap.Chance(in i)); // the low defence
            i = In(0f);
            i.Alone = false;
            Assert.False(OvershootTrap.Chance(in i));
        }

        /// <summary>First and last moment of the brake in 20 s, and how often it was used.</summary>
        private static (float first, float seconds, int times) Run(float skill, float dice)
        {
            var t = new OvershootTrap();
            float first = float.NaN, seconds = 0f;
            int times = 0;
            bool before = false;
            for (float now = 0f; now < 20f; now += 0.02f)
            {
                OvershootInput i = In(now, skill, dice);
                bool on = t.Step(in i);
                first = on && float.IsNaN(first) ? now : first;
                seconds += on ? 0.02f : 0f;
                times += on && !before ? 1 : 0;
                before = on;
            }
            return (first, seconds, times);
        }

        [Fact]
        public void ShortRareAndBySkill()
        {
            var ace = Run(4f, 0f);
            Assert.True(ace.first < 0.5f);
            Assert.Equal(2, ace.times);
            Assert.InRange(ace.seconds, 3.8f, 4.2f);
            Assert.True(Run(0f, 0f).first > 1f); // a weak pilot is late
            Assert.Equal(0, Run(0f, 0.5f).times); // and seldom thinks of it
            Assert.True(Run(4f, 0.5f).times > 0);
        }

        [Fact]
        public void EndsWhenHeIsPast()
        {
            var t = new OvershootTrap();
            for (float now = 0f; now < 0.5f; now += 0.02f)
            {
                OvershootInput i = In(now);
                t.Step(in i);
            }
            Assert.True(t.On);
            OvershootInput past = In(0.6f);
            past.Ata = 60f;
            Assert.False(t.Step(in past));
        }
    }
}

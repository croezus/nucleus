using System;
using Nucleus.Pure.Brain;
using Xunit;
using Xunit.Abstractions;

namespace Nucleus.Tests
{
    /// <summary>V38: 20261226_173459 t 108-129: a target turns 17 deg/s at 172 m/s, the bot sits 370 m behind it and the gun stays 9-17 deg behind the lead point.</summary>
    public sealed class GunLagTests
    {
        private readonly ITestOutputHelper _out;

        public GunLagTests(ITestOutputHelper output) => _out = output;

        /// <summary>He circles; the bot starts behind him on the same circle, <paramref name="lag"/> degrees behind the tangent.</summary>
        private LowChaseSim Circle(float speed, float rateDeg, float behind, float gain, float lag, float height = 3000f)
        {
            float w = rateDeg / 57.29578f, r = speed / w, back = behind / r;
            Vec3 At(float a) => new Vec3(r * (float)Math.Cos(a), height, r * (float)Math.Sin(a));
            Vec3 tangent = new Vec3((float)Math.Sin(back), 0f, (float)Math.Cos(back));
            var sim = LowChaseSim.Start(At(-back), Vec3.RotateY(tangent, lag) * speed, -78f);
            sim.Path = t => At(w * t);
            sim.Gain = gain;
            sim.Skill = 2.75f;
            return sim;
        }

        /// <summary>The answer of the game's airframe is not known: the simulator turns with 1, 0.85 and 0.7 of the computed rate.</summary>
        [Theory]
        [InlineData(1f)]
        [InlineData(0.85f)]
        [InlineData(0.7f)]
        public void TheGunComesOnSoonerAndStays(float gain)
        {
            float before = 0f, now = 0f;
            foreach (float rate in new[] { 12f, 15f, 17f, 19f })
            {
                LowChaseSim o = Circle(172f, rate, 370f, gain, 13f);
                o.HoldLag = false;
                o.Run(20f);
                LowChaseSim s = Circle(172f, rate, 370f, gain, 13f).Run(20f);
                _out.WriteLine($"gain {gain} rate {rate}: on aim {o.OnAim:0.0} -> {s.OnAim:0.0} first {o.FirstShot:0.0} -> {s.FirstShot:0.0}");
                Assert.True(s.OnAim > o.OnAim, $"rate {rate}: on aim {o.OnAim:0.0} -> {s.OnAim:0.0} s");
                Assert.False(s.FirstShot > o.FirstShot, $"rate {rate}: first shot {o.FirstShot:0.0} -> {s.FirstShot:0.0} s");
                before += o.OnAim;
                now += s.OnAim;
            }
            Assert.True(now > 1.15f * before, $"on aim {before:0.0} -> {now:0.0} s");
        }

        /// <summary>He flies straight for 2 s with the gun on him, then breaks and keeps turning.</summary>
        private LowChaseSim Break(float his, float rateDeg, float behind, float speed, float gain, float height)
        {
            float w = rateDeg / 57.29578f, r = his / w;
            var sim = LowChaseSim.Start(new Vec3(0f, height, -behind), new Vec3(0f, 0f, speed), 0f);
            sim.Path = t => t < 2f
                ? new Vec3(0f, height, his * t)
                : new Vec3(r * (1f - (float)Math.Cos(w * (t - 2f))), height, his * 2f + r * (float)Math.Sin(w * (t - 2f)));
            sim.Gain = gain;
            sim.Skill = 2.75f;
            return sim;
        }

        /// <summary>18 duels of 20261227: in the gun attack 15-90 deg behind the lead point, both at 7 G and 200-225 m/s (corner 168): the circles are equal.</summary>
        [Theory]
        [InlineData(3000f)]
        [InlineData(120f)]
        public void NoFasterThanTheCircleThatReachesHim(float height)
        {
            float before = 0f, now = 0f, lagBefore = 0f, lagNow = 0f;
            int better = 0, worse = 0;
            foreach (float gain in new[] { 1f, 0.85f, 0.7f })
            foreach (float speed in new[] { 200f, 225f, 290f })
            foreach (float rate in new[] { 14f, 16f, 18f, 20f })
            foreach (float his in new[] { 200f, 215f, 230f })
            {
                LowChaseSim Run(bool circle)
                {
                    LowChaseSim s = Break(his, rate, 580f, speed, gain, height);
                    s.CircleInGuns = circle;
                    return s.Run(25f);
                }
                LowChaseSim o = Run(false), n = Run(true);
                better += n.OnAim > o.OnAim + 0.2f ? 1 : 0;
                worse += n.OnAim < o.OnAim - 0.2f ? 1 : 0;
                if (Math.Abs(o.OnAim - n.OnAim) > 0.2f)
                {
                    _out.WriteLine($"h {height} gain {gain} v {speed} his {his} rate {rate}: on aim {o.OnAim:0.0} -> {n.OnAim:0.0} over5 {o.Lagging:0.0} -> {n.Lagging:0.0}");
                }
                before += o.OnAim;
                now += n.OnAim;
                lagBefore += o.Lagging;
                lagNow += n.Lagging;
            }
            _out.WriteLine($"SUM h {height}: better {better} worse {worse}, on aim {before:0.0} -> {now:0.0}, over 5 deg {lagBefore:0.0} -> {lagNow:0.0}");
            Assert.True(now >= before && lagNow <= lagBefore, $"on aim {before:0.0} -> {now:0.0}, over 5 deg {lagBefore:0.0} -> {lagNow:0.0}");
        }

        /// <summary>Near the ground the upright turn and the fine stick keep the gun on better (extra pull there: over 5 deg for 88 s instead of 16).</summary>
        [Fact]
        public void NearTheGroundNothingChanges()
        {
            foreach (float speed in new[] { 230f, 290f })
            {
                LowChaseSim o = Circle(speed, 9f, 500f, 0.85f, 11f, 120f);
                o.HoldLag = false;
                o.Run(20f);
                LowChaseSim s = Circle(speed, 9f, 500f, 0.85f, 11f, 120f).Run(20f);
                Assert.Equal(o.Lagging, s.Lagging, 3);
                Assert.True(s.Lagging < 6f, $"{s.Lagging:0.0} s");
            }
        }

        [Fact]
        public void OnlyALastingLagBehindHim()
        {
            var l = new GunLag();
            for (float t = 0f; t < 0.9f; t += 0.1f)
            {
                Assert.False(l.Step(true, 10f, t)); // the nose is still on its way
            }
            Assert.False(l.Step(true, 4f, 0.95f));
            Assert.False(l.Step(true, 10f, 1.1f)); // starts again
            Assert.True(l.Step(true, 10f, 2.2f));
            Assert.True(l.Step(true, 3f, 2.3f));
            Assert.False(l.Step(true, 1.5f, 2.4f));
            l.Step(true, 10f, 3f);
            Assert.True(l.Step(true, 10f, 4.1f));
            Assert.False(l.Step(false, 10f, 4.2f)); // not behind him
        }
    }
}

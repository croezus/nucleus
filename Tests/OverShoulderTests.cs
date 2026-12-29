using System;
using Nucleus.Pure.Brain;
using Xunit;
using Xunit.Abstractions;

namespace Nucleus.Tests
{
    /// <summary>V59: the FS-12's missile over the shoulder.</summary>
    public sealed class OverShoulderTests
    {
        private const float Dt = 0.02f;
        private const float Corner = 160f;
        private readonly ITestOutputHelper _out;

        public OverShoulderTests(ITestOutputHelper output) => _out = output;

        private struct Result
        {
            public bool Began;
            /// <summary>Seconds from the start to the launch, and the range then.</summary>
            public float Shot;
            public float ShotRange;
            public float Seconds;
            public float Lowest;
            public float EndAlpha;
            public float EndSpeed;
            public float MaxAlpha;
            /// <summary>Farthest the nose left the vertical plane of the start before it was 60° from him, deg.</summary>
            public float Sideways;
        }

        /// <summary>
        /// A rigid aircraft with the fly-by-wire's rates (<paramref name="authority"/> × 0.9 rad/s, first order lag), a wing of 9 g at corner speed that
        /// stalls, a flat plate's drag, thrust 1.1 of the weight. It shows whether the logic works, not whether the game's fins hold.
        /// </summary>
        private static Result Fly(float speed, float range, float hisSpeed, float authority, float offTail, float minRange = 1000f, bool missile = true, float bank = 0f)
        {
            const float MaxRate = 51.6f;
            var r = new Result { Shot = float.NaN, Lowest = 0f };
            Vec3 pos = new Vec3(0f, 3000f, 0f), vel = new Vec3(0f, 0f, speed);
            Vec3 f = new Vec3(0f, 0f, 1f), u = new Vec3((float)Math.Sin(bank / 57.3f), (float)Math.Cos(bank / 57.3f), 0f);
            Vec3 his = pos + Vec3.RotateY(new Vec3(0f, 0f, -range), offTail);
            float pitchRate = 0f, rollRate = 0f, limit = 1f, launched = float.NegativeInfinity, began = float.NaN, ready = 0f;
            var flip = new OverShoulder();
            for (float now = 100f; now < 125f; now += Dt)
            {
                Vec3 right = Vec3.Cross(u, f).Normalized;
                Vec3 to = his - pos;
                float v = vel.Length;
                float q = v * v / (Corner * Corner);
                float ata = Vec3.Angle(f, to);
                float alpha = Vec3.Angle(f, vel);
                var i = new FlipInput
                {
                    Now = now, Range = to.Length, Ata = ata, HisAta = 5f, HisSpeed = hisSpeed, Speed = v, Corner = Corner, QRatio = q, RadarAlt = pos.Y,
                    MinAlt = 60f, UpY = u.Y, ToHim = new Vec3(Vec3.Dot(to, right), Vec3.Dot(to, u), Vec3.Dot(to, f)),
                    BodyUp = new Vec3(right.Y, u.Y, f.Y), Alpha = alpha, MaxPitchRate = MaxRate, MissileReady = missile && float.IsNaN(r.Shot),
                    MissileMinRange = minRange, LastLaunchAt = launched, Alone = true, Skill = 4f, Dice = 0f,
                };
                bool on = flip.Step(in i, out FlipStick s);
                if (!on)
                {
                    if (r.Began)
                    {
                        r.Seconds = now - began;
                        r.EndAlpha = alpha;
                        r.EndSpeed = v;
                    }
                    return r;
                }
                began = float.IsNaN(began) ? now : began;
                r.Began = true;
                r.Lowest = Math.Min(r.Lowest, pos.Y - 3000f);
                r.MaxAlpha = Math.Max(r.MaxAlpha, alpha);
                if (ata > 60f)
                {
                    r.Sideways = Math.Max(r.Sideways, (float)Math.Asin(Math.Min(1f, Math.Abs(f.X))) * 57.3f);
                }
                ready += Dt;
                if (float.IsNaN(r.Shot) && missile && ready > 0.25f)
                {
                    ready = 0f;
                    if (ata < 30f && to.Length > minRange)
                    {
                        r.Shot = now - began;
                        r.ShotRange = to.Length;
                        launched = now;
                    }
                }
                limit += ((q > 1.2f ? 1f : 0f) - limit) * Dt; // the game blends the G limit out over about a second
                float raw = -s.Pitch * MaxRate * authority;
                float limited = -s.Pitch * 9f * 9.81f / Math.Max(v, 0.75f * Corner) * 57.3f;
                pitchRate += (raw + (limited - raw) * limit - pitchRate) * Dt / 0.3f;
                rollRate += (s.Roll * 170f * authority - rollRate) * Dt / 0.3f;
                Vec3 f2 = (f + u * (pitchRate / 57.3f * Dt)).Normalized;
                Vec3 u2 = (u + right * (rollRate / 57.3f * Dt)).Normalized;
                f = f2;
                u = (u2 - f * Vec3.Dot(u2, f)).Normalized;
                Vec3 vn = vel.Normalized;
                Vec3 lift = f - vn * Vec3.Dot(f, vn);
                float sin = lift.Length;
                float a = alpha / 57.3f;
                Vec3 acc = Vec3.Up * -9.81f + f * (s.Throttle > 0.9f ? 10.8f : 0f);
                acc += (sin > 1e-3f ? lift * (1f / sin) : Vec3.Zero) * (115f * q * (float)Math.Sin(2f * a));
                acc += vn * (-q * (1.5f + 110f * sin * sin + (s.Throttle < 0.1f ? 4f : 0f)));
                vel += acc * Dt;
                pos += vel * Dt;
                his += to * (-hisSpeed * Dt / Math.Max(1f, to.Length));
            }
            r.Seconds = 99f;
            return r;
        }

        [Fact]
        public void NoseComesOverTheMissileLeavesAndItFliesAgain()
        {
            int n = 0;
            foreach (float speed in new[] { 135f, 160f, 190f, 215f })
            {
                foreach (float range in new[] { 2600f, 3400f, 4300f })
                {
                    foreach (float authority in new[] { 0.7f, 1f })
                    {
                        foreach (float off in new[] { -20f, 0f, 8f, 25f })
                        {
                            Result r = Fly(speed, range, 230f, authority, off);
                            string what = $"{speed:0} m/s, {range:0} m, x{authority:0.0}, {off:0} deg: shot {r.Shot:0.0} s at {r.ShotRange:0} m, over in {r.Seconds:0.0} s, "
                                + $"height {r.Lowest:0} m, AoA {r.MaxAlpha:0} -> {r.EndAlpha:0}, {r.EndSpeed:0} m/s";
                            _out.WriteLine(what);
                            n++;
                            Assert.True(r.Began, what);
                            Assert.True(r.Shot < (authority < 1f ? 7f : 6f), what);
                            Assert.True(r.EndAlpha < 30f && r.EndSpeed > 75f, what);
                            Assert.True(r.Lowest > -0.7f * OverShoulder.MinHeight, what);
                        }
                    }
                }
            }
            Assert.Equal(96, n);
        }

        /// <summary>The user's flight 205656: the bot was already banked 50-77° when it saw him, and 205320: from 40° of bank the nose went round to the side.</summary>
        [Fact]
        public void FromABankItRollsLevelAndGoesOverTheTop()
        {
            foreach (float bank in new[] { -77f, -56f, -40f, 0f, 30f, 70f })
            {
                foreach (float off in new[] { -15f, 0f, 10f, 20f })
                {
                    Result r = Fly(195f, 2750f, 240f, 1f, off, 300f, true, bank);
                    string what = $"bank {bank:0}, {off:0} deg: shot {r.Shot:0.0} s at {r.ShotRange:0} m, sideways {r.Sideways:0}, over in {r.Seconds:0.0} s, height {r.Lowest:0} m";
                    _out.WriteLine(what);
                    Assert.True(r.Began, what);
                    Assert.True(r.Shot < 7f, what);
                    Assert.True(r.Sideways < 25f, what);
                    Assert.True(r.EndAlpha < 30f && r.Lowest > -0.7f * OverShoulder.MinHeight, what);
                }
            }
        }

        [Fact]
        public void FinsThatDoNotHoldEndItEarly()
        {
            Result r = Fly(160f, 3000f, 230f, 0.2f, 0f);
            _out.WriteLine($"over in {r.Seconds:0.0} s, height {r.Lowest:0} m");
            Assert.True(r.Began && float.IsNaN(r.Shot));
            Assert.True(r.Seconds < 13f);
        }

        private static FlipInput In(float now, float skill = 4f, float dice = 0f) => new FlipInput
        {
            Now = now, Range = 2500f, Ata = 170f, HisAta = 5f, HisSpeed = 230f, Speed = 170f, Corner = Corner, QRatio = 1.13f, RadarAlt = 3000f, MinAlt = 60f,
            UpY = 1f, ToHim = new Vec3(0f, 0.1f, -1f), BodyUp = Vec3.Up, Alpha = 5f, MaxPitchRate = 51.6f, MissileReady = true, MissileMinRange = 1000f,
            LastLaunchAt = float.NegativeInfinity, Alone = true, Skill = skill, Dice = dice,
        };

        [Fact]
        public void OnlyWhenItPays()
        {
            FlipInput i = In(0f);
            Assert.True(OverShoulder.Chance(in i));
            i.MissileReady = false;
            Assert.False(OverShoulder.Chance(in i));
            i = In(0f);
            i.Alone = false;
            Assert.False(OverShoulder.Chance(in i));
            i = In(0f);
            i.Range = 1300f;
            Assert.False(OverShoulder.Chance(in i)); // he would be inside the missile's shortest range
            i = In(0f);
            i.RadarAlt = 900f;
            Assert.False(OverShoulder.Chance(in i));
            i = In(0f);
            i.HisAta = 90f;
            Assert.False(OverShoulder.Chance(in i)); // he does not chase
            i = In(0f);
            i.QRatio = 2.5f;
            Assert.False(OverShoulder.Chance(in i));
            i = In(0f);
            i.UpY = 0.1f;
            Assert.False(OverShoulder.Chance(in i));
        }

        [Fact]
        public void RareAndOnlyForGoodPilots()
        {
            foreach (float skill in new[] { 0f, 1f })
            {
                var t = new OverShoulder();
                for (float now = 0f; now < 300f; now += 0.1f)
                {
                    FlipInput i = In(now, skill);
                    Assert.False(t.Step(in i, out _));
                }
            }
            var rng = new System.Random(5);
            int begun = 0;
            for (int k = 0; k < 400; k++)
            {
                var t = new OverShoulder();
                FlipInput i = In(0f, 4f, (float)rng.NextDouble());
                begun += t.Step(in i, out _) ? 1 : 0;
                i = In(5f);
                i.Now = OverShoulder.SkipPause - 1f; // let go: not again at once
                Assert.True(t.Flying(0f) || !t.Step(in i, out _));
            }
            Assert.InRange(begun, 150, 250);
        }

        [Fact]
        public void ThePracticeMissionTakesEveryChance()
        {
            var t = new OverShoulder();
            FlipInput i = In(0f, 4f, 0.99f);
            Assert.False(t.Step(in i, out _));
            t = new OverShoulder();
            i.Practice = true;
            Assert.True(t.Step(in i, out _));
            i.Now = 1f; // broken off
            Assert.False(t.Step(in i, out _));
            i.Now = 1f + OverShoulder.PracticePause + 0.1f;
            Assert.True(t.Step(in i, out _));
        }

        [Fact]
        public void AnotherModeEndsIt()
        {
            var t = new OverShoulder();
            FlipInput i = In(0f);
            Assert.True(t.Step(in i, out _));
            Assert.True(t.Flying(0.1f));
            Assert.False(t.Flying(0.5f));
            i.Now = 0.5f;
            Assert.False(t.Step(in i, out _));
            i.Now = OverShoulder.Pause - 1f;
            Assert.False(t.Step(in i, out _));
            i.Now = OverShoulder.Pause + 1f;
            Assert.True(t.Step(in i, out _));
        }
    }
}

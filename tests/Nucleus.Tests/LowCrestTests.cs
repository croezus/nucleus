using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Terrain;
using Xunit;
using Xunit.Abstractions;

namespace Nucleus.Tests
{
    /// <summary>
    /// V50: 192316 t 82-87: the player rolled over a crest and pulled down after the ground, the bot pushed level and stood 350 m above him.
    /// The roll is an option: it is flown only where a push or a turn downwards is not enough.
    /// </summary>
    public sealed class LowCrestTests
    {
        private readonly ITestOutputHelper _out;

        public LowCrestTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void BehindACrestTheBotComesDownAfterHim()
        {
            float sum = 0f;
            int n = 0;
            foreach (float from in new[] { 62f, 66f, 70f, 74f })
            {
                LowChaseSim s = Chase(from, LowFightRecording.Ground, LowFightRecording.Grid);
                while (s.Now < 100f)
                {
                    s.Run(0.1f);
                    if (s.Now > 82f && s.Now < 90f)
                    {
                        sum += s.Pos.Y - s.Path(s.Now).Y;
                        n++;
                    }
                }
                _out.WriteLine($"{from}: lowest {s.LowestAgl:0}, inverted {s.Inverted:0.0}");
                Assert.True(s.LowestAgl > 25f, $"{from}: {s.LowestAgl:0} m over the ground");
            }
            // Without the map 270 m.
            Assert.True(sum / n < 190f, $"above him {sum / n:0} m");
        }

        /// <summary>The map is wrong by up to 10 m and has no trees or houses.</summary>
        [Fact]
        public void AnErrorOfTheMapIsNoImpact()
        {
            for (int seed = 0; seed < 3; seed++)
            {
                int k = seed;
                for (float from = 62f; from < 104f; from += 6f)
                {
                    LowChaseSim s = Chase(from, p => LowFightRecording.Ground(p) + 10f * (float)Math.Sin(p.X / 41f + k) * (float)Math.Cos(p.Z / 53f + 2 * k)
                        + ((int)Math.Floor(p.X / 40f) * 7 + (int)Math.Floor(p.Z / 40f) * 13 + k) % 31 / 30 * 15f, LowFightRecording.Grid);
                    s.Run(130f - from);
                    Assert.True(s.LowestAgl > 5f, $"{seed}/{from}: {s.LowestAgl:0} m over the ground");
                }
            }
        }

        [Fact]
        public void OverFlatGroundTheBotDoesNotRollOver()
        {
            TerrainGrid flat = Grid((x, z) => 0f);
            foreach (float his in new[] { 60f, 150f })
            {
                LowChaseSim s = LowChaseSim.Start(new Vec3(0f, his + 60f, -700f), new Vec3(0f, 0f, 260f), 0f);
                s.Path = t => new Vec3(400f * (float)Math.Sin(t * 0.3f), his, 250f * t);
                s.Map = flat;
                s.Run(20f);
                Assert.True(s.Inverted < 0.1f, $"his height {his}: inverted {s.Inverted:0.0} s");
                Assert.True(s.LowestAgl > 35f, $"{s.LowestAgl:0} m");
            }
        }

        [Fact]
        public void TheMapSeesTheGroundFallAndRise()
        {
            var vel = new Vec3(0f, 0f, 300f);
            var pos = new Vec3(0f, 360f, 0f);
            float falls = LowRoom.Sink(Grid((x, z) => Math.Max(0f, Math.Min(300f, 300f - 0.8f * z))), pos, 60f, vel, vel, 9f, LowRoom.Floor);
            float level = LowRoom.Sink(Grid((x, z) => 300f), pos, 60f, vel, vel, 9f, LowRoom.Floor);
            float rises = LowRoom.Sink(Grid((x, z) => 300f + Math.Max(0f, 0.4f * (z - 200f))), pos, 60f, vel, vel, 9f, LowRoom.Floor);
            _out.WriteLine($"{falls:0.00} {level:0.00} {rises:0.00}");
            Assert.True(falls > 0.3f && LowRoom.DownBankDeg(falls, 300f, 0f) > 150f);
            Assert.InRange(level, 0f, 0.12f);
            Assert.True(rises < -0.05f);
        }

        private static LowChaseSim Chase(float from, Func<Vec3, float> ground, TerrainGrid map)
        {
            LowChaseSim s = LowChaseSim.Start(LowFightRecording.Bot(from), LowFightRecording.BotVelocity(from), 0f);
            s.Now = from;
            s.RealGun = true;
            s.Path = LowFightRecording.Player;
            s.Ground = ground;
            s.Map = map;
            return s;
        }

        private static TerrainGrid Grid(Func<float, float, float> height)
        {
            const int N = 160;
            var h = new ushort[N * N];
            for (int z = 0; z < N; z++)
            {
                for (int x = 0; x < N; x++)
                {
                    h[z * N + x] = TerrainGrid.EncodeHeight(height((x + 0.5f) * 50f - 4000f, (z + 0.5f) * 50f - 1500f));
                }
            }
            return new TerrainGrid("t", -4000, -1500, 50f, N, N, h);
        }
    }
}

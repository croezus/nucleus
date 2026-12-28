using System;
using System.Linq;
using System.Threading.Tasks;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Random;
using Nucleus.Pure.Terrain;
using Xunit;
using Xunit.Abstractions;

namespace Nucleus.Tests
{
    /// <summary>
    /// V52: a bot with a gun behind it near the ground. The jink climbed to 600 m and burned the speed to 120 m/s; the player of 192316 stayed at
    /// 56 m, at 320 m/s, and changed his turn every 1-3 s.
    /// </summary>
    public sealed class LowEvadeTests
    {
        private readonly ITestOutputHelper _out;

        public LowEvadeTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void OnThePlayersGroundItIsHarderToHitThanTheJinkAndStaysLowAndFast()
        {
            LowChaseSim[] jink = OnHisGround(LowChaseSim.Defence.Jink), evade = OnHisGround(LowChaseSim.Defence.Evade);
            _out.WriteLine($"600 m: jink {jink.Average(s => s.Hits(600f)):0.00} evade {evade.Average(s => s.Hits(600f)):0.00}; "
                + $"800 m: jink {jink.Average(s => s.Hits(800f)):0.00} evade {evade.Average(s => s.Hits(800f)):0.00}; height {Median(jink):0} / {Median(evade):0} m");
            Assert.True(evade.Average(s => s.Hits(600f)) < 0.9f * jink.Average(s => s.Hits(600f)));
            Assert.True(evade.Average(s => s.Hits(800f)) < 0.75f * jink.Average(s => s.Hits(800f)));
            Assert.True(Median(evade) < 120f, $"{Median(evade):0} m");
            Assert.True(evade.Average(s => s.Vel.Length) > 1.5f * LowChaseSim.Corner);
        }

        [Theory]
        [InlineData(0f, 80f)]
        [InlineData(150f, 120f)]
        [InlineData(600f, float.MaxValue)]
        public void LongFlightsWithAnErrorOfTheMapHitNothing(float peak, float height)
        {
            var runs = new LowChaseSim[24];
            Parallel.For(0, runs.Length, i =>
            {
                TerrainGrid g = Hills(i % 8, peak);
                float top = Enumerable.Range(0, 30).Max(k => g.SampleHeight(0, k * 50));
                LowChaseSim s = LowChaseSim.Start(new Vec3(0f, top + 90f, 0f), new Vec3(0f, 0f, 260f), 0f);
                s.Map = g;
                s.Dice = new ModRandom(i);
                s.Skill = i % 5;
                s.Ground = p => g.SampleHeight(p.X, p.Z) + 10f * (float)(Math.Sin(p.X / 41f + i) * Math.Cos(p.Z / 53f + 2 * i));
                runs[i] = s.Defend(LowChaseSim.Defence.Evade, 90f);
            });
            _out.WriteLine($"lowest {runs.Min(s => s.LowestAgl):0}, median {Median(runs):0}");
            Assert.True(runs.Min(s => s.LowestAgl) > 10f, $"{runs.Min(s => s.LowestAgl):0} m over the ground");
            Assert.True(Median(runs) < height, $"median {Median(runs):0} m");
        }

        [Fact]
        public void TheTurnsAreIrregular_AndAWeakPilotChangesThemLate()
        {
            float[] Gaps(float skill)
            {
                LowChaseSim s = LowChaseSim.Start(new Vec3(0f, 60f, 0f), new Vec3(0f, 0f, 300f), 0f);
                s.Map = Hills(0, 0f);
                s.Skill = skill;
                var gaps = new System.Collections.Generic.List<float>();
                float at = 0f;
                int turns = 0;
                while (s.Now < 60f)
                {
                    s.Defend(LowChaseSim.Defence.Evade, 0.1f);
                    if (s.EvadeState.Turns != turns)
                    {
                        turns = s.EvadeState.Turns;
                        gaps.Add(s.Now - at);
                        at = s.Now;
                    }
                }
                return gaps.Skip(1).ToArray();
            }
            float[] ace = Gaps(4f), weak = Gaps(0f);
            Assert.InRange(ace.Average(), 1.3f, 3f);
            Assert.True(ace.Max() - ace.Min() > 1f);
            Assert.True(weak.Average() > 1.4f * ace.Average());
        }

        [Theory]
        [InlineData(true, 100f, 260f, 9f, 800f, true, true)]
        [InlineData(false, 100f, 260f, 9f, 800f, true, false)] // no terrain map
        [InlineData(true, 900f, 260f, 9f, 800f, true, false)] // high
        [InlineData(true, 100f, 110f, 9f, 800f, true, false)] // slow
        [InlineData(true, 100f, 260f, 4f, 800f, true, false)] // heavy
        [InlineData(true, 100f, 260f, 9f, 3000f, true, false)] // far
        [InlineData(true, 100f, 260f, 9f, 800f, false, false)] // from the front
        public void ItIsFlownOnlyWhereItFits(bool map, float alt, float speed, float g, float range, bool behind, bool expected) =>
            Assert.Equal(expected, LowEvade.Applies(false, map, alt, speed, LowChaseSim.Corner, g, range, behind));

        private static LowChaseSim[] OnHisGround(LowChaseSim.Defence kind)
        {
            var runs = new LowChaseSim[30];
            Parallel.For(0, runs.Length, i =>
            {
                float t = 66f + i;
                LowChaseSim s = LowChaseSim.Start(LowFightRecording.Player(t) + Vec3.Up * 20f, (LowFightRecording.Player(t + 0.25f) - LowFightRecording.Player(t - 0.25f)) * 2f, 0f);
                s.Map = LowFightRecording.Grid;
                s.Ground = LowFightRecording.Ground;
                s.Dice = new ModRandom(i);
                runs[i] = s.Defend(kind, 22f);
            });
            return runs;
        }

        private static float Median(LowChaseSim[] runs)
        {
            float[] all = runs.SelectMany(s => s.Agls).OrderBy(a => a).ToArray();
            return all[all.Length / 2];
        }

        /// <summary>Hills of 0.7-4 km; with a peak of 600 m their steepest slopes are over 100 %.</summary>
        private static TerrainGrid Hills(int seed, float peak)
        {
            const int N = 600;
            var r = new Random(seed);
            var w = new double[12, 4];
            for (int i = 0; i < 12; i++)
            {
                double l = 700 + r.NextDouble() * 3500, a = r.NextDouble() * 6.28;
                w[i, 0] = Math.Cos(a) * 6.28 / l;
                w[i, 1] = Math.Sin(a) * 6.28 / l;
                w[i, 2] = r.NextDouble() * 6.28;
                w[i, 3] = l / 4200;
            }
            var h = new ushort[N * N];
            for (int z = 0; z < N; z++)
            {
                for (int x = 0; x < N; x++)
                {
                    double v = 0, sum = 0;
                    for (int i = 0; i < 12; i++)
                    {
                        v += w[i, 3] * Math.Sin(w[i, 0] * x * 100 + w[i, 1] * z * 100 + w[i, 2]);
                        sum += w[i, 3];
                    }
                    h[z * N + x] = TerrainGrid.EncodeHeight((float)Math.Max(0, peak * (0.35 + v / sum * 1.6)));
                }
            }
            return new TerrainGrid("hills", -30000, -30000, 100f, N, N, h);
        }
    }
}

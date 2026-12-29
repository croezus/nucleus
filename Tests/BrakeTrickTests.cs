using System;
using System.Linq;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Terrain;
using Xunit;
using Xunit.Abstractions;

namespace Nucleus.Tests
{
    /// <summary>V58: level flight, the bot well behind, the player brakes hard so that it flies past: it has to come on and hit him instead.</summary>
    public sealed class BrakeTrickTests
    {
        private readonly ITestOutputHelper _out;

        public BrakeTrickTests(ITestOutputHelper output) => _out = output;

        private static readonly TerrainGrid Flat = new TerrainGrid("flat", -10000.0, -10000.0, 500f, 40, 40,
            Enumerable.Repeat(TerrainGrid.EncodeHeight(3f), 1600).ToArray());

        /// <summary>His path in steps of 0.05 s: 250 m/s, from 3 s on 20 m/s2 down to 60 m/s, with a turn, and then falling.</summary>
        private static Vec3[] Path(float turn, float height)
        {
            var path = new Vec3[1000];
            Vec3 p = new Vec3(0f, height, 0f), dir = new Vec3(0f, 0f, 1f);
            float speed = 250f, fall = 0f;
            for (int i = 0; i < path.Length; i++)
            {
                path[i] = p;
                float t = i * 0.05f;
                if (t > 3f)
                {
                    speed = Math.Max(60f, speed - 20f * 0.05f);
                    dir = Vec3.RotateY(dir, turn * 0.05f);
                }
                fall = speed <= 60f ? Math.Min(40f, fall + 5f * 0.05f) : 0f;
                p += (dir * speed - Vec3.Up * fall) * 0.05f;
            }
            return path;
        }

        [Theory]
        [InlineData(900f, 0f, 1500f)]
        [InlineData(1500f, 0f, 1500f)]
        [InlineData(2500f, 0f, 1500f)]
        [InlineData(900f, 12f, 1500f)]
        [InlineData(1500f, 12f, 1500f)]
        [InlineData(2500f, 12f, 1500f)]
        [InlineData(1500f, -12f, 500f)]
        public void TheBrakeIsPunished(float behind, float turn, float height)
        {
            Vec3[] path = Path(turn, height);
            LowChaseSim s = LowChaseSim.Start(new Vec3(80f, height - 30f, -behind), new Vec3(0f, 0f, 270f), 0f);
            s.RealGun = true;
            s.Path = t =>
            {
                float f = Math.Max(0f, t) / 0.05f;
                int i = Math.Min(path.Length - 2, (int)f);
                return path[i] + (path[i + 1] - path[i]) * (f - i);
            };
            s.Ground = p => 3f;
            s.Map = Flat;
            s.Log = _out.WriteLine;
            s.Run(30f);
            LowChaseSim.Shot[] aimed = s.Shots.Where(q => !q.Harass && q.At > 3f).ToArray();
            int near = aimed.Count(q => q.Miss < 7f);
            _out.WriteLine($"{behind:0}/{turn:0}/{height:0}: rounds {aimed.Length}, within 7 m {near}, first {(aimed.Length > 0 ? aimed[0].At : -1f):0.0}, passed {s.Passed:0.0}, lowest {s.LowestAgl:0}");
            Assert.True(near >= 15, $"within 7 m {near}");
        }
    }
}

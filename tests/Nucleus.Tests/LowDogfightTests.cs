using System;
using Nucleus.Pure.Brain;
using Xunit;
using Xunit.Abstractions;

namespace Nucleus.Tests
{
    /// <summary>V42–V45: match 160002 of 2026-12-25: the player flew straight and low for 45 s, the bot behind him rolled from wing to wing.</summary>
    public class LowDogfightTests
    {
        private readonly ITestOutputHelper _out;

        public LowDogfightTests(ITestOutputHelper output) => _out = output;

        /// <summary>The player's x, altitude, z and height over the ground each second from t = 57.9 s (Tacview 279.8 s).</summary>
        private static readonly int[,] Player =
        {
            { -7015, 144, -426, 120 }, { -7251, 146, -347, 127 }, { -7487, 171, -268, 61 }, { -7723, 200, -187, 16 }, { -7941, 178, -114, 117 },
            { -8173, 112, -35, 99 }, { -8404, 55, 44, 53 }, { -8639, 41, 123, 40 }, { -8866, 47, 201, 45 }, { -9100, 57, 281, 53 },
            { -9323, 67, 358, 46 }, { -9546, 102, 435, 32 }, { -9767, 150, 512, 60 }, { -9965, 202, 582, 24 }, { -10182, 248, 658, 19 },
            { -10397, 239, 733, 25 }, { -10605, 199, 806, 13 }, { -10818, 153, 880, 41 }, { -11031, 145, 955, 43 }, { -11240, 176, 1029, 37 },
            { -11430, 198, 1097, 58 }, { -11634, 197, 1171, 46 }, { -11839, 210, 1246, 36 }, { -12026, 254, 1317, 37 }, { -12219, 292, 1391, 10 },
            { -12412, 297, 1464, 15 }, { -12591, 277, 1534, 52 }, { -12774, 283, 1606, 29 }, { -12938, 275, 1671, 32 }, { -13111, 238, 1741, 20 },
            { -13284, 206, 1810, 23 }, { -13456, 166, 1878, 10 }, { -13630, 141, 1945, 32 }, { -13809, 119, 2011, 23 }, { -13988, 96, 2076, 14 },
            { -14154, 92, 2133, 19 }, { -14333, 108, 2191, 31 }, { -14512, 123, 2248, 43 }, { -14684, 129, 2303, 34 }, { -14865, 132, 2359, 19 },
            { -15043, 155, 2411, 4 }, { -15204, 199, 2454, 31 }, { -15374, 201, 2504, 37 }, { -15542, 210, 2553, 68 }, { -15693, 234, 2591, 88 },
        };

        private static Vec3 PlayerAt(float t)
        {
            int last = Player.GetLength(0) - 1;
            int i = Math.Max(0, Math.Min(last - 1, (int)Math.Floor(t)));
            float k = t - i;
            Vec3 At(int n) => new Vec3(Player[n, 0], Player[n, 1], Player[n, 2]);
            return At(i) + (At(i + 1) - At(i)) * k;
        }

        /// <summary>The ground under the player's path, by the way flown along it.</summary>
        private static float Ground(Vec3 p)
        {
            int last = Player.GetLength(0) - 1;
            int i = 0;
            while (i < last - 1 && Player[i + 1, 0] > p.X)
            {
                i++;
            }
            float k = Math.Max(0f, Math.Min(1f, (Player[i, 0] - p.X) / (Player[i, 0] - Player[i + 1, 0])));
            float a = Player[i, 1] - Player[i, 3];
            float b = Player[i + 1, 1] - Player[i + 1, 3];
            return a + (b - a) * k;
        }

        private LowChaseSim Report(LowChaseSim d)
        {
            _out.WriteLine($"nose on {d.NoseOn / d.Seconds:P0}, on aim {d.OnAim:0.0} s, first {d.FirstShot:0.0}, inverted {d.Inverted:0.0} s, override {d.Override:0.0} s, lowest {d.LowestAgl:0} m, max range {d.MaxRange:0}");
            return d;
        }

        [Theory]
        [InlineData(0f, 100f)]     // as recorded
        [InlineData(150f, 0f)]     // higher
        [InlineData(300f, -60f)]
        public void StaysOnThePlayerOf160002(float higher, float roll)
        {
            var d = LowChaseSim.Start(new Vec3(-6469f, 193f + higher, -729f), new Vec3(-225f, -19f, 86f), roll);
            d.Path = PlayerAt;
            d.Ground = Ground;
            d.Log = _out.WriteLine;
            Report(d.Run(43f));
            Assert.True(d.NoseOn >= 0.4f * d.Seconds, $"nose within 5 deg {d.NoseOn:0} of {d.Seconds:0} s");
            Assert.True(d.FirstShot <= 10f, "first shot at " + d.FirstShot);
            Assert.True(d.Inverted < 0.1f, "inverted for " + d.Inverted);
            Assert.True(d.LowestAgl > 15f, "lowest " + d.LowestAgl);
        }

        [Fact]
        public void FollowsALowWeavingTarget()
        {
            // 80 m up over flat ground, 200 m/s, 8 deg/s to and fro every 7 s.
            Vec3 At(float t)
            {
                Vec3 p = new Vec3(0f, 80f, 900f), v = new Vec3(0f, 0f, 200f);
                for (float x = 0f; x < t; x += 0.05f)
                {
                    v = Vec3.RotateY(v, ((int)(x / 7f) % 2 == 0 ? 8f : -8f) * 0.05f);
                    p += v * 0.05f;
                }
                return p;
            }
            var path = new Vec3[1300];
            for (int i = 0; i < path.Length; i++)
            {
                path[i] = At(i * 0.05f);
            }
            var d = LowChaseSim.Start(new Vec3(0f, 330f, 0f), new Vec3(0f, 0f, 230f), 0f);
            d.Path = t =>
            {
                float f = Math.Max(0f, t) / 0.05f;
                int i = Math.Min(path.Length - 2, (int)f);
                return path[i] + (path[i + 1] - path[i]) * (f - i);
            };
            d.Log = _out.WriteLine;
            Report(d.Run(50f));
            Assert.True(d.NoseOn >= 0.3f * d.Seconds, $"nose within 5 deg {d.NoseOn:0} of {d.Seconds:0} s");
            Assert.True(d.Inverted < 0.1f, "inverted for " + d.Inverted);
            Assert.True(d.LowestAgl > 25f, "lowest " + d.LowestAgl);
        }
    }
}

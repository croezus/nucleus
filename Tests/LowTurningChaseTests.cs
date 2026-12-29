using System;
using Nucleus.Pure.Brain;
using Xunit;
using Xunit.Abstractions;

namespace Nucleus.Tests
{
    /// <summary>
    /// V46: the player turns at 50-190 m with the bot behind and 330 m above him (190339 of 2026-12-25, t 59-88, Tacview). The bot stood at 85 deg
    /// of bank for 27 s at up to 8.8 G with its nose level: the pull had no part that went down.
    /// </summary>
    public sealed class LowTurningChaseTests
    {
        private readonly ITestOutputHelper _out;

        public LowTurningChaseTests(ITestOutputHelper output) => _out = output;

        /// <summary>Time, x, z, altitude, height over the ground.</summary>
        private static readonly float[,] Player =
        {
            { 56f, -14076f, 239f, 281f, 252f },
            { 57f, -14368f, 56f, 309f, 272f },
            { 58.1f, -14630f, -164f, 265f, 195f },
            { 59.1f, -14830f, -423f, 216f, 144f },
            { 60.1f, -14961f, -727f, 188f, 72f },
            { 61.1f, -15012f, -1051f, 191f, 72f },
            { 62.1f, -14974f, -1376f, 204f, 66f },
            { 63.1f, -14878f, -1684f, 204f, 114f },
            { 64.1f, -14715f, -1960f, 186f, 91f },
            { 65.2f, -14496f, -2184f, 167f, 90f },
            { 66.2f, -14235f, -2342f, 167f, 73f },
            { 67.2f, -13955f, -2445f, 186f, 40f },
            { 68.2f, -13668f, -2485f, 212f, 101f },
            { 69.2f, -13391f, -2446f, 235f, 172f },
            { 70.2f, -13135f, -2337f, 248f, 188f },
            { 71.2f, -12926f, -2171f, 252f, 192f },
            { 72.2f, -12773f, -1955f, 250f, 160f },
            { 73.3f, -12683f, -1710f, 245f, 154f },
            { 74.3f, -12651f, -1456f, 237f, 136f },
            { 75.3f, -12691f, -1211f, 230f, 123f },
            { 76.3f, -12801f, -994f, 225f, 124f },
            { 77.3f, -12966f, -826f, 224f, 121f },
            { 78.3f, -13170f, -723f, 227f, 122f },
            { 79.4f, -13390f, -686f, 223f, 113f },
            { 80.4f, -13603f, -722f, 215f, 105f },
            { 81.4f, -13780f, -828f, 208f, 92f },
            { 82.4f, -13906f, -988f, 201f, 82f },
            { 83.4f, -13970f, -1175f, 199f, 98f },
            { 84.4f, -13958f, -1363f, 205f, 123f },
            { 85.4f, -13874f, -1525f, 220f, 139f },
            { 86.5f, -13737f, -1635f, 249f, 189f },
            { 87.5f, -13575f, -1678f, 296f, 222f },
            { 88.5f, -13428f, -1661f, 373f, 289f },
        };

        private static readonly float[,] Bot =
        {
            { 56f, -13135f, 551f, 211f, 146f },
            { 57f, -13483f, 622f, 235f, 203f },
            { 58.1f, -13837f, 606f, 274f, 254f },
            { 59.1f, -14162f, 504f, 314f, 290f },
            { 60.1f, -14451f, 321f, 352f, 323f },
            { 61.1f, -14684f, 76f, 390f, 325f },
            { 62.1f, -14894f, -196f, 421f, 333f },
            { 63.1f, -15070f, -486f, 446f, 335f },
            { 64.1f, -15197f, -804f, 467f, 344f },
            { 65.2f, -15249f, -1139f, 486f, 365f },
            { 66.2f, -15214f, -1473f, 504f, 364f },
            { 67.2f, -15093f, -1783f, 521f, 389f },
            { 68.2f, -14896f, -2048f, 537f, 417f },
            { 69.2f, -14639f, -2247f, 553f, 447f },
            { 70.2f, -14339f, -2378f, 567f, 480f },
            { 71.2f, -14034f, -2469f, 575f, 411f },
            { 72.2f, -13723f, -2510f, 577f, 455f },
            { 73.3f, -13417f, -2481f, 577f, 509f },
            { 74.3f, -13142f, -2372f, 575f, 517f },
            { 75.3f, -12920f, -2193f, 573f, 512f },
            { 76.3f, -12767f, -1959f, 570f, 483f },
            { 77.3f, -12699f, -1698f, 566f, 475f },
            { 78.3f, -12719f, -1442f, 561f, 473f },
            { 79.4f, -12809f, -1212f, 555f, 448f },
            { 80.4f, -12947f, -1020f, 544f, 442f },
            { 81.4f, -13121f, -889f, 531f, 435f },
            { 82.4f, -13319f, -827f, 516f, 414f },
            { 83.4f, -13511f, -846f, 500f, 395f },
            { 84.4f, -13670f, -929f, 481f, 377f },
            { 85.4f, -13783f, -1055f, 459f, 349f },
            { 86.5f, -13842f, -1209f, 434f, 350f },
            { 87.5f, -13837f, -1372f, 404f, 334f },
            { 88.5f, -13768f, -1519f, 369f, 309f },
        };

        private static Vec3 At(float t)
        {
            int n = Player.GetLength(0);
            int i = 1;
            while (i < n - 3 && Player[i + 1, 0] <= t)
            {
                i++;
            }
            float u = (t - Player[i, 0]) / (Player[i + 1, 0] - Player[i, 0]);
            Vec3 P(int k) => new Vec3(Player[k, 1], Player[k, 3], Player[k, 2]);
            Vec3 a = P(i - 1), b = P(i), c = P(i + 1), d = P(i + 2);
            // Catmull-Rom
            return (b * 2f + (c - a) * u + (a * 2f - b * 5f + c * 4f - d) * (u * u) + (b * 3f - a - c * 3f + d) * (u * u * u)) * 0.5f;
        }

        /// <summary>The ground both flew over, from their altitude less their height.</summary>
        private static float Ground(Vec3 p)
        {
            double sum = 0, weight = 0;
            foreach (float[,] track in new[] { Player, Bot })
            {
                for (int k = 0; k < track.GetLength(0); k++)
                {
                    double dx = track[k, 1] - p.X, dz = track[k, 2] - p.Z;
                    double w = 1.0 / (dx * dx + dz * dz + 40000.0);
                    sum += w * (track[k, 3] - track[k, 4]);
                    weight += w;
                }
            }
            return (float)(sum / weight);
        }

        [Theory]
        [InlineData(62.4f)]
        [InlineData(66.4f)]
        [InlineData(73.5f)]
        public void TheBotComesDownInTheTurn(float from)
        {
            LowChaseSim s = Fly(from, out float above, out float best);
            Assert.True(s.LowestAgl > 30f, $"lowest {s.LowestAgl:0} m");
            Assert.True(above < 170f, $"above him {above:0} m");
            Assert.True(best < 5f, $"best nose {best:0} deg");
            Assert.True(s.Inverted < 0.1f * s.Seconds, $"over 110 deg {s.Inverted:0.0} s");
            Assert.True(s.Override < 0.1f * s.Seconds, $"override {s.Override:0.0} s");
        }

        /// <summary>V47: in the steady turn the aim point stood 3-5 deg below the gun for 10 s: at 80 deg of bank only the rudder worked on it.</summary>
        [Theory]
        [InlineData(62.4f)]
        [InlineData(66.4f)]
        public void TheGunComesOnInTheTurn(float from)
        {
            LowChaseSim s = Fly(from, out _, out _);
            Assert.True(s.OnAim > 2f, $"on aim {s.OnAim:0.0} s");
            Assert.True(s.FirstShot < 80f, $"first shot {s.FirstShot:0.0}");
        }

        private LowChaseSim Fly(float from, out float aboveHim, out float best)
        {
            int k = 0;
            while (Bot[k, 0] < from)
            {
                k++;
            }
            Vec3 P(int i) => new Vec3(Bot[i, 1], Bot[i, 3], Bot[i, 2]);
            Vec3 vel = (P(k + 1) - P(k - 1)) * (1f / (Bot[k + 1, 0] - Bot[k - 1, 0]));
            LowChaseSim s = LowChaseSim.Start(P(k), vel, -85f);
            s.Now = from;
            s.Path = At;
            s.Ground = Ground;
            float above = 0f, n = 0f;
            best = float.MaxValue;
            float log = from;
            s.Log = l =>
            {
                if (s.Now >= log)
                {
                    log += 1f;
                    _out.WriteLine(l);
                }
            };
            while (s.Now < 86f)
            {
                s.Run(0.1f);
                Vec3 his = At(s.Now);
                best = Math.Min(best, Geometry.OffNose(s.Pos, s.Fwd, his));
                if (s.Now > from + 6f)
                {
                    above += s.Pos.Y - his.Y;
                    n++;
                }
            }
            _out.WriteLine($"{from}: above him {above / n:0} m, best nose {best:0.0} deg, on {s.NoseOn:0.0} of {s.Seconds:0.0} s, on aim {s.OnAim:0.0}, first {s.FirstShot:0.0}, over 110 deg {s.Inverted:0.0}, override {s.Override:0.0}, lowest {s.LowestAgl:0}");
            aboveHim = above / n;
            return s;
        }
    }
}

using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>
    /// The guns fight 142153 on 0.22.46, 2026-12-25 (open-issues V28, V29): the player gave the bot his tail and ran at 40 m and 341 m/s,
    /// the KR-67 climbed back from 919 to 1400 m, throttled back to 0.27 and flew level.
    /// </summary>
    public sealed class PvpLowChaseTests
    {
        private const float MinAlt = 60f;
        private const float G = 9f;

        // ---- V28: down after a low player

        [Fact]
        public void BotGoesDownAfterAPlayerNearTheGround()
        {
            // t 88: 1398 m, 275 m/s, he is 2393 m away and 1356 m below, 35° off the nose
            float dist = (float)Math.Sqrt(2393f * 2393f - 1356f * 1356f);
            Assert.True(GroundAvoid.LowestAim(1398f, MinAlt, 275f, G, dist, 35f) < -1000f);
            // t 56: 919 m, 259 m/s, 1563 m away and 874 m below
            Assert.True(GroundAvoid.LowestAim(919f, MinAlt, 259f, G, 1296f, 39f) < -400f);
        }

        [Fact]
        public void ChaseLevelsOffAboveTheGround()
        {
            Assert.InRange(GroundAvoid.LowestAim(MinAlt + GroundAvoid.ChaseFloor, MinAlt, 275f, G, 2000f, 10f), -1f, 1f);
            Assert.True(GroundAvoid.LowestAim(150f, MinAlt, 275f, G, 2000f, 10f) > 100f); // below it: up again
            Assert.InRange(GroundAvoid.LowestAim(1000f, MinAlt, 275f, G, 50000f, 10f), -721f, -719f); // never under the floor
        }

        [Fact]
        public void DiveGetsShallowerTowardsTheFloor()
        {
            float last = -1f;
            for (float h = 0f; h <= 3000f; h += 50f)
            {
                float a = GroundAvoid.MaxDiveAngle(h, 275f, G);
                Assert.True(a >= last);
                last = a;
            }
            Assert.Equal(0f, GroundAvoid.MaxDiveAngle(0f, 275f, G), 3);
            Assert.InRange(GroundAvoid.MaxDiveAngle(1118f, 275f, G), 40f, 60f);
            Assert.InRange(GroundAvoid.MaxDiveAngle(220f, 275f, G), 10f, 20f);
            Assert.Equal(90f, last, 1);
        }

        [Fact]
        public void AllowedDiveDoesNotWakeTheGroundOverride()
        {
            foreach (float g in new[] { 6f, 9f, 12f })
            {
                for (float v = 120f; v <= 400f; v += 40f)
                {
                    for (float agl = MinAlt + GroundAvoid.ChaseFloor; agl <= 3000f; agl += 60f)
                    {
                        double dive = GroundAvoid.MaxDiveAngle(agl - MinAlt - GroundAvoid.ChaseFloor, v, g) * Math.PI / 180.0;
                        foreach (float bank in new[] { 0f, 90f })
                        {
                            var inp = new GroundAvoidInput
                            {
                                RadarAlt = agl, MinAlt = MinAlt, Speed = v, VelY = -v * (float)Math.Sin(dive), GLimit = g,
                                BodyUp = bank > 0f ? new Vec3(1f, 0f, 0f) : new Vec3(0f, 1f, 0f),
                                ObstacleDist = float.PositiveInfinity, ObstacleFacing = 1f,
                            };
                            Assert.False(GroundAvoid.Check(in inp).Fire, $"v {v} agl {agl} g {g} bank {bank}");
                        }
                    }
                }
            }
        }

        [Fact]
        public void HardNoseLowTurnKeepsTheOldDeck()
        {
            float deck = GroundAvoid.TurnDeck(MinAlt, 275f, G) - 1000f;
            Assert.Equal(deck, GroundAvoid.LowestAim(1000f, MinAlt, 275f, G, 1500f, 90f), 1);
            Assert.Equal(deck, GroundAvoid.LowestAim(1000f, MinAlt, 275f, G, 1500f, 170f), 1);
            float at75 = GroundAvoid.LowestAim(1000f, MinAlt, 275f, G, 1500f, 75f);
            Assert.InRange(at75, GroundAvoid.LowestAim(1000f, MinAlt, 275f, G, 1500f, 59f) + 1f, deck - 1f); // no jump between the two
        }

        // ---- V29: no throttling back behind a faster player who runs

        private static BfmSituation S(float range, float ata, float hisAta, float own, float his) => new BfmSituation
        {
            Range = range, Ata = ata, HisAta = hisAta, OwnSpeed = own, HisSpeed = his, Corner = 169.7f, Closure = -56f,
            TurnRadius = 1300f, RadarAlt = 1400f, HasTvc = true, ThrustToWeight = 1.39f,
        };

        [Fact]
        public void BotSpeedsUpBehindAPlayerWhoRuns()
        {
            BfmSituation s = S(2393f, 35f, 145f, 275f, 341f); // t 88: the cap was 271 m/s
            Assert.InRange(Bfm.KeepEnergy(183f, in s, 600f, false), 350f, 380f);
            Assert.Equal(320f, Bfm.KeepEnergy(183f, in s, 320f, false), 1); // never above the top speed
            s = S(2393f, 35f, 145f, 350f, 341f);
            Assert.InRange(Bfm.KeepEnergy(183f, in s, 600f, false), 350f, 380f); // still when it has his speed
        }

        [Fact]
        public void TurningFightKeepsItsSpeed()
        {
            BfmSituation s = S(1000f, 35f, 145f, 230f, 341f); // close
            Assert.InRange(Bfm.KeepEnergy(183f, in s, 600f, false), 183f, 1.6f * 169.7f + 1f);
            s = S(2000f, 90f, 100f, 230f, 341f); // across
            Assert.InRange(Bfm.KeepEnergy(183f, in s, 600f, true), 183f, 1.4f * 169.7f + 1f);
            s = S(2000f, 35f, 145f, 230f, 341f);
            Assert.Equal(143f, Bfm.KeepEnergy(143f, in s, 600f, false), 1); // slow on purpose
        }
    }
}

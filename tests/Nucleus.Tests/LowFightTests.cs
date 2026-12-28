using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>
    /// open-issues V30 (limits audit, group 1): 78 % of the dogfight samples of nine Cold Front matches lie below 600 m, where fixed heights
    /// took the hard pull, the gun and the downward jink away. The question is now whether the pull-out still fits.
    /// </summary>
    public sealed class LowFightTests
    {
        private const float MinAlt = 60f;

        [Fact]
        public void HardPullIsAllowedLowInLevelFlight()
        {
            Assert.True(GroundAvoid.RoomToPull(300f, MinAlt, 220f, 0f, 9f));
            Assert.True(GroundAvoid.RoomToPull(300f, MinAlt, 220f, -20f, 9f));
            Assert.False(GroundAvoid.RoomToPull(100f, MinAlt, 220f, 0f, 9f));
        }

        [Fact]
        public void SteepDiveNeedsMoreHeightThanTheOldLimit()
        {
            Assert.False(GroundAvoid.RoomToPull(700f, MinAlt, 250f, -200f, 9f));
            Assert.True(GroundAvoid.RoomToPull(2500f, MinAlt, 250f, -200f, 9f));
        }

        [Fact]
        public void RoomToPullNeverWakesTheGroundOverride()
        {
            int allowed = 0;
            foreach (float g in new[] { 6f, 9f, 12f })
            {
                for (float v = 100f; v <= 400f; v += 50f)
                {
                    for (float agl = 100f; agl <= 3000f; agl += 50f)
                    {
                        for (float vy = 0f; vy >= -v; vy -= 20f)
                        {
                            if (!GroundAvoid.RoomToPull(agl, MinAlt, v, vy, g))
                            {
                                continue;
                            }
                            allowed++;
                            foreach (float x in new[] { 0f, 1f, -1f })
                            {
                                var inp = new GroundAvoidInput
                                {
                                    RadarAlt = agl, MinAlt = MinAlt, Speed = v, VelY = vy, GLimit = g, ObstacleDist = float.PositiveInfinity,
                                    ObstacleFacing = 1f, BodyUp = new Vec3(x, x == 0f ? 1f : 0f, 0f),
                                };
                                Assert.False(GroundAvoid.Check(in inp).Fire, $"v {v} agl {agl} vy {vy} g {g} bank {x * 90f}");
                            }
                        }
                    }
                }
            }
            Assert.True(allowed > 1000);
        }

        [Fact]
        public void JinkGoesDownBelow800Metres()
        {
            Assert.True(GroundAvoid.RoomToPullDown(600f, MinAlt, 200f, 0f, 9f));
            Assert.False(GroundAvoid.RoomToPullDown(600f, MinAlt, 200f, -120f, 9f));
            Assert.False(GroundAvoid.RoomToPullDown(200f, MinAlt, 200f, 0f, 9f));
        }

        /// <summary>
        /// The worst downward pull: the lift vector straight down at the G limit for as long as the rule allows, then 1.5 s without lift
        /// while the aircraft rolls upright, then a pull-out at the G a recovery can count on. Past the vertical the same pull is the pull-out
        /// (its direction points up again), so it goes on at that G until level.
        /// </summary>
        [Fact]
        public void DownwardPullLeavesTheGroundAlone()
        {
            const float dt = 0.02f;
            foreach (float g in new[] { 6f, 9f, 12f })
            {
                for (float v = 100f; v <= 350f; v += 25f)
                {
                    for (float start = 150f; start <= 1500f; start += 50f)
                    {
                        float h = start, angle = 0f, upright = -1f, lowest = start;
                        for (float t = 0f; t < 30f; t += dt)
                        {
                            float vy = -v * (float)Math.Sin(angle);
                            bool pastVertical = upright < 0f && angle > 0.5f * (float)Math.PI;
                            if (pastVertical && angle >= (float)Math.PI)
                            {
                                break;
                            }
                            if (upright < 0f && !pastVertical && !GroundAvoid.RoomToPullDown(h, MinAlt, v, vy, g))
                            {
                                upright = t + 1.5f;
                            }
                            if (upright < 0f)
                            {
                                angle += (pastVertical ? GroundAvoid.EffectiveG(g) : g) * 9.81f / v * dt;
                            }
                            else if (t < upright)
                            {
                                angle += 9.81f * (float)Math.Cos(angle) / v * dt;
                            }
                            else if (angle <= 0f)
                            {
                                break;
                            }
                            else
                            {
                                angle -= GroundAvoid.EffectiveG(g) * 9.81f / v * dt;
                            }
                            h -= v * (float)Math.Sin(angle) * dt;
                            lowest = Math.Min(lowest, h);
                        }
                        Assert.True(lowest > Math.Min(MinAlt, start - 60f), $"v {v} start {start} g {g} lowest {lowest:0}");
                    }
                }
            }
        }

        [Fact]
        public void ImminentKillIsNotGivenUpNearTheGround()
        {
            var s = new BfmSituation
            {
                Range = 600f, Ata = 15f, HisAta = 150f, OwnSpeed = 70f, HisSpeed = 150f, Corner = 170f, TurnRadius = 900f, OwnPitch = 10f,
                RadarAlt = 300f,
            };
            Assert.NotEqual(BfmBranch.Accel, Bfm.Branch(in s));
            s.LowForPull = true;
            Assert.Equal(BfmBranch.Accel, Bfm.Branch(in s));
        }
    }
}

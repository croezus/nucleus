using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>TU1 (tracker #167): the 30 mm chin turret of the Chicane, limits from the game's files.</summary>
    public class TurretThreatTests
    {
        private static readonly TurretGun Chin = new TurretGun
        {
            Range = 2000f, MaxTargetSpeed = 200f, TraverseDeg = 120f, MinElevationDeg = -60f, MaxElevationDeg = 10f,
        };
        private static readonly Vec3 Helo = new Vec3(0f, 100f, 0f);
        private static readonly Vec3 North = new Vec3(0f, 0f, 1f);

        private static Vec3 At(float bearing, float range, float elevation = 0f)
        {
            float e = elevation * (float)Math.PI / 180f;
            return Helo + Vec3.RotateY(North, bearing) * (range * (float)Math.Cos(e)) + Vec3.Up * (range * (float)Math.Sin(e));
        }

        private static bool In(Vec3 self) => TurretThreat.InEnvelope(in Chin, Helo, North, Vec3.Up, self);

        private static bool Fires(Vec3 self, float since = 0.2f, float speed = 150f, bool player = false, float barrelOff = 0f) =>
            TurretThreat.Trigger(in Chin, Helo, North, Vec3.Up, Vec3.RotateY(self - Helo, barrelOff), since, player, self, speed);

        [Fact]
        public void TargetAtTheSideIsInReach()
        {
            Assert.True(In(At(90f, 1500f)));
            Assert.True(In(At(-110f, 1500f)));
            Assert.True(In(At(0f, 1500f, -40f)));
            // The rule for a fixed gun sees nothing there.
            Assert.False(GunsLogic.JinkTrigger(1500f, 2000f, 90f, 1f, 5f, 120f, false));
        }

        [Fact]
        public void BehindAboveAndFarAreSafe()
        {
            Assert.False(In(At(150f, 1000f)));
            Assert.False(In(At(-150f, 1000f)));
            Assert.False(In(At(30f, 1000f, 15f)));
            Assert.False(In(At(30f, 2100f)));
            TurretGun none = default;
            Assert.False(TurretThreat.InEnvelope(in none, Helo, North, Vec3.Up, At(0f, 500f)));
        }

        [Fact]
        public void ABankedHelicopterReachesHigher()
        {
            // 30° of bank to the left: a target on the right is 30° lower against its plane.
            Vec3 up = new Vec3(-0.5f, 0.866f, 0f);
            Assert.True(TurretThreat.InEnvelope(in Chin, Helo, North, up, At(90f, 1000f, 35f)));
            Assert.False(TurretThreat.InEnvelope(in Chin, Helo, North, up, At(-90f, 1000f, 0f)));
        }

        [Fact]
        public void OnlyAGunThatFiresTowardsUsIsAThreat()
        {
            Vec3 self = At(90f, 1500f);
            Assert.True(Fires(self));
            Assert.False(Fires(self, since: 3f));
            Assert.False(Fires(self, barrelOff: 60f)); // it shoots at somebody else
            Assert.False(Fires(self, speed: 260f));    // too fast for the automatic turret
            Assert.True(Fires(self, speed: 260f, player: true));
        }

        [Theory]
        [InlineData(20f, 1800f)]   // near the edge: straight away
        [InlineData(110f, 600f)]   // almost behind him: round his tail
        [InlineData(0f, 700f)]
        [InlineData(-90f, 1200f)]
        public void EscapeLeavesTheReachAndNeverGoesDown(float bearing, float range)
        {
            foreach (bool climb in new[] { false, true })
            {
                Vec3 self = At(bearing, range);
                Vec3 vel = Vec3.RotateY(self - Helo, 90f).Normalized * 150f;
                float t = 0f;
                for (; t < 30f && In(self); t += 0.1f)
                {
                    Vec3 dir = TurretThreat.EscapeDir(in Chin, Helo, North, Vec3.Up, self, vel, climb);
                    Assert.Equal(1f, dir.Length, 2);
                    Assert.True(dir.Y >= 0f);
                    Assert.True(climb || dir.Y < 0.01f);
                    // 20 deg/s, about 5 G at 150 m/s
                    float off = Vec3.Angle(vel, dir);
                    vel = off < 2f ? dir * 150f : (vel.Normalized + (dir - vel.Normalized) * Math.Min(1f, 2f / off)).Normalized * 150f;
                    self += vel * 0.1f;
                }
                Assert.True(t < 20f, $"{bearing} {range} {climb}: {t}");
            }
        }

        [Fact]
        public void RiskDiscIsLowAndShort()
        {
            RiskBands bands = RiskBands.Default;
            var job = new StampJob
            {
                X = 0, Z = 0, PkMax = 0.78f, Air = true,
                FullFraction = ThreatModel.CoreFractionOf(ThreatClass.Gun, 0.35f),
                FalloffExp = ThreatModel.FalloffOf(ThreatClass.Gun),
            };
            for (int b = 0; b < RiskBands.Count; b++)
            {
                job.BandRange[b] = TurretThreat.BandRange(2000f, bands.Reference(b));
            }
            var grid = new RiskGrid(500f);
            var stamper = new RiskStamper();
            stamper.Enqueue(job);
            stamper.RunAll(grid);
            grid.BlendAir(0f);
            for (int b = RiskBands.Nap; b <= RiskBands.Mask; b++)
            {
                Assert.True(grid.RiskAt(100, 100, b) > 0.4f);
                Assert.Equal(0f, grid.RiskAt(3000, 0, b), 3);
            }
            Assert.Equal(0f, grid.RiskAt(100, 100, RiskBands.General), 3);
            Assert.Equal(0f, TurretThreat.BandRange(0f, 30f));
        }
    }
}

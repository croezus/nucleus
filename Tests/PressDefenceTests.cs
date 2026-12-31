using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    public class PressDefenceTests
    {
        private static readonly Vec3 Self = new Vec3(0f, 1000f, 0f);
        private static readonly Vec3 Target = new Vec3(0f, 1000f, 40000f);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AlwaysClosesOnTheTarget(bool radar)
        {
            for (int bearing = 0; bearing < 360; bearing += 15)
            {
                Vec3 missile = Self + Vec3.RotateY(new Vec3(0f, 0f, 9000f), bearing);
                for (float t = 0f; t < 12f; t += 0.25f)
                {
                    float offset = PressDefence.Offset(Self, Target, missile, radar, t, 0f, 30f);
                    Assert.True(Math.Cos(offset * Math.PI / 180.0) >= 0.75, "offset " + offset);
                }
            }
        }

        [Fact]
        public void ChangesSideAgainstARadarMissile()
        {
            var missile = new Vec3(500f, 1000f, 20000f);
            float a = PressDefence.Offset(Self, Target, missile, true, 1f, 0f, 30f);
            float b = PressDefence.Offset(Self, Target, missile, true, 1f + PressDefence.SideSeconds, 0f, 30f);
            Assert.True(a * b < 0f);
            Assert.InRange(Math.Min(Math.Abs(a), Math.Abs(b)), 25f, 40f);
        }

        [Theory]
        [InlineData(8000f)]
        [InlineData(-8000f)]
        public void WideSideTurnsTheMissileTowardTheBeam(float x)
        {
            var missile = new Vec3(x, 1000f, 15000f);
            float side = PressDefence.BeamSide(Self, Target, missile);
            Vec3 line = missile - Self;
            float wide = Vec3.Angle(Vec3.RotateY(Target - Self, side * PressDefence.RadarWide), line);
            float other = Vec3.Angle(Vec3.RotateY(Target - Self, -side * PressDefence.RadarWide), line);
            Assert.True(wide > other);
        }

        [Fact]
        public void HoldsTheNoseNearTheTargetBeforeTheRelease()
        {
            var missile = new Vec3(500f, 1000f, 20000f);
            for (float t = 0f; t < 12f; t += 0.25f)
            {
                Assert.InRange(PressDefence.Offset(Self, Target, missile, true, t, 0f, 7f), -10f, 10f);
                Assert.InRange(PressDefence.Offset(Self, Target, missile, false, t, 0f, 7f), -10f, 10f);
                Assert.InRange(PressDefence.Offset(Self, Target, missile, true, t, 0f, 0f), -25f, 25f);
            }
        }

        [Fact]
        public void AttackRunBeginsShortlyBeforeTheRelease()
        {
            Assert.False(PressDefence.InAttackRun(20000f, 12000f, 250f));
            Assert.True(PressDefence.InAttackRun(13900f, 12000f, 250f));
            Assert.True(PressDefence.InAttackRun(5000f, 12000f, 250f));
        }
    }
}

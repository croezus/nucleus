using System;
using Nucleus.Pure.Brain;
using Xunit;
using Xunit.Abstractions;

namespace Nucleus.Tests
{
    public class GunBallisticsTests
    {
        private readonly ITestOutputHelper _out;
        public GunBallisticsTests(ITestOutputHelper output) { _out = output; }

        /// <summary>BulletSim's integration (IL 0.34.6) at the physics step; returns the closest approach to the target, m.</summary>
        private static float Miss(Vec3 muzzle, Vec3 ownVel, Vec3 dir, float vm, float drag, float grav, Vec3 tp, Vec3 tv, Vec3 ta)
        {
            const float dt = 0.02f;
            Vec3 p = muzzle;
            Vec3 v = ownVel + dir * vm;
            float best = float.MaxValue;
            for (int i = 1; i < 300; i++)
            {
                v = new Vec3(v.X, v.Y - 9.81f * dt * grav, v.Z);
                v = v - v * (v.Length * drag * dt / vm);
                Vec3 next = p + v * dt;
                float t = i * dt;
                Vec3 target = tp + tv * t + ta * (0.5f * t * t);
                // closest point of the segment p..next to the target (the bullet's linecast step)
                Vec3 seg = next - p;
                float s = Math.Max(0f, Math.Min(1f, Vec3.Dot(target - p, seg) / Math.Max(1e-6f, Vec3.Dot(seg, seg))));
                best = Math.Min(best, (p + seg * s - target).Length);
                p = next;
            }
            return best;
        }

        /// <summary>The 0.15.5 brain lead: muzzle + half own speed, no drag, a tenth of own velocity, drop 0.5 g t².</summary>
        private static Vec3 OldDir(Vec3 self, Vec3 ownVel, Vec3 tp, Vec3 tv, Vec3 ta, float vm)
        {
            float muzzle = vm + ownVel.Length * 0.5f;
            float tof = Vec3.Distance(tp, self) / muzzle;
            Vec3 aim = tp + tv * tof + ta * (0.5f * tof * tof);
            tof = Vec3.Distance(aim, self) / muzzle;
            aim = tp + (tv - ownVel * 0.1f) * tof + ta * (0.5f * tof * tof);
            aim = new Vec3(aim.X, aim.Y + 0.5f * 9.81f * tof * tof, aim.Z);
            return (aim - self).Normalized;
        }

        [Theory]
        // range, own speed, target crossing angle (deg), target accel (g), drag
        [InlineData(600f, 200f, 0f, 0f, 0.5f)]
        [InlineData(600f, 200f, 20f, 5f, 0.5f)]
        [InlineData(800f, 180f, 30f, 7f, 1.0f)]
        [InlineData(400f, 250f, 45f, 6f, 2.0f)]
        [InlineData(700f, 150f, 15f, 3f, 0f)]
        public void LeadPutsTheBulletOnTheTarget(float range, float ownSpeed, float crossDeg, float accelG, float drag)
        {
            const float vm = 1030f;
            Vec3 self = new Vec3(0f, 4000f, 0f);
            Vec3 ownVel = new Vec3(0f, 0f, ownSpeed);
            float a = crossDeg * (float)Math.PI / 180f;
            Vec3 tp = self + new Vec3(0f, 20f, range);
            Vec3 tv = new Vec3((float)Math.Sin(a), 0f, (float)Math.Cos(a)) * 190f;
            Vec3 ta = new Vec3(-(float)Math.Cos(a), 0.3f, (float)Math.Sin(a)).Normalized * (accelG * 9.81f);

            Vec3 dir = GunBallistics.SolveRefined(self, ownVel, tp, tv, ta, vm, drag, 1f, 3, out float tof, out _);
            float miss = Miss(self, ownVel, dir, vm, drag, 1f, tp, tv, ta);
            float oldMiss = Miss(self, ownVel, OldDir(self, ownVel, tp, tv, ta, vm), vm, drag, 1f, tp, tv, ta);
            _out.WriteLine($"range {range} own {ownSpeed} cross {crossDeg} accel {accelG} g drag {drag}: tof {tof:0.000} s, miss {miss:0.00} m (0.15.5 lead {oldMiss:0.00} m)");
            Assert.True(miss < 1.0f, $"miss {miss:0.00} m");
        }

        [Fact]
        public void TimeOfFlightWithoutDragIsDistanceOverSpeed()
        {
            Assert.Equal(0.5f, GunBallistics.TimeOfFlight(600f, 1200f, 0f, 1000f), 3);
            Assert.True(GunBallistics.TimeOfFlight(600f, 1200f, 1f, 1000f) > 0.5f);
        }
    }
}

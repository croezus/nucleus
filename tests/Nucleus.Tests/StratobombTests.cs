using System;
using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class StratobombTests
    {
        [Fact]
        public void EligibleAirframes_AcceptsVortexIfritAlkyon_RejectsNonStealthOrExternalPylons()
        {
            // FS-20 Vortex (0.001), KR-67 Ifrit (0.0015), Alkyon AB-4 (0.0025) with clean internal bays.
            Assert.True(StratobombLogic.IsEligibleAirframe(0.001f, 0f, 401f, 16500f));
            Assert.True(StratobombLogic.IsEligibleAirframe(0.0015f, 0f, 417f, 17858f));
            Assert.True(StratobombLogic.IsEligibleAirframe(0.0025f, 0f, 430f, 16000f));

            // External pylons ruin stealth -> rejected.
            Assert.False(StratobombLogic.IsEligibleAirframe(0.001f, 0.25f, 401f, 16500f));
            // Darkreach (RCS 0.01, slow) -> rejected.
            Assert.False(StratobombLogic.IsEligibleAirframe(0.01f, 0f, 260f, 14000f));
            // Revoker (non-stealth RCS ~0.4) -> rejected.
            Assert.False(StratobombLogic.IsEligibleAirframe(0.4f, 0f, 450f, 16500f));
            // Low service ceiling -> rejected.
            Assert.False(StratobombLogic.IsEligibleAirframe(0.001f, 0f, 400f, 10000f));
        }

        [Fact]
        public void TargetCruiseAlt_Is1000ftBelowFlameout()
        {
            float cruise = StratobombLogic.TargetCruiseAlt(17858f, 305f);
            Assert.Equal(17553f, cruise, 1);

            Assert.True(StratobombLogic.ShouldTransitionToCruise(17300f, cruise, 0.14f, 0.10f));
            Assert.False(StratobombLogic.ShouldTransitionToCruise(12000f, cruise, 0.30f, 0.10f));
            // Approaching engine flameout density triggers transition even if altitude estimate is higher.
            Assert.True(StratobombLogic.ShouldTransitionToCruise(15000f, 17500f, 0.105f, 0.10f));
        }

        [Fact]
        public void ChooseClimbBearing_IsPerpendicularAndAwayFromEnemies()
        {
            var self = new XZ(0, 0);
            var target = new XZ(0, 50000); // target is due North (+Z)
            var enemyEast = new XZ(30000, 25000); // enemies concentrated to the East (+X)

            Vec3 dir = StratobombLogic.ChooseClimbBearing(self, target, enemyEast, true);
            // Must be perpendicular to North (dir.Z ≈ 0) and point West (-X), away from enemyEast.
            Assert.InRange(Math.Abs(dir.Z), 0f, 0.01f);
            Assert.True(dir.X < -0.99f, $"Expected West (-X) climb bearing, got ({dir.X}, {dir.Z})");
        }

        [Fact]
        public void FallTime_MatchesFreefallKinematics()
        {
            // Dropping from 490.5 m with 0 vertical velocity takes exactly 10.0 s (0.5 * 9.81 * 10^2 = 490.5).
            float t0 = StratobombLogic.FallTime(490.5f, 0f);
            Assert.InRange(t0, 9.95f, 10.05f);

            // Diving steeply at -400 m/s from 3000 m reaches ground much faster (~6.9 s).
            float tDive = StratobombLogic.FallTime(3000f, -400f);
            Assert.InRange(tDive, 6.5f, 7.2f);
        }

        [Fact]
        public void ShouldRelease_RespectsArmDelayForBothNukesAndConventionalBombs()
        {
            StratobombTuning t = StratobombTuning.Default;

            // 1.5kt GPO-N (armDelay = 8s): too early at 11s, releases at 9.2s (8 + 1s .. 8 + 2.5s), refuses unarmed shatter at 8.1s.
            Assert.False(StratobombLogic.ShouldRelease(11.0f, 8.0f, true, 99f, 99f, 6000f, 1200f, 3f, 50f, in t, out _));
            Assert.True(StratobombLogic.ShouldRelease(9.2f, 8.0f, true, 99f, 99f, 5000f, 1200f, 3f, 50f, in t, out string nukeWhy));
            Assert.Equal("nuke_arm_window", nukeWhy);
            Assert.False(StratobombLogic.ShouldRelease(8.1f, 8.0f, true, 99f, 99f, 4000f, 1200f, 3f, 50f, in t, out _));

            // 250kt GPO-N (armDelay = 16s): releases at 17.2s.
            Assert.True(StratobombLogic.ShouldRelease(17.2f, 16.0f, true, 99f, 99f, 8000f, 1200f, 3f, 50f, in t, out _));

            // Conventional bomb with armDelay = 3s and ReleaseEta = 7s: releases at 6.5s, refuses below armDelay + buffer (3.2s).
            Assert.False(StratobombLogic.ShouldRelease(9.0f, 3.0f, false, 99f, 99f, 5000f, 1200f, 3f, 50f, in t, out _));
            Assert.True(StratobombLogic.ShouldRelease(6.5f, 3.0f, false, 99f, 99f, 4000f, 1200f, 3f, 50f, in t, out string convWhy));
            Assert.Equal("eta_window", convWhy);
            Assert.False(StratobombLogic.ShouldRelease(3.2f, 3.0f, false, 99f, 99f, 2000f, 1200f, 3f, 50f, in t, out _));

            // Conventional bomb whose armDelay (8s) exceeds ReleaseEta (7s): releases at 8.8s (>= 8.5s) instead of waiting too late!
            Assert.True(StratobombLogic.ShouldRelease(8.8f, 8.0f, false, 99f, 99f, 5000f, 1200f, 3f, 50f, in t, out _));

            // A radar missile about to hit: the bomb goes early, but not 4 km off the target (tracker #96).
            Assert.True(StratobombLogic.ShouldRelease(12.0f, 8.0f, true, 2.0f, 99f, 6000f, 1200f, 3f, 500f, in t, out string threatWhy));
            Assert.Equal("radar_threat", threatWhy);
            Assert.False(StratobombLogic.ShouldRelease(12.0f, 8.0f, true, 2.0f, 99f, 6000f, 1200f, 3f, 4000f, in t, out _));
        }

        [Fact]
        public void ShouldRelease_NeverDropsANukeThatCannotArm()
        {
            StratobombTuning t = StratobombTuning.Default;
            // KR-67 #5255, tracker #59: at the pull-out floor, ETA 5.13 s, miss 289 m; both bombs hit the ground after 5.7-6 s, unarmed.
            Assert.False(StratobombLogic.ShouldRelease(5.129f, 8f, true, 99f, 99f, 2200f, 2250f, 6.5f, 288.5f, in t, out _));
            // The arming margin also holds at the floor and with a missile about to hit.
            Assert.False(StratobombLogic.ShouldRelease(8.5f, 8f, true, 2f, 99f, 4000f, 2250f, 6.5f, 100f, in t, out _));
            Assert.True(StratobombLogic.ShouldRelease(9.1f, 8f, true, 2f, 99f, 4000f, 2250f, 6.5f, 100f, in t, out _));
            Assert.False(StratobombLogic.ShouldRelease(8.5f, 8f, true, 99f, 99f, 4000f, 4100f, 8.6f, 100f, in t, out _));
            // A small margin in an old config still leaves a window to release in.
            t.NukeArmMarginSeconds = 0.5f;
            Assert.True(StratobombLogic.ReleaseWindowEta(8f, true, 5f, in t) >= 9.5f);
        }

        [Theory]
        // Conventional: early while the bombs reach the target, else the bombs stay aboard and the dive ends.
        [InlineData(10f, 3f, false, 7f, 300f, true, false)]
        [InlineData(12.8f, 4f, false, 7f, 587f, true, false)]
        [InlineData(20.2f, 4f, false, 7f, 1650f, false, true)]  // Vortex #1191, trace 20261223_174317
        [InlineData(16.6f, 4f, false, 4.7f, 1329f, false, true)] // Vortex #1969, trace 20261223_170811
        [InlineData(3.1f, 3f, false, 7f, 100f, false, true)]    // would not arm
        // The missile is still far: the dive goes on.
        [InlineData(20.2f, 4f, false, 9f, 1650f, false, false)]
        [InlineData(10f, 3f, false, 9f, 300f, false, false)]
        // Nuclear: 600 m, and never without the arming margin.
        [InlineData(12f, 8f, true, 7f, 500f, true, false)]
        [InlineData(12f, 8f, true, 7f, 700f, false, true)]
        [InlineData(8.5f, 8f, true, 7f, 100f, false, true)]
        public void RadarMissile_ReleasesEarlyOrBreaksOff(float eta, float arm, bool nuke, float tti, float miss, bool release, bool breakOff)
        {
            StratobombTuning t = StratobombTuning.Default;
            Assert.Equal(release, StratobombLogic.ShouldRelease(eta, arm, nuke, tti, 99f, 6000f, 1800f, 5f, miss, in t, out string why));
            Assert.Equal(release ? "radar_threat" : null, why);
            Assert.Equal(breakOff, StratobombLogic.ShouldBreakOff(eta, arm, nuke, tti, miss, in t));
        }

        [Theory]
        [InlineData(12f, 2.5f, 450f, false)]
        [InlineData(9f, 2.5f, 150f, false)]  // flares work: wait for the normal window
        [InlineData(9f, 1.2f, 150f, true)]
        [InlineData(20f, 1.2f, 1650f, false)]
        public void IrMissile_WaitsForTheWindow_UnlessItIsAboutToHit(float eta, float tti, float miss, bool release)
        {
            StratobombTuning t = StratobombTuning.Default;
            Assert.Equal(release, StratobombLogic.ShouldRelease(eta, 3f, false, 99f, tti, 6000f, 1800f, 5f, miss, in t, out string why));
            Assert.Equal(release ? "ir_threat" : null, why);
            Assert.False(StratobombLogic.ShouldBreakOff(eta, 3f, false, float.PositiveInfinity, miss, in t));
            // The normal window stays as it was.
            Assert.True(StratobombLogic.ShouldRelease(6.9f, 3f, false, 99f, 2.5f, 4000f, 1800f, 5f, 100f, in t, out string normal));
            Assert.Equal("eta_window", normal);
        }

        [Theory]
        [InlineData(12f, 8.5f, 8f, false)] // 3.5 s before the drop: still climbing
        [InlineData(11f, 8.5f, 8f, true)]
        [InlineData(11f, 9.5f, 8f, false)]
        [InlineData(13f, 12f, 16f, true)]  // 250 kt: vanilla would drop it
        [InlineData(18f, 17.5f, 16f, false)]
        [InlineData(5f, 5f, 0f, false)]    // arming delay unknown: vanilla decides
        public void LevelDropTooLow_BreaksOffBeforeAnUnarmedDrop(float overhead, float fall, float arm, bool expected)
        {
            Assert.Equal(expected, StratobombLogic.LevelDropTooLow(overhead, fall, arm));
        }

        [Theory]
        [InlineData(16153f, 447.7f)] // FS-20 #2128, trace 20261222_104648: the dive began at 10.2 km and passed the target
        [InlineData(16147f, 393.2f)] // FS-20 #3102
        [InlineData(17464f, 524.8f)] // KR-67 #3263
        public void DiveTrigger_CoversThePushOver(float alt, float speed)
        {
            // The arc of a push-over at 5 deg/s ends on a line of the planned angle that still reaches the target.
            foreach (float deg in new[] { 45f, StratobombTuning.Default.DiveAngleDeg, StratobombLogic.MaxDiveDeg })
            {
                double a = deg * Math.PI / 180.0;
                double r = speed / (5.0 * Math.PI / 180.0);
                double needed = r * Math.Sin(a) + (alt - r * (1.0 - Math.Cos(a))) / Math.Tan(a);
                Assert.InRange(StratobombLogic.DiveTriggerDistance(alt, speed, deg), needed + speed, needed + 3f * speed);
            }
            Assert.Equal(StratobombLogic.DiveTriggerDistance(alt, speed, StratobombLogic.MaxDiveDeg), StratobombLogic.DiveTriggerDistance(alt, speed, 89f));
        }

        [Theory]
        [InlineData(12862f, 463.3f, 9f, 0f, 37f, 8f)]  // KR-67 #5255 with the 1.5 kt GPO-N
        [InlineData(12862f, 463.3f, 9f, 0f, 37f, 16f)] // 250 kt
        [InlineData(9480f, 443f, 9f, 0f, 37f, 8f)]     // lowest cruise altitude in the trace of #59
        [InlineData(9480f, 443f, 9f, 0f, 37f, 16f)]
        [InlineData(16153f, 447.7f, 9f, 0f, 37f)]
        [InlineData(16147f, 393.2f, 9f, 0f, 37f)]
        [InlineData(17464f, 524.8f, 9f, 0f, 37f)]
        [InlineData(16153f, 447.7f, 6f, 0f, 37f)]
        [InlineData(16153f, 447.7f, 9f, 0f, 28f)] // slower push-over
        [InlineData(16153f, 447.7f, 9f, 15f, 37f)]
        [InlineData(16150f, 334f, 9f, 0f, 29f)]            // slowest start in 158e5e08
        [InlineData(16153f, 447.7f, 9f, 0f, 37f, 0f, true)] // seen: from the 45 deg distance
        [InlineData(16153f, 447.7f, 6f, 0f, 37f, 0f, true)]
        [InlineData(12862f, 463.3f, 9f, 0f, 37f, 16f, true)]
        public void Dive_ReleasesInTheNormalWindow_OnTheTarget_AboveThePullout(float alt, float speed, float gLimit, float targetSpeed, float turnAccel, float nukeArm = 0f, bool early = false)
        {
            StratobombTuning t = StratobombTuning.Default;
            bool nuke = nukeArm > 0f;
            t.DiveAngleDeg = StratobombLogic.PlannedDiveDeg(alt, speed, nukeArm, nuke, in t);
            var self = new Vec3(0f, alt, 0f);
            var target = new Vec3(0f, 0f, StratobombLogic.DiveTriggerDistance(alt, speed, early ? StratobombLogic.EarlyDiveDeg : t.DiveAngleDeg));
            var targetVel = new Vec3(targetSpeed, 0f, 0f);
            float dive = 0f; // flight-path angle below the horizon, rad
            float heading = 0f;
            const float dt = 0.02f;
            for (float time = 0f; time < 90f; time += dt)
            {
                float v = Math.Min(525f, speed + 5f * time);
                var vel = new Vec3((float)(v * Math.Cos(dive) * Math.Sin(heading)), (float)(-v * Math.Sin(dive)), (float)(v * Math.Cos(dive) * Math.Cos(heading)));
                float eta = StratobombLogic.FallTime(self.Y, vel.Y);
                float floor = Math.Max(t.PulloutFloorMeters, StratobombLogic.PulloutAltitude(v, vel.Y, gLimit));
                float floorEta = StratobombLogic.FallTime(floor - 1.5f * vel.Y, vel.Y);
                float miss = StratobombLogic.PredictMiss(self, vel, target, targetVel, eta, out _, out _);
                if (StratobombLogic.ShouldRelease(eta, nukeArm, nuke, float.PositiveInfinity, float.PositiveInfinity, self.Y, floor, floorEta, miss, in t, out string why))
                {
                    Assert.Equal(nuke ? "nuke_arm_window" : "eta_window", why);
                    Assert.InRange(miss, 0f, StratobombLogic.AllowedMiss(nuke, in t));
                    Assert.True(eta >= nukeArm + (nuke ? 1f : 0f));
                    Assert.InRange(dive * 180.0 / Math.PI, early || nuke ? 35.0 : 55.0, 72.0);
                    Assert.True(self.Y >= floor + 1f * -vel.Y, $"released at {self.Y:0} m, floor {floor:0} m");
                    return;
                }
                Assert.True(self.Y > floor, "reached the floor without a release");
                Assert.False(StratobombLogic.Overshot((target - self).Flat.Length, self.Y, 2f * StratobombLogic.AllowedMiss(nuke, in t)), $"overshot at {self.Y:0} m");

                float window = StratobombLogic.ReleaseWindowEta(nukeArm, nuke, floorEta, in t);
                float lead = Math.Min(eta, Math.Max(15f, window));
                float drop = Math.Min(lead, window);
                Vec3 aim = target + targetVel * lead + Vec3.Up * (4.905f * drop * drop) - self;
                float want = (float)Math.Atan2(-aim.Y, aim.Flat.Length);
                float rate = turnAccel / v * dt; // 37 m/s2 = the ~5 deg/s of #3102
                dive += Math.Max(-rate, Math.Min(rate, want - dive));
                heading += Math.Max(-rate, Math.Min(rate, (float)Math.Atan2(aim.X, aim.Z) - heading));
                self += vel * dt;
                target += targetVel * dt;
            }
            Assert.Fail("no release");
        }

        [Fact]
        public void ShouldRelease_KeepsBombsThatWouldMiss()
        {
            StratobombTuning t = StratobombTuning.Default;
            // In the window but 1 km off: wait for the aim to settle.
            Assert.False(StratobombLogic.ShouldRelease(6.5f, 0f, false, 99f, 99f, 4000f, 1800f, 5f, 1000f, in t, out _));
            // At the floor 3.3 km off (#2128): no release; 500 m off: release.
            Assert.False(StratobombLogic.ShouldRelease(4.1f, 0f, false, 99f, 99f, 1200f, 1800f, 5f, 3300f, in t, out _));
            Assert.True(StratobombLogic.ShouldRelease(4.1f, 0f, false, 99f, 99f, 1200f, 1800f, 5f, 500f, in t, out string why));
            Assert.Equal("pullout_floor", why);
            // A NaN miss never releases.
            Assert.False(StratobombLogic.ShouldRelease(6.5f, 0f, false, 99f, 99f, 4000f, 1800f, 5f, float.NaN, in t, out _));
            // A high floor opens the conventional window earlier.
            Assert.True(StratobombLogic.ShouldRelease(9f, 0f, false, 99f, 99f, 5000f, 3500f, 9.5f, 50f, in t, out _));
        }

        [Fact]
        public void PredictMiss_SplitsAlongAndCross()
        {
            float miss = StratobombLogic.PredictMiss(new Vec3(0f, 3000f, 0f), new Vec3(0f, -300f, 300f), new Vec3(30f, 0f, 2000f), Vec3.Zero, 7f, out float along, out float cross);
            Assert.Equal(100f, along, 1);
            Assert.Equal(30f, cross, 1);
            Assert.InRange(miss, 104f, 105f);
            Assert.True(float.IsPositiveInfinity(StratobombLogic.PredictMiss(Vec3.Zero, Vec3.Up, Vec3.Zero, Vec3.Zero, -1f, out _, out _)));
        }

        [Theory]
        [InlineData(45f, 10000f)]
        [InlineData(50f, 10000f)]
        [InlineData(65f, 6500f)]
        public void NeedsExtend_OnlyWhenTooClose_WithHysteresis(float diveDeg, float close)
        {
            float trigger = StratobombLogic.DiveTriggerDistance(16000f, 450f, diveDeg);
            // A normal arrival at the trigger distance dives.
            Assert.False(StratobombLogic.NeedsExtend(trigger, 16000f, 450f, diveDeg, false));
            Assert.True(StratobombLogic.NeedsExtend(close, 16000f, 450f, diveDeg, false));
            // Once extending: past the trigger distance, with room for the turn back.
            Assert.True(StratobombLogic.NeedsExtend(trigger + 5000f, 16000f, 450f, diveDeg, true));
            Assert.False(StratobombLogic.NeedsExtend(trigger + 8100f, 16000f, 450f, diveDeg, true));
        }

        /// <summary>Tracker #130: once a radar sees it, no waiting for the steep dive, but not from where the dive would be shallow.</summary>
        [Theory]
        [InlineData(15000f, true, true)]
        [InlineData(15000f, false, false)]
        [InlineData(25000f, true, false)]
        public void ShouldDiveEarly_SeenAndCloseEnough(float dist, bool seen, bool expected)
        {
            Assert.Equal(expected, StratobombLogic.ShouldDiveEarly(dist, 16150f, 390f, StratobombTuning.Default.DiveAngleDeg, seen));
        }

        /// <summary>
        /// Tracker #130: the direct stick has no 51.6 deg limit. From level flight the nose comes onto the aim and the wings are level again
        /// (the pull-out needs them) before the bombs may fall.
        /// </summary>
        [Theory]
        [InlineData(390f, 5f, false)]
        [InlineData(390f, 5f, true)]
        [InlineData(430f, 7f, false)]
        public void Stick_DivesOntoTheTarget_AndLevelsTheWings(float speed, float maxRateDeg, bool early)
        {
            const float alt = 16150f, dt = 0.02f;
            StratobombTuning t = StratobombTuning.Default;
            var self = new Vec3(0f, alt, 0f);
            var target = new Vec3(300f, 0f, StratobombLogic.DiveTriggerDistance(alt, speed, early ? StratobombLogic.EarlyDiveDeg : t.DiveAngleDeg));
            Vec3 f = new Vec3(0f, 0f, 1f), u = Vec3.Up, r = new Vec3(1f, 0f, 0f);
            float p = 0f, q = 0f, y = 0f; // roll right, pitch up, yaw right, rad/s
            float maxRate = maxRateDeg / 57.3f;
            var state = default(BfmStickState);
            for (float time = 0f; self.Y > 5000f; time += dt)
            {
                float v = Math.Min(510f, speed + 5f * time);
                Vec3 to = target + Vec3.Up * 240f - self;
                var inp = new BfmStickInput
                {
                    BodyDir = new Vec3(Vec3.Dot(to, r), Vec3.Dot(to, u), Vec3.Dot(to, f)),
                    BodyUp = new Vec3(r.Y, u.Y, f.Y),
                    LocalAngVel = new Vec3(-q, y, -p),
                    Speed = v, CornerSpeed = 450f, GLimit = 9f, Skill = 4f, Effort = StratobombLogic.DiveEffort, Dt = dt,
                };
                BfmStick.Step(in inp, ref state, out float pitch, out float roll, out float yaw);
                p += (roll * 2.5f - p) * dt / 0.2f;
                q += (-pitch * maxRate - q) * dt / 0.2f;
                y += (yaw * 0.03f - y) * dt / 0.2f;
                f = (f + (u * q + r * y) * dt).Normalized;
                u = (u + r * (p * dt)).Normalized;
                u = (u - f * Vec3.Dot(u, f)).Normalized;
                r = Vec3.Cross(u, f);
                self += f * (v * dt);
            }
            Vec3 aim = (target - self).Normalized;
            Assert.True(Vec3.Dot(aim, f) > Math.Cos(4.0 / 57.3), $"off the target by {Math.Acos(Vec3.Dot(aim, f)) * 57.3:0.0} deg");
            Assert.InRange(Math.Asin(-f.Y) * 57.3, early ? 40.0 : 57.0, 78.0);
            Assert.True(Math.Abs(Math.Atan2(r.Y, u.Y)) * 57.3 < 15.0, $"bank {Math.Atan2(r.Y, u.Y) * 57.3:0} deg");
        }

        /// <summary>The ground override flies its own, much earlier pull-out: in the dive it has the stick only below the dive's own floor.</summary>
        [Fact]
        public void GroundOverride_WaitsForTheFloorOfTheDive()
        {
            const float v = 510f, velY = -450f;
            float floor = StratobombLogic.PulloutAltitude(v, velY, 9f);
            var inp = new GroundAvoidInput { RadarAlt = floor + 1.5f * -velY, MinAlt = 60f, Speed = v, VelY = velY, BodyUp = Vec3.Up, GLimit = 9f, ObstacleDist = float.PositiveInfinity };
            Assert.True(GroundAvoid.Check(in inp).Fire); // would take the bombs' window away
            Assert.True(StratobombLogic.DiveOwnsGround(inp.RadarAlt, v, velY, 9f));
            Assert.False(StratobombLogic.DiveOwnsGround(floor - 1f, v, velY, 9f));
        }

        [Fact]
        public void PulloutAltitude_CoversTheCrashOf3102()
        {
            // #3102 released at 1220 m AGL, 498 m/s, -360 m/s and hit the ground.
            Assert.True(StratobombLogic.PulloutAltitude(498f, -360f, 9f) > 1700f);
            Assert.Equal(200f, StratobombLogic.PulloutAltitude(400f, 0f, 9f));
        }

        [Fact]
        public void LoadoutEvaluator_Stratobomb_UsesInternalBaysOnlyAndMatchesTarget()
        {
            var carrier = new AirframeKinematics { Known = true, MaxSpeed = 417f, TurnRate = 0.35f, ThrustWeight = 1.4f, CleanRcs = 0.0015f, HasInternalGun = true };
            var cur = default(Capability);

            // External GPO-500 pylon (not internal bay, MountRcs = 0.15) must score 0!
            var extBomb = new WeaponFacts { AntiSurface = 1f, IsGravityBomb = true, HeavyYield = true, Rounds = 2, IsInternalBay = false, MountRcs = 0.15f };
            var extCap = default(Capability);
            extCap.Add(in extBomb);
            Assert.Equal(0f, LoadoutEvaluator.ScoreMount(in extBomb, in extCap, MissionType.Strike, StrikeKind.Fortified, new TargetProfile { TargetHardened = true }, in carrier, in cur, LoadoutArchetype.Stratobomb));

            // Internal GPO-500 vs Internal PAB-125 on a Factory (Fortified, ClusterSize = 1): GPO-500 wins.
            var intGpo500 = new WeaponFacts { AntiSurface = 1f, IsGravityBomb = true, HeavyYield = true, Rounds = 2, IsInternalBay = true, MountRcs = 0f };
            var intGpo500Cap = default(Capability);
            intGpo500Cap.Add(in intGpo500);

            var intPab125 = new WeaponFacts { AntiSurface = 1f, IsGravityBomb = true, HeavyYield = false, Rounds = 6, IsInternalBay = true, MountRcs = 0f };
            var intPab125Cap = default(Capability);
            intPab125Cap.Add(in intPab125);

            var factory = new TargetProfile { TargetHardened = true, ClusterSize = 1 };
            float sGpoFactory = LoadoutEvaluator.ScoreMount(in intGpo500, in intGpo500Cap, MissionType.Strike, StrikeKind.Fortified, in factory, in carrier, in cur, LoadoutArchetype.Stratobomb);
            float sPabFactory = LoadoutEvaluator.ScoreMount(in intPab125, in intPab125Cap, MissionType.Strike, StrikeKind.Fortified, in factory, in carrier, in cur, LoadoutArchetype.Stratobomb);
            Assert.True(sGpoFactory > sPabFactory, $"Expected GPO-500 ({sGpoFactory}) > PAB-125 ({sPabFactory}) on factory");

            // Large cluster (ClusterSize = 6): PAB-125 rack beats GPO-500, and GPO-N beats both when allowed.
            var cluster = new TargetProfile { ClusterSize = 6 };
            float sGpoCluster = LoadoutEvaluator.ScoreMount(in intGpo500, in intGpo500Cap, MissionType.Strike, StrikeKind.General, in cluster, in carrier, in cur, LoadoutArchetype.Stratobomb);
            float sPabCluster = LoadoutEvaluator.ScoreMount(in intPab125, in intPab125Cap, MissionType.Strike, StrikeKind.General, in cluster, in carrier, in cur, LoadoutArchetype.Stratobomb);
            Assert.True(sPabCluster > sGpoCluster, $"Expected PAB-125 ({sPabCluster}) > GPO-500 ({sGpoCluster}) on large cluster");

            var intGpoN = new WeaponFacts { AntiSurface = 1f, IsGravityBomb = true, HeavyYield = true, Nuclear = true, ArmDelay = 8f, Rounds = 2, IsInternalBay = true, MountRcs = 0f };
            var intGpoNCap = default(Capability);
            intGpoNCap.Add(in intGpoN);
            float sNukeCluster = LoadoutEvaluator.ScoreMount(in intGpoN, in intGpoNCap, MissionType.Strike, StrikeKind.General, in cluster, in carrier, in cur, LoadoutArchetype.Stratobomb);
            Assert.True(sNukeCluster > sPabCluster, $"Expected GPO-N ({sNukeCluster}) > PAB-125 ({sPabCluster}) on large cluster");
        }

        [Fact]
        public void SortieChoice_Stratobomb_PrefersUndetectedAirbaseEvenIfFarther()
        {
            var intBomb = new WeaponFacts { AntiSurface = 1f, IsGravityBomb = true, HeavyYield = true, Rounds = 2, IsInternalBay = true, MountRcs = 0f };
            var cap = default(Capability);
            cap.Add(in intBomb);

            var kin = new AirframeKinematics { Known = true, MaxSpeed = 417f, CleanRcs = 0.0015f };
            var demands = new List<SortieDemand>
            {
                new SortieDemand
                {
                    RequestId = 1,
                    Role = MissionType.Strike,
                    Count = 1,
                    Target = new XZ(0, 60000),
                    Priority = 100f,
                    Kind = StrikeKind.Fortified,
                    Stratobomb = true,
                    StratobombMaxRcs = 0.005f,
                }
            };
            var options = new List<SortieOption>
            {
                // Closer frontline airbase, but radar-detected.
                new SortieOption
                {
                    Type = 0, Loadout = 0, Airbase = 0, AirbasePos = new XZ(0, 30000),
                    Cap = cap, CleanRcs = 0.0015f, FlameoutAlt = 17858f, AirbaseUndetected = false, Kinematics = kin,
                },
                // Farther rear airbase, completely undetected.
                new SortieOption
                {
                    Type = 0, Loadout = 0, Airbase = 1, AirbasePos = new XZ(0, 0),
                    Cap = cap, CleanRcs = 0.0015f, FlameoutAlt = 17858f, AirbaseUndetected = true, Kinematics = kin,
                },
            };

            bool ok = SortieChoice.Choose(demands, options, 50000f, out _, out int optIdx, out _);
            Assert.True(ok);
            Assert.Equal(1, optIdx); // Must pick undetected rear airbase!
        }

        [Fact]
        public void PowerPolicy_AllowsAfterburnerInStratobombMode()
        {
            var input = new PowerInput { Mode = BrainMode.Stratobomb, EfficientAfterburner = false, LowFuel = false, Urgent = false };
            Assert.True(PowerPolicy.AfterburnerAllowed(in input));
        }

        [Fact]
        public void ClimbPitchDeg_IsSteepWithSpeedToSpare_AndNeverFallsAsSpeedRises()
        {
            StratobombTuning t = StratobombTuning.Default;
            // Vortex #1782 (C12) at 14 km: 465 m/s, corner 155 m/s IAS = 343 m/s true. It used to climb at 9-11 deg.
            Assert.True(StratobombLogic.ClimbPitchDeg(465f, 343f, t.ClimbAngleDeg, t.MinClimbSpeedFactor) >= 45f);

            float last = -90f;
            for (float v = 50f; v <= 600f; v += 5f)
            {
                float pitch = StratobombLogic.ClimbPitchDeg(v, 343f, t.ClimbAngleDeg, t.MinClimbSpeedFactor);
                Assert.True(pitch >= last, $"pitch fell from {last} to {pitch} at {v} m/s");
                last = pitch;
            }

            // The autopilot limit holds whatever the config says.
            Assert.Equal(StratobombLogic.MaxClimbDeg, StratobombLogic.ClimbPitchDeg(465f, 343f, 65f, 1.05f), 2);
        }

        [Fact]
        public void LevelOffPitchDeg_AllowsFullClimbFarBelowCeiling_AndLevelsNearIt()
        {
            Assert.True(StratobombLogic.LevelOffPitchDeg(12000f, 400f) >= 50f);
            Assert.InRange(StratobombLogic.LevelOffPitchDeg(3000f, 400f), 20f, 30f);
            Assert.InRange(StratobombLogic.LevelOffPitchDeg(300f, 400f), 3f, 10f);
            Assert.Equal(0f, StratobombLogic.LevelOffPitchDeg(-50f, 400f));
        }

        [Theory]
        [InlineData(300f, 50f, 250f, 9f)]
        [InlineData(1200f, 30f, 180f, 7f)]
        [InlineData(500f, 0f, 90f, 12f)]
        public void ClimbHoldAgl_ReproducesTheRequestedAngle(float radarAlt, float pitch, float speed, float gLimit)
        {
            float hold = StratobombLogic.ClimbHoldAgl(radarAlt, pitch, speed, gLimit);
            // Vanilla Autopilot.TerrainWaypoint over flat ground.
            double lookAhead = Math.Max(speed, 100f) * 6.0 * (9.0 / gLimit);
            Assert.Equal(pitch, Math.Atan2(hold - radarAlt, lookAhead) * 180.0 / Math.PI, 1);
        }

        [Fact]
        public void ClimbHeading_TurnsTowardTargetAboveSafeAltOrStandoffCap()
        {
            var self = new XZ(0, 0);
            var target = new XZ(0, 38000); // due North (+Z)
            var perp = new Vec3(-1f, 0f, 0f); // West (-X)

            // Low altitude (3 km) and close to initialDist (38 km): stay perpendicular.
            Vec3 lowDir = StratobombLogic.ClimbHeading(self, target, perp, 3000f, 16200f, 38000f, 10000f);
            Assert.True(lowDir.X < -0.99f, $"Expected perpendicular West while low, got ({lowDir.X}, {lowDir.Z})");

            // Above 55% cruise ceiling (~9.5 km) with 38 km to target: turn toward target (+Z).
            Vec3 highDir = StratobombLogic.ClimbHeading(self, target, perp, 9500f, 16200f, 38000f, 10000f);
            Assert.True(highDir.Z > 0.99f, $"Expected North toward target above safe alt, got ({highDir.X}, {highDir.Z})");

            // Even while still low, exceeding standoffCap (initialDist + 12 km = 50 km) turns toward target.
            var farSelf = new XZ(-40000, 0); // dist = sqrt(40^2 + 38^2) = 55.2 km > 50 km
            Vec3 farDir = StratobombLogic.ClimbHeading(farSelf, target, perp, 6000f, 16200f, 38000f, 10000f);
            Assert.True(farDir.X > 0.5f && farDir.Z > 0.5f, $"Expected turn-in toward target past standoff cap, got ({farDir.X}, {farDir.Z})");

            // Too close to target (15 km <= minTurnInDist 20 km) while still climbing: hold perpendicular so we don't arrive low.
            var closeSelf = new XZ(0, 23000);
            Vec3 closeDir = StratobombLogic.ClimbHeading(closeSelf, target, perp, 10000f, 16200f, 38000f, 10000f);
            Assert.True(closeDir.X < -0.99f, $"Expected perpendicular hold when too close, got ({closeDir.X}, {closeDir.Z})");
        }

        [Fact]
        public void StepClimbHeading_TurnsGentlyAndArrives()
        {
            // Tracker #47: a 90 deg step in the heading was flown at 95 deg of bank and stopped the climb.
            var heading = new Vec3(-1f, 0f, 0f);
            var desired = new Vec3(0f, 0f, 1f);
            const float dt = 0.02f;
            for (int i = 0; i < 2000; i++) // 40 s
            {
                Vec3 next = StratobombLogic.StepClimbHeading(heading, desired, dt);
                Assert.InRange(HeadingChange(heading, next), 0.0, StratobombLogic.ClimbTurnRateDeg * dt + 0.01);
                heading = next;
            }
            Assert.InRange(HeadingChange(heading, desired), 5.0, 15.0);
            for (int i = 0; i < 500; i++)
            {
                heading = StratobombLogic.StepClimbHeading(heading, desired, dt);
            }
            Assert.InRange(HeadingChange(heading, desired), 0.0, 0.1);

            // Opposite directions still turn, a missing current heading takes the wanted one.
            Assert.True(HeadingChange(StratobombLogic.StepClimbHeading(new Vec3(0f, 0f, -1f), desired, 1f), new Vec3(0f, 0f, -1f)) > 1.5);
            Assert.InRange(HeadingChange(StratobombLogic.StepClimbHeading(default, desired, dt), desired), 0.0, 0.1);
        }

        private static double HeadingChange(Vec3 a, Vec3 b)
        {
            return Math.Abs(Math.Atan2(a.X * b.Z - a.Z * b.X, a.X * b.X + a.Z * b.Z)) * 180.0 / Math.PI;
        }

        [Theory]
        [InlineData(37000.0, false)] // the rest of the climb does not fit
        [InlineData(60000.0, true)]
        public void ClimbHeading_TurnsInOnlyWithRoomForTheRestOfTheClimb(double dist, bool turnsIn)
        {
            var perp = new Vec3(-1f, 0f, 0f);
            Vec3 dir = StratobombLogic.ClimbHeading(new XZ(0, 0), new XZ(0, dist), perp, 9000f, 16194f, (float)dist, 18300f);
            Assert.Equal(turnsIn, dir.Z > 0.99f);
            Assert.Equal(!turnsIn, dir.X < -0.99f);
        }

        [Fact]
        public void ClimbHeading_NeverTurnsBackOnceInbound()
        {
            // Vortex #2233: turned away again 28 km from the target and stopped at 13.1 km.
            var perp = new Vec3(-1f, 0f, 0f);
            Vec3 dir = StratobombLogic.ClimbHeading(new XZ(0, 0), new XZ(0, 27000), perp, 12600f, 16194f, 36000f, 18300f, inbound: true);
            Assert.True(dir.Z > 0.99f);
        }

        [Fact]
        public void ClimbStalled_NeedsALastingLossOfClimb()
        {
            float since = float.NaN;
            Assert.False(StratobombLogic.ClimbStalled(ref since, 100f, true));
            Assert.False(StratobombLogic.ClimbStalled(ref since, 103f, true));
            Assert.False(StratobombLogic.ClimbStalled(ref since, 104f, false)); // climbing again: starts over
            Assert.False(StratobombLogic.ClimbStalled(ref since, 105f, true));
            Assert.False(StratobombLogic.ClimbStalled(ref since, 113f, true));
            Assert.True(StratobombLogic.ClimbStalled(ref since, 115.1f, true));
        }

        [Fact]
        public void ClimbPitchDeg_FullAngleSlightlyBelowCornerSpeed()
        {
            StratobombTuning t = StratobombTuning.Default;
            Assert.Equal(50f, StratobombLogic.ClimbPitchDeg(0.951f * 240f, 240f, t.ClimbAngleDeg, t.MinClimbSpeedFactor), 1);
            Assert.InRange(StratobombLogic.ClimbPitchDeg(0.85f * 240f, 240f, t.ClimbAngleDeg, t.MinClimbSpeedFactor), 25f, 35f);
            Assert.Equal(0f, StratobombLogic.ClimbPitchDeg(0.69f * 240f, 240f, t.ClimbAngleDeg, t.MinClimbSpeedFactor));
        }

        [Fact]
        public void CruiseThrottle_AfterburnerWhileTheFuelCoversIt()
        {
            // Tracker #61: 50 km to go and 45 km home from there. Enough fuel: afterburner all the way; short of it: MIL.
            FuelSpec vortex = Vortex;
            float need = FuelPlan.StratobombLegFraction(in vortex, 50000.0, 45000.0, 0.12f);
            Assert.InRange(need, 0.40f, 0.50f);
            Assert.Equal(1f, StratobombLogic.CruiseThrottle(0.55f, 0.24f, 0.89f, false, 50000f, 440f, need), 2);
            Assert.Equal(0.89f, StratobombLogic.CruiseThrottle(0.35f, 0.24f, 0.89f, false, 50000f, 440f, need), 2);

            // The same without a fuel figure (FullAfterburner off): MIL on a long leg.
            float mil = StratobombLogic.CruiseThrottle(0.45f, 0.24f, 0.89f, false, 50000f, 440f);
            Assert.Equal(0.89f, mil, 2);

            // Terminal approach (18 km) with fuel above joker: full AB for dive speed.
            float terminal = StratobombLogic.CruiseThrottle(0.45f, 0.24f, 0.89f, false, 18000f, 440f);
            Assert.Equal(1.0f, terminal, 2);

            // Below joker even at 18 km: stay at MIL to avoid tripping bingo right before dive.
            float lowFuel = StratobombLogic.CruiseThrottle(0.20f, 0.24f, 0.89f, false, 18000f, 440f);
            Assert.Equal(0.89f, lowFuel, 2);

            // Efficient AB jet always uses full AB.
            float eff = StratobombLogic.CruiseThrottle(0.45f, 0.24f, 0.89f, true, 50000f, 440f);
            Assert.Equal(1.0f, eff, 2);
        }

        // Engine data from trace 20261222_183815; cruise as AirframeCatalog computes it (0.65 x top speed).
        private static FuelSpec Vortex => new FuelSpec { Capacity = 2800f, MilBurn = 1f, MaxBurn = 4.5f, Cruise = 261f };
        private static FuelSpec Ifrit => new FuelSpec { Capacity = 8200f, MilBurn = 1f, MaxBurn = 13f, Cruise = 271f };

        [Fact]
        public void SpawnFuel_CoversTheWholeSortieInAfterburner()
        {
            FuelTuning t = FuelTuning.Default;
            foreach (FuelSpec f in new[] { Vortex, Ifrit })
            {
                FuelSpec spec = f;
                float near = FuelPlan.FractionStratobomb(in spec, 30000.0, in t);
                float mid = FuelPlan.FractionStratobomb(in spec, 50000.0, in t);
                Assert.InRange(near, 0.72f, 0.80f);
                Assert.InRange(mid, 0.85f, 0.92f);
                Assert.Equal(1f, FuelPlan.FractionStratobomb(in spec, 100000.0, in t));
                Assert.True(FuelPlan.FractionStratobomb(in spec, 50000.0, in t, returnAb: false) < mid);
            }
            Assert.Equal(1f, FuelPlan.FractionStratobomb(default, 30000.0, in t));
        }

        [Fact]
        public void EnoughStratobomb_CountsTheAfterburnerClimb()
        {
            FuelTuning t = FuelTuning.Default;
            FuelSpec f = Vortex;
            Assert.True(FuelPlan.EnoughStratobomb(in f, 0.70f * f.Capacity, 40000.0, in t));
            Assert.False(FuelPlan.EnoughStratobomb(in f, 0.50f * f.Capacity, 40000.0, in t));
            Assert.False(FuelPlan.EnoughStratobomb(in f, 0.70f * f.Capacity, 100000.0, in t));
            Assert.True(FuelPlan.EnoughStratobomb(default, 0f, 40000.0, in t));
        }

        [Fact]
        public void ReturnAfterburner_OnlyWithFuelForTheWholeWay()
        {
            // FS-20 45 km from home at 450 m/s: 0.18 for the way + 0.12 reserve.
            Assert.True(PowerPolicy.ReturnAfterburner(0.40f, 45000f, 450f, 4.5f, 2800f, 0.12f, false));
            Assert.False(PowerPolicy.ReturnAfterburner(0.25f, 45000f, 450f, 4.5f, 2800f, 0.12f, true));
            Assert.False(PowerPolicy.ReturnAfterburner(0.31f, 45000f, 450f, 4.5f, 2800f, 0.12f, false));
            Assert.True(PowerPolicy.ReturnAfterburner(0.31f, 45000f, 450f, 4.5f, 2800f, 0.12f, true));
            Assert.False(PowerPolicy.ReturnAfterburner(0.90f, 14000f, 450f, 4.5f, 2800f, 0.12f, true));
            Assert.False(PowerPolicy.ReturnAfterburner(0.90f, 45000f, 450f, 0f, 0f, 0.12f, true));
        }

        [Fact]
        public void ReturnAfterburner_LandsWithTheReserve()
        {
            float fuel = 0.35f, dist = 45000f, speed = 450f;
            bool on = false;
            while (dist > 0f)
            {
                on = PowerPolicy.ReturnAfterburner(fuel, dist, speed, 4.5f, 2800f, 0.12f, on);
                speed = on ? 450f : 300f;
                fuel -= (on ? 4.5f : 1f) / 2800f;
                dist -= speed;
            }
            Assert.InRange(fuel, 0.12f, 0.25f); // the last 15 km are flown at MIL
        }

        [Theory]
        [InlineData(1f, 300f)]
        [InlineData(7f, 700f)]
        [InlineData(9.5f, 950f)]
        [InlineData(30f, 1500f)]
        [InlineData(float.NaN, 300f)]
        public void BombReach_GrowsWithTheFallTime(float eta, float reach)
        {
            Assert.Equal(reach, StratobombLogic.BombReach(eta), 1);
        }

        private static List<string> Spread(string assigned, float eta, string[] vanilla, Vec3[] at, out int redirected)
        {
            var result = new List<string>();
            redirected = StratobombLogic.SpreadTargets(new List<string>(vanilla), new List<Vec3>(at), assigned, Vec3.Zero,
                StratobombLogic.BombReach(eta), result);
            return result;
        }

        [Fact]
        public void SpreadTargets_FarShipOnly_AllBombsGoToTheAssignedTarget()
        {
            // Tracker #95, Vortex #559 at t=334: ordered at a corvette, all six bombs guided at a destroyer 2.8 km away.
            var far = new Vec3(2788f, 0f, 0f);
            List<string> r = Spread("shard", 9.5f, new[] { "dynamo", "dynamo", "dynamo", "dynamo", "dynamo", "dynamo" },
                new[] { far, far, far, far, far, far }, out int redirected);
            // One bomb falls per entry: the salvo must not become smaller.
            Assert.Equal(new[] { "shard", "shard", "shard", "shard", "shard", "shard" }, r);
            Assert.Equal(6, redirected);
        }

        [Fact]
        public void SpreadTargets_KeepsNeighboursInReach_AndRedirectsTheRest()
        {
            var near = new Vec3(0f, 50f, 400f);
            var far = new Vec3(0f, 0f, 1100f);
            List<string> r = Spread("a", 7f, new[] { "b", "far", "a", "b" }, new[] { near, far, Vec3.Zero, near }, out int redirected);
            Assert.Equal(new[] { "a", "b", "b", "a" }, r);
            Assert.Equal(1, redirected);
        }

        [Fact]
        public void SpreadTargets_AssignedMissing_SharesWithNeighbours()
        {
            var near = new Vec3(400f, 0f, 0f);
            List<string> r = Spread("a", 7f, new[] { "b", "c", "b", "c" }, new[] { near, near, near, near }, out int redirected);
            Assert.Equal(new[] { "a", "b", "a", "c" }, r);
            Assert.Equal(0, redirected);
        }

        [Fact]
        public void SpreadTargets_EmptyUnknownOrFarAssigned()
        {
            Assert.Equal(new[] { "a" }, Spread("a", 7f, new string[0], new Vec3[0], out _));
            // No known position: not a target. The assigned one stays even when the emergency drop is far off.
            var unknown = new Vec3(float.NaN, float.NaN, float.NaN);
            Assert.Equal(new[] { "a", "a" }, Spread("a", 7f, new[] { "b", "a" }, new[] { unknown, new Vec3(2000f, 0f, 0f) }, out _));
        }
    }
}

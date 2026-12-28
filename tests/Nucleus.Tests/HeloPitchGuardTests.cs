using System;
using Nucleus.Pure.Airfield;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Bookmarks 1 and 2 of 20261222_104648_Cold_Front: UH-90 pitch swings (HP1, HP2) and a failed Mercator takeoff (MT1).</summary>
    public class HeloPitchGuardTests
    {
        private const double Deg = 180 / Math.PI;

        /// <summary>
        /// Closed loop: the vanilla forward-flight pitch law (waypoint against 70 % flight path + 30 % nose, new waypoint height every second), a
        /// rate-command fly-by-wire and a flight path that follows the nose late. The gains are assumed: the game keeps them in its assets.
        /// </summary>
        private static void Fly(bool guard, out double minPitch, out double maxPitch, out double latePitch)
        {
            const double dt = 0.02, pathLag = 2.0, rateLag = 0.25;
            double pitch = 0, path = 0, down = 0;
            minPitch = maxPitch = latePitch = 0;
            for (int k = 0; k < 40 / dt; k++)
            {
                double t = k * dt;
                double target = t < 20 ? ((int)t / 3 % 2 == 0 ? 15 : -15) : 0;
                double error = target - (0.7 * path + 0.3 * pitch);
                float stick = (float)Math.Clamp(-0.06 * error, -1, 1);
                if (guard)
                {
                    stick = HeloPitchGuard.Stick(stick, (float)pitch, (float)(pitch - path), (float)down, 300f, 0f, out _);
                }
                double want = Math.Clamp((double)stick, -0.59, 0.59); // 3 G at 50 m/s
                down += (want - down) * dt / rateLag;
                pitch -= down * Deg * dt;
                path += (pitch - path) * dt / pathLag;
                minPitch = Math.Min(minPitch, pitch);
                maxPitch = Math.Max(maxPitch, pitch);
                if (t > 35) latePitch = Math.Max(latePitch, Math.Abs(pitch));
            }
        }

        [Fact]
        public void ClosedLoop_StaysInTheEnvelope_AndSettles()
        {
            Fly(false, out double wildMin, out _, out _);
            Assert.True(wildMin < -40, "the loop must swing without the guard: " + wildMin);

            Fly(true, out double min, out double max, out double late);
            Assert.True(min > -23, "min pitch " + min);
            Assert.True(max < 28, "max pitch " + max);
            Assert.True(late < 3, "late pitch " + late);
        }

        [Fact]
        public void Cruise_IsLeftAlone()
        {
            Assert.Equal(-0.19f, HeloPitchGuard.Stick(-0.19f, 2f, -2.5f, 0f, 63f, 3.7f, out bool acted), 3);
            Assert.False(acted);
        }

        [Fact]
        public void TraceSamples_3360_LoseThePush()
        {
            // t=1674.3: pitch −11, AoA −16, about 25 deg/s nose down; t=1674.8: pitch −34, AoA −34, about 40 deg/s.
            Assert.True(HeloPitchGuard.Stick(1f, -11.4f, -16.1f, 0.44f, 78f, 4.3f, out bool first) < 0.05f);
            Assert.True(first);
            Assert.True(HeloPitchGuard.Stick(0.65f, -34.3f, -34.3f, 0.7f, 73f, 0.1f, out bool second) < -0.9f);
            Assert.True(second);
        }

        [Fact]
        public void Flare_UpTo20Degrees_IsAllowed()
        {
            Assert.True(HeloPitchGuard.Stick(-1f, 15f, 5f, 0f, 60f, -2f, out bool acted) < -0.3f);
            Assert.False(acted);
            Assert.True(HeloPitchGuard.Stick(-1f, 20f, 5f, 0f, 60f, -2f, out _) < 0f);
            Assert.True(HeloPitchGuard.Stick(-1f, 32f, 5f, 0f, 60f, -2f, out acted) > 0f);
            Assert.True(acted);
        }

        [Fact]
        public void CloseToTheGround_NoNoseDown_AndLift()
        {
            Assert.True(HeloPitchGuard.Stick(1f, -12f, 0f, 0f, 45f, -12.5f, out _) < 0f);
            Assert.True(HeloPitchGuard.Stick(1f, -12f, 0f, 0f, 200f, -12.5f, out _) > 0f);

            Assert.Equal(0.8f, HeloPitchGuard.Collective(0f, 45f, -12.5f, out bool acted));
            Assert.True(acted);
            Assert.Equal(1f, HeloPitchGuard.Collective(1f, 45f, -12.5f, out _));
            Assert.Equal(0f, HeloPitchGuard.Collective(0f, 100f, -12.5f, out acted)); // normal braking, height to spare
            Assert.Equal(0f, HeloPitchGuard.Collective(0f, 10f, -3f, out _));
            Assert.Equal(0f, HeloPitchGuard.Collective(0f, 4f, -7f, out _));
            Assert.False(acted);
        }

        private static double AbortTime(Func<double, float> speed, Func<double, bool> onRunway, Func<double, bool> onGround)
        {
            var abort = new TakeoffAbort();
            for (double t = 0; t < 200; t += 0.02)
            {
                if (abort.Update(t, onGround(t), onRunway(t), speed(t), 70f))
                {
                    Assert.True(abort.Aborted);
                    return t;
                }
            }
            return double.NaN;
        }

        [Fact]
        public void TakeoffAbort_OnlyWhenTheRunIsLost()
        {
            // #1836: off the runway, 34 m/s falling to 24.
            Assert.InRange(AbortTime(t => (float)Math.Max(24, 34 - 0.5 * t), t => t < 5, t => true), 19.5, 20.5);
            // Still accelerating past the end of the runway.
            Assert.True(double.IsNaN(AbortTime(t => (float)(30 + 0.4 * t), t => t < 5, t => true)));
            // Slow, but on the runway; and in the air.
            Assert.True(double.IsNaN(AbortTime(t => 5f, t => true, t => true)));
            Assert.True(double.IsNaN(AbortTime(t => 40f, t => false, t => false)));
        }
    }
}

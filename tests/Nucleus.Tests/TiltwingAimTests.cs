using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>HL5: tiltwings sent home dived into the ground. Numbers of trace 7a84be8a (tracker #80), <c>#3764</c> and <c>#3549</c>.</summary>
    public class TiltwingAimTests
    {
        private const double Deg = 180 / Math.PI;

        /// <summary>The autopilot's pitch error with level wings: angle around the wing axis from the flight path to the aim, + = nose down.</summary>
        private static double PitchError(double speed, double vy, float turnDeg, float climb)
        {
            float ground = (float)Math.Sqrt(speed * speed - vy * vy);
            TiltwingAim.Aim(ground, 0f, 1f, 0f, turnDeg, climb, out float x, out float y, out _);
            double error = (Math.Atan2(vy, ground) - Math.Atan2(y, x)) * Deg;
            return error > 180 ? error - 360 : error < -180 ? error + 360 : error;
        }

        [Theory]
        [InlineData(111.45, 13.617, 167f, -355f)] // #3764 as the landing state takes over
        [InlineData(83.2, -8.0, -172f, -190f)] // #3549 as the destination jumps behind it
        public void DestinationBehindAndBelowIsNotHalfALoop(double speed, double vy, float turnDeg, float climb)
        {
            Assert.InRange(PitchError(speed, vy, turnDeg, climb), 0, 30);
        }

        [Fact]
        public void PathBelowTheAimPullsTheNoseUpWhateverTheTurn()
        {
            // #3764 at 2283.8: path -31°, aim about -9°; the autopilot still pushed.
            for (float turn = -180f; turn <= 180f; turn += 5f)
            {
                Assert.True(PitchError(118.7, -60.5, turn, -192f) < 0, "turn " + turn);
            }
        }

        [Fact]
        public void DestinationAheadIsAimedAtDirectly()
        {
            TiltwingAim.Aim(0f, 100f, 0f, 1f, 20f, 50f, out float x, out float y, out float z);
            Assert.Equal(20, Math.Atan2(x, z) * Deg, 1);
            Assert.Equal(50f, y);
            Assert.Equal(TiltwingAim.Reach, Math.Sqrt(x * x + z * z), 0);
        }

        [Theory]
        [InlineData(170f, 1)]
        [InlineData(-170f, -1)]
        public void LeadIsOnTheSideOfTheTurnAndLimited(float turnDeg, int side)
        {
            TiltwingAim.Aim(0f, 100f, 0f, 1f, turnDeg, 0f, out float x, out _, out float z);
            Assert.Equal(side * TiltwingAim.MaxLeadDeg, Math.Atan2(x, z) * Deg, 1);
        }

        [Fact]
        public void WithoutGroundSpeedTheNoseGivesTheHeading()
        {
            TiltwingAim.Aim(0.1f, 0f, 0f, 1f, 0f, 0f, out float x, out _, out float z);
            Assert.Equal(0f, x, 1);
            Assert.True(z > 0f);
        }

        /// <summary>
        /// Closed loop from the state of <c>#3764</c> at the switch, over level ground: proportional pitch law as in the game (error clamped to
        /// 20°), rate-command fly-by-wire, flight path late behind the nose. The gains are assumed: the game keeps them in its assets.
        /// </summary>
        [Fact]
        public void TurningHomeKeepsItsNoseUp()
        {
            const double dt = 0.02, pathLag = 2.0, rateLag = 0.25, speed = 111;
            double pitch = 8.8, path = 7, down = 0, alt = 390, turn = 167, minPitch = 90, minAlt = alt;
            for (int k = 0; k < 60 / dt; k++)
            {
                double vy = speed * Math.Sin(path / Deg);
                float climb = (float)(Math.Clamp(60 - alt, -250, 250) * 1.3 - vy * 2.2);
                double error = PitchError(speed, vy, (float)turn, climb);
                float stick = (float)Math.Clamp(0.05 * Math.Clamp(error, -20, 20), -1, 1);
                stick = HeloPitchGuard.Stick(stick, (float)pitch, 0f, (float)down, (float)alt, (float)vy, out _);
                down += (stick * 0.5 - down) * dt / rateLag;
                pitch -= down * Deg * dt;
                path += (pitch - path) * dt / pathLag;
                alt += vy * dt;
                turn = Math.Max(0, turn - 8 * dt);
                minPitch = Math.Min(minPitch, pitch);
                minAlt = Math.Min(minAlt, alt);
            }
            Assert.True(minPitch > -25, "pitch " + minPitch);
            Assert.True(minAlt > 30, "height " + minAlt);
        }
    }
}

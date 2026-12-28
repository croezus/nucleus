using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>V14, tracker #112: Hammerheads of the 2026-12-26 matches (160252 #2522, 164603 #2383) thrown from +56° to −90° of AoA by the recovery.</summary>
    public class DepartureRecoveryTests
    {
        private const double Deg = 180 / Math.PI;

        /// <summary>
        /// Closed loop in the game's signs (nose above the path = negative alpha, push = positive). The fly-by-wire turns the stick into a pitch
        /// rate and moves its output at most 2/s; the airframe also swings back by itself. The gains are assumed: the game keeps them in its assets.
        /// </summary>
        private static void Fly(double alpha0, float gLimit, double speed, double corner, out double end, out double overshoot)
        {
            const double dt = 0.02;
            double q = speed * speed / (corner * corner);
            double fullRate = gLimit * 9.81 / Math.Max(speed, 0.75 * corner) * Math.Clamp(q, 0.3, 1);
            double alpha = alpha0, rate = 0, output = 0;
            overshoot = 0;
            bool departed = true;
            for (int k = 0; k < 4 / dt; k++)
            {
                departed = AssistLimiter.Departed(departed, (float)alpha, 45f);
                float stick = departed ? AssistLimiter.Recovery((float)alpha, (float)rate, (float)speed, (float)corner, gLimit, (float)q) : 0f;
                output = Math.Clamp(output + Math.Clamp((stick * fullRate - rate) * 12, -2, 2) * dt, -1, 1);
                rate += (10 * q * output - 4 * q * Math.Sin(alpha / Deg) - 1.5 * rate) * dt;
                alpha += rate * Deg * dt;
                overshoot = Math.Max(overshoot, -Math.Sign(alpha0) * alpha);
            }
            end = alpha;
        }

        [Theory]
        [InlineData(-56)] // nose above the flight path
        [InlineData(56)]
        public void FastTwelveG_ComesBack_WithoutGoingOverToTheOtherSide(double alpha0)
        {
            Fly(alpha0, 12f, 180, 180, out double end, out double overshoot);
            Assert.True(Math.Abs(end) < 30, "alpha after 4 s " + end);
            Assert.True(overshoot < 25, "overshoot " + overshoot);
        }

        [Fact]
        public void SlowAircraft_KeepsNearlyFullStick()
        {
            // 173131 #131: Vortex, 52° at 100 m/s; the fly-by-wire allows only a small rate there.
            Assert.True(AssistLimiter.Recovery(-52f, 0f, 100f, 158f, 9f, 0.4f) > 0.9f);
            Assert.True(AssistLimiter.Recovery(52f, 0f, 100f, 158f, 9f, 0.4f) < -0.9f);
        }

        [Fact]
        public void NoseAlreadyComingBackFast_IsHeld_NotPushed()
        {
            Assert.True(AssistLimiter.Recovery(-40f, 1.8f, 160f, 180f, 12f, 0.8f) <= 0f);
            Assert.True(AssistLimiter.Recovery(40f, -1.8f, 160f, 180f, 12f, 0.8f) >= 0f);
        }
    }
}

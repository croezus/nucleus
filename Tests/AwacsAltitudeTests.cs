using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>0.22.9 follow-up (Escalation run): AWACS defence keeps altitude; the damage RTB record has its own schema.</summary>
    public sealed class AwacsAltitudeTests
    {
        [Fact]
        public void AwacsDefenceAltitude_NeverDivesBelowMinimumFromHigh()
        {
            var t = DefenceTuning.Default;
            float notch = DefeatPlanner.Altitude(2f, 6500f, true, false, in t, 50f);
            Assert.True(notch < 1000f);
            Assert.Equal(5000f, DefeatPlanner.AwacsAltitude(notch, 6500f, 5000f));
        }

        [Fact]
        public void AwacsDefenceAltitude_BelowMinimumHoldsCurrentAltitude()
        {
            Assert.Equal(3200f, DefeatPlanner.AwacsAltitude(150f, 3200f, 5000f));
            Assert.Equal(5500f, DefeatPlanner.AwacsAltitude(5500f, 3200f, 5000f));
        }

        [Fact]
        public void DamageRtb_HasOwnSchema()
        {
            TraceSchema s = TraceSchema.For(TraceKind.DamageRtb);
            Assert.Equal("damage_rtb", s.Event);
        }

        [Fact]
        public void AwacsLoiterStep_HighAltitudeLowIas_RecoversWithFullThrottleAndForwardNozzles()
        {
            // At 7000 m (airDensity ~0.48), 110 m/s TAS is only ~69 m/s IAS -> must enter stall recovery.
            var state = new TvcState { Initialized = true, CustomAxis1 = 0.7f };
            var inp = new AwacsLoiterInput
            {
                Speed = 110f,
                TargetSpeed = 105f,
                VelY = -4f,
                Altitude = 7000f,
                MinAltitude = 5000f,
                SwivelLimitDeg = 120f,
                AirDensity = 0.48f,
                Dt = 0.02f,
            };

            float thr = 0f, axis1 = 0f;
            for (int i = 0; i < 25; i++)
            {
                TvcController.AwacsLoiterStep(in inp, ref state, out thr, out axis1);
            }

            Assert.Equal(1.0f, thr);
            Assert.True(axis1 > 0.99f, $"Expected forward nozzles (axis1 -> 1.0) on low-IAS stall recovery, got {axis1:0.000}");
        }

        [Theory]
        [InlineData(110f, true, 0.999f, 1f)]
        [InlineData(150f, true, 0.999f, 1f)]
        [InlineData(175f, true, 0.6f, 0.79f)] // too fast: normal speed hold
        [InlineData(150f, false, 0.6f, 0.79f)]
        [InlineData(80f, false, 1f, 1f)] // stall recovery
        [InlineData(80f, true, 1f, 1f)]
        public void AwacsLoiterStep_FullPowerForTheCapacitorUpToTheSpeedLimit(float speed, bool wantCharge, float low, float high)
        {
            var state = new TvcState { Initialized = true, CustomAxis1 = 1f };
            var inp = new AwacsLoiterInput
            {
                Speed = speed,
                TargetSpeed = 105f,
                Altitude = 7000f,
                MinAltitude = 5000f,
                SwivelLimitDeg = 120f,
                AirDensity = 1.225f,
                WantCharge = wantCharge,
                Dt = 0.02f,
            };
            TvcController.AwacsLoiterStep(in inp, ref state, out float thr, out _);
            Assert.InRange(thr, low, high);
        }

        [Fact]
        public void AwacsLoiterStep_HighAltitudeSafeIas_KeepsConservativeVectoringAndSafeThrottle()
        {
            // At 7000 m (airDensity ~0.48), 168 m/s TAS is ~105 m/s IAS -> safe loiter, mild nozzle tilt (<= 28 deg).
            var state = new TvcState { Initialized = true, CustomAxis1 = 1.0f };
            var inp = new AwacsLoiterInput
            {
                Speed = 168f,
                TargetSpeed = 105f,
                VelY = 0f,
                Altitude = 7000f,
                MinAltitude = 5000f,
                SwivelLimitDeg = 120f,
                AirDensity = 0.48f,
                Dt = 0.02f,
            };

            float thr = 0f, axis1 = 0f;
            for (int i = 0; i < 25; i++)
            {
                TvcController.AwacsLoiterStep(in inp, ref state, out thr, out axis1);
            }

            Assert.True(thr >= 0.70f, $"High-altitude loiter throttle should stay >= 0.70, got {thr:0.00}");
            float angleDeg = (1f - axis1) * 120f;
            Assert.True(angleDeg >= 6f && angleDeg <= 28.5f, $"Expected conservative loiter tilt 6..28 deg, got {angleDeg:0.0} deg");
        }
    }
}

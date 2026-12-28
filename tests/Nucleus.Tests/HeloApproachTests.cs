using Nucleus.Pure.Logistics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>
    /// Tracker #80: transport helicopters that sank into a slope short of the landing point. Numbers from Tarantulas #7767, #9075, #3372 and #4638
    /// of trace 7a84be8a_20261223_154311.
    /// </summary>
    public class HeloApproachTests
    {
        private const float SupplyGate = 60f;
        private const float VehicleGate = 150f;

        [Theory]
        [InlineData(580f, true, false)]
        [InlineData(1078f, true, false)]
        [InlineData(250f, true, true)]
        [InlineData(250f, false, false)]
        [InlineData(150f, false, true)]
        public void Hover_StaysOnOnlyNearTheLandingPoint(float distance, bool enabled, bool expected)
        {
            Assert.Equal(expected, HeloApproach.HoverAllowed(distance, enabled));
        }

        [Theory]
        [InlineData(1900f, 75f, false, true)]
        [InlineData(1500f, 75f, false, true)]
        [InlineData(2500f, 75f, false, false)]
        [InlineData(1000f, 25f, false, false)]
        [InlineData(3000f, 110f, false, true)]
        [InlineData(2300f, 136f, true, true)]
        [InlineData(3400f, 136f, true, false)]
        public void AFastHelicopter_BrakesEarly(float distance, float speed, bool tiltwing, bool expected)
        {
            Assert.Equal(expected, HeloApproach.HoverAllowed(distance, enabled: false, speed, tiltwing));
        }

        [Theory]
        [InlineData(75f, false)]
        [InlineData(136f, true)]
        public void Braking_IsNotSwitchedOffOnTheWay(float speed, bool tiltwing)
        {
            float d = HeloApproach.BrakeMeters(speed, tiltwing), nearest = d;
            for (; d > 200f; nearest = d, d -= 20f)
            {
                // The speed vanilla Hover asks for at this distance.
                Assert.True(HeloApproach.HoverAllowed(d, enabled: true, 1.5f * (float)System.Math.Sqrt(d), tiltwing, nearest));
            }
        }

        /// <summary>Tracker #137: VL-49 #3014 slowed from 136 to 32 m/s in 1 km; the hover went off 2417 m out, it sped up and braked again.</summary>
        [Theory]
        [InlineData(2417f, 32f, 2450f, true)]
        [InlineData(900f, 5f, 900f, true)]
        [InlineData(500f, 40f, 30f, false)]
        [InlineData(13900f, 40f, 2400f, false)]
        public void TheHover_EndsOnlyWhenItMovesAway(float distance, float speed, float nearest, bool expected)
        {
            Assert.Equal(expected, HeloApproach.HoverAllowed(distance, enabled: true, speed, tiltwing: true, nearest));
        }

        /// <summary>Tracker #137: UH-90 #3610 braked at 96 m/s, 3115 m out and 700-800 m above the point; 60 m out it was still 348 m up.</summary>
        [Fact]
        public void FromAMountain_TheHeightIsLostOnTheWay()
        {
            const float dt = 0.02f, noseUp = 0.14f;
            float d = 3115f, height = 800f, speed = 96f, sink = 0f;
            while (d > 60f)
            {
                speed = System.Math.Max(1.5f * (float)System.Math.Sqrt(d), speed - 2f * dt);
                float want = HeloApproach.SinkRate(HeloApproach.HoldMeters - height, height, speed * noseUp, speed, 0f);
                want = want > 0f ? want : height > HeloApproach.HoldMeters ? HeloApproach.VanillaSink : 0f;
                sink += System.Math.Max(-3f * dt, System.Math.Min(3f * dt, want - sink));
                d -= speed * dt;
                height -= sink * dt;
            }
            Assert.InRange(height, 10f, 100f);
        }

        [Fact]
        public void WhileBraking_ItKeepsCruiseHeight_AndClearsRisingGround()
        {
            Assert.True(HeloApproach.HoverHold(1500f, 90f, unloading: false) >= 60f);
            Assert.Equal(HeloApproach.HoldMeters, HeloApproach.HoverHold(300f, 90f, unloading: false));
            Assert.Equal(HeloApproach.HoldMeters + 120f, HeloApproach.HoverHold(250f, 90f, unloading: false, terrainAbove: 120f));
        }

        [Theory]
        [InlineData(5000f, 150f, 0, SupplyStep.Follow)]
        [InlineData(5000f, 60f, 0, SupplyStep.Keep)]
        [InlineData(800f, 150f, 0, SupplyStep.Keep)]
        [InlineData(800f, 960f, 0, SupplyStep.Follow)]
        [InlineData(800f, 960f, 2, SupplyStep.GiveUp)]
        [InlineData(5000f, 960f, 2, SupplyStep.Follow)]
        public void Supplies_FollowTheVehicle(float toLanding, float moved, int late, SupplyStep expected)
        {
            Assert.Equal(expected, HeloApproach.Supply(toLanding, moved, late));
        }

        [Fact]
        public void HighAboveThePoint_ItSinksOnlyAsFastAsTheRotorAllows()
        {
            Assert.InRange(HeloApproach.SinkRate(-300f, 300f, 0f, 0f, 0f), HeloApproach.VanillaSink, 3.01f);
        }

        [Fact]
        public void WithForwardSpeed_ItSinksFaster_ButLessWithTheNoseUp()
        {
            Assert.Equal(HeloApproach.MaxSink, HeloApproach.SinkRate(-200f, 200f, 2f, 40f, 0f));
            Assert.InRange(HeloApproach.SinkRate(-200f, 200f, 10f, 28f, 0f), 3f, 5f);
            Assert.Equal(0f, HeloApproach.SinkRate(-200f, 200f, 14f, 33f, 0f));
        }

        [Theory]
        [InlineData(-200f, 14f, 0f)]
        [InlineData(-10f, 100f, 0f)]
        [InlineData(20f, 100f, 0f)]
        [InlineData(-200f, 200f, 0.2f)]
        public void NearTheGround_NearItsHeight_OrInAVortexRing_VanillaFlies(float error, float radarAlt, float vortex)
        {
            Assert.Equal(0f, HeloApproach.SinkRate(error, radarAlt, 0f, 30f, vortex));
        }

        [Fact]
        public void AFastSink_SlowsDownGentlyBeforeTheHeldHeight()
        {
            float above = 200f, before = HeloApproach.MaxSink;
            while (HeloApproach.SinkRate(-above, 300f, 0f, 40f, 0f) is float sink && sink > 0f)
            {
                Assert.True((before - sink) / 0.02f <= 2f);
                before = sink;
                above -= sink * 0.02f;
            }
            Assert.True(above >= 14f);
        }

        [Fact]
        public void ShortOfTheLandingPoint_HeightIsHeld()
        {
            Assert.Equal(HeloApproach.HoldMeters, HeloApproach.HoverHold(210f, 14f, unloading: false));
            Assert.Equal(HeloApproach.HoldMeters, HeloApproach.HoverHold(210f, 0.43f, unloading: false));
            Assert.Equal(HeloApproach.HoldMeters, HeloApproach.HoverHold(45f, 20f, unloading: false));
        }

        [Fact]
        public void OverTheLandingPoint_ItDescends()
        {
            Assert.True(HeloApproach.HoverHold(10f, 20f, unloading: false) < 0f);
        }

        [Fact]
        public void DriftNearTheGround_DoesNotEndTheLanding()
        {
            Assert.True(HeloApproach.HoverHold(45f, 5f, unloading: false) < 0f);
        }

        [Fact]
        public void WhileUnloading_ItStaysDown()
        {
            Assert.True(HeloApproach.HoverHold(210f, 0.43f, unloading: true) < 0f);
        }

        [Fact]
        public void SupplyOnASlopeNearTheUnit_IsUnloadedThere()
        {
            Assert.Equal(GroundedStep.Unload, HeloApproach.Grounded(3.5, 210f, SupplyGate, supply: true, recoveries: 0));
            Assert.Equal(GroundedStep.Unload, HeloApproach.Grounded(3.5, 210f, SupplyGate, supply: true, recoveries: 3));
        }

        [Fact]
        public void VehicleShortOfItsPoint_LiftsOffAgain()
        {
            Assert.Equal(GroundedStep.Liftoff, HeloApproach.Grounded(3.5, 374f, VehicleGate, supply: false, recoveries: 0));
            Assert.Equal(GroundedStep.Liftoff, HeloApproach.Grounded(3.5, 1078f, SupplyGate, supply: true, recoveries: 2));
        }

        [Fact]
        public void NormalLanding_AndSpentAttempts_AreLeftAlone()
        {
            Assert.Equal(GroundedStep.Wait, HeloApproach.Grounded(10.0, 40f, SupplyGate, supply: true, recoveries: 0));
            Assert.Equal(GroundedStep.Wait, HeloApproach.Grounded(1.0, 374f, VehicleGate, supply: false, recoveries: 0));
            Assert.Equal(GroundedStep.Wait, HeloApproach.Grounded(10.0, 374f, VehicleGate, supply: false, recoveries: HeloApproach.MaxRecoveries));
        }

        [Fact]
        public void TwoLosses_CloseTheNeedForAWhile()
        {
            var f = new DeliveryFailures();
            f.Lost("Boscali", "lsup_1", 5673.0);
            Assert.False(f.Blocked("Boscali", "lsup_1", 5680.0));
            f.Lost("Boscali", "lsup_1", 6026.0);
            Assert.True(f.Blocked("Boscali", "lsup_1", 6291.0));
            Assert.False(f.Blocked("Primeva", "lsup_1", 6291.0));
            Assert.False(f.Blocked("Boscali", "lsup_2", 6291.0));
            Assert.False(f.Blocked("Boscali", "lsup_1", 6026.0 + DeliveryFailures.PauseSeconds + 1.0));
        }

        [Fact]
        public void ADelivery_OrALongTime_ForgetsLosses()
        {
            var f = new DeliveryFailures();
            f.Lost("Boscali", "a", 100.0);
            f.Delivered("Boscali", "a");
            f.Lost("Boscali", "a", 200.0);
            Assert.False(f.Blocked("Boscali", "a", 201.0));
            f.Lost("Boscali", "a", 200.0 + DeliveryFailures.MemorySeconds + 1.0);
            Assert.False(f.Blocked("Boscali", "a", 202.0 + DeliveryFailures.MemorySeconds));
        }
    }
}

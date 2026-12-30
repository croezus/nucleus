using Nucleus.Pure.Logistics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Tracker #156: a transport that is about to be lost drops its load first.</summary>
    public sealed class EmergencyDropTests
    {
        private static EmergencyInput Load(bool severe = false, float missile = float.PositiveInfinity, float target = 3000f, bool way = true,
            int aboard = 8, int chutes = 8) =>
            new EmergencyInput { Severe = severe, MissileSeconds = missile, TargetMeters = target, HasWay = way, Aboard = aboard, Chutes = chutes };

        [Theory]
        [InlineData(0.14f, false, false, false, true)] // C-75 #2327
        [InlineData(0.12f, false, false, false, true)]
        [InlineData(0.05f, false, false, false, false)] // still flies: it delivers, as #2117 did
        [InlineData(0f, true, false, false, true)]
        [InlineData(0f, false, true, false, true)]
        [InlineData(0f, false, false, true, true)]
        [InlineData(0f, false, false, false, false)]
        public void OnlyALostAircraftIsSevere(float detached, bool engines, bool fire, bool control, bool expected)
        {
            Assert.Equal(expected, EmergencyDrop.Severe(detached, engines, fire, control));
        }

        [Fact]
        public void ALostAircraft_DropsAnywhere()
        {
            Assert.Equal(EmergencyCause.Damage, EmergencyDrop.Cause(Load(severe: true, target: 40000f, way: false)));
            Assert.True(EmergencyDrop.Releases(EmergencyCause.Damage, float.PositiveInfinity));
        }

        [Theory]
        [InlineData(3000f, true, EmergencyCause.Missile)]
        [InlineData(6000f, true, EmergencyCause.None)]
        [InlineData(3000f, false, EmergencyCause.None)]
        public void UnderAMissile_ItDropsOnlyWhereTheLoadCanDriveToItsTarget(float target, bool way, EmergencyCause expected)
        {
            Assert.Equal(expected, EmergencyDrop.Cause(Load(missile: 7f, target: target, way: way)));
        }

        [Fact]
        public void TheDoorsOpenBeforeTheFirstRelease()
        {
            Assert.Equal(EmergencyCause.None, EmergencyDrop.Cause(Load(missile: 14f)));
            Assert.Equal(EmergencyCause.Missile, EmergencyDrop.Cause(Load(missile: 11f)));
            Assert.False(EmergencyDrop.Releases(EmergencyCause.Missile, 11f));
            Assert.True(EmergencyDrop.Releases(EmergencyCause.Missile, 7f));
            Assert.False(EmergencyDrop.Releases(EmergencyCause.None, 7f));
        }

        [Fact]
        public void UnitsWithoutParachutes_GoOnlyToFreeTheOthers()
        {
            Assert.Equal(EmergencyCause.Damage, EmergencyDrop.Cause(Load(severe: true, chutes: 3)));
            Assert.Equal(EmergencyCause.None, EmergencyDrop.Cause(Load(severe: true, chutes: 0)));
            Assert.Equal(EmergencyCause.None, EmergencyDrop.Cause(Load(missile: 7f, chutes: 3))); // the missile may miss
        }

        [Theory]
        [InlineData(387f, -10f, true, true)]
        [InlineData(387f, -10f, false, false)] // water
        [InlineData(100f, 0f, true, false)]
        [InlineData(300f, -50f, true, false)] // 100 m left when the parachute is open
        [InlineData(1100f, -80f, true, true)]
        [InlineData(100f, 20f, true, false)] // climbing does not make 100 m enough
        public void TheParachuteNeedsHeightAndLand(float ralt, float vy, bool dry, bool expected)
        {
            Assert.Equal(expected, EmergencyDrop.CanRelease(ralt, vy, dry));
        }

        [Fact]
        public void TheCrewStaysOnlyWhileUnitsComeOut()
        {
            Assert.True(EmergencyDrop.CrewStays(5, true, 10.0));
            Assert.False(EmergencyDrop.CrewStays(0, true, 10.0));
            Assert.False(EmergencyDrop.CrewStays(5, false, 10.0));
            Assert.False(EmergencyDrop.CrewStays(5, true, 21.0));
        }

        [Fact]
        public void ALoadFarFromItsTargetIsNoDelivery()
        {
            Assert.True(EmergencyDrop.Delivers(4000f, true));
            Assert.False(EmergencyDrop.Delivers(4000f, false));
            Assert.False(EmergencyDrop.Delivers(9000f, true));
        }
    }
}

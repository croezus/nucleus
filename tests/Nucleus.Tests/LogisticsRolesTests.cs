using Nucleus.Pure.Logistics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Roles of the game's real vehicles (facts read from the 0.35 assets).</summary>
    public class LogisticsRolesTests
    {
        [Theory]
        [InlineData("AFV6 AA", VehicleClass.IrSam, 0.63f, 0.62f, false, false, AdRole.Mid)]
        [InlineData("Linebreaker SAM", VehicleClass.IrSam, 0.82f, 0.74f, false, false, AdRole.Mid)]
        [InlineData("Hexhound SAM", VehicleClass.Ugv, 0.50f, 0.25f, false, false, AdRole.Intercept)]
        [InlineData("AeroSentry", VehicleClass.Aaa, 0.72f, 0.67f, false, false, AdRole.Intercept)]
        [InlineData("HLT-CRAM", VehicleClass.Aaa, 0.01f, 1f, false, false, AdRole.Intercept)]
        [InlineData("MSV LADS", VehicleClass.Aaa, 0f, 1f, true, false, AdRole.Intercept)]
        [InlineData("Laser that hits aircraft", VehicleClass.Aaa, 1f, 1f, true, false, AdRole.Intercept | AdRole.Mid)]
        [InlineData("Boltstrike", VehicleClass.RadarSam, 1f, 1f, false, false, AdRole.Mid | AdRole.Long)]
        [InlineData("MSV Stratolance", VehicleClass.RadarSam, 1f, 1f, false, true, AdRole.Long)]
        [InlineData("HLT-R", VehicleClass.RadarTruck, 0f, 0f, false, false, AdRole.Radar)]
        [InlineData("Hexhound GMG", VehicleClass.Ugv, 0f, 0f, false, false, AdRole.None)]
        [InlineData("MSV MLRS", VehicleClass.Artillery, 0f, 0f, false, false, AdRole.None)]
        public void AdRoles_ComeFromPrefabFacts(string name, VehicleClass cls, float antiAir, float antiMissile, bool laser,
            bool needsRadar, AdRole expected)
        {
            var f = new VehicleFacts { Class = cls, AntiAir = antiAir, AntiMissile = antiMissile, Laser = laser, NeedsRadar = needsRadar };
            Assert.True(expected == VehicleRoles.AdRolesOf(in f), name);
        }

        [Theory]
        [InlineData(1f, 0f, 0f)] // MSV LADS: Laser_APS2 has no anti-air value
        [InlineData(1f, 0.785f, 1f)]
        [InlineData(0.8f, -1f, 0.8f)] // no weapon info on the prefab
        public void UsableAntiAir_IsZeroWhenNoWeaponHitsAircraft(float role, float bestWeapon, float expected)
        {
            Assert.Equal(expected, VehicleRoles.UsableAntiAir(role, bestWeapon));
        }

        [Fact]
        public void GroundRole_TellsHexhoundSamFromGmgAndKeepsNuclearLaunchersOut()
        {
            var sam = new VehicleFacts { Class = VehicleClass.Ugv, AntiAir = 0.5f, AntiMissile = 0.25f };
            var gmg = new VehicleFacts { Class = VehicleClass.Ugv };
            var mlrs = new VehicleFacts { Class = VehicleClass.Artillery };
            var tbm = new VehicleFacts { Class = VehicleClass.Artillery, Nuclear = true };
            Assert.Equal(GroundRole.AirDefence, VehicleRoles.GroundRoleOf(in sam));
            Assert.Equal(GroundRole.Armor, VehicleRoles.GroundRoleOf(in gmg));
            Assert.Equal(GroundRole.Artillery, VehicleRoles.GroundRoleOf(in mlrs));
            Assert.Equal(GroundRole.Other, VehicleRoles.GroundRoleOf(in tbm));
        }

        [Fact]
        public void SalvoFiller_IsLightAirDefenceOnly()
        {
            var afv6 = new VehicleFacts { Class = VehicleClass.IrSam, AntiAir = 0.63f, AntiMissile = 0.62f };
            var bolt = new VehicleFacts { Class = VehicleClass.RadarSam, AntiAir = 1f, AntiMissile = 1f };
            Assert.True(VehicleRoles.IsSalvoFiller(in afv6, 20000f));
            Assert.False(VehicleRoles.IsSalvoFiller(in afv6, 40000f));
            Assert.False(VehicleRoles.IsSalvoFiller(in bolt, 20000f));
        }

        [Fact]
        public void CargoMask_HasOneBitPerKind()
        {
            CargoMask m = VehicleRoles.MaskOf(CargoKind.Repair) | VehicleRoles.MaskOf(CargoKind.Artillery);
            Assert.True(m.Carries(CargoKind.Repair));
            Assert.True(m.Carries(CargoKind.Artillery));
            Assert.False(m.Carries(CargoKind.Radar));
            Assert.False(m.Carries(CargoKind.None));
        }
    }
}

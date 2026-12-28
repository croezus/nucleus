using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class HeloTacticsTests
    {
        [Fact]
        public void ComputeNoeAltitude_EnforcesSafeFloorAndPopUpOnlyWhenBlocked()
        {
            // Under missile threat: stays low for terrain masking but NEVER below SafeEvadeFloorMeters (25 m).
            float evade = HeloTactics.ComputeNoeAltitude(minRadarAlt: 10f, distToTarget: 5000f, weaponMaxRange: 8000f,
                hasLos: false, underThreat: true, egressing: false, currentRadarAlt: 40f);
            Assert.True(evade >= HeloTactics.SafeEvadeFloorMeters);
            Assert.InRange(evade, 25f, 35f);

            // Transit outside weapon range: NOE cruise ~45 m.
            float transit = HeloTactics.ComputeNoeAltitude(15f, distToTarget: 12000f, weaponMaxRange: 8000f,
                hasLos: false, underThreat: false, egressing: false, currentRadarAlt: 45f);
            Assert.InRange(transit, 35f, 55f);

            // Inside weapon range with blocked LOS: pops up (80-160 m) to peek over terrain.
            float popUp = HeloTactics.ComputeNoeAltitude(15f, distToTarget: 6500f, weaponMaxRange: 8000f,
                hasLos: false, underThreat: false, egressing: false, currentRadarAlt: 50f);
            Assert.InRange(popUp, 80f, HeloTactics.PopUpMaxMeters);

            // Egressing: drops back down to NOE cover.
            float egress = HeloTactics.ComputeNoeAltitude(15f, distToTarget: 6500f, weaponMaxRange: 8000f,
                hasLos: true, underThreat: false, egressing: true, currentRadarAlt: 120f);
            Assert.InRange(egress, 30f, 45f);
        }

        [Fact]
        public void CombatHeloCap_Enforces25PercentWhenPlanesStockedAndRelaxesWhenEmpty()
        {
            // Auto 25% of AI limit (min 1) when fixed-wing planes are stocked.
            Assert.Equal(2, HeloTactics.CombatHeloCap(aiLimit: 10f, configuredCap: 0, anyFixedWingStocked: true));
            Assert.Equal(1, HeloTactics.CombatHeloCap(aiLimit: 6f, configuredCap: 0, anyFixedWingStocked: true));
            Assert.Equal(3, HeloTactics.CombatHeloCap(aiLimit: 12f, configuredCap: 0, anyFixedWingStocked: true));

            // Explicit config override respected.
            Assert.Equal(4, HeloTactics.CombatHeloCap(aiLimit: 10f, configuredCap: 4, anyFixedWingStocked: true));

            // Zero fixed-wing planes stocked -> unlimited so helos can still fly.
            Assert.Equal(int.MaxValue, HeloTactics.CombatHeloCap(aiLimit: 10f, configuredCap: 0, anyFixedWingStocked: false));
        }

        [Fact]
        public void ShouldEngageAirSelfDefence_IsStrictlyShortRange()
        {
            Assert.True(HeloTactics.ShouldEngageAirSelfDefence(4500f, 10f, hasAirWeapon: true, targetIsHelo: true));
            Assert.False(HeloTactics.ShouldEngageAirSelfDefence(6500f, 50f, hasAirWeapon: true, targetIsHelo: true));
            Assert.True(HeloTactics.ShouldEngageAirSelfDefence(3800f, 120f, hasAirWeapon: true, targetIsHelo: false));
            Assert.False(HeloTactics.ShouldEngageAirSelfDefence(3800f, -50f, hasAirWeapon: true, targetIsHelo: false));
        }

        [Fact]
        public void HeloArchetypes_NeverIncludeGlideSwarm_AndInterceptExcludesHelos()
        {
            var heloKin = new AirframeKinematics { Known = true, MaxSpeed = 95f, TurnRate = 0.16f, IsHelo = true };
            var archetypes = new List<LoadoutArchetype>();
            LoadoutEvaluator.SelectArchetypes(default, in heloKin, StrikeKind.General, archetypes);
            Assert.DoesNotContain(LoadoutArchetype.GlideSwarm, archetypes);
            Assert.Contains(LoadoutArchetype.PrecisionCas, archetypes);

            // Combat helo is completely excluded from MissionType.Intercept even at short range.
            var demand = new SortieDemand { RequestId = 1, Role = MissionType.Intercept, Priority = 100f, Target = new XZ(5000f, 0f) };
            var heloOpt = new SortieOption
            {
                Type = 0,
                Loadout = 0,
                Airbase = 0,
                AirbasePos = new XZ(0f, 0f),
                Cap = new Capability { AaStores = 4, AaRange = 5000f, IrAaStores = 4, IrAaRange = 5000f },
                Kinematics = heloKin,
            };
            bool chosen = SortieChoice.Choose(new[] { demand }, new[] { heloOpt }, 50000f, out _, out _, out _, out _);
            Assert.False(chosen);
        }
    }
}

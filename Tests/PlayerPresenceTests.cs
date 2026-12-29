using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class PlayerPresenceTests
    {
        [Fact]
        public void ZeroPlayers_AllComplementRulesAreNeutral()
        {
            var empty = default(PlayerPresenceSummary);
            PlayerComplementTuning tuning = PlayerComplementTuning.Default;

            Assert.Equal(1.0f, PlayerComplementPolicy.PriorityMultiplier(MissionType.Awacs, in empty, in tuning));
            Assert.Equal(1.0f, PlayerComplementPolicy.PriorityMultiplier(MissionType.Soj, in empty, in tuning));
            Assert.Equal(1.0f, PlayerComplementPolicy.PriorityMultiplier(MissionType.Cap, in empty, in tuning));
            Assert.Equal(1.0f, PlayerComplementPolicy.PriorityMultiplier(MissionType.Intercept, in empty, in tuning));
            Assert.Equal(1.0f, PlayerComplementPolicy.PriorityMultiplier(MissionType.Strike, in empty, in tuning));
            Assert.Equal(1.0f, PlayerComplementPolicy.PriorityMultiplier(MissionType.Sead, in empty, in tuning));
            Assert.Equal(0f, PlayerComplementPolicy.PoolDefenceShift(in empty, in tuning));
            Assert.Equal(3, PlayerComplementPolicy.EffectiveAwacsMinLimit(3, in empty, in tuning));
            Assert.False(PlayerComplementPolicy.ShouldSuppressNewAwacs(in empty, in tuning));
            Assert.False(PlayerComplementPolicy.ShouldAllowEwOnSmallLimit(in empty, in tuning));
            Assert.False(PlayerComplementPolicy.ShouldPrioritizeLogistics(in empty, in tuning));
        }

        [Fact]
        public void ClassifyRole_MapsSubClassesAndFighterGeometry()
        {
            var home = new XZ(0, 0);
            var enemy = new XZ(100000, 0);

            Assert.Equal(PlayerMissionRole.Awacs, PlayerComplementPolicy.ClassifyRole(
                AircraftSubClass.AwacsLaser, home, 100f, 0f, 100f, true, home, true, enemy));
            Assert.Equal(PlayerMissionRole.Ew, PlayerComplementPolicy.ClassifyRole(
                AircraftSubClass.EwSoj, home, 100f, 0f, 100f, true, home, true, enemy));
            Assert.Equal(PlayerMissionRole.Logistics, PlayerComplementPolicy.ClassifyRole(
                AircraftSubClass.HeloLogi, home, 50f, 0f, 50f, true, home, true, enemy));
            Assert.Equal(PlayerMissionRole.Sead, PlayerComplementPolicy.ClassifyRole(
                AircraftSubClass.Sead, home, 220f, 0f, 220f, true, home, true, enemy));
            Assert.Equal(PlayerMissionRole.Strike, PlayerComplementPolicy.ClassifyRole(
                AircraftSubClass.Multirole, home, 220f, 0f, 220f, true, home, true, enemy));

            // Fighter orbiting near home airbase -> DefenceAir
            Assert.Equal(PlayerMissionRole.DefenceAir, PlayerComplementPolicy.ClassifyRole(
                AircraftSubClass.Fighter, new XZ(12000, 5000), 0f, 200f, 200f, true, home, true, enemy));

            // Fighter pushing outward toward enemy front -> OffenceAir
            Assert.Equal(PlayerMissionRole.OffenceAir, PlayerComplementPolicy.ClassifyRole(
                AircraftSubClass.Fighter, new XZ(30000, 0), 260f, 0f, 260f, true, home, true, enemy));

            // Fighter deep in enemy airspace -> OffenceAir
            Assert.Equal(PlayerMissionRole.OffenceAir, PlayerComplementPolicy.ClassifyRole(
                AircraftSubClass.Fighter, new XZ(80000, 0), 250f, 0f, 250f, true, home, true, enemy));
        }

        [Fact]
        public void OffencePlayersWithoutSupport_BoostAwacsEwDefenceAndShiftPools()
        {
            var obs = new List<PlayerObservation>
            {
                new PlayerObservation { UnitId = 1, Role = PlayerMissionRole.Strike },
                new PlayerObservation { UnitId = 2, Role = PlayerMissionRole.Sead },
            };
            PlayerPresenceSummary p = PlayerPresenceSummary.Summarize(obs);
            PlayerComplementTuning t = PlayerComplementTuning.Default;

            Assert.Equal(2, p.TotalPlayers);
            Assert.Equal(2, p.OffenceTotal);
            Assert.Equal(0, p.SupportTotal);

            Assert.True(PlayerComplementPolicy.PriorityMultiplier(MissionType.Awacs, in p, in t) > 1.3f);
            Assert.True(PlayerComplementPolicy.PriorityMultiplier(MissionType.Soj, in p, in t) > 1.4f);
            Assert.True(PlayerComplementPolicy.PriorityMultiplier(MissionType.Cap, in p, in t) > 1.2f);
            Assert.True(PlayerComplementPolicy.PriorityMultiplier(MissionType.Strike, in p, in t) < 0.85f);
            Assert.True(PlayerComplementPolicy.PriorityMultiplier(MissionType.Strike, in p, in t, isStanding: true) < 0.70f);

            Assert.Equal(2, PlayerComplementPolicy.EffectiveAwacsMinLimit(3, in p, in t));
            Assert.True(PlayerComplementPolicy.ShouldAllowEwOnSmallLimit(in p, in t));
            Assert.True(PlayerComplementPolicy.ShouldPrioritizeLogistics(in p, in t));

            float shift = PlayerComplementPolicy.PoolDefenceShift(in p, in t);
            Assert.InRange(shift, 0.14f, 0.16f);

            PoolTuning pt = PoolTuning.Default;
            PoolCaps baseCaps = RolePools.Split(12f, "offense", 50f, 50f, in pt, playerDefenceShift: 0f);
            PoolCaps shiftedCaps = RolePools.Split(12f, "offense", 50f, 50f, in pt, playerDefenceShift: shift);
            Assert.Equal(12, shiftedCaps.Defence + shiftedCaps.Offence + shiftedCaps.Flex);
            Assert.True(shiftedCaps.Defence + shiftedCaps.Flex > baseCaps.Defence + baseCaps.Flex);
            Assert.True(shiftedCaps.Offence < baseCaps.Offence);
            Assert.True(shiftedCaps.Offence >= 1);
        }

        [Fact]
        public void PlayerCoveringAwacsAndEw_SuppressesDuplicateAndDampensDefenceWhenCovered()
        {
            var obs = new List<PlayerObservation>
            {
                new PlayerObservation { UnitId = 1, Role = PlayerMissionRole.Awacs },
                new PlayerObservation { UnitId = 2, Role = PlayerMissionRole.Ew },
                new PlayerObservation { UnitId = 3, Role = PlayerMissionRole.DefenceAir },
                new PlayerObservation { UnitId = 4, Role = PlayerMissionRole.Logistics },
            };
            PlayerPresenceSummary p = PlayerPresenceSummary.Summarize(obs);
            PlayerComplementTuning t = PlayerComplementTuning.Default;

            Assert.True(PlayerComplementPolicy.ShouldSuppressNewAwacs(in p, in t));
            Assert.Equal(0f, PlayerComplementPolicy.PriorityMultiplier(MissionType.Awacs, in p, in t));
            Assert.True(PlayerComplementPolicy.ShouldSuppressDuplicateEw(6f, in p, in t));
            Assert.False(PlayerComplementPolicy.ShouldSuppressDuplicateEw(10f, in p, in t));
            Assert.True(PlayerComplementPolicy.PriorityMultiplier(MissionType.Soj, in p, in t) < 0.6f);
            Assert.True(PlayerComplementPolicy.PriorityMultiplier(MissionType.Cap, in p, in t) < 0.95f);
            Assert.False(PlayerComplementPolicy.ShouldPrioritizeLogistics(in p, in t));
            Assert.Equal(0f, PlayerComplementPolicy.PoolDefenceShift(in p, in t));
        }

        [Fact]
        public void IsHeadingToward_ValidatesDistanceSpeedAndConeAngle()
        {
            var from = new XZ(0, 0);
            var ahead = new XZ(20000, 0);
            var side = new XZ(0, 20000);
            var behind = new XZ(-20000, 0);
            var tooFar = new XZ(40000, 0);

            Assert.True(PlayerComplementPolicy.IsHeadingToward(from, 200f, 0f, ahead, 35000f));
            Assert.False(PlayerComplementPolicy.IsHeadingToward(from, 200f, 0f, side, 35000f));
            Assert.False(PlayerComplementPolicy.IsHeadingToward(from, 200f, 0f, behind, 35000f));
            Assert.False(PlayerComplementPolicy.IsHeadingToward(from, 200f, 0f, tooFar, 35000f));
            // Parked / slow taxiing aircraft should not claim heading
            Assert.False(PlayerComplementPolicy.IsHeadingToward(from, 10f, 0f, ahead, 35000f));
        }
    }
}

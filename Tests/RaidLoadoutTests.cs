using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class RaidLoadoutTests
    {
        private static readonly AirframeKinematics Jet = new AirframeKinematics
        {
            Known = true, MaxSpeed = 500f, TurnRate = 0.4f, ThrustWeight = 1.1f, CleanRcs = 1f, HasInternalGun = true,
        };

        private static readonly WeaponFacts Medium = new WeaponFacts { AntiAir = 1f, MaxRange = 40000f, Rounds = 2, HasMotor = true, Speed = 1200f, MountRcs = 0.05f };
        private static readonly WeaponFacts Infrared = new WeaponFacts { AntiAir = 1f, MaxRange = 12000f, Rounds = 2, IsIr = true, HasMotor = true, Speed = 900f, MountRcs = 0.05f };
        private static readonly WeaponFacts Agm = new WeaponFacts { AntiSurface = 1f, MaxRange = 20000f, Rounds = 3, HasMotor = true, Speed = 500f, GroundOrdnance = true, MountRcs = 0.05f };
        private static readonly WeaponFacts Arad = new WeaponFacts { AntiSurface = 0.6f, AntiRadar = 1f, MaxRange = 80000f, Rounds = 2, HasMotor = true, Speed = 900f, MountRcs = 0.05f };
        private static readonly WeaponFacts Cruise = new WeaponFacts { AntiSurface = 1f, MaxRange = 150000f, Rounds = 1, HasMotor = true, OverHorizon = true, Speed = 300f, MountRcs = 0.05f };
        private static readonly WeaponFacts HeavyBomb = new WeaponFacts { AntiSurface = 1f, MaxRange = 5000f, Rounds = 2, GroundOrdnance = true, IsGravityBomb = true, HeavyYield = true, Speed = 250f, MountRcs = 0.05f };

        private static Capability Cap(params WeaponFacts[] weapons)
        {
            var c = default(Capability);
            foreach (WeaponFacts w in weapons)
            {
                c.Add(in w);
            }
            return c;
        }

        private static float Score(WeaponFacts w, LoadoutArchetype a, MissionType role, StrikeKind kind = StrikeKind.General, Capability current = default)
        {
            var target = new TargetProfile { RadarSamCount = 1, MaxRadarSamRange = 30000f, ClusterSize = 1 };
            return LoadoutEvaluator.ScoreMount(in w, Cap(w), role, kind, in target, in Jet, in current, a);
        }

        [Fact]
        public void AirRaidTakesRadarMissilesAndTwoInfraredOnes()
        {
            Assert.True(Score(Medium, LoadoutArchetype.RaidAir, MissionType.Intercept) > Score(Infrared, LoadoutArchetype.RaidAir, MissionType.Intercept));
            Capability radar = Cap(Medium);
            Assert.True(Score(Infrared, LoadoutArchetype.RaidAir, MissionType.Intercept, current: radar)
                > Score(Medium, LoadoutArchetype.RaidAir, MissionType.Intercept, current: radar));
            Assert.Equal(0f, Score(Infrared, LoadoutArchetype.RaidAir, MissionType.Intercept, current: Cap(Medium, Infrared)));
            Assert.Equal(0f, Score(Agm, LoadoutArchetype.RaidAir, MissionType.Intercept));
        }

        [Fact]
        public void LowRaidPrefersWhatLeavesInOnePass()
        {
            Assert.True(Score(Agm, LoadoutArchetype.RaidLow, MissionType.Strike) > Score(Cruise, LoadoutArchetype.RaidLow, MissionType.Strike));
            Assert.True(Score(Arad, LoadoutArchetype.RaidLow, MissionType.Sead) > Score(Agm, LoadoutArchetype.RaidLow, MissionType.Sead));
            Assert.True(Score(HeavyBomb, LoadoutArchetype.RaidLow, MissionType.Strike, StrikeKind.Fortified)
                > Score(HeavyBomb, LoadoutArchetype.Balanced, MissionType.Strike, StrikeKind.Fortified));
        }

        [Fact]
        public void FullAircraftLeavesFurtherPylonsEmpty()
        {
            Assert.Equal(0f, Score(Agm, LoadoutArchetype.RaidLow, MissionType.Strike, current: Cap(Agm, Agm, Agm)));
            Assert.Equal(0f, Score(Arad, LoadoutArchetype.RaidLow, MissionType.Sead, current: Cap(Arad, Arad)));
        }

        [Fact]
        public void TakesOneEcmPod()
        {
            var pod = new Capability { DefensiveEcm = true, DefensiveEcmCount = 1 };
            var none = default(WeaponFacts);
            var target = default(TargetProfile);
            Capability empty = default;
            Assert.Equal(RaidLoadout.EcmPodScore, LoadoutEvaluator.ScoreMount(in none, in pod, MissionType.Strike, StrikeKind.General, in target, in Jet, in empty,
                LoadoutArchetype.RaidLow));
            Assert.Equal(0f, LoadoutEvaluator.ScoreMount(in none, in pod, MissionType.Strike, StrikeKind.General, in target, in Jet, in pod,
                LoadoutArchetype.RaidLow));
        }

        [Fact]
        public void CheaperAircraftFirstAndNoneAboveTheLimit()
        {
            Assert.True(RaidLoadout.AircraftFactor(20f, 80f, in Jet) > RaidLoadout.AircraftFactor(70f, 80f, in Jet));
            Assert.Equal(0f, RaidLoadout.AircraftFactor(81f, 80f, in Jet));
            var slow = new AirframeKinematics { Known = true, MaxSpeed = 180f, CleanRcs = 1f };
            Assert.Equal(0f, RaidLoadout.AircraftFactor(5f, 80f, in slow));
        }

        private static SortieOption Option(LoadoutArchetype a, float hull, float purchase, bool lastReserve = false) => new SortieOption
        {
            Cap = Cap(Agm, Agm), Composed = true, ComposedFor = MissionType.Strike, Archetype = a, Hull = hull, Kinematics = Jet, TypeName = "jet",
            Cost = new SortieCost { HullPurchaseCost = purchase, HullReplacementValue = hull, LoadoutCost = 1f }, LastReserve = lastReserve,
        };

        private static bool Flies(SortieOption o, RaidKind raid, float maxBought = 40f)
        {
            var demands = new List<SortieDemand>
            {
                new SortieDemand
                {
                    RequestId = 1, Role = MissionType.Strike, Count = 1, Target = new XZ(50000, 0), Priority = 100f, Raid = raid,
                    RaidMaxHull = 60f, RaidMaxHullBought = maxBought,
                },
            };
            return SortieChoice.Choose(demands, new List<SortieOption> { o }, 100000f, out _, out _, out _);
        }

        [Fact]
        public void RaidAndOrdinaryLoadoutsDoNotMix()
        {
            Assert.True(Flies(Option(LoadoutArchetype.RaidLow, 50f, 0f), RaidKind.AirDefence));
            Assert.False(Flies(Option(LoadoutArchetype.PrecisionCas, 50f, 0f), RaidKind.AirDefence));
            Assert.False(Flies(Option(LoadoutArchetype.RaidLow, 50f, 0f), RaidKind.None));
            Assert.True(Flies(Option(LoadoutArchetype.PrecisionCas, 50f, 0f), RaidKind.None));
        }

        [Fact]
        public void BoughtAircraftHasTheLowerLimit()
        {
            Assert.False(Flies(Option(LoadoutArchetype.RaidLow, 50f, 50f), RaidKind.AirDefence));
            Assert.True(Flies(Option(LoadoutArchetype.RaidLow, 35f, 35f), RaidKind.AirDefence));
            Assert.False(Flies(Option(LoadoutArchetype.RaidLow, 35f, 35f), RaidKind.AirDefence, maxBought: 0f));
            Assert.False(Flies(Option(LoadoutArchetype.RaidLow, 50f, 0f, lastReserve: true), RaidKind.AirDefence));
        }
    }
}

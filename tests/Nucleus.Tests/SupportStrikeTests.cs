using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>MS1 (tracker #90): AWACS / jammer airframes (Medusa, Mercator) never fly a strike, and no strike loadout carries a radome.</summary>
    public class SupportStrikeTests
    {
        private const int Vortex = 0;
        private const int Medusa = 1;
        private const int Darkreach = 2;

        // Weights and prices from the trace of tracker #90.
        private static SortieOption VortexStrike(int active) => new SortieOption
        {
            Type = Vortex,
            Cap = new Capability { AgStores = 4, AgRange = 60000f, StandoffAgStores = 4, StandoffAgRange = 60000f, AaStores = 2, AaRange = 15000f },
            HasRoles = true,
            Roles = new RoleWeights { StrikeFighter = 0.67f, DeepStrike = 0.88f, RelativeCost = 1.385f },
            Kinematics = new AirframeKinematics { Known = true, MaxSpeed = 500f, ThrustWeight = 1f },
            ActiveSameType = active,
            UsesDirectorOwnedHull = true,
            Cost = new SortieCost { HullPurchaseCost = 90f, HullReplacementValue = 90f, LoadoutCost = 13.7f },
        };

        private static SortieOption MedusaWith(Capability cap) => new SortieOption
        {
            Type = Medusa,
            Cap = cap,
            HasRoles = true,
            Roles = new RoleWeights { StrikeFighter = 0.177f, Attacker = 0.399f, DeepStrike = 0.75f, Sead = 0.661f, Ew = 0.929f, Awacs = 1f, RelativeCost = 2.231f },
            Kinematics = new AirframeKinematics { Known = true, MaxSpeed = 300f, ThrustWeight = 0.8f, IsSupportAirframe = true },
            UsesDirectorOwnedHull = true,
            Cost = new SortieCost { HullReplacementValue = 145f, LoadoutCost = 13.7f },
        };

        private static readonly Capability MedusaStrike = new Capability
        {
            AgStores = 2, AgRange = 60000f, StandoffAgStores = 2, StandoffAgRange = 60000f, PointDefense = true, Radome = true,
        };

        private static EconomyContext Money(BudgetPosture posture, float ratio) => new EconomyContext
        {
            Enabled = true,
            Balance = 6000f,
            AiSlots = 8f,
            Posture = posture,
            PostureRatio = ratio,
            FrugalityStrength = 1f,
            AttritionWeight = 0.35f,
            ExpectedIncomeScoring = true,
        };

        private static HashSet<int> Picked(MissionType role, EconomyContext eco, params SortieOption[] options)
        {
            var demands = new[]
            {
                new SortieDemand { RequestId = 1, Role = role, Count = 1, Target = new XZ(40000, 0), Priority = 60f, TargetValue = 60f, EstimatedLossProb = 0.2f },
            };
            var picked = new HashSet<int>();
            for (double roll = 0.0; roll < 1.0; roll += 0.02)
            {
                LoadoutTuning lt = LoadoutTuning.Default;
                lt.TopAirframeBand = 0f; // the rule must not depend on UP1
                if (SortieChoice.Choose(demands, options, 50000f, out _, out int o, out _, out _, RoleTuning.Default, null, roll, lt, economy: eco))
                {
                    picked.Add(options[o].Type);
                }
            }
            return picked;
        }

        [Theory]
        [InlineData(BudgetPosture.Flush, 13f)]
        [InlineData(BudgetPosture.Frugal, 1f)]
        public void Strike_VortexFlies_NeverTheMedusa(BudgetPosture posture, float ratio)
        {
            Assert.Equal(new[] { Vortex }, Picked(MissionType.Strike, Money(posture, ratio), VortexStrike(3), MedusaWith(MedusaStrike)));
        }

        [Fact]
        public void Strike_MedusaAlone_NothingFlies()
        {
            Assert.Empty(Picked(MissionType.Strike, Money(BudgetPosture.Flush, 13f), MedusaWith(MedusaStrike)));
        }

        [Fact]
        public void MedusaKeepsItsOwnRoles()
        {
            EconomyContext eco = Money(BudgetPosture.Flush, 13f);
            Assert.Contains(Medusa, Picked(MissionType.Sead, eco, MedusaWith(new Capability { ArmStores = 6, ArmRange = 80000f, Jammer = true, JamRange = 50000f })));
            Assert.Contains(Medusa, Picked(MissionType.Soj, eco, MedusaWith(new Capability { Jammer = true, JamRange = 50000f })));
            Assert.Contains(Medusa, Picked(MissionType.Awacs, eco, MedusaWith(new Capability { Radome = true, Jammer = true, JamRange = 50000f })));
        }

        [Fact]
        public void DarkreachStillStrikes()
        {
            SortieOption bomber = VortexStrike(0);
            bomber.Type = Darkreach;
            bomber.Roles = new RoleWeights { StrategicBomber = 0.821f, Attacker = 0.768f, RelativeCost = 3.462f };
            bomber.Kinematics = new AirframeKinematics { Known = true, MaxSpeed = 300f, ThrustWeight = 0.55f, CleanRcs = 0.01f, IsSupportAirframe = true };
            Assert.Contains(Darkreach, Picked(MissionType.Strike, Money(BudgetPosture.Flush, 13f), bomber));
        }

        [Fact]
        public void Radome_IsNotMountedForStrike()
        {
            var radome = new Capability { Radome = true };
            var target = default(TargetProfile);
            var carrier = new AirframeKinematics { Known = true, MaxSpeed = 300f, IsSupportAirframe = true };
            var empty = default(Capability);
            float Score(MissionType role) => LoadoutEvaluator.ScoreMount(default, in radome, role, StrikeKind.General, in target, in carrier, in empty, LoadoutArchetype.Balanced);
            Assert.Equal(0f, Score(MissionType.Strike));
            Assert.Equal(20f, Score(MissionType.Awacs));
            Assert.Equal(16f, Score(MissionType.Soj));
        }
    }
}

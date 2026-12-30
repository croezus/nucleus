using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>UP1 (tracker #88): with good money the director flies the best types and their equals, not a weaker type for variety.</summary>
    public class TopAirframeTests
    {
        private const int Vortex = 0;
        private const int Vagrant = 1;
        private const int Revoker = 2;

        // Weights and prices from the trace of tracker #90.
        private static readonly RoleWeights VortexRoles = new RoleWeights { AirSuperiority = 0.821f, Interceptor = 0.869f, StrikeFighter = 0.67f, RelativeCost = 1.385f };
        private static readonly RoleWeights VagrantRoles = new RoleWeights { AirSuperiority = 0.652f, Interceptor = 0.69f, StrikeFighter = 0.571f, RelativeCost = 0.445f };
        private static readonly RoleWeights RevokerRoles = new RoleWeights { AirSuperiority = 0.826f, Interceptor = 0.917f, StrikeFighter = 0.563f, RelativeCost = 1f };

        private static SortieOption Option(int type, RoleWeights roles, float price, int active) => new SortieOption
        {
            Type = type,
            Loadout = type,
            Cap = new Capability { AaStores = 6, AaRange = 35000f, MedAaStores = 4, MedAaRange = 35000f, IrAaStores = 2, IrAaRange = 15000f },
            HasRoles = true,
            Roles = roles,
            ActiveSameType = active,
            UsesDirectorOwnedHull = true,
            Cost = new SortieCost { HullPurchaseCost = price, HullReplacementValue = price, LoadoutCost = 5f },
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

        /// <summary>The types picked over the whole range of the diversity roll.</summary>
        private static HashSet<int> Picked(EconomyContext eco, float band, params SortieOption[] options)
        {
            var demands = new[]
            {
                new SortieDemand { RequestId = 1, Role = MissionType.Escort, Count = 1, Target = new XZ(40000, 0), Priority = 60f, TargetValue = 60f, EstimatedLossProb = 0.2f },
            };
            LoadoutTuning lt = LoadoutTuning.Default;
            lt.TopAirframeBand = band;
            var picked = new HashSet<int>();
            for (double roll = 0.0; roll < 1.0; roll += 0.05)
            {
                if (SortieChoice.Choose(demands, options, 50000f, out _, out int o, out _, out _, RoleTuning.Default, null, roll, lt, economy: eco))
                {
                    picked.Add(options[o].Type);
                }
            }
            return picked;
        }

        [Theory]
        [InlineData(BudgetPosture.Flush, 13f)]
        [InlineData(BudgetPosture.Balanced, 1.9f)]
        public void GoodMoney_VortexFliesHoweverManyAreUp(BudgetPosture posture, float ratio)
        {
            HashSet<int> picked = Picked(Money(posture, ratio), 0.9f, Option(Vortex, VortexRoles, 90f, 3), Option(Vagrant, VagrantRoles, 28.9f, 0));
            Assert.Equal(new[] { Vortex }, picked);
        }

        [Theory]
        [InlineData(BudgetPosture.Balanced, 1.5f)]
        [InlineData(BudgetPosture.Frugal, 1f)]
        public void LessMoney_KeepsTheRotation(BudgetPosture posture, float ratio)
        {
            Assert.Contains(Vagrant, Picked(Money(posture, ratio), 0.9f, Option(Vortex, VortexRoles, 90f, 3), Option(Vagrant, VagrantRoles, 28.9f, 0)));
        }

        [Fact]
        public void BandZero_SwitchesItOff()
        {
            Assert.Contains(Vagrant, Picked(Money(BudgetPosture.Flush, 13f), 0f, Option(Vortex, VortexRoles, 90f, 3), Option(Vagrant, VagrantRoles, 28.9f, 0)));
        }

        [Fact]
        public void EqualTypesStillTakeTurns()
        {
            HashSet<int> picked = Picked(Money(BudgetPosture.Flush, 13f), 0.9f, Option(Vortex, VortexRoles, 90f, 0), Option(Revoker, RevokerRoles, 65f, 0),
                Option(Vagrant, VagrantRoles, 28.9f, 0));
            Assert.Equal(new HashSet<int> { Vortex, Revoker }, picked);
        }

        /// <summary>BL3: the type with jammer and more missiles is the best for SEAD until this match shows that it only gets shot down.</summary>
        [Theory]
        [InlineData(0, true, Vortex)]
        [InlineData(4, true, Revoker)]
        [InlineData(4, false, Vortex)] // nobody else can do it: it flies all the same
        public void SeadTypeThatOnlyGetsShotDown_LeavesItToTheOther(int lost, bool otherThere, int expected)
        {
            EconomyContext eco = Money(BudgetPosture.Flush, 13f);
            eco.Losses = new LossStats();
            for (int i = 0; i < lost; i++)
            {
                eco.Losses.OnRole(MissionType.None, MissionType.Sead, "jammer");
                eco.Losses.OnLost(MissionType.Sead, "jammer", 150f);
            }
            SortieOption strong = Sead(Vortex, "jammer", 6, true);
            SortieOption plain = Sead(Revoker, "plain", 4, false);
            var demand = new SortieDemand { RequestId = 1, Role = MissionType.Sead, Count = 1, Target = new XZ(40000, 0), Priority = 60f, TargetValue = 60f, EstimatedLossProb = 0.2f };
            LoadoutTuning lt = LoadoutTuning.Default;
            lt.TopAirframeBand = 0.9f;
            SortieOption[] options = otherThere ? new[] { strong, plain } : new[] { strong };
            Assert.True(SortieChoice.Choose(new[] { demand }, options, 50000f, out _, out int o, out _, out _, RoleTuning.Default, null, 0.0, lt, economy: eco));
            Assert.Equal(expected, options[o].Type);
        }

        private static SortieOption Sead(int type, string name, int arads, bool jammer) => new SortieOption
        {
            Type = type,
            Loadout = type,
            TypeName = name,
            Cap = new Capability { ArmStores = arads, ArmRange = 60000f, Jammer = jammer },
            UsesDirectorOwnedHull = true,
            Cost = new SortieCost { HullPurchaseCost = 90f, HullReplacementValue = 90f, LoadoutCost = 5f },
        };

        [Fact]
        public void TypeThatCannotBeBought_DoesNotRaiseTheBar()
        {
            EconomyContext eco = Money(BudgetPosture.Flush, 13f);
            eco.Balance = 80f; // a Vagrant can be paid, a Vortex cannot
            Assert.Equal(new[] { Vagrant }, Picked(eco, 0.9f, Option(Vortex, VortexRoles, 90f, 0), Option(Vagrant, VagrantRoles, 28.9f, 0)));
        }
    }
}

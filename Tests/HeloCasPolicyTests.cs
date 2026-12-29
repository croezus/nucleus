using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>CH1 (tracker #145): attack helicopters take light ground targets near their airbases, jets everything else.</summary>
    public sealed class HeloCasPolicyTests
    {
        private const int Jet = 0;
        private const int Helo = 1;

        private static SortieDemand Demand(StrikeKind kind = StrikeKind.AntiArmor) => new SortieDemand
        {
            RequestId = 1, Role = MissionType.Strike, Count = 1, Priority = 100f, Kind = kind, EstimatedLossProb = 0.08f,
        };

        private static SortieOption JetOption() => new SortieOption
        {
            Type = Jet, Airbase = 0, AirbasePos = new XZ(60000, 0), CleanRcs = 0.001f,
            Cap = new Capability { AgStores = 8, AgRange = 40000f, GlideBombStores = 8, StandoffAgStores = 8, StandoffAgRange = 40000f, AaStores = 2 },
            Kinematics = new AirframeKinematics { Known = true, MaxSpeed = 550f, TurnRate = 0.15f, ThrustWeight = 1.3f, CleanRcs = 0.001f },
        };

        private static SortieOption HeloOption(double km) => new SortieOption
        {
            Type = Helo, Airbase = 1, AirbasePos = new XZ(km * 1000, 0), AttackHelo = true,
            Cap = new Capability { AgStores = 8, AgRange = 8000f, AntiArmorAgStores = 8, PoweredCasAgStores = 8 },
            Kinematics = new AirframeKinematics { Known = true, IsHelo = true, MaxSpeed = 95f, CleanRcs = 0.02f },
        };

        private static int Pick(SortieDemand d, float range, EconomyContext? eco, params SortieOption[] options)
        {
            var list = new List<SortieOption>(options);
            bool ok = SortieChoice.Choose(new[] { d }, list, 50000f, out _, out int o, out _, out _, out _, out _, out _,
                maxCombatHeloRange: 30000f, economy: eco, closeCasRange: range);
            return ok ? list[o].Type : -1;
        }

        private static int Pick(SortieDemand d, params SortieOption[] options) => Pick(d, HeloCasPolicy.DefaultRange, null, options);

        [Fact]
        public void CloseLightTarget_GoesToTheHelicopter()
        {
            Assert.Equal(Jet, Pick(Demand(), 0f, null, JetOption(), HeloOption(7)));
            Assert.Equal(Helo, Pick(Demand(), JetOption(), HeloOption(7)));
            Assert.Equal(Helo, Pick(Demand(StrikeKind.General), JetOption(), HeloOption(15)));
        }

        [Fact]
        public void FarDefendedOrHardTargets_StayWithJets()
        {
            Assert.Equal(Jet, Pick(Demand(), JetOption(), HeloOption(20)));
            Assert.Equal(Jet, Pick(Demand(StrikeKind.AntiShip), JetOption(), HeloOption(7)));
            Assert.Equal(Jet, Pick(Demand(StrikeKind.Fortified), JetOption(), HeloOption(7)));

            SortieDemand sam = Demand();
            sam.TargetProfile = new TargetProfile { RadarSamCount = 1, MaxRadarSamRange = 15000f };
            Assert.Equal(Jet, Pick(sam, JetOption(), HeloOption(7)));

            SortieDemand risky = Demand();
            risky.EstimatedLossProb = 0.36f;
            Assert.Equal(Jet, Pick(risky, JetOption(), HeloOption(7)));
        }

        [Fact]
        public void WithoutAHelicopterThatCanFly_AJetGoes()
        {
            Assert.Equal(Jet, Pick(Demand(), JetOption()));
            SortieOption unarmed = HeloOption(7);
            unarmed.Cap = default;
            Assert.Equal(Jet, Pick(Demand(), JetOption(), unarmed));
        }

        [Fact]
        public void AHelicopterIsNotBoughtForIt_UnlessMoneyIsNoObject()
        {
            SortieOption bought = HeloOption(7);
            bought.Cost = new SortieCost { HullPurchaseCost = 31f, HullReplacementValue = 31f, LoadoutCost = 3f };
            var eco = new EconomyContext { Enabled = true, Balance = 1000f, AiSlots = 16f, OperatingReserve = 20f, Posture = BudgetPosture.Balanced, FrugalityStrength = 1f };
            Assert.Equal(Jet, Pick(Demand(), HeloCasPolicy.DefaultRange, eco, JetOption(), bought));
            eco.Posture = BudgetPosture.Flush;
            Assert.Equal(Helo, Pick(Demand(), HeloCasPolicy.DefaultRange, eco, JetOption(), bought));
        }

        [Fact]
        public void HalfASlot_IsEnoughForACloseTargetOnly()
        {
            SortieOption half = HeloOption(7);
            half.CloseCasOnly = true;
            Assert.Equal(Helo, Pick(Demand(), half));
            half.AirbasePos = new XZ(20000, 0);
            Assert.Equal(-1, Pick(Demand(), half));

            Assert.True(SortieGates.CanFitSlot(0.5f, HeloCasPolicy.MinFreeSlots, 16, 32));
            Assert.False(SortieGates.CanFitSlot(0.4f, HeloCasPolicy.MinFreeSlots, 16, 32));
            Assert.False(SortieGates.CanFitSlot(0.5f, HeloCasPolicy.MinFreeSlots, 32, 32));
            // 15.5 of 16 in use, the helicopter makes it 16.5: one freed half slot only makes up for it.
            Assert.Equal(0f, SortieGates.RemainingSlots(16f, 16.5f, 0f));
            Assert.False(SortieGates.CanFitSlot(SortieGates.RemainingSlots(16f, 16f, 0f), HeloCasPolicy.MinFreeSlots, 16, 32));
        }

        [Fact]
        public void TheTraceNamesWhyTheOtherTypeStayed()
        {
            var list = new List<SortieOption> { JetOption(), HeloOption(7) };
            Assert.True(SortieChoice.Choose(new[] { Demand() }, list, 50000f, out _, out _, out _, out _, out _, out _, out SortieEconomyAudit audit,
                maxCombatHeloRange: 30000f, closeCasRange: HeloCasPolicy.DefaultRange));
            Assert.Equal(PassedOver.CloseCas, audit.RunnerUp.Why);
            Assert.Equal(0, audit.RunnerUp.Option);
        }
    }
}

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

        /// <summary>
        /// The Anvil of tracker #145 (request 65, 558 s): 9.4 km from a helibase, a StratoLance 25 km away reaches it on paper.
        /// </summary>
        private static SortieDemand UnderFarSam(params (double Km, float Risk)[] risks)
        {
            SortieDemand d = Demand(StrikeKind.Standoff);
            d.TargetKind = StrikeKind.AntiArmor;
            d.ThreatRange = 50000f;
            d.EstimatedLossProb = 0.64f;
            d.TargetProfile = new TargetProfile { RadarSamCount = 3, MaxRadarSamRange = 50000f, PointDefCount = 1, TargetIsAirDefence = true };
            d.HeloRisks = new List<HeloRisk>();
            foreach ((double km, float risk) in risks)
            {
                d.HeloRisks.Add(new HeloRisk { Airbase = new XZ(km * 1000, 0), Risk = risk });
            }
            return d;
        }

        [Fact]
        public void AFarSamThatCannotSeeAHelicopter_DoesNotKeepItAway()
        {
            Assert.Equal(Helo, Pick(UnderFarSam((9.4, 0.03f)), JetOption(), HeloOption(9.4)));
            Assert.Equal(Jet, Pick(UnderFarSam((9.4, 0.45f)), JetOption(), HeloOption(9.4)));
            Assert.Equal(Jet, Pick(UnderFarSam(), JetOption(), HeloOption(9.4)));
        }

        [Fact]
        public void ShipsAndBuildingsUnderAFarSam_StayWithJets()
        {
            SortieDemand building = UnderFarSam((9.4, 0f));
            building.TargetKind = StrikeKind.Fortified;
            Assert.Equal(Jet, Pick(building, JetOption(), HeloOption(9.4)));
        }

        [Fact]
        public void AHelibaseUnderFire_LeavesItToTheNextOne()
        {
            SortieOption next = HeloOption(11);
            next.Airbase = 2;
            var list = new List<SortieOption> { JetOption(), HeloOption(4), next };
            Assert.True(SortieChoice.Choose(new[] { UnderFarSam((4, 0.97f), (11, 0.05f)) }, list, 50000f, out _, out int o, out _, out _, out _, out _,
                out _, maxCombatHeloRange: 30000f, closeCasRange: HeloCasPolicy.DefaultRange));
            Assert.Equal(2, list[o].Airbase);
        }

        [Fact]
        public void TheHelicopterKeepsItsTask_UnderAFarSam()
        {
            Capability cap = HeloOption(7).Cap;
            float threat = 50000f;
            StrikeKind kind = StrikeKind.Standoff;
            Assert.False(cap.CanFlyStrike(threat, kind));
            Assert.True(HeloCasPolicy.StrikeTerms(true, StrikeKind.AntiArmor, ref threat, ref kind));
            Assert.True(cap.CanFlyStrike(threat, kind));

            threat = 50000f;
            kind = StrikeKind.Standoff;
            Assert.False(HeloCasPolicy.StrikeTerms(false, StrikeKind.AntiArmor, ref threat, ref kind));
            Assert.False(HeloCasPolicy.StrikeTerms(true, StrikeKind.Fortified, ref threat, ref kind));
            Assert.Equal(50000f, threat);
            Assert.Equal(StrikeKind.Standoff, kind);
        }

        [Fact]
        public void ThePackageTakesTheHelicopterLaunchedForIt()
        {
            bool Fill(double km, int launchedFor, bool attackHelo) => PackagePlanner.Fill(
                new List<SlotNeed> { new SlotNeed(MissionType.Strike, 1, 1) },
                new List<PlanCandidate>
                {
                    new PlanCandidate
                    {
                        Id = 1, Pos = new XZ(km * 1000, 0), Speed = 80f, Cap = HeloOption(7).Cap, IsHelo = true, AttackHelo = attackHelo,
                        SpawnRequestId = launchedFor, SpawnRole = launchedFor != 0 ? MissionType.Strike : MissionType.None,
                    },
                },
                new XZ(0, 0), 50000f, 50000f, new List<SlotPick>(), new List<SlotNeed>(), strikeKind: StrikeKind.Standoff, requestId: 65,
                maxCombatHeloRange: 30000f, targetKind: StrikeKind.AntiArmor, closeCasRange: HeloCasPolicy.DefaultRange);

            Assert.True(Fill(9, 0, true));
            Assert.True(Fill(17, 65, true));
            Assert.False(Fill(17, 0, true));
            Assert.False(Fill(9, 65, false));
        }

        private static int RequestOf(List<SortieDemand> work, bool heloFlying = false, params SortieOption[] options)
        {
            var list = new List<SortieOption>(options);
            var first = new List<SortieDemand>();
            if (heloFlying || !HeloCasPolicy.HeloFirst(work, list, HeloCasPolicy.DefaultRange, first))
            {
                first = work;
            }
            return SortieChoice.Choose(first, list, 50000f, out int d, out _, out _, out _, out _, out _, out _,
                maxCombatHeloRange: 30000f, closeCasRange: HeloCasPolicy.DefaultRange) ? first[d].RequestId : -1;
        }

        [Fact]
        public void ACloseTarget_GoesBeforeInterceptsButNotBeforeAwacsOrMissileDefence()
        {
            SortieDemand cas = UnderFarSam((9.4, 0.03f));
            cas.RequestId = 65;
            var intercept = new SortieDemand { RequestId = 10, Role = MissionType.Intercept, Count = 1, Priority = 200f };
            var tbm = new SortieDemand { RequestId = 11, Role = MissionType.Intercept, Count = 1, Priority = 220f, MissileDefence = true };
            var awacs = new SortieDemand { RequestId = 12, Role = MissionType.Awacs, Count = 1, Priority = 150f };
            SortieOption jet = JetOption();
            jet.Cap.MedAaStores = 2;
            jet.Cap.AaRange = 30000f;

            Assert.Equal(65, RequestOf(new List<SortieDemand> { intercept, cas }, false, jet, HeloOption(9.4)));
            Assert.Equal(11, RequestOf(new List<SortieDemand> { tbm, cas }, false, jet, HeloOption(9.4)));

            var first = new List<SortieDemand>();
            Assert.True(HeloCasPolicy.HeloFirst(new[] { intercept, awacs, cas }, new[] { jet, HeloOption(9.4) }, HeloCasPolicy.DefaultRange, first));
            Assert.Equal(new[] { 12, 65 }, first.ConvertAll(d => d.RequestId));

            // No jet jumps the queue: without a helicopter the order stays.
            Assert.Equal(10, RequestOf(new List<SortieDemand> { intercept, cas }, false, jet));
            Assert.Equal(10, RequestOf(new List<SortieDemand> { intercept, cas }, true, jet, HeloOption(9.4)));
            Assert.False(HeloCasPolicy.HeloFirst(new[] { intercept, UnderFarSam((9.4, 0.6f)) }, new[] { jet, HeloOption(9.4) }, HeloCasPolicy.DefaultRange, first));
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

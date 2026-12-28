using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class ReassignAndSpawnHvtTests
    {
        private static ReassignCheckInput FarInterceptor() => new ReassignCheckInput
        {
            CurrentRole = MissionType.Intercept, CurrentIsPlainIntercept = true, CurrentPriority = 90f, CurrentTargetDistance = 64000f,
            NewRole = MissionType.Intercept, UrgentHvtIntercept = true, NewPriority = 110f, NewTargetDistance = 30000f,
            Now = 100.0, AssignedAt = 60.0, DwellSeconds = 25f, PriorityRatio = 1.35f,
        };

        [Fact]
        public void FarInterceptorTakesAnUrgentCloserTarget()
        {
            ReassignCheckInput ok = FarInterceptor();
            Assert.True(ReassignPolicy.CanPreempt(in ok));

            void Refused(System.Func<ReassignCheckInput, ReassignCheckInput> change)
            {
                ReassignCheckInput x = change(FarInterceptor());
                Assert.False(ReassignPolicy.CanPreempt(in x));
            }
            Refused(x => { x.UrgentHvtIntercept = false; return x; });
            Refused(x => { x.CurrentIsPlainIntercept = false; return x; });
            Refused(x => { x.SupportsMissile = true; return x; });
            Refused(x => { x.IsBusyInCombat = true; return x; });
            Refused(x => { x.AssignedAt = 80.0; return x; });
            Refused(x => { x.NewTargetDistance = 45000f; return x; });
            Refused(x => { x.NewPriority = 80f; return x; });
            Refused(x => { x.NewRole = MissionType.Strike; return x; });
        }

        [Fact]
        public void AircraftSpawnPriorityDefaultsToHvtAndFallsBackOnLegacyTables()
        {
            PriorityTable def = PriorityTable.Default();
            Assert.Equal(85f, def.Of("offense", TargetClass.AircraftSpawn, null, null));
            Assert.Equal(55f, def.Of("defense", TargetClass.AircraftSpawn, null, null));
            Assert.Equal(65f, def.Of("attrition", TargetClass.AircraftSpawn, null, null));

            // Simulate an older saved director.json that lacks the "aircraft_spawn" key.
            def.Sets["offense"].Classes.Remove("aircraft_spawn");
            Assert.Equal(85f, def.Of("offense", TargetClass.AircraftSpawn, null, null));
        }

        [Fact]
        public void GunshipCannonCountsAsStandoffCasCapability()
        {
            var cap = default(Capability);
            var cannon76 = new WeaponFacts
            {
                Gun = true,
                AntiSurface = 0.9f,
                MaxRange = 29000f,
                Rounds = 500,
                IsExternalGunpod = true,
            };
            cap.Add(in cannon76);

            Assert.True(cap.GunshipCannonRange >= 16000f);
            Assert.True(cap.AgStores >= 8);
            Assert.True(cap.StandoffAgStores >= 8);
            Assert.True(cap.Fit(MissionType.Strike, 12000f, StrikeKind.AntiArmor) > 1f);
        }

        [Fact]
        public void ReassignPolicyPreemptsStandingImmediatelyButProtectsBusyAndCommitted()
        {
            var standingCap = new ReassignCheckInput
            {
                CurrentRole = MissionType.Cap,
                CurrentIsStanding = true,
                CurrentPriority = 30f,
                NewPriority = 80f,
                NewIsStanding = false,
                Now = 100.0,
                LastReassignedAt = 90.0,
                DwellSeconds = 25f,
                PriorityRatio = 1.35f,
            };
            Assert.True(ReassignPolicy.CanPreempt(in standingCap));

            // Busy in dogfight -> never preempt.
            var busy = standingCap;
            busy.IsBusyInCombat = true;
            Assert.False(ReassignPolicy.CanPreempt(in busy));

            // AWACS / Stratobomb / Committed on final -> never preempt.
            var awacs = standingCap;
            awacs.IsAwacs = true;
            Assert.False(ReassignPolicy.CanPreempt(in awacs));

            var committed = standingCap;
            committed.CurrentIsStanding = false;
            committed.CurrentRole = MissionType.Strike;
            committed.CommittedOnFinal = true;
            Assert.False(ReassignPolicy.CanPreempt(in committed));

            // Non-standing CAP requires both dwell and priority margin.
            var activeCap = standingCap;
            activeCap.CurrentIsStanding = false;
            activeCap.CurrentPriority = 50f;
            activeCap.NewPriority = 70f; // below 50 * 1.35 + 15 = 82.5
            activeCap.LastReassignedAt = 50.0;
            Assert.False(ReassignPolicy.CanPreempt(in activeCap));

            activeCap.NewPriority = 95f;
            Assert.True(ReassignPolicy.CanPreempt(in activeCap));

            // Too recent reassignment -> blocked by dwell.
            activeCap.LastReassignedAt = 85.0;
            Assert.False(ReassignPolicy.CanPreempt(in activeCap));

            // DEF PATROL CAP fighter immediately scrambles onto an Intercept intruder inside its own patrol ring (5s dwell, 0.85x prio).
            var localIntercept = activeCap;
            localIntercept.CurrentPriority = 100f;
            localIntercept.NewRole = MissionType.Intercept;
            localIntercept.NewPriority = 90f;
            localIntercept.InsideCapRing = true;
            localIntercept.LastReassignedAt = 92.0; // 8s dwell >= 5s
            Assert.True(ReassignPolicy.CanPreempt(in localIntercept));

            // Still respects 5s anti-thrash dwell even inside CAP ring.
            localIntercept.LastReassignedAt = 97.0; // 3s < 5s
            Assert.False(ReassignPolicy.CanPreempt(in localIntercept));
        }

        [Fact]
        public void PackagePlannerPrefersBotSpawnedForRequest()
        {
            var cap = default(Capability);
            var agm = new WeaponFacts
            {
                AntiSurface = 0.85f,
                MaxRange = 20000f,
                Rounds = 4,
            };
            cap.Add(in agm);

            var needs = new List<SlotNeed> { new SlotNeed(MissionType.Strike, 1, 1) };
            var candidates = new List<PlanCandidate>
            {
                new PlanCandidate { Id = 10, Pos = new XZ(10000, 0), Speed = 250f, Cap = cap, SpawnRequestId = 0, SpawnRole = MissionType.None },
                new PlanCandidate { Id = 20, Pos = new XZ(30000, 0), Speed = 250f, Cap = cap, SpawnRequestId = 42, SpawnRole = MissionType.Strike },
            };
            var picks = new List<SlotPick>();
            var unfilled = new List<SlotNeed>();

            // For request #42, bot #20 (spawned for #42) wins despite being farther away.
            Assert.True(PackagePlanner.Fill(needs, candidates, new XZ(0, 0), 0f, 30000f, picks, unfilled, requestId: 42));
            Assert.Single(picks);
            Assert.Equal(20u, picks[0].Id);

            // For unrelated request #99, general-pool bot #10 wins over #20 (which is penalized for another request).
            Assert.True(PackagePlanner.Fill(needs, candidates, new XZ(0, 0), 0f, 30000f, picks, unfilled, requestId: 99));
            Assert.Single(picks);
            Assert.Equal(10u, picks[0].Id);
        }

        [Fact]
        public void StrikeSurfaceTargetTetherBlocksUnrelatedTargetsAfterEvasion()
        {
            var self = new XZ(0, 0);
            var assignedPos = new XZ(40000, 0);

            // Assigned target itself -> always allowed.
            Assert.True(AgShotPk.AllowStrikeSurfaceTarget(100, assignedPos, 1500f, self, 100, assignedPos, false, 0f));

            // Neighbor in the same cluster (<= 4 * 1500 = 6000 m) -> allowed.
            Assert.True(AgShotPk.AllowStrikeSurfaceTarget(100, assignedPos, 1500f, self, 101, new XZ(43000, 1000), false, 0f));

            // Unrelated closer ground target off to the side -> rejected.
            Assert.False(AgShotPk.AllowStrikeSurfaceTarget(100, assignedPos, 1500f, self, 200, new XZ(12000, 15000), false, 0f));

            // Blocking enemy SAM directly along the approach corridor -> allowed.
            Assert.True(AgShotPk.AllowStrikeSurfaceTarget(100, assignedPos, 1500f, self, 300, new XZ(20000, 1000), true, 12000f));

            // Unrelated distant SAM not covering approach corridor -> rejected.
            Assert.False(AgShotPk.AllowStrikeSurfaceTarget(100, assignedPos, 1500f, self, 301, new XZ(20000, 25000), true, 8000f));
        }

        [Fact]
        public void ReassignPolicy_AllowsAwacsWithBmdLaserToDropRoleForPiledriver()
        {
            var mercatorAwacs = new ReassignCheckInput
            {
                CurrentRole = MissionType.Awacs,
                CurrentPriority = 180f,
                NewRole = MissionType.Intercept,
                NewPriority = 260f,
                NewIsLaserBmd = true,
                HasBmdLaser = true,
                IsAwacs = true,
                Now = 100.0,
                AssignedAt = 99.0, // even with 1 s dwell, BMD preemption is immediate
                DwellSeconds = 25f,
                PriorityRatio = 1.35f,
            };
            Assert.True(ReassignPolicy.CanPreempt(in mercatorAwacs));

            // Medusa AWACS without a high-power BMD laser must NOT drop AWACS for LaserBmd.
            var medusaAwacs = mercatorAwacs;
            medusaAwacs.HasBmdLaser = false;
            Assert.False(ReassignPolicy.CanPreempt(in medusaAwacs));

            // Mercator AWACS must NOT drop AWACS for a normal non-BMD Intercept.
            var normalIntercept = mercatorAwacs;
            normalIntercept.NewIsLaserBmd = false;
            Assert.False(ReassignPolicy.CanPreempt(in normalIntercept));

            // RTB or busy-in-combat Mercator must NOT be preempted.
            var rtbMercator = mercatorAwacs;
            rtbMercator.ShouldRtb = true;
            Assert.False(ReassignPolicy.CanPreempt(in rtbMercator));
        }

        [Fact]
        public void PackagePlannerAndSortieChoice_SelectMercatorBmdLaserAndRejectFighters()
        {
            var mercatorCap = new Capability
            {
                Radome = true,
                PointDefense = true,
                LaserPowerKw = 1100f,
                LaserMinChargeKj = 200f,
            };
            var medusaCap = new Capability
            {
                Radome = true,
                PointDefense = true,
                LaserPowerKw = 120f,
                LaserMinChargeKj = 100f,
            };
            var fighterCap = new Capability
            {
                AaStores = 6,
                AaRange = 45000f,
                LongAaStores = 2,
            };

            Assert.True(mercatorCap.HasBmdLaser);
            Assert.False(medusaCap.HasBmdLaser);
            Assert.False(fighterCap.HasBmdLaser);

            var candidates = new List<PlanCandidate>
            {
                new PlanCandidate { Id = 1, Pos = new XZ(0, 0), Speed = 300f, Cap = fighterCap, IsSupportAirframe = false },
                new PlanCandidate { Id = 2, Pos = new XZ(5000, 0), Speed = 200f, Cap = medusaCap, IsSupportAirframe = true },
                new PlanCandidate { Id = 3, Pos = new XZ(20000, 0), Speed = 180f, Cap = mercatorCap, IsSupportAirframe = true },
            };
            var needs = new List<SlotNeed> { new SlotNeed(MissionType.Intercept, 1, 1) };
            var picks = new List<SlotPick>();
            var unfilled = new List<SlotNeed>();

            bool filled = PackagePlanner.Fill(needs, candidates, new XZ(60000, 0), 0f, 50000f, picks, unfilled, laserBmd: true);
            Assert.True(filled);
            Assert.Single(picks);
            Assert.Equal(3u, picks[0].Id);

            // SortieChoice: LaserBmd demand picks composed AWACS Mercator and rejects fighter & Medusa.
            var demands = new List<SortieDemand>
            {
                new SortieDemand
                {
                    RequestId = 7,
                    Role = MissionType.Intercept,
                    Count = 1,
                    Target = new XZ(80000, 0),
                    Priority = 260f,
                    LaserBmd = true,
                },
            };
            var options = new List<SortieOption>
            {
                new SortieOption
                {
                    Type = 0, Loadout = 0, Airbase = 0, AirbasePos = new XZ(0, 0),
                    Cap = fighterCap, Composed = true, ComposedFor = MissionType.Intercept,
                    Kinematics = new AirframeKinematics { Known = true, MaxSpeed = 400f },
                },
                new SortieOption
                {
                    Type = 1, Loadout = 0, Airbase = 0, AirbasePos = new XZ(0, 0),
                    Cap = medusaCap, Composed = true, ComposedFor = MissionType.Awacs,
                    Kinematics = new AirframeKinematics { Known = true, MaxSpeed = 220f, IsSupportAirframe = true },
                },
                new SortieOption
                {
                    Type = 2, Loadout = 0, Airbase = 0, AirbasePos = new XZ(0, 0),
                    Cap = mercatorCap, Composed = true, ComposedFor = MissionType.Awacs,
                    Kinematics = new AirframeKinematics { Known = true, MaxSpeed = 200f, IsSupportAirframe = true },
                },
            };
            bool picked = SortieChoice.Choose(demands, options, 50000f, out int dIdx, out int oIdx, out float fit);
            Assert.True(picked);
            Assert.Equal(0, dIdx);
            Assert.Equal(2, oIdx);
            Assert.True(fit > 0f);
        }

        [Theory]
        [InlineData(false, 740f, 0)] // no Piledrivers: the cheaper Medusa
        [InlineData(true, 740f, 1)]  // Piledrivers seen: the Mercator
        [InlineData(true, 400f, 0)]  // it costs more than half of the balance: the Medusa after all
        public void SortieChoice_AwacsPrefersBmdLaserAfterPiledrivers(bool piledrivers, float balance, int expectedType)
        {
            var eco = new EconomyContext { Enabled = true, Balance = balance, AiSlots = 16f, Posture = BudgetPosture.Balanced };
            var demands = new List<SortieDemand>
            {
                new SortieDemand { RequestId = 1, Role = MissionType.Awacs, Count = 1, Priority = 180f, PreferBmdLaser = piledrivers },
            };
            var options = new List<SortieOption>
            {
                AwacsOption(0, 120f, 145f, 15f),
                AwacsOption(1, 1100f, 280f, 60f),
            };
            Assert.True(SortieChoice.Choose(demands, options, 50000f, out _, out int o, out _, out _, out _, out _, out _, economy: eco));
            Assert.Equal(expectedType, options[o].Type);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(0.999)]
        public void NeededLaser_WinsWhateverTheRollThePriceAndTheVariety(double roll)
        {
            var eco = new EconomyContext { Enabled = true, Balance = 1700f, AiSlots = 16f, Posture = BudgetPosture.Flush };
            SortieOption mercator = AwacsOption(1, 1100f, 280f, 60f);
            mercator.ActiveSameType = 3;
            mercator.RecentFactor = 0.3f;
            var options = new List<SortieOption> { AwacsOption(0, 120f, 145f, 15f), mercator };
            var demands = new List<SortieDemand> { new SortieDemand { RequestId = 1, Role = MissionType.Awacs, Count = 1, Priority = 180f, NeedBmdLaser = true } };
            Assert.True(SortieChoice.Choose(demands, options, 50000f, out _, out int o, out _, out _, out _, out _, out _, economy: eco, diversityRoll: roll));
            Assert.Equal(1, options[o].Type);
        }

        [Theory]
        [InlineData(false, true)] // nobody on the station: better a Medusa than nothing
        [InlineData(true, false)] // a Medusa is there already: a second one is no help
        public void NeededLaser_WithoutAMercator(bool laserOnly, bool launches)
        {
            var eco = new EconomyContext { Enabled = true, Balance = 400f, AiSlots = 16f, Posture = BudgetPosture.Balanced };
            var options = new List<SortieOption> { AwacsOption(0, 120f, 145f, 15f), AwacsOption(1, 1100f, 280f, 60f) };
            var demands = new List<SortieDemand>
            {
                new SortieDemand { RequestId = 1, Role = MissionType.Awacs, Count = 1, Priority = 180f, NeedBmdLaser = true, LaserOnly = laserOnly },
            };
            bool any = SortieChoice.Choose(demands, options, 50000f, out _, out int o, out _, out _, out _, out _, out _, economy: eco);
            Assert.Equal(launches, any);
            if (any)
            {
                Assert.Equal(0, options[o].Type);
            }
        }

        [Fact]
        public void NeededLaser_MayBeBoughtWhileOtherAwacsMayNot()
        {
            var eco = new EconomyContext { Enabled = true, Balance = 1700f, AiSlots = 16f, Posture = BudgetPosture.Flush, HoldAwacsPurchase = true };
            var options = new List<SortieOption> { AwacsOption(0, 120f, 145f, 15f), AwacsOption(1, 1100f, 280f, 60f) };
            var demands = new List<SortieDemand> { new SortieDemand { RequestId = 1, Role = MissionType.Awacs, Count = 1, Priority = 180f, NeedBmdLaser = true } };
            Assert.False(SortieChoice.Choose(demands, options, 50000f, out _, out _, out _, out _, out _, out _, out _, economy: eco));
            eco.AllowLaserPurchase = true;
            Assert.True(SortieChoice.Choose(demands, options, 50000f, out _, out int o, out _, out _, out _, out _, out _, economy: eco));
            Assert.Equal(1, options[o].Type);
            eco.Posture = BudgetPosture.Austerity; // the other rules stand
            Assert.False(SortieChoice.Choose(demands, options, 50000f, out _, out _, out _, out _, out _, out _, out _, economy: eco));
        }

        private static SortieOption AwacsOption(int type, float laserKw, float hull, float weapons) => new SortieOption
        {
            Type = type, Composed = true, ComposedFor = MissionType.Awacs,
            Cap = new Capability { Radome = true, PointDefense = true, LaserPowerKw = laserKw, LaserMinChargeKj = 100f },
            Kinematics = new AirframeKinematics { Known = true, MaxSpeed = 220f, IsSupportAirframe = true },
            Cost = new SortieCost { HullPurchaseCost = hull, HullReplacementValue = hull, LoadoutCost = weapons },
        };

        [Fact]
        public void PatrolAgainstMissiles_TakesTheFighterWithTheMostLongRangeMissiles()
        {
            SortieOption Fighter(int type, int missiles, float range) => new SortieOption
            {
                Type = type,
                Cap = new Capability { AaStores = missiles, AaRange = range, MedAaStores = range >= 15000f ? missiles : 0, MedAaRange = range },
                Kinematics = new AirframeKinematics { Known = true, MaxSpeed = 500f, ThrustWeight = 1.1f, TurnRate = 0.2f },
            };
            var demands = new List<SortieDemand> { new SortieDemand { RequestId = 1, Role = MissionType.Cap, Count = 2, Priority = 90f, MinAaRange = 15000f } };
            Assert.False(SortieChoice.Choose(demands, new List<SortieOption> { Fighter(0, 8, 9000f) }, 50000f, out _, out _, out _));
            var options = new List<SortieOption> { Fighter(0, 8, 9000f), Fighter(1, 2, 30000f), Fighter(2, 8, 30000f) };
            Assert.True(SortieChoice.Choose(demands, options, 50000f, out _, out int o, out _));
            Assert.Equal(2, options[o].Type);
        }

        [Fact]
        public void CheckAffordability_LaserBmdHasTheHullCapOfAnAwacs()
        {
            var ctx = new EconomyContext { Enabled = true, Balance = 740f, AiSlots = 16f, Posture = BudgetPosture.Balanced };
            var mercator = new SortieCost { HullPurchaseCost = 280f, HullReplacementValue = 280f, LoadoutCost = 83.5f };
            Assert.Equal(AffordabilityBlockReason.PostureHullCap, EconomyEvaluator.CheckAffordability(in ctx, in mercator, MissionType.Intercept, 260f));
            Assert.Equal(AffordabilityBlockReason.None, EconomyEvaluator.CheckAffordability(in ctx, in mercator, MissionType.Intercept, 260f, laserBmd: true));
            ctx.Balance = 500f;
            Assert.Equal(AffordabilityBlockReason.PostureHullCap, EconomyEvaluator.CheckAffordability(in ctx, in mercator, MissionType.Intercept, 260f, laserBmd: true));
        }

        [Fact]
        public void MissileIntercept_ClusterSalvosPropagatesIsPiledriver()
        {
            var inputs = new List<Nucleus.Pure.Brain.TbmSalvoInput>
            {
                new Nucleus.Pure.Brain.TbmSalvoInput { Id = 1, Pos = new XZ(10000, 0), IsStrategic = true, IsPiledriver = false, MinTti = 50f },
                new Nucleus.Pure.Brain.TbmSalvoInput { Id = 2, Pos = new XZ(12000, 0), IsStrategic = true, IsPiledriver = true, MinTti = 60f },
            };
            var salvos = new List<Nucleus.Pure.Brain.TbmSalvo>();
            Nucleus.Pure.Brain.MissileIntercept.ClusterSalvos(inputs, 15000f, 2, salvos);
            Assert.Single(salvos);
            Assert.True(salvos[0].IsPiledriver);
            Assert.Equal(2, salvos[0].Count);
        }
    }
}

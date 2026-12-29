using System.Collections.Generic;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class HvtPolicyTests
    {
        private const float Min = HvtPolicy.DefaultMinValue;

        private static HvtKind Own(Capability cap, float value, float interceptor = 0f, bool cargo = false, bool assault = false)
            => HvtPolicy.ClassifyOwn(in cap, cargo, assault, value, interceptor, Min);

        [Fact]
        public void OwnAircraftAreClassedByWhatTheyCarry()
        {
            Assert.Equal(HvtKind.Awacs, Own(new Capability { Radome = true }, 145f));
            Assert.Equal(HvtKind.Expensive, Own(new Capability { Radome = true, ArmStores = 4 }, 145f));
            Assert.Equal(HvtKind.Logistics, Own(default, 29.5f, cargo: true));
            Assert.Equal(HvtKind.Capture, Own(default, 29.5f, cargo: true, assault: true));
            Assert.Equal(HvtKind.None, Own(default, 29.5f));
        }

        [Fact]
        public void CostlyFighterCountsOnlyWithoutRadarMissiles()
        {
            Assert.Equal(HvtKind.None, Own(new Capability { AgStores = 4, AaStores = 4, MedAaStores = 4 }, 126f, 0.9f));
            Assert.Equal(HvtKind.None, Own(new Capability { LongAaStores = 2 }, 390f, 0.9f));
            Assert.Equal(HvtKind.Expensive, Own(new Capability { AgStores = 8, AaStores = 2, IrAaStores = 2 }, 126f, 0.9f));
            Assert.Equal(HvtKind.None, Own(new Capability { AgStores = 8 }, 65f, 0.9f));
            // A fighter that has fired everything is not an HVT.
            Assert.Equal(HvtKind.None, Own(default, 126f, 0.9f));
        }

        [Fact]
        public void EnemyAircraftAreClassedByType()
        {
            Assert.Equal(HvtKind.Awacs, HvtPolicy.ClassifyEnemy(true, true, 280f, true, 0f, Min));
            Assert.Equal(HvtKind.Logistics, HvtPolicy.ClassifyEnemy(false, true, 29.5f, true, 0f, Min));
            Assert.Equal(HvtKind.Expensive, HvtPolicy.ClassifyEnemy(false, false, 225f, true, 0f, Min));
            Assert.Equal(HvtKind.None, HvtPolicy.ClassifyEnemy(false, false, 126f, true, 0.9f, Min));
            Assert.Equal(HvtKind.None, HvtPolicy.ClassifyEnemy(false, false, 225f, false, 0f, Min));
        }

        [Fact]
        public void ThreatIsMeasuredAtTheAircraftAndItsDestination()
        {
            var enemies = new List<InterceptCandidate> { new InterceptCandidate { Id = 7, Pos = new XZ(0, 150000) } };
            Assert.False(HvtPolicy.FindThreat(new XZ(0, 0), new XZ(0, 0), HvtKind.Logistics, enemies, 60000f).Found);
            HvtThreat t = HvtPolicy.FindThreat(new XZ(0, 0), new XZ(0, 110000), HvtKind.Logistics, enemies, 60000f);
            Assert.True(t.Found);
            Assert.Equal(7u, t.Id);
            Assert.Equal(40000.0, t.Distance, 0);
        }

        [Fact]
        public void AwacsIsThreatenedFromFurtherAway()
        {
            var enemies = new List<InterceptCandidate> { new InterceptCandidate { Id = 1, Pos = new XZ(80000, 0) } };
            var at = new XZ(0, 0);
            Assert.True(HvtPolicy.FindThreat(at, at, HvtKind.Awacs, enemies, 60000f).Found);
            Assert.False(HvtPolicy.FindThreat(at, at, HvtKind.Expensive, enemies, 60000f).Found);
        }

        [Fact]
        public void TransportsAndColdFightersAreNoThreat()
        {
            var at = new XZ(0, 0);
            var transport = new List<InterceptCandidate> { new InterceptCandidate { Id = 1, Pos = new XZ(10000, 0), Hvt = HvtKind.Logistics } };
            Assert.False(HvtPolicy.FindThreat(at, at, HvtKind.Awacs, transport, 60000f).Found);
            var cold = new List<InterceptCandidate> { new InterceptCandidate { Id = 1, Pos = new XZ(45000, 0), VelX = 250f } };
            Assert.False(HvtPolicy.FindThreat(at, at, HvtKind.Awacs, cold, 60000f).Found);
            cold[0] = new InterceptCandidate { Id = 1, Pos = new XZ(20000, 0), VelX = 250f };
            Assert.True(HvtPolicy.FindThreat(at, at, HvtKind.Awacs, cold, 60000f).Found);
        }

        private static float Intercept(double reach, float risk, int cover, bool flying)
        {
            var e = new InterceptCandidate { Id = 1, Pos = new XZ(100000, 0), Hvt = HvtKind.Logistics, Value = 118f };
            return HvtPolicy.InterceptPriority(in e, reach, new XZ(0, 0), risk, cover, flying, 150000f, 0.35f);
        }

        [Fact]
        public void InterceptNeedsReachLowRiskAndLittleCover()
        {
            Assert.True(Intercept(100000, 0.1f, 0, false) > 0f);
            Assert.Equal(0f, Intercept(160000, 0.1f, 0, false));
            Assert.Equal(0f, Intercept(100000, 0.4f, 0, false));
            Assert.Equal(0f, Intercept(100000, 0.1f, 3, false));
            Assert.True(Intercept(50000, 0.1f, 0, false) > Intercept(100000, 0.1f, 0, false));
        }

        [Fact]
        public void FlyingInterceptIsKeptWithAMarginButNotIntoSams()
        {
            Assert.True(Intercept(160000, 0.4f, 3, true) > 0f);
            Assert.Equal(0f, Intercept(100000, 0.6f, 0, true));
        }

        [Fact]
        public void FlyingRequestsKeepTheirPlaces()
        {
            var picks = new List<HvtPick>
            {
                new HvtPick { Id = 1, Priority = 200f, CoolingDown = true },
                new HvtPick { Id = 2, Priority = 150f },
                new HvtPick { Id = 3, Priority = 60f, Flying = true },
            };
            HvtPolicy.Rank(picks);
            Assert.Equal(new uint[] { 3, 2, 1 }, picks.ConvertAll(p => p.Id));
        }

        [Fact]
        public void HvtTasksStandBesideObjectivesAndEndWithTheirProducer()
        {
            var hunt = new MissionRequest { Type = MissionType.Intercept, TaskId = HvtPolicy.InterceptPrefix + "5" };
            var escort = new MissionRequest { Type = MissionType.Escort, TaskId = HvtPolicy.EscortPrefix + "5" };
            Assert.Equal(1, RequestQueue.Tier(hunt));
            Assert.Equal(1, RequestQueue.Tier(escort));
            Assert.Equal(2, RequestQueue.Tier(new MissionRequest { Type = MissionType.Intercept }));
            Assert.Equal(FlyingReason.Producer, RequestLife.ReasonOf(hunt.Type, hunt.TaskId));
            Assert.Equal(FlyingReason.Producer, RequestLife.ReasonOf(escort.Type, escort.TaskId));
            Assert.Equal("HVT", DirectorExplain.OriginOf(RequestSource.Director, escort.Type, escort.TaskId));
        }

        [Fact]
        public void DefenceLeavesAHuntedTargetAlone()
        {
            var q = new RequestQueue();
            MissionRequest r = q.Upsert(MissionType.Intercept, 5, HvtPolicy.InterceptPrefix + "5", new XZ(0, 0), 90f, RequestSource.Director, 0.0, out _);
            Assert.False(RequestLife.HvtInterceptFlying(q, 5));
            r.State = RequestState.Flying;
            Assert.True(RequestLife.HvtInterceptFlying(q, 5));
            Assert.Null(RequestLife.FlyingIntercept(q, 5));
        }

        [Fact]
        public void EscortRequestNeedsOneFighter()
        {
            var needs = new List<SlotNeed>();
            PackagePlanner.Needs(MissionType.Escort, CheckVerdict.Accept, 1, false, 0, 1, needs);
            SlotNeed n = Assert.Single(needs);
            Assert.Equal(MissionType.Escort, n.Role);
            Assert.Equal(1, n.MinCount);
        }

        [Fact]
        public void CapLeavesQuicklyForAnHvtInDanger()
        {
            var inp = new ReassignCheckInput
            {
                CurrentRole = MissionType.Cap, CurrentPriority = 90f, NewRole = MissionType.Escort, NewPriority = 100f,
                Now = 10.0, AssignedAt = 0.0, LastReassignedAt = double.NegativeInfinity, DwellSeconds = 25f, PriorityRatio = 1.35f,
            };
            Assert.False(ReassignPolicy.CanPreempt(in inp));
            inp.UrgentHvtEscort = true;
            Assert.True(ReassignPolicy.CanPreempt(in inp));
        }

        [Fact]
        public void TransportHeloIsInterceptedLikeAHeavyAircraft()
        {
            var points = new List<DefendPointInfo> { new DefendPointInfo { Pos = new XZ(0, 0) } };
            var output = new List<InterceptSelection>();
            var e = new InterceptCandidate { Id = 1, Pos = new XZ(50000, 0) };
            InterceptPolicy.Select(new List<InterceptCandidate> { e }, points, 40000f, 50f, 3, output);
            Assert.Empty(output);
            e.Hvt = HvtKind.Logistics;
            InterceptPolicy.Select(new List<InterceptCandidate> { e }, points, 40000f, 50f, 3, output);
            Assert.Single(output);
        }
    }
}

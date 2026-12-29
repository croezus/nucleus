using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Tracker #101: the interceptor takes the target that is close to it.</summary>
    public sealed class InterceptPairingTests
    {
        /// <summary>Vortex #3636 of the ticket: a helicopter 55 km away, a fighter 17 km away, neither close to an airbase.</summary>
        private static ReassignCheckInput Ticket() => new ReassignCheckInput
        {
            CurrentRole = MissionType.Intercept, CurrentIsPlainIntercept = true, CurrentPriority = 80f, CurrentTargetDistance = 55000f,
            NewRole = MissionType.Intercept, NewIsPlainIntercept = true, NewPriority = 70f, NewTargetDistance = 17000f,
            Now = 200.0, AssignedAt = 40.0, DwellSeconds = 25f, PriorityRatio = 1.35f,
        };

        [Fact]
        public void InterceptorOnTheWayTakesAMuchCloserTarget()
        {
            ReassignCheckInput ok = Ticket();
            Assert.True(ReassignPolicy.CanPreempt(in ok));

            void Refused(System.Func<ReassignCheckInput, ReassignCheckInput> change)
            {
                ReassignCheckInput x = change(Ticket());
                Assert.False(ReassignPolicy.CanPreempt(in x));
            }
            Refused(x => { x.CurrentTargetDistance = 38000f; x.NewTargetDistance = 30000f; return x; });
            Refused(x => { x.CurrentTargetDistance = 25000f; x.NewTargetDistance = 5000f; return x; });
            Refused(x => { x.SupportsMissile = true; return x; });
            Refused(x => { x.IsBusyInCombat = true; return x; });
            Refused(x => { x.AssignedAt = 180.0; return x; });
            Refused(x => { x.CurrentIsPlainIntercept = false; return x; });
            Refused(x => { x.NewIsPlainIntercept = false; return x; });
            Refused(x => { x.CurrentIsUrgentIntercept = true; return x; });
            Refused(x => { x.NewPriority = 60f; return x; });
        }

        [Theory]
        [InlineData(90000, 80, 20000, 65, true)]   // the next request is next door
        [InlineData(90000, 80, 20000, 55, false)]  // but matters much less
        [InlineData(90000, 80, 60000, 80, false)]  // not much closer
        [InlineData(25000, 80, 5000, 80, false)]   // the first one is close enough
        public void FreeAircraftGoesToTheCloserOfTwoRequests(double distance, float priority, double otherDistance, float otherPriority, bool other)
        {
            Assert.Equal(other, InterceptPairing.PrefersOther(distance, priority, false, otherDistance, otherPriority, false));
        }

        [Theory]
        [InlineData(true, false, false)]  // a rear intruder is not left for an ordinary enemy
        [InlineData(true, true, true)]    // but for another dangerous one
        [InlineData(false, false, true)]
        [InlineData(false, true, true)]
        public void DangerousTargetYieldsOnlyToADangerousOne(bool critical, bool otherCritical, bool other)
        {
            Assert.Equal(other, InterceptPairing.PrefersOther(60000, 130f, critical, 15000, 125f, otherCritical));
        }

        private static readonly List<DefendPointInfo> Front = new List<DefendPointInfo> { new DefendPointInfo { Pos = new XZ(0, 0) } };

        private static InterceptCandidate Enemy(uint id, double x) => new InterceptCandidate { Id = id, Pos = new XZ(x, 0) };

        [Fact]
        public void ExtraRequestIsTheThreatClosestToAnInterceptor()
        {
            var enemies = new List<InterceptCandidate> { Enemy(1, 30000), Enemy(2, 20000), Enemy(3, 12000), Enemy(4, 90000) };
            var flying = new List<InterceptorOnTask>
            {
                new InterceptorOnTask { Pos = new XZ(0, 5000), TargetDistance = 55000, Priority = 60f },
            };
            Assert.True(InterceptPairing.PickCloser(enemies, Front, 40000f, 50f, flying, id => id == 3, out InterceptSelection s));
            Assert.Equal(2u, s.TargetId); // 3 is taken
            Assert.False(InterceptPairing.PickCloser(enemies, Front, 40000f, 50f, new List<InterceptorOnTask>(), id => false, out _));
        }

        [Fact]
        public void ExtraRequestNeedsAThreatToAnOwnPoint()
        {
            var enemies = new List<InterceptCandidate> { Enemy(4, 90000) };
            var flying = new List<InterceptorOnTask>
            {
                new InterceptorOnTask { Pos = new XZ(88000, 0), TargetDistance = 70000, Priority = 60f },
            };
            Assert.False(InterceptPairing.PickCloser(enemies, Front, 40000f, 50f, flying, id => false, out _));
        }

        [Fact]
        public void DangerousTargetGetsAnExtraRequestOnlyForADangerousEnemy()
        {
            var points = new List<DefendPointInfo>
            {
                new DefendPointInfo { Pos = new XZ(0, 0) },
                new DefendPointInfo { Pos = new XZ(100000, 0), IsRear = true },
            };
            var enemies = new List<InterceptCandidate> { Enemy(1, 10000), Enemy(2, 80000) }; // ordinary, rear intruder
            InterceptorOnTask Free(bool critical) => new InterceptorOnTask { Pos = new XZ(30000, 0), TargetDistance = 90000, Priority = 60f, Critical = critical };

            Assert.True(InterceptPairing.PickCloser(enemies, points, 40000f, 50f, new List<InterceptorOnTask> { Free(false) }, id => false, out InterceptSelection s));
            Assert.Equal(1u, s.TargetId);
            Assert.True(InterceptPairing.PickCloser(enemies, points, 40000f, 50f, new List<InterceptorOnTask> { Free(true) }, id => false, out s));
            Assert.Equal(2u, s.TargetId);
            Assert.False(InterceptPairing.PickCloser(enemies, points, 40000f, 50f, new List<InterceptorOnTask> { Free(true) }, id => id == 2, out _));
        }
    }
}

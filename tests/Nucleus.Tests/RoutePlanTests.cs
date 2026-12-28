using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class RoutePlanTests
    {
        private static RoutePlan Attack()
        {
            var p = new RoutePlan();
            p.Add(new XZ(0, 10000), CheckpointKind.Transit);
            p.Add(new XZ(0, 20000), CheckpointKind.Transit);
            p.Add(new XZ(0, 30000), CheckpointKind.Ip);
            p.Add(new XZ(0, 36000), CheckpointKind.Launch);
            p.Add(new XZ(15000, 25000), CheckpointKind.Egress);
            p.Add(new XZ(15000, 0), CheckpointKind.Home);
            return p;
        }

        [Fact]
        public void Advance_PassesReachedAndAbeamPoints()
        {
            RoutePlan p = Attack();
            Assert.Equal(0, p.Advance(new XZ(0, 0), 3000));
            Assert.Equal(1, p.Advance(new XZ(0, 7500), 3000));
            // 5 km off the second point's side but well along the next leg: passed without turning back.
            Assert.Equal(1, p.Advance(new XZ(4000, 24000), 3000));
            Assert.Equal(CheckpointKind.Ip, p.Current.Kind);
        }

        [Fact]
        public void Advance_StopsAtTheLaunchPointUntilCompleted()
        {
            RoutePlan p = Attack();
            p.Advance(new XZ(0, 10000), 3000);
            p.Advance(new XZ(0, 20000), 3000);
            p.Advance(new XZ(0, 30000), 3000);
            Assert.Equal(CheckpointKind.Launch, p.Current.Kind);
            Assert.Equal(0, p.Advance(new XZ(0, 36000), 3000));
            Assert.True(p.Complete(CheckpointKind.Launch));
            Assert.Equal(CheckpointKind.Egress, p.Current.Kind);
            Assert.False(p.Complete(CheckpointKind.Launch));
        }

        [Fact]
        public void Rejoin_TakesTheNearestPointAheadAndNeverGoesBack()
        {
            RoutePlan p = Attack();
            // Pushed forward past the first two points during a defence, still heading north.
            Assert.Equal(2, p.Rejoin(new XZ(3000, 25000), 0, 1));
            Assert.Equal(CheckpointKind.Ip, p.Current.Kind);
            // Pushed back afterwards: the passed points stay passed.
            Assert.Equal(0, p.Rejoin(new XZ(0, 5000), 0, 1));
            Assert.Equal(CheckpointKind.Ip, p.Current.Kind);
        }

        [Fact]
        public void Rejoin_DoesNotJumpOverAnUnusedLaunchPoint()
        {
            RoutePlan p = Attack();
            p.Rejoin(new XZ(15000, 20000), 0, -1); // next to the way home
            Assert.True(p.Has(CheckpointKind.Launch));
            Assert.True(p.Next <= 3);
        }

        [Fact]
        public void DirectRoute_IsAPlanWithOneCheckpoint()
        {
            var p = new RoutePlan { Direct = true };
            p.Add(new XZ(0, 50000), CheckpointKind.Home);
            Assert.True(p.HasCurrent);
            Assert.Equal(0, p.Advance(new XZ(0, 50000), 3000));
            Assert.Equal(CheckpointKind.Home, p.Current.Kind);
            Assert.Equal(50000.0, p.DistanceLeft(new XZ(0, 0), CheckpointKind.Home), 1);
        }

        [Fact]
        public void Move_FollowsADriftingGoal()
        {
            RoutePlan p = Attack();
            Assert.True(p.Move(CheckpointKind.Launch, new XZ(500, 36500)));
            Assert.Equal(500.0, p[3].Pos.X);
            Assert.False(p.Move(CheckpointKind.Rendezvous, new XZ(0, 0)));
        }
    }
}

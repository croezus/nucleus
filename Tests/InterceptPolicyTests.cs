using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class InterceptPolicyTests
    {
        [Fact]
        public void RearIntruderNotStarvedByFrontlineClutter()
        {
            var defendPoints = new List<DefendPointInfo>
            {
                new DefendPointInfo { Pos = new XZ(0, 0), IsRear = false, IsHvt = true },
                new DefendPointInfo { Pos = new XZ(0, -80000), IsRear = true, IsHvt = true },
            };
            // Two frontline fighters very close to the frontline base, plus one deep-striking bomber approaching the rear base at 52 km.
            var enemies = new List<InterceptCandidate>
            {
                new InterceptCandidate { Id = 1, Pos = new XZ(5000, 0), VelX = -200f, VelZ = 0f },
                new InterceptCandidate { Id = 2, Pos = new XZ(-6000, 0), VelX = 200f, VelZ = 0f },
                new InterceptCandidate { Id = 3, Pos = new XZ(0, -28000), VelX = 0f, VelZ = -250f, IsHeavyOrBomber = true },
            };

            var selected = new List<InterceptSelection>();
            InterceptPolicy.Select(enemies, defendPoints, 40000f, 50f, maxIntercepts: 2, selected);

            Assert.Equal(2, selected.Count);
            Assert.Contains(selected, s => s.TargetId == 3 && s.IsRearIntruder);
            InterceptSelection rear = selected.Find(s => s.TargetId == 3);
            Assert.True(rear.BasePriority >= 130f, $"Expected urgent rear priority >= 130, got {rear.BasePriority}");
        }

        [Fact]
        public void ClosingRearHeavyOutscoresColdFrontlineFighter()
        {
            var defendPoints = new List<DefendPointInfo>
            {
                new DefendPointInfo { Pos = new XZ(0, 0), IsRear = false, IsHvt = false },
                new DefendPointInfo { Pos = new XZ(0, -70000), IsRear = true, IsHvt = true },
            };
            var enemies = new List<InterceptCandidate>
            {
                // Frontline fighter flying cold away from frontline point at 25 km
                new InterceptCandidate { Id = 10, Pos = new XZ(25000, 0), VelX = 250f, VelZ = 0f },
                // Rear Mercator / bomber closing on rear HVT at 35 km
                new InterceptCandidate { Id = 20, Pos = new XZ(35000, -70000), VelX = -200f, VelZ = 0f, IsHeavyOrBomber = true, IsAwacs = true },
            };

            var selected = new List<InterceptSelection>();
            InterceptPolicy.Select(enemies, defendPoints, 40000f, 50f, maxIntercepts: 2, selected);

            Assert.Equal(2, selected.Count);
            Assert.Equal(20u, selected[0].TargetId);
            Assert.True(selected[0].BasePriority > selected[1].BasePriority + 60f);
        }

        [Fact]
        public void ColdEnemyBeyondStandardRadiusIsIgnoredEvenNearRear()
        {
            var defendPoints = new List<DefendPointInfo>
            {
                new DefendPointInfo { Pos = new XZ(0, -70000), IsRear = true, IsHvt = true },
            };
            var enemies = new List<InterceptCandidate>
            {
                // Fighter at 55 km flying away from rear HVT (not closing, not heavy/AWACS)
                new InterceptCandidate { Id = 30, Pos = new XZ(55000, -70000), VelX = 250f, VelZ = 0f },
            };

            var selected = new List<InterceptSelection>();
            InterceptPolicy.Select(enemies, defendPoints, 40000f, 50f, maxIntercepts: 3, selected);

            Assert.Empty(selected);
        }

        [Fact]
        public void ReassignPolicyDivertsCapToUrgentRearInterceptAfterShortDwell()
        {
            var inp = new ReassignCheckInput
            {
                CurrentRole = MissionType.Cap,
                CurrentIsStanding = false,
                CurrentPriority = 110f,
                NewRole = MissionType.Intercept,
                NewPriority = 140f,
                NewIsStanding = false,
                InsideCapRing = false,
                UrgentRearIntercept = true,
                Now = 100.0,
                AssignedAt = 90.0,
                LastReassignedAt = 0.0,
                DwellSeconds = 25f,
                PriorityRatio = 1.35f,
            };

            Assert.True(ReassignPolicy.CanPreempt(in inp));

            // Still respects the 8 s anti-thrash dwell
            inp.AssignedAt = 95.0;
            Assert.False(ReassignPolicy.CanPreempt(in inp));

            // Without UrgentRearIntercept, 140 < 110 * 1.35 + 15 (163.5) would be rejected
            inp.AssignedAt = 50.0;
            inp.UrgentRearIntercept = false;
            Assert.False(ReassignPolicy.CanPreempt(in inp));
        }

        [Fact]
        public void FighterCloseToFrontAirbaseOutscoresFarMercator()
        {
            var defendPoints = new List<DefendPointInfo>
            {
                new DefendPointInfo { Pos = new XZ(0, 0), IsRear = false, IsHvt = true },
            };
            var enemies = new List<InterceptCandidate>
            {
                new InterceptCandidate { Id = 1, Pos = new XZ(50000, 0), VelX = -150f, IsHeavyOrBomber = true },
                new InterceptCandidate { Id = 2, Pos = new XZ(0, 10000), VelX = 250f },
            };

            var selected = new List<InterceptSelection>();
            InterceptPolicy.Select(enemies, defendPoints, 40000f, 50f, maxIntercepts: 1, selected);

            Assert.Equal(2u, Assert.Single(selected).TargetId);
            Assert.True(selected[0].IsUrgent);

            InterceptPolicy.Select(enemies, defendPoints, 40000f, 50f, maxIntercepts: 3, selected);
            Assert.False(selected.Find(s => s.TargetId == 1).IsUrgent);
        }

        [Fact]
        public void RearPointGetsOnlyItsOwnBonus()
        {
            var enemies = new List<InterceptCandidate> { new InterceptCandidate { Id = 1, Pos = new XZ(0, 0) } };
            var rear = new List<DefendPointInfo> { new DefendPointInfo { Pos = new XZ(0, 0), IsRear = true, IsHvt = true } };
            var selected = new List<InterceptSelection>();
            InterceptPolicy.Select(enemies, rear, 40000f, 50f, maxIntercepts: 1, selected);

            float expected = 50f + ProximityUrgency.InterceptBonus(0, InterceptPolicy.MinRearInterceptRadius) + InterceptPolicy.RearMaxBonus + 10f;
            Assert.Equal(expected, selected[0].BasePriority, 2);
            Assert.True(selected[0].IsUrgent);
        }

        [Fact]
        public void OffMapHeavyOrMercatorBeyond40KmFrontlineRadiusStillSelected()
        {
            var defendPoints = new List<DefendPointInfo>
            {
                new DefendPointInfo { Pos = new XZ(60000, 0), IsRear = false, IsHvt = true },
            };
            var enemies = new List<InterceptCandidate>
            {
                // Ordinary fighter at 50 km off the eastern flank: outside 40 km frontline radius -> ignored
                new InterceptCandidate { Id = 41, Pos = new XZ(110000, 0), VelX = 0f, VelZ = 150f },
                // Off-map heavy / radar-off Mercator at 50 km off the eastern flank -> selected within 55 km heavy frontline radius
                new InterceptCandidate { Id = 42, Pos = new XZ(110000, 0), VelX = 0f, VelZ = 150f, IsHeavyOrBomber = true },
            };

            var selected = new List<InterceptSelection>();
            InterceptPolicy.Select(enemies, defendPoints, 40000f, 50f, maxIntercepts: 3, selected);

            Assert.Single(selected);
            Assert.Equal(42u, selected[0].TargetId);
        }
    }
}

using Nucleus.Pure.Airfield;
using Xunit;

namespace Nucleus.Tests
{
    public class RunwayFormationTests
    {
        [Fact]
        public void ComputeLanes_FightersOnStandardRunwayFitTwoLanes()
        {
            // 45 m runway, FS-20 / FS-12 radius ~8 m (16 m span), 5 m clearance, 2.5 m edge margin -> 2 lanes
            int lanes = RunwayFormation.ComputeLanes(45f, 8f, 5f, 2.5f, 4, allowFormation: true);
            Assert.Equal(2, lanes);
        }

        [Fact]
        public void ComputeLanes_HeavyBomberStaysSingleLane()
        {
            // 45 m runway, SFB-81 Darkreach radius ~22 m (44 m span) -> 1 lane only
            int lanes = RunwayFormation.ComputeLanes(45f, 22f, 5f, 2.5f, 4, allowFormation: true);
            Assert.Equal(1, lanes);
        }

        [Fact]
        public void ComputeLanes_WideRunwaySmallPlanesFitThree()
        {
            // 65 m runway, small jet radius 7 m (14 m span), 5 m clearance, 2.5 m margin -> usable 60, (60+5)/(14+5) = 3
            int lanes = RunwayFormation.ComputeLanes(65f, 7f, 5f, 2.5f, 4, allowFormation: true);
            Assert.Equal(3, lanes);
        }

        [Fact]
        public void ComputeLanes_CarrierOrDisabledReturnsOne()
        {
            Assert.Equal(1, RunwayFormation.ComputeLanes(60f, 8f, 5f, 2.5f, 4, allowFormation: false));
        }

        [Fact]
        public void Layout_TwoLanesAreSymmetricInsideRunwayEdges()
        {
            const float width = 45f;
            const float radius = 8f;
            const float clearance = 5f;
            const float margin = 2.5f;
            FormationSlot lead = RunwayFormation.Layout(0, 2, width, radius, clearance, margin, 2.0f);
            FormationSlot wing = RunwayFormation.Layout(1, 2, width, radius, clearance, margin, 2.0f);
            FormationSlot third = RunwayFormation.Layout(2, 2, width, radius, clearance, margin, 2.0f);

            Assert.Equal(-wing.LateralOffset, lead.LateralOffset, 3);
            Assert.True(wing.LateralOffset - lead.LateralOffset >= 2f * radius + clearance - 0.01f);
            Assert.True(System.Math.Abs(lead.LateralOffset) + radius + margin <= width * 0.5f + 0.01f);
            Assert.Equal(0f, lead.DelaySeconds);
            Assert.Equal(2.0f, wing.DelaySeconds, 3);
            Assert.Equal(4.0f, third.DelaySeconds, 3);
            Assert.Equal(lead.LateralOffset, third.LateralOffset, 3);
            Assert.True(third.StaggerMeters > wing.StaggerMeters);
        }

        [Fact]
        public void Layout_SingleLaneHasZeroOffset()
        {
            FormationSlot slot = RunwayFormation.Layout(0, 1, 30f, 12f, 5f, 2.5f, 2.0f);
            Assert.Equal(0f, slot.LateralOffset);
            Assert.Equal(1, slot.Lanes);
        }
    }
}

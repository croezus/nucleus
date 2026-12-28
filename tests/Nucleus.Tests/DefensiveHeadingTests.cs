using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    public class DefensiveHeadingTests
    {
        private static readonly Vec3 North = new Vec3(0f, 0f, 1f);

        /// <summary>The angle chosen with one risk for headings to the right and one for headings to the left.</summary>
        private static float Pick(DefenceTurn turn, float rightRisk, float leftRisk, Vec3 vel, float tti, float held = float.NaN, Vec3 route = default)
        {
            var angles = new float[DefensiveHeading.MaxCandidates];
            var risks = new float[DefensiveHeading.MaxCandidates];
            int n = DefensiveHeading.Angles(turn, 50f, angles);
            for (int i = 0; i < n; i++)
            {
                risks[i] = angles[i] > 0f ? rightRisk : leftRisk;
            }
            return angles[DefensiveHeading.Choose(turn, angles, risks, n, North, vel, route, tti, held)];
        }

        [Theory]
        [InlineData(3f)]
        [InlineData(12f)]
        [InlineData(float.PositiveInfinity)]
        public void OfTwoEqualBeamsTheSaferOneIsTaken(float tti)
        {
            Assert.Equal(-90f, Pick(DefenceTurn.Beam, 0.6f, 0f, North * 250f, tti));
            Assert.Equal(90f, Pick(DefenceTurn.Beam, 0f, 0.6f, North * 250f, tti));
        }

        [Fact]
        public void CloseMissileOutweighsTheMap()
        {
            var right = new Vec3(250f, 0f, 0f); // already on the right beam, which is dangerous
            Assert.Equal(90f, Pick(DefenceTurn.Beam, 1f, 0f, right, 4f));
            Assert.Equal(-90f, Pick(DefenceTurn.Beam, 1f, 0f, right, 30f));
        }

        [Fact]
        public void HeldSideIsKeptOnASmallDifference()
        {
            Assert.Equal(90f, Pick(DefenceTurn.Beam, 0.05f, 0f, North * 250f, 30f, held: 90f));
            Assert.Equal(-90f, Pick(DefenceTurn.Beam, 0.05f, 0f, North * 250f, 30f));
        }

        [Fact]
        public void RouteBreaksTiesButNotRisk()
        {
            var west = new Vec3(-1000f, 0f, 0f);
            Assert.Equal(-50f, Pick(DefenceTurn.Crank, 0f, 0f, North * 250f, float.PositiveInfinity, route: west));
            Assert.Equal(50f, Pick(DefenceTurn.Crank, 0f, 0.3f, North * 250f, float.PositiveInfinity, route: west));
        }

        [Fact]
        public void DragAndEscapeStayStraightWithoutRisk()
        {
            Assert.Equal(180f, Pick(DefenceTurn.Drag, 0f, 0f, North * -250f, float.NaN));
            Assert.Equal(0f, Pick(DefenceTurn.Escape, 0f, 0f, North * 250f, float.NaN));
        }

        [Fact]
        public void MapWeightGrowsWithTimeToImpact()
        {
            Assert.Equal(DefensiveHeading.TieWeight, DefensiveHeading.MapWeight(2f));
            Assert.InRange(DefensiveHeading.MapWeight(13f), 0.4f, 0.6f);
            Assert.Equal(1f, DefensiveHeading.MapWeight(float.PositiveInfinity));
            Assert.Equal(1f, DefensiveHeading.MapWeight(float.NaN));
        }
    }
}

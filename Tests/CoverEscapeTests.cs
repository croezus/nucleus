using Nucleus.Pure.Brain;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class CoverEscapeTests
    {
        [Fact]
        public void Break_OnlyWhenHot_NeverDefensive()
        {
            Assert.False(CoverEscape.ShouldBreak(BfmBranch.Neutral, false, true, false, false));
            Assert.True(CoverEscape.ShouldBreak(BfmBranch.Neutral, false, true, false, true));
            Assert.False(CoverEscape.ShouldBreak(BfmBranch.Neutral, false, false, true, true)); // he can point at us first
            Assert.True(CoverEscape.ShouldBreak(BfmBranch.OffensiveClose, false, false, true, false)); // offensive: he cannot
            Assert.False(CoverEscape.ShouldBreak(BfmBranch.Defensive, false, true, true, true));
            Assert.False(CoverEscape.ShouldBreak(BfmBranch.SlowScissors, false, true, true, true));
            Assert.False(CoverEscape.ShouldBreak(BfmBranch.OffensiveFar, true, true, true, true)); // defending a missile
        }

        [Fact]
        public void Best_LowestRisk_TiesAwayFromBandit()
        {
            // risk falls to the east (index 2)
            var r = new[] { 0.5f, 0.3f, 0.1f, 0.3f, 0.5f, 0.6f, 0.7f, 0.6f };
            Assert.Equal(2, CoverEscape.Best(r, 0f, 0f, 0.02f));
            // two equal ways out (east 2, west 6); the bandit is east of us, so away = west
            var t = new[] { 0.5f, 0.3f, 0.1f, 0.3f, 0.5f, 0.3f, 0.1f, 0.3f };
            Assert.Equal(6, CoverEscape.Best(t, -1f, 0f, 0.02f));
            CoverEscape.Direction(2, out float x, out float z);
            Assert.Equal(1f, x, 3);
            Assert.Equal(0f, z, 3);
        }

        [Fact]
        public void Clear_ByFractionOfAlr()
        {
            Assert.True(CoverEscape.Clear(0.09f, 0.2f, 0.5f));
            Assert.False(CoverEscape.Clear(0.11f, 0.2f, 0.5f));
        }

        [Theory]
        [InlineData(0.88f, true, 0.5f)] // IC1: one radar SAM (0.65 at most) stops an interceptor
        [InlineData(0.3f, true, 0.3f)] // a careful one stays careful
        [InlineData(0.65f, false, 0.65f)] // escort, CAP, strike: their own ALR
        public void AnInterceptorHasALowerLimitForAirDefence(float alr, bool intercepts, float limit)
        {
            Assert.Equal(limit, CoverEscape.Limit(alr, intercepts, 0.5f));
        }

        [Theory]
        [InlineData(3185f, 44f, false, false)] // IC2: Ifrit #2143 behind an unarmed Mercator, 1.2 s before the SAM fired
        [InlineData(3185f, 44f, true, true)] // V35: an armed one with his nose on us
        [InlineData(3185f, 90f, true, false)]
        [InlineData(5100f, 10f, true, false)]
        public void OnlyAnArmedBanditHoldsUsInTheCover(float range, float hisAta, bool armed, bool held)
        {
            Assert.Equal(held, CoverEscape.HeldByCloseFight(range, hisAta, armed));
        }

        [Theory]
        [InlineData(30f, 0.9f, 0.9f, false)] // V35: still inside, whatever the bandit does
        [InlineData(30f, 0.1f, 0.9f, false)] // out, but flying back in
        [InlineData(30f, 0.45f, 0.1f, false)] // at the edge: hysteresis
        [InlineData(1f, 0.1f, 0.1f, false)] // left early, still in clear air: turn away first
        [InlineData(7f, 0.1f, 0.1f, true)]
        [InlineData(60f, 0.9f, 0.9f, true)] // never longer than a minute
        public void TheWayOutEndsOutsideTheCover(float seconds, float riskHere, float riskAhead, bool done)
        {
            Assert.Equal(done, CoverEscape.Done(seconds, riskHere, riskAhead, 0.5f));
        }

        [Theory]
        [InlineData(false, false, 10f, 150f, true)] // chasing him into the cover
        [InlineData(false, false, 10f, 40f, false)] // he points at us
        [InlineData(false, false, 120f, 150f, false)] // we do not follow him
        [InlineData(true, false, 90f, 20f, true)] // BVR: nothing in the air
        [InlineData(true, true, 10f, 150f, false)] // our missile needs the radar
        public void OnlyAChaseOrAFarFightIsLeftBeforeTheCover(bool bvr, bool supporting, float ownAta, float hisAta, bool leaves)
        {
            Assert.Equal(leaves, CoverEscape.LeavesEarly(bvr, supporting, ownAta, hisAta));
        }
    }
}

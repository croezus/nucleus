using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>V36: a new merge after the pass, and vertical moves by the room and the speed over the target.</summary>
    public class WvrLimitsTests
    {
        [Theory]
        [InlineData(false, true, -300f, false)] // the first move still runs
        [InlineData(false, false, 400f, false)] // the same pass
        [InlineData(false, false, -50f, true)] // they fly apart
        [InlineData(true, false, 400f, true)] // stays ready for the next pass
        public void ANewMergeNeedsTheLastPassToBeOver(bool was, bool merging, float closure, bool rearmed)
        {
            Assert.Equal(rearmed, Bfm.MergeRearmed(was, merging, closure));
        }

        private static BfmSituation Fight(float own, float his, float closure, float radarAlt, bool low = false) => new BfmSituation
        {
            Corner = 180f, OwnSpeed = own, HisSpeed = his, Closure = closure, RadarAlt = radarAlt, LowForPull = low, TurnRadius = 600f,
            Range = 900f, Ata = 60f, HisAta = 100f,
        };

        [Theory]
        [InlineData(600f, false, true)]
        [InlineData(350f, false, false)]
        [InlineData(600f, true, false)] // already diving with no room left
        [InlineData(2000f, false, true)]
        public void TheRoomDecidesAboutTheLowYoYo(float radarAlt, bool low, bool down)
        {
            BfmSituation s = Fight(120f, 200f, 10f, radarAlt, low);
            Assert.Equal(down, Bfm.YoYoOffset(BfmBranch.OffensiveClose, in s) < 0f);
        }

        [Theory]
        [InlineData(230f, 180f, true)]
        [InlineData(230f, 260f, false)] // fast, but he is faster: height would only lose him
        public void TheHighYoYoNeedsSpeedOverTheTarget(float own, float his, bool up)
        {
            BfmSituation s = Fight(own, his, 40f, 2000f);
            Assert.Equal(up, Bfm.YoYoOffset(BfmBranch.OffensiveClose, in s) > 0f);
        }
    }
}

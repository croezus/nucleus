using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    public class BdaBookTests
    {
        [Fact]
        public void Hold_BlocksUntilItExpires()
        {
            var book = new BdaBook();
            book.Hold(7, 18f);
            Assert.True(book.IsHeld(7, 10f));
            Assert.True(book.IsHeld(7, 17.9f));
            Assert.False(book.IsHeld(7, 18f));
            Assert.False(book.IsHeld(8, 10f));
        }

        [Fact]
        public void Hold_ExtendsNeverShortens()
        {
            var book = new BdaBook();
            book.Hold(7, 18f);
            book.Hold(7, 12f);
            Assert.Equal(18f, book.HeldUntil(7));
            book.Hold(7, 25f);
            Assert.Equal(25f, book.HeldUntil(7));
        }

        [Fact]
        public void Release_And_Clear()
        {
            var book = new BdaBook();
            book.Hold(7, 18f);
            book.Hold(9, 18f);
            book.Release(7);
            Assert.False(book.IsHeld(7, 10f));
            Assert.True(book.IsHeld(9, 10f));
            book.Clear();
            Assert.False(book.IsHeld(9, 10f));
        }

        [Fact]
        public void ZeroId_IsIgnored()
        {
            var book = new BdaBook();
            book.Hold(0, 100f);
            Assert.False(book.IsHeld(0, 1f));
        }

        [Fact]
        public void FullBook_ReplacesTheEarliestExpiry()
        {
            var book = new BdaBook();
            for (uint i = 1; i <= BdaBook.Slots; i++)
            {
                book.Hold(i, 100f + i);
            }
            book.Hold(99, 200f);
            Assert.False(book.IsHeld(1, 50f)); // the earliest (101) was replaced
            Assert.True(book.IsHeld(2, 50f));
            Assert.True(book.IsHeld(99, 50f));
        }

        [Fact]
        public void Books_AreIndependentPerShooter()
        {
            var a = new BdaBook();
            var b = new BdaBook();
            a.Hold(7, 18f);
            Assert.False(b.IsHeld(7, 10f));
        }
    }

    public class BdaRulesTests
    {
        [Theory]
        [InlineData(5f, 40f, true)]
        [InlineData(40f, 40f, true)]
        [InlineData(41f, 40f, false)]
        [InlineData(float.NaN, 40f, false)]
        public void StartsHold_ByMissDistance(float miss, float radius, bool expected)
        {
            Assert.Equal(expected, BdaRules.StartsHold(miss, radius));
        }

        [Theory]
        [InlineData(true, 0f, 0.12f, 0f, true)]
        [InlineData(true, 0.219f, 0.12f, 60f, true)]    // ejected: out for good
        [InlineData(false, 0.1f, 0.12f, 0f, false)]
        [InlineData(false, 0.219f, 0.12f, 0f, true)]
        [InlineData(false, 0.219f, 0.12f, 3f, true)]    // an AI pilot may still eject
        [InlineData(false, 0.219f, 0.12f, 7f, false)]   // tracker #69: it still flies
        [InlineData(false, 0.6f, 0.12f, 60f, true)]     // a wreck
        [InlineData(false, 0.6f, 0f, 0f, false)]        // limit 0: only ejection
        public void IsOut_EjectedWreckOrJustBroken(bool ejected, float detached, float limit, float brokenSeconds, bool expected)
        {
            Assert.Equal(expected, BdaRules.IsOut(ejected, detached, limit, brokenSeconds, 6f, 0.5f));
        }

        [Fact]
        public void Judge_OutBeatsHold()
        {
            Assert.Equal(BdaVerdict.Out, BdaRules.Judge(true, true));
            Assert.Equal(BdaVerdict.Hold, BdaRules.Judge(false, true));
            Assert.Equal(BdaVerdict.Clear, BdaRules.Judge(false, false));
        }
    }
}

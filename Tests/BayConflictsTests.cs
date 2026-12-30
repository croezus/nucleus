using Nucleus.Pure.Director;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>SV7 (tracker #170): a combined bay may not take the place of two bays that are worth more together, whatever the order of the sets.</summary>
    public sealed class BayConflictsTests
    {
        private static bool[,] Conflicts(int n, params (int A, int B)[] pairs)
        {
            var c = new bool[n, n];
            foreach ((int a, int b) in pairs)
            {
                c[a, b] = c[b, a] = true;
            }
            return c;
        }

        [Fact]
        public void TheOrderOfTheSetsDoesNotMatter()
        {
            // combined, forward, rear, pylons: the order of the Darkreach; forward, rear, combined, pylons: that of the Alkyon
            Assert.Equal(new[] { true, false, false, false },
                BayConflicts.LeaveEmpty(new[] { 20f, 16f, 16f, 15f }, Conflicts(4, (0, 1), (0, 2))));
            Assert.Equal(new[] { false, false, true, false },
                BayConflicts.LeaveEmpty(new[] { 16f, 16f, 20f, 15f }, Conflicts(4, (2, 0), (2, 1))));
        }

        [Fact]
        public void OneStrongBayBeatsTwoWeakOnes()
        {
            Assert.Equal(new[] { false, true, true },
                BayConflicts.LeaveEmpty(new[] { 40f, 16f, 16f }, Conflicts(3, (0, 1), (0, 2))));
        }

        [Fact]
        public void WithoutConflictsOrWeaponsNothingIsLeftEmpty()
        {
            Assert.Equal(new bool[3], BayConflicts.LeaveEmpty(new[] { 5f, 0f, 7f }, Conflicts(3)));
            Assert.Equal(new bool[3], BayConflicts.LeaveEmpty(new float[3], Conflicts(3, (0, 1), (0, 2))));
        }

        [Fact]
        public void ATieKeepsTheFirstSet()
        {
            Assert.Equal(new[] { false, true }, BayConflicts.LeaveEmpty(new[] { 10f, 10f }, Conflicts(2, (0, 1))));
        }

        [Fact]
        public void TheBestTotalRespectsConflicts()
        {
            // missiles per set: 8 in the combined bay, 8 + 8 in the two it blocks, 8 on the pylons
            Assert.Equal(24f, BayConflicts.BestTotal(new[] { 8f, 8f, 8f, 8f }, Conflicts(4, (0, 1), (0, 2))));
        }
    }
}

using System;
using Nucleus.Pure.Diagnostics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Frame monitor and stage names behind <c>perf</c>, <c>perf_frame</c> and <c>slow_frame</c>.</summary>
    public class PerfTests
    {
        private static double Feed(FrameMonitor m, int frames, double ms, double now = 0.0)
        {
            for (int i = 0; i < frames; i++)
            {
                now += ms * 0.001;
                Assert.False(m.Add(ms, 0.5, now, out _));
            }
            return now;
        }

        [Fact]
        public void EveryStageHasItsSubsystemAndName()
        {
            for (int i = 0; i < PerfStages.Count; i++)
            {
                string name = PerfStages.Name((PerfStage)i);
                Assert.StartsWith(Subsystems.Name(PerfStages.Parent((PerfStage)i)) + ".", name);
            }
            Assert.Equal("Brain.cover", PerfStages.Name(PerfStage.BrainCover));
            Assert.Equal("Patches.filterInputs", PerfStages.Name(PerfStage.PatchesFilterInputs));
        }

        [Fact]
        public void SlowFrameNeedsBothTheRatioAndTheExtraTime()
        {
            var m = new FrameMonitor();
            double now = Feed(m, 100, 18.0);
            Assert.Equal(18.0, m.Median);
            Assert.False(m.Add(25.9, 0.5, now += 1, out _)); // 1.44 medians
            Assert.True(m.Add(28.0, 0.5, now += 1, out _));

            var fast = new FrameMonitor();
            now = Feed(fast, 100, 5.0);
            Assert.False(fast.Add(12.0, 0.5, now += 1, out _)); // 2.4 medians, but only 7 ms more
            Assert.True(fast.Add(13.5, 0.5, now += 1, out _));
        }

        [Fact]
        public void ExpensiveModFrameIsReportedBeforeTheMedianIsKnown()
        {
            var m = new FrameMonitor();
            Assert.False(m.Add(500.0, 1.0, 1.0, out _)); // loading: nothing to compare with
            Assert.True(m.Add(20.0, 4.1, 2.0, out _));
        }

        [Fact]
        public void ReportsAreRationedAndTheRestCounted()
        {
            var m = new FrameMonitor();
            double now = Feed(m, 64, 18.0);
            Assert.True(m.Add(60.0, 0.5, now, out int skipped));
            Assert.Equal(0, skipped);
            Assert.False(m.Add(60.0, 0.5, now + 0.1, out _));
            Assert.False(m.Add(60.0, 0.5, now + 0.2, out _));
            Assert.True(m.Add(60.0, 0.5, now + 0.6, out skipped));
            Assert.Equal(2, skipped);
        }

        [Fact]
        public void WindowPercentiles()
        {
            var m = new FrameMonitor();
            for (int i = 0; i < 1000; i++)
            {
                m.Add(i < 985 ? 10.0 : 50.0, 0.1, i, out _);
            }
            Assert.InRange(m.WindowPercentile(0.5), 9.9, 10.2);
            Assert.InRange(m.WindowPercentile(0.99), 49.9, 50.0);
            Assert.Equal(50.0, m.WindowMax);
            m.ResetWindow();
            Assert.True(double.IsNaN(m.WindowPercentile(0.5)));
            m.Add(900.0, 0.1, 5000, out _); // beyond the histogram
            Assert.Equal(900.0, m.WindowPercentile(0.99));
        }
    }
}

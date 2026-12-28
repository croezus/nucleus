using System;
using System.Collections.Generic;
using Nucleus.Pure.Diagnostics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Director and logistics ticks spread over frames.</summary>
    public class StagedWorkTests
    {
        private long _now;
        private readonly List<int> _done = new List<int>();

        private IEnumerator<PerfStage> Job(params int[] costs)
        {
            for (int i = 0; i < costs.Length; i++)
            {
                if (i > 0) yield return i % 2 == 0 ? PerfStage.DirectorPlan : PerfStage.DirectorSead;
                _now += costs[i];
                _done.Add(i);
            }
        }

        private int Frame(StagedWork w, long limit)
        {
            w.BeginFrame(limit);
            int steps = 0;
            while (w.MayStep)
            {
                steps++;
                if (w.Step()) break;
            }
            return steps;
        }

        [Fact]
        public void AJobRunsInOrderAndWithinTheBudget()
        {
            var w = new StagedWork(() => _now);
            w.Start(Job(10, 10, 10, 10, 10, 10, 10, 10), PerfStage.DirectorKnowledge);
            int frames = 0;
            while (w.Running)
            {
                long before = _now;
                Frame(w, 35);
                Assert.InRange(_now - before, 1, 40); // a stage of unknown cost may go over once
                frames++;
            }
            Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, _done);
            Assert.InRange(frames, 2, 4);
            Assert.Equal(80, w.JobCost);
        }

        [Fact]
        public void AnExpensiveStepWaitsForAFreshFrameButIsNeverStuck()
        {
            var w = new StagedWork(() => _now);
            w.Start(Job(1, 100, 1, 100), PerfStage.DirectorKnowledge);
            Assert.Equal(4, Frame(w, 1000));
            _done.Clear();
            w.Start(Job(1, 100, 1, 100), PerfStage.DirectorKnowledge);
            Assert.Equal(1, Frame(w, 50)); // the next one is known to take 100
            Assert.Equal(1, Frame(w, 50)); // alone in its frame, although over the limit
            Assert.Equal(1, Frame(w, 50));
            Assert.Equal(1, Frame(w, 50));
            Assert.False(w.Running);
        }

        [Fact]
        public void AFailedJobIsDroppedAndTheNextOneRuns()
        {
            var w = new StagedWork(() => _now);
            w.Start(Broken(), PerfStage.DirectorKnowledge);
            w.BeginFrame(100);
            Assert.False(w.Step());
            Assert.Throws<InvalidOperationException>(() => w.Step());
            Assert.False(w.Running);
            w.Start(Job(1, 1), PerfStage.DirectorKnowledge);
            Frame(w, 100);
            Assert.False(w.Running);
        }

        private static IEnumerator<PerfStage> Broken()
        {
            yield return PerfStage.DirectorPlan;
            throw new InvalidOperationException();
        }

        [Fact]
        public void AJobCanBeCancelledBetweenAndInsideSteps()
        {
            var w = new StagedWork(() => _now);
            w.Start(Job(1, 1, 1), PerfStage.DirectorKnowledge);
            w.BeginFrame(100);
            w.Step();
            w.Cancel();
            Assert.False(w.MayStep);
            w.Start(CancelsItself(w), PerfStage.DirectorKnowledge);
            w.Step();
            Assert.False(w.Running);
        }

        private static IEnumerator<PerfStage> CancelsItself(StagedWork w)
        {
            w.Cancel();
            yield return PerfStage.DirectorPlan;
        }
    }
}

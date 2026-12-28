using Nucleus.Pure.Assist;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    public class SpoofTrackerTests
    {
        [Fact]
        public void Needed_FollowsSkillWithFloor()
        {
            Assert.Equal(6f, SpoofTracker.Needed(0f, 1.5f), 3);
            Assert.Equal(3f, SpoofTracker.Needed(1f, 1.5f), 3);
            Assert.Equal(2f, SpoofTracker.Needed(2f, 1.5f), 3);
            Assert.Equal(2.5f, SpoofTracker.Needed(2f, 2.5f), 3);
        }

        [Fact]
        public void OpeningTime_GrowsWhileOpening_ResetsWhenClosing()
        {
            var t = new SpoofTracker();
            t.BeginTick();
            Assert.Equal(0d, t.Sample(1, 5000f, 0d));
            t.EndTick();
            t.BeginTick();
            Assert.Equal(0d, t.Sample(1, 4000f, 1d)); // closing
            t.EndTick();
            t.BeginTick();
            Assert.Equal(0d, t.Sample(1, 4100f, 2d)); // opening starts now
            t.EndTick();
            t.BeginTick();
            Assert.Equal(3d, t.Sample(1, 4600f, 5d), 3);
            t.EndTick();
            t.BeginTick();
            Assert.Equal(0d, t.Sample(1, 4500f, 6d)); // closing again resets
            t.EndTick();
        }

        [Fact]
        public void UnsampledMissilesAreForgotten()
        {
            var t = new SpoofTracker();
            t.BeginTick();
            t.Sample(1, 100f, 0d);
            t.Sample(2, 100f, 0d);
            t.EndTick();
            Assert.Equal(2, t.Count);
            t.BeginTick();
            t.Sample(2, 200f, 1d);
            t.EndTick();
            Assert.Equal(1, t.Count);
        }
    }
}

namespace Nucleus.Tests
{
    public class NotchDefenceTests
    {
        [Fact]
        public void BeamError_ShrinksWithSkill()
        {
            Assert.Equal(-15f, Nucleus.Pure.Brain.DefeatPlanner.BeamErrorDeg(0f, 0.0), 3);
            Assert.Equal(3.5f, Nucleus.Pure.Brain.DefeatPlanner.BeamErrorDeg(1f, 1.0), 3);
            Assert.Equal(1.2f, Nucleus.Pure.Brain.DefeatPlanner.BeamErrorDeg(2f, 1.0), 3);
            Assert.Equal(0f, Nucleus.Pure.Brain.DefeatPlanner.BeamErrorDeg(1f, 0.5), 3);
        }

        [Fact]
        public void BeamError_NormalSkillFitsInsideDopplerNotch()
        {
            float maxErrDeg = Nucleus.Pure.Brain.DefeatPlanner.BeamErrorDeg(1f, 1.0);
            float radialAt300Mps = 300f * (float)System.Math.Sin(maxErrDeg * System.Math.PI / 180.0);
            Assert.True(radialAt300Mps < 30f, $"Expected radial speed {radialAt300Mps:F1} m/s < 30 m/s notch speed.");
        }
    }
}

namespace Nucleus.Tests
{
    public class LauncherLockTests
    {
        [Fact]
        public void Sarh_HoldsAllFlight_Arh_OnlyPassive_Ir_Never()
        {
            Assert.True(Nucleus.Pure.Brain.LauncherLock.Holds("SARH", 1));
            Assert.True(Nucleus.Pure.Brain.LauncherLock.Holds("SARH", 3));
            Assert.True(Nucleus.Pure.Brain.LauncherLock.Holds("ARH", 3));
            Assert.False(Nucleus.Pure.Brain.LauncherLock.Holds("ARH", 1));
            Assert.False(Nucleus.Pure.Brain.LauncherLock.Holds("ARH", 2));
            Assert.False(Nucleus.Pure.Brain.LauncherLock.Holds("IR", 3));
            Assert.False(Nucleus.Pure.Brain.LauncherLock.Holds(null, 3));
        }
    }
}

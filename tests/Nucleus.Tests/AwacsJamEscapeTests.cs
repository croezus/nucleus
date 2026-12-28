using System;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class AwacsJamEscapeTests
    {
        private const float Range = 50000f;
        private const float Orbit = 6000f;
        private const float Depth = 15000f;
        private const float MaxShift = 25000f;
        private static readonly XZ Jammer = new XZ(0, 0);
        private static readonly Func<XZ, float> Quiet = p => 0f;

        private static bool Find(XZ orbit, Func<XZ, float> risk, out XZ point, double map = 0, XZ? previous = null)
            => AwacsJamEscape.TryFind(orbit, Jammer, Range, Orbit, MaxShift, 0.08f, risk, map, map, previous.HasValue, previous ?? default, out point);

        [Fact]
        public void NearTheEdgeItLeavesDeepInsideItStays()
        {
            Assert.True(AwacsJamEscape.CanGetOut(45000, Range, Depth, moving: false));
            Assert.False(AwacsJamEscape.CanGetOut(25000, Range, Depth, moving: false));
            // On its way out a little more depth does not turn it back.
            Assert.False(AwacsJamEscape.CanGetOut(33000, Range, Depth, moving: false));
            Assert.True(AwacsJamEscape.CanGetOut(33000, Range, Depth, moving: true));
        }

        [Fact]
        public void TheWholeOrbitIsMovedStraightOutOfRange()
        {
            Assert.True(Find(new XZ(45000, 0), Quiet, out XZ p));
            Assert.Equal(0, p.Z, 0);
            Assert.Equal(Range + Orbit + AwacsJamEscape.Margin, p.X, 0);
        }

        [Fact]
        public void AnOrbitOutOfRangeStaysWhereItIs()
        {
            Assert.False(Find(new XZ(70000, 0), Quiet, out XZ p));
            Assert.Equal(70000, p.X, 0);
        }

        [Fact]
        public void TheShiftIsLimited()
        {
            // 30 km would clear the whole orbit; 25 km still takes its centre out of range.
            Assert.True(Find(new XZ(29000, 0), Quiet, out XZ p));
            Assert.Equal(54000, p.X, 0);
            Assert.False(Find(new XZ(20000, 0), Quiet, out p));
            Assert.Equal(20000, p.X, 0);
        }

        [Fact]
        public void ItGoesAroundDangerAndTheMapBorder()
        {
            var orbit = new XZ(45000, 0);
            Assert.True(Find(orbit, p => Math.Abs(p.Z) < 3000 ? 0.5f : 0f, out XZ around));
            Assert.True(Math.Abs(around.Z) >= 3000);
            Assert.True(XZ.Distance(around, Jammer) >= Range + Orbit);
            Assert.False(Find(orbit, p => 0.5f, out XZ stays));
            Assert.Equal(orbit.X, stays.X, 0);
            // The map ends at 55 km.
            Assert.False(Find(orbit, Quiet, out _, map: 110000));
        }

        [Fact]
        public void AGoodPointIsKeptWhileTheJammerCircles()
        {
            Assert.True(Find(new XZ(45000, 0), Quiet, out XZ p, previous: new XZ(57000, 1000)));
            Assert.Equal(57000, p.X, 0);
            Assert.True(Find(new XZ(45000, 0), Quiet, out p, previous: new XZ(52000, 1000)));
            Assert.Equal(59000, p.X, 0);
        }

        [Fact]
        public void ItComesBackWhenTheJammerIsGoneOrQuiet()
        {
            Assert.False(AwacsJamEscape.ShouldReturn(jammerAlive: true, secondsSinceJam: 60));
            Assert.True(AwacsJamEscape.ShouldReturn(jammerAlive: false, secondsSinceJam: 5));
            Assert.True(AwacsJamEscape.ShouldReturn(jammerAlive: true, secondsSinceJam: AwacsJamEscape.QuietSeconds + 1));
        }
    }
}

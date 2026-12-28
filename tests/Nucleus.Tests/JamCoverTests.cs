using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class JamCoverTests
    {
        private static readonly float Standoff = JamStation.Standoff(50000f, 7620f, 6000f);

        [Fact]
        public void AnAwacsOnItsOrbitCoversTheRadarOfTicket100()
        {
            // Trace 20261224_094419 at 220 s: the orbit of AWACS #1751 and the Boltstrike #1383, to which a second Medusa was sent.
            var orbit = new XZ(30895, -20542);
            var radar = new XZ(29521, 20975);
            Assert.True(JamCover.Reaches(orbit, radar, Standoff, was: false));
            Assert.True(JamCover.Arrives(23000, 130f));
            Assert.False(JamCover.Arrives(115000, 200f));
        }

        [Fact]
        public void CoverIsKeptALittleFartherOutThenLost()
        {
            var radar = new XZ(0, 0);
            var edge = new XZ(Standoff + 4000, 0);
            Assert.False(JamCover.Reaches(edge, radar, Standoff, was: false));
            Assert.True(JamCover.Reaches(edge, radar, Standoff, was: true));
            Assert.False(JamCover.Reaches(new XZ(Standoff + 7000, 0), radar, Standoff, was: true));
            Assert.False(JamCover.Reaches(radar, radar, 0f, was: true)); // a radar no pod can blind
            Assert.True(JamCover.Holds(100, 50));
            Assert.False(JamCover.Holds(111, 50));
        }

        [Fact]
        public void AThirdRadarDoesNotFit()
        {
            Assert.True(JamCover.HasRoom(1, 2));
            Assert.False(JamCover.HasRoom(2, 2));
        }

        [Fact]
        public void AJammerUnderWayIsNotTurnedAroundByEveryRequest()
        {
            Assert.False(JamCover.ShouldRetarget(false, 70f, 95f, 60000, 85000));
            Assert.True(JamCover.ShouldRetarget(false, 70f, 150f, 60000, 85000));
            Assert.True(JamCover.ShouldRetarget(false, 70f, 95f, 60000, 20000));
            Assert.False(JamCover.ShouldRetarget(false, 70f, 80f, 60000, 20000));
            Assert.True(JamCover.ShouldRetarget(true, 70f, 80f, 60000, 85000));
        }

        [Fact]
        public void WithoutSeadAircraftTheJammerMayStillTakeTheSeadSlot()
        {
            var needs = new List<SlotNeed>();
            PackagePlanner.Needs(MissionType.Strike, CheckVerdict.NeedSead, 1, false, 0, 1, needs);
            PackagePlanner.WithoutJammer(needs, keepAlternative: true);
            Assert.DoesNotContain(needs, n => n.Role == MissionType.Soj);
            Assert.Contains(needs, n => n.Role == MissionType.Sead && n.Alternative == MissionType.Soj);
            PackagePlanner.WithoutJammer(needs);
            Assert.DoesNotContain(needs, n => n.Alternative == MissionType.Soj);
        }
    }
}

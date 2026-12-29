using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>The notch box of the HUD as a rule for bots: exact beam, then ECM (tracker #87).</summary>
    public sealed class NotchZoneTests
    {
        private static readonly Vec3 Own = new Vec3(0f, 100f, 0f);
        private static readonly Vec3 Radar = new Vec3(0f, 25f, 45000f);

        /// <summary><c>RadarParams.GetSignalStrength</c> with maxSignal 4, dopplerFactor 0.1 (ship radars), no clutter.</summary>
        private static float Signal(float raw, float radialSpeed, float ecm)
            => (raw + 4f) * 0.5f * (1f + Math.Min(radialSpeed, 150f) * 0.1f) - ecm;

        private static Vec3 Course(float offBeamDeg) => Vec3.RotateY(new Vec3(281f, 0f, 0f), offBeamDeg);

        [Fact]
        public void EcmBreaksALockOnlyInTheNotch()
        {
            Assert.True(Signal(0.8f, DefeatPlanner.NotchRadialSpeed, 8f) < 0.5f);
            Assert.True(Signal(0.8f, 281f * (float)Math.Sin(16.0 * Math.PI / 180.0), 8f) > 0.5f); // the weave of the beam
        }

        [Fact]
        public void NotchIsAFewDegreesWide()
        {
            Assert.True(DefeatPlanner.InNotch(Own, Course(0f), Radar, jamming: false));
            Assert.True(DefeatPlanner.InNotch(Own, Course(-4f), Radar, jamming: false));
            Assert.False(DefeatPlanner.InNotch(Own, Course(16f), Radar, jamming: false));
            Assert.False(DefeatPlanner.InNotch(Own, Course(-16f), Radar, jamming: true));
            // A running jammer does not flicker at the edge.
            Assert.False(DefeatPlanner.InNotch(Own, Course(6f), Radar, jamming: false));
            Assert.True(DefeatPlanner.InNotch(Own, Course(6f), Radar, jamming: true));
        }

        [Fact]
        public void ClimbTowardsAMissileAboveLeavesTheNotch()
        {
            var above = new Vec3(0f, 5100f, 5000f);
            Assert.False(DefeatPlanner.InNotch(Own, new Vec3(270f, 60f, 0f), above, jamming: false));
            Vec3 dir = Geometry.NotchDirection(Own, above, 1f, 60f, 276.6f, 0f);
            Assert.True(DefeatPlanner.InNotch(Own, new Vec3(dir.X * 270f, 60f, dir.Z * 270f), above, jamming: false));
        }

        [Fact]
        public void BeamIsExactWhileTheEcmCanWork()
        {
            Assert.True(DefeatPlanner.HoldsNotch(hasJammer: true, seekerEmitting: true, dist: 7000f, tti: 9f));
            Assert.True(DefeatPlanner.HoldsNotch(true, true, 16000f, 12f));
            Assert.False(DefeatPlanner.HoldsNotch(true, true, 25000f, 22f));
            Assert.False(DefeatPlanner.HoldsNotch(false, true, 7000f, 9f));
            Assert.False(DefeatPlanner.HoldsNotch(true, false, 7000f, 9f));
        }

        [Fact]
        public void EcmWaitsForTheNotch()
        {
            Assert.True(DefeatPlanner.JamOnBeam(wanted: true, inNotch: true, tti: 9f));
            Assert.False(DefeatPlanner.JamOnBeam(true, false, 9f));
            Assert.True(DefeatPlanner.JamOnBeam(true, false, 3.5f));
            Assert.False(DefeatPlanner.JamOnBeam(false, true, 3.5f));
        }
    }
}

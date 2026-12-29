using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Compat;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>CE1–CE4: the vanilla profile changes nothing, the CNO-EVIL profile does what its rules need.</summary>
    public class BalanceProfileTests
    {
        private static readonly BalanceProfile V = BalanceProfile.Vanilla;
        private static readonly BalanceProfile E = BalanceProfile.CnoEvil;

        [Fact]
        public void VanillaIsInForceByDefaultWithTheOldNumbers()
        {
            Assert.Same(V, BalanceProfile.Current);
            Assert.Equal(25f, V.NotchEnterSpeed);
            Assert.Equal(35f, V.NotchLeaveSpeed);
            Assert.Equal(4f, V.JamAnywhereSeconds);
            Assert.Equal(1f, V.LongMissileCap);
            Assert.Equal(6371000.0, V.RadarEarthRadius);
            Assert.True(V.ClutterHides);
            Assert.Equal(0, V.ChaffPerMissile);
            Assert.Equal(0, V.DecoysPerMissile);
            foreach (float skill in new[] { 0f, 1f, 2f, 3.5f, 4f })
            {
                Assert.Equal(PilotSkill.LaunchFractionRadar.At(skill), V.LaunchFractionRadar.At(skill));
            }
            Assert.Equal(1f, V.RcsFactor(1f, true, 30f, 30f));
        }

        [Fact]
        public void VanillaLaunchRangesStayAndTheOthersAreShorter()
        {
            // Values of the formula before the profile: min(range × fraction(skill), cap).
            Assert.Equal(60000f, Ranges.Rlaunch(100000f, 100000f, 4f, false, false, 500f, 82f, false, true, V), 0);
            Assert.Equal(35000f * 0.92f, Ranges.Rlaunch(35000f, 35000f, 4f, false, false, 500f, 82f, false, true, V), 0);
            Assert.Equal(52200f, Ranges.Rlaunch(100000f, 100000f, 4f, false, false, 500f, 82f, false, true, E), 0);
            Assert.Equal(35000f * 0.82f, Ranges.Rlaunch(35000f, 35000f, 4f, false, false, 500f, 82f, false, true, E), 0);
            // An IR missile has the same range in both.
            Assert.Equal(Ranges.Rlaunch(9000f, 9000f, 2f, false, false, 500f, 82f, false, false, V),
                Ranges.Rlaunch(9000f, 9000f, 2f, false, false, 500f, 82f, false, false, E));
        }

        [Theory]
        [InlineData(24f, true, true)]
        [InlineData(30f, false, true)]
        [InlineData(45f, false, false)]
        public void TheNotchToSwitchTheEcmOnIsWider(float radial, bool vanilla, bool cno)
        {
            var own = new Vec3(0f, 1000f, 0f);
            var radar = new Vec3(0f, 1000f, 10000f);
            var vel = new Vec3(200f, 0f, radial);
            Assert.Equal(vanilla, DefeatPlanner.InNotch(own, vel, radar, false, V));
            Assert.Equal(cno, DefeatPlanner.InNotch(own, vel, radar, false, E));
        }

        [Fact]
        public void NoLastSecondEcmOutsideTheNotch()
        {
            Assert.True(DefeatPlanner.JamOnBeam(true, false, 3f, V));
            Assert.False(DefeatPlanner.JamOnBeam(true, false, 3f, E));
            Assert.True(DefeatPlanner.JamOnBeam(true, true, 3f, E));
        }

        private static RadarCounterInput Threat() => new RadarCounterInput
        {
            EcmWindow = true, HasEcm = true, Charge = 1f, Tti = 6f, OffNoseDeg = 90f, ChaffAmmo = 20, DecoyAmmo = 4, SinceLastEject = 10f,
        };

        [Fact]
        public void DecoyFirstThenEcmInTheNotchElseChaff()
        {
            RadarCounterInput i = Threat();
            Assert.Equal(RadarCounterAction.Decoy, RadarCounter.Choose(in i, E));
            i.DecoysUsed = 1;
            Assert.Equal(RadarCounterAction.Chaff, RadarCounter.Choose(in i, E));
            i.InNotch = true;
            Assert.Equal(RadarCounterAction.Ecm, RadarCounter.Choose(in i, E));
            i.Charge = 0.2f;
            Assert.Equal(RadarCounterAction.Chaff, RadarCounter.Choose(in i, E));
            i.Charge = float.NaN;
            Assert.Equal(RadarCounterAction.Ecm, RadarCounter.Choose(in i, E));
            i.HasEcm = false;
            Assert.Equal(RadarCounterAction.Chaff, RadarCounter.Choose(in i, E));
        }

        [Fact]
        public void CartridgesAreRationed()
        {
            RadarCounterInput i = Threat();
            i.DecoyAmmo = 0;
            i.ChaffUsed = 4;
            Assert.Equal(RadarCounterAction.None, RadarCounter.Choose(in i, E));
            i.ChaffUsed = 0;
            i.SinceLastEject = 0.5f;
            Assert.Equal(RadarCounterAction.None, RadarCounter.Choose(in i, E));
            i.SinceLastEject = 1f;
            i.Tti = 12f;
            Assert.Equal(RadarCounterAction.None, RadarCounter.Choose(in i, E));
            i.Tti = float.PositiveInfinity;
            Assert.Equal(RadarCounterAction.None, RadarCounter.Choose(in i, E));
            i = Threat();
            i.OffNoseDeg = 20f; // a decoy falls behind: no use against a missile in front
            Assert.Equal(RadarCounterAction.Chaff, RadarCounter.Choose(in i, E));
        }

        [Fact]
        public void ARefusedShotLeadsToIrAndThenToAnotherTarget()
        {
            var h = new DoctrineHold();
            float t = 100f;
            bool skipped = false;
            bool askedAgain = false;
            for (; t < 119.9f; t += 0.25f)
            {
                h.Refused(7, t);
                bool skip = h.SkipRadar(7, t);
                Assert.False(skip && t < 106f);
                skipped |= skip;
                askedAgain |= skipped && !skip;
                Assert.False(h.Avoids(7, t));
            }
            Assert.True(skipped);
            Assert.True(askedAgain);
            h.Refused(7, 120f);
            Assert.True(h.Avoids(7, 121f));
            Assert.False(h.Avoids(8, 121f));
            Assert.False(h.Avoids(7, 151f));
        }

        [Fact]
        public void AnOldRefusalOrAShotEndsTheHold()
        {
            var h = new DoctrineHold();
            h.Refused(7, 0f);
            h.Refused(7, 5f);
            Assert.Equal(5f, h.Held(7, 5f), 3);
            Assert.Equal(0f, h.Held(8, 5f));
            Assert.Equal(0f, h.Held(7, 20f));
            h.Refused(7, 20f);
            Assert.Equal(0f, h.Held(7, 20f));
            h.Refused(7, 24f);
            h.Fired();
            Assert.Equal(0f, h.Held(7, 24f));
        }

        [Fact]
        public void RadarSeesFartherOverTheHorizonAndThroughClutter()
        {
            var radar = new SurfaceRadarSite(1, 0, 30f, 0, 100000f, 4f, 0.5f, 2f);
            // Horizon for 30 m and 100 m: 55 km on the real Earth, 64 km with refraction.
            Assert.Equal(0f, RadarDetection.SiteDetection(in radar, 60000, 100f, 0, 1000f, 1f, 11f, null, true, V));
            Assert.True(RadarDetection.SiteDetection(in radar, 60000, 100f, 0, 1000f, 1f, 11f, null, true, E) > 0f);
            // 15 m above the ground the clutter hides an aircraft in vanilla only.
            Assert.Equal(0f, RadarDetection.SiteDetection(in radar, 20000, 15f, 0, 10f, 1f, 11f, null, true, V));
            Assert.True(RadarDetection.SiteDetection(in radar, 20000, 15f, 0, 10f, 1f, 11f, null, true, E) > 0f);
        }

        [Fact]
        public void RcsFactorsByAirframe()
        {
            Assert.Equal(1.50f, E.RcsFactor(0.5f, true, 15f, 15f));
            Assert.Equal(1.02f, E.RcsFactor(0.0015f, false, 30f, 40f));
            Assert.Equal(1.46f, E.RcsFactor(0.5f, false, 15f, 11f));
            Assert.Equal(1.74f, E.RcsFactor(3f, false, 35f, 40f));
        }

        [Fact]
        public void LineOfSightTakesTheEarthRadius()
        {
            var flat = new TerrainGrid("flat", -100000, -100000, 1000f, 200, 200, new ushort[200 * 200]);
            Assert.False(flat.HasLineOfSight(-30000, 30f, 0, 30000, 100f, 0));
            Assert.True(flat.HasLineOfSight(-30000, 30f, 0, 30000, 130f, 0, true, 0f, E.RadarEarthRadius));
            Assert.True(flat.MinVisibleHeight(-30000, 30f, 0, 30000, 0, true, 0f, E.RadarEarthRadius) < flat.MinVisibleHeight(-30000, 30f, 0, 30000, 0, true, 0f));
        }
    }
}

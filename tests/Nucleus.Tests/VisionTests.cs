using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    public class VisionTests
    {
        private static readonly VisionParams P = VisionParams.Default;
        private static readonly Vec3 North = new Vec3(0f, 0f, 1f);

        [Fact]
        public void DayRangeScalesWithSizeAndIsCapped()
        {
            Assert.Equal(9260f, Vision.DayRange(in P, 7.5f, 1f), 1);
            Assert.Equal(P.MinMeters, Vision.DayRange(in P, 0.5f, 1f), 1);
            Assert.Equal(P.MaxMeters, Vision.DayRange(in P, 40f, 1f), 1);
            Assert.True(Vision.DayRange(in P, 7.5f, 0f) < Vision.DayRange(in P, 7.5f, 2f));
        }

        [Fact]
        public void CuesAndAllWeatherDefaultsWork()
        {
            var t = new VisionTarget { Radius = 7.5f };
            var day = new VisionScene();
            var night = new VisionScene { Night = true };
            var sun = new VisionScene { SunDir = North };
            float clean = Vision.Range(in P, in t, in day, North, 1f);

            // Default VisionParams: day/night and sun glare do not penalize bots (HUD/HMD icon parity).
            Assert.Equal(clean, Vision.Range(in P, in t, in night, North, 1f), 1);
            Assert.Equal(clean, Vision.Range(in P, in t, in sun, North, 1f), 1);

            var ab = t;
            ab.Afterburner = true;
            Assert.True(Vision.Range(in P, in ab, in day, North, 1f) > clean * 1.4f);

            // Explicit non-default night / sun factors still work when configured manually.
            VisionParams custom = P;
            custom.NightFactor = 0.15f;
            custom.SunGlareDeg = 12f;
            custom.SunGlareFactor = 0.2f;
            Assert.True(Vision.Range(in custom, in t, in night, North, 1f) < clean * 0.2f);
            Assert.True(Vision.Range(in custom, in ab, in night, North, 1f) >= clean * 0.99f);
            Assert.True(Vision.Range(in custom, in t, in sun, North, 1f) < clean * 0.25f);

            var flash = t;
            flash.VanillaMeters = 30000f;
            Assert.Equal(30000f, Vision.Range(in custom, in flash, in night, North, 1f));
        }

        [Fact]
        public void ZonesGazePeripheralBlind()
        {
            Vec3 ahead = new Vec3(0f, 0f, 1f);
            Assert.Equal(VisionZone.Gaze, Vision.Zone(in P, new Vec3(0.2f, 0f, 1f), ahead));
            Assert.Equal(VisionZone.Peripheral, Vision.Zone(in P, new Vec3(1f, 0f, 0f), ahead));
            Assert.Equal(VisionZone.Blind, Vision.Zone(in P, new Vec3(0f, -0.2f, -1f), ahead));
            // Behind but above the wings: visible.
            Assert.Equal(VisionZone.Peripheral, Vision.Zone(in P, new Vec3(0f, 0.2f, -1f), ahead));

            Assert.True(Vision.InSight(in P, VisionZone.Gaze, 9000f, 9260f));
            Assert.False(Vision.InSight(in P, VisionZone.Peripheral, 9000f, 9260f));
            Assert.True(Vision.InSight(in P, VisionZone.Peripheral, 1400f, 9260f));
            Assert.False(Vision.InSight(in P, VisionZone.Blind, 100f, 9260f));
        }

        [Fact]
        public void CloudsBlockAcrossTheDeck()
        {
            Assert.True(Vision.CloudBlocks(0f, 1f));
            Assert.False(Vision.CloudBlocks(1f, 1f));
            Assert.False(Vision.CloudBlocks(0f, 0.2f));
        }
    }

    public class LookoutScanTests
    {
        [Fact]
        public void ScanVisitsEverySectorInOneCycle()
        {
            var s = new LookoutState();
            float cycle = PilotSkill.ScanCycleSeconds.At(1f);
            float dwell = LookoutScan.Dwell(1f);
            var seen = new bool[LookoutScan.SectorCount];
            for (float t = 0f; t < cycle + dwell; t += 0.1f)
            {
                LookoutScan.Step(ref s, t, 1f, false, Vec3.Zero, 0.3, out bool _);
                Assert.Equal(GazeKind.Scan, s.Kind);
                seen[s.Sector] = true;
            }
            Assert.All(seen, Assert.True);
        }

        [Fact]
        public void TrackFollowsBanditAndChecksSix()
        {
            var s = new LookoutState();
            Vec3 bandit = new Vec3(1f, 0f, 1f);
            Vec3 g = LookoutScan.Step(ref s, 0f, 1f, true, bandit, 0.5, out bool changed);
            Assert.True(changed);
            Assert.Equal(GazeKind.Track, s.Kind);
            Assert.True(Vec3.Angle(g, bandit) < 0.1f);

            bool checkedSix = false;
            for (float t = 0.1f; t < PilotSkill.CheckSixSeconds.At(1f) * 1.6f; t += 0.1f)
            {
                g = LookoutScan.Step(ref s, t, 1f, true, bandit, 0.5, out bool _);
                if (s.Kind == GazeKind.CheckSix)
                {
                    checkedSix = true;
                    Assert.True(g.Z < -0.5f, "check six looks behind");
                }
            }
            Assert.True(checkedSix);
        }

        [Fact]
        public void EliteChecksSixMoreOftenThanWeak()
        {
            Assert.True(PilotSkill.CheckSixSeconds.At(4f) < PilotSkill.CheckSixSeconds.At(0f));
            Assert.True(LookoutScan.Dwell(4f) < LookoutScan.Dwell(0f));
        }
    }

    public class ContactMemoryTests
    {
        [Theory]
        [InlineData(100f, 0f)]
        [InlineData(102f, 0f)]
        [InlineData(104f, 0f)] // no jump when the live window ends
        [InlineData(104.5f, 0.5f)]
        [InlineData(110f, 6f)]
        public void DatalinkPositionAgesOnlyAfterTheLiveWindow(float now, float age)
        {
            Assert.Equal(age, now - ContactMemory.DatalinkStateAt(now, 100f), 3);
        }

        [Fact]
        public void OwnSightingFreshnessAndLanes()
        {
            var m = new ContactMemory();
            Assert.True(m.Mark(7, SenseLane.Visual, 10f, 4f, null, out float gap));
            Assert.True(float.IsPositiveInfinity(gap));
            Assert.False(m.Mark(7, SenseLane.Radar, 12f, 4f, null, out gap));
            Assert.Equal(2f, gap, 3);
            Assert.Equal(SenseLane.Radar, m.LastLane(7));
            Assert.Equal(10f, m.Last(7, SenseLane.Visual));
            Assert.Equal(12f, m.LastOwn(7));
            Assert.Equal(10f, m.Since(7));
            Assert.True(m.Seen(7, 15f, 4f));
            Assert.False(m.Seen(7, 16.5f, 4f));

            // A sighting after the memory window starts a new run.
            Assert.True(m.Mark(7, SenseLane.Visual, 20f, 4f, null, out gap));
            Assert.Equal(20f, m.Since(7));
        }

        [Fact]
        public void RwrIsNotSeenButIsRecorded()
        {
            var m = new ContactMemory();
            Assert.False(m.Mark(3, SenseLane.Rwr, 5f, 4f, null, out float _));
            Assert.Equal(5f, m.Last(3, SenseLane.Rwr));
            Assert.False(m.Seen(3, 5f, 4f));
            Assert.True(float.IsNegativeInfinity(m.LastOwn(3)));
        }

        [Fact]
        public void OldestSlotIsReusedAndTagKept()
        {
            var m = new ContactMemory();
            object tag = new object();
            m.Mark(1, SenseLane.Visual, 0f, 4f, tag, out float _);
            for (uint id = 2; id <= ContactMemory.Slots; id++)
            {
                m.Mark(id, SenseLane.Visual, id, 4f, null, out float _);
            }
            Assert.Same(tag, m.TagAt(0));
            m.Mark(99, SenseLane.Visual, 100f, 4f, null, out float _);
            Assert.True(float.IsNegativeInfinity(m.LastOwn(1)));
            Assert.Equal(100f, m.LastOwn(99));
            Assert.Null(m.TagAt(0));
        }
    }
}

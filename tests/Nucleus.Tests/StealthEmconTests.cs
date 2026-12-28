using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    public class StealthEmconTests
    {
        private static StealthEmconInput Air(bool covered) => new StealthEmconInput { Stealth = true, AirTarget = true, AirCovered = covered };

        private static StealthEmconInput Ground(bool needsRadar = false) =>
            new StealthEmconInput { Stealth = true, SurfaceTarget = true, SurfaceNeedsRadar = needsRadar };

        private static void Expect(StealthEmconInput s, bool silent, string why)
        {
            Assert.Equal(silent, StealthEmconPlanner.WantsSilence(in s, out string reason));
            Assert.Equal(why, reason);
        }

        [Fact]
        public void SilentOnGroundAttackUnlessTheRadarFindsTheTarget()
        {
            Expect(Ground(), true, StealthEmconPlanner.Surface);
            Expect(Ground(needsRadar: true), false, StealthEmconPlanner.SurfaceSearch);
        }

        [Fact]
        public void SilentTowardsAnAirTargetOnlyWhenAnotherSensorHoldsIt()
        {
            Expect(Air(true), true, StealthEmconPlanner.AirDatalink);
            Expect(Air(false), false, StealthEmconPlanner.AirUncovered);
        }

        [Fact]
        public void AirTargetGoesBeforeSurfaceTarget()
        {
            StealthEmconInput s = Ground();
            s.AirTarget = true;
            Expect(s, false, StealthEmconPlanner.AirUncovered);
        }

        [Fact]
        public void EmitsWhenTheRadarIsNeeded()
        {
            StealthEmconInput s = Air(true);
            s.Stealth = false;
            Expect(s, false, StealthEmconPlanner.NotStealth);
            s = Ground();
            s.Support = true;
            Expect(s, false, StealthEmconPlanner.SupportRole);
            s = Air(true);
            s.CloseFight = true;
            Expect(s, false, StealthEmconPlanner.CloseFight);
            s = Air(true);
            s.OwnMissileNeedsRadar = true;
            Expect(s, false, StealthEmconPlanner.OwnMissile);
            s = Ground();
            s.LaserHold = true;
            Expect(s, false, StealthEmconPlanner.Laser);
            Expect(new StealthEmconInput { Stealth = true }, false, StealthEmconPlanner.NoTarget);
        }

        [Fact]
        public void GoesSilentAfterSettlingAndBackOnAtOnce()
        {
            StealthEmconState st = StealthEmconState.New;
            StealthEmconInput covered = Air(true);
            StealthEmconInput lost = Air(false);

            Assert.False(StealthEmconPlanner.Step(ref st, in covered, 10f, 6f, out _));
            Assert.False(StealthEmconPlanner.Step(ref st, in covered, 14.5f, 6f, out _));
            Assert.True(StealthEmconPlanner.Step(ref st, in covered, 15f, 6f, out _));
            Assert.True(st.Silent);
            Assert.False(StealthEmconPlanner.Step(ref st, in covered, 15.5f, 6f, out _));

            Assert.True(StealthEmconPlanner.Step(ref st, in lost, 16f, 6f, out string why));
            Assert.False(st.Silent);
            Assert.Equal(StealthEmconPlanner.AirUncovered, why);

            // Covered again at once: the radar still stays on for the minimum time.
            Assert.False(StealthEmconPlanner.Step(ref st, in covered, 16.5f, 6f, out _));
            Assert.False(StealthEmconPlanner.Step(ref st, in covered, 21.5f, 6f, out _));
            Assert.True(StealthEmconPlanner.Step(ref st, in covered, 22f, 6f, out _));
        }

        [Fact]
        public void AGapInCoverRestartsTheSettling()
        {
            StealthEmconState st = StealthEmconState.New;
            StealthEmconInput covered = Air(true);
            StealthEmconInput lost = Air(false);
            StealthEmconPlanner.Step(ref st, in covered, 10f, 0f, out _);
            StealthEmconPlanner.Step(ref st, in lost, 14.5f, 0f, out _);
            StealthEmconPlanner.Step(ref st, in covered, 15f, 0f, out _);
            Assert.False(StealthEmconPlanner.Step(ref st, in covered, 19.5f, 0f, out _));
            Assert.True(StealthEmconPlanner.Step(ref st, in covered, 20f, 0f, out _));
        }

        /// <summary>The query of <c>DatalinkCoverage.CoveredByOther</c> with the radars that are on given as a list.</summary>
        private static bool Covered(TrackSources t, uint self, float now, params uint[] radarsOn)
        {
            for (int i = 0; t.NextOther(ref i, self, now, StealthEmconPlanner.CoverFreshSeconds, out uint id, out bool byRadar); i++)
            {
                if (!byRadar || System.Array.IndexOf(radarsOn, id) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        [Fact]
        public void TwoStealthBotsDoNotBothGoSilent()
        {
            var t = new TrackSources();
            t.Record(1, true, 10f);
            t.Record(2, true, 10.2f);
            Assert.True(Covered(t, 1, 10.5f, 1, 2));
            // 1 went silent: its scan of half a second ago is no cover for 2, while 2 still covers 1.
            Assert.False(Covered(t, 2, 10.5f, 2));
            Assert.True(Covered(t, 1, 10.5f, 2));
        }

        /// <summary>Number of radar changes over a minute, another friendly unit detecting the target at the given times.</summary>
        private static int Changes(float[] detections, out bool silent)
        {
            var t = new TrackSources();
            StealthEmconState st = StealthEmconState.New;
            int changes = 0;
            int next = 0;
            for (float now = 0f; now <= 60f; now += StealthEmconPlanner.CheckInterval)
            {
                while (next < detections.Length && detections[next] <= now)
                {
                    t.Record(2, true, detections[next++]);
                }
                StealthEmconInput s = Air(Covered(t, 1, now, 2));
                if (StealthEmconPlanner.Step(ref st, in s, now, StealthEmconPlanner.DefaultMinOnSeconds, out _))
                {
                    changes++;
                }
            }
            silent = st.Silent;
            return changes;
        }

        [Fact]
        public void AFriendlyRadarThatScansEveryFourSecondsIsSteadyCover()
        {
            var scans = new float[15];
            for (int i = 0; i < scans.Length; i++)
            {
                scans[i] = 0.2f + 4.1f * i;
            }
            Assert.Equal(1, Changes(scans, out bool silent));
            Assert.True(silent);
        }

        [Fact]
        public void ASingleDetectionDoesNotSwitchTheRadarOff()
        {
            Assert.Equal(0, Changes(new[] { 10f, 30f, 50f }, out bool silent));
            Assert.False(silent);
        }

        [Fact]
        public void OwnDetectionsAndOldOnesAreNoCover()
        {
            var t = new TrackSources();
            t.Record(1, true, 10f);
            t.Record(1, false, 10f);
            Assert.False(Covered(t, 1, 10f, 1));
            t.Record(2, false, 10f);
            Assert.True(Covered(t, 1, 14.5f));
            Assert.False(Covered(t, 1, 14.6f));
        }

        [Fact]
        public void RepeatedDetectionsKeepTheirSlotAndTheOldestIsReplaced()
        {
            var t = new TrackSources();
            t.Record(1, false, 1f);
            t.Record(2, false, 2f);
            t.Record(3, false, 3f);
            t.Record(4, false, 4f);
            t.Record(1, false, 4.1f);
            t.Record(5, false, 4.2f); // replaces 2
            Assert.Equal(4.2f, t.LastAt);
            int seen = 0;
            int n = 0;
            for (int i = 0; t.NextOther(ref i, 0, 4.2f, 100f, out uint id, out _); i++)
            {
                seen |= 1 << (int)id;
                n++;
            }
            Assert.Equal(4, n);
            Assert.Equal((1 << 1) | (1 << 3) | (1 << 4) | (1 << 5), seen);
        }

        [Fact]
        public void SilenceReasonIsIndependentOfTheOthers()
        {
            RadarSilenceReason mask = RadarSilenceReason.AradEmcon | RadarSilenceReason.StealthEmcon;
            Assert.Equal(RadarSilenceReason.AradEmcon, mask & ~RadarSilenceReason.StealthEmcon);
            Assert.Equal(RadarSilenceReason.None, RadarSilenceReason.StealthEmcon
                & (RadarSilenceReason.AradEmcon | RadarSilenceReason.AuxPower | RadarSilenceReason.Stratobomb));
        }
    }
}

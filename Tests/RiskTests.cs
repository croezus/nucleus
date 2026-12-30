using System;
using System.Collections.Generic;
using System.Diagnostics;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    public class ThreatModelTests
    {
        [Fact]
        public void Pk_FlatThenLinearToZero()
        {
            Assert.Equal(0.5f, ThreatModel.Pk(0f, 10000f, 0.5f, 0.6f), 4);
            Assert.Equal(0.5f, ThreatModel.Pk(6000f, 10000f, 0.5f, 0.6f), 4);
            Assert.Equal(0.25f, ThreatModel.Pk(8000f, 10000f, 0.5f, 0.6f), 4);
            Assert.Equal(0f, ThreatModel.Pk(10000f, 10000f, 0.5f, 0.6f));
            Assert.Equal(0f, ThreatModel.Pk(500f, 0f, 0.5f, 0.6f));
        }

        [Fact]
        public void BandRange_FollowsTheVanillaCone()
        {
            // radarAlt >= minAltitude * dist / maxRange: at 150 m with minAltitude 300 the reach is half the range.
            Assert.Equal(25000f, ThreatModel.BandRange(50000f, 300f, 20000f, 150f), 1);
            Assert.Equal(50000f, ThreatModel.BandRange(50000f, 0f, 20000f, 150f), 1);
            Assert.Equal(0f, ThreatModel.BandRange(5000f, 0f, 3000f, 8000f)); // above the ceiling
            Assert.Equal(5000f, ThreatModel.BandRange(5000f, 0f, 0f, 8000f)); // no ceiling in the data
        }

        [Fact]
        public void Bands_AreAboveGround()
        {
            RiskBands b = RiskBands.Default;
            Assert.Equal(RiskBands.Nap, b.Of(44.9f));
            Assert.Equal(RiskBands.Low, b.Of(45f));
            Assert.Equal(RiskBands.Low, b.Of(303f));
            Assert.Equal(RiskBands.Mask, b.Of(304f));
            Assert.Equal(RiskBands.General, b.Of(609f));
            Assert.Equal(RiskBands.General, b.Of(14629f));
            Assert.Equal(RiskBands.Count, b.RefArray().Length);
            Assert.Equal(5000f, b.Reference(RiskBands.General));
            Assert.Equal(RiskBands.VeryHigh, b.Of(14630f));
            Assert.Equal(RiskBands.VeryHigh, b.Of(16000f));
            Assert.Equal(RiskBands.Low, b.Of(float.NaN));
            Assert.Equal("vhigh", RiskBands.Name(RiskBands.VeryHigh));
            Assert.Equal(RiskBands.DefaultVeryHighRef, b.Reference(RiskBands.VeryHigh));
        }

        [Fact]
        public void VeryHighBand_DropsMediumSamAndShrinksStealthRadarDomeBySlantRange()
        {
            RiskBands b = RiskBands.Default;
            // Medium-altitude SAM (e.g. RAM-45, maxAlt 10 km) reaches General (5 km) but drops to 0 at VeryHigh (15.5 km).
            Assert.Equal(15000f, ThreatModel.BandRange(15000f, 0f, 10000f, b.Reference(RiskBands.General), ThreatClass.SamRadar), 1);
            Assert.Equal(0f, ThreatModel.BandRange(15000f, 0f, 10000f, b.Reference(RiskBands.VeryHigh), ThreatClass.SamRadar));
            // Strategic SAM (maxAlt 25 km) still reaches VeryHigh.
            Assert.Equal(50000f, ThreatModel.BandRange(50000f, 0f, 25000f, b.Reference(RiskBands.VeryHigh), ThreatClass.SamRadar), 1);

            // 3D slant range: a 50 km strategic SAM vs ultra-stealth Alkyon (RCS 0.0025 -> rcsFactor 0.2236 -> 11.18 km slant lock)
            // engages overhead at General (5 km AGL < 11.18 km) but CANNOT lock overhead at VeryHigh (15.5 km AGL > 11.18 km).
            var g = new RiskGrid(2000f);
            var s = new RiskStamper();
            float[] refAlt = b.RefArray();
            var sam = new StampJob
            {
                X = 0, Z = 0, PkMax = 0.65f, FullFraction = 0.35f,
                RadarAd = true, SiteY = 0f, BandRefAlt = refAlt,
                SkipOwnTerrainLos = true,
            };
            sam.BandRange[RiskBands.General] = 50000f;
            sam.BandRange[RiskBands.VeryHigh] = 50000f;
            s.Enqueue(sam);
            s.RunAll(g);

            var stealthMask = new RiskMask
            {
                RcsFactor = ThreatModel.RcsRangeFactor(0.0025f),
                RadarSites = new[] { sam },
                BandRefAlt = refAlt,
                AircraftRcs = 0.0025f,
            };
            Assert.True(g.EngagementAt(0, 0, RiskBands.General, stealthMask) > 0.10f);
            Assert.Equal(0f, g.EngagementAt(0, 0, RiskBands.VeryHigh, stealthMask));
            // Non-stealth (RCS 1.0) is still engaged at VeryHigh (15.5 km < 50 km).
            Assert.True(g.EngagementAt(0, 0, RiskBands.VeryHigh) > 0.50f);
        }

        [Fact]
        public void AltBandPolicy_EvaluatesAndChoosesVeryHighForStealthHighCeilingJets()
        {
            // Eligible: stealth fixed-wing with >= 14930 m ceiling on a >= 25 km route.
            Assert.True(AltBandPolicy.CanEvaluateVeryHigh(
                isPlane: true, isSupport: false, hasStealth: true, isStealthRcs: true,
                flameoutAltMeters: 16500f, highTopMeters: RiskBands.DefaultGeneralTop, routeDistMeters: 35000.0));
            // Ineligible: non-stealth, low-ceiling (Brawler/Compass), AWACS/support, or short hop (< 25 km).
            Assert.False(AltBandPolicy.CanEvaluateVeryHigh(true, false, false, false, 16500f, RiskBands.DefaultGeneralTop, 35000.0));
            Assert.False(AltBandPolicy.CanEvaluateVeryHigh(true, false, true, true, 12000f, RiskBands.DefaultGeneralTop, 35000.0));
            Assert.False(AltBandPolicy.CanEvaluateVeryHigh(true, true, true, true, 16500f, RiskBands.DefaultGeneralTop, 35000.0));
            Assert.False(AltBandPolicy.CanEvaluateVeryHigh(true, false, true, true, 16500f, RiskBands.DefaultGeneralTop, 12000.0));

            // Flameout clamping: never commands above flameout - 305 m.
            float clamped = AltBandPolicy.TargetVeryHighMsl(groundY: 1000f, highTopMeters: 14630f, veryHighRefMeters: 15500f, flameoutAltMeters: 15800f);
            Assert.Equal(15800f - AltBandPolicy.DefaultFlameoutMarginMeters, clamped, 1);
        }
    }

    public class RiskGridTests
    {
        private static StampJob Sam(double x, double z, float range, float pk = 0.5f)
        {
            var j = new StampJob { X = x, Z = z, PkMax = pk, FullFraction = 0.6f };
            for (int b = 0; b < RiskBands.Count; b++)
            {
                j.BandRange[b] = range;
            }
            return j;
        }

        [Fact]
        public void Cells_WorkOnNegativeCoordinates()
        {
            var g = new RiskGrid(2000f);
            Assert.Equal(-1, g.CellX(-1));
            Assert.Equal(-1, g.CellX(-2000));
            Assert.Equal(-2, g.CellX(-2001));
            var s = new RiskStamper();
            s.Enqueue(Sam(-81000, -81000, 10000f));
            s.RunAll(g);
            Assert.True(g.RiskAt(-81000, -81000, 1) > 0.45f);
            Assert.Equal(0f, g.RiskAt(81000, 81000, 1));
        }

        [Fact]
        public void Union_OfTwoThreats()
        {
            var g = new RiskGrid(2000f);
            var s = new RiskStamper();
            s.Enqueue(Sam(0, 0, 20000f, 0.5f));
            s.Enqueue(Sam(0, 0, 20000f, 0.5f));
            s.RunAll(g);
            Assert.Equal(0.75f, g.RiskAt(1000, 1000, 1), 3);
        }

        [Fact]
        public void Unstamp_RemovesExactlyAndChunksAreFreed()
        {
            var g = new RiskGrid(2000f);
            var s = new RiskStamper();
            StampJob a = Sam(10000, 10000, 15000f);
            StampJob b = Sam(30000, 10000, 15000f, 0.3f);
            s.Enqueue(a);
            s.Enqueue(b);
            s.RunAll(g);
            float before = g.RiskAt(30000, 10000, 2);
            int chunks = g.ChunkCount;
            s.Enqueue(a.Inverse());
            s.RunAll(g);
            Assert.Equal(0f, g.RiskAt(10000, 10000, 2));
            Assert.Equal(before, g.RiskAt(30000, 10000, 2), 4);
            s.Enqueue(b.Inverse());
            s.RunAll(g);
            Assert.True(g.Compact() > 0);
            Assert.Equal(0, g.ChunkCount);
            Assert.True(chunks > 0);
        }

        [Fact]
        public void Budget_SpreadsAJobOverCalls()
        {
            var g = new RiskGrid(1000f);
            var s = new RiskStamper();
            s.Enqueue(Sam(0, 0, 30000f));
            int version = g.Version;
            int calls = 0;
            while (s.Pending > 0)
            {
                int done = s.Run(g, 200);
                Assert.True(done <= 200 + 61); // whole rows: at most one row over
                calls++;
            }
            Assert.True(calls > 5);
            Assert.True(g.Version > version);
            Assert.True(g.RiskAt(0, 0, 0) > 0.45f);
        }

        [Fact]
        public void AirLayer_IsAnEmaAndInvisibleUntilBlended()
        {
            var g = new RiskGrid(2000f);
            var s = new RiskStamper();
            StampJob air = Sam(0, 0, 10000f, 0.4f);
            air.Air = true;
            s.Enqueue(air);
            s.RunAll(g);
            Assert.Equal(0f, g.RiskAt(0, 0, RiskBands.General)); // built, not published
            g.BlendAir(0.83f);
            Assert.Equal(0.4f, g.RiskAt(0, 0, RiskBands.General), 4); // immediate attack on spotted aircraft
            g.BlendAir(0.83f); // the CAP is gone: memory decays smoothly
            Assert.Equal(0.4f * 0.83f, g.RiskAt(0, 0, RiskBands.General), 4);
            for (int i = 0; i < 40; i++)
            {
                g.BlendAir(0.83f);
            }
            Assert.Equal(0f, g.RiskAt(0, 0, RiskBands.General));
            g.Compact();
            Assert.Equal(0, g.ChunkCount);
        }

        [Theory]
        [InlineData(0f, 30f, true)]
        [InlineData(30f, 30f, true)]
        [InlineData(30.1f, 30f, false)]
        [InlineData(5000f, 0f, true)] // 0 = no limit
        public void AirTrack_CountsUpToItsMaxAge(float age, float maxAge, bool current)
        {
            Assert.Equal(current, AirTrackPolicy.IsCurrent(age, maxAge));
        }

        [Fact]
        public void AirTrack_AwacsRadarHasItsOwnLimit()
        {
            Assert.Equal(120f, AirTrackPolicy.RadarMaxAge(true, 30f, 120f));
            Assert.Equal(30f, AirTrackPolicy.RadarMaxAge(false, 30f, 120f));
        }

        [Fact]
        public void AirLayer_LostTrackFadesAndANewDetectionRestoresIt()
        {
            var g = new RiskGrid(2000f);
            var s = new RiskStamper();
            float last = float.MaxValue;
            // One cycle per 15 s: seen at 0 s, never again, then detected anew.
            for (int age = 0; age <= 300; age += 15)
            {
                if (AirTrackPolicy.IsCurrent(age, 30f))
                {
                    StampJob air = Sam(0, 0, 10000f, 0.3f);
                    air.Air = true;
                    s.Enqueue(air);
                    s.RunAll(g);
                }
                g.BlendAir(0.83f);
                float risk = g.RiskAt(0, 0, RiskBands.General);
                if (age <= 30)
                {
                    Assert.Equal(0.3f, risk, 4);
                }
                else
                {
                    Assert.True(risk < last);
                }
                last = risk;
            }
            Assert.True(last < RiskPalette.MinVisibleRisk);

            StampJob again = Sam(0, 0, 10000f, 0.3f);
            again.Air = true;
            s.Enqueue(again);
            s.RunAll(g);
            g.BlendAir(0.83f);
            Assert.Equal(0.3f, g.RiskAt(0, 0, RiskBands.General), 4);
        }

        [Fact]
        public void Memory_GrowsWithThreatsNotArea()
        {
            var g = new RiskGrid(2000f);
            var s = new RiskStamper();
            s.Enqueue(Sam(-400000, -400000, 20000f));
            s.Enqueue(Sam(400000, 400000, 20000f));
            s.RunAll(g);
            Assert.True(g.CellCount < 4000, "cells " + g.CellCount); // an 800 km box would be 160 000 cells
        }
    }

    public class RouterTests
    {
        private static RiskGrid Belt(out RiskStamper s)
        {
            var g = new RiskGrid(2000f);
            s = new RiskStamper();
            var j = new StampJob { X = 30000, Z = 0, PkMax = 0.5f, FullFraction = 0.6f };
            for (int b = 0; b < RiskBands.Count; b++)
            {
                j.BandRange[b] = 15000f;
            }
            s.Enqueue(j);
            s.RunAll(g);
            return g;
        }

        [Fact]
        public void Route_GoesAroundASam()
        {
            RiskGrid g = Belt(out _);
            var router = new Router();
            var r = new RouteResult();
            RouteParams p = RouteParams.Default;
            router.Plan(g, in p, new XZ(0, 0), new XZ(60000, 0), r);
            Assert.True(r.Found);
            Assert.True(r.Direct.Max > 0.45f);
            Assert.True(r.Route.Max <= p.Alr, "route max " + r.Route.Max);
            Assert.True(r.LengthRatio > 1.05f && r.LengthRatio < 1.8f, "ratio " + r.LengthRatio);
            Assert.True(r.Points.Count >= 3);
            Assert.Equal(0.0, r.Points[0].X);
            Assert.Equal(60000.0, r.Points[r.Points.Count - 1].X);
        }

        [Fact]
        public void Route_IsStraightWithNoThreat()
        {
            var g = new RiskGrid(2000f);
            var r = new RouteResult();
            RouteParams p = RouteParams.Default;
            new Router().Plan(g, in p, new XZ(0, 0), new XZ(50000, 20000), r);
            Assert.Equal(2, r.Points.Count);
            Assert.Equal(1f, r.LengthRatio, 3);
        }

        [Fact]
        public void Route_IntoADefendedTarget_StillArrives()
        {
            RiskGrid g = Belt(out _);
            var r = new RouteResult();
            RouteParams p = RouteParams.Default;
            p.TerminalRadius = 16000f;
            new Router().Plan(g, in p, new XZ(-40000, 0), new XZ(30000, 0), r); // the goal is the SAM itself
            Assert.True(r.Found);
            Assert.Equal(30000.0, r.Points[r.Points.Count - 1].X);
            Assert.True(r.LengthRatio < 1.3f, "ratio " + r.LengthRatio);
        }

        [Fact]
        public void Route_LargeBoxIsCappedByCoarserNodes()
        {
            var g = new RiskGrid(2000f);
            var r = new RouteResult();
            RouteParams p = RouteParams.Default;
            p.MaxNodes = 2000;
            new Router().Plan(g, in p, new XZ(-450000, -450000), new XZ(450000, 450000), r);
            Assert.True(r.Nodes <= 2300, "nodes " + r.Nodes);
            Assert.True(r.NodeSize > p.NodeSize);
            Assert.True(r.Found);
        }

        [Fact]
        public void LargeMap_ThousandThreats_StampAndRouteInBudget()
        {
            var g = new RiskGrid(2000f);
            var s = new RiskStamper();
            var rnd = new System.Random(7);
            for (int i = 0; i < 1000; i++)
            {
                var j = new StampJob { X = rnd.NextDouble() * 1e6 - 5e5, Z = rnd.NextDouble() * 1e6 - 5e5, PkMax = 0.4f, FullFraction = 0.6f };
                for (int b = 0; b < RiskBands.Count; b++)
                {
                    j.BandRange[b] = 5000f + (float)rnd.NextDouble() * 20000f;
                }
                s.Enqueue(j);
            }
            var sw = Stopwatch.StartNew();
            int cells = s.RunAll(g);
            long stampMs = sw.ElapsedMilliseconds;
            sw.Restart();
            var r = new RouteResult();
            RouteParams p = RouteParams.Default;
            new Router().Plan(g, in p, new XZ(-400000, -400000), new XZ(400000, 400000), r);
            long routeMs = sw.ElapsedMilliseconds;
            Assert.True(r.Found);
            Assert.True(r.Route.Exposure <= r.Direct.Exposure + 0.01f);
            Assert.True(cells > 0 && g.CellCount < 250000 * 3, "cells " + g.CellCount);
            Assert.True(stampMs < 5000 && routeMs < 2000, "stamp " + stampMs + " ms, route " + routeMs + " ms");
        }
    }

    public class AttackRiskTests
    {
        private static RiskGrid Sam(double x, double z, float range)
        {
            var g = new RiskGrid(2000f);
            var s = new RiskStamper();
            var j = new StampJob { X = x, Z = z, PkMax = 0.5f, FullFraction = 0.6f };
            for (int b = 0; b < RiskBands.Count; b++)
            {
                j.BandRange[b] = range;
            }
            s.Enqueue(j);
            s.RunAll(g);
            return g;
        }

        [Fact]
        public void TargetThatOutrangesTheWeapon_IsTooHot()
        {
            // The target is the SAM itself (15 km), the weapon reaches 9 km.
            RiskGrid g = Sam(0, 0, 15000f);
            bool hot = AttackRisk.TooHot(g, new XZ(0, 0), new XZ(40000, 0), 9000f, 0.9f, 1, 0.2f, 12, out float ring);
            Assert.True(hot);
            Assert.True(ring > 0.2f, "ring " + ring);
        }

        [Fact]
        public void WeaponThatOutrangesTheSam_IsNotTooHot()
        {
            RiskGrid g = Sam(0, 0, 15000f);
            Assert.False(AttackRisk.TooHot(g, new XZ(0, 0), new XZ(60000, 0), 25000f, 0.9f, 1, 0.2f, 12, out float ring));
            Assert.Equal(0f, ring);
        }

        [Fact]
        public void TargetBesideASam_HasASafeSide()
        {
            // SAM 12 km east of the target: the west side of a 9 km ring is clear.
            RiskGrid g = Sam(12000, 0, 15000f);
            float best = AttackRisk.BestOnRing(g, new XZ(0, 0), new XZ(40000, 0), 8100f, 1, 12, out XZ p);
            Assert.True(best <= 0.2f, "best " + best);
            Assert.True(p.X < 0, "attack point " + p.X);
        }

        [Fact]
        public void CommittedBot_IsNeverTooHot()
        {
            RiskGrid g = Sam(0, 0, 15000f);
            Assert.False(AttackRisk.TooHot(g, new XZ(0, 0), new XZ(8000, 0), 9000f, 0.9f, 1, 0.2f, 12, out _));
        }

        [Fact]
        public void AttackCommit_OnlyALongRangeAradCommitsLate()
        {
            // Tracker #52: ARAD-116, 60 km; the target was 68.6 km away at the assignment, inside 1.2 x 60 km.
            Assert.Equal(36000f, AttackCommit.Range(60000f, true, 0.6f), 1);
            Assert.Equal(36000f, AttackCommit.Terminal(60000f, true, 0.6f, 6000f, 1.2f), 1);
            // An AGM of the same range and a short ARAD keep the old radii.
            Assert.Equal(60000f, AttackCommit.Range(60000f, false, 0.6f), 1);
            Assert.Equal(72000f, AttackCommit.Terminal(60000f, false, 0.6f, 6000f, 1.2f), 1);
            Assert.Equal(20000f, AttackCommit.Range(20000f, true, 0.6f), 1);
            Assert.Equal(6000f, AttackCommit.Terminal(4000f, false, 0.6f, 6000f, 1.2f), 1);
        }

        [Fact]
        public void AttackCommit_LaunchRingIsNotFurtherThanTheBot()
        {
            Assert.Equal(54000f, AttackCommit.RingRadius(60000f, 0.9f, 68600.0), 1);
            Assert.Equal(43000f, AttackCommit.RingRadius(60000f, 0.9f, 43000.0), 1);
        }

        [Fact]
        public void AradInRangeButNotCommitted_IsStillJudged()
        {
            // The SAM covers 50 km around the target; the bot is 43 km out with a 60 km ARAD.
            RiskGrid g = Sam(0, 0, 50000f);
            var target = new XZ(0, 0);
            var self = new XZ(43000, 0);
            Assert.False(AttackRisk.TooHot(g, target, self, 60000f, 0.9f, 1, 0.05f, 12, out _));
            Assert.True(AttackRisk.TooHot(g, target, self, 60000f, 0.9f, 1, 0.05f, 12, out _, null, 36000f));
            Assert.False(AttackRisk.TooHot(g, target, new XZ(35000, 0), 60000f, 0.9f, 1, 0.05f, 12, out _, null, 36000f));
        }
    }

    public class RiskPaletteTests
    {
        [Fact]
        public void ColorFor_TransparentBelowThresholdAndMonotonicAlpha()
        {
            RiskPalette.ColorFor(0f, 0.6f, out _, out _, out _, out byte a0);
            RiskPalette.ColorFor(0.01f, 0.6f, out _, out _, out _, out byte aLow);
            RiskPalette.ColorFor(0.15f, 0.6f, out byte r1, out byte g1, out _, out byte a1);
            RiskPalette.ColorFor(0.45f, 0.6f, out byte r2, out byte g2, out _, out byte a2);
            RiskPalette.ColorFor(0.90f, 0.6f, out byte r3, out byte g3, out _, out byte a3);

            Assert.Equal(0, a0);
            Assert.Equal(0, aLow);
            Assert.True(a1 > 0 && a2 > a1 && a3 > a2);
            Assert.True(r1 >= 200 && g1 > g2 && g2 > g3 && r3 >= 200);
        }

        [Fact]
        public void AltitudeDifferentiation_CompressesLowBandAndCarvesTerrainShadow()
        {
            // Aircraft with 100 km AAM-36: Low band compressed (~22.5 km), General band wide (~85 km).
            float airLow = ThreatModel.AircraftBandRange(100000f, 10000f, RiskBands.Low);
            float airHigh = ThreatModel.AircraftBandRange(100000f, 10000f, RiskBands.General);
            Assert.True(airLow <= 25000f && airHigh > airLow);

            // Radar SAM with 70 km range and minAlt=0: Low capped by horizon (20 km), High full 70 km.
            float samLow = ThreatModel.BandRange(70000f, 0f, 0f, 150f, ThreatClass.SamRadar);
            float samHigh = ThreatModel.BandRange(70000f, 0f, 0f, 8000f, ThreatClass.SamRadar);
            Assert.Equal(20000f, samLow, 1);
            Assert.Equal(70000f, samHigh, 1);

            // Terrain LOS shadow on Low band: east sector (+X) blocked at 4 km, west sector (-X) open to 20 km.
            var g = new RiskGrid(2000f);
            var stamper = new RiskStamper();
            var sectors = new float[4] { 4000f, 20000f, 20000f, 20000f }; // sector 0 = [0..90 deg] (+X,+Z)
            var job = new StampJob { X = 0, Z = 0, PkMax = 0.6f, FullFraction = 0.6f, LowSectorRange = sectors };
            job.BandRange[RiskBands.Low] = 20000f;
            job.BandRange[RiskBands.General] = 20000f;
            stamper.Enqueue(job);
            stamper.RunAll(g);

            // At (10 km, +2 km) in sector 0: shadowed on Low band, still hot on the General band.
            Assert.Equal(0f, g.RiskAt(10000, 2000, RiskBands.Low));
            Assert.True(g.RiskAt(10000, 2000, RiskBands.General) > 0.4f);
            // At (-10 km, -2 km) in sector 2: hot on Low band too.
            Assert.True(g.RiskAt(-10000, -2000, RiskBands.Low) > 0.4f);
        }

        [Fact]
        public void StealthRcsMask_ShrinksRadarSamOnlyAndKeepsIrSamFull()
        {
            // Fourth-root law checks: 0.05^0.25 ≈ 0.4729, 1.0 -> 1.0, clamped at minFactor 0.30.
            Assert.InRange(ThreatModel.RcsRangeFactor(0.05f, 1.0f, 0.30f), 0.46f, 0.48f);
            Assert.Equal(1.0f, ThreatModel.RcsRangeFactor(1.5f, 1.0f, 0.30f));
            Assert.Equal(0.30f, ThreatModel.RcsRangeFactor(0.001f, 1.0f, 0.30f));

            var g = new RiskGrid(2000f);
            var stamper = new RiskStamper();
            var radarJob = new StampJob { X = 0, Z = 0, PkMax = 0.6f, FullFraction = 0.6f, RadarAd = true };
            radarJob.BandRange[RiskBands.General] = 30000f;
            var irJob = new StampJob { X = 40000, Z = 0, PkMax = 0.5f, FullFraction = 0.6f, RadarAd = false };
            irJob.BandRange[RiskBands.General] = 10000f;
            stamper.Enqueue(radarJob);
            stamper.Enqueue(irJob);
            stamper.RunAll(g);

            var stealthMask = new RiskMask
            {
                RcsFactor = ThreatModel.RcsRangeFactor(0.05f, 1.0f, 0.30f), // ~0.473 -> radar reach ~14.2 km
                RadarSites = new[] { radarJob },
            };

            // At 20 km from radar SAM: non-stealth sees high risk, stealth sees 0!
            Assert.True(g.RiskAt(20000, 0, RiskBands.General) > 0.25f);
            Assert.Equal(0f, g.RiskAt(20000, 0, RiskBands.General, stealthMask));

            // Inside 8 km of radar SAM: stealth STILL sees risk (not invisible close in).
            Assert.True(g.RiskAt(8000, 0, RiskBands.General, stealthMask) > 0.3f);

            // At 5 km from IR SAM (45 km, 0): stealth sees EXACTLY the same IR SAM risk as non-stealth!
            float irNormal = g.RiskAt(45000, 0, RiskBands.General);
            float irStealth = g.RiskAt(45000, 0, RiskBands.General, stealthMask);
            Assert.Equal(irNormal, irStealth, 4);
            Assert.True(irStealth > 0.4f);
        }

        /// <summary>IC2: a T9K41 Boltstrike: missile 15 km, radar 17 km on 1 m2 at half the signal; a clean KR-67 (0.0015 m2) is seen from 6.7 km.</summary>
        private static RiskGrid Boltstrike(TerrainGrid terrain, out StampJob sam, out RiskMask ifrit, bool radarKnown = true)
        {
            var refAlt = new[] { 200f, 200f, 200f, 200f, 200f };
            var site = new SurfaceRadarSite(1, 0, 12f, 0, 17000f, 4f, 0.5f, 1f);
            sam = new StampJob
            {
                PkMax = 0.65f, FullFraction = 0.35f, FalloffExp = 1.2f, RadarAd = true, Terrain = terrain, BandRefAlt = refAlt,
                SkipOwnTerrainLos = true, OwnRadar = radarKnown ? site : default,
            };
            var det = new StampJob { DetectionOnly = true, RadarSite = site, Terrain = terrain, SiteY = 12f, BandRefAlt = refAlt };
            for (int b = 0; b < RiskBands.Count; b++)
            {
                sam.BandRange[b] = 15000f;
                det.BandRange[b] = 23800f;
            }
            var g = new RiskGrid(500f) { HasSurfaceRadars = true };
            var s = new RiskStamper();
            s.Enqueue(sam);
            s.Enqueue(det);
            s.RunAll(g);
            ifrit = new RiskMask
            {
                IgnoreAir = true, RcsFactor = ThreatModel.RcsRangeFactor(0.0015f), AircraftRcs = 0.0015f, RadarSites = new[] { sam },
                SurfaceRadars = new[] { site }, BandRefAlt = refAlt, Terrain = terrain,
            };
            return g;
        }

        [Theory]
        [InlineData(5750f, 0.5f, 0.66f)] // Ifrit #2143, tracker #157: the SAM fired from 5.8 km, the map said 0
        [InlineData(4250f, 0.6f, 0.66f)]
        [InlineData(7750f, 0f, 0.07f)] // the radar does not see it
        [InlineData(20250f, 0f, 0.04f)]
        public void AStealthAircraftIsInDangerWhereTheSamRadarSeesIt(float x, float min, float max)
        {
            RiskGrid g = Boltstrike(null, out _, out RiskMask ifrit);
            Assert.InRange(g.RiskAt(x, 100, RiskBands.Low, ifrit), min, max);
            Assert.InRange(g.EngagementAt(x, 100, RiskBands.Low, ifrit), min, max);
        }

        [Fact]
        public void AStealthAircraftBehindARidgeOrWithTheSamSuppressedIsSafe()
        {
            var h = new ushort[200 * 200];
            for (int i = 0; i < h.Length; i++)
            {
                h[i] = TerrainGrid.EncodeHeight(i % 200 >= 118 && i % 200 <= 122 ? 1500f : 0f); // a ridge at x = 2 km
            }
            var ridge = new TerrainGrid("ridge", -10000.0, -10000.0, 100f, 200, 200, h);
            RiskGrid g = Boltstrike(ridge, out _, out RiskMask hidden);
            Assert.InRange(g.RiskAt(4250, 100, RiskBands.Low, hidden), 0f, 0.07f);
            Assert.True(g.RiskAt(-4250, 100, RiskBands.Low, hidden) > 0.6f);

            g = Boltstrike(null, out StampJob sam, out RiskMask sead);
            sead.Add(sam);
            Assert.InRange(g.RiskAt(4250, 100, RiskBands.Low, sead), 0f, 0.04f);
        }

        [Fact]
        public void WithoutAKnownRadarTheMissileReachStillShrinks()
        {
            RiskGrid g = Boltstrike(null, out _, out RiskMask ifrit, radarKnown: false);
            Assert.InRange(g.RiskAt(4250, 100, RiskBands.Low, ifrit), 0f, 0.04f);
            Assert.True(g.RiskAt(1250, 100, RiskBands.Low, ifrit) > 0.2f);
        }

        [Fact]
        public void IrRiskScale_ScalesIrSamByIrIntensityAndFlares()
        {
            // Cold airframe (e.g. A-19 Brawler, IR=0.6) with 60 flares -> reduced IR SAM risk (~0.53x).
            float brawlerFull = ThreatModel.IrRiskScale(0.6f, 60);
            // Hot afterburner jet (e.g. FS-12 Revoker, IR=2.2) with 60 flares -> >= 1.0x.
            float jetFull = ThreatModel.IrRiskScale(2.2f, 60);
            // Out of flares -> higher IR SAM risk (1.35x) regardless of IR.
            float brawlerDry = ThreatModel.IrRiskScale(0.6f, 0);

            Assert.InRange(brawlerFull, 0.40f, 0.65f);
            Assert.True(jetFull >= 1.0f, $"jetFull={jetFull}");
            Assert.True(jetFull > brawlerFull);
            Assert.Equal(1.35f, brawlerDry, 3);

            var g = new RiskGrid(2000f);
            var stamper = new RiskStamper();
            var radarJob = new StampJob { X = 0, Z = 0, PkMax = 0.6f, FullFraction = 0.6f, RadarAd = true };
            radarJob.BandRange[RiskBands.General] = 20000f;
            var irJob = new StampJob { X = 40000, Z = 0, PkMax = 0.5f, FullFraction = 0.6f, IrAd = true };
            irJob.BandRange[RiskBands.General] = 10000f;
            stamper.Enqueue(radarJob);
            stamper.Enqueue(irJob);
            stamper.RunAll(g);

            var coldMask = new RiskMask { IrScale = brawlerFull };
            var jetMask = new RiskMask { IrScale = jetFull };
            var dryMask = new RiskMask { IrScale = brawlerDry };

            // O(1) IR scaling reduces IR SAM risk for cold+flared aircraft and raises it for hot jets / out of flares.
            float irBase = g.RiskAt(40000, 0, RiskBands.General);
            float irCold = g.RiskAt(40000, 0, RiskBands.General, coldMask);
            float irJet = g.RiskAt(40000, 0, RiskBands.General, jetMask);
            float irDry = g.RiskAt(40000, 0, RiskBands.General, dryMask);
            Assert.True(irCold < irBase * 0.70f, $"cold={irCold} base={irBase}");
            Assert.True(irJet >= irBase, $"jet={irJet} base={irBase}");
            Assert.True(irDry > irJet, $"dry={irDry} jet={irJet}");

            // Radar SAM risk is untouched by IrScale.
            float radarBase = g.RiskAt(0, 0, RiskBands.General);
            float radarCold = g.RiskAt(0, 0, RiskBands.General, coldMask);
            Assert.Equal(radarBase, radarCold, 4);
        }

        [Fact]
        public void EnemyAirbaseSituationalHazard_BlocksShortBombsAllowsCruiseMissiles()
        {
            var g = new RiskGrid(2000f);
            var stamper = new RiskStamper();
            var baseHazard = new StampJob { X = 0, Z = 0, PkMax = 0.30f, FullFraction = 0.5f };
            baseHazard.BandRange[RiskBands.Low] = 12000f;
            baseHazard.BandRange[RiskBands.General] = 16000f;
            stamper.Enqueue(baseHazard);
            stamper.RunAll(g);

            // Short-range 5 km bomb ring around enemy base is TooHot for ALR 0.25.
            Assert.True(AttackRisk.TooHot(g, new XZ(0, 0), new XZ(40000, 0), 5000f, 0.9f, RiskBands.Low, 0.25f, 12, out _));
            // Standoff 50 km cruise missile ring is completely clear.
            Assert.False(AttackRisk.TooHot(g, new XZ(0, 0), new XZ(60000, 0), 50000f, 0.9f, RiskBands.Low, 0.25f, 12, out _));

            // Pre-jam threshold at ~7 km (not 9 km).
            Assert.True(Pure.Brain.DefeatPlanner.ShouldJam(isArhPassive: true, dist: 6800f, tti: 7f));
            Assert.False(Pure.Brain.DefeatPlanner.ShouldJam(isArhPassive: true, dist: 8500f, tti: 7f));
        }

        [Fact]
        public void EngagementAt_IncludesAircraftAndRespectsIgnoreAirAndStealth()
        {
            var g = new RiskGrid(2000f);
            var s = new RiskStamper();
            var air = new StampJob { X = 0, Z = 0, PkMax = 0.35f, FullFraction = 0.5f, Air = true };
            air.BandRange[RiskBands.General] = 20000f;
            s.Enqueue(air);
            s.RunAll(g);
            g.BlendAir(0.83f);

            // Engagement layer now includes live enemy aircraft A-A envelope.
            Assert.Equal(0.35f, g.EngagementAt(0, 0, RiskBands.General), 4);
            // IgnoreAir mask removes aircraft from EngagementAt too.
            var adOnly = new RiskMask { IgnoreAir = true };
            Assert.Equal(0f, g.EngagementAt(0, 0, RiskBands.General, adOnly), 4);
            // Stealth RcsFactor reduces aircraft engagement risk identically to Combined.
            var stealth = new RiskMask { RcsFactor = 0.4f, RadarSites = Array.Empty<StampJob>() };
            float engStealth = g.EngagementAt(0, 0, RiskBands.General, stealth);
            float combStealth = g.RiskAt(0, 0, RiskBands.General, stealth);
            Assert.Equal(combStealth, engStealth, 4);
            Assert.True(engStealth < 0.35f && engStealth > 0.15f, $"engStealth={engStealth}");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MaskedHazardLeavesOnlyTheRealAirDefence(bool stealth)
        {
            var hazard = new StampJob { X = 0, Z = 0, PkMax = 0.30f, FullFraction = 0.5f };
            var gun = new StampJob { X = 6000, Z = 0, PkMax = 0.6f, FullFraction = 0.5f };
            hazard.BandRange[RiskBands.Nap] = 12000f;
            gun.BandRange[RiskBands.Nap] = 4000f;
            var both = new RiskGrid(2000f);
            var real = new RiskGrid(2000f);
            var s = new RiskStamper();
            s.Enqueue(hazard);
            s.Enqueue(gun);
            s.RunAll(both);
            s.Enqueue(gun.Copy());
            s.RunAll(real);

            RiskMask NewMask() => stealth ? new RiskMask { RcsFactor = 0.4f, RadarSites = Array.Empty<StampJob>() } : new RiskMask();
            RiskMask hidden = NewMask();
            hidden.Add(hazard);
            Assert.True(both.EngagementAt(0, 0, RiskBands.Nap, NewMask()) > 0.25f);
            for (double x = -13000; x <= 13000; x += 2000)
            {
                float want = real.EngagementAt(x, 0, RiskBands.Nap);
                Assert.Equal(want, both.EngagementAt(x, 0, RiskBands.Nap, hidden), 4);
                Assert.Equal(want, both.RiskAt(x, 0, RiskBands.Nap, hidden), 4);
            }
            Assert.True(real.EngagementAt(6000, 0, RiskBands.Nap) > 0.5f);
        }

        [Fact]
        public void AirborneRadar_StampsDetectionGatesGroundSamAndDecays()
        {
            var g = new RiskGrid(2000f);
            var s = new RiskStamper();
            float[] refAlt = RiskBands.Default.RefArray();

            // Ground radar SAM at (0, 0) with SkipOwnTerrainLos (gated by Detection network).
            var sam = new StampJob
            {
                X = 0, Z = 0, PkMax = 0.65f, FullFraction = 0.5f,
                RadarAd = true, SkipOwnTerrainLos = true,
            };
            sam.BandRange[RiskBands.Low] = 20000f;
            sam.BandRange[RiskBands.General] = 40000f;
            s.Enqueue(sam);
            s.RunAll(g);

            // With surface radar network active but NO radar detecting (10000, 0), SAM is gated down to MaskedRadarResidual.
            g.HasSurfaceRadars = true;
            float maskedRisk = g.RiskAt(10000, 0, RiskBands.Low);
            Assert.True(maskedRisk < 0.10f, $"maskedRisk={maskedRisk}");
            Assert.Equal(0f, g.DetectionAt(10000, 0, RiskBands.Low));

            // Now an enemy AWACS orbits at 7000 m ASL nearby and illuminates (10000, 0).
            var awacs = new SurfaceRadarSite(77, 10000, 7000f, -15000, maxRange: 80000f, maxSignal: 5f, minSignal: 0.2f, clutterFactor: 0.4f, "Medusa", 1.0f);
            var detJob = new StampJob
            {
                X = awacs.X, Z = awacs.Z, Air = true, AirDetection = true,
                RadarSite = awacs, SiteY = awacs.Y, BandRefAlt = refAlt,
            };
            detJob.BandRange[RiskBands.Low] = 90000f;
            detJob.BandRange[RiskBands.General] = 90000f;
            s.Enqueue(detJob);
            s.RunAll(g);
            g.BlendAir(0.83f, 0.35f);
            g.HasAirRadars = true;

            float det = g.DetectionAt(10000, 0, RiskBands.Low);
            Assert.True(det > 0.50f, $"awacs det={det}");
            // AWACS datalink opens the ground Radar SAM gate!
            float gatedRisk = g.RiskAt(10000, 0, RiskBands.Low);
            Assert.True(gatedRisk > 0.45f, $"gatedRisk={gatedRisk}");

            // When AWACS leaves, AirDet decays quickly at airDetMemory (0.35).
            g.BlendAir(0.83f, 0.35f);
            Assert.Equal(det * 0.35f, g.DetectionAt(10000, 0, RiskBands.Low), 3);
        }

        [Fact]
        public void HazardIds_AreUniquePerClusterAndStablePerAirbase()
        {
            var seen = new System.Collections.Generic.HashSet<uint>();
            for (int cx = -10; cx < 10; cx++)
            {
                for (int cz = -10; cz < 10; cz++)
                {
                    uint id = HazardIds.Cluster(cx, cz);
                    Assert.True(HazardIds.IsHazard(id));
                    Assert.True(seen.Add(id), $"duplicate id for ({cx}, {cz})");
                }
            }

            var ids = new HazardIds();
            uint a = ids.Airbase("a");
            uint b = ids.Airbase("b");
            uint c = ids.Airbase("c");
            Assert.True(seen.Add(a) && seen.Add(b) && seen.Add(c));
            Assert.True(HazardIds.IsHazard(a));

            // Next collect after base "a" was lost: the others keep their ids, a new base gets a new one.
            Assert.Equal(b, ids.Airbase("b"));
            Assert.Equal(c, ids.Airbase("c"));
            Assert.True(seen.Add(ids.Airbase("d")));
        }

        private static StampJob SurfaceRadarJob(uint id, double x)
        {
            var site = new SurfaceRadarSite(id, x, 20f, 0, maxRange: 60000f, maxSignal: 4f, minSignal: 0.6f, clutterFactor: 0.5f, "Radar");
            var j = new StampJob
            {
                X = site.X, Z = site.Z, DetectionOnly = true, RadarSite = site, SiteY = site.Y,
                BandRefAlt = RiskBands.Default.RefArray(),
            };
            for (int b = 0; b < RiskBands.Count; b++)
            {
                j.BandRange[b] = 60000f;
            }
            return j;
        }

        [Fact]
        public void SurfaceRadar_DetectionReturnsAfterJammingAndOtherRadarSurvivesRemoval()
        {
            var g = new RiskGrid(2000f);
            var s = new RiskStamper();
            StampJob first = SurfaceRadarJob(1, 0);
            s.Enqueue(first);
            s.RunAll(g);
            float before = g.DetectionAt(8000, 0, RiskBands.General);
            Assert.True(before > 0.5f, $"before={before}");

            // Jammed, then unjammed: a finished job does nothing when queued again, a copy stamps the same disc.
            s.Enqueue(first.Inverse());
            s.RunAll(g);
            Assert.Equal(0f, g.DetectionAt(8000, 0, RiskBands.General));
            StampJob again = first.Copy();
            s.Enqueue(again);
            s.RunAll(g);
            Assert.Equal(before, g.DetectionAt(8000, 0, RiskBands.General), 4);

            // Losing the first radar later must leave the coverage of a second one alone.
            s.Enqueue(SurfaceRadarJob(2, 16000));
            s.Enqueue(again.Inverse());
            s.RunAll(g);
            Assert.Equal(before, g.DetectionAt(8000, 0, RiskBands.General), 3);
        }

        [Fact]
        public void AirborneRadar_LiveStealthDetectionAndDirectionalScale()
        {
            var fighterRadar = new SurfaceRadarSite(88, 0, 5000f, 0, maxRange: 50000f, maxSignal: 4f, minSignal: 0.3f, clutterFactor: 0.6f, "Revoker", 0.75f);
            var awacsRadar = new SurfaceRadarSite(89, 0, 5000f, 0, maxRange: 50000f, maxSignal: 4f, minSignal: 0.3f, clutterFactor: 0.6f, "Medusa", 1.0f);

            float dFighter = RadarDetection.SiteDetection(in fighterRadar, 15000, 3000f, 0, 3000f, 1.0f, 11f, null);
            float dAwacs = RadarDetection.SiteDetection(in awacsRadar, 15000, 3000f, 0, 3000f, 1.0f, 11f, null);
            Assert.True(dAwacs > 0.90f, $"dAwacs={dAwacs}");
            Assert.Equal(dAwacs * 0.75f, dFighter, 3);

            // RiskMask.LiveDetectionAt evaluates AirRadars for stealth aircraft.
            var mask = new RiskMask
            {
                AirRadars = new[] { awacsRadar },
                BandRefAlt = RiskBands.Default.RefArray(),
                AircraftRcs = 0.01f,
            };
            float liveNear = mask.LiveDetectionAt(10000, 0, RiskBands.General);
            float liveFar = mask.LiveDetectionAt(60000, 0, RiskBands.General);
            Assert.True(liveNear > 0.30f, $"liveNear={liveNear}");
            Assert.Equal(0f, liveFar);
        }

        [Fact]
        public void AircraftBandRange_CapsExtraRangeForShortGunOnlyAircraft()
        {
            // 2 km gun-only helo/prop should NOT project a 12 km General-band bubble.
            float gunHigh = ThreatModel.AircraftBandRange(2000f, 10000f, RiskBands.General);
            Assert.Equal(4000f, gunHigh, 1);

            // 45 km BVR fighter still gets full +10 km extra range at the General band.
            float bvrHigh = ThreatModel.AircraftBandRange(45000f, 10000f, RiskBands.General);
            Assert.Equal(55000f, bvrHigh, 1);
        }

        [Fact]
        public void AircraftEngagement_RespectsTerrainDemLos()
        {
            // Build a 10 km × 10 km flat DEM with a 1000 m ridge at x = 0 blocking Low-band LOS (150 m) but not General (5000 m).
            int w = 100, h = 100;
            var heights = new ushort[w * h];
            for (int z = 0; z < h; z++)
            {
                for (int x = 48; x <= 52; x++)
                {
                    heights[z * w + x] = 10000; // 1000 m ASL ridge
                }
            }
            var dem = new TerrainGrid("test", -5000.0, -5000.0, 100f, w, h, heights);
            var g = new RiskGrid(500f);
            var s = new RiskStamper();
            var fighter = new StampJob
            {
                X = -2500, Z = 0, PkMax = 0.40f, FullFraction = 0.5f,
                Air = true, Terrain = dem, SiteY = 300f,
                BandRefAlt = RiskBands.Default.RefArray(),
                EarthCurvature = false,
            };
            fighter.BandRange[RiskBands.Low] = 10000f;
            fighter.BandRange[RiskBands.General] = 10000f;
            s.Enqueue(fighter);
            s.RunAll(g);
            g.BlendAir(0.83f);

            // On the fighter's side of the ridge: Low band is hot.
            Assert.True(g.EngagementAt(-1500, 0, RiskBands.Low) > 0.20f);
            // Behind the 1500 m ridge: Low band is terrain-masked (0), while General (5000 m) is unobstructed.
            Assert.Equal(0f, g.EngagementAt(2500, 0, RiskBands.Low));
            Assert.True(g.EngagementAt(2500, 0, RiskBands.General) > 0.20f);
        }

        private static int Choose(int committed, bool preferVeryHigh, params (int Band, float Max)[] searched)
        {
            var o = new BandOption[searched.Length];
            for (int i = 0; i < o.Length; i++)
            {
                o[i] = new BandOption(searched[i].Band, searched[i].Max, searched[i].Max >= 0f); // negative = no route
            }
            int pick = AltBandPolicy.ChooseBand(o, o.Length, 0.42f, committed, preferVeryHigh);
            return pick < 0 ? -1 : o[pick].Band;
        }

        [Fact]
        public void ChooseBand_FliesAsLowAsItIsSafe()
        {
            Assert.Equal(RiskBands.Nap, Choose(-1, false, (RiskBands.Nap, 0.30f), (RiskBands.Low, 0.05f)));
            Assert.Equal(RiskBands.Low, Choose(-1, false, (RiskBands.Nap, 0.60f), (RiskBands.Low, 0.30f), (RiskBands.General, 0f)));
            Assert.Equal(RiskBands.General, Choose(-1, false, (RiskBands.Low, 0.60f), (RiskBands.Mask, 0.55f), (RiskBands.General, 0.10f)));
            Assert.Equal(RiskBands.Mask, Choose(-1, false, (RiskBands.Low, -1f), (RiskBands.Mask, 0.20f)));
            Assert.Equal(-1, Choose(-1, false, (RiskBands.Low, -1f)));
        }

        [Fact]
        public void ChooseBand_AllHot_ClimbsOnlyForAClearGain()
        {
            Assert.Equal(RiskBands.Low, Choose(-1, false, (RiskBands.Low, 0.60f), (RiskBands.Mask, 0.55f)));
            Assert.Equal(RiskBands.Mask, Choose(-1, false, (RiskBands.Low, 0.70f), (RiskBands.Mask, 0.55f)));
        }

        [Fact]
        public void ChooseBand_HoldsItsBandAtTheLimitButComesDownWhenLowIsSafe()
        {
            Assert.Equal(RiskBands.General, Choose(RiskBands.General, false, (RiskBands.Low, 0.40f), (RiskBands.General, 0.10f)));
            Assert.Equal(RiskBands.Low, Choose(RiskBands.General, false, (RiskBands.Low, 0.20f), (RiskBands.General, 0.10f)));
            Assert.Equal(RiskBands.Mask, Choose(RiskBands.Mask, false, (RiskBands.Low, 0.50f), (RiskBands.Mask, 0.55f)));
        }

        private static int ChooseHigh(int committed, params (int Band, float Max)[] searched)
        {
            var o = new BandOption[searched.Length];
            for (int i = 0; i < o.Length; i++)
            {
                o[i] = new BandOption(searched[i].Band, searched[i].Max, searched[i].Max >= 0f);
            }
            int pick = AltBandPolicy.ChooseBandHighFirst(o, o.Length, 0.42f, committed);
            return pick < 0 ? -1 : o[pick].Band;
        }

        [Fact]
        public void ChooseBandHighFirst_FliesHighOnlyWhileItIsSafe()
        {
            Assert.Equal(RiskBands.VeryHigh, ChooseHigh(-1, (RiskBands.VeryHigh, 0.30f), (RiskBands.General, -1f), (RiskBands.Low, -1f)));
            Assert.Equal(RiskBands.General, ChooseHigh(-1, (RiskBands.VeryHigh, 0.60f), (RiskBands.General, 0.35f), (RiskBands.Low, 0.05f)));
            Assert.Equal(RiskBands.Low, ChooseHigh(-1, (RiskBands.VeryHigh, 0.60f), (RiskBands.General, 0.80f), (RiskBands.Low, 0.10f)));
            Assert.Equal(-1, ChooseHigh(-1, (RiskBands.General, -1f), (RiskBands.Low, -1f)));
        }

        [Fact]
        public void ChooseBandHighFirst_AllHot_GoesLowOnANearTieButHoldsItsBand()
        {
            Assert.Equal(RiskBands.Low, ChooseHigh(-1, (RiskBands.General, 0.55f), (RiskBands.Low, 0.60f)));
            Assert.Equal(RiskBands.General, ChooseHigh(-1, (RiskBands.General, 0.50f), (RiskBands.Low, 0.90f)));
            Assert.Equal(RiskBands.General, ChooseHigh(RiskBands.General, (RiskBands.General, 0.45f), (RiskBands.Low, 0.48f)));
            // From low back up only with a margin.
            Assert.Equal(RiskBands.Low, ChooseHigh(RiskBands.Low, (RiskBands.General, 0.40f), (RiskBands.Low, 0.20f)));
            Assert.Equal(RiskBands.General, ChooseHigh(RiskBands.Low, (RiskBands.General, 0.30f), (RiskBands.Low, 0.20f)));
        }

        [Fact]
        public void HighSead_IsForBigPlanesWithAradsOnly()
        {
            Assert.True(AltBandPolicy.IsHighSead(true, true, 8, 12f));
            Assert.False(AltBandPolicy.IsHighSead(true, true, 8, 9f));   // a fighter
            Assert.False(AltBandPolicy.IsHighSead(true, false, 8, 14f)); // strike, SOJ, AWACS
            Assert.False(AltBandPolicy.IsHighSead(true, true, 0, 14f));  // no ARAD left
            Assert.False(AltBandPolicy.IsHighSead(false, true, 8, 14f));
        }

        [Fact]
        public void HighSead_VeryHighNeedsCeilingAndALongLegButNoStealth()
        {
            Assert.True(AltBandPolicy.CanHighSeadVeryHigh(17900f, RiskBands.DefaultGeneralTop, 90000.0, 14600f));
            Assert.False(AltBandPolicy.CanHighSeadVeryHigh(17900f, RiskBands.DefaultGeneralTop, 68900.0, 14600f)); // tracker #52: no way to climb that
            Assert.False(AltBandPolicy.CanHighSeadVeryHigh(14500f, RiskBands.DefaultGeneralTop, 90000.0, 14600f));
            Assert.False(AltBandPolicy.CanHighSeadVeryHigh(17900f, RiskBands.DefaultGeneralTop, 50000.0, 1000f));
        }

        [Theory]
        [InlineData(0.10f, 0.08f, RiskBands.VeryHigh)] // both safe: the climb goes on
        [InlineData(0.57f, 0.46f, RiskBands.VeryHigh)] // low a little safer, not enough to win
        [InlineData(0.55f, 0.10f, RiskBands.Low)]      // low clearly safer
        public void ChooseBand_CommittedVeryHighStays(float veryHigh, float low, int expected)
        {
            Assert.Equal(expected, Choose(RiskBands.VeryHigh, false, (RiskBands.Low, low), (RiskBands.VeryHigh, veryHigh)));
        }

        [Fact]
        public void ChooseBand_StealthStrikerPrefersSafeVeryHigh()
        {
            Assert.Equal(RiskBands.VeryHigh, Choose(-1, true, (RiskBands.Low, 0.08f), (RiskBands.VeryHigh, 0.05f)));
            Assert.Equal(RiskBands.Low, Choose(-1, false, (RiskBands.Low, 0.08f), (RiskBands.VeryHigh, 0.05f)));
            Assert.Equal(RiskBands.Low, Choose(-1, true, (RiskBands.Low, 0.05f), (RiskBands.VeryHigh, 0.60f)));
        }

        [Fact]
        public void AltBandPolicy_ApproachPoint_HoldsBandUntilTerminalRadius()
        {
            var self = new XZ(0, 0);
            var goal = new XZ(60000, 0);
            XZ wp = AltBandPolicy.ApproachPoint(self, goal, terminalRadius: 12000f);
            // Placed inside terminalRadius (6 km short of goal, i.e. x = 54000) instead of 30 km midpoint.
            Assert.Equal(54000.0, wp.X, 1);
            Assert.Equal(0.0, wp.Z, 1);
        }
    }
}

using System;
using System.IO;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    public class TerrainTests
    {
        private static TerrainGrid MakeFlat(int w, int h, float cell, float elevMeters, double ox = -5000, double oz = -5000)
        {
            var data = new ushort[w * h];
            ushort raw = TerrainGrid.EncodeHeight(elevMeters);
            for (int i = 0; i < data.Length; i++) data[i] = raw;
            return new TerrainGrid("TestFlat", ox, oz, cell, w, h, data);
        }

        private static TerrainGrid MakeRidge(int w, int h, float cell, float ridgeX, float halfWidth, float peakMeters, double ox = -10000, double oz = -10000)
        {
            var data = new ushort[w * h];
            for (int iz = 0; iz < h; iz++)
            {
                for (int ix = 0; ix < w; ix++)
                {
                    double x = ox + (ix + 0.5) * cell;
                    double dx = Math.Abs(x - ridgeX);
                    float elev = dx < halfWidth ? peakMeters * (float)(1.0 - dx / halfWidth) : 0f;
                    data[iz * w + ix] = TerrainGrid.EncodeHeight(elev);
                }
            }
            return new TerrainGrid("TestRidge", ox, oz, cell, w, h, data);
        }

        [Fact]
        public void BilinearSamplingAndBounds()
        {
            var data = new ushort[4];
            data[0] = TerrainGrid.EncodeHeight(0f);
            data[1] = TerrainGrid.EncodeHeight(100f);
            data[2] = TerrainGrid.EncodeHeight(200f);
            data[3] = TerrainGrid.EncodeHeight(300f);
            var g = new TerrainGrid("Quad", 0, 0, 100f, 2, 2, data);

            Assert.InRange(g.SampleHeight(50, 50), -0.1f, 0.1f);
            Assert.InRange(g.SampleHeight(150, 50), 99.9f, 100.1f);
            Assert.InRange(g.SampleHeight(100, 100), 149.9f, 150.1f);
            Assert.Equal(0f, g.SampleHeight(-1000, -1000));
            Assert.Equal(300f, g.MaxHeight, 1);
        }

        [Fact]
        public void LineOfSightBlockedByMountainRidge()
        {
            // 1000 m mountain ridge along X = 0 (width 2 km)
            TerrainGrid g = MakeRidge(200, 200, 100f, ridgeX: 0f, halfWidth: 1000f, peakMeters: 1000f);

            // Low radar on west (-5000, 30, 0) cannot see low target on east (+5000, 200, 0)
            Assert.False(g.HasLineOfSight(-5000, 30f, 0, 5000, 200f, 0, earthCurvature: false));

            // High target on east (+5000, 2500, 0) clears the 1000 m ridge
            Assert.True(g.HasLineOfSight(-5000, 30f, 0, 5000, 2500f, 0, earthCurvature: false));
        }

        [Fact]
        public void EarthCurvatureBlocksOverTheHorizonLowTarget()
        {
            // Flat ocean (0 m) over 100 km
            TerrainGrid g = MakeFlat(100, 100, 1000f, 0f, ox: -50000, oz: -50000);

            // Radar at 20 m (horizon ~16 km), target at 100 m (horizon ~35.7 km) -> combined horizon ~51.7 km
            Assert.False(g.HasLineOfSight(-40000, 20f, 0, 40000, 100f, 0, earthCurvature: true));
            // Same geometry without Earth curvature is clear
            Assert.True(g.HasLineOfSight(-40000, 20f, 0, 40000, 100f, 0, earthCurvature: false));
            // High target (3000 m, horizon ~195 km) is visible at 80 km even with curvature
            Assert.True(g.HasLineOfSight(-40000, 20f, 0, 40000, 3000f, 0, earthCurvature: true));
        }

        [Fact]
        public void BlockingRidgeHeightDetectsDirectAndAllowsLoftedShot()
        {
            TerrainGrid g = MakeRidge(200, 200, 100f, ridgeX: 0f, halfWidth: 800f, peakMeters: 900f);

            // Direct shot at 300 m ASL across a 900 m ridge is blocked and returns required pop-up altitude > 900 m
            float reqDirect = g.BlockingRidgeHeight(-5000, 300f, 0, 5000, 300f, 0, loftPeakMeters: 0f, clearanceMeters: 50f);
            Assert.True(reqDirect > 900f, "Expected pop-up altitude above 900 m ridge, got " + reqDirect);

            // Lofted shot (+1200 m peak over midpoint) clears the 900 m ridge cleanly
            float reqLoft = g.BlockingRidgeHeight(-5000, 300f, 0, 5000, 300f, 0, loftPeakMeters: 1200f, clearanceMeters: 50f);
            Assert.Equal(0f, reqLoft);
        }

        [Fact]
        public void ScimitarIsNotSentIntoARidgeThatAScytheClears()
        {
            // Tracker #58: 27 km shot at 100 m, a 500 m ridge 6 km ahead.
            TerrainGrid g = MakeRidge(400, 200, 100f, ridgeX: -7500f, halfWidth: 600f, peakMeters: 500f);
            float Required(float loft, float ownY) => g.BlockingRidgeHeight(-13500, ownY, 0, 13500, 100f, 0, LaunchRules.LoftPeak(27000f, loft), 50f);

            Assert.Equal(0f, Required(0.7f, 100f));
            float scimitar = Required(0.1f, 100f);
            Assert.True(scimitar > 400f, "got " + scimitar);
            Assert.Equal(0f, Required(0.1f, scimitar + 1f));
        }

        [Fact]
        public void ScytheIsNotSentIntoARidgeAboveItsRealArc()
        {
            // Tracker #58, CS5: 29 km shot; a 850 m ridge 8.5 km ahead. The old arc (1360 m) cleared it, the measured one (850 m) does not.
            TerrainGrid g = MakeRidge(400, 200, 100f, ridgeX: -6000f, halfWidth: 600f, peakMeters: 850f);
            float Required(float ownY) => g.BlockingRidgeHeight(-14500, ownY, 0, 14500, 100f, 0, LaunchRules.LoftPeak(29000f, 0.7f), LaunchRules.PathClearance(true, 29000f, 0.7f));

            float required = Required(100f);
            Assert.True(required > 100f, "got " + required);
            Assert.Equal(0f, Required(required + 1f));
        }

        [Theory]
        [InlineData(true, 11000f, 0.7f, 35f)]
        [InlineData(true, 20000f, 0.7f, 25f)]
        [InlineData(true, 20000f, 0.1f, 50f)]
        [InlineData(true, 20000f, 0.3f, 50f)]
        [InlineData(false, 20000f, 0f, 35f)]
        public void PathClearanceFollowsTheMissile(bool radar, float range, float loft, float clearance)
        {
            Assert.Equal(clearance, LaunchRules.PathClearance(radar, range, loft));
        }

        [Theory]
        [InlineData(11000f, 0.7f, 0f)]
        [InlineData(13000f, 0.7f, 200f)]
        [InlineData(27000f, 0.7f, 750f)]
        [InlineData(27000f, 0.1f, 171.4f)]
        [InlineData(13000f, 0.1f, 50f)]
        [InlineData(27000f, 0.3f, 364.3f)]
        [InlineData(27000f, 0.05f, 85.7f)]
        [InlineData(90000f, 0.7f, 3200f)]
        [InlineData(27000f, 0f, 0f)]
        [InlineData(27000f, 2f, 750f)]
        public void LoftPeakFollowsTheMissile(float range, float loft, float peak)
        {
            Assert.Equal(peak, LaunchRules.LoftPeak(range, loft), 0);
        }

        [Fact]
        public void RidgeCloseToTheTargetNeedsAHighLaunch()
        {
            // The ridge is in the last 10 % of the path: its own height is not enough to see over it.
            TerrainGrid g = MakeRidge(400, 200, 100f, ridgeX: 0f, halfWidth: 300f, peakMeters: 300f);
            float req = g.BlockingRidgeHeight(-15000, 200f, 0, 1000, 100f, 0, loftPeakMeters: 0f, clearanceMeters: 50f);
            Assert.True(req > 2000f, "got " + req);
            Assert.Equal(0f, g.BlockingRidgeHeight(-15000, req + 1f, 0, 1000, 100f, 0, loftPeakMeters: 0f, clearanceMeters: 50f));
        }

        /// <summary>Five 100 m cells along X; only the cell [100, 200) has a 100 m ridge.</summary>
        private static TerrainGrid OneCellRidge()
        {
            var data = new ushort[5];
            data[1] = TerrainGrid.EncodeHeight(100f);
            return new TerrainGrid("OneCell", 0, 0, 100f, 5, 1, data);
        }

        [Fact]
        public void LineOfSightUsesTheRayHeightInsideTheCell()
        {
            TerrainGrid g = OneCellRidge();
            // Ray 0 -> 200 m over 400 m: 75 m high in the middle of the ridge cell, below the 100 m ridge.
            Assert.False(g.HasLineOfSight(10, 0f, 50, 410, 200f, 50, false));
            Assert.False(g.HasLineOfSight(410, 200f, 50, 10, 0f, 50, false));
            // Ray 0 -> 330 m: about 115 m high there, clear both ways (one cell earlier it is still at 37 m).
            Assert.True(g.HasLineOfSight(10, 0f, 50, 410, 330f, 50, false));
            Assert.True(g.HasLineOfSight(410, 330f, 50, 10, 0f, 50, false));
        }

        [Fact]
        public void LineOfSightIsTheSameInBothDirections()
        {
            var rnd = new Random(37);
            const int n = 60;
            var data = new ushort[n * n];
            for (int i = 0; i < data.Length; i++) data[i] = TerrainGrid.EncodeHeight((float)rnd.NextDouble() * 400f);
            var g = new TerrainGrid("Rough", 0, 0, 100f, n, n, data);
            int blocked = 0, different = 0;
            for (int i = 0; i < 5000; i++)
            {
                double ax = rnd.NextDouble() * 6000, az = rnd.NextDouble() * 6000, bx = rnd.NextDouble() * 6000, bz = rnd.NextDouble() * 6000;
                float ay = (float)rnd.NextDouble() * 900f, by = (float)rnd.NextDouble() * 900f;
                bool there = g.HasLineOfSight(ax, ay, az, bx, by, bz);
                if (!there) blocked++;
                if (there != g.HasLineOfSight(bx, by, bz, ax, ay, az)) different++;
            }
            Assert.InRange(blocked, 500, 4500);
            Assert.Equal(0, different);
        }

        [Fact]
        public void BlockingRidgeHeightUsesTheTrajectoryHeightInsideTheCell()
        {
            TerrainGrid g = OneCellRidge();
            // 115 m high over the 100 m ridge: clear with a 5 m margin, both climbing and descending.
            Assert.Equal(0f, g.BlockingRidgeHeight(10, 0f, 50, 410, 330f, 50, 0f, 5f, 50f));
            Assert.Equal(0f, g.BlockingRidgeHeight(410, 330f, 50, 10, 0f, 50, 0f, 5f, 50f));
            // 75 m high over it: blocked both ways.
            Assert.True(g.BlockingRidgeHeight(10, 0f, 50, 410, 200f, 50, 0f, 5f, 50f) > 0f);
            Assert.True(g.BlockingRidgeHeight(410, 200f, 50, 10, 0f, 50, 0f, 5f, 50f) > 0f);
        }

        [Fact]
        public void TerrainFileRoundTripPreservesHeights()
        {
            TerrainGrid orig = MakeRidge(64, 48, 100f, ridgeX: -2000f, halfWidth: 1500f, peakMeters: 1423.4f, ox: -6400, oz: -4800);
            using var ms = new MemoryStream();
            TerrainFile.Save(ms, orig);
            ms.Position = 0;

            Assert.True(TerrainFile.TryLoad(ms, out TerrainGrid loaded, out string err), err);
            Assert.Equal(orig.MapName, loaded.MapName);
            Assert.Equal(orig.Width, loaded.Width);
            Assert.Equal(orig.Height, loaded.Height);
            Assert.Equal(orig.CellSize, loaded.CellSize);
            Assert.Equal(orig.OriginX, loaded.OriginX);
            Assert.Equal(orig.OriginZ, loaded.OriginZ);
            Assert.Equal(orig.RawData.Length, loaded.RawData.Length);
            for (int i = 0; i < orig.RawData.Length; i++)
            {
                Assert.Equal(orig.RawData[i], loaded.RawData[i]);
            }
        }

        [Fact]
        public void RiskStamperCarvesMountainShadowAndRouterUsesValley()
        {
            // Mountain ridge along X = 0 (1200 m peak), with a 4 km wide low valley pass at Z in [6000, 10000].
            int w = 240, h = 240;
            float cell = 100f;
            double ox = -12000, oz = -12000;
            var data = new ushort[w * h];
            for (int iz = 0; iz < h; iz++)
            {
                double z = oz + (iz + 0.5) * cell;
                for (int ix = 0; ix < w; ix++)
                {
                    double x = ox + (ix + 0.5) * cell;
                    bool inPass = z >= 6000 && z <= 10000;
                    float elev = !inPass && Math.Abs(x) < 1200 ? 1200f : 0f;
                    data[iz * w + ix] = TerrainGrid.EncodeHeight(elev);
                }
            }
            var dem = new TerrainGrid("ValleyTest", ox, oz, cell, w, h, data);

            // SAM placed west of ridge at (-4000, 0) with 15 km Low-band reach.
            var grid = new RiskGrid(1000f);
            var stamper = new RiskStamper();
            var job = new StampJob
            {
                X = -4000,
                Z = 0,
                PkMax = 0.6f,
                FullFraction = 0.6f,
                RadarAd = true,
                Terrain = dem,
                SiteY = 0f,
                BandRefAlt = RiskBands.Default.RefArray(),
                EarthCurvature = true,
            };
            job.BandRange[RiskBands.Low] = 15000f;
            job.BandRange[RiskBands.General] = 15000f;
            stamper.Enqueue(job);
            stamper.RunAll(grid);

            // Cell east of the 1200 m ridge (+4000, 0) must be shadowed (0 risk) on Low band,
            // while the General band (5000 m AGL) sees right over the 1200 m mountain!
            Assert.Equal(0f, grid.RiskAt(4000, 0, RiskBands.Low));
            Assert.True(grid.RiskAt(4000, 0, RiskBands.General) > 0.3f);

            // Unstamp removes all cells cleanly without drift.
            stamper.Enqueue(job.Inverse());
            stamper.RunAll(grid);
            Assert.Equal(0f, grid.RiskAt(-2000, 0, RiskBands.Low));
            Assert.Equal(0f, grid.RiskAt(4000, 0, RiskBands.General));
        }

        [Fact]
        public void RadarDetectionRespectsMountainClutterAndStealthRcs()
        {
            TerrainGrid ridge = MakeRidge(200, 200, 100f, ridgeX: 0f, halfWidth: 1000f, peakMeters: 1000f);
            var radar = new SurfaceRadarSite(1, -5000, 25f, 0, maxRange: 60000f, maxSignal: 4f, minSignal: 1.0f, clutterFactor: 1.0f, "Radar");

            // Low target behind 1000 m mountain is completely undetected (0).
            float behind = RadarDetection.SiteDetection(in radar, 5000, 150f, 0, 150f, 1.0f, 11f, ridge, true);
            Assert.Equal(0f, behind);

            // High target above the ridge is strongly detected.
            float high = RadarDetection.SiteDetection(in radar, 5000, 2500f, 0, 2500f, 1.0f, 11f, ridge, true);
            Assert.True(high > 0.7f, "Expected strong detection above ridge, got " + high);

            // Over flat terrain, stealth aircraft (RCS 0.05) is undetected at 40 km where a 1.0 m^2 jet is detected.
            TerrainGrid flat = MakeFlat(120, 120, 1000f, 0f, ox: -60000, oz: -60000);
            float nonStealth = RadarDetection.SiteDetection(in radar, 35000, 3000f, 0, 3000f, 1.0f, 11f, flat, true);
            float stealth = RadarDetection.SiteDetection(in radar, 35000, 3000f, 0, 3000f, 0.05f, 11f, flat, true);
            Assert.True(nonStealth > 0.35f, "Non-stealth should be detected at 40 km");
            Assert.Equal(0f, stealth);
        }

        [Fact]
        public void EngagementAndDetectionSplitGatesRadarSamAndKeepsSpaagRed()
        {
            TerrainGrid ridge = MakeRidge(240, 240, 100f, ridgeX: 0f, halfWidth: 1000f, peakMeters: 1200f, ox: -12000, oz: -12000);
            var grid = new RiskGrid(1000f);
            var stamper = new RiskStamper();
            float[] refs = RiskBands.Default.RefArray();

            // 1. Radar SAM at (-4000, 0) with 20 km engagement envelope (SkipOwnTerrainLos = true -> gated by Detection).
            var samJob = new StampJob
            {
                X = -4000,
                Z = 0,
                PkMax = 0.65f,
                FullFraction = ThreatModel.CoreFractionOf(ThreatClass.SamRadar, 0.35f),
                FalloffExp = ThreatModel.FalloffOf(ThreatClass.SamRadar),
                RadarAd = true,
                Terrain = ridge,
                SiteY = 0f,
                BandRefAlt = refs,
                SkipOwnTerrainLos = true,
            };
            samJob.BandRange[RiskBands.Low] = 20000f;
            samJob.BandRange[RiskBands.General] = 20000f;
            stamper.Enqueue(samJob);

            // 2. SAM's own surface radar at (-4000, 20, 0).
            var samRadar = new SurfaceRadarSite(10, -4000, 20f, 0, 50000f, 4f, 0.6f, 1.0f, "SAMRadar");
            var detJob = new StampJob
            {
                X = samRadar.X,
                Z = samRadar.Z,
                DetectionOnly = true,
                RadarSite = samRadar,
                Terrain = ridge,
                SiteY = samRadar.Y,
                BandRefAlt = refs,
            };
            detJob.BandRange[RiskBands.Low] = 50000f;
            detJob.BandRange[RiskBands.General] = 50000f;
            stamper.Enqueue(detJob);
            grid.HasSurfaceRadars = true;

            // 3. SPAAG at (4000, 6000) east of ridge: very red close up, steep decay with distance.
            var spaagJob = new StampJob
            {
                X = 4000,
                Z = 6000,
                PkMax = 0.78f,
                FullFraction = ThreatModel.CoreFractionOf(ThreatClass.Gun, 0.35f),
                FalloffExp = ThreatModel.FalloffOf(ThreatClass.Gun),
                Terrain = ridge,
                SiteY = 0f,
                BandRefAlt = refs,
            };
            spaagJob.BandRange[RiskBands.Low] = 4500f;
            stamper.Enqueue(spaagJob);
            stamper.RunAll(grid);

            // Behind the 1200 m ridge at (+4000, 0) Low band:
            // Engagement is high, Detection is 0, Combined Risk drops to tiny residual (< 0.08, never blocks strike ALR 0.42).
            Assert.True(grid.EngagementAt(4000, 0, RiskBands.Low) > 0.30f);
            Assert.Equal(0f, grid.DetectionAt(4000, 0, RiskBands.Low));
            float maskedCombined = grid.RiskAt(4000, 0, RiskBands.Low);
            Assert.InRange(maskedCombined, 0.01f, 0.08f);

            // SPAAG at (4000, 6000) is very red close up (> 0.70) and much lower near max range (3500 m away).
            float spaagClose = grid.RiskAt(4000, 6000, RiskBands.Low);
            float spaagFar = grid.RiskAt(4000, 9500, RiskBands.Low);
            Assert.True(spaagClose >= 0.70f, "SPAAG close-up should be very red, got " + spaagClose);
            Assert.True(spaagFar < 0.25f, "SPAAG should decay steeply with range, got " + spaagFar);

            // Cooperative hilltop Radar Station at (0, 1250, 0) illuminates (+4000, 0): Combined Risk jumps back up!
            var hillRadar = new SurfaceRadarSite(11, 0, 1250f, 0, 60000f, 4f, 0.5f, 0.8f, "HillRadar");
            var hillJob = new StampJob
            {
                X = hillRadar.X,
                Z = hillRadar.Z,
                DetectionOnly = true,
                RadarSite = hillRadar,
                Terrain = ridge,
                SiteY = hillRadar.Y,
                BandRefAlt = refs,
            };
            hillJob.BandRange[RiskBands.Low] = 60000f;
            stamper.Enqueue(hillJob);
            stamper.RunAll(grid);

            Assert.True(grid.DetectionAt(4000, 0, RiskBands.Low) > 0.35f);
            Assert.True(grid.RiskAt(4000, 0, RiskBands.Low) > 0.25f);
        }

        [Fact]
        public void TerrainEvasionFindsReachableRidgeAndDetectsAlreadyMasked()
        {
            TerrainGrid ridge = MakeRidge(240, 240, 100f, ridgeX: 0f, halfWidth: 900f, peakMeters: 1100f, ox: -12000, oz: -12000);

            // Bot just east of the ridge at (1800, 1400, 0), missile incoming from west (-6000, 600, 0) with 8 s TTI.
            // Diving low behind the ridge at ~1000-1800 m away is reachable within 8 s at 250 m/s.
            TerrainCoverResult res = TerrainEvasion.FindBestCover(new CoverQuery
            {
                Dem = ridge, OwnX = 1800, OwnY = 1400f, OwnFwdZ = 1f, OwnSpeed = 250f, ClearanceAgl = 100f,
                ThreatX = -6000, ThreatY = 600f, Tti = 8f, MaxCoverDist = 6500f, MaxTtiFraction = 0.85f,
            });

            Assert.True(res.Found);
            Assert.False(res.AlreadyMasked);
            Assert.True(res.TimeToCover <= 8f, "Cover should be reachable before impact, got " + res.TimeToCover);

            // Bot already low behind the ridge at (2500, 150, 0) is reported as AlreadyMasked.
            TerrainCoverResult masked = TerrainEvasion.FindBestCover(new CoverQuery
            {
                Dem = ridge, OwnX = 2500, OwnY = 150f, OwnFwdZ = 1f, OwnSpeed = 250f, ClearanceAgl = 100f,
                ThreatX = -6000, ThreatY = 400f, Tti = 6f, MaxCoverDist = 6500f, MaxTtiFraction = 0.85f,
            });

            Assert.True(masked.AlreadyMasked);
        }

        /// <summary>
        /// Tracker #87: a ship's radar 45 km away over open sea. Judged from the hull at sea level every low point is "behind the horizon";
        /// the game looks from the antenna, and from there the aircraft is in plain view.
        /// </summary>
        [Fact]
        public void OpenSeaIsNoCoverFromARadarOnAMast()
        {
            TerrainGrid sea = MakeFlat(600, 100, 100f, 0f, ox: -5000, oz: -5000);
            CoverQuery Ask(float radarY) => new CoverQuery
            {
                Dem = sea, OwnX = 0, OwnY = 100f, OwnFwdZ = 1f, OwnSpeed = 250f, ClearanceAgl = 85f,
                ThreatX = 45000, ThreatY = radarY, Tti = 20f, MaxCoverDist = 6500f, MaxTtiFraction = 0.85f, EarthCurvature = true,
            };

            TerrainCoverResult hull = TerrainEvasion.FindBestCover(Ask(0f));
            Assert.True(hull.Found && hull.AlreadyMasked);

            float eye = TerrainEvasion.RadarEyeY(unitY: 0f, unitHeight: 25f, scanY: float.NaN);
            Assert.Equal(25f, eye);
            TerrainCoverResult mast = TerrainEvasion.FindBestCover(Ask(eye));
            Assert.False(mast.AlreadyMasked);
            Assert.False(mast.Found);
        }

        [Theory]
        [InlineData(10f, 25f, float.NaN, 35f)] // no antenna: the height of the unit
        [InlineData(10f, 0f, float.NaN, 22f)]  // height unknown: 12 m, as on the risk map
        [InlineData(10f, 25f, 18f, 18f)]       // the antenna itself, also below the top of the unit
        public void RadarEyeIsTheAntenna(float unitY, float unitHeight, float scanY, float expected)
            => Assert.Equal(expected, TerrainEvasion.RadarEyeY(unitY, unitHeight, scanY));

        /// <summary>A radar seeker drops a target it cannot see at once, so a lock that lives on in the "shadow" proves there is none.</summary>
        [Theory]
        [InlineData(true, true, 1.1f, true)]
        [InlineData(true, true, 0.5f, false)]
        [InlineData(true, false, 5f, false)] // passive ARH: guided by datalink, also behind a ridge
        [InlineData(false, true, 5f, false)] // optical, laser, IR
        public void CoverThatDoesNotBreakTheLockIsDisproved(bool radarSeeker, bool activeLock, float maskedSeconds, bool expected)
            => Assert.Equal(expected, TerrainEvasion.CoverDisproved(radarSeeker, activeLock, maskedSeconds));

        [Fact]
        public void LaunchRangeDisciplineCapsMaxRangeShotsAndAllowsAradStandoff()
        {
            // AAM-36 Scimitar (100 km): capped to 60 km low-alt on Heartland (82 km), 70 km on Ignus (164 km) or high-alt.
            float heartlandLow = Ranges.EffectiveMaxLaunchRange(100000f, ownAlt: 500f, mapSizeKm: 82f, vsNonFighter: false);
            float ignusLow = Ranges.EffectiveMaxLaunchRange(100000f, ownAlt: 500f, mapSizeKm: 164f, vsNonFighter: false);
            float highAlt = Ranges.EffectiveMaxLaunchRange(100000f, ownAlt: 5000f, mapSizeKm: 82f, vsNonFighter: false);
            Assert.InRange(heartlandLow, 59000f, 61000f);
            Assert.InRange(ignusLow, 69000f, 71000f);
            Assert.InRange(highAlt, 69000f, 71000f);

            // AAM-29 Scythe (35 km): capped around ~32 km vs fighters.
            float scythe = Ranges.EffectiveMaxLaunchRange(35000f, ownAlt: 1000f, mapSizeKm: 82f, vsNonFighter: false);
            Assert.InRange(scythe, 31500f, 33000f);

            // A-G discipline: Tusko-B (60 km) at 40 km holds when corridor ahead is safe, fires when ahead > ALR.
            Assert.True(AgLaunchRange.ShouldHoldForCloserShot(40000f, 60000f, isArad: false, isOverHorizon: false, isNuclear: false, isAirTarget: false, riskHere: 0.05f, riskAhead: 0.10f, alr: 0.42f));
            Assert.False(AgLaunchRange.ShouldHoldForCloserShot(40000f, 60000f, isArad: false, isOverHorizon: false, isNuclear: false, isAirTarget: false, riskHere: 0.05f, riskAhead: 0.55f, alr: 0.42f));
            Assert.False(AgLaunchRange.ShouldHoldForCloserShot(24000f, 60000f, isArad: false, isOverHorizon: false, isNuclear: false, isAirTarget: false, riskHere: 0.05f, riskAhead: 0.10f, alr: 0.42f));

            // ARAD-116 and over-horizon cruise missiles are NEVER held back.
            Assert.False(AgLaunchRange.ShouldHoldForCloserShot(45000f, 60000f, isArad: true, isOverHorizon: false, isNuclear: false, isAirTarget: false, riskHere: 0f, riskAhead: 0f, alr: 0.42f));
            Assert.False(AgLaunchRange.ShouldHoldForCloserShot(50000f, 60000f, isArad: false, isOverHorizon: true, isNuclear: false, isAirTarget: false, riskHere: 0f, riskAhead: 0f, alr: 0.42f));
        }

        /// <summary>BL1: ARADs hit from within 25 km and are shot down from beyond 40 km.</summary>
        [Theory]
        [InlineData(24000f, 0f, 0.1f, false)]
        [InlineData(30000f, 0f, 0.1f, true)]
        [InlineData(50000f, 15000f, 0.1f, true)]
        [InlineData(30000f, 30000f, 0.1f, false)] // 1.2 x its range: near enough
        [InlineData(50000f, 30000f, 0.1f, true)]
        [InlineData(50000f, 50000f, 0.1f, false)] // StratoLance: closing in gains nothing
        [InlineData(50000f, 15000f, 0.55f, false)] // too dangerous ahead: fires at once
        public void AradClosesInWhenTheWayIsSafe(float range, float samRange, float riskAhead, bool hold)
        {
            float close = AgLaunchRange.AradCloseMeters(25000f, samRange);
            Assert.Equal(hold, AgLaunchRange.ShouldCloseInWithArad(range, close, 0.05f, riskAhead, 0.42f));
            Assert.Equal(0f, AgLaunchRange.AradCloseMeters(0f, samRange)); // switched off
        }

        /// <summary>SV5: at guns 4 % of the AGMs hit from beyond 8 km, 40-55 % from closer.</summary>
        [Theory]
        [InlineData(9000f, 10000f, 0.10f, true, true)] // AGM-48 closes in
        [InlineData(9000f, 15000f, 0.10f, true, true)] // AGM-68
        [InlineData(6500f, 10000f, 0.10f, true, false)] // near enough
        [InlineData(9000f, 10000f, 0.55f, true, false)] // too dangerous ahead: fires at once
        [InlineData(9000f, 10000f, 0.10f, false, false)] // any other target: as before
        public void AgmClosesInOnGunDefence(float range, float maxRange, float riskAhead, bool guns, bool hold)
        {
            Assert.Equal(hold, AgLaunchRange.ShouldHoldForCloserShot(range, maxRange, isArad: false, isOverHorizon: false, isNuclear: false,
                isAirTarget: false, riskHere: 0.05f, riskAhead: riskAhead, alr: 0.42f, poweredAtGunDefence: guns));
        }

        [Fact]
        public void InlandMapScaleAndDemValidation()
        {
            // Inland (164x164 km) enables the large-map Scimitar envelope (> 120 km) and high-mountain (2469 m) LOS occlusion.
            float inlandScimitar = Ranges.EffectiveMaxLaunchRange(100000f, ownAlt: 800f, mapSizeKm: 164f, vsNonFighter: false);
            Assert.InRange(inlandScimitar, 69000f, 71000f);

            TerrainGrid highPlateau = MakeRidge(200, 200, 100f, ridgeX: 0f, halfWidth: 1500f, peakMeters: 2469f);
            Assert.False(highPlateau.HasLineOfSight(-6000, 700f, 0, 6000, 800f, 0, earthCurvature: true));
            Assert.True(highPlateau.HasLineOfSight(-6000, 700f, 0, 6000, 4500f, 0, earthCurvature: true));

            // If the exported Inland DEM is present in the Terrain/ folder of the repository, verify it loads cleanly and matches expected bounds.
            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
            string inlandDem = Path.Combine(repoRoot, "Terrain", "Terrain_inland1_164x164km_100m.dem");
            if (File.Exists(inlandDem))
            {
                using FileStream fs = File.OpenRead(inlandDem);
                Assert.True(TerrainFile.TryLoad(fs, out TerrainGrid grid, out string err), err);
                Assert.Equal("Terrain_inland1", grid.MapName);
                Assert.Equal(1639, grid.Width);
                Assert.Equal(1639, grid.Height);
                Assert.Equal(100f, grid.CellSize);
                Assert.InRange(grid.MaxHeight, 2400f, 2550f);
                Assert.True(grid.SampleHeight(0, 0) >= 0f);
            }
        }

        [Fact]
        public void RiskStamper_ElevatedPlateau_StampsLowBandAboveGroundNotSeaLevel()
        {
            // Flat 600 m (~2,000 ft) plateau across the entire grid.
            int w = 120, h = 120;
            ushort[] heights = new ushort[w * h];
            ushort h600 = TerrainGrid.EncodeHeight(600f);
            for (int i = 0; i < heights.Length; i++)
            {
                heights[i] = h600;
            }
            var plateau = new TerrainGrid("plateau_600m", -6000, -6000, 100f, w, h, heights);
            var grid = new RiskGrid(500f);
            var stamper = new RiskStamper();
            float[] refs = RiskBands.Default.RefArray();

            // SAM on the 600 m plateau: Low band target must be evaluated at 600 + 150 = 750 m ASL (clear LOS),
            // not at 150 m ASL (which would be 450 m underground and completely occluded).
            var job = new StampJob
            {
                X = 0,
                Z = 0,
                PkMax = 0.65f,
                FullFraction = ThreatModel.CoreFractionOf(ThreatClass.SamRadar, 0.35f),
                FalloffExp = ThreatModel.FalloffOf(ThreatClass.SamRadar),
                Terrain = plateau,
                SiteY = 600f,
                BandRefAlt = refs,
            };
            job.BandRange[RiskBands.Low] = 5000f;
            job.BandRange[RiskBands.General] = 5000f;
            stamper.Enqueue(job);
            stamper.RunAll(grid);

            float lowRisk = grid.RiskAt(2500, 0, RiskBands.Low);
            Assert.True(lowRisk > 0.25f, $"Expected Low AGL band on 600 m plateau to have clear LOS risk, got {lowRisk}");
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>The cached line of sight and the work spread over frames give the same answers as the direct computation.</summary>
    public class RiskPerformanceTests
    {
        private static readonly float[] RefAlt = { 150f, 3000f, 8000f, 15500f };

        private static TerrainGrid Hills(int seed, int size = 400)
        {
            var rnd = new Random(seed);
            var h = new ushort[size * size];
            for (int k = 0; k < 60; k++)
            {
                double x = rnd.NextDouble() * size, z = rnd.NextDouble() * size, r = 5 + rnd.NextDouble() * 40, top = 200 + rnd.NextDouble() * 2500;
                for (int i = 0; i < h.Length; i++)
                {
                    double dx = i % size - x, dz = i / size - z, q = 1.0 - Math.Sqrt(dx * dx + dz * dz) / r;
                    if (q > 0)
                    {
                        h[i] = Math.Max(h[i], TerrainGrid.EncodeHeight((float)(q * top)));
                    }
                }
            }
            return new TerrainGrid("hills", -size * 50.0, -size * 50.0, 100f, size, size, h);
        }

        [Theory]
        [InlineData(1, true)]
        [InlineData(2, false)]
        [InlineData(3, true)]
        public void MinVisibleHeightAgreesWithLineOfSight(int seed, bool curvature)
        {
            TerrainGrid t = Hills(seed);
            var rnd = new Random(seed);
            int seen = 0, blocked = 0;
            for (int i = 0; i < 20000; i++)
            {
                // Sites and targets also beyond the edge of the map.
                double ax = (rnd.NextDouble() - 0.5) * 46000, az = (rnd.NextDouble() - 0.5) * 46000;
                double bx = (rnd.NextDouble() - 0.5) * 60000, bz = (rnd.NextDouble() - 0.5) * 60000;
                float ay = t.SampleHeight(ax, az) + (i % 3 == 0 ? 6000f * (float)rnd.NextDouble() : 15f);
                float by = t.SampleHeight(bx, bz) + RefAlt[i % 4] * (float)rnd.NextDouble();
                float min = t.MinVisibleHeight(ax, ay, az, bx, bz, curvature, 5f);
                if (Math.Abs(by - min) < 0.05f)
                {
                    continue; // rounding
                }
                bool los = t.HasLineOfSight(ax, ay, az, bx, by, bz, curvature, 5f);
                Assert.True(los == by > min, $"los={los} by={by} min={min} i={i}");
                if (los) seen++; else blocked++;
            }
            Assert.True(seen > 1000 && blocked > 1000, $"{seen}/{blocked}");
        }

        private sealed class World
        {
            public readonly TerrainGrid Terrain;
            public readonly RiskGrid Grid = new RiskGrid(2000f);
            public readonly RiskStamper Stamper = new RiskStamper();
            public readonly List<StampJob> Sams = new List<StampJob>();
            public readonly List<StampJob> All = new List<StampJob>();
            public readonly List<SurfaceRadarSite> Radars = new List<SurfaceRadarSite>();

            public World(TerrainGrid terrain, bool sheds, int sites, int seed)
            {
                Terrain = terrain;
                var rnd = new Random(seed);
                for (int i = 0; i < sites; i++)
                {
                    double x = (rnd.NextDouble() - 0.5) * terrain.SizeX, z = (rnd.NextDouble() - 0.5) * terrain.SizeZ;
                    float ground = terrain.SampleHeight(x, z);
                    float range = 15000f + 10000f * (float)rnd.NextDouble();
                    var sam = new StampJob { X = x, Z = z, PkMax = 0.65f, FullFraction = 0.35f, RadarAd = true, Terrain = terrain, SiteY = ground, BandRefAlt = RefAlt };
                    for (int b = 0; b < 4; b++) sam.BandRange[b] = range;
                    float reach = 45000f;
                    var site = new SurfaceRadarSite((uint)i + 1, x, ground + 12f, z, reach / 1.4f, 4f, 0.6f, 0.5f,
                        viewshed: sheds ? new SiteViewshed(terrain, Grid, x, ground + 12f, z, reach, true) : null);
                    var det = new StampJob { X = x, Z = z, DetectionOnly = true, RadarSite = site, Terrain = terrain, SiteY = site.Y, BandRefAlt = RefAlt, Viewshed = site.Viewshed };
                    for (int b = 0; b < 4; b++) det.BandRange[b] = reach;
                    if (sheds) sam.Viewshed = new SiteViewshed(terrain, Grid, x, ground + 15f, z, range, true);
                    Sams.Add(sam);
                    Radars.Add(site);
                    All.Add(sam);
                    All.Add(det);
                    Stamper.Enqueue(sam);
                    Stamper.Enqueue(det);
                }
                Stamper.RunAll(Grid);
                Grid.HasSurfaceRadars = true;
            }

            public RiskMask Mask(float rcs) => new RiskMask
            {
                RcsFactor = (float)Math.Pow(rcs, 0.25), AircraftRcs = rcs, RadarSites = Sams, SurfaceRadars = Radars, Terrain = Terrain, BandRefAlt = RefAlt,
            };
        }

        [Fact]
        public void ViewshedsDoNotChangeTheMap()
        {
            TerrainGrid t = Hills(7);
            var traced = new World(t, false, 8, 7);
            var cached = new World(t, true, 8, 7);
            Assert.True(cached.Sams.TrueForAll(j => j.Viewshed.Ready));
            RiskMask m0 = traced.Mask(0.01f), m1 = cached.Mask(0.01f), s0 = new RiskMask(), s1 = new RiskMask();
            s0.Add(traced.Sams[0]);
            s1.Add(cached.Sams[0]);
            int stealthSeen = 0;
            for (int cx = -35; cx < 35; cx++)
            {
                for (int cz = -35; cz < 35; cz++)
                {
                    for (int b = 0; b < 4; b++)
                    {
                        double x = traced.Grid.CenterX(cx), z = traced.Grid.CenterZ(cz);
                        Assert.Equal(traced.Grid.Risk(cx, cz, b), cached.Grid.Risk(cx, cz, b), 4);
                        Assert.Equal(traced.Grid.Risk(cx, cz, b, m0), cached.Grid.Risk(cx, cz, b, m1), 4);
                        Assert.Equal(traced.Grid.Risk(cx, cz, b, s0), cached.Grid.Risk(cx, cz, b, s1), 4);
                        Assert.Equal(traced.Grid.DetectionAt(x, z, b, m0), cached.Grid.DetectionAt(x, z, b, m1), 4);
                        if (cached.Grid.DetectionAt(x, z, b, m1) > 0f) stealthSeen++;
                    }
                }
            }
            Assert.True(stealthSeen > 50, "stealthSeen=" + stealthSeen);

            foreach (StampJob j in cached.All)
            {
                cached.Stamper.Enqueue(j.Inverse());
            }
            cached.Stamper.RunAll(cached.Grid);
            Assert.True(cached.Grid.ChunkCount > 0);
            cached.Grid.Compact();
            Assert.Equal(0, cached.Grid.ChunkCount);
        }

        [Fact]
        public void RecycledViewshedAnswersOnlyForItsOwnSite()
        {
            TerrainGrid t = Hills(4);
            var grid = new RiskGrid(2000f);
            var shed = new SiteViewshed(t, grid, 0, 500f, 0, 20000f, true);
            Assert.False(shed.TryMinVisible(t, 0, 500f, 0, 5000, 5000, true, out _)); // not computed
            Assert.True(shed.Compute());
            Assert.True(shed.TryMinVisible(t, 0, 500f, 0, 5000, 5000, true, out _));
            Assert.False(shed.TryMinVisible(t, 0, 500f, 0, 5100, 5000, true, out _)); // not a cell centre
            Assert.False(shed.TryMinVisible(t, 0, 500f, 0, 41000, 5000, true, out _)); // out of reach
            shed.Init(t, grid, 3000, 600f, 0, 20000f, true);
            Assert.True(shed.Compute());
            Assert.False(shed.TryMinVisible(t, 0, 500f, 0, 5000, 5000, true, out _));
        }

        [Fact]
        public void StamperWaitsForTheWorker()
        {
            TerrainGrid t = Hills(5);
            var grid = new RiskGrid(2000f);
            var stamper = new RiskStamper();
            StampJob New(SiteViewshed shed)
            {
                var j = new StampJob { PkMax = 0.5f, FullFraction = 0.35f, Terrain = t, SiteY = 485f, BandRefAlt = RefAlt, Viewshed = shed };
                for (int b = 0; b < 4; b++) j.BandRange[b] = 20000f;
                return j;
            }
            stamper.Enqueue(New(new SiteViewshed(t, grid, 0, 500f, 0, 20000f, true)));
            Assert.Equal(0, stamper.Run(grid, 1000));
            Assert.Equal(1, stamper.Pending);
            stamper.Clear();

            var worker = new ViewshedWorker();
            try
            {
                stamper.Enqueue(New(worker.Request(t, grid, 0, 500f, 0, 20000f, true)));
                Assert.True(SpinWait.SpinUntil(() => stamper.Run(grid, 10) >= 0 && stamper.Pending == 0, 10000));
                Assert.True(grid.CellCount > 0);
                Assert.Equal(0, worker.Failed);
            }
            finally
            {
                worker.Stop();
            }
            SiteViewshed again = worker.Request(t, grid, 0, 500f, 0, 20000f, true); // a stopped worker starts again
            Assert.True(SpinWait.SpinUntil(() => again.Ready, 10000));
            worker.Stop();
        }

        [Fact]
        public void RouterInStepsGivesTheSameRoute()
        {
            var w = new World(Hills(9), true, 10, 9);
            RouteParams p = RouteParams.Default;
            p.Mask = w.Mask(0.05f);
            p.Terrain = w.Terrain;
            p.TerrainWeight = 1f;
            var router = new Router();
            for (int k = 0; k < 8; k++)
            {
                p.Band = k % 4;
                var from = new XZ(-18000, -18000 + k * 4000);
                var to = new XZ(18000, 15000 - k * 3000);
                var whole = new RouteResult();
                var steps = new RouteResult();
                router.Plan(w.Grid, in p, from, to, whole);
                router.Begin(w.Grid, in p, from, to, steps);
                int n = 1;
                while (!router.Step(1)) // a deadline long past: the least work per step
                {
                    n++;
                    if (n % 5 == 0) router.Step(Stopwatch.GetTimestamp() + 1000);
                    Assert.True(n < 100000);
                }
                Assert.Equal(whole.Points, steps.Points);
                Assert.Equal(whole.Route.Max, steps.Route.Max);
                Assert.Equal(whole.Route.Exposure, steps.Route.Exposure);
                Assert.Equal(whole.LengthRatio, steps.LengthRatio);
                Assert.Equal(whole.Expanded, steps.Expanded);
            }
        }

        [Fact]
        public void RasterEqualsDirectQueries()
        {
            var w = new World(Hills(11), true, 6, 11);
            RiskMask mask = w.Mask(0.05f);
            mask.IgnoreAir = true;
            mask.Add(w.Sams[0]);
            var raster = new RiskRaster();
            foreach (RasterLayer layer in new[] { RasterLayer.Risk, RasterLayer.Engagement, RasterLayer.Detection })
            {
                Assert.True(raster.Begin(w.Grid, 1, layer, mask));
                while (!raster.Step(1)) { }
                Assert.False(raster.Running);
                float max = 0f;
                for (int i = 0; i < raster.Width * raster.Height; i++)
                {
                    double u = (i % raster.Width + 0.5) / raster.Width, v = (i / raster.Width + 0.5) / raster.Height;
                    double x = raster.MinX + u * (raster.MaxX - raster.MinX), z = raster.MinZ + v * (raster.MaxZ - raster.MinZ);
                    float direct = layer == RasterLayer.Risk ? w.Grid.RiskAt(x, z, 1, mask)
                        : layer == RasterLayer.Engagement ? w.Grid.EngagementAt(x, z, 1, mask) : w.Grid.DetectionAt(x, z, 1, mask);
                    Assert.Equal(direct, raster.Nearest(u, v));
                    max = Math.Max(max, direct);
                }
                Assert.True(max > 0.1f);
            }
            raster.Begin(w.Grid, 1, RasterLayer.Risk, null);
            w.Grid.Reset(2000f);
            Assert.False(raster.Step(0));
            Assert.False(raster.Running);
            Assert.False(raster.Begin(w.Grid, 1, RasterLayer.Risk, null));
        }

        [Fact]
        public void ScaledRowsKeepCellCentresAndRange()
        {
            float[] v = { 0f, 1f, 0.5f, 0.25f };
            var row = new float[6];
            RiskRaster.ScaleRow(v, 2, 2, 6, 1, row); // row 1 of 6 = the centre line of the first cell row
            Assert.Equal(0f, row[0], 4);
            Assert.Equal(0f, row[1], 4);
            Assert.Equal(1f, row[4], 4);
            Assert.Equal(1f, row[5], 4);
            RiskRaster.ScaleRow(v, 2, 2, 6, 5, row);
            Assert.Equal(0.5f, row[0], 4);
            Assert.Equal(0.25f, row[5], 4);
        }

        [Fact]
        public void BlendSkipsQuietChunksButStillDecays()
        {
            var g = new RiskGrid(2000f);
            g.AddAirNext(0, 0, 1, 0.5f);
            g.AddAd(100, 100, 1, 0.3f);
            g.BlendAir(0.5f);
            Assert.Equal(0.5f, g.Air(0, 0, 1), 4);
            Assert.Equal(1, g.BlendAir(0.5f));
            Assert.Equal(0.25f, g.Air(0, 0, 1), 4);
            for (int i = 0; i < 12; i++) g.BlendAir(0.5f);
            Assert.Equal(0f, g.Air(0, 0, 1));
            Assert.Equal(1, g.Compact());
            Assert.Equal(1, g.ChunkCount);
        }
    }
}

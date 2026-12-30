using Nucleus.Pure.Risk;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Tracker #52: a heavy SEAD aircraft waits and launches from far out, at an altitude that sees the radar.</summary>
    public class SeadLaunchPointTests
    {
        private const float Range = 60000f;

        /// <summary>164 x 164 km around the origin; optionally a 1500 m ridge along x, 5 km south of the radar at (0, 0).</summary>
        private static TerrainGrid Dem(bool ridge)
        {
            const int n = 328;
            var h = new ushort[n * n];
            if (ridge)
            {
                int row = (int)((82000.0 - 5000.0) / 500.0);
                for (int x = 0; x < n; x++)
                {
                    h[row * n + x] = TerrainGrid.EncodeHeight(1500f);
                }
            }
            return new TerrainGrid("sead", -82000, -82000, 500f, n, n, h);
        }

        private static SeadPointQuery Query(bool ridge, double z, float msl) => new SeadPointQuery
        {
            Grid = new RiskGrid(2000f),
            Dem = Dem(ridge),
            Self = new XZ(0, z),
            SelfMsl = msl,
            Target = new XZ(0, 0),
            TargetMsl = 5f,
            WeaponRange = Range,
            GeneralRef = 5000f,
            GeneralTop = 14630f,
            CeilingMsl = 17000f,
            Alr = 0.5f,
            MapX = 164000,
            MapZ = 164000,
        };

        private static void Heat(RiskGrid g, double minZ, double maxZ)
        {
            for (int x = -40; x <= 40; x++)
            {
                for (int z = g.CellZ(minZ); z <= g.CellZ(maxZ); z++)
                {
                    g.AddAd(x, z, RiskBands.General, 3f);
                }
            }
        }

        [Fact]
        public void FlatGround_WaitsFarOutOnItsOwnSide()
        {
            SeadPointQuery q = Query(false, -75000, 5000f);
            Assert.True(SeadLaunchPoint.Find(in q, out SeadPoint p));
            Assert.Equal(51000f, p.Distance, 0);
            Assert.True(p.Pos.Z < -50000);
            Assert.Equal(5000f, p.Msl, 0);
        }

        [Theory]
        [InlineData(25000f, 25200f)]
        [InlineData(36000f, 39000f)] // a radar whose own missiles reach 30 km
        public void SafeWay_GoesCloseButNotIntoTheTargetsReach(float close, float distance)
        {
            SeadPointQuery q = Query(false, -75000, 5000f);
            q.CloseRange = close;
            Assert.True(SeadLaunchPoint.Find(in q, out SeadPoint p));
            Assert.Equal(distance, p.Distance, 0);
            Assert.True(p.Pos.Z < 0);
        }

        [Fact]
        public void HotCloseRings_KeepItFurtherOut()
        {
            SeadPointQuery q = Query(false, -75000, 5000f);
            q.CloseRange = 25000f;
            Heat(q.Grid, -36000, 0);
            Assert.True(SeadLaunchPoint.Find(in q, out SeadPoint p));
            Assert.True(p.Risk <= q.Alr);
            Assert.True(p.Distance >= 38900f, "distance " + p.Distance);
        }

        [Fact]
        public void Ridge_RaisesTheAltitudeUntilTheRadarIsSeen()
        {
            SeadPointQuery q = Query(true, -75000, 5000f);
            Assert.True(SeadLaunchPoint.Find(in q, out SeadPoint p));
            Assert.True(p.Msl > 6000f, "msl " + p.Msl);
            Assert.True(q.Dem.HasLineOfSight(0, 5f, 0, p.Pos.X, p.Msl, p.Pos.Z));
        }

        [Fact]
        public void HotRing_IsLeftForACoolerOne()
        {
            SeadPointQuery q = Query(false, -75000, 5000f);
            Heat(q.Grid, -53000, -47000);
            Assert.True(SeadLaunchPoint.Find(in q, out SeadPoint p));
            Assert.True(p.Risk <= q.Alr);
            Assert.True(p.Pos.Z > -47000);
        }

        [Fact]
        public void CloserThanTheRing_GoesBack()
        {
            SeadPointQuery q = Query(false, -30000, 1000f);
            Assert.True(SeadLaunchPoint.Find(in q, out SeadPoint p));
            Assert.True(p.Distance >= 38900f);
            Assert.True(p.Pos.Z < 0);
        }

        [Fact]
        public void NothingSafeOrTooHigh_NoPoint()
        {
            SeadPointQuery hot = Query(false, -75000, 5000f);
            Heat(hot.Grid, -60000, 0);
            Assert.False(SeadLaunchPoint.Find(in hot, out _));

            SeadPointQuery low = Query(true, -75000, 5000f);
            low.CeilingMsl = 5000f;
            Assert.False(SeadLaunchPoint.Find(in low, out _));
        }

        [Fact]
        public void CoolerPoint_IsPreferredToAWarmOneUnderTheAlr()
        {
            SeadPointQuery q = Query(false, -75000, 5000f);
            for (int x = -5; x <= 5; x++)
            {
                for (int z = q.Grid.CellZ(-53000); z <= q.Grid.CellZ(-49000); z++)
                {
                    q.Grid.AddAd(x, z, RiskBands.General, 0.5f); // under the ALR: allowed, but not the best place
                }
            }
            float ahead = q.Grid.RiskAt(0, -51000, RiskBands.General, null);
            Assert.InRange(ahead, 0.2f, q.Alr);
            Assert.True(SeadLaunchPoint.Find(in q, out SeadPoint p));
            Assert.True(p.Risk < 0.1f, "risk " + p.Risk);
            Assert.Equal(51000f, p.Distance, 0);
        }

        [Theory]
        [InlineData(47000f, true, false)]
        [InlineData(45500f, true, true)]
        [InlineData(45500f, false, false)]
        public void GoingInBehindTerrain_TurnsBackFiveKilometresInsideThePoint(float distance, bool obscured, bool back)
        {
            Assert.Equal(back, SeadLaunchPoint.TurnsBack(distance, 51000f, obscured));
        }

        [Theory]
        [InlineData(36000f, 5f, 3, true)]   // the salvo is out, some are left: do not stay at 31-36 km
        [InlineData(36000f, 1f, 3, false)]  // the salvo is still leaving the rails
        [InlineData(36000f, 0.5f, 0, true)] // none left: go at once
        [InlineData(52000f, 5f, 0, false)]  // launched from the point or further
        public void AfterALaunchInsideThePoint_ItLeaves(float distance, float sinceLaunch, int left, bool leaves)
        {
            Assert.Equal(leaves, SeadLaunchPoint.ShouldLeave(distance, 51000f, sinceLaunch, left));
        }

        [Fact]
        public void HighEnough_KeepsGoingInUntilMuchAltitudeIsLost()
        {
            Assert.False(SeadLaunchPoint.HighEnough(6500f, 7000f, false));
            Assert.True(SeadLaunchPoint.HighEnough(6900f, 7000f, false));
            Assert.True(SeadLaunchPoint.HighEnough(6500f, 7000f, true));
            Assert.False(SeadLaunchPoint.HighEnough(5500f, 7000f, true));
        }
    }
}

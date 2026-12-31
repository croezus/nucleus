using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>SP1-SP3: a fighter flies in low, climbs until it sees the radar, fires its ARADs and leaves low.</summary>
    public class SeadPopUpTests
    {
        private const float Range = 60000f;

        /// <summary>164 x 164 km around the origin; optionally a ridge along x, 5 km south of the radar at (0, 0).</summary>
        private static TerrainGrid Dem(float ridge)
        {
            const int n = 328;
            var h = new ushort[n * n];
            if (ridge > 0f)
            {
                int row = (int)((82000.0 - 5000.0) / 500.0);
                for (int x = 0; x < n; x++)
                {
                    h[row * n + x] = TerrainGrid.EncodeHeight(ridge);
                }
            }
            return new TerrainGrid("popup", -82000, -82000, 500f, n, n, h);
        }

        private static SeadPointQuery Query(float ridge, float close) => new SeadPointQuery
        {
            Grid = new RiskGrid(2000f),
            Dem = Dem(ridge),
            Self = new XZ(0, -75000),
            SelfMsl = 100f,
            Target = new XZ(0, 0),
            TargetMsl = 5f,
            WeaponRange = Range,
            CloseRange = close,
            GeneralRef = 5000f,
            GeneralTop = 14630f,
            CeilingMsl = 12000f,
            Alr = 0.5f,
            MapX = 164000,
            MapZ = 164000,
            PopUp = true,
            Bands = RiskBands.Default,
        };

        private static void Heat(RiskGrid g, int band, float dose, double minZ, double maxZ)
        {
            for (int x = -40; x <= 40; x++)
            {
                for (int z = g.CellZ(minZ); z <= g.CellZ(maxZ); z++)
                {
                    g.AddAd(x, z, band, dose);
                }
            }
        }

        [Theory]
        [InlineData(true, true, 2, 60000f, 9f, true)]    // a fighter
        [InlineData(true, true, 2, 60000f, 12f, false)]  // big: keeps its own profile
        [InlineData(true, false, 2, 60000f, 9f, false)]  // no SEAD task
        [InlineData(true, true, 0, 60000f, 9f, false)]   // no ARAD left
        [InlineData(true, true, 2, 20000f, 9f, false)]   // a short-range one is fired like any other missile
        [InlineData(false, true, 2, 60000f, 9f, false)]
        public void Profile_IsForFightersWithLongAradsOnSead(bool plane, bool sead, int arads, float range, float radius, bool popUp)
        {
            Assert.Equal(popUp, SeadPopUp.Applies(plane, sead, arads, range, radius));
        }

        [Fact]
        public void FlatGround_ClimbsOnlyAsHighAsTheSightNeeds()
        {
            SeadPointQuery q = Query(0f, 25000f);
            Assert.True(SeadLaunchPoint.Find(in q, out SeadPoint p));
            Assert.Equal(25200f, p.Distance, 0);
            Assert.InRange(p.Msl, 300f, 1000f);
            Assert.True(q.Dem.HasLineOfSight(0, 5f, 0, p.Pos.X, p.Msl, p.Pos.Z));
        }

        [Fact]
        public void Ridge_ClimbsHigher_AndTooHighForTheEnginesIsNoPoint()
        {
            SeadPointQuery q = Query(1000f, 25000f);
            Assert.True(SeadLaunchPoint.Find(in q, out SeadPoint p));
            Assert.True(p.Msl > 4000f, "msl " + p.Msl);
            Assert.True(q.Dem.HasLineOfSight(0, 5f, 0, p.Pos.X, p.Msl, p.Pos.Z));
            q.CeilingMsl = 2000f;
            Assert.False(SeadLaunchPoint.Find(in q, out _));
            Assert.False(SeadLaunchPoint.FindForced(in q, out _));
        }

        [Fact]
        public void Risk_IsReadInTheBandFlown()
        {
            SeadPointQuery q = Query(0f, 25000f);
            Heat(q.Grid, RiskBands.VeryHigh, 3f, -60000, 0);
            Assert.True(SeadLaunchPoint.Find(in q, out SeadPoint p));
            int band = q.Bands.Of(p.Msl);
            Assert.InRange(band, RiskBands.Low, RiskBands.General);
            Heat(q.Grid, band, 3f, -60000, 0);
            Assert.False(SeadLaunchPoint.Evaluate(in q, p.Pos, q.Alr, out _));
        }

        [Fact]
        public void NoPointUnderTheAlr_ForcedTakesTheLeastRisky()
        {
            SeadPointQuery q = Query(0f, 0f);
            for (int b = RiskBands.Low; b <= RiskBands.General; b++)
            {
                Heat(q.Grid, b, 1.2f, -60000, 0);
                Heat(q.Grid, b, 3f, -47000, 0);
            }
            Assert.False(SeadLaunchPoint.Find(in q, out _));
            Assert.True(SeadLaunchPoint.FindForced(in q, out SeadPoint p));
            Assert.True(p.Risk > q.Alr);
            Assert.Equal(51000f, p.Distance, 0);
        }

        [Fact]
        public void ForcedPoint_AlsoForAHeavyAircraft()
        {
            SeadPointQuery q = Query(0f, 0f);
            q.PopUp = false;
            Heat(q.Grid, RiskBands.General, 3f, -60000, 0);
            Assert.False(SeadLaunchPoint.Find(in q, out _));
            Assert.True(SeadLaunchPoint.FindForced(in q, out SeadPoint p));
            Assert.Equal(5000f, p.Msl, 0);
        }

        [Theory]
        [InlineData(50000f, true)]  // StratoLance
        [InlineData(34000f, true)]
        [InlineData(30000f, false)]
        [InlineData(0f, false)]
        public void OnlyARadarThatForbidsClosingIn_IsForced(float samRange, bool forced)
        {
            Assert.Equal(forced, AgLaunchRange.OutrangesClosing(samRange));
        }

        private static SeadPopUpInput In(float toPoint, float msl, bool seen, double now, float toRadar = 60000f) => new SeadPopUpInput
        {
            ToPoint = toPoint,
            ToRadar = toRadar,
            PointDistance = 25000f,
            SelfMsl = msl,
            NeedMsl = 1000f,
            Seen = seen,
            Now = now,
        };

        [Fact]
        public void Phases_LowThenClimbSoThatTheHeightIsReachedAtThePoint()
        {
            var s = new SeadPopUp();
            Assert.Equal(SeadPopUpPhase.Approach, s.Next(In(30000f, 100f, false, 0)));
            float start = SeadPopUp.ClimbDistance(900f);
            Assert.InRange(start, 900f / SeadPopUp.ClimbSlope, 900f / SeadPopUp.ClimbSlope + 3000f);
            Assert.Equal(SeadPopUpPhase.Approach, s.Next(In(start + 100f, 100f, false, 100)));
            Assert.Equal(SeadPopUpPhase.Climb, s.Next(In(start - 100f, 100f, false, 101)));
            Assert.True(s.HoldsHeight);
            Assert.Equal(SeadPopUpPhase.Climb, s.Next(In(2000f, 600f, false, 106)));
            Assert.Equal(SeadPopUpPhase.Shoot, s.Next(In(500f, 950f, false, 110)));
            Assert.True(s.HoldsHeight);
            s.Leave();
            Assert.False(s.HoldsHeight);
        }

        [Fact]
        public void SeenOnTheWayUp_ShootsAtOnce()
        {
            var s = new SeadPopUp();
            s.Next(In(1000f, 100f, false, 0));
            Assert.Equal(SeadPopUpPhase.Shoot, s.Next(In(900f, 500f, true, 3)));
        }

        [Fact]
        public void AlreadyInsideThePoint_ClimbsWhereItIs()
        {
            var s = new SeadPopUp();
            Assert.Equal(SeadPopUpPhase.Climb, s.Next(In(12000f, 100f, false, 0, toRadar: 20000f)));
        }

        [Fact]
        public void NeverSeen_GivesUpInsteadOfStayingUp()
        {
            var s = new SeadPopUp();
            s.Next(In(1000f, 100f, false, 0));
            Assert.Equal(SeadPopUpPhase.Shoot, s.Next(In(500f, 1000f, false, 20)));
            Assert.Equal(SeadPopUpPhase.Off, s.Next(In(500f, 1000f, false, SeadPopUp.MaxBlindSeconds + 1)));
            Assert.True(s.GaveUp);
            Assert.False(s.HoldsHeight);
            Assert.Equal(SeadPopUpPhase.Off, s.Next(In(30000f, 100f, false, 200)));
            s.Reset();
            Assert.Equal(SeadPopUpPhase.Approach, s.Next(In(30000f, 100f, false, 201)));
        }

        [Fact]
        public void RangeHold_EndsAfterTwentySecondsInSight()
        {
            var h = new AradRangeHold();
            float t = 0f;
            for (; t < 19f; t += 0.5f)
            {
                Assert.True(h.Holds(7, t));
            }
            // Behind terrain for a minute: that time does not count.
            t += 60f;
            Assert.True(h.Holds(7, t));
            Assert.True(h.Holds(7, t + 0.5f));
            Assert.False(h.Holds(7, t + 1.0f) && h.Holds(7, t + 1.5f) && h.Holds(7, t + 2f));
            Assert.True(h.Holds(8, t + 2f)); // another radar has its own time
            Assert.False(h.Holds(7, t + 2.5f));
        }
    }
}

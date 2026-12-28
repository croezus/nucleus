using Nucleus.Pure.Dev;
using Nucleus.Pure.Logistics;
using Xunit;

namespace Nucleus.Tests
{
    public class StolTests
    {
        private const float MaxMass = 370000f;
        private const float LandingSpeed = 90f;

        [Fact]
        public void SpeedFactor_GrowsWithThinAirOnly()
        {
            Assert.Equal(1f, StolProfile.SpeedFactor(1f, 1.1f)); // below the reference height nothing changes
            Assert.Equal(1.118f, StolProfile.SpeedFactor(1f, 0.8f), 3);
            Assert.Equal(1.25f, StolProfile.SpeedFactor(1f, 0.1f));
            Assert.Equal(1f, StolProfile.SpeedFactor(0f, 0f));
        }

        [Fact]
        public void MaxMass_IsSmallerInAMountainField()
        {
            Assert.True(StolProfile.MaxMass(400f, MaxMass, LandingSpeed, hilltop: false, speedFactor: 1.15f)
                < StolProfile.MaxMass(400f, MaxMass, LandingSpeed, hilltop: false));
        }

        [Fact]
        public void ParseLines_ReadsTheOrdersOfAMission()
        {
            var errors = new System.Collections.Generic.List<string>();
            var orders = StolOrder.ParseLines("B_Stol_1@22090.0,-31210.0,0,160,go=0,hill=1\r\n\r\nnonsense\nB_Stol_2@1,2,150,400\n", errors);
            Assert.Equal(new[] { "B_Stol_1", "B_Stol_2" }, orders.ConvertAll(o => o.Name));
            Assert.Equal(1f, orders[0].Get("hill", 0f));
            Assert.Equal(new[] { "nonsense" }, errors);
            Assert.Empty(StolOrder.ParseLines(null, errors));
        }

        // Measured in NUC_StolBrake / NUC_StolField: touchdown to stop.
        [Theory]
        [InlineData(250000f, 67f, 200f)]
        [InlineData(290000f, 72f, 245f)]
        [InlineData(321000f, 75f, 264f)]
        public void StopMeters_MatchesTheRuns(float mass, float speed, float measured)
        {
            Assert.InRange(StolProfile.StopMeters(mass, speed), measured * 0.85f, measured * 1.15f);
        }

        [Fact]
        public void StopMeters_LongerWithoutRockets()
        {
            Assert.True(StolProfile.StopMeters(250000f, 67f, rockets: false) > 1.3f * StolProfile.StopMeters(250000f, 67f));
        }

        [Theory]
        [InlineData(400f, 250000f, true)]
        [InlineData(400f, 290000f, true)]
        [InlineData(400f, 321000f, false)] // overran by 21 to 36 m
        [InlineData(500f, 321000f, true)]
        [InlineData(300f, 250000f, false)]
        public void Fits_Field(float length, float mass, bool fits)
        {
            Assert.Equal(fits, StolProfile.Fits(length, mass, MaxMass, LandingSpeed, hilltop: false));
        }

        [Theory]
        [InlineData(160f, 268000f, true)]
        [InlineData(120f, 268000f, false)]
        [InlineData(160f, 290000f, false)]
        public void Fits_Hilltop(float length, float mass, bool fits)
        {
            Assert.Equal(fits, StolProfile.Fits(length, mass, MaxMass, LandingSpeed, hilltop: true));
        }

        [Fact]
        public void RunMeters_ShorterWithRockets()
        {
            float with = StolProfile.RunMeters(250000f, 60f);
            Assert.InRange(with, 100f, 600f);
            Assert.True(with < StolProfile.RunMeters(250000f, 60f, rockets: false));
        }

        [Fact]
        public void BurnPitch_RaisesTheNoseAsTheSpeedFalls()
        {
            float early = StolProfile.BurnPitch(-1f, -1f, 62f, 62f, 9f, 1f);
            Assert.True(StolProfile.BurnPitch(-1f, -1f, 54f, 62f, 9f, 1f) > early + 1f);
            Assert.True(StolProfile.BurnPitch(-1f, -4f, 62f, 62f, 9f, 1f) > early);
        }

        [Fact]
        public void FlareSink_FlattensNearTheGround()
        {
            Assert.Equal(-3.5f, StolProfile.FlareSink(100f, 70f, 0.5f, 1.8f), 3);
            Assert.Equal(-1.8f, StolProfile.FlareSink(1f, 70f, 0.5f, 1.8f), 3);
        }

        [Fact]
        public void StolOrder_ReadsStripAndKeys()
        {
            DevArgs d = DevArgs.Parse(new[] { "-nucleusStol", "B_Stol_1@-14070.5,31150,90,160,go=0,hill=1" });
            Assert.Empty(d.Errors);
            StolOrder o = Assert.Single(d.Stols);
            Assert.Equal("B_Stol_1", o.Name);
            Assert.Equal(-14070.5f, o.X);
            Assert.Equal(160f, o.Length);
            Assert.Equal(1f, o.Get("HILL", 0f));
            Assert.Equal(7f, o.Get("none", 7f));
        }

        [Theory]
        [InlineData("B_Stol_1")]
        [InlineData("A@1,2,3")]
        [InlineData("A@1,2,3,0")]
        [InlineData("A@1,2,3,400,go")]
        public void StolOrder_RejectsBrokenText(string text)
        {
            Assert.Single(DevArgs.Parse(new[] { "-nucleusStol", text }).Errors);
        }

        private static readonly StolSite Field = new StolSite { X = 0, Z = 0, Heading = 0f, Length = StolSites.FieldMeters };
        private static readonly StolSite Top = new StolSite { X = 0, Z = 0, Heading = 0f, Length = StolSites.HilltopMeters, Hilltop = true };

        private static string Check(GroundHeight g, StolSite s)
        {
            for (int i = 0; i < StolSites.Stages; i++)
            {
                string why = StolSites.Check(g, in s, i);
                if (why != null)
                {
                    return why;
                }
            }
            return null;
        }

        /// <summary>A plateau of 160 m, 25 % down on every side to 60 m below.</summary>
        private static float Plateau(double x, double z)
        {
            double out_ = System.Math.Max(System.Math.Max(z - 162, -z), System.Math.Abs(x) - 30);
            return 200f - (float)System.Math.Min(60.0, System.Math.Max(0.0, out_) * 0.25);
        }

        [Fact]
        public void Field_LevelGroundPasses()
        {
            Assert.True(StolSites.Promising((x, z) => 50f, in Field));
            Assert.Null(Check((x, z) => 50f, Field));
        }

        [Theory]
        [InlineData(300.0, 0.0, "uneven")]   // a wall across the strip
        [InlineData(700.0, 0.0, "uneven")]   // on the take-off run
        [InlineData(200.0, 40.0, "sides")]   // a mast at the wing tip
        [InlineData(-400.0, 0.0, "approach")]
        [InlineData(1200.0, 0.0, "departure")]
        public void Field_ObstacleIsRejected(double at, double side, string why)
        {
            // 40 m high, 25 m wide in every direction
            GroundHeight g = (x, z) => System.Math.Abs(z - at) <= 25 && System.Math.Abs(x - side) <= 12 ? 90f : 50f;
            Assert.Equal(why, Check(g, Field));
        }

        [Fact]
        public void Field_SlopeAndWaterAreRejected()
        {
            Assert.Equal("slope", Check((x, z) => 50f + 0.05f * (float)z, Field));
            Assert.Equal("no_ground", Check((x, z) => z > 500 ? float.NaN : 50f, Field));
            Assert.Equal("kink", Check((x, z) => 50f + (z > 295 && z < 305 ? 1f : 0f), Field));
        }

        [Fact]
        public void Hilltop_PlateauPasses()
        {
            Assert.True(StolSites.Promising(Plateau, in Top));
            Assert.Null(Check(Plateau, Top));
        }

        [Fact]
        public void Hilltop_WithoutADropBehindItIsRejected()
        {
            Assert.False(StolSites.Promising((x, z) => 200f, in Top));
            Assert.Equal("departure", Check((x, z) => z > 162 ? 199f : Plateau(x, z), Top));
        }

        [Fact]
        public void Hilltop_DownhillOrWithATowerIsRejected()
        {
            Assert.Equal("slope", Check((x, z) => Plateau(x, z) - 0.05f * (float)z, Top));
            Assert.Equal("uneven", Check((x, z) => z > 75 && z < 85 ? 230f : Plateau(x, z), Top));
        }

        [Fact]
        public void Score_PrefersNearFieldsUnlessHeightIsWanted()
        {
            Assert.True(StolSites.Score(in Field, 0, 500, 3000f, false) > StolSites.Score(in Top, 0, 500, 3000f, false));
            Assert.True(StolSites.Score(in Top, 0, 500, 3000f, true) > StolSites.Score(in Field, 0, 500, 3000f, true));
            Assert.True(StolSites.Score(in Field, 0, 100, 3000f, false) > StolSites.Score(in Field, 0, 2000, 3000f, false));
        }

        [Fact]
        public void MaxMass_LessOnAShorterStrip()
        {
            Assert.Equal(StolProfile.FieldMaxMass, StolProfile.MaxMass(500f, MaxMass, LandingSpeed, hilltop: false));
            Assert.InRange(StolProfile.MaxMass(400f, MaxMass, LandingSpeed, hilltop: false), 290000f, 320000f);
            Assert.Equal(0f, StolProfile.MaxMass(100f, MaxMass, LandingSpeed, hilltop: true));
        }

        private static StolSearch Search(GroundHeight g, float hill, System.Func<StolSite, bool> allowed)
        {
            var search = new StolSearch(0, 0, hill > 0f ? 0f : 1000f, hill, hill > 0f, g, g, allowed);
            for (int i = 0; i < 1000 && !search.Done; i++)
            {
                search.Step(5000, 5000);
            }
            Assert.True(search.Done);
            return search;
        }

        [Fact]
        public void Search_FindsAFieldAndAsksWhatIsAllowed()
        {
            StolSearch s = Search((x, z) => 50f, 0f, site => true);
            Assert.True(s.Found);
            Assert.Null(Check((x, z) => 50f, s.Result));
            Assert.False(Search((x, z) => 50f, 0f, site => false).Found);
        }

        [Fact]
        public void Search_FindsTheHilltop()
        {
            StolSearch s = Search(Plateau, 300f, site => true);
            Assert.True(s.Found);
            Assert.True(s.Result.Hilltop);
            Assert.Null(Check(Plateau, s.Result));
        }

        [Fact]
        public void Hilltop_BumpIsRejected()
        {
            Assert.Equal("kink", Check((x, z) => Plateau(x, z) + (z > 15 && z < 25 ? 0.4f : 0f), Top));
        }

        [Fact]
        public void Path_HeightIsTheIntegralOfItsSlope()
        {
            foreach (float blend in new[] { 0f, 700f })
            {
                float h = 0f;
                for (int left = 0; left < 3000; left++)
                {
                    Assert.True(System.Math.Abs(h - StolProfile.PathHeight(left, 0.015f, 500f, blend)) < 0.1f, $"{left} m, blend {blend}");
                    h += StolProfile.PathSlope(left + 0.5f, 0.015f, 500f, blend);
                }
                Assert.Equal(0.015f, StolProfile.PathSlope(100f, 0.015f, 500f, blend), 4);
                Assert.Equal(StolProfile.GlideSlope, StolProfile.PathSlope(900f, 0.015f, 500f, blend), 4);
            }
        }
    }
}

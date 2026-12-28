using System.Collections.Generic;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Net;
using Xunit;

namespace Nucleus.Tests
{
    public class LogisticsMapTextTests
    {
        private static DebugNeedRow Need(string at, float priority, bool assigned = false, string detail = "Long") =>
            new DebugNeedRow { Base = at, Kind = LogisticsNeedKind.AirbaseAd, Detail = detail, Priority = priority, Assigned = assigned };

        [Fact]
        public void Level_FollowsTheWorstSign()
        {
            Assert.Equal(BaseLevel.Good, LogisticsMapText.LevelOf(new DebugAirbaseRow { Pressure = 0.29f }));
            Assert.Equal(BaseLevel.Warn, LogisticsMapText.LevelOf(new DebugAirbaseRow { Pressure = 0.3f }));
            Assert.Equal(BaseLevel.Warn, LogisticsMapText.LevelOf(new DebugAirbaseRow { Missing = new AdCounts { Long = 1 } }));
            Assert.Equal(BaseLevel.Bad, LogisticsMapText.LevelOf(new DebugAirbaseRow { Pressure = AirbaseAssessment.HighPressure }));
            Assert.Equal(BaseLevel.Bad, LogisticsMapText.LevelOf(new DebugAirbaseRow { Barren = true }));
            Assert.Equal(BaseLevel.Bad, LogisticsMapText.LevelOf(new DebugAirbaseRow { Falling = true }));
        }

        [Fact]
        public void Airbase_ShowsTwoNeedsOfItsOwn_AndCountsTheRest()
        {
            var b = new DebugAirbaseRow
            {
                Key = "North", MainBase = true, Pressure = 0.45f,
                Standing = new AdCounts { Intercept = 3 }, Wanted = new AdCounts { Intercept = 1, Mid = 1, Long = 1 },
            };
            var needs = new List<DebugNeedRow> { Need("South", 99f), Need("North", 80f), Need("North", 62f, assigned: true), Need("North", 10f) };
            Assert.Equal("North MAIN\nAD 1/3  pressure 0.45\nAirbaseAd Long 80 OPEN\nAirbaseAd Long 62 ASSIGNED\n+1 needs", LogisticsMapText.Airbase(b, needs));
        }

        [Fact]
        public void Airbase_WithoutNeeds_HasTwoLines()
        {
            var b = new DebugAirbaseRow { Key = "Strip", Barren = true, Falling = true, Wanted = new AdCounts { Mid = 1 } };
            Assert.Equal("Strip FALLING\nNO AD 0/1  pressure 0.00", LogisticsMapText.Airbase(b, new List<DebugNeedRow>()));
        }

        [Fact]
        public void Need_WithoutAirbase_LeavesOutThePlace_AndGetsAMarker()
        {
            DebugNeedRow n = Need("", 40f, detail: "x 1.0, z 2.0 km");
            Assert.Equal("AirbaseAd 40 OPEN", LogisticsMapText.Need(n));
            var bases = new List<DebugAirbaseRow> { new DebugAirbaseRow { Key = "North" } };
            Assert.False(LogisticsMapText.IsAtShownBase(n, bases));
            Assert.False(LogisticsMapText.IsAtShownBase(Need("South", 1f), bases));
            Assert.True(LogisticsMapText.IsAtShownBase(Need("North", 1f), bases));
        }

        [Fact]
        public void Delivery_ShowsTheCargoLeft_WhenKnown()
        {
            var d = new DebugDeliveryRow { Kind = LogisticsNeedKind.LandSupply, Stage = DeliveryStage.EnRoute };
            Assert.Equal("LandSupply EN ROUTE", LogisticsMapText.Delivery(d));
            d.Left = 3;
            d.Full = 5;
            Assert.Equal("LandSupply EN ROUTE 3/5", LogisticsMapText.Delivery(d));
        }
    }
}

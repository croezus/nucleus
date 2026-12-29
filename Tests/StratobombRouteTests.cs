using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Tracker #106: stratobombers start and fly only where no known radar sees them before the dive.</summary>
    public class StratobombRouteTests
    {
        private const float Vortex = 0.001f;

        /// <summary>HLT-R: a Vortex is seen within about 18 km.</summary>
        private static SurfaceRadarSite Truck(double x, double z) => new SurfaceRadarSite(7, x, 30f, z, 50000f, 4f, 0.5f, 1f, "HLT-R");

        /// <summary>Radome: a Vortex is seen within about 36 km.</summary>
        private static SurfaceRadarSite Awacs(double x, double z) => new SurfaceRadarSite(8, x, 7000f, z, 100000f, 4f, 0.5f, 0.05f, "Radome");

        private static StratobombRadars Radars(SurfaceRadarSite? surface = null, SurfaceRadarSite? awacs = null, SurfaceRadarSite? fighter = null)
            => new StratobombRadars { Surface = List(surface), Awacs = List(awacs), Fighters = List(fighter) };

        private static List<SurfaceRadarSite> List(SurfaceRadarSite? s)
            => s.HasValue ? new List<SurfaceRadarSite> { s.Value } : new List<SurfaceRadarSite>();

        /// <summary>From an airfield at the origin to a target 90 km north; the preferred climb goes east.</summary>
        private static StratobombStart Start() => new StratobombStart
        {
            Pos = new XZ(0, 0), Alt = 50f, Target = new XZ(0, 90000), CruiseAlt = 16200f, DiveAngleDeg = 45f, Rcs = Vortex,
            ClimbDir = new Vec3(1f, 0f, 0f), Grounded = true,
        };

        private static StratobombStart Cruising()
        {
            StratobombStart s = Start();
            s.Alt = 16200f;
            s.Inbound = true;
            s.Grounded = false;
            s.Heading = new Vec3(0f, 0f, 1f);
            s.InitialDist = 90000f;
            return s;
        }

        [Fact]
        public void NoRadar_FliesStraightWithThePreferredClimb()
        {
            StratobombPlan p = StratobombRoute.Find(Start(), Radars());
            Assert.True(p.Hidden);
            Assert.False(p.HasVia);
            Assert.True(p.ClimbDir.X > 0.99f);
            Assert.Equal(90000f, p.Length, 0);
        }

        /// <summary>Tracker #130: the steep dive begins 11 km from the target; the way has to be hidden only up to where a 45 deg dive could begin.</summary>
        [Fact]
        public void SteepDive_NeedsNoLongerHiddenWay()
        {
            Assert.Equal(StratobombLogic.EarlyDiveDeg, StratobombLogic.CommitAngle(StratobombTuning.Default.DiveAngleDeg));
            Assert.Equal(40f, StratobombLogic.CommitAngle(40f));
            StratobombStart s = Cruising();
            s.DiveAngleDeg = StratobombTuning.Default.DiveAngleDeg;
            s.Pos = new XZ(0, 90000 - 17000);
            Assert.True(StratobombRoute.Find(s, Radars(Truck(0, 88000))).Hidden);
        }

        [Fact]
        public void RadarBesideTheAirfield_TurnsTheClimbToTheOtherSide()
        {
            StratobombPlan p = StratobombRoute.Find(Start(), Radars(Truck(22000, 0)));
            Assert.True(p.Hidden);
            Assert.True(p.ClimbDir.X < -0.99f);
        }

        [Fact]
        public void RadarAtTheAirfield_NoWay_AndNamesTheRadar()
        {
            StratobombPlan p = StratobombRoute.Find(Start(), Radars(Truck(3000, 0)));
            Assert.False(p.Hidden);
            Assert.Equal(7u, p.RadarId);
            Assert.Equal("HLT-R", p.RadarName);
        }

        [Fact]
        public void ShipRadarOnTheWay_IsFlownAround()
        {
            // Seen for certain below the ceiling line, within ~14 km sideways of a frigate-class radar.
            var frigate = new SurfaceRadarSite(9, 0, 30f, 45000, 60000f, 4f, 0.5f, 1f, "Frigate");
            StratobombStart s = Cruising();
            var radars = Radars(frigate);
            Assert.False(StratobombRoute.IsHidden(in s, new StratobombPlan { ClimbDir = s.ClimbDir }, in radars));
            StratobombPlan p = StratobombRoute.Find(in s, in radars);
            Assert.True(p.Hidden);
            Assert.True(p.HasVia);
            Assert.True(p.Length > 90000f);
            Assert.True(StratobombRoute.IsHidden(in s, in p, in radars));
        }

        [Fact]
        public void AwacsInTheMiddle_NoWay()
        {
            Assert.False(StratobombRoute.Find(Start(), Radars(awacs: Awacs(0, 45000))).Hidden);
            Assert.False(StratobombRoute.Find(Cruising(), Radars(awacs: Awacs(0, 45000))).Hidden);
        }

        [Fact]
        public void RadarAtTheTarget_DoesNotCount()
        {
            Assert.True(StratobombRoute.Find(Start(), Radars(Truck(500, 90000))).Hidden);
        }

        [Fact]
        public void FighterRadar_CountsOverTheAirfieldOnly()
        {
            var near = new SurfaceRadarSite(10, 5000, 4000f, 5000, 50000f, 4f, 0.5f, 0.15f, "Vortex", 0.75f);
            var far = new SurfaceRadarSite(10, 0, 14000f, 50000, 50000f, 4f, 0.5f, 0.15f, "Vortex", 0.75f);
            Assert.False(StratobombRoute.Find(Start(), Radars(fighter: near)).Hidden);
            Assert.True(StratobombRoute.Find(Start(), Radars(fighter: far)).Hidden);
        }

        [Fact]
        public void InTheAir_ALittleDetectionAtTheStartIsAccepted_WhenTheWayLeavesIt()
        {
            // The aircraft has just passed a radar: it is behind, the zone ends within the grace distance.
            StratobombStart s = Cruising();
            StratobombRadars radars = Radars(Truck(0, -5000));
            Assert.False(StratobombRoute.Find(in s, in radars).Hidden);
            s.Grace = 6000f;
            Assert.True(StratobombRoute.Find(in s, in radars).Hidden);
        }

        [Fact]
        public void ViaDone_WhenReachedOrPassed()
        {
            var via = new XZ(15000, 45000);
            var target = new XZ(0, 90000);
            Assert.False(StratobombRoute.ViaDone(new XZ(0, 0), via, target));
            Assert.True(StratobombRoute.ViaDone(new XZ(14000, 42000), via, target));
            Assert.True(StratobombRoute.ViaDone(new XZ(-15000, 60000), via, target));
        }

        private static List<SortieOption> TwoAirbases()
        {
            var bomb = new WeaponFacts { AntiSurface = 1f, IsGravityBomb = true, HeavyYield = true, Rounds = 2, IsInternalBay = true };
            var cap = default(Capability);
            cap.Add(in bomb);
            var kin = new AirframeKinematics { Known = true, MaxSpeed = 417f, CleanRcs = 0.0015f };
            return new List<SortieOption>
            {
                new SortieOption { Airbase = 0, AirbasePos = new XZ(0, 30000), Cap = cap, CleanRcs = 0.0015f, FlameoutAlt = 17858f, Kinematics = kin },
                new SortieOption { Airbase = 1, AirbasePos = new XZ(0, 0), Cap = cap, CleanRcs = 0.0015f, FlameoutAlt = 17858f, Kinematics = kin },
            };
        }

        private static List<SortieDemand> Demand(Dictionary<int, float> hidden) => new List<SortieDemand>
        {
            new SortieDemand
            {
                RequestId = 1, Role = MissionType.Strike, Count = 1, Target = new XZ(0, 60000), Priority = 100f, Kind = StrikeKind.Fortified,
                Stratobomb = true, StratobombMaxRcs = 0.005f, HiddenRoutes = hidden,
            },
        };

        [Fact]
        public void Launch_NeverFromAnAirbaseWithoutAHiddenRoute()
        {
            Assert.False(SortieChoice.Choose(Demand(new Dictionary<int, float>()), TwoAirbases(), 50000f, out _, out _, out _));
        }

        [Fact]
        public void Launch_TakesTheFartherAirbaseWithAHiddenRoute()
        {
            Assert.True(SortieChoice.Choose(Demand(new Dictionary<int, float> { [1] = 60000f }), TwoAirbases(), 50000f, out _, out int option, out _));
            Assert.Equal(1, option);
        }

        [Fact]
        public void Launch_WithoutTheRouteCheck_StillFliesFromASeenAirbase()
        {
            Assert.True(SortieChoice.Choose(Demand(null), TwoAirbases(), 50000f, out _, out int option, out _));
            Assert.Equal(0, option);
        }
    }
}

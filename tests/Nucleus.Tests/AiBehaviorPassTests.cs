using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class AiBehaviorPassTests
    {
        [Fact]
        public void LowAltPolicy_AgileJet_TargetsUnder90m()
        {
            float alt = LowAltPolicy.TargetRadarAlt(
                speed: 190f, gLimit: 9f, minAlt: 40f, maxRadius: 8f,
                isHelo: false, isAwacsOrSoj: false, hasGlideBomb: false, popUp: false);
            Assert.InRange(alt, 40f, 89f);
        }

        [Fact]
        public void LowAltPolicy_Nap_IsForAircraftWithRoomToPullOut()
        {
            // A subsonic Brawler (7.5 G) has the room at cruise, a fast Revoker (9 G) does not.
            Assert.True(LowAltPolicy.CanFlyNap(170f, 7.5f, 9f, 3.5f, 3f, 0.05f, false));
            Assert.False(LowAltPolicy.CanFlyNap(280f, 9f, 8f, 3.5f, 3f, 0.05f, false));
            Assert.True(LowAltPolicy.RoomNeeded(170f, 7.5f) < LowAltPolicy.RoomNeeded(280f, 9f));
            Assert.False(LowAltPolicy.CanFlyNap(170f, 7.5f, 9f, 2f, 3f, 0.05f, false));  // skill
            Assert.False(LowAltPolicy.CanFlyNap(170f, 12f, 7f, 3.5f, 3f, 0.05f, false)); // UCAV
            Assert.False(LowAltPolicy.CanFlyNap(170f, 7.5f, 15f, 3.5f, 3f, 0.05f, false)); // big airframe
            Assert.False(LowAltPolicy.CanFlyNap(90f, 7.5f, 9f, 3.5f, 3f, 0.05f, false)); // too slow
            Assert.False(LowAltPolicy.CanFlyNap(170f, 7.5f, 9f, 3.5f, 3f, 0.13f, false)); // steep ground ahead
            Assert.True(LowAltPolicy.CanFlyNap(170f, 7.5f, 9f, 3.5f, 3f, 0.13f, true));  // already there: stays
            Assert.InRange(LowAltPolicy.NapRadarAlt(170f, 7.5f), 35f, 44f);
        }

        /// <summary>TF6 (tracker #78): on gentle ground a bot goes as low as its pull-out allows, on steep ground it keeps the old height.</summary>
        [Theory]
        [InlineData(170f, 7.5f, 9f, 35f, 45f)]  // A-19
        [InlineData(200f, 9f, 8f, 35f, 45f)]    // FS-12 at cruise
        [InlineData(280f, 9f, 8f, 45f, 75f)]    // fast: higher, but far below the band's top
        [InlineData(220f, 12f, 7f, 45f, 50f)]   // Q-4D: never under 45 m
        public void LowAltPolicy_Adaptive_IsLowOnGentleGround(float speed, float g, float radius, float min, float max)
        {
            float steep = LowAltPolicy.TargetRadarAlt(speed, g, 60f, radius, false, false, false, false);
            Assert.InRange(LowAltPolicy.AdaptiveRadarAlt(steep, speed, g, radius, 3.5f, 3f, 0.05f), min, max);
            Assert.Equal(steep, LowAltPolicy.AdaptiveRadarAlt(steep, speed, g, radius, 3.5f, 3f, 0.6f));
            Assert.Equal(steep, LowAltPolicy.AdaptiveRadarAlt(steep, speed, g, radius, 3.5f, 3f, float.PositiveInfinity)); // no terrain map
            float last = 0f;
            for (float grade = 0f; grade < 0.6f; grade += 0.02f)
            {
                float h = LowAltPolicy.AdaptiveRadarAlt(steep, speed, g, radius, 3.5f, 3f, grade);
                Assert.InRange(h, last, steep);
                last = h;
            }
        }

        [Fact]
        public void LowAltPolicy_Adaptive_LeavesTheExceptionsAlone()
        {
            Assert.Equal(160f, LowAltPolicy.AdaptiveRadarAlt(160f, 200f, 5f, 15f, 3.5f, 3f, 0f)); // big airframe
            Assert.Equal(90f, LowAltPolicy.AdaptiveRadarAlt(90f, 200f, 9f, 8f, 2f, 3f, 0f));      // skill
            Assert.Equal(90f, LowAltPolicy.AdaptiveRadarAlt(90f, 100f, 9f, 8f, 3.5f, 3f, 0f));    // slow
            Assert.Equal(0f, LowAltPolicy.AdaptiveRadarAlt(0f, 200f, 9f, 8f, 3.5f, 3f, 0f));      // released: AWACS, glide bomb, pop-up
        }

        [Fact]
        public void LowAltPolicy_Smooth_ClimbsAtOnceAndSinksSlowly()
        {
            Assert.Equal(90f, LowAltPolicy.Smooth(40f, 90f, 0.5f));
            Assert.Equal(90f - LowAltPolicy.SinkPerSecond * 0.5f, LowAltPolicy.Smooth(90f, 40f, 0.5f));
            Assert.Equal(40f, LowAltPolicy.Smooth(41f, 40f, 0.5f));
            Assert.Equal(40f, LowAltPolicy.Smooth(float.NaN, 40f, 0.5f)); // first call
        }

        /// <summary>TF6 (tracker #78): the height of an air target matters only near weapon range, not 60 km away.</summary>
        [Fact]
        public void LowAltPolicy_FarAirTarget_KeepsTheAircraftLow()
        {
            Assert.True(LowAltPolicy.KeepLowForAirTarget(69000f, 10000f));
            Assert.True(LowAltPolicy.KeepLowForAirTarget(12000f, 10000f));
            Assert.False(LowAltPolicy.KeepLowForAirTarget(10500f, 10000f));
            Assert.True(LowAltPolicy.KeepLowForAirTarget(5000f, 1800f));
            Assert.False(LowAltPolicy.KeepLowForAirTarget(3500f, 1800f)); // gun: at least 4 km
        }

        /// <summary>TF6 (tracker #78): low on the long way home, vanilla's pattern height near the airfield.</summary>
        [Fact]
        public void LowAltPolicy_HomeHold_IsLowFarAwayAndVanillaNearTheField()
        {
            Assert.Equal(120f, LowAltPolicy.HomeHold(225f, 120f, 20000f, false), 2);
            Assert.Equal(90f, LowAltPolicy.HomeHold(225f, 45f, 20000f, false), 2); // nothing pulls the landing state up: a floor
            Assert.Equal(157.5f, LowAltPolicy.HomeHold(225f, 45f, 9000f, false), 2);
            Assert.Equal(225f, LowAltPolicy.HomeHold(225f, 45f, 3000f, false), 2);
            Assert.Equal(75f, LowAltPolicy.HomeHold(75f, 45f, 20000f, false), 2);  // never above vanilla
            Assert.Equal(150f, LowAltPolicy.HomeHold(150f, 200f, 20000f, false), 2);
        }

        [Fact]
        public void LowAltPolicy_GradeAhead_SeesTheSlopeOnTheWay()
        {
            var h = new ushort[100 * 100];
            for (int z = 0; z < 100; z++)
            {
                for (int x = 60; x < 100; x++)
                {
                    h[z * 100 + x] = Nucleus.Pure.Terrain.TerrainGrid.EncodeHeight((x - 59) * 30f); // 30 % from x = 1000 m on
                }
            }
            var t = new Nucleus.Pure.Terrain.TerrainGrid("t", -5000, -5000, 100f, 100, 100, h);
            Assert.True(LowAltPolicy.GradeAhead(t, 0, 0, 200f, 0f) > 0.2f);
            Assert.Equal(0f, LowAltPolicy.GradeAhead(t, 0, 0, -200f, 0f));
            Assert.Equal(float.PositiveInfinity, LowAltPolicy.GradeAhead(null, 0, 0, 200f, 0f));
        }

        [Fact]
        public void LowAltPolicy_HeavyLowGBomber_ScalesHigherSafely()
        {
            float agile = LowAltPolicy.TargetRadarAlt(
                speed: 170f, gLimit: 9f, minAlt: 40f, maxRadius: 8f,
                isHelo: false, isAwacsOrSoj: false, hasGlideBomb: false, popUp: false);
            float bomber = LowAltPolicy.TargetRadarAlt(
                speed: 280f, gLimit: 4.5f, minAlt: 60f, maxRadius: 16f,
                isHelo: false, isAwacsOrSoj: false, hasGlideBomb: false, popUp: false);
            Assert.True(bomber > agile + 40f, $"Expected bomber alt ({bomber}) > agile ({agile}) + 40");
            Assert.True(bomber <= LowAltPolicy.DefaultMaxMeters);
        }

        [Fact]
        public void LowAltPolicy_Exceptions_BypassClamping()
        {
            Assert.Equal(0f, LowAltPolicy.TargetRadarAlt(200f, 8f, 40f, 8f, false, isAwacsOrSoj: true, false, false));
            Assert.Equal(0f, LowAltPolicy.TargetRadarAlt(200f, 8f, 40f, 8f, false, false, hasGlideBomb: true, false));
            Assert.Equal(0f, LowAltPolicy.TargetRadarAlt(200f, 8f, 40f, 8f, false, false, false, popUp: true));
            Assert.Equal(0f, LowAltPolicy.TargetRadarAlt(200f, 8f, 40f, 8f, false, false, false, false, enabled: false));
        }

        [Fact]
        public void TvcController_AwacsLoiter_HoldsSlowSpeedAndVectorsDownward()
        {
            var state = default(TvcState);
            float thr = 0f;
            float axis1 = 1f;
            for (int i = 0; i < 60; i++)
            {
                var inp = new AwacsLoiterInput
                {
                    Speed = 105f,
                    TargetSpeed = 105f,
                    VelY = -1f,
                    Altitude = 7620f,
                    MinAltitude = 5000f,
                    SwivelLimitDeg = 120f,
                    Dt = 0.02f,
                };
                TvcController.AwacsLoiterStep(in inp, ref state, out thr, out axis1);
            }
            // Nozzles should vector downward (customAxis1 < 0.85 => > 18 deg) without entering reverse (> 0.50 => < 60 deg).
            Assert.InRange(axis1, 0.50f, 0.85f);
            Assert.InRange(thr, 0.52f, 0.90f);
        }

        [Fact]
        public void TvcController_AwacsLoiter_ArrestsSinkAndSlowStall()
        {
            var state = new TvcState { CustomAxis1 = 0.65f, Initialized = true };
            var sinkIn = new AwacsLoiterInput
            {
                Speed = 95f,
                TargetSpeed = 105f,
                VelY = -10f,
                Altitude = 5100f,
                MinAltitude = 5000f,
                SwivelLimitDeg = 120f,
                Dt = 0.02f,
            };
            TvcController.AwacsLoiterStep(in sinkIn, ref state, out float thrSink, out _);
            Assert.True(thrSink >= 0.92f);

            var slowIn = new AwacsLoiterInput
            {
                Speed = 72f,
                TargetSpeed = 105f,
                VelY = 0f,
                Altitude = 7000f,
                MinAltitude = 5000f,
                SwivelLimitDeg = 120f,
                Dt = 0.02f,
            };
            TvcController.AwacsLoiterStep(in slowIn, ref state, out float thrSlow, out float axisSlow);
            Assert.True(thrSlow >= 0.95f);
            Assert.True(axisSlow > 0.65f); // slewing back toward forward thrust
        }

        [Fact]
        public void PowerPolicy_ConservesFuelInSeparateAndDistantBvr()
        {
            // Separate RTB / Egress: MIL unless urgent defensive break
            Assert.False(PowerPolicy.AfterburnerAllowed(new PowerInput { Mode = BrainMode.Separate, Urgent = false }));
            Assert.True(PowerPolicy.AfterburnerAllowed(new PowerInput { Mode = BrainMode.Separate, Urgent = true }));

            // BVR: AB only when urgent and not low on fuel
            Assert.False(PowerPolicy.AfterburnerAllowed(new PowerInput { Mode = BrainMode.Bvr, Urgent = false, LowFuel = false }));
            Assert.True(PowerPolicy.AfterburnerAllowed(new PowerInput { Mode = BrainMode.Bvr, Urgent = true, LowFuel = false }));
            Assert.False(PowerPolicy.AfterburnerAllowed(new PowerInput { Mode = BrainMode.Bvr, Urgent = true, LowFuel = true }));

            // WVR & MissileDefeat always allowed
            Assert.True(PowerPolicy.AfterburnerAllowed(new PowerInput { Mode = BrainMode.Wvr, LowFuel = true }));
            Assert.True(PowerPolicy.AfterburnerAllowed(new PowerInput { Mode = BrainMode.MissileDefeat, LowFuel = true }));
        }

        [Theory]
        [InlineData(true, -1, true)]   // takeoff
        [InlineData(false, -1, false)] // combat / transit state
        [InlineData(false, 0, false)]  // Joining_Pattern: the way home
        [InlineData(false, 1, false)]  // Turning_to_Final
        [InlineData(false, 2, true)]   // Stabilized_Approach
        [InlineData(false, 3, true)]   // Vertical_Touchdown
        [InlineData(false, 4, true)]   // Touched_Down: reverse thrust, tail hook
        [InlineData(false, 5, true)]   // Aborting_Landing
        public void PowerPolicy_NoMilCapOnTakeoffAndLateLanding(bool takingOff, int landingMode, bool expected)
        {
            Assert.Equal(expected, PowerPolicy.RunwayPhaseNeedsFullPower(takingOff, landingMode));
        }

        [Fact]
        public void PriorityTable_Default_PrioritizesAirDefenceOverVehiclesInAllSets()
        {
            PriorityTable t = PriorityTable.Default();
            foreach (string set in new[] { "offense", "defense", "attrition" })
            {
                float ad = t.Of(set, TargetClass.AirDefence, null, null);
                float veh = t.Of(set, TargetClass.Vehicle, null, null);
                Assert.True(ad > veh, $"Set '{set}': expected AirDefence ({ad}) > Vehicle ({veh})");
            }
        }
    }
}

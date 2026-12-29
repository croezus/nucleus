using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    public class LaserSteerPolicyTests
    {
        private static LaserSteerInput Missile(float offAxis, bool steering = false, float impact = float.NaN) => new LaserSteerInput
        {
            Steering = steering,
            OffAxisDeg = offAxis,
            ConeDeg = 90f,
            IsMissile = true,
            SecondsToImpact = impact,
            Speed = 220f,
            TurnG = 2f,
            SlewDegPerSec = 15f,
            BurnSeconds = 1.4f,
            Charge = 0.3f,
        };

        [Theory]
        [InlineData(60f, false, false)] // well inside the cone: keep the orbit
        [InlineData(80f, false, true)]  // near the edge
        [InlineData(150f, false, true)] // behind the wing line
        [InlineData(60f, true, true)]   // already turning: go on until well inside
        [InlineData(45f, true, false)]
        public void WantsTurn_HasHysteresis(float offAxis, bool steering, bool expected)
        {
            Assert.Equal(expected, LaserSteerPolicy.WantsTurn(Missile(offAxis, steering)));
        }

        [Fact]
        public void WantsTurn_ScalesWithTheCone()
        {
            LaserSteerInput i = Missile(40f);
            Assert.False(LaserSteerPolicy.WantsTurn(i));
            i.ConeDeg = 45f;
            Assert.True(LaserSteerPolicy.WantsTurn(i));
            i.ConeDeg = 180f; // no limit: nothing to turn for
            i.OffAxisDeg = 170f;
            Assert.False(LaserSteerPolicy.WantsTurn(i));
        }

        [Fact]
        public void WantsTurn_SkipsTargetALevelTurnCannotBringIn()
        {
            LaserSteerInput i = Missile(95f);
            i.ElevationDeg = 80f;
            Assert.False(LaserSteerPolicy.WantsTurn(i));
        }

        [Fact]
        public void WantsTurn_SkipsMissileThatHitsFirst()
        {
            // 80 deg of turn at 220 m/s and 2 g is about 15.6 s, plus 4.7 s to aim and 1.4 s to burn.
            Assert.False(LaserSteerPolicy.WantsTurn(Missile(150f, impact: 15f)));
            Assert.True(LaserSteerPolicy.WantsTurn(Missile(150f, impact: 30f)));
            Assert.True(LaserSteerPolicy.WantsTurn(Missile(150f, impact: float.PositiveInfinity)));
        }

        [Fact]
        public void WantsTurn_AircraftNeedsCharge()
        {
            LaserSteerInput i = Missile(120f);
            i.IsMissile = false;
            i.Charge = 0.6f;
            Assert.False(LaserSteerPolicy.WantsTurn(i));
            i.Steering = true;
            Assert.True(LaserSteerPolicy.WantsTurn(i));
            i.Charge = 0.5f;
            Assert.False(LaserSteerPolicy.WantsTurn(i));
            i.Steering = false;
            i.Charge = 0.75f;
            Assert.True(LaserSteerPolicy.WantsTurn(i));
        }

        [Fact]
        public void WantsTurn_NoseLaserNeedsNoTimeToAim()
        {
            // Medusa, 30° cone: turns from 23.4° until 16.5°. 26.6° at 220 m/s and 2 g is 5.2 s, plus 1.6 s of burn.
            LaserSteerInput i = Missile(50f, impact: 7f);
            i.ConeDeg = 30f;
            i.SlewDegPerSec = float.PositiveInfinity;
            i.BurnSeconds = LaserSteerPolicy.BurnSeconds(120f);
            Assert.True(LaserSteerPolicy.WantsTurn(i));
            i.SecondsToImpact = 6f;
            Assert.False(LaserSteerPolicy.WantsTurn(i));
            i.SecondsToImpact = 20f;
            i.OffAxisDeg = 20f;
            Assert.False(LaserSteerPolicy.WantsTurn(i));
            i.Steering = true;
            Assert.True(LaserSteerPolicy.WantsTurn(i));
        }

        [Fact]
        public void AimSeconds_IsLimitedToTheInnerCone()
        {
            Assert.Equal(2f, LaserSteerPolicy.AimSeconds(30f, 90f, 15f), 3);
            Assert.Equal(90f * LaserSteerPolicy.StartFraction / 15f, LaserSteerPolicy.AimSeconds(150f, 90f, 15f), 3);
            Assert.Equal(2f, LaserSteerPolicy.AimSeconds(30f, 90f, 0f), 3); // unknown rate: 15 deg/s
        }

        [Theory]
        [InlineData(true, true, false, 0f, true)]   // the laser is on a missile inside the cone
        [InlineData(true, true, false, 2.9f, true)] // between two targets
        [InlineData(true, true, false, 3.1f, false)]
        [InlineData(true, true, false, float.PositiveInfinity, false)] // no missile yet
        [InlineData(true, false, false, 0f, false)] // the course is not allowed here: back to the station first
        [InlineData(false, true, false, 0f, false)] // nose laser
        [InlineData(true, true, true, 16f, true)]   // recharging for the next Piledriver: no orbit in between
        [InlineData(true, true, true, 30f, false)]
        [InlineData(true, false, true, 5f, false)]
        public void WantsSteady_WhileTheTurretWorks(bool turret, bool courseAllowed, bool recharging, float sinceMissile, bool expected)
            => Assert.Equal(expected, LaserSteerPolicy.WantsSteady(turret, courseAllowed, recharging, sinceMissile));

        [Theory]
        [InlineData(true, false, false, -1f, true)]   // on station any course is fine
        [InlineData(false, false, false, 1f, false)]  // off station without missile defence: back to it first
        [InlineData(false, true, false, -1f, true)]   // missile defence: also away from the station
        [InlineData(false, true, true, -0.5f, false)] // too far: only courses that lead back
        [InlineData(false, true, true, 0.5f, true)]
        public void CourseAllowed_OffStationForMissileDefence(bool onStation, bool duty, bool returning, float cosToStation, bool expected)
            => Assert.Equal(expected, LaserSteerPolicy.CourseAllowed(onStation, duty, returning, cosToStation));

        [Fact]
        public void ReturnFirst_AtTwiceTheLeash_UntilWellInside()
        {
            const float Leash = 15000f;
            Assert.False(LaserSteerPolicy.ReturnFirst(21500f, Leash, false)); // tracker #86, bookmark 8
            Assert.False(LaserSteerPolicy.ReturnFirst(29900f, Leash, false));
            Assert.True(LaserSteerPolicy.ReturnFirst(30100f, Leash, false));
            Assert.True(LaserSteerPolicy.ReturnFirst(24100f, Leash, true));
            Assert.False(LaserSteerPolicy.ReturnFirst(23900f, Leash, true));
        }

        [Theory]
        [InlineData(0f, 60f, 0f, 30f, 2f)]     // same plane: tilt only
        [InlineData(90f, 60f, 0f, 60f, 6f)]    // a quarter turn about the nose axis
        [InlineData(0f, 10f, 90f, 10f, 6f)]    // near the nose a small angle still needs the whole turn
        [InlineData(0f, 30f, 180f, 30f, 4f)]   // opposite side: tilts through the nose instead of turning
        [InlineData(170f, 40f, -170f, 40f, 20f / 15f)] // the turn wraps around
        [InlineData(0f, 0f, 90f, 30f, 2f)]     // beam along the nose: direction unknown, tilt only
        public void TurretAimSeconds_TurnsAboutTheNoseAxis(float roll1, float tilt1, float roll2, float tilt2, float expected)
            => Assert.Equal(expected, LaserSteerPolicy.TurretAimSeconds(Dir(roll1, tilt1), Dir(roll2, tilt2), 15f), 2);

        [Theory]
        [InlineData(false, 41f, false)] // still rolling out: the course follows the flight path
        [InlineData(false, -41f, false)]
        [InlineData(false, 9f, true)]
        [InlineData(false, -9f, true)]
        [InlineData(true, 41f, true)]   // once taken it stays
        public void CourseSettled_OnlyWithTheWingsAlmostLevel(bool settled, float bank, bool expected)
            => Assert.Equal(expected, LaserSteerPolicy.CourseSettled(settled, bank));

        [Theory]
        [InlineData(8900f, 7620f, 8650f)]
        [InlineData(5000f, 7620f, 5250f)]
        [InlineData(7700f, 7620f, 7620f)]
        public void SteadyHeight_StepsTowardsTheOrbit(float self, float orbit, float expected)
            => Assert.Equal(expected, LaserSteerPolicy.SteadyHeight(self, orbit));

        [Theory]
        [InlineData(true, true, true, 60f, true)]    // the duty: as before, straight on and turns
        [InlineData(false, true, true, 60f, true)]
        [InlineData(true, false, true, 0f, true)]    // no duty, but the laser is on a Piledriver: straight on
        [InlineData(true, false, true, 2.9f, true)]
        [InlineData(true, false, true, 3.1f, false)]
        [InlineData(false, false, true, 0f, false)]  // no turn away from the station without the duty
        [InlineData(true, true, false, 0f, false)]   // no Piledrivers left
        public void OffStationDefence_StraightOnWhileTheLaserIsOnAPiledriver(bool steady, bool duty, bool piledrivers, float since, bool expected)
            => Assert.Equal(expected, LaserSteerPolicy.OffStationDefence(steady, duty, piledrivers, since));

        [Theory]
        [InlineData(0.02f, 0.005f)]
        [InlineData(0.02f, 0.01f)]
        [InlineData(0.02f, 0.02f)]
        [InlineData(0.04f, 0.005f)]
        [InlineData(0.04f, 0.01f)]
        [InlineData(0.04f, 0.02f)]
        public void StraightCourse_DoesNotSwing(float p, float d)
        {
            foreach (float bank in new[] { 41f, -41f, 70f })
            {
                foreach (float height in new[] { 7620f, 8900f }) // at the orbit's height, and well above it (#3051)
                {
                    var sim = new LaserSteadySim { RollP = p, RollD = d, Bank = bank, Height = height };
                    sim.Run(40f);
                    string what = "bank " + bank + " height " + height + ": rolling until " + sim.LastRolling + " s, overshoot " + sim.Overshoot;
                    Assert.True(sim.LastRolling < 6f, what);
                    Assert.True(sim.Overshoot < 15f, what);
                }
            }
        }

        [Fact]
        public void StraightCourse_SwungBefore()
        {
            // Tacview 20261226-160322, #3051: +70 -> -84 -> +78 deg at 8900 m, level only after 18 s.
            var sim = new LaserSteadySim { Old = true, Bank = 70f, Height = 8900f };
            sim.Run(40f);
            Assert.True(sim.LastRolling > 10f, "rolling until " + sim.LastRolling);
            Assert.True(sim.Overshoot > 45f, "overshoot " + sim.Overshoot);
        }

        /// <summary>Direction in the aircraft's frame: tilt from the nose (deg), towards the side given by the roll from "up".</summary>
        private static Vec3 Dir(float rollDeg, float tiltDeg)
        {
            double r = rollDeg * System.Math.PI / 180.0, t = tiltDeg * System.Math.PI / 180.0;
            return new Vec3((float)(System.Math.Sin(t) * System.Math.Sin(r)), (float)(System.Math.Sin(t) * System.Math.Cos(r)), (float)System.Math.Cos(t));
        }
    }
}

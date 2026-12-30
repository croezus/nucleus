using System;
using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>BL4 (tracker #171): the AWACS station gives way to fighters that fly at it. The enemy comes from +x, the rear is at -x.</summary>
    public class AwacsStandoffTests
    {
        private const float Standoff = 90000f;
        private static readonly XZ Station = new XZ(0, 0);
        private static readonly XZ Rear = new XZ(-60000, 0);
        private static readonly Func<XZ, float> Quiet = p => 0f;

        private static InterceptCandidate Fighter(double x, float velX = -250f, float altitude = 8000f, float age = 1f)
            => new InterceptCandidate { Id = 7, Pos = new XZ(x, 0), VelX = velX, Altitude = altitude, TrackAge = age };

        private static XZ Orbit(AwacsStandoffState s, double now, Func<XZ, float> risk = null, double map = 0, XZ? rear = null, params InterceptCandidate[] enemies)
            => AwacsStandoff.Orbit(Station, rear ?? Rear, new List<InterceptCandidate>(enemies), Standoff, 0.1f, risk ?? Quiet, map, map, now, s);

        [Theory]
        [InlineData(70000, -20000)] // back until it is 90 km away
        [InlineData(30000, -40000)] // no further than 40 km
        [InlineData(95000, 0)] // far enough already
        public void FighterOnItsWay_MovesTheStationBack(double fighter, double expected)
        {
            XZ p = Orbit(new AwacsStandoffState(), 0, enemies: Fighter(fighter));
            Assert.Equal(expected, p.X, 0);
            Assert.Equal(0, p.Z, 0);
        }

        [Fact]
        public void OnlyFreshHighFightersComingCloser()
        {
            Assert.Equal(0, Orbit(new AwacsStandoffState(), 0, enemies: Fighter(60000, velX: 250f)).X, 0); // flies away
            Assert.Equal(0, Orbit(new AwacsStandoffState(), 0, enemies: Fighter(60000, altitude: 1500f)).X, 0);
            Assert.Equal(0, Orbit(new AwacsStandoffState(), 0, enemies: Fighter(60000, age: 90f)).X, 0); // an old track
            InterceptCandidate bomber = Fighter(60000);
            bomber.IsHeavyOrBomber = true;
            Assert.Equal(0, Orbit(new AwacsStandoffState(), 0, enemies: bomber).X, 0);
        }

        [Fact]
        public void ReturnsTwoMinutesAfterTheLastThreat()
        {
            var s = new AwacsStandoffState();
            Orbit(s, 100, enemies: Fighter(70000));
            Assert.Equal(-20000, Orbit(s, 210).X, 0);
            Assert.Equal(0, Orbit(s, 230).X, 0);
            Assert.False(s.Moved);
        }

        [Fact]
        public void SmallChangesDoNotMoveItAgain()
        {
            var s = new AwacsStandoffState();
            Orbit(s, 0, enemies: Fighter(70000));
            Assert.Equal(-20000, Orbit(s, 10, enemies: Fighter(67000)).X, 0);
            Assert.Equal(-30000, Orbit(s, 20, enemies: Fighter(60000)).X, 0);
            Assert.Equal(-30000, Orbit(s, 30, enemies: Fighter(80000)).X, 0); // and it does not come back while one is there
        }

        [Fact]
        public void StaysInsideTheMapTheRearAndSafeGround()
        {
            Assert.Equal(-15000, Orbit(new AwacsStandoffState(), 0, map: 40000, enemies: Fighter(30000)).X, 0); // 20 km to the border, 4 km margin
            Assert.Equal(-10000, Orbit(new AwacsStandoffState(), 0, rear: new XZ(-10000, 0), enemies: Fighter(30000)).X, 0);
            Assert.Equal(-10000, Orbit(new AwacsStandoffState(), 0, risk: p => p.X < -11000 ? 0.5f : 0f, enemies: Fighter(30000)).X, 0);
            Assert.Equal(0, Orbit(new AwacsStandoffState(), 0, rear: Station, enemies: Fighter(30000)).X, 0); // no rear to go to
        }

        [Fact]
        public void SwitchedOff_KeepsTheStation()
        {
            var s = new AwacsStandoffState();
            Assert.Equal(0, AwacsStandoff.Orbit(Station, Rear, new List<InterceptCandidate> { Fighter(30000) }, 0f, 0.1f, Quiet, 0, 0, 0, s).X, 0);
            Assert.False(s.Moved);
        }
    }
}

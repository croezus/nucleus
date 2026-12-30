using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    public class HeloSightTests
    {
        /// <summary>20 x 20 km, a ridge along X = 0 that ends at Z = <paramref name="endZ"/>; flat land at 50 m around it.</summary>
        private static TerrainGrid Ridge(float peak, float halfWidth = 500f, float endZ = float.MaxValue)
        {
            const int N = 200;
            var data = new ushort[N * N];
            for (int i = 0; i < data.Length; i++)
            {
                double x = -10000 + (i % N + 0.5) * 100.0;
                double z = -10000 + (i / N + 0.5) * 100.0;
                double up = z < endZ && Math.Abs(x) < halfWidth ? peak * (1.0 - Math.Abs(x) / halfWidth) : 0.0;
                data[i] = TerrainGrid.EncodeHeight(50f + (float)up);
            }
            return new TerrainGrid("Ridge", -10000, -10000, 100f, N, N, data);
        }

        private static HeloSightInput Look(float ownX, float ralt = 45f, bool los = false, float now = 0f, float minRange = 0f) => new HeloSightInput
        {
            Now = now, TargetId = 7, OwnX = ownX, OwnZ = 0, RadarAlt = ralt, TargetX = 3000, TargetY = 52f, TargetZ = 0,
            MinRange = minRange, MaxRange = 8000f, HasLos = los,
        };

        [Fact]
        public void ClimbsJustHighEnoughToSeeOverALowRidge()
        {
            TerrainGrid g = Ridge(100f);
            HeloSightState st = default;
            HeloSight.Step(g, Look(-1000), ref st);
            Assert.Equal(HeloSightKind.Climb, st.Kind);
            Assert.InRange(st.Agl, HeloTactics.NoeCruiseMeters, HeloTactics.PopUpMaxMeters);
            Assert.True(g.HasLineOfSight(-1000, 50f + st.Agl, 0, 3000, 62f, 0));
            Assert.False(g.HasLineOfSight(-1000, 50f + st.Agl - 25f, 0, 3000, 62f, 0)); // and not much higher than needed
        }

        [Fact]
        public void OpenGroundNeedsNoClimb()
        {
            HeloSightState st = default;
            HeloSight.Step(Ridge(0f), Look(-3000), ref st);
            Assert.Equal(HeloSightKind.Climb, st.Kind);
            Assert.Equal(HeloTactics.NoeCruiseMeters, st.Agl, 0);
        }

        [Fact]
        public void GoesAroundAHighRidgeInsteadOfHangingInTheAir()
        {
            TerrainGrid g = Ridge(400f, endZ: 1000f);
            HeloSightState st = default;
            HeloSight.Step(g, Look(-1500), ref st);
            Assert.Equal(HeloSightKind.Move, st.Kind);
            Assert.True(HeloSight.SightAgl(g, 3000, 52f, 0, -1500, 0) > HeloTactics.PopUpMaxMeters);
            Assert.True(HeloSight.SightAgl(g, 3000, 52f, 0, st.X, st.Z) <= HeloTactics.PopUpMaxMeters);
            double x = st.X, z = st.Z;
            HeloSight.Step(g, Look(-1500, now: 1f), ref st);
            Assert.Equal((x, z), (st.X, st.Z)); // keeps its choice
        }

        [Fact]
        public void NoPlaceToSeeFromKeepsTheOldPopUp()
        {
            HeloSightState st = default;
            HeloSight.Step(Ridge(1500f), Look(-6000), ref st);
            Assert.Equal(HeloSightKind.None, st.Kind);
        }

        [Fact]
        public void PlacesInsideTheMinimumRangeDoNotCount()
        {
            HeloSightState st = default;
            HeloSight.Step(Ridge(400f, endZ: 1000f), Look(-1500, minRange: 7500f), ref st);
            Assert.Equal(HeloSightKind.None, st.Kind);
        }

        [Fact]
        public void ClimbsOnWhileTheGameSeesNothingAndStopsAtTheTop()
        {
            TerrainGrid g = Ridge(100f);
            HeloSightState st = default;
            float ralt = 45f;
            for (int t = 0; t < 30; t++)
            {
                HeloSight.Step(g, Look(-1000, ralt, now: t), ref st);
                ralt = st.Agl;
            }
            Assert.Equal(HeloTactics.PopUpMaxMeters, st.Agl, 0);

            st = default;
            HeloSight.Step(g, Look(-1000), ref st);
            float first = st.Agl;
            HeloSight.Step(g, Look(-1000, first, now: 1f), ref st);
            Assert.Equal(first, st.Agl, 1); // up there for less than 2 s
            HeloSight.Step(g, Look(-1000, first, los: true, now: 5f), ref st);
            Assert.Equal(first, st.Agl, 1); // it sees: enough
        }

        /// <summary>HT3: on a slope the needed height swings around the 160 m limit from cell to cell; the helicopter keeps its choice.</summary>
        [Fact]
        public void AClimbIsNotDroppedWhenTheNeededHeightSwingsAroundTheLimit()
        {
            TerrainGrid g = Ridge(131f);
            Assert.InRange(Need(g, -600), 140f, 160f);
            Assert.InRange(Need(g, -1000), 165f, 200f);
            HeloSightState st = default;
            float ralt = 45f;
            for (int t = 0; t < 20; t++)
            {
                HeloSight.Step(g, Look(t % 4 < 2 ? -600 : -1000, ralt, now: t), ref st);
                Assert.Equal(HeloSightKind.Climb, st.Kind);
                ralt = Math.Min(st.Agl, ralt + 6f);
            }
        }

        [Fact]
        public void HoldsTheHeightFromWhichItSeesTheTarget()
        {
            TerrainGrid g = Ridge(131f);
            float need = Need(g, -1000);
            HeloSightState st = default;
            HeloSight.Step(g, Look(-1000, 212f, los: true), ref st);
            Assert.Equal(HeloSightKind.Climb, st.Kind);
            Assert.InRange(st.Agl, need - 1f, HeloSight.HoldMaxMeters);
        }

        [Fact]
        public void AMoveIsNotDroppedAtOneHandyCell()
        {
            TerrainGrid g = Ridge(131f);
            Assert.InRange(Need(g, -600), 140f, 160f);
            var st = new HeloSightState { TargetId = 7, Kind = HeloSightKind.Move, X = -600, Z = 2000 };
            HeloSight.Step(g, Look(-600), ref st);
            Assert.Equal(HeloSightKind.Move, st.Kind);
            Assert.Equal(2000, st.Z, 0);
        }

        [Fact]
        public void AtItsPlaceItClimbsAlsoAboveTheNormalLimit()
        {
            TerrainGrid g = Ridge(131f);
            Assert.InRange(Need(g, -1000), 165f, 200f);
            var st = new HeloSightState { TargetId = 7, Kind = HeloSightKind.Move, X = -800, Z = 0 };
            HeloSight.Step(g, Look(-1000), ref st);
            Assert.Equal(HeloSightKind.Climb, st.Kind);
            Assert.Equal(Need(g, -1000), st.Agl, 0);
        }

        [Fact]
        public void AFreshPopUpStillStopsAtTheNormalLimit()
        {
            HeloSightState st = default;
            HeloSight.Step(Ridge(131f), Look(-1000), ref st);
            Assert.Equal(HeloSightKind.Move, st.Kind);
        }

        private static float Need(TerrainGrid g, float x) => HeloSight.SightAgl(g, 3000, 52f, 0, x, 0);

        [Fact]
        public void AnotherTargetStartsAnew()
        {
            TerrainGrid g = Ridge(100f);
            HeloSightState st = default;
            for (int t = 0; t < 10; t++)
            {
                HeloSight.Step(g, Look(-1000, 200f, now: t), ref st);
            }
            Assert.True(st.Extra > 0f);
            HeloSightInput other = Look(-1000, 200f, now: 11f);
            other.TargetId = 8;
            HeloSight.Step(g, in other, ref st);
            Assert.Equal(0f, st.Extra);
        }

        /// <summary>A slow helicopter takes only cover it reaches in time; the search of the planes is unchanged by the new fields.</summary>
        [Fact]
        public void AHelicopterTakesOnlyCoverItReaches()
        {
            TerrainGrid g = Ridge(300f, halfWidth: 300f);
            var q = new CoverQuery
            {
                Dem = g, OwnX = -1600, OwnY = 90f, OwnFwdX = 1f, OwnSpeed = 60f, ClearanceAgl = 45f, ThreatX = -9000, ThreatY = 500f,
                Tti = 12f, MaxCoverDist = 3000f, MaxTtiFraction = 0.85f, MinSpeed = 40f, OnlyReachable = true,
            };
            Assert.False(TerrainEvasion.FindBestCover(in q).Found); // 2 km to the far side of the ridge
            q.Tti = 60f;
            TerrainCoverResult far = TerrainEvasion.FindBestCover(in q);
            Assert.True(far.Found);
            Assert.InRange(far.TimeToCover, 20f, 51f); // at 60 m/s, not at the 120 m/s of the planes
            q.Tti = 12f;
            q.MinSpeed = 0f;
            q.OnlyReachable = false;
            Assert.True(TerrainEvasion.FindBestCover(in q).Found);
        }
    }
}

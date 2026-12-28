using System;
using System.Collections.Generic;
using Nucleus.Pure.Airfield;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Tactics;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class NotchAndTaxiTests
    {
        [Fact]
        public void NotchDirection_LevelFlight_IsPerpendicularOnLatchedSide()
        {
            var own = new Vec3(0f, 100f, 0f);
            var radar = new Vec3(0f, 100f, 10000f); // due north

            Vec3 right = Geometry.NotchDirection(own, radar, +1f, 0f, 300f, 0f);
            Vec3 left = Geometry.NotchDirection(own, radar, -1f, 0f, 300f, 0f);

            // Right of north is east (+X); left of north is west (-X).
            Assert.True(right.X > 0.99f && Math.Abs(right.Z) < 0.02f);
            Assert.True(left.X < -0.99f && Math.Abs(left.Z) < 0.02f);
        }

        [Fact]
        public void NotchDirection_DivingUnderLookDownMissile_Keeps3DRadialSpeedInsideNotch()
        {
            // Missile is 8 km north and 2.5 km above us; aircraft diving at -45 m/s at 300 m/s total speed.
            var own = new Vec3(0f, 500f, 0f);
            var missile = new Vec3(0f, 3000f, 8000f);
            float speed = 300f;
            float vy = -45f;
            float vh = (float)Math.Sqrt(speed * speed - vy * vy);

            Vec3 dir = Geometry.NotchDirection(own, missile, +1f, vy, speed, 0f);
            var vel3D = new Vec3(dir.X * vh, vy, dir.Z * vh);
            Vec3 los3D = (own - missile).Normalized;

            float radial3D = Math.Abs(Vec3.Dot(los3D, vel3D));
            Assert.True(radial3D < 1.0f, $"Expected 3D radial speed ~0 m/s, got {radial3D:0.00} m/s");
        }

        [Fact]
        public void EvasionWeave_ActiveDopplerNotchBeam_HoldsZeroWeave()
        {
            DefeatPlanner.EvasionWeave(12.3f, 0.5f, 5000f, 5.0f, radar: true, DefenceManeuver.Beam,
                out float hdgNotch, out float altNotch, notchActive: true);
            Assert.Equal(0f, hdgNotch);
            Assert.Equal(0f, altNotch);

            // Without notch physics (vanilla), weave still runs.
            DefeatPlanner.EvasionWeave(12.3f, 0.5f, 5000f, 5.0f, radar: true, DefenceManeuver.Beam,
                out float hdgVanilla, out float altVanilla, notchActive: false);
            Assert.True(Math.Abs(hdgVanilla) > 1f || Math.Abs(altVanilla) > 10f);
        }

        [Fact]
        public void TerrainEvasion_PreferBeamSide_RejectsForwardIntoMissileRidge()
        {
            // Build a 10x10 km DEM with a tall ridge placed at +45 deg (forward toward missile north).
            var data = new ushort[100 * 100];
            ushort ridge = TerrainGrid.EncodeHeight(400f);
            data[57 * 100 + 57] = ridge;
            data[57 * 100 + 56] = ridge;
            data[56 * 100 + 57] = ridge;
            var dem = new TerrainGrid("Test", -5000, -5000, 100f, 100, 100, data);

            TerrainCoverResult res = TerrainEvasion.FindBestCover(new CoverQuery
            {
                Dem = dem,
                OwnX = 0, OwnY = 120f, OwnZ = 0,
                OwnFwdX = 0f, OwnFwdZ = 1f,
                OwnSpeed = 300f,
                ClearanceAgl = 90f,
                ThreatX = 0, ThreatY = 300f, ThreatZ = 5000,
                HasSeparateMissile = false,
                MslX = 0, MslY = 300f, MslZ = 5000,
                Tti = 8f,
                HadPrevMask = false, PrevMaskX = 0, PrevMaskZ = 0,
                EarthCurvature = false,
                PreferBeamSide = true,
                MaxCoverDist = 3500f,
                MaxTtiFraction = 0.65f,
            });

            // Any chosen cover (if found) must NOT lie in the forward <70 deg cone toward the missile.
            if (res.Found)
            {
                double len = Math.Sqrt(res.X * res.X + res.Z * res.Z);
                double cosToThreat = res.Z / len;
                Assert.True(cosToThreat <= Math.Cos(69.0 * Math.PI / 180.0),
                    $"Cover point ({res.X:0}, {res.Z:0}) is too far forward toward the missile.");
            }
        }

        /// <summary>Tracker #87: cover is looked for along the beam that is flown, never on the other side or in a drag.</summary>
        [Theory]
        [InlineData(1f)]
        [InlineData(-1f)]
        public void TerrainEvasion_CoverStaysOnTheBeamThatIsFlown(float side)
        {
            const int n = 200;
            var data = new ushort[n * n];
            for (int iz = 0; iz < n; iz++)
            {
                data[iz * n + 130] = TerrainGrid.EncodeHeight(900f); // a wall between the radar (east) and the aircraft
            }
            var dem = new TerrainGrid("Wall", -10000, -10000, 100f, n, n, data);
            TerrainCoverResult res = TerrainEvasion.FindBestCover(new CoverQuery
            {
                Dem = dem, OwnX = 0, OwnY = 2500f, OwnFwdZ = side, OwnSpeed = 250f, ClearanceAgl = 85f,
                ThreatX = 9000, ThreatY = 50f, Tti = 25f, MaxCoverDist = 3500f, MaxTtiFraction = 0.65f,
                PreferBeamSide = true, BeamSide = side,
            });

            Assert.True(res.Found);
            // Radar to the east: right of its bearing is south.
            Assert.True(side > 0f ? res.Z < 0 : res.Z > 0, "wrong side: z " + res.Z);
            double off = System.Math.Atan2(System.Math.Abs(res.Z), res.X) * 180.0 / System.Math.PI;
            Assert.InRange(off, 70.0, 110.0);
        }

        /// <summary>The defence ends when the warning does, not when the missile only looks beaten.</summary>
        [Theory]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]  // passive ARH: the RWR is silent
        [InlineData(false, true, false)]  // IR, optical
        public void RadarMissileOnTheRwrIsStillAThreat(bool radarSeeker, bool emitting, bool expected)
            => Assert.Equal(expected, DefeatPlanner.StillWarned(radarSeeker, emitting));

        [Fact]
        public void TaxiSteering_ApproachingCorner_DoesNotCut20MetersEarly()
        {
            // Aircraft heading north (+Z) approaching a 90-degree right turn to east (+X) at (0, 0, 15).
            var waypoints = new List<TaxiPoint>
            {
                new TaxiPoint(0f, 0f, 15f),
                new TaxiPoint(40f, 0f, 15f),
                new TaxiPoint(40f, 0f, 60f),
            };
            var self = new TaxiPoint(0f, 0f, 0f);
            var fwd = new TaxiPoint(0f, 0f, 1f);

            TaxiSteerResult res = TaxiSteering.Evaluate(self, fwd, waypoints);

            Assert.True(res.Valid);
            Assert.Equal(0, res.PopCount); // Must NOT pop the corner 15 m early (vanilla pops at < 20 m)!
            Assert.True(Math.Abs(res.SteerX) < 0.5f, $"Should stay on centerline heading north, SteerX={res.SteerX:0.00}");
            Assert.True(res.SteerZ > 10f);
            // Must detect the upcoming 90-degree turn so the plane brakes BEFORE the corner.
            Assert.True(res.NextTurnAngleDeg >= 85f, $"Expected >=85 deg upcoming turn, got {res.NextTurnAngleDeg:0.0}");
        }

        [Fact]
        public void TaxiSteering_SafeSpeed_ClampsSharpRevetmentTurns()
        {
            float straight = TaxiSteering.SafeSpeed(0f, 5f, takeoffQueued: false);
            float queued = TaxiSteering.SafeSpeed(0f, 5f, takeoffQueued: true);
            float sharp = TaxiSteering.SafeSpeed(10f, 85f, takeoffQueued: false);

            Assert.True(straight >= 10f && straight <= 12f);
            Assert.True(queued <= 5.5f);
            Assert.True(sharp <= 4.5f, $"Sharp turn speed should be <= 4.5 m/s, got {sharp:0.0}");
        }

        // Taxiway centrelines from the game's map (level7), metres from the place where the Alkyons got stuck (tracker #89).
        private static readonly (float x, float z)[] SwAirbaseCurve =
        {
            (103f, 79f), (76f, 46f), (28.6f, 34.9f), (4.4f, 24.9f), (-7.7f, 9.7f), (-3.8f, -11.6f), (11.8f, -30.4f), (43.4f, -61.2f),
            (78.1f, -94f), (104f, -115.8f),
        };

        private static readonly (float x, float z)[] TurnBackAtNode =
        {
            (-44.5f, -341.5f), (-26f, -242.2f), (-9.2f, -153.9f), (6f, -63.9f), (16.6f, -5f), (16.6f, -5f), (6.7f, -40.7f), (-12.2f, -58.2f),
            (-36f, -62.1f), (-71.6f, -56.5f), (-130.4f, -44.8f), (-160f, -32.6f),
        };

        private static List<TaxiPoint> Route((float x, float z)[] points)
        {
            var route = new List<TaxiPoint>();
            foreach ((float x, float z) in points)
            {
                route.Add(new TaxiPoint(x, 0f, z));
            }
            return route;
        }

        private static double Offset(List<TaxiPoint> line, double x, double z)
        {
            double best = double.MaxValue;
            for (int i = 0; i + 1 < line.Count; i++)
            {
                double dx = line[i + 1].X - line[i].X, dz = line[i + 1].Z - line[i].Z;
                double len2 = Math.Max(dx * dx + dz * dz, 1e-9);
                double t = Math.Max(0.0, Math.Min(1.0, ((x - line[i].X) * dx + (z - line[i].Z) * dz) / len2));
                best = Math.Min(best, Math.Sqrt(Math.Pow(line[i].X + dx * t - x, 2) + Math.Pow(line[i].Z + dz * t - z, 2)));
            }
            return best;
        }

        /// <summary>
        /// Drives a bicycle model with the Alkyon's gear (wheelbase 9 m, main gear 2.6 m behind the centre) along the route. Returns the
        /// largest distance of the main gear from the centreline, or infinity when it never arrives. Steering lock and speeds are estimates;
        /// with the old radii the model passes 0.3 m from both recorded places.
        /// </summary>
        private static double Drive(List<TaxiPoint> route, List<TaxiPoint> centreline)
        {
            const double dt = 0.05, lockDeg = 40.0, rad = Math.PI / 180.0;
            var left = new List<TaxiPoint>(route);
            double x = route[0].X, z = route[0].Z, heading = Math.Atan2(route[1].X - x, route[1].Z - z), wheel = 0, turn = 0, worst = 0;
            left.RemoveAt(0);
            for (double time = 0; time < 400; time += dt)
            {
                TaxiSteerResult r = TaxiSteering.Evaluate(new TaxiPoint((float)x, 0f, (float)z),
                    new TaxiPoint((float)Math.Sin(heading), 0f, (float)Math.Cos(heading)), left);
                left.RemoveRange(0, r.PopCount);
                if (!r.Valid)
                {
                    return worst;
                }
                double error = Math.IEEERemainder((Math.Atan2(r.SteerX, r.SteerZ) - heading) / rad, 360.0);
                double yaw = Math.Max(-1, Math.Min(1, (Math.Max(-20, Math.Min(20, 3 * error)) - 30 * turn) / 20));
                wheel += Math.Max(-40 * dt, Math.Min(40 * dt, yaw * lockDeg - wheel));
                double speed = Math.Abs(yaw) > 0.4 ? 3.2 : 6.0;
                turn = speed * Math.Tan(wheel * rad) / 9.0;
                heading += turn * dt;
                x += (speed * Math.Sin(heading) + 2.6 * turn * Math.Cos(heading)) * dt;
                z += (speed * Math.Cos(heading) - 2.6 * turn * Math.Sin(heading)) * dt;
                worst = Math.Max(worst, Offset(centreline, x - 2.6 * Math.Sin(heading), z - 2.6 * Math.Cos(heading)));
            }
            return double.PositiveInfinity;
        }

        [Fact]
        public void TaxiSteering_Alkyon_StaysOnTheCurveOfSwAirbase()
        {
            List<TaxiPoint> route = Route(SwAirbaseCurve);
            Assert.InRange(Drive(route, route), 0.0, 4.0);
        }

        [Fact]
        public void TaxiSteering_TurnBackAtNode_IsCutShort()
        {
            List<TaxiPoint> route = Route(TurnBackAtNode);
            Assert.True(TaxiSteering.TrimSpur(route) > 0);
            Assert.DoesNotContain(route, p => p.X == 16.6f);
            Assert.InRange(Drive(route, Route(TurnBackAtNode)), 0.0, 10.0);
        }

        [Fact]
        public void TaxiSteering_WaypointBesideTheAircraft_IsNotOrbited()
        {
            // The first point lies inside the turning circle: driving at it would never reach it.
            var waypoints = new List<TaxiPoint> { new TaxiPoint(13f, 0f, -0.5f), new TaxiPoint(13f, 0f, 60f) };
            TaxiSteerResult res = TaxiSteering.Evaluate(new TaxiPoint(0f, 0f, 0f), new TaxiPoint(0f, 0f, 1f), waypoints);
            Assert.Equal(1, res.PopCount);
            Assert.True(res.Valid);
        }

        [Fact]
        public void TrimSpur_LeavesOtherRoutesAlone()
        {
            List<TaxiPoint> curve = Route(SwAirbaseCurve);
            Assert.Equal(0, TaxiSteering.TrimSpur(curve));
            Assert.Equal(SwAirbaseCurve.Length, curve.Count);

            // A hairpin whose way back runs elsewhere, and a turn back to the last point (the runway).
            List<TaxiPoint> hairpin = Route(new[] { (0f, 0f), (0f, 100f), (40f, 60f), (80f, 20f) });
            Assert.Equal(0, TaxiSteering.TrimSpur(hairpin));
            List<TaxiPoint> runway = Route(new[] { (0f, 0f), (0f, 100f), (2f, 50f) });
            Assert.Equal(0, TaxiSteering.TrimSpur(runway));
        }
    }
}

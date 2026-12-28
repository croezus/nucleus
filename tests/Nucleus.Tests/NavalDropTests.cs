using System;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>
    /// Tracker #93: supplies come down on the ship or in front of it. Before: 11 of 30 pallets and 7 of 21 containers never came within reach
    /// (Tacview 2026-12-23 18:07, Terminal Control).
    /// </summary>
    public class NavalDropTests
    {
        private const float Pallet = NavalDrop.PalletReachMeters;
        private const float Container = NavalDrop.ContainerReachMeters;

        [Theory]
        [InlineData(137f, Pallet, 19f)]
        [InlineData(134f, Pallet, 18f)]
        [InlineData(200f, Pallet, 28f)]
        [InlineData(207f, Container, 32f)]
        [InlineData(220f, Container, 36f)]
        [InlineData(231f, Container, 38f)]
        public void Fall_MatchesTheRecording(float altitude, float reach, float seconds)
        {
            Assert.InRange(NavalDrop.FallSeconds(altitude, reach), seconds - 2.5f, seconds + 2.5f);
        }

        private struct Result
        {
            public float[] Ahead;
            public float[] Side;
            public int Passes;
        }

        /// <summary>Flies the run the way the patches do (aim and course once a second, release every step) and drops on a moving ship.</summary>
        private static Result Fly(float shipSpeed, float shipTurnDegPerSec, float speed, float altitude, float reach, int units,
            double startX, double startZ, double heading)
        {
            const double dt = 0.05;
            double sx = 0, sz = 0, course = 0;
            double ax = startX, az = startZ, h = heading;
            float aimIndex = (units - 1) / 2f;
            float runIn = AirdropRun.RunInMeters(speed, aimIndex);
            var r = new Result { Ahead = new float[units], Side = new float[units] };
            var fall = new double[units];
            var px = new double[units];
            var pz = new double[units];
            int dropped = 0, landed = 0;
            double since = 1e9, dirX = 0, dirZ = 1, goX = 0, goZ = 0;
            bool active = false, around = false, missed = false;
            var target = new XZ(0, 0);
            double destX = 0, destZ = 0;
            for (int i = 0; i < 40000 && landed < units; i++)
            {
                course += shipTurnDegPerSec * Math.PI / 180.0 * dt;
                double vx = Math.Sin(course) * shipSpeed, vz = Math.Cos(course) * shipSpeed;
                sx += vx * dt;
                sz += vz * dt;
                if (i % 20 == 0)
                {
                    if (dropped == 0)
                    {
                        target = NavalDrop.Aim(new XZ(ax, az), speed, altitude, new XZ(sx, sz), new XZ(vx, vz), reach);
                    }
                    double tx = target.X - ax, tz = target.Z - az, d = Math.Sqrt(tx * tx + tz * tz);
                    if (missed)
                    {
                        missed = active = false;
                        around = true;
                        r.Passes++;
                        goX = dirX;
                        goZ = dirZ;
                        Assert.True(r.Passes < LogisticsPlanner.MaxAirdropPasses, "gave up");
                    }
                    around = around && NavalDrop.KeepsGoingAround((float)d, runIn);
                    if (!around && !active && d <= runIn)
                    {
                        active = true;
                        dirX = tx / d;
                        dirZ = tz / d;
                    }
                    else if (active && dropped == 0 && NavalDrop.KeepAiming((float)d, speed, aimIndex))
                    {
                        dirX = tx / d;
                        dirZ = tz / d;
                    }
                    destX = around ? ax + goX * 5000 : active ? target.X + dirX * 5000 : target.X;
                    destZ = around ? az + goZ * 5000 : active ? target.Z + dirZ * 5000 : target.Z;
                }
                double want = Math.Atan2(destX - ax, destZ - az);
                double turn = Math.IEEERemainder(want - h, 2 * Math.PI);
                double max = 8.0 * Math.PI / 180.0 * dt;
                h += Math.Max(-max, Math.Min(max, turn));
                double ux = Math.Sin(h), uz = Math.Cos(h);
                ax += ux * speed * dt;
                az += uz * speed * dt;
                since += dt;
                if (active && !missed && dropped < units)
                {
                    double tx = target.X - ax, tz = target.Z - az;
                    float along = (float)(tx * dirX + tz * dirZ);
                    RunStep step = AirdropRun.Decide(along, speed, aimIndex - dropped, dropped > 0, since, NavalDrop.LateMeters(reach));
                    double lead = AirdropRun.Lead(speed);
                    double mx = tx - ux * lead, mz = tz - uz * lead;
                    bool onLine = dropped > 0 || Math.Abs(mx * dirZ - mz * dirX) <= NavalDrop.SideMeters(reach);
                    missed = step == RunStep.Missed;
                    if (step == RunStep.Release && onLine)
                    {
                        px[dropped] = ax + ux * lead;
                        pz[dropped] = az + uz * lead;
                        fall[dropped] = AirdropRun.ExitSeconds + NavalDrop.FallSeconds(altitude, reach);
                        dropped++;
                        since = 0;
                    }
                }
                for (int k = 0; k < dropped; k++)
                {
                    if (fall[k] > 0 && (fall[k] -= dt) <= 0)
                    {
                        double ox = px[k] - sx, oz = pz[k] - sz;
                        r.Ahead[k] = (float)(ox * Math.Sin(course) + oz * Math.Cos(course));
                        r.Side[k] = (float)(ox * Math.Cos(course) - oz * Math.Sin(course));
                        landed++;
                    }
                }
            }
            Assert.Equal(units, landed);
            return r;
        }

        [Theory]
        [InlineData(0f, 135f, 45f)]
        [InlineData(16f, 135f, 45f)]
        [InlineData(20f, 200f, 60f)]
        [InlineData(20f, 230f, 75f)]
        public void Pallet_ComesDownOnTheShip(float ship, float altitude, float speed)
        {
            foreach ((double x, double z) in new[] { (6000.0, 0.0), (-6000.0, 500.0), (0.0, 6000.0), (300.0, -6000.0), (4000.0, 4000.0) })
            {
                Result r = Fly(ship, 0f, speed, altitude, Pallet, 1, x, z, Math.Atan2(-x, -z));
                Assert.Equal(0, r.Passes);
                Assert.InRange(Math.Sqrt(r.Ahead[0] * r.Ahead[0] + r.Side[0] * r.Side[0]), 0.0, 60.0);
            }
        }

        [Theory]
        [InlineData(16f, 200f, 75f, 1)]
        [InlineData(20f, 230f, 75f, 1)]
        [InlineData(16f, 200f, 117f, 1)]
        public void Container_ComesDownBeforeTheBow(float ship, float altitude, float speed, int units)
        {
            foreach ((double x, double z) in new[] { (9000.0, 0.0), (0.0, 9000.0), (300.0, -9000.0), (-6000.0, 6000.0) })
            {
                Result r = Fly(ship, 0f, speed, altitude, Container, units, x, z, Math.Atan2(-x, -z));
                Assert.InRange(r.Ahead[0], 20f, 150f);
                Assert.InRange(r.Side[0], -80f, 80f);
            }
        }

        [Fact]
        public void TwoContainers_BothComeWithinReachOfTheShip()
        {
            foreach ((double x, double z) in new[] { (9000.0, 0.0), (0.0, 9000.0), (300.0, -9000.0), (-6000.0, 6000.0) })
            {
                Result r = Fly(16f, 0f, 75f, 200f, Container, 2, x, z, Math.Atan2(-x, -z));
                for (int k = 0; k < 2; k++)
                {
                    Assert.InRange(Math.Abs(r.Side[k]), 0f, 150f);
                    Assert.InRange(Math.Sqrt(r.Ahead[k] * r.Ahead[k] + r.Side[k] * r.Side[k]), 0.0, 200.0);
                }
            }
        }

        [Fact]
        public void ATurningShip_IsStillHit()
        {
            Result r = Fly(16f, 0.5f, 60f, 180f, Pallet, 1, 6000, 0, -Math.PI / 2);
            Assert.InRange(Math.Sqrt(r.Ahead[0] * r.Ahead[0] + r.Side[0] * r.Side[0]), 0.0, 100.0);
        }

        [Theory]
        [InlineData(16f, 0.0, 50.0, 0.0, 0)] // the point lies far enough ahead of a moving ship
        [InlineData(16f, 800.0, 0.0, 1.5, 0)]
        [InlineData(0f, 0.0, 50.0, 0.0, 1)]
        [InlineData(0f, 150.0, 0.0, 1.5, 1)]
        public void AStartBesideTheShip_StillHits(float ship, double x, double z, double heading, int minPasses)
        {
            Result r = Fly(ship, 0f, 60f, 180f, Pallet, 1, x, z, heading);
            Assert.InRange(r.Passes, minPasses, 2);
            Assert.InRange(Math.Sqrt(r.Ahead[0] * r.Ahead[0] + r.Side[0] * r.Side[0]), 0.0, 60.0);
        }

        [Fact]
        public void Retask_TakesShipsOnlyForNavalSupplies()
        {
            var ship = new LogisticsNeed { RequiredCargo = CargoKind.NavalSupply, DesiredCount = 1, Priority = 90f, OverWater = true, Position = new XZ(100, 0) };
            Assert.Equal(0, LogisticsPlanner.PickRetaskNeed(new[] { ship }, CargoKind.NavalSupply, new XZ(0, 0), false, null));
            ship.RequiredCargo = CargoKind.Repair;
            Assert.Equal(-1, LogisticsPlanner.PickRetaskNeed(new[] { ship }, CargoKind.Repair, new XZ(0, 0), false, null));
        }
    }
}

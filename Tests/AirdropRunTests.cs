using System;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>
    /// Tracker #82, #83: where parachute cargo comes down. Speeds and distances from the Tacview recordings of 2026-12-23
    /// (C-75 #1737, #2869, #3249, #4161; UH-90 #2609, #3917, #4045).
    /// </summary>
    public class AirdropRunTests
    {
        private const float C75 = 117f;

        [Theory]
        [InlineData(117f, 310f, 40f)]
        [InlineData(84f, 193f, 40f)]
        [InlineData(100f, 236f, 40f)]
        [InlineData(97f, 287f, 40f)]
        public void Drift_MatchesTheRecordings(float speed, float recorded, float tolerance)
        {
            Assert.InRange(AirdropRun.Drift(speed), recorded - tolerance, recorded + tolerance);
        }

        /// <summary>Flies the run and returns the landing point of every unit along the track, 0 = the target.</summary>
        private static float[] Fly(int units, float aim, float speed, out float doorsAt)
        {
            var landed = new float[units];
            int dropped = 0;
            double sinceDrop = 1e9;
            doorsAt = float.NaN;
            const float dt = 0.02f;
            for (float along = 6000f; along > -4000f && dropped < units; along -= speed * dt)
            {
                sinceDrop += dt;
                RunStep step = AirdropRun.Decide(along, speed, aim - dropped, dropped > 0, sinceDrop, AirdropRun.LateMeters);
                Assert.NotEqual(RunStep.Missed, step);
                if (step == RunStep.OpenDoors && float.IsNaN(doorsAt))
                {
                    doorsAt = along;
                }
                if (step == RunStep.Release)
                {
                    Assert.False(float.IsNaN(doorsAt), "released before the doors were told to open");
                    landed[dropped++] = -along + speed * AirdropRun.ExitSeconds + AirdropRun.Drift(speed);
                    sinceDrop = 0.0;
                }
            }
            Assert.Equal(units, dropped);
            return landed;
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(6)]
        [InlineData(8)]
        public void Vehicles_ComeDownAroundTheTarget(int units)
        {
            float[] landed = Fly(units, AirdropRun.AimIndex(new bool[units]), C75, out _);
            Assert.InRange((landed[0] + landed[units - 1]) / 2f, -150f, 150f);
        }

        /// <summary>Tracker #128: over ground a vehicle cannot leave nothing goes out; the rest follows once the ground is good again.</summary>
        [Fact]
        public void OverBadGround_TheStringWaits_AndIsGivenUpFarBehind()
        {
            Assert.False(AirdropRun.GivesUpRest(AirdropRun.Lead(C75) - 300f, C75));
            Assert.False(AirdropRun.GivesUpRest(AirdropRun.Lead(C75) - AirdropRun.RestBehindMeters + 10f, C75));
            Assert.True(AirdropRun.GivesUpRest(AirdropRun.Lead(C75) - AirdropRun.RestBehindMeters - 10f, C75));
        }

        [Theory]
        [InlineData(3, 1)] // #3249 landed 576 m off
        [InlineData(6, 4)] // #2869 landed 1340 m off
        [InlineData(6, 0)]
        public void AContainer_ComesDownOnTheTarget(int units, int container)
        {
            var load = new bool[units];
            load[container] = true;
            float[] landed = Fly(units, AirdropRun.AimIndex(load), C75, out _);
            Assert.InRange(landed[container], -40f, 40f);
        }

        [Fact]
        public void Doors_OpenSecondsBeforeTheFirstRelease()
        {
            Fly(1, 0, C75, out float doorsAt);
            Assert.InRange(doorsAt - AirdropRun.Lead(C75), 5f * C75, 7f * C75);
        }

        [Fact]
        public void TheRunStartsBeforeTheDoorsOpen()
        {
            Assert.True(AirdropRun.RunInMeters(C75, 4) > AirdropRun.Lead(C75) + 4 * AirdropRun.SpacingSeconds * C75 + AirdropRun.DoorSeconds * C75);
        }

        [Fact]
        public void ALateFirstRelease_IsAMiss_AStartedStringGoesOn()
        {
            float late = AirdropRun.Lead(C75) - AirdropRun.LateMeters - 10f;
            Assert.Equal(RunStep.Missed, AirdropRun.Decide(late, C75, 0, false, 1e9, AirdropRun.LateMeters));
            Assert.Equal(RunStep.Release, AirdropRun.Decide(late, C75, 0, true, 5.0, AirdropRun.LateMeters));
        }

        /// <summary>
        /// Tracker #82, bookmark 3: C-75 #4375 with eight vehicles, t=2387.9-2392.4 (distance, speed, vertical speed, radar altitude). It came
        /// down steeply, was allowed to drop 190 m late and went around. Returns the distance of the first release, -1 = missed.
        /// </summary>
        private static float FlyRecorded(float late, bool steep)
        {
            var samples = new[]
            {
                (1970f, 158f, -57f, 269f), (1898f, 157f, -52f, 257f), (1825f, 155f, -45f, 246f), (1751f, 154f, -37f, 231f), (1676f, 152f, -29f, 226f),
                (1603f, 150f, -21f, 215f), (1529f, 148f, -12f, 207f), (1457f, 145f, -4f, 202f), (1386f, 143f, 4f, 197f), (1316f, 140f, 12f, 189f),
            };
            foreach ((float distance, float speed, float vy, float ralt) in samples)
            {
                float ground = (float)Math.Sqrt(speed * speed - vy * vy);
                RunStep step = AirdropRun.Decide(distance, ground, AirdropRun.AimIndex(new bool[8]), false, 1e9, late);
                if (step == RunStep.Missed)
                {
                    return -1f;
                }
                if (step == RunStep.Release && LogisticsPlanner.CanSafelyAirdrop(ralt, vy, 140f, steep))
                {
                    return distance;
                }
            }
            return -1f;
        }

        [Fact]
        public void ASteepApproach_StillDropsItsVehicles()
        {
            Assert.Equal(1603f, FlyRecorded(AirdropRun.LateLimit(plane: true, allDrive: true, lastPass: false), steep: true));
            // Either change alone is enough here.
            Assert.Equal(1529f, FlyRecorded(AirdropRun.LateLimit(plane: true, allDrive: true, lastPass: false), steep: false));
            Assert.Equal(1603f, FlyRecorded(AirdropRun.LateMeters, steep: true));
            Assert.Equal(-1f, FlyRecorded(AirdropRun.LateMeters, steep: false)); // what happened
        }

        [Theory]
        [InlineData(true, true, false, 400f)]
        [InlineData(true, true, true, 600f)]
        [InlineData(true, false, false, 150f)] // a container cannot drive to its place
        [InlineData(true, false, true, 150f)]
        [InlineData(false, true, false, 150f)] // a helicopter carries a few vehicles and drops them on the spot
        [InlineData(false, true, true, 600f)]
        public void LateLimit_DependsOnTheLoad(bool plane, bool allDrive, bool lastPass, float expected)
        {
            Assert.Equal(expected, AirdropRun.LateLimit(plane, allDrive, lastPass));
        }

        [Theory]
        [InlineData(215f, -21f, true)]
        [InlineData(300f, -25f, true)]
        [InlineData(300f, -26f, false)]
        [InlineData(300f, -45f, false)]
        [InlineData(190f, -21f, false)] // under 120 m when the parachute opens
        [InlineData(139f, 0f, false)]
        public void ASteepDrop_NeedsHeightForTheParachute(float radarAlt, float verticalSpeed, bool expected)
        {
            Assert.Equal(expected, LogisticsPlanner.CanSafelyAirdrop(radarAlt, verticalSpeed, 140f, steep: true));
        }

        /// <summary>Heights every 200 m from the terrain bake along the runs of C-75 #3713 (ridge, then down) and #1736 (up the slope).</summary>
        private static readonly float[] Ridge = { 1516, 1550, 1534, 1515, 1423, 1390, 1235, 1240 };
        private static readonly float[] Slope = { 1902, 1954, 1994, 2047, 2106, 2109, 2102, 2105, 2176, 2194, 2219, 2258, 2307, 2321, 2316, 2320 };

        private static Func<double, double, float> Along(float[] profile) => (x, z) =>
        {
            double at = Math.Max(0.0, Math.Min(profile.Length - 1.001, z / 200.0));
            int i = (int)at;
            return (float)(profile[i] + (profile[i + 1] - profile[i]) * (at - i));
        };

        /// <summary>Tracker #82: following the ground the plane dived at 34 m/s behind the ridge and turned off its line before the slope.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheRun_IsLevel_AboveAllGroundOnTheLine(bool ridge)
        {
            float[] profile = ridge ? Ridge : Slope;
            Func<double, double, float> ground = Along(profile);
            float length = (profile.Length - 1) * 200f;
            var aim = new XZ(0.0, length);
            float level = AirdropRun.LevelAltitude(ground, aim, 0.0, 1.0, length, 0f);
            Assert.InRange(level, System.Linq.Enumerable.Max(profile) + 199f, System.Linq.Enumerable.Max(profile) + 201f);
            // Flown from 120 m too high: it never sinks too fast for a drop, whatever the ground does, and ends on the level.
            float y = level + 120f;
            for (float z = 0f; z < 6000f; z += C75 * 0.1f)
            {
                float vy = C75 * (float)Math.Tan(AirdropRun.LevelPathDeg(level, y, C75) * Math.PI / 180.0);
                Assert.InRange(vy, -12f, 12f);
                y += vy * 0.1f;
                Assert.True(y - ground(0.0, z) >= 190f);
            }
            Assert.InRange(y, level - 5f, level + 10f);
        }

        [Fact]
        public void TheRun_OverFlatGroundAndSea_StaysAt200()
        {
            Assert.Equal(250f, AirdropRun.LevelAltitude((x, z) => 50f, new XZ(0, 0), 0, 1, 5000f, 1000f), 1);
            Assert.Equal(200f, AirdropRun.LevelAltitude((x, z) => -40f, new XZ(0, 0), 0, 1, 5000f, 1000f), 1);
        }

        [Fact]
        public void TheRun_IsNotHigherThan600AboveTheTarget()
        {
            Func<double, double, float> wall = (x, z) => z < -3000.0 ? 1500f : 100f;
            float level = AirdropRun.LevelAltitude(wall, new XZ(0, 0), 0, 1, 5000f, 1000f);
            Assert.Equal(700f, level, 1);
        }

        [Fact]
        public void ALowPlane_ClimbsToTheLevel_WithinLimits()
        {
            Assert.Equal(AirdropRun.MaxLevelClimbDeg, AirdropRun.LevelPathDeg(2500f, 1500f, C75), 2);
            Assert.InRange(AirdropRun.LevelPathDeg(2500f, 2450f, C75), 1f, 5f);
            Assert.Equal(0f, AirdropRun.LevelPathDeg(2500f, 2500f, C75), 2);
        }

        /// <summary>#134 took off 400 m from its target: the run began 685 m late and counted as a missed pass.</summary>
        [Fact]
        public void ARunThatIsAlreadyTooLate_DoesNotStart()
        {
            Assert.True(AirdropRun.StartsTooLate(400f, 78f, 3.5f, AirdropRun.LatePlaneMeters));
            Assert.False(AirdropRun.StartsTooLate(AirdropRun.RunInMeters(C75, 3.5f), C75, 3.5f, AirdropRun.LatePlaneMeters));
        }

        [Fact]
        public void BrakeMeters_GrowWithTheSpeed()
        {
            Assert.Equal(5000f, AirdropRun.BrakeMeters(C75, C75, 3.5f));
            Assert.InRange(AirdropRun.BrakeMeters(170f, C75, 3.5f), 5800f, 6800f);
            Assert.Equal(AirdropRun.MaxBrakeMeters, AirdropRun.BrakeMeters(260f, C75, 3.5f));
        }

        [Fact]
        public void AFarHelicopter_DoesNotRelease()
        {
            // UH-90 #4045 released 940 m out and the Jackknife came down 704 m short.
            Assert.NotEqual(RunStep.Release, AirdropRun.Decide(940f, 100f, 0, false, 1e9, AirdropRun.LateMeters));
        }

        /// <summary>
        /// A helicopter begins its run 2200 m out while it still turns in, as VL-49 #2117 did (tracker #155): course once a second, release every
        /// step, limits of <c>CargoRun.Step</c>. Returns the units dropped; <paramref name="offLine"/> = distance from the line at the end.
        /// </summary>
        private static int FlyTurningIn(double headingOffDegrees, bool follow, out double offLine)
        {
            const float speed = 121f;
            const float aimIndex = 0.5f;
            const double dt = 0.05;
            double x = 0, z = -2200, h = headingOffDegrees * Math.PI / 180.0, dirX = 0, dirZ = 1, since = 1e9;
            int dropped = 0;
            offLine = 0;
            for (int i = 0; i < 2000 && dropped < 2; i++)
            {
                double distance = Math.Sqrt(x * x + z * z);
                if (i % 20 == 0 && follow && AirdropRun.FollowsTarget(false, false, dropped > 0, (float)distance, speed, aimIndex))
                {
                    dirX = -x / distance;
                    dirZ = -z / distance;
                }
                double turn = Math.IEEERemainder(Math.Atan2(dirX * 5000 - x, dirZ * 5000 - z) - h, 2 * Math.PI);
                double max = 8.0 * Math.PI / 180.0 * dt;
                h += Math.Max(-max, Math.Min(max, turn));
                x += Math.Sin(h) * speed * dt;
                z += Math.Cos(h) * speed * dt;
                since += dt;
                offLine = Math.Abs(x * dirZ - z * dirX);
                RunStep step = AirdropRun.Decide((float)(-x * dirX - z * dirZ), speed, aimIndex - dropped, dropped > 0, since, AirdropRun.LateMeters);
                if (step == RunStep.Missed)
                {
                    break;
                }
                double offCourse = Math.Abs(Math.IEEERemainder(h - Math.Atan2(dirX, dirZ), 2 * Math.PI)) * 180.0 / Math.PI;
                if (step == RunStep.Release && (dropped > 0 || (offLine <= 200 && offCourse <= 25)))
                {
                    dropped++;
                    since = 0;
                }
            }
            return dropped;
        }

        [Fact]
        public void AFixedLine_IsMissed_ByAHelicopterThatStillTurnsIn()
        {
            Assert.Equal(0, FlyTurningIn(60.0, follow: false, out double offLine));
            Assert.InRange(offLine, 300.0, 450.0); // #2117: 385 m
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(60.0)]
        [InlineData(-60.0)]
        [InlineData(75.0)]
        public void ALineThatFollowsTheTarget_IsHit(double headingOffDegrees)
        {
            Assert.Equal(2, FlyTurningIn(headingOffDegrees, follow: true, out double offLine));
            Assert.InRange(offLine, 0.0, 50.0);
        }

        [Theory]
        [InlineData(false, false, false, 2200f, true)]
        [InlineData(true, false, false, 2200f, false)] // the heading was chosen for the ground (tracker #128)
        [InlineData(false, true, false, 2200f, false)]
        [InlineData(false, false, true, 2200f, false)]
        [InlineData(false, false, false, 900f, false)] // steady before the release
        [InlineData(false, false, false, 0.5f, false)]
        public void TheLine_FollowsTheTarget_OnlyBeforeTheRelease(bool chosenHeading, bool missed, bool started, float distance, bool expected)
        {
            Assert.Equal(expected, AirdropRun.FollowsTarget(chosenHeading, missed, started, distance, 121f, 0.5f));
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(1, true)] // #2117 turned to a landing after one missed pass
        [InlineData(2, false)]
        public void ACapture_FliesASecondPass_ThenLands(int missedPasses, bool expected)
        {
            Assert.Equal(expected, AirdropRun.CaptureFliesAgain(missedPasses));
        }

        [Fact]
        public void HoverDrop_WaitsUntilItStandsOverTheTarget()
        {
            Assert.True(AirdropRun.HoverRelease(20f, 2f, 0.0));
            Assert.False(AirdropRun.HoverRelease(120f, 2f, 0.0));
            Assert.False(AirdropRun.HoverRelease(20f, 20f, 0.0));
            Assert.True(AirdropRun.HoverRelease(80f, 8f, 60.0)); // a strong wind must not keep it there for ever
        }
    }
}

using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Logistics
{
    public enum RunStep : byte
    {
        Wait,
        /// <summary>Ramp down; the first release is seconds away.</summary>
        OpenDoors,
        /// <summary>The next unit goes out now.</summary>
        Release,
        /// <summary>The first unit would come down too far behind its place: fly another pass.</summary>
        Missed,
    }

    /// <summary>
    /// Run-in of a parachute drop (CD1, CD2, CD4; tracker #82, #83). A load leaves the aircraft one unit after the other, so it comes down as a
    /// string along the track. The unit that must be on the target is a container, which cannot drive; without one it is the middle of the string.
    /// Numbers measured in the Tacview recordings of 2026-12-23.
    /// </summary>
    public static class AirdropRun
    {
        /// <summary>Way under the parachute per m/s of release speed. It does not depend on the height (120–260 m).</summary>
        public const float DriftSeconds = 2.65f;
        /// <summary>From the order to the moment the unit leaves the ramp: it slides out of the bay first.</summary>
        public const float ExitSeconds = 1.3f;
        public const float SpacingSeconds = 2.2f;
        public const float DoorSeconds = 6f;
        public const float LateMeters = 150f;
        /// <summary>Accepted on the last pass when all of the load can drive.</summary>
        public const float LateLastPassMeters = 600f;
        /// <summary>
        /// Accepted from a cargo plane on every pass when all of the load can drive: eight vehicles are strung out over 2.5 km anyway. With
        /// 150 m #4375 went around for 40 m and was shot down with its load (tracker #82).
        /// </summary>
        public const float LatePlaneMeters = 400f;
        public const float MinRunInMeters = 2200f;
        private const float MinBrakeMeters = 5000f;
        public const float MaxBrakeMeters = 9000f;
        /// <summary>#4375 lost 2.4 m/s² with reverse thrust while it still went down.</summary>
        private const float BrakeDecel = 2f;

        public const float HoverDropAltMeters = 160f;
        private const float HoverReleaseMeters = 40f;
        private const float HoverReleaseSpeed = 5f;
        private const double HoverPatienceSeconds = 45.0;

        public static float Drift(float speed) => Math.Max(0f, speed) * DriftSeconds;

        /// <summary>Distance before its landing point at which a unit has to be released.</summary>
        public static float Lead(float speed) => Math.Max(0f, speed) * (DriftSeconds + ExitSeconds);

        /// <summary>Which unit comes down on the target, counted in the order they leave (<paramref name="containers"/>: true = cannot drive).</summary>
        public static float AimIndex(IReadOnlyList<bool> containers)
        {
            int n = 0, sum = 0;
            for (int i = 0; containers != null && i < containers.Count; i++)
            {
                if (containers[i])
                {
                    n++;
                    sum += i;
                }
            }
            return n > 0 ? (float)sum / n : Math.Max(0, (containers?.Count ?? 1) - 1) / 2f;
        }

        /// <summary>How late the first unit may leave on this pass over land.</summary>
        public static float LateLimit(bool plane, bool allDrive, bool lastPass)
        {
            return !allDrive ? LateMeters : lastPass ? LateLastPassMeters : plane ? LatePlaneMeters : LateMeters;
        }

        /// <summary>Distance to the target at which a cargo plane starts to slow down, to be at drop speed when the run begins.</summary>
        public static float BrakeMeters(float speed, float dropSpeed, float aimIndex)
        {
            float excess = Math.Max(0f, speed * speed - dropSpeed * dropSpeed) / (2f * BrakeDecel);
            return Math.Min(MaxBrakeMeters, Math.Max(MinBrakeMeters, RunInMeters(dropSpeed, aimIndex) + excess));
        }

        /// <summary>Distance to the target at which the aircraft has to be on its line.</summary>
        public static float RunInMeters(float speed, float aimIndex)
        {
            return Math.Max(MinRunInMeters, Lead(speed) + Math.Max(0f, aimIndex) * SpacingSeconds * speed + (DoorSeconds + 3f) * speed);
        }

        /// <summary>Metres until the next unit has to leave; negative = late.</summary>
        public static float ToRelease(float along, float speed, float aimAhead) => along - Lead(speed) - aimAhead * SpacingSeconds * speed;

        /// <param name="along">Distance to the target along the track, negative behind it.</param>
        /// <param name="aimAhead">Units that still leave before the one meant for the target; negative once it is out.</param>
        public static RunStep Decide(float along, float speed, float aimAhead, bool started, double sinceDrop, float lateMeters)
        {
            float toRelease = ToRelease(along, speed, aimAhead);
            if (toRelease <= 0f)
            {
                if (!started)
                {
                    return toRelease < -lateMeters ? RunStep.Missed : RunStep.Release;
                }
                return sinceDrop >= SpacingSeconds * 0.9 ? RunStep.Release : RunStep.OpenDoors;
            }
            return started || toRelease <= DoorSeconds * speed ? RunStep.OpenDoors : RunStep.Wait;
        }

        /// <summary>
        /// True while the line of a run is laid anew through the target (tracker #155): VL-49 #2117 began its run while it still turned in, kept
        /// the first line and passed 385 m beside it with its load. Not on a heading chosen for the ground, and not shortly before the release.
        /// </summary>
        public static bool FollowsTarget(bool chosenHeading, bool missed, bool started, float distanceMeters, float speed, float aimIndex)
        {
            return !chosenHeading && !missed && !started && distanceMeters > 1f && NavalDrop.KeepAiming(distanceMeters, speed, aimIndex);
        }

        private const int CapturePasses = 2;

        /// <summary>True when a helicopter with vehicles for a capture flies another pass after <paramref name="missedPasses"/>; else it lands.</summary>
        public static bool CaptureFliesAgain(int missedPasses) => missedPasses < CapturePasses;

        public const float DropAltMeters = 200f;
        /// <summary>Limit of the level run over the target; an estimate, higher is easier to see for air defence.</summary>
        private const float MaxOverTargetMeters = 600f;
        /// <summary>The level run begins this much before the run-in, to have time to climb.</summary>
        public const float LevelLeadMeters = 3000f;
        private const double LevelStepMeters = 100.0;

        /// <summary>
        /// Height above the sea for the whole run (tracker #82). At 200 m above the ground C-75 #3713 dived at 34 m/s behind a ridge just where it
        /// had to drop, and the vanilla autopilot turned #1736 along a slope, away from its line (<c>flyingAroundTerrainFactor</c>: slow and over 10 % of climb).
        /// </summary>
        public static float LevelAltitude(Func<double, double, float> height, XZ aim, double dirX, double dirZ, float before, float after)
        {
            float target = Math.Max(0f, height(aim.X, aim.Z));
            float top = target;
            for (double along = -before; along <= after; along += LevelStepMeters)
            {
                top = Math.Max(top, height(aim.X + dirX * along, aim.Z + dirZ * along));
            }
            return Math.Min(top + DropAltMeters, target + MaxOverTargetMeters);
        }

        /// <summary>Clearance kept on a level run where the ground is higher than foreseen, or the limit over the target was reached.</summary>
        public const float LevelFloorMeters = 150f;
        public const float MaxLevelClimbDeg = 10f;
        /// <summary>Under 12 m/s of sink at drop speed, so the way down to the level never blocks a release.</summary>
        private const float MaxLevelDescentDeg = 5f;
        private const float LevelSeconds = 6f;

        /// <summary>Flight-path angle to and along the level, degrees.</summary>
        public static float LevelPathDeg(float level, float altitude, float speed)
        {
            double deg = Math.Atan((level - altitude) / (Math.Max(1f, speed) * LevelSeconds)) * 180.0 / Math.PI;
            return (float)Math.Max(-MaxLevelDescentDeg, Math.Min(MaxLevelClimbDeg, deg));
        }

        /// <summary>True when the first unit could not leave in time any more: no run, first some distance.</summary>
        public static bool StartsTooLate(float along, float speed, float aimIndex, float lateMeters) => ToRelease(along, speed, aimIndex) < -lateMeters;

        /// <summary>How far behind the target the rest of a string may still come down, when bad ground held it back.</summary>
        public const float RestBehindMeters = 1500f;

        /// <summary>True when the units still aboard need another pass (tracker #128). <paramref name="along"/> as in <see cref="Decide"/>.</summary>
        public static bool GivesUpRest(float along, float speed) => Lead(speed) - along > RestBehindMeters;

        /// <summary>True when a helicopter hovering over the target may let the cargo go.</summary>
        public static bool HoverRelease(float distance, float groundSpeed, double waitedSeconds)
        {
            float slack = waitedSeconds > HoverPatienceSeconds ? 2.5f : 1f;
            return distance <= HoverReleaseMeters * slack && groundSpeed <= HoverReleaseSpeed * slack;
        }
    }
}

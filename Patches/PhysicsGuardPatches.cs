using System;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using NuclearOption.Jobs;
using UnityEngine;

namespace Nucleus.Patches
{
    // PH1 (tracker #159). The game updates every aerodynamic part of every aircraft in one loop without a try/catch
    // (JobManager.ScheduleJobs -> AeroJobSettings.SetArgs_Update). One part that throws there, e.g. a piece without a Rigidbody, ends
    // the step before the lift is computed and before the pilots run: all aircraft of both sides fall out of the sky until that
    // piece is removed. The guard takes such a part out of the physics list after the step; the next step runs as usual.

    /// <summary>Remembers that the physics step failed. The exception itself goes on to the game's own handler.</summary>
    [HarmonyPatch(typeof(JobManager), "ScheduleJobs")]
    internal static class PhysicsScheduleGuardPatch
    {
        private static void Finalizer(Exception __exception)
        {
            if (__exception != null)
            {
                PhysicsGuard.Failure = __exception;
            }
        }
    }

    /// <summary>All jobs of the step are complete here, so the list may change.</summary>
    [HarmonyPatch(typeof(JobManager), "FixedUpdateLate")]
    internal static class PhysicsRepairPatch
    {
        private static void Finalizer(JobManager __instance)
        {
            if (PhysicsGuard.Failure != null)
            {
                PhysicsGuard.Repair(__instance);
            }
        }
    }

    internal static class PhysicsGuard
    {
        private const float RetrySeconds = 1f;
        private const int MaxReports = 20;

        private static readonly AccessTools.FieldRef<JobManager, AeroJobSettings> AeroJob = FindAeroJob();

        private static float _nextScan;
        private static int _reports;

        public static Exception Failure { get; set; }

        public static void Reset()
        {
            Failure = null;
            _nextScan = 0f;
            _reports = 0;
        }

        public static void Repair(JobManager manager)
        {
            Exception failure = Failure;
            Failure = null;
            try
            {
                float now = Time.unscaledTime;
                if (now < _nextScan)
                {
                    return;
                }
                int removed = RemoveBroken(AeroJob != null ? AeroJob(manager) : null, failure);
                if (removed == 0)
                {
                    // Something else fails, every step: name it once and do not search all parts 60 times a second.
                    _nextScan = now + RetrySeconds;
                    PatchGuard.Report("JobManager.ScheduleJobs (vanilla, no broken part found)", failure);
                }
            }
            catch (Exception e)
            {
                _nextScan = Time.unscaledTime + RetrySeconds;
                PatchGuard.Report("PhysicsGuard.Repair", e);
            }
        }

        private static int RemoveBroken(AeroJobSettings job, Exception failure)
        {
            if (job == null || job.partsInJob == null)
            {
                return 0;
            }
            int removed = 0;
            // UnregisterFromJob only queues the removal, the array stays as it is until the next step.
            for (int i = 0; i < job.countInJob; i++)
            {
                AeroPart part = job.partsInJob[i];
                if ((object)part == null)
                {
                    continue;
                }
                if (part == null)
                {
                    part.UnregisterFromJob(); // destroyed: OnDestroy has done this already, then it does nothing
                    continue;
                }
                Exception error = Probe(part);
                if (error == null)
                {
                    continue;
                }
                removed++;
                Report(part, error, failure);
                part.UnregisterFromJob();
            }
            return removed;
        }

        /// <summary>The call that fails in the game's loop, for one part; null when it works.</summary>
        private static Exception Probe(AeroPart part)
        {
            try
            {
                part.UpdateJobFields();
                return null;
            }
            catch (Exception e)
            {
                return e;
            }
        }

        private static void Report(AeroPart part, Exception error, Exception failure)
        {
            if (_reports >= MaxReports)
            {
                return;
            }
            _reports++;
            Unit unit = part.parentUnit;
            string owner = unit != null ? unit.unitName + " #" + unit.persistentID.Id + (unit.disabled ? " (disabled)" : "") : "no unit";
            string detail = part.name + " of " + owner + (part.rb == null ? ", no rigidbody" : "") + (part.IsDetached() ? ", detached" : "")
                + (part.HasSimplePhysics() ? ", simple physics" : "");
            ModLog.Warn(Subsystem.Patches, "Physics step of all aircraft failed on one part, taken out of the physics: " + detail
                + ". " + error.GetType().Name + ": " + error.Message + "\n" + failure.StackTrace);
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
            e.A = "physics_part";
            e.B = detail;
            TraceLog.Emit(ref e, BotRegistry.Get(unit as Aircraft));
        }

        private static AccessTools.FieldRef<JobManager, AeroJobSettings> FindAeroJob()
        {
            try
            {
                return AccessTools.FieldRefAccess<JobManager, AeroJobSettings>("aeroJob");
            }
            catch (Exception)
            {
                return null; // game update: the guard then only reports
            }
        }
    }
}

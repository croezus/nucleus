using System;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.AI.Brain;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.Patches
{
    // The pilot's own sensors (0.16.0: moved here from the shelved faction picture, phase 3). Signatures: IL 0.34.6.
    // The patches only observe (no vanilla behaviour changes). One class per hook: if the radar postfix fails to apply, detections are
    // still recorded, only without the radar flag.

    /// <summary>Every sensor detection of every unit goes through here (radar after <c>CanSeeRadarReturn</c>, visual after a line-of-sight check).</summary>
    [HarmonyPatch(typeof(TargetDetector), nameof(TargetDetector.DetectTarget))]
    internal static class DetectTargetPatch
    {
        private static void Prefix(TargetDetector __instance, Unit target)
        {
            using var perf = Perf.Stage(PerfStage.PatchesDetectTarget);
            try
            {
                OwnSensors.OnDetect(__instance, target);
            }
            catch (Exception e)
            {
                PatchGuard.Report("TargetDetector.DetectTarget.Prefix", e);
            }
        }
    }

    /// <summary>Tells a radar detection from a visual one: vanilla calls this right before the radar's <c>DetectTarget</c>.</summary>
    [HarmonyPatch(typeof(Radar), nameof(Radar.CanSeeRadarReturn))]
    internal static class RadarReturnPatch
    {
        private static void Postfix(Radar __instance, bool __result)
        {
            using var perf = Perf.Stage(PerfStage.PatchesRadarReturn);
            try
            {
                OwnSensors.OnRadarCheck(__instance, __result);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Radar.CanSeeRadarReturn.Postfix", e);
            }
        }
    }

    /// <summary>Who blinds the radar of an AWACS bot (<c>AwacsJamEscape</c>). The jammer's position is not taken from here.</summary>
    [HarmonyPatch(typeof(Radar), "Radar_OnJam")]
    internal static class RadarJamPatch
    {
        /// <summary>With several jammers the first one counts until it has been quiet this long.</summary>
        private const double SameJammerSeconds = 5.0;

        private static void Postfix(Radar __instance, Unit.JamEventArgs e)
        {
            try
            {
                if (!DirectorConfig.On || (object)e.jammingUnit == null || !(__instance.GetAttachedUnit() is Aircraft aircraft) || !__instance.IsJammed()
                    || e.jammingUnit.NetworkHQ == aircraft.NetworkHQ)
                {
                    return;
                }
                BotState bot = BotRegistry.Get(aircraft);
                if (bot == null || bot.Assignment == null || bot.Assignment.Role != Pure.Director.MissionType.Awacs)
                {
                    return;
                }
                double now = Time.timeSinceLevelLoad;
                uint id = e.jammingUnit.persistentID.Id;
                if (id == bot.JammedById || now - bot.JammedAt > SameJammerSeconds)
                {
                    bot.JammedById = id;
                    bot.JammedAt = now;
                }
            }
            catch (Exception ex)
            {
                PatchGuard.Report("Radar.Radar_OnJam.Postfix", ex);
            }
        }
    }

    /// <summary>Feeds a brain bot's own-radar lane of <c>PilotBrain.Memory</c> (and the eyes lane when <c>Brain.Vision.OwnVision</c> is off).</summary>
    internal static class OwnSensors
    {
        /// <summary>The radar whose <c>CanSeeRadarReturn</c> just returned true: the next <c>DetectTarget</c> of it is a radar detection.</summary>
        private static Radar _radarHit;

        public static void Reset() => _radarHit = null;

        public static void OnRadarCheck(Radar radar, bool seen)
        {
            _radarHit = seen ? radar : null;
        }

        public static void OnDetect(TargetDetector detector, Unit target)
        {
            bool radarFlag = _radarHit != null && ReferenceEquals(_radarHit, detector);
            _radarHit = null;
            if ((object)target != null && (object)detector != null && (target is Missile || target is Aircraft))
            {
                Unit detectorUnit = detector.GetAttachedUnit();
                if ((object)detectorUnit != null && detectorUnit.NetworkHQ != null && detectorUnit.NetworkHQ != target.NetworkHQ)
                {
                    if (target is Missile)
                    {
                        AI.Sensors.MissileIlluminatorTracker.Record(
                            detectorUnit.NetworkHQ, target.persistentID.Id, detectorUnit.persistentID.Id, Time.timeSinceLevelLoad);
                    }
                    AI.Sensors.DatalinkCoverage.Record(
                        detectorUnit.NetworkHQ, target.persistentID.Id, detectorUnit.persistentID.Id, radarFlag, Time.timeSinceLevelLoad);
                }
            }
            if (!radarFlag && BrainConfig.OwnVisionOn)
            {
                return; // 0.16.2: a brain bot's eyes are its own (VisionTick); vanilla visual detections still feed the faction picture
            }
            if (BrainConfig.On && (object)target != null && (object)detector != null && detector.GetAttachedUnit() is Aircraft own)
            {
                BotState self = BotRegistry.Get(own);
                SenseLane lane = radarFlag ? SenseLane.Radar : SenseLane.Visual;
                if (self != null && self.Brain.MarkSeen(target.persistentID.Id, Time.timeSinceLevelLoad, lane, Perception.SeenMemory, target, out float gap)
                    && target is Aircraft enemy && enemy.NetworkHQ != null && enemy.NetworkHQ != own.NetworkHQ)
                {
                    FocusTrace.See(self, enemy, lane, gap, float.NaN, FocusTrace.GazeNone);
                }
            }
        }
    }
}

using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// 0.16.1 focus diagnostics (lookout, detection, memory; 0.16.2 own eyes and gaze): what one pilot saw, when it lost it, how good its picture of an unseen
    /// bandit was and how its WVR visual retention ran. Server only (the brain runs there), no allocation (value events). Switch:
    /// <c>Brain.Diagnostics.FocusTrace</c>.
    /// </summary>
    internal static class FocusTrace
    {
        /// <summary>A <c>memory</c> sample is written for the current target and for contacts closer than this, m.</summary>
        private const float MemoryRange = 15000f;

        private const string SensorRadar = "radar";
        private const string SensorEye = "eye";
        private const string SourceTrue = "true";
        private const string SourceExtrapolated = "extrap";

        public const string VisualRetain = "retain";
        public const string VisualReacquired = "reacquired";
        public const string VisualExpired = "expired";

        public static bool On => BrainConfig.FocusTrace != null && BrainConfig.FocusTrace.Value;

        /// <summary><see cref="See"/> zone: the detection came from a vanilla sensor (radar, or the vanilla eyes with <c>OwnVision</c> off).</summary>
        public const int GazeNone = -1;

        private static readonly string[] GazeNames = { "scan", "track", "check6" };

        /// <summary>
        /// First own detection of an enemy aircraft, or the first after a loss (<paramref name="gap"/> = seconds since the last
        /// sighting, +∞ for the first): sensor, range, our nose to him, his aspect (0 = his tail to us), height difference; for the own
        /// eyes the visual range against him and the zone (0 gaze, 1 peripheral).
        /// </summary>
        public static void See(BotState bot, Aircraft enemy, SenseLane lane, float gap, float visRange, int zone)
        {
            if (!On || bot == null || (object)enemy == null || enemy == null)
            {
                return;
            }
            Aircraft own = bot.Aircraft;
            Vector3 d = enemy.GlobalPosition() - own.GlobalPosition();
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.See);
            e.A = lane == SenseLane.Radar ? SensorRadar : SensorEye;
            e.B = BrainModes.Name(bot.Brain.Mode);
            e.I0 = enemy.persistentID.Id;
            e.I1 = zone;
            e.F0 = d.magnitude;
            e.F1 = Vector3.Angle(own.transform.forward, d);
            e.F2 = Vector3.Angle(enemy.transform.forward, d);
            e.F3 = d.y;
            e.F4 = float.IsPositiveInfinity(gap) ? float.NaN : gap;
            e.F5 = visRange;
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>The lookout changed what it does (scan / track / check six): the watched bandit and its range.</summary>
        public static void Gaze(BrainContext c, GazeKind kind)
        {
            if (!On)
            {
                return;
            }
            PilotBrain b = c.B;
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.Gaze);
            e.A = (int)kind < GazeNames.Length ? GazeNames[(int)kind] : "?";
            e.B = BrainModes.Name(b.Mode);
            e.I0 = (object)b.Target != null && kind != GazeKind.Scan ? b.Target.persistentID.Id : 0;
            e.F0 = b.Geo.Valid && kind != GazeKind.Scan ? b.Geo.Range : float.NaN;
            TraceLog.Emit(ref e, c.Bot);
        }

        /// <summary>A contact with no own sighting for the seen memory: how long it was held, its range now, seconds since the last sighting.</summary>
        public static void Lost(BrainContext c, in ContactView v, float lastSeen, float seenSince)
        {
            if (!On)
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.Lost);
            e.A = BrainModes.Name(c.B.Mode);
            e.B = c.B.Memory.LastLane(v.Id) == SenseLane.Radar ? SensorRadar : SensorEye;
            e.I0 = v.Id;
            e.F0 = lastSeen - seenSince;
            e.F1 = v.Range;
            e.F2 = c.Now - lastSeen;
            TraceLog.Emit(ref e, c.Bot);
        }

        /// <summary>
        /// An unseen contact, at each perception refresh, for the current target and close contacts: the
        /// error of the picture (extrapolated position and velocity vs true) and its age; unseen is null for a contact he never saw himself. With <c>Assist.TrueKinematics</c> the error is 0 by design.
        /// </summary>
        public static void Memory(BrainContext c, in ContactView v, float lastSeen)
        {
            if (!On || v.Unit == null || (v.Range > MemoryRange && !ReferenceEquals(c.B.Target, v.Unit)))
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.Memory);
            e.A = AssistConfig.TrueKinematicsOn ? SourceTrue : SourceExtrapolated;
            e.I0 = v.Id;
            e.F0 = (v.PosAt(c.Now) - v.Unit.GlobalPosition()).magnitude;
            e.F1 = float.IsNegativeInfinity(lastSeen) ? float.NaN : c.Now - lastSeen;
            e.F2 = v.Range;
            e.F3 = c.Now - v.StateAt;
            e.F4 = v.Unit.rb != null ? (v.Vel - v.Unit.rb.linearVelocity).magnitude : float.NaN;
            TraceLog.Emit(ref e, c.Bot);
        }

        /// <summary>WVR visual retention: <paramref name="phase"/> = retain (sight lost, seconds of retention), reacquired / expired (seconds blind).</summary>
        public static void Visual(BrainContext c, string phase, float seconds)
        {
            if (!On)
            {
                return;
            }
            PilotBrain b = c.B;
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.Visual);
            e.A = phase;
            e.I0 = (object)b.Target != null ? b.Target.persistentID.Id : 0;
            e.F0 = seconds;
            e.F1 = b.Geo.Valid ? b.Geo.Range : float.NaN;
            e.F2 = b.Geo.Valid ? b.Geo.Ata : float.NaN;
            TraceLog.Emit(ref e, c.Bot);
        }
    }
}

using System.Collections.Generic;

namespace Nucleus.Pure.Logistics
{
    public enum GroundedStep : byte
    {
        Wait,
        /// <summary>Unload where it stands.</summary>
        Unload,
        /// <summary>Take off and fly the approach again.</summary>
        Liftoff,
    }

    public enum SupplyStep : byte
    {
        Keep,
        /// <summary>The vehicle drove away: look for a landing point beside it again.</summary>
        Follow,
        /// <summary>It keeps driving away: another need, or home.</summary>
        GiveUp,
    }

    /// <summary>
    /// Last part of a transport helicopter's approach (tracker #80). Vanilla sinks at about 2.7 m/s for as long as the auto-hover is on, wherever
    /// the helicopter is; in the mountains it touched a slope short of the landing point and the crew ejected.
    /// </summary>
    public static class HeloApproach
    {
        /// <summary>Height over the landing point and over the ground below, until the helicopter is above the point.</summary>
        public const float HoldMeters = 20f;
        public const float HoverOnMeters = 200f;
        public const float HoverOffMeters = 300f;
        /// <summary>From here it descends.</summary>
        public const float DescendMeters = 30f;
        /// <summary>A landing goes on after a drift of up to this distance, once below <see cref="LowMeters"/>.</summary>
        public const float KeepDescendingMeters = 60f;
        public const float LowMeters = 10f;

        public const double GroundedSeconds = 3.0;
        /// <summary>Supplies on the ground this close are still of use; vanilla unloads up to the same distance.</summary>
        public const float SupplyReachMeters = 300f;
        public const int MaxRecoveries = 3;
        /// <summary>Altitude argument vanilla gives to its hover: down.</summary>
        private const float Descend = -100f;

        /// <summary>Longest braking distance used; the last leg to a landing point is flown straight from here.</summary>
        public const float MaxBrakeMeters = 3500f;
        /// <summary>
        /// Slowing down in the hover, m/s²: UH-90 75 to 66 m/s in 400 m. VL-49 #3014, #3021, #3294: 136 to 32 m/s in 1 km, about 9 (tracker #137);
        /// 4 is an estimate with room for the wing to tilt.
        /// </summary>
        private const float HeloDecel = 1.5f;
        private const float TiltwingDecel = 4f;
        private const float BrakeMarginMeters = 100f;
        private const float BrakeHeightMeters = 80f;
        private const float BrakeHeightFrom = 1000f;

        /// <summary>Vanilla auto-hover never sinks faster than this, whatever the height error (Tacview: UH-90 51 to 7 m in 17 s).</summary>
        public const float VanillaSink = 2.7f;
        /// <summary>Fastest sink in the hover. At 8 a UH-90 that came over a ridge 800 m above its point was still 348 m up there (tracker #137).</summary>
        public const float MaxSink = 15f;
        /// <summary>Up to this rate the sink grows with the height left, faster ones slow down at <see cref="SinkDecel"/>.</summary>
        private const float GentleSink = 8f;
        private const float SinkDecel = 1.6f;
        /// <summary>Vortex ring state in <c>RotorShaft</c>: it begins at this flow through the disk plus 0.4 of the speed along the disk.</summary>
        private const float VortexThreshold = 4f;
        private const float VortexPerSpeed = 0.4f;
        private const float VortexMargin = 1f;
        private const float VortexBegun = 0.1f;
        private const float FlareMeters = 15f;
        private const float SinkPerMeter = 0.2f;

        public const float FollowFromMeters = 1500f;
        public const float FollowMovedMeters = 100f;
        public const int MaxLateFollows = 2;

        /// <summary>Distance from the landing point at which it has to start slowing down (CD5, tracker #82).</summary>
        public static float BrakeMeters(float speed, bool tiltwing)
        {
            float d = speed * speed / (2f * (tiltwing ? TiltwingDecel : HeloDecel)) + (speed > 25f ? BrakeMarginMeters : 0f);
            return System.Math.Min(MaxBrakeMeters, d);
        }

        /// <summary>May the auto-hover be on? It starts at the braking distance and ends when the helicopter moves away from the point again.</summary>
        /// <param name="nearestMeters">Nearest to the point since the hover is on; 0 = not known.</param>
        public static bool HoverAllowed(float distanceMeters, bool enabled, float speed = 0f, bool tiltwing = false, float nearestMeters = 0f)
        {
            return distanceMeters <= (enabled ? nearestMeters + HoverOffMeters : System.Math.Max(HoverOnMeters, BrakeMeters(speed, tiltwing)));
        }

        /// <summary>
        /// Altitude argument for <c>Autopilot.Hover</c>, which adds it to the higher of the landing point and the ground below the helicopter.
        /// </summary>
        /// <param name="terrainAbove">How far the ground ahead rises above the higher of those two, m.</param>
        public static float HoverHold(float distanceMeters, float radarAltMeters, bool unloading, float terrainAbove = 0f)
        {
            bool down = unloading || distanceMeters <= DescendMeters
                || (distanceMeters <= KeepDescendingMeters && radarAltMeters < LowMeters);
            if (down)
            {
                return Descend;
            }
            float t = (distanceMeters - HoverOffMeters) / (BrakeHeightFrom - HoverOffMeters);
            return HoldMeters + (BrakeHeightMeters - HoldMeters) * System.Math.Max(0f, System.Math.Min(1f, t)) + System.Math.Max(0f, terrainAbove);
        }

        /// <summary>
        /// Sink rate in the hover, m/s, 0 = leave it to vanilla (CD6, tracker #83). Straight down only about 3 m/s are free of the vortex ring
        /// state, with forward speed more: the height has to go on the way to the point, not above it.
        /// </summary>
        /// <param name="heightError">Wanted height minus the present one, m; negative = too high.</param>
        /// <param name="axialSpeed">Flow through the rotor disk from below caused by the horizontal speed (nose up while braking), m/s.</param>
        /// <param name="inPlaneSpeed">Speed along the rotor disk, m/s.</param>
        public static float SinkRate(float heightError, float radarAlt, float axialSpeed, float inPlaneSpeed, float vortex)
        {
            if (vortex > VortexBegun)
            {
                return 0f;
            }
            float room = System.Math.Min(-heightError, radarAlt) - FlareMeters;
            float limit = VortexThreshold + VortexPerSpeed * inPlaneSpeed - System.Math.Max(0f, axialSpeed) - VortexMargin;
            float profile = VanillaSink + SinkPerMeter * room;
            if (profile > GentleSink)
            {
                float above = room - (GentleSink - VanillaSink) / SinkPerMeter;
                profile = (float)System.Math.Sqrt(GentleSink * GentleSink + 2f * SinkDecel * above);
            }
            float sink = System.Math.Min(System.Math.Min(MaxSink, limit), profile);
            return sink > VanillaSink ? sink : 0f;
        }

        /// <summary>
        /// Supplies for a vehicle that may drive on (CD3, tracker #83): they went to where it stood at the take-off, 1–5 km from where it was.
        /// </summary>
        /// <param name="toLanding">Distance of the helicopter to its landing point.</param>
        /// <param name="moved">Distance of the vehicle from where it stood when the landing point was chosen.</param>
        /// <param name="lateFollows">How often the point was moved already during the approach.</param>
        public static SupplyStep Supply(float toLanding, float moved, int lateFollows)
        {
            if (toLanding > FollowFromMeters)
            {
                return moved > FollowMovedMeters ? SupplyStep.Follow : SupplyStep.Keep;
            }
            return moved <= SupplyReachMeters ? SupplyStep.Keep : lateFollows < MaxLateFollows ? SupplyStep.Follow : SupplyStep.GiveUp;
        }

        /// <summary>What an undelivered helicopter does that has been standing on the ground for <paramref name="groundedSeconds"/>.</summary>
        /// <param name="unloadGateMeters">Closer than this the normal landing unloads it.</param>
        public static GroundedStep Grounded(double groundedSeconds, float distanceMeters, float unloadGateMeters, bool supply, int recoveries)
        {
            if (groundedSeconds < GroundedSeconds || distanceMeters < unloadGateMeters)
            {
                return GroundedStep.Wait;
            }
            if (supply && distanceMeters <= SupplyReachMeters)
            {
                return GroundedStep.Unload;
            }
            return recoveries < MaxRecoveries ? GroundedStep.Liftoff : GroundedStep.Wait;
        }
    }

    /// <summary>Helicopters lost on the way to the same need: after <see cref="Limit"/> of them no more are sent for a while.</summary>
    public sealed class DeliveryFailures
    {
        public const int Limit = 2;
        public const double PauseSeconds = 900.0;
        /// <summary>A loss is forgotten after this time without another one.</summary>
        public const double MemorySeconds = 1800.0;

        private readonly Dictionary<(string faction, string key), (int count, double last)> _losses
            = new Dictionary<(string faction, string key), (int count, double last)>();

        /// <summary>Returns the losses in a row.</summary>
        public int Lost(string faction, string anchorKey, double now)
        {
            if (anchorKey == null)
            {
                return 0;
            }
            var key = (faction, anchorKey);
            int count = _losses.TryGetValue(key, out var l) && now - l.last < MemorySeconds ? l.count + 1 : 1;
            _losses[key] = (count, now);
            return count;
        }

        public void Delivered(string faction, string anchorKey)
        {
            if (anchorKey != null)
            {
                _losses.Remove((faction, anchorKey));
            }
        }

        public bool Blocked(string faction, string anchorKey, double now)
        {
            return anchorKey != null && _losses.TryGetValue((faction, anchorKey), out var l) && l.count >= Limit && now - l.last < PauseSeconds;
        }

        public void Clear() => _losses.Clear();
    }
}

namespace Nucleus.Pure.Logistics
{
    public enum RampAction : byte
    {
        /// <summary>Vanilla taxiing goes on.</summary>
        Taxi,
        /// <summary>Stand still.</summary>
        Hold,
        /// <summary>Unload the next vehicle.</summary>
        Drop,
        /// <summary>Everything is out and clear of the ramp.</summary>
        Done,
    }

    /// <summary>State of a landed (or not yet departed) transport plane with cargo aboard.</summary>
    public struct RampInput
    {
        public int CargoLeft;
        public bool Started;
        /// <summary>The aircraft landed here; false = it was spawned at the airbase it serves and has not flown.</summary>
        public bool HasLanded;
        /// <summary>Vanilla wants to end the taxiing (service point reached, stuck, damaged).</summary>
        public bool TaxiEnds;
        public float Speed;
        public float RunwayClearance;
        /// <summary>Distance from where the taxiing began.</summary>
        public float Travelled;
        public double TaxiSeconds;
        public double SinceStart;
        public double SinceDrop;
        /// <summary>A vehicle that drives away came out last; false = a container, which stays behind the ramp.</summary>
        public bool LastDrivesAway;
        public float LastDistance;
        /// <summary>Distance taxied since the last unit came out.</summary>
        public float Rolled;
        /// <summary>Distance at which a vehicle no longer blocks the ramp.</summary>
        public float RampClearMeters;
        /// <summary>Stopped on its landing roll, or with a broken leg: it cannot taxi clear of the runway (LR16).</summary>
        public bool Stranded;
    }

    /// <summary>When and how a transport plane unloads over its ramp after a landing.</summary>
    public static class RampDelivery
    {
        public const int MaxLandingAborts = 3;
        /// <summary>Distance to the airbase at which the plane leaves its route and joins the landing pattern.</summary>
        public const float JoinPatternMeters = 12000f;

        private const float RunwayClearMeters = 45f;
        private const float HangarClearMeters = 80f;
        private const double MaxTaxiSeconds = 90.0;
        private const double MaxUnloadSeconds = 180.0;
        private const double SettleSeconds = 2.0;
        private const double MaxRampWaitSeconds = 10.0;
        /// <summary>A container, or a unit that is still sliding out, needs longer.</summary>
        private const double ContainerSettleSeconds = 5.0;
        private const double MaxRollSeconds = 20.0;
        private const float VehicleGapMeters = 8f;
        private const float PushedOutMeters = 8f;
        private const double MaxPushSeconds = 8.0;
        private const float RollMeters = 30f;

        /// <summary>
        /// Clear of the runway the plane stops and unloads one vehicle after the other, each once the previous one has driven off the ramp.
        /// A container stays where it falls, so the plane rolls on a little before the next one.
        /// </summary>
        public static RampAction Decide(in RampInput s)
        {
            if (!s.Started)
            {
                bool clear = s.RunwayClearance >= RunwayClearMeters && (s.HasLanded || s.Travelled >= HangarClearMeters);
                if (s.CargoLeft <= 0 || !(clear || (s.HasLanded && (s.Stranded || s.TaxiEnds || s.TaxiSeconds > MaxTaxiSeconds))))
                {
                    return RampAction.Taxi;
                }
                return s.Speed < 1f ? RampAction.Drop : RampAction.Hold;
            }
            if (s.SinceStart > MaxUnloadSeconds)
            {
                return RampAction.Done;
            }
            if (s.SinceDrop < (s.LastDrivesAway ? SettleSeconds : ContainerSettleSeconds))
            {
                return RampAction.Hold;
            }
            if (s.CargoLeft > 0 && !s.LastDrivesAway && !s.TaxiEnds && !s.Stranded && s.Rolled < RollMeters && s.SinceDrop < MaxRollSeconds)
            {
                return RampAction.Taxi;
            }
            if (s.LastDrivesAway && s.LastDistance < s.RampClearMeters && s.SinceDrop < MaxRampWaitSeconds)
            {
                return RampAction.Hold;
            }
            if (s.CargoLeft <= 0)
            {
                return RampAction.Done;
            }
            return s.Speed < 1f ? RampAction.Drop : RampAction.Hold;
        }

        /// <summary>Distance from the aircraft at which the last vehicle leaves room for the next one; both are measured at their middle.</summary>
        public static float ClearMeters(float exitDistance, float lastLength, float nextLength)
        {
            return exitDistance + (lastLength + nextLength) * 0.5f + VehicleGapMeters;
        }

        /// <summary>
        /// Vanilla pushes a vehicle off the ramp with its engine off and starts it only <c>maxRadius</c> + 40 m away, or when the aircraft is gone;
        /// the push ends before that. True once it is far enough out to drive itself, or when others behind the ramp hold it up.
        /// </summary>
        public static bool DrivesOff(float distance, float maxRadius, double seconds)
        {
            return distance >= maxRadius + PushedOutMeters || seconds >= MaxPushSeconds;
        }

        /// <summary>
        /// Shortest runway accepted for the query of the vanilla landing state, which asks for more than the take-off distance: a transport
        /// that comes to unload may use shorter strips down to <paramref name="minRunwayMeters"/>.
        /// </summary>
        public static float RequiredRunway(float takeoffDistance, float minRunwayMeters)
        {
            return takeoffDistance < minRunwayMeters ? takeoffDistance : minRunwayMeters - 1f;
        }
    }
}

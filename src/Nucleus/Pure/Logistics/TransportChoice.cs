using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Logistics
{
    /// <summary>What helicopters can do for a delivery that a transport plane is about to take.</summary>
    public enum HeloAnswer : byte
    {
        /// <summary>They bring the same no later than the plane.</summary>
        Better,
        /// <summary>No airbase launches one for it.</summary>
        Hangar,
        /// <summary>They cannot carry what is needed.</summary>
        Cargo,
        /// <summary>A far airbase with several gaps is the plane's (<see cref="AirbaseAssessment.LeaveToPlane"/>).</summary>
        Gaps,
        /// <summary>Several were lost there one after another.</summary>
        Losses,
        /// <summary>Too many flights for the load of one plane.</summary>
        Flights,
        Slower,
    }

    /// <summary>Plane or helicopters for one delivery (tracker #134). The times are estimates from one Cold Front match.</summary>
    public static class TransportChoice
    {
        public const int MaxFlights = 2;
        private const float HeloFixedSeconds = 120f;
        private const float HeloSpeed = 75f;
        private const float NextFlightSeconds = 30f;
        private const float PlaneFixedSeconds = 150f;
        private const float PlaneSpeed = 200f;

        /// <summary>Seconds from the launch of the first helicopter until the last one unloads.</summary>
        public static float HeloSeconds(float meters, int flights) => HeloFixedSeconds + meters / HeloSpeed + (flights - 1) * NextFlightSeconds;

        public static float PlaneSeconds(float meters) => PlaneFixedSeconds + meters / PlaneSpeed;

        /// <param name="planeValue">Usefulness of the load (<see cref="CargoPlan.Value"/>): what only fills the bay is worth nothing.</param>
        /// <param name="flights">Helicopter flights that bring as much as the plane; 0 = they bring nothing.</param>
        public static HeloAnswer Judge(float planeMeters, float planeValue, float heloMeters, float heloValue, out int flights)
        {
            flights = 0;
            if (!(heloValue > 0f))
            {
                return HeloAnswer.Cargo;
            }
            flights = Math.Max(1, (int)Math.Ceiling(planeValue / heloValue - 0.01f)); // sums of tenths are not exact
            if (flights > MaxFlights)
            {
                return HeloAnswer.Flights;
            }
            return HeloSeconds(heloMeters, flights) <= PlaneSeconds(planeMeters) ? HeloAnswer.Better : HeloAnswer.Slower;
        }
    }

    /// <summary>How long a plane has left a need to helicopters that cannot start right now.</summary>
    public sealed class PlaneWaits
    {
        public const double WaitSeconds = 120.0;
        /// <summary>Not asked for this long: the need was gone in between.</summary>
        private const double ForgetSeconds = 300.0;

        private readonly Dictionary<(string faction, string key), (double since, double last)> _waits
            = new Dictionary<(string faction, string key), (double since, double last)>();

        /// <summary>True while the plane still waits. <paramref name="first"/> = the wait starts now.</summary>
        public bool Wait(string faction, string anchor, double now, out bool first)
        {
            var key = (faction, anchor ?? "");
            first = !_waits.TryGetValue(key, out var w) || now - w.last > ForgetSeconds;
            double since = first ? now : w.since;
            _waits[key] = (since, now);
            return now - since < WaitSeconds;
        }

        /// <summary>A transport was sent: the next need there waits anew.</summary>
        public void Served(string faction, string anchor) => _waits.Remove((faction, anchor ?? ""));

        public void Clear() => _waits.Clear();
    }
}

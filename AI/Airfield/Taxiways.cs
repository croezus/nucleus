using System;
using System.Collections.Generic;
using Nucleus.Core;
using Nucleus.Pure.Airfield;

namespace Nucleus.AI.Airfield
{
    /// <summary>
    /// Taxiways and runways of an airbase as <see cref="ParkingSpot"/>s: where a vehicle may stand without blocking planes (TX10, TX11).
    /// </summary>
    internal static class Taxiways
    {
        /// <summary>An airbase whose centre is further away has no taxiway near the point.</summary>
        private const float NearMeters = 4000f;

        private static readonly Dictionary<Airbase, ParkingSpot> Spots = new Dictionary<Airbase, ParkingSpot>(8);

        public static bool KeepClear => AirfieldConfig.KeepTaxiwaysClear != null && AirfieldConfig.KeepTaxiwaysClear.Value;

        public static void Reset() => Spots.Clear();

        /// <summary>True when a vehicle there is in no plane's way; always true when <c>KeepTaxiwaysClear</c> is off.</summary>
        public static bool IsClear(FactionHQ hq, float x, float z) => Blocking(hq, x, z) == null;

        /// <summary>The nearest place clear of the taxiways of all own airbases; false = the point is clear already, or there is none.</summary>
        public static bool TryMoveOff(FactionHQ hq, float x, float z, Func<float, float, bool> usable, out float spotX, out float spotZ)
        {
            spotX = x;
            spotZ = z;
            ParkingSpot spots = Blocking(hq, x, z);
            return spots != null && spots.TryFind(x, z, (px, pz) => IsClear(hq, px, pz) && usable(px, pz), out spotX, out spotZ);
        }

        private static ParkingSpot Blocking(FactionHQ hq, float x, float z)
        {
            if (!KeepClear || hq == null)
            {
                return null;
            }
            foreach (Airbase airbase in hq.GetAirbases())
            {
                if (airbase == null || airbase.center == null || airbase.AttachedAirbase)
                {
                    continue;
                }
                GlobalPosition c = airbase.center.GlobalPosition();
                if (Math.Abs(c.x - x) > NearMeters || Math.Abs(c.z - z) > NearMeters)
                {
                    continue;
                }
                ParkingSpot spots = Of(airbase);
                if (!spots.IsClear(x, z))
                {
                    return spots;
                }
            }
            return null;
        }

        public static ParkingSpot Of(Airbase airbase)
        {
            if (Spots.TryGetValue(airbase, out ParkingSpot spots))
            {
                return spots;
            }
            spots = new ParkingSpot();
            RoadPathfinding.RoadNetwork network = airbase.GetTaxiNetwork();
            if (network != null && network.Exists())
            {
                foreach (RoadPathfinding.Road road in network.roads)
                {
                    for (int i = 1; i < road.points.Count; i++)
                    {
                        spots.Add(Point(road.points[i - 1]), Point(road.points[i]), 0f);
                    }
                }
            }
            for (int i = 0; airbase.runways != null && i < airbase.runways.Length; i++)
            {
                Airbase.Runway r = airbase.runways[i];
                if (r != null && r.Start != null && r.End != null)
                {
                    spots.Add(Point(r.Start.GlobalPosition()), Point(r.End.GlobalPosition()), r.GetWidth() * 0.5f);
                }
            }
            Spots[airbase] = spots;
            return spots;
        }

        private static TaxiPoint Point(GlobalPosition p) => new TaxiPoint(p.x, p.y, p.z);
    }
}

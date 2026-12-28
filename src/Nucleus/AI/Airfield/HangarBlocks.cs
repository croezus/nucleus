using System.Collections.Generic;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Airfield;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Airfield
{
    /// <summary>
    /// Keeps AI launches away from a hangar whose taxiway the type cannot pass (TX1, <see cref="TaxiFailures"/>). Vanilla taxiing looks
    /// out for aircraft only: at a parked truck the aircraft takes damage, goes back to stock, and the next one is sent out at once.
    /// Other hangars of the airbase, other types and players are not affected.
    /// </summary>
    internal static class HangarBlocks
    {
        private struct Departure
        {
            public int Hangar;
            public string Type;
            public string Airbase;
            public double SpawnedAt;
        }

        private static readonly TaxiFailures Failures = new TaxiFailures();
        private static readonly Dictionary<uint, Departure> Departures = new Dictionary<uint, Departure>();

        public static void Reset()
        {
            Failures.Clear();
            Departures.Clear();
        }

        public static void OnSpawned(Aircraft aircraft, Hangar hangar)
        {
            if (aircraft.definition == null)
            {
                return;
            }
            Airbase airbase = hangar.parentAirbase;
            Departures[aircraft.persistentID.Id] = new Departure
            {
                Hangar = hangar.GetInstanceID(),
                Type = aircraft.definition.jsonKey,
                Airbase = airbase == null ? "?"
                    : airbase.SavedAirbase != null && !string.IsNullOrEmpty(airbase.SavedAirbase.UniqueName) ? airbase.SavedAirbase.UniqueName : airbase.name,
                SpawnedAt = Time.timeSinceLevelLoad,
            };
        }

        /// <summary>The bot left the taxi state for <paramref name="next"/>; only its first taxi after the spawn counts.</summary>
        public static void OnTaxiEnded(BotState bot, AIPilotTaxiState taxi, PilotBaseState next)
        {
            if (!Departures.TryGetValue(bot.Id, out Departure d))
            {
                return;
            }
            Departures.Remove(bot.Id);
            if (next is AIPilotTakeoffState)
            {
                Failures.Departed(d.Hangar, d.Type);
                return;
            }
            if (!(next is PilotParkedState))
            {
                return;
            }
            double now = Time.timeSinceLevelLoad;
            // Vanilla's own limits: 30 s without moving, 60 s of turning one way. A wait in a queue resets them.
            bool stuck = taxi.stuckTimerSpeedPercent >= 1f || taxi.stuckTimerYawPercent >= 1f;
            int count = Failures.Returned(d.Hangar, d.Type, d.SpawnedAt, now, stuck);
            if (count == 0)
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
            e.A = Failures.Blocked(d.Hangar, d.Type, now) ? "hangar_blocked" : "taxi_return";
            e.B = d.Airbase + " hangar " + d.Hangar + (stuck ? StuckAt(bot.Aircraft) : "") + " x" + count;
            TraceLog.Emit(ref e, bot);
        }

        private static string StuckAt(Aircraft aircraft)
        {
            if (aircraft == null)
            {
                return " stuck";
            }
            GlobalPosition p = aircraft.GlobalPosition();
            return " stuck " + p.x.ToString("0") + "," + p.z.ToString("0");
        }

        public static void Forget(uint id)
        {
            Departures.Remove(id);
        }

        public static bool Blocked(Hangar hangar, AircraftDefinition def)
        {
            return AirfieldConfig.TaxiFixOn && hangar != null && def != null
                && Failures.Blocked(hangar.GetInstanceID(), def.jsonKey, Time.timeSinceLevelLoad);
        }

        /// <summary>As <c>Airbase.CanSpawnAircraft</c>, without the blocked hangars.</summary>
        public static bool CanLaunch(Airbase airbase, AircraftDefinition def)
        {
            if (airbase == null || !airbase.CanSpawnAircraft(def))
            {
                return false;
            }
            List<Hangar> hangars = airbase.hangars;
            for (int i = 0; i < hangars.Count; i++)
            {
                Hangar hangar = hangars[i];
                if (hangar != null && !hangar.Disabled && hangar.CanSpawnAircraft(def) && !Blocked(hangar, def))
                {
                    return true;
                }
            }
            return false;
        }
    }
}

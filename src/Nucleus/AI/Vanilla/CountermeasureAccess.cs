using System;
using System.Collections;
using System.Reflection;
using System.Text;
using HarmonyLib;

namespace Nucleus.AI.Vanilla
{
    /// <summary>
    /// Read access to the private countermeasure stations of <see cref="CountermeasureManager"/> (IL 0.34.6).
    /// Stations are grouped by <c>displayName</c> and sorted by it, so station 0 is not always the flares
    /// (vanilla <c>PopFlares</c> assumes it is). <c>ChooseCountermeasure</c> picks the first station whose <c>threatTypes</c>
    /// contain the seeker type: flares → "IR", radar jammer → "ARH", "SARH".
    /// Called at most every few seconds per bot (loadout refresh), so plain reflection is fine.
    /// </summary>
    internal static class CountermeasureAccess
    {
        public const byte None = byte.MaxValue;

        private static readonly FieldInfo StationsField = AccessTools.Field(typeof(CountermeasureManager), "countermeasureStations");
        private static readonly Type StationType = AccessTools.Inner(typeof(CountermeasureManager), "CountermeasureStation");
        private static readonly FieldInfo ThreatTypesField = StationType != null ? AccessTools.Field(StationType, "threatTypes") : null;
        private static readonly FieldInfo AmmoField = StationType != null ? AccessTools.Field(StationType, "ammo") : null;
        private static readonly FieldInfo UnitsField = StationType != null ? AccessTools.Field(StationType, "countermeasures") : null;
        private static readonly FieldInfo NameField = StationType != null ? AccessTools.Field(StationType, "displayName") : null;

        /// <summary>Null when every member was found; otherwise what is missing.</summary>
        public static string Problems =>
            StationsField == null || ThreatTypesField == null || AmmoField == null || NameField == null ? "CountermeasureManager stations" : null;

        private static IList Stations(CountermeasureManager manager)
        {
            return manager != null && StationsField != null ? StationsField.GetValue(manager) as IList : null;
        }

        /// <summary>Index of the first station that counters <paramref name="threatType"/> ("IR", "ARH", "SARH"), or <see cref="None"/>.</summary>
        public static byte FindStation(CountermeasureManager manager, string threatType)
        {
            IList stations = Stations(manager);
            if (stations == null || ThreatTypesField == null)
            {
                return None;
            }
            for (int i = 0; i < stations.Count && i < None; i++)
            {
                if (ThreatTypesField.GetValue(stations[i]) is IList types && types.Contains(threatType))
                {
                    return (byte)i;
                }
            }
            return None;
        }

        /// <summary>
        /// The ECM, chaff and active decoy stations by the kind of their first device: with CNO-EVIL all three answer to "ARH", so the first
        /// match of <see cref="FindStation"/> would take chaff for the jammer on an aircraft without ECM (CE2).
        /// </summary>
        public static void FindRadarStations(CountermeasureManager manager, Func<Countermeasure, bool> isDecoy,
            out byte jammer, out byte chaff, out byte decoy)
        {
            jammer = chaff = decoy = None;
            IList stations = Stations(manager);
            if (stations == null || UnitsField == null)
            {
                return;
            }
            for (int i = 0; i < stations.Count && i < None; i++)
            {
                if (!(UnitsField.GetValue(stations[i]) is IList units) || units.Count == 0)
                {
                    continue;
                }
                if (units[0] is RadarJammer)
                {
                    jammer = jammer == None ? (byte)i : jammer;
                }
                else if (units[0] is ChaffEjector ejector)
                {
                    if (isDecoy(ejector))
                    {
                        decoy = decoy == None ? (byte)i : decoy;
                    }
                    else
                    {
                        chaff = chaff == None ? (byte)i : chaff;
                    }
                }
            }
        }

        /// <summary>Ammo summed over the devices: the station's own count is only refreshed when it fires.</summary>
        public static int LiveAmmo(CountermeasureManager manager, byte index)
        {
            IList stations = Stations(manager);
            if (stations == null || UnitsField == null || index >= stations.Count || !(UnitsField.GetValue(stations[index]) is IList units))
            {
                return 0;
            }
            int sum = 0;
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] is Countermeasure cm && cm != null)
                {
                    sum += Math.Max(0, cm.ammo);
                }
            }
            return sum;
        }

        /// <summary>Ammo of one station (a jammer counts 1 per unit); -1 if unknown.</summary>
        public static int Ammo(CountermeasureManager manager, byte index)
        {
            IList stations = Stations(manager);
            if (stations == null || AmmoField == null || index >= stations.Count)
            {
                return -1;
            }
            return AmmoField.GetValue(stations[index]) is int ammo ? ammo : -1;
        }

        /// <summary>
        /// Full flare load of one station, or -1 if unknown (also for a station without flares). Summed over the ejectors:
        /// the station's own <c>maxAmmo</c> stays 0 with a single ejector until the first rearm (IL 0.35).
        /// </summary>
        public static int MaxAmmo(CountermeasureManager manager, byte index)
        {
            IList stations = Stations(manager);
            if (stations == null || UnitsField == null || index >= stations.Count || !(UnitsField.GetValue(stations[index]) is IList units))
            {
                return -1;
            }
            int sum = 0;
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] is FlareEjector ejector && ejector != null)
                {
                    sum += Math.Max(0, ejector.GetMaxAmmo());
                }
            }
            return sum > 0 ? sum : -1;
        }

        /// <summary>"Flares[IR]×60, ECM[ARH,SARH]×1" — for the spawn trace only (allocates).</summary>
        public static string Describe(CountermeasureManager manager)
        {
            IList stations = Stations(manager);
            if (stations == null || stations.Count == 0)
            {
                return stations == null ? "?" : "none";
            }
            var sb = new StringBuilder();
            for (int i = 0; i < stations.Count; i++)
            {
                object s = stations[i];
                if (i > 0)
                {
                    sb.Append(", ");
                }
                sb.Append(NameField != null ? NameField.GetValue(s) as string ?? "?" : "?").Append('[');
                if (ThreatTypesField != null && ThreatTypesField.GetValue(s) is IList types)
                {
                    for (int j = 0; j < types.Count; j++)
                    {
                        sb.Append(j > 0 ? "," : "").Append(types[j]);
                    }
                }
                sb.Append("]x").Append(AmmoField != null ? AmmoField.GetValue(s) : "?");
            }
            return sb.ToString();
        }
    }
}

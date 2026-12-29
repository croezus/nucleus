using System;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>Mod subsystems. Used as log categories, trace "sub" values and performance counters.</summary>
    public enum Subsystem : byte
    {
        Core,
        Patches,
        Hosting,
        Vanilla,
        Diagnostics,
        Overlay,
        Brain,
        /// <summary>Phase 2: tuning of the vanilla pilot (target choice, missile defence, skill errors, idle patrol).</summary>
        Tactics,
        /// <summary>Phase 8: the mod's network handshake (host + client).</summary>
        Net,
        /// <summary>Stage 3 (0.18.0): selective two-ship elements and ally Clear-Six support.</summary>
        Element,
        /// <summary>Stage 4 (0.19.0): faction risk map, A* routing, SamCover, strike egress.</summary>
        RiskMap,
        /// <summary>Stage 5 (0.20.0): faction director, strike/escort packages, directed sorties.</summary>
        Director,
        /// <summary>Human player action &amp; dogfight telemetry logging (isolated from AI bot registry).</summary>
        Player,
        /// <summary>AI logistics: airbase repair (M12 Jackknife), airbase AD, hold-position AD replacement, Stratolance radar recovery.</summary>
        Logistics,
    }

    public static class Subsystems
    {
        public static readonly string[] Names = Enum.GetNames(typeof(Subsystem));

        public static int Count => Names.Length;

        public static string Name(Subsystem s)
        {
            int i = (int)s;
            return i < Names.Length ? Names[i] : i.ToString();
        }
    }

    /// <summary>Log threshold per subsystem. A message is printed when its level is not above the threshold.</summary>
    public enum LogThreshold
    {
        Off,
        Error,
        Warning,
        Info,
        Debug,
    }
}

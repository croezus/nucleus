using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// Independent reasons why an AI aircraft's radar is intentionally silenced (EMCON / power management).
    /// Radar is kept OFF while any bit is set and restored only when all active reasons clear.
    /// </summary>
    [Flags]
    public enum RadarSilenceReason : byte
    {
        /// <summary>No subsystem is requesting radar silence.</summary>
        None = 0,

        /// <summary>High-altitude stealth stratobombing climb/cruise/dive EMCON.</summary>
        Stratobomb = 1 << 0,

        /// <summary>Power-hungry radar (&gt;= 50 kW) deactivated to feed point-defense laser capacitor.</summary>
        AuxPower = 1 << 1,

        /// <summary>Anti-radiation missile (ARAD) homing on this aircraft — highest survival priority.</summary>
        AradEmcon = 1 << 2,

        /// <summary>Stealth aircraft on a ground attack or flying to a target the datalink already holds.</summary>
        StealthEmcon = 1 << 3,

        /// <summary>On the ground: taxiing, or taking off / landing below a few metres (tracker #17).</summary>
        Ground = 1 << 4,
    }
}

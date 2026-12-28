using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>High-level combat mode for hosted combat helicopters (<c>NucleusHeloCombatState</c> / <c>HeloBrainLoop</c>).</summary>
    public enum HeloMode : byte
    {
        /// <summary>Director staging anchor / IdleLanding or vanilla weapon handover.</summary>
        Delegate = 0,
        /// <summary>NOE missile evasion with safe altitude floor, TerrainMask ridge-duck, IR pre-ramp flares, ECM, and flak turret cueing.</summary>
        MissileDefeat = 1,
        /// <summary>RTB on Winchester (no A-G/gunship weapons), Bingo fuel, Battle Damage, or UpgradeRtb.</summary>
        Separate = 2,
        /// <summary>Post-strike or blocked-target NOE egress behind cover along RiskRoutes.</summary>
        Egress = 3,
        /// <summary>NOE ingress with controlled pop-up inside weapon range when terrain blocks LOS.</summary>
        Attack = 4,
        /// <summary>Close-in opportunistic self-defence (&lt;= 5 km) against nearby enemy helos or low-flying aircraft.</summary>
        SelfDefence = 5,
    }

    /// <summary>
    /// Pure, deterministic tactical logic for combat helicopters (SAH-46 Chicane, armed VL-49 Tarantula / UH-90 Ibis gunships):
    /// NOE terrain-hugging altitude &amp; pop-up LOS policy, safe evasion floor, RTB/break-off gating, and 5 km air self-defence.
    /// </summary>
    public static class HeloTactics
    {
        public const float SafeEvadeFloorMeters = 25f;
        public const float NoeCruiseMeters = 45f;
        public const float PopUpMaxMeters = 160f;
        public const float SelfDefenceAirRangeMeters = 5000f;

        public static string ModeName(HeloMode mode)
        {
            switch (mode)
            {
                case HeloMode.MissileDefeat: return "helo_defeat";
                case HeloMode.Separate: return "helo_rtb";
                case HeloMode.Egress: return "helo_egress";
                case HeloMode.Attack: return "helo_attack";
                case HeloMode.SelfDefence: return "helo_airdef";
                default: return "delegate";
            }
        }

        public static string DisplayName(HeloMode mode, bool popUp)
        {
            switch (mode)
            {
                case HeloMode.MissileDefeat: return "Helo: Missile Defeat (NOE)";
                case HeloMode.Separate: return "Helo: RTB";
                case HeloMode.Egress: return "Helo: Egress (NOE)";
                case HeloMode.Attack: return popUp ? "Helo: Attack (Pop-Up)" : "Helo: Attack (NOE)";
                case HeloMode.SelfDefence: return "Helo: Air Self-Defence";
                default: return "Helo: Staging";
            }
        }

        /// <summary>
        /// Computes target radar altitude (AGL, m) for a combat helicopter:
        /// enforces a strict safe floor (&gt;= 25 m AGL) during missile evasion (fixing vanilla's ground-impact dive),
        /// flies 35–55 m NOE during ingress/egress, and pops up to 80–160 m inside weapon range when terrain blocks LOS.
        /// </summary>
        public static float ComputeNoeAltitude(
            float minRadarAlt,
            float distToTarget,
            float weaponMaxRange,
            bool hasLos,
            bool underThreat,
            bool egressing,
            float currentRadarAlt = 45f)
        {
            float floor = Math.Max(minRadarAlt, SafeEvadeFloorMeters);
            if (underThreat)
            {
                // Stay low for terrain masking / clutter, but NEVER dive into terrain below safe floor.
                return Math.Max(floor, 30f);
            }
            if (egressing)
            {
                return Math.Max(floor, 38f);
            }
            if (weaponMaxRange > 0f && distToTarget > 0f && distToTarget <= weaponMaxRange * 1.05f)
            {
                if (!hasLos)
                {
                    // Controlled pop-up just high enough to peek over ridgelines and acquire LOS.
                    float popTarget = Math.Max(85f, Math.Min(PopUpMaxMeters, currentRadarAlt + 35f));
                    return Math.Max(floor, popTarget);
                }
                // LOS already established inside weapon envelope: hold steady hover/cruise height (clamped 40–140 m).
                return Math.Max(floor, Math.Min(140f, Math.Max(40f, currentRadarAlt)));
            }
            // Transit / NOE ingress outside weapon range.
            return Math.Max(floor, NoeCruiseMeters);
        }

        /// <summary>True when a combat helicopter should break off and RTB (Winchester, Bingo fuel, Battle Damage, or UpgradeRtb).</summary>
        public static bool ShouldRtb(bool winchester, bool bingoFuel, bool damaged, bool upgradeRtb)
            => winchester || bingoFuel || damaged || upgradeRtb;

        /// <summary>
        /// True when an enemy aircraft/helicopter is close enough (&lt;= 5 km) for opportunistic close-in air self-defence
        /// with IRM-S1 / chin turret without pulling the helicopter away from its CAS mission.
        /// </summary>
        public static bool ShouldEngageAirSelfDefence(float rangeMeters, float closingMps, bool hasAirWeapon, bool targetIsHelo)
        {
            if (!hasAirWeapon || rangeMeters <= 0f)
            {
                return false;
            }
            if (targetIsHelo)
            {
                return rangeMeters <= SelfDefenceAirRangeMeters;
            }
            // Against fast fixed-wing aircraft, only engage when inside 4.2 km and closing (or point-blank <= 2.5 km).
            return rangeMeters <= 2500f || (rangeMeters <= 4200f && closingMps > 20f);
        }

        /// <summary>
        /// Computes the maximum allowed active combat helicopters for a faction (25% of AI limit by default, min 1).
        /// Returns <c>int.MaxValue</c> when zero fixed-wing combat airframes are stocked above reserve so helos can still fly.
        /// </summary>
        public static int CombatHeloCap(float aiLimit, int configuredCap, bool anyFixedWingStocked)
        {
            if (!anyFixedWingStocked)
            {
                return int.MaxValue;
            }
            if (configuredCap > 0)
            {
                return configuredCap;
            }
            return Math.Max(1, (int)Math.Floor(Math.Max(1f, aiLimit) * 0.25f));
        }
    }
}

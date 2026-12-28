using System;

namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// Ammo-aware risk tolerance, shot-discipline, BVR caution, and A-G salvo-sizing policy.
    /// Drives progressive caution by absolute remaining missile count so full-load fighters (e.g. Compass with Scythes)
    /// play normally until their last 1–2 missiles, low-bay airframes (e.g. Q-4D Hammerhead UCAV) are cautious by default,
    /// and heavy standoff bombers (e.g. SFB-81 Darkreach) distinguish full cruise-missile saturation salvos from small
    /// individual salvos that will still be intercepted by covering air defences.
    /// Pure C#, zero Unity or game references.
    /// </summary>
    public static class AmmoRiskPolicy
    {
        public const float DefaultMinAlrMultiplier = 0.55f;
        public const float DefaultCruiseSalvoAlrBonus = 1.15f;
        public const float MinEffectiveAlr = 0.12f;
        public const float MaxEffectiveAlr = 0.88f;

        /// <summary>
        /// Multiplicative ALR scaling factor based on live remaining missile counts.
        /// Returns 1.0 for support airframes (AWACS/SOJ/transport) and pure gun/bomb sorties without missiles.
        /// </summary>
        public static float AlrMultiplier(
            bool isAirToAirRole,
            int aaMissiles,
            int agMissiles,
            int cruiseMissiles,
            bool hasAnyMissiles,
            bool isSupportAirframe,
            float minMultiplier = DefaultMinAlrMultiplier,
            float cruiseSalvoBonus = DefaultCruiseSalvoAlrBonus)
        {
            if (isSupportAirframe || !hasAnyMissiles)
            {
                return 1f;
            }
            float minM = Clamp(minMultiplier, 0.30f, 1.0f);
            float maxBonus = Clamp(cruiseSalvoBonus, 1.0f, 1.40f);

            float mult;
            if (isAirToAirRole)
            {
                if (aaMissiles >= 6)
                {
                    mult = 1.00f;
                }
                else if (aaMissiles == 5)
                {
                    mult = 0.95f;
                }
                else if (aaMissiles == 4)
                {
                    mult = 0.88f;
                }
                else if (aaMissiles == 3)
                {
                    mult = 0.82f;
                }
                else if (aaMissiles == 2)
                {
                    mult = 0.74f;
                }
                else if (aaMissiles == 1)
                {
                    mult = 0.60f;
                }
                else
                {
                    mult = minM;
                }
            }
            else
            {
                if (cruiseMissiles >= 6)
                {
                    // Large cruise missile salvo (e.g. Darkreach with 6–12+ ALM-C450/AShM-300):
                    // ramp from 1.04 at 6 rounds up to cruiseSalvoBonus at >= 10 rounds.
                    float t = Clamp((cruiseMissiles - 6) / 4f, 0f, 1f);
                    mult = 1.04f + (maxBonus - 1.04f) * t;
                }
                else if (agMissiles >= 5)
                {
                    mult = 1.00f;
                }
                else if (agMissiles == 4)
                {
                    mult = 0.92f;
                }
                else if (agMissiles == 3)
                {
                    mult = 0.85f;
                }
                else if (agMissiles == 2)
                {
                    mult = 0.78f;
                }
                else if (agMissiles == 1)
                {
                    mult = 0.62f;
                }
                else
                {
                    mult = minM;
                }
            }

            return Clamp(mult, minM, maxBonus);
        }

        /// <summary>
        /// The ALR after the ammo multiplier. The <see cref="MinEffectiveAlr"/> floor keeps a nearly empty shooter useful; support
        /// aircraft (AWACS, SOJ) have no such floor, their configured ALR may be lower.
        /// </summary>
        public static float EffectiveAlr(float alr, float multiplier, bool isSupportAirframe)
        {
            return Clamp(alr * multiplier, isSupportAirframe ? 0f : MinEffectiveAlr, MaxEffectiveAlr);
        }

        /// <summary>
        /// Smooth additive bias on <see cref="Nucleus.Pure.Brain.ShotPk.MinThreshold"/> based on remaining A-A missiles.
        /// Full loads (&gt;= 6) add 0; low-bay defaults (3–4) add mild selectivity; last 1–2 missiles demand high Pk.
        /// </summary>
        public static float AaShotPkBias(int totalAaAmmo)
        {
            if (totalAaAmmo <= 0)
            {
                return 0f;
            }
            if (totalAaAmmo == 1) return 0.20f;
            if (totalAaAmmo == 2) return 0.13f;
            if (totalAaAmmo == 3) return 0.08f;
            if (totalAaAmmo == 4) return 0.05f;
            if (totalAaAmmo == 5) return 0.02f;
            return 0f;
        }

        /// <summary>
        /// Multiplier on BVR/WVR <c>ShootShootChance</c>: full at &gt;= 5, halved at 3–4 (e.g. Hammerhead), disabled at &lt;= 2.
        /// </summary>
        public static float ShootShootChanceScale(int totalAaAmmo)
        {
            if (totalAaAmmo <= 2) return 0f;
            if (totalAaAmmo <= 4) return 0.45f;
            return 1f;
        }

        /// <summary>
        /// Additive defensive score in <see cref="Nucleus.Pure.Brain.BvrProfile.Score"/> when carrying few A-A missiles.
        /// </summary>
        public static int BvrDefensiveScoreBonus(int totalAaAmmo)
        {
            if (totalAaAmmo <= 0) return 0;
            if (totalAaAmmo <= 2) return 20;
            if (totalAaAmmo <= 4) return 10;
            return 0;
        }

        /// <summary>
        /// Multiplier on effective pilot bravery in BVR commit / MAR-press decisions when low on A-A missiles.
        /// </summary>
        public static float BvrBraveryScale(int totalAaAmmo)
        {
            if (totalAaAmmo <= 0) return 1f;
            if (totalAaAmmo <= 2) return 0.65f;
            if (totalAaAmmo <= 4) return 0.85f;
            return 1f;
        }

        /// <summary>
        /// Estimates the realistic A-G salvo size that will be deployed against a target for <c>AgShotPk</c> saturation math.
        /// Over-horizon cruise missiles sum across matching stations on the aircraft (up to 10 rounds) so heavy bombers
        /// recognize mass-salvo saturation while recognizing that 1–2 remaining cruise missiles form an interceptable small salvo.
        /// </summary>
        public static int EstimateAgSalvoRounds(
            int stationAmmo,
            int totalMatchingCruiseAmmo,
            bool isOverHorizon,
            bool isArad,
            bool isSubmunition)
        {
            if (isOverHorizon)
            {
                int avail = totalMatchingCruiseAmmo > stationAmmo ? totalMatchingCruiseAmmo : stationAmmo;
                return Math.Max(1, Math.Min(avail, 10));
            }
            if (isArad)
            {
                return Math.Max(1, Math.Min(stationAmmo, 2));
            }
            if (isSubmunition)
            {
                return Math.Max(1, Math.Min(stationAmmo, 4));
            }
            return Math.Max(1, Math.Min(stationAmmo, 3));
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }
}

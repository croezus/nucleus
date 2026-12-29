using System;

namespace Nucleus.Pure.Tactics
{
    /// <summary>
    /// 0.22.9: Prevents AI from firing over-horizon cruise missiles and bombs at airborne aircraft, and restricts
    /// tactical AGMs / guided rockets against airborne aircraft to non-maneuverable or rotary-wing targets
    /// (helicopters, tiltwings, hovering or very slow/low-G aircraft). Parked aircraft on the ground remain valid
    /// surface targets. Pure C#, zero Unity dependencies.
    /// </summary>
    public static class AgVsAirPolicy
    {
        public const float ParkedAltMeters = 5f;
        public const float ParkedSpeedMps = 5f;
        public const float AirborneAltMeters = 10f;
        public const float AirborneSpeedMps = 20f;
        public const float NonManeuverableMaxSpeedMps = 170f;
        public const float NonManeuverableGLimit = 4.0f;
        public const float HoverSpeedMps = 45f;

        public static bool AllowSurfaceWeaponOnAircraft(
            bool isOverHorizon,
            bool isBomb,
            bool isGlideBomb,
            float antiAir,
            float antiSurface,
            bool isGun,
            bool isEnergy,
            bool isJammer,
            float targetRadarAlt,
            float targetSpeed,
            float targetMaxSpeed,
            float targetGLimit,
            bool targetIsHeloOrTiltwing)
        {
            // Guns, point-defence lasers, jammers, and dedicated A-A missiles are always allowed against aircraft.
            if (isGun || isEnergy || isJammer || (antiAir > 0f && antiAir >= antiSurface))
            {
                return true;
            }

            // Parked aircraft on an airfield/helipad are valid ground targets for any surface munition.
            if (targetRadarAlt <= ParkedAltMeters && targetSpeed < ParkedSpeedMps)
            {
                return true;
            }

            bool airborne = targetRadarAlt > AirborneAltMeters || targetSpeed > AirborneSpeedMps;
            if (!airborne)
            {
                return true;
            }

            // Cruise missiles (overHorizon), freefall bombs, and glide bombs must never target airborne aircraft.
            if (isOverHorizon || isBomb || isGlideBomb)
            {
                return false;
            }

            // Tactical AGMs / guided rockets (antiSurface > antiAir): only allowed against helicopters/tiltwings
            // or slow / low-G / hovering non-maneuverable aircraft.
            if (antiSurface > antiAir)
            {
                if (targetIsHeloOrTiltwing)
                {
                    return true;
                }
                if (targetSpeed < HoverSpeedMps)
                {
                    return true;
                }
                if (targetMaxSpeed > 0f && targetMaxSpeed < NonManeuverableMaxSpeedMps)
                {
                    return true;
                }
                if (targetGLimit > 0f && targetGLimit <= NonManeuverableGLimit)
                {
                    return true;
                }
                return false;
            }

            return true;
        }
    }
}

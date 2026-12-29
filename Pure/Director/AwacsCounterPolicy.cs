using System;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// Pure, Unity-free decision math for Enemy AWACS Counter-Air:
    /// multi-axis bearing separation for 2-flight Scimitar hunts, high-altitude climb / launch gates,
    /// and staggered Scimitar salvo timing.
    /// </summary>
    public static class AwacsCounterPolicy
    {
        public const float DefaultHuntAltitudeMeters = 8500f;
        public const float DefaultMinLaunchAltMeters = 5500f;
        public const float DefaultSalvoDelaySeconds = 7.0f;
        public const int DefaultMaxInFlight = 4;
        public const int DefaultMaxFlights = 2;
        public const float DefaultJamPriority = 95f;

        /// <summary>Range (m) beyond which a climbing hunter waits to reach high altitude before launching Scimitars.</summary>
        public const float ClimbHoldRangeMeters = 45000f;

        /// <summary>From this range (m) on the full launch altitude is required; it falls to 0 at <see cref="ClimbHoldRangeMeters"/>.</summary>
        public const float FullClimbRangeMeters = 70000f;

        /// <summary>The last Scimitars of a hunter are kept for the AWACS unless a threat is this close, m.</summary>
        public const int ReservedLongAa = 2;
        public const float ReserveBreakRangeMeters = 15000f;

        /// <summary>
        /// Angular separation in [0, 180] degrees between the approach vectors from <paramref name="originA"/>
        /// and <paramref name="originB"/> to <paramref name="awacsPos"/>.
        /// Returns 0 when either origin coincides with the AWACS.
        /// </summary>
        public static float BearingSeparationDeg(XZ awacsPos, XZ originA, XZ originB)
        {
            double ax = originA.X - awacsPos.X;
            double az = originA.Z - awacsPos.Z;
            double bx = originB.X - awacsPos.X;
            double bz = originB.Z - awacsPos.Z;
            double la = Math.Sqrt(ax * ax + az * az);
            double lb = Math.Sqrt(bx * bx + bz * bz);
            if (la < 1.0 || lb < 1.0)
            {
                return 0f;
            }
            double dot = (ax * bx + az * bz) / (la * lb);
            if (dot > 1.0) dot = 1.0;
            else if (dot < -1.0) dot = -1.0;
            return (float)(Math.Acos(dot) * (180.0 / Math.PI));
        }

        /// <summary>
        /// Multi-axis scoring multiplier for Flight #2 relative to Flight #1's origin/position around the enemy AWACS.
        /// Penalizes co-located / same-bearing launches (&lt; 20 deg -&gt; 0.45x) and strongly rewards wide angular separation
        /// (&gt;= 60 deg -&gt; up to 1.80x) so Scimitars arrive from two distinct directions.
        /// </summary>
        public static float AxisSeparationFactor(XZ awacsPos, XZ firstOrigin, XZ candidatePos)
        {
            double originDist = XZ.Distance(firstOrigin, candidatePos);
            float deg = BearingSeparationDeg(awacsPos, firstOrigin, candidatePos);
            if (originDist < 1500.0 && deg < 10f)
            {
                return 0.40f;
            }
            if (deg <= 15f)
            {
                return 0.45f;
            }
            if (deg >= 75f)
            {
                return 1.80f;
            }
            // Smooth linear ramp from 0.45 at 15 deg to 1.80 at 75 deg.
            float t = (deg - 15f) / 60f;
            return 0.45f + t * 1.35f;
        }

        /// <summary>
        /// Target cruise / launch altitude MSL (m) for a high-altitude Scimitar AWACS hunter.
        /// Aims above the enemy AWACS (+1500 m) and at least <paramref name="preferredAltMsl"/>,
        /// safely clamped below the aircraft's engine flameout ceiling when known.
        /// </summary>
        public static float DesiredHuntAltitude(float targetAltMsl, float preferredAltMsl, float flameoutAltMsl)
        {
            float pref = preferredAltMsl > 0f ? preferredAltMsl : DefaultHuntAltitudeMeters;
            float desired = Math.Max(pref, targetAltMsl + 1500f);
            desired = Math.Max(5500f, Math.Min(10500f, desired));
            if (flameoutAltMsl > 2000f)
            {
                float safeCeil = Math.Max(4500f, flameoutAltMsl - 1000f);
                if (desired > safeCeil)
                {
                    desired = safeCeil;
                }
            }
            return desired;
        }

        /// <summary>
        /// True when a high-altitude AWACS hunter may launch a Scimitar now.
        /// Holds fire while climbing when still far (&gt; 45 km) from the AWACS so runway-launched interceptors reach thin air before
        /// expending ramjets. The altitude needed grows from 0 at 45 km to <paramref name="minLaunchAltMsl"/> at 70 km. Fires at once
        /// inside 45 km or when the climb is not possible (<paramref name="climbBlocked"/>).
        /// </summary>
        public static bool ReadyForHighAltSalvo(float ownAltMsl, float targetAltMsl, float rangeMeters,
            float minLaunchAltMsl, float flameoutAltMsl = 0f, bool climbBlocked = false)
        {
            if (climbBlocked || rangeMeters <= ClimbHoldRangeMeters)
            {
                return true;
            }
            float minAlt = minLaunchAltMsl > 0f ? minLaunchAltMsl : DefaultMinLaunchAltMeters;
            if (flameoutAltMsl > 2000f)
            {
                minAlt = Math.Min(minAlt, Math.Max(3500f, flameoutAltMsl - 1500f));
            }
            float effMin = Math.Min(minAlt, Math.Max(4000f, targetAltMsl));
            float share = Math.Min(1f, (rangeMeters - ClimbHoldRangeMeters) / (FullClimbRangeMeters - ClimbHoldRangeMeters));
            return ownAltMsl >= effMin * share;
        }

        /// <summary>
        /// May a hunter spend a Scimitar on an aircraft other than its AWACS? Inside <see cref="ReserveBreakRangeMeters"/> always (NI1: a
        /// kill close by is worth more than the wait of the AWACS; the launch rules judge the shot). Farther only on one that threatens it,
        /// and not the last <see cref="ReservedLongAa"/>.
        /// </summary>
        public static bool MayUseLongAaOnOther(int longAaLeft, float rangeMeters, bool threatened)
        {
            return rangeMeters <= ReserveBreakRangeMeters || (threatened && longAaLeft > ReservedLongAa);
        }

        /// <summary>
        /// Staggered interval (s) between consecutive Scimitar shots from the same hunter,
        /// with a small per-slot offset so Flight #1 and Flight #2 do not arrive in lockstep.
        /// </summary>
        public static float SalvoDelaySeconds(float baseDelaySeconds, int flightSlot)
        {
            float d = baseDelaySeconds > 0f ? baseDelaySeconds : DefaultSalvoDelaySeconds;
            d = Math.Max(2f, Math.Min(25f, d));
            return flightSlot > 0 ? d + 1.5f * (flightSlot & 3) : d;
        }
    }
}

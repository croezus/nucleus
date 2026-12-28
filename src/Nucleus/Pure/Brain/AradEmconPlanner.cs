using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// Kinematic snapshot of a tracked ARAD missile whose lock was broken by radar shutdown.
    /// </summary>
    public struct AradTrackSample
    {
        /// <summary>True when the missile object is destroyed, null, or disabled.</summary>
        public bool Disabled;

        /// <summary>True when the missile has re-locked onto a different unit (not this aircraft).</summary>
        public bool RetargetedOther;

        /// <summary>True when the missile is currently locked onto this aircraft.</summary>
        public bool TargetingSelf;

        /// <summary>Seconds elapsed since this ARAD was first silenced / last seen homing on self.</summary>
        public float ElapsedSeconds;

        /// <summary>3D distance between missile and aircraft (m).</summary>
        public float DistanceMeters;

        /// <summary>Closing speed toward aircraft along LOS (m/s; negative = opening away).</summary>
        public float ClosureMps;

        /// <summary>Continuous seconds the missile has been opening away (<c>ClosureMps &lt; OpeningClosureThreshold</c>).</summary>
        public float OpeningSeconds;

        /// <summary>Angle (deg) between missile velocity vector and vector from missile to aircraft.</summary>
        public float OffAxisDeg;
    }

    /// <summary>
    /// Pure decision logic for AI aircraft ARAD EMCON (turning off radar when homed upon by an anti-radiation missile).
    /// Matches Nuclear Option 0.35 <c>ARMSeeker</c> IL:
    /// <list type="bullet">
    /// <item><c>ARMSeeker.TrackCurrentTarget()</c> drops lock immediately when <c>!targetedRadar.activated</c>, calling <c>missile.SetTarget(null)</c> and drifting inertially.</item>
    /// <item><c>ARMSeeker.EvaluateRadarSources()</c> re-evaluates every 4.5 s from radars that pinged the missile within <c>maxTargetAngle</c>, so radar must stay OFF until the missile is dead, retargeted, or safely past.</item>
    /// </list>
    /// </summary>
    public static class AradEmconPlanner
    {
        /// <summary>Default minimum silence hold (s) while an ARAD is still airborne/unpassed (&gt; 4.5 s ARMSeeker re-eval window).</summary>
        public const float DefaultMinHoldSeconds = 6.0f;

        /// <summary>Default safety timeout (s) so a stuck or distant missile can never permanently mute radar.</summary>
        public const float DefaultMaxHoldSeconds = 25.0f;

        /// <summary>Closing speed below which the ARAD is considered opening away (m/s).</summary>
        public const float OpeningClosureThreshold = -15.0f;

        /// <summary>Continuous opening duration required to declare the ARAD safely past (s).</summary>
        public const float OpeningClearSeconds = 2.0f;

        /// <summary>Off-axis angle (deg) between missile velocity and aircraft above which a non-closing ARAD cannot re-acquire.</summary>
        public const float PassedOffAxisDeg = 75.0f;

        /// <summary>Distance beyond ARAD-116 max range (60 km) at which a non-homing ARAD is cleared (m).</summary>
        public const float ClearRangeMeters = 65000f;

        /// <summary>Range threshold within which silencing an ARAD also nudges a brief inertial-coast weave (m).</summary>
        public const float CoastEvadeRangeMeters = 15000f;

        /// <summary>TTI threshold within which silencing an ARAD also nudges a brief inertial-coast weave (s).</summary>
        public const float CoastEvadeTtiSeconds = 15.0f;

        /// <summary>Brief hold-weave duration after silencing a close ARAD so the aircraft steps off its inertial coast line (s).</summary>
        public const float CoastEvadeHoldSeconds = 3.0f;

        /// <summary>
        /// Returns true when a tracked ARAD threat is safely clear and can be removed from the EMCON watch list.
        /// </summary>
        public static bool ShouldClearTrack(in AradTrackSample s, float minHoldSeconds, float maxHoldSeconds)
        {
            if (s.Disabled || s.RetargetedOther)
            {
                return true;
            }
            if (s.TargetingSelf)
            {
                return false;
            }
            float maxHold = Math.Max(minHoldSeconds, maxHoldSeconds);
            if (s.ElapsedSeconds >= maxHold)
            {
                return true;
            }
            if (s.ElapsedSeconds < minHoldSeconds)
            {
                return false;
            }
            if (s.OpeningSeconds >= OpeningClearSeconds)
            {
                return true;
            }
            if (s.OffAxisDeg >= PassedOffAxisDeg && s.ClosureMps <= 0f)
            {
                return true;
            }
            if (s.DistanceMeters >= ClearRangeMeters && s.ClosureMps <= 0f)
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// True when a newly silenced ARAD is close enough that flying straight risks an inertial-drift hit,
        /// warranting a brief lateral displacement weave.
        /// </summary>
        public static bool ShouldHoldCoastEvade(float distMeters, float ttiSeconds)
        {
            return (distMeters > 0f && distMeters <= CoastEvadeRangeMeters)
                || (ttiSeconds > 0f && ttiSeconds <= CoastEvadeTtiSeconds);
        }
    }
}

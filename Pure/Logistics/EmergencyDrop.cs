using System;

namespace Nucleus.Pure.Logistics
{
    public enum EmergencyCause : byte
    {
        None,
        /// <summary>The aircraft is lost: whatever comes out now is saved, wherever it lands.</summary>
        Damage,
        /// <summary>A missile is about to hit, and the load can drive to its target from here.</summary>
        Missile,
    }

    public struct EmergencyInput
    {
        /// <summary>Too badly hit to deliver, see <see cref="EmergencyDrop.Severe"/>.</summary>
        public bool Severe;
        /// <summary>Time to impact of the nearest missile, s; infinite = none.</summary>
        public float MissileSeconds;
        /// <summary>From where the next unit comes down to the target, m.</summary>
        public float TargetMeters;
        /// <summary>A vehicle can drive from there to the target.</summary>
        public bool HasWay;
        /// <summary>Units aboard, and how many of them have a parachute.</summary>
        public int Aboard, Chutes;
    }

    /// <summary>
    /// CD9 (tracker #156): a transport about to be lost lets its parachute load go before it dies. Vanilla ejects the crew with everything aboard.
    /// </summary>
    public static class EmergencyDrop
    {
        /// <summary>Share of lost parts at which vanilla ejects the crew (IL 0.35 <c>EjectionCheck</c>).</summary>
        public const float LostParts = 0.12f;
        /// <summary>Doors open and first release this long before a missile hits, s. Estimates: the doors take up to 6 s.</summary>
        public const float DoorSeconds = 12f, ReleaseSeconds = 8f;
        /// <summary>Longest the crew stays for the load, s: eight units need about 17.</summary>
        public const float CrewSeconds = 20f;

        public static bool Severe(float detached, bool enginesDead, bool onFire, bool outOfControl) =>
            detached >= LostParts || enginesDead || onFire || outOfControl;

        public static EmergencyCause Cause(in EmergencyInput s)
        {
            if (s.Chutes <= 0)
            {
                return EmergencyCause.None;
            }
            if (s.Severe)
            {
                return EmergencyCause.Damage; // units without a parachute are lost anyway and only stand in the way of the others
            }
            return s.MissileSeconds <= DoorSeconds && s.Chutes >= s.Aboard && Delivers(s.TargetMeters, s.HasWay)
                ? EmergencyCause.Missile : EmergencyCause.None;
        }

        /// <summary>False = only the doors open for now.</summary>
        public static bool Releases(EmergencyCause cause, float missileSeconds) =>
            cause == EmergencyCause.Damage || (cause == EmergencyCause.Missile && missileSeconds <= ReleaseSeconds);

        /// <summary>Land below, and still height enough when the parachute is open. How steep it comes down does not count: the aircraft is lost.</summary>
        public static bool CanRelease(float radarAlt, float verticalSpeed, bool dry) =>
            dry && radarAlt + Math.Min(0f, verticalSpeed) * LogisticsPlanner.ChuteOpenSeconds >= LogisticsPlanner.ChuteOpenAltMeters;

        /// <param name="seconds">Since the crew would have left.</param>
        public static bool CrewStays(int chutes, bool canRelease, double seconds) => chutes > 0 && canRelease && seconds <= CrewSeconds;

        /// <summary>The load reaches its target by itself; else the need stays open.</summary>
        public static bool Delivers(float targetMeters, bool hasWay) => hasWay && targetMeters <= LogisticsPlanner.MaxPostDropDriveMeters;
    }
}

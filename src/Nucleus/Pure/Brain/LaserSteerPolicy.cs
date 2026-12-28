using System;
using Nucleus.Pure.Tactics;

namespace Nucleus.Pure.Brain
{
    /// <summary>One target a laser would like the aircraft to turn to.</summary>
    public struct LaserSteerInput
    {
        /// <summary>The aircraft is already turning for the laser (hysteresis).</summary>
        public bool Steering;
        /// <summary>Angle between the axis of the turret's firing cone and the target (deg).</summary>
        public float OffAxisDeg;
        /// <summary>Half-angle of the turret's firing cone (deg).</summary>
        public float ConeDeg;
        /// <summary>Angle of the target above or below the horizon (deg, unsigned): a level turn cannot get closer than this.</summary>
        public float ElevationDeg;
        public bool IsMissile;
        /// <summary>Seconds until the missile hits its target; NaN or infinity = unknown.</summary>
        public float SecondsToImpact;
        public float Speed;
        public float TurnG;
        /// <summary>Turret rate; infinity for a nose laser, which needs no time to aim after the turn.</summary>
        public float SlewDegPerSec;
        public float BurnSeconds;
        /// <summary>Capacitor charge 0..1, NaN = unknown.</summary>
        public float Charge;
    }

    /// <summary>
    /// When an aircraft with a laser (C-75 Mercator turret: 90° firing cone around the nose, EW-25 Medusa nose laser: 30°) turns towards a
    /// target so the beam can reach it: the target is near the edge of the cone or outside it, a level turn helps, and there is time to turn, aim and burn.
    /// </summary>
    public static class LaserSteerPolicy
    {
        /// <summary>Part of the cone inside which the beam holds with a margin; beyond it the aircraft starts to turn.</summary>
        public const float StartFraction = 0.78f;
        /// <summary>The turn ends inside this part of the cone.</summary>
        public const float StopFraction = 0.55f;
        public const float AircraftStartCharge = 0.70f;
        public const float AircraftKeepCharge = 0.55f;
        public const float DefaultSlewDegPerSec = 15f;

        /// <summary>Estimated time on target to destroy a missile (s). Nose laser: the median burn in three recorded matches was 1.05–1.57 s.</summary>
        public static float BurnSeconds(float laserPowerKw) => laserPowerKw >= 400f ? 1.4f : 1.6f;

        /// <summary>Usable half-angle with a margin to the edge; a turret without a limit has no edge.</summary>
        public static float InnerCone(float coneDeg) => coneDeg >= 180f ? 180f : coneDeg * StartFraction;

        /// <summary>Time the turret needs to swing onto a target that the turn brought into the inner cone (s).</summary>
        public static float AimSeconds(float offAxisDeg, float coneDeg, float slewDegPerSec)
        {
            float rate = slewDegPerSec > 0f ? slewDegPerSec : DefaultSlewDegPerSec;
            return Math.Max(0f, Math.Min(offAxisDeg, InnerCone(coneDeg))) / rate;
        }

        /// <summary>The aircraft keeps its course for this long after the last missile, so that it does not roll between two targets.</summary>
        public const float SteadyGraceSeconds = 3f;

        /// <summary>
        /// The same while the capacitor recharges for the next Piledriver: an orbit in between costs 5-8 s of aiming afterwards. The longest
        /// recharge with the radar off is about 18 s, plus 6 s for its first scan.
        /// </summary>
        public const float RechargeGraceSeconds = 25f;

        /// <summary>
        /// An aircraft whose turret laser is on a missile flies straight on instead of its orbit: the turret turns about the aircraft's roll
        /// axis, so every change of bank takes the beam off the target. A turn towards a target (<see cref="WantsTurn"/>) goes first.
        /// <paramref name="courseAllowed"/>: see <see cref="CourseAllowed"/>.
        /// </summary>
        public static bool WantsSteady(bool isTurret, bool courseAllowed, bool recharging, float secondsSinceMissile)
            => isTurret && courseAllowed && secondsSinceMissile <= (recharging ? RechargeGraceSeconds : SteadyGraceSeconds);

        /// <summary>On missile defence the laser may take an AWACS this many leashes away from its station.</summary>
        public const float DutyLeashFactor = 2f;
        /// <summary>Beyond that it goes back until it is inside this part of the distance, so that it does not swing at the limit.</summary>
        public const float DutyReturnFraction = 0.8f;

        /// <summary>The aircraft is too far from its station for its laser to lead it farther away (hysteresis).</summary>
        public static bool ReturnFirst(float distance, float leash, bool returning)
            => leash > 0f && distance > leash * DutyLeashFactor * (returning ? DutyReturnFraction : 1f);

        /// <summary>
        /// May the laser choose the course? On station always. Off station only on missile defence: swinging between a target and the way back
        /// kept the beam off every target (tracker #86). While <paramref name="returning"/> only a course that leads back is allowed
        /// (<paramref name="cosToStation"/> = cosine of the angle between the course and the direction to the station).
        /// </summary>
        public static bool CourseAllowed(bool onStation, bool duty, bool returning, float cosToStation)
            => onStation || (duty && (!returning || cosToStation > 0f));

        /// <summary>
        /// The course for the laser is kept from the moment the bank is this small. Until then it follows the flight path: a course taken in a
        /// 40-70° bank lies behind the nose once the wings are level, and the aircraft rolled back to it (tracker #86).
        /// </summary>
        public const float SettleBankDeg = 10f;

        public static bool CourseSettled(bool settled, float bankDeg) => settled || Math.Abs(bankDeg) <= SettleBankDeg;

        /// <summary>
        /// Steepest bank on the straight course. <c>AutoAim</c> asks for tens of degrees of bank for an error of 2-3° in the course; the C-75
        /// rolls too slowly for that and swung between -70° and +70° for 10-20 s.
        /// </summary>
        public const float SteadyBankDeg = 15f;

        /// <summary>Most height the point ahead (8 km) may ask for: one well below the flight path makes <c>AutoAim</c> bank even more.</summary>
        public const float SteadyHeightStep = 250f;

        /// <summary>Height of the point ahead on the straight course: towards the orbit's height, in small steps.</summary>
        public static float SteadyHeight(float selfY, float orbitY)
            => selfY + Math.Max(-SteadyHeightStep, Math.Min(SteadyHeightStep, orbitY - selfY));

        /// <summary>
        /// Is this missile defence, so that the laser may choose the course off station (<see cref="CourseAllowed"/>)? With the duty always.
        /// Without it (refused for the risk, or not given yet) only the straight course, and only while the laser is on a Piledriver:
        /// turning back at the leash took the beam off a whole salvo.
        /// </summary>
        public static bool OffStationDefence(bool steady, bool laserDuty, bool piledrivers, float secondsSincePiledriver)
            => piledrivers && (laserDuty || (steady && secondsSincePiledriver <= SteadyGraceSeconds));

        /// <summary>
        /// Time a turret that turns about the nose axis and tilts away from it needs from <paramref name="beam"/> to <paramref name="target"/>
        /// (s). Both are directions in the aircraft's frame (x right, y up, z nose). It tilts to either side, so it never turns more than 90°.
        /// </summary>
        public static float TurretAimSeconds(Vec3 beam, Vec3 target, float slewDegPerSec)
        {
            float tiltFrom = TiltDeg(beam), tiltTo = TiltDeg(target);
            float turn = 0f, tilt = Math.Abs(tiltTo - tiltFrom);
            if (tiltFrom > 1f && tiltTo > 1f) // along the nose the direction of the tilt is not known
            {
                turn = Math.Abs(RollDeg(target) - RollDeg(beam));
                turn = turn > 180f ? 360f - turn : turn;
                if (turn > 90f)
                {
                    turn = 180f - turn;
                    tilt = tiltFrom + tiltTo;
                }
            }
            return Math.Max(turn, tilt) / (slewDegPerSec > 0f ? slewDegPerSec : DefaultSlewDegPerSec);
        }

        private const float Deg = 180f / (float)Math.PI;

        private static float TiltDeg(Vec3 d) => (float)Math.Atan2(Math.Sqrt(d.X * d.X + d.Y * d.Y), d.Z) * Deg;

        private static float RollDeg(Vec3 d) => (float)Math.Atan2(d.X, d.Y) * Deg;

        public static bool WantsTurn(in LaserSteerInput i)
        {
            if (i.ConeDeg <= 0f || i.ConeDeg >= 180f)
            {
                return false;
            }
            float inner = InnerCone(i.ConeDeg);
            if (i.OffAxisDeg <= (i.Steering ? i.ConeDeg * StopFraction : inner) || i.ElevationDeg >= inner)
            {
                return false;
            }
            return CanEngage(in i);
        }

        /// <summary>The target is worth the capacitor, and a missile does not hit before turn, aim and burn are done.</summary>
        public static bool CanEngage(in LaserSteerInput i)
        {
            if (!i.IsMissile)
            {
                return float.IsNaN(i.Charge) || i.Charge >= (i.Steering ? AircraftKeepCharge : AircraftStartCharge);
            }
            if (float.IsNaN(i.SecondsToImpact) || float.IsInfinity(i.SecondsToImpact) || i.SecondsToImpact <= 0f)
            {
                return true;
            }
            float turn = DefencePlanner.TurnSeconds(i.OffAxisDeg - InnerCone(i.ConeDeg), Math.Max(80f, i.Speed), i.TurnG);
            return turn + AimSeconds(i.OffAxisDeg, i.ConeDeg, i.SlewDegPerSec) + i.BurnSeconds <= i.SecondsToImpact;
        }
    }
}

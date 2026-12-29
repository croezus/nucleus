using System;

namespace Nucleus.Pure.Tactics
{
    /// <summary>Defensive manoeuvre against a radar-guided missile (ROADMAP phase 2.2–2.3).</summary>
    public enum DefenceManeuver : byte
    {
        None,
        /// <summary>Fly perpendicular to the missile: no doppler boost for its seeker (the jammer works best), descending under a look-down missile.</summary>
        Beam,
        /// <summary>Turn the tail to the missile and run, to make it fly out its energy. Only against a slow, unpowered missile.</summary>
        Drag,
        /// <summary>Turn into the missile. Only ever chosen as a skill error.</summary>
        Break,
    }

    /// <summary>What the pilot knows when he reacts to a radar missile.</summary>
    public struct DefenceSituation
    {
        /// <summary>Time to impact at the current closure, s (NaN = unknown).</summary>
        public float TimeToImpact;

        /// <summary>Missile speed and own speed, m/s.</summary>
        public float MissileSpeed;
        public float OwnSpeed;

        /// <summary>The missile's motor still burns or is not lit yet (<see cref="DefencePlanner.MotorOn"/>).</summary>
        public bool MotorOn;

        /// <summary>Time to turn the tail to the missile, s (<see cref="DefencePlanner.TurnSeconds"/>).</summary>
        public float TurnToDragSeconds;
    }

    /// <summary>Tuning of the missile-defence choice (config values).</summary>
    public struct DefenceTuning
    {
        /// <summary>Drag only if the time to impact exceeds the turn time by this margin, s.</summary>
        public float DragMarginSeconds;

        /// <summary>Drag only if missile speed / own speed is below this (the missile is already slow).</summary>
        public float DragMaxSpeedRatio;

        /// <summary>The missile counts as looking down when it is this much higher than us, m.</summary>
        public float LookDownMargin;

        public static DefenceTuning Default => new DefenceTuning
        {
            DragMarginSeconds = 4f,
            DragMaxSpeedRatio = 1.6f,
            LookDownMargin = 200f,
        };
    }

    /// <summary>
    /// Radar-missile defence for Nuclear Option (IL 0.34.6, see Docs/vanilla-ai-map.md):
    /// the bot hears an ARH missile only at pitbull (≤ 12 km, 8–15 s before impact), a 180° turn at combat speed takes ~10 s,
    /// the seeker loses lock only to clutter (∝ height difference / radar altitude) or ECM, and doppler only boosts a return.
    /// So the default is beam + dive + jammer; drag only against a missile that has already burnt out and slowed down.
    /// </summary>
    public static class DefencePlanner
    {
        private const float G = 9.81f;

        /// <summary>Time to turn through <paramref name="angleDeg"/> at <paramref name="speed"/> m/s and <paramref name="g"/> load, s.</summary>
        public static float TurnSeconds(float angleDeg, float speed, float g)
        {
            if (angleDeg <= 0f || speed <= 0f)
            {
                return 0f;
            }
            float rate = G * Math.Max(g, 1f) / speed; // rad/s
            return angleDeg * (float)(Math.PI / 180.0) / rate;
        }

        /// <summary>Younger than this (s), a missile with a silent motor counts as not lit yet, not as burnt out.</summary>
        public const float IgnitionSeconds = 4f;

        /// <summary>
        /// The missile still has its burn ahead or in progress. A ship's vertical launch coasts at about 22 m/s for the first second: that is
        /// not a burnt-out missile, although its motor is silent and it is slow (tracker #87).
        /// </summary>
        public static bool MotorOn(bool engineOn, float missileAge) => engineOn || missileAge < IgnitionSeconds;

        /// <summary>Best manoeuvre: drag only if the missile is unpowered and slow and there is time to turn away; otherwise beam.</summary>
        public static DefenceManeuver Best(in DefenceSituation s, in DefenceTuning t)
        {
            if (s.MotorOn || float.IsNaN(s.TimeToImpact) || s.OwnSpeed <= 0f)
            {
                return DefenceManeuver.Beam;
            }
            bool slow = s.MissileSpeed < s.OwnSpeed * t.DragMaxSpeedRatio;
            bool time = s.TimeToImpact > s.TurnToDragSeconds + t.DragMarginSeconds;
            return slow && time ? DefenceManeuver.Drag : DefenceManeuver.Beam;
        }

        /// <summary>
        /// A wrong manoeuvre for a skill error: uniformly one of the other two. <paramref name="roll"/> is uniform in [0, 1).
        /// </summary>
        public static DefenceManeuver Wrong(DefenceManeuver best, double roll)
        {
            DefenceManeuver a;
            DefenceManeuver b;
            switch (best)
            {
                case DefenceManeuver.Drag:
                    a = DefenceManeuver.Beam;
                    b = DefenceManeuver.Break;
                    break;
                case DefenceManeuver.Break:
                    a = DefenceManeuver.Beam;
                    b = DefenceManeuver.Drag;
                    break;
                default:
                    a = DefenceManeuver.Drag;
                    b = DefenceManeuver.Break;
                    break;
            }
            return roll < 0.5 ? a : b;
        }

        /// <summary>
        /// Radar altitude to hold while defending. Under a look-down missile or against a ground launcher: down to the pilot's floor
        /// (clutter, terrain masking; vanilla always 10 m). A missile below us gains nothing from a dive: keep <paramref name="holdAltitude"/>.
        /// Never below <paramref name="minimumRadarAlt"/>.
        /// </summary>
        public static float EvadeAltitude(float skill, bool lookDown, bool groundLauncher, float holdAltitude, float minimumRadarAlt)
        {
            float target = lookDown || groundLauncher || float.IsNaN(holdAltitude)
                ? Brain.PilotSkill.NotchFloor.At(skill)
                : holdAltitude;
            return Math.Max(target, minimumRadarAlt);
        }

        public static bool LookDown(float missileHeight, float ownHeight, in DefenceTuning t) => missileHeight > ownHeight + t.LookDownMargin;

        public static float LastDitchSeconds(float skill) => Brain.PilotSkill.LastDitchSeconds.At(skill);

        /// <summary>Time to impact as vanilla computes it: distance / closure, closure at least 1 m/s.</summary>
        public static float TimeToImpact(float distance, float closure) => distance / Math.Max(closure, 1f);

        public static string Name(DefenceManeuver m)
        {
            switch (m)
            {
                case DefenceManeuver.Beam: return "beam";
                case DefenceManeuver.Drag: return "drag";
                case DefenceManeuver.Break: return "break";
                default: return "none";
            }
        }
    }
}

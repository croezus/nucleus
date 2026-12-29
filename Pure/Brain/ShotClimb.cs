using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>What a climb for a blocked shot depends on (<see cref="ShotClimb"/>).</summary>
    public struct ShotClimbInput
    {
        /// <summary>Terrain is what stops the shot right now.</summary>
        public bool Blocked;
        /// <summary>Verdict of the launch rules without the line of fire (a <see cref="LaunchRules"/> string).</summary>
        public string Verdict;
        public float OwnY;
        /// <summary>Lowest altitude (m ASL) with a clear path to the target where it is.</summary>
        public float RequiredY;
        /// <summary>The same with the target ducked to the ground under it: from here it cannot hide by dropping a little. Used when in reach.</summary>
        public float PreferredY;
        public float Speed;
        public float Corner;
        /// <summary>Highest altitude the engines allow (m ASL), 0 = unknown.</summary>
        public float CeilingY;
        /// <summary>Longest climb from the altitude it started at, m.</summary>
        public float MaxClimb;
        public float Range;
        public float MinRange;
        public float Closure;
        /// <summary>Air-defence risk up there and the most this bot accepts (0 = no limit).</summary>
        public float Risk;
        public float RiskLimit;
        public bool MissileInbound;
    }

    public enum ShotClimbEvent : byte
    {
        None,
        Start,
        End,
        Refused,
    }

    /// <summary>One bot's climb for a shot.</summary>
    public struct ShotClimbState
    {
        public uint TargetId;
        public bool Active;
        /// <summary>Altitude to climb to, m ASL; the own altitude once the path is clear.</summary>
        public float GoalY;
        public float StartY;
        public float StartedAt;
        public float LastBlockedAt;
        public float LastStepAt;
        public float RetryAt;
    }

    /// <summary>
    /// Whether a bot gains altitude because terrain blocks its air-to-air missile, how high, and how steep. Pure.
    /// </summary>
    public static class ShotClimb
    {
        public const string Ok = "ok";
        public const string NotBlocked = "not_blocked";
        public const string OtherRule = "other_rule";
        public const string Ceiling = "ceiling";
        public const string TooLong = "too_long";
        public const string TooRisky = "risk";
        public const string Missile = "missile";

        public const float MaxSeconds = 60f;
        /// <summary>A climb that takes longer than planned is given up after this long.</summary>
        public const float TimeoutSeconds = 75f;
        /// <summary>The altitude is held this long after the path cleared (nose onto the target, shot).</summary>
        public const float HoldSeconds = 3.5f;
        public const float RetrySeconds = 15f;
        public const float MaxClimbDeg = 30f;
        /// <summary>Average climb angle assumed for the time estimate.</summary>
        public const float EstimateDeg = 20f;
        /// <summary>A state not stepped for this long belongs to an earlier fight.</summary>
        private const float StaleSeconds = 5f;

        /// <summary>The altitude to climb to: the preferred one, or the required one when only that is in reach.</summary>
        public static float Goal(in ShotClimbInput p, float startY)
        {
            float top = startY + p.MaxClimb;
            if (p.CeilingY > 0f)
            {
                top = Math.Min(top, p.CeilingY);
            }
            return p.PreferredY > p.RequiredY && p.PreferredY <= top && ClimbSeconds(p.PreferredY - p.OwnY, p.Speed, p.Corner) <= SecondsLeft(in p)
                ? p.PreferredY
                : p.RequiredY;
        }

        /// <summary><see cref="Ok"/> or the first reason not to climb.</summary>
        public static string Judge(in ShotClimbInput p, float startY)
        {
            if (!p.Blocked)
            {
                return NotBlocked;
            }
            if (!ReferenceEquals(p.Verdict, LaunchRules.Ok) && !ReferenceEquals(p.Verdict, LaunchRules.OffNose))
            {
                return OtherRule;
            }
            if (p.MissileInbound)
            {
                return Missile;
            }
            float goal = Goal(in p, startY);
            if (goal - startY > p.MaxClimb || (p.CeilingY > 0f && goal > p.CeilingY))
            {
                return Ceiling;
            }
            if (ClimbSeconds(goal - p.OwnY, p.Speed, p.Corner) > SecondsLeft(in p))
            {
                return TooLong;
            }
            return p.RiskLimit > 0f && p.Risk > p.RiskLimit ? TooRisky : Ok;
        }

        /// <summary>Advances the state; <paramref name="reason"/> explains a start, an end or a refusal.</summary>
        public static ShotClimbEvent Step(ref ShotClimbState s, in ShotClimbInput p, uint targetId, float now, out string reason)
        {
            if (s.TargetId != targetId || (s.Active && now - s.LastStepAt > StaleSeconds))
            {
                s = new ShotClimbState { TargetId = targetId };
            }
            s.LastStepAt = now;
            reason = Judge(in p, s.Active ? s.StartY : p.OwnY);
            bool ok = ReferenceEquals(reason, Ok);
            bool idle = ReferenceEquals(reason, NotBlocked) || ReferenceEquals(reason, OtherRule);
            if (!s.Active)
            {
                if (idle || now < s.RetryAt)
                {
                    return ShotClimbEvent.None;
                }
                if (!ok)
                {
                    s.RetryAt = now + RetrySeconds;
                    return ShotClimbEvent.Refused;
                }
                s.Active = true;
                s.StartY = p.OwnY;
                s.StartedAt = now;
                s.LastBlockedAt = now;
                s.GoalY = Goal(in p, s.StartY);
                return ShotClimbEvent.Start;
            }
            if (idle)
            {
                s.GoalY = Math.Min(s.GoalY, p.OwnY);
                if (now - s.LastBlockedAt <= HoldSeconds)
                {
                    return ShotClimbEvent.None;
                }
                s.Active = false;
                return ShotClimbEvent.End;
            }
            if (ok && now - s.StartedAt > TimeoutSeconds)
            {
                ok = false;
                reason = TooLong;
            }
            if (!ok)
            {
                s.Active = false;
                s.RetryAt = now + RetrySeconds;
                return ShotClimbEvent.Refused;
            }
            s.LastBlockedAt = now;
            s.GoalY = Goal(in p, s.StartY);
            return ShotClimbEvent.None;
        }

        /// <summary>
        /// Climb angle by speed: level at 0.55 × corner speed, the full angle from corner speed on. No absolute speeds as in
        /// <see cref="StratobombLogic.ClimbPitchDeg"/>, or slow jets would never climb. Levels off at the goal.
        /// </summary>
        public static float PitchDeg(float remaining, float speed, float corner)
        {
            float safeCorner = corner > 60f ? corner : 160f;
            float t = (speed / safeCorner - 0.55f) / 0.45f;
            float deg = MaxClimbDeg * Math.Max(0f, Math.Min(1f, t));
            return Math.Min(deg, StratobombLogic.LevelOffPitchDeg(remaining, speed));
        }

        /// <summary>Rough time to climb <paramref name="meters"/> at <see cref="EstimateDeg"/>.</summary>
        public static float ClimbSeconds(float meters, float speed, float corner)
        {
            if (meters <= 0f)
            {
                return 0f;
            }
            float v = Math.Max(60f, Math.Max(speed, 0.7f * corner));
            return meters / (v * (float)Math.Sin(EstimateDeg * Math.PI / 180.0));
        }

        private static float SecondsLeft(in ShotClimbInput p)
        {
            float toMinRange = p.Closure > 1f ? Math.Max(0f, p.Range - p.MinRange) / p.Closure : float.PositiveInfinity;
            return Math.Min(MaxSeconds, toMinRange);
        }
    }
}

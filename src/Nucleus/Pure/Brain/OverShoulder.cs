using System;

namespace Nucleus.Pure.Brain
{
    public enum FlipPhase : byte
    {
        None,
        /// <summary>Wings level first: from a bank the nose would go round to the side, not over the back.</summary>
        Level,
        /// <summary>The nose goes up and over the back, to the pursuer.</summary>
        Pull,
        /// <summary>The nose comes down and waits for the flight path.</summary>
        Recover,
    }

    public struct FlipInput
    {
        public float Now;
        public float Range;
        /// <summary>Our nose to him and his to us, deg.</summary>
        public float Ata;
        public float HisAta;
        public float HisSpeed;
        public float Speed;
        /// <summary>Corner speed of the fly-by-wire, m/s, and the dynamic pressure relative to it (<see cref="AssistPolicy.QRatio"/>).</summary>
        public float Corner;
        public float QRatio;
        public float RadarAlt;
        public float MinAlt;
        /// <summary>Height share of the aircraft's own up axis: 1 = wings level, 0 = 90° of bank.</summary>
        public float UpY;
        /// <summary>Direction to him in body axes (x right, y up, z forward).</summary>
        public Vec3 ToHim;
        /// <summary>World up in body axes.</summary>
        public Vec3 BodyUp;
        /// <summary>Angle of attack without sign, deg.</summary>
        public float Alpha;
        /// <summary>Rate of the full stick with flight assist off, deg/s.</summary>
        public float MaxPitchRate;
        /// <summary>A missile is ready, its shortest range, m, and when the last one left.</summary>
        public bool MissileReady;
        public float MissileMinRange;
        public float LastLaunchAt;
        /// <summary>No other enemy near. Default: never.</summary>
        public bool Alone;
        /// <summary>The ground override flies, or flight assist cannot be switched off.</summary>
        public bool Blocked;
        public float Skill;
        /// <summary>A roll in [0, 1): does the pilot think of it this time.</summary>
        public float Dice;
        /// <summary>The practice mission: takes every chance, with a short pause.</summary>
        public bool Practice;
    }

    public struct FlipStick
    {
        public float Pitch;
        public float Roll;
        public float Throttle;
    }

    /// <summary>
    /// V59: the FS-12's shot over the shoulder. With flight assist off and little speed the nose goes over the back to a pursuer behind, a missile
    /// leaves, the nose comes down and the aircraft picks up speed again. A surprise for a lone pursuer, not a habit: it ends slow.
    /// </summary>
    public struct OverShoulder
    {
        /// <summary>From a use to the next, and after a chance that was let go, s.</summary>
        public const float Pause = 90f, SkipPause = 20f, PracticePause = 20f;
        public const float MaxRange = 4500f;
        /// <summary>Height over the lowest allowed one, m: the way down until the aircraft flies again.</summary>
        public const float MinHeight = 1000f;
        /// <summary>Dynamic pressure at the start: below, the fins have no hold; above, the G limit makes it an ordinary turn.</summary>
        public const float MinQ = 0.6f, MaxQ = 1.9f;
        /// <summary>The nose stays on him this long after the launch, s (the missile leaves a bay late).</summary>
        public const float AfterShot = 1f;
        /// <summary>Nose less than 60° round after this share of <see cref="TurnSeconds"/>: the fins do not hold, give it up.</summary>
        public const float ProgressShare = 0.85f, ProgressDeg = 60f;
        public const float RecoverSeconds = 9f;
        public const float FlyingAlpha = 25f;
        private const float DownDeg = 60f;
        /// <summary>Wings level enough to pull (20°), the steepest bank it starts from (110°), and the longest time to roll level, s.</summary>
        private const float LevelUp = 0.94f, SteepestUp = -0.35f, LevelSeconds = 1.5f;
        /// <summary>Until the nose is this near to him it stays in the vertical plane, deg; then it turns to him.</summary>
        private const float AimAta = 90f;

        private float _nextAt, _began, _until, _judgeAt, _ata, _stepAt, _pause;

        public FlipPhase Phase;

        /// <summary>Is it being flown now? A mode that takes over simply stops calling <see cref="Step"/>.</summary>
        public bool Flying(float now) => Phase != FlipPhase.None && now - _stepAt < 0.15f && now >= _stepAt;

        /// <summary>Time until the nose is on him, s: first the G limit until the speed is low enough, then the raw rate.</summary>
        public static float TurnSeconds(float speed, float corner, float maxRate) =>
            0.6f + 150f / Math.Max(20f, maxRate) + Math.Max(0f, speed - 1.1f * corner) / 25f;

        /// <summary>The range it takes: he comes on while the nose turns, and the missile needs its shortest range.</summary>
        public static float MinRange(in FlipInput i) =>
            i.MissileMinRange + 200f + TurnSeconds(i.Speed, i.Corner, i.MaxPitchRate) * Math.Max(0f, i.HisSpeed - 0.5f * i.Speed);

        public static bool Chance(in FlipInput i) => i.UpY > 0.7f && Situation(in i);

        /// <summary><see cref="Chance"/> at any bank but the inverted.</summary>
        private static bool Situation(in FlipInput i) =>
            i.MissileReady && i.Alone && !i.Blocked && i.Ata > 150f && i.HisAta < 40f && i.UpY > SteepestUp
            && i.Range < MaxRange && i.Range > MinRange(in i) && i.QRatio > MinQ && i.QRatio < MaxQ && i.RadarAlt > i.MinAlt + MinHeight;

        /// <summary>One frame; true = fly <paramref name="stick"/> with flight assist off.</summary>
        public bool Step(in FlipInput i, out FlipStick stick)
        {
            stick = default;
            if (Phase != FlipPhase.None && !Flying(i.Now))
            {
                End(i.Now); // another mode took over in the middle
            }
            if (Phase == FlipPhase.None && !Begin(in i))
            {
                return false;
            }
            _stepAt = i.Now;
            if (i.Blocked)
            {
                End(i.Now);
                return false;
            }
            if (Phase == FlipPhase.Level)
            {
                if (i.UpY < LevelUp && i.Now < _until)
                {
                    stick.Roll = WingsLevel(in i);
                    stick.Throttle = 1f;
                    return true;
                }
                if (i.UpY < 0.7f)
                {
                    End(i.Now); // it does not roll
                    return false;
                }
                Pull(in i);
            }
            if (Phase == FlipPhase.Pull)
            {
                bool shot = i.LastLaunchAt > _began && i.Now - i.LastLaunchAt > AfterShot;
                bool stuck = i.Now > _judgeAt && _ata - i.Ata < ProgressDeg;
                if (!shot && !stuck && i.Now < _until)
                {
                    stick = Steer(i.ToHim, in i, true);
                    if (i.Ata > AimAta)
                    {
                        stick.Roll = WingsLevel(in i);
                    }
                    // Idle and brake until the wing is stalled, then full power: it stops the fall away from him and gives the nozzle its hold.
                    stick.Throttle = i.Ata > 120f && i.QRatio > 0.8f ? 0f : 1f;
                    return true;
                }
                Phase = FlipPhase.Recover;
                _until = i.Now + RecoverSeconds;
            }
            if (i.Now >= _until || i.Alpha < FlyingAlpha && i.QRatio > 0.25f)
            {
                End(i.Now);
                return false;
            }
            stick = Steer(Down(in i), in i, false);
            stick.Throttle = 1f;
            return true;
        }

        private bool Begin(in FlipInput i)
        {
            if (i.Now < _nextAt || !Situation(in i))
            {
                return false;
            }
            if (!i.Practice && i.Dice >= PilotSkill.FlipChance.At(i.Skill))
            {
                _nextAt = i.Now + SkipPause;
                return false;
            }
            _pause = i.Practice ? PracticePause : Pause;
            Phase = FlipPhase.Level;
            _until = i.Now + LevelSeconds;
            return true;
        }

        private void Pull(in FlipInput i)
        {
            Phase = FlipPhase.Pull;
            _began = i.Now;
            _ata = i.Ata;
            float turn = TurnSeconds(i.Speed, i.Corner, i.MaxPitchRate);
            _judgeAt = i.Now + ProgressShare * turn;
            _until = i.Now + turn + 2.5f;
        }

        private void End(float now)
        {
            Phase = FlipPhase.None;
            _nextAt = now + _pause;
        }

        /// <summary>Roll that brings the wings to the horizon, also on the back: the shorter way. Above 0 rolls right.</summary>
        private static float WingsLevel(in FlipInput i)
        {
            float side = i.BodyUp.X;
            if (i.UpY < 0f && i.Ata > 150f)
            {
                return side < 0f ? -1f : 1f; // still flying away from him: all the way round to upright
            }
            return Clamp(side * (i.BodyUp.Y < 0f ? -1f : 1f), 1f);
        }

        /// <summary>Where the nose points on the ground, <see cref="DownDeg"/> down, in body axes; from straight up or down the belly side.</summary>
        private static Vec3 Down(in FlipInput i)
        {
            Vec3 up = i.BodyUp.Normalized;
            var nose = new Vec3(0f, 0f, 1f);
            Vec3 flat = nose - up * Vec3.Dot(nose, up);
            if (flat.Length < 0.1f)
            {
                flat = new Vec3(0f, 1f, 0f) - up * up.Y;
            }
            return flat.Normalized * (float)Math.Cos(DownDeg / 57.3f) - up * (float)Math.Sin(DownDeg / 57.3f);
        }

        /// <summary>
        /// Pitch to the direction, rolling it into the pitch plane. <paramref name="over"/>: always over the back, also to a point below the tail.
        /// The game's signs: pitch below 0 pulls, roll above 0 rolls right.
        /// </summary>
        private static FlipStick Steer(Vec3 to, in FlipInput i, bool over)
        {
            Vec3 d = to.Normalized;
            float up = (float)Math.Atan2(d.Y, d.Z) * 57.3f;
            if (over && up < -90f)
            {
                up += 360f;
            }
            float side = (float)Math.Sqrt(d.X * d.X + d.Y * d.Y);
            float bank = Math.Abs(d.Y) < 1e-4f ? 0f : (float)Math.Atan(d.X / d.Y) * 57.3f;
            return new FlipStick
            {
                Pitch = Clamp(-1.8f * up / Math.Max(20f, i.MaxPitchRate), 1f),
                Roll = side < 0.1f ? 0f : Clamp(bank / 90f * Math.Min(1f, 2f * side), 0.4f),
            };
        }

        private static float Clamp(float v, float limit) => v < -limit ? -limit : v > limit ? limit : v;
    }
}

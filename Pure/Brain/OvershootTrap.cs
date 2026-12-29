using System;

namespace Nucleus.Pure.Brain
{
    public struct OvershootInput
    {
        public float Now;
        public float Range;
        public float Closure;
        /// <summary>Our nose to him and his to us, deg.</summary>
        public float Ata;
        public float HisAta;
        public float Speed;
        /// <summary>His speed: the closure of an attacker on the beam says nothing about who flies past whom.</summary>
        public float HisSpeed;
        public float Corner;
        public float RadarAlt;
        public float MinAlt;
        /// <summary>No other enemy near: slow is no place to be then. Default: never.</summary>
        public bool Alone;
        public float Skill;
        /// <summary>A roll in [0, 1): does the pilot think of it this time.</summary>
        public float Dice;
    }

    /// <summary>
    /// V56: an attacker comes in too fast from close behind: a hard break with the throttle closed and the brake out for at most
    /// <see cref="MaxSeconds"/>, so that he flies past, then full power and at him. An option for that moment, not a habit: with little closure he
    /// just stays behind a slow bot.
    /// </summary>
    public struct OvershootTrap
    {
        public const float MaxSeconds = 2f;
        /// <summary>Seconds until the next one: the speed has to come back.</summary>
        public const float Pause = 10f;
        /// <summary>After a chance that was let go.</summary>
        public const float SkipPause = 4f;
        public const float MaxRange = 600f, MinRange = 100f, MinClosure = 40f;
        /// <summary>
        /// He must be faster than the bot by <see cref="MinClosure"/> and by enough to be past within this time, s. The closure alone is his whole
        /// speed while he is on the beam: 18 brakes of 2026-12-26 began at 5 s and more (mostly 10 and more) and none of them made him fly past.
        /// Simulated against one who brakes 0-0.5 s after the bot: up to 5 s he flies past, at 6.7 s and more never.
        /// </summary>
        public const float MaxPassSeconds = 4.5f;
        /// <summary>Above this <see cref="LowEvade"/> no longer flies the defence, m.</summary>
        public const float MinHeight = 500f;

        private float _since, _nextAt, _until;
        private bool _seen;

        public bool On;

        public static bool Chance(in OvershootInput i) =>
            i.Ata > 120f && i.HisAta < 45f && i.Range < MaxRange && i.Range > MinRange && i.Closure > MinClosure
            && i.HisSpeed - i.Speed > MinClosure && i.Range < MaxPassSeconds * (i.HisSpeed - i.Speed)
            && i.Speed >= 0.9f * i.Corner && i.RadarAlt > i.MinAlt + MinHeight && i.Alone;

        /// <summary>One frame; true = the brake is on.</summary>
        public bool Step(in OvershootInput i)
        {
            if (On)
            {
                // Over: he is past, he brakes as well, or the speed for the turn at him goes.
                if (i.Now >= _until || i.Ata < 90f || i.Closure < 5f || i.Speed < 0.8f * i.Corner || !i.Alone)
                {
                    On = false;
                    _nextAt = i.Now + Pause;
                }
                return On;
            }
            if (i.Now < _nextAt || !Chance(in i))
            {
                _seen = false;
                return false;
            }
            if (!_seen)
            {
                _seen = true;
                _since = i.Now;
                if (i.Dice >= PilotSkill.TrapChance.At(i.Skill))
                {
                    _nextAt = i.Now + SkipPause;
                    return false;
                }
            }
            if (i.Now - _since < PilotSkill.TrapReaction.At(i.Skill))
            {
                return false;
            }
            On = true;
            _seen = false;
            _until = i.Now + MaxSeconds;
            return true;
        }
    }
}

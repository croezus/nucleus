using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// V54: does the target shed speed? In 195559 the player closed the throttle in a hard turn; the bot matched the speed he had, not the one he
    /// was about to have, and stayed at full power for 3 s more.
    /// </summary>
    public struct BrakeWatch
    {
        /// <summary>A hard turn at full power costs a few m/s every second: only more than this counts, m/s².</summary>
        public const float Normal = 5f;
        private const float Smooth = 0.4f;

        /// <summary>He hangs or falls on for a while after the speed is gone, s.</summary>
        private const float After = 2f;

        /// <summary>Speed shed in one go that is a brake and not a climb or a turn, m/s.</summary>
        private const float Shed = 20f;

        private float _speed, _at, _brakedAt, _from;
        private bool _known;

        /// <summary>His smoothed speed change, m/s².</summary>
        public float Rate;

        public void Step(float hisSpeed, float now)
        {
            float dt = now - _at;
            if (_known && dt == 0f)
            {
                return;
            }
            if (_known && dt > 0f && dt < 0.5f)
            {
                Rate += ((hisSpeed - _speed) / dt - Rate) * Math.Min(1f, dt / Smooth);
            }
            else
            {
                Rate = 0f;
            }
            _from = _known && Braking ? _from : hisSpeed;
            _brakedAt = _from - hisSpeed > Shed ? now : _known ? _brakedAt : float.NegativeInfinity;
            _speed = hisSpeed;
            _at = now;
            _known = true;
        }

        public bool Braking => Rate < -Normal;

        /// <summary>V58: he shed much speed just now.</summary>
        public bool Lately(float now) => _known && now - _brakedAt < After;

        /// <summary>Speed he loses in the time this pilot looks ahead (<see cref="PilotSkill.BrakeAhead"/>), m/s; 0 = not braking.</summary>
        public float Loss(float skill) => Braking ? Math.Min(60f, -Rate * PilotSkill.BrakeAhead.At(skill)) : 0f;
    }
}

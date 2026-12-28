using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// V60: when a bot leaves an aircraft in the air: the engines are dead, or it tumbles and does not come out of it. Lost parts alone say nothing:
    /// vanilla ejects at 12 % of them, also from an aircraft that still flies. Plain state of one bot, fed every FixedUpdate.
    /// </summary>
    public struct EjectWatch
    {
        /// <summary>Tumbling: past this AoA, deg, or turning faster than this about any axis, rad/s (a hard roll reaches it for a second or two).</summary>
        public const float TumbleAlpha = 45f, TumbleRate = 2.5f;
        /// <summary>Below these for <see cref="CalmSeconds"/> the aircraft obeys again.</summary>
        public const float CalmAlpha = 30f, CalmRate = 1.5f, CalmSeconds = 1f;
        /// <summary>How long it may take to come out: damaged, whole, and with the ground near, s.</summary>
        public const float DamagedSeconds = 6f, WholeSeconds = 12f, LowSeconds = 3f;
        /// <summary>The ground is near when it is this many seconds away at the present sink rate.</summary>
        public const float LowTimeToGround = 10f;
        /// <summary>Slower than this the AoA means nothing (a jet that hovers), m/s.</summary>
        public const float MinSpeed = 25f;

        private float _since, _calm, _at;
        private bool _tumbling;

        /// <summary>One frame. <paramref name="excused"/>: on purpose (V59) or with the gear down.</summary>
        public void Step(float now, float alpha, float rate, float speed, bool excused)
        {
            bool gap = now - _at > 1f || now < _at;
            _at = now;
            alpha = speed < MinSpeed ? 0f : Math.Abs(alpha);
            if (excused || gap)
            {
                _tumbling = false;
            }
            if (excused)
            {
                return;
            }
            if (!_tumbling)
            {
                if (alpha > TumbleAlpha || rate > TumbleRate)
                {
                    _tumbling = true;
                    _since = now;
                    _calm = now;
                }
                return;
            }
            if (alpha > CalmAlpha || rate > CalmRate)
            {
                _calm = now;
            }
            _tumbling = now - _calm < CalmSeconds;
        }

        /// <summary>Is the aircraft lost? <paramref name="sink"/> = speed down, m/s.</summary>
        public bool Lost(float now, bool damaged, float height, float sink)
        {
            if (!_tumbling || now - _at > 1f)
            {
                return false;
            }
            bool low = sink > 1f && height / sink < LowTimeToGround;
            return now - _since >= (!damaged ? WholeSeconds : low ? LowSeconds : DamagedSeconds);
        }
    }
}

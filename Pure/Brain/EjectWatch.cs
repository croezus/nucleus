using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// V60: when a bot leaves an aircraft in the air: it is lost (no engine left, or damaged and out of control) and the ground is near. Lost
    /// parts, dead engines or a rocking wing alone say nothing. Plain state of one bot, fed every FixedUpdate.
    /// </summary>
    public struct EjectWatch
    {
        /// <summary>Out of control: past this AoA, deg, or turning on in one direction faster than this, rad/s. Rocking left and right cancels out.</summary>
        public const float TumbleAlpha = 45f, SpinRate = 2f;
        /// <summary>The turn rate is smoothed over this time, s.</summary>
        public const float SpinSeconds = 2f;
        /// <summary>Below these for <see cref="CalmSeconds"/> the aircraft obeys again.</summary>
        public const float CalmAlpha = 30f, CalmRate = 1.5f, CalmSeconds = 1f;
        /// <summary>Out of control this long, s.</summary>
        public const float LostSeconds = 3f;
        /// <summary>The ground is near: this height, m, or for an aircraft out of control this many seconds of fall (the ejection takes 1–3 s).</summary>
        public const float LowHeight = 100f, LowSeconds = 2f;
        /// <summary>Not in level flight, m/s down.</summary>
        public const float MinSink = 1f;
        /// <summary>Slower than this the AoA means nothing (a jet that hovers), m/s.</summary>
        public const float MinSpeed = 25f;

        private float _since, _calm, _at;
        private float _x, _y, _z;
        private bool _tumbling, _excused;

        /// <summary>Cheap test before anything is read from the aircraft. <paramref name="sink"/> = speed down, m/s.</summary>
        public static bool GroundNear(float height, float sink) => sink > MinSink && (height < LowHeight || height < sink * LowSeconds);

        /// <summary>One frame; x, y, z = turn rates about the axes of the aircraft, rad/s. <paramref name="excused"/>: on purpose (V59) or with the gear down.</summary>
        public void Step(float now, float alpha, float x, float y, float z, float speed, bool excused)
        {
            float dt = now - _at;
            _at = now;
            _excused = excused;
            if (excused || dt > 1f || dt < 0f)
            {
                _tumbling = false;
                _x = _y = _z = 0f;
                return;
            }
            float k = dt / (SpinSeconds + dt);
            _x += (x - _x) * k;
            _y += (y - _y) * k;
            _z += (z - _z) * k;
            float rate = (float)Math.Sqrt(_x * _x + _y * _y + _z * _z);
            alpha = speed < MinSpeed ? 0f : Math.Abs(alpha);
            if (!_tumbling)
            {
                if (alpha > TumbleAlpha || rate > SpinRate)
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

        /// <summary>Out of control for <see cref="LostSeconds"/>, at any height.</summary>
        public bool OutOfControl(float now) => !_excused && now - _at <= 1f && _tumbling && now - _since >= LostSeconds;

        /// <summary>
        /// Does the pilot leave now? <paramref name="attackDive"/>: on the way down to drop its bombs, it goes on as long as the aircraft obeys.
        /// </summary>
        public bool Leave(float now, bool enginesDead, bool damaged, float height, float sink, bool attackDive)
        {
            if (_excused || now - _at > 1f || !GroundNear(height, sink))
            {
                return false;
            }
            if (_tumbling && now - _since >= LostSeconds)
            {
                return damaged || enginesDead;
            }
            return enginesDead && !attackDive && height < LowHeight;
        }
    }
}

namespace Nucleus.Pure.Compat
{
    /// <summary>
    /// CE1: keeps the pace of a fight up while the launch doctrine of CNO-EVIL refuses the shot (track too poor, no illumination). After
    /// <see cref="TryIrAfter"/> the bot also looks for an IR shot, after <see cref="GiveUpAfter"/> it prefers other targets for a while. Pure.
    /// </summary>
    public struct DoctrineHold
    {
        public const float TryIrAfter = 6f;
        public const float GiveUpAfter = 20f;
        public const float AvoidSeconds = 30f;

        /// <summary>From <see cref="TryIrAfter"/> on, every third second still asks for the radar missile: the track may be good by now.</summary>
        private const float Cycle = 3f;
        private const float RadarPart = 1f;

        /// <summary>A refusal older than this no longer counts: the shot was not possible for other reasons since.</summary>
        private const float ForgetAfter = 6f;

        private uint _target;
        private float _since;
        private float _last;
        private uint _avoid;
        private float _avoidUntil;

        /// <summary>Seconds the shot at <paramref name="target"/> has been refused, 0 = not refused.</summary>
        public float Held(uint target, float now) => target != 0 && target == _target && now - _last <= ForgetAfter ? now - _since : 0f;

        public void Refused(uint target, float now)
        {
            if (target != _target || now - _last > ForgetAfter)
            {
                _target = target;
                _since = now;
            }
            _last = now;
            if (now - _since >= GiveUpAfter && !Avoids(target, now))
            {
                _avoid = target;
                _avoidUntil = now + AvoidSeconds;
                _since = now;
            }
        }

        /// <summary>A shot went out.</summary>
        public void Fired()
        {
            _target = 0;
            _avoid = 0;
        }

        public bool SkipRadar(uint target, float now)
        {
            float held = Held(target, now);
            return held >= TryIrAfter && (held - TryIrAfter) % Cycle < Cycle - RadarPart;
        }

        public bool Avoids(uint target, float now) => target != 0 && target == _avoid && now < _avoidUntil;
    }
}

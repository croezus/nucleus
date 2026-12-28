namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// V38: behind a turning target the gun stays behind the lead point: the pull is proportional to the error and settles short of a full stick
    /// (20261226_173459 t 108-129: 9-17 deg for 20 s at 5-6 G). After <see cref="After"/> seconds of that the nose is flown with the point
    /// (<see cref="BfmStickInput.Follow"/>, V58), which adds pull until the error is gone.
    /// </summary>
    public struct GunLag
    {
        /// <summary>The error that counts as lag, deg; the follow stick itself ends at <see cref="BfmStick.FollowDeg"/>.</summary>
        public const float EnterDeg = 5f;
        /// <summary>The fine gun stick has it again, deg.</summary>
        public const float ExitDeg = 2f;
        public const float After = 1f;

        private float _since;
        private bool _lags;

        public bool On;

        /// <summary>One frame of a gun attack; <paramref name="behind"/> = behind his 3/9 line, not in the upright turn near the ground (V42).</summary>
        public bool Step(bool behind, float aimOff, float now)
        {
            if (!behind || aimOff < (On ? ExitDeg : EnterDeg))
            {
                On = _lags = false;
                return false;
            }
            if (!_lags)
            {
                _lags = true;
                _since = now;
            }
            On = On || now - _since >= After;
            return On;
        }
    }
}

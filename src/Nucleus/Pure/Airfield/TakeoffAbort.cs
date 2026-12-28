namespace Nucleus.Pure.Airfield
{
    /// <summary>
    /// A takeoff that has failed (MT1): the plane is on the ground, off the runway, too slow to fly and no longer accelerating. Vanilla keeps
    /// full throttle and full aft stick for as long as it rolls. One instance per takeoff.
    /// </summary>
    public sealed class TakeoffAbort
    {
        public const double WindowSeconds = 15.0;
        public const float MinGain = 3f;
        /// <summary>Share of the takeoff speed above which vanilla itself starts to lift the nose.</summary>
        public const float SpeedShare = 0.7f;

        private double _since = double.NaN;
        private float _startSpeed;

        /// <summary>Stays true once the takeoff is given up.</summary>
        public bool Aborted { get; private set; }

        /// <summary>Returns true in the one call that gives the takeoff up.</summary>
        public bool Update(double now, bool onGround, bool onRunway, float speed, float takeoffSpeed)
        {
            if (Aborted)
            {
                return false;
            }
            if (!onGround || onRunway || speed >= SpeedShare * takeoffSpeed)
            {
                _since = double.NaN;
                return false;
            }
            if (double.IsNaN(_since))
            {
                _since = now;
                _startSpeed = speed;
                return false;
            }
            if (now - _since < WindowSeconds)
            {
                return false;
            }
            if (speed - _startSpeed < MinGain)
            {
                Aborted = true;
                return true;
            }
            _since = now;
            _startSpeed = speed;
            return false;
        }
    }
}

namespace Nucleus.Pure.Airfield
{
    /// <summary>
    /// An aborted landing that has lasted long enough (GA1). Vanilla flies straight on at 200 m until the speed is above the corner speed,
    /// so an aircraft that cannot reach it leaves the map. One instance per landing.
    /// </summary>
    public sealed class GoAround
    {
        /// <summary>Time to climb away and speed up, for an aircraft that flies safely.</summary>
        public const double NormalSeconds = 20.0;
        /// <summary>After this even an aircraft below its takeoff speed turns back.</summary>
        public const double LongestSeconds = 60.0;
        public const float MinHeight = 30f;

        private double _since = double.NaN;

        /// <summary>Returns true when the aircraft has to leave the aborted landing and try again.</summary>
        public bool Update(double now, bool aborting, float radarAlt, float speed, float takeoffSpeed)
        {
            if (!aborting)
            {
                _since = double.NaN;
                return false;
            }
            if (double.IsNaN(_since))
            {
                _since = now;
                return false;
            }
            double elapsed = now - _since;
            return radarAlt > MinHeight
                && (elapsed >= LongestSeconds || (elapsed >= NormalSeconds && speed >= takeoffSpeed));
        }
    }
}

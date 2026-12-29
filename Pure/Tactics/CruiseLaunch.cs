using System;

namespace Nucleus.Pure.Tactics
{
    /// <summary>
    /// ST2: launch phase of a cruise missile. The missile sinks 70-110 m before it flies on its own, more when the carrier sinks too. A bomber
    /// just after take-off, low and slow, dropped them into the ground (41 of 114 below 300 m and 180 m/s; none from above 200 m
    /// in level flight or a climb). The bot climbs for a short time, fires the volley and goes back down.
    /// </summary>
    public struct CruiseLaunch
    {
        /// <summary>Height above the ground to climb to; more, up to <see cref="MaxClimbMeters"/>, by the rise of the ground ahead.</summary>
        public const float ClimbMeters = 250f;
        public const float MaxClimbMeters = 300f;
        public const float ReleaseMeters = 200f;
        /// <summary>Least height over the highest ground that the missile passes while it sinks (<see cref="LookAheadMeters"/>).</summary>
        public const float ClearMeters = 150f;
        public const float LookAheadMeters = 1500f;
        public const float MaxSinkRate = 3f;
        /// <summary>At this speed the wings of the missile carry it: no climb needed.</summary>
        public const float FastEnough = 180f;
        /// <summary>The nose has to be this close to the target before the climb begins, so that the turn is flown low.</summary>
        public const float ClimbInsideDeg = 45f;

        /// <summary>The phase ends when nobody asked for a launch for this long.</summary>
        private const float KeepSeconds = 4f;
        private const float GiveUpSeconds = 40f;
        private const float RestSeconds = 30f;

        private bool _started;
        private float _askedAt;
        private float _since;
        private float _restUntil;
        private float _hold;

        /// <summary>
        /// Called on every step on which the bot would fire. True = release now, false = still climbing or too low.
        /// <paramref name="agl"/> above the ground below, <paramref name="aglAhead"/> above the highest ground ahead,
        /// <paramref name="climbRate"/> in m/s, up positive.
        /// </summary>
        public bool Ready(float now, float agl, float aglAhead, float climbRate, float speed, float offNoseDeg)
        {
            bool active = Active(now);
            // Once the climb has begun it is finished: a carrier reaching 180 m/s on the way does not drop the missile in a hurry.
            if (!active && (agl >= MaxClimbMeters || speed >= FastEnough))
            {
                return true;
            }
            if (agl >= ReleaseMeters && aglAhead >= ClearMeters && climbRate >= -MaxSinkRate)
            {
                if (active)
                {
                    _askedAt = now;
                    _since = now; // between two missiles of a volley the height is kept
                }
                else
                {
                    Begin(now, agl, aglAhead);
                }
                return true;
            }
            if (now < _restUntil || offNoseDeg > ClimbInsideDeg)
            {
                return false;
            }
            if (!active)
            {
                Begin(now, agl, aglAhead);
            }
            else if (now - _since > GiveUpSeconds)
            {
                _started = false; // the height cannot be reached here: back down, another try later
                _restUntil = now + RestSeconds;
                return false;
            }
            _askedAt = now;
            _hold = HoldFor(agl, aglAhead);
            return false;
        }

        /// <summary>Height above the ground to fly now, or 0 when no launch phase runs.</summary>
        public float Hold(float now) => Active(now) ? _hold : 0f;

        private bool Active(float now) => _started && now >= _askedAt && now - _askedAt <= KeepSeconds;

        private void Begin(float now, float agl, float aglAhead)
        {
            _started = true;
            _askedAt = now;
            _since = now;
            _hold = HoldFor(agl, aglAhead);
        }

        private static float HoldFor(float agl, float aglAhead)
        {
            float rise = Math.Max(0f, agl - aglAhead);
            return Math.Min(MaxClimbMeters, ClimbMeters + rise);
        }
    }
}

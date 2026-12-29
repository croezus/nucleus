using System;

namespace Nucleus.Pure.Airfield
{
    /// <summary>Why an approach is not stable. The numbers are written to no save or trace, only the names.</summary>
    public enum UnstableApproach
    {
        None,
        Lateral,
        Track,
        Sink,
        Roll,
    }

    /// <summary>
    /// LA1: whether a plane on final has to go around. Vanilla starts the final approach as soon as the nose points at the runway and never
    /// looks at the approach again, so an aircraft that swings across the centreline or dives is flown into the ground.
    /// One instance per aircraft: it counts the go-arounds of the whole flight.
    /// </summary>
    public sealed class ApproachGate
    {
        /// <summary>The window before the touchdown point, s: later the engines are too slow to save the aircraft.</summary>
        public const float WindowStart = 10f;
        public const float WindowEnd = 6f;
        public const double HoldSeconds = 1.0;
        public const int MaxGoArounds = 2;
        public const float MaxLateral = 40f;
        public const float MaxTrackDeg = 8f;
        public const float MaxRollDeg = 25f;
        public const float MaxSink = 9f;
        /// <summary>Sink per m/s of ground speed, 1.5 times the vanilla glideslope (0.06): a fast aircraft on the slope sinks faster.</summary>
        public const float MaxSinkShare = 0.09f;
        public const float MinHeight = 25f;
        /// <summary>Height in seconds of the present sink: below it the go-around itself would hit the ground.</summary>
        public const float MinSecondsAboveGround = 3f;

        private double _since = double.NaN;

        public int GoArounds { get; private set; }

        /// <summary>Forgets the running clock (another landing mode or a new approach); the go-arounds stay counted.</summary>
        public void Restart()
        {
            _since = double.NaN;
        }

        /// <summary>
        /// Called every physics step on final. <paramref name="secondsToTouch"/> = to the touchdown point, <paramref name="lateral"/> = metres
        /// from the centreline, <paramref name="trackError"/> = degrees between ground track and runway, <paramref name="sink"/> = m/s down.
        /// Returns the reason once when the aircraft has to go around.
        /// </summary>
        public UnstableApproach Update(double now, float secondsToTouch, float height, float groundSpeed, float lateral, float trackError,
            float sink, float roll)
        {
            UnstableApproach reason = Judge(groundSpeed, lateral, trackError, sink, roll);
            if (reason == UnstableApproach.None || secondsToTouch > WindowStart || secondsToTouch < WindowEnd)
            {
                _since = double.NaN;
                return UnstableApproach.None;
            }
            if (double.IsNaN(_since))
            {
                _since = now;
            }
            if (now - _since < HoldSeconds || GoArounds >= MaxGoArounds || height < MinHeight || height < sink * MinSecondsAboveGround)
            {
                return UnstableApproach.None;
            }
            _since = double.NaN;
            GoArounds++;
            return reason;
        }

        private static UnstableApproach Judge(float groundSpeed, float lateral, float trackError, float sink, float roll)
        {
            if (Math.Abs(lateral) > MaxLateral)
            {
                return UnstableApproach.Lateral;
            }
            if (sink > Math.Max(MaxSink, MaxSinkShare * groundSpeed))
            {
                return UnstableApproach.Sink;
            }
            if (Math.Abs(roll) > MaxRollDeg)
            {
                return UnstableApproach.Roll;
            }
            return Math.Abs(trackError) > MaxTrackDeg ? UnstableApproach.Track : UnstableApproach.None;
        }
    }
}

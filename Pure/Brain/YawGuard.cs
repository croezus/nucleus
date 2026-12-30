using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// YW1: rudder stick of a swing-wing aircraft whose rudders are folded (Alkyon AB-4 above about Mach 0.88). Only the slow split drag
    /// surfaces at the wing tips yaw it then. The autopilot asks for a yaw rate towards its aim point on top of the fly-by-wire's own
    /// weathervaning, both without a lead, which drives the surfaces from stop to stop: ±20–25° of sideslip every 3.5 s in level flight
    /// (tracker #168). The guard drops that command and only adds yaw damping; when the slip grows all the same it holds the wings a
    /// little forward, which brings the rudders out. Signs are the game's: yaw rate and stick + = nose right, slip + = path right of the nose.
    /// </summary>
    public static class YawGuard
    {
        /// <summary>Wing sweep axis above which the game folds and locks the rudders (Alkyon: <c>axisRemapLower</c>).</summary>
        public const float FoldAxis = 0.95f;
        /// <summary>Sweep axis with the rudders out: just below the fold, about 3° of sweep.</summary>
        public const float RudderAxis = 0.94f;
        /// <summary>Damping against weathervaning, s: more than the surfaces need for their way (30° at 45°/s).</summary>
        public const float LeadSeconds = 1.2f;
        public const float SlipOut = 10f;
        public const float SlipCalm = 3f;
        /// <summary>The rudders take 3.5 s to come out, so they stay out for longer than one swing.</summary>
        public const float CalmSeconds = 10f;
        /// <summary>Dynamic pressure, Pa: above it extended rudders may break off in a slip.</summary>
        public const float MaxPressure = 40000f;
        public const float DropPressure = 45000f;

        /// <summary>The yaw stick before the fly-by-wire, which makes of it <c>tightness · remap · (stick − rate) + weathervane · slip°</c>.</summary>
        /// <param name="raw">What the autopilot asked for: dropped, see the class.</param>
        /// <param name="yawRate">Local angular velocity around y, rad/s.</param>
        /// <param name="remap">1 / max(dynamic pressure over that at corner speed, 1): the fly-by-wire damps less at high speed.</param>
        public static float Stick(float raw, float yawRate, float remap, float tightness, float weathervane)
        {
            float damping = tightness * remap;
            if (!(damping > 0.01f))
            {
                return 0f;
            }
            float extra = LeadSeconds * weathervane * 57.29578f / damping - 1f; // the fly-by-wire already damps with 1
            return extra <= 0f ? 0f : Math.Max(-1f, Math.Min(1f, -extra * yawRate));
        }

        public static float Axis(float axis, bool ruddersOut) => ruddersOut ? Math.Min(axis, RudderAxis) : axis;
    }

    /// <summary>YW1: whether the rudders are held out against a slip.</summary>
    public struct RudderLatch
    {
        public bool Out;
        public float Calm;

        public void Step(float slipDeg, float pressure, float dt)
        {
            float slip = Math.Abs(slipDeg);
            if (!Out)
            {
                Out = slip > YawGuard.SlipOut && pressure <= YawGuard.MaxPressure;
                Calm = 0f;
                return;
            }
            Calm = slip < YawGuard.SlipCalm ? Calm + dt : 0f;
            Out = Calm < YawGuard.CalmSeconds && pressure <= YawGuard.DropPressure;
        }
    }

    /// <summary>YW1: sideslip over one part of a flight with the wings swept, for the trace.</summary>
    public struct YawSlipMeter
    {
        public const float BigSlip = 8f;
        public const float SwingSlip = 3f;

        public float Seconds;
        public float MaxSlip;
        public float BigSeconds;
        public float RudderSeconds;
        public int Swings;
        private int _side;

        /// <summary>A swing = the slip passes 3° on the other side.</summary>
        public void Step(float slipDeg, bool ruddersOut, float dt)
        {
            float a = Math.Abs(slipDeg);
            Seconds += dt;
            MaxSlip = Math.Max(MaxSlip, a);
            BigSeconds += a > BigSlip ? dt : 0f;
            RudderSeconds += ruddersOut ? dt : 0f;
            if (a > SwingSlip)
            {
                int side = slipDeg > 0f ? 1 : -1;
                Swings += _side != 0 && side != _side ? 1 : 0;
                _side = side;
            }
        }
    }
}

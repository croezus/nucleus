using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>Per-bot persistent state of <see cref="ThrottleController"/> (integral trim).</summary>
    public struct ThrottleState
    {
        public float AutoThrottle;

        public void Reset()
        {
            AutoThrottle = 0f;
        }
    }

    /// <summary>Inputs to one step of <see cref="ThrottleController"/>.</summary>
    public struct ThrottleInput
    {
        public float Speed;
        /// <summary>Smoothed airspeed rate ds/dt, m/s².</summary>
        public float VtDot;
        /// <summary>Desired airspeed, m/s; ≤ 0 means use <see cref="FixedThrottle"/> directly.</summary>
        public float SpeedTarget;
        /// <summary>Fixed throttle 0..1 when <see cref="SpeedTarget"/> ≤ 0.</summary>
        public float FixedThrottle;
        /// <summary>Current pitch stick (-1..1): pulling G adds thrust feedforward to counter induced drag.</summary>
        public float PitchStick;
        /// <summary>True when the manoeuvre explicitly wants the airbrake (overshoot bait, hard decel).</summary>
        public bool WantAirbrake;
        /// <summary>True when the aircraft has an <c>Airbrake</c> component (opens at throttle == 0 in NO).</summary>
        public bool HasAirbrake;
        public float Dt;
    }

    /// <summary>
    /// Falcon 4 / FreeFalcon <c>MachHold</c> (<c>digi/mnvers.cpp:429-655</c>), adapted to Nuclear Option's engine and
    /// <c>Airbrake</c> physics.
    /// <para>
    /// In Nuclear Option, <c>Airbrake</c> deploys automatically whenever <c>controls.throttle == 0f</c>. This controller
    /// distinguishes normal idle without airbrake (<see cref="IdleNoBrake"/> = 0.02) from intentional idle + airbrake (0.0),
    /// anticipates high-G speed bleed via <c>vtDot</c>, and adds pitch-stick thrust feedforward.
    /// </para>
    /// </summary>
    public static class ThrottleController
    {
        /// <summary>Lowest throttle that keeps Nuclear Option's automatic airbrake closed.</summary>
        public const float IdleNoBrake = 0.02f;

        /// <summary>Overspeed threshold (m/s) that deploys the airbrake to reach corner speed / tight radius promptly.</summary>
        public const float AirbrakeErrorMs = -30f;

        /// <summary>Overspeed threshold (m/s) that cuts to idle without airbrake (Falcon: -50 kt ≈ -25 m/s).</summary>
        public const float IdleErrorMs = -18f;

        /// <summary>Underspeed threshold (m/s) that commands full afterburner (Falcon combat: +100 kt, tightened for NO jets).</summary>
        public const float BurnerErrorMs = 35f;

        private const float PropGain = 0.016f;
        private const float BaseThrottle = 0.62f;
        private const float IntGain = 0.008f;
        private const float VtDotClip = 25f;
        private const float PitchFeedforward = 0.12f;

        /// <summary>
        /// Computes throttle in [0, 1]. Credit: FreeFalcon <c>DigitalBrain::MachHold</c>.
        /// </summary>
        public static float Step(in ThrottleInput inp, ref ThrottleState state)
        {
            if (inp.WantAirbrake)
            {
                state.AutoThrottle = 0f;
                return 0f;
            }

            if (inp.SpeedTarget <= 0f)
            {
                float fixedThr = Clamp01(inp.FixedThrottle);
                if (fixedThr <= 0f && inp.HasAirbrake)
                {
                    return 0f;
                }
                return fixedThr;
            }

            float eProp = inp.SpeedTarget - inp.Speed;
            // Deceleration anticipation (Falcon mnvers.cpp:483): spool up early near/below target speed,
            // but fade out when overspeed so the aircraft actually sheds excess energy down to corner speed.
            float decelWeight = Clamp01((eProp + 20f) / 15f);
            float decelBoost = Math.Min(2f * inp.VtDot, 0f) * decelWeight;
            float effectiveErr = eProp - decelBoost;

            if (effectiveErr <= AirbrakeErrorMs)
            {
                state.AutoThrottle = Math.Min(state.AutoThrottle, 0f);
                // Don't pop automatic airbrake during a hard G pull (induced drag already sheds speed rapidly).
                if (Math.Abs(inp.PitchStick) > 0.45f && inp.HasAirbrake)
                {
                    return IdleNoBrake;
                }
                return 0f; // Idle + airbrake
            }

            if (effectiveErr <= IdleErrorMs)
            {
                state.AutoThrottle = Math.Min(state.AutoThrottle, 0f);
                return inp.HasAirbrake ? IdleNoBrake : 0f; // Idle without popping airbrake
            }

            float thr;
            if (effectiveErr >= BurnerErrorMs)
            {
                thr = 1f;
                state.AutoThrottle = Math.Max(state.AutoThrottle, 0f);
            }
            else
            {
                float vtClip = Clamp(inp.VtDot, -VtDotClip, VtDotClip);
                float dt = inp.Dt > 0f && inp.Dt < 0.5f ? inp.Dt : 0.02f;
                state.AutoThrottle += (eProp - vtClip * 1.2f) * IntGain * dt;
                // Anti-windup: don't fight the sign of the current speed error (Falcon g_bFuelLimitBecauseVtDot).
                if (eProp > 0f && state.AutoThrottle < 0f)
                {
                    state.AutoThrottle = 0f;
                }
                else if (eProp < 0f && state.AutoThrottle > 0f)
                {
                    state.AutoThrottle = 0f;
                }
                state.AutoThrottle = Clamp(state.AutoThrottle, -0.4f, 0.4f);
                thr = BaseThrottle + effectiveErr * PropGain + state.AutoThrottle;
            }

            // Pitch-stick feedforward (Falcon mnvers.cpp:653): pulling G immediately adds thrust when near/below target speed.
            if (eProp > -15f)
            {
                thr += Math.Abs(inp.PitchStick) * PitchFeedforward;
            }

            float floor = inp.HasAirbrake ? IdleNoBrake : 0f;
            return Clamp(thr, floor, 1f);
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}

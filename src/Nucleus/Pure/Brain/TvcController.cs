using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>Per-bot persistent state of <see cref="TvcController"/>.</summary>
    public struct TvcState
    {
        public float CustomAxis1;
        public bool Initialized;
        /// <summary>V57: s the nozzles are down in this pull, and s left of the pause after it.</summary>
        public float Down;
        public float Pause;

        public void Reset()
        {
            CustomAxis1 = 1f;
            Initialized = false;
            Down = 0f;
            Pause = 0f;
        }
    }

    /// <summary>V57: inputs to <see cref="TvcController.StepFight"/>, for both nozzle systems.</summary>
    public struct NozzleFightInput
    {
        public float SwivelLimitDeg;
        /// <summary>Above it the game turns the nozzles back itself (Vortex), m/s; 0 = no such limit.</summary>
        public float MaxSpeed;
        /// <summary>Highest speed for reverse thrust, m/s; 0 = the aircraft has none.</summary>
        public float MaxReverseSpeed;
        public float Speed;
        public float CornerSpeed;
        public float RadarAlt;
        public float MinAlt;
        public float PitchStick;
        public float AlphaDeg;
        /// <summary>The last pull to a shot, or the brake in front of an attacker (V56).</summary>
        public bool Deep;
        public bool Reverse;
        /// <summary>He wants speed (unload, extension, too slow) or the ground override flies.</summary>
        public bool WantSpeed;
        public float Skill;
        public float Dt;
    }

    /// <summary>Inputs to one step of <see cref="TvcController"/> for <c>DuctedThrustSystem</c> aircraft.</summary>
    public struct TvcInput
    {
        public bool HasDuctedThrust;
        /// <summary>Maximum nozzle swivel angle in degrees (typically 90–120°).</summary>
        public float SwivelLimitDeg;
        /// <summary>Maximum airspeed at which reverse-thrust braking is effective/safe, m/s.</summary>
        public float MaxReverseSpeed;
        public float Speed;
        public float CornerSpeed;
        public float RadarAlt;
        public float MinAlt;
        /// <summary>Current pitch stick in game sign (-1 = full pull up).</summary>
        public float PitchStick;
        /// <summary>Angle to target off the nose, deg.</summary>
        public float AtaDeg;
        public float Skill;
        public bool Unload;
        /// <summary>True when forcing an overshoot / hard braking (e.g. Overshoot defence, high-closure SlowScissors).</summary>
        public bool WantReverse;
        /// <summary>True when in a low-speed radius fight (OneCircle, SlowScissors, defensive break, close snapshot).</summary>
        public bool WantVectorAssist;
        public float Dt;
    }

        /// <summary>Inputs for EW-25 Medusa slow-loiter TVC control on high-altitude AWACS orbit (0.22.6 / 0.22.9 IAS fix).</summary>
    public struct AwacsLoiterInput
    {
        public float Speed;
        public float TargetSpeed;
        public float VelY;
        public float Altitude;
        public float MinAltitude;
        public float SwivelLimitDeg;
        /// <summary>Local air density in kg/m^3 (sea level 1.225). Values &lt;= 0.05 default to sea level.</summary>
        public float AirDensity;
        /// <summary>The capacitor needs charge: full engine power (generator RPM) while the airspeed allows it.</summary>
        public bool WantCharge;
        public float Dt;
    }

    /// <summary>
    /// Low-speed Thrust Vectoring controller for Nuclear Option's <c>DuctedThrustSystem</c> aircraft (VT-7 Vagrant, EW-25 Medusa) and, in a
    /// dogfight, the <c>SwivelDuctSystem</c> of the FS-20 Vortex (<see cref="StepFight"/>).
    /// <para>
    /// In IL 0.34.6, <c>DuctedThrustSystem.ChooseOperatingMode()</c> returns immediately for non-player aircraft, leaving vanilla bots
    /// locked at <c>customAxis1 = 1</c> (0° forward). <c>Swivel()</c> directly reads <c>angleTarget = (1 - customAxis1) * swivelLimit</c>.
    /// </para>
    /// </summary>
    public static class TvcController
    {
        /// <summary>Maximum downward VIFFing angle for low-speed turn assist, degrees.</summary>
        public const float MaxAssistAngleDeg = 50f;

        /// <summary>Speed fraction of corner below which pitch-assist TVC engages.</summary>
        public const float AssistSpeedFrac = 0.80f;

        /// <summary>Full power for the generator fades out between these indicated airspeeds, m/s.</summary>
        public const float ChargeFadeIas = 155f;
        public const float ChargeMaxIas = 170f;

        /// <summary>Maximum slew rate of customAxis1 per second (matches ~60°/s nozzle swivel).</summary>
        private const float SlewPerSec = 1.8f;

        /// <summary>
        /// V24: nozzles down turn the thrust away from the flight path; with the nose 45° above it nothing pushes forward any more, and a KR-67
        /// went from 119 to 26 m/s at full power (140524 t 57–65). In a dogfight only for the last pull to a shot, with speed and a flying wing.
        /// </summary>
        public static bool AssistInDogfight(bool killPull, float speed, float corner, float alphaDeg) =>
            killPull && speed > 0.7f * corner && alphaDeg < 25f;

        /// <summary>V57: nozzle angle of a slow hard turn and of the last pull to a shot, deg; the player's Vagrant gets up to half its travel from the game.</summary>
        public const float FightDeg = 30f, FightDeepDeg = 45f;
        private const float FightSeconds = 2.5f, FightPause = 3f, FightAlpha = 25f, FightSlow = 0.5f, FightFast = 0.9f;

        /// <summary>
        /// V57: nozzles a little down with the stick in a slow turn, for lift, short enough not to lose the speed (V24). Returns
        /// <c>customAxis1</c>, 1 = forward.
        /// </summary>
        public static float StepFight(in NozzleFightInput inp, ref TvcState state)
        {
            if (!state.Initialized)
            {
                state.CustomAxis1 = 1f;
                state.Initialized = true;
            }
            if (inp.SwivelLimitDeg <= 1f)
            {
                return state.CustomAxis1 = 1f;
            }
            float dt = inp.Dt > 0f && inp.Dt < 0.5f ? inp.Dt : 0.02f;
            float pull = Clamp01((-inp.PitchStick - 0.35f) / 0.65f);
            bool may = !inp.WantSpeed && inp.AlphaDeg < FightAlpha && inp.Speed > FightSlow * inp.CornerSpeed
                && (inp.MaxSpeed <= 0f || inp.Speed < inp.MaxSpeed);
            float angle = 0f;
            state.Pause = Math.Max(0f, state.Pause - dt);
            if (may && inp.Reverse && inp.Speed < inp.MaxReverseSpeed && inp.RadarAlt > inp.MinAlt + 120f)
            {
                angle = inp.SwivelLimitDeg;
            }
            else if (may && state.Pause <= 0f && pull > 0f && inp.Speed < FightFast * inp.CornerSpeed)
            {
                angle = (inp.Deep ? FightDeepDeg : FightDeg) * pull * Clamp(0.4f + 0.35f * inp.Skill, 0.4f, 1f);
            }
            state.Down = angle > 0f ? state.Down + dt : 0f;
            if (state.Down >= FightSeconds)
            {
                state.Down = 0f;
                state.Pause = FightPause;
            }
            float target = Clamp01(1f - angle / inp.SwivelLimitDeg);
            float step = SlewPerSec * dt;
            state.CustomAxis1 = Clamp01(state.CustomAxis1 + Clamp(target - state.CustomAxis1, -step, step));
            return state.CustomAxis1;
        }

        /// <summary>Computes <c>controls.customAxis1</c> in [0, 1] (1 = 0° forward thrust, 0 = full swivelLimit).</summary>
        public static float Step(in TvcInput inp, ref TvcState state)
        {
            if (!state.Initialized)
            {
                state.CustomAxis1 = 1f;
                state.Initialized = true;
            }
            if (!inp.HasDuctedThrust || inp.SwivelLimitDeg <= 1f)
            {
                state.CustomAxis1 = 1f;
                return 1f;
            }

            float targetAxis = 1f; // 0° forward by default

            // Never vector into reverse near the ground or while unloading to accelerate.
            bool safeAlt = inp.RadarAlt > inp.MinAlt + 120f;
            if (!inp.Unload && safeAlt)
            {
                float maxRev = inp.MaxReverseSpeed > 10f ? inp.MaxReverseSpeed : 130f;
                if (inp.WantReverse && inp.Speed < maxRev && inp.Skill >= 0.4f)
                {
                    // Reverse-thrust / high-angle braking to force an overshoot.
                    targetAxis = 0f;
                }
                else if (inp.WantVectorAssist && inp.CornerSpeed > 1f)
                {
                    float speedCap = AssistSpeedFrac * inp.CornerSpeed;
                    float pull = -inp.PitchStick; // > 0 when pulling up
                    if (inp.Speed < speedCap && pull > 0.35f && inp.AtaDeg > 15f)
                    {
                        float slowFactor = Clamp01((speedCap - inp.Speed) / (0.45f * inp.CornerSpeed));
                        float pullFactor = Clamp01((pull - 0.35f) / 0.65f);
                        // Skill 0 uses gentle TVC (40%), skill 1 uses 80%, skill 2 uses 100%.
                        float skillFactor = Clamp(0.4f + 0.35f * inp.Skill, 0.4f, 1f);
                        float angleDeg = MaxAssistAngleDeg * slowFactor * pullFactor * skillFactor;
                        targetAxis = Clamp01(1f - angleDeg / inp.SwivelLimitDeg);
                    }
                }
            }

            float dt = inp.Dt > 0f && inp.Dt < 0.5f ? inp.Dt : 0.02f;
            float maxStep = SlewPerSec * dt;
            float delta = Clamp(targetAxis - state.CustomAxis1, -maxStep, maxStep);
            state.CustomAxis1 = Clamp01(state.CustomAxis1 + delta);
            return state.CustomAxis1;
        }

        /// <summary>
        /// 0.22.6 / 0.22.9: Good/Ace EW-25 Medusa slow-loiter controller using IAS-referenced speed hold and conservative
        /// downward thrust vectoring so high-altitude orbits (5–8 km, low air density) never bleed into a deep stall.
        /// </summary>
        public static void AwacsLoiterStep(
            in AwacsLoiterInput inp,
            ref TvcState state,
            out float throttleOut,
            out float customAxis1Out)
        {
            if (!state.Initialized)
            {
                state.CustomAxis1 = 1f;
                state.Initialized = true;
            }
            float limit = inp.SwivelLimitDeg > 1f ? inp.SwivelLimitDeg : 120f;
            float density = inp.AirDensity > 0.05f ? Clamp(inp.AirDensity, 0.25f, 1.5f) : 1.225f;
            float ias = inp.Speed * (float)Math.Sqrt(density / 1.225f);
            float targetIas = Clamp(inp.TargetSpeed > 10f ? inp.TargetSpeed : 105f, 95f, 145f);
            float spdErr = targetIas - ias; // > 0 means too slow, < 0 means too fast

            // Higher altitude requires higher baseline throttle to offset thinner air.
            float minThr = Clamp(0.62f + (1.225f - density) * 0.16f, 0.62f, 0.78f);
            float thr = 0.74f + spdErr * 0.015f;
            float angleDeg;

            bool stallRecover = ias < 88f || inp.VelY < -10f;
            bool sinking = inp.VelY < -5f || inp.Altitude < inp.MinAltitude - 300f;

            if (stallRecover)
            {
                // Immediate stall / steep-sink recovery: full forward thrust, zero downward nozzle tilt.
                thr = 1.0f;
                angleDeg = 0f;
            }
            else if (sinking)
            {
                // Arrest moderate sink at high altitude: boost throttle and use only gentle downward lift if IAS is safe.
                thr = Clamp(0.92f + (-inp.VelY - 5f) * 0.02f, 0.92f, 1f);
                angleDeg = ias >= 95f ? Clamp(10f + (-inp.VelY) * 1.2f, 10f, 24f) : 0f;
            }
            else
            {
                // Normal slow loiter: conservative downward vectoring (6..28 deg) only while IAS stays comfortably above stall.
                float slowFrac = Clamp01((135f - ias) / 45f);
                float sinkAssist = inp.VelY < 0f ? Clamp01(-inp.VelY / 8f) * 8f : 0f;
                angleDeg = ias >= 95f ? Clamp(8f + 16f * slowFrac + sinkAssist, 6f, 28f) : 0f;
                if (ias > targetIas + 15f)
                {
                    thr = Clamp(thr, minThr, 0.78f);
                }
                if (inp.WantCharge)
                {
                    thr = Clamp(thr, minThr, 1f);
                    thr += (1f - thr) * Clamp01((ChargeMaxIas - ias) / (ChargeMaxIas - ChargeFadeIas));
                }
            }

            throttleOut = Clamp(thr, minThr, 1f);
            float targetAxis = Clamp01(1f - angleDeg / limit);
            float dt = inp.Dt > 0f && inp.Dt < 0.5f ? inp.Dt : 0.02f;
            float maxStep = (stallRecover ? 1.8f : 0.9f) * dt;
            float delta = Clamp(targetAxis - state.CustomAxis1, -maxStep, maxStep);
            state.CustomAxis1 = Clamp01(state.CustomAxis1 + delta);
            customAxis1Out = state.CustomAxis1;
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}

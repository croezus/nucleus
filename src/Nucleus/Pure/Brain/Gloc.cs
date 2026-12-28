using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// The player's G-LOC model (IL <c>GLOC.SimulateGLOC</c>, in vanilla for the player only): blood pressure falls above ~7 g, stamina
    /// buys time below 0.55, below 0.2 the pilot is out for 3–6 s and wakes at 0.2. Bots carry the same one (GL1, tracker #132).
    /// </summary>
    public sealed class GlocModel
    {
        public const float BloodPumpRate = 0.28f;
        public const float StaminaRecoveryRate = 0.18f;
        public const float PerG = 0.04f;

        /// <summary>The player's screen starts to black out below this (IL: blackout image on below 0.6).</summary>
        public const float BlackoutLevel = 0.6f;

        /// <summary>Consciousness is lost below this, and comes back at it.</summary>
        public const float OutLevel = 0.2f;
        public const float MinOutSeconds = 3f;
        public const float MaxOutSeconds = 6f;

        public float BloodPressure = 1f;
        public float Stamina = 1f;

        /// <summary>Seconds until he wakes; 0 = conscious.</summary>
        public float OutLeft { get; private set; }

        public bool Conscious => OutLeft <= 0f;

        /// <summary>
        /// One step of the vanilla model with the pilot's g (any sign) over <paramref name="dt"/> seconds. True in the step he loses
        /// consciousness, for the middle of the vanilla range unless the caller gives a time with <see cref="Faint"/>.
        /// </summary>
        public bool Step(float g, float dt, bool canFaint = true)
        {
            if (!Conscious)
            {
                OutLeft = Math.Max(0f, OutLeft - dt);
                if (Conscious)
                {
                    BloodPressure = OutLevel;
                }
                return false;
            }
            g = Math.Abs(g);
            float rate = BloodPumpRate - g * PerG;
            if (BloodPressure < 0.55f)
            {
                rate += Stamina * 0.25f;
            }
            Stamina = Clamp01(Stamina + (StaminaRecoveryRate - g * PerG) * dt);
            BloodPressure = Clamp01(BloodPressure + rate * dt);
            if (!canFaint || BloodPressure >= OutLevel)
            {
                return false;
            }
            Faint(0.5f * (MinOutSeconds + MaxOutSeconds));
            return true;
        }

        public void Faint(float seconds) => OutLeft = seconds;

        public void Reset()
        {
            BloodPressure = 1f;
            Stamina = 1f;
            OutLeft = 0f;
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }

    /// <summary>GL1: a good pilot eases the pull while his sight narrows; a weak one pulls until he is out.</summary>
    public static class GlocGuard
    {
        /// <summary>The g he eases to: below the 7 g at which the blood pressure holds.</summary>
        public const float EasedG = 6.5f;

        /// <summary>The limit comes in over this much blood pressure above <see cref="PilotSkill.GlocEaseLevel"/>.</summary>
        public const float Fade = 0.1f;

        /// <summary>Largest pitch stick, 0…1 (the fly-by-wire turns the stick into a share of the G limit).</summary>
        public static float PitchCap(float blood, float skill, float gLimit)
        {
            if (gLimit <= EasedG)
            {
                return 1f;
            }
            float left = (blood - PilotSkill.GlocEaseLevel.At(skill)) / Fade;
            left = left < 0f ? 0f : left > 1f ? 1f : left;
            float eased = EasedG / gLimit;
            return eased + (1f - eased) * left;
        }

        public static float Stick(float pitch, float cap) => pitch > cap ? cap : pitch < -cap ? -cap : pitch;
    }
}

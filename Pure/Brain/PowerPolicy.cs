namespace Nucleus.Pure.Brain
{
    /// <summary>Inputs of one afterburner decision.</summary>
    public struct PowerInput
    {
        public BrainMode Mode;
        /// <summary>The type burns little more fuel per unit of thrust in afterburner (Alkyon-like): afterburner is fine anywhere.</summary>
        public bool EfficientAfterburner;
        /// <summary>0.22.6: true when fuel is at Joker or Bingo (conserve fuel outside urgent combat/defence).</summary>
        public bool LowFuel;
        /// <summary>0.22.6: true when kinematics urgently need AB (close BVR &lt; 22 km, slow climb/accel, or hot-six defensive break in Separate).</summary>
        public bool Urgent;
        /// <summary>Tracker #61: a real climb is under way (<see cref="PowerPolicy.Climbing"/>).</summary>
        public bool Climb;
        /// <summary>Tracker #61: too slow in transit (<see cref="PowerPolicy.SlowFactor"/> × corner speed): thrust before fuel.</summary>
        public bool Slow;
        /// <summary>Tracker #61: a stratobomber on its way home with the fuel for it (<see cref="PowerPolicy.ReturnAfterburner"/>).</summary>
        public bool StratoReturn;
    }

    /// <summary>
    /// MIL power by default, afterburner only where it pays (0.14.0 / 0.22.6): WVR/Merge/Guns/Defence get AB;
    /// BVR / MissileEngage / Threat use AB only when urgent and not low on fuel; Separate (Bingo/Winchester/Damaged/Egress/AWACS)
    /// cruises at MIL unless breaking from a hot bandit on the six. An afterburner-efficient type keeps it everywhere.
    /// Tracker #61: a climb of over 500 m pays for it too while the fuel is above Joker, and a stratobomber keeps it on the way home.
    /// </summary>
    public static class PowerPolicy
    {
        /// <summary>
        /// V34: full power at altitude, N: the core by the engine's own altitude curve (<paramref name="coreFactor"/>), the afterburner by the air
        /// density, clamped as in the game (<c>JetNozzle.Thrust</c>: 0.4…1).
        /// </summary>
        public static float FullThrustAt(float milThrust, float maxThrust, float coreFactor, float airDensity) =>
            milThrust * coreFactor + (maxThrust - milThrust) * System.Math.Max(0.4f, System.Math.Min(1f, airDensity));

        public static bool AfterburnerAllowed(in PowerInput i)
        {
            if (i.EfficientAfterburner || i.StratoReturn)
            {
                return true;
            }
            switch (i.Mode)
            {
                case BrainMode.GunsDefence:
                case BrainMode.MissileDefeat:
                case BrainMode.Merge:
                case BrainMode.Guns:
                case BrainMode.Wvr:
                case BrainMode.Stratobomb:
                    return true;
                case BrainMode.Bvr:
                case BrainMode.MissileEngage:
                case BrainMode.Threat:
                    return (i.Urgent || i.Climb) && !i.LowFuel;
                case BrainMode.Separate:
                    return i.Urgent;
                case BrainMode.Navigate:
                    return i.Slow || (i.Climb && !i.LowFuel);
                case BrainMode.Delegate:
                    return i.Climb && !i.LowFuel;
                default:
                    return false;
            }
        }

        /// <summary>Default height still to gain that starts a climb in afterburner, m: more than terrain following ever asks for.</summary>
        public const float DefaultClimbMinMeters = 500f;
        /// <summary>The climb ends this close to the wanted height (as a fraction of the starting threshold).</summary>
        public const float ClimbDoneFraction = 0.4f;
        /// <summary>Below this × corner speed a bot in transit gets the afterburner whatever its fuel.</summary>
        public const float SlowFactor = 0.6f;

        /// <summary>Whether <paramref name="heightToGain"/> (m) is a climb worth the afterburner, with hysteresis.</summary>
        public static bool Climbing(float heightToGain, bool wasClimbing, float minMeters)
        {
            return heightToGain > minMeters * (wasClimbing ? ClimbDoneFraction : 1f);
        }

        /// <summary>Closer to its base than this a returning stratobomber slows down for the landing, m.</summary>
        public const float ReturnMinDistance = 15000f;
        private const float ReturnMargin = 0.03f;

        /// <summary>
        /// Whether a stratobomber on its way home can keep the afterburner: the fuel covers the whole way at this burn plus
        /// <paramref name="reserve"/> (fraction). Switching on again needs a little more, so it does not flicker at the limit.
        /// </summary>
        public static bool ReturnAfterburner(float fuelFraction, float homeDistance, float speed, float maxBurn, float capacity,
            float reserve, bool wasOn)
        {
            if (capacity <= 0f || maxBurn <= 0f || homeDistance <= ReturnMinDistance)
            {
                return false;
            }
            float v = speed < 300f ? 300f : (speed > 450f ? 450f : speed);
            float need = homeDistance * 1.1f / v * maxBurn / capacity + reserve;
            return fuelFraction >= need + (wasOn ? 0f : ReturnMargin);
        }

        /// <summary>First vanilla landing mode (<c>AIPilotLandingState.LandingMode.Stabilized_Approach</c>) that may need full power.</summary>
        public const int LandingModeStabilizedApproach = 2;

        /// <summary>
        /// Phases of a vanilla-flown plane where the MIL cap must not act: the takeoff, and a landing from the stabilized approach on
        /// (vertical touchdown, reverse thrust, tail-hook touchdown, go-around). Joining the pattern and the final turn are transit.
        /// </summary>
        /// <param name="landingMode">Vanilla landing mode, -1 when the pilot is not landing.</param>
        public static bool RunwayPhaseNeedsFullPower(bool takingOff, int landingMode)
            => takingOff || landingMode >= LandingModeStabilizedApproach;

        /// <summary>The throttle to write: capped just below the afterburner when it is not allowed.</summary>
        public static float Apply(float throttle, bool afterburnerAllowed, float milThrottle)
        {
            if (afterburnerAllowed || milThrottle >= 1f)
            {
                return throttle;
            }
            return throttle < milThrottle ? throttle : milThrottle;
        }

        /// <summary>
        /// Afterburner efficiency of a type: thrust per fuel in full afterburner relative to thrust per fuel at MIL. 1 = burner as efficient
        /// as the dry engine; typical burners 0.3-0.5. NaN when unknown.
        /// </summary>
        public static float Efficiency(float milThrust, float milBurn, float maxThrust, float maxBurn)
        {
            if (milThrust <= 0f || milBurn <= 0f || maxThrust <= milThrust || maxBurn <= 0f)
            {
                return float.NaN;
            }
            return maxThrust / maxBurn / (milThrust / milBurn);
        }
    }
}

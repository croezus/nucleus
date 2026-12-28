namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// Snapshot of an aircraft's live damage state sampled from game components (<c>Aircraft</c>, <c>PartDamageTracker</c>,
    /// <c>IEngine</c>, <c>FuelTank</c>, <c>ControlSurface</c>, <c>UnitPart</c>). Pure data for <see cref="DamageModel"/>.
    /// </summary>
    public struct DamageSnapshot
    {
        /// <summary>Number of jets and turbines (not the rotors and fans they drive).</summary>
        public int TotalEngines;
        /// <summary>Number of them that are destroyed.</summary>
        public int DeadEngines;
        /// <summary>Share of the engines' power left, by their condition, in [0, 1] (1 when unknown).</summary>
        public float ThrustRatio;
        /// <summary>Lowest live engine condition in [0, 1] across Turbojet / TurbineEngine components (1 when unknown).</summary>
        public float MinEngineCondition;
        public bool AnyTankOnFire;
        public bool AnyTankRuptured;
        public bool AnyTankLeaking;
        /// <summary>Current total aircraft fuel fraction in [0, 1] (1 when unknown).</summary>
        public float FuelLevel;
        /// <summary>Fraction of detached <c>UnitPart</c>s in [0, 1] (<c>PartDamageTracker.GetDetachedRatio</c>).</summary>
        public float DetachedRatio;
        /// <summary>Total number of flight-control surfaces on the aircraft (0 when unknown).</summary>
        public int TotalControlSurfaces;
        /// <summary>Number of detached or locked flight-control surfaces.</summary>
        public int DamagedControlSurfaces;
        /// <summary>Lowest HP ratio (hitPoints / integrityThreshold) among critical/aero parts, or 1 when unknown.</summary>
        public float MinCriticalHpRatio;
        /// <summary>Fraction of non-detached parts with hitPoints below integrityThreshold in [0, 1].</summary>
        public float DamagedPartsRatio;

        /// <summary>V61: one jet or turbine; start from <see cref="ThrustRatio"/> and <see cref="MinEngineCondition"/> 1.</summary>
        public void AddEngine(bool works, float condition)
        {
            float power = ThrustRatio * TotalEngines + (works ? 0.5f + 0.5f * condition : 0f); // the game's rpm at full throttle
            TotalEngines++;
            ThrustRatio = power / TotalEngines;
            if (!works)
            {
                DeadEngines++;
            }
            else if (condition < MinEngineCondition)
            {
                MinEngineCondition = condition;
            }
        }
    }

    /// <summary>
    /// 0.22.4: decides when a damaged AI aircraft should break off combat and return to base (RTB).
    /// Pure logic, zero game references.
    /// </summary>
    public static class DamageModel
    {
        public const float DetachedRtbRatio = 0.12f;
        public const float ThrustLossRatio = 0.60f;
        public const float EngineConditionRtbRatio = 0.50f;
        public const float LeakingFuelRtbThreshold = 0.55f;
        public const int ControlSurfacesRtbMinCount = 2;
        public const float ControlSurfacesRtbRatio = 0.25f;
        public const float CriticalHpRtbRatio = 0.50f;
        public const float DamagedPartsRtbRatio = 0.30f;

        /// <summary>
        /// True when the aircraft has sustained battle damage severe enough to abort its mission and RTB.
        /// <paramref name="reason"/> is a short trace/overlay tag (<c>"fire"</c>, <c>"fuel_leak"</c>, <c>"engine"</c>,
        /// <c>"controls"</c>, <c>"structure"</c>).
        /// </summary>
        public static bool ShouldRtb(in DamageSnapshot s, out string reason)
        {
            if (s.AnyTankOnFire)
            {
                reason = "fire";
                return true;
            }
            if (s.AnyTankRuptured || (s.AnyTankLeaking && s.FuelLevel < LeakingFuelRtbThreshold))
            {
                reason = "fuel_leak";
                return true;
            }
            if ((s.TotalEngines > 0 && s.DeadEngines > 0)
                || (s.ThrustRatio > 0f && s.ThrustRatio < ThrustLossRatio)
                || (s.MinEngineCondition > 0f && s.MinEngineCondition < EngineConditionRtbRatio))
            {
                reason = "engine";
                return true;
            }
            if (s.DamagedControlSurfaces >= ControlSurfacesRtbMinCount
                || (s.TotalControlSurfaces > 0 && s.DamagedControlSurfaces > 0
                    && (float)s.DamagedControlSurfaces / s.TotalControlSurfaces >= ControlSurfacesRtbRatio))
            {
                reason = "controls";
                return true;
            }
            if (s.DetachedRatio >= DetachedRtbRatio
                || (s.MinCriticalHpRatio > 0f && s.MinCriticalHpRatio < CriticalHpRtbRatio)
                || s.DamagedPartsRatio >= DamagedPartsRtbRatio)
            {
                reason = "structure";
                return true;
            }
            reason = null;
            return false;
        }
    }
}

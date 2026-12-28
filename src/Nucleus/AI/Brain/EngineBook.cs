using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>Engine and fuel data of one aircraft type, read once from its prefab (0.14.0).</summary>
    internal sealed class EngineData
    {
        public string Type;
        public bool Known;
        public bool HasAfterburner;

        /// <summary>Highest throttle without afterburner (just below the lowest afterburner <c>throttleStart</c>); 1 without one.</summary>
        public float MilThrottle = 1f;

        /// <summary>Static thrust at MIL and in full afterburner (sea level), N; summed over the engines.</summary>
        public float MilThrust;
        public float MaxThrust;

        /// <summary>Fuel burn at MIL and in full afterburner, kg/s (the game draws <c>UseFuel</c> once a second).</summary>
        public float MilBurn;
        public float MaxBurn;

        /// <summary>Internal fuel, kg.</summary>
        public float FuelCapacity;

        /// <summary>Thrust per fuel in full afterburner relative to MIL (NaN when unknown).</summary>
        public float AbEfficiency = float.NaN;

        /// <summary>Afterburner allowed in transit: the burner is efficient enough.</summary>
        public bool EfficientAfterburner;

        /// <summary>True when the prefab has a swivelling <c>DuctedThrustSystem</c> (VT-7 Vagrant, EW-25 Medusa).</summary>
        public bool HasDuctedThrust;
        /// <summary>V57: the prefab has a <c>SwivelDuctSystem</c> (FS-20 Vortex): a rear nozzle that turns down and a lift fan; no reverse.</summary>
        public bool HasSwivelDuct;
        /// <summary>V57: above it the game turns those nozzles back, m/s.</summary>
        public float MaxSwivelSpeed;
        public bool HasNozzles => HasDuctedThrust || HasSwivelDuct;
        public float SwivelLimit = 120f;
        public float MinSpeedForForward = 60f;
        public float MaxReverseSpeed = 100f;

        /// <summary>True when any nozzle vectors pitch thrust (<c>JetNozzle.pitchThrust &gt; 0</c> or <see cref="HasDuctedThrust"/>).</summary>
        public bool HasPitchTvc;

        /// <summary>True when the prefab has an <c>Airbrake</c> component (opens at throttle == 0 in NO).</summary>
        public bool HasAirbrake;

        /// <summary>Lowest air density before engine flameout (<c>Turbojet.minDensity</c> / <c>Turbofan.minDensity</c>), 0 = unknown.</summary>
        public float MinDensity;

        /// <summary>Exact engine flameout altitude MSL solved from <see cref="MinDensity"/> and <c>LevelInfo.GetAirDensity</c>, m (0 = unknown).</summary>
        public float FlameoutAltitude;

        /// <summary>Core thrust over the altitude MSL (<c>altitudeThrust</c> of the prefab's engine), or null.</summary>
        public AnimationCurve CoreAltitude;

        public string Source = "";
    }

    /// <summary>
    /// Per-type engine data from the prefab (IL: <c>Turbojet</c> / <c>Turbofan</c> maxThrust / staticThrust, fuelConsumptionMin/Max,
    /// throttleRemap, nozzles; <c>JetNozzle.Afterburner</c> throttleStart / throttleEnd / thrust / fuelConsumption; <c>FuelTank</c> capacity).
    /// The game engages the afterburner when the throttle passes <c>throttleStart</c> with the core above 85 % RPM, so MIL is the throttle
    /// just below it. Read once per type and scene; every reflection failure leaves the type <see cref="EngineData.Known"/> = false and
    /// the executor writes the throttle unchanged (vanilla).
    /// </summary>
    internal static class EngineBook
    {
        private static readonly Dictionary<string, EngineData> ByType = new Dictionary<string, EngineData>(StringComparer.Ordinal);

        private static readonly FieldInfo JetMin = AccessTools.Field(typeof(Turbojet), "fuelConsumptionMin");
        private static readonly FieldInfo JetMax = AccessTools.Field(typeof(Turbojet), "fuelConsumptionMax");
        private static readonly FieldInfo JetNozzles = AccessTools.Field(typeof(Turbojet), "nozzles");
        private static readonly FieldInfo JetMinDensity = AccessTools.Field(typeof(Turbojet), "minDensity");
        private static readonly FieldInfo JetAltitude = AccessTools.Field(typeof(Turbojet), "altitudeThrust");
        private static readonly FieldInfo FanAltitude = AccessTools.Field(typeof(Turbofan), "altitudeThrust");
        private static readonly FieldInfo FanMax = AccessTools.Field(typeof(Turbofan), "fuelConsumptionMax");
        private static readonly FieldInfo FanNozzles = AccessTools.Field(typeof(Turbofan), "nozzles");
        private static readonly FieldInfo FanMinDensity = AccessTools.Field(typeof(Turbofan), "minDensity");
        private static readonly FieldInfo NozzleBurners = AccessTools.Field(typeof(JetNozzle), "afterburners");
        private static readonly FieldInfo NozzlePitchThrust = AccessTools.Field(typeof(JetNozzle), "pitchThrust");
        private static readonly FieldInfo DuctedSwivelLimit = AccessTools.Field(typeof(DuctedThrustSystem), "swivelLimit");
        private static readonly FieldInfo DuctedMinForward = AccessTools.Field(typeof(DuctedThrustSystem), "minSpeedForForward");
        private static readonly FieldInfo DuctedMaxReverse = AccessTools.Field(typeof(DuctedThrustSystem), "maxReverseSpeed");
        private static readonly FieldInfo SwivelMaxSpeed = AccessTools.Field(typeof(SwivelDuctSystem), "maxSwivelAirspeed");
        private static readonly Type BurnerType = AccessTools.Inner(typeof(JetNozzle), "Afterburner");
        private static readonly FieldInfo BurnerStart = BurnerType != null ? AccessTools.Field(BurnerType, "throttleStart") : null;
        private static readonly FieldInfo BurnerThrust = BurnerType != null ? AccessTools.Field(BurnerType, "thrust") : null;
        private static readonly FieldInfo BurnerFuel = BurnerType != null ? AccessTools.Field(BurnerType, "fuelConsumption") : null;

        private static bool _problemLogged;

        public static void Reset()
        {
            ByType.Clear();
        }

        /// <summary>Thrust-to-weight now: full-power static thrust at this altitude (V34) over the current mass; 0.8 when the engine data is unknown.</summary>
        public static float ThrustToWeight(Aircraft aircraft)
        {
            EngineData d = Get(aircraft);
            if (!d.Known || d.MaxThrust <= 0f || aircraft == null)
            {
                return 0.8f;
            }
            // 0.35 simplePhysics LOD: aircraft.rb.mass is total mass in simplePhysics (>22 km) but cockpit-only mass
            // in complex physics (<15 km). Unit.GetMass() sums partLookup consistently in both modes.
            float mass = aircraft.GetMass();
            if (mass <= 1f && aircraft.rb != null)
            {
                mass = aircraft.rb.mass;
            }
            float rho = aircraft.airDensity > 0.05f ? aircraft.airDensity : 1.225f;
            float core = d.CoreAltitude != null && d.CoreAltitude.length > 0
                ? Mathf.Clamp01(d.CoreAltitude.Evaluate(aircraft.GlobalPosition().y))
                : Mathf.Clamp01(rho / 1.225f);
            return mass > 1f ? PowerPolicy.FullThrustAt(d.MilThrust, d.MaxThrust, core, rho) / (mass * 9.81f) : 0.8f;
        }

        /// <summary>Engine data of the aircraft's type (cached).</summary>
        public static EngineData Get(Aircraft aircraft)
        {
            AircraftDefinition def = aircraft != null ? aircraft.definition : null;
            return def != null ? Get(def) : Unknown(aircraft != null ? aircraft.name : "?");
        }

        public static EngineData Get(AircraftDefinition def)
        {
            string key = def.unitName ?? def.name;
            if (ByType.TryGetValue(key, out EngineData d))
            {
                return d;
            }
            d = Read(def, key);
            ByType[key] = d;
            if (d.Known)
            {
                var e = TraceEvent.Of(Subsystem.Brain, TraceKind.Engines);
                e.A = key;
                e.B = d.Source;
                e.F0 = d.MilThrottle;
                e.F1 = d.MilThrust;
                e.F2 = d.MaxThrust;
                e.F3 = d.MilBurn;
                e.F4 = d.MaxBurn;
                e.F5 = d.FuelCapacity;
                e.I0 = d.EfficientAfterburner ? 1 : 0;
                TraceLog.Emit(ref e, null);
                ModLog.Info(Subsystem.Brain, "Engines " + Describe(d));
            }
            else
            {
                ModLog.Info(Subsystem.Brain, "Engines " + key + ": " + (d.Source.Length > 0 ? d.Source : "not read") + "; throttle stays vanilla.");
            }
            return d;
        }

        public static string Describe(EngineData d)
        {
            var sb = new StringBuilder();
            sb.Append(d.Type).Append(": ");
            if (!d.Known)
            {
                return sb.Append("unknown").ToString();
            }
            sb.Append("MIL thr ").Append(F(d.MilThrottle, "0.000")).Append(", thrust ").Append(F(d.MilThrust / 1000f, "0.0")).Append(" / ")
              .Append(F(d.MaxThrust / 1000f, "0.0")).Append(" kN, burn ").Append(F(d.MilBurn, "0.00")).Append(" / ").Append(F(d.MaxBurn, "0.00"))
              .Append(" kg/s, fuel ").Append(F(d.FuelCapacity, "0")).Append(" kg, AB efficiency ").Append(F(d.AbEfficiency, "0.00"))
              .Append(d.EfficientAfterburner ? " (AB in transit)" : "").Append(" [").Append(d.Source).Append(']');
            return sb.ToString();
        }

        private static EngineData Unknown(string type) => new EngineData { Type = type };

        private static EngineData Read(AircraftDefinition def, string key)
        {
            var d = new EngineData { Type = key };
            try
            {
                GameObject prefab = def.unitPrefab;
                if (prefab == null)
                {
                    return d;
                }
                float lowestStart = float.PositiveInfinity;
                float maxMinDensity = 0f;
                int engines = 0;
                foreach (Turbojet j in prefab.GetComponentsInChildren<Turbojet>(true))
                {
                    engines++;
                    float max = GetFloat(JetMax, j);
                    d.MilThrust += j.maxThrust;
                    d.MilBurn += max > 0f ? max : GetFloat(JetMin, j);
                    maxMinDensity = Mathf.Max(maxMinDensity, GetFloat(JetMinDensity, j));
                    d.CoreAltitude ??= JetAltitude?.GetValue(j) as AnimationCurve;
                    AddNozzles(d, JetNozzles?.GetValue(j) as JetNozzle[], ref lowestStart);
                    d.Source = "turbojet";
                }
                foreach (Turbofan f in prefab.GetComponentsInChildren<Turbofan>(true))
                {
                    engines++;
                    d.MilThrust += f.staticThrust;
                    d.MilBurn += GetFloat(FanMax, f);
                    maxMinDensity = Mathf.Max(maxMinDensity, GetFloat(FanMinDensity, f));
                    d.CoreAltitude ??= FanAltitude?.GetValue(f) as AnimationCurve;
                    AddNozzles(d, FanNozzles?.GetValue(f) as JetNozzle[], ref lowestStart);
                    d.Source = d.Source.Length > 0 ? d.Source + "+turbofan" : "turbofan";
                }
                if (maxMinDensity > 0f)
                {
                    d.MinDensity = maxMinDensity;
                    d.FlameoutAltitude = SolveFlameoutAltitude(maxMinDensity);
                }
                foreach (FuelTank t in prefab.GetComponentsInChildren<FuelTank>(true))
                {
                    d.FuelCapacity += t.FuelCapacity;
                }
                DuctedThrustSystem ducted = prefab.GetComponentInChildren<DuctedThrustSystem>(true);
                if (ducted != null)
                {
                    d.HasDuctedThrust = true;
                    d.HasPitchTvc = true;
                    float lim = GetFloat(DuctedSwivelLimit, ducted);
                    float minFwd = GetFloat(DuctedMinForward, ducted);
                    float maxRev = GetFloat(DuctedMaxReverse, ducted);
                    if (lim > 1f) d.SwivelLimit = lim;
                    if (minFwd > 1f) d.MinSpeedForForward = minFwd;
                    if (maxRev > 1f) d.MaxReverseSpeed = maxRev;
                }
                SwivelDuctSystem swivel = ducted == null ? prefab.GetComponentInChildren<SwivelDuctSystem>(true) : null;
                if (swivel != null)
                {
                    d.HasSwivelDuct = true;
                    d.SwivelLimit = 90f;
                    float most = GetFloat(SwivelMaxSpeed, swivel);
                    d.MaxSwivelSpeed = most > 1f ? most : 139f;
                }
                d.HasAirbrake = prefab.GetComponentInChildren<Airbrake>(true) != null;
                if (engines == 0)
                {
                    var kinds = new System.Collections.Generic.SortedSet<string>();
                    foreach (IEngine other in prefab.GetComponentsInChildren<IEngine>(true))
                    {
                        kinds.Add(other.GetType().Name);
                    }
                    d.Source = "no jet engine (" + (kinds.Count > 0 ? string.Join(", ", kinds) : "none") + "), no afterburner";
                    return d;
                }
                d.MaxThrust += d.MilThrust;
                d.MaxBurn += d.MilBurn;
                d.HasAfterburner = !float.IsPositiveInfinity(lowestStart) && lowestStart < 1f && d.MaxThrust > d.MilThrust;
                d.MilThrottle = d.HasAfterburner ? Mathf.Clamp(lowestStart - 0.01f, 0.5f, 1f) : 1f;
                d.AbEfficiency = d.HasAfterburner ? PowerPolicy.Efficiency(d.MilThrust, d.MilBurn, d.MaxThrust, d.MaxBurn) : float.NaN;
                d.Known = d.MilThrust > 0f;
                d.EfficientAfterburner = !float.IsNaN(d.AbEfficiency) && d.AbEfficiency >= BrainConfig.EfficientAbRatio.Value;
            }
            catch (Exception e)
            {
                d.Known = false;
                if (!_problemLogged)
                {
                    _problemLogged = true;
                    ModLog.Warn(Subsystem.Brain, "EngineBook: cannot read " + key + " (" + e.GetType().Name + ": " + e.Message + "); throttle stays vanilla.");
                }
            }
            return d;
        }

        private static void AddNozzles(EngineData d, JetNozzle[] nozzles, ref float lowestStart)
        {
            if (nozzles == null || NozzleBurners == null || BurnerStart == null)
            {
                return;
            }
            foreach (JetNozzle n in nozzles)
            {
                if (n == null)
                {
                    continue;
                }
                if (GetFloat(NozzlePitchThrust, n) > 0.01f)
                {
                    d.HasPitchTvc = true;
                }
                if (!(NozzleBurners.GetValue(n) is Array burners))
                {
                    continue;
                }
                foreach (object b in burners)
                {
                    if (b == null)
                    {
                        continue;
                    }
                    float start = (float)BurnerStart.GetValue(b);
                    float thrust = BurnerThrust != null ? (float)BurnerThrust.GetValue(b) : 0f;
                    if (thrust <= 0f)
                    {
                        continue;
                    }
                    lowestStart = Mathf.Min(lowestStart, start);
                    d.MaxThrust += thrust;
                    d.MaxBurn += BurnerFuel != null ? (float)BurnerFuel.GetValue(b) : 0f;
                }
            }
        }

        private static float SolveFlameoutAltitude(float minDensity)
        {
            if (minDensity <= 0f)
            {
                return 0f;
            }
            try
            {
                if (!LevelInfo.airDensityChart.IsCreated)
                {
                    return 0f;
                }
                float lo = 0f;
                float hi = 30000f;
                if (LevelInfo.GetAirDensity(lo) <= minDensity)
                {
                    return 0f;
                }
                for (int i = 0; i < 20; i++)
                {
                    float mid = 0.5f * (lo + hi);
                    if (LevelInfo.GetAirDensity(mid) > minDensity)
                    {
                        lo = mid;
                    }
                    else
                    {
                        hi = mid;
                    }
                }
                return lo;
            }
            catch
            {
                return 0f;
            }
        }

        private static float GetFloat(FieldInfo f, object o) => f != null ? (float)f.GetValue(o) : 0f;

        private static string F(float v, string format) => float.IsNaN(v) ? "-" : v.ToString(format, CultureInfo.InvariantCulture);
    }
}

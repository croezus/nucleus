using System;

namespace Nucleus.Pure.Risk
{
    /// <summary>What kind of threat a risk-map entry is (ROADMAP phase 4). The class picks the kill probability from config.</summary>
    public enum ThreatClass : byte
    {
        None,
        /// <summary>Radar-guided surface-to-air missile (SARH / ARH seeker).</summary>
        SamRadar,
        /// <summary>IR surface-to-air missile (MANPADS-type, AFV8).</summary>
        SamIr,
        /// <summary>Another surface-to-air missile (optical, unknown seeker).</summary>
        SamOther,
        /// <summary>Anti-aircraft gun.</summary>
        Gun,
        /// <summary>An enemy aircraft with air-to-air weapons (the aircraft layer).</summary>
        Aircraft,
    }

    public static class ThreatClasses
    {
        private static readonly string[] Names = { "none", "sam_radar", "sam_ir", "sam_other", "gun", "aircraft" };

        public static string Name(ThreatClass c)
        {
            int i = (int)c;
            return i < Names.Length ? Names[i] : i.ToString();
        }
    }

    /// <summary>
    /// Altitude bands of the risk map, above ground level (AGL) like the vanilla engagement rule (<c>CombatAI.AnalyzeTarget</c>
    /// compares <c>radarAlt</c>). Each band has a reference altitude at which its coverage is computed.
    /// </summary>
    public readonly struct RiskBands
    {
        public const int Count = 5;
        /// <summary>Hard terrain following (under 45 m by default).</summary>
        public const int Nap = 0;
        /// <summary>Terrain following (45-304 m).</summary>
        public const int Low = 1;
        /// <summary>Hill and mountain masking, looking out over the terrain (304-609 m).</summary>
        public const int Mask = 2;
        /// <summary>No terrain masking (609-14630 m).</summary>
        public const int General = 3;
        /// <summary>High-altitude cruise, stealth (14630 m and up).</summary>
        public const int VeryHigh = 4;

        public const float DefaultNapTop = 45f;
        public const float DefaultLowTop = 304f;
        public const float DefaultMaskTop = 609f;
        public const float DefaultGeneralTop = 14630f; // 48,000 ft AGL
        public const float DefaultNapRef = 30f;
        public const float DefaultLowRef = 150f;
        public const float DefaultMaskRef = 450f;
        public const float DefaultGeneralRef = 5000f;
        public const float DefaultVeryHighRef = 15500f; // ~50,850 ft AGL

        public readonly float NapTop;
        public readonly float LowTop;
        public readonly float MaskTop;
        public readonly float GeneralTop;
        public readonly float NapRef;
        public readonly float LowRef;
        public readonly float MaskRef;
        public readonly float GeneralRef;
        public readonly float VeryHighRef;

        public RiskBands(float napTop, float lowTop, float maskTop, float generalTop,
            float napRef, float lowRef, float maskRef, float generalRef, float veryHighRef)
        {
            NapTop = napTop;
            LowTop = Math.Max(lowTop, NapTop);
            MaskTop = Math.Max(maskTop, LowTop);
            GeneralTop = Math.Max(generalTop, MaskTop);
            NapRef = napRef;
            LowRef = lowRef;
            MaskRef = maskRef;
            GeneralRef = generalRef;
            VeryHighRef = veryHighRef;
        }

        public static RiskBands Default => new RiskBands(
            DefaultNapTop, DefaultLowTop, DefaultMaskTop, DefaultGeneralTop,
            DefaultNapRef, DefaultLowRef, DefaultMaskRef, DefaultGeneralRef, DefaultVeryHighRef);

        /// <summary>The band of an aircraft flying <paramref name="radarAlt"/> metres above the ground.</summary>
        public int Of(float radarAlt)
        {
            if (float.IsNaN(radarAlt)) return Low;
            if (radarAlt < NapTop) return Nap;
            if (radarAlt < LowTop) return Low;
            if (radarAlt < MaskTop) return Mask;
            return radarAlt < GeneralTop ? General : VeryHigh;
        }

        public float Reference(int band)
        {
            if (band <= Nap) return NapRef;
            if (band == Low) return LowRef;
            if (band == Mask) return MaskRef;
            return band == General ? GeneralRef : VeryHighRef;
        }

        public float[] RefArray() => new[] { NapRef, LowRef, MaskRef, GeneralRef, VeryHighRef };

        public static string Name(int band)
        {
            if (band <= Nap) return "nap";
            if (band == Low) return "low";
            if (band == Mask) return "mask";
            return band == General ? "general" : "vhigh";
        }
    }

    /// <summary>
    /// Kill probability of one threat by distance and band (ROADMAP phase 4; BMS <c>AddThreatToALRMap</c> uses the unit's best
    /// hit chance at that distance). NO's <c>WeaponInfo.pK</c> is "attacks needed", not a probability, so the peak value comes
    /// from config by <see cref="ThreatClass"/>; the shape is flat to <c>full · R</c>, then linear to 0 at <c>R</c>.
    /// </summary>
    public static class ThreatModel
    {
        /// <summary>Largest probability a single stamp may carry (keeps −ln(1 − p) finite).</summary>
        public const float MaxP = 0.99f;

        /// <summary>
        /// The threat's reach in a band whose reference altitude is <paramref name="refAlt"/> (AGL). Vanilla engages when
        /// <c>radarAlt ≥ minAltitude · dist / maxRange</c> and <c>radarAlt ≤ maxAltitude</c>, so the minimum altitude is a cone:
        /// at <c>refAlt</c> the reach is <c>refAlt · maxRange / minAltitude</c>. <paramref name="maxAltitude"/> ≤ 0 = no ceiling.
        /// For ground <see cref="ThreatClass.SamRadar"/>, the bands below 609 m also apply a radar-horizon / clutter cap so a 60–80 km
        /// high-altitude SAM (e.g. Stratolance R9) does not paint the entire map on the low bands.
        /// </summary>
        public static float BandRange(float range, float minAltitude, float maxAltitude, float refAlt,
            ThreatClass threatClass = ThreatClass.None)
        {
            if (!(range > 0f))
            {
                return 0f;
            }
            if (maxAltitude > 0f && refAlt > maxAltitude)
            {
                return 0f;
            }
            float reach = range;
            if (minAltitude > 0f)
            {
                reach = Math.Min(reach, refAlt * range / minAltitude);
            }
            if (threatClass == ThreatClass.SamRadar)
            {
                // Radar horizon + low-altitude ground clutter cap (full 50–80 km reach applies at High altitude).
                if (refAlt <= 500f)
                {
                    reach = Math.Min(reach, 20000f);
                }
                else if (refAlt <= 3500f)
                {
                    reach = Math.Min(reach, 48000f);
                }
            }
            return reach;
        }

        /// <summary>
        /// 0.20.6: altitude-differentiated effective A-A reach of an enemy aircraft (thick air, clutter, and terrain masking
        /// compress kinematic missile reach at Low altitude while High altitude keeps the full BVR engagement envelope).
        /// </summary>
        public static float AircraftBandRange(float weaponRange, float extraRange, int band)
        {
            if (!(weaponRange > 0f))
            {
                return 0f;
            }
            float extra = Math.Min(Math.Max(0f, extraRange), weaponRange);
            if (band <= RiskBands.Mask)
            {
                return Math.Min(weaponRange, 20000f) + extra * 0.25f;
            }
            return Math.Min(weaponRange, 75000f) + extra;
        }

        /// <summary>
        /// 0.20.7: stealth radar-detection range multiplier from live aircraft <paramref name="rcs"/> using Nuclear Option's
        /// own <c>RadarParams.GetSignalStrength</c> 4th-root law: <c>(RCS / refRcs)^0.25</c>, clamped to <c>[minFactor, 1]</c>.
        /// Non-stealth aircraft (<c>rcs &gt;= refRcs</c>) return 1.0.
        /// </summary>
        public static float RcsRangeFactor(float rcs, float refRcs = 1.0f, float minFactor = 0.18f)
        {
            if (float.IsNaN(rcs) || rcs <= 0f)
            {
                return minFactor;
            }
            if (!(refRcs > 0f) || rcs >= refRcs)
            {
                return 1f;
            }
            float f = (float)Math.Pow(rcs / refRcs, 0.25);
            return f < minFactor ? minFactor : f > 1f ? 1f : f;
        }

        /// <summary>
        /// 0.20.8 / 0.22.4: individual IR-SAM risk multiplier based on engine IR intensity and remaining flare count.
        /// Cold prop/turboshaft aircraft (e.g. A-19 Brawler, CI-22 Cricket) with flares see reduced IR SAM risk (~0.45–0.70×);
        /// hot afterburning jets (e.g. FS-12 Revoker, KR-67 Ifrit) sit at 1.00–1.25×; out-of-flares aircraft treat IR SAMs at 1.35×.
        /// </summary>
        public static float IrRiskScale(float irIntensity, int flaresRemaining, float refIr = 1.5f)
        {
            if (flaresRemaining <= 0)
            {
                return 1.35f;
            }
            float normIr = refIr > 0.05f ? Math.Max(0f, irIntensity) / refIr : 1f;
            float baseScale = 0.25f + 0.70f * normIr;
            if (baseScale > 1.25f)
            {
                baseScale = 1.25f;
            }
            if (flaresRemaining < 4)
            {
                // Running low on flares: blend smoothly toward at least 1.15.
                float lowTarget = Math.Max(baseScale, 1.15f);
                float t = flaresRemaining / 4f;
                return lowTarget * (1f - t) + baseScale * t;
            }
            return baseScale;
        }

        /// <summary>
        /// A radar SAM of this range or more (StratoLance R9, 50 km) coasts most of the way: its danger ends earlier and falls faster.
        /// Traces 20261228_154947 and 20261229_120518: 5 hits in 20 launches inside 20 km, none in 26 beyond.
        /// </summary>
        public const float LongRangeSam = 30000f;
        private const float LongRangeCore = 0.25f;
        private const float LongRangeFalloff = 2f;

        /// <summary>Range-falloff exponent per threat class: SPAAG drops steeply with distance, SAMs decay more gradually.</summary>
        public static float FalloffOf(ThreatClass c, float range = 0f)
        {
            switch (c)
            {
                case ThreatClass.Gun: return 1.8f;
                case ThreatClass.SamIr: return 1.3f;
                case ThreatClass.SamRadar: return range >= LongRangeSam ? LongRangeFalloff : 1.2f;
                case ThreatClass.SamOther: return 1.3f;
                default: return 1.0f;
            }
        }

        /// <summary>Inner high-lethality core fraction per threat class (SPAAG lethal close-up, SAMs inside NEZ).</summary>
        public static float CoreFractionOf(ThreatClass c, float defaultFullFraction, float range = 0f)
        {
            switch (c)
            {
                case ThreatClass.Gun: return Math.Min(defaultFullFraction, 0.25f);
                case ThreatClass.SamIr:
                case ThreatClass.SamRadar:
                case ThreatClass.SamOther:
                    if (c == ThreatClass.SamRadar && range >= LongRangeSam)
                    {
                        return Math.Min(defaultFullFraction, LongRangeCore);
                    }
                    return Math.Min(defaultFullFraction, 0.35f);
                default:
                    return defaultFullFraction;
            }
        }

        /// <summary>Kill probability at distance <paramref name="d"/> from a threat whose reach in this band is <paramref name="range"/>.</summary>
        public static float Pk(float d, float range, float pkMax, float fullFraction, float falloffExp = 1f)
        {
            if (!(range > 0f) || d >= range || !(pkMax > 0f))
            {
                return 0f;
            }
            float full = Clamp01(fullFraction) * range;
            if (d <= full)
            {
                return Math.Min(pkMax, MaxP);
            }
            float rem = (range - d) / (range - full);
            float shaped = falloffExp > 1.01f ? (float)Math.Pow(rem, falloffExp) : rem;
            return Math.Min(pkMax * shaped, MaxP);
        }

        /// <summary>−ln(1 − p): independent threats add in this space, and a threat is removed by subtracting its own value.</summary>
        public static float LogSurvival(float p)
        {
            if (!(p > 0f))
            {
                return 0f;
            }
            return -(float)Math.Log(1.0 - Math.Min(p, MaxP));
        }

        /// <summary>Probabilistic union: the chance that at least one of two independent threats kills.</summary>
        public static float Union(float a, float b)
        {
            return 1f - (1f - a) * (1f - b);
        }

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}

using System;

namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// Pure tactical heatmap palette for the in-game <c>RiskMap</c> overlay (0.20.5).
    /// Transparent below 2 % risk; yellow (low / below strike ALR) -> orange (fighter ALR) -> crimson (lethal SAM overlap).
    /// </summary>
    public static class RiskPalette
    {
        public const float MinVisibleRisk = 0.02f;

        public static void ColorFor(float risk, float alphaScale, out byte r, out byte g, out byte b, out byte a)
        {
            if (float.IsNaN(risk) || risk < MinVisibleRisk || alphaScale <= 0f)
            {
                r = g = b = a = 0;
                return;
            }
            float clamped = risk > 1f ? 1f : risk;
            float scale = alphaScale > 1f ? 1f : alphaScale;

            float rf, gf, bf, af;
            if (clamped < 0.25f)
            {
                float t = (clamped - MinVisibleRisk) / (0.25f - MinVisibleRisk);
                rf = 1.0f;
                gf = 0.92f - 0.17f * t; // yellow -> warm amber
                bf = 0.15f * (1f - t);
                af = 0.18f + 0.27f * t;
            }
            else if (clamped < 0.55f)
            {
                float t = (clamped - 0.25f) / 0.30f;
                rf = 1.0f;
                gf = 0.75f - 0.45f * t; // amber -> deep orange
                bf = 0.0f;
                af = 0.45f + 0.25f * t;
            }
            else
            {
                float t = (clamped - 0.55f) / 0.45f;
                rf = 1.0f - 0.15f * t;  // orange-red -> crimson
                gf = 0.30f * (1f - t);
                bf = 0.05f * t;
                af = 0.70f + 0.22f * t;
            }

            r = ToByte(rf);
            g = ToByte(gf);
            b = ToByte(bf);
            a = ToByte(af * scale);
        }

        /// <summary>
        /// Distinct tactical palette for the <c>Detection</c> (surface radar coverage) layer:
        /// transparent when undetected; cyan (marginal radar return) -> electric blue -> magenta (strong lock).
        /// </summary>
        public static void DetectionColorFor(float detection, float alphaScale, out byte r, out byte g, out byte b, out byte a)
        {
            if (float.IsNaN(detection) || detection < MinVisibleRisk || alphaScale <= 0f)
            {
                r = g = b = a = 0;
                return;
            }
            float clamped = detection > 1f ? 1f : detection;
            float scale = alphaScale > 1f ? 1f : alphaScale;

            float rf, gf, bf, af;
            if (clamped < 0.50f)
            {
                float t = (clamped - MinVisibleRisk) / (0.50f - MinVisibleRisk);
                rf = 0.05f + 0.15f * t;
                gf = 0.85f - 0.30f * t; // cyan -> sky/electric blue
                bf = 0.95f;
                af = 0.10f + 0.14f * t;
            }
            else
            {
                float t = (clamped - 0.50f) / 0.50f;
                rf = 0.20f + 0.60f * t; // electric blue -> soft violet-magenta
                gf = 0.55f * (1f - t);
                bf = 0.95f - 0.10f * t;
                af = 0.24f + 0.18f * t;
            }

            r = ToByte(rf);
            g = ToByte(gf);
            b = ToByte(bf);
            a = ToByte(af * scale);
        }

        private static byte ToByte(float v)
        {
            if (v <= 0f) return 0;
            if (v >= 1f) return 255;
            return (byte)Math.Round(v * 255f);
        }
    }
}

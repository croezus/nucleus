using System;

namespace Nucleus.Pure.Airfield
{
    /// <summary>
    /// LA5 (tracker #164): metres of runway a plane needs to land. Vanilla asks for more than the type's take-off distance (1200 m for most
    /// jets) and so flies past nearer airbases; on 4 matches light jets were at their turn-off speed at most 515 m after the touchdown.
    /// </summary>
    public static class LandingRun
    {
        /// <summary>No strip under this length is opened by the rule.</summary>
        public const float MinRunway = 1000f;
        /// <summary>Metres before the wheels brake: the touchdown point (113 m in on 1166 m of runway) and a long flare.</summary>
        private const float BeforeBraking = 250f;
        /// <summary>m/s2; the bots' mean is 4.4 to 5.1.</summary>
        private const float Braking = 4f;

        /// <summary>
        /// The length to ask for instead of <paramref name="takeoffDistance"/>, never more than that. Heavy aircraft keep vanilla's:
        /// a Darkreach has rolled for 1040 m.
        /// </summary>
        public static float Required(float landingSpeed, float takeoffDistance, float maxRadius)
        {
            if (!(landingSpeed > 0f) || maxRadius > GrassStop.HeavyRadius)
            {
                return takeoffDistance;
            }
            float need = BeforeBraking + landingSpeed * landingSpeed / (2f * Braking);
            return Math.Min(takeoffDistance, Math.Max(MinRunway, need));
        }

        /// <summary>The same on final: the runway already chosen stays long enough (vanilla compares with "longer than").</summary>
        public static float OnFinal(float required, float runwayLength)
        {
            return runwayLength > MinRunway ? Math.Min(required, runwayLength - 1f) : required;
        }
    }
}

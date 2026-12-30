using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Airfield
{
    /// <summary>How a quick takeoff is flown: from which airspeed the nose comes up, how far, and what it saves.</summary>
    public readonly struct PullLaw
    {
        /// <summary>Airspeed from which the nose comes up, m/s.</summary>
        public readonly float Speed;
        /// <summary>Nose above the horizon while the wheels are on the ground, degrees.</summary>
        public readonly float Pitch;
        /// <summary>Part of the run with vanilla's late, shallow pull.</summary>
        public readonly float RunShare;

        public PullLaw(float speed, float pitch, float runShare)
        {
            Speed = speed;
            Pitch = pitch;
            RunShare = runShare;
        }
    }

    /// <summary>
    /// How long a straight an airframe needs to get off the ground, and when to pull (QT1, tracker #133). The runs were measured in four
    /// Tacview recordings, from 12 m/s to 3 m of height with vanilla's pull. The pull is the player's (recording 20261226_120338): FS-12 from
    /// 41-46 m/s to a nose of 18-24°, up after 280 and 318 m instead of 572; FS-20 from 30-35 m/s to 28°, 150 m instead of 262.
    /// </summary>
    public static class TakeoffRun
    {
        /// <summary>On top of the 90th percentile of the measured runs.</summary>
        private const float Margin = 1.15f;
        /// <summary>The measured aircraft were loaded, but not to the limit.</summary>
        private const float MeasuredWeightShare = 0.9f;
        private const float MinScale = 0.75f;
        private const float SeaDensity = 1.225f;
        private const float HeavyRadius = 18f;
        /// <summary>Vanilla aims 50 m up in 300 m.</summary>
        public const float VanillaPitch = 9.46f;

        /// <summary>90th percentile of the measured run, m, by the game's unit name. Darkreach: 2 cases only, the thrust formula instead.</summary>
        private static readonly Dictionary<string, float> Measured = new Dictionary<string, float>(StringComparer.Ordinal)
        {
            { "A-19 Brawler", 996f },
            { "CI-22 Cricket", 682f },
            { "C-75 Mercator", 2159f },
            { "EW-25 Medusa", 256f },
            { "Alkyon AB-4", 880f },
            { "FS-12 Revoker", 610f },
            { "KR-67 Ifrit", 376f },
            { "FS-20 Vortex", 322f },
            { "Q-4D Hammerhead", 792f },
            { "VT-7 Vagrant", 173f },
            { "T/A-30 Compass", 458f },
        };

        /// <summary>
        /// Run / need of quick takeoffs as flown (traces of 2026-12-26 to 30), the longest of 15 Ifrits, 16 Compasses, 30 Medusas. FS-20: 0.93 of 72,
        /// no room; FS-12: four cases only.
        /// </summary>
        private static readonly Dictionary<string, float> FlownShare = new Dictionary<string, float>(StringComparer.Ordinal)
        {
            { "KR-67 Ifrit", 0.76f },
            { "T/A-30 Compass", 0.73f },
            { "EW-25 Medusa", 0.51f },
        };

        /// <summary>What a quick takeoff of this type needs as a part of <see cref="Needed"/>, with the same margin; 1 = not flown often enough.</summary>
        public static float Flown(string type)
        {
            return type != null && FlownShare.TryGetValue(type, out float share) ? share * Margin : 1f;
        }

        /// <summary>Metres of free straight the takeoff needs; NaN = not known, no quick takeoff.</summary>
        /// <param name="runShare"><see cref="PullLaw.RunShare"/>.</param>
        /// <param name="massShare">Mass now / the airframe's maximum.</param>
        /// <param name="density">Air density at the airbase, kg/m³.</param>
        /// <param name="thrustToWeight">At full power now; used for types that were not measured. NaN = unknown.</param>
        public static float Needed(string type, float massShare, float density, float takeoffSpeed, float thrustToWeight, float runShare)
        {
            float rho = density > 0.05f ? SeaDensity / density : 1f;
            if (type != null && Measured.TryGetValue(type, out float run))
            {
                // The lift-off speed goes with the root of mass / density, the acceleration with density / mass.
                float share = massShare > 0f ? massShare / MeasuredWeightShare : 1f / MeasuredWeightShare;
                float scale = share * rho;
                return run * runShare * Margin * Math.Max(MinScale, scale * scale);
            }
            if (!(thrustToWeight > 0.1f) || !(takeoffSpeed > 10f))
            {
                return float.NaN;
            }
            float lift = 1.15f * takeoffSpeed;
            return lift * lift * rho / (2f * 0.75f * 9.81f * thrustToWeight) * runShare * Margin;
        }

        /// <summary>
        /// Vanilla pulls at 70 % of the takeoff speed to 9.5°. Long airframes keep that (tail). The others get about half of what the player
        /// saves, until bots have flown it.
        /// </summary>
        /// <param name="nozzles">It lands vertically: vanilla turns the nozzles at the same speed.</param>
        public static PullLaw Pull(float takeoffSpeed, bool nozzles, float thrustToWeight, float radius)
        {
            if (radius > HeavyRadius)
            {
                return new PullLaw(0.7f * takeoffSpeed, VanillaPitch, 1f);
            }
            if (nozzles && thrustToWeight >= 0.6f)
            {
                return new PullLaw(0.6f * takeoffSpeed, 22f, 0.75f);
            }
            return thrustToWeight >= 0.5f
                ? new PullLaw(Math.Max(35f, 0.45f * takeoffSpeed), 20f, 0.75f)
                : new PullLaw(0.6f * takeoffSpeed, 14f, 0.9f);
        }
    }
}

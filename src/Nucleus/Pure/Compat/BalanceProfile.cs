using System.Threading;
using Nucleus.Pure.Brain;

namespace Nucleus.Pure.Compat
{
    /// <summary>
    /// The numbers that depend on the radar, seeker and countermeasure rules of the game (CE1–CE4). <see cref="Vanilla"/> holds the values
    /// the mod was tuned with; <see cref="CnoEvil"/> replaces them while the mod CNO-EVIL runs. Its values are derived from the CNO-EVIL
    /// defaults (docs/TECHSPEC.md §14), not yet from matches. Immutable, so worker threads may read <see cref="Current"/>.
    /// </summary>
    public sealed class BalanceProfile
    {
        public string Name { get; private set; }

        /// <summary>Speed along the radar's line of sight up to which the ECM is switched on, and up to which it stays on, m/s.</summary>
        public float NotchEnterSpeed { get; private set; }
        public float NotchLeaveSpeed { get; private set; }

        /// <summary>This late (s) the ECM works also outside the notch; 0 = never.</summary>
        public float JamAnywhereSeconds { get; private set; }

        /// <summary>Every radar missile homes on jamming outside the notch, so the ECM is for the notch only.</summary>
        public bool JamOnlyInNotch { get; private set; }

        /// <summary>Charge of the power supply (0…1) below which the ECM is not used.</summary>
        public float EcmMinCharge { get; private set; }

        /// <summary>Share of the radar launch range by skill (<see cref="PilotSkill.LaunchFractionRadar"/>).</summary>
        public SkillCurve LaunchFractionRadar { get; private set; }

        /// <summary>Factor on the launch cap of the long missiles.</summary>
        public float LongMissileCap { get; private set; }

        /// <summary>Chaff: how long before impact, the gap between two cartridges, and the most against one missile (0 = no chaff).</summary>
        public float ChaffFromSeconds { get; private set; }
        public float ChaffGapSeconds { get; private set; }
        public int ChaffPerMissile { get; private set; }

        /// <summary>Active decoys against one missile (0 = none), and how far off the nose the missile must be, deg.</summary>
        public int DecoysPerMissile { get; private set; }
        public float DecoyMinAngleDeg { get; private set; }

        /// <summary>Earth radius of the radar horizon, m (4/3 of the real one with refraction).</summary>
        public double RadarEarthRadius { get; private set; }

        /// <summary>Ground clutter hides a low aircraft from a radar (vanilla <c>RequestRadarCheck</c>).</summary>
        public bool ClutterHides { get; private set; }

        /// <summary>The radar cross-section depends on the aspect: <see cref="RcsFactor"/> applies.</summary>
        public bool AspectRcs { get; private set; }

        private BalanceProfile()
        {
        }

        public static readonly BalanceProfile Vanilla = new BalanceProfile
        {
            Name = "vanilla",
            NotchEnterSpeed = DefeatPlanner.NotchRadialSpeed,
            NotchLeaveSpeed = DefeatPlanner.NotchLeaveSpeed,
            JamAnywhereSeconds = DefeatPlanner.JamAnywhereSeconds,
            LaunchFractionRadar = PilotSkill.LaunchFractionRadar,
            LongMissileCap = 1f,
            RadarEarthRadius = Terrain.TerrainGrid.EarthRadius,
            ClutterHides = true,
        };

        public static readonly BalanceProfile CnoEvil = new BalanceProfile
        {
            Name = "cno-evil",
            // Its notch is 20 m/s wide and 50 m/s under full own ECM.
            NotchEnterSpeed = 40f,
            NotchLeaveSpeed = 48f,
            JamAnywhereSeconds = 0f,
            JamOnlyInNotch = true,
            EcmMinCharge = 0.25f,
            LaunchFractionRadar = new SkillCurve(1f, 0.80f, 0.80f, 0.82f),
            LongMissileCap = 0.87f,
            ChaffFromSeconds = 8f,
            ChaffGapSeconds = 0.75f,
            ChaffPerMissile = 4,
            DecoysPerMissile = 1,
            DecoyMinAngleDeg = 60f,
            RadarEarthRadius = Terrain.TerrainGrid.EarthRadius * 4.0 / 3.0,
            ClutterHides = false,
            AspectRcs = true,
        };

        private static BalanceProfile _current = Vanilla;

        /// <summary>The profile in force. Set by <c>CnoEvilCompat</c> only; tests pass a profile to the functions instead.</summary>
        public static BalanceProfile Current
        {
            get => Volatile.Read(ref _current);
            set => Volatile.Write(ref _current, value ?? Vanilla);
        }

        /// <summary>
        /// Mean RCS over nose, beam and tail against the vanilla value (geometric mean of the CNO-EVIL aspect multipliers), for routes, which do
        /// not know the aspect. <paramref name="rcs"/> up to 0.02 m² is a stealth airframe there; large = 24 m long or 22 m wide.
        /// </summary>
        public float RcsFactor(float rcs, bool helicopter, float length, float width)
        {
            if (!AspectRcs)
            {
                return 1f;
            }
            if (helicopter)
            {
                return 1.50f;
            }
            if (rcs <= 0.02f)
            {
                return 1.02f;
            }
            return length >= 24f || width >= 22f ? 1.74f : 1.46f;
        }
    }
}

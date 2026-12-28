using System;

namespace Nucleus.Pure.Director
{
    /// <summary>Tuning of <see cref="FuelPlan"/> (config <c>Director.Fuel</c>).</summary>
    public struct FuelTuning
    {
        /// <summary>CAP station time, s, at MIL.</summary>
        public float CapSeconds;
        /// <summary>Air combat time (intercept, escort, CAP fight), s, in afterburner.</summary>
        public float CombatSeconds;
        /// <summary>Time in the target area of a strike / SEAD / SOJ, s, at MIL.</summary>
        public float StrikeSeconds;
        /// <summary>Reserve at landing, fraction of the capacity.</summary>
        public float Reserve;
        /// <summary>Never less than this fraction at spawn.</summary>
        public float MinFraction;
        /// <summary>The route is longer than the straight line by this factor (detours around SAMs, climb).</summary>
        public float RouteFactor;
        /// <summary>Take-off and climb at spawn, s in afterburner (spawn fuel only: an airborne bot has climbed).</summary>
        public float ClimbSeconds;
        /// <summary>Spawn fuel is this times the planned need: bots burn 1.3–2.5 times the MIL figure (afterburner, defence, waiting).</summary>
        public float SpawnMargin;
        /// <summary>Endurance an AWACS or a jammer spawns with, s at MIL (before the margin and the reserve).</summary>
        public float SupportSeconds;

        public static FuelTuning Default => new FuelTuning
        {
            CapSeconds = 600f,
            CombatSeconds = 150f,
            StrikeSeconds = 180f,
            Reserve = 0.15f,
            MinFraction = 0.70f,
            RouteFactor = 1.3f,
            ClimbSeconds = 60f,
            SpawnMargin = 1.5f,
            SupportSeconds = 7200f,
        };
    }

    /// <summary>A type's fuel data for planning (EngineBook on the game side).</summary>
    public struct FuelSpec
    {
        public float Capacity;
        /// <summary>kg/s at MIL and in full afterburner.</summary>
        public float MilBurn;
        public float MaxBurn;
        /// <summary>Planning cruise speed at MIL, m/s.</summary>
        public float Cruise;

        public bool Known => Capacity > 0f && MilBurn > 0f && Cruise > 0f;
    }

    /// <summary>
    /// Phase 11 (community item 5): fuel at spawn for the sortie's mission instead of the loadout's fixed ratio — out and back at MIL,
    /// the mission's time on station or in combat, and a reserve. Less fuel is less mass: better turn and climb for a short sortie.
    /// </summary>
    public static class FuelPlan
    {
        /// <summary>
        /// The least an AWACS or a jammer spawns with. Lower than MinFraction on purpose: a Mercator lifts off with 40 % and flies for
        /// hours on it, full tanks made it too heavy for the runway.
        /// </summary>
        public const float SupportMinFraction = 0.40f;

        /// <summary>Fuel the mission needs, kg (route out and back, the allowance, the reserve).</summary>
        public static float NeedKg(in FuelSpec f, MissionType role, double distance, in FuelTuning t)
        {
            float route = (float)(2.0 * distance * t.RouteFactor / Math.Max(1f, f.Cruise)) * f.MilBurn;
            return route + AllowanceKg(in f, role, in t) + t.Reserve * f.Capacity;
        }

        /// <summary>
        /// The fraction of internal fuel to spawn with, clamped to [MinFraction, 1]. AWACS and jammers get fuel for
        /// <see cref="FuelTuning.SupportSeconds"/>: full tanks for most types, less for one that could stay up all day. <paramref name="loadoutRatio"/> is used for a type without engine data.
        /// </summary>
        public static float SpawnFraction(in FuelSpec f, MissionType role, double distance, in FuelTuning t, float loadoutRatio)
        {
            if (role == MissionType.Awacs || role == MissionType.Soj)
            {
                return SupportFraction(in f, distance, in t);
            }
            return f.Known ? Fraction(in f, role, distance, in t) : Math.Min(1f, Math.Max(t.MinFraction, loadoutRatio));
        }

        private static float SupportFraction(in FuelSpec f, double distance, in FuelTuning t)
        {
            if (!f.Known)
            {
                return 1f;
            }
            float seconds = (float)(2.0 * distance * t.RouteFactor / Math.Max(1f, f.Cruise)) + t.SupportSeconds;
            float fraction = seconds * f.MilBurn * Math.Max(1f, t.SpawnMargin) / f.Capacity + t.Reserve;
            return Math.Min(1f, Math.Max(SupportMinFraction, fraction));
        }

        /// <summary>The planned need with the spawn margin, clamped to [MinFraction, 1].</summary>
        public static float Fraction(in FuelSpec f, MissionType role, double distance, in FuelTuning t)
        {
            if (!f.Known)
            {
                return 1f;
            }
            float need = NeedKg(in f, role, distance, in t) + t.ClimbSeconds * Math.Max(f.MilBurn, f.MaxBurn);
            return Math.Min(1f, Math.Max(t.MinFraction, need * Math.Max(1f, t.SpawnMargin) / f.Capacity));
        }

        /// <summary>
        /// Planned fuel fraction for a high-altitude stratobombing sortie: climb, cruise and the way home in afterburner
        /// (tracker #61; home at MIL without <paramref name="returnAb"/>), and the reserve.
        /// Always at least 0.72 so stealth jets do not bingo mid-climb or mid-cruise.
        /// </summary>
        public static float FractionStratobomb(in FuelSpec f, double distance, in FuelTuning t, bool returnAb = true)
        {
            if (!f.Known)
            {
                return 1f;
            }
            float need = StratobombKg(in f, StratobombClimbSeconds, distance, distance, returnAb) + t.Reserve * f.Capacity;
            return Math.Min(1f, Math.Max(0.72f, need / f.Capacity));
        }

        /// <summary>Climb to the ceiling, s in afterburner: 132-160 s in trace 20261222_104648 (FS-20, KR-67).</summary>
        public const float StratobombClimbSeconds = 160f;
        private const float StratobombRouteFactor = 1.15f;

        /// <summary>
        /// Whether a bot in the air with <paramref name="fuelKg"/> can fly a stratobomb run: climb and way out in afterburner, home at MIL,
        /// half the reserve (as <see cref="Enough"/>).
        /// </summary>
        public static bool EnoughStratobomb(in FuelSpec f, float fuelKg, double distance, in FuelTuning t)
        {
            return !f.Known || fuelKg >= StratobombKg(in f, StratobombClimbSeconds, distance, distance, false) + 0.5f * t.Reserve * f.Capacity;
        }

        /// <summary>
        /// Fuel fraction a stratobomber at its ceiling needs to stay in afterburner up to the target and through the dive, then fly
        /// <paramref name="homeDistance"/> at MIL and land with <paramref name="reserve"/>.
        /// </summary>
        public static float StratobombLegFraction(in FuelSpec f, double targetDistance, double homeDistance, float reserve)
        {
            return f.Known ? StratobombKg(in f, 0f, targetDistance, homeDistance, false) / f.Capacity + reserve : float.PositiveInfinity;
        }

        private static float StratobombKg(in FuelSpec f, float climbSeconds, double outDistance, double homeDistance, bool returnAb)
        {
            float maxBurn = Math.Max(f.MilBurn, f.MaxBurn);
            float highSpeed = Math.Max(f.Cruise * 1.35f, 380f);
            float outKg = (climbSeconds + (float)(outDistance * StratobombRouteFactor / highSpeed)) * maxBurn;
            float homeKg = returnAb
                ? (float)(homeDistance * StratobombRouteFactor / highSpeed) * maxBurn
                : (float)(homeDistance * StratobombRouteFactor / Math.Max(1f, f.Cruise)) * f.MilBurn;
            return outKg + homeKg;
        }

        /// <summary>
        /// Whether a bot in the air with <paramref name="fuelKg"/> can fly the mission <paramref name="distance"/> away and back. Half the
        /// reserve may be spent: a sortie spawned with exactly its planned fuel has burnt some of it before it is first offered.
        /// </summary>
        public static bool Enough(in FuelSpec f, float fuelKg, MissionType role, double distance, in FuelTuning t)
        {
            if (!f.Known)
            {
                return true;
            }
            return fuelKg >= NeedKg(in f, role, distance, in t) - 0.5f * t.Reserve * f.Capacity;
        }

        private static float AllowanceKg(in FuelSpec f, MissionType role, in FuelTuning t)
        {
            float maxBurn = Math.Max(f.MilBurn, f.MaxBurn);
            switch (role)
            {
                case MissionType.Cap:
                    return t.CapSeconds * f.MilBurn + t.CombatSeconds * maxBurn;
                case MissionType.Awacs:
                    return t.CapSeconds * 1.5f * f.MilBurn;
                case MissionType.Escort:
                case MissionType.Intercept:
                    return t.CombatSeconds * maxBurn;
                case MissionType.Strike:
                case MissionType.Sead:
                case MissionType.Soj:
                    return t.StrikeSeconds * f.MilBurn + 0.45f * t.CombatSeconds * maxBurn;
                default:
                    return t.CapSeconds * f.MilBurn;
            }
        }
    }
}

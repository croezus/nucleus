using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Director
{
    /// <summary>What the director knows about a target type when it prices it (read from the unit definition by the game side).</summary>
    public enum TargetClass : byte
    {
        Other,
        /// <summary>Factory, depot, enrichment plant… (<c>typeIdentity.strategic &gt; 0</c>).</summary>
        Strategic,
        /// <summary>A surface unit with air-defence weapons.</summary>
        AirDefence,
        /// <summary>A search radar without its own weapons.</summary>
        Radar,
        /// <summary>A ground vehicle.</summary>
        Vehicle,
        Ship,
        Building,
        Aircraft,
        /// <summary>0.22.9: Aircraft deployment/spawn structures (revetments, helipads, hardened shelters, hangars).</summary>
        AircraftSpawn,
    }

    /// <summary>
    /// Target priorities (F4 <c>*.pri</c>, ROADMAP phase 5 item 1): a priority per target class and per unit type, in named sets
    /// (offense / defense / attrition — phase 7 will choose the set; until then config does). Loaded from <c>director.json</c>.
    /// Public fields: the file is (de)serialised as is.
    /// </summary>
    public sealed class PriorityTable
    {
        public sealed class Set
        {
            /// <summary>Priority by <see cref="TargetClass"/> name ("strategic", "air_defence", …).</summary>
            public Dictionary<string, float> Classes = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

            /// <summary>Overrides by unit type (definition <c>jsonKey</c> or <c>unitName</c>).</summary>
            public Dictionary<string, float> Types = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

            /// <summary>Weight of each mission type (multiplies the request priority).</summary>
            public Dictionary<string, float> Missions = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        }

        public int Version = 1;

        /// <summary>Priority added to a target of the faction's own mission objective.</summary>
        public float ObjectiveBonus = 100f;

        /// <summary>A cluster of known enemy ground units becomes a strike request at this value (Σ priorities).</summary>
        public float WorthyThreshold = 60f;

        public Dictionary<string, Set> Sets = new Dictionary<string, Set>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Phase 11: role weight overrides by aircraft type (unit name or json key) → role name ("air_superiority", "interceptor",
        /// "strike_fighter", "attacker", "strategic_bomber", "sead", "ew") → weight 0..1. Roles not named keep the computed weight.
        /// </summary>
        public Dictionary<string, Dictionary<string, float>> Roles =
            new Dictionary<string, Dictionary<string, float>>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] ClassNames = { "other", "strategic", "air_defence", "radar", "vehicle", "ship", "building", "aircraft", "aircraft_spawn" };

        public static string Name(TargetClass c)
        {
            int i = (int)c;
            return i < ClassNames.Length ? ClassNames[i] : "other";
        }

        public Set Get(string set)
        {
            if (set != null && Sets.TryGetValue(set, out Set s) && s != null)
            {
                return s;
            }
            return Sets.TryGetValue("offense", out s) && s != null ? s : new Set();
        }

        /// <summary>Priority of one target: the type override if present, else the class value, else 0.</summary>
        public float Of(string set, TargetClass cls, string typeKey, string typeName)
        {
            Set s = Get(set);
            if (typeKey != null && s.Types.TryGetValue(typeKey, out float v))
            {
                return v;
            }
            if (typeName != null && s.Types.TryGetValue(typeName, out v))
            {
                return v;
            }
            if (s.Classes.TryGetValue(Name(cls), out v))
            {
                return v;
            }
            if (cls == TargetClass.AircraftSpawn)
            {
                // Backwards-compatible HVT fallback for older saved director.json files lacking "aircraft_spawn".
                return s.Classes.TryGetValue(Name(TargetClass.Strategic), out float strat) ? strat * 0.85f : 85f;
            }
            return 0f;
        }

        public float MissionWeight(string set, MissionType type)
        {
            Set s = Get(set);
            return s.Missions.TryGetValue(MissionTypes.Name(type), out float w) ? w : 1f;
        }

        /// <summary>The built-in table (written to <c>director.json</c> when the file is missing). F4 OFFENSE / Defense, adapted.</summary>
        public static PriorityTable Default()
        {
            var t = new PriorityTable();
            t.Sets["offense"] = MakeSet(
                strategic: 100f, aircraftSpawn: 85f, airDefence: 75f, radar: 65f, vehicle: 25f, ship: 40f, building: 20f, other: 10f,
                strike: 1f, sead: 1f, soj: 1f, escort: 1f, cap: 0.6f, intercept: 1f);
            t.Sets["defense"] = MakeSet(
                strategic: 60f, aircraftSpawn: 55f, airDefence: 65f, radar: 55f, vehicle: 40f, ship: 40f, building: 15f, other: 10f,
                strike: 0.6f, sead: 0.6f, soj: 0.6f, escort: 1f, cap: 1f, intercept: 1.2f);
            t.Sets["attrition"] = MakeSet(
                strategic: 40f, aircraftSpawn: 65f, airDefence: 75f, radar: 65f, vehicle: 40f, ship: 50f, building: 10f, other: 10f,
                strike: 1f, sead: 1f, soj: 1f, escort: 1f, cap: 0.8f, intercept: 1f);
            return t;
        }

        private static Set MakeSet(float strategic, float aircraftSpawn, float airDefence, float radar, float vehicle, float ship, float building, float other,
            float strike, float sead, float soj, float escort, float cap, float intercept)
        {
            var s = new Set();
            s.Classes[Name(TargetClass.Strategic)] = strategic;
            s.Classes[Name(TargetClass.AircraftSpawn)] = aircraftSpawn;
            s.Classes[Name(TargetClass.AirDefence)] = airDefence;
            s.Classes[Name(TargetClass.Radar)] = radar;
            s.Classes[Name(TargetClass.Vehicle)] = vehicle;
            s.Classes[Name(TargetClass.Ship)] = ship;
            s.Classes[Name(TargetClass.Building)] = building;
            s.Classes[Name(TargetClass.Other)] = other;
            s.Missions[MissionTypes.Name(MissionType.Strike)] = strike;
            s.Missions[MissionTypes.Name(MissionType.Sead)] = sead;
            s.Missions[MissionTypes.Name(MissionType.Soj)] = soj;
            s.Missions[MissionTypes.Name(MissionType.Escort)] = escort;
            s.Missions[MissionTypes.Name(MissionType.Cap)] = cap;
            s.Missions[MissionTypes.Name(MissionType.Intercept)] = intercept;
            s.Missions[MissionTypes.Name(MissionType.Awacs)] = 1f;
            return s;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Nucleus.AI.Brain;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// Phase 11 (community item 4): facts and role weights of every plane type in the encyclopedia, built once per scene (lazily, on the
    /// first sortie decision): the most A-G / A-A stores a legal loadout carries (standard loadouts and the best mount per hardpoint set,
    /// e.g. a rack of Scythes), weapon reaches, ARM and jammer, turn (corner speed / turning radius), thrust-to-weight, top speed, cost
    /// and range at MIL. <see cref="AirframeRoles"/> turns them into role weights against the other types; <c>director.json</c>
    /// "Roles" overrides per type. Logged as a table and traced (<c>dir_roles</c>).
    /// </summary>
    internal static class AirframeCatalog
    {
        private static readonly Dictionary<AircraftDefinition, int> Index = new Dictionary<AircraftDefinition, int>();
        private static readonly List<AircraftDefinition> Types = new List<AircraftDefinition>(16);
        private static readonly List<AirframeFacts> Facts = new List<AirframeFacts>(16);
        private static readonly List<RoleWeights> Weights = new List<RoleWeights>(16);
        private static readonly List<FuelSpec> Fuel = new List<FuelSpec>(16);
        private static readonly Dictionary<AircraftDefinition, AirframeKinematics> CombatKinematics = new Dictionary<AircraftDefinition, AirframeKinematics>();
        private static bool _built;

        public static void Reset()
        {
            Index.Clear();
            Types.Clear();
            Facts.Clear();
            Weights.Clear();
            Fuel.Clear();
            CombatKinematics.Clear();
            MedianValue = 0f;
            _built = false;
        }

        public static bool TryGet(AircraftDefinition def, out RoleWeights weights)
        {
            Build();
            if (def != null && Index.TryGetValue(def, out int i))
            {
                weights = Weights[i];
                return true;
            }
            weights = default;
            return false;
        }

        /// <summary>Median price of the combat types (0 = unknown).</summary>
        public static float MedianValue { get; private set; }

        /// <summary>Price against the median combat type for <see cref="AirRoleWorth"/>; 0 = unknown, or weighing fights is off.</summary>
        public static float WorthCostOf(AircraftDefinition def) => FightWorthGate.On ? RelativeCostOf(def) : 0f;

        /// <summary>Price against the median combat type, 0 = unknown.</summary>
        public static float RelativeCostOf(AircraftDefinition def) => TryGet(def, out RoleWeights w) ? w.RelativeCost : 0f;

        /// <summary><see cref="KinematicsOf"/> kept per type, for callers that ask many times a second.</summary>
        public static AirframeKinematics CombatKinematicsOf(AircraftDefinition def)
        {
            if (def == null)
            {
                return default;
            }
            if (!CombatKinematics.TryGetValue(def, out AirframeKinematics k))
            {
                k = KinematicsOf(def);
                CombatKinematics[def] = k;
            }
            return k;
        }

        /// <summary>Fuel data for planning (capacity, MIL / max burn, cruise at MIL).</summary>
        public static FuelSpec FuelOf(AircraftDefinition def)
        {
            Build();
            return def != null && Index.TryGetValue(def, out int i) ? Fuel[i] : default;
        }

        /// <summary>0.22.0: clean prefab RCS of the aircraft type (0 = unknown).</summary>
        public static float CleanRcsOf(AircraftDefinition def)
        {
            Build();
            return def != null && Index.TryGetValue(def, out int i) ? Facts[i].CleanRcs : 0f;
        }

        /// <summary>Speed, turn, T/W, and stealth profile of the aircraft type for kinematics-aware loadout evaluation.</summary>
        public static AirframeKinematics KinematicsOf(AircraftDefinition def)
        {
            Build();
            if (def == null || !Index.TryGetValue(def, out int i))
            {
                return default;
            }
            AirframeFacts f = Facts[i];
            CapabilityReader.ReadPowerSupply(def, out float baseMaxChargeKj, out float baseChargePerRpm);
            return new AirframeKinematics
            {
                Known = f.MaxSpeed > 0f || f.TurnRate > 0f,
                MaxSpeed = f.MaxSpeed,
                TurnRate = f.TurnRate,
                ThrustWeight = f.ThrustWeight,
                CleanRcs = f.CleanRcs,
                IsHelo = SortieFactory.Classify(def) == AirframeClass.CombatHelo
                    || SortieFactory.Classify(def) == AirframeClass.DualRoleHelo,
                IsSupportAirframe = Core.Diagnostics.AuditSession.IsSupportType(def.unitName),
                HasInternalGun = !f.NoGun,
                HasIntegratedEcm = CapabilityReader.HasIntegratedEcm(def),
                BaseMaxChargeKj = baseMaxChargeKj,
                BaseChargePerRpm = baseChargePerRpm,
                LaserDesignators = CapabilityReader.LaserDesignatorsOf(def),
            };
        }

        /// <summary>Suitability of the type for the mission (1 when roles are off or the type is unknown).</summary>
        /// <param name="standoffLoadout">It carries weapons that outrange the air defence: a bomber then pays nothing for contested air.</param>
        public static float Suitability(AircraftDefinition def, MissionType mission, bool contested, string posture, bool standoffLoadout = false)
        {
            if (!DirectorConfig.Roles.Value || !TryGet(def, out RoleWeights w))
            {
                return 1f;
            }
            RoleTuning t = DirectorConfig.RoleTuning;
            if (string.Equals(posture, "attrition", StringComparison.OrdinalIgnoreCase))
            {
                t.CostWeight *= 2f;
            }
            return AirframeRoles.Suitability(in w, mission, contested, in t, StrikeKind.General, standoffLoadout);
        }

        private static void Build()
        {
            if (_built)
            {
                return;
            }
            _built = true;
            Encyclopedia enc = Encyclopedia.i;
            if (enc == null || enc.aircraft == null)
            {
                return;
            }
            foreach (AircraftDefinition def in enc.aircraft)
            {
                if (def == null || def.NotAllowed(false))
                {
                    continue;
                }
                AirframeClass cls = SortieFactory.Classify(def);
                if (cls != AirframeClass.Plane && cls != AirframeClass.DualRolePlane
                    && cls != AirframeClass.CombatHelo && cls != AirframeClass.DualRoleHelo)
                {
                    continue;
                }
                try
                {
                    Facts.Add(Read(def, out FuelSpec fuel));
                    Fuel.Add(fuel);
                    Index[def] = Types.Count;
                    Types.Add(def);
                }
                catch (Exception e)
                {
                    ModLog.Warn(Subsystem.Director, "AirframeCatalog: cannot read " + def.unitName + " (" + e.GetType().Name + ": " + e.Message + ")");
                }
            }
            AirframeRoles.Score(Facts, Weights);
            for (int i = 0; i < Facts.Count && MedianValue <= 0f; i++)
            {
                MedianValue = Weights[i].RelativeCost > 0f ? Facts[i].Cost / Weights[i].RelativeCost : 0f;
            }
            ApplyOverrides();
            Report();
        }

        private static AirframeFacts Read(AircraftDefinition def, out FuelSpec fuel)
        {
            var f = new AirframeFacts { Name = def.unitName, Cost = def.value };
            AircraftParameters ap = def.aircraftParameters;
            Aircraft prefab = def.unitPrefab != null ? def.unitPrefab.GetComponent<Aircraft>() : null;
            WeaponManager wm = prefab != null ? prefab.weaponManager : null;
            // Unit.Awake() sets RCS = definition.radarSize at spawn; prefab.RCS is 0 before Awake().
            f.CleanRcs = def.radarSize > 0f ? def.radarSize : (prefab != null && prefab.RCS > 0f ? prefab.RCS : 0f);
            bool hasGun = false;
            if (ap != null)
            {
                f.MaxSpeed = ap.maxSpeed;
                f.TurnRate = ap.turningRadius > 1f ? ap.cornerSpeed / ap.turningRadius : 0f;
            }
            if (wm != null)
            {
                if (ap != null && ap.StandardLoadouts != null)
                {
                    foreach (StandardLoadout sl in ap.StandardLoadouts)
                    {
                        if (sl == null || sl.disabled || sl.loadout == null)
                        {
                            continue;
                        }
                        Merge(ref f, CapabilityReader.Of(sl.loadout, wm));
                    }
                }
                if (wm.hardpointSets != null)
                {
                    // The best mount per set for A-G and for A-A, summed over the sets (preclusion ignored: a ranking, not a loadout).
                    var ag = default(Capability);
                    var aa = default(Capability);
                    var volley = new float[wm.hardpointSets.Length];
                    for (int i = 0; i < volley.Length; i++)
                    {
                        HardpointSet set = wm.hardpointSets[i];
                        int bestAg = 0;
                        int bestAa = 0;
                        foreach (WeaponMount m in set.weaponOptions)
                        {
                            if (m == null)
                            {
                                continue;
                            }
                            if (m.radar)
                            {
                                f.Radome = true;
                            }
                            if (m.info == null || m.info.nuclear || m.info.mountedUnit) // a carried drone is no missile of 80 km (HY4)
                            {
                                continue;
                            }
                            var one = default(Capability);
                            WeaponFacts wf = CapabilityReader.Facts(m.info, m.ammo * Math.Max(1, set.hardpoints.Count));
                            one.Add(in wf);
                            if (one.GunRange > 0f)
                            {
                                hasGun = true;
                            }
                            if (one.StandoffAgStores > 0)
                            {
                                f.HasStandoffAg = true;
                            }
                            f.ArmRange = Math.Max(f.ArmRange, one.ArmRange);
                            f.Jammer |= one.Jammer;
                            f.AgRange = Math.Max(f.AgRange, one.AgRange);
                            f.AaRange = Math.Max(f.AaRange, one.AaRange);
                            bestAg = Math.Max(bestAg, one.AgStores);
                            bestAa = Math.Max(bestAa, one.AaStores);
                            volley[i] = Math.Max(volley[i], one.VolleyStores);
                        }
                        ag.AgStores += bestAg;
                        aa.AaStores += bestAa;
                    }
                    f.MaxAg = Math.Max(f.MaxAg, ag.AgStores);
                    f.MaxAa = Math.Max(f.MaxAa, aa.AaStores);
                    // Bays that block each other are not summed here: the count decides who carries the big volleys (SV7).
                    f.MaxVolley = Math.Max(f.MaxVolley, (int)BayConflicts.BestTotal(volley, SortieFactory.SetConflicts(wm.hardpointSets)));
                }
                f.NoGun = !hasGun && f.MaxAg > 0;
            }
            EngineData e = EngineBook.Get(def);
            bool known = e != null && e.Known;
            float mass = def.mass > 0f ? def.mass : 0f;
            if (known && mass > 0f)
            {
                f.ThrustWeight = e.MaxThrust / ((mass + 0.5f * e.FuelCapacity) * 9.81f);
            }
            bool effAb = known && e.EfficientAfterburner && e.MaxBurn > 0f;
            fuel = new FuelSpec
            {
                Capacity = known ? e.FuelCapacity : 0f,
                MilBurn = known ? (effAb ? e.MaxBurn : e.MilBurn) : 0f,
                MaxBurn = known ? e.MaxBurn : 0f,
                Cruise = ap != null ? Mathf.Clamp((effAb ? 0.85f : 0.65f) * ap.maxSpeed, ap.cornerSpeed, Math.Max(ap.cornerSpeed, ap.maxSpeed)) : 0f,
            };
            f.RangeMil = fuel.Known ? fuel.Capacity / fuel.MilBurn * fuel.Cruise : 0f;
            return f;
        }

        private static void Merge(ref AirframeFacts f, Capability c)
        {
            f.MaxAg = Math.Max(f.MaxAg, c.AgStores);
            f.AgRange = Math.Max(f.AgRange, c.AgRange);
            f.MaxAa = Math.Max(f.MaxAa, c.AaStores);
            f.AaRange = Math.Max(f.AaRange, c.AaRange);
            f.ArmRange = Math.Max(f.ArmRange, c.ArmRange);
            f.Jammer |= c.Jammer;
            f.Radome |= c.Radome;
            f.HasStandoffAg |= c.StandoffAgStores > 0;
            f.MaxVolley = Math.Max(f.MaxVolley, c.VolleyStores);
        }

        private static void ApplyOverrides()
        {
            Dictionary<string, Dictionary<string, float>> roles = DirectorTable.Table.Roles;
            if (roles == null || roles.Count == 0)
            {
                return;
            }
            for (int i = 0; i < Types.Count; i++)
            {
                AircraftDefinition def = Types[i];
                if (!roles.TryGetValue(def.unitName ?? "", out Dictionary<string, float> o) && !roles.TryGetValue(def.jsonKey ?? "", out o))
                {
                    continue;
                }
                RoleWeights w = Weights[i];
                foreach (KeyValuePair<string, float> kv in o)
                {
                    if (AirframeRoles.TryParse(kv.Key, out AirframeRole r))
                    {
                        w.Set(r, Mathf.Clamp01(kv.Value));
                    }
                    else
                    {
                        ModLog.Warn(Subsystem.Director, "director.json Roles: unknown role '" + kv.Key + "' for " + def.unitName);
                    }
                }
                Weights[i] = w;
            }
        }

        private static void Report()
        {
            var sb = new StringBuilder();
            sb.Append("Airframe roles (").Append(Types.Count).Append(" plane types):");
            for (int i = 0; i < Types.Count; i++)
            {
                AirframeFacts f = Facts[i];
                RoleWeights w = Weights[i];
                AirframeRole best = w.Best(out float bw);
                sb.Append("\n  ").Append(f.Name).Append(": ").Append(AirframeRoles.Name(best)).Append(' ').Append(F(bw))
                  .Append(" | AS ").Append(F(w.AirSuperiority)).Append(" INT ").Append(F(w.Interceptor)).Append(" SF ").Append(F(w.StrikeFighter))
                  .Append(" ATK ").Append(F(w.Attacker)).Append(" BMB ").Append(F(w.StrategicBomber)).Append(" SEAD ").Append(F(w.Sead))
                  .Append(" EW ").Append(F(w.Ew)).Append(" AWACS ").Append(F(w.Awacs))
                  .Append(" DS ").Append(F(w.DeepStrike)).Append(" ASH ").Append(F(w.AntiShip))
                  .Append(" | RCS ").Append(F(f.CleanRcs)).Append(" | A-G ").Append(f.MaxAg).Append(" A-A ").Append(f.MaxAa)
                  .Append(" | volley ").Append(f.MaxVolley).Append(" (").Append(F(w.Volley)).Append(')')
                  .Append(" | laser designators ").Append(CapabilityReader.LaserDesignatorsOf(Types[i]))
                  .Append(", turn ").Append(F(f.TurnRate)).Append(" rad/s, T/W ").Append(F(f.ThrustWeight)).Append(", cost ")
                  .Append(f.Cost.ToString("0", CultureInfo.InvariantCulture)).Append(" (x").Append(F(w.RelativeCost)).Append("), range at MIL ")
                  .Append((f.RangeMil / 1000f).ToString("0", CultureInfo.InvariantCulture)).Append(" km");

                var e = TraceEvent.Of(Subsystem.Director, TraceKind.DirRoles);
                e.A = f.Name;
                e.B = AirframeRoles.Name(best);
                e.I0 = f.MaxAg;
                e.I1 = f.MaxAa;
                e.F0 = w.AirSuperiority;
                e.F1 = w.Interceptor;
                e.F2 = w.StrikeFighter;
                e.F3 = w.Attacker;
                e.F4 = w.StrategicBomber;
                e.F5 = w.Sead;
                e.F6 = w.Ew;
                e.F7 = w.RelativeCost;
                e.F8 = f.TurnRate;
                e.F9 = f.RangeMil;
                e.F10 = w.Volley;
                TraceLog.Emit(ref e, null);
            }
            ModLog.Info(Subsystem.Director, sb.ToString());
        }

        private static string F(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);
    }
}

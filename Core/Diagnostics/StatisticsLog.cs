using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Nucleus.AI.Risk;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Statistics;
using UnityEngine;

namespace Nucleus.Core.Diagnostics
{
    /// <summary>
    /// Combat statistics for balance work (ST1): every match gets a folder <c>BepInEx\Nucleus logs\statistics\&lt;match&gt;</c> with CSV tables
    /// of munitions, guns, kills and sorties of everybody (bots, players, air defence, ships). Server only: a client computes no damage.
    /// It only watches. Vanilla credits damage to the shooter, not to the weapon, so <c>StatisticsPatches</c> keep in
    /// <see cref="Source"/> what is doing damage right now (blast, shell, laser) while vanilla works out the damage.
    /// </summary>
    internal static class StatisticsLog
    {
        /// <summary>Raise it when a column changes meaning; new columns at the end need no new number.</summary>
        private const int Format = 2; // 2: target_gone no longer holds lost locks; lost_lock, not_flown (ST4)
        private const float AirborneMeters = 5f;

        private sealed class Flight
        {
            public Aircraft Aircraft;
            public BotState Bot;
            public bool Returned;
        }

        private static readonly Dictionary<uint, Missile> InFlight = new Dictionary<uint, Missile>(64);
        private static readonly Dictionary<uint, Flight> Flights = new Dictionary<uint, Flight>(64);
        private static readonly List<uint> Gone = new List<uint>(16);
        private static readonly ConditionalWeakTable<Shockwave, object> Waves = new ConditionalWeakTable<Shockwave, object>();
        private static CombatStats _stats;
        private static StatsWriter _writer;
        private static string _started;
        private static float _nextTickAt;
        private static long _serial;

        /// <summary>What does damage right now; set and put back by the patches.</summary>
        public static DamageSource Source;

        /// <summary>The missile whose detonation vanilla works on: a big one leaves the damage to a <c>Shockwave</c>.</summary>
        public static uint Detonating;

        public static bool On => _stats != null;

        public static void Begin(string stem)
        {
            End(0);
            if (!NucleusConfig.StatisticsEnabled.Value || !Net.NetRole.IsServer)
            {
                return;
            }
            string dir = Path.Combine(ModFolder.Sub("statistics"), stem);
            _writer = new StatsWriter(dir);
            _stats = new CombatStats(Write);
            _started = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            _nextTickAt = 0f;
            _writer.Append(FileOf(StatsTable.Munitions), StatsCsv.Header(MunitionRow.Columns));
            _writer.Append(FileOf(StatsTable.Guns), StatsCsv.Header(GunRow.Columns));
            _writer.Append(FileOf(StatsTable.Kills), StatsCsv.Header(KillRow.Columns));
            _writer.Append(FileOf(StatsTable.Sorties), StatsCsv.Header(SortieRow.Columns));
            WriteMatch(double.NaN); // again at the end; this one is what a crash leaves
            ModLog.Info(Subsystem.Diagnostics, "Combat statistics in " + dir);
        }

        /// <summary>Closes the match: open rows, <c>match.csv</c> with the results, <c>summary.txt</c>.</summary>
        public static void End(double now)
        {
            if (_stats == null)
            {
                return;
            }
            try
            {
                _stats.CloseAll(now);
                WriteMatch(now);
                _writer.Replace("summary.txt", _stats.Summary.Format(Session.Mission + ", " + ModInfo.Build + ", " + (now / 60).ToString("0", CultureInfo.InvariantCulture) + " min"));
            }
            catch (Exception e)
            {
                PatchGuard.Report("StatisticsLog.End", e);
            }
            _writer.Dispose();
            if (_writer.LastError != null)
            {
                ModLog.Warn(Subsystem.Diagnostics, "Combat statistics not complete: " + _writer.LastError);
            }
            Reset();
        }

        /// <summary>Also without <see cref="End"/> nothing of the old scene is kept.</summary>
        public static void Reset()
        {
            _stats = null;
            _writer?.Dispose();
            _writer = null;
            InFlight.Clear();
            Flights.Clear();
            Source = default;
            Detonating = 0;
            _serial = 0;
        }

        /// <summary>Once a second: new and ended aircraft, munitions that vanished without a detonation, finished rows.</summary>
        public static void Tick()
        {
            if (_stats == null || Time.timeSinceLevelLoad < _nextTickAt)
            {
                return;
            }
            float dt = _nextTickAt > 0f ? Time.timeSinceLevelLoad - _nextTickAt + 1f : 0f;
            _nextTickAt = Time.timeSinceLevelLoad + 1f;
            double now = TraceLog.MissionTime;
            List<Unit> units = UnitRegistry.allUnits;
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] is Aircraft a && a != null && !a.disabled)
                {
                    Track(a, now);
                }
            }
            Gone.Clear();
            foreach (KeyValuePair<uint, Flight> pair in Flights)
            {
                Flight f = pair.Value;
                SortieRow row = _stats.SortieOf(pair.Key);
                if (row == null)
                {
                    Gone.Add(pair.Key);
                    continue;
                }
                if (f.Bot != null && f.Bot.Assignment != null)
                {
                    row.Role = MissionTypes.Name(f.Bot.Assignment.Role);
                }
                if (f.Aircraft == null || f.Aircraft.disabled)
                {
                    string outcome = f.Returned ? SortieRow.Returned : f.Aircraft == null ? SortieRow.Removed : SortieRow.Out;
                    _stats.OnSortieEnd(pair.Key, outcome, now);
                    Gone.Add(pair.Key);
                }
                else if (f.Aircraft.radarAlt > AirborneMeters)
                {
                    row.AirSeconds += dt;
                }
            }
            foreach (uint id in Gone)
            {
                Flights.Remove(id);
            }
            Gone.Clear();
            foreach (KeyValuePair<uint, Missile> pair in InFlight)
            {
                if (pair.Value == null || pair.Value.disabled)
                {
                    Gone.Add(pair.Key);
                }
            }
            foreach (uint id in Gone)
            {
                // A bomb that has released its submunitions is switched off without a detonation.
                InFlight.Remove(id);
                _stats.OnEnd(id, now, float.NaN, true);
            }
            _stats.Tick(now);
        }

        public static void OnLaunch(Missile missile, Unit owner)
        {
            if (_stats == null || missile == null || owner == null)
            {
                return;
            }
            long perf = Perf.Begin(Subsystem.Diagnostics);
            try
            {
                double now = TraceLog.MissionTime;
                uint id = missile.persistentID.Id;
                WeaponInfo info = missile.GetWeaponInfo();
                var row = new MunitionRow { Time = now, Id = id, Weapon = NameOf(info, missile.definition), Seeker = missile.GetSeekerType() };
                InFlight[id] = missile;
                if (owner is Missile parent)
                {
                    _stats.OnLaunch(row, parent.persistentID.Id);
                    return;
                }
                row.Cost = info != null ? info.costPerRound : 0f;
                row.Shooter = Describe(owner);
                row.ShooterAlt = owner.radarAlt;
                row.ShooterSpeed = owner.speed;
                if (owner is Aircraft a)
                {
                    Track(a, now);
                    BotState bot = BotRegistry.Get(a);
                    if (bot != null)
                    {
                        row.Skill = bot.Tactics.Skill;
                        row.Role = RoleOf(bot);
                    }
                }
                if (UnitRegistry.TryGetUnit(missile.targetID, out Unit target) && target != null)
                {
                    Vector3 to = target.transform.position - owner.transform.position;
                    row.Target = Describe(target);
                    row.TargetRadius = target.maxRadius;
                    row.Range = to.magnitude;
                    row.TargetAlt = target.radarAlt;
                    row.TargetSpeed = target.speed;
                    row.OffAxis = Vector3.Angle(owner.transform.forward, to);
                    if (!(target is Aircraft) && !(target is Missile))
                    {
                        CountDefence(row, target, owner.NetworkHQ);
                    }
                }
                _stats.OnLaunch(row);
            }
            finally
            {
                Perf.End(Subsystem.Diagnostics, perf);
            }
        }

        public static void OnDetonate(Missile missile)
        {
            if (_stats == null || missile == null || missile.disabled)
            {
                return;
            }
            uint id = missile.persistentID.Id;
            InFlight.Remove(id);
            // Vanilla clears targetID when a seeker loses its target, so ask for the unit the missile was fired at (ST4).
            uint firedAt = _stats.TargetOf(id);
            bool known = UnitRegistry.TryGetUnit(new PersistentID { Id = firedAt }, out Unit target) && target != null;
            _stats.OnEnd(id, TraceLog.MissionTime, known ? Vector3.Distance(missile.transform.position, target.transform.position) : float.NaN,
                known && !target.disabled, firedAt != 0 && missile.targetID.Id != firedAt);
        }

        public static void OnDamage(Unit victim, PersistentID dealerId, float amount)
        {
            if (_stats == null || victim == null || !victim.IsServer || !UnitRegistry.TryGetPersistentUnit(dealerId, out PersistentUnit dealer))
            {
                return;
            }
            float range = dealer.unit != null ? Vector3.Distance(dealer.unit.transform.position, victim.transform.position) : float.NaN;
            _stats.OnDamage(Source, Describe(dealer), Describe(victim), amount, range, TraceLog.MissionTime);
        }

        public static void OnKilled(Unit victim)
        {
            if (_stats == null || victim == null || !victim.IsServer)
            {
                return;
            }
            double now = TraceLog.MissionTime;
            if (victim is Missile)
            {
                _stats.OnIntercepted(Describe(victim), now);
                return;
            }
            if (victim is Aircraft a)
            {
                Track(a, now);
            }
            _stats.OnKilled(Describe(victim), victim is Aircraft && victim.radarAlt > AirborneMeters, victim.radarAlt, now);
        }

        public static void OnShots(Unit shooter, WeaponInfo info, int rounds)
        {
            if (_stats != null && shooter != null && info != null)
            {
                _stats.OnShots(Describe(shooter), NameOf(info, null), rounds, TraceLog.MissionTime);
            }
        }

        public static void OnReturned(Aircraft aircraft)
        {
            if (_stats != null && aircraft != null && Flights.TryGetValue(aircraft.persistentID.Id, out Flight f))
            {
                f.Returned = true;
            }
        }

        public static DamageSource Munition(uint id) => new DamageSource { Kind = DamageKind.Munition, Id = id };

        public static DamageSource Weapon(DamageKind kind, Unit shooter, WeaponInfo info)
        {
            return new DamageSource { Kind = kind, Id = shooter != null ? shooter.persistentID.Id : 0, Weapon = NameOf(info, null), Serial = ++_serial };
        }

        public static void Tag(Shockwave wave)
        {
            if (_stats != null && Detonating != 0 && !Waves.TryGetValue(wave, out _))
            {
                Waves.Add(wave, Detonating);
            }
        }

        public static uint MunitionOf(Shockwave wave) => Waves.TryGetValue(wave, out object id) ? (uint)id : 0;

        private static void Track(Aircraft a, double now)
        {
            uint id = a.persistentID.Id;
            if (id == 0 || a.NetworkHQ == null || Flights.ContainsKey(id) || _stats.SortieOf(id) != null)
            {
                return;
            }
            BotState bot = BotRegistry.Get(a);
            if (bot == null && a.Player == null)
            {
                return; // parked
            }
            Flights[id] = new Flight { Aircraft = a, Bot = bot };
            _stats.OnSortie(new SortieRow
            {
                Time = now,
                Unit = Describe(a),
                Skill = bot != null ? bot.Tactics.Skill : float.NaN,
                Role = bot != null ? RoleOf(bot) : null,
                Loadout = LoadoutOf(a),
                WeaponsValue = a.weaponManager != null ? a.weaponManager.GetCurrentValue(includeCargo: true) : 0f,
            });
        }

        private static string RoleOf(BotState bot) => MissionTypes.Name(bot.Assignment != null ? bot.Assignment.Role : bot.SpawnRole);

        private static string LoadoutOf(Aircraft a)
        {
            var sb = new StringBuilder(96);
            for (int i = 0; a.weaponStations != null && i < a.weaponStations.Count; i++)
            {
                WeaponStation s = a.weaponStations[i];
                if (s == null || s.WeaponInfo == null || s.Ammo <= 0)
                {
                    continue;
                }
                sb.Append(sb.Length > 0 ? ", " : "").Append(NameOf(s.WeaponInfo, null)).Append(" x").Append(s.Ammo);
            }
            return sb.ToString();
        }

        private static string NameOf(WeaponInfo info, UnitDefinition def)
        {
            if (info != null)
            {
                return !string.IsNullOrEmpty(info.shortName) ? info.shortName : info.weaponName;
            }
            return def != null ? def.unitName : "?";
        }

        private static StatsUnit Describe(Unit unit)
        {
            UnitDefinition def = unit.definition;
            var u = new StatsUnit
            {
                Id = unit.persistentID.Id,
                Class = ClassOf(unit),
                Faction = SideOf(unit.NetworkHQ),
                Crew = "ai",
                Value = def != null ? def.value : 0f,
            };
            if (unit is Missile m)
            {
                WeaponInfo info = m.GetWeaponInfo();
                u.Type = NameOf(info, def);
                u.Value = info != null ? info.costPerRound : u.Value;
            }
            else
            {
                u.Type = def != null ? def.unitName : unit.unitName;
                if (unit is Aircraft a)
                {
                    u.Crew = a.Player != null ? "player" : "bot";
                }
            }
            return u;
        }

        /// <summary>The dealer may be gone already: the game's register keeps its type and side.</summary>
        private static StatsUnit Describe(PersistentUnit p)
        {
            if (p.unit != null)
            {
                return Describe(p.unit);
            }
            return new StatsUnit
            {
                Id = p.id.Id,
                Type = p.definition != null ? p.definition.unitName : p.unitName,
                Class = p.definition is AircraftDefinition ? StatsClass.Aircraft : StatsClass.Other,
                Faction = SideOf(p.GetHQ()),
                Crew = p.player != null ? "player" : p.definition is AircraftDefinition ? "bot" : "ai",
                Value = p.definition != null ? p.definition.value : 0f,
            };
        }

        private static string SideOf(FactionHQ hq) => hq != null && hq.faction != null ? hq.faction.factionName : "";

        private static string ClassOf(Unit unit)
        {
            switch (unit)
            {
                case Aircraft _: return StatsClass.Aircraft;
                case Missile _: return StatsClass.Missile;
                case Ship _: return StatsClass.Ship;
            }
            bool gun = false;
            bool sam = false;
            foreach (AdStation s in AirDefenceTypes.Of(unit))
            {
                gun |= s.Class == ThreatClass.Gun;
                sam |= s.Class == ThreatClass.SamIr || s.Class == ThreatClass.SamRadar || s.Class == ThreatClass.SamOther;
            }
            if (gun || sam)
            {
                return gun && sam ? StatsClass.SamGun : gun ? StatsClass.AaGun : StatsClass.Sam;
            }
            return unit is Building ? StatsClass.Building : unit is GroundVehicle ? StatsClass.Vehicle : StatsClass.Other;
        }

        /// <summary>Units of the other side whose air defence reaches the target.</summary>
        private static void CountDefence(MunitionRow row, Unit target, FactionHQ shooterHq)
        {
            List<Unit> units = UnitRegistry.allUnits;
            Vector3 at = target.transform.position;
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || u.disabled || u is Aircraft || u is Missile || u.NetworkHQ == null || u.NetworkHQ == shooterHq)
                {
                    continue;
                }
                AdStation[] stations = AirDefenceTypes.Of(u);
                if (stations.Length == 0)
                {
                    continue;
                }
                float dist = Vector3.Distance(u.transform.position, at);
                bool gun = false, ir = false, radar = false, other = false;
                foreach (AdStation s in stations)
                {
                    if (s.Range < dist)
                    {
                        continue;
                    }
                    gun |= s.Class == ThreatClass.Gun;
                    ir |= s.Class == ThreatClass.SamIr;
                    radar |= s.Class == ThreatClass.SamRadar;
                    other |= s.Class == ThreatClass.SamOther;
                }
                row.AdGun += gun ? 1 : 0;
                row.AdIr += ir ? 1 : 0;
                row.AdRadar += radar ? 1 : 0;
                row.AdOther += other ? 1 : 0;
            }
        }

        private static void Write(StatsTable table, string line) => _writer.Append(FileOf(table), line);

        private static string FileOf(StatsTable table)
        {
            switch (table)
            {
                case StatsTable.Munitions: return "munitions.csv";
                case StatsTable.Guns: return "guns.csv";
                case StatsTable.Kills: return "kills.csv";
                default: return "sorties.csv";
            }
        }

        private static void WriteMatch(double now)
        {
            var config = new List<string>();
            NucleusConfig.ForEachNonDefault((key, value) => config.Add(key + "=" + value));
            double total = _stats.TotalDamage;
            string head = StatsCsv.Header(new[]
            {
                "format", "started_utc", "build", "game", "mission", "map_x", "map_z", "seed", "role", "cno_evil", "duration_s", "finished",
                "unknown_damage_share", "factions", "config",
            });
            string row = new StatsCsv().Add(Format).Add(_started).Add(ModInfo.Build).Add(Application.version).Add(Session.Mission)
                .Add(MapInfo.SizeX, "0").Add(MapInfo.SizeZ, "0").Add(Session.Seed).Add(Net.NetRole.Describe()).Add(CnoEvilCompat.Active ? 1 : 0)
                .Add(now, "0").Add(double.IsNaN(now) ? 0 : 1).Add(total > 0 ? _stats.UnknownDamage / total : double.NaN, "0.###")
                .Add(_stats.Summary.Factions()).Add(string.Join("|", config)).Take();
            _writer.Replace("match.csv", head + "\n" + row + "\n");
        }
    }
}

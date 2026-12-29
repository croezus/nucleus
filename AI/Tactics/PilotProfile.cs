using System.Collections.Generic;
using HarmonyLib;
using Nucleus.AI.Vanilla;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Tactics
{
    /// <summary>Per-bot skill level and loadout classification (phase 2).</summary>
    internal static class PilotProfile
    {
        private const string RoleStriker = "striker";
        private const string RoleFighter = "fighter";
        private const string RoleAwacs = "awacs";
        private const string RoleUnarmed = "unarmed";

        /// <summary>
        /// Called once at registration, before the spawn event: rolls the pilot's own skill offset and fixes the skill 0…4
        /// (<see cref="PilotSkill.Resolve"/>). The game's own value is <c>Aircraft.skill</c> (HQ-spawned AI: 1 ×
        /// <c>FactionHQ.airSkillMultiplier</c>, IL 0.34.6 <c>Spawner.SpawnAircraft</c>; otherwise the mission editor's value). The mod never
        /// writes <c>Aircraft.skill</c> or <c>bravery</c>.
        /// </summary>
        public static void AssignSkill(BotState bot)
        {
            TacticsState t = bot.Tactics;
            t.SkillRoll = Rng.Main.Range(-1f, 1f);
            t.Skill = ResolveSkill(bot);
            t.NextPreemptiveAt = Time.timeSinceLevelLoad + Rng.Main.Range(0f, 2f);
        }

        /// <summary>
        /// Live skill resolution: <c>Tactics.Skill.Override</c>, else <c>Base</c> + the game's skill shift + the pilot's offset
        /// (<see cref="TacticsState.SkillRoll"/>, only read here: this runs every frame).
        /// </summary>
        public static float ResolveSkill(BotState bot)
        {
            return PilotSkill.Resolve(
                TacticsConfig.SkillOverride != null ? TacticsConfig.SkillOverride.Value : -1f,
                TacticsConfig.SkillBase != null ? TacticsConfig.SkillBase.Value : -1f,
                TacticsConfig.SkillSpread != null ? TacticsConfig.SkillSpread.Value : 0f,
                bot.Aircraft != null ? bot.Aircraft.skill : PilotSkill.Normal,
                bot.Tactics.SkillRoll);
        }

        /// <summary>Applies live global skill slider changes to an active bot.</summary>
        public static float SyncSkill(BotState bot)
        {
            float s = ResolveSkill(bot);
            bot.Tactics.Skill = s;
            bot.Brain.Skill = s;
            return s;
        }

        /// <summary>Writes the loadout classification to the trace (after the spawn event).</summary>
        public static void TraceLoadout(BotState bot)
        {
            LoadoutInfo l = Loadout(bot, force: true);
            var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.Loadout);
            e.A = l.IsAwacs ? RoleAwacs : !l.HasWeapons ? RoleUnarmed : l.IsStriker ? RoleStriker : RoleFighter;
            e.I0 = l.AgStores;
            e.I1 = l.AaStores;
            e.F0 = l.AaRange;
            e.F1 = l.GunRange;
            e.F2 = float.NaN; // was the striker self-defence radius (shelved with the target choice, 0.16.0)
            Aircraft aircraft = bot.Aircraft;
            e.B = CountermeasureAccess.Describe(aircraft.countermeasureManager); // once per spawn
            int flares = CountermeasureAccess.Ammo(aircraft.countermeasureManager, l.FlareStation);
            bot.Tactics.FlaresMax = flares;
            e.F3 = flares;
            float jam = 0f;
            foreach (RadarJammer jammer in aircraft.GetComponentsInChildren<RadarJammer>(true))
            {
                jam += jammer.GetMaxJammingIntensity();
            }
            e.F4 = jam;
            string manifest = DescribeWeaponsManifest(aircraft);
            e.C = manifest;
            TraceLog.Emit(ref e, bot);

            bot.Scorecard.LoadoutRole = bot.SubClass != Pure.Director.AircraftSubClass.Unknown
                ? Pure.Director.AircraftSubClassifier.ShortTag(bot.SubClass)
                : e.A;
            bot.Scorecard.WeaponsManifest = manifest;
            bot.Scorecard.AgInit = l.AgStores;
            bot.Scorecard.AgLast = l.AgStores;
            bot.Scorecard.AaInit = l.AaStores;
            bot.Scorecard.AaLast = l.AaStores;
            Anomalies.OnSpawn(bot, e.A, l.AgStores, l.AaStores, manifest);
            TraceWeapons(bot);
        }

        private static string DescribeWeaponsManifest(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.weaponStations == null || aircraft.weaponStations.Count == 0)
            {
                return "";
            }
            var counts = new Dictionary<string, int>(8);
            var order = new List<string>(8);
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws == null || ws.WeaponInfo == null || ws.Ammo <= 0)
                {
                    continue;
                }
                string name = !string.IsNullOrEmpty(ws.WeaponInfo.shortName) ? ws.WeaponInfo.shortName : ws.WeaponInfo.name;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }
                if (ws.WeaponInfo.cargo && ws.Weapons != null && ws.Weapons.Count > 0
                    && ws.Weapons[0] is UnitCargo uc && uc.shownDefinition != null && !string.IsNullOrEmpty(uc.shownDefinition.unitName))
                {
                    name = name + "[" + uc.shownDefinition.unitName + "]";
                }
                if (!counts.TryGetValue(name, out int prev))
                {
                    order.Add(name);
                }
                counts[name] = prev + ws.Ammo;
            }
            if (order.Count == 0)
            {
                return "";
            }
            var sb = new System.Text.StringBuilder(64);
            for (int i = 0; i < order.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }
                string name = order[i];
                sb.Append(counts[name]).Append('x').Append(name);
            }
            return sb.ToString();
        }

        // Seeker data are private prefab fields (IL 0.35). Optional: a missing field only blanks that column of the weapon event.
        private static readonly AccessTools.FieldRef<IRSeeker, float> IrFlareRejection = RefOptional<IRSeeker, float>("flareRejectionBase");
        private static readonly AccessTools.FieldRef<IRSeeker, float> IrFlareRejectionExtra = RefOptional<IRSeeker, float>("flareRejectionExtra");
        private static readonly AccessTools.FieldRef<IRSeeker, float> IrRampStart = RefOptional<IRSeeker, float>("extraRejectionStartTime");
        private static readonly AccessTools.FieldRef<IRSeeker, float> IrRampEnd = RefOptional<IRSeeker, float>("extraRejectionEndTime");
        private static readonly AccessTools.FieldRef<ARHSeeker, RadarParams> ArhRadar = RefOptional<ARHSeeker, RadarParams>("radarParameters");
        private static readonly AccessTools.FieldRef<ARHSeeker, float> ArhJamTolerance = RefOptional<ARHSeeker, float>("jamTolerance");
        private static readonly AccessTools.FieldRef<SARHSeeker, float> SarhJamTolerance = RefOptional<SARHSeeker, float>("jamTolerance");

        private struct IrRampInfo
        {
            public bool HasRamp;
            public float Start;
            public float End;
        }

        private static readonly Dictionary<WeaponInfo, IrRampInfo> IrRampCache = new Dictionary<WeaponInfo, IrRampInfo>(32);

        /// <summary>
        /// 0.35: returns true when <paramref name="w"/> is an IR missile whose seeker ramps flare rejection
        /// (<c>flareRejectionExtra &gt; 0</c> between <c>extraRejectionStartTime</c> and <c>extraRejectionEndTime</c>).
        /// Cached per <see cref="WeaponInfo"/> for zero per-frame allocations.
        /// </summary>
        public static bool TryGetIrRamp(WeaponInfo w, out float rampStart, out float rampEnd)
        {
            rampStart = 0f;
            rampEnd = 0f;
            if (w == null)
            {
                return false;
            }
            if (!IrRampCache.TryGetValue(w, out IrRampInfo info))
            {
                info = default;
                if (w.weaponPrefab != null && w.weaponPrefab.TryGetComponent(out IRSeeker ir)
                    && IrFlareRejectionExtra != null && IrRampStart != null && IrRampEnd != null)
                {
                    float extra = IrFlareRejectionExtra(ir);
                    float start = IrRampStart(ir);
                    float end = IrRampEnd(ir);
                    if (extra > 0.01f && start > 0f && end > start)
                    {
                        info = new IrRampInfo { HasRamp = true, Start = start, End = end };
                    }
                }
                IrRampCache[w] = info;
            }
            if (!info.HasRamp)
            {
                return false;
            }
            rampStart = info.Start;
            rampEnd = info.End;
            return true;
        }

        private const string ClassGun = "gun";
        private const string ClassAa = "aa";
        private const string ClassAg = "ag";
        private const string ClassNone = "none";

        /// <summary>Weapon types already written this session (asset name).</summary>
        private static readonly HashSet<string> TracedWeapons = new HashSet<string>();

        public static void ResetScene()
        {
            TracedWeapons.Clear();
            IrRampCache.Clear();
        }

        /// <summary>
        /// One <c>weapon</c> event per weapon type per session: effectiveness, ranges, pK, the class this mod gives it and the seeker's
        /// data (flare rejection, radar parameters, jam tolerance), so the classification and the prefab values can be checked offline
        /// (<c>trace.py loadout</c>).
        /// </summary>
        private static void TraceWeapons(BotState bot)
        {
            List<WeaponStation> stations = bot.Aircraft.weaponStations;
            if (stations == null)
            {
                return;
            }
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponStation st = stations[i];
                WeaponInfo w = st != null ? st.WeaponInfo : null;
                if (w == null || !TracedWeapons.Add(w.name))
                {
                    continue;
                }
                var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.Weapon);
                e.A = w.name;
                e.I0 = st.Ammo;
                RoleIdentity role = w.effectiveness;
                e.F0 = role.antiAir;
                e.F1 = role.antiSurface;
                e.F2 = role.antiRadar;
                e.F3 = w.targetRequirements.minRange;
                e.F4 = w.targetRequirements.maxRange;
                e.F5 = w.pK;
                e.F6 = float.NaN;
                e.F7 = float.NaN;
                e.F8 = float.NaN;
                e.F9 = float.NaN;
                string seeker = "-";
                MissileSeeker ms = w.weaponPrefab != null ? w.weaponPrefab.GetComponent<MissileSeeker>() : null;
                if (ms != null)
                {
                    seeker = ms.GetType().Name;
                    if (ms is IRSeeker ir && IrFlareRejection != null)
                    {
                        e.F6 = IrFlareRejection(ir);
                    }
                    else if (ms is ARHSeeker arh)
                    {
                        if (ArhRadar != null)
                        {
                            RadarParams rp = ArhRadar(arh);
                            e.F7 = rp.maxRange;
                            e.F8 = rp.minSignal;
                        }
                        if (ArhJamTolerance != null)
                        {
                            e.F9 = ArhJamTolerance(arh);
                        }
                    }
                    else if (ms is SARHSeeker sarh && SarhJamTolerance != null)
                    {
                        e.F9 = SarhJamTolerance(sarh);
                    }
                }
                e.B = Classify(w) + ":" + seeker; // once per weapon type per session
                TraceLog.Emit(ref e, bot);
            }
        }

        /// <summary>The class <see cref="Read"/> gives a weapon (same rule).</summary>
        private static string Classify(WeaponInfo w)
        {
            if (w.cargo || w.troops || w.sling || w.jammer || w.energy)
            {
                return ClassNone;
            }
            if (w.gun)
            {
                return ClassGun;
            }
            RoleIdentity role = w.effectiveness;
            if (role.antiAir > 0f && role.antiAir >= role.antiSurface)
            {
                return ClassAa;
            }
            if (role.antiSurface > 0f || role.antiRadar > 0f || w.bomb || w.glideBomb || w.laserGuided)
            {
                return ClassAg;
            }
            return ClassNone;
        }

        private static AccessTools.FieldRef<TObject, TField> RefOptional<TObject, TField>(string field) where TObject : class
        {
            try
            {
                return AccessTools.Field(typeof(TObject), field) != null ? AccessTools.FieldRefAccess<TObject, TField>(field) : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>The bot's loadout, re-read at most every 5 s (stores are used up).</summary>
        public static LoadoutInfo Loadout(BotState bot, bool force = false)
        {
            TacticsState t = bot.Tactics;
            float now = Time.timeSinceLevelLoad;
            if (!force && now < t.NextLoadoutAt)
            {
                return t.Loadout;
            }
            t.NextLoadoutAt = now + 5f;
            LoadoutInfo l = Read(bot.Aircraft);
            t.RadomeStriker |= l.HasRadome && l.AgStores > 0; // 0.22.9 follow-up: latched, see LoadoutInfo.IsAwacs
            l.RadomeStriker = t.RadomeStriker;
            t.Loadout = l;
            if (bot.Aircraft != null && !bot.LatchedLogi)
            {
                Pure.Director.Capability cap = AI.Director.CapabilityReader.Of(bot.Aircraft);
                Pure.Director.AirframeKinematics kin = AI.Director.AirframeCatalog.KinematicsOf(bot.Aircraft.definition);
                Pure.Director.MissionType role = bot.Assignment != null ? bot.Assignment.Role : Pure.Director.MissionType.None;
                Pure.Director.AircraftSubClass refreshed = Pure.Director.AircraftSubClassifier.Classify(
                    isHelo: bot.IsCombatHelo || bot.IsTransportHelo,
                    hasCargoOrTroops: false,
                    in cap,
                    in kin,
                    assignedRole: role,
                    latchedRadomeStriker: t.RadomeStriker,
                    latchedLogi: false);
                if (refreshed != Pure.Director.AircraftSubClass.Unknown)
                {
                    bot.SubClass = refreshed;
                }
            }
            return t.Loadout;
        }

        /// <summary>
        /// Classifies stores by the weapon's own data (TECHSPEC §5: by vanilla data, not names): a gun; an air-to-air store
        /// (<c>effectiveness.antiAir</c> above zero and not below <c>antiSurface</c>); otherwise an air-to-ground store
        /// (bombs, laser-guided, anti-surface / anti-radar missiles). Cargo, troops, jammers and energy weapons are not stores here.
        /// </summary>
        private static LoadoutInfo Read(Aircraft aircraft)
        {
            var l = default(LoadoutInfo);
            CountermeasureManager cm = aircraft != null ? aircraft.countermeasureManager : null;
            l.FlareStation = CountermeasureAccess.FindStation(cm, "IR");
            l.JammerStation = CountermeasureAccess.FindStation(cm, "ARH");
            if (l.JammerStation == CountermeasureAccess.None)
            {
                l.JammerStation = CountermeasureAccess.FindStation(cm, "SARH");
            }
            l.ChaffStation = l.DecoyStation = CountermeasureAccess.None;
            if (CnoEvilCompat.Installed)
            {
                CountermeasureAccess.FindRadarStations(cm, CnoEvilCompat.IsDecoy, out l.JammerStation, out l.ChaffStation, out l.DecoyStation);
            }
            if (aircraft != null && aircraft.weaponManager != null && aircraft.weaponManager.hardpointSets != null)
            {
                HardpointSet[] sets = aircraft.weaponManager.hardpointSets;
                for (int i = 0; i < sets.Length; i++)
                {
                    if (sets[i] != null && sets[i].mount.WeaponMount != null && sets[i].mount.WeaponMount.radar)
                    {
                        l.HasRadome = true;
                        break;
                    }
                }
            }
            List<WeaponStation> stations = aircraft != null ? aircraft.weaponStations : null;
            if (stations == null)
            {
                return l;
            }
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponStation s = stations[i];
                WeaponInfo w = s != null ? s.WeaponInfo : null;
                if (w == null || s.Cargo || s.Ammo <= 0 || w.cargo || w.troops || w.sling)
                {
                    continue;
                }
                if (w.gun)
                {
                    l.GunRange = Mathf.Max(l.GunRange, w.targetRequirements.maxRange);
                    if (w.targetRequirements.maxRange >= 5000f)
                    {
                        // Long-range guided gunship cannon (e.g. VL-49 Tarantula 76 mm) is a true primary weapon.
                        l.HasWeapons = true;
                    }
                    continue;
                }
                l.HasWeapons = true;
                if (w.jammer || w.energy)
                {
                    continue;
                }
                RoleIdentity role = w.effectiveness;
                if (role.antiAir > 0f && role.antiAir >= role.antiSurface)
                {
                    l.AaStores += s.Ammo;
                    l.AaRange = Mathf.Max(l.AaRange, w.targetRequirements.maxRange);
                }
                else if (role.antiSurface > 0f || role.antiRadar > 0f || w.bomb || w.glideBomb || w.laserGuided)
                {
                    l.AgStores += s.Ammo;
                }
            }
            return l;
        }
    }
}

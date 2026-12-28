using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Nucleus.AI.Vanilla;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Collections;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.Core.Diagnostics
{
    /// <summary>
    /// Isolated telemetry tracker for local human players (<c>PilotPlayerState</c>).
    /// Never registers players in <see cref="BotRegistry"/> so no AI subsystem ever touches player aircraft.
    /// Emits <c>player_*</c> events plus <c>loadout</c>, <c>msl_launch</c>, <c>msl_gone</c>, <c>msl_alert</c>,
    /// <c>msl_end</c>, and a 4 Hz flight-recorder dump on death (<c>sub: "Player"</c>).
    /// </summary>
    internal static class PlayerTracker
    {
        private sealed class ThreatEntry
        {
            public Missile Missile;
            public uint Id;
            public string Seeker;
            public float MinDistance;
            public int FlaresAtStart;
            public float JamSeconds;
            public bool Defended;
        }

        private sealed class GunStationWatch
        {
            public WeaponStation Station;
            public string Name;
            public int LastAmmo;
        }

        private sealed class PlayerRecord
        {
            public Aircraft Aircraft;
            public Pilot Pilot;
            public PilotPlayerState State;
            public uint Id;
            public string Type;
            public string Faction;
            public string PlayerName;
            public bool IsLocal;
            public bool IsPlane;
            public string Label;

            public byte FlareStation = CountermeasureAccess.None;
            public int LastFlareAmmo = -1;
            public bool LastRadarOn;
            public bool RadarInitialized;
            public uint LastTargetId;
            public string LastWeaponName;

            public Vector3 PrevVel;
            public bool HasPrevVel;
            public PlayerAssistStats Assist;
            public GunBurstTracker GunBurst;
            public CmBurstTracker CmBurst;
            public readonly List<GunStationWatch> GunStations = new List<GunStationWatch>(4);
            public readonly List<ThreatEntry> Threats = new List<ThreatEntry>(8);
            public string LastThreatLabel;

            public readonly RingBuffer<RecorderSample> Recorder = new RingBuffer<RecorderSample>(180);
            public double NextRecorderAt;
            public double NextFightSampleAt;
            public bool DeathReported;

            public Action<Missile> OnRegisterMissileHandler;
            public Action<Missile> OnDeregisterMissileHandler;
            public Action<Aircraft.OnFlightAssistToggle> OnFlightAssistHandler;
            public Action<MissileWarning.OnMissileWarning> OnMissileWarningHandler;
            public MissileWarning SubscribedWarning;
        }

        private const string StationFlares = "Flares";
        private const string StationEcm = "ECM";
        private const string SeekerNone = "none";
        private const string TargetAlive = "alive";
        private const string TargetOut = "out";
        private const string TargetUnknown = "unknown";
        private const string OutcomeGone = "gone";
        private const string OutcomeDetonated = "detonated";
        private const string OutcomeLostLock = "lost_lock";
        private const string OutcomeDropped = "dropped";
        private const string OutcomeOwnerOut = "owner_out";

        private sealed class RefCmp : IEqualityComparer<Aircraft>
        {
            public static readonly RefCmp Instance = new RefCmp();
            public bool Equals(Aircraft x, Aircraft y) => ReferenceEquals(x, y);
            public int GetHashCode(Aircraft obj) => RuntimeHelpers.GetHashCode(obj);
        }

        private static readonly Dictionary<Aircraft, PlayerRecord> ByAircraft =
            new Dictionary<Aircraft, PlayerRecord>(RefCmp.Instance);
        private static readonly List<PlayerRecord> List = new List<PlayerRecord>(4);
        private static readonly AccessTools.FieldRef<Aircraft, float> EcmIntensityRef = InitEcmRef();

        private static AccessTools.FieldRef<Aircraft, float> InitEcmRef()
        {
            try
            {
                return AccessTools.Field(typeof(Aircraft), "ecmIntensity") != null
                    ? AccessTools.FieldRefAccess<Aircraft, float>("ecmIntensity")
                    : null;
            }
            catch
            {
                return null;
            }
        }

        private static bool IsJamming(Aircraft aircraft)
        {
            return aircraft != null && EcmIntensityRef != null && EcmIntensityRef(aircraft) > 0.05f;
        }

        public static int Count => List.Count;

        public static void OnEnter(Pilot pilot, PilotPlayerState state)
        {
            if (pilot == null || pilot.aircraft == null)
            {
                return;
            }
            Aircraft aircraft = pilot.aircraft;
            if (ByAircraft.ContainsKey(aircraft))
            {
                return;
            }
            Session.EnsureStarted();

            string type = aircraft.definition != null ? aircraft.definition.unitName : aircraft.name;
            string faction = aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null
                ? aircraft.NetworkHQ.faction.factionName : "none";
            string playerName = "player";
            bool isLocal = true;
            if (aircraft.Player != null)
            {
                isLocal = aircraft.Player.IsLocalPlayer;
                if (!string.IsNullOrEmpty(aircraft.Player.name))
                {
                    playerName = aircraft.Player.name;
                }
            }

            float now = Time.timeSinceLevelLoad;
            var rec = new PlayerRecord
            {
                Aircraft = aircraft,
                Pilot = pilot,
                State = state,
                Id = aircraft.persistentID.Id,
                Type = type,
                Faction = faction,
                PlayerName = playerName,
                IsLocal = isLocal,
                IsPlane = pilot.pilotType == Pilot.PilotType.Plane,
                Label = playerName + " (" + type + " #" + aircraft.persistentID.Id + ")",
                NextRecorderAt = now,
                NextFightSampleAt = now,
            };
            rec.Assist.Reset(!aircraft.flightAssist, now, aircraft.speed);
            if (aircraft.radar != null)
            {
                rec.LastRadarOn = aircraft.radar.activated;
                rec.RadarInitialized = true;
            }

            InitStationsAndLoadout(rec, out int aaStores, out int agStores, out float aaRange, out float gunRange, out int flares, out float jam);
            SubscribeEvents(rec);

            ByAircraft.Add(aircraft, rec);
            List.Add(rec);

            if (NucleusConfig.TracePlayers.Value)
            {
                var sp = TraceEvent.Of(Subsystem.Player, TraceKind.PlayerSpawn);
                sp.A = rec.PlayerName;
                sp.B = rec.IsPlane ? "plane" : "helo";
                sp.I0 = rec.IsLocal ? 1 : 0;
                sp.F0 = aaStores;
                sp.F1 = agStores;
                sp.F2 = flares;
                sp.F3 = jam;
                sp.F4 = aircraft.RCS;
                Emit(ref sp, rec);

                var lo = TraceEvent.Of(Subsystem.Player, TraceKind.Loadout);
                lo.A = "player";
                lo.B = CountermeasureAccess.Describe(aircraft.countermeasureManager);
                lo.I0 = agStores;
                lo.I1 = aaStores;
                lo.F0 = aaRange;
                lo.F1 = gunRange;
                lo.F2 = float.NaN;
                lo.F3 = flares;
                lo.F4 = jam;
                Emit(ref lo, rec);
            }
            ModLog.Info(Subsystem.Player, "Player " + rec.Label + " [" + rec.Faction + "] registered.");
        }

        public static void OnLeave(PilotPlayerState state)
        {
            if (state == null)
            {
                return;
            }
            for (int i = List.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(List[i].State, state))
                {
                    Unregister(List[i]);
                }
            }
        }

        public static void OnAircraftDestroyed(Aircraft aircraft)
        {
            if ((object)aircraft == null)
            {
                return;
            }
            if (ByAircraft.TryGetValue(aircraft, out PlayerRecord rec))
            {
                Unregister(rec);
            }
        }

        /// <summary>Picks up any active player aircraft on ScriptEngine mid-mission reload.</summary>
        public static void RescanExisting()
        {
            foreach (Aircraft aircraft in UnityEngine.Object.FindObjectsByType<Aircraft>(FindObjectsSortMode.None))
            {
                if (aircraft.pilots == null || aircraft.pilots.Length == 0)
                {
                    continue;
                }
                Pilot pilot = aircraft.pilots[0];
                if (pilot != null && pilot.currentState is PilotPlayerState playerState)
                {
                    OnEnter(pilot, playerState);
                }
            }
        }

        public static void Reset()
        {
            for (int i = List.Count - 1; i >= 0; i--)
            {
                UnsubscribeEvents(List[i]);
            }
            List.Clear();
            ByAircraft.Clear();
        }

        /// <summary>Per FixedUpdate from <see cref="Components.NucleusRunner"/>.</summary>
        public static void Tick()
        {
            if (List.Count == 0)
            {
                return;
            }
            double nowD = Time.timeSinceLevelLoad;
            float now = (float)nowD;
            float dt = Time.fixedDeltaTime;
            bool enabled = NucleusConfig.TracePlayers.Value;
            double recInterval = 1.0 / Mathf.Max(1f, NucleusConfig.RecorderHz.Value);

            for (int i = List.Count - 1; i >= 0; i--)
            {
                PlayerRecord rec = List[i];
                try
                {
                    TickPlayer(rec, nowD, now, dt, recInterval, enabled);
                }
                catch (Exception e)
                {
                    PatchGuard.Report("PlayerTracker.Tick", e, rec.Aircraft);
                }
            }
        }

        private static void TickPlayer(PlayerRecord rec, double nowD, float now, float dt, double recInterval, bool enabled)
        {
            Aircraft aircraft = rec.Aircraft;
            if (aircraft == null)
            {
                Unregister(rec);
                return;
            }
            Pilot pilot = rec.Pilot;

            if (!rec.DeathReported)
            {
                string reason = OutReason(aircraft, pilot == null ? null : pilot);
                if (reason != null)
                {
                    ReportDeath(rec, reason);
                    return;
                }
            }
            if (rec.DeathReported || pilot == null)
            {
                return;
            }

            Vector3 vel = aircraft.rb != null ? aircraft.rb.linearVelocity : aircraft.transform.forward * aircraft.speed;
            Vector3 localVel = Quaternion.Inverse(aircraft.transform.rotation) * vel;
            float aoa = PlayerTelemetry.AlphaDeg(localVel.y, localVel.z);
            float turnRate = rec.HasPrevVel ? PlayerTelemetry.TurnRateDegPerSec(V(rec.PrevVel), V(vel), dt) : 0f;
            rec.PrevVel = vel;
            rec.HasPrevVel = true;

            rec.Assist.Step(V(vel), aoa);

            // Sync & update incoming missile threats
            UpdateThreats(rec, dt, enabled);

            // Resolve primary target or nearest enemy aircraft
            Unit focusTarget = ResolveFocusTarget(rec, out float focusRange, out float nearestEnemyRange);

            if (enabled)
            {
                CheckTargetAndWeaponChanges(rec, focusTarget);
                CheckRadarToggle(rec, focusTarget, focusRange);
                CheckGunBursts(rec, now, focusTarget, aoa);
                CheckCountermeasures(rec, now, dt);
            }

            // 4 Hz flight recorder ring buffer
            if (nowD >= rec.NextRecorderAt)
            {
                rec.NextRecorderAt = nowD + recInterval;
                SampleRecorder(rec, nowD, focusTarget);
            }

            // Fight telemetry (2 Hz WVR/defend, 0.5 Hz BVR)
            if (enabled && nowD >= rec.NextFightSampleAt)
            {
                string phase = PlayerTelemetry.ClassifyPhase(nearestEnemyRange, rec.Threats.Count > 0);
                float interval = PlayerTelemetry.SampleInterval(phase, NucleusConfig.PlayerFightHz.Value);
                if (!float.IsNaN(interval))
                {
                    rec.NextFightSampleAt = nowD + interval;
                    EmitFightSamples(rec, phase, focusTarget, vel, aoa, turnRate);
                }
                else
                {
                    rec.NextFightSampleAt = nowD + 1.0;
                }
            }
        }

        // ---------------------------------------------------------------- setup & events

        private static void InitStationsAndLoadout(PlayerRecord rec, out int aaStores, out int agStores,
            out float aaRange, out float gunRange, out int flares, out float jam)
        {
            Aircraft aircraft = rec.Aircraft;
            aaStores = 0;
            agStores = 0;
            aaRange = 0f;
            gunRange = 0f;
            rec.GunStations.Clear();

            List<WeaponStation> stations = aircraft.weaponStations;
            if (stations != null)
            {
                for (int i = 0; i < stations.Count; i++)
                {
                    WeaponStation st = stations[i];
                    WeaponInfo info = st != null ? st.WeaponInfo : null;
                    if (info == null)
                    {
                        continue;
                    }
                    bool isGun = info.gun;
                    if (isGun)
                    {
                        rec.GunStations.Add(new GunStationWatch
                        {
                            Station = st,
                            Name = !string.IsNullOrEmpty(info.shortName) ? info.shortName : info.name,
                            LastAmmo = st.Ammo,
                        });
                        if (info.targetRequirements.maxRange > gunRange)
                        {
                            gunRange = info.targetRequirements.maxRange;
                        }
                    }
                    else
                    {
                        RoleIdentity eff = info.effectiveness;
                        if (eff.antiAir >= eff.antiSurface && eff.antiAir > 0.05f)
                        {
                            aaStores += st.Ammo;
                            if (info.targetRequirements.maxRange > aaRange)
                            {
                                aaRange = info.targetRequirements.maxRange;
                            }
                        }
                        else if (eff.antiSurface > 0.05f || eff.antiRadar > 0.05f)
                        {
                            agStores += st.Ammo;
                        }
                    }
                }
            }

            rec.FlareStation = CountermeasureAccess.FindStation(aircraft.countermeasureManager, "IR");
            flares = CountermeasureAccess.Ammo(aircraft.countermeasureManager, rec.FlareStation);
            rec.LastFlareAmmo = flares;

            jam = 0f;
            foreach (RadarJammer j in aircraft.GetComponentsInChildren<RadarJammer>(true))
            {
                jam += j.GetMaxJammingIntensity();
            }
        }

        private static void SubscribeEvents(PlayerRecord rec)
        {
            Aircraft aircraft = rec.Aircraft;
            rec.OnRegisterMissileHandler = m => OnOwnMissileLaunch(rec, m);
            rec.OnDeregisterMissileHandler = m => OnOwnMissileGone(rec, m);
            rec.OnFlightAssistHandler = ev => OnFlightAssistToggle(rec, ev.enabled);
            aircraft.onRegisterMissile += rec.OnRegisterMissileHandler;
            aircraft.onDeregisterMissile += rec.OnDeregisterMissileHandler;
            aircraft.onSetFlightAssist += rec.OnFlightAssistHandler;

            MissileWarning mw = aircraft.GetMissileWarningSystem();
            if (mw != null)
            {
                rec.SubscribedWarning = mw;
                rec.OnMissileWarningHandler = ev => OnMissileAlert(rec, ev.missile);
                mw.onMissileWarning += rec.OnMissileWarningHandler;
            }
        }

        private static void UnsubscribeEvents(PlayerRecord rec)
        {
            if (rec.Aircraft != null)
            {
                if (rec.OnRegisterMissileHandler != null) rec.Aircraft.onRegisterMissile -= rec.OnRegisterMissileHandler;
                if (rec.OnDeregisterMissileHandler != null) rec.Aircraft.onDeregisterMissile -= rec.OnDeregisterMissileHandler;
                if (rec.OnFlightAssistHandler != null) rec.Aircraft.onSetFlightAssist -= rec.OnFlightAssistHandler;
            }
            if (rec.SubscribedWarning != null && rec.OnMissileWarningHandler != null)
            {
                rec.SubscribedWarning.onMissileWarning -= rec.OnMissileWarningHandler;
            }
            rec.OnRegisterMissileHandler = null;
            rec.OnDeregisterMissileHandler = null;
            rec.OnFlightAssistHandler = null;
            rec.OnMissileWarningHandler = null;
            rec.SubscribedWarning = null;
        }

        // ---------------------------------------------------------------- event handlers

        private static void OnOwnMissileLaunch(PlayerRecord rec, Missile missile)
        {
            if (!NucleusConfig.TracePlayers.Value || missile == null || rec.Aircraft == null)
            {
                return;
            }
            try
            {
                Aircraft aircraft = rec.Aircraft;
                WeaponInfo info = missile.GetWeaponInfo();
                string weapon = info != null ? info.shortName : null;
                string seeker = missile.GetSeekerType();

                Unit target = null;
                bool hasTarget = UnitRegistry.TryGetUnit(missile.targetID, out target) && target != null;

                // Standard msl_launch so trace.py missiles & dogfight link player launches automatically
                var ml = TraceEvent.Of(Subsystem.Player, TraceKind.MissileLaunch);
                ml.A = seeker;
                ml.B = weapon;
                ml.I0 = missile.persistentID.Id;
                ml.I1 = missile.targetID.Id;
                ml.F1 = aircraft.radarAlt;
                ml.F4 = info != null ? info.targetRequirements.maxRange : float.NaN;
                if (hasTarget)
                {
                    Vector3 toTarget = target.transform.position - aircraft.transform.position;
                    ml.F0 = toTarget.magnitude;
                    ml.F2 = target.radarAlt;
                    ml.F3 = Vector3.Angle(target.transform.forward, toTarget);
                    ml.F5 = Vector3.Angle(aircraft.transform.forward, toTarget);
                }
                else
                {
                    ml.F0 = ml.F2 = ml.F3 = float.NaN;
                }
                Emit(ref ml, rec);

                // Detailed player_launch with HOBS angle, closure, own/target speed, G, AoA
                Vector3 ownVel = aircraft.rb != null ? aircraft.rb.linearVelocity : aircraft.transform.forward * aircraft.speed;
                Vector3 localVel = Quaternion.Inverse(aircraft.transform.rotation) * ownVel;
                float aoa = PlayerTelemetry.AlphaDeg(localVel.y, localVel.z);

                var pl = TraceEvent.Of(Subsystem.Player, TraceKind.PlayerLaunch);
                pl.A = weapon;
                pl.B = seeker;
                pl.I0 = missile.persistentID.Id;
                pl.I1 = missile.targetID.Id;
                pl.F4 = aircraft.GlobalPosition().y;
                pl.F6 = aircraft.speed;
                pl.F8 = rec.Pilot != null ? rec.Pilot.gForce : aircraft.gForce;
                pl.F9 = aoa;
                if (hasTarget)
                {
                    Vector3 toTarget = target.transform.position - aircraft.transform.position;
                    float dist = toTarget.magnitude;
                    Vector3 tgtVel = target.rb != null ? target.rb.linearVelocity : target.transform.forward * target.speed;
                    float closure = dist > 1f ? Vector3.Dot(ownVel - tgtVel, toTarget / dist) : 0f;
                    pl.F0 = dist;
                    pl.F1 = closure;
                    pl.F2 = Vector3.Angle(aircraft.transform.forward, toTarget);
                    pl.F3 = Vector3.Angle(target.transform.forward, toTarget);
                    pl.F5 = target.GlobalPosition().y;
                    pl.F7 = target.speed;
                }
                else
                {
                    pl.F0 = pl.F1 = pl.F2 = pl.F3 = pl.F5 = pl.F7 = float.NaN;
                }
                Emit(ref pl, rec);
            }
            catch (Exception e)
            {
                PatchGuard.Report("PlayerTracker.OnOwnMissileLaunch", e, rec.Aircraft);
            }
        }

        private static void OnOwnMissileGone(PlayerRecord rec, Missile missile)
        {
            if (!NucleusConfig.TracePlayers.Value || missile == null)
            {
                return;
            }
            try
            {
                var e = TraceEvent.Of(Subsystem.Player, TraceKind.MissileGone);
                e.A = missile.GetSeekerType();
                e.I0 = missile.persistentID.Id;
                e.I1 = missile.targetID.Id;
                e.F0 = missile.timeSinceSpawn;
                e.F1 = float.NaN;
                e.F2 = missile.speed;
                e.F3 = AI.Terrain.TerrainMap.HeightAbove(missile.GlobalPosition());
                if (!UnitRegistry.TryGetUnit(missile.targetID, out Unit target) || (object)target == null)
                {
                    e.B = missile.targetID.Id != 0 ? TargetOut : TargetUnknown;
                }
                else if (target == null || target.disabled)
                {
                    e.B = TargetOut;
                }
                else
                {
                    e.B = TargetAlive;
                    e.F1 = Vector3.Distance(missile.transform.position, target.transform.position);
                }
                Emit(ref e, rec);
            }
            catch (Exception ex)
            {
                PatchGuard.Report("PlayerTracker.OnOwnMissileGone", ex, rec.Aircraft);
            }
        }

        private static void OnFlightAssistToggle(PlayerRecord rec, bool enabledNow)
        {
            if (!NucleusConfig.TracePlayers.Value || rec.Aircraft == null)
            {
                return;
            }
            try
            {
                bool nowOff = !enabledNow;
                if (nowOff == rec.Assist.Off)
                {
                    return;
                }
                Aircraft aircraft = rec.Aircraft;
                float now = Time.timeSinceLevelLoad;
                rec.Assist.OnToggle(nowOff, now, aircraft.speed,
                    out float held, out float turnRate, out float dSpeed, out float maxAoa);

                Vector3 vel = aircraft.rb != null ? aircraft.rb.linearVelocity : aircraft.transform.forward * aircraft.speed;
                Vector3 localVel = Quaternion.Inverse(aircraft.transform.rotation) * vel;
                float aoa = PlayerTelemetry.AlphaDeg(localVel.y, localVel.z);
                Unit focus = ResolveFocusTarget(rec, out float range, out _);

                var e = TraceEvent.Of(Subsystem.Player, TraceKind.PlayerAssist);
                e.A = nowOff ? "off" : "on";
                e.B = focus != null && focus.definition != null ? focus.definition.unitName : "-";
                e.I0 = focus != null ? focus.persistentID.Id : 0;
                e.I1 = rec.Threats.Count;
                e.F0 = aircraft.speed;
                e.F1 = aircraft.GlobalPosition().y;
                e.F2 = aircraft.radarAlt;
                e.F3 = rec.Pilot != null ? rec.Pilot.gForce : aircraft.gForce;
                e.F4 = aoa;
                e.F5 = held;
                e.F6 = turnRate;
                e.F7 = dSpeed;
                e.F8 = maxAoa;
                e.F9 = range;
                Emit(ref e, rec);
            }
            catch (Exception ex)
            {
                PatchGuard.Report("PlayerTracker.OnFlightAssistToggle", ex, rec.Aircraft);
            }
        }

        private static void OnMissileAlert(PlayerRecord rec, Missile missile)
        {
            if (missile == null || rec.Aircraft == null || missile.targetID != rec.Aircraft.persistentID)
            {
                return;
            }
            for (int i = 0; i < rec.Threats.Count; i++)
            {
                if (ReferenceEquals(rec.Threats[i].Missile, missile))
                {
                    return;
                }
            }
            try
            {
                Vector3 to = missile.transform.position - rec.Aircraft.transform.position;
                float dist = to.magnitude;
                float offNose = Vector3.Angle(rec.Aircraft.transform.forward, to);
                string seeker = missile.GetSeekerType() ?? "?";
                int flares = CountermeasureAccess.Ammo(rec.Aircraft.countermeasureManager, rec.FlareStation);

                rec.Threats.Add(new ThreatEntry
                {
                    Missile = missile,
                    Id = missile.persistentID.Id,
                    Seeker = seeker,
                    MinDistance = dist,
                    FlaresAtStart = flares,
                });
                WeaponInfo info = missile.GetWeaponInfo();
                rec.LastThreatLabel = info != null && !string.IsNullOrEmpty(info.shortName) ? info.shortName : seeker;

                if (NucleusConfig.TracePlayers.Value)
                {
                    var e = TraceEvent.Of(Subsystem.Player, TraceKind.MissileAlert);
                    e.A = seeker;
                    e.B = "player";
                    e.I0 = missile.persistentID.Id;
                    e.I1 = 0;
                    e.F0 = dist;
                    e.F1 = 0f;
                    e.F2 = offNose;
                    Emit(ref e, rec);
                }
            }
            catch (Exception ex)
            {
                PatchGuard.Report("PlayerTracker.OnMissileAlert", ex, rec.Aircraft);
            }
        }

        // ---------------------------------------------------------------- per-tick monitors

        private static void UpdateThreats(PlayerRecord rec, float dt, bool enabled)
        {
            Aircraft aircraft = rec.Aircraft;
            // Sync any known missiles missed by the event
            MissileWarning mw = aircraft.GetMissileWarningSystem();
            if (mw != null && mw.knownMissiles != null)
            {
                for (int i = 0; i < mw.knownMissiles.Count; i++)
                {
                    Missile m = mw.knownMissiles[i];
                    if (m != null && !m.disabled && m.targetID == aircraft.persistentID)
                    {
                        OnMissileAlert(rec, m);
                    }
                }
            }

            bool jamming = IsJamming(aircraft);
            for (int i = rec.Threats.Count - 1; i >= 0; i--)
            {
                ThreatEntry th = rec.Threats[i];
                Missile m = th.Missile;
                if (m == null || m.disabled || m.targetID != aircraft.persistentID)
                {
                    if (enabled)
                    {
                        EmitThreatEnd(rec, th, null);
                    }
                    rec.Threats.RemoveAt(i);
                    continue;
                }
                float d = Vector3.Distance(m.transform.position, aircraft.transform.position);
                if (d < th.MinDistance)
                {
                    th.MinDistance = d;
                }
                if (jamming)
                {
                    th.JamSeconds += dt;
                    th.Defended = true;
                }
                if (aircraft.countermeasureTrigger)
                {
                    th.Defended = true;
                }
            }
        }

        private static void EmitThreatEnd(PlayerRecord rec, ThreatEntry th, string forcedOutcome)
        {
            Aircraft aircraft = rec.Aircraft;
            Missile m = th.Missile;
            string outcome = forcedOutcome;
            if (outcome == null)
            {
                if (m == null) outcome = OutcomeGone;
                else if (m.disabled) outcome = OutcomeDetonated;
                else if (aircraft != null && m.targetID != aircraft.persistentID) outcome = OutcomeLostLock;
                else outcome = OutcomeDropped;
            }
            int flaresNow = aircraft != null ? CountermeasureAccess.Ammo(aircraft.countermeasureManager, rec.FlareStation) : -1;
            var e = TraceEvent.Of(Subsystem.Player, TraceKind.MissileEnd);
            e.A = outcome;
            e.B = "player";
            e.I0 = th.Id;
            e.F0 = th.MinDistance;
            e.F1 = m != null ? m.timeSinceSpawn : float.NaN;
            e.F2 = th.FlaresAtStart >= 0 && flaresNow >= 0 ? Math.Max(0, th.FlaresAtStart - flaresNow) : float.NaN;
            e.F3 = th.JamSeconds;
            e.F4 = th.Defended ? 1f : 0f;
            Emit(ref e, rec);
        }

        private static void CheckTargetAndWeaponChanges(PlayerRecord rec, Unit focusTarget)
        {
            Aircraft aircraft = rec.Aircraft;
            WeaponManager wm = aircraft.weaponManager;
            if (wm == null)
            {
                return;
            }

            // Locked target change
            List<Unit> list = wm.GetTargetList();
            Unit locked = (list != null && list.Count > 0) ? list[0] : (rec.Pilot != null ? rec.Pilot.GetPrimaryTarget() : null);
            uint lockedId = locked != null ? locked.persistentID.Id : 0;
            if (lockedId != rec.LastTargetId)
            {
                rec.LastTargetId = lockedId;
                var e = TraceEvent.Of(Subsystem.Player, TraceKind.PlayerTarget);
                e.A = "target";
                e.B = locked != null && locked.definition != null ? locked.definition.unitName : "none";
                e.I0 = lockedId;
                e.I1 = list != null ? list.Count : (lockedId != 0 ? 1 : 0);
                if (locked != null)
                {
                    Vector3 to = locked.transform.position - aircraft.transform.position;
                    e.F0 = to.magnitude;
                    e.F1 = Vector3.Angle(aircraft.transform.forward, to);
                    e.F2 = Vector3.Angle(locked.transform.forward, to);
                    e.F3 = locked.GlobalPosition().y - aircraft.GlobalPosition().y;
                }
                else
                {
                    e.F0 = e.F1 = e.F2 = e.F3 = float.NaN;
                }
                Emit(ref e, rec);
            }

            // Weapon station switch
            WeaponStation st = wm.currentWeaponStation;
            string wName = st != null && st.WeaponInfo != null
                ? (!string.IsNullOrEmpty(st.WeaponInfo.shortName) ? st.WeaponInfo.shortName : st.WeaponInfo.name)
                : null;
            if (wName != rec.LastWeaponName)
            {
                rec.LastWeaponName = wName;
                var e = TraceEvent.Of(Subsystem.Player, TraceKind.PlayerTarget);
                e.A = "weapon";
                e.B = wName ?? "none";
                e.I0 = focusTarget != null ? focusTarget.persistentID.Id : 0;
                e.I1 = st != null ? st.Ammo : 0;
                e.F0 = e.F1 = e.F2 = e.F3 = float.NaN;
                Emit(ref e, rec);
            }
        }

        private static void CheckRadarToggle(PlayerRecord rec, Unit focusTarget, float focusRange)
        {
            Aircraft aircraft = rec.Aircraft;
            if (aircraft.radar == null)
            {
                return;
            }
            bool on = aircraft.radar.activated;
            if (!rec.RadarInitialized)
            {
                rec.LastRadarOn = on;
                rec.RadarInitialized = true;
                return;
            }
            if (on != rec.LastRadarOn)
            {
                rec.LastRadarOn = on;
                var e = TraceEvent.Of(Subsystem.Player, TraceKind.PlayerRadar);
                e.A = on ? "on" : "off";
                e.I0 = focusTarget != null ? focusTarget.persistentID.Id : 0;
                e.F0 = focusRange;
                e.F1 = aircraft.GlobalPosition().y;
                e.F2 = aircraft.speed;
                Emit(ref e, rec);
            }
        }

        private static void CheckGunBursts(PlayerRecord rec, float now, Unit focusTarget, float aoa)
        {
            Aircraft aircraft = rec.Aircraft;
            uint tgtId = focusTarget != null ? focusTarget.persistentID.Id : 0;
            float range = float.NaN;
            float ata = float.NaN;
            float closure = float.NaN;
            float tgtSpeed = float.NaN;
            Vector3 ownVel = aircraft.rb != null ? aircraft.rb.linearVelocity : aircraft.transform.forward * aircraft.speed;
            if (focusTarget != null)
            {
                Vector3 to = focusTarget.transform.position - aircraft.transform.position;
                range = to.magnitude;
                ata = Vector3.Angle(aircraft.transform.forward, to);
                Vector3 tgtVel = focusTarget.rb != null ? focusTarget.rb.linearVelocity : focusTarget.transform.forward * focusTarget.speed;
                closure = range > 1f ? Vector3.Dot(ownVel - tgtVel, to / range) : 0f;
                tgtSpeed = focusTarget.speed;
            }
            float g = rec.Pilot != null ? rec.Pilot.gForce : aircraft.gForce;

            for (int i = 0; i < rec.GunStations.Count; i++)
            {
                GunStationWatch gw = rec.GunStations[i];
                if (gw.Station == null)
                {
                    continue;
                }
                int ammo = gw.Station.Ammo;
                int delta = gw.LastAmmo - ammo;
                gw.LastAmmo = ammo;
                if (delta > 0)
                {
                    if (rec.GunBurst.RecordShot(now, gw.Name, tgtId, delta, range, ata, closure, aircraft.speed, tgtSpeed, g, aoa, out GunBurstSummary flushed))
                    {
                        EmitGunBurst(rec, in flushed);
                    }
                }
            }

            if (rec.GunBurst.TryFlushIdle(now, out GunBurstSummary idle))
            {
                EmitGunBurst(rec, in idle);
            }
        }

        private static void EmitGunBurst(PlayerRecord rec, in GunBurstSummary s)
        {
            var e = TraceEvent.Of(Subsystem.Player, TraceKind.PlayerGuns);
            e.A = s.Weapon;
            e.B = "burst";
            e.I0 = s.TargetId;
            e.I1 = s.Rounds;
            e.F0 = s.Duration;
            e.F1 = s.StartRange;
            e.F2 = s.MinRange;
            e.F3 = s.StartAta;
            e.F4 = s.MinAta;
            e.F5 = s.Closure;
            e.F6 = s.OwnSpeed;
            e.F7 = s.TargetSpeed;
            e.F8 = s.G;
            e.F9 = s.Aoa;
            Emit(ref e, rec);
        }

        private static void CheckCountermeasures(PlayerRecord rec, float now, float dt)
        {
            Aircraft aircraft = rec.Aircraft;
            int flaresNow = CountermeasureAccess.Ammo(aircraft.countermeasureManager, rec.FlareStation);
            int flareDelta = (rec.LastFlareAmmo >= 0 && flaresNow >= 0 && flaresNow < rec.LastFlareAmmo)
                ? rec.LastFlareAmmo - flaresNow : 0;
            if (flaresNow >= 0)
            {
                rec.LastFlareAmmo = flaresNow;
            }
            bool ecmOn = IsJamming(aircraft);

            if (flareDelta > 0 || ecmOn)
            {
                string station = flareDelta > 0 ? StationFlares : StationEcm;
                ThreatEntry nearest = NearestThreat(rec, out float mslDist, out float mslTti, out float beamErr);
                ControlInputs inp = aircraft.GetInputs();
                float throttle = inp != null ? inp.throttle : float.NaN;
                float g = rec.Pilot != null ? rec.Pilot.gForce : aircraft.gForce;

                if (rec.CmBurst.Record(now, station, nearest != null ? nearest.Seeker : SeekerNone,
                    nearest != null ? nearest.Id : 0, flareDelta, mslDist, mslTti, beamErr,
                    throttle, g, aircraft.speed, aircraft.GlobalPosition().y, out CmBurstSummary flushed))
                {
                    EmitCmBurst(rec, in flushed);
                }
            }
            else if (rec.CmBurst.TryFlushIdle(now, out CmBurstSummary idle))
            {
                EmitCmBurst(rec, in idle);
            }
        }

        private static void EmitCmBurst(PlayerRecord rec, in CmBurstSummary s)
        {
            var e = TraceEvent.Of(Subsystem.Player, TraceKind.PlayerCm);
            e.A = s.Station;
            e.B = s.Seeker;
            e.I0 = s.MissileId;
            e.I1 = s.Used;
            e.F0 = s.Duration;
            e.F1 = s.MissileDist;
            e.F2 = s.MissileTti;
            e.F3 = s.BeamErr;
            e.F4 = s.MinThrottle;
            e.F5 = s.MaxG;
            e.F6 = s.Speed;
            e.F7 = s.Alt;
            Emit(ref e, rec);
        }

        private static void EmitFightSamples(PlayerRecord rec, string phase, Unit focusTarget, Vector3 ownVel, float aoa, float turnRate)
        {
            Aircraft aircraft = rec.Aircraft;
            ControlInputs inp = aircraft.GetInputs();
            float throttle = inp != null ? inp.throttle : float.NaN;
            float brake = inp != null ? inp.brake : 0f;
            float g = rec.Pilot != null ? rec.Pilot.gForce : aircraft.gForce;
            GlobalPosition pos = aircraft.GlobalPosition();

            ThreatEntry nearestMsl = NearestThreat(rec, out float mslDist, out _, out _);

            float range = float.NaN;
            float closure = float.NaN;
            float ata = float.NaN;
            float hisAta = float.NaN;
            float dAlt = float.NaN;
            uint tgtId = 0;

            if (focusTarget != null)
            {
                tgtId = focusTarget.persistentID.Id;
                Vector3 to = focusTarget.transform.position - aircraft.transform.position;
                range = to.magnitude;
                Vector3 tgtVel = focusTarget.rb != null ? focusTarget.rb.linearVelocity : focusTarget.transform.forward * focusTarget.speed;
                closure = range > 1f ? Vector3.Dot(ownVel - tgtVel, to / range) : 0f;
                ata = Vector3.Angle(aircraft.transform.forward, to);
                hisAta = Vector3.Angle(focusTarget.transform.forward, -to);
                dAlt = focusTarget.GlobalPosition().y - pos.y;
            }

            var pf = TraceEvent.Of(Subsystem.Player, TraceKind.PlayerFight);
            pf.A = phase;
            pf.B = PlayerTelemetry.FlagsLabel(aircraft.flightAssist, brake);
            pf.I0 = tgtId;
            pf.I1 = nearestMsl != null ? nearestMsl.Id : 0;
            pf.F0 = pos.y;
            pf.F1 = aircraft.radarAlt;
            pf.F2 = aircraft.speed;
            pf.F3 = g;
            pf.F4 = aoa;
            pf.F5 = turnRate;
            pf.F6 = throttle;
            pf.F7 = range;
            pf.F8 = closure;
            pf.F9 = ata;
            Emit(ref pf, rec);

            // Companion stick & control snapshot in WVR / missile defence
            if (phase == PlayerTelemetry.PhaseWvr || phase == PlayerTelemetry.PhaseDefend)
            {
                var pc = TraceEvent.Of(Subsystem.Player, TraceKind.PlayerCtrl);
                pc.A = phase;
                pc.I0 = tgtId;
                pc.F0 = inp != null ? inp.pitch : float.NaN;
                pc.F1 = inp != null ? inp.roll : float.NaN;
                pc.F2 = inp != null ? inp.yaw : float.NaN;
                pc.F3 = throttle;
                pc.F4 = brake;
                pc.F5 = inp != null ? inp.customAxis1 : float.NaN;
                pc.F6 = ownVel.y;
                pc.F7 = hisAta;
                pc.F8 = dAlt;
                pc.F9 = mslDist;
                Emit(ref pc, rec);
            }
        }

        // ---------------------------------------------------------------- recorder & lifecycle

        private static void SampleRecorder(PlayerRecord rec, double now, Unit focusTarget)
        {
            if (!NucleusConfig.RecorderEnabled.Value)
            {
                return;
            }
            Aircraft aircraft = rec.Aircraft;
            GlobalPosition pos = aircraft.GlobalPosition();
            var s = new RecorderSample
            {
                Time = now,
                X = pos.x,
                Y = pos.y,
                Z = pos.z,
                Speed = aircraft.speed,
                RadarAlt = aircraft.radarAlt,
                G = rec.Pilot != null ? rec.Pilot.gForce : aircraft.gForce,
                Fuel = aircraft.GetFuelLevel(),
                AttackMode = -1,
                EvadeMode = -1,
                BrainMode = -1,
                TargetId = focusTarget != null ? focusTarget.persistentID.Id : 0,
                TargetRange = float.NaN,
                TargetAspect = float.NaN,
                NearestMissile = Recorder.NearestMissile(aircraft, pos),
            };
            if (focusTarget != null)
            {
                Vector3 to = focusTarget.GlobalPosition() - pos;
                s.TargetRange = to.magnitude;
                s.TargetAspect = Vector3.Angle(focusTarget.transform.forward, to);
            }
            int capacity = Mathf.Max(1, Mathf.RoundToInt(NucleusConfig.RecorderSeconds.Value * NucleusConfig.RecorderHz.Value));
            rec.Recorder.Resize(capacity);
            rec.Recorder.Add(in s);
        }

        private static void DumpRecorder(PlayerRecord rec, string reason)
        {
            if (!NucleusConfig.RecorderEnabled.Value || !NucleusConfig.TracePlayers.Value || rec.Recorder.Count == 0)
            {
                return;
            }
            long id = Recorder.NextDumpId();
            var header = TraceEvent.Of(Subsystem.Player, TraceKind.RecorderDump);
            header.A = reason;
            header.I0 = id;
            header.I1 = rec.Recorder.Count;
            Emit(ref header, rec);

            for (int i = 0; i < rec.Recorder.Count; i++)
            {
                ref readonly RecorderSample s = ref rec.Recorder[i];
                var e = TraceEvent.Of(Subsystem.Player, TraceKind.Sample);
                e.Time = s.Time;
                e.A = "player";
                e.B = "-";
                e.I0 = id;
                e.I1 = s.TargetId;
                e.F0 = s.X;
                e.F1 = s.Y;
                e.F2 = s.Z;
                e.F3 = s.Speed;
                e.F4 = s.RadarAlt;
                e.F5 = s.G;
                e.F6 = s.Fuel;
                e.F7 = s.TargetRange;
                e.F8 = s.TargetAspect;
                e.F9 = s.NearestMissile;
                Emit(ref e, rec, keepTime: true);
            }
        }

        private static void ReportDeath(PlayerRecord rec, string reason)
        {
            rec.DeathReported = true;
            FlushPendingBursts(rec);

            if (NucleusConfig.TracePlayers.Value)
            {
                Aircraft a = rec.Aircraft;
                var d = TraceEvent.Of(Subsystem.Player, TraceKind.PlayerDeath);
                d.A = reason;
                d.B = rec.LastThreatLabel ?? "-";
                if ((object)a != null && a != null)
                {
                    d.F0 = a.GlobalPosition().y;
                    d.F1 = a.radarAlt;
                    d.F2 = a.speed;
                    d.F3 = rec.Pilot != null ? rec.Pilot.gForce : a.gForce;
                    d.F4 = a.GetFuelLevel();
                }
                else
                {
                    d.F0 = d.F1 = d.F2 = d.F3 = d.F4 = float.NaN;
                }
                Emit(ref d, rec);
                DumpRecorder(rec, "player_death:" + reason);
            }
            CloseAllThreats(rec, OutcomeOwnerOut);
            ModLog.Info(Subsystem.Player, "Player " + rec.Label + " is out: " + reason + ".");
        }

        private static void Unregister(PlayerRecord rec)
        {
            string how = "after death";
            if (!rec.DeathReported)
            {
                string reason = OutReason(rec.Aircraft, rec.Pilot);
                if (reason != null)
                {
                    ReportDeath(rec, reason);
                }
                else
                {
                    how = "despawned";
                    FlushPendingBursts(rec);
                    CloseAllThreats(rec, OutcomeOwnerOut);
                    ModLog.Info(Subsystem.Player, "Player " + rec.Label + " left aircraft alive.");
                }
            }
            if (NucleusConfig.TracePlayers.Value)
            {
                var rem = TraceEvent.Of(Subsystem.Player, TraceKind.PlayerRemoved);
                rem.A = how;
                Emit(ref rem, rec);
            }
            UnsubscribeEvents(rec);
            if ((object)rec.Aircraft != null)
            {
                ByAircraft.Remove(rec.Aircraft);
            }
            List.Remove(rec);
        }

        private static void FlushPendingBursts(PlayerRecord rec)
        {
            if (!NucleusConfig.TracePlayers.Value)
            {
                return;
            }
            if (rec.GunBurst.Flush(out GunBurstSummary g))
            {
                EmitGunBurst(rec, in g);
            }
            if (rec.CmBurst.Flush(out CmBurstSummary cm))
            {
                EmitCmBurst(rec, in cm);
            }
        }

        private static void CloseAllThreats(PlayerRecord rec, string outcome)
        {
            if (NucleusConfig.TracePlayers.Value)
            {
                for (int i = 0; i < rec.Threats.Count; i++)
                {
                    EmitThreatEnd(rec, rec.Threats[i], outcome);
                }
            }
            rec.Threats.Clear();
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>A track older than 4 s counts while it is this close to the aircraft, m (the threshold of vanilla <c>ChooseHQTarget</c>).</summary>
        private const float TrackedWithin = 1000f;

        private static Unit ResolveFocusTarget(PlayerRecord rec, out float focusRange, out float nearestEnemyRange)
        {
            Aircraft aircraft = rec.Aircraft;
            focusRange = float.NaN;
            nearestEnemyRange = float.NaN;

            // Nearest live enemy aircraft: Nucleus bots (registered on the server only), then any aircraft the faction tracks (below).
            Unit nearestEnemy = null;
            float bestSq = float.PositiveInfinity;
            Vector3 me = aircraft.transform.position;
            FactionHQ myHq = aircraft.NetworkHQ;

            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                Aircraft enemy = bots[i].Aircraft;
                if (enemy == null || enemy.disabled || ReferenceEquals(enemy, aircraft))
                {
                    continue;
                }
                if (myHq != null && enemy.NetworkHQ == myHq)
                {
                    continue;
                }
                float sq = (enemy.transform.position - me).sqrMagnitude;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    nearestEnemy = enemy;
                }
            }
            if (myHq != null)
            {
                // Human enemies, and every enemy on a client (the server broadcasts the tracking database).
                // The distance first: the tracking lookup runs only for an aircraft closer than the best so far.
                List<Aircraft> all = UnitRegistry.allAircraft;
                for (int i = 0; i < all.Count; i++)
                {
                    Aircraft enemy = all[i];
                    if (enemy == null || enemy.disabled || ReferenceEquals(enemy, aircraft)
                        || enemy.NetworkHQ == null || enemy.NetworkHQ == myHq)
                    {
                        continue;
                    }
                    float sq = (enemy.transform.position - me).sqrMagnitude;
                    if (sq < bestSq && myHq.IsTargetPositionAccurate(enemy, TrackedWithin))
                    {
                        bestSq = sq;
                        nearestEnemy = enemy;
                    }
                }
            }
            if (nearestEnemy != null)
            {
                nearestEnemyRange = Mathf.Sqrt(bestSq);
            }

            // Prefer the player's locked target if valid and alive
            Unit locked = null;
            List<Unit> tlist = aircraft.weaponManager != null ? aircraft.weaponManager.GetTargetList() : null;
            if (tlist != null && tlist.Count > 0)
            {
                locked = tlist[0];
            }
            if (locked == null && rec.Pilot != null)
            {
                locked = rec.Pilot.GetPrimaryTarget();
            }
            if (locked != null && !locked.disabled)
            {
                focusRange = Vector3.Distance(locked.transform.position, me);
                return locked;
            }
            if (nearestEnemy != null)
            {
                focusRange = nearestEnemyRange;
                return nearestEnemy;
            }
            return null;
        }

        private static ThreatEntry NearestThreat(PlayerRecord rec, out float dist, out float tti, out float beamErr)
        {
            dist = float.NaN;
            tti = float.NaN;
            beamErr = float.NaN;
            if (rec.Threats.Count == 0 || rec.Aircraft == null)
            {
                return null;
            }
            Aircraft a = rec.Aircraft;
            Vector3 ownPos = a.transform.position;
            Vector3 ownVel = a.rb != null ? a.rb.linearVelocity : a.transform.forward * a.speed;
            ThreatEntry best = null;
            float bestDist = float.PositiveInfinity;
            for (int i = 0; i < rec.Threats.Count; i++)
            {
                ThreatEntry th = rec.Threats[i];
                if (th.Missile == null || th.Missile.disabled)
                {
                    continue;
                }
                float d = Vector3.Distance(th.Missile.transform.position, ownPos);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = th;
                }
            }
            if (best == null)
            {
                return null;
            }
            dist = bestDist;
            Vector3 toMsl = best.Missile.transform.position - ownPos;
            Vector3 mslVel = best.Missile.rb != null ? best.Missile.rb.linearVelocity : best.Missile.transform.forward * best.Missile.speed;
            float closing = bestDist > 1f ? Vector3.Dot(ownVel - mslVel, toMsl / bestDist) : 0f;
            tti = closing > 10f ? bestDist / closing : float.NaN;
            beamErr = PlayerTelemetry.BeamErrorDeg(V(ownVel), V(toMsl));
            return best;
        }

        private static string OutReason(Aircraft aircraft, Pilot pilot)
        {
            if ((object)pilot == null) return "no pilot";
            if (pilot.ejected) return "ejected";
            if (pilot.dead) return "pilot dead";
            if ((object)aircraft != null && aircraft.disabled) return "disabled";
            return null;
        }

        private static Vec3 V(Vector3 v) => new Vec3(v.x, v.y, v.z);

        private static void Emit(ref TraceEvent e, PlayerRecord rec, bool keepTime = false)
        {
            e.UnitId = rec.Id;
            e.UnitType = rec.Type;
            e.Faction = rec.Faction;
            TraceLog.Emit(ref e, null, keepTime);
        }
    }
}

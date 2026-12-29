using Nucleus.AI.Risk;
using Nucleus.AI.Tactics;
using Nucleus.Pure.Brain;
using Nucleus.AI.Vanilla;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.Core.Diagnostics
{
    /// <summary>
    /// Flight recorder (ROADMAP phase 1 "Diagnostics" §4): the last N seconds per bot, dumped into the trace
    /// on death, exception, anomaly or hotkey. Sampling reads only cached fields and one missile list.
    /// </summary>
    internal static class Recorder
    {
        private static long _dumpCounter;

        internal static long NextDumpId() => ++_dumpCounter;

        public static void Sample(BotState bot, double now, ref RecorderSample s)
        {
            Aircraft aircraft = bot.Aircraft;
            GlobalPosition pos = aircraft.GlobalPosition();
            s.Time = now;
            s.X = pos.x;
            s.Y = pos.y;
            s.Z = pos.z;
            s.Speed = aircraft.speed;
            s.RadarAlt = aircraft.radarAlt;
            s.G = bot.Pilot.gForce;
            s.Fuel = aircraft.GetFuelLevel();
            s.AttackMode = -1;
            s.EvadeMode = -1;
            s.BrainMode = bot.Brain.Active ? (int)bot.Brain.Mode : -1;
            s.TargetId = 0;
            s.TargetRange = float.NaN;
            s.TargetAspect = float.NaN;
            s.NearestMissile = NearestMissile(aircraft, pos);
            s.Pitch = Mathf.Asin(Mathf.Clamp(aircraft.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            Vector3 bodyUp = aircraft.transform.InverseTransformDirection(Vector3.up);
            s.Roll = Mathf.Atan2(bodyUp.x, bodyUp.y) * Mathf.Rad2Deg;
            if (aircraft.rb != null && aircraft.speed > 5f)
            {
                Vector3 localVel = aircraft.transform.InverseTransformDirection(aircraft.rb.linearVelocity);
                s.AoA = Mathf.Atan2(-localVel.y, Mathf.Max(0.1f, localVel.z)) * Mathf.Rad2Deg;
            }
            else
            {
                s.AoA = 0f;
            }
            s.ClimbRate = aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f;
            ControlInputs inputs = aircraft.GetInputs();
            s.Throttle = inputs != null ? inputs.throttle : float.NaN;
            s.PitchCmd = inputs != null ? inputs.pitch : float.NaN;
            byte ctrlFlags = 0;
            if (bot.Brain.GroundAvoidOn) ctrlFlags |= 1;
            if (bot.Brain.AssistOff) ctrlFlags |= 2;
            s.ControlFlags = ctrlFlags;

            Assignment assignment = DirectorConfig.On ? bot.Assignment : null;
            s.DirRole = assignment != null ? (byte)assignment.Role : (byte)MissionType.None;
            s.DirTargetId = assignment != null ? assignment.TargetId : 0u;
            s.Alr = RiskConfig.On ? RiskRoutes.AlrOf(bot) : (assignment != null ? assignment.Alr : float.NaN);
            s.LocalRisk = float.NaN;
            if (RiskConfig.On && aircraft.NetworkHQ != null)
            {
                RiskGrid grid = RiskMap.GridOf(aircraft.NetworkHQ);
                if (grid != null)
                {
                    int band = RiskConfig.Bands.Of(aircraft.radarAlt);
                    s.LocalRisk = grid.RiskAt(pos.x, pos.z, band, null);
                }
            }

            CountStores(aircraft, out int agAmmo, out int aaAmmo);
            s.AgAmmo = (short)Mathf.Clamp(agAmmo, 0, short.MaxValue);
            s.AaAmmo = (short)Mathf.Clamp(aaAmmo, 0, short.MaxValue);

            byte dmg = 0;
            if (aircraft.partDamageTracker != null && aircraft.partDamageTracker.GetDetachedRatio() > 0.01f)
            {
                dmg |= 2;
            }
            s.DamageFlags = dmg;

            AIPilotCombatModes combat = bot.Pilot.AICombatState;
            if (combat != null && ReferenceEquals(bot.Pilot.currentState, combat))
            {
                s.AttackMode = CombatModesAccess.GetAttackMode(combat);
                s.EvadeMode = CombatModesAccess.GetEvadeMode(combat);
                Unit target = CombatModesAccess.GetTarget(combat);
                if (target != null)
                {
                    s.TargetId = target.persistentID.Id;
                    Vector3 toTarget = target.GlobalPosition() - pos;
                    s.TargetRange = toTarget.magnitude;
                    s.TargetAspect = Vector3.Angle(target.transform.forward, toTarget);
                }
            }

            if (NucleusConfig.RecorderEnabled.Value)
            {
                int capacity = Mathf.Max(1, Mathf.RoundToInt(NucleusConfig.RecorderSeconds.Value * NucleusConfig.RecorderHz.Value));
                bot.Recorder.Resize(capacity);
                bot.Recorder.Add(in s);
            }
        }

        /// <summary>Writes the recorder into the trace. <paramref name="force"/> skips the per-bot minimum gap (death, hotkey).</summary>
        public static bool Dump(BotState bot, string reason, bool force)
        {
            if (!NucleusConfig.RecorderEnabled.Value || bot.Recorder.Count == 0)
            {
                return false;
            }
            double now = Time.timeSinceLevelLoad;
            if (!force && now - bot.LastDumpTime < NucleusConfig.RecorderMinDumpGap.Value)
            {
                return false;
            }
            bot.LastDumpTime = now;
            long id = ++_dumpCounter;

            int total = bot.Recorder.Count;
            double maxAge = NucleusConfig.RecorderDumpMaxSeconds != null ? NucleusConfig.RecorderDumpMaxSeconds.Value : 20.0;
            double minTime = now - maxAge;
            int step = NucleusConfig.RecorderHz.Value >= 3.5f ? 2 : 1; // ~2 Hz in dumps for compact traces
            int written = 0;
            int startIdx = 0;
            while (startIdx < total && bot.Recorder[startIdx].Time < minTime)
            {
                startIdx++;
            }
            for (int i = startIdx; i < total; i += step)
            {
                written++;
            }
            if (total > startIdx && ((total - 1 - startIdx) % step) != 0)
            {
                written++;
            }

            var header = TraceEvent.Of(Subsystem.Diagnostics, TraceKind.RecorderDump);
            header.A = reason;
            header.I0 = id;
            header.I1 = written;
            TraceLog.Emit(ref header, bot);

            for (int i = startIdx; i < total; i += step)
            {
                EmitSample(bot, id, in bot.Recorder[i]);
            }
            if (total > startIdx && ((total - 1 - startIdx) % step) != 0)
            {
                EmitSample(bot, id, in bot.Recorder[total - 1]);
            }
            ModLog.Info(Subsystem.Diagnostics, "Recorder dump #" + id + " for " + bot.Label + ": " + reason + ", " + written + " samples.");
            return true;
        }

        private static void EmitSample(BotState bot, long dumpId, in RecorderSample s)
        {
            var e = TraceEvent.Of(Subsystem.Diagnostics, TraceKind.Sample);
            e.Time = s.Time;
            e.A = s.BrainMode >= 0 ? BrainModes.Name(s.BrainMode) : CombatModesAccess.AttackModeName(s.AttackMode);
            e.B = CombatModesAccess.EvadeModeName(s.EvadeMode);
            e.C = s.DirRole != 0 ? ((MissionType)s.DirRole).ToString().ToLowerInvariant() : null;
            e.I0 = dumpId;
            e.I1 = s.TargetId;
            e.I2 = s.DirTargetId;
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
            e.F10 = s.Pitch;
            e.F11 = s.ClimbRate;
            e.F12 = s.Throttle;
            e.F13 = s.LocalRisk;
            e.F14 = s.Alr;
            e.F15 = s.AgAmmo;
            e.F16 = s.Roll;
            e.F17 = s.AoA;
            e.F18 = s.PitchCmd;
            e.F19 = s.ControlFlags;
            TraceLog.Emit(ref e, bot, keepTime: true);
        }

        internal static void CountStores(Aircraft aircraft, out int agStores, out int aaStores)
        {
            agStores = 0;
            aaStores = 0;
            if (aircraft == null || aircraft.weaponStations == null)
            {
                return;
            }
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws == null || ws.WeaponInfo == null || ws.Ammo <= 0)
                {
                    continue;
                }
                WeaponInfo wi = ws.WeaponInfo;
                if (wi.gun || wi.energy)
                {
                    continue;
                }
                if (wi.effectiveness.antiSurface > 0.1f || wi.effectiveness.antiRadar > 0.1f)
                {
                    agStores += ws.Ammo;
                }
                else if (wi.effectiveness.antiAir > 0.1f)
                {
                    aaStores += ws.Ammo;
                }
            }
        }

        public static float NearestMissile(Aircraft aircraft, GlobalPosition pos)
        {
            MissileWarning warning = aircraft.GetMissileWarningSystem();
            if (warning == null || warning.knownMissiles == null)
            {
                return float.NaN;
            }
            float best = float.NaN;
            foreach (Missile missile in warning.knownMissiles)
            {
                if (missile == null)
                {
                    continue;
                }
                float d = (missile.GlobalPosition() - pos).magnitude;
                if (float.IsNaN(best) || d < best)
                {
                    best = d;
                }
            }
            return best;
        }
    }
}

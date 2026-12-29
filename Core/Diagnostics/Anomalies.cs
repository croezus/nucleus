using System.Globalization;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using UnityEngine;

namespace Nucleus.Core.Diagnostics
{
    /// <summary>
    /// Runtime behavioral and technical invariant checks. Failed checks log a warning, emit a <see cref="TraceKind.Anomaly"/>
    /// event with severity, record an incident for <c>*_audit.md</c>, and selectively dump the flight recorder.
    /// </summary>
    internal static class Anomalies
    {
        private static readonly AuditAlert[] AlertScratch = new AuditAlert[4];

        public static void OnSpawn(BotState bot, string loadoutRole, int agStores, int aaStores, string weaponsManifest)
        {
            if (bot == null || !NucleusConfig.AnomaliesEnabled.Value)
            {
                return;
            }
            double now = TraceLog.MissionTime;
            // A transport reads as "fighter" when it carries armed drones (C-75 with Q-4D); that is its job.
            if (BehaviorAudit.CheckSpawn(bot.Audit, now, bot.Scorecard.IsSupportAirframe && !bot.IsTransportPlane, loadoutRole,
                bot.SpawnRole, agStores, aaStores, weaponsManifest, out AuditAlert alert))
            {
                ReportAlert(bot, in alert, now);
            }
        }

        public static void OnDirAssign(BotState bot, MissionType role, uint targetId)
        {
            if (bot == null)
            {
                return;
            }
            bot.Scorecard.RecordRole(role);
            if (!NucleusConfig.AnomaliesEnabled.Value)
            {
                return;
            }
            double now = TraceLog.MissionTime;
            if (BehaviorAudit.CheckDirAssign(bot.Audit, now, bot.Scorecard.IsSupportAirframe, role, targetId, out AuditAlert alert))
            {
                ReportAlert(bot, in alert, now);
            }
        }

        public static void OnModeSwitch(BotState bot, double now, int fromMode = -1, int toMode = -1, uint targetId = 0)
        {
            if (bot == null)
            {
                return;
            }
            bot.Scorecard.ModeSwitches++;
            if (!NucleusConfig.AnomaliesEnabled.Value)
            {
                return;
            }
            if (toMode >= 0 && BehaviorAudit.CheckModeSwitch(bot.Audit, now, bot.Scorecard.IsSupportAirframe,
                fromMode, toMode, targetId, out AuditAlert modeAlert))
            {
                ReportAlert(bot, in modeAlert, now);
            }
            int max = NucleusConfig.FlipFlopSwitches.Value;
            float window = NucleusConfig.FlipFlopWindow.Value;
            if (bot.FlipFlop.Record(now, max, window) && bot.Audit.CanFire(BehaviorAuditState.BitFlipFlop, now, 15.0))
            {
                string pair = fromMode >= 0 && toMode >= 0
                    ? " (" + BrainModes.Name(fromMode) + " <-> " + BrainModes.Name(toMode) + ")"
                    : "";
                var alert = new AuditAlert
                {
                    Check = "flipflop",
                    Detail = "more than " + max + " mode switches in " + F(window) + " s" + pair,
                    Severity = AuditSeverity.High,
                    Value = max + 1,
                    Limit = max,
                    Bit = BehaviorAuditState.BitFlipFlop,
                    ShouldDumpRecorder = true,
                };
                ReportAlert(bot, in alert, now);
            }
        }

        public static void OnTargetSwitch(BotState bot, double now, uint newTargetId)
        {
            if (bot == null || !NucleusConfig.AnomaliesEnabled.Value)
            {
                return;
            }
            if (BehaviorAudit.CheckTargetSwitch(bot.Audit, now, newTargetId, out AuditAlert alert))
            {
                ReportAlert(bot, in alert, now);
            }
        }

        public static void OnRiskTargetRejected(BotState bot, string weaponName, float weaponRange, int agStores, float maxAgRange, uint targetId)
        {
            if (bot == null || !NucleusConfig.AnomaliesEnabled.Value)
            {
                return;
            }
            double now = TraceLog.MissionTime;
            if (BehaviorAudit.CheckWeaponEvalMismatch(bot.Audit, now, weaponName, weaponRange, agStores, maxAgRange, targetId, out AuditAlert alert))
            {
                ReportAlert(bot, in alert, now);
            }
        }

        public static void OnCombatHit(BotState bot, double now)
        {
            if (bot != null)
            {
                bot.Audit.LastHitOrDamageAt = now;
            }
        }

        /// <summary>Damage found on the aircraft: battle damage, or the crash itself (<see cref="BehaviorAuditState.NoteDamage"/>).</summary>
        public static void OnDamageSeen(BotState bot, double now)
        {
            if (bot == null)
            {
                return;
            }
            Aircraft a = bot.Aircraft;
            float agl = float.MaxValue;
            float vy = 0f;
            float speed = 0f;
            if (bot.HasLastSample)
            {
                agl = bot.LastSample.RadarAlt;
                vy = bot.LastSample.ClimbRate;
                speed = bot.LastSample.Speed;
            }
            if (a != null)
            {
                agl = UnityEngine.Mathf.Min(agl, a.radarAlt);
                speed = UnityEngine.Mathf.Max(speed, a.speed);
            }
            bot.Audit.NoteDamage(now, agl, vy, speed, CanCrash(bot, true));
        }

        /// <summary>A plane in the air that is not on a takeoff, a final approach or a rollout: ground contact is a crash.</summary>
        /// <param name="damage">For parts that broke: a hard landing breaks them too.</param>
        private static bool CanCrash(BotState bot, bool damage)
        {
            if (!bot.IsPlane || bot.Scorecard.AirborneSeconds <= 10f || (bot.OnFinal && !damage))
            {
                return false;
            }
            PilotBaseState s = bot.LastNonNullPilotState;
            return !(s is AIPilotTakeoffState) && !(s is AIPilotTaxiState) && !(s is PilotParkedState)
                && !(s is AI.Hosting.FieldRearmState field && field.Low) && !(s is AI.Hosting.FieldStolState);
        }

        public static void OnSample(BotState bot, in RecorderSample s, bool inCombatState)
        {
            bot.LastSample = s;
            bot.HasLastSample = true;
            bot.Scorecard.OnSample(in s, inCombatState);
            bot.Audit.NoteFlight(s.Time, s.RadarAlt, s.Speed, CanCrash(bot, false));
            if (s.DamageFlags != 0)
            {
                bot.Audit.NoteDamage(s.Time, s.RadarAlt, s.ClimbRate, s.Speed, CanCrash(bot, true));
            }

            if (!NucleusConfig.AnomaliesEnabled.Value)
            {
                return;
            }
            if (s.HasNaN())
            {
                Report(bot, "nan", "NaN or infinity in position or speed", float.NaN, 0f, AuditSeverity.Critical);
                return;
            }

            bool inStratobombClimb = bot.Brain.Stratobomb != null && bot.Brain.Stratobomb.Phase == StratobombPhase.Climb;
            bot.Audit.Damaged = bot.Brain.Damage.Rtb;
            int n = BehaviorAudit.CheckSample(bot.Audit, in s, bot.IsPlane, inCombatState, inStratobombClimb, AlertScratch);
            for (int i = 0; i < n; i++)
            {
                ReportAlert(bot, in AlertScratch[i], s.Time);
            }

            var pos = new GlobalPosition(s.X, s.Y, s.Z);
            if (!bot.IsPlane || !inCombatState || s.RadarAlt < 50f)
            {
                bot.StuckAnchor = pos;
                bot.StuckSince = s.Time;
                bot.StuckReported = false;
                return;
            }
            float moved = (pos - bot.StuckAnchor).magnitude;
            if (moved > NucleusConfig.StuckDistance.Value)
            {
                bot.StuckAnchor = pos;
                bot.StuckSince = s.Time;
                bot.StuckReported = false;
            }
            else if (!bot.StuckReported && s.Time - bot.StuckSince > NucleusConfig.StuckSeconds.Value)
            {
                bot.StuckReported = true;
                Report(bot, "stuck", "airborne in combat state but within " + F(NucleusConfig.StuckDistance.Value) + " m for "
                    + F((float)(s.Time - bot.StuckSince)) + " s", moved, NucleusConfig.StuckDistance.Value, AuditSeverity.High);
            }
        }

        /// <summary>Evaluates death invariants and returns true if the death was suspicious/anomalous (warranting a recorder dump).</summary>
        public static bool OnDeath(BotState bot, double now, string reason)
        {
            if (bot == null)
            {
                return false;
            }
            if (!NucleusConfig.AnomaliesEnabled.Value)
            {
                return false;
            }
            int n = BehaviorAudit.CheckDeath(bot.Audit, bot.Scorecard, now, reason, in bot.LastSample, bot.HasLastSample, AlertScratch);
            bool dump = false;
            for (int i = 0; i < n; i++)
            {
                ReportAlert(bot, in AlertScratch[i], now, allowDump: false);
                if (AlertScratch[i].ShouldDumpRecorder)
                {
                    dump = true;
                }
            }
            return dump;
        }

        public static void CheckBudget(Subsystem subsystem, float avgMs)
        {
            float budget = NucleusConfig.BudgetMsPerFrame.Value;
            if (NucleusConfig.AnomaliesEnabled.Value && avgMs > budget)
            {
                Report(null, "budget", Subsystems.Name(subsystem) + " costs " + F(avgMs) + " ms per frame on average", avgMs, budget, AuditSeverity.Medium);
            }
        }

        public static void Report(BotState bot, string check, string detail, float value, float limit, AuditSeverity severity = AuditSeverity.Medium)
        {
            var alert = new AuditAlert
            {
                Check = check,
                Detail = detail,
                Severity = severity,
                Value = value,
                Limit = limit,
                Bit = 0,
                ShouldDumpRecorder = bot != null && severity >= AuditSeverity.High,
            };
            ReportAlert(bot, in alert, TraceLog.MissionTime);
        }

        private static void ReportAlert(BotState bot, in AuditAlert alert, double now, bool allowDump = true)
        {
            string sev = AuditAlert.SeverityName(alert.Severity);
            ModLog.Warn(Subsystem.Diagnostics, "Anomaly [" + sev + "] '" + alert.Check + "'" + (bot != null ? " on " + bot.Label : "") + ": " + alert.Detail);
            var e = TraceEvent.Of(Subsystem.Diagnostics, TraceKind.Anomaly);
            e.A = alert.Check;
            e.B = alert.Detail;
            e.C = sev;
            e.F0 = alert.Value;
            e.F1 = alert.Limit;
            TraceLog.Emit(ref e, bot);
            AuditSession.RecordIncident(bot, in alert, now);
            if (allowDump && alert.ShouldDumpRecorder && bot != null)
            {
                Recorder.Dump(bot, "anomaly:" + alert.Check, force: false);
            }
        }

        private static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    }
}

using System;
using System.Globalization;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;

namespace Nucleus.Pure.Diagnostics
{
    public enum AuditSeverity : byte
    {
        Info = 0,
        Medium = 1,
        High = 2,
        Critical = 3,
    }

    /// <summary>One triggered behavioral anomaly alert returned by <see cref="BehaviorAudit"/>.</summary>
    public struct AuditAlert
    {
        public string Check;
        public string Detail;
        public AuditSeverity Severity;
        public float Value;
        public float Limit;
        public uint Bit;
        public bool ShouldDumpRecorder;

        public static string SeverityName(AuditSeverity s)
        {
            switch (s)
            {
                case AuditSeverity.Critical: return "CRITICAL";
                case AuditSeverity.High: return "HIGH";
                case AuditSeverity.Medium: return "MEDIUM";
                default: return "INFO";
            }
        }
    }

    /// <summary>Per-bot mutable state for <see cref="BehaviorAudit"/> (pure, zero allocations per tick).</summary>
    public sealed class BehaviorAuditState
    {
        // Bitmask indices for deduplicating & tracking anomalies per sortie.
        public const uint BitStallClimb = 1u << 0;
        public const uint BitNonCombatEject = 1u << 1;
        public const uint BitGroundImpact = 1u << 2;
        public const uint BitRoleLoadoutMismatch = 1u << 3;
        public const uint BitSupportDogfight = 1u << 4;
        public const uint BitMissionAbandon = 1u << 5;
        public const uint BitHotZonePvp = 1u << 6;
        public const uint BitWeaponEvalMismatch = 1u << 7;
        public const uint BitStratobombStuck = 1u << 8;
        public const uint BitFlipFlop = 1u << 9;
        public const uint BitTargetThrash = 1u << 10;
        public const uint BitOrdnanceWasted = 1u << 11;

        /// <summary>Last weapon hit, or battle damage first seen in the air (never damage from hitting the ground).</summary>
        public double LastHitOrDamageAt = double.NegativeInfinity;
        /// <summary>Battle damage was seen in the air before any contact with the ground.</summary>
        public bool AirDamage;
        /// <summary>The aircraft flew into the ground at this time (NaN = no). Kept while it bounces or lies there.</summary>
        public double GroundContactAt = double.NaN;
        private double _airborneAgainSince = double.NaN;
        /// <summary>The aircraft is going home with battle damage (a fuel leak has no damage flag in the samples).</summary>
        public bool Damaged;
        public double StallClimbSince = double.NaN;
        public double OffMissionSince = double.NaN;
        public double StratobombClimbSince = double.NaN;
        public float LastSampleSpeed = float.NaN;
        public float LastStratobombAlt = float.NaN;

        public int PrevMode = -1;
        public int CurrMode = -1;
        public uint LastTargetId;
        public readonly FlipFlopDetector TargetThrash = new FlipFlopDetector();

        // Per-bit cooldown timestamps (12 checks).
        public readonly double[] CooldownUntil = new double[16];

        public const float ContactAglM = 2f;
        public const float ContactMinSpeedMps = 20f;
        /// <summary>Damage this close to the ground (now or half a second ahead) is the crash itself.</summary>
        public const float CrashDamageAglM = 10f;
        public const double FlownAwayAfterSec = 15.0;

        /// <summary>A plane in flight (not on a takeoff, an approach or a rollout) touches the ground at speed.</summary>
        public void NoteFlight(double now, float agl, float speed, bool canCrash)
        {
            if (canCrash && agl < ContactAglM && speed > ContactMinSpeedMps)
            {
                if (double.IsNaN(GroundContactAt))
                {
                    GroundContactAt = now;
                }
                _airborneAgainSince = double.NaN;
                return;
            }
            if (double.IsNaN(GroundContactAt))
            {
                return;
            }
            if (agl < 30f)
            {
                _airborneAgainSince = double.NaN;
            }
            else if (double.IsNaN(_airborneAgainSince))
            {
                _airborneAgainSince = now;
            }
            else if (now - _airborneAgainSince >= FlownAwayAfterSec)
            {
                GroundContactAt = double.NaN; // it scraped the ground and flew on
                _airborneAgainSince = double.NaN;
            }
        }

        /// <summary>
        /// Broken parts, a leak or a dead engine. Damage first seen in the air is battle damage; damage first seen in the moment of
        /// the crash, or after it, is the crash and no combat hit (TV1).
        /// </summary>
        public void NoteDamage(double now, float agl, float climbRate, float speed, bool canCrash)
        {
            if (!double.IsNaN(GroundContactAt))
            {
                return;
            }
            bool low = agl + Math.Min(0f, climbRate) * 0.5f < CrashDamageAglM;
            if (!AirDamage && canCrash && low && speed > ContactMinSpeedMps
                && now - LastHitOrDamageAt > BehaviorAudit.RecentCombatHitWindowSec)
            {
                GroundContactAt = now;
                return;
            }
            AirDamage = true;
            LastHitOrDamageAt = now;
        }

        /// <summary>A hit in the last seconds before the death, or before the crash that a later death follows from.</summary>
        public bool RecentCombatHit(double now)
        {
            double end = double.IsNaN(GroundContactAt) ? now : Math.Min(now, GroundContactAt);
            return end - LastHitOrDamageAt <= BehaviorAudit.RecentCombatHitWindowSec;
        }

        public bool CanFire(uint bit, double now, double cooldownSec)
        {
            int idx = BitIndex(bit);
            if (idx < 0 || idx >= CooldownUntil.Length)
            {
                return true;
            }
            if (now < CooldownUntil[idx])
            {
                return false;
            }
            CooldownUntil[idx] = now + cooldownSec;
            return true;
        }

        private static int BitIndex(uint bit)
        {
            int idx = 0;
            while (bit > 1u && idx < 16)
            {
                bit >>= 1;
                idx++;
            }
            return idx;
        }
    }

    /// <summary>
    /// Pure, unit-tested behavioral invariant engine for detecting "dumb bot behavior" in real time.
    /// Zero Unity/BepInEx dependencies.
    /// </summary>
    public static class BehaviorAudit
    {
        public const float JetStallSpeedMps = 45f;
        public const float VerticalZoomPitchDeg = 60f;
        public const float VerticalZoomLowSpeedMps = 90f;
        public const float VerticalZoomHoldSec = 5f;
        public const float MissionAbandonSec = 20f;
        public const float StratobombClimbStuckSec = 60f;
        public const float RecentCombatHitWindowSec = 15f;
        public const float GroundImpactMaxRaltM = 40f;
        /// <summary>An ejection at ground level with less time in the air than this is a failed takeoff, not a stall.</summary>
        public const float NeverFlewMaxAirborneSec = 5f;
        public const float HotZoneRiskMultiplier = 1.5f;

        /// <summary>
        /// Checks spawn loadout sanity: support/EW/AWACS airframes spawning as fighter, or Strike/SEAD spawning with 0 AG stores.
        /// </summary>
        public static bool CheckSpawn(BehaviorAuditState state, double now, bool isSupportAirframe,
            string loadoutRole, MissionType spawnRole, int agStores, int aaStores, string weaponsManifest, out AuditAlert alert)
        {
            alert = default;
            if (isSupportAirframe && string.Equals(loadoutRole, "fighter", StringComparison.OrdinalIgnoreCase)
                && state.CanFire(BehaviorAuditState.BitRoleLoadoutMismatch, now, 300.0))
            {
                alert = new AuditAlert
                {
                    Check = "role_loadout_mismatch",
                    Detail = "support/EW airframe spawned as fighter (ag=" + agStores + ", aa=" + aaStores
                        + (string.IsNullOrEmpty(weaponsManifest) ? ")" : ", weapons=" + weaponsManifest + ")"),
                    Severity = AuditSeverity.Critical,
                    Value = aaStores,
                    Limit = 0f,
                    Bit = BehaviorAuditState.BitRoleLoadoutMismatch,
                    ShouldDumpRecorder = false,
                };
                return true;
            }
            bool needsAg = spawnRole == MissionType.Strike || spawnRole == MissionType.Sead;
            if (needsAg && agStores <= 0 && state.CanFire(BehaviorAuditState.BitRoleLoadoutMismatch, now, 300.0))
            {
                alert = new AuditAlert
                {
                    Check = "role_loadout_mismatch",
                    Detail = "spawned for " + spawnRole + " with 0 AG/ARM stores (aa=" + aaStores
                        + (string.IsNullOrEmpty(weaponsManifest) ? ")" : ", weapons=" + weaponsManifest + ")"),
                    Severity = AuditSeverity.Critical,
                    Value = 0f,
                    Limit = 1f,
                    Bit = BehaviorAuditState.BitRoleLoadoutMismatch,
                    ShouldDumpRecorder = false,
                };
                return true;
            }
            return false;
        }

        /// <summary>Checks Director assignment sanity: support/EW airframes must not be assigned Intercept/CAP fighter tasks.</summary>
        public static bool CheckDirAssign(BehaviorAuditState state, double now, bool isSupportAirframe,
            MissionType role, uint targetId, out AuditAlert alert)
        {
            alert = default;
            if (isSupportAirframe && (role == MissionType.Intercept || role == MissionType.Cap || role == MissionType.Escort)
                && state.CanFire(BehaviorAuditState.BitRoleLoadoutMismatch, now, 60.0))
            {
                alert = new AuditAlert
                {
                    Check = "role_loadout_mismatch",
                    Detail = "support/EW airframe assigned fighter role " + role + " (tgt #" + targetId + ")",
                    Severity = AuditSeverity.Critical,
                    Value = (float)role,
                    Limit = 0f,
                    Bit = BehaviorAuditState.BitRoleLoadoutMismatch,
                    ShouldDumpRecorder = true,
                };
                return true;
            }
            return false;
        }

        /// <summary>Checks Brain mode switches for support airframes entering WVR/merge/guns.</summary>
        public static bool CheckModeSwitch(BehaviorAuditState state, double now, bool isSupportAirframe,
            int fromMode, int toMode, uint targetId, out AuditAlert alert)
        {
            alert = default;
            state.PrevMode = fromMode;
            state.CurrMode = toMode;

            bool closeFight = toMode == (int)BrainMode.Wvr
                || toMode == (int)BrainMode.Merge
                || toMode == (int)BrainMode.Guns;
            if (isSupportAirframe && closeFight && state.CanFire(BehaviorAuditState.BitSupportDogfight, now, 45.0))
            {
                alert = new AuditAlert
                {
                    Check = "support_dogfight",
                    Detail = "support/EW airframe entered " + BrainModes.Name(toMode) + " against #" + targetId,
                    Severity = AuditSeverity.Critical,
                    Value = toMode,
                    Limit = 0f,
                    Bit = BehaviorAuditState.BitSupportDogfight,
                    ShouldDumpRecorder = true,
                };
                return true;
            }
            return false;
        }

        /// <summary>Checks target thrashing (>4 target switches within 15 s in combat).</summary>
        public static bool CheckTargetSwitch(BehaviorAuditState state, double now, uint newTargetId, out AuditAlert alert)
        {
            alert = default;
            if (newTargetId == 0 || newTargetId == state.LastTargetId)
            {
                return false;
            }
            state.LastTargetId = newTargetId;
            if (state.TargetThrash.Record(now, 4, 15f) && state.CanFire(BehaviorAuditState.BitTargetThrash, now, 30.0))
            {
                alert = new AuditAlert
                {
                    Check = "target_thrash",
                    Detail = "switched combat target >4 times in 15 s (latest #" + newTargetId + ")",
                    Severity = AuditSeverity.Medium,
                    Value = 5f,
                    Limit = 4f,
                    Bit = BehaviorAuditState.BitTargetThrash,
                    ShouldDumpRecorder = false,
                };
                return true;
            }
            return false;
        }

        /// <summary>
        /// Checks TargetGate/RiskRoutes rejecting a surface target using a short-range gun while the bot still carries
        /// long-range AG/ARM ordnance (e.g. Revoker #2064 rejecting Boltstrike with Gun20mm while holding 2x ARM1).
        /// </summary>
        public static bool CheckWeaponEvalMismatch(BehaviorAuditState state, double now, string weaponName,
            float weaponRange, int agStores, float maxAgRange, uint targetId, out AuditAlert alert)
        {
            alert = default;
            bool isGun = weaponName != null && weaponName.IndexOf("Gun", StringComparison.OrdinalIgnoreCase) >= 0;
            if (isGun && weaponRange < 4000f && agStores > 0 && maxAgRange >= 10000f
                && state.CanFire(BehaviorAuditState.BitWeaponEvalMismatch, now, 60.0))
            {
                alert = new AuditAlert
                {
                    Check = "weapon_eval_mismatch",
                    Detail = "evaluated " + weaponName + " (" + F(weaponRange) + " m) vs surface #" + targetId
                        + " while carrying " + agStores + " AG/ARM stores (maxRange " + F(maxAgRange) + " m)",
                    Severity = AuditSeverity.High,
                    Value = weaponRange,
                    Limit = maxAgRange,
                    Bit = BehaviorAuditState.BitWeaponEvalMismatch,
                    ShouldDumpRecorder = false,
                };
                return true;
            }
            return false;
        }

        /// <summary>
        /// Evaluates periodic flight-envelope and tactical invariants on each recorder sample.
        /// Returns the number of alerts written into <paramref name="alerts"/> (up to 4).
        /// </summary>
        public static int CheckSample(BehaviorAuditState state, in RecorderSample s, bool isPlane, bool inCombatState,
            bool inStratobombClimb, AuditAlert[] alerts)
        {
            int count = 0;
            if (alerts == null || alerts.Length == 0)
            {
                return 0;
            }
            // 1. Stall / vertical zoom-climb suicide (Vortex #2000).
            if (isPlane && inCombatState && s.RadarAlt > 200f)
            {
                bool hardStall = s.Speed < JetStallSpeedMps;
                bool verticalBleed = s.Pitch > VerticalZoomPitchDeg && s.Speed < VerticalZoomLowSpeedMps
                    && !float.IsNaN(state.LastSampleSpeed) && s.Speed < state.LastSampleSpeed;
                if (hardStall || verticalBleed)
                {
                    if (double.IsNaN(state.StallClimbSince))
                    {
                        state.StallClimbSince = s.Time;
                    }
                    double held = s.Time - state.StallClimbSince;
                    bool damaged = state.Damaged || s.DamageFlags != 0; // losing speed with a shot-up aircraft is no fault of the pilot
                    if ((hardStall || held >= VerticalZoomHoldSec) && count < alerts.Length
                        && state.CanFire(BehaviorAuditState.BitStallClimb, s.Time, 30.0))
                    {
                        alerts[count++] = new AuditAlert
                        {
                            Check = "stall_climb",
                            Detail = "speed " + F(s.Speed) + " m/s at alt " + F(s.Y) + " m (rAlt " + F(s.RadarAlt)
                                + " m, pitch " + F(s.Pitch) + " deg, mode " + ModeName(s.BrainMode) + (damaged ? ", damaged)" : ")"),
                            Severity = damaged ? AuditSeverity.Medium : AuditSeverity.Critical,
                            Value = s.Speed,
                            Limit = JetStallSpeedMps,
                            Bit = BehaviorAuditState.BitStallClimb,
                            ShouldDumpRecorder = !damaged,
                        };
                    }
                }
                else
                {
                    state.StallClimbSince = double.NaN;
                }
            }
            else
            {
                state.StallClimbSince = double.NaN;
            }
            state.LastSampleSpeed = s.Speed;

            // 2. Stratobomb climb stuck (Vortex #2000).
            if (inStratobombClimb)
            {
                if (double.IsNaN(state.StratobombClimbSince))
                {
                    state.StratobombClimbSince = s.Time;
                }
                double climbSec = s.Time - state.StratobombClimbSince;
                if (climbSec > StratobombClimbStuckSec && s.Speed < 100f && count < alerts.Length
                    && state.CanFire(BehaviorAuditState.BitStratobombStuck, s.Time, 60.0))
                {
                    alerts[count++] = new AuditAlert
                    {
                        Check = "stratobomb_stuck",
                        Detail = "in stratobomb climb for " + F((float)climbSec) + " s at alt " + F(s.Y)
                            + " m, spd " + F(s.Speed) + " m/s, pitch " + F(s.Pitch) + " deg",
                        Severity = AuditSeverity.High,
                        Value = (float)climbSec,
                        Limit = StratobombClimbStuckSec,
                        Bit = BehaviorAuditState.BitStratobombStuck,
                        ShouldDumpRecorder = true,
                    };
                }
                state.LastStratobombAlt = s.Y;
            }
            else
            {
                state.StratobombClimbSince = double.NaN;
            }

            // 3. Mission abandonment & Hot-zone PvP (Revoker #2064, Ifrit #2146).
            var role = (MissionType)s.DirRole;
            bool isAgMission = role == MissionType.Strike || role == MissionType.Sead;
            bool inA2aMode = s.BrainMode == (int)BrainMode.Bvr
                || s.BrainMode == (int)BrainMode.Wvr
                || s.BrainMode == (int)BrainMode.Merge
                || s.BrainMode == (int)BrainMode.Guns;

            if (inCombatState && isAgMission && s.AgAmmo > 0 && inA2aMode && s.TargetId != 0 && s.TargetId != s.DirTargetId)
            {
                if (double.IsNaN(state.OffMissionSince))
                {
                    state.OffMissionSince = s.Time;
                }
                double offSec = s.Time - state.OffMissionSince;
                if (offSec >= MissionAbandonSec && count < alerts.Length
                    && state.CanFire(BehaviorAuditState.BitMissionAbandon, s.Time, 60.0))
                {
                    alerts[count++] = new AuditAlert
                    {
                        Check = "mission_abandon",
                        Detail = role + " bot with " + s.AgAmmo + " AG stores spent " + F((float)offSec) + " s in "
                            + ModeName(s.BrainMode) + " chasing #" + s.TargetId + " (assigned #" + s.DirTargetId + ")",
                        Severity = AuditSeverity.High,
                        Value = (float)offSec,
                        Limit = MissionAbandonSec,
                        Bit = BehaviorAuditState.BitMissionAbandon,
                        ShouldDumpRecorder = true,
                    };
                }

                bool inHotZone = !float.IsNaN(s.LocalRisk) && !float.IsNaN(s.Alr) && s.Alr > 0.01f
                    && s.LocalRisk > s.Alr * HotZoneRiskMultiplier;
                if (inHotZone && count < alerts.Length
                    && state.CanFire(BehaviorAuditState.BitHotZonePvp, s.Time, 45.0))
                {
                    alerts[count++] = new AuditAlert
                    {
                        Check = "hot_zone_pvp",
                        Detail = role + " bot in " + ModeName(s.BrainMode) + " vs #" + s.TargetId + " inside hot zone (risk "
                            + F(s.LocalRisk) + " > 1.5x ALR " + F(s.Alr) + ", agLeft=" + s.AgAmmo + ")",
                        Severity = AuditSeverity.High,
                        Value = s.LocalRisk,
                        Limit = s.Alr * HotZoneRiskMultiplier,
                        Bit = BehaviorAuditState.BitHotZonePvp,
                        ShouldDumpRecorder = true,
                    };
                }
            }
            else
            {
                state.OffMissionSince = double.NaN;
            }

            return count;
        }

        /// <summary>
        /// Evaluates end-of-sortie death invariants: non-combat ejection, CFIT ground impact, and wasted primary ordnance.
        /// Returns the number of alerts written into <paramref name="alerts"/> (up to 3).
        /// </summary>
        public static int CheckDeath(BehaviorAuditState state, SortieScorecard card, double now, string reason,
            in RecorderSample lastSample, bool hasLastSample, AuditAlert[] alerts)
        {
            int count = 0;
            if (alerts == null || alerts.Length == 0)
            {
                return 0;
            }
            bool recentCombatHit = state.RecentCombatHit(now);
            bool crashed = !double.IsNaN(state.GroundContactAt);
            bool lowAlt = hasLastSample && lastSample.RadarAlt >= 0f && lastSample.RadarAlt < GroundImpactMaxRaltM;
            bool ejected = string.Equals(reason, "ejected", StringComparison.OrdinalIgnoreCase);
            bool stationaryOnGround = ejected && hasLastSample
                && lastSample.RadarAlt >= 0f && lastSample.RadarAlt < 3f
                && lastSample.Speed < 5f && lastSample.BrainMode < 0;

            if ((crashed || (lowAlt && !stationaryOnGround)) && !recentCombatHit && card.AirborneSeconds > 10f && count < alerts.Length)
            {
                card.DeathCause = "ground_impact";
                alerts[count++] = new AuditAlert
                {
                    Check = "ground_impact",
                    Detail = "CFIT (" + reason + ") at rAlt " + F(lastSample.RadarAlt) + " m, spd " + F(lastSample.Speed)
                        + " m/s, mode " + ModeName(lastSample.BrainMode)
                        + (crashed ? ", hit the ground " + F((float)(now - state.GroundContactAt)) + " s before" : ""),
                    Severity = AuditSeverity.Critical,
                    Value = lastSample.RadarAlt,
                    Limit = GroundImpactMaxRaltM,
                    Bit = BehaviorAuditState.BitGroundImpact,
                    ShouldDumpRecorder = true,
                };
            }
            else if (ejected && !recentCombatHit && count < alerts.Length)
            {
                bool neverFlew = hasLastSample && card.AirborneSeconds < NeverFlewMaxAirborneSec && lowAlt;
                card.DeathCause = neverFlew ? "takeoff_fail"
                    : hasLastSample && lastSample.Speed < JetStallSpeedMps ? "stall_eject" : "non_combat_eject";
                alerts[count++] = new AuditAlert
                {
                    Check = "non_combat_eject",
                    Detail = "ejected without recent combat hit (spd " + (hasLastSample ? F(lastSample.Speed) : "?")
                        + " m/s, alt " + (hasLastSample ? F(lastSample.Y) : "?") + " m, pitch "
                        + (hasLastSample ? F(lastSample.Pitch) : "?") + " deg)",
                    Severity = AuditSeverity.Critical,
                    Value = hasLastSample ? lastSample.Speed : 0f,
                    Limit = JetStallSpeedMps,
                    Bit = BehaviorAuditState.BitNonCombatEject,
                    ShouldDumpRecorder = true,
                };
            }
            else
            {
                card.DeathCause = recentCombatHit ? "combat" : reason;
            }

            bool isAgSortie = card.SpawnRole == MissionType.Strike || card.SpawnRole == MissionType.Sead
                || (hasLastSample && ((MissionType)lastSample.DirRole == MissionType.Strike || (MissionType)lastSample.DirRole == MissionType.Sead));
            if (isAgSortie && card.AgInit > 0 && card.AirborneSeconds >= 60f && card.AgUsedFraction() <= 0.5f && count < alerts.Length)
            {
                alerts[count++] = new AuditAlert
                {
                    Check = "ordnance_wasted",
                    Detail = "died after " + F(card.AirborneSeconds) + " s airborne with " + card.AgLast + "/" + card.AgInit
                        + " AG stores unfired (roles=" + (string.IsNullOrEmpty(card.LastRoles) ? card.SpawnRole.ToString() : card.LastRoles) + ")",
                    Severity = AuditSeverity.Medium,
                    Value = card.AgLast,
                    Limit = card.AgInit * 0.5f,
                    Bit = BehaviorAuditState.BitOrdnanceWasted,
                    ShouldDumpRecorder = false,
                };
            }

            return count;
        }

        private static string ModeName(int mode) => mode >= 0 ? BrainModes.Name(mode) : "none";

        private static string F(float v) => float.IsNaN(v) ? "?" : v.ToString("0.#", CultureInfo.InvariantCulture);
    }
}

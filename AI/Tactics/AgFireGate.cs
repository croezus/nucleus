using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Tactics
{
    /// <summary>
    /// Shared fire-time launch gate for vanilla <c>UseMissiles</c> shots (and coordinated salvo holds):
    /// BDA guard, A-G weapon vs aircraft check, IR hit estimate against flares, launch range discipline, EW suppression gate, A-G Pk threshold,
    /// and small over-horizon cruise salvo guard.
    /// </summary>
    internal static class AgFireGate
    {
        public const string ReasonBda = "bda";
        public const string ReasonWeaponOnAir = "weapon_on_air";
        public const string ReasonSalvoHold = "salvo_hold";
        public const string ReasonRangeHold = "range_hold";
        public const string ReasonJamHold = "jam_hold";
        public const string ReasonLowPk = "low_pk";
        public const string ReasonSmallSalvo = "small_salvo";
        /// <summary>An IR missile at an aircraft that would flare it off (tracker #71).</summary>
        public const string ReasonIrLowPk = "ir_low_pk";

        /// <summary>Not a reason of this gate: the target left the weapon's nose angle since vanilla's last check (tracker #92, <c>UseMissilesBdaPatch</c>).</summary>
        public const string ReasonBoresight = "boresight";

        /// <summary>Not a reason of this gate: vanilla has no line of sight to an ARAD target in range.</summary>
        public const string ReasonObscured = "obscured";

        /// <summary>Not a reason of this gate: a level bomb run too low for a nuclear bomb to arm (<c>UseBombsArmingPatch</c>).</summary>
        public const string ReasonNukeArm = "nuke_arm";

        /// <summary>A cruise missile released here would sink into the ground: the bot climbs first (ST2).</summary>
        public const string ReasonLaunchClimb = "launch_climb";

        private const float TraceHoldSeconds = 5f;
        private const float SelfDefenceLockMemorySeconds = 4.0f;

        public static bool Allows(BotState bot, Aircraft aircraft, Unit target)
        {
            return Allows(bot, aircraft, target, out _);
        }

        public static bool Allows(BotState bot, Aircraft aircraft, Unit target, out string reason)
        {
            reason = null;
            if (bot == null || target == null) // also a target destroyed since it was chosen
            {
                return true;
            }
            if (BdaGuard.On)
            {
                BdaVerdict v = BdaGuard.Judge(bot, target, Time.timeSinceLevelLoad);
                if (v != BdaVerdict.Clear)
                {
                    BdaGuard.TraceVeto(bot, target, v, BdaGuard.ByVanilla);
                    reason = ReasonBda;
                    return false;
                }
            }
            // 0.22.5: A-G launch range discipline — close into effective range when corridor ahead is safe (never holds cruise missiles; ARADs have their own distance).
            WeaponStation currentWeaponStation = aircraft != null && aircraft.weaponManager != null
                ? aircraft.weaponManager.currentWeaponStation : null;
            WeaponInfo wi = currentWeaponStation != null ? currentWeaponStation.WeaponInfo : null;
            if (wi != null && target is Aircraft tgtAircraft && !Director.TargetGate.AllowsWeaponOnAircraft(wi, tgtAircraft))
            {
                reason = ReasonWeaponOnAir;
                return false;
            }
            if (target is Aircraft irTarget && !Brain.MissileLaunch.VanillaIrShotOk(bot, aircraft, irTarget, currentWeaponStation))
            {
                reason = ReasonIrLowPk;
                return false;
            }
            if (wi != null && !(target is Aircraft) && !(target is Missile) && RiskConfig.On)
            {
                // Coordinated pair salvo hold: hold release until LaunchAt unless defending against an active SAM lock or incoming missile.
                // The id covers the whole burst; LaunchAt is NaN once the shooter's first missile is away.
                bool salvoActive = bot.Assignment != null && bot.Assignment.SalvoId != 0;
                if (salvoActive && !double.IsNaN(bot.Assignment.LaunchAt))
                {
                    float nowF = Time.timeSinceLevelLoad;
                    bool underAttack = (nowF - bot.Brain.LastLockAt <= SelfDefenceLockMemorySeconds) || HasActiveMissileThreat(bot);
                    if (!underAttack && nowF < bot.Assignment.LaunchAt)
                    {
                        reason = ReasonSalvoHold;
                        return false;
                    }
                }
                // BZ2: a raid waits for its close shot whatever the risk, but fires at once when a missile comes; no other hold.
                if (Brain.RaidControl.IsRaidTarget(bot, target))
                {
                    bool arad = wi.effectiveness.antiRadar > 0.25f;
                    if (!arad && !HasActiveMissileThreat(bot) && AgLaunchRange.ShouldHoldForCloserShot(
                        FastMath.Distance(aircraft.GlobalPosition(), target.GlobalPosition()), wi.targetRequirements.maxRange,
                        false, wi.overHorizon, wi.nuclear, false, 0f, 0f, 1f))
                    {
                        reason = ReasonRangeHold;
                        return false;
                    }
                    return true;
                }
                RiskGrid grid = Risk.RiskMap.GridOf(aircraft.NetworkHQ);
                if (grid != null)
                {
                    GlobalPosition self = aircraft.GlobalPosition();
                    GlobalPosition tgt = target.GlobalPosition();
                    float range = FastMath.Distance(self, tgt);
                    float maxRange = wi.targetRequirements.maxRange;
                    bool isArad = wi.effectiveness.antiRadar > 0.25f;
                    bool isOverHorizon = wi.overHorizon;
                    int band = RiskConfig.Bands.Of(aircraft.radarAlt);
                    RiskMask mask = Risk.RiskRoutes.MaskOf(bot);
                    float riskHere = grid.RiskAt(self.x, self.z, band, mask);
                    float dx = tgt.x - self.x;
                    float dz = tgt.z - self.z;
                    float horiz = Mathf.Sqrt(dx * dx + dz * dz);
                    float step = horiz > 1f ? Mathf.Min(3000f, horiz * 0.5f) / horiz : 0f;
                    float riskAhead = grid.RiskAt(self.x + dx * step, self.z + dz * step, band, mask);
                    float alr = Risk.RiskRoutes.AlrOf(bot);
                    // A coordinated salvo keeps its own launch points; helicopters fire from their hover.
                    bool atGuns = !salvoActive && !Director.TargetGate.IsHeloOrTiltwing(aircraft)
                        && Pure.Director.LaserDesignation.IsPowered(wi.laserGuided, wi.missile, wi.bomb, wi.glideBomb, wi.gun, wi.energy)
                        && Director.TargetGate.IsGunAirDefence(target);
                    if (AgLaunchRange.ShouldHoldForCloserShot(range, maxRange, isArad, isOverHorizon, wi.nuclear, false, riskHere, riskAhead, alr, atGuns))
                    {
                        reason = ReasonRangeHold;
                        return false;
                    }
                    // BL1: an ARAD from far out is shot down on its way. Not while the bot is locked or shot at: then it fires at once.
                    float aradClose = isArad && !salvoActive
                        ? AgLaunchRange.AradCloseMeters(BrainConfig.AradCloseRange.Value, Risk.RiskRoutes.SiteReach(aircraft.NetworkHQ, target)) : 0f;
                    // SP1, SP2: a fighter that popped up for the shot fires from there; at a forced radar nothing is waited for.
                    float popUpRange = isArad ? Risk.RiskRoutes.PopUpFireRange(bot, target.persistentID.Id) : 0f;
                    bool forcedSead = isArad && Risk.RiskRoutes.ForcedSead(bot, target.persistentID.Id);
                    if (AgLaunchRange.ShouldCloseInWithArad(range, aradClose, riskHere, riskAhead, alr) && range > popUpRange && !forcedSead
                        && Time.timeSinceLevelLoad - bot.Brain.LastLockAt > SelfDefenceLockMemorySeconds && !HasActiveMissileThreat(bot)
                        && bot.Tactics.AradHold.Holds(target.persistentID.Id, Time.timeSinceLevelLoad)) // SP3, last: it counts the held time
                    {
                        reason = ReasonRangeHold;
                        return false;
                    }
                    // Fire-time suppression gate: hold ARADs and long-range AGMs (>= 20 km / cruise) against active,
                    // unjammed radar SAMs when an EW/SOJ asset is airborne or in-package, requesting jamming first.
                    // Skipped while a coordinated salvo is active so two waits do not stack.
                    if (!salvoActive && !forcedSead
                        && (BrainConfig.RequireJamForLongRangeAg == null || BrainConfig.RequireJamForLongRangeAg.Value)
                        && SuppressionGate.IsGatedWeapon(isArad, isOverHorizon, wi.bomb && !wi.glideBomb, wi.nuclear, maxRange))
                    {
                        float nowF = Time.timeSinceLevelLoad;
                        uint tgtId = target.persistentID.Id;
                        FactionHQ hq = aircraft.NetworkHQ;
                        bool ewAvail = Director.JamCoordinator.HasAirborneJammer(hq);
                        if (ewAvail)
                        {
                            Director.TargetGate.InspectCoveringRadarSams(
                                hq, new XZ(self.x, self.z), new XZ(tgt.x, tgt.z), nowF,
                                out int radarSamCount, out bool allJammed, out Unit unjammedSam);
                            float elapsed = bot.JamHold.Elapsed(tgtId, nowF);
                            float maxHold = BrainConfig.JamHoldMaxSeconds != null
                                ? BrainConfig.JamHoldMaxSeconds.Value
                                : SuppressionGate.DefaultMaxHoldSeconds;
                            var gateInp = new SuppressionGateInput
                            {
                                IsArad = isArad,
                                IsOverHorizon = isOverHorizon,
                                IsGravityBomb = wi.bomb && !wi.glideBomb,
                                IsNuclear = wi.nuclear,
                                WeaponMaxRange = maxRange,
                                CoveringRadarSams = radarSamCount,
                                CoveringSamJammed = allJammed,
                                EwAssetAvailable = true,
                                RiskHere = riskHere,
                                Alr = alr,
                                HoldElapsedSeconds = elapsed,
                                MaxHoldSeconds = maxHold,
                                Range = horiz,
                                SalvoRounds = isOverHorizon ? Director.TargetGate.CountMatchingCruiseAmmo(aircraft) : 0,
                                NoHoldInside = isArad && Risk.RiskRoutes.TryCurrentSeadPoint(bot, out SeadPoint launch, out _)
                                    ? Mathf.Max(launch.Distance, aradClose) : aradClose,
                            };
                            if (SuppressionGate.ShouldHoldForJam(in gateInp))
                            {
                                bot.JamHold.Start(tgtId, nowF);
                                if (unjammedSam != null)
                                {
                                    Director.JamCoordinator.RequestJam(
                                        hq, unjammedSam, Pure.Director.JamRequestReason.StrikeBlocked,
                                        bot.Id, priority: 110f, ttlSeconds: 20f);
                                }
                                reason = ReasonJamHold;
                                return false;
                            }
                        }
                    }
                    // 0.22.9: A-G hit certainty gate — if covering/corridor AD drops Pk below threshold at outer range and
                    // closing is safe (riskAhead <= alr), hold fire to close in for a higher-certainty shot. Not for glide bombs:
                    // guns shoot them down from close range as well, so closing in only adds risk (tracker #147). A missile at a gun has its own range above (SV5).
                    if ((BrainConfig.AgShotPk == null || BrainConfig.AgShotPk.Value)
                        && !isArad && !isOverHorizon && !wi.glideBomb && !wi.nuclear && !atGuns && maxRange >= 8000f
                        && range > maxRange * 0.45f && riskHere <= alr * 0.85f && riskAhead <= alr)
                    {
                        float minPk = BrainConfig.AgShotPkMin != null ? BrainConfig.AgShotPkMin.Value : 0.25f;
                        AgShotPkResult pkRes = Director.TargetGate.EvaluateLiveAgShotPk(bot, aircraft, target, currentWeaponStation, out _);
                        if (pkRes.Pk < minPk)
                        {
                            reason = ReasonLowPk;
                            return false;
                        }
                    }
                    // Small/individual over-horizon cruise salvo guard: 1–2 lone cruise missiles facing heavy unjammed AD
                    // will still be intercepted; request EW jamming and hold briefly (bounded by JamHoldMaxSeconds, on the same
                    // per-target timer as the gate above). Skipped while a coordinated salvo is active.
                    if (!salvoActive
                        && (BrainConfig.AgShotPk == null || BrainConfig.AgShotPk.Value)
                        && isOverHorizon && !wi.nuclear && riskHere <= alr)
                    {
                        AgShotPkResult pkRes = Director.TargetGate.EvaluateLiveAgShotPk(bot, aircraft, target, currentWeaponStation, out int effSalvo);
                        if (AgShotPk.IsSmallSalvoBlocked(in pkRes, effSalvo))
                        {
                            float nowF = Time.timeSinceLevelLoad;
                            uint tgtId = target.persistentID.Id;
                            float maxHold = BrainConfig.JamHoldMaxSeconds != null
                                ? BrainConfig.JamHoldMaxSeconds.Value
                                : SuppressionGate.DefaultMaxHoldSeconds;
                            if (bot.JamHold.ShouldHold(tgtId, nowF, maxHold))
                            {
                                FactionHQ hq = aircraft.NetworkHQ;
                                Director.TargetGate.InspectCoveringRadarSams(
                                    hq, new XZ(self.x, self.z), new XZ(tgt.x, tgt.z), nowF,
                                    out _, out _, out Unit unjammedSam);
                                if (unjammedSam != null)
                                {
                                    Director.JamCoordinator.RequestJam(
                                        hq, unjammedSam, Pure.Director.JamRequestReason.StrikeBlocked,
                                        bot.Id, priority: 110f, ttlSeconds: 20f);
                                }
                                reason = ReasonSmallSalvo;
                                return false;
                            }
                        }
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// ST2: whether a cruise missile of this plane can be released now. False = the bot climbs for the launch
        /// (<see cref="CruiseHold"/>). Asked last, when nothing else holds the shot, so that the climb stays short.
        /// </summary>
        public static bool CruiseHeightOk(BotState bot, Aircraft aircraft, WeaponInfo weapon, float offNoseDeg)
        {
            if (weapon == null || !weapon.missile || !weapon.overHorizon || !bot.IsPlane || aircraft.rb == null
                || !ClimbOn || !AI.Terrain.TerrainMap.IsReady)
            {
                return true;
            }
            GlobalPosition p = aircraft.GlobalPosition();
            Vector3 v = aircraft.rb.linearVelocity;
            var flat = new Vector2(v.x, v.z);
            float ground = Mathf.Max(0f, AI.Terrain.TerrainMap.GroundAt(p.x, p.z));
            float highest = ground;
            if (flat.sqrMagnitude > 1f)
            {
                flat.Normalize();
                for (float d = AheadStep; d <= CruiseLaunch.LookAheadMeters; d += AheadStep)
                {
                    highest = Mathf.Max(highest, AI.Terrain.TerrainMap.GroundAt(p.x + flat.x * d, p.z + flat.y * d));
                }
            }
            return bot.Tactics.CruiseLaunch.Ready(Time.timeSinceLevelLoad, p.y - ground, p.y - highest, v.y, aircraft.speed, offNoseDeg);
        }

        /// <summary>Height above the ground of the running launch phase, or 0.</summary>
        public static float CruiseHold(BotState bot) => bot != null && bot.IsPlane && ClimbOn
            ? bot.Tactics.CruiseLaunch.Hold(Time.timeSinceLevelLoad) : 0f;

        private static bool ClimbOn => BrainConfig.CruiseLaunchClimb == null || BrainConfig.CruiseLaunchClimb.Value;

        private const float AheadStep = 300f;

        /// <summary>Writes <c>ag_hold</c>, at most once per <see cref="TraceHoldSeconds"/> and bot.</summary>
        public static void TraceHold(BotState bot, Aircraft aircraft, Unit target, WeaponInfo weapon, string reason)
        {
            float now = Time.timeSinceLevelLoad;
            if (now - bot.Tactics.LastAgHoldTrace < TraceHoldSeconds)
            {
                return;
            }
            bot.Tactics.LastAgHoldTrace = now;
            GlobalPosition self = aircraft.GlobalPosition();
            var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.AgHold);
            e.A = reason;
            e.B = weapon != null ? weapon.name : null;
            e.I0 = target.persistentID.Id;
            e.F0 = FastMath.Distance(self, target.GlobalPosition());
            e.F1 = weapon != null ? weapon.targetRequirements.maxRange : float.NaN;
            e.F2 = self.y;
            TraceLog.Emit(ref e, bot);
        }

        private static bool HasActiveMissileThreat(BotState bot)
        {
            var threats = bot.Tactics.Threats;
            for (int i = 0; i < threats.Count; i++)
            {
                Missile m = threats[i].Missile;
                if (m != null && !m.disabled)
                {
                    return true;
                }
            }
            return false;
        }
    }
}

using System;
using System.Collections.Generic;
using Nucleus.AI.Director;
using Nucleus.AI.Hosting;
using Nucleus.AI.Logistics;
using Nucleus.AI.Risk;
using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// 0.35: Tactical brain loop for hosted combat helicopters (<see cref="NucleusHeloCombatState"/>:
    /// SAH-46 Chicane, armed VL-49 Tarantula / UH-90 Ibis gunships).
    /// <list type="number">
    /// <item><b>MissileDefeat (NOE):</b> safe altitude floor (&gt;= 25 m AGL, fixing vanilla's ground-impact dive),
    /// DEM ridge-ducking, 0.35 IR pre-ramp flares, RadarJammer ECM, and Chicane flak chin turret cueing.</item>
    /// <item><b>Separate / RTB:</b> Winchester (no live A-G/gunship weapons), Bingo fuel, Battle Damage, or UpgradeRtb
    /// routed home via <see cref="RiskRoutes"/> A* into <c>AIHeloLandingState</c>, or to a supply point in the field
    /// (<see cref="FieldRearm"/>) into <see cref="FieldRearmState"/>.</item>
    /// <item><b>Egress:</b> post-strike or blocked-target NOE egress behind cover instead of hovering in place.</item>
    /// <item><b>Attack (NOE + Pop-Up):</b> NOE 35–55 m ingress along <see cref="RiskRoutes"/>, controlled pop-up (80–160 m)
    /// inside weapon range when terrain blocks LOS, then vanilla weapon firing / <see cref="TarantulaGunship"/>.</item>
    /// <item><b>Delegate:</b> <see cref="DirectorSteer"/> staging or <see cref="IdleLanding"/>.</item>
    /// </list>
    /// </summary>
    internal static class HeloBrainLoop
    {
        private const float LandingSwitchRange = 2200f;
        /// <summary>Low egress after a missile threat ended, s.</summary>
        private const float PostDefeatEgressSeconds = 8f;

        public static bool Usable(NucleusHeloCombatState s)
        {
            BotState bot = s.Bot;
            return bot != null && BrainConfig.On && !bot.Brain.Disabled && s.Hooked && bot.IsCombatHelo
                && (object)bot.Aircraft != null && bot.Aircraft != null && !bot.Aircraft.disabled;
        }

        public static void OnEnter(NucleusHeloCombatState s)
        {
            if (s.Bot == null)
            {
                return;
            }
            s.Bot.HeloMode = HeloMode.Delegate;
            s.Bot.HeloPopUp = false;
            s.Bot.HeloLastFlareAt = float.NegativeInfinity;
            s.Bot.HeloFlareOffAt = 0f;
            s.Bot.HeloJamOwned = false;
        }

        public static void OnLeave(NucleusHeloCombatState s)
        {
            if (s.Bot == null)
            {
                return;
            }
            ReleaseHeloCountermeasures(s.Bot, s.AircraftRef);
            s.RestoreVanillaDisplayName();
            s.Bot.HeloMode = HeloMode.Delegate;
            s.Bot.HeloPopUp = false;
            if (s.Bot.GunshipInverted)
            {
                s.Bot.GunshipInverted = false;
                if (s.AircraftRef != null)
                {
                    s.AircraftRef.SetFlightAssist(true);
                }
            }
        }

        /// <summary>1 Hz decision tick. Returns true if the helo brain handled the tick (skip vanilla 1 s).</summary>
        public static bool Tick1s(NucleusHeloCombatState s)
        {
            if (!Usable(s))
            {
                return false;
            }
            long perf = Perf.Begin(Subsystem.Brain);
            try
            {
                BotState bot = s.Bot;
                Aircraft a = s.AircraftRef;
                float now = Time.timeSinceLevelLoad;

                DamageCheck.Tick(bot, now);
                Capability cap = CapabilityReader.Of(a);
                bool winchester = cap.AgStores <= 0 && cap.GunshipCannonRange <= 0f;
                bool bingo = !s.VanillaFuelOk || a.GetFuelLevel() <= 0.16f;
                bool rtb = HeloTactics.ShouldRtb(winchester, bingo, bot.Brain.Damage.Rtb, bot.UpgradeRtb);
                bot.Brain.Fuel.Rtb = bingo;
                // Trigger brief post-salvo NOE egress when exiting MissileDefeat in contested airspace.
                if (bot.HeloMode == HeloMode.MissileDefeat && NearestIncomingMissile(a, out _, out _) == null)
                {
                    EndMissileDefeat(bot, a, now);
                }

                Missile threat = NearestIncomingMissile(a, out float mDist, out float mTti);
                HeloMode prev = bot.HeloMode;

                if (threat != null)
                {
                    bot.HeloMode = HeloMode.MissileDefeat;
                    bot.HeloPopUp = false;
                    s.SetBrainDisplayName(HeloTactics.DisplayName(HeloMode.MissileDefeat, false));
                    if (prev != HeloMode.MissileDefeat)
                    {
                        EmitHeloMode(bot, HeloMode.MissileDefeat, mDist);
                    }
                    return true;
                }

                if (rtb)
                {
                    bot.HeloMode = HeloMode.Separate;
                    bot.HeloPopUp = false;
                    s.SetBrainDisplayName(HeloTactics.DisplayName(HeloMode.Separate, false));
                    if (prev != HeloMode.Separate)
                    {
                        EmitHeloMode(bot, HeloMode.Separate, 0f);
                    }
                    float low = s.Parameters != null ? s.Parameters.lowFuelThreshold : 0.2f;
                    if (FieldRearm.Update(bot, winchester, bingo, low, now))
                    {
                        if (s.PilotRef != null && FieldRearm.FlatDistance(a.GlobalPosition(), bot.Field.Site) <= FieldRearm.LandingMeters)
                        {
                            FieldRearm.Land(bot, s.PilotRef);
                        }
                        return true;
                    }
                    Airbase home = s.NearestAirbase ?? (a.NetworkHQ != null ? a.NetworkHQ.GetNearestAirbase(a.transform.position) : null);
                    if (home != null && home.center != null)
                    {
                        float dHome = Vector3.Distance(a.transform.position, home.center.position);
                        if (dHome <= LandingSwitchRange && s.PilotRef != null && s.PilotRef.AIHeloLandingState != null)
                        {
                            s.PilotRef.SwitchState(s.PilotRef.AIHeloLandingState);
                            return true;
                        }
                    }
                    return true;
                }

                if (now < bot.HeloEgressUntil)
                {
                    bot.HeloMode = HeloMode.Egress;
                    bot.HeloPopUp = false;
                    s.SetBrainDisplayName(HeloTactics.DisplayName(HeloMode.Egress, false));
                    if (prev != HeloMode.Egress)
                    {
                        EmitHeloMode(bot, HeloMode.Egress, 0f);
                    }
                    return true;
                }

                Unit tgt = s.CurrentTarget;
                if (tgt != null && !tgt.disabled)
                {
                    WeaponInfo wi = s.CurrentWeaponInfo;
                    float maxR = wi != null && wi.targetRequirements.maxRange > 0f ? wi.targetRequirements.maxRange : 8000f;
                    float dist = Vector3.Distance(a.transform.position, tgt.transform.position);
                    bool isAir = tgt is Aircraft;
                    HeloMode next = isAir ? HeloMode.SelfDefence : HeloMode.Attack;
                    bool popUp = !isAir && dist <= maxR * 1.05f && !s.HasLineOfSight;
                    bot.HeloMode = next;
                    bot.HeloPopUp = popUp;
                    LookForSight(s, bot, a, tgt, isAir || !UsesPopUp(bot, wi, maxR), dist, maxR, now);
                    s.SetBrainDisplayName(HeloTactics.DisplayName(next, popUp));
                    if (prev != next)
                    {
                        EmitHeloMode(bot, next, dist);
                    }
                    // Let vanilla 1 s update weapon station selection, LoS, and firing mode while our FixedUpdate enforces NOE/pop-up.
                    return false;
                }

                bot.HeloMode = HeloMode.Delegate;
                bot.HeloPopUp = false;
                s.RestoreVanillaDisplayName();
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("HeloBrainLoop.Tick1s", e, s.AircraftRef);
                return false;
            }
            finally
            {
                Perf.End(Subsystem.Brain, perf);
            }
        }

        /// <summary>Per FixedUpdate. Returns true when HeloBrainLoop flew the aircraft this frame (skip vanilla FixedUpdate).</summary>
        public static bool Fixed(NucleusHeloCombatState s)
        {
            if (!Usable(s))
            {
                return false;
            }
            long perf = Perf.Begin(Subsystem.Brain);
            try
            {
                BotState bot = s.Bot;
                Aircraft a = s.AircraftRef;
                float now = Time.timeSinceLevelLoad;
                float minAlt = s.Parameters != null ? s.Parameters.minimumRadarAlt : 20f;
                Sensors.PreWarning.ScanDatalinkForBot(bot, now);
                RadarControl.TickAradEmcon(bot, now);

                // 1. MissileDefeat: safe NOE evasion (never dives into terrain), pre-ramp flares, ECM, flak turret cue.
                if (bot.HeloMode == HeloMode.MissileDefeat)
                {
                    Missile threat = NearestIncomingMissile(a, out float dist, out float tti);
                    if (threat == null)
                    {
                        // Usually seen here first (50 Hz), not in Tick1s: clean up and fall through to the egress below.
                        EndMissileDefeat(bot, a, now);
                    }
                    else
                    {
                        if (bot.GunshipInverted)
                        {
                            bot.GunshipInverted = false;
                            a.SetFlightAssist(true);
                        }
                        FlyMissileDefeat(s, bot, a, threat, dist, tti, minAlt, now);
                        return true;
                    }
                }

                // 2. Separate / RTB: fly home, or to a supply point in the field, along RiskRoutes A* at safe NOE altitude.
                if (bot.HeloMode == HeloMode.Separate)
                {
                    Airbase home = s.NearestAirbase ?? (a.NetworkHQ != null ? a.NetworkHQ.GetNearestAirbase(a.transform.position) : null);
                    bool field = bot.Field.Point != null;
                    if (!field && (home == null || home.center == null))
                    {
                        return false;
                    }
                    GlobalPosition goal = field ? bot.Field.Site : home.center.GlobalPosition();
                    if (RiskConfig.RoutingOn && RiskRoutes.Steer(bot, a, goal, 2400f, field ? "helo_field" : "helo_rtb", out GlobalPosition wp))
                    {
                        goal = wp;
                    }
                    float alt = HeloTactics.ComputeNoeAltitude(minAlt, 0f, 0f, true, false, true, a.radarAlt);
                    s.Destination = goal;
                    s.DesiredHeight = Mathf.Max(0f, alt - minAlt);
                    a.autopilot.AutoAim(goal, alt, Vector3.zero, Vector3.zero, followTerrain: true);
                    return true;
                }

                // 3. Egress: fly away from danger toward nearest own airbase via RiskRoutes at NOE.
                if (bot.HeloMode == HeloMode.Egress)
                {
                    Airbase home = s.NearestAirbase ?? (a.NetworkHQ != null ? a.NetworkHQ.GetNearestAirbase(a.transform.position) : null);
                    GlobalPosition goal = home != null && home.center != null
                        ? home.center.GlobalPosition()
                        : a.GlobalPosition() - a.transform.forward * 4000f;
                    if (RiskConfig.RoutingOn && RiskRoutes.Steer(bot, a, goal, 2500f, "helo_egress", out GlobalPosition wp))
                    {
                        goal = wp;
                    }
                    float alt = HeloTactics.ComputeNoeAltitude(minAlt, 0f, 0f, true, false, true, a.radarAlt);
                    s.Destination = goal;
                    s.DesiredHeight = Mathf.Max(0f, alt - minAlt);
                    a.autopilot.AutoAim(goal, alt, Vector3.zero, Vector3.zero, followTerrain: true);
                    return true;
                }

                // 4. Attack / SelfDefence: shape desiredHeight to NOE / Pop-Up before vanilla FixedUpdate runs weapon firing & AutoAim.
                if (bot.HeloMode == HeloMode.Attack && s.CurrentTarget != null && !s.CurrentTarget.disabled)
                {
                    WeaponInfo wi = s.CurrentWeaponInfo;
                    float maxR = wi != null && wi.targetRequirements.maxRange > 0f ? wi.targetRequirements.maxRange : 8000f;
                    float dist = Vector3.Distance(a.transform.position, s.CurrentTarget.transform.position);
                    float targetAgl = HeloTactics.ComputeNoeAltitude(minAlt, dist, maxR, s.HasLineOfSight, false, false, a.radarAlt);
                    // Only steer altitude when not in Tarantula 76mm gunship loiter (which manages its own high-altitude racetrack).
                    if (UsesPopUp(bot, wi, maxR))
                    {
                        if (bot.HeloSight.Kind == HeloSightKind.Move && !s.HasLineOfSight && !s.BreakingOff)
                        {
                            FlyToSight(s, bot, a, minAlt);
                            return true; // vanilla would write its own destination every step
                        }
                        if (bot.HeloSight.Kind == HeloSightKind.Climb)
                        {
                            float sight = Mathf.Max(minAlt, bot.HeloSight.Agl);
                            targetAgl = s.HasLineOfSight ? Mathf.Max(targetAgl, sight) : sight;
                        }
                        s.DesiredHeight = Mathf.Clamp(targetAgl - minAlt, 0f, 200f);
                    }
                }
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("HeloBrainLoop.Fixed", e, s.AircraftRef);
                return false;
            }
            finally
            {
                Perf.End(Subsystem.Brain, perf);
            }
        }

        /// <summary>False for the Tarantula's 76 mm gun, which flies a high circle of its own.</summary>
        private static bool UsesPopUp(BotState bot, WeaponInfo wi, float maxR) => !bot.GunshipInverted && (wi == null || !wi.gun || maxR < 5000f);

        /// <summary>HT1, 1 Hz: from which height or place the ground target comes into sight, by the terrain map.</summary>
        private static void LookForSight(NucleusHeloCombatState s, BotState bot, Aircraft a, Unit tgt, bool skip, float dist, float maxR, float now)
        {
            if (skip || !BrainConfig.HeloTerrain.Value || !Terrain.TerrainMap.IsReady || dist > maxR * 1.05f
                || a.NetworkHQ == null || !a.NetworkHQ.TryGetKnownPosition(tgt, out GlobalPosition at))
            {
                bot.HeloSight = default;
                return;
            }
            GlobalPosition own = a.GlobalPosition();
            WeaponInfo wi = s.CurrentWeaponInfo;
            HeloSightState before = bot.HeloSight;
            var look = new HeloSightInput
            {
                Now = now, TargetId = tgt.persistentID.Id, OwnX = own.x, OwnZ = own.z, RadarAlt = a.radarAlt,
                TargetX = at.x, TargetY = at.y, TargetZ = at.z,
                MinRange = (wi != null ? wi.targetRequirements.minRange : 0f) + 500f, // closer, vanilla breaks the attack off
                MaxRange = maxR, HasLos = s.HasLineOfSight,
            };
            HeloSight.Step(Terrain.TerrainMap.Grid, in look, ref bot.HeloSight);
            HeloSightState st = bot.HeloSight;
            bool newTarget = st.TargetId != before.TargetId;
            bool seen = look.HasLos && !newTarget && !before.Seen;
            bot.HeloSight.Seen = look.HasLos && !newTarget;
            if (seen || (!look.HasLos && (newTarget || before.Seen || st.Kind != before.Kind || st.Extra > before.Extra || st.X != before.X || st.Z != before.Z)))
            {
                var e = TraceEvent.Of(Subsystem.Brain, TraceKind.HeloTerrain);
                e.A = "sight";
                e.B = seen ? "seen" : st.Kind == HeloSightKind.Climb ? "climb" : st.Kind == HeloSightKind.Move ? "move" : "none";
                e.I0 = st.TargetId;
                e.F1 = a.radarAlt;
                e.F2 = dist;
                if (st.Kind == HeloSightKind.Climb)
                {
                    e.F0 = st.Agl;
                }
                if (st.Kind == HeloSightKind.Move)
                {
                    e.F3 = (float)st.X;
                    e.F4 = (float)st.Z;
                }
                e.F5 = st.Extra;
                e.F7 = Vector3.Angle(a.transform.forward, at - own); // vanilla fires missiles under 25 deg
                TraceLog.Emit(ref e, bot);
            }
        }

        /// <summary>Low towards the place of <see cref="HeloSightKind.Move"/>; the destination stays far ahead, or the autopilot brakes.</summary>
        private static void FlyToSight(NucleusHeloCombatState s, BotState bot, Aircraft a, float minAlt)
        {
            GlobalPosition own = a.GlobalPosition();
            var way = new Vector3((float)bot.HeloSight.X - own.x, 0f, (float)bot.HeloSight.Z - own.z);
            GlobalPosition goal = own + (way.sqrMagnitude > 1f ? way.normalized : a.transform.forward) * 2500f;
            float alt = Mathf.Max(minAlt, HeloTactics.NoeCruiseMeters);
            s.Destination = goal;
            s.DesiredHeight = Mathf.Max(0f, alt - minAlt);
            a.autopilot.AutoAim(goal, alt, Vector3.zero, Vector3.zero, followTerrain: true);
        }

        private static void FlyMissileDefeat(NucleusHeloCombatState s, BotState bot, Aircraft a, Missile m,
            float dist, float tti, float minAlt, float now)
        {
            Vector3 selfPos = a.transform.position;
            Vector3 toMsl = m.transform.position - selfPos;
            toMsl.y = 0f;
            Vector3 perp = toMsl.sqrMagnitude > 1f
                ? Vector3.Cross(toMsl.normalized, Vector3.up)
                : a.transform.right;
            if (Vector3.Dot(perp, a.transform.forward) < 0f)
            {
                perp = -perp;
            }

            if (TerrainMask.TryHeloCover(bot, a, m, dist, tti, now, out Vector3 cover))
            {
                perp = cover;
            }
            // Pick terrain-masked side if DEM shows a ridge shielding us on one side vs the other.
            else if (Terrain.TerrainMap.IsReady && toMsl.sqrMagnitude > 100f)
            {
                GlobalPosition gp = a.GlobalPosition();
                GlobalPosition leftPt = gp + (-perp) * 900f;
                GlobalPosition rightPt = gp + perp * 900f;
                float leftH = Terrain.TerrainMap.Grid.SampleHeight(leftPt.x, leftPt.z);
                float rightH = Terrain.TerrainMap.Grid.SampleHeight(rightPt.x, rightPt.z);
                if (leftH < rightH - 25f)
                {
                    perp = -perp;
                }
            }

            GlobalPosition evadeDest = a.GlobalPosition() + perp.normalized * 2500f;
            float safeAlt = HeloTactics.ComputeNoeAltitude(minAlt, dist, 0f, false, underThreat: true, egressing: false, a.radarAlt);
            s.Destination = evadeDest;
            s.DesiredHeight = Mathf.Max(0f, safeAlt - minAlt);
            a.autopilot.AutoAim(evadeDest, safeAlt, Vector3.zero, Vector3.zero, followTerrain: true);

            // Countermeasures: 0.35 IRSeeker pre-ramp sustained flare bursts or radar ECM, with immediate trigger release.
            if (bot.HeloFlareOffAt > 0f && now >= bot.HeloFlareOffAt)
            {
                bot.HeloFlareOffAt = 0f;
                byte flareSt = PilotProfile.Loadout(bot).FlareStation;
                if (flareSt != Vanilla.CountermeasureAccess.None && a.countermeasureTrigger
                    && a.countermeasureManager != null && a.countermeasureManager.activeIndex == flareSt)
                {
                    a.Countermeasures(false, flareSt);
                }
            }
            string seeker = m.GetSeekerType();
            MissileCounter counter = DefeatPlanner.CounterFor(seeker);
            if (counter == MissileCounter.None)
            {
                if (bot.HeloJamOwned || bot.HeloFlareOffAt > 0f)
                {
                    ReleaseHeloCountermeasures(bot, a);
                }
                return;
            }
            if (counter == MissileCounter.Jammer)
            {
                bool arhPassive = seeker == "ARH" && m.seekerMode == Missile.SeekerMode.passive;
                bool wantJam = DefeatPlanner.ShouldJam(arhPassive, dist, tti);
                if (CnoEvilCompat.Active)
                {
                    wantJam = RadarDefence.WantEcm(bot, a, m, dist, tti, wantJam, RadarDefence.InNotch(a, m, bot.HeloJamOwned), bot.HeloFlareOffAt <= 0f)
                        && !RadarDefence.Pulsing(bot);
                }
                byte jamSt = PilotProfile.Loadout(bot).JammerStation;
                if (jamSt != Vanilla.CountermeasureAccess.None)
                {
                    bool active = a.countermeasureTrigger && a.countermeasureManager != null && a.countermeasureManager.activeIndex == jamSt;
                    if (wantJam && !active)
                    {
                        bot.HeloFlareOffAt = 0f;
                        a.Countermeasures(true, jamSt);
                        bot.HeloJamOwned = true;
                    }
                    else if (!wantJam && active && bot.HeloJamOwned)
                    {
                        a.Countermeasures(false, jamSt);
                        bot.HeloJamOwned = false;
                    }
                }
            }
            else
            {
                if (bot.HeloJamOwned)
                {
                    ReleaseHeloCountermeasures(bot, a);
                }
                WeaponInfo info = m.GetWeaponInfo();
                PilotProfile.TryGetIrRamp(info, out float rampStart, out _);
                bool coldAirframe = VisionTick.CombatIrIntensity(a) < 0.85f;
                FlareProgram prog = DefeatPlanner.ComputeFlareProgram(
                    bot.Tactics.Skill, dist, info != null ? info.targetRequirements.maxRange : 0f, tti,
                    m.timeSinceSpawn, rampStart, coldAirframe, TacticsConfig.FlareIntervalScale.Value);
                if (!prog.Active)
                {
                    if (bot.HeloFlareOffAt > 0f)
                    {
                        ReleaseHeloCountermeasures(bot, a);
                    }
                }
                else if (bot.HeloFlareOffAt <= 0f && now >= bot.HeloLastFlareAt)
                {
                    byte flareSt = PilotProfile.Loadout(bot).FlareStation;
                    if (flareSt != Vanilla.CountermeasureAccess.None && Vanilla.CountermeasureAccess.Ammo(a.countermeasureManager, flareSt) > 0)
                    {
                        a.Countermeasures(true, flareSt);
                        bot.HeloFlareOffAt = now + prog.BurstHoldSeconds;
                        bot.HeloLastFlareAt = bot.HeloFlareOffAt + Mathf.Max(0.10f, Rng.Main.Jitter(prog.BurstGapSeconds, 0.15f));
                    }
                }
            }

            // Cue flak chin turret (e.g. SAH-46 Chicane proximity-fuze chaingun) onto incoming missile.
            CueFlakTurret(a, m);
        }

        /// <summary>The missile threat is over: release the countermeasures and start the short low egress (Tick1s still puts RTB first).</summary>
        private static void EndMissileDefeat(BotState bot, Aircraft a, float now)
        {
            ReleaseHeloCountermeasures(bot, a);
            bot.HeloEgressUntil = now + PostDefeatEgressSeconds;
            bot.HeloMode = HeloMode.Egress;
            bot.HeloPopUp = false;
            EmitHeloMode(bot, HeloMode.Egress, 0f);
        }

        private static void ReleaseHeloCountermeasures(BotState bot, Aircraft a)
        {
            if (bot == null)
            {
                return;
            }
            if ((bot.HeloJamOwned || bot.HeloFlareOffAt > 0f) && a != null && a.countermeasureTrigger && a.countermeasureManager != null)
            {
                a.Countermeasures(false, a.countermeasureManager.activeIndex);
            }
            bot.HeloJamOwned = false;
            bot.HeloFlareOffAt = 0f;
            bot.HeloLastFlareAt = float.NegativeInfinity;
        }

        private static void CueFlakTurret(Aircraft aircraft, Missile reacting)
        {
            List<WeaponStation> stations = aircraft.weaponStations;
            if (stations == null)
            {
                return;
            }
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponStation ws = stations[i];
                if (ws == null || ws.Ammo <= 0 || ws.WeaponInfo == null || !ws.WeaponInfo.gun || !ws.HasTurret())
                {
                    continue;
                }
                WeaponFacts wf = CapabilityReader.Facts(ws.WeaponInfo, ws.Ammo);
                if (!wf.Flak)
                {
                    continue;
                }
                float maxRange = ws.WeaponInfo.targetRequirements.maxRange > 0f ? ws.WeaponInfo.targetRequirements.maxRange : 3500f;
                if (Vector3.Distance(aircraft.transform.position, reacting.transform.position) > maxRange * 1.15f)
                {
                    continue;
                }
                Turret turret = ws.GetTurret();
                if (turret != null && turret.isActiveAndEnabled)
                {
                    turret.SetTarget(reacting.persistentID, ws.Number);
                    ws.Fire(aircraft, reacting);
                    return;
                }
            }
        }

        internal static Missile NearestIncomingMissile(Aircraft a, out float bestDist, out float bestTti)
        {
            bestDist = float.MaxValue;
            bestTti = float.PositiveInfinity;
            MissileWarning mw = a.GetMissileWarningSystem();
            int known = mw != null && mw.knownMissiles != null ? mw.knownMissiles.Count : 0;
            List<MissileThreat> remembered = RadarDefence.Remembered(a);
            int count = known + (remembered != null ? remembered.Count : 0);
            if (count == 0)
            {
                return null;
            }
            Missile best = null;
            Vector3 selfPos = a.transform.position;
            Vector3 ownVel = a.rb != null ? a.rb.linearVelocity : Vector3.zero;
            PersistentID me = a.persistentID;
            for (int i = 0; i < count; i++)
            {
                Missile m = i < known ? mw.knownMissiles[i] : remembered[i - known].Missile;
                if (m == null || m.disabled || m.targetID != me)
                {
                    continue;
                }
                Vector3 toMe = selfPos - m.transform.position;
                float d = toMe.magnitude;
                if (d < bestDist && d <= 18000f)
                {
                    Vector3 mv = m.rb != null ? m.rb.linearVelocity : Vector3.zero;
                    float closure = d > 1f ? Vector3.Dot(toMe / d, mv - ownVel) : 0f;
                    if (closure > -20f)
                    {
                        float tti = DefencePlanner.TimeToImpact(d, closure);
                        if (d <= 12000f || tti <= 14f)
                        {
                            bestDist = d;
                            bestTti = tti;
                            best = m;
                        }
                    }
                }
            }
            return best;
        }

        private static void EmitHeloMode(BotState bot, HeloMode to, float dist)
        {
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainMode);
            e.A = HeloTactics.ModeName(to);
            e.B = "helo";
            e.F0 = dist;
            TraceLog.Emit(ref e, bot);
        }
    }
}

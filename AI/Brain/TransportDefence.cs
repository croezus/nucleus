using System.Collections.Generic;
using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// Server-side missile defence helper for transport aircraft (<c>AIPilotTransportState</c> e.g. C-75 Mercator,
    /// <c>AIHeloTransportState</c> e.g. VL-49 Tarantula / UH-90 Ibis) so they do not fly straight and tank incoming
    /// missiles detected via vanilla warning or server-side datalink promotion (<see cref="Sensors.PreWarning.ScanDatalinkForBot"/>).
    /// </summary>
    internal static class TransportDefence
    {
        private const float MaxEvadeDistMeters = 18000f;
        private const float MaxEvadeTtiSeconds = 14f;

        /// <summary>
        /// Server-side FixedUpdate tick: manages Radar ECM jamming and 0.35 pre-ramp IR flares for transport bots
        /// based on <c>MissileWarning.knownMissiles</c>, cleanly releasing triggers when no missile threatens.
        /// </summary>
        public static void TickCountermeasures(BotState bot, Aircraft aircraft, float now)
        {
            if (bot == null || aircraft == null || aircraft.disabled || !aircraft.IsServer || aircraft.Player != null)
            {
                return;
            }
            RadarControl.TickAradEmcon(bot, now);
            if (bot.HeloFlareOffAt > 0f && now >= bot.HeloFlareOffAt)
            {
                bot.HeloFlareOffAt = 0f;
                byte flareSt = PilotProfile.Loadout(bot).FlareStation;
                if (flareSt != Vanilla.CountermeasureAccess.None && aircraft.countermeasureTrigger
                    && aircraft.countermeasureManager != null && aircraft.countermeasureManager.activeIndex == flareSt)
                {
                    aircraft.Countermeasures(false, flareSt);
                }
            }

            Missile threat = NearestThreat(aircraft, out float dist, out float tti);
            if (threat == null)
            {
                if (bot.HeloJamOwned || bot.HeloFlareOffAt > 0f)
                {
                    ReleaseCountermeasures(bot, aircraft);
                }
                return;
            }

            string seeker = threat.GetSeekerType();
            MissileCounter counter = DefeatPlanner.CounterFor(seeker);
            if (counter == MissileCounter.None)
            {
                if (bot.HeloJamOwned || bot.HeloFlareOffAt > 0f)
                {
                    ReleaseCountermeasures(bot, aircraft);
                }
                return;
            }
            if (counter == MissileCounter.Jammer)
            {
                bool arhPassive = seeker == "ARH" && threat.seekerMode == Missile.SeekerMode.passive;
                bool wantJam = DefeatPlanner.ShouldJam(arhPassive, dist, tti);
                if (CnoEvilCompat.Active)
                {
                    wantJam = RadarDefence.WantEcm(bot, aircraft, threat, dist, tti, wantJam, RadarDefence.InNotch(aircraft, threat, bot.HeloJamOwned), bot.HeloFlareOffAt <= 0f)
                        && !RadarDefence.Pulsing(bot);
                }
                byte jamSt = PilotProfile.Loadout(bot).JammerStation;
                if (jamSt != Vanilla.CountermeasureAccess.None)
                {
                    bool active = aircraft.countermeasureTrigger && aircraft.countermeasureManager != null
                        && aircraft.countermeasureManager.activeIndex == jamSt;
                    if (wantJam && !active)
                    {
                        bot.HeloFlareOffAt = 0f;
                        aircraft.Countermeasures(true, jamSt);
                        bot.HeloJamOwned = true;
                    }
                    else if (!wantJam && active && bot.HeloJamOwned)
                    {
                        aircraft.Countermeasures(false, jamSt);
                        bot.HeloJamOwned = false;
                    }
                }
            }
            else
            {
                if (bot.HeloJamOwned)
                {
                    ReleaseCountermeasures(bot, aircraft);
                }
                WeaponInfo info = threat.GetWeaponInfo();
                PilotProfile.TryGetIrRamp(info, out float rampStart, out _);
                bool coldAirframe = VisionTick.CombatIrIntensity(aircraft) < 0.85f;
                FlareProgram prog = DefeatPlanner.ComputeFlareProgram(
                    bot.Tactics.Skill, dist, info != null ? info.targetRequirements.maxRange : 0f, tti,
                    threat.timeSinceSpawn, rampStart, coldAirframe, TacticsConfig.FlareIntervalScale.Value);
                if (!prog.Active)
                {
                    if (bot.HeloFlareOffAt > 0f)
                    {
                        ReleaseCountermeasures(bot, aircraft);
                    }
                }
                else if (bot.HeloFlareOffAt <= 0f && now >= bot.HeloLastFlareAt)
                {
                    byte flareSt = PilotProfile.Loadout(bot).FlareStation;
                    if (flareSt != Vanilla.CountermeasureAccess.None
                        && Vanilla.CountermeasureAccess.Ammo(aircraft.countermeasureManager, flareSt) > 0)
                    {
                        aircraft.Countermeasures(true, flareSt);
                        bot.HeloFlareOffAt = now + prog.BurstHoldSeconds;
                        bot.HeloLastFlareAt = bot.HeloFlareOffAt + Mathf.Max(0.10f, Rng.Main.Jitter(prog.BurstGapSeconds, 0.15f));
                    }
                }
            }
        }

        /// <summary>
        /// Computes a perpendicular beam / DEM terrain-masking evasion waypoint when an urgent incoming missile threatens
        /// a transport aircraft (Mercator or Tarantula/Ibis) on a Nucleus logistics task.
        /// </summary>
        public static bool TrySteerEvade(BotState bot, Aircraft aircraft, bool isHelo,
            out GlobalPosition evadeDest, out float evadeAlt)
        {
            evadeDest = default;
            evadeAlt = 0f;
            if (bot == null || aircraft == null || aircraft.disabled || !aircraft.IsServer || aircraft.Player != null)
            {
                return false;
            }
            Missile threat = NearestThreat(aircraft, out float dist, out float tti);
            if (threat == null)
            {
                return false;
            }
            if (dist > MaxEvadeDistMeters && tti > MaxEvadeTtiSeconds)
            {
                return false;
            }

            Vector3 selfPos = aircraft.transform.position;
            Vector3 toMsl = threat.transform.position - selfPos;
            toMsl.y = 0f;
            Vector3 perp = toMsl.sqrMagnitude > 1f
                ? Vector3.Cross(toMsl.normalized, Vector3.up)
                : aircraft.transform.right;
            if (Vector3.Dot(perp, aircraft.transform.forward) < 0f)
            {
                perp = -perp;
            }
            if (isHelo && TerrainMask.TryHeloCover(bot, aircraft, threat, dist, tti, Time.timeSinceLevelLoad, out Vector3 cover))
            {
                perp = cover;
            }
            else if (Terrain.TerrainMap.IsReady && toMsl.sqrMagnitude > 100f)
            {
                GlobalPosition gp = aircraft.GlobalPosition();
                GlobalPosition leftPt = gp + (-perp) * 900f;
                GlobalPosition rightPt = gp + perp * 900f;
                float leftH = Terrain.TerrainMap.Grid.SampleHeight(leftPt.x, leftPt.z);
                float rightH = Terrain.TerrainMap.Grid.SampleHeight(rightPt.x, rightPt.z);
                if (leftH < rightH - 25f)
                {
                    perp = -perp;
                }
            }

            evadeDest = aircraft.GlobalPosition() + perp.normalized * (isHelo ? 2500f : 4000f);
            float minAlt = aircraft.definition != null && aircraft.definition.aircraftParameters != null
                ? aircraft.definition.aircraftParameters.minimumRadarAlt
                : (isHelo ? 30f : 90f);
            evadeAlt = isHelo
                ? Mathf.Max(minAlt, 35f)
                : Mathf.Max(minAlt + 30f, 110f);
            return true;
        }

        /// <summary>
        /// Releases active transport countermeasures when leaving transport state. A radar silence against an ARAD goes on
        /// (<see cref="RadarControl.TickGround"/>).
        /// </summary>
        public static void Release(BotState bot, Aircraft aircraft)
        {
            ReleaseCountermeasures(bot, aircraft);
        }

        private static void ReleaseCountermeasures(BotState bot, Aircraft aircraft)
        {
            if (bot == null)
            {
                return;
            }
            if ((bot.HeloJamOwned || bot.HeloFlareOffAt > 0f) && aircraft != null
                && aircraft.countermeasureTrigger && aircraft.countermeasureManager != null)
            {
                aircraft.Countermeasures(false, aircraft.countermeasureManager.activeIndex);
            }
            bot.HeloJamOwned = false;
            bot.HeloFlareOffAt = 0f;
            bot.HeloLastFlareAt = float.NegativeInfinity;
        }

        /// <summary>Time to impact of the nearest missile, s; infinite = none.</summary>
        public static float MissileSeconds(Aircraft aircraft)
        {
            NearestThreat(aircraft, out _, out float tti);
            return tti;
        }

        private static Missile NearestThreat(Aircraft aircraft, out float bestDist, out float bestTti)
        {
            bestDist = float.MaxValue;
            bestTti = float.PositiveInfinity;
            MissileWarning mw = aircraft.GetMissileWarningSystem();
            int known = mw != null && mw.knownMissiles != null ? mw.knownMissiles.Count : 0;
            List<MissileThreat> remembered = RadarDefence.Remembered(aircraft);
            int count = known + (remembered != null ? remembered.Count : 0);
            if (count == 0)
            {
                return null;
            }
            Missile best = null;
            Vector3 selfPos = aircraft.transform.position;
            Vector3 ownVel = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
            PersistentID me = aircraft.persistentID;
            for (int i = 0; i < count; i++)
            {
                Missile m = i < known ? mw.knownMissiles[i] : remembered[i - known].Missile;
                if (m == null || m.disabled || m.targetID != me)
                {
                    continue;
                }
                Vector3 toMe = selfPos - m.transform.position;
                float d = toMe.magnitude;
                Vector3 mv = m.rb != null ? m.rb.linearVelocity : Vector3.zero;
                float closure = d > 1f ? Vector3.Dot(toMe / d, mv - ownVel) : 0f;
                if (closure <= -15f)
                {
                    continue;
                }
                float tti = DefencePlanner.TimeToImpact(d, closure);
                if ((d <= MaxEvadeDistMeters || tti <= MaxEvadeTtiSeconds) && d < bestDist)
                {
                    bestDist = d;
                    bestTti = tti;
                    best = m;
                }
            }
            return best;
        }
    }
}

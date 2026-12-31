using System;
using HarmonyLib;
using Nucleus.AI.Brain;
using Nucleus.AI.Director;
using Nucleus.AI.Risk;
using Nucleus.AI.Tactics;
using Nucleus.AI.Vanilla;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.Patches
{
    // Phase 4 — risk map consumer (ROADMAP phase 4). Signatures and field names: IL 0.34.6.

    /// <summary>
    /// Risk-aware route to a ground target: vanilla <c>FlyToTarget(checkMode: true)</c> (1 s) sets <c>destination</c> to the
    /// target's known position plus lead; the per-frame control flies it until the next check. The postfix swaps it for the
    /// next waypoint of the safest route while the bot is outside its attack radius. Server bots only (the combat state exists
    /// only for them); unregistered aircraft, air targets and the attack modes stay vanilla.
    /// </summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), "FlyToTarget")]
    internal static class RiskFlyToTargetPatch
    {
        private static void Postfix(AIPilotCombatModes __instance, bool checkMode, Aircraft ___aircraft, Unit ___currentTarget,
            WeaponInfo ___currentWeaponInfo, ref GlobalPosition ___destination, ref bool ___followTerrain, bool ___targetObscured)
        {
            if (!checkMode || !RiskConfig.RoutingOn)
            {
                return;
            }
            try
            {
                RiskRoutes.OnFlyToTarget(__instance, ___aircraft, ___currentTarget, ___currentWeaponInfo, ref ___destination, ref ___followTerrain,
                    ___targetObscured);
            }
            catch (Exception e)
            {
                PatchGuard.Report("FlyToTarget.RiskRoute.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>
    /// TF6 (tracker #78): vanilla <c>FlyToTarget</c> runs after <c>ManageAltitude</c> in the same 1 s check and replaces the height with that
    /// of an air target at any distance. Until the target is near weapon range the height ordered by <see cref="ManageAltitudePatch"/> stays.
    /// </summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), "FlyToTarget")]
    internal static class AirTargetHeightPatch
    {
        private static void Prefix(float ___targetHeight, out float __state)
        {
            __state = ___targetHeight;
        }

        private static void Postfix(bool checkMode, Aircraft ___aircraft, Unit ___currentTarget, WeaponInfo ___currentWeaponInfo,
            float ___targetDist, ref float ___targetHeight, float __state)
        {
            // Only a low order is kept: an aircraft sent higher than the mask band has its own reasons.
            if (!checkMode || !(___currentTarget is Aircraft) || ___targetHeight <= __state || __state > RiskBands.DefaultMaskTop
                || BrainConfig.LowAltEnabled == null || !BrainConfig.LowAltEnabled.Value)
            {
                return;
            }
            try
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot == null || !bot.IsPlane || RiskRoutes.KeepsOwnAltitude(bot, ___aircraft))
                {
                    return;
                }
                Assignment a = DirectorConfig.On ? bot.Assignment : null;
                if (a != null && (a.AwacsHunt || a.LaserBmd))
                {
                    return;
                }
                float range = ___currentWeaponInfo != null ? ___currentWeaponInfo.targetRequirements.maxRange : 0f;
                if (LowAltPolicy.KeepLowForAirTarget(___targetDist, range))
                {
                    ___targetHeight = __state;
                    bot.Scorecard.AirTargetLowSeconds += 1f;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("FlyToTarget.AirTargetHeight.Postfix", e, ___aircraft);
            }
        }
    }

    /// <summary>
    /// 0.22.6: Altitude doctrine in vanilla <c>AIPilotCombatModes.ManageAltitude</c> (1 s check):
    /// <list type="bullet">
    /// <item>AWACS / SOJ: disables <c>followTerrain</c> and holds the configured high-altitude band (5,000–8,000 m, default ~7,620 m / 25k ft).</item>
    /// <item>Other planes in <c>NoTarget</c> / <c>FlyingToTarget</c>: applies speed- and G-scaled <see cref="LowAltPolicy"/> (&lt; 90 m AGL for agile jets),
    /// with exceptions for glide bombs and pop-up attacks (terrain-obscured targets or terminal bomb/laser delivery).</item>
    /// </list>
    /// </summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), "ManageAltitude")]
    internal static class ManageAltitudePatch
    {
        private static readonly int FlyingToTargetMode = CombatModesAccess.AttackModeValue("FlyingToTarget");

        private static void Postfix(AIPilotCombatModes __instance, Aircraft ___aircraft, Unit ___currentTarget,
            WeaponInfo ___currentWeaponInfo, bool ___targetObscured, float ___targetDist,
            ref float ___targetHeight, ref bool ___followTerrain)
        {
            try
            {
                BotState bot = BotRegistry.Get(___aircraft);
                if (bot == null || !bot.IsPlane || ___aircraft == null || ___aircraft.disabled)
                {
                    return;
                }
                Assignment a = DirectorConfig.On ? bot.Assignment : null;
                bool isAwacsOrSoj = (PilotProfile.Loadout(bot).IsAwacs && (a == null || a.Role == MissionType.Awacs))
                    || (a != null && (a.Role == MissionType.Awacs || a.Role == MissionType.Soj));
                if (isAwacsOrSoj)
                {
                    float minAlt = DirectorConfig.AwacsMinAltitude != null ? DirectorConfig.AwacsMinAltitude.Value : 5000f;
                    float maxAlt = DirectorConfig.AwacsMaxAltitude != null ? DirectorConfig.AwacsMaxAltitude.Value : 8000f;
                    float prefAlt = DirectorConfig.AwacsAltitude != null ? DirectorConfig.AwacsAltitude.Value : 7620f;
                    ___followTerrain = false;
                    ___targetHeight = Mathf.Clamp(prefAlt, minAlt, Mathf.Max(minAlt, maxAlt));
                    return;
                }
                if (a != null && a.Stratobomb)
                {
                    ___followTerrain = false;
                    return;
                }
                if (RiskRoutes.HoldsHigh(bot, ___aircraft, out float holdMsl, out float below))
                {
                    // Heavy SEAD: the band of the plan up to the launch, also after the route has ended. A fighter on SEAD: its pop-up (SP1).
                    ___followTerrain = false;
                    ___targetHeight = holdMsl - below;
                    return;
                }
                if (bot.Route.Active && bot.Route.ForceVeryHighAlt)
                {
                    GlobalPosition sp = ___aircraft.GlobalPosition();
                    float ground = AI.Terrain.TerrainMap.IsReady ? AI.Terrain.TerrainMap.GroundAt(sp.x, sp.z) : 0f;
                    ___followTerrain = false;
                    ___targetHeight = RiskRoutes.HighBandMsl(___aircraft, RiskBands.VeryHigh, ground);
                    return;
                }
                if (BrainConfig.LowAltEnabled == null || !BrainConfig.LowAltEnabled.Value)
                {
                    return;
                }
                int mode = CombatModesAccess.GetAttackMode(__instance);
                if (mode != CombatModesAccess.NoTargetMode && mode != FlyingToTargetMode)
                {
                    return;
                }
                bool ordered = RiskRoutes.AltitudeOrdered(bot);
                int band = RiskRoutes.BandOf(bot, ___aircraft);
                if (ordered && band == RiskBands.General)
                {
                    GlobalPosition gp = ___aircraft.GlobalPosition();
                    float under = AI.Terrain.TerrainMap.IsReady ? AI.Terrain.TerrainMap.GroundAt(gp.x, gp.z) : 0f;
                    ___followTerrain = false;
                    ___targetHeight = RiskRoutes.HighBandMsl(___aircraft, band, under);
                    return;
                }
                if (ordered && band == RiskBands.Mask)
                {
                    ___followTerrain = true;
                    ___targetHeight = RiskConfig.MaskRef.Value;
                    return;
                }
                bool hasTarget = ___currentTarget != null;
                bool hasGlideBomb = ___currentWeaponInfo != null && ___currentWeaponInfo.glideBomb;
                if (!hasGlideBomb && !hasTarget)
                {
                    Capability cap = CapabilityReader.Of(___aircraft);
                    hasGlideBomb = cap.GlideBombStores > 0 && cap.GlideBombStores == cap.AgStores;
                }
                hasGlideBomb &= !(ordered && bot.Route.OwnAltitude); // the plan sends a glide bomber low only when its own altitude is too hot
                bool popUp = false;
                if (hasTarget && !RiskRoutes.LowToSeadPoint(bot) && (BrainConfig.LowAltPopUp == null || BrainConfig.LowAltPopUp.Value))
                {
                    if (___targetObscured
                        && LowAltPolicy.PopUpForHidden(___targetDist, ___currentWeaponInfo != null ? ___currentWeaponInfo.targetRequirements.maxRange : 0f))
                    {
                        popUp = true;
                    }
                    else if (___currentWeaponInfo != null && (___currentWeaponInfo.bomb || ___currentWeaponInfo.laserGuided)
                        && ___targetDist <= Mathf.Max(6000f, ___currentWeaponInfo.targetRequirements.maxRange * 0.8f))
                    {
                        popUp = true;
                    }
                }
                float gLim = bot.Brain.Fbw.Known ? bot.Brain.Fbw.GLimit : 7f;
                float baseM = BrainConfig.LowAltBaseMeters != null ? BrainConfig.LowAltBaseMeters.Value : LowAltPolicy.DefaultBaseMeters;
                float maxM = BrainConfig.LowAltMaxMeters != null ? BrainConfig.LowAltMaxMeters.Value : LowAltPolicy.DefaultMaxMeters;
                float lowAgl = LowAltPolicy.TargetRadarAlt(
                    ___aircraft.speed, gLim, ___aircraft.GetAircraftParameters().minimumRadarAlt, ___aircraft.maxRadius,
                    false, false, hasGlideBomb, popUp, true, baseM, maxM);
                if (lowAgl > 0f)
                {
                    lowAgl = RiskRoutes.LowRadarAlt(bot, ___aircraft);
                    if (band == RiskBands.Nap && RiskRoutes.CanNap(bot, ___aircraft))
                    {
                        lowAgl = LowAltPolicy.NapRadarAlt(___aircraft.speed, gLim);
                    }
                    if (a != null && a.Role == MissionType.Sead && ___aircraft.maxRadius >= AltBandPolicy.HeavyMinRadius)
                    {
                        lowAgl = Mathf.Max(lowAgl, 180f);
                    }
                    ___targetHeight = lowAgl;
                    ___followTerrain = true;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("ManageAltitude.Postfix", e, ___aircraft);
            }
        }
    }
}

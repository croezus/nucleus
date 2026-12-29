using System;
using HarmonyLib;
using Nucleus.AI.Airfield;
using Nucleus.AI.Brain;
using Nucleus.AI.Logistics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.Patches
{
    // Terrain following on the DEM for every vanilla caller of AutoAim(followTerrain): brain modes, vanilla attack runs, the way home.
    // Signatures: IL 0.35.

    /// <summary>
    /// Remembers for the calls below whether this <c>AutoAim</c> steers the nose or the flight path (main thread, not reentrant), and lowers
    /// the height of the way home (TF6, <see cref="LowAltPolicy.HomeHold"/>) or flies it itself (TF7, <see cref="LowFlight.TryFlyHome"/>).
    /// </summary>
    [HarmonyPatch(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim), new[]
    {
        typeof(GlobalPosition), typeof(bool), typeof(bool), typeof(bool),
        typeof(float), typeof(float), typeof(bool), typeof(float), typeof(Vector3),
    })]
    internal static class TerrainFollowAimPatch
    {
        internal static bool AimNose;
        internal static bool Following;

        private static bool Prefix(AutopilotPlane __instance, GlobalPosition toDestination, bool aimVelocity, ref bool followTerrain, ref float altitudeHold)
        {
            AimNose = !aimVelocity;
            LaunchPhase(__instance.aircraft, ref followTerrain, ref altitudeHold);
            Following = followTerrain;
            Aircraft home = RunwayControl.JoiningAircraft;
            if (home == null || !followTerrain || !TerrainFollower.On || BrainConfig.LowWayHome == null || !BrainConfig.LowWayHome.Value
                || BrainConfig.LowAltEnabled == null || !BrainConfig.LowAltEnabled.Value)
            {
                return true;
            }
            try
            {
                BotState bot = BotRegistry.Get(home);
                if (bot == null || !bot.IsPlane)
                {
                    return true;
                }
                bot.Scorecard.HomeSeconds += Time.fixedDeltaTime;
                float dist = FastMath.Distance(toDestination, home.GlobalPosition());
                bot.Brain.HomeDist = dist;
                long perf = Perf.Begin(Subsystem.Brain);
                bool flown = LowFlight.TryFlyHome(bot, home, toDestination, altitudeHold, dist);
                Perf.End(Subsystem.Brain, perf);
                if (flown)
                {
                    return false;
                }
                altitudeHold = LowAltPolicy.HomeHold(altitudeHold, AI.Risk.RiskRoutes.LowRadarAlt(bot, home), dist, false);
            }
            catch (Exception e)
            {
                PatchGuard.Report("AutopilotPlane.AutoAim.HomeHold", e, home);
            }
            return true;
        }

        /// <summary>
        /// ST2: height of the short climb before cruise missiles are released. Set here because the vanilla combat state pulls a slow aircraft
        /// back to 100 m on every step and flies an aligned one straight at its target on the ground, that is downwards.
        /// </summary>
        private static void LaunchPhase(Aircraft aircraft, ref bool followTerrain, ref float altitudeHold)
        {
            try
            {
                BotState bot = BotRegistry.Get(aircraft);
                float hold = AI.Tactics.AgFireGate.CruiseHold(bot);
                bool brainFlies = hold > 0f && bot.Brain.Active && bot.Brain.Mode != BrainMode.Delegate; // missile defence, a fight: its own height
                if (hold > 0f && !brainFlies && bot.LastPilotState is AIPilotCombatModes)
                {
                    followTerrain = true;
                    altitudeHold = hold;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("AutopilotPlane.AutoAim.LaunchPhase", e, aircraft);
            }
        }
    }

    /// <summary><c>Autopilot.TerrainWaypoint</c>: the follower's point for the mod's planes at up to 300 m; everything else stays vanilla.</summary>
    [HarmonyPatch(typeof(Autopilot), nameof(Autopilot.TerrainWaypoint))]
    internal static class TerrainWaypointPatch
    {
        private static bool Prefix(Autopilot __instance, Vector3 direction, float altitudeTarget, float lookAheadDistance,
            ref Vector3 terrainNormal, ref float altitudeChange, ref GlobalPosition __result)
        {
            if (!TerrainFollower.On || !(__instance is AutopilotPlane))
            {
                return true;
            }
            Aircraft aircraft = __instance.aircraft;
            try
            {
                BotState bot = BotRegistry.Get(aircraft);
                float hold = TerrainFollower.HoldFor(bot, aircraft, true, altitudeTarget);
                if (hold <= 0f)
                {
                    return true;
                }
                __result = TerrainFollower.Waypoint(bot, aircraft, direction, hold, lookAheadDistance, TerrainFollowAimPatch.AimNose, CargoRun.LevelOf(aircraft),
                    out terrainNormal, out altitudeChange);
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("Autopilot.TerrainWaypoint.Prefix", e, aircraft);
                return true;
            }
        }
    }

    /// <summary>
    /// <c>TerrainWarningSystem.CheckTerrain</c> casts its ray to a point <c>flightFloor</c> (up to 100 m) below the path 5 s ahead and
    /// pushes up when it hits, which keeps a follower at the hold from ever settling. Its ray stays, closer to the path: the DEM may
    /// miss a building.
    /// </summary>
    [HarmonyPatch(typeof(TerrainWarningSystem), nameof(TerrainWarningSystem.CheckTerrain))]
    internal static class TerrainWarningFloorPatch
    {
        private const float FloorShare = 0.25f;

        private static void Prefix(Aircraft aircraft, ref float flightFloor)
        {
            if (!TerrainFollowAimPatch.Following || !TerrainFollower.On)
            {
                return;
            }
            try
            {
                float hold = TerrainFollower.HoldFor(BotRegistry.Get(aircraft), aircraft, true, flightFloor);
                if (hold > 0f)
                {
                    flightFloor = hold * FloorShare;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("TerrainWarningSystem.CheckTerrain.Prefix", e, aircraft);
            }
        }
    }
}

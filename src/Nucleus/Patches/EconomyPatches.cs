using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.AI.Director;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;

namespace Nucleus.Patches
{
    /// <summary>
    /// AI Director Economy: routes <c>FactionHQ.DistributeFunds</c> (30 s, server) through <see cref="DirectorEconomy"/>
    /// so AI slots receive their virtual-player share from <c>factionFunds</c> alongside human players.
    /// </summary>
    [HarmonyPatch(typeof(FactionHQ), "DistributeFunds")]
    internal static class DistributeFundsEconomyPatch
    {
        private static bool Prefix(FactionHQ __instance)
        {
            if (!EconomyConfig.Enabled)
            {
                return true;
            }
            try
            {
                return !DirectorEconomy.TryDistributeFunds(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("FactionHQ.DistributeFunds.Economy.Prefix", e);
                return true;
            }
        }
    }

    /// <summary>
    /// AI Director Economy: credits the <c>(1 - playerTaxRate)</c> kill reward share that vanilla discards for AI killers.
    /// FactionHQ still receives its exact normal <c>playerTaxRate</c> share from vanilla.
    /// </summary>
    [HarmonyPatch(typeof(Unit), nameof(Unit.ReportKilled), typeof(KillCause))]
    internal static class ReportKilledEconomyPatch
    {
        private static void Prefix(Unit __instance, Dictionary<PersistentID, float> ___damageCredit)
        {
            if (!EconomyConfig.Enabled || __instance == null || !__instance.IsServer)
            {
                return;
            }
            try
            {
                DirectorEconomy.OnUnitKilled(__instance, ___damageCredit);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Unit.ReportKilled.Economy.Prefix", e);
            }
        }
    }

    /// <summary>
    /// AI Director Economy: refunds unused weapons/cargo value on safe AI landing and returns Director-owned hulls
    /// to <c>DirectorEconomy.OwnedAvailable</c> without inflating <c>AircraftSupply</c>.
    /// </summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.ReturnToInventory))]
    internal static class ReturnToInventoryEconomyPatch
    {
        private static void Prefix(Aircraft __instance, out bool __state)
        {
            __state = false;
            if (!EconomyConfig.Enabled || __instance == null || !__instance.IsServer)
            {
                return;
            }
            try
            {
                PlayerSorties.OnReturn(__instance);
                __state = DirectorEconomy.BeginReturnToInventory(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Aircraft.ReturnToInventory.Economy.Prefix", e, __instance);
            }
        }

        private static void Finalizer(bool __state)
        {
            if (__state)
            {
                DirectorEconomy.SuppressAircraftSupplyDelta = false;
            }
        }
    }

    /// <summary>
    /// AI Director Economy: suppresses <c>FactionHQ.AddSupplyUnit</c> during scoped Director-owned hull spawns
    /// and returns so <c>AircraftSupply</c> and player <c>reserveRequests</c> are never mutated for purchased hulls.
    /// </summary>
    [HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.AddSupplyUnit))]
    internal static class AddSupplyUnitEconomyPatch
    {
        private static bool Prefix(UnitDefinition unitDefinition)
        {
            if (DirectorEconomy.SuppressAircraftSupplyDelta && unitDefinition is AircraftDefinition)
            {
                return false;
            }
            return true;
        }
    }
}

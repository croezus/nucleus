using System;
using System.Reflection;
using HarmonyLib;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Statistics;
using UnityEngine;

namespace Nucleus.Patches
{
    // ST1, combat statistics: these patches only watch, no vanilla value is changed. The ones that name what does the damage
    // (blast, shell, laser, shockwave) set StatisticsLog.Source before vanilla and put the old value back in a finalizer.

    /// <summary>Every missile and bomb, whoever launches it; a submunition still has the bomb as its owner here.</summary>
    [HarmonyPatch(typeof(Missile), "StartMissile")]
    internal static class StatsLaunchPatch
    {
        private static void Postfix(Missile __instance)
        {
            try
            {
                StatisticsLog.OnLaunch(__instance, __instance.owner);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Missile.StartMissile.Stats", e);
            }
        }
    }

    [HarmonyPatch(typeof(Missile), nameof(Missile.Detonate))]
    internal static class StatsDetonatePatch
    {
        private static void Prefix(Missile __instance)
        {
            try
            {
                StatisticsLog.OnDetonate(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Missile.Detonate.Stats", e);
            }
        }
    }

    /// <summary>The detonation itself: a warhead over 200 kg makes a <c>Shockwave</c> here, which does the damage later.</summary>
    [HarmonyPatch]
    internal static class StatsBigBlastPatch
    {
        private static MethodBase TargetMethod()
        {
            // The weaver puts a hash behind the name, another one after a change of the signature.
            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(typeof(Missile)))
            {
                if (m.Name.StartsWith("UserCode_RpcDetonate_", StringComparison.Ordinal))
                {
                    return m;
                }
            }
            return null;
        }

        private static void Prefix(Missile __instance, out uint __state)
        {
            __state = StatisticsLog.Detonating;
            if (StatisticsLog.On)
            {
                StatisticsLog.Detonating = __instance.persistentID.Id;
            }
        }

        private static void Finalizer(uint __state) => StatisticsLog.Detonating = __state;
    }

    [HarmonyPatch(typeof(Shockwave), nameof(Shockwave.SetOwner))]
    internal static class StatsShockwaveOwnerPatch
    {
        private static void Postfix(Shockwave __instance) => StatisticsLog.Tag(__instance);
    }

    [HarmonyPatch(typeof(Shockwave), "Update")]
    internal static class StatsShockwavePatch
    {
        private static void Prefix(Shockwave __instance, out DamageSource __state)
        {
            __state = StatisticsLog.Source;
            uint id = StatisticsLog.On ? StatisticsLog.MunitionOf(__instance) : 0;
            if (id != 0)
            {
                StatisticsLog.Source = StatisticsLog.Munition(id);
            }
        }

        private static void Finalizer(DamageSource __state) => StatisticsLog.Source = __state;
    }

    /// <summary>A blast names its missile; without one it is a shell, and the gun is known from the scopes below.</summary>
    [HarmonyPatch(typeof(DamageEffects), nameof(DamageEffects.BlastFrag))]
    internal static class StatsBlastPatch
    {
        private static void Prefix(PersistentID missileID, out DamageSource __state)
        {
            __state = StatisticsLog.Source;
            if (StatisticsLog.On && missileID.IsValid)
            {
                StatisticsLog.Source = StatisticsLog.Munition(missileID.Id);
            }
        }

        private static void Finalizer(DamageSource __state) => StatisticsLog.Source = __state;
    }

    /// <summary>The shaped charge or penetrator of a missile that hits.</summary>
    [HarmonyPatch(typeof(Missile), "PenetrateObject")]
    internal static class StatsPenetratePatch
    {
        private static void Prefix(Missile __instance, out DamageSource __state)
        {
            __state = StatisticsLog.Source;
            if (StatisticsLog.On)
            {
                StatisticsLog.Source = StatisticsLog.Munition(__instance.persistentID.Id);
            }
        }

        private static void Finalizer(DamageSource __state) => StatisticsLog.Source = __state;
    }

    /// <summary>All shells of one gun in flight: flak bursts are done in here, direct hits go through <c>Unit.RegisterHit</c>.</summary>
    [HarmonyPatch(typeof(BulletSim), "FixedUpdate")]
    internal static class StatsShellPatch
    {
        private static void Prefix(Unit ___owner, WeaponInfo ___weaponInfo, out DamageSource __state)
        {
            __state = StatisticsLog.Source;
            if (StatisticsLog.On)
            {
                StatisticsLog.Source = StatisticsLog.Weapon(DamageKind.Gun, ___owner, ___weaponInfo);
            }
        }

        private static void Finalizer(DamageSource __state) => StatisticsLog.Source = __state;
    }

    /// <summary>One shell that hit; the hits a remote player's client reports arrive here too.</summary>
    [HarmonyPatch(typeof(Unit), nameof(Unit.RegisterHit))]
    internal static class StatsShellHitPatch
    {
        private static void Prefix(Unit __instance, WeaponInfo weaponInfo, out DamageSource __state)
        {
            __state = StatisticsLog.Source;
            if (StatisticsLog.On)
            {
                StatisticsLog.Source = StatisticsLog.Weapon(DamageKind.Gun, __instance, weaponInfo);
            }
        }

        private static void Finalizer(DamageSource __state) => StatisticsLog.Source = __state;
    }

    [HarmonyPatch(typeof(Laser), "FixedUpdate")]
    internal static class StatsLaserPatch
    {
        private static void Prefix(Laser __instance, Unit ___attachedUnit, out DamageSource __state)
        {
            __state = StatisticsLog.Source;
            if (StatisticsLog.On)
            {
                StatisticsLog.Source = StatisticsLog.Weapon(DamageKind.Laser, ___attachedUnit, __instance.info);
            }
        }

        private static void Finalizer(DamageSource __state) => StatisticsLog.Source = __state;
    }

    [HarmonyPatch(typeof(Gun), "SpawnBullet")]
    internal static class StatsShotsPatch
    {
        private static void Prefix(Gun __instance, Unit ___attachedUnit, Transform[] ___muzzles, GameObject ___guidedProjectile)
        {
            if (!StatisticsLog.On || ___guidedProjectile != null)
            {
                return; // guided shells are missiles
            }
            try
            {
                StatisticsLog.OnShots(___attachedUnit, __instance.info, ___muzzles != null ? ___muzzles.Length : 1);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Gun.SpawnBullet.Stats", e);
            }
        }
    }

    [HarmonyPatch(typeof(Unit), nameof(Unit.RecordDamage))]
    internal static class StatsDamagePatch
    {
        private static void Prefix(Unit __instance, PersistentID lastDamagedBy, float damageAmount)
        {
            try
            {
                StatisticsLog.OnDamage(__instance, lastDamagedBy, damageAmount);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Unit.RecordDamage.Stats", e);
            }
        }
    }

    [HarmonyPatch(typeof(Unit), nameof(Unit.ReportKilled), typeof(KillCause))]
    internal static class StatsKilledPatch
    {
        private static void Prefix(Unit __instance)
        {
            try
            {
                StatisticsLog.OnKilled(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Unit.ReportKilled.Stats", e);
            }
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.ReturnToInventory))]
    internal static class StatsReturnedPatch
    {
        private static void Prefix(Aircraft __instance)
        {
            try
            {
                StatisticsLog.OnReturned(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Aircraft.ReturnToInventory.Stats", e);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Logistics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// 0.22.4: 1 Hz aircraft damage inspector that feeds <see cref="DamageModel.ShouldRtb"/> and latches
    /// <see cref="DamageState.Rtb"/> so damaged planes and combat helicopters break off and return to base.
    /// </summary>
    internal static class DamageCheck
    {
        private static readonly AccessTools.FieldRef<Aircraft, List<FuelTank>> FuelTanksRef = Field<Aircraft, List<FuelTank>>("fuelTanks");
        private static readonly AccessTools.FieldRef<Aircraft, List<ControlSurface>> ControlSurfacesRef = Field<Aircraft, List<ControlSurface>>("controlSurfaces");
        private static readonly AccessTools.FieldRef<FuelTank, bool> TankOnFireRef = Field<FuelTank, bool>("onFire");
        private static readonly AccessTools.FieldRef<FuelTank, bool> TankRupturedRef = Field<FuelTank, bool>("ruptured");
        private static readonly AccessTools.FieldRef<FuelTank, bool> TankLeakingRef = Field<FuelTank, bool>("isLeaking");
        private static readonly AccessTools.FieldRef<ControlSurface, bool> SurfaceLockedRef = Field<ControlSurface, bool>("locked");
        private static readonly AccessTools.FieldRef<ControlSurface, UnitPart> SurfaceAttachedRef = Field<ControlSurface, UnitPart>("attachedSurface");
        private static readonly AccessTools.FieldRef<UnitPart, float> PartIntegrityRef = Field<UnitPart, float>("integrityThreshold");
        private static readonly AccessTools.FieldRef<UnitPart, bool> PartCriticalRef = Field<UnitPart, bool>("criticalPart");
        private static readonly AccessTools.FieldRef<Turbojet, float> TurbojetConditionRef = Field<Turbojet, float>("condition");
        private static readonly AccessTools.FieldRef<TurbineEngine, float> TurbineConditionRef = Field<TurbineEngine, float>("condition");
        private static readonly AccessTools.FieldRef<Turbojet, bool> TurbojetOperableRef = Field<Turbojet, bool>("operable");
        private static readonly AccessTools.FieldRef<TurbineEngine, bool> TurbineOperableRef = Field<TurbineEngine, bool>("operable");

        private static AccessTools.FieldRef<TOwner, TField> Field<TOwner, TField>(string name)
        {
            try
            {
                return AccessTools.FieldRefAccess<TOwner, TField>(name);
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Brain, $"DamageCheck: {typeof(TOwner).Name}.{name} not found ({e.GetType().Name}).");
                return null;
            }
        }

        public static void Tick(BotState bot, float now)
        {
            if (bot == null || bot.Aircraft == null || bot.Aircraft.disabled)
            {
                return;
            }
            DamageState d = bot.Brain.Damage;
            if (!BrainConfig.OnFeature(BrainConfig.Separate) || BrainConfig.SeparateDamaged == null || !BrainConfig.SeparateDamaged.Value)
            {
                d.Rtb = false;
                return;
            }
            if (d.Rtb || now - d.LastCheckAt < 1.0f)
            {
                return;
            }
            d.LastCheckAt = now;
            DamageSnapshot snap = Sample(bot.Aircraft);
            if (!DamageModel.ShouldRtb(in snap, out string reason))
            {
                return;
            }
            d.Rtb = true;
            d.Reason = reason ?? "damaged";
            d.TriggeredAt = now;
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.DamageRtb);
            e.A = d.Reason;
            e.F0 = snap.DetachedRatio;
            e.F1 = snap.ThrustRatio;
            e.F2 = snap.DeadEngines;
            e.F3 = snap.DamagedControlSurfaces;
            TraceLog.Emit(ref e, bot);
            Anomalies.OnDamageSeen(bot, now); // battle damage, or the crash itself
        }

        /// <summary>V60: every jet and turbine is destroyed for good (not idle, not out of fuel); false when the aircraft has none we can read.</summary>
        public static bool EnginesDead(Aircraft aircraft)
        {
            bool any = false;
            foreach (IEngine eng in aircraft.engineStates)
            {
                if (!ReadEngine(eng, out bool works, out _))
                {
                    continue;
                }
                if (works)
                {
                    return false;
                }
                any = true;
            }
            return any;
        }

        /// <summary>CD9: too badly hit to deliver anything, see <see cref="EmergencyDrop.Severe"/>.</summary>
        public static bool Severe(BotState bot, float now)
        {
            Aircraft aircraft = bot.Aircraft;
            bool fire = false;
            List<FuelTank> tanks = FuelTanksRef != null ? FuelTanksRef(aircraft) : null;
            for (int i = 0; tanks != null && TankOnFireRef != null && i < tanks.Count && !fire; i++)
            {
                fire = tanks[i] != null && TankOnFireRef(tanks[i]);
            }
            float detached = aircraft.partDamageTracker != null ? aircraft.partDamageTracker.GetDetachedRatio() : 0f;
            return EmergencyDrop.Severe(detached, EnginesDead(aircraft), fire, bot.Brain.Eject.OutOfControl(now));
        }

        /// <summary>False when it is no jet or turbine. An engine that was torn off (a destroyed component) does not work.</summary>
        private static bool ReadEngine(IEngine eng, out bool works, out float condition)
        {
            works = false;
            condition = 0f;
            if (eng is Turbojet tj && TurbojetOperableRef != null && TurbojetConditionRef != null)
            {
                works = tj != null && TurbojetOperableRef(tj);
                condition = works ? Mathf.Clamp01(TurbojetConditionRef(tj)) : 0f;
                return true;
            }
            if (eng is TurbineEngine te && TurbineOperableRef != null && TurbineConditionRef != null)
            {
                works = te != null && TurbineOperableRef(te);
                condition = works ? Mathf.Clamp01(TurbineConditionRef(te)) : 0f;
                return true;
            }
            return false;
        }

        private static DamageSnapshot Sample(Aircraft aircraft)
        {
            var s = new DamageSnapshot
            {
                ThrustRatio = 1f,
                MinEngineCondition = 1f,
                FuelLevel = Mathf.Clamp01(aircraft.GetFuelLevel()),
                MinCriticalHpRatio = 1f,
            };
            if (aircraft.partDamageTracker != null)
            {
                s.DetachedRatio = aircraft.partDamageTracker.GetDetachedRatio();
            }
            // V61: jets and turbines register in engineStates; Aircraft.engines holds only fans and rotors, which report neither state nor thrust.
            foreach (IEngine eng in aircraft.engineStates)
            {
                if (ReadEngine(eng, out bool works, out float condition))
                {
                    s.AddEngine(works, condition);
                }
            }
            List<FuelTank> tanks = FuelTanksRef != null ? FuelTanksRef(aircraft) : null;
            if (tanks != null)
            {
                for (int i = 0; i < tanks.Count; i++)
                {
                    FuelTank tank = tanks[i];
                    if (tank == null)
                    {
                        continue;
                    }
                    if (TankOnFireRef != null && TankOnFireRef(tank)) s.AnyTankOnFire = true;
                    if (TankRupturedRef != null && TankRupturedRef(tank)) s.AnyTankRuptured = true;
                    if (TankLeakingRef != null && TankLeakingRef(tank)) s.AnyTankLeaking = true;
                }
            }
            List<ControlSurface> surfaces = ControlSurfacesRef != null ? ControlSurfacesRef(aircraft) : null;
            if (surfaces != null)
            {
                s.TotalControlSurfaces = surfaces.Count;
                for (int i = 0; i < surfaces.Count; i++)
                {
                    ControlSurface cs = surfaces[i];
                    if (cs == null)
                    {
                        continue;
                    }
                    bool locked = SurfaceLockedRef != null && SurfaceLockedRef(cs);
                    UnitPart attached = SurfaceAttachedRef != null ? SurfaceAttachedRef(cs) : null;
                    if (locked || (attached != null && attached.IsDetached()))
                    {
                        s.DamagedControlSurfaces++;
                    }
                }
            }
            List<UnitPart> parts = aircraft.partLookup;
            if (parts != null && parts.Count > 0)
            {
                int total = 0;
                int damaged = 0;
                for (int i = 0; i < parts.Count; i++)
                {
                    UnitPart p = parts[i];
                    if (p == null)
                    {
                        continue;
                    }
                    total++;
                    if (p.IsDetached())
                    {
                        damaged++;
                        continue;
                    }
                    float thresh = PartIntegrityRef != null ? PartIntegrityRef(p) : 0f;
                    if (thresh > 1f && p.hitPoints < thresh)
                    {
                        damaged++;
                        if (PartCriticalRef != null && PartCriticalRef(p))
                        {
                            float ratio = Mathf.Clamp01(p.hitPoints / thresh);
                            if (ratio < s.MinCriticalHpRatio)
                            {
                                s.MinCriticalHpRatio = ratio;
                            }
                        }
                    }
                }
                if (total > 0)
                {
                    s.DamagedPartsRatio = (float)damaged / total;
                }
            }
            return s;
        }
    }
}

using System;
using System.Reflection;
using HarmonyLib;
using Nucleus.AI.Brain;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Logistics;
using UnityEngine;

namespace Nucleus.AI.Logistics
{
    /// <summary>
    /// What a VTOL jet can lift, and how its nozzles are set. Vagrant: <c>DuctedThrustSystem</c>, all thrust through the nozzles.
    /// Vortex: <c>SwivelDuctSystem</c>, a rear nozzle and a fan in front that balances it; its parts are private, hence by reflection.
    /// </summary>
    internal static class VtolLift
    {
        private const float DuctSwivel = 90f;
        private const float DefaultHoverAxis = 0.18f;

        private static readonly FieldInfo LiftFans = AccessTools.Field(typeof(SwivelDuctSystem), "liftFans");
        private static readonly FieldInfo DuctLimit = AccessTools.Field(typeof(DuctedThrustSystem), "swivelLimit");
        private static readonly FieldInfo AutoHover = AccessTools.Field(typeof(ControlsFilter), "autoHover");

        /// <summary>Lift over weight with full weapons and the fuel of the start; 0 = unknown, which means no vertical take-off.</summary>
        public static float Ratio(Aircraft a, float missingKg)
        {
            float lift = Newtons(a);
            float mass = a.GetMass() + missingKg + EngineBook.Get(a).FuelCapacity * Mathf.Max(0f, a.fuelLevel - a.GetFuelLevel());
            return lift > 0f && mass > 1f ? lift / (mass * 9.81f) : 0f;
        }

        private static float Newtons(Aircraft a)
        {
            try
            {
                float sum = 0f;
                foreach (DuctedThrustSystem duct in a.GetComponentsInChildren<DuctedThrustSystem>())
                {
                    sum += duct.GetMaxThrust();
                }
                foreach (SwivelDuctSystem duct in a.GetComponentsInChildren<SwivelDuctSystem>())
                {
                    if (LiftFans?.GetValue(duct) is Array fans)
                    {
                        foreach (object fan in fans)
                        {
                            sum += WithFan(a, fan);
                        }
                    }
                }
                return sum;
            }
            catch (Exception e)
            {
                PatchGuard.Report("VtolLift", e, a);
                return 0f;
            }
        }

        private static float WithFan(Aircraft a, object fan)
        {
            var jet = Get<Turbojet>(fan, "jet");
            var fanAt = Get<Transform>(fan, "thrustTransform");
            var nozzleAt = Get<Transform>(fan, "nozzleThrustTransform");
            object loss = AccessTools.Field(fan.GetType(), "parasiticLoss")?.GetValue(fan);
            if (jet == null || fanAt == null || nozzleAt == null || !(loss is float lost))
            {
                return 0f;
            }
            Vector3 center = a.GetCenterOfMass();
            Vector3 forward = a.transform.forward;
            return VtolProfile.BalancedLift(jet.maxThrust - lost, Vector3.Dot(center - nozzleAt.position, forward), Vector3.Dot(fanAt.position - center, forward));
        }

        private static T Get<T>(object owner, string field) where T : class => AccessTools.Field(owner.GetType(), field)?.GetValue(owner) as T;

        /// <summary>Degrees that <c>customAxis1</c> = 0 turns the nozzles down.</summary>
        public static float SwivelLimit(Aircraft a)
        {
            var duct = a.GetComponentInChildren<DuctedThrustSystem>();
            return duct != null && DuctLimit?.GetValue(duct) is float limit && limit > 1f ? limit : DuctSwivel;
        }

        /// <summary>The nozzle setting of the airframe's own auto-hover.</summary>
        public static float HoverAxis(Aircraft a)
        {
            object hover = AutoHover?.GetValue(a.GetControlsFilter());
            object axis = hover != null ? AccessTools.Field(hover.GetType(), "customAxis1Position")?.GetValue(hover) : null;
            return axis is float x ? Mathf.Clamp01(x) : DefaultHoverAxis;
        }
    }
}

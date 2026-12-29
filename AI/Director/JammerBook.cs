using System;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// The jamming pod as the game defines it: its falloff curve and range, read once from the weapon mounts, and the jam tolerance of a
    /// radar type. Gives the distance at which a pod blinds a given radar (<see cref="JamPhysics"/>).
    /// </summary>
    internal static class JammerBook
    {
        private const float DefaultRange = 50000f;
        private const float DefaultTolerance = 0.8f;

        private static readonly AccessTools.FieldRef<JammingPod, AnimationCurve> FalloffRef = Ref<JammingPod, AnimationCurve>("rangeFalloff");
        private static readonly AccessTools.FieldRef<Radar, float> ToleranceRef = Ref<Radar, float>("jamTolerance");

        private static bool _read;
        private static float _range = DefaultRange;
        private static Func<float, float> _falloff;

        private static AccessTools.FieldRef<T, F> Ref<T, F>(string name) where T : class
        {
            try
            {
                return AccessTools.FieldRefAccess<T, F>(name);
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Director, "JammerBook: " + typeof(T).Name + "." + name + " not found (" + e.GetType().Name + ").");
                return null;
            }
        }

        /// <summary>Largest distance at which one pod blinds <paramref name="target"/>'s radar, m.</summary>
        public static float EffectiveRange(Unit target)
        {
            Read();
            float tolerance = ToleranceRef != null && target != null && target.radar is Radar r && r != null ? ToleranceRef(r) : DefaultTolerance;
            return JamPhysics.EffectiveRange(_falloff, tolerance, _range);
        }

        private static void Read()
        {
            if (_read || Encyclopedia.i == null || Encyclopedia.i.weaponMounts == null)
            {
                return;
            }
            _read = true;
            foreach (WeaponMount mount in Encyclopedia.i.weaponMounts)
            {
                if (mount == null || mount.info == null || !mount.info.jammer || mount.prefab == null)
                {
                    continue;
                }
                JammingPod pod = mount.prefab.GetComponentInChildren<JammingPod>(true);
                AnimationCurve curve = pod != null && FalloffRef != null ? FalloffRef(pod) : null;
                if (curve == null || curve.length == 0)
                {
                    continue;
                }
                _falloff = curve.Evaluate;
                if (mount.info.targetRequirements.maxRange > 0f)
                {
                    _range = mount.info.targetRequirements.maxRange;
                }
                ModLog.Info(Subsystem.Director, "Jamming pod: listed range " + (_range / 1000f).ToString("0") + " km, strength there "
                    + _falloff(_range).ToString("0.00") + ".");
                return;
            }
            ModLog.Warn(Subsystem.Director, "JammerBook: no jamming pod with a falloff curve found; stations use the listed range.");
        }
    }
}

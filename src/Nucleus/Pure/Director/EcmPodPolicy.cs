using System.Collections.Generic;

namespace Nucleus.Pure.Director
{
    /// <summary>One hardpoint set of a finished loadout, as seen by <see cref="EcmPodPolicy"/>.</summary>
    public struct EcmPylon
    {
        /// <summary>The set can carry the pod now: it is among its options, allowed, and no other filled set precludes it.</summary>
        public bool TakesPod;
        public bool Empty;
        /// <summary>Cargo, troops, a sling hook or another mount that the sortie is about: never replaced.</summary>
        public bool Fixed;
        /// <summary>Carries air-to-air missiles.</summary>
        public bool AirToAir;
        /// <summary>The weapon on the set (compared by reference); null = none.</summary>
        public object Weapon;
    }

    /// <summary>Tracker #70: which pylon gives way to the defensive ECM pod on an airframe without a built-in jammer.</summary>
    public static class EcmPodPolicy
    {
        /// <summary>
        /// The set whose weapon is missed least, or -1 when none can take the pod: an empty one, then one whose weapon (or another
        /// air-to-air missile) stays on a second set, then any other weapon, and the last air-to-air missiles only when nothing else is left.
        /// Equal sets: the last one, which is the outer pylon.
        /// </summary>
        public static int PickPylon(IReadOnlyList<EcmPylon> pylons)
        {
            int best = -1;
            int bestLoss = int.MaxValue;
            for (int i = 0; i < pylons.Count; i++)
            {
                EcmPylon p = pylons[i];
                if (!p.TakesPod || p.Fixed)
                {
                    continue;
                }
                int loss = p.Empty ? 0 : HasSpare(pylons, i) ? 1 : p.AirToAir ? 3 : 2;
                if (loss <= bestLoss)
                {
                    bestLoss = loss;
                    best = i;
                }
            }
            return best;
        }

        private static bool HasSpare(IReadOnlyList<EcmPylon> pylons, int index)
        {
            EcmPylon p = pylons[index];
            for (int i = 0; i < pylons.Count; i++)
            {
                EcmPylon o = pylons[i];
                if (i != index && !o.Empty
                    && ((p.AirToAir && o.AirToAir) || (p.Weapon != null && ReferenceEquals(p.Weapon, o.Weapon))))
                {
                    return true;
                }
            }
            return false;
        }
    }
}

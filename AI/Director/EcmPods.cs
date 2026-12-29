using System.Collections.Generic;
using Nucleus.Pure.Director;
using NuclearOption.SavedMission;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// Tracker #70: an airframe without a built-in radar jammer (UH-90 Ibis, VL-49 Tarantula, CI-22 Cricket) always takes one defensive
    /// ECM pod when a pylon can carry it. Runs on the finished loadout, whether the game's own or a composed one.
    /// </summary>
    internal static class EcmPods
    {
        private const float MinAntiAir = 0.3f;

        private static readonly List<EcmPylon> Pylons = new List<EcmPylon>(8);
        private static readonly List<WeaponMount> Pods = new List<WeaponMount>(8);

        /// <summary>
        /// <paramref name="loadout"/> itself when nothing has to change or no pylon is free for the pod, otherwise a copy with the pod:
        /// the standard loadouts are shared by the whole game and must not be edited.
        /// </summary>
        public static Loadout Ensure(Loadout loadout, AircraftDefinition def, WeaponManager wm, FactionHQ hq)
        {
            HardpointSet[] sets = wm != null ? wm.hardpointSets : null;
            if (loadout == null || loadout.mounts == null || sets == null || CapabilityReader.HasIntegratedEcm(def))
            {
                return loadout;
            }
            Pylons.Clear();
            Pods.Clear();
            for (int i = 0; i < sets.Length; i++)
            {
                WeaponMount m = MountAt(loadout, i);
                if (IsPod(m))
                {
                    return loadout;
                }
                WeaponMount pod = Precluded(sets, loadout, i) ? null : FindPod(sets[i], hq);
                WeaponInfo info = m != null ? m.info : null;
                Pods.Add(pod);
                Pylons.Add(new EcmPylon
                {
                    TakesPod = pod != null,
                    Empty = m == null,
                    Fixed = m != null && (m.Cargo || m.Troops || m.slingloadHook || m.radar
                        || (info != null && (info.cargo || info.troops || info.sling || info.mountedUnit || info.jammer || info.energy))),
                    AirToAir = info != null && info.missile && info.effectiveness.antiAir > MinAntiAir
                        && info.effectiveness.antiAir > info.effectiveness.antiSurface,
                    Weapon = info,
                });
            }
            int pick = EcmPodPolicy.PickPylon(Pylons);
            if (pick < 0)
            {
                return loadout;
            }
            var mounts = new List<Loadout.Mount>(sets.Length);
            for (int i = 0; i < sets.Length; i++)
            {
                mounts.Add(i == pick ? Loadout.Mount.FromWeaponMountSafe(Pods[i])
                    : i < loadout.mounts.Count ? loadout.mounts[i].Clone() : Loadout.Mount.Empty);
            }
            var result = new Loadout(mounts);
            return result.AllowedByHQ(wm, hq) ? result : loadout;
        }

        private static WeaponMount MountAt(Loadout loadout, int index)
        {
            return index < loadout.mounts.Count && loadout.mounts[index].MountType != MountType.Empty ? loadout.mounts[index].WeaponMount : null;
        }

        private static bool IsPod(WeaponMount m)
        {
            return m != null && m.countermeasure && !m.Cargo && !m.Troops && !m.slingloadHook;
        }

        private static WeaponMount FindPod(HardpointSet set, FactionHQ hq)
        {
            if (set == null || set.weaponOptions == null)
            {
                return null;
            }
            for (int k = 0; k < set.weaponOptions.Count; k++)
            {
                WeaponMount m = set.weaponOptions[k];
                if (IsPod(m) && WeaponChecker.MountAllowedHQ(m, hq))
                {
                    return m;
                }
            }
            return null;
        }

        private static bool Precluded(HardpointSet[] sets, Loadout loadout, int index)
        {
            List<byte> mine = sets[index] != null ? sets[index].precludingHardpointSets : null;
            for (int j = 0; j < sets.Length; j++)
            {
                if (j == index || MountAt(loadout, j) == null)
                {
                    continue;
                }
                List<byte> theirs = sets[j].precludingHardpointSets;
                if ((mine != null && mine.Contains((byte)j)) || (theirs != null && theirs.Contains((byte)index)))
                {
                    return true;
                }
            }
            return false;
        }
    }
}

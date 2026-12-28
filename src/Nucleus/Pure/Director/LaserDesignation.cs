using System;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// Worth of laser-guided stores (AGR-18 Lynchpin, AGR-24 Kingpin) by the carrier's laser designators. Vanilla limits a
    /// laser-guided volley to <c>LaserDesignator.maxTargets</c> targets, so the designators are the targets hit per pass:
    /// one serves a single target only and must stay on it until the hit, a group needs several.
    /// </summary>
    public static class LaserDesignation
    {
        /// <summary>The designator count could not be read: laser-guided stores are scored like any other.</summary>
        public const int Unknown = -1;

        /// <summary>Rockets per designator the aircraft can use in a sortie: about three volleys of 2-3 (<c>RocketSalvo</c>).</summary>
        public const int StoresPerDesignator = 8;

        /// <summary>Score factor of further laser-guided mounts once <see cref="UsefulStores"/> are carried.</summary>
        public const float SurplusFactor = 0.60f;

        /// <summary>
        /// Semi-active laser missile / rocket, from the flags of the game's <c>WeaponInfo</c>. The rockets (AGR-18, AGR-24) have
        /// <c>laserGuided</c> but not <c>missile</c>, so <c>missile</c> must not be asked for.
        /// </summary>
        public static bool IsLaserStore(bool laserGuided, bool gun, bool energy)
            => laserGuided && !gun && !energy;

        /// <summary>Munition with its own motor: missiles and laser-guided rockets.</summary>
        public static bool IsPowered(bool laserGuided, bool missile, bool bomb, bool glideBomb, bool gun, bool energy)
            => (missile || IsLaserStore(laserGuided, gun, energy)) && !bomb && !glideBomb;

        /// <summary>Score factor of a laser-guided store against a group of <paramref name="clusterSize"/> targets (0 = unusable).</summary>
        public static float Factor(int designators, int clusterSize)
        {
            if (designators < 0)
            {
                return 1f;
            }
            if (designators == 0)
            {
                return 0f;
            }
            int group = clusterSize >= 3 ? 2 : (clusterSize == 2 ? 1 : 0);
            switch (designators)
            {
                case 1: return group == 2 ? 0.40f : (group == 1 ? 0.50f : 0.60f);
                case 2: return group == 2 ? 0.85f : 1f;
                case 3: return group == 2 ? 1.10f : (group == 1 ? 1.05f : 1f);
                default: return group == 2 ? 1.20f : (group == 1 ? 1.05f : 1f);
            }
        }

        /// <summary>Too few designators to saturate a group or an air defence with one volley.</summary>
        public static bool CannotSaturate(int designators) => designators >= 0 && designators <= 2;

        /// <summary>Laser-guided rounds worth carrying.</summary>
        public static int UsefulStores(int designators) => designators < 0 ? int.MaxValue : designators * StoresPerDesignator;
    }
}

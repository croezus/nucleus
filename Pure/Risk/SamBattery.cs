using System.Collections.Generic;

namespace Nucleus.Pure.Risk
{
    /// <summary>A known vehicle of a SAM site whose launchers have no radar of their own (StratoLance R9).</summary>
    public readonly struct BatteryUnit
    {
        public readonly uint Id;
        public readonly double X;
        public readonly double Z;
        /// <summary>The radar truck; false = a launcher.</summary>
        public readonly bool IsRadar;

        public BatteryUnit(uint id, double x, double z, bool isRadar)
        {
            Id = id;
            X = x;
            Z = z;
            IsRadar = isRadar;
        }
    }

    /// <summary>One site: its danger zone stands on <see cref="Anchor"/>.</summary>
    public sealed class SamBattery
    {
        /// <summary>A launcher takes its targets from a radar this close (IL <c>Turret.SearchForRadar</c>).</summary>
        public const float LinkRadius = 300f;

        /// <summary>The radar truck, or without a known one the launcher with the lowest id.</summary>
        public BatteryUnit Anchor;
        /// <summary>The known launcher with the lowest id, 0 = none known.</summary>
        public uint FirstLauncher;
        public int Launchers;

        /// <summary>Only the radar is known: the launchers are assumed.</summary>
        public bool Assumed => Anchor.IsRadar && Launchers == 0;

        /// <summary>Two known vehicles of one site: the same one, or a launcher and its radar truck.</summary>
        public static bool SameSite(uint a, XZ at, uint b, XZ bt) => a == b || XZ.Distance(at, bt) <= LinkRadius;

        /// <summary>The site endangers aircraft; an assumed one only until the own side has looked there and found no launcher.</summary>
        public bool HasZone(bool scoutedClear) => !Assumed || !scoutedClear;

        /// <summary>
        /// Groups the known vehicles into sites. A launcher belongs to the nearest radar truck within <see cref="LinkRadius"/>; launchers
        /// without a known truck stand around an unknown one, so up to twice that apart. The result does not depend on the order.
        /// </summary>
        public static void Group(List<BatteryUnit> units, List<SamBattery> result)
        {
            result.Clear();
            units.Sort((a, b) => a.IsRadar != b.IsRadar ? (a.IsRadar ? -1 : 1) : a.Id.CompareTo(b.Id)); // trucks first
            for (int i = 0; i < units.Count; i++)
            {
                BatteryUnit u = units[i];
                SamBattery site = Nearest(result, in u);
                if (site == null)
                {
                    site = new SamBattery { Anchor = u };
                    result.Add(site);
                }
                if (u.IsRadar)
                {
                    continue;
                }
                site.Launchers++;
                if (site.FirstLauncher == 0)
                {
                    site.FirstLauncher = u.Id;
                }
            }
        }

        /// <summary>The site <paramref name="u"/> belongs to, one with a radar truck first; null = a new one.</summary>
        private static SamBattery Nearest(List<SamBattery> sites, in BatteryUnit u)
        {
            SamBattery best = null;
            double bestSq = double.MaxValue;
            for (int i = 0; i < sites.Count; i++)
            {
                SamBattery s = sites[i];
                double reach = s.Anchor.IsRadar ? LinkRadius : 2.0 * LinkRadius;
                double dx = s.Anchor.X - u.X;
                double dz = s.Anchor.Z - u.Z;
                double sq = dx * dx + dz * dz;
                if (sq > reach * reach || (best != null && (best.Anchor.IsRadar && !s.Anchor.IsRadar || sq >= bestSq)))
                {
                    continue;
                }
                best = s;
                bestSq = sq;
            }
            return best;
        }
    }
}

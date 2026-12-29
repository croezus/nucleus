using System;

namespace Nucleus.Pure.Terrain
{
    /// <summary>
    /// Whether a cached terrain grid still fits the map of the running game: a sample of land cells is measured again. The game may change
    /// its terrain without changing the map's name or size, and then the old file would load without a word.
    /// </summary>
    public static class TerrainCheck
    {
        public const int Samples = 256;
        /// <summary>A cell measured this far from the file counts as changed, m.</summary>
        public const float ToleranceMeters = 5f;
        /// <summary>More changed cells than this share = another terrain. Buildings differ from mission to mission, so a few are normal.</summary>
        public const float MaxChangedShare = 0.10f;

        /// <summary>Indices of up to <paramref name="count"/> land cells, evenly spread over all land cells; empty for a map without land.</summary>
        public static int[] Pick(TerrainGrid grid, int count = Samples)
        {
            ushort[] raw = grid.RawData;
            int land = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                land += raw[i] > 0 ? 1 : 0;
            }
            var picked = new int[Math.Max(0, Math.Min(count, land))];
            int seen = 0;
            int n = 0;
            for (int i = 0; i < raw.Length && n < picked.Length; i++)
            {
                if (raw[i] == 0)
                {
                    continue;
                }
                if (seen == (int)((n + 0.5) * land / picked.Length))
                {
                    picked[n++] = i;
                }
                seen++;
            }
            return picked;
        }

        /// <summary>Share of the picked cells whose <paramref name="measured"/> height (m ASL) differs from the grid.</summary>
        public static float ChangedShare(TerrainGrid grid, int[] picked, float[] measured)
        {
            if (picked.Length == 0)
            {
                return 0f;
            }
            int changed = 0;
            for (int i = 0; i < picked.Length; i++)
            {
                changed += Math.Abs(grid.RawData[picked[i]] * TerrainGrid.HeightScale - measured[i]) > ToleranceMeters ? 1 : 0;
            }
            return (float)changed / picked.Length;
        }

        public static bool IsStale(float changedShare) => changedShare > MaxChangedShare;
    }
}

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// Hardpoint sets that block each other (SV7, tracker #170): a combined bay takes the place of the forward and the rear one. Filling the
    /// sets in their order let the Darkreach put bombs into its combined bay, which comes first, and lose the two bays with 16 missiles.
    /// </summary>
    public static class BayConflicts
    {
        /// <summary>
        /// Sets to leave empty: those blocked by a choice that is worth more in total. <paramref name="value"/> is the best mount of each set,
        /// <paramref name="conflict"/> is symmetric. A tie goes to the earlier set; a set without a conflict is never in the result.
        /// </summary>
        public static bool[] LeaveEmpty(float[] value, bool[,] conflict)
        {
            int n = value.Length;
            var kept = new bool[n];
            Solve(value, conflict, 0, new bool[n], kept);
            var empty = new bool[n];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n && !kept[i]; j++)
                {
                    empty[i] |= kept[j] && value[j] > 0f && conflict[i, j];
                }
            }
            return empty;
        }

        /// <summary>Highest total value of sets that do not block each other.</summary>
        public static float BestTotal(float[] value, bool[,] conflict)
            => Solve(value, conflict, 0, new bool[value.Length], new bool[value.Length]);

        /// <summary>Best total of the sets from <paramref name="i"/> on; branches only where a set blocks a later one that has something to carry.</summary>
        private static float Solve(float[] value, bool[,] conflict, int i, bool[] blocked, bool[] kept)
        {
            int n = value.Length;
            if (i == n)
            {
                return 0f;
            }
            kept[i] = false;
            if (blocked[i] || !(value[i] > 0f))
            {
                return Solve(value, conflict, i + 1, blocked, kept);
            }
            var with = (bool[])blocked.Clone();
            bool blocks = false;
            for (int j = i + 1; j < n; j++)
            {
                if (conflict[i, j] && !blocked[j])
                {
                    with[j] = true;
                    blocks |= value[j] > 0f;
                }
            }
            var keptWith = (bool[])kept.Clone();
            float totalWith = value[i] + Solve(value, conflict, i + 1, with, keptWith);
            keptWith[i] = true;
            float total = blocks ? Solve(value, conflict, i + 1, blocked, kept) : float.NegativeInfinity;
            if (total > totalWith)
            {
                return total;
            }
            keptWith.CopyTo(kept, 0);
            return totalWith;
        }
    }
}

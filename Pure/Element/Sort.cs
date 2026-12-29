using System;

namespace Nucleus.Pure.Element
{
    /// <summary>An enemy aircraft known to the pair (global x / z).</summary>
    public struct Bandit
    {
        public uint Id;
        public float X;
        public float Z;
    }

    /// <summary>
    /// Target sort (ROADMAP phase 6, FreeFalcon §7.2): the contact group is the bandits near the pair's primary contact; slots and
    /// bandits are ordered left to right as seen from the pair looking at the group, and slot <c>i</c> takes <c>group[i % n]</c>,
    /// so the left slot takes the left bandit and two slots never share one while the group has two or more.
    /// </summary>
    public static class Sort
    {
        private static readonly float[] Lateral = new float[32];

        /// <summary>
        /// Fills <paramref name="group"/> with the ids of the bandits within <paramref name="radius"/> of the primary one, ordered left
        /// to right along <c>right = (hz, −hx)</c> of the look direction (hx, hz). Returns the count (0 if the primary is not in the list).
        /// </summary>
        public static int Group(Bandit[] all, int count, uint primary, float radius, float hx, float hz, uint[] group)
        {
            int p = -1;
            for (int i = 0; i < count; i++)
            {
                if (all[i].Id == primary)
                {
                    p = i;
                    break;
                }
            }
            if (p < 0)
            {
                return 0;
            }
            float rx = hz;
            float rz = -hx;
            int n = 0;
            float r2 = radius * radius;
            for (int i = 0; i < count && n < group.Length && n < Lateral.Length; i++)
            {
                float dx = all[i].X - all[p].X;
                float dz = all[i].Z - all[p].Z;
                if (dx * dx + dz * dz > r2)
                {
                    continue;
                }
                float lat = dx * rx + dz * rz;
                int k = n;
                while (k > 0 && (Lateral[k - 1] > lat || (Lateral[k - 1] == lat && group[k - 1] > all[i].Id)))
                {
                    Lateral[k] = Lateral[k - 1];
                    group[k] = group[k - 1];
                    k--;
                }
                Lateral[k] = lat;
                group[k] = all[i].Id;
                n++;
            }
            return n;
        }

        /// <summary>
        /// Slot targets: the slot further left (smaller <paramref name="lateral0"/> / <paramref name="lateral1"/>) takes <c>group[0]</c>,
        /// the other <c>group[1 % n]</c>.
        /// </summary>
        public static void Assign(uint[] group, int n, float lateral0, float lateral1, out uint target0, out uint target1)
        {
            target0 = 0;
            target1 = 0;
            if (n <= 0)
            {
                return;
            }
            int rank0 = lateral0 <= lateral1 ? 0 : 1;
            int rank1 = 1 - rank0;
            target0 = group[rank0 % n];
            target1 = group[rank1 % n];
        }

        /// <summary>Lateral offset of a point from the origin along <c>right = (hz, −hx)</c>.</summary>
        public static float LateralOf(float x, float z, float ox, float oz, float hx, float hz) => (x - ox) * hz + (z - oz) * -hx;

        /// <summary>Unit look direction from (fromX, fromZ) to (toX, toZ); north when degenerate.</summary>
        public static void Look(float fromX, float fromZ, float toX, float toZ, out float hx, out float hz)
        {
            float dx = toX - fromX;
            float dz = toZ - fromZ;
            float l = (float)Math.Sqrt(dx * dx + dz * dz);
            if (l < 1f)
            {
                hx = 0f;
                hz = 1f;
                return;
            }
            hx = dx / l;
            hz = dz / l;
        }
    }
}

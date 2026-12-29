namespace Nucleus.Pure.Diagnostics
{
    /// <summary>Dash lengths of a dashed map line. A line that would need more than <see cref="MaxDashes"/> gets longer dashes, so it
    /// always reaches its end and one line never adds more than <see cref="MaxDashes"/> quads to the mesh.</summary>
    public static class DashPattern
    {
        public const int MaxDashes = 64;
        /// <summary>Distance between two dash starts, in dash lengths.</summary>
        public const float StrideFactor = 1.8f;

        /// <summary>The dash length to draw a line of <paramref name="length"/> with, at least <paramref name="wantedDash"/>.</summary>
        public static float DashFor(float length, float wantedDash)
        {
            // The last allowed dash ends exactly at the end of the line.
            float shortest = length / ((MaxDashes - 1) * StrideFactor + 1f);
            return wantedDash > shortest ? wantedDash : shortest;
        }
    }
}

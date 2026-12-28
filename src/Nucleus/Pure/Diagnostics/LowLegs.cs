namespace Nucleus.Pure.Diagnostics
{
    /// <summary>Parts of a flight that follow the terrain, for the <c>low_leg</c> trace event.</summary>
    public enum LowLegKind
    {
        /// <summary>A low leg of the brain or of vanilla's combat state.</summary>
        Leg,
        /// <summary>The way home, farther than <see cref="LowLegs.HomeFrom"/> from the pattern.</summary>
        Home,
        /// <summary>The last part of the way home and the pattern.</summary>
        Pattern,
        /// <summary>On the way down from a climb, or up: the height ordered is not reached yet.</summary>
        High,
        Count,
    }

    /// <summary>Samples of one <see cref="LowLegKind"/>, two a second.</summary>
    public struct LowLegStats
    {
        public int Samples;
        public double HoldSum;
        public double AglSum;
        public double GradeSum;

        public float Hold => (float)(HoldSum / Samples);
        public float Agl => (float)(AglSum / Samples);
        public float Grade => (float)(GradeSum / Samples);
    }

    public static class LowLegs
    {
        public const float HomeFrom = 8000f;
        /// <summary>Over this height the aircraft comes down from a climb (the same limit as <c>LowTurn</c>).</summary>
        public const float HighFrom = 600f;

        public static string Name(LowLegKind kind) =>
            kind == LowLegKind.Leg ? "leg" : kind == LowLegKind.Home ? "home" : kind == LowLegKind.Pattern ? "pattern" : "high";

        /// <param name="joining">The landing state is still on the way to its pattern, <paramref name="distToPattern"/> m away.</param>
        public static LowLegKind KindOf(bool landing, bool joining, float distToPattern, float agl)
        {
            if (agl > HighFrom)
            {
                return LowLegKind.High;
            }
            if (!landing)
            {
                return LowLegKind.Leg;
            }
            return joining && distToPattern > HomeFrom ? LowLegKind.Home : LowLegKind.Pattern;
        }
    }
}

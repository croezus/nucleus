using System;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// A jammer that already orbits somewhere (an AWACS with pods, a stand-off jammer sent at another radar) also blinds the radars it reaches
    /// from there: they need no jammer of their own.
    /// </summary>
    public static class JamCover
    {
        /// <summary>A radar already covered stays covered this much farther out, so that a moving orbit does not flip the answer, m.</summary>
        public const float KeepMargin = 6000f;
        /// <summary>Out of reach for this long, or not asked for this long = no longer covered, s.</summary>
        public const double HoldSeconds = 60.0;
        /// <summary>A jammer farther than this from its orbit does not count yet, s.</summary>
        public const float MaxArrivalSeconds = 300f;
        /// <summary>A jammer under way turns to another radar for this much more priority.</summary>
        public const float RetargetPriority = 50f;
        /// <summary>To a radar on the way it turns for this much more.</summary>
        public const float RetargetNearPriority = 15f;

        /// <param name="standoff">Of <see cref="JamStation.Standoff"/>: the whole orbit reaches the radar.</param>
        public static bool Reaches(XZ orbit, XZ radar, float standoff, bool was)
            => standoff > 0f && XZ.Distance(orbit, radar) <= standoff + (was ? KeepMargin : 0f);

        /// <summary>One more radar for an aircraft that holds <paramref name="held"/>: the capacitor feeds one or two pods for long, not all four.</summary>
        public static bool HasRoom(int held, int max) => held < max;

        public static bool Arrives(double distance, float speed) => distance / Math.Max(150f, speed) <= MaxArrivalSeconds;

        public static bool Holds(double now, double lastGoodAt) => now - lastGoodAt <= HoldSeconds;

        /// <summary>
        /// The jammer leaves the radar it was sent to for another one. Before, any request a little more urgent turned it around, and the next
        /// one turned it back: it never arrived.
        /// </summary>
        /// <param name="coveredByOther">Another jammer reaches the current radar.</param>
        /// <param name="toCurrent">Way left to the current station, m.</param>
        /// <param name="toNew">Way to the station of the other radar, m.</param>
        public static bool ShouldRetarget(bool coveredByOther, float currentPriority, float newPriority, double toCurrent, double toNew)
            => coveredByOther
                || newPriority >= currentPriority + RetargetPriority
                || (newPriority > currentPriority + RetargetNearPriority && toNew < toCurrent);
    }
}

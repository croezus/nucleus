using System;

namespace Nucleus.Pure.Airfield
{
    /// <summary>
    /// Whether an aircraft lined up for takeoff was given the wrong runway direction (TV5). Vanilla asks for the runway again when the
    /// takeoff state starts, and for 30 s the runway answers with the direction any aircraft used last: an EW-25 at the
    /// correct end took off over that end and rolled across country.
    /// </summary>
    public static class TakeoffDirection
    {
        private const float MaxAheadShare = 0.3f;
        private const float MinBehindShare = 0.6f;
        /// <summary>The taxi state hands over within 12 m plus the aircraft's radius of the start.</summary>
        private const float MaxFromStart = 150f;

        /// <summary>True when little of the runway is ahead and most of it behind. Coordinates are horizontal.</summary>
        public static bool ShouldReverse(float x, float z, float startX, float startZ, float endX, float endZ)
        {
            float dx = endX - startX;
            float dz = endZ - startZ;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1f)
            {
                return false;
            }
            float along = ((x - startX) * dx + (z - startZ) * dz) / (len * len);
            return 1f - along < MaxAheadShare && along > MinBehindShare;
        }

        /// <summary>
        /// The aircraft stands where the taxi to this runway ends (TX7), so it takes off from this runway, whatever the game answers when it
        /// asks again. Coordinates are horizontal.
        /// </summary>
        public static bool StandsAtStart(float x, float z, float startX, float startZ)
        {
            float dx = x - startX;
            float dz = z - startZ;
            return dx * dx + dz * dz <= MaxFromStart * MaxFromStart;
        }

        /// <summary>A plane cannot reach flying speed on this ship: no ski jump and the longest takeoff run is too short.</summary>
        public static bool DeckTooShort(float longestRun, bool skiJump, float minRun)
        {
            return !skiJump && longestRun < minRun;
        }

        /// <summary>The type can take off from this ship; without the need for a runway the deck does not matter (HY1).</summary>
        public static bool CanLeaveDeck(bool needsRunway, float longestRun, bool skiJump, float minRun)
        {
            return !needsRunway || !DeckTooShort(longestRun, skiJump, minRun);
        }
    }
}

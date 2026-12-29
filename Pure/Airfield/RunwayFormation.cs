using System;

namespace Nucleus.Pure.Airfield
{
    /// <summary>Slot geometry for one aircraft in a multi-ship formation takeoff or landing.</summary>
    public readonly struct FormationSlot
    {
        public readonly int SlotIndex;
        public readonly int LaneIndex;
        public readonly int Lanes;
        /// <summary>Signed lateral offset from runway centerline (+right, -left), metres.</summary>
        public readonly float LateralOffset;
        /// <summary>Longitudinal echelon stagger behind the lead (0 for lead), metres. Informational only: nothing outside the tests reads
        /// it; the stagger the game flies is time-based (<see cref="DelaySeconds"/>).</summary>
        public readonly float StaggerMeters;
        /// <summary>Delay after the lead begins its takeoff roll before this slot advances throttle, seconds.</summary>
        public readonly float DelaySeconds;

        public FormationSlot(int slotIndex, int laneIndex, int lanes, float lateralOffset, float staggerMeters, float delaySeconds)
        {
            SlotIndex = slotIndex;
            LaneIndex = laneIndex;
            Lanes = lanes;
            LateralOffset = lateralOffset;
            StaggerMeters = staggerMeters;
            DelaySeconds = delaySeconds;
        }
    }

    /// <summary>
    /// Pure Falcon-4-style formation takeoff / landing geometry on a runway of known width and aircraft bounding radius.
    /// Computes how many side-by-side lanes fit with wingtip clearance and edge margin, symmetric lateral offsets around
    /// the centerline, and the echelon stagger (flown as a takeoff delay per slot).
    /// </summary>
    public static class RunwayFormation
    {
        /// <summary>
        /// Number of side-by-side lanes that fit on a runway of <paramref name="runwayWidth"/> metres for aircraft of
        /// bounding radius <paramref name="aircraftRadius"/> (diameter = 2 × radius). Carriers / ski-jumps must pass
        /// <paramref name="allowFormation"/> = false (returns 1).
        /// </summary>
        public static int ComputeLanes(float runwayWidth, float aircraftRadius, float wingtipClearance, float edgeMargin,
            int maxLanes, bool allowFormation = true)
        {
            if (!allowFormation || maxLanes <= 1 || runwayWidth <= 1f || aircraftRadius <= 0.5f)
            {
                return 1;
            }
            float span = 2f * aircraftRadius;
            float clear = Math.Max(0f, wingtipClearance);
            float margin = Math.Max(0f, edgeMargin);
            float usable = runwayWidth - 2f * margin;
            if (usable < span)
            {
                return 1;
            }
            int fit = (int)Math.Floor((usable + clear) / (span + clear));
            if (fit < 1)
            {
                return 1;
            }
            return fit > maxLanes ? maxLanes : fit;
        }

        /// <summary>
        /// Layout for <paramref name="slotIndex"/> (0 = lead, 1 = wingman, 2 = element-2 lead, …) across <paramref name="lanes"/>
        /// side-by-side lanes. Slots alternate left/right lanes; the echelon is a per-slot roll delay (<paramref name="staggerSeconds"/>) so jet blast and
        /// wingtips stay clear.
        /// </summary>
        public static FormationSlot Layout(int slotIndex, int lanes, float runwayWidth, float aircraftRadius,
            float wingtipClearance, float edgeMargin, float staggerSeconds)
        {
            int clampedLanes = lanes < 1 ? 1 : lanes;
            int idx = slotIndex < 0 ? 0 : slotIndex;
            int lane = idx % clampedLanes;
            int row = idx / clampedLanes;

            float lateral = 0f;
            if (clampedLanes > 1)
            {
                float span = 2f * Math.Max(1f, aircraftRadius);
                float clear = Math.Max(0f, wingtipClearance);
                float margin = Math.Max(0f, edgeMargin);
                float maxHalf = Math.Max(0f, runwayWidth * 0.5f - margin - span * 0.5f);
                float pitch = span + clear;
                float totalSpread = pitch * (clampedLanes - 1);
                if (totalSpread > 2f * maxHalf && clampedLanes > 1)
                {
                    pitch = (2f * maxHalf) / (clampedLanes - 1);
                }
                // Center lanes symmetrically around 0: for 2 lanes -> -pitch/2, +pitch/2; for 3 -> -pitch, 0, +pitch.
                lateral = (lane - 0.5f * (clampedLanes - 1)) * pitch;
            }

            float staggerPerSlot = Math.Max(18f, 2.2f * aircraftRadius);
            float staggerMeters = idx * staggerPerSlot + row * staggerPerSlot * 0.5f;
            float delay = idx * Math.Max(0f, staggerSeconds);
            return new FormationSlot(idx, lane, clampedLanes, lateral, staggerMeters, delay);
        }
    }
}

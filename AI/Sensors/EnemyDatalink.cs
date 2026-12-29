using Nucleus.Pure.Net;
using UnityEngine;

namespace Nucleus.AI.Sensors
{
    /// <summary>
    /// Debug read-out: does an enemy faction's shared picture (<c>FactionHQ.trackingDatabase</c>) hold this aircraft?
    /// Read-only; called only for the bot shown in the inspector.
    /// </summary>
    internal static class EnemyDatalink
    {
        /// <summary>
        /// The strongest state over all enemy factions. <paramref name="age"/> = seconds since the last detection, NaN if there was none.
        /// Vanilla never ages a record out, so an old one stays <see cref="DatalinkSight.LastKnown"/> until the aircraft is gone.
        /// </summary>
        public static DatalinkSight Of(Aircraft aircraft, out float age)
        {
            age = float.NaN;
            var best = DatalinkSight.NotDetected;
            if (aircraft == null)
            {
                return best;
            }
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null || hq == aircraft.NetworkHQ || hq.trackingDatabase == null
                    || !hq.trackingDatabase.TryGetValue(aircraft.persistentID, out TrackingInfo info) || info == null)
                {
                    continue;
                }
                float seconds = Mathf.Max(0f, Time.timeSinceLevelLoad - info.lastSpottedTime);
                if (float.IsNaN(age) || seconds < age)
                {
                    age = seconds;
                }
                if (info.Observed())
                {
                    best = DatalinkSight.Tracked;
                }
                else if (best == DatalinkSight.NotDetected)
                {
                    best = DatalinkSight.LastKnown;
                }
            }
            return best;
        }
    }
}

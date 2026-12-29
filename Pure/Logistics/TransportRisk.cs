using System;

namespace Nucleus.Pure.Logistics
{
    public enum TransportStep : byte
    {
        Continue,
        /// <summary>Wait at a safe point until the landing zone cools down.</summary>
        Hold,
        /// <summary>Take the cargo to another need, or home.</summary>
        GiveUp,
    }

    /// <summary>How much risk a transport helicopter accepts, before launch and on the way (tracker #22, #146).</summary>
    public static class TransportRisk
    {
        /// <summary>
        /// Lowest limit in use. One known fighter gives 0.195 on the low bands (<c>PkAircraft</c> 0.3 × 0.65), so it must stay below that; a quiet
        /// rear area shows up to about 0.1.
        /// </summary>
        public const float MinAlr = 0.15f;
        /// <summary>Longest wait for air defence.</summary>
        public const double GiveUpSeconds = 60.0;
        /// <summary>
        /// Longest wait for aircraft. The map forgets them slowly: 30 s at full strength after the last contact, then x 0.83 per 15 s cycle, so
        /// one fighter that has left falls below the limit after 75 s, two after 135 s.
        /// </summary>
        public const double AirGiveUpSeconds = 150.0;
        /// <summary>Farther out than this (two minutes of flight) aircraft over the landing zone do not count: they move on.</summary>
        public const float AirCheckMeters = 8000f;
        /// <summary>Closer than this a helicopter lands and unloads: turning away takes as long under the same fire.</summary>
        public const float CommitMeters = 3000f;
        private const float ClearFraction = 0.75f;

        public static float Alr(float configured) => configured > MinAlr ? Math.Min(configured, 1f) : MinAlr;

        /// <param name="adRisk">The risk at the landing zone without aircraft.</param>
        /// <param name="risk">The same with aircraft.</param>
        /// <param name="hotSeconds">How long it has been holding; NaN = it is not.</param>
        public static TransportStep Decide(float adRisk, float risk, float alr, float distanceMeters, double hotSeconds)
        {
            if (distanceMeters <= CommitMeters)
            {
                return TransportStep.Continue;
            }
            bool holding = !double.IsNaN(hotSeconds);
            float limit = holding ? alr * ClearFraction : alr;
            bool adHot = adRisk > limit;
            // A wait that has begun goes on wherever the holding point is, or it would fly to and fro.
            bool airHot = risk > limit && (holding || distanceMeters <= AirCheckMeters);
            if (!adHot && !airHot)
            {
                return TransportStep.Continue;
            }
            return holding && hotSeconds >= (adHot ? GiveUpSeconds : AirGiveUpSeconds) ? TransportStep.GiveUp : TransportStep.Hold;
        }
    }
}

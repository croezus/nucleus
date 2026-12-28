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

    /// <summary>How much risk a transport helicopter accepts, before launch and on the way (tracker #22).</summary>
    public static class TransportRisk
    {
        /// <summary>
        /// Lowest limit in use. One known fighter gives 0.195 on the low bands (<c>PkAircraft</c> 0.3 × 0.65), so it must stay below that; a quiet
        /// rear area shows up to about 0.1.
        /// </summary>
        public const float MinAlr = 0.15f;
        public const double GiveUpSeconds = 60.0;
        /// <summary>Closer than this a helicopter lands and unloads: turning away takes as long under the same fire.</summary>
        public const float CommitMeters = 3000f;
        private const float ClearFraction = 0.75f;

        public static float Alr(float configured) => configured > MinAlr ? Math.Min(configured, 1f) : MinAlr;

        /// <param name="hotSeconds">How long it has been holding; NaN = it is not.</param>
        public static TransportStep Decide(float risk, float alr, float distanceMeters, double hotSeconds)
        {
            if (distanceMeters <= CommitMeters)
            {
                return TransportStep.Continue;
            }
            bool holding = !double.IsNaN(hotSeconds);
            if (!(risk > (holding ? alr * ClearFraction : alr)))
            {
                return TransportStep.Continue;
            }
            return holding && hotSeconds >= GiveUpSeconds ? TransportStep.GiveUp : TransportStep.Hold;
        }
    }
}

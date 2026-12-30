using System;

namespace Nucleus.Pure.Logistics
{
    /// <summary>
    /// Vanilla airbase capture arithmetic (IL 0.35 <c>Capture.GetChange</c>): units within the capture range add their
    /// <c>CaptureStrength</c> per faction; the control balance moves by <c>(own − others) / defence</c> per second, where defence is
    /// the airbase's <c>CaptureDefense</c> plus the holder's units' <c>CaptureDefense</c> in range (a neutral base: its buildings').
    /// An owned base falls to neutral at 0, then the strongest faction captures from 0.1 to 1.
    /// </summary>
    public static class CaptureMath
    {
        /// <summary>Control a capture has to win: neutral base 0.9 (it starts at 0.1), enemy base 1 to neutral plus 0.9.</summary>
        public static float BalanceToWin(bool enemyOwned, float currentBalance, bool ownCapturing)
        {
            if (enemyOwned)
            {
                return Math.Max(0f, currentBalance) + 0.9f;
            }
            return ownCapturing ? Math.Max(0f, 1f - currentBalance) : 0.9f;
        }

        /// <summary>Seconds to win <paramref name="balance"/> with this strength balance, or +∞ when it does not progress.</summary>
        public static float Seconds(float balance, float ownStrength, float otherStrength, float defense)
        {
            float rate = (ownStrength - otherStrength) / Math.Max(0.01f, defense);
            if (rate <= 0f)
            {
                return float.PositiveInfinity;
            }
            return balance / rate;
        }

        /// <summary>Strength that wins <paramref name="balance"/> within <paramref name="seconds"/> against <paramref name="otherStrength"/>.</summary>
        public static float StrengthNeeded(float balance, float seconds, float otherStrength, float defense)
        {
            return otherStrength + balance * Math.Max(0.01f, defense) / Math.Max(1f, seconds);
        }

        /// <summary>Lifts of <paramref name="perLift"/> strength needed for <paramref name="needed"/> given <paramref name="have"/> (0 when enough).</summary>
        public static int Lifts(float needed, float have, float perLift)
        {
            float missing = needed - have;
            if (missing <= 0f)
            {
                return 0;
            }
            if (perLift <= 0f)
            {
                return int.MaxValue;
            }
            return (int)Math.Ceiling(missing / perLift);
        }

        /// <summary>
        /// Order in which airbases are worth taking: mission objectives first, then the safest, then the nearest. NaN = not worth trying
        /// (too far, too dangerous or defended against aircraft).
        /// </summary>
        public static float TargetScore(bool objective, float risk, float maxRisk, float distanceMeters, int knownAirDefence)
        {
            if (distanceMeters > MaxCaptureMeters || risk > maxRisk || knownAirDefence > 0)
            {
                return float.NaN;
            }
            return (objective ? 100f : 0f) - 40f * risk / Math.Max(0.01f, maxRisk) - distanceMeters / 1000f;
        }

        /// <summary>
        /// A target that is worth one helicopter even while the own airbases are under some pressure: no known air defence, at most half the
        /// risk a transport may take, and near.
        /// </summary>
        public static bool IsEasy(float risk, float maxRisk, float distanceMeters, int knownAirDefence)
        {
            return knownAirDefence <= 0 && risk <= maxRisk * EasyRiskShare && distanceMeters <= EasyCaptureMeters;
        }

        /// <summary>Whether a faction with this stance flies a capture. One airbase under pressure is enough to end the offensive.</summary>
        public static bool Allowed(LogisticsStance stance, bool easy)
        {
            return stance == LogisticsStance.Offensive || (easy && stance == LogisticsStance.Balanced);
        }

        public const float MaxCaptureMeters = 40000f;
        public const float EasyCaptureMeters = 25000f;
        public const float EasyRiskShare = 0.5f;
        /// <summary>A capture must succeed within this time on the ground, s; the helicopter leaves after <see cref="MaxHoldSeconds"/>.</summary>
        public const float PlannedSeconds = 60f;
        public const double MaxHoldSeconds = 120.0;
    }
}

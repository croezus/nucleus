using System;

namespace Nucleus.Pure.Brain
{
    public enum LowFlareAction : byte
    {
        /// <summary>Enough flares, or an aircraft without them.</summary>
        None,
        /// <summary>Low, but the close fight goes on.</summary>
        Fight,
        /// <summary>Low: break off and go home.</summary>
        Leave,
    }

    public struct LowFlareInput
    {
        public int Flares;
        /// <summary>Full load; 0 or less = no flares aboard or unknown.</summary>
        public int MaxFlares;
        /// <summary>Flares from which the stock is low.</summary>
        public int LowCount;
        /// <summary>An enemy aircraft the bot fights or that presses it; the geometry below is his.</summary>
        public bool Opponent;
        /// <summary>The bot is in a dogfight now or was a few seconds ago.</summary>
        public bool Engaged;
        /// <summary>An A-A missile or gun rounds left.</summary>
        public bool Armed;
        public bool InWvr;
        public float Range;
        /// <summary>Angle from the own nose to him, degrees.</summary>
        public float Ata;
        /// <summary>Angle from his nose to us, degrees.</summary>
        public float HisAta;
        /// <summary><see cref="FightWorth"/> with the low flare stock counted in.</summary>
        public bool Worth;
        /// <summary><see cref="Separation.CanSeparate"/>.</summary>
        public bool CanSeparate;
        /// <summary><see cref="FightWorth.Outclassed"/>: being cornered is no reason to fight.</summary>
        public bool Outclassed;
        public LowFlareAction Previous;
        /// <summary>Seconds since <see cref="Previous"/> was decided.</summary>
        public float SinceChange;
    }

    /// <summary>
    /// What a bot does with flares for about one more missile (FL2). Out of a close fight it goes home: it would not survive an IR missile
    /// from the ground or the next dogfight. In a close fight its position decides: behind him it finishes the fight, neutral it stays only
    /// for a fight worth the risk, with him on its six it leaves if it can. A bot that cannot get away fights, unless its airframe is no
    /// dogfighter (<see cref="FightWorth.Outclassed"/>).
    /// </summary>
    public static class LowFlarePolicy
    {
        public const int DefaultLowCount = 8;
        /// <summary>A decision to fight holds this long, so a nose that swings past does not end the fight.</summary>
        public const float FightHoldSeconds = 5f;
        public const float CorneredRange = 6000f;

        /// <summary>At most half of the full load counts as low, whatever the setting.</summary>
        public static bool IsLow(int flares, int max, int lowCount) => max > 0 && flares >= 0 && flares <= Math.Min(lowCount, max / 2);

        public static LowFlareAction Decide(in LowFlareInput i, out string reason)
        {
            if (!IsLow(i.Flares, i.MaxFlares, i.LowCount))
            {
                reason = "stocked";
                return LowFlareAction.None;
            }
            if (!i.Opponent)
            {
                reason = "clear";
                return LowFlareAction.Leave;
            }
            if (!i.Armed)
            {
                reason = "unarmed";
                return LowFlareAction.Leave;
            }
            if (i.Range <= CorneredRange && !i.CanSeparate && !i.Outclassed)
            {
                reason = "cornered";
                return LowFlareAction.Fight;
            }
            if (i.Previous == LowFlareAction.Leave)
            {
                reason = "leaving"; // only a bandit it cannot shake off turns it back
                return LowFlareAction.Leave;
            }
            bool fighting = i.Previous == LowFlareAction.Fight;
            if (fighting && i.SinceChange < FightHoldSeconds)
            {
                reason = "hold";
                return LowFlareAction.Fight;
            }
            if (!i.InWvr)
            {
                reason = "bvr";
                return LowFlareAction.Leave;
            }
            if (!i.Engaged)
            {
                reason = "not_engaged";
                return LowFlareAction.Leave;
            }
            if (i.Ata <= (fighting ? 90f : 60f) && i.HisAta >= (fighting ? 75f : 90f))
            {
                reason = "advantage";
                return LowFlareAction.Fight;
            }
            if (i.HisAta <= 45f)
            {
                reason = "defensive";
                return LowFlareAction.Leave;
            }
            reason = i.Worth ? "worth" : "not_worth";
            return i.Worth ? LowFlareAction.Fight : LowFlareAction.Leave;
        }
    }
}

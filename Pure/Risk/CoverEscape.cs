using System;
using Nucleus.Pure.Brain;

namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// Phase 10 item 6 (0.15.2): a fighter breaks off an air fight that has drifted into known air-defence cover above its ALR. When it
    /// may (never while defensive: running from a bandit on our six is worse than the SAM), and which way out (the heading of lowest
    /// risk, ties away from the bandit).
    /// </summary>
    public static class CoverEscape
    {
        /// <summary>Headings sampled for the way out (every 45°).</summary>
        public const int Headings = 8;

        /// <summary>
        /// True when the fight should be left: the bot's position or its position a few seconds ahead is hot, and the fight allows it —
        /// not defensive (or in a slow scissors, the same), offensive at any time, otherwise only when the separation can work.
        /// </summary>
        public static bool ShouldBreak(BfmBranch branch, bool defending, bool canSeparate, bool hotNow, bool hotAhead)
        {
            if (!hotNow && !hotAhead)
            {
                return false;
            }
            if (defending || branch == BfmBranch.Defensive || branch == BfmBranch.SlowScissors)
            {
                return false;
            }
            bool offensive = branch == BfmBranch.OffensiveFar || branch == BfmBranch.OffensiveMid || branch == BfmBranch.OffensiveClose;
            return offensive || canSeparate;
        }

        /// <summary>Unit vector (x, z) of heading <paramref name="i"/> of <see cref="Headings"/>: 0 = +z (north), clockwise.</summary>
        public static void Direction(int i, out float x, out float z)
        {
            double a = 2.0 * Math.PI * i / Headings;
            x = (float)Math.Sin(a);
            z = (float)Math.Cos(a);
        }

        /// <summary>
        /// The way out: the heading whose sampled risk is lowest; within <paramref name="tie"/> of the lowest, the one most away from the
        /// bandit (<paramref name="awayX"/>, <paramref name="awayZ"/>: unit vector from him to us, or zero). Returns the index.
        /// </summary>
        public static int Best(float[] risk, float awayX, float awayZ, float tie)
        {
            if (risk == null || risk.Length == 0)
            {
                return -1;
            }
            float min = float.MaxValue;
            for (int i = 0; i < risk.Length; i++)
            {
                min = Math.Min(min, risk[i]);
            }
            int best = -1;
            float bestDot = float.MinValue;
            for (int i = 0; i < risk.Length; i++)
            {
                if (risk[i] > min + tie)
                {
                    continue;
                }
                Direction(i, out float x, out float z);
                float dot = x * awayX + z * awayZ;
                if (dot > bestDot)
                {
                    bestDot = dot;
                    best = i;
                }
            }
            return best;
        }

        /// <summary>
        /// IC1: the air-defence risk a bot accepts in an air fight and on the way to one. Its own limit, for an interceptor at most
        /// <paramref name="interceptLimit"/>: its ALR is above the risk of any single SAM, so it flew into the cover of known ones.
        /// </summary>
        public static float Limit(float limit, bool intercepts, float interceptLimit) =>
            intercepts ? Math.Min(limit, interceptLimit) : limit;

        /// <summary>
        /// V35, IC2: a close fight keeps the bot in the cover: a bandit this near with his nose on it is the nearer danger. Not one without
        /// weapons (a transport).
        /// </summary>
        public static bool HeldByCloseFight(float range, float hisAta, bool armed) =>
            armed && range <= 5000f && hisAta <= 65f;

        /// <summary>The bot is clear of the cover: its risk is at most this fraction of the ALR (hysteresis against re-entry).</summary>
        public static bool Clear(float risk, float alr, float clearFraction) => risk <= alr * clearFraction;

        /// <summary>V35: the way out lasts at least this long: a bot that left before the cover has to turn away first.</summary>
        public const float MinSeconds = 6f;

        /// <summary>V35: and at most this long, also when it finds no way out.</summary>
        public const float MaxSeconds = 60f;

        /// <summary>V35: out of the cover = the risk is at most this share of the limit that started the way out.</summary>
        public const float ClearShare = 0.7f;

        /// <summary>
        /// V35: the way out of the cover is over: clear here and a few seconds ahead. The bandit does not count: before, a far or lost one ended
        /// the way out inside the cover.
        /// </summary>
        public static bool Done(float seconds, float riskHere, float riskAhead, float limit) =>
            seconds >= MaxSeconds || (seconds >= MinSeconds && Clear(Math.Max(riskHere, riskAhead), limit, ClearShare));

        /// <summary>
        /// V35: may the bot leave before the cover, while only the point ahead is hot? In a far fight without a missile of its own to support, and
        /// in a close one only while it chases a bandit who flies away from it.
        /// </summary>
        public static bool LeavesEarly(bool bvr, bool supporting, float ownAta, float hisAta) =>
            bvr ? !supporting : ownAta <= 60f && hisAta >= 90f;
    }
}

using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>Roll-and-pull branch (FreeFalcon <c>RollAndPull</c>, ROADMAP 3b.4).</summary>
    public enum BfmBranch : byte
    {
        None,
        OffensiveFar,
        OffensiveMid,
        OffensiveClose,
        Neutral,
        Defensive,
        SlowScissors,
        Accel,
        /// <summary>V13: he hangs in the air far below corner speed: extend, turn back, one pass with the gun, extend again.</summary>
        SlowTarget,
    }

    /// <summary>V13: the two halves of the fight against a hanging target.</summary>
    public enum SlowPhase : byte
    {
        None,
        Extend,
        Slash,
    }

    public enum MergeChoice : byte
    {
        None,
        OneCircle,
        TwoCircle,
        Slice,
        Vertical,
    }

    /// <summary>Pursuit curve geometry for offensive WVR (Lag prevents overshoot, Lead closes for shots, Pure tracks nose).</summary>
    public enum PursuitMode : byte
    {
        Pure,
        Lag,
        Lead,
    }

    /// <summary>Defensive manoeuvres (BMS <c>GetBestDefenseMnvr</c> / the error roll table).</summary>
    public enum DefenceMove : byte
    {
        None,
        Overshoot,
        BarrelRoll,
        BreakVertical,
        Break,
        Accel,
        SplitS,
        Extend,
    }

    public static class BfmNames
    {
        private static readonly string[] Branches = { "none", "off_far", "off_mid", "off_close", "neutral", "defensive", "scissors", "accel", "slow_target" };
        private static readonly string[] Merges = { "none", "one_circle", "two_circle", "slice", "vertical" };
        private static readonly string[] Defences = { "none", "overshoot", "barrel_roll", "break_vertical", "break", "accel", "split_s", "extend" };

        public static string Branch(BfmBranch b) => (int)b < Branches.Length ? Branches[(int)b] : "?";

        public static string Merge(MergeChoice m) => (int)m < Merges.Length ? Merges[(int)m] : "?";

        public static string Defence(DefenceMove d) => (int)d < Defences.Length ? Defences[(int)d] : "?";
    }

    /// <summary>Geometry the BFM decisions read (relative values; FreeFalcon feet / knots are turned into turn radius and corner speed).</summary>
    public struct BfmSituation
    {
        public float Range;
        /// <summary>Our nose to him, deg.</summary>
        public float Ata;
        /// <summary>His nose to us, deg.</summary>
        public float HisAta;
        /// <summary>Angle between the two velocity vectors, deg.</summary>
        public float HeadingDelta;
        public float OwnSpeed;
        public float HisSpeed;
        public float Corner;
        public float TurnRadius;
        public float Closure;
        public float OwnPitch;
        public float RadarAlt;
        /// <summary>V30: no height for a hard pull (not <see cref="GroundAvoid.RoomToPull"/>).</summary>
        public bool LowForPull;
        /// <summary>His height minus ours, m.</summary>
        public float HeightDiff;
        /// <summary>Thrust-to-weight estimate (doctrine table / class default).</summary>
        public float ThrustToWeight;
        /// <summary>True when the aircraft has pitch/swivel thrust vectoring (favours one-circle / low-speed radius fights).</summary>
        public bool HasTvc;
        /// <summary>Own signed horizontal turn rate, rad/s (+ turning right, - turning left).</summary>
        public float OwnYawRate;
        /// <summary>Target signed horizontal turn rate, rad/s (+ turning right, - turning left).</summary>
        public float HisYawRate;
        /// <summary>Own signed pitch rate, rad/s (+ pitching up, - pitching down).</summary>
        public float OwnPitchRate;
    }

    /// <summary>The dogfight core (FreeFalcon §5.2–5.4, BMS §5.2): branches, energy rules, merge and defence choice.</summary>
    public static class Bfm
    {
        /// <summary>Lowest speed at which the pilot still pulls hard (below it: ease off and let the autopilot's below-corner limit work).</summary>
        public static float MinPullSpeed(float skill, float corner)
        {
            float deficit = PilotSkill.CornerDeficit.At(skill);
            return Math.Max(0f, corner * (1f - deficit));
        }

        /// <summary>Roll-and-pull branch from geometry (FreeFalcon thresholds as turn radii: 6 nm ≈ 7 R, 1.5 nm ≈ 2 R, 500 ft ≈ 0.15 R).</summary>
        public static BfmBranch Branch(in BfmSituation s)
        {
            float r = Math.Max(500f, s.TurnRadius);
            bool slow = s.OwnSpeed < 0.6f * s.Corner && s.HisSpeed < 0.6f * s.Corner;
            if (s.Range <= Math.Max(150f, 0.15f * r) && slow && s.HeadingDelta <= 30f)
            {
                return BfmBranch.SlowScissors;
            }
            bool imminentKill = s.Range < 900f && s.Ata < 30f && !s.LowForPull;
            bool closeHotThreat = s.Range < 2500f && s.HisAta < 70f;
            bool criticallyStalled = s.OwnSpeed < 0.42f * s.Corner;
            if (!imminentKill && (criticallyStalled
                || (!closeHotThreat && ((s.OwnSpeed < 0.62f * s.Corner && s.OwnPitch > 25f)
                    || (s.OwnSpeed < 0.55f * s.Corner && s.OwnPitch > -5f)))))
            {
                return BfmBranch.Accel;
            }
            bool offensive = s.Ata <= 90f || s.Ata < s.HisAta;
            if (offensive)
            {
                if (s.HisAta < 60f && s.Range > 7f * r)
                {
                    return BfmBranch.OffensiveFar;
                }
                if (s.Range > 2f * r && s.HisAta < 90f)
                {
                    return BfmBranch.OffensiveMid;
                }
                return BfmBranch.OffensiveClose;
            }
            return s.HisAta <= 45f ? BfmBranch.Defensive : BfmBranch.Neutral;
        }

        /// <summary>
        /// FreeFalcon <c>EnergyManagement</c> (<c>randp.cpp:345-360</c>): detects a nose-to-nose 1-circle radius fight
        /// by opposing horizontal turn rates (<c>OwnYawRate * HisYawRate &lt; 0</c>), falling back to heading delta when turn rates are small.
        /// </summary>
        public static bool IsOneCircle(in BfmSituation s)
        {
            float r = Math.Max(500f, s.TurnRadius);
            if (s.Range >= 2.2f * r)
            {
                return false;
            }
            if (Math.Abs(s.OwnYawRate) > 0.08f && Math.Abs(s.HisYawRate) > 0.08f)
            {
                return s.OwnYawRate * s.HisYawRate < 0f;
            }
            return s.HeadingDelta > 120f && s.Range < 2f * r;
        }

        /// <summary>
        /// Speed target per branch (FreeFalcon <c>EnergyManagement</c> + <c>EagManage</c>): far head-on 2 × corner nose-to-nose else corner;
        /// mid 1.05 × corner; close / neutral: 4-quadrant vertical egg (1.05 × corner bottom pitching up or climbing, 0.85 × corner over the top,
        /// corner diving), 0.6 × corner in a 1-circle nose-to-nose radius fight, corner in a 2-circle rate fight; slow scissors 0.36 × corner; accel: max.
        /// </summary>
        public static float SpeedTarget(BfmBranch branch, in BfmSituation s, float maxSpeed)
        {
            float c = s.Corner;
            switch (branch)
            {
                case BfmBranch.OffensiveFar:
                    return s.HeadingDelta > 135f ? Math.Min(maxSpeed, 2f * c) : c;
                case BfmBranch.OffensiveMid:
                    return 1.05f * c;
                case BfmBranch.SlowScissors:
                    return 0.36f * c;
                case BfmBranch.Accel:
                    return maxSpeed;
                case BfmBranch.SlowTarget:
                    return 1.1f * c;
                default:
                    // Head-on pre-merge approach: keep high corner energy for the first turn / vertical.
                    if (s.HeadingDelta > 120f && s.HisAta < 60f && s.Range > 450f)
                    {
                        return Math.Min(maxSpeed, 1.25f * c);
                    }
                    // FreeFalcon EagManage (randp.cpp:394-443): 4-quadrant vertical energy egg.
                    if (s.OwnPitch > 55f)
                    {
                        return 0.90f * c; // over the top: pull nose through apex tightly without stalling
                    }
                    if (s.OwnPitch < -25f && s.OwnPitchRate > 0.05f)
                    {
                        return 1.12f * c; // bottom of egg pitching up: accelerate into the climb
                    }
                    if (s.OwnPitch > 15f)
                    {
                        return 1.12f * c; // climbing: hold above corner so thrust keeps sustained G high
                    }
                    if (s.OwnPitch < -20f)
                    {
                        return 1.05f * c; // backside diving: hold corner so gravity doesn't blow out turn radius
                    }
                    // Horizontal 1-circle (nose-to-nose, opposing turn rates) vs 2-circle (nose-to-tail, sustained rate).
                    if (IsOneCircle(in s))
                    {
                        float floor = s.HasTvc ? 0.78f * c : 0.84f * c;
                        if (s.Range < 850f && s.HisSpeed > 1f)
                        {
                            return Math.Min(0.92f * c, Math.Max(floor, s.HisSpeed));
                        }
                        return Math.Max(floor, 0.88f * c);
                    }
                    // Close TVC radius matching: if opponent slows down inside gun range to force a tight radius fight, match above stall floor.
                    if (s.HasTvc && s.Range < 800f && s.Ata > 35f && s.HisSpeed > 1f && s.HisSpeed < 0.82f * c)
                    {
                        return Math.Max(0.72f * c, s.HisSpeed);
                    }
                    return 1.08f * c;
            }
        }

        /// <summary>
        /// 0.15.7 tail chase: he is going away (his nose more than 90° off us) beyond two turn radii, so the fight is a pursuit, not a turning
        /// fight. The corner-speed targets of the BFM branches then hold the chaser below a target cruising at MIL (the author's 0.15.5 run:
        /// 157 s at 3.3 km with no closure); the closure law sets the speed, from corner up to the top speed.
        /// </summary>
        public static bool TailChase(in BfmSituation s) => s.HisAta >= 90f && s.Range > 2f * Math.Max(500f, s.TurnRadius);

        /// <summary>The chase speed: the closure law towards <paramref name="offset"/> behind him, between corner and top speed.</summary>
        public static float ChaseSpeed(in BfmSituation s, float offset, float maxSpeed) =>
            Math.Max(s.Corner, Math.Min(maxSpeed, ClosureSpeed(s.Range, offset, s.Closure, s.HisSpeed)));

        /// <summary>
        /// A chase with no closure is given up after this long, s (0.16.1: the old bravery-0.5 value). Closing slower than
        /// <see cref="ChaseMinClosure"/> counts as no closure.
        /// </summary>
        public const float ChaseGiveUpSeconds = 60f;

        public const float ChaseMinClosure = 5f;

        /// <summary>
        /// FreeFalcon <c>MaintainClosure</c>: desired closure ≈ (range − offset − 5 × closure) per 305 m × 25.7 m/s, clamped −180…515 m/s,
        /// at most 15 m/s inside 760 m. Returns the speed to fly: his speed + desired closure.
        /// </summary>
        public static float ClosureSpeed(float range, float offset, float closure, float hisSpeed)
        {
            float desired = (range - offset - 5f * closure) / 305f * 25.7f;
            desired = Math.Max(-180f, Math.Min(515f, desired));
            if (range < 760f)
            {
                desired = Math.Min(desired, 15f);
            }
            return Math.Max(60f, hisSpeed + desired);
        }

        /// <summary>Control point behind the bandit for the closure law: a fraction of the turn radius (FreeFalcon 1600 ft ≈ 0.33 R).</summary>
        public static float ControlOffset(float turnRadius) => Math.Max(300f, 0.33f * turnRadius);

        /// <summary>V13: he hangs below this share of his corner speed, and flies again above <see cref="SlowExitShare"/>.</summary>
        public const float SlowEnterShare = 0.5f;
        public const float SlowExitShare = 0.65f;
        public const float SlowSpeedAdvantage = 40f;

        /// <summary>V13: no closer than this to his nose, and the pass ends here, m.</summary>
        public const float SlowNoseRange = 1200f;
        public const float SlowPassEnd = 300f;

        /// <summary>V13: turn back from here with speed, from <see cref="SlowExtendMax"/> in any case, m.</summary>
        public const float SlowExtendMin = 1250f; // V19: was 1500; must stay above SlowNoseRange
        public const float SlowExtendMax = 2500f;

        /// <summary>
        /// V19: the shot is about 2 s away and ours comes first: take it before the extension. In 132651 (t 55) the bot left a player who hung
        /// 585 m away, 24° off its nose, and he was fast again for the next pass.
        /// </summary>
        public static bool SlowShotNear(in BfmSituation s) =>
            s.Range > SlowPassEnd && s.Range < SlowNoseRange && s.Ata < 40f && s.HisAta > 25f && s.OwnSpeed >= 0.8f * s.Corner;

        /// <summary>V53: the nose is all but on him: ours comes first, wherever his points.</summary>
        public const float SlowReadyAta = 12f;

        /// <summary>
        /// V53: fire before leaving. In 195559 (t 109.4) the nose was 1.7° off a player hanging at 53 m/s, 680 m away, and the bot flew past him
        /// with no round fired because his nose, 110° off his flight path, swung over the bot.
        /// </summary>
        public static bool SlowShotReady(in BfmSituation s) => s.Range > SlowPassEnd && s.Range < SlowNoseRange && s.Ata < SlowReadyAta;

        /// <summary>
        /// V13: a player with flight assist off hangs at 25–60 m/s and turns the nose at will. The bot slowed down to his speed, circled
        /// beside him and gave the shot away (125821 t 64–85, 130111 t 88–117). Speed is what the bot has and he does not: keep it, stay
        /// out of the 30° cone of his nose inside 1200 m, and take one pass after another. <paramref name="hisCorner"/> 0 = not a fighter.
        /// </summary>
        public static SlowPhase NextSlow(SlowPhase phase, in BfmSituation s, float hisCorner, float enter = SlowEnterShare, float exit = SlowExitShare)
        {
            SlowPhase next = NextSlowPhase(phase, in s, hisCorner, enter, exit);
            // V25: he hangs far above: a climb after him arrives slow and in front of his nose. Gain speed until the height is within reach.
            return next == SlowPhase.Slash && !HeightInReach(in s, phase == SlowPhase.Slash) ? SlowPhase.Extend : next;
        }

        /// <summary>V25: height the bot can climb and still have 0.8 of corner speed at the top, at least 250 m.</summary>
        public static bool HeightInReach(in BfmSituation s, bool climbing) => HeightInReach(s.OwnSpeed, s.Corner, s.HeightDiff, climbing);

        public static bool HeightInReach(float speed, float corner, float heightDiff, bool climbing)
        {
            float end = 0.8f * corner;
            float reach = Math.Max(250f, (speed * speed - end * end) / (2f * 9.81f));
            return heightDiff <= reach + (climbing ? 150f : 0f);
        }

        /// <summary>V25: share of corner speed from which the bot climbs while it leaves a slow target: speed first, then height.</summary>
        public static float ExtendClimbShare(float speed, float corner, float heightDiff) =>
            HeightInReach(speed, corner, heightDiff, false) ? 0.9f : 1.3f;

        private static SlowPhase NextSlowPhase(SlowPhase phase, in BfmSituation s, float hisCorner, float enter, float exit)
        {
            if (hisCorner <= 1f || s.Range > 2f * SlowExtendMax)
            {
                return SlowPhase.None;
            }
            bool ready = SlowShotReady(in s);
            bool noseOnUs = s.HisAta < 15f && s.Range < SlowNoseRange && !ready;
            switch (phase)
            {
                case SlowPhase.None:
                    if (s.HisSpeed >= enter * hisCorner || s.OwnSpeed < s.HisSpeed + SlowSpeedAdvantage)
                    {
                        return SlowPhase.None;
                    }
                    return ready || SlowShotNear(in s) || (s.OwnSpeed >= 0.9f * s.Corner && s.Range > SlowPassEnd && !noseOnUs && s.Ata < 60f)
                        ? SlowPhase.Slash : SlowPhase.Extend;
                case SlowPhase.Extend:
                    if (s.HisSpeed > exit * hisCorner)
                    {
                        return SlowPhase.None;
                    }
                    return ready || s.Range >= SlowExtendMax || (s.Range >= SlowExtendMin && s.OwnSpeed >= s.Corner) ? SlowPhase.Slash : SlowPhase.Extend;
                default:
                    if (s.HisSpeed > exit * hisCorner)
                    {
                        return SlowPhase.None;
                    }
                    return s.Range <= SlowPassEnd || noseOnUs || (s.Range < SlowNoseRange && s.Ata > 90f) ? SlowPhase.Extend : SlowPhase.Slash;
            }
        }

        /// <summary>V17: speed kept against a faster or far enemy, × corner: in a hard turn and otherwise. 0.22.46: were 1.2 and 1.35; the turn rate at 230 m/s and 8.2 G is that of 190 m/s and 6.5 G, so idling there gained nothing.</summary>
        public const float KeepTurning = 1.4f;
        public const float KeepStraight = 1.6f;

        /// <summary>V17: beyond this range there is no turn yet that needs corner speed, m.</summary>
        public const float KeepFarRange = 1500f;

        /// <summary>
        /// V17: the speed targets are multiples of corner speed whatever the enemy does, so the bot idled from 254 to 210 m/s in the pass and
        /// for 16 s behind a player at 300–338 m/s (2026-12-25, 132651). Against a faster or far enemy the target goes up to his speed, within
        /// the caps above. A target below corner is a radius fight and stays as asked.
        /// </summary>
        public static float KeepEnergy(float target, in BfmSituation s, float maxSpeed, bool turning)
        {
            if (s.Corner <= 1f || target < 0.95f * s.Corner)
            {
                return target;
            }
            float cap = Math.Min(maxSpeed, (turning ? KeepTurning : KeepStraight) * s.Corner);
            bool far = s.Range > Math.Max(KeepFarRange, 1.2f * s.TurnRadius);
            float kept = Math.Max(target, far ? cap : Math.Min(cap, s.HisSpeed));
            return RunsAway(in s) ? Math.Max(kept, Math.Min(maxSpeed, s.HisSpeed + RunnerClosure)) : kept;
        }

        /// <summary>V29: speed over a running target, m/s; the rule holds until the bot is <see cref="RunnerLead"/> faster than him.</summary>
        public const float RunnerClosure = 30f;
        public const float RunnerLead = 45f;

        /// <summary>
        /// V29: he shows his tail and runs, the nose is near him and he is out of gun range: a race, not a turn. <see cref="TailChase"/> starts
        /// only beyond two turn radii, so the bot throttled back to 1.6 of corner (271 m/s) behind a player at 341 (142153 t 72–88).
        /// </summary>
        public static bool RunsAway(in BfmSituation s) =>
            s.HisAta >= 120f && s.Ata <= 50f && s.Range > SlowNoseRange && s.HisSpeed > s.OwnSpeed - RunnerLead;

        /// <summary>V18: speed is regained below this share of corner (behind him only below the second one), up to <see cref="RegainExit"/>.</summary>
        public const float RegainEnter = 0.9f;
        public const float RegainEnterBehindHim = 0.75f;
        public const float RegainExit = 1.05f;

        /// <summary>V18: it needs this long before his gun can bear, and stops when less than the second value is left, s.</summary>
        public const float RegainTime = 4f;
        public const float RegainTimeLeft = 1.5f;

        /// <summary>V18: not begun with his nose closer than this to us, deg: a missile needs no gun range.</summary>
        public const float RegainNoseOff = 40f;

        /// <summary>
        /// V18: a bot at 113–160 m/s kept turning at full power for a minute while the player was 2–3 km away (132822 t 424–478), and he
        /// came onto its tail. Unload while his nose (20°/s) and his approach to gun range leave the time, never with an own shot near.
        /// </summary>
        public static bool RegainSpeed(bool was, in BfmSituation s)
        {
            if (s.Corner <= 1f || s.RadarAlt < 150f || (s.Range < SlowNoseRange && s.Ata < 40f))
            {
                return false;
            }
            float time = Math.Max(0f, s.HisAta - 15f) / 20f + Math.Max(0f, s.Range - SlowNoseRange) / Math.Max(100f, s.HisSpeed);
            if (was)
            {
                return s.OwnSpeed < RegainExit * s.Corner && time > RegainTimeLeft;
            }
            bool behindHim = s.HisAta > 90f && s.Ata < 60f;
            return s.HisAta >= RegainNoseOff && s.OwnSpeed < (behindHim ? RegainEnterBehindHim : RegainEnter) * s.Corner && time >= RegainTime;
        }

        /// <summary>V10: a target below this share of its corner speed hangs in the air: nothing to merge with.</summary>
        public const float MergeMinHisSpeed = 0.55f;

        /// <summary>
        /// V10: two aircraft pass each other nose to nose. Not with a target that hangs at 25–60 m/s, not in a slow crossing, and not while a
        /// gun attack on him runs: the merge outranks guns and broke off three attacks on a slow player (2026-12-25, speed ratio 1.3–2.9).
        /// </summary>
        public static bool IsMerge(in BfmSituation s, float hisCorner, bool gunsOnHim)
        {
            return !gunsOnHim && s.HeadingDelta >= 110f && s.Ata <= 75f && s.HisAta <= 75f
                && s.Closure >= Math.Max(30f, 0.5f * (s.OwnSpeed + s.HisSpeed))
                && (hisCorner <= 1f || s.HisSpeed >= MergeMinHisSpeed * hisCorner);
        }

        /// <summary>
        /// V36: a new merge may start once the last one is over and the two fly apart. Before, 30 s had to pass, and 24 of 110 s of head-on
        /// approach in the KR-67 duels had no first move at all.
        /// </summary>
        public static bool MergeRearmed(bool was, bool merging, float closure) => was || (!merging && closure < 0f);

        /// <summary>V36: the height for a move down by <paramref name="drop"/> m: the move and the pull-out after it.</summary>
        public static bool RoomToDrop(in BfmSituation s, float drop) => !s.LowForPull && s.RadarAlt > drop + DropReserve;

        /// <summary>V36: left under a move down for the pull-out, m. Before, any move down needed 1200 m, more than a fight near the ground ever has.</summary>
        public const float DropReserve = 300f;

        /// <summary>
        /// Merge utility (BMS <c>ComputeScoreCard</c>): one-circle favours a slow fighter, two-circle a fast one (0.16.1: no aircraft class), slice the
        /// middle, vertical spare energy and T/W. <paramref name="noise"/> = noise amplitude, <paramref name="rolls"/> four values in [0, 1).
        /// The noise stays at 0.15 for an ace (V5), so near-equal choices stay mixed while a clearly better one is still taken.
        /// </summary>
        public static MergeChoice Merge(in BfmSituation s, float noise, double r0, double r1, double r2, double r3, out float[] scores)
        {
            float e = s.Corner > 1f ? s.OwnSpeed / s.Corner : 1f;
            float tw = s.ThrustToWeight;
            scores = new float[4];
            bool speedAdv = s.OwnSpeed > s.HisSpeed + 25f;
            scores[0] = 0.4f + (e < 0.9f ? 0.3f : 0f) + (s.HasTvc ? 0.2f : 0f);
            scores[1] = 0.45f + (e >= 1f ? 0.2f : 0f);
            scores[2] = 0.35f + (e >= 0.7f && e <= 1.2f ? 0.25f : 0f);
            scores[3] = 0.1f + (e > 1.1f && speedAdv ? 0.35f : 0f) + (tw > 0.65f && speedAdv ? 0.25f : 0f) + (s.RadarAlt > 2f * s.TurnRadius ? 0f : -0.5f);
            if (s.HisSpeed > s.OwnSpeed + 25f)
            {
                scores[0] = 0f; // V9: a radius fight gives away more speed to an opponent who already has more
            }
            scores[0] += (float)(r0 * 2 - 1) * noise;
            scores[1] += (float)(r1 * 2 - 1) * noise;
            scores[2] += (float)(r2 * 2 - 1) * noise;
            scores[3] += (float)(r3 * 2 - 1) * noise;
            int best = 0;
            for (int i = 1; i < 4; i++)
            {
                if (scores[i] > scores[best])
                {
                    best = i;
                }
            }
            return (MergeChoice)(best + 1);
        }

        /// <summary>
        /// BMS <c>GetBestDefenseMnvr</c>: he is close behind and closing fast → overshoot bait or barrel roll (<paramref name="coin"/>);
        /// energy and T/W advantage → break vertical; above 0.65 × corner → break; otherwise accelerate, or split-S if the altitude allows.
        /// </summary>
        public static DefenceMove BestDefence(in BfmSituation s, double coin)
        {
            bool behind = s.Ata >= 131f;
            if (behind && s.Range <= Math.Max(280f, 0.2f * s.TurnRadius) && s.Closure > 36f)
            {
                return coin < 0.5 ? DefenceMove.Overshoot : DefenceMove.BarrelRoll;
            }
            if (s.ThrustToWeight > 0.65f && s.OwnSpeed > 0.8f * s.Corner && s.OwnSpeed - s.HisSpeed > 41f && s.OwnPitch < 45f)
            {
                return DefenceMove.BreakVertical;
            }
            if (s.OwnSpeed > 0.65f * s.Corner)
            {
                return DefenceMove.Break;
            }
            return s.RadarAlt > 2f * s.TurnRadius + 500f ? DefenceMove.SplitS : DefenceMove.Accel;
        }

        /// <summary>BMS error table: a random defensive manoeuvre from a roll in [0, 1).</summary>
        public static DefenceMove RandomDefence(double roll, bool splitSAllowed)
        {
            if (roll < 0.2)
            {
                return DefenceMove.Overshoot;
            }
            if (roll < 0.4)
            {
                return DefenceMove.BarrelRoll;
            }
            if (roll < 0.6)
            {
                return DefenceMove.BreakVertical;
            }
            if (roll < 0.8)
            {
                return DefenceMove.Break;
            }
            return splitSAllowed ? DefenceMove.SplitS : DefenceMove.Accel;
        }

        /// <summary>
        /// "Not immediately threatened" (FreeFalcon §5.2): he is beyond 2 turn radii or more than 60° off pointing at us — unload and extend
        /// to rebuild corner speed, but only when actually low on energy (&lt; 0.85 × corner). A jet already at or above corner speed turns to
        /// fight instead of running away.
        /// </summary>
        public static bool NotImmediatelyThreatened(in BfmSituation s)
        {
            if (s.Corner > 1f && s.OwnSpeed >= 0.85f * s.Corner)
            {
                return false;
            }
            return s.Range > 2.5f * Math.Max(500f, s.TurnRadius) || s.HisAta > 95f;
        }

        /// <summary>Visual retention after losing sight (FreeFalcon 24 + 2 × skill), s.</summary>
        public static float VisualRetention(float skill) => PilotSkill.VisualRetentionSeconds.At(skill);

        /// <summary>Blind pull after losing sight in a turn (BMS 2 + skill), s.</summary>
        public static float BlindPull(float skill) => PilotSkill.BlindPullSeconds.At(skill);

        /// <summary>
        /// IR head-on: throttle cap while his IR missile points at us (FreeFalcon §3: no afterburner, reduced power). Milder than
        /// FreeFalcon's 0.4: lost speed costs more in WVR than the cooler engine gains.
        /// </summary>
        public const float HeadOnIrThrottle = 0.75f;

        /// <summary>The head-on cap is full from this multiple of corner speed and fades out down to corner speed.</summary>
        public const float HeadOnIrFullSpeed = 1.1f;

        /// <summary>
        /// Throttle cap in a head-on approach inside his IR range; 0 = none. Only speed above corner is given up: none at or below corner,
        /// in the merge, in a defensive turn or while recovering speed. Never above <paramref name="milThrottle"/> at full cap (the
        /// afterburner is the hottest part).
        /// </summary>
        public static float HeadOnIrCap(BfmBranch branch, bool merging, float hisAta, float range, float hisIrRange, float speed, float corner,
            float milThrottle)
        {
            if (merging || branch == BfmBranch.Defensive || branch == BfmBranch.Accel || !(hisAta < 30f) || !(range < hisIrRange)
                || corner <= 1f || speed <= corner)
            {
                return 0f;
            }
            float t = Math.Min(1f, (speed / corner - 1f) / (HeadOnIrFullSpeed - 1f));
            return 1f + (Math.Min(HeadOnIrThrottle, milThrottle) - 1f) * t;
        }

        /// <summary>
        /// Offensive pursuit curve selection:
        /// Lag when faster than him or closing hard from medium/close range (prevents overshoot and builds angles);
        /// Lead when he flies across or away and the range does not close (V21: cuts the corner of a two-circle turn); Pure otherwise.
        /// </summary>
        public static PursuitMode SelectPursuit(BfmBranch branch, in BfmSituation s)
        {
            if (branch != BfmBranch.OffensiveClose && branch != BfmBranch.OffensiveMid)
            {
                return PursuitMode.Pure;
            }
            float r = Math.Max(500f, s.TurnRadius);
            // V21: above corner but slower than him there is nothing to overshoot; lag then only follows him round (132822 t 104–120, 306–332).
            bool fast = s.Corner > 1f && s.OwnSpeed > 1.05f * s.Corner && s.OwnSpeed > s.HisSpeed + 15f;
            bool highClosure = s.Closure > 35f && s.Range < 1.6f * r;
            if ((fast || highClosure) && s.HisAta > 60f && s.HisAta < 155f)
            {
                return PursuitMode.Lag;
            }
            if (s.HisAta >= 80f && s.Range < 2f * r && s.Closure < 40f)
            {
                return PursuitMode.Lead;
            }
            return PursuitMode.Pure;
        }

        /// <summary>
        /// Vertical energy egg / Yo-Yo bias (metres added to aim point Y):
        /// High Yo-Yo (+Y) converts excess speed and closure into altitude and tighter horizontal turn radius;
        /// Low Yo-Yo (-Y) trades spare altitude for corner speed when energy-depleted.
        /// V36: up only with more speed than he has (as V21 for lag: speed over corner is normal since V17), down by the room for it.
        /// </summary>
        public static float YoYoOffset(BfmBranch branch, in BfmSituation s)
        {
            if (s.Corner <= 1f)
            {
                return 0f;
            }
            float r = Math.Max(500f, s.TurnRadius);
            if ((branch == BfmBranch.OffensiveClose || branch == BfmBranch.OffensiveMid)
                && s.OwnSpeed > 1.15f * s.Corner && s.OwnSpeed > s.HisSpeed + 15f && s.Closure > 25f)
            {
                return 0.35f * r;
            }
            if ((branch == BfmBranch.OffensiveClose || branch == BfmBranch.Neutral)
                && s.OwnSpeed < 0.75f * s.Corner && RoomToDrop(in s, 0.25f * r) && s.OwnPitch > -15f)
            {
                return -0.25f * r;
            }
            return 0f;
        }
    }
}

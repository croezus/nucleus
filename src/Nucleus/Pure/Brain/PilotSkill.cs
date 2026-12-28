using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// One skill parameter: its value at skill 0 (weak), 1 (normal), 2 (strong) and 4 (elite), piecewise linear between them
    /// (geometric for values spanning orders of magnitude).
    /// </summary>
    public readonly struct SkillCurve
    {
        public readonly float Weak;
        public readonly float Normal;
        public readonly float Strong;
        public readonly float Elite;
        public readonly bool Geometric;

        public SkillCurve(float weak, float normal, float strong, float elite, bool geometric = false)
        {
            Weak = weak;
            Normal = normal;
            Strong = strong;
            Elite = elite;
            Geometric = geometric;
        }

        public SkillCurve(float weak, float normal, float strong, bool geometric = false)
            : this(weak, normal, strong, strong, geometric)
        {
        }

        public float At(float skill) => Geometric
            ? PilotSkill.AtGeo(skill, Weak, Normal, Strong, Elite)
            : PilotSkill.At(skill, Weak, Normal, Strong, Elite);
    }

    /// <summary>
    /// The pilot's skill (0.16.1–0.16.2): 0…4 scale (0 = weak, 1 = the game's default, 2 = strong, 4 = elite; a bot is 3.5 ± 0.25 by default, V1).
    /// Values at 0, 1, 2 preserve the game's <c>Aircraft.skill</c> scale; 2…4 extends sharper perception, reaction, aim, and tactics.
    /// Pure: no Unity types.
    /// </summary>
    public static class PilotSkill
    {
        public const float Min = 0f;
        public const float Normal = 1f;
        public const float Max = 4f;

        public static float Clamp(float skill)
        {
            if (float.IsNaN(skill))
            {
                return Normal;
            }
            return skill < Min ? Min : skill > Max ? Max : skill;
        }

        /// <summary>
        /// The skill a bot flies with. <paramref name="overrideSkill"/> ≥ 0 wins (test knob); a negative <paramref name="baseSkill"/> gives the
        /// game's own skill; otherwise the base, shifted by how far the game's skill is from its default 1 (so the mission's
        /// <c>airSkillMultiplier</c> still makes a side weaker or stronger) and by the pilot's own offset
        /// (<paramref name="roll"/> in [-1, 1] × <paramref name="spread"/>).
        /// </summary>
        public static float Resolve(float overrideSkill, float baseSkill, float spread, float gameSkill, float roll)
        {
            if (overrideSkill >= 0f)
            {
                return Clamp(overrideSkill);
            }
            float game = float.IsNaN(gameSkill) ? Normal : gameSkill;
            if (!(baseSkill >= 0f))
            {
                return Clamp(game);
            }
            float r = roll < -1f ? -1f : roll > 1f ? 1f : roll;
            return Clamp(baseSkill + (game - Normal) + r * Math.Max(0f, spread));
        }

        /// <summary>Piecewise linear through (0, <paramref name="weak"/>), (1, <paramref name="normal"/>), (2, <paramref name="strong"/>), (4, <paramref name="elite"/>).</summary>
        public static float At(float skill, float weak, float normal, float strong, float elite)
        {
            float s = Clamp(skill);
            if (s <= 1f)
            {
                return weak + (normal - weak) * s;
            }
            if (s <= 2f)
            {
                return normal + (strong - normal) * (s - 1f);
            }
            return strong + (elite - strong) * ((s - 2f) * 0.5f);
        }

        public static float At(float skill, float weak, float normal, float strong) => At(skill, weak, normal, strong, strong);

        /// <summary>As <see cref="At"/>, geometric on each segment (all values positive; otherwise linear).</summary>
        public static float AtGeo(float skill, float weak, float normal, float strong, float elite)
        {
            if (weak <= 0f || normal <= 0f || strong <= 0f || elite <= 0f)
            {
                return At(skill, weak, normal, strong, elite);
            }
            float s = Clamp(skill);
            if (s <= 1f)
            {
                return (float)(weak * Math.Pow(normal / weak, s));
            }
            if (s <= 2f)
            {
                return (float)(normal * Math.Pow(strong / normal, s - 1f));
            }
            return (float)(strong * Math.Pow(elite / strong, (s - 2f) * 0.5f));
        }

        public static float AtGeo(float skill, float weak, float normal, float strong) => AtGeo(skill, weak, normal, strong, strong);

        // ---------------------------------------------------------------- perception

        /// <summary>Contact list refresh interval, s (staggered between bots).</summary>
        public static readonly SkillCurve PerceiveSeconds = new SkillCurve(5f, 2f, 1f, 0.3f);

        /// <summary>Target geometry refresh outside a fight, s (every frame in the fight modes).</summary>
        public static readonly SkillCurve GeometrySeconds = new SkillCurve(4.5f, 1.5f, 0.5f, 0.1f);

        /// <summary>Delay to react to a radar missile heard on the RWR, on top of the human floor, s (BMS (3 − skill) × 4 capped).</summary>
        public static readonly SkillCurve RadarNoticeSeconds = new SkillCurve(4.5f, 0f, 0f, 0f);

        /// <summary>Delay after an IR missile is seen, s.</summary>
        public static readonly SkillCurve IrNoticeSeconds = new SkillCurve(1.5f, 0.5f, 0.2f, 0.05f);

        /// <summary>Extra reaction delay for rear-hemisphere MAWS-alerted IR missiles outside <see cref="LookoutHalfAngle"/>, s.</summary>
        public static readonly SkillCurve RearIrPenaltySeconds = new SkillCurve(0.80f, 0.45f, 0.20f, 0.0f);

        /// <summary>Lookout half-angle off the nose in which an IR missile is seen without rear-hemisphere penalty, deg (elite has full 360° awareness).</summary>
        public static readonly SkillCurve LookoutHalfAngle = new SkillCurve(90f, 140f, 160f, 180f);

        /// <summary>Own-eyes check interval, s (0.16.2 <c>Vision</c>; staggered between bots).</summary>
        public static readonly SkillCurve VisionTickSeconds = new SkillCurve(1f, 0.5f, 0.3f, 0.2f);

        /// <summary>Eyesight: multiplier on the size-scaled visual range.</summary>
        public static readonly SkillCurve EyesightFactor = new SkillCurve(0.8f, 1f, 1.1f, 1.2f);

        /// <summary>One full lookout sector scan with no bandit to watch, s (8 sectors).</summary>
        public static readonly SkillCurve ScanCycleSeconds = new SkillCurve(16f, 10f, 8f, 5f);

        /// <summary>Interval between check-six glances while watching a bandit, s.</summary>
        public static readonly SkillCurve CheckSixSeconds = new SkillCurve(14f, 8f, 6f, 4f);

        // ---------------------------------------------------------------- guns

        /// <summary>Aim error sigma per attack, deg (BMS <c>SetupAimingSkillDeviation</c>).</summary>
        public static readonly SkillCurve AimSigmaDeg = new SkillCurve(0.5f, 0.2f, 0.01f, 0.005f, geometric: true);

        /// <summary>Tracking-shot fire range as a fraction of the gun's range (0.22.3: skilled pilots open fire at 850–960 m on steady tracks).</summary>
        public static readonly SkillCurve TrackingFireFraction = new SkillCurve(0.42f, 0.42f, 0.45f, 0.48f);

        /// <summary>V49: longest harassing burst and the mean pause between them, s: a weak pilot sprays more.</summary>
        public static readonly SkillCurve HarassSeconds = new SkillCurve(0.4f, 0.4f, 0.32f, 0.3f);
        public static readonly SkillCurve HarassPause = new SkillCurve(2.2f, 2.4f, 3f, 3.4f);

        /// <summary>V56: does the pilot brake in front of an attacker who comes in too fast, and how late, s.</summary>
        public static readonly SkillCurve TrapChance = new SkillCurve(0.15f, 0.35f, 0.6f, 0.85f);
        public static readonly SkillCurve TrapReaction = new SkillCurve(1.2f, 0.8f, 0.4f, 0.2f);

        /// <summary>V59: does the pilot try the shot over the shoulder when there is a chance.</summary>
        public static readonly SkillCurve FlipChance = new SkillCurve(0f, 0f, 0.25f, 0.5f);

        /// <summary>V54: how far ahead a braking target's speed is read, s: a weak pilot sees it late.</summary>
        public static readonly SkillCurve BrakeAhead = new SkillCurve(0.2f, 0.7f, 1.3f, 1.75f);

        /// <summary>V52: length of the turns of a low guns defence: a weak pilot changes them late.</summary>
        public static readonly SkillCurve EvadeTurnScale = new SkillCurve(2f, 1.5f, 1.1f, 1f);
        /// <summary>V52: and pulls less in them, share of the load.</summary>
        public static readonly SkillCurve EvadeLoad = new SkillCurve(0.65f, 0.8f, 0.95f, 1f);

        /// <summary>V10: a pilot leaves a gunner's line this long before a head-on pass, s (0 = flies on).</summary>
        public static readonly SkillCurve HeadOnBreakSeconds = new SkillCurve(0f, 1.1f, 1.5f, 1.8f);

        /// <summary>Reaction before a guns-defence jink, s (pilot-behaviour W7).</summary>
        public static readonly SkillCurve JinkReactionSeconds = new SkillCurve(1.5f, 0.5f, 0.2f, 0.05f);

        // ---------------------------------------------------------------- defence

        /// <summary>Chance of a random defensive manoeuvre instead of the best one (BMS error table; 0 at elite).</summary>
        public static readonly SkillCurve DefenceErrorChance = new SkillCurve(0.30f, 0.15f, 0.05f, 0f);

        /// <summary>Beam heading error against a radar missile with the notch, ± deg (30 m/s radial ≈ 5.7° at 300 m/s; skill 1 fits inside).</summary>
        public static readonly SkillCurve BeamErrorDeg = new SkillCurve(15f, 3.5f, 1.2f, 0.25f);

        /// <summary>Last-ditch orthogonal snap this long before impact, s (strong breaks late, when the missile can no longer follow).</summary>
        public static readonly SkillCurve LastDitchSeconds = new SkillCurve(1.15f, 0.95f, 0.85f, 0.75f);

        /// <summary>IR flare interval with the missile in the close band (&lt;= 2.8 km), s (legacy scalar reference).</summary>
        public static readonly SkillCurve FlareIntervalClose = new SkillCurve(2.8f, 1.8f, 1.5f, 1.4f);

        /// <summary>Sustained IR flare burst duration for hot airframes inside close / pre-ramp envelope, s (immediately cut on lock-loss).</summary>
        public static readonly SkillCurve FlareBurstHoldHot = new SkillCurve(0.55f, 1.35f, 1.80f, 2.00f);

        /// <summary>Sustained IR flare burst duration for low-IR airframes inside close / pre-ramp envelope, s (immediately cut on lock-loss).</summary>
        public static readonly SkillCurve FlareBurstHoldCold = new SkillCurve(0.30f, 0.55f, 0.70f, 0.80f);

        /// <summary>Pause between sustained IR flare bursts in the close / pre-ramp envelope, s.</summary>
        public static readonly SkillCurve FlareGapClose = new SkillCurve(1.10f, 0.45f, 0.25f, 0.20f);

        /// <summary>Cooldown between pre-emptive flare bursts while an IR-armed enemy keeps its nose on us, s.</summary>
        public static readonly SkillCurve PreemptiveFlareGap = new SkillCurve(3.80f, 2.20f, 1.60f, 1.30f);

        /// <summary>Lowest radar altitude dared while diving into the clutter, m (safe pull-out margin above terrain).</summary>
        public static readonly SkillCurve NotchFloor = new SkillCurve(150f, 90f, 90f, 90f);

        /// <summary>Lowest radar altitude of the missile-defence altitude band, m.</summary>
        public static readonly SkillCurve DefenceBandMin = new SkillCurve(1200f, 525f, 300f, 250f);

        /// <summary>A passed missile is forgotten after this long; the manoeuvre is held until then, s (FreeFalcon 6 − skill).</summary>
        public static readonly SkillCurve ForgetSeconds = new SkillCurve(6f, 3f, 2f, 1f);

        /// <summary>After an own radar-missile launch the missile comes off the rail first, s (+ a random fraction; BMS skill + 1).</summary>
        public static readonly SkillCurve PostLaunchHoldSeconds = new SkillCurve(1f, 4f, 5f, 5f);

        /// <summary>Seconds of "spiked + hot + inside his range" before a shot is assumed (BMS 6 − skill).</summary>
        public static readonly SkillCurve AssumeShotSeconds = new SkillCurve(6f, 3f, 2f, 1.5f);

        // ---------------------------------------------------------------- WVR

        /// <summary>Visual retention after losing sight of the bandit, s (FreeFalcon 24 + 2 × skill).</summary>
        public static readonly SkillCurve VisualRetentionSeconds = new SkillCurve(24f, 30f, 32f, 45f);

        /// <summary>Blind pull after losing sight in a turn, s (BMS 2 + skill).</summary>
        public static readonly SkillCurve BlindPullSeconds = new SkillCurve(2f, 5f, 6f, 8f);

        /// <summary>How far below corner speed the pilot keeps pulling hard, fraction of corner (1 = never eases off).</summary>
        public static readonly SkillCurve CornerDeficit = new SkillCurve(1f, 0.3f, 0f, 0f);

        /// <summary>Noise on the merge utility scores (fraction of the score range).</summary>
        public static readonly SkillCurve MergeNoise = new SkillCurve(0.6f, 0.225f, 0.16f, 0.15f);

        // ---------------------------------------------------------------- launches, BVR and cheats

        /// <summary>Own launch range as a fraction of Rdyn: weak shoots at the edge like vanilla, strong engages reliably in BVR.</summary>
        public static readonly SkillCurve LaunchFraction = new SkillCurve(1f, 0.80f, 0.76f, 0.72f);

        /// <summary>
        /// The same for radar missiles (V4). A strong pilot shoots long: at 20–25 km the Scythe hits nearly as often as at 10 km, and the first
        /// missile in the air makes the enemy defend first.
        /// </summary>
        public static readonly SkillCurve LaunchFractionRadar = new SkillCurve(1f, 0.85f, 0.88f, 0.92f);

        /// <summary>MAR multiplier by skill (BMS <c>CalculateMAR</c>): a weak pilot aborts too late, strong/elite aborts in time.</summary>
        public static readonly SkillCurve MarFactor = new SkillCurve(0.65f, 0.85f, 0.95f, 1.05f);

        /// <summary>Chance of holding an IR shot while the target is actively dumping flares (or switching to ARH).</summary>
        public static readonly SkillCurve FlareHoldChance = new SkillCurve(0f, 0.6f, 0.9f, 1f);

        /// <summary>Minimum estimated hit certainty (Pk) before firing an A-A missile: weak shoots impulsively, strong/elite waits.</summary>
        public static readonly SkillCurve MinShotPk = new SkillCurve(0.14f, 0.30f, 0.40f, 0.48f);

        /// <summary>
        /// <see cref="MinShotPk"/> for an IR missile (tracker #71). The IR estimate is calibrated on 598 recorded shots with a known flare
        /// stock, so this is a real hit chance: of the shots at 0.15 and more 42 % hit, of those below it 7 %.
        /// </summary>
        public static readonly SkillCurve MinShotPkIr = new SkillCurve(0.12f, 0.15f, 0.18f, 0.20f);

        /// <summary>
        /// V4: <see cref="MinShotPk"/> for a radar missile. The estimate does not predict radar hits (below 0.4 → 25 %, 0.4–0.6 → 33 %), so it only
        /// stops hopeless shots and the bar does not grow with skill. V31: 0.12 (was 0.20): 818 AAM-29 shots of 22–24 Dec hit 6 of 19 at 0.1–0.2, 30 % at
        /// 0.2–0.6 and 24 % above.
        /// </summary>
        public static readonly SkillCurve MinShotPkArh = new SkillCurve(0.12f, 0.12f, 0.12f, 0.12f);

        /// <summary>V31: <see cref="MinShotPkArh"/> for a long-range radar missile (over 65 km).</summary>
        public static readonly SkillCurve MinShotPkLongArh = new SkillCurve(0.14f, 0.20f, 0.20f, 0.20f);

        /// <summary>Multiplier on fog-of-war countermeasure estimation noise (higher skill = sharper estimate).</summary>
        public static readonly SkillCurve PkFogNoiseScale = new SkillCurve(1.4f, 1.0f, 0.7f, 0.45f);

        /// <summary>Max BVR profile sophistication tier (0 Wall, 1 Skate, 2 Offset, 3 CrankNotch) scaled by skill.</summary>
        public static readonly SkillCurve BvrMaxTier = new SkillCurve(0f, 2f, 3f, 3f);

        /// <summary>Max two-ship BVR profile tier (0 Wall, 1 Skate, 2 Offset, 3 Pincer, 4 Grinder) scaled by lead skill.</summary>
        public static readonly SkillCurve PairMaxTier = new SkillCurve(0f, 3f, 4f, 4f);

        /// <summary>GL1: blood pressure at which the pilot has eased the pull; he is out below 0.2, the screen darkens below 0.6.</summary>
        public static readonly SkillCurve GlocEaseLevel = new SkillCurve(0f, 0.15f, 0.35f, 0.55f);

        /// <summary><c>Assist.SpoofDelete</c>: seconds of opening range before a decoyed missile is deleted (F4 base − skill, floored).</summary>
        public static readonly SkillCurve SpoofSeconds = new SkillCurve(6f, 3f, 2f, 1f);
    }
}

using BepInEx.Configuration;
using Nucleus.Pure.Tactics;

namespace Nucleus.Core
{
    /// <summary>
    /// Config of the phase 2 helpers the brain uses (0.16.0: the vanilla-pilot tuning itself is shelved): skill override, missile reaction
    /// delays and defence tuning, pre-emptive flares, BDA hold, the MissileAlert fix. All apply live.
    /// </summary>
    internal static class TacticsConfig
    {
        public static ConfigEntry<bool> Enabled;

        // Skill
        public static ConfigEntry<float> SkillOverride;
        public static ConfigEntry<float> SkillBase;
        public static ConfigEntry<float> SkillSpread;

        // Painters (RWR memory)
        public static ConfigEntry<float> PaintMemory;


        // Missile defence
        public static ConfigEntry<bool> MissileDefence;
        public static ConfigEntry<float> ReactionFloor;
        public static ConfigEntry<float> ReactionJitter;
        public static ConfigEntry<float> AlwaysNoticeRange;
        public static ConfigEntry<bool> AllowDrag;
        public static ConfigEntry<float> DragMargin;
        public static ConfigEntry<float> DragMaxSpeedRatio;
        public static ConfigEntry<float> TurnGFraction;
        public static ConfigEntry<float> EvadePointDistance;
        public static ConfigEntry<bool> DiveUnderLookDown;
        public static ConfigEntry<float> LookDownMargin;
        public static ConfigEntry<bool> LastDitch;
        public static ConfigEntry<float> LastDitchPoint;
        public static ConfigEntry<bool> Ecm;
        public static ConfigEntry<float> FlareIntervalScale;

        // Pre-emptive flares
        public static ConfigEntry<bool> PreemptiveFlares;
        public static ConfigEntry<float> PreemptiveRange;
        public static ConfigEntry<float> PreemptiveNoseAngle;
        public static ConfigEntry<float> PreemptiveMinFlares;

        // Skill errors
        public static ConfigEntry<bool> DefenceErrors;
        public static ConfigEntry<float> DefenceErrorScale;


        // BDA hold
        public static ConfigEntry<bool> Bda;
        public static ConfigEntry<float> BdaHoldSeconds;
        public static ConfigEntry<float> BdaHitRadius;
        public static ConfigEntry<float> BdaDetachedLimit;
        public static ConfigEntry<float> BdaBrokenGrace;
        public static ConfigEntry<float> BdaWreckLimit;

        // Fixes
        public static ConfigEntry<bool> FixMissileAlert;

        public static void Bind(ConfigFile cfg)
        {
            Enabled = cfg.Bind("Tactics", "Enabled", true,
                "Master switch of the phase 2 helpers (pre-emptive flares, BDA hold, MissileAlert fix). The brain's missile defence reads the "
                + "tuning below either way.");

            const string skill = "Tactics.Skill";
            SkillOverride = cfg.Bind(skill, "Override", -1f,
                new ConfigDescription("Global bot skill slider (0..4; 0 = weak, 1 = normal, 2 = strong/ace, 3-4 = elite). Independent of game/mission skill and applies LIVE to all active bots. "
                    + "Negative = off (Base and Spread decide).", new AcceptableValueRange<float>(-1f, 4f)));
            SkillBase = cfg.Bind(skill, "Base", 3.5f,
                new ConfigDescription("Default 3.5: every bot is an ace. Negative = off: a bot has the skill the game gives it (Aircraft.skill: the faction's air skill or the mission editor; 1 = normal). "
                    + "0..4 = skill of a bot whose game skill is 1, for example 1 for normal pilots: bot skill = Base + (Aircraft.skill - 1) + the pilot's own offset, clamped to 0..4.",
                    new AcceptableValueRange<float>(-1f, 4f)));
            SkillSpread = cfg.Bind(skill, "Spread", 0.25f,
                new ConfigDescription("Largest random difference of one pilot from Base, rolled once per bot at spawn (0 = every bot the same). Not used while Base is negative.",
                    new AcceptableValueRange<float>(0f, 1f)));

            const string target = "Tactics.TargetChoice";
            PaintMemory = cfg.Bind(target, "PaintMemorySeconds", 6f,
                new ConfigDescription("A radar that painted us counts as painting for this long (aircraft radars scan every 4 s).", new AcceptableValueRange<float>(1f, 60f)));

            const string defence = "Tactics.MissileDefence";
            MissileDefence = cfg.Bind(defence, "Enabled", true,
                "Reaction delay to a missile by seeker type and skill (radar: heard on the RWR; IR: only when seen), replacing the vanilla 1–4 s.");
            ReactionFloor = cfg.Bind(defence, "ReactionFloorSeconds", 0.4f, "Human minimum added to every reaction delay.");
            ReactionJitter = cfg.Bind(defence, "ReactionJitter", 0.25f,
                new ConfigDescription("Random ± fraction applied to each delay.", new AcceptableValueRange<float>(0f, 0.9f)));
            AlwaysNoticeRange = cfg.Bind(defence, "AlwaysNoticeMeters", 800f, "An IR missile this close is noticed wherever it is.");

            AllowDrag = cfg.Bind(defence, "AllowDrag", true,
                "Against a radar missile the default is beam + dive + jammer (vanilla: beam). Drag only against an unpowered, slow missile "
                + "with time to turn away; off = always beam.");
            DragMargin = cfg.Bind(defence, "DragMarginSeconds", 4f,
                "Drag only if the time to impact exceeds the time to turn the tail to the missile by this much.");
            DragMaxSpeedRatio = cfg.Bind(defence, "DragMaxSpeedRatio", 1.6f,
                "Drag only if missile speed / own speed is below this.");
            TurnGFraction = cfg.Bind(defence, "TurnGFraction", 0.8f,
                new ConfigDescription("Fraction of the aircraft G limit assumed for turn-time estimates.", new AcceptableValueRange<float>(0.2f, 1f)));
            EvadePointDistance = cfg.Bind(defence, "EvadePointMeters", 10000f, "Distance of the beam / drag point from the aircraft, m.");

            DiveUnderLookDown = cfg.Bind(defence, "DiveUnderLookDown", true,
                "Dive to the pilot's floor only when the missile is above us (its clutter grows as height difference / radar altitude) or "
                + "comes from the ground; against a missile below keep the altitude. Off = vanilla 10 m always.");
            LookDownMargin = cfg.Bind(defence, "LookDownMarginMeters", 200f, "The missile looks down when it is this much higher than us, m.");

            LastDitch = cfg.Bind(defence, "LastDitch", false,
                "Opt-in terminal orthogonal snap for agile fighters against still-tracking IR or high-alt (> 600 m) radar missiles "
                + "(disabled by default so bots commit fully to radar notches, clutter dives, and terrain masking).");
            LastDitchPoint = cfg.Bind(defence, "LastDitchPointMeters", 400f, "Distance of the break point off the flight path, m (closer = harder pull).");

            Ecm = cfg.Bind(defence, "Ecm", true,
                "Use the radar jammer (the countermeasure station for ARH / SARH) inside a skill time window before impact, in any manoeuvre "
                + "(vanilla: only within 8 s and only while already on the beam).");

            FlareIntervalScale = cfg.Bind(defence, "FlareIntervalScale", 1f,
                new ConfigDescription("Multiplier on the BMS flare intervals.", new AcceptableValueRange<float>(0.1f, 10f)));

            const string pre = "Tactics.PreemptiveFlares";
            PreemptiveFlares = cfg.Bind(pre, "Enabled", true,
                "Pop flares when a seen IR-armed enemy aircraft is close and points its nose at us (vanilla: only against air defence).");
            PreemptiveRange = cfg.Bind(pre, "RangeMeters", 2400f, "Distance to the IR-armed enemy, m (0.17.1: tightened from 3700 m).");
            PreemptiveNoseAngle = cfg.Bind(pre, "NoseAngle", 30f, "The enemy's nose within this many degrees of us (0.17.1: tightened from 45 deg).");
            PreemptiveMinFlares = cfg.Bind(pre, "MinFlareFraction", 0.3f, "Keep this fraction of flares for real missiles.");

            const string errors = "Tactics.SkillErrors";
            DefenceErrors = cfg.Bind(errors, "DefenceErrors", true,
                "With probability 30 / 15 / 5 % (skill 0 / 1 / 2) the bot takes a random wrong defensive manoeuvre.");
            DefenceErrorScale = cfg.Bind(errors, "DefenceErrorScale", 1f,
                new ConfigDescription("Multiplier on the error chance.", new AcceptableValueRange<float>(0f, 3f)));

            const string bda = "Tactics.Bda";
            Bda = cfg.Bind(bda, "Enabled", true,
                "Battle-damage assessment: after our own missile detonates next to a target, do not shoot it again for a while (vanilla re-fires at "
                + "once: the target's missile count drops on detonation), and do not shoot an aircraft whose pilot has ejected or that is falling "
                + "apart (it stays a valid target until the ejection ends). Applies to vanilla bots and the brain.");
            BdaHoldSeconds = cfg.Bind(bda, "HoldSeconds", 8f,
                new ConfigDescription("Look time after a hit, s: the vanilla AI decides to eject every 5 s and the ejection takes up to ~3 s.",
                    new AcceptableValueRange<float>(0f, 60f)));
            BdaHitRadius = cfg.Bind(bda, "HitRadiusMeters", 40f,
                "An own missile that ended this close to its target counts as a hit (traces: hits detonate within 1-15 m).");
            BdaDetachedLimit = cfg.Bind(bda, "DetachedPartsLimit", 0.12f,
                new ConfigDescription("An aircraft with more than this fraction of parts detached is out for BrokenGraceSeconds (the vanilla AI's own ejection rule). 0 = only ejection.",
                    new AcceptableValueRange<float>(0f, 1f)));
            BdaBrokenGrace = cfg.Bind(bda, "BrokenGraceSeconds", 6f,
                new ConfigDescription("An aircraft over DetachedPartsLimit that still flies after this time is a target again, s (an AI pilot ejects within 5 s, a player may fly on).",
                    new AcceptableValueRange<float>(0f, 120f)));
            BdaWreckLimit = cfg.Bind(bda, "WreckPartsLimit", 0.5f,
                new ConfigDescription("An aircraft with more than this fraction of parts detached is out for good. 1 = never.",
                    new AcceptableValueRange<float>(0f, 1f)));

            FixMissileAlert = cfg.Bind("Tactics.Fixes", "MissileAlertResubscribe", true,
                "Vanilla bug: the missile-warning handler is subscribed in the constructor but removed in LeaveState, so after landing and "
                + "taking off again a bot reacts to missiles with no delay. Re-subscribe it on entering the combat state.");
        }

        public static bool On(ConfigEntry<bool> feature) => Enabled != null && Enabled.Value && feature.Value;

        public static DefenceTuning DefenceTuning => new DefenceTuning
        {
            DragMarginSeconds = DragMargin.Value,
            DragMaxSpeedRatio = DragMaxSpeedRatio.Value,
            LookDownMargin = LookDownMargin.Value,
        };
    }
}

using System;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Brain
{
    /// <summary>Solo BVR profiles (pilot-behaviour §5, the solo branch of the BMS profiles).</summary>
    public enum BvrProfileKind : byte
    {
        None,
        /// <summary><c>level1a</c>: pure pursuit, shoot, keep the nose on (weak pilot, interceptor vs non-fighter).</summary>
        Wall,
        /// <summary><c>PSkateIndividual</c> / <c>level2a</c>: shoot → support → pump → recommit.</summary>
        Skate,
        /// <summary><c>SingleSideOffset</c>: offset to one side of his azimuth, then commit.</summary>
        Offset,
        /// <summary><c>level3c</c>-like: commit on lead pursuit, notch when spiked and hot outside DOR with nothing of ours in flight,
        /// pump inside MAR (the crank itself is flown only during missile support).</summary>
        CrankNotch,
        /// <summary><c>PDefensive</c>: strike / transport: pursue 15 s, then pump from an armed bandit that is hot inside DOR.</summary>
        Defensive,
    }

    /// <summary>Steps of the BVR profile machine.</summary>
    public enum BvrStep : byte
    {
        Commit,
        Offset,
        /// <summary>Set only by pair orders (<c>PairMachine</c>); the solo profiles never enter it.</summary>
        Crank,
        Support,
        Notch,
        Pump,
        Press,
    }

    public static class BvrNames
    {
        private static readonly string[] Profiles = { "none", "wall", "skate", "offset", "crank_notch", "defensive" };
        private static readonly string[] Steps = { "commit", "offset", "crank", "support", "notch", "pump", "press" };

        public static string Profile(BvrProfileKind p) => (int)p < Profiles.Length ? Profiles[(int)p] : "?";

        public static string Step(BvrStep s) => (int)s < Steps.Length ? Steps[(int)s] : "?";
    }

    /// <summary>What the profile choice looks at (FreeFalcon <c>ChoiceProfile</c> inputs, NO units, 0.17.0 on PilotSkill).</summary>
    public struct ProfileInputs
    {
        public float Skill;
        public float OwnBestRange;
        public float HisBestRange;
        /// <summary>Known enemy aircraft within DOR minus friendly aircraft near us.</summary>
        public bool Outnumbered;
        public float HisAltitudeAdvantage;
        public float HisSpeedAdvantage;
        /// <summary>He is behind our 3/9 line.</summary>
        public bool HeIsBehindUs;
        public bool TargetOutsideOwnRange;
        /// <summary>We are behind his 3/9 line (FreeFalcon: score reset to 5).</summary>
        public bool WeAreBehindHim;
        /// <summary>We are not a dedicated fighter (striker / bomber / utility).</summary>
        public bool OwnNonFighter;
        /// <summary>Role forbids an aggressive intercept (<see cref="BvrProfile.DefensiveRole"/>).</summary>
        public bool DefensiveRole;
        /// <summary>Sent to fight aircraft (<see cref="BvrProfile.AirTask"/>): a high score makes him careful, it does not turn him away.</summary>
        public bool AirTask;
        /// <summary>The target is a non-fighter (interceptor vs bomber / striker).</summary>
        public bool TargetNonFighter;
        /// <summary>Live remaining A-A missiles (0 = unspecified/legacy; 1–4 shifts profile more defensive).</summary>
        public int OwnAaMissiles;
        /// <summary>Optional additive defensive score from <c>EconomyRiskPolicy</c> for cash-paid hulls or harsh mission economies.</summary>
        public int EconomyDefensiveBonus;
    }

    /// <summary>BVR profile choice, crank geometry, altitude policy and step rules (0.17.0 on PilotSkill 0…4).</summary>
    public static class BvrProfile
    {
        /// <summary>10 nm: an own best missile shorter than this counts as short-ranged (FreeFalcon +20).</summary>
        public const float ShortMissile = 18500f;

        /// <summary>Additive score (FreeFalcon <c>ChoiceProfile</c>): higher = more defensive.</summary>
        public static int Score(in ProfileInputs p)
        {
            if (p.WeAreBehindHim)
            {
                return 5;
            }
            int s = 0;
            if (p.OwnBestRange < ShortMissile)
            {
                s += 20;
            }
            if (p.OwnNonFighter && p.TargetOutsideOwnRange)
            {
                s += 60;
            }
            if (p.Outnumbered)
            {
                s += 30;
            }
            if (p.HisAltitudeAdvantage > 300f)
            {
                s += 5;
            }
            if (p.HisSpeedAdvantage > 25f)
            {
                s += 5;
            }
            if (p.HeIsBehindUs)
            {
                s += 20;
            }
            if (p.TargetOutsideOwnRange)
            {
                s += 10;
            }
            if (p.OwnAaMissiles > 0)
            {
                s += AmmoRiskPolicy.BvrDefensiveScoreBonus(p.OwnAaMissiles);
            }
            if (p.EconomyDefensiveBonus > 0)
            {
                s += p.EconomyDefensiveBonus;
            }
            return s;
        }

        /// <summary>His best missile outranges ours by more than 20 % (BMS outranged branch).</summary>
        public static bool Outranged(float ownBest, float hisBest) => hisBest > 0f && hisBest > ownBest * 1.2f;

        /// <summary>
        /// Profile from the score with the BMS refinements on <see cref="PilotSkill"/> (0…4):
        /// a defensive role always flies <c>Defensive</c>, a high score too (<see cref="ScoreDefends"/>; an air task flies <c>CrankNotch</c> then,
        /// from skill 0.7); against a non-fighter the interceptor flies <c>Wall</c>;
        /// outranged pilots of skill ≥ 0.7 crank and notch instead of trading shots; otherwise the score picks a monotonic tier
        /// (≥ 30 → 3 CrankNotch, 20–29 → 2 Offset, 10–19 → 1 Skate, &lt; 10 → 0 Wall), capped by a skill roll
        /// (<c>PilotSkill.BvrMaxTier</c>); Skate without a range advantage becomes Wall.
        /// </summary>
        public static BvrProfileKind Choose(in ProfileInputs p, int score, double roll)
        {
            if (p.DefensiveRole || ScoreDefends(score, p.AirTask, p.OwnNonFighter))
            {
                return BvrProfileKind.Defensive;
            }
            if (p.TargetNonFighter)
            {
                return BvrProfileKind.Wall;
            }
            float sk = PilotSkill.Clamp(p.Skill);
            if (score >= DefensiveScore)
            {
                return sk >= 0.7f ? BvrProfileKind.CrankNotch : BvrProfileKind.Defensive;
            }
            if (Outranged(p.OwnBestRange, p.HisBestRange))
            {
                return sk >= 0.7f ? BvrProfileKind.CrankNotch : BvrProfileKind.Wall;
            }
            int maxTier = (int)Math.Floor(PilotSkill.BvrMaxTier.At(sk) + 0.001f);
            double r = roll < 0.0 ? 0.0 : roll >= 1.0 ? 0.999999 : roll;
            int cap = (int)Math.Floor(r * (maxTier + 1));
            int tier = score >= 30 ? 3 : score >= 20 ? 2 : score >= 10 ? 1 : 0;
            int pick = Math.Min(tier, cap);
            if (pick == 1 && !Outranged(p.HisBestRange, p.OwnBestRange))
            {
                // Skate (shoot, pump, recommit) keeps us outside his reach only with the longer missile. With equal missiles the pump hands
                // the bandit, who keeps pressing, the next and closer shot (0.4.5 Skill1v1).
                pick = 0;
            }
            switch (pick)
            {
                case 0:
                    return BvrProfileKind.Wall;
                case 1:
                    return BvrProfileKind.Skate;
                case 2:
                    return BvrProfileKind.Offset;
                default:
                    return BvrProfileKind.CrankNotch;
            }
        }

        /// <summary>After support ends, inside MAR with his nose on us: normal+ and reasonably brave pilots press into the merge instead of showing their tail.</summary>
        public static bool PressInsideMar(float skill, float bravery) => PilotSkill.Clamp(skill) >= 0.8f && bravery >= 0.35f;

        /// <summary>The defensive profile turns cold only from an armed bandit inside the decision range (tracker #37: it pumped at 100 km).</summary>
        /// <remarks>V16: not while an own radar missile still needs the radar, unless he is inside <paramref name="mar"/>: an FS-20 turned away
        /// 3 s after its shot at 16 km and threw the missile away (ticket #80).</remarks>
        public static bool DefensivePump(float range, float dor, float hisBestRange, bool supporting = false, float mar = 0f) =>
            hisBestRange > 0f && range <= dor && (!supporting || range < mar);

        /// <summary>
        /// V32: who flies the defensive profile because of the job. Bombs alone do not decide: an air task fights, and so does a carrier of radar
        /// missiles that is not outranged. A strike aircraft with short missiles only stays defensive.
        /// </summary>
        public static bool DefensiveRole(bool groundStores, MissionType task, bool radarMissile, bool outranged) =>
            groundStores && !AirTask(task) && (!radarMissile || outranged);

        /// <summary>Sent to fight aircraft.</summary>
        public static bool AirTask(MissionType task) =>
            task == MissionType.Cap || task == MissionType.Intercept || task == MissionType.Escort;

        /// <summary>From this score on the situation is bad enough for the defensive profile.</summary>
        public const int DefensiveScore = 60;

        /// <summary>
        /// V32, tracker #118: a high score means the defensive profile, except for an aircraft sent to fight aircraft. One without radar missiles
        /// that cannot turn either (<paramref name="ownNonFighter"/>) still flies it.
        /// </summary>
        public static bool ScoreDefends(int score, bool airTask, bool ownNonFighter) =>
            score >= DefensiveScore && (!airTask || ownNonFighter);

        /// <summary>
        /// V32: too close to turn cold: before the turn ends (<see cref="TurnColdSeconds"/>) he is at the merge or his short missile reaches our tail.
        /// </summary>
        public static bool TooCloseToTurn(float range, float closure, float wvrEntry, float hisIrRange) =>
            closure > 0f && range < Math.Max(wvrEntry * 1.35f, hisIrRange) + closure * TurnColdSeconds;

        /// <summary>Time of a turn from nose-on to tail-on (s).</summary>
        public const float TurnColdSeconds = 6f;

        /// <summary>
        /// Skate turns cold after its shot only where his missile could reach us: his dynamic range (0 = unarmed), at least the decision range.
        /// </summary>
        public static bool SkatePump(float range, float dor, float hisRdyn) => hisRdyn > 0f && range <= Math.Max(dor, hisRdyn);

        /// <summary>Missile support: weak pilots (&lt; 0.5) keep the nose on the target, normal+ crank to the gimbal limit.</summary>
        public static bool CrankDuringSupport(float skill) => PilotSkill.Clamp(skill) >= 0.5f;

        /// <summary>Crank angle: the radar gimbal minus a margin, 20–60°.</summary>
        public static float CrankAngle(float radarConeDeg, float margin)
        {
            float a = (radarConeDeg > 0f ? radarConeDeg : 30f) - margin;
            return Math.Max(20f, Math.Min(60f, a));
        }

        /// <summary>Single-side offset distance: 0.1 × own best missile range, at least 3 km (BMS 4 nm).</summary>
        public static float OffsetDistance(float ownBestRange) => Math.Max(3000f, 0.1f * ownBestRange);

        /// <summary>
        /// Desired BVR world altitude (m, 0.17.3 / 0.22.6):
        /// - Default Nuclear Option doctrine (<paramref name="lowAltDoctrine"/> = true): stay low in terrain clutter
        ///   (speed/G-scaled via <paramref name="lowAltAgl"/>, targeting &lt; 90 m AGL for agile jets),
        ///   leaving it only when terrain blocks a shot (<see cref="ShotClimb"/>).
        /// - Optional high-altitude doctrine (<paramref name="lowAltDoctrine"/> = false): climb to 5.5–8.5 km when matched/advantaged with ARH.
        /// </summary>
        public static float TargetAltitude(
            float ownY, float ownRadarAlt, float minAlt, float targetY,
            bool outranged, bool hasRadarMissile, bool highEnergyTactics,
            bool lowAltDoctrine = true, float lowAltAgl = 0f)
        {
            float groundY = ownY - ownRadarAlt;
            float safeFloor = groundY + (lowAltAgl > 0f ? Math.Max(minAlt, LowAltPolicy.AbsoluteFloorMeters) : Math.Max(minAlt, 220f));
            if (lowAltDoctrine)
            {
                float baseAgl;
                if (lowAltAgl > 0f)
                {
                    baseAgl = lowAltAgl;
                }
                else
                {
                    baseAgl = (outranged || !hasRadarMissile)
                        ? Math.Max(minAlt + 120f, 220f)
                        : Math.Max(minAlt + 220f, 380f);
                }
                return Math.Max(safeFloor, groundY + baseAgl);
            }
            if (!highEnergyTactics)
            {
                return Math.Max(safeFloor, Math.Max(ownY - 1000f, Math.Min(ownY + 1000f, targetY)));
            }
            if (outranged || !hasRadarMissile)
            {
                float lowCap = groundY + Math.Max(minAlt + 200f, 900f);
                return Math.Max(safeFloor, Math.Min(ownY, lowCap));
            }
            float desired = Math.Max(5500f, Math.Min(8500f, targetY + 1500f));
            float stepped = Math.Max(ownY - 1000f, Math.Min(ownY + 1800f, desired));
            return Math.Max(safeFloor, stepped);
        }
    }

    /// <summary>What decides one launch (3b.3 "Launch", 0.17.0 WVR/BVR).</summary>
    public struct LaunchCheck
    {
        public float Range;
        public float Rlaunch;
        public float MinRange;
        public float OffBoresight;
        public float BoresightLimit;
        public int InFlightAtTarget;
        public int MaxPerTarget;
        public bool StationReady;
        public bool TrackOk;
        public float Now;
        public float NextShotAt;

        /// <summary>BDA hold: our missile just hit the target, or its pilot is out (phase 2 BDA guard).</summary>
        public bool BdaHold;

        /// <summary>Phase 6: the slot is the pair's cover and holds its fire (not threatened, the shooter can shoot).</summary>
        public bool HoldFire;

        /// <summary>0.17.0: target is actively dumping flares and the selected weapon is IR (skilled pilot holds fire).</summary>
        public bool FlareHold;

        /// <summary>0.17.0: poor launch geometry (e.g. high off-boresight inside tight min-range margin where the missile cannot pull).</summary>
        public bool BadGeometry;

        /// <summary>0.17.1: terrain / hill blocks the launch path or direct IR line of sight.</summary>
        public bool TerrainBlocked;

        /// <summary>0.18.0: a friendly aircraft is in the missile line of fire or too close to an IR target.</summary>
        public bool FriendlyBlocked;

        /// <summary>Estimated hit certainty (Pk) is below the pilot's minimum launch threshold.</summary>
        public bool LowPk;
    }

    public static class LaunchRules
    {
        public const string Ok = "ok";
        /// <summary>Only missiles kept for another target would reach.</summary>
        public const string Reserved = "reserved";
        public const string TooFar = "range";
        public const string TooClose = "min_range";
        public const string OffNose = "boresight";
        public const string Saturated = "in_flight";
        public const string NotReady = "station";
        public const string NoTrack = "track";
        public const string Wait = "shoot_look";
        public const string Bda = "bda";
        public const string Cover = "cover";
        public const string Flares = "flares";
        public const string Geometry = "geometry";
        public const string Terrain = "terrain";
        public const string Friendly = "friendly";
        public const string LowPk = "low_pk";
        /// <summary>CE1: the launch doctrine of CNO-EVIL refuses the shot (poor track, no illumination).</summary>
        public const string CnoTrack = "cno_track";

        /// <summary>While another rule forbids the shot anyway, the line of fire is looked at this often (it is what the bot climbs over a ridge by).</summary>
        public const float PathRefreshSeconds = 1f;

        /// <summary>
        /// The line of fire (<see cref="LaunchCheck.TerrainBlocked"/>, <see cref="LaunchCheck.FriendlyBlocked"/>) costs rays and a pass over all
        /// aircraft. <paramref name="why"/> = the verdict of the other rules: a rule that comes before the line of fire makes it irrelevant,
        /// a later one lets the last look serve until <paramref name="nextLookAt"/>, and a shot never goes without a fresh one.
        /// </summary>
        public static bool NeedsPath(string why, float now, float nextLookAt)
        {
            if (ReferenceEquals(why, Ok))
            {
                return true;
            }
            return PathCounts(why) && now >= nextLookAt;
        }

        /// <summary>False when <paramref name="why"/> outranks a blocked line of fire.</summary>
        public static bool PathCounts(string why) => !ReferenceEquals(why, NotReady) && !ReferenceEquals(why, NoTrack) && !ReferenceEquals(why, Bda);

        /// <summary>Returns <see cref="Ok"/> or the first reason not to shoot (a cached string).</summary>
        public static string Check(in LaunchCheck c)
        {
            if (!c.StationReady)
            {
                return NotReady;
            }
            if (!c.TrackOk)
            {
                return NoTrack;
            }
            if (c.BdaHold)
            {
                return Bda;
            }
            if (c.FriendlyBlocked)
            {
                return Friendly;
            }
            if (c.TerrainBlocked)
            {
                return Terrain;
            }
            if (c.Range > c.Rlaunch)
            {
                return TooFar;
            }
            if (c.Range < c.MinRange)
            {
                return TooClose;
            }
            if (c.InFlightAtTarget >= c.MaxPerTarget)
            {
                return Saturated;
            }
            if (c.HoldFire)
            {
                return Cover;
            }
            if (c.Now < c.NextShotAt)
            {
                return Wait;
            }
            if (c.OffBoresight > c.BoresightLimit)
            {
                return OffNose;
            }
            if (c.FlareHold)
            {
                return Flares;
            }
            if (c.BadGeometry)
            {
                return Geometry;
            }
            if (c.LowPk)
            {
                return LowPk;
            }
            return Ok;
        }

        /// <summary>Shoot-shoot: the second missile 3 s after the first (BMS).</summary>
        public const float ShootShootGap = 3f;

        /// <summary>Shoot-look in BVR: after the first missile is gone, wait this long before the next (BMS TOF + ~5 s).</summary>
        public const float ShootLookGap = 5f;

        /// <summary>Shoot-look in WVR: shorter re-attack gap once the previous missile misses or is flared off.</summary>
        public const float ShootLookGapWvr = 1.5f;

        /// <summary>A radar shot from beyond this share of the launch range is a long shot (V4): alone, and with a follow-up on the way in.</summary>
        public const float LongShotFraction = 0.6f;

        /// <summary>The follow-up opens once the range has shrunk to this share of the long shot's range.</summary>
        public const float FollowUpFraction = 0.6f;

        public static bool IsLongShot(bool radar, float range, float rlaunch) => radar && rlaunch > 0f && range > LongShotFraction * rlaunch;

        /// <summary>True when a long shot still in the air no longer blocks the next missile (<paramref name="longShotRange"/> 0 = there was none).</summary>
        public static bool FollowUpOpen(float range, float longShotRange) => longShotRange > 0f && range <= FollowUpFraction * longShotRange;

        /// <summary>Below this range a radar missile flies straight at the target.</summary>
        public const float LoftFromRange = 12000f;

        /// <summary><c>ARHSeeker.loftAmount</c> of the two missiles whose arcs were measured: AAM-29 Scythe and AAM-36 Scimitar.</summary>
        public const float ScytheLoft = 0.7f;
        public const float ScimitarLoft = 0.1f;

        /// <summary>
        /// Height of the missile's arc over the straight line to the target, m (tracker #58), from Tacview: the Scythe's median at half way is
        /// 336 m at 18 km, 655 m at 27 km, 914 m at 33 km (2026-12-23), the Scimitar's 100-150 m (2026-12-22). Too high an arc sends
        /// missiles into ridges. Other missiles lie between the two by their loft; below the Scimitar's the arc shrinks to 0.
        /// </summary>
        public static float LoftPeak(float range, float loftAmount)
        {
            if (!(range > LoftFromRange) || !(loftAmount > 0f))
            {
                return 0f;
            }
            float beyond = range - LoftFromRange;
            float scimitar = Math.Max(350f, Math.Min(3200f, beyond * 0.08f)) * (ScimitarLoft / ScytheLoft);
            if (loftAmount <= ScimitarLoft)
            {
                return scimitar * (loftAmount / ScimitarLoft);
            }
            float scythe = Math.Max(200f, Math.Min(3200f, beyond * 0.05f));
            float k = Math.Min(1f, (loftAmount - ScimitarLoft) / (ScytheLoft - ScimitarLoft));
            return scimitar + (scythe - scimitar) * k;
        }

        /// <summary>
        /// Height the path must keep over the ground, m. The Scythe's arc is measured, so it needs less: more only holds good shots
        /// (276 shots of 2026-12-23: 25 m stops as many ground hits as 50 m).
        /// </summary>
        public static float PathClearance(bool radar, float range, float loftAmount)
        {
            if (!radar || !(range > LoftFromRange))
            {
                return 35f;
            }
            return loftAmount >= ScytheLoft ? 25f : 50f;
        }

        public static float ShootLookDelay(bool inWvr) => inWvr ? ShootLookGapWvr : ShootLookGap;
    }
}

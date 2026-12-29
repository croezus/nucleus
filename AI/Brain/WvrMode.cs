using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// WVR / BFM, the 1v1 core (ROADMAP 3b.4): the merge (utility scores + noise), roll-and-pull branches with energy management
    /// (corner-speed discipline by skill, the egg, closure law), defensive moves with the BMS error roll, IR launches, visual retention.
    /// Guns are <see cref="GunsMode"/> (0.4.3).
    /// </summary>
    internal static class WvrMode
    {
        /// <summary>A merge ends this long after the pass (enough to establish a committed 1-circle or 2-circle turn), at most <see cref="MergeMaxSeconds"/> after it started.</summary>
        private const float MergePassSeconds = 3.2f;

        private const float MergeMaxSeconds = 10f;

        /// <summary>A defensive move is held this long before the next choice (enough to complete a committed 180° break turn).</summary>
        private const float DefenceHoldSeconds = 6f;
        /// <summary>V30: the nose goes down for speed when the height allows at least this dive, deg.</summary>
        private const float AccelDiveDeg = 15f;

        private const string ReasonMerge = "merge";
        private const string ReasonVisual = "visual";
        private const string ReasonBlind = "blind";
        private const string ReasonDatalink = "datalink";

        // V6: why WVR does not propose itself (written in brain_mode when the fight ends in vanilla flying).
        private const string DropSupport = "wvr_support";
        private const string DropNoTarget = "wvr_no_target";
        private const string DropGeometry = "wvr_no_geometry";
        private const string DropUnarmed = "wvr_unarmed";
        private const string DropRtb = "wvr_rtb";
        private const string DropBlocked = "wvr_blocked";
        private const string DropOff = "wvr_off";
        private const string DropSelfDefence = "wvr_self_defence";
        private const string DropNotWorth = "wvr_not_worth";
        private const string DropRange = "wvr_range";
        private const string DropNoContact = "wvr_no_contact";

        // ---------------------------------------------------------------- candidates

        /// <summary>The brain flies the current air target in WVR (the guns defence keeps turning while it has not reacted yet).</summary>
        public static bool Handles(BrainContext c) => Eligible(c) && InWvr(c) && (Visual(c) || KnownByDatalink(c));

        /// <summary>V35: may the bot not start a fight with this bandit now (<see cref="Separation.FightBanned"/>)?</summary>
        internal static bool Banned(BrainContext c, uint id)
        {
            WvrState w = c.B.Wvr;
            if (!w.ReEntryBlocked)
            {
                return false;
            }
            int i = c.B.FindContact(id);
            bool threatens = false;
            if (i >= 0)
            {
                ContactView v = c.B.Contacts[i];
                float hisAta = Geometry.HisNoseOnUs(BrainContext.V(v.PosAt(c.Now)), BrainContext.V(v.Fwd), c.Self);
                threatens = v.Fighter && Separation.Threatens(v.Range, hisAta, v.HisIr);
            }
            return Separation.FightBanned(true, w.ReEntryTargetId, id, threatens);
        }

        /// <summary>Bans new fights for <paramref name="seconds"/>, with one bandit or (0) with all.</summary>
        internal static void Ban(BrainContext c, uint target, float seconds)
        {
            WvrState w = c.B.Wvr;
            w.ReEntryBlocked = true;
            w.ReEntryTargetId = target;
            w.ReEntryAt = c.Now + seconds;
        }

        public static int Candidates(BrainContext c)
        {
            PilotBrain pb = c.B;
            if (pb.Wvr.ReEntryBlocked && c.Now >= pb.Wvr.ReEntryAt)
            {
                pb.Wvr.ReEntryBlocked = false; // 0.16.0: moved here from the shelved separation mode
            }
            pb.Wvr.DropReason = "";
            if (!Eligible(c))
            {
                return 0;
            }
            if (!InWvr(c))
            {
                pb.Wvr.DropReason = DropRange;
                return 0;
            }
            PilotBrain b = c.B;
            bool vis = Visual(c);
            bool dl = !vis && KnownByDatalink(c);
            if (!vis && !dl)
            {
                b.Wvr.DropReason = DropNoContact;
                return 0;
            }
            b.Wvr.FightTargetId = b.Target.persistentID.Id;
            CheckSlowTarget(c);
            int mask = BrainModes.Bit(BrainMode.Wvr);
            b.Reasons[(int)BrainMode.Wvr] = b.Geo.Seen ? ReasonVisual : dl ? ReasonDatalink : ReasonBlind;
            CheckMerge(c);
            if (c.Now < b.Wvr.MergeUntil)
            {
                mask |= BrainModes.Bit(BrainMode.Merge);
                b.Reasons[(int)BrainMode.Merge] = ReasonMerge;
            }
            mask |= GunsMode.Candidates(c);
            return mask;
        }

        /// <summary>
        /// V6: the refusal may be a flicker (range edge, a lost contact, the self-defence limits) and the same live bandit is still there,
        /// so the arbiter may hold the fight for a moment. Never for RTB, no weapons or a blocked re-entry.
        /// </summary>
        public static bool HoldFight(BrainContext c)
        {
            PilotBrain b = c.B;
            string r = b.Wvr.DropReason;
            return (ReferenceEquals(r, DropRange) || ReferenceEquals(r, DropNoContact) || ReferenceEquals(r, DropSelfDefence))
                && b.Target != null && !b.Target.disabled && b.Target.persistentID.Id == b.Wvr.FightTargetId && b.Geo.Valid;
        }

        /// <summary>V6: the self-defence refusal ended the fight: no new one for 2 s.</summary>
        public static void OnFightDropped(BrainContext c)
        {
            if (ReferenceEquals(c.B.Wvr.DropReason, DropSelfDefence))
            {
                c.B.SelfDefRejectUntil = c.Now + 2.0f;
            }
        }

        private static bool Refuse(PilotBrain b, string reason)
        {
            b.Wvr.DropReason = reason;
            return false;
        }

        /// <summary>Inside the WVR band (entry / exit with hysteresis, pilot-behaviour §3). Outside it vanilla flies (delegate).</summary>
        public static bool InWvr(BrainContext c)
        {
            PilotBrain b = c.B;
            float his = c.B.Target is Aircraft a ? AirLoadouts.Get(a, c.Now).IrRange : 0f;
            float entry = Ranges.WvrEntry(c.TurnRadius, his);
            return b.Wvr.InWvr.Below(b.Geo.Range, entry, Ranges.WvrExit(entry));
        }

        private static bool Eligible(BrainContext c)
        {
            PilotBrain b = c.B;
            Unit t = b.Target;
            if (AI.Tactics.PilotProfile.Loadout(c.Bot).IsAwacs
                || c.Bot.Scorecard.IsSupportAirframe
                || (c.Bot.Assignment != null && c.Bot.Assignment.Role == Pure.Director.MissionType.Awacs))
            {
                return Refuse(b, DropSupport);
            }
            if (!BrainConfig.OnFeature(BrainConfig.Wvr) || StratobombMode.IsInDive(b))
            {
                return Refuse(b, DropOff);
            }
            if (b.ShouldRtb)
            {
                return Refuse(b, DropRtb);
            }
            if (!(t is Aircraft) || t.disabled || BdaGuard.OutFor(t))
            {
                return Refuse(b, DropNoTarget);
            }
            if (!b.Geo.Valid)
            {
                return Refuse(b, DropGeometry);
            }
            if (!c.Own.Armed)
            {
                return Refuse(b, DropUnarmed);
            }
            if (Banned(c, t.persistentID.Id))
            {
                return Refuse(b, DropBlocked);
            }
            if (!FightWorthGate.Allows(c.Bot, t, b.Geo.Range, c.Now))
            {
                return Refuse(b, DropNotWorth);
            }
            if (c.Bot.Assignment != null && t is Aircraft tgtAc)
            {
                Pure.Director.MissionType role = c.Bot.Assignment.Role;
                if (role == Pure.Director.MissionType.Sead || role == Pure.Director.MissionType.Strike
                    || role == Pure.Director.MissionType.Soj)
                {
                    Pure.Director.Capability cap = Director.CapabilityReader.Of(c.Aircraft);
                    bool hasPrimaryAg = cap.AgStores > 0 || cap.ArmStores > 0 || role == Pure.Director.MissionType.Soj;
                    if (hasPrimaryAg && c.Now < b.SelfDefRejectUntil && b.Geo.Range > 2000f)
                    {
                        b.AgOffMissionSince = float.NaN;
                        return Refuse(b, DropSelfDefence);
                    }
                    bool inA2a = b.Mode == BrainMode.Wvr || b.Mode == BrainMode.Merge || b.Mode == BrainMode.Guns
                        || b.Mode == BrainMode.Bvr || b.Mode == BrainMode.MissileEngage;
                    if (hasPrimaryAg && inA2a)
                    {
                        if (float.IsNaN(b.AgOffMissionSince))
                        {
                            b.AgOffMissionSince = c.Now;
                        }
                    }
                    else
                    {
                        b.AgOffMissionSince = float.NaN;
                    }
                    float offSec = float.IsNaN(b.AgOffMissionSince) ? 0f : Mathf.Max(0f, c.Now - b.AgOffMissionSince);
                    float selfDef = DirectorConfig.SelfDefenceRadius != null ? DirectorConfig.SelfDefenceRadius.Value : 15000f;
                    int ci = b.FindContact(t.persistentID.Id);
                    bool locked = ci >= 0 && (b.Contacts[ci].Spiked || b.Contacts[ci].Locked);
                    float localRisk = c.Bot.HasLastSample ? c.Bot.LastSample.LocalRisk : float.NaN;
                    bool samHot = Risk.SamCover.Hot(c.Bot, c.Hq, t, out _);
                    var sdInp = new SelfDefenceInput
                    {
                        IsAgMission = true,
                        HasPrimaryAg = hasPrimaryAg,
                        HasAaMissile = c.Own.HasAaMissile,
                        Range = b.Geo.Range,
                        SelfDefRadius = selfDef,
                        HisAtaDeg = b.Geo.HisAta,
                        HisSpeedMps = tgtAc.speed,
                        TargetIsHelo = Director.TargetGate.IsHeloOrTiltwing(tgtAc),
                        BanditLockedUs = locked,
                        LocalRisk = localRisk,
                        Alr = Risk.RiskRoutes.AlrOf(c.Bot),
                        TargetInSamCover = samHot,
                        OffMissionSeconds = offSec,
                        Engaged = (b.Mode == BrainMode.Wvr || b.Mode == BrainMode.Merge || b.Mode == BrainMode.Guns)
                            && t.persistentID.Id == b.Wvr.FightTargetId,
                        OnTail = Separation.OnTail(b.Geo.Range, b.Geo.Ata, b.Geo.HisAta),
                    };
                    if (!SelfDefencePolicy.AllowAirEngagement(in sdInp, isWvr: true))
                    {
                        if (offSec >= SelfDefencePolicy.MaxOffMissionSeconds)
                        {
                            b.AgOffMissionSince = float.NaN;
                            Ban(c, 0u, 18f); // back to the strike: no fight with anybody who does not threaten
                            return Refuse(b, DropBlocked);
                        }
                        if (b.Mode != BrainMode.Wvr)
                        {
                            // In WVR the arbiter may hold the fight for a moment: the off-mission clock runs on and the 2 s wait starts at the exit.
                            b.AgOffMissionSince = float.NaN;
                            b.SelfDefRejectUntil = c.Now + 2.0f;
                        }
                        return Refuse(b, DropSelfDefence);
                    }
                }
                else
                {
                    b.AgOffMissionSince = float.NaN;
                }
            }
            else
            {
                b.AgOffMissionSince = float.NaN;
            }
            return true;
        }

        /// <summary>0.17.2: target is in our faction datalink contact list inside WVR even if own eyes have not looked back yet.</summary>
        private static bool KnownByDatalink(BrainContext c)
        {
            PilotBrain b = c.B;
            return b.Target != null && b.FindContact(b.Target.persistentID.Id) >= 0;
        }

        /// <summary>Visual retention (FreeFalcon): after losing sight the pilot keeps fighting the extrapolated bandit for 24 + 2 × skill s.</summary>
        private static bool Visual(BrainContext c)
        {
            PilotBrain b = c.B;
            WvrState w = b.Wvr;
            if (b.Geo.Seen)
            {
                if (w.Retaining)
                {
                    w.Retaining = false;
                    FocusTrace.Visual(c, FocusTrace.VisualReacquired, c.Now - w.LostSightAt);
                }
                w.SightHeld = true;
                w.VisualUntil = c.Now + Bfm.VisualRetention(c.Skill);
                w.BlindUntil = c.Now + Bfm.BlindPull(c.Skill);
                return true;
            }
            if (w.SightHeld)
            {
                w.SightHeld = false;
                w.Retaining = true;
                w.LostSightAt = c.Now;
                FocusTrace.Visual(c, FocusTrace.VisualRetain, w.VisualUntil - c.Now);
            }
            bool retained = c.Now < w.VisualUntil;
            if (!retained && w.Retaining)
            {
                w.Retaining = false;
                FocusTrace.Visual(c, FocusTrace.VisualExpired, c.Now - w.LostSightAt);
            }
            return retained;
        }

        public static void EndGuns(BrainContext c) => GunsMode.End(c);

        // ---------------------------------------------------------------- merge

        /// <summary>Starts a merge on a head-on WVR entry; ends it after the pass.</summary>
        private static void CheckMerge(BrainContext c)
        {
            PilotBrain b = c.B;
            WvrState w = b.Wvr;
            BfmSituation s = Situation(c);
            if (c.Now < w.MergeUntil)
            {
                if (w.MergeDone && s.Ata < 60f)
                {
                    w.MergeUntil = c.Now; // initial merge turn established with nose coming on: hand off to WVR
                    return;
                }
                if ((b.Geo.Closure < 0f || (w.Merge == MergeChoice.Vertical && s.OwnPitch > 55f)) && w.MergeUntil - c.Now > MergePassSeconds)
                {
                    w.MergeDone = true;
                    w.MergeUntil = c.Now + MergePassSeconds; // passed (or vertical apex reached): finish the first move, then the branches take over
                }
                return;
            }
            float mergeEnterRange = Mathf.Clamp(1.8f * Mathf.Max(500f, c.TurnRadius), 1800f, 3200f);
            bool gunsOnHim = b.Mode == BrainMode.Guns && b.Guns.Attacking && b.Guns.AttackTarget == b.Target.persistentID.Id;
            uint id = b.Target.persistentID.Id;
            w.MergeRearmed = Bfm.MergeRearmed(w.MergeRearmed, false, b.Geo.Closure) || id != w.MergeTargetId || c.Now - w.LastMergeAt > 30f;
            if (!w.MergeRearmed || s.Range > mergeEnterRange || !Bfm.IsMerge(in s, HisCorner(b.Target), gunsOnHim))
            {
                return;
            }
            float noise = PilotSkill.MergeNoise.At(c.Skill);
            var rng = Rng.Main;
            double r0 = rng.NextDouble(), r1 = rng.NextDouble(), r2 = rng.NextDouble(), r3 = rng.NextDouble();
            w.Merge = Bfm.Merge(in s, noise, r0, r1, r2, r3, out float[] scores);
            w.MergeUntil = c.Now + MergeMaxSeconds;
            w.MergeDone = false;
            w.MergeRearmed = false;
            w.LastMergeAt = c.Now;
            w.MergeTargetId = id;
            w.MergeSide = Geometry.ShorterSide(c.Self, c.Vel, BrainContext.V(b.Geo.Pos));
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.Merge);
            e.A = BfmNames.Merge(w.Merge);
            e.B = w.MergeSide > 0f ? "right" : "left";
            e.I0 = b.Target.persistentID.Id;
            e.F0 = scores[0];
            e.F1 = scores[1];
            e.F2 = scores[2];
            e.F3 = scores[3];
            e.F4 = s.HisSpeed > 1f ? s.OwnSpeed / s.HisSpeed : 0f;
            TraceLog.Emit(ref e, c.Bot);
        }

        /// <summary>V13: is he hanging in post-stall, and which half of the pass is it (<see cref="Bfm.NextSlow"/>).</summary>
        private static void CheckSlowTarget(BrainContext c)
        {
            PilotBrain b = c.B;
            WvrState w = b.Wvr;
            uint id = b.Target.persistentID.Id;
            SlowPhase phase = w.SlowTargetId == id ? w.Slow : SlowPhase.None;
            bool fighter = b.Target is Aircraft a && !(a.autopilot is AutopilotHelo) && !a.gearDeployed;
            BfmSituation s = Situation(c);
            w.Slow = Bfm.NextSlow(phase, in s, fighter ? HisCorner(b.Target) : 0f,
                BrainConfig.DogfightCore ? Dogfight.SlowEnter : Bfm.SlowEnterShare, BrainConfig.DogfightCore ? Dogfight.SlowExit : Bfm.SlowExitShare);
            if (w.SlowTargetId != id)
            {
                w.Brake = default;
            }
            w.Brake.Step(s.HisSpeed, c.Now);
            w.SlowTargetId = id;
        }

        /// <summary>V13: away from him and up with full power, then back at him from outside his nose with a shot from 1000 to 300 m.</summary>
        private static Maneuver FlySlowTarget(BrainContext c, in BfmSituation s, Vec3 p)
        {
            Maneuver m;
            if (c.B.Wvr.Slow == SlowPhase.Slash)
            {
                bool shot = Bfm.SlowShotNear(in s) && s.Ata > 12f; // V19: bring the nose on with everything
                m = Pursue(c, Geometry.Lead(c.Self, p, BrainContext.V(c.B.Geo.Vel), Mathf.Max(c.Speed, 150f), 6f), shot ? 2f : SustainedEffort);
                m.WantKillPull = shot;
                m.WantHighAoa = shot;
                return m;
            }
            Vec3 velFlat = c.Vel.Flat.Normalized;
            if (velFlat.SqrLength < 0.5f)
            {
                velFlat = c.Fwd.Flat.Normalized;
            }
            Vec3 toHim = (p - c.Self).Flat.Normalized;
            Vec3 dir = (p - c.Self).Flat * -1f;
            if (Vec3.Dot(velFlat, toHim) > -0.3f)
            {
                // Still going his way: pass him on the side the nose is on already, no hard turn beside him.
                Vec3 right = Vec3.Cross(Vec3.Up, toHim).Normalized;
                float side = Vec3.Dot(right, velFlat) >= 0f ? 1f : -1f;
                dir = velFlat + right * (0.7f * side);
            }
            float up = c.Speed > Bfm.ExtendClimbShare(s.OwnSpeed, s.Corner, s.HeightDiff) * c.Corner ? 700f : 0f; // speed first, then height
            m = Pursue(c, c.Self + dir.Normalized * 3000f + Vec3.Up * up, 1f);
            m.Throttle = 1f;
            return m;
        }

        /// <summary>The corner speed of his type at his altitude (TAS), m/s; 0 = not an aircraft.</summary>
        public static float HisCorner(Unit target)
        {
            if (!(target is Aircraft a) || a == null)
            {
                return 0f;
            }
            AircraftParameters p = a.GetAircraftParameters();
            float corner = p != null && p.cornerSpeed > 10f ? p.cornerSpeed : 180f;
            return corner * Mathf.Sqrt(1.225f / Mathf.Clamp(a.airDensity, 0.25f, 1.225f));
        }

        public static Maneuver FlyMerge(BrainContext c)
        {
            PilotBrain b = c.B;
            WvrState w = b.Wvr;
            Vec3 p = BrainContext.V(b.Geo.Pos);
            float r = Mathf.Max(500f, BrainConfig.DogfightCore ? c.TurnRadiusNow : c.TurnRadius);
            Vec3 velFlat = c.Vel.Flat.Normalized;
            if (velFlat.SqrLength < 0.5f)
            {
                velFlat = c.Fwd.Flat.Normalized;
            }
            float side = w.MergeSide >= 0f ? 1f : -1f;
            bool prePass = b.Geo.Closure > 0f && b.Geo.Range > 350f;
            BfmSituation s = Situation(c);
            Maneuver m;
            if (prePass && GunsMode.TryHeadOnBreak(c, out m))
            {
                // V10: out of his gun line, then the turn below after the pass.
            }
            else if (prePass && GunsMode.CanShootHeadOn(c))
            {
                m = GunsMode.Fly(c); // V10: our own burst before the break
            }
            else if (prePass)
            {
                // Pre-pass: keep high corner energy (1.25x corner, full AB) with a slight lateral offset to set up the turn.
                Vec3 right = Vec3.Cross(Vec3.Up, velFlat).Normalized;
                Vec3 setupPt = p + right * (side * 180f);
                m = Pursue(c, setupPt, 1.5f);
                m.SpeedTarget = Bfm.KeepEnergy(Mathf.Min(c.MaxSpeed, 1.25f * c.Corner), in s, c.MaxSpeed, false);
                m.Throttle = 1f;
            }
            else
            {
                // At or immediately after the pass: pull max-G straight into the chosen turn (never fly straight past!).
                // Note: pre-pass offset setupPt = p + right * (side * 180) puts the bandit on our -side (banditSide).
                // Two-circle (nose-to-tail rate fight) turns TOWARD banditSide (behind his tail);
                // One-circle (nose-to-nose radius fight) turns ACROSS (-banditSide = +side) into his nose.
                float banditSide = -side;
                switch (w.Merge)
                {
                    case MergeChoice.OneCircle:
                    {
                        // Nose-to-nose radius fight: turn across the circle with tightest radius and high-AoA authority.
                        Vec3 turnPt = b.Geo.Ata > 75f ? c.Self + Vec3.RotateY(velFlat, -banditSide * 115f) * r : p;
                        m = Pursue(c, turnPt, 2f);
                        m.SpeedTarget = 0.82f * c.Corner;
                        m.WantHighAoa = true;
                        break;
                    }
                    case MergeChoice.Slice:
                    {
                        // Descending rate turn into his tail to build energy and nose authority.
                        Vec3 turnPt = c.Self + Vec3.RotateY(velFlat, banditSide * 115f) * r + Vec3.Up * (-0.35f * r);
                        m = Pursue(c, turnPt, SustainedEffort);
                        m.SpeedTarget = Bfm.KeepEnergy(1.08f * c.Corner, in s, c.MaxSpeed, true);
                        break;
                    }
                    case MergeChoice.Vertical:
                    {
                        // True vertical pitchback at full AB.
                        Vec3 point = c.Self + Vec3.Up * (1.2f * r) - velFlat * (0.4f * r);
                        m = Pursue(c, point, 2f);
                        m.Throttle = 1f;
                        break;
                    }
                    default:
                    {
                        // Two-circle: nose-to-tail sustained rate turn toward his tail at high corner speed with FBW ON for max sustained G.
                        Vec3 turnPt = b.Geo.Ata > 75f ? c.Self + Vec3.RotateY(velFlat, banditSide * 115f) * r : p;
                        m = Pursue(c, turnPt, SustainedEffort);
                        m.SpeedTarget = Bfm.KeepEnergy(1.08f * c.Corner, in s, c.MaxSpeed, true);
                        m.Throttle = 1f;
                        break;
                    }
                }
            }
            Weapons(c, ref m);
            return m;
        }

        // ---------------------------------------------------------------- roll and pull

        public static Maneuver Fly(BrainContext c)
        {
            PilotBrain b = c.B;
            if (b.Target == null || !b.Geo.Valid)
            {
                return Ahead(c); // one frame before the arbiter hands the bot to vanilla
            }
            if (TryFlip(c, out Maneuver flip))
            {
                return flip;
            }
            if (b.Mode == BrainMode.Merge)
            {
                return FlyMerge(c);
            }
            if (b.Mode == BrainMode.Guns)
            {
                return GunsMode.Fly(c);
            }
            WvrState w = b.Wvr;
            BfmSituation s = Situation(c);
            w.CoreFlew = BrainConfig.DogfightCore;
            if (w.CoreFlew)
            {
                return FlyCore(c, in s);
            }
            BfmBranch branch = Bfm.Branch(in s);
            if (w.Slow != SlowPhase.None && branch != BfmBranch.Accel)
            {
                branch = BfmBranch.SlowTarget;
            }
            // V18: too slow and he needs seconds to get his gun on us: get the speed back first.
            w.Regaining = w.Slow == SlowPhase.None && branch != BfmBranch.Defensive && branch != BfmBranch.SlowScissors
                && Bfm.RegainSpeed(w.Regaining, in s);
            if (w.Regaining)
            {
                branch = BfmBranch.Accel;
            }
            w.Pursuit = PursuitMode.Pure;
            if (branch != w.Branch)
            {
                w.Branch = branch;
                if (branch != BfmBranch.Defensive)
                {
                    w.Defence = DefenceMove.None;
                }
            }
            w.MinSpeed = Bfm.MinPullSpeed(c.Skill, c.Corner);
            Vec3 p = BrainContext.V(b.Geo.Pos);
            Vec3 hisFwd = BrainContext.V(b.Geo.Fwd);
            float r = Mathf.Max(500f, c.TurnRadius);
            Maneuver m;
            w.Vertical = 0f;
            switch (branch)
            {
                case BfmBranch.Defensive:
                    m = Defend(c, in s, p);
                    break;
                case BfmBranch.OffensiveFar:
                    m = Pursue(c, Geometry.Lead(c.Self, p, BrainContext.V(b.Geo.Vel), Mathf.Max(c.Speed, 150f), 10f), 1f);
                    break;
                case BfmBranch.OffensiveMid:
                    // Lag pursuit to the control point behind him (FreeFalcon), closure law on the speed.
                    m = Pursue(c, p - hisFwd * Bfm.ControlOffset(r), 1.5f);
                    break;
                case BfmBranch.SlowTarget:
                    m = FlySlowTarget(c, in s, p);
                    break;
                case BfmBranch.SlowScissors:
                    m = Pursue(c, p, 1.8f);
                    m.WantHighAoa = true;
                    m.WantAirbrake = s.Closure > 20f;
                    break;
                case BfmBranch.Accel:
                    // FreeFalcon AccelManeuver (merge.cpp:298): when stalled nose-high with altitude to spare, pull nose down
                    // through the horizon to let gravity restore corner speed; near the ground keep a wings-level 0 G unload.
                    if (GroundAvoid.MaxDiveAngle(c.RadarAlt - c.MinAlt - GroundAvoid.ChaseFloor, c.Speed, c.GLimit) >= AccelDiveDeg && (s.OwnPitch > 15f || c.Vel.Y > 0.1f * c.Speed)) // V18: also while still climbing (140110 t 24–31)
                    {
                        m = Pursue(c, c.Along(c.Vel, 2500f, c.Self.Y - 1200f), 1.2f);
                        m.Throttle = 1f;
                    }
                    else
                    {
                        m = Maneuver.To(c.Along(c.Vel, 3000f, Mathf.Max(c.Self.Y - (s.RadarAlt > 2000f ? 900f : 300f), c.HeightForRadarAlt(c.MinAlt + 300f))), 0f, 0.5f, 0f, false);
                        if (BrainConfig.BfmStick != null && BrainConfig.BfmStick.Value)
                        {
                            m.Steer = SteerMode.BfmStick;
                        }
                        m.Unload = true;
                        m.Throttle = 1f;
                    }
                    break;
                default:
                {
                    // Offensive close / neutral: pursuit-curve selection (Lag / Pure / Lead) + High/Low Yo-Yo energy egg.
                    Vec3 aimPt = p;
                    PursuitMode pursuit = Bfm.SelectPursuit(branch, in s);
                    w.Pursuit = pursuit;
                    if (pursuit == PursuitMode.Lag)
                    {
                        aimPt = p - hisFwd * Bfm.ControlOffset(r);
                    }
                    else if (pursuit == PursuitMode.Lead)
                    {
                        aimPt = Geometry.Lead(c.Self, p, BrainContext.V(b.Geo.Vel), Mathf.Max(c.Speed, 150f), 4f);
                    }
                    if (GunsMode.Repositioning(c))
                    {
                        // V11: the shot did not come: lag and height, then a new attack from outside his turn.
                        aimPt = p - hisFwd * Bfm.ControlOffset(r);
                        aimPt.Y += 0.35f * r;
                    }
                    w.Vertical = Bfm.YoYoOffset(branch, in s) + StalemateOffset(c, w, in s, r);
                    // FreeFalcon WvrRollOutOfPlane / WvrOverBank: break flat Lufbery stalemates with a 3.5 s vertical reposition.
                    aimPt.Y += w.Vertical;
                    // High-AoA / assist-off authority only for genuine nose-snaps, close 1-circle radius fights, and vertical apexes
                    // (keep FBW ON during sustained 2-circle rate fights to hold 8.5-9 G without bleeding to stall speed).
                    bool oneCircle = Bfm.IsOneCircle(in s);
                    bool killPull = !s.LowForPull && c.Speed > 0.62f * c.Corner && s.Range < 1200f && s.Ata > 12f && s.Ata < 55f
                        && (s.Ata < s.HisAta || s.HisAta > 90f);
                    // V9: full pull only for the shot and a close radius fight; the sustained turn eases off below corner speed.
                    m = Pursue(c, aimPt, killPull || (oneCircle && s.Range < 900f) ? 2f : SustainedEffort);
                    // V21: with a pull proportional to the error the nose settles 15–25° behind a turning target (as V2 for guns).
                    m.LeadRate = branch == BfmBranch.OffensiveClose && pursuit != PursuitMode.Lag && !GunsMode.Repositioning(c);
                    m.WantKillPull = killPull;
                    m.WantHighAoa = m.WantKillPull || (oneCircle && s.Range < 900f && s.Ata > 25f) || s.OwnPitch > 55f;
                    if (oneCircle && s.OwnSpeed > s.HisSpeed + 55f && s.OwnSpeed > 0.95f * c.Corner && s.Range < 700f)
                    {
                        m.WantAirbrake = true; // shed excess speed quickly to match a slow 1-circle opponent's turn radius
                    }
                    break;
                }
            }
            bool chase = branch != BfmBranch.Defensive && branch != BfmBranch.SlowTarget && branch != BfmBranch.Accel && Bfm.TailChase(in s);
            // G12 fix (0.17.0): gun is empty, missiles remain, and we are inside missile minRange -> pull lag/high-yo-yo to open range for a missile shot.
            bool dryGunTooClose = !c.Own.HasGunAmmo && c.Own.HasLiveAaMissile() && c.Own.MinAaRange > 100f
                && branch != BfmBranch.Defensive && branch != BfmBranch.SlowTarget && s.Range < c.Own.MinAaRange * 1.15f;
            if (dryGunTooClose)
            {
                Vec3 lagPt = p - hisFwd * Mathf.Max(c.Own.MinAaRange * 1.35f, Bfm.ControlOffset(r));
                lagPt.Y += 0.35f * r;
                m = Pursue(c, lagPt, 1.5f);
                m.SpeedTarget = Mathf.Max(c.Corner * 0.9f, s.HisSpeed * 0.85f);
            }
            else if (chase)
            {
                // 0.15.7: a pursuit, not a turning fight: lead him and close with the closure law up to the top speed.
                m = Pursue(c, Geometry.Lead(c.Self, p, BrainContext.V(b.Geo.Vel), Mathf.Max(c.Speed, 150f), 10f), 1f);
                m.SpeedTarget = Mathf.Max(Bfm.ChaseSpeed(in s, Bfm.ControlOffset(r), c.MaxSpeed), w.MinSpeed);
            }
            else if (branch != BfmBranch.Defensive && branch != BfmBranch.Accel)
            {
                m.SpeedTarget = Bfm.KeepEnergy(Bfm.SpeedTarget(branch, in s, c.MaxSpeed), in s, c.MaxSpeed, s.Ata > 60f); // V17
                if (branch == BfmBranch.SlowTarget && w.Slow == SlowPhase.Extend)
                {
                    m.SpeedTarget = Mathf.Min(c.MaxSpeed, 1.4f * c.Corner); // the climb away at full power
                }
                // Tail-chase closure law ONLY when behind his 3/9 line (never head-on, where high closure would slam the airbrake before the merge!).
                if ((branch == BfmBranch.OffensiveMid || branch == BfmBranch.OffensiveClose) && s.HisAta >= 90f)
                {
                    m.SpeedTarget = Mathf.Min(m.SpeedTarget, Bfm.ClosureSpeed(s.Range, Bfm.ControlOffset(r), s.Closure, s.HisSpeed) + 0.2f * c.Corner);
                }
                // Preserve intentional radius-fight slowdowns (SlowScissors, close 1-circle nose-to-nose) instead of clamping them up to MinSpeed.
                bool radiusFight = branch == BfmBranch.SlowScissors || (m.SpeedTarget > 0f && m.SpeedTarget < 0.85f * c.Corner);
                if (!radiusFight)
                {
                    m.SpeedTarget = Mathf.Max(m.SpeedTarget, w.MinSpeed);
                }
            }
            // 0.17.0 HOBS nose-pointing: when a WVR missile is ready and target is just outside the seeker cone, allow a brief high-AoA pull.
            if (!dryGunTooClose && branch != BfmBranch.Defensive && !s.LowForPull && MissileLaunch.WantsHobsPull(c))
            {
                m.WantHighAoa = true;
                m.WantKillPull = true;
            }
            ChaseGiveUp(c, chase, in s);
            // Energy discipline: below the level's minimum pull speed, ease off (never in a defensive break or imminent kill pull).
            if (branch != BfmBranch.Defensive && !m.WantKillPull && c.Speed < w.MinSpeed && m.Effort > 1f)
            {
                m.Effort = 1f;
            }
            Weapons(c, ref m);
            return m;
        }

        /// <summary>V56: nobody else within this range, m.</summary>
        private const float TrapAloneRange = 5000f;

        /// <summary>V56: the attacker comes in too fast: brake in front of him instead of the jink (<see cref="OvershootTrap"/>).</summary>
        public static bool TryOvershoot(BrainContext c, uint attacker, out Maneuver m)
        {
            m = default;
            PilotBrain b = c.B;
            if (!BrainConfig.DogfightCore || b.Target == null || b.Target.persistentID.Id != attacker || !b.Geo.Valid || !Handles(c))
            {
                return false;
            }
            BfmSituation s = Situation(c);
            var chance = new OvershootInput
            {
                Range = s.Range, Closure = s.Closure, Ata = s.Ata, HisAta = s.HisAta, Speed = c.Speed, HisSpeed = s.HisSpeed, Corner = c.Corner, RadarAlt = c.RadarAlt,
                MinAlt = c.MinAlt, Alone = true,
            };
            if (!b.Wvr.Core.Trap.On && !OvershootTrap.Chance(in chance))
            {
                return false;
            }
            m = FlyCore(c, in s);
            return b.Wvr.Plan.Move == DogfightMove.ForceOvershoot;
        }

        /// <summary>V59: the aircraft whose nose goes over the back, and the range within which a second enemy forbids it, m.</summary>
        private const string FlipType = "FS-12";
        private const float FlipAloneRange = 8000f;

        /// <summary>V59: a missile over the shoulder at a lone pursuer (<see cref="OverShoulder"/>).</summary>
        public static bool TryFlip(BrainContext c, out Maneuver m)
        {
            m = default;
            PilotBrain b = c.B;
            Aircraft a = c.Aircraft;
            if (BrainConfig.OverShoulder == null || !BrainConfig.OverShoulder.Value || !BrainConfig.FlightAssist.Value || b.AssistUnsupported
                || !(b.Target is Aircraft) || !b.Geo.Valid || a.definition == null || a.definition.unitName == null
                || !a.definition.unitName.StartsWith(FlipType, System.StringComparison.Ordinal))
            {
                return false;
            }
            FlightAssistControl.EnsureFbw(a, b);
            if (!b.Fbw.Known)
            {
                return false;
            }
            FlipPhase before = b.Flip.Phase;
            bool ready = MissileLaunch.ReadyForFlip(c, out float minRange);
            Vector3 to = a.transform.InverseTransformDirection(BrainContext.G(BrainContext.V(b.Geo.Pos)) - a.GlobalPosition());
            Vector3 up = a.transform.InverseTransformDirection(Vector3.up);
            var i = new FlipInput
            {
                Now = c.Now,
                Range = b.Geo.Range,
                Ata = b.Geo.Ata,
                HisAta = b.Geo.HisAta,
                HisSpeed = BrainContext.V(b.Geo.Vel).Length,
                Speed = c.Speed,
                Corner = b.Fbw.Corner,
                QRatio = AssistPolicy.QRatio(c.Speed, a.airDensity, b.Fbw.Corner),
                RadarAlt = c.RadarAlt,
                MinAlt = c.MinAlt,
                UpY = a.transform.up.y,
                ToHim = new Vec3(to.x, to.y, to.z),
                BodyUp = new Vec3(up.x, up.y, up.z),
                Alpha = Vector3.Angle(a.transform.forward, a.rb.linearVelocity),
                MaxPitchRate = b.Fbw.MaxPitchRate * Mathf.Rad2Deg,
                MissileReady = ready,
                MissileMinRange = ready ? minRange : 0f,
                LastLaunchAt = b.Launch.LastLaunchAt,
                Alone = Perception.CountWithin(b, FlipAloneRange) <= 1,
                Blocked = b.GroundAvoidOn,
                Skill = c.Skill,
                Dice = (float)Rng.Main.NextDouble(),
                Practice = DevMode.FlipPractice,
            };
            bool on = b.Flip.Step(in i, out FlipStick stick);
            if (b.Flip.Phase != before)
            {
                var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainGuns);
                e.A = "flip";
                e.B = b.Flip.Phase == FlipPhase.Level ? "level" : b.Flip.Phase == FlipPhase.Pull ? "begin" : b.Flip.Phase == FlipPhase.Recover ? "recover" : "end";
                e.I0 = b.Target.persistentID.Id;
                e.F0 = b.Geo.Range;
                e.F1 = b.Geo.HisAta;
                TraceLog.Emit(ref e, c.Bot);
            }
            if (!on)
            {
                return false;
            }
            m = Maneuver.To(BrainContext.V(b.Geo.Pos), 0f, 1f, 0f, false);
            m.Steer = SteerMode.Stick;
            m.AimVelocity = false;
            m.OwnRoll = true;
            m.PostStall = true;
            m.Pitch = stick.Pitch;
            m.Roll = stick.Roll;
            m.Throttle = stick.Throttle;
            if (b.Flip.Phase == FlipPhase.Pull)
            {
                MissileLaunch.MaybeLaunch(c);
            }
            return true;
        }

        /// <summary>V38: flies the plan of <see cref="Dogfight"/>.</summary>
        private static Maneuver FlyCore(BrainContext c, in BfmSituation s)
        {
            PilotBrain b = c.B;
            WvrState w = b.Wvr;
            uint id = b.Target.persistentID.Id;
            if (w.CoreTargetId != id)
            {
                w.CoreTargetId = id;
                w.Core = default;
            }
            Vec3 p = BrainContext.V(b.Geo.Pos);
            var inp = new DogfightInput
            {
                Now = c.Now,
                Self = c.Self,
                Vel = c.Vel,
                Fwd = c.Fwd,
                Speed = c.Speed,
                RadarAlt = c.RadarAlt,
                MinAlt = c.MinAlt,
                Corner = c.Corner,
                MaxSpeed = c.MaxSpeed,
                GLimit = c.GLimit,
                HasTvc = s.HasTvc,
                HisPos = p,
                HisVel = BrainContext.V(b.Geo.Vel),
                HisFwd = BrainContext.V(b.Geo.Fwd),
                GunRange = c.Own.HasGunAmmo && BrainConfig.OnFeature(BrainConfig.Guns) ? c.Own.GunRange : 0f,
                GunMuzzle = c.Own.GunMuzzle,
                HisGunRange = b.Target is Aircraft his ? AirLoadouts.Get(his, c.Now).GunRange : 0f,
                Slow = w.Slow,
                HisLoss = w.Brake.Loss(c.Skill),
                Skill = c.Skill,
                Dice = (float)Rng.Main.NextDouble(),
                Alone = Perception.CountWithin(b, TrapAloneRange) <= 1,
                HisRadarAlt = b.Target is Aircraft flyer ? flyer.radarAlt : 0f,
                ObstacleDist = b.ObstacleDist,
                MapKnown = LowTerrain.Update(c, p),
                MapSink = b.MapSink,
            };
            bool braked = w.Core.Trap.On;
            DogfightPlan plan = Dogfight.Step(in inp, ref w.Core);
            if (w.Core.Trap.On && !braked)
            {
                var te = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainGuns);
                te.A = "overshoot";
                te.B = "begin";
                te.I0 = id;
                te.F0 = s.Range;
                te.F1 = s.HisAta;
                TraceLog.Emit(ref te, c.Bot);
            }
            w.Plan = plan;
            w.FloorY = plan.FloorY;
            w.Vertical = plan.Move == DogfightMove.YoYo || plan.Move == DogfightMove.Vertical || plan.Move == DogfightMove.Slice ? plan.Point.Y - p.Y : 0f;
            w.Defence = DefenceMove.None;
            w.Branch = plan.Intent == DogfightIntent.Survive ? BfmBranch.Defensive
                : plan.Move == DogfightMove.RegainSpeed ? BfmBranch.Accel : BfmBranch.OffensiveClose; // read by the IR throttle cap
            Maneuver m = Maneuver.To(plan.Point, 0f, plan.Effort, 0f, false);
            if (BrainConfig.BfmStick != null && BrainConfig.BfmStick.Value)
            {
                m.Steer = SteerMode.BfmStick;
            }
            m.AimVelocity = false;
            m.TargetVelocity = inp.HisVel;
            m.Throttle = 1f;
            m.SpeedTarget = Mathf.Min(plan.SpeedTarget, c.MaxSpeed);
            m.LeadRate = plan.LeadRate;
            m.WantHighAoa = plan.HighAoa;
            m.WantKillPull = plan.KillPull;
            m.WantAirbrake = plan.Airbrake;
            m.Unload = plan.Unload;
            m.LowPass = plan.LowPass;
            bool attack = plan.Intent != DogfightIntent.Survive && plan.Intent != DogfightIntent.Extend;
            if (attack && !c.Own.HasGunAmmo && c.Own.HasLiveAaMissile() && c.Own.MinAaRange > 100f && s.Range < c.Own.MinAaRange * 1.15f)
            {
                // G12: no rounds and too close for a missile: open the range behind him.
                Vec3 lag = p - inp.HisFwd * Mathf.Max(c.Own.MinAaRange * 1.35f, 300f);
                lag.Y += 200f;
                m = Pursue(c, lag, 1.5f);
                m.SpeedTarget = Mathf.Max(c.Corner * 0.9f, s.HisSpeed * 0.85f);
            }
            else if (attack && !s.LowForPull && MissileLaunch.WantsHobsPull(c))
            {
                m.WantHighAoa = true;
                m.WantKillPull = true;
            }
            if (plan.Intent == DogfightIntent.Survive && LowDefence.TryFly(c, id, p, inp.HisFwd, out Maneuver low))
            {
                m = low; // V52
            }
            ChaseGiveUp(c, plan.Intent == DogfightIntent.Chase && Bfm.TailChase(in s), in s);
            Weapons(c, ref m);
            return m;
        }

        /// <summary>
        /// 0.15.7: a tail chase that does not close is given up (BMS: a bandit you cannot catch is not worth the fuel). A new fight with
        /// him is banned for half a minute (V35; before: a minute, with everybody) and the task resumes; the trace has <c>brain_separate no_closure give_up</c>.
        /// </summary>
        private static void ChaseGiveUp(BrainContext c, bool chase, in BfmSituation s)
        {
            PilotBrain b = c.B;
            WvrState w = b.Wvr;
            if (!chase || s.Closure >= Bfm.ChaseMinClosure)
            {
                w.NoClosureSince = float.NaN;
                return;
            }
            if (float.IsNaN(w.NoClosureSince))
            {
                w.NoClosureSince = c.Now;
                return;
            }
            float waited = c.Now - w.NoClosureSince;
            if (waited < Bfm.ChaseGiveUpSeconds)
            {
                return;
            }
            w.NoClosureSince = float.NaN;
            Ban(c, b.Target != null ? b.Target.persistentID.Id : 0u, ChaseBlockSeconds);
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainSeparate);
            e.A = "no_closure";
            e.B = "give_up";
            e.I0 = b.Target != null ? b.Target.persistentID.Id : 0u;
            e.F0 = s.Range;
            e.F1 = c.Aircraft.GetFuelLevel();
            e.F2 = c.Speed;
            e.F3 = waited;
            TraceLog.Emit(ref e, c.Bot);
        }

        private const float ChaseBlockSeconds = 30f;

        /// <summary>V9: pull effort of a sustained turn: the highest that still keeps <see cref="BfmStick"/>'s corner-speed ease.</summary>
        private const float SustainedEffort = 1.5f;

        /// <summary>Straight ahead, level: the manoeuvre for a frame with no target.</summary>
        private static Maneuver Ahead(BrainContext c)
        {
            Vec3 ahead = c.Self + c.Vel.Normalized * 5000f;
            return Maneuver.To(new Vec3(ahead.X, c.Self.Y, ahead.Z), 0f, 0.5f, 0f, false);
        }

        private static void Weapons(BrainContext c, ref Maneuver m)
        {
            MissileLaunch.MaybeLaunch(c);
            // IR head-on: no afterburner and less throttle while his IR missile points at us, as long as we are above corner speed.
            PilotBrain b = c.B;
            // 0.22.9 follow-up: the WVR target may be a missile (cruise-missile intercept); a hard cast threw InvalidCastException and
            // switched the brain off (MP run 20261218_084320, T/A-30 #6943 / #9644).
            Aircraft his = b.Target as Aircraft;
            if ((object)his != null)
            {
                m.ThrottleCap = Bfm.HeadOnIrCap(b.Wvr.Branch, b.Mode == BrainMode.Merge, b.Geo.HisAta, b.Geo.Range,
                    AirLoadouts.Get(his, c.Now).IrRange, c.Speed, c.Corner, EngineBook.Get(c.Aircraft).MilThrottle);
            }
        }

        /// <summary>
        /// Pursue a point (direct-stick BFM when enabled, else AutoAim), never lower than <see cref="GroundAvoid.LowestAim"/>: with the point
        /// near the nose a dive that still leaves room for the pull-out (V28), in a hard turn the deck of 0.16.2, which grows with the
        /// pull-out radius (6 G nose-low turns at 300–600 m flew into the ground, run 20261122_120952).
        /// </summary>
        private static Maneuver Pursue(BrainContext c, Vec3 point, float effort)
        {
            float floor = c.Self.Y + GroundAvoid.LowestAim(c.RadarAlt, c.MinAlt, c.Speed, c.GLimit, (point - c.Self).Flat.Length,
                Geometry.OffNose(c.Self, c.Fwd, point));
            c.B.Wvr.FloorY = floor;
            if (point.Y < floor)
            {
                point.Y = floor;
            }
            Maneuver m = Maneuver.To(point, 0f, effort, 0f, false);
            if (BrainConfig.BfmStick != null && BrainConfig.BfmStick.Value)
            {
                m.Steer = SteerMode.BfmStick;
            }
            m.AimVelocity = false; // the nose, not the velocity vector, on him
            m.TargetVelocity = BrainContext.V(c.B.Geo.Vel);
            m.Throttle = 1f;
            return m;
        }

        // ---------------------------------------------------------------- defence

        private static Maneuver Defend(BrainContext c, in BfmSituation s, Vec3 attacker)
        {
            PilotBrain b = c.B;
            WvrState w = b.Wvr;
            bool turnHeld = w.Defence != DefenceMove.None && w.Defence != DefenceMove.Extend && c.Now < w.DefenceUntil;
            bool criticallySlow = c.Corner > 1f && s.OwnSpeed < 0.6f * c.Corner;
            if (Bfm.NotImmediatelyThreatened(in s) && (!turnHeld || criticallySlow))
            {
                w.Defence = DefenceMove.Extend;
            }
            else if (!turnHeld)
            {
                bool splitS = s.RadarAlt > 2f * s.TurnRadius + 500f;
                DefenceMove move = Bfm.BestDefence(in s, Rng.Main.NextDouble());
                bool error = false;
                if (BrainConfig.DefenceErrors.Value)
                {
                    float p = PilotSkill.DefenceErrorChance.At(c.Skill);
                    double roll = Rng.Main.NextDouble();
                    if (roll < p)
                    {
                        move = Bfm.RandomDefence(Rng.Main.NextDouble(), splitS);
                        if (move == DefenceMove.Accel && s.Range < 2000f && s.HisAta < 60f)
                        {
                            move = DefenceMove.Break; // never roll a straight-line unload with a player pointing right at our six
                        }
                        error = true;
                    }
                    BrainLoop.TraceRoll(c, "wvr_defence", BfmNames.Defence(move) + (error ? "*" : ""), p, (float)roll);
                }
                w.Defence = move;
                w.DefenceUntil = c.Now + DefenceHoldSeconds;
                Vec3 fwdFlat = c.Vel.Flat.Normalized;
                if (fwdFlat.SqrLength < 0.5f)
                {
                    fwdFlat = c.Fwd.Flat.Normalized;
                }
                Vec3 rightOfVel = Vec3.Cross(Vec3.Up, fwdFlat).Normalized;
                w.DefenceSide = Vec3.Dot(rightOfVel, (attacker - c.Self).Flat) >= 0f ? 1f : -1f;
            }
            Vec3 away = (c.Self - attacker).Flat.Normalized;
            Vec3 toAttacker = (attacker - c.Self).Flat.Normalized;
            Vec3 velFlat = c.Vel.Flat.Normalized;
            if (velFlat.SqrLength < 0.5f)
            {
                velFlat = c.Fwd.Flat.Normalized;
            }
            float r = Mathf.Max(500f, c.TurnRadius);
            // Committed lateral break point while attacker is behind our 3/9 line (avoids dead-6 Atan2 singularity).
            Vec3 breakPt = s.Ata > 90f
                ? c.Self + Vec3.RotateY(velFlat, w.DefenceSide * 110f) * (1.5f * r)
                : attacker;
            Maneuver m;
            switch (w.Defence)
            {
                case DefenceMove.Extend:
                case DefenceMove.Accel:
                    // Unload and extend: straight away from him, slightly down, full power, 0 G unload (only when low on energy).
                    m = Maneuver.To(c.Along(away.SqrLength > 0.5f ? away : c.Vel, 4000f, Mathf.Max(c.HeightForRadarAlt(c.MinAlt + 300f), c.Self.Y - 400f)),
                        0f, 0.6f, 0f, false);
                    if (BrainConfig.BfmStick != null && BrainConfig.BfmStick.Value)
                    {
                        m.Steer = SteerMode.BfmStick;
                    }
                    m.Unload = true;
                    m.Throttle = 1f;
                    break;
                case DefenceMove.BreakVertical:
                {
                    // Pitchback / oblique Immelmann: pull up AND back towards the attacker, not forward away from him.
                    Vec3 backDir = toAttacker.SqrLength > 0.5f ? toAttacker : -velFlat;
                    Vec3 pitchBack = c.Self + backDir * (0.9f * r) + Vec3.Up * (1.2f * r);
                    m = Pursue(c, pitchBack, 2f);
                    m.SpeedTarget = 1.05f * c.Corner;
                    m.WantHighAoa = true;
                    break;
                }
                case DefenceMove.SplitS:
                    m = Pursue(c, c.Self - velFlat * r + Vec3.Up * (-1.5f * r), 2f);
                    m.SpeedTarget = c.Corner;
                    m.Throttle = 0.3f;
                    break;
                case DefenceMove.BarrelRoll:
                {
                    // A corkscrew around the velocity vector: the track point circles the flight path at 0.3 Hz.
                    Vec3 fwd = c.Vel.Normalized;
                    Vec3 right = Vec3.Cross(Vec3.Up, fwd).Normalized;
                    Vec3 up = Vec3.Cross(fwd, right).Normalized;
                    float a = c.Now * 2f;
                    m = Pursue(c, c.Self + fwd * 800f + (up * Mathf.Cos(a) + right * Mathf.Sin(a)) * 400f, 1.5f);
                    m.Throttle = 0.6f;
                    break;
                }
                case DefenceMove.Overshoot:
                    // Committed break into him at idle + airbrake / reverse TVC: force him out in front.
                    m = Pursue(c, breakPt, 2f);
                    m.Throttle = 0f;
                    m.SpeedTarget = 0f;
                    m.WantAirbrake = true;
                    m.WantHighAoa = true;
                    break;
                default:
                    // Break: committed max-rate pull into him at corner speed with high-AoA / TVC authority.
                    m = Pursue(c, breakPt, 2f);
                    m.SpeedTarget = c.Corner;
                    m.WantHighAoa = true;
                    break;
            }
            return m; // V30: Pursue keeps the point above LowestAim, the extension above its own floor
        }

        /// <summary>
        /// Lufbery stalemate breaker (FreeFalcon <c>WvrRollOutOfPlane</c> / <c>WvrOverBank</c>): if stuck in a flat close turn for 7 s
        /// without angular gain, commands a 3.5 s vertical reposition (+0.55 R High Yo-Yo when fast, -0.45 R Low Overbank when slow with height).
        /// </summary>
        private static float StalemateOffset(BrainContext c, WvrState w, in BfmSituation s, float r)
        {
            if (c.Now < w.OutOfPlaneUntil)
            {
                return w.OutOfPlaneSign > 0f ? 0.55f * r : -0.45f * r;
            }
            bool inFlatCircle = s.Range < 1.8f * r && s.Ata > 40f && s.Ata < 120f && Mathf.Abs(s.OwnPitch) < 25f;
            if (!inFlatCircle)
            {
                w.StalemateSince = float.NaN;
                return 0f;
            }
            if (float.IsNaN(w.StalemateSince) || Mathf.Abs(s.Ata - w.StalemateAtaRef) > 15f)
            {
                w.StalemateSince = c.Now;
                w.StalemateAtaRef = s.Ata;
                return 0f;
            }
            if (c.Now - w.StalemateSince >= 7f)
            {
                w.StalemateSince = float.NaN;
                if (c.Corner > 1f && s.OwnSpeed > 1.05f * c.Corner)
                {
                    w.OutOfPlaneSign = 1f;
                    w.OutOfPlaneUntil = c.Now + 3.5f;
                    return 0.55f * r;
                }
                if (Bfm.RoomToDrop(in s, 0.45f * r))
                {
                    w.OutOfPlaneSign = -1f;
                    w.OutOfPlaneUntil = c.Now + 3.5f;
                    return -0.45f * r;
                }
            }
            return 0f;
        }

        /// <summary>The BFM view of the fight against the current target.</summary>
        public static BfmSituation Situation(BrainContext c)
        {
            PilotBrain b = c.B;
            WvrState w = b.Wvr;
            Vec3 hisVel = BrainContext.V(b.Geo.Vel);
            float ownPitchRad = Mathf.Asin(Mathf.Clamp(c.Fwd.Y, -1f, 1f));
            Vec3 ownFlat = c.Vel.Flat.Normalized;
            Vec3 hisFlat = hisVel.Flat.Normalized;
            float dt = c.Now - w.PrevRatesAt;
            if (dt > 0.005f && dt < 0.5f)
            {
                float k = Mathf.Clamp01(dt / 0.25f);
                if (ownFlat.SqrLength > 0.5f && w.PrevOwnVelFlat.SqrLength > 0.5f)
                {
                    float ownYaw = Mathf.Atan2(w.PrevOwnVelFlat.Z * ownFlat.X - w.PrevOwnVelFlat.X * ownFlat.Z,
                        w.PrevOwnVelFlat.X * ownFlat.X + w.PrevOwnVelFlat.Z * ownFlat.Z) / dt;
                    w.OwnYawRate += (ownYaw - w.OwnYawRate) * k;
                }
                if (hisFlat.SqrLength > 0.5f && w.PrevHisVelFlat.SqrLength > 0.5f)
                {
                    float hisYaw = Mathf.Atan2(w.PrevHisVelFlat.Z * hisFlat.X - w.PrevHisVelFlat.X * hisFlat.Z,
                        w.PrevHisVelFlat.X * hisFlat.X + w.PrevHisVelFlat.Z * hisFlat.Z) / dt;
                    w.HisYawRate += (hisYaw - w.HisYawRate) * k;
                }
                float pitchRate = (ownPitchRad - w.PrevOwnPitchRad) / dt;
                w.OwnPitchRate += (pitchRate - w.OwnPitchRate) * k;
                w.PrevOwnVelFlat = ownFlat;
                w.PrevHisVelFlat = hisFlat;
                w.PrevOwnPitchRad = ownPitchRad;
                w.PrevRatesAt = c.Now;
            }
            else if (float.IsNaN(w.PrevRatesAt) || dt >= 0.5f || dt < 0f)
            {
                w.OwnYawRate = 0f;
                w.HisYawRate = 0f;
                w.OwnPitchRate = 0f;
                w.PrevOwnVelFlat = ownFlat;
                w.PrevHisVelFlat = hisFlat;
                w.PrevOwnPitchRad = ownPitchRad;
                w.PrevRatesAt = c.Now;
            }
            return new BfmSituation
            {
                Range = b.Geo.Range,
                Ata = b.Geo.Ata,
                HisAta = b.Geo.HisAta,
                HeadingDelta = Vec3.Angle(c.Vel, hisVel),
                OwnSpeed = c.Speed,
                HisSpeed = hisVel.Length,
                Corner = c.Corner,
                TurnRadius = BrainConfig.DogfightCore ? c.TurnRadiusNow : c.TurnRadius,
                Closure = b.Geo.Closure,
                OwnPitch = ownPitchRad * Mathf.Rad2Deg,
                RadarAlt = c.RadarAlt,
                LowForPull = !c.RoomToPull,
                HeightDiff = b.Geo.Pos.y - c.Self.Y,
                ThrustToWeight = EngineBook.ThrustToWeight(c.Aircraft),
                HasTvc = EngineBook.Get(c.Aircraft).HasPitchTvc,
                OwnYawRate = w.OwnYawRate,
                HisYawRate = w.HisYawRate,
                OwnPitchRate = w.OwnPitchRate,
            };
        }
    }
}

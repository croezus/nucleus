using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// Solo BVR mode (0.17.0, restored and modernised on <see cref="PilotSkill"/> 0…4): profile machine
    /// (wall / skate / offset / crank-notch / defensive), MAR / DOR / pump / recommit, altitude energy tactics,
    /// full-spectrum launches via <see cref="MissileLaunch"/>, and ARH/SARH mid-course support (<c>MissileEngage</c>) until pitbull.
    /// </summary>
    internal static class BvrMode
    {
        /// <summary>The defensive profile pursues at least this long before it pumps from a hot armed contact inside DOR (BMS <c>PDefensive</c>).</summary>
        private const float DefensivePursuitSeconds = 15f;
        private const float ProfileCheckSeconds = 10f;

        /// <summary>Recommit to the commit step when the range is back inside this many launch ranges after an offset.</summary>
        private const float OffsetCommitFactor = 1.15f;

        // ---------------------------------------------------------------- candidates

        public static int Candidates(BrainContext c)
        {
            if (!Eligible(c))
            {
                c.B.TargetLocked = false;
                return 0;
            }
            PilotBrain b = c.B;
            Update(c);
            int mask = 0;
            bool wvr = WvrMode.InWvr(c);
            if (b.Bvr.Supporting && !wvr)
            {
                mask |= BrainModes.Bit(BrainMode.MissileEngage);
                b.Reasons[(int)BrainMode.MissileEngage] = "support";
            }
            if (!wvr)
            {
                mask |= BrainModes.Bit(BrainMode.Bvr);
                b.Reasons[(int)BrainMode.Bvr] = b.Bvr.StepName;
            }
            return mask;
        }

        private static bool Eligible(BrainContext c)
        {
            PilotBrain b = c.B;
            Unit t = b.Target;
            bool isTbm = t is Missile && BrainLoop.IsEngageableTbm(c, t);
            if (!BrainConfig.OnFeature(BrainConfig.Bvr) || (!(t is Aircraft) && !isTbm) || t.disabled || BdaGuard.OutFor(t) || !b.Geo.Valid)
            {
                return false;
            }
            if (b.ShouldRtb || WvrMode.Banned(c, t.persistentID.Id))
            {
                return false;
            }
            if (AI.Tactics.PilotProfile.Loadout(c.Bot).IsAwacs || c.Bot.Scorecard.IsSupportAirframe)
            {
                return false;
            }
            if (isTbm)
            {
                return c.Own.HasAaMissile;
            }
            if (!FightWorthGate.Allows(c.Bot, t, b.Geo.Range, c.Now))
            {
                return false;
            }
            bool isAgMission = false;
            bool hasPrimaryAg = false;
            float alr = float.NaN;
            if (c.Bot.Assignment != null)
            {
                Pure.Director.MissionType role = c.Bot.Assignment.Role;
                if (role == Pure.Director.MissionType.Awacs)
                {
                    return false;
                }
                if (role == Pure.Director.MissionType.Sead || role == Pure.Director.MissionType.Strike
                    || role == Pure.Director.MissionType.Soj)
                {
                    isAgMission = true;
                    alr = Risk.RiskRoutes.AlrOf(c.Bot);
                    Pure.Director.Capability cap = Director.CapabilityReader.Of(c.Aircraft);
                    hasPrimaryAg = cap.AgStores > 0 || cap.ArmStores > 0 || role == Pure.Director.MissionType.Soj;
                }
            }
            else
            {
                // Also protect unassigned SEAD / pure-strike sorties (right after takeoff or between assignments) from BVR hijack.
                Pure.Director.Capability cap = Director.CapabilityReader.Of(c.Aircraft);
                if (cap.ArmStores > 0 || cap.Jammer || (cap.AgStores > 0 && cap.MedAaStores == 0 && cap.LongAaStores == 0))
                {
                    isAgMission = true;
                    hasPrimaryAg = true;
                }
            }
            if (isAgMission && t is Aircraft tgtAc)
            {
                if (hasPrimaryAg && c.Now < b.SelfDefRejectUntil)
                {
                    b.AgOffMissionSince = float.NaN;
                    return false;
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
                bool locked = ci >= 0 && b.Contacts[ci].Locked;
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
                    Alr = alr,
                    TargetInSamCover = samHot,
                    OffMissionSeconds = offSec,
                };
                if (!SelfDefencePolicy.AllowAirEngagement(in sdInp, isWvr: false))
                {
                    b.AgOffMissionSince = float.NaN;
                    if (offSec >= SelfDefencePolicy.MaxOffMissionSeconds)
                    {
                        WvrMode.Ban(c, 0u, 18f);
                    }
                    else
                    {
                        b.SelfDefRejectUntil = c.Now + 2.0f;
                    }
                    return false;
                }
            }
            // Stage 4 (0.19.0): do not initiate a BVR chase into known enemy air-defence cover unless the target is close/threatening.
            if (!IsAwacsHuntTarget(c, t) && !RaidControl.IsRaidTarget(c.Bot, t) && b.Mode != BrainMode.Bvr && b.Mode != BrainMode.MissileEngage && b.Geo.Range > 12000f
                && Risk.SamCover.Hot(c.Bot, c.Hq, t, out _))
            {
                return false;
            }
            // Only aircraft with live A-A missiles fly BVR (guns-only fighters disengage and RTB).
            return c.Own.HasAaMissile;
        }

        // ---------------------------------------------------------------- the profile machine

        private static void Update(BrainContext c)
        {
            PilotBrain b = c.B;
            BvrState s = b.Bvr;
            if (b.Target is Missile tbm)
            {
                s.Rdyn = Ranges.Rdyn(c.Own.BestRange, b.Geo.Closure, c.Own.BestSpeed);
                s.Rlaunch = s.Rdyn;
                s.Mar = 0f;
                s.Dor = 0f;
                s.Commit = s.Rdyn;
                s.Outranged = false;
                b.Launch.InFlight = MissileLaunch.InFlightAt(c, tbm.persistentID);
                s.Supporting = MissileLaunch.Supporting(c);
                b.TargetLocked = s.Supporting;
                s.Profile = BvrProfileKind.Wall;
                s.ProfileTarget = tbm.persistentID.Id;
                s.Step = BvrStep.Commit;
                return;
            }
            Aircraft target = b.Target as Aircraft;
            if ((object)target == null)
            {
                return; // 0.22.9 follow-up: neither a missile nor an aircraft (a hard cast here could throw)
            }
            uint id = target.persistentID.Id;
            AirLoadout his = AirLoadouts.Get(target, c.Now);
            int ci = b.FindContact(id);
            bool hot = ci >= 0 ? b.Contacts[ci].Hot : b.Geo.HisAta <= BrainConfig.HotAngle.Value;
            bool spiked = ci >= 0 && b.Contacts[ci].Spiked;
            bool nonFighter = IsAwacsHuntTarget(c, target) || (ci >= 0 ? !b.Contacts[ci].Fighter : !his.HasAnyAirWeapon);
            bool threatened = ci >= 0 && b.Contacts[ci].Fighter && hot && b.Contacts[ci].InHisRange;

            float range = b.Geo.Range;
            float closure = b.Geo.Closure;
            s.Rdyn = Ranges.Rdyn(c.Own.BestRange, closure, c.Own.BestSpeed);
            s.Rlaunch = Ranges.Rlaunch(s.Rdyn, c.Own.BestRange, c.Skill, nonFighter, threatened, c.Self.Y, MissileLaunch.MapSizeKm,
                false, c.Own.HasRadarMissile);
            s.Mar = Ranges.Mar(his.BestRange, his.IrRange, c.Skill);
            s.Dor = Ranges.Dor(s.Mar, closure);
            float hisRdyn = Ranges.Rdyn(his.BestRange, closure, his.BestSpeed);
            int ownAaMissiles = c.Own.LiveAaMissileCount();
            float effBravery = c.Bravery * Pure.Risk.AmmoRiskPolicy.BvrBraveryScale(ownAaMissiles);
            if (EconomyConfig.Enabled && EconomyConfig.EconomyRiskScaling && c.Hq != null)
            {
                Pure.Director.EconomyContext eco = Director.DirectorEconomy.GetCachedContext(c.Hq);
                effBravery *= Pure.Director.EconomyRiskPolicy.BvrBraveryScale(c.Bot.SortieHullSource, in eco);
            }
            s.Commit = Ranges.Commit(s.Rdyn, hisRdyn, closure, effBravery, 0f, MissileLaunch.LaunchReach(c, nonFighter));
            s.Outranged = BvrProfile.Outranged(c.Own.BestRange, his.BestRange);

            int inFlight = MissileLaunch.InFlightAt(c, target.persistentID);
            b.Launch.InFlight = inFlight;

            bool supportEnded = s.Supporting;
            s.Supporting = MissileLaunch.Supporting(c);
            b.TargetLocked = s.Supporting;
            supportEnded &= !s.Supporting;

            if (RaidControl.IsRaidTarget(c.Bot, target))
            {
                // BZ2: straight in, neither notch nor pump.
                bool started = s.ProfileTarget == id && s.Profile == BvrProfileKind.Wall && s.Step == BvrStep.Press;
                s.Profile = BvrProfileKind.Wall;
                s.ProfileTarget = id;
                if (!started)
                {
                    b.Launch.NextShotAt = c.Now;
                    SetStep(c, BvrStep.Press, 0f, 0);
                }
                return;
            }
            if (ElementLink.TryApply(c))
            {
                return; // Stage 3 (0.18.0): the pair's element task sets the step
            }
            bool lowAmmoShift = ownAaMissiles > 0 && ownAaMissiles <= 2 && !s.LowAmmoProfiled;
            if (s.ProfileTarget != id || s.Profile == BvrProfileKind.None || lowAmmoShift)
            {
                ChooseProfile(c, target, his, ci, nonFighter, ownAaMissiles);
            }
            else if (s.Step == BvrStep.Commit && c.Now >= s.NextProfileCheckAt)
            {
                CheckProfile(c, his, ci, nonFighter, ownAaMissiles);
            }

            switch (s.Step)
            {
                case BvrStep.Offset:
                    if (range <= Mathf.Max(s.Rlaunch * OffsetCommitFactor, 12000f) || inFlight > 0)
                    {
                        SetStep(c, BvrStep.Commit, 0f);
                    }
                    break;
                case BvrStep.Commit:
                case BvrStep.Press:
                    if (s.Profile == BvrProfileKind.Wall || s.Step == BvrStep.Press)
                    {
                        break; // wall keeps nose on; press drives in
                    }
                    if (s.Profile == BvrProfileKind.CrankNotch && spiked && hot && range > s.Dor && inFlight == 0)
                    {
                        SetStep(c, BvrStep.Notch, BrainConfig.NotchSeconds.Value);
                    }
                    else if (s.Profile == BvrProfileKind.Defensive && c.Now >= s.StepUntil && hot
                        && BvrProfile.DefensivePump(range, s.Dor, his.BestRange, s.Supporting, s.Mar))
                    {
                        StartPump(c, his);
                    }
                    else if (range < s.Mar && hot && inFlight == 0 && !float.IsNegativeInfinity(b.Launch.LastLaunchAt))
                    {
                        float wvrEntry = Ranges.WvrEntry(c.TurnRadius, his.IrRange);
                        if (BvrProfile.TooCloseToTurn(range, closure, wvrEntry, his.IrRange) || BvrProfile.PressInsideMar(c.Skill, effBravery))
                        {
                            SetStep(c, BvrStep.Press, 0f);
                        }
                        else
                        {
                            StartPump(c, his);
                        }
                    }
                    else if (s.Profile == BvrProfileKind.Skate && supportEnded && BvrProfile.SkatePump(range, s.Dor, hisRdyn))
                    {
                        float wvrEntry = Ranges.WvrEntry(c.TurnRadius, his.IrRange);
                        if (hot && BvrProfile.TooCloseToTurn(range, closure, wvrEntry, his.IrRange))
                        {
                            SetStep(c, BvrStep.Press, 0f); // too close to turn cold: press into merge instead of giving up six
                        }
                        else
                        {
                            StartPump(c, his); // skate: shoot → support until pitbull → pump → recommit
                        }
                    }
                    break;
                case BvrStep.Notch:
                    if (c.Now >= s.StepUntil || range < s.Mar)
                    {
                        if (range < s.Mar && hot && c.Own.HasRadarMissile)
                        {
                            StartPump(c, his);
                        }
                        else
                        {
                            SetStep(c, BvrStep.Commit, 0f);
                        }
                    }
                    break;
                case BvrStep.Pump:
                {
                    float wvrEntry = Ranges.WvrEntry(c.TurnRadius, his.IrRange);
                    bool banditClosingIn = hot && range < wvrEntry * 1.15f;
                    if (banditClosingIn || c.Now >= s.StepUntil || range >= s.StepStartRange + Ranges.PumpOpen(his.BestRange))
                    {
                        SetStep(c, banditClosingIn ? BvrStep.Press : BvrStep.Commit, DefensivePursuitSeconds);
                    }
                    break;
                }
            }
        }

        private static ProfileInputs ProfileInputsOf(BrainContext c, AirLoadout his, int ci, bool nonFighter, int ownAaMissiles)
        {
            PilotBrain b = c.B;
            Vec3 p = BrainContext.V(b.Geo.Pos);
            float hisSpeed = ci >= 0 ? b.Contacts[ci].HisSpeed : b.Geo.Vel.magnitude;
            MissionType task = c.Bot.Assignment?.Role ?? MissionType.None;
            bool defensiveRole = BvrProfile.DefensiveRole(PilotProfile.Loadout(c.Bot).IsStriker, task,
                c.Own.HasRadarMissile, BvrProfile.Outranged(c.Own.BestRange, his.BestRange));
            bool ownNonFighter = defensiveRole || !c.Own.HasRadarMissile && c.GLimit < 7.5f;
            return new ProfileInputs
            {
                Skill = c.Skill,
                OwnBestRange = c.Own.BestRange,
                HisBestRange = his.BestRange,
                Outnumbered = Perception.CountWithin(b, Mathf.Max(20000f, 1.5f * his.BestRange)) >= 3,
                HisAltitudeAdvantage = p.Y - c.Self.Y,
                HisSpeedAdvantage = hisSpeed - c.Speed,
                HeIsBehindUs = Vec3.Dot(c.Fwd, p - c.Self) < 0f,
                TargetOutsideOwnRange = b.Geo.Range > b.Bvr.Rdyn,
                WeAreBehindHim = b.Geo.BehindHim,
                OwnNonFighter = ownNonFighter,
                DefensiveRole = defensiveRole,
                AirTask = BvrProfile.AirTask(task),
                TargetNonFighter = nonFighter,
                OwnAaMissiles = ownAaMissiles,
                EconomyDefensiveBonus = (EconomyConfig.Enabled && EconomyConfig.EconomyRiskScaling && c.Hq != null)
                    ? Pure.Director.EconomyRiskPolicy.BvrDefensiveScoreBonus(c.Bot.SortieHullSource, Director.DirectorEconomy.GetCachedContext(c.Hq))
                    : 0,
            };
        }

        /// <summary>
        /// V32: the profile is chosen in one moment (he was behind us, they were three), so look again: does the defensive one still fit? Same skill
        /// roll, so the other profiles stay as they were chosen.
        /// </summary>
        private static void CheckProfile(BrainContext c, AirLoadout his, int ci, bool nonFighter, int ownAaMissiles)
        {
            BvrState s = c.B.Bvr;
            s.NextProfileCheckAt = c.Now + ProfileCheckSeconds;
            ProfileInputs inputs = ProfileInputsOf(c, his, ci, nonFighter, ownAaMissiles);
            int score = BvrProfile.Score(in inputs);
            BvrProfileKind now = BvrProfile.Choose(in inputs, score, s.ProfileRoll);
            if (now == BvrProfileKind.Defensive == (s.Profile == BvrProfileKind.Defensive))
            {
                return;
            }
            s.Profile = now;
            SetStep(c, BvrStep.Commit, now == BvrProfileKind.Defensive ? DefensivePursuitSeconds : 0f, score);
        }

        private static void ChooseProfile(BrainContext c, Aircraft target, AirLoadout his, int ci, bool nonFighter, int ownAaMissiles)
        {
            PilotBrain b = c.B;
            BvrState s = b.Bvr;
            Vec3 p = BrainContext.V(b.Geo.Pos);
            ProfileInputs inputs = ProfileInputsOf(c, his, ci, nonFighter, ownAaMissiles);
            int score = BvrProfile.Score(in inputs);
            double roll = Rng.Main.NextDouble();
            s.Profile = BvrProfile.Choose(in inputs, score, roll);
            s.ProfileTarget = target.persistentID.Id;
            s.ProfileRoll = roll;
            s.NextProfileCheckAt = c.Now + ProfileCheckSeconds;
            s.LowAmmoProfiled = ownAaMissiles > 0 && ownAaMissiles <= 2;
            s.Side = Geometry.ShorterSide(c.Self, c.Vel, p);
            b.Launch.NextShotAt = c.Now;
            BrainLoop.TraceRoll(c, "bvr_profile", s.ProfileName, c.Skill, (float)roll);
            BvrStep start = s.Profile == BvrProfileKind.Offset && b.Geo.Range > Mathf.Max(s.Rlaunch * OffsetCommitFactor, 15000f)
                ? BvrStep.Offset
                : BvrStep.Commit;
            SetStep(c, start, s.Profile == BvrProfileKind.Defensive ? DefensivePursuitSeconds : 0f, score);
        }

        private static void StartPump(BrainContext c, AirLoadout his)
        {
            float openBy = Ranges.PumpOpen(his.BestRange);
            SetStep(c, BvrStep.Pump, Ranges.PumpSeconds(openBy, Mathf.Max(50f, c.Speed)));
        }

        private static void SetStep(BrainContext c, BvrStep step, float seconds, int score = -1)
        {
            PilotBrain b = c.B;
            BvrState s = b.Bvr;
            bool changed = s.Step != step || score >= 0;
            s.Step = step;
            s.StepUntil = c.Now + seconds;
            s.StepStartRange = b.Geo.Range;
            if (!changed)
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainProfile);
            e.A = s.ProfileName;
            e.B = s.StepName;
            e.I0 = s.ProfileTarget;
            e.F0 = score;
            e.F1 = b.Geo.Range;
            e.F2 = s.Mar;
            e.F3 = s.Dor;
            e.F4 = s.Commit;
            TraceLog.Emit(ref e, c.Bot);
        }

        // ---------------------------------------------------------------- flying

        public static Maneuver Fly(BrainContext c)
        {
            PilotBrain b = c.B;
            if (b.Target == null || !b.Geo.Valid)
            {
                Vec3 ahead = c.Self + c.Vel.Normalized * 5000f;
                float safeAgl = Mathf.Max(c.MinAlt + 150f, 300f);
                return Maneuver.To(new Vec3(ahead.X, Mathf.Max(c.Self.Y, c.HeightForRadarAlt(safeAgl)), ahead.Z), 0f, 0.5f, safeAgl, true);
            }
            if (b.Mode == BrainMode.MissileEngage)
            {
                return FlySupport(c);
            }
            if (b.Target is Missile)
            {
                // Dedicated TBM / nuclear cruise intercept: full-AB 3D lead pursuit climb (no clutter-hugging below a ballistic missile).
                Vec3 tp = BrainContext.V(b.Geo.Pos);
                Vec3 tv = BrainContext.V(b.Geo.Vel);
                Vec3 lead = Geometry.Lead(c.Self, tp, tv, Mathf.Max(c.Speed, 250f) + c.Own.BestSpeed * 0.6f, 25f);
                float minY = c.HeightForRadarAlt(Mathf.Max(c.MinAlt + 150f, 300f));
                lead.Y = Mathf.Clamp(lead.Y, minY, 12000f);
                Maneuver tm = Maneuver.To(lead, 0f, 1f, 0f, false);
                tm.Throttle = 1f;
                Executor.Jam(c, false);
                MissileLaunch.MaybeLaunch(c);
                return tm;
            }
            BvrState s = b.Bvr;
            Vec3 p = BrainContext.V(b.Geo.Pos);
            Vec3 v = BrainContext.V(b.Geo.Vel);
            bool awacsHunt = IsAwacsHuntTarget(c, b.Target);
            bool lowAlt = !awacsHunt && (BrainConfig.BvrLowAltitude == null || BrainConfig.BvrLowAltitude.Value);
            bool raidHigh = RaidHigh(c, p);
            bool climb = !awacsHunt && !raidHigh && (s.Step == BvrStep.Commit || s.Step == BvrStep.Press) && UpdateClimb(c, p);
            float alt = awacsHunt ? AwacsHuntHeight(c, p) : DesiredHeight(c, p, s.Outranged, lowAlt);
            bool followTerrain = !awacsHunt && (lowAlt || s.Outranged || !c.Own.HasRadarMissile);
            float aglFloor = LowestHold(c, lowAlt);
            float aglHold = Mathf.Max(aglFloor, alt - (c.Self.Y - c.RadarAlt));
            Maneuver m;
            switch (s.Step)
            {
                case BvrStep.Offset:
                {
                    if (s.SplitDeg > 0f)
                    {
                        // Stage 3 pincer split: fly SplitDeg off the bearing to the bandit, opposite to the partner's side.
                        m = Maneuver.To(Geometry.OffsetPoint(c.Self, p, s.Side * s.SplitDeg, 5000f, alt), 0f, 0.85f, followTerrain ? aglHold : 0f, followTerrain);
                    }
                    else
                    {
                        Vec3 bearing = (p - c.Self).Flat.Normalized;
                        Vec3 side = Vec3.RotateY(bearing, 90f * s.Side);
                        float distOff = s.OffsetMeters > 0f ? s.OffsetMeters : BvrProfile.OffsetDistance(c.Own.BestRange);
                        Vec3 point = p + side * distOff;
                        point.Y = alt;
                        m = Maneuver.To(point, 0f, 0.8f, followTerrain ? aglHold : 0f, followTerrain);
                    }
                    Executor.Jam(c, false);
                    break;
                }
                case BvrStep.Crank:
                {
                    float angle = BvrProfile.CrankAngle(BrainAccess.RadarCone(c.Aircraft), BrainConfig.CrankMargin.Value);
                    m = Maneuver.To(Geometry.OffsetPoint(c.Self, p, TurnAngle(c, DefenceTurn.Crank, p, angle, s.Side * angle), 5000f, alt), 0f, 0.8f, followTerrain ? aglHold : 0f, followTerrain);
                    Executor.Jam(c, false);
                    break;
                }
                case BvrStep.Notch:
                    m = Maneuver.To(Geometry.OffsetPoint(c.Self, p, TurnAngle(c, DefenceTurn.Beam, p, 0f, s.Side * 90f), 4000f, 0f), 0f, 1f, Mathf.Max(c.MinAlt + 60f, Mathf.Min(c.RadarAlt, 400f)), true);
                    if (c.Bot.Tactics.IsPainter(b.Target.persistentID.Id, c.Now, Perception.SpikeMemory))
                    {
                        Executor.Jam(c, RadarDefence.EcmAgainstRadar(c, p));
                    }
                    break;
                case BvrStep.Pump:
                    m = Maneuver.To(Geometry.OffsetPoint(c.Self, p, TurnAngle(c, DefenceTurn.Drag, p, 0f, 180f), 5000f, alt), 0f, 1f, followTerrain ? aglHold : 0f, followTerrain);
                    Executor.Jam(c, false);
                    break;
                default:
                {
                    // Commit / Press: lead pursuit low in clutter (or climb until terrain no longer blocks the shot).
                    Vec3 lead = Geometry.Lead(c.Self, p, v, Mathf.Max(c.Speed, 200f) + c.Own.BestSpeed * 0.5f, 20f);
                    lead.Y = alt;
                    m = climb && s.Climb.GoalY >= alt
                        ? FlyClimb(c, lead, s.Climb.GoalY)
                        : Maneuver.To(lead, 0f, 0.9f, followTerrain ? aglHold : 0f, followTerrain);
                    Executor.Jam(c, false);
                    break;
                }
            }
            if (raidHigh)
            {
                Vec3 lead = m.TrackPoint;
                alt = RaidHeight(c, p);
                lead.Y = alt;
                m = alt > c.Self.Y + HuntLevelBand ? FlyClimb(c, lead, alt) : Maneuver.To(lead, 0f, 0.9f, 0f, false);
            }
            if (awacsHunt && s.Step != BvrStep.Notch && alt > c.Self.Y + HuntLevelBand)
            {
                m = FlyClimb(c, m.TrackPoint, alt);
            }
            m.Throttle = 1f;
            MissileLaunch.MaybeLaunch(c);
            return m;
        }

        // ---------------------------------------------------------------- climb for a blocked shot

        private const float ClimbStepSeconds = 0.25f;

        /// <summary>Steps <see cref="ShotClimb"/>; true while the bot climbs for a shot or holds the altitude to take it.</summary>
        private static bool UpdateClimb(BrainContext c, Vec3 bandit)
        {
            PilotBrain b = c.B;
            BvrState s = b.Bvr;
            uint id = b.Target.persistentID.Id;
            if (!BrainConfig.OnFeature(BrainConfig.ClimbForShot))
            {
                s.Climb = default;
                return false;
            }
            if (c.Now < s.NextClimbAt && s.Climb.TargetId == id)
            {
                return s.Climb.Active;
            }
            s.NextClimbAt = c.Now + ClimbStepSeconds;
            LaunchState l = b.Launch;
            float flameout = c.Aircraft.definition != null ? EngineBook.Get(c.Aircraft.definition).FlameoutAltitude : 0f;
            // No altitude from the DEM (a building, or no DEM): feel the way up.
            float required = l.PathRequiredY > 0f ? l.PathRequiredY : c.Self.Y + 500f;
            var inp = new ShotClimbInput
            {
                Blocked = ReferenceEquals(l.LastCheck, LaunchRules.Terrain),
                Verdict = l.WithoutPath,
                OwnY = c.Self.Y,
                RequiredY = required,
                PreferredY = l.PathPreferredY,
                Speed = c.Speed,
                Corner = c.Corner,
                CeilingY = flameout > 1000f ? flameout - Pure.Risk.AltBandPolicy.DefaultFlameoutMarginMeters : 0f,
                MaxClimb = BrainConfig.ClimbForShotMaxMeters.Value,
                Range = b.Geo.Range,
                MinRange = l.MinRange,
                Closure = b.Geo.Closure,
            };
            if (inp.Blocked)
            {
                inp.MissileInbound = DefeatMode.NearestNoticed(c) != null;
                float goal = ShotClimb.Goal(in inp, s.Climb.Active ? s.Climb.StartY : c.Self.Y);
                inp.Risk = ClimbRisk(c, bandit, goal, out inp.RiskLimit);
            }
            ShotClimbEvent ev = ShotClimb.Step(ref s.Climb, in inp, id, c.Now, out string reason);
            if (ev != ShotClimbEvent.None)
            {
                TraceClimb(c, ev == ShotClimbEvent.Start ? "start" : ev == ShotClimbEvent.End ? "end" : "refused",
                    ev == ShotClimbEvent.End ? l.LastCheck : reason, inp.Blocked ? inp.RequiredY : s.Climb.GoalY, inp.Risk);
            }
            return s.Climb.Active;
        }

        /// <summary>
        /// Worst air-defence risk at altitude <paramref name="y"/> (m ASL), here and where the climb ends. <paramref name="limit"/> 0 = not checked.
        /// </summary>
        private static float ClimbRisk(BrainContext c, Vec3 bandit, float y, out float limit)
        {
            limit = 0f;
            Pure.Risk.RiskGrid grid = Risk.SamCover.On ? Risk.RiskMap.GridOf(c.Hq) : null;
            if (grid == null)
            {
                return 0f;
            }
            limit = Risk.SamCover.Threshold(c.Bot);
            Vec3 end = c.Self + (bandit - c.Self).Flat.Normalized * (c.Speed * ShotClimb.ClimbSeconds(y - c.Self.Y, c.Speed, c.Corner));
            return Mathf.Max(RiskAt(c, grid, c.Self, y), RiskAt(c, grid, end, y));
        }

        private static float RiskAt(BrainContext c, Pure.Risk.RiskGrid grid, Vec3 at, float y)
        {
            float ground = Terrain.TerrainMap.IsReady ? Terrain.TerrainMap.GroundAt(at.X, at.Z) : c.Self.Y - c.RadarAlt;
            return Risk.SamCover.AdRisk(c.Bot, grid, at.X, at.Z, Mathf.Max(0f, y - ground));
        }

        /// <summary>As steep as the speed allows towards <paramref name="lead"/>, levelling off at <paramref name="goalY"/> (m ASL).</summary>
        private static Maneuver FlyClimb(BrainContext c, Vec3 lead, float goalY)
        {
            float deg = ShotClimb.PitchDeg(goalY - c.Self.Y, c.Speed, c.Corner);
            float rad = deg * Mathf.Deg2Rad;
            Vec3 flat = (lead - c.Self).Flat.Normalized;
            Vec3 track = c.Self + new Vec3(flat.X * Mathf.Cos(rad), Mathf.Sin(rad), flat.Z * Mathf.Cos(rad)) * 8000f;
            // Near the ground the executor forces terrain following, which steers by the hold altitude and ignores the track point's height.
            Maneuver m = Maneuver.To(track, 0f, 0.9f, StratobombLogic.ClimbHoldAgl(c.RadarAlt, deg, c.Speed, c.GLimit), false);
            m.ClimbMeters = goalY - c.Self.Y;
            return m;
        }

        /// <summary>
        /// A radar missile fired from a climb flies on the faction's track until its own radar locks. Diving back behind the ridge would end the
        /// track when nobody else sees the target, so the shooter stays up as long as the air defence allows it.
        /// </summary>
        private static bool HoldAfterClimbShot(BrainContext c, Vec3 bandit)
        {
            BvrState s = c.B.Bvr;
            uint id = c.B.Target.persistentID.Id;
            if (s.ClimbShotTarget != id)
            {
                return false;
            }
            if (c.Now >= s.NextClimbShotCheckAt)
            {
                s.NextClimbShotCheckAt = c.Now + 1f;
                float risk = ClimbRisk(c, bandit, s.ClimbShotY, out float limit);
                s.ClimbShotHold = !Sensors.DatalinkCoverage.CoveredByOther(c.Hq, id, c.Aircraft.persistentID.Id, c.Now)
                    && !(limit > 0f && risk > limit);
            }
            return s.ClimbShotHold;
        }

        private static void TraceClimb(BrainContext c, string action, string reason, float goal, float risk)
        {
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainClimb);
            e.A = action;
            e.B = reason;
            e.I0 = c.B.Target.persistentID.Id;
            e.F0 = c.Self.Y;
            e.F1 = goal;
            e.F2 = c.B.Geo.Range;
            e.F3 = risk;
            e.F4 = c.Now - c.B.Bvr.Climb.StartedAt;
            TraceLog.Emit(ref e, c.Bot);
        }

        /// <summary>
        /// Angle off the bandit for a crank, notch or pump: the risk map's choice, else <paramref name="fallback"/>. In a pair the element
        /// owns the side (<see cref="ElementLink"/>), so only a pump is adjusted.
        /// </summary>
        private static float TurnAngle(BrainContext c, DefenceTurn turn, Vec3 bandit, float crankDeg, float fallback)
        {
            BvrState s = c.B.Bvr;
            if (s.ElementControlled && turn != DefenceTurn.Drag)
            {
                return fallback;
            }
            uint id = c.B.Target != null ? c.B.Target.persistentID.Id : 0;
            if (!DefenceMap.TryAngle(c, turn, id, bandit - c.Self, crankDeg, float.PositiveInfinity, c.RadarAlt, out float angle))
            {
                return fallback;
            }
            if (turn != DefenceTurn.Drag)
            {
                s.Side = Mathf.Sign(angle);
            }
            return angle;
        }

        /// <summary>Missile support: weak pilots keep nose on target, normal+ crank to the radar gimbal limit until pitbull.</summary>
        private static Maneuver FlySupport(BrainContext c)
        {
            PilotBrain b = c.B;
            Vec3 p = BrainContext.V(b.Geo.Pos);
            bool awacsHunt = IsAwacsHuntTarget(c, b.Target);
            bool lowAlt = !awacsHunt && (BrainConfig.BvrLowAltitude == null || BrainConfig.BvrLowAltitude.Value);
            float alt = awacsHunt ? AwacsHuntHeight(c, p) : DesiredHeight(c, p, b.Bvr.Outranged, lowAlt);
            bool followTerrain = !awacsHunt && (lowAlt || b.Bvr.Outranged);
            if (b.Bvr.Climb.Active)
            {
                TraceClimb(c, "end", "shot", b.Bvr.Climb.GoalY, 0f);
                b.Bvr.Climb.Active = false;
            }
            if (!awacsHunt && HoldAfterClimbShot(c, p))
            {
                alt = Mathf.Max(alt, b.Bvr.ClimbShotY);
            }
            float aglFloor = LowestHold(c, lowAlt);
            float aglHold = Mathf.Max(aglFloor, alt - (c.Self.Y - c.RadarAlt));
            Maneuver m;
            if (RaidControl.IsRaidTarget(c.Bot, b.Target))
            {
                // BZ2: keeps closing behind its missile, for the next shot.
                bool high = RaidHigh(c, p);
                Vec3 point = p;
                point.Y = high ? RaidHeight(c, p) : alt;
                m = high && point.Y > c.Self.Y + HuntLevelBand
                    ? FlyClimb(c, point, point.Y)
                    : Maneuver.To(point, 0f, 0.9f, followTerrain && !high ? aglHold : 0f, followTerrain && !high);
                m.Throttle = 1f;
            }
            else if (BvrProfile.CrankDuringSupport(c.Skill))
            {
                float angle = BvrProfile.CrankAngle(BrainAccess.RadarCone(c.Aircraft), BrainConfig.CrankMargin.Value);
                m = Maneuver.To(Geometry.OffsetPoint(c.Self, p, TurnAngle(c, DefenceTurn.Crank, p, angle, b.Bvr.Side * angle), 5000f, alt), 0f, 0.85f, followTerrain ? aglHold : 0f, followTerrain);
                m.SpeedTarget = Mathf.Max(c.Corner * 1.2f, 0.85f * c.MaxSpeed);
            }
            else
            {
                Vec3 point = p;
                point.Y = alt;
                m = Maneuver.To(point, 0f, 0.8f, followTerrain ? aglHold : 0f, followTerrain);
                m.Throttle = 1f;
            }
            if (awacsHunt && alt > c.Self.Y + HuntLevelBand)
            {
                m = FlyClimb(c, m.TrackPoint, alt);
            }
            Executor.Jam(c, false);
            MissileLaunch.MaybeLaunch(c);
            return m;
        }

        /// <summary>A raid on an aircraft comes in low and climbs to its height only here, against a target that is higher.</summary>
        private static bool RaidHigh(BrainContext c, Vec3 him)
        {
            return RaidControl.IsRaidTarget(c.Bot, c.B.Target) && c.B.Geo.Range <= Director.FactionDirector.RaidClimbDistance
                && him.Y > c.HeightForRadarAlt(RaidLowTarget);
        }

        private static float RaidHeight(BrainContext c, Vec3 him)
        {
            float flameout = c.Aircraft.definition != null ? EngineBook.Get(c.Aircraft.definition).FlameoutAltitude : 0f;
            float height = flameout > 0f ? Mathf.Min(him.Y, flameout * 0.9f) : him.Y;
            return Mathf.Max(height, c.HeightForRadarAlt(Mathf.Max(c.MinAlt, 300f)));
        }

        /// <summary>A target lower than this over the ground is attacked from low level, m.</summary>
        private const float RaidLowTarget = 1500f;

        /// <summary>The AWACS this bot is sent to hunt, while it still has a missile for it (over 65 km).</summary>
        internal static bool IsAwacsHuntTarget(BrainContext c, Unit target)
        {
            return c.Bot.Assignment != null && c.Bot.Assignment.AwacsHunt
                && target != null && target.persistentID.Id == c.Bot.Assignment.TargetId
                && Ranges.IsLongMissile(c.Own.BestRange);
        }

        /// <summary>Below the wanted altitude by more than this the hunter climbs (<see cref="FlyClimb"/>), m.</summary>
        private const float HuntLevelBand = 200f;

        /// <summary>Launch altitude of an AWACS hunter; the current one while the climb is too dangerous.</summary>
        private static float AwacsHuntHeight(BrainContext c, Vec3 him)
        {
            BvrState s = c.B.Bvr;
            float targetY = him.Y;
            float pref = BrainConfig.AwacsHuntAltitudeMeters != null
                ? BrainConfig.AwacsHuntAltitudeMeters.Value
                : Pure.Director.AwacsCounterPolicy.DefaultHuntAltitudeMeters;
            float flameout = c.Aircraft.definition != null ? EngineBook.Get(c.Aircraft.definition).FlameoutAltitude : 0f;
            float desired = Pure.Director.AwacsCounterPolicy.DesiredHuntAltitude(targetY, pref, flameout);
            float groundY = c.Self.Y - c.RadarAlt;
            desired = Mathf.Max(groundY + Mathf.Max(c.MinAlt, 300f), desired);
            if (c.Now >= s.NextHuntClimbCheckAt)
            {
                s.NextHuntClimbCheckAt = c.Now + 1f;
                bool climbing = desired > c.Self.Y + HuntLevelBand;
                float limit = 0f;
                float risk = climbing ? ClimbRisk(c, him, desired, out limit) : 0f;
                s.HuntClimbBlocked = climbing && ((limit > 0f && risk > limit) || DefeatMode.NearestNoticed(c) != null);
            }
            return s.HuntClimbBlocked ? Mathf.Min(desired, c.Self.Y) : desired;
        }

        private static float LowestHold(BrainContext c, bool lowAlt)
        {
            float min = lowAlt ? Mathf.Min(c.MinAlt, Risk.RiskRoutes.LowRadarAlt(c.Bot, c.Aircraft)) : c.MinAlt;
            return Mathf.Max(min, LowAltPolicy.AbsoluteFloorMeters);
        }

        private static float DesiredHeight(BrainContext c, Vec3 him, bool outranged, bool lowAlt)
        {
            bool highEnergy = BrainConfig.BvrAltitudeTactics == null || BrainConfig.BvrAltitudeTactics.Value;
            float lowAgl = 0f;
            if (lowAlt && (BrainConfig.LowAltEnabled == null || BrainConfig.LowAltEnabled.Value))
            {
                lowAgl = Risk.RiskRoutes.LowRadarAlt(c.Bot, c.Aircraft);
            }
            float minAlt = lowAgl > 0f ? Mathf.Min(c.MinAlt, lowAgl) : c.MinAlt;
            return BvrProfile.TargetAltitude(c.Self.Y, c.RadarAlt, minAlt, him.Y, outranged, c.Own.HasRadarMissile, highEnergy, lowAlt, lowAgl);
        }
    }
}
